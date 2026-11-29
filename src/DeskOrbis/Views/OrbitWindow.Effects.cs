using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DeskOrbis.Models;
using DeskOrbis.Native;

namespace DeskOrbis.Views;

/// <summary>
/// 項目を起動するときの演出（宇宙・星にちなんだもの）。
/// 起動と同時に始め、約0.4秒で終わる。最後にメニュー全体をふわっと消す。
/// </summary>
public partial class OrbitWindow
{
    private const double LaunchEffectMs = 420;
    private const double LaunchFadeMs = 140;

    private readonly Canvas _fxLayer = new() { IsHitTestVisible = false };
    // 演出を描く先。通常は画面いっぱいの透明なウィンドウ（円の外まで欠けずに描ける）
    private Panel _fxTarget = null!;
    private EffectOverlayWindow? _effectOverlay;
    private bool _effectPlaying;
    // 流れ星で飛ばしているリングの項目（元の場所へ戻せるよう記録）
    private (Border Shell, Panel Parent, int Index, double Left, double Top)? _fxMoved;
    // 演出で大きさを変えた項目と、元の大きさ（失敗して取り消すときに戻す）
    private (ScaleTransform Scale, double X, double Y)? _fxSourceScale;
    private static readonly Random FxRandom = new();

    private static readonly Color FxWhite = Color.FromRgb(0xFF, 0xFF, 0xFF);
    private static readonly Color FxBlue = Color.FromRgb(0x8C, 0xCB, 0xFF);
    private static readonly Color FxAccent = Color.FromRgb(0x5A, 0xB0, 0xFF);
    private static readonly Color[] FxDustColors =
    {
        Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x9F, 0xD0, 0xFF),
        Color.FromRgb(0xFF, 0xD9, 0x8A), Color.FromRgb(0xC9, 0xA6, 0xFF),
    };

    /// <summary>演出用のレイヤー（メッセージより下、それ以外より上）。</summary>
    private void InitEffects() => Root.Children.Add(_fxLayer);

    /// <summary>今回使う演出。アニメーションがオフならなし。ランダムはここで1つ選ぶ。</summary>
    private LaunchEffect ChooseLaunchEffect()
    {
        var s = _getSettings();
        if (!s.Animation) return LaunchEffect.None;
        return s.LaunchEffect == LaunchEffect.Random
            ? (LaunchEffect)FxRandom.Next((int)LaunchEffect.Shine, (int)LaunchEffect.ShootingStar + 1)
            : s.LaunchEffect;
    }

    /// <summary>演出を始める。終わるまで待つ Task を返す（演出なしなら null）。</summary>
    private Task? StartLaunchEffect(FrameworkElement? source)
    {
        var effect = ChooseLaunchEffect();
        if (effect == LaunchEffect.None || source == null || !source.IsVisible) return null;

        ClearFx();
        var center = source.TranslatePoint(new Point(source.ActualWidth / 2, source.ActualHeight / 2), Root);
        if (source.RenderTransform is ScaleTransform st0 && !st0.IsFrozen) _fxSourceScale = (st0, st0.ScaleX, st0.ScaleY);
        switch (effect)
        {
            case LaunchEffect.Shine: Shine(BeginOverlay(center), source); break;
            case LaunchEffect.Supernova: Supernova(BeginOverlay(center), source); break;
            case LaunchEffect.ShootingStar: ShootingStar(center, source); break;
        }

        // メニュー全体をふわっと消すのは、起動に成功してから（FadeOutAfterLaunch）
        _effectPlaying = true;
        return Task.Delay(TimeSpan.FromMilliseconds(LaunchEffectMs));
    }

    /// <summary>
    /// 起動に成功した後、メニュー全体をふわっと消す。演出の終わりに合わせて消え終わるようにし、
    /// 起動に時間がかかって演出が終わっていた場合はすぐに消す。消え終わるまで待つ Task を返す。
    /// </summary>
    private Task FadeOutAfterLaunch(double elapsedMs)
    {
        double delay = Math.Max(0, LaunchEffectMs - LaunchFadeMs - elapsedMs);
        Root.BeginAnimation(OpacityProperty, Anim(1, 0, LaunchFadeMs, delay, new QuadraticEase()));
        return Task.Delay(TimeSpan.FromMilliseconds(delay + LaunchFadeMs));
    }

    /// <summary>
    /// 画面いっぱいの透明なウィンドウを演出の描き先にする。メニュー上の位置を、そのウィンドウ内の位置に直して返す。
    /// </summary>
    private Point BeginOverlay(Point rootPoint)
    {
        var screen = Root.PointToScreen(rootPoint);
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = (int)screen.X, Y = (int)screen.Y }, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _effectOverlay ??= new EffectOverlayWindow();
        _fxTarget = _effectOverlay.BeginEffect(monitor, screen, LaunchEffectMs + 40, out var local);
        return local;
    }

    /// <summary>演出を取り消す（起動に失敗したときなど）。メニューの表示も元に戻す。</summary>
    private void CancelLaunchEffect()
    {
        _effectPlaying = false;
        ClearFx(restore: true);
        // 閉じる途中（透明にして隠すのを待つ間）なら濃く戻さない（次に開いたときのちらつきの元になる）
        if (IsOpen) SetNow(Root, OpacityProperty, 1);
    }

    /// <summary>
    /// 演出を片付ける。restore のときは（起動に失敗した場合など）動かした項目を元の場所・大きさに戻す。
    /// 成功してメニューを閉じる場合は、次に開くときに項目を作り直すので戻さなくてよい。
    /// </summary>
    private void ClearFx(bool restore = false)
    {
        _effectOverlay?.Stop();
        if (_fxMoved is { } moved)
        {
            if (moved.Shell.Parent is Panel current) current.Children.Remove(moved.Shell);
            // 起動を待つ間にリングが作り直されていたら（別のカテゴリを開いたなど）、古い項目は戻さない
            bool stillShown = _items.Any(n => n.Shell == moved.Shell) || _innerNodes.Any(n => n.Shell == moved.Shell)
                              || _homeNodes.Any(n => n.Shell == moved.Shell);
            if (restore && stillShown && !moved.Parent.Children.Contains(moved.Shell))
            {
                moved.Parent.Children.Insert(Math.Min(moved.Index, moved.Parent.Children.Count), moved.Shell);
                Canvas.SetLeft(moved.Shell, moved.Left);
                Canvas.SetTop(moved.Shell, moved.Top);
                moved.Shell.Opacity = 1;
                moved.Shell.IsHitTestVisible = true;
            }
            _fxMoved = null;
        }
        if (restore && _fxSourceScale is { } sc)
        {
            sc.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            sc.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            sc.Scale.ScaleX = sc.X;
            sc.Scale.ScaleY = sc.Y;
        }
        _fxSourceScale = null;
        _fxLayer.Children.Clear();
    }

    // =====================================================================
    // 輝く: 項目がふくらみながら光り、光の輪が広がり、十字の輝きがきらっと回る
    // =====================================================================
    private void Shine(Point c, FrameworkElement source)
    {
        double d = LaunchEffectMs;
        Pulse(source, 1.45, d * 0.45);

        var flash = Glow(42, FxWhite, FxAccent);
        AddCentered(flash, c, 42);
        ScaleAnim(flash, 0.3, 2.0, d);
        flash.BeginAnimation(OpacityProperty, Anim(1, 0, d, 0, new QuadraticEase { EasingMode = EasingMode.EaseIn }));

        for (int i = 0; i < 2; i++)
        {
            var ring = Ring(30, FxBlue, 2);
            AddCentered(ring, c, 30);
            ScaleAnim(ring, 1, i == 0 ? 2.8 : 2.1, d * 0.85, i * 90);
            ring.BeginAnimation(OpacityProperty, Anim(0.9, 0, d * 0.85, i * 90));
        }

        // 十字の輝き
        var glint = new Canvas { Width = 140, Height = 140 };
        glint.Children.Add(Beam(140, horizontal: true));
        glint.Children.Add(Beam(140, horizontal: false));
        var scale = new ScaleTransform(0.2, 0.2, 70, 70);
        var rotate = new RotateTransform(0, 70, 70);
        glint.RenderTransform = new TransformGroup { Children = { scale, rotate } };
        Place(glint, c.X - 70, c.Y - 70);
        _fxTarget.Children.Add(glint);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.2, 1.2, d * 0.6));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.2, 1.2, d * 0.6));
        rotate.BeginAnimation(RotateTransform.AngleProperty, Anim(0, 45, d));
        glint.BeginAnimation(OpacityProperty, Anim(1, 0, d * 0.5, d * 0.5));
    }

    // =====================================================================
    // 超新星: 明るくふくらんでから収縮し、閃光・衝撃波・星くずが飛び散る
    // =====================================================================
    private void Supernova(Point c, FrameworkElement source)
    {
        double d = LaunchEffectMs;
        const double burst = 110; // 収縮してはじける瞬間

        // 項目: ふくらむ → 一気に縮んで消える
        if (source.RenderTransform is ScaleTransform st && !st.IsFrozen)
        {
            var k = new DoubleAnimationUsingKeyFrames();
            k.KeyFrames.Add(new EasingDoubleKeyFrame(1.35, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(burst)), new QuadraticEase()));
            k.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(burst + 120)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            st.BeginAnimation(ScaleTransform.ScaleXProperty, k);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, k);
        }

        var flash = Glow(30, FxWhite, FxBlue);
        AddCentered(flash, c, 30);
        ScaleAnim(flash, 0.2, 2.6, 260, burst);
        flash.Opacity = 0;
        flash.BeginAnimation(OpacityProperty, Anim(1, 0, 260, burst, new QuadraticEase { EasingMode = EasingMode.EaseIn }));

        var shock = Ring(30, FxAccent, 3);
        AddCentered(shock, c, 30);
        shock.Opacity = 0;
        ScaleAnim(shock, 0.5, 3.6, d - burst, burst);
        shock.BeginAnimation(OpacityProperty, Anim(0.9, 0, d - burst, burst));

        // 星くず
        for (int i = 0; i < 22; i++)
        {
            double angle = FxRandom.NextDouble() * Math.PI * 2;
            double dist = 60 + FxRandom.NextDouble() * 80;
            double r = 1.4 + FxRandom.NextDouble() * 1.8;
            var dot = new Ellipse { Width = r * 2, Height = r * 2, Fill = Frozen(FxDustColors[FxRandom.Next(FxDustColors.Length)]) };
            var move = new TranslateTransform();
            dot.RenderTransform = move;
            dot.Opacity = 0;
            AddCentered(dot, c, r);
            move.BeginAnimation(TranslateTransform.XProperty, Anim(0, Math.Cos(angle) * dist, d - burst, burst));
            move.BeginAnimation(TranslateTransform.YProperty, Anim(0, Math.Sin(angle) * dist, d - burst, burst));
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(burst) };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds((d - burst) * 0.4))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(d - burst))));
            dot.BeginAnimation(OpacityProperty, fade);
        }
    }

    // =====================================================================
    // 流れ星: アイコンが光の尾を引きながら、つながりの線の向きのまま、まっすぐ画面の端まで飛んでいく。
    // 円形のメニューの外まで飛ばすため、画面いっぱいの透明なウィンドウ（EffectOverlayWindow）に描く。
    // =====================================================================
    private const double ShootingStarMs = 650;   // メニューが閉じた後も、画面の端まで飛び続ける

    private void ShootingStar(Point c, FrameworkElement source)
    {
        // 飛ぶ向き: 中心から項目を通る向き（＝つながりの線の向き）。中心付近なら右上へ
        var direction = new Vector(c.X - Center, c.Y - Center);
        if (direction.Length < 1) direction = new Vector(0.7, -0.7);

        // 一緒に飛ばすアイコン: リングの項目はそのものを移し、検索の一覧などは複製する
        double w = source.ActualWidth, h = source.ActualHeight;
        FrameworkElement? icon = null;
        if (source is Border shell && shell.Parent is Panel parent)
        {
            _fxMoved = (shell, parent, parent.Children.IndexOf(shell), Canvas.GetLeft(shell), Canvas.GetTop(shell));
            parent.Children.Remove(shell);
            shell.IsHitTestVisible = false;
            icon = shell;
        }
        else
        {
            icon = CloneIcon(source);
        }

        var screenStart = Root.PointToScreen(c);
        var monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = (int)screenStart.X, Y = (int)screenStart.Y }, NativeMethods.MONITOR_DEFAULTTONEAREST);
        _effectOverlay ??= new EffectOverlayWindow();
        _effectOverlay.Play(monitor, screenStart, direction, icon, w, h, ShootingStarMs);
    }

    /// <summary>検索の一覧のアイコン（画像または記号の文字）の複製。</summary>
    private static FrameworkElement? CloneIcon(FrameworkElement source) => source switch
    {
        Image img => new Image { Source = img.Source, Width = img.ActualWidth, Height = img.ActualHeight },
        TextBlock tb => new TextBlock
        {
            Text = tb.Text, FontFamily = tb.FontFamily, FontSize = tb.FontSize, Foreground = tb.Foreground,
            Width = tb.ActualWidth, Height = tb.ActualHeight, TextAlignment = TextAlignment.Center,
        },
        _ => null,
    };

    // =====================================================================
    // 部品
    // =====================================================================

    private static DoubleAnimation Anim(double from, double to, double ms, double beginMs = 0, IEasingFunction? ease = null) =>
        new(from, to, new Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms))))
        {
            BeginTime = TimeSpan.FromMilliseconds(Math.Max(0, beginMs)),
            EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut },
        };

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }

    /// <summary>中心が白く、外へ色づきながら透明になる光の円。</summary>
    private static Ellipse Glow(double radius, Color inner, Color outer)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(inner, 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC0, outer.R, outer.G, outer.B), 0.35));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, outer.R, outer.G, outer.B), 1));
        brush.Freeze();
        return new Ellipse
        {
            Width = radius * 2, Height = radius * 2, Fill = brush,
            RenderTransform = new ScaleTransform(1, 1, radius, radius),
        };
    }

    private static Ellipse Ring(double radius, Color color, double thickness) => new()
    {
        Width = radius * 2, Height = radius * 2, Stroke = Frozen(color), StrokeThickness = thickness,
        RenderTransform = new ScaleTransform(1, 1, radius, radius),
    };

    /// <summary>十字の輝きの1本（中央が明るく両端が消える細い光）。</summary>
    private static Rectangle Beam(double length, bool horizontal)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        if (!horizontal)
        {
            brush.StartPoint = new Point(0.5, 0);
            brush.EndPoint = new Point(0.5, 1);
        }
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0));
        brush.GradientStops.Add(new GradientStop(FxWhite, 0.5));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1));
        brush.Freeze();
        var r = new Rectangle { Fill = brush };
        if (horizontal)
        {
            r.Width = length;
            r.Height = 2;
            Canvas.SetTop(r, length / 2 - 1);
        }
        else
        {
            r.Width = 2;
            r.Height = length;
            Canvas.SetLeft(r, length / 2 - 1);
        }
        return r;
    }

    private void AddCentered(FrameworkElement e, Point c, double radius)
    {
        Place(e, c.X - radius, c.Y - radius);
        _fxTarget.Children.Add(e);
    }

    private static void ScaleAnim(FrameworkElement e, double from, double to, double ms, double beginMs = 0)
    {
        if (e.RenderTransform is not ScaleTransform st) return;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(from, to, ms, beginMs));
        st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(from, to, ms, beginMs));
    }

    /// <summary>項目自体を一瞬ふくらませる（リングの項目は ScaleTransform を持つ）。</summary>
    private static void Pulse(FrameworkElement source, double to, double ms)
    {
        if (source.RenderTransform is not ScaleTransform st || st.IsFrozen) return;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(st.ScaleX, to, ms));
        st.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(st.ScaleY, to, ms));
    }

}
