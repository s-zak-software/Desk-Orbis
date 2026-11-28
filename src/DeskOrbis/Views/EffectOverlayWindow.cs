using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DeskOrbis.Views;

/// <summary>
/// 起動するときの演出を描く、画面いっぱいの透明なウィンドウ。
/// 円形のメニューの外まで、光の輪や星くず・流れ星を欠けずに描くために使う。
/// マウスは素通り（クリックスルー）、フォーカスを奪わない、タスクバーにも出ない。
/// </summary>
internal sealed class EffectOverlayWindow : Window
{
    private readonly Canvas _canvas = new();
    private readonly Stopwatch _clock = new();
    private Action<double>? _frame;
    private double _durationMs;
    private bool _hooked;

    public EffectOverlayWindow()
    {
        Title = "Desk-Orbis effect";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            // クリックスルー・非アクティブ・タスクバー非表示
            var hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
        };
    }

    public bool IsPlaying => _frame != null;

    /// <summary>
    /// 流れ星を飛ばす。
    /// </summary>
    /// <param name="monitor">表示するモニター（メニューと同じモニター）。</param>
    /// <param name="startScreenPx">飛び始める位置（画面座標・物理ピクセル）。</param>
    /// <param name="direction">飛ぶ向き（つながりの線の向き）。</param>
    /// <param name="icon">一緒に飛ばすアイコン（このウィンドウへ移す要素）。</param>
    public void Play(IntPtr monitor, Point startScreenPx, Vector direction, FrameworkElement? icon, double iconWidth, double iconHeight, double durationMs)
    {
        Stop();
        var (width, height) = ShowOnMonitor(monitor);
        var start = PointFromScreen(startScreenPx);

        if (direction.Length < 0.001) direction = new Vector(0.7, -0.7);
        direction.Normalize();
        // 画面の端を越えるまでの距離（＋尾が抜けきる分）
        double travel = DistanceToEdge(start, direction, width, height) + 180;
        double angle = Math.Atan2(direction.Y, direction.X) * 180 / Math.PI;

        // 光の尾と先頭の光
        var host = new Canvas();
        var tail = new Rectangle
        {
            Width = 220, Height = 3, RadiusX = 1.5, RadiusY = 1.5,
            Fill = Frozen(new LinearGradientBrush(Color.FromArgb(0, 0x8C, 0xCB, 0xFF), Colors.White, 0)),
            RenderTransformOrigin = new Point(1, 0.5),
        };
        var tailScale = new ScaleTransform(0.05, 1);
        tail.RenderTransform = tailScale;
        Canvas.SetLeft(tail, -220);
        Canvas.SetTop(tail, -1.5);
        host.Children.Add(tail);
        var head = new Ellipse { Width = 16, Height = 16, Fill = GlowBrush() };
        Canvas.SetLeft(head, -8);
        Canvas.SetTop(head, -8);
        host.Children.Add(head);
        var move = new TranslateTransform(start.X, start.Y);
        host.RenderTransform = new TransformGroup { Children = { new RotateTransform(angle), move } };
        _canvas.Children.Add(host);

        // 一緒に飛ぶアイコン
        ScaleTransform? iconScale = null;
        double baseScale = 1;
        if (icon != null)
        {
            if (icon.RenderTransform is ScaleTransform st && !st.IsFrozen)
            {
                st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                iconScale = st;
                baseScale = st.ScaleX;
            }
            else
            {
                iconScale = new ScaleTransform(1, 1, iconWidth / 2, iconHeight / 2);
                icon.RenderTransform = iconScale;
            }
            _canvas.Children.Add(icon);
        }

        // 通った跡に光る小さな星
        var sparks = new (Ellipse Dot, double T)[7];
        for (int i = 0; i < sparks.Length; i++)
        {
            double t = (i + 1) / 9.0;
            var dot = new Ellipse { Width = 3, Height = 3, Fill = Brushes.White, Opacity = 0 };
            var p = start + direction * (travel * t * t);
            Canvas.SetLeft(dot, p.X - 1.5);
            Canvas.SetTop(dot, p.Y - 1.5);
            _canvas.Children.Add(dot);
            sparks[i] = (dot, t);
        }

        _frame = t =>
        {
            double e = t * t; // 加速（最初はゆっくり、だんだん速く）
            var pos = start + direction * (travel * e);
            move.X = pos.X;
            move.Y = pos.Y;
            tailScale.ScaleX = Math.Clamp(0.08 + t * 1.2, 0.05, 1);
            host.Opacity = t < 0.85 ? 1 : Math.Max(0, (1 - t) / 0.15);
            if (icon != null)
            {
                Canvas.SetLeft(icon, pos.X - iconWidth / 2);
                Canvas.SetTop(icon, pos.Y - iconHeight / 2);
                if (iconScale != null) iconScale.ScaleX = iconScale.ScaleY = baseScale * (1 - 0.55 * e);
                icon.Opacity = t < 0.5 ? 1 : Math.Max(0, (1 - t) / 0.5);
            }
            foreach (var (dot, st) in sparks)
            {
                double since = t - st;
                dot.Opacity = since < 0 ? 0 : Math.Max(0, 0.9 - since * 2.2);
            }
        };

        _durationMs = durationMs;
        _clock.Restart();
        _frame(0);
        if (!_hooked)
        {
            CompositionTarget.Rendering += OnRendering;
            _hooked = true;
        }
    }

    /// <summary>
    /// 光の輪や星くずなど、決まった長さの演出を描き始める。描く先の Canvas と、
    /// 指定した画面上の位置がこのウィンドウ内のどこになるかを返す。durationMs 後に自動で片付ける。
    /// </summary>
    public Canvas BeginEffect(IntPtr monitor, Point screenPx, double durationMs, out Point local)
    {
        Stop();
        ShowOnMonitor(monitor);
        local = PointFromScreen(screenPx);
        _frame = _ => { };   // 描画は呼び出し側のアニメーションに任せ、ここでは終了の判定だけ行う
        _durationMs = durationMs;
        _clock.Restart();
        if (!_hooked)
        {
            CompositionTarget.Rendering += OnRendering;
            _hooked = true;
        }
        return _canvas;
    }

    /// <summary>モニター全体に重ねて表示する（タスクバーの上も含めて端まで）。DIP での幅と高さを返す。</summary>
    private (double Width, double Height) ShowOnMonitor(IntPtr monitor)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        var rc = info.rcMonitor;
        SetWindowPos(hwnd, HWND_TOPMOST, rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top, SWP_NOACTIVATE);
        Show();
        // DPI の異なるモニターへ移ると WPF が大きさを直すため、もう一度合わせる
        SetWindowPos(hwnd, HWND_TOPMOST, rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top, SWP_NOACTIVATE);
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((rc.Right - rc.Left) / dpi.DpiScaleX, (rc.Bottom - rc.Top) / dpi.DpiScaleY);
    }

    /// <summary>演出を止めて片付ける（移してきたアイコンもここから外す）。</summary>
    public void Stop()
    {
        if (_hooked)
        {
            CompositionTarget.Rendering -= OnRendering;
            _hooked = false;
        }
        _frame = null;
        _canvas.Children.Clear();
        if (IsVisible) Hide();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_frame == null) return;
        double t = Math.Min(1, _clock.Elapsed.TotalMilliseconds / _durationMs);
        _frame(t);
        if (t >= 1) Stop();
    }

    private static double DistanceToEdge(Point p, Vector d, double width, double height)
    {
        double best = double.MaxValue;
        if (d.X > 1e-6) best = Math.Min(best, (width - p.X) / d.X);
        if (d.X < -1e-6) best = Math.Min(best, -p.X / d.X);
        if (d.Y > 1e-6) best = Math.Min(best, (height - p.Y) / d.Y);
        if (d.Y < -1e-6) best = Math.Min(best, -p.Y / d.Y);
        return best == double.MaxValue ? 600 : Math.Max(0, best);
    }

    private static Brush GlowBrush()
    {
        var b = new RadialGradientBrush();
        b.GradientStops.Add(new GradientStop(Colors.White, 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xC0, 0x8C, 0xCB, 0xFF), 0.35));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x8C, 0xCB, 0xFF), 1));
        b.Freeze();
        return b;
    }

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }

    // ---- Win32 ----

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x20;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
}
