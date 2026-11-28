using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskOrbis.Models;
using DeskOrbis.Native;
using DeskOrbis.Services;

namespace DeskOrbis.Views;

/// <summary>
/// 円形メニュー本体。中央ハブ・第1リング（カテゴリ8方向）・第2リング（項目）。
/// 寸法はすべて DIP。試作中に調整しやすいよう定数にまとめている。
/// </summary>
public partial class OrbitWindow : Window
{
    // ---- 寸法（暫定値） ----
    private const double WindowSize = 640;
    private const double Center = WindowSize / 2;
    private const double HubRadius = 56;
    private const double InnerRadius = 116;     // 第1リングの軌道半径
    private const double CategoryRadius = 34;   // カテゴリボタンの半径
    private const double OuterRadius = 243;     // 第2リングの軌道半径
    private const double ItemRadius = 26;       // 項目ボタンの半径
    private const double DiscRadiusFull = 306;
    private const double DiscRadiusHome = InnerRadius + CategoryRadius + 18;
    private const int ItemsPerPage = 8;
    private const double SlotAngle = 45;
    private static readonly TimeSpan AnimTime = TimeSpan.FromMilliseconds(160);

    // ---- 配色（ダーク基調） ----
    private static readonly SolidColorBrush DiscFill = MakeBrush("#E8171A20");
    private static readonly SolidColorBrush DiscStroke = MakeBrush("#30FFFFFF");
    private static readonly SolidColorBrush OrbitLine = MakeBrush("#22FFFFFF");
    private static readonly SolidColorBrush NodeFill = MakeBrush("#FF252931");
    private static readonly SolidColorBrush NodeHover = MakeBrush("#FF333947");
    private static readonly SolidColorBrush NodeStroke = MakeBrush("#38FFFFFF");
    private static readonly SolidColorBrush Accent = MakeBrush("#FF6CB8FF");
    private static readonly SolidColorBrush AccentFill = MakeBrush("#FF22364D");
    private static readonly SolidColorBrush TextMain = MakeBrush("#FFE6EAF0");
    private static readonly SolidColorBrush TextDim = MakeBrush("#FF8C95A3");
    private static readonly SolidColorBrush ErrorFill = MakeBrush("#F03A1F22");
    private static readonly SolidColorBrush ErrorText = MakeBrush("#FFFFB4AB");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly Func<AppSettings> _getSettings;
    private readonly IconProvider _icons;

    private readonly Ellipse _disc = new();
    private readonly ScaleTransform _discScale = new(1, 1, DiscRadiusFull, DiscRadiusFull);
    private readonly ScaleTransform _rootScale = new(1, 1, Center, Center);
    private readonly Canvas _innerLayer = new();
    private readonly Canvas _outerLayer = new();
    private readonly ScaleTransform _outerScale = new(1, 1, Center, Center);
    private readonly Border _hub = new();
    private readonly TextBlock _hubGlyph = new();
    private readonly TextBlock _hubTitle = new();
    private readonly TextBlock _hubSub = new();
    private readonly Border _message = new();
    private readonly TextBlock _messageText = new();
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    private Category? _current;
    private List<LaunchItem> _currentItems = new();
    private int _page;
    private bool _allowClose;

    public OrbitWindow(Func<AppSettings> getSettings, IconProvider icons)
    {
        _getSettings = getSettings;
        _icons = icons;
        InitializeComponent();

        Width = WindowSize;
        Height = WindowSize;
        BuildChrome();

        Deactivated += (_, _) => CloseMenu();
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseWheel += OnPreviewMouseWheel;
        _messageTimer.Tick += (_, _) => HideMessage();
    }

    private bool AnimationEnabled => _getSettings().Animation;

    // =====================================================================
    // 表示・非表示
    // =====================================================================

    public void Open()
    {
        _current = null;
        _page = 0;
        HideMessage();
        BuildInner();
        _outerLayer.Children.Clear();
        SetNow(_discScale, ScaleTransform.ScaleXProperty, DiscRadiusHome / DiscRadiusFull);
        SetNow(_discScale, ScaleTransform.ScaleYProperty, DiscRadiusHome / DiscRadiusFull);
        UpdateHub();

        SetNow(Root, OpacityProperty, 0);
        Show();
        // DPI の異なるモニターへ移動すると WPF がサイズを再計算するため、2回位置合わせする
        PositionAtCursor();
        PositionAtCursor();

        Activate();
        NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Focus();

        if (AnimationEnabled)
        {
            Animate(Root, OpacityProperty, 0, 1);
            Animate(_rootScale, ScaleTransform.ScaleXProperty, 0.88, 1);
            Animate(_rootScale, ScaleTransform.ScaleYProperty, 0.88, 1);
        }
        else
        {
            SetNow(Root, OpacityProperty, 1);
            SetNow(_rootScale, ScaleTransform.ScaleXProperty, 1);
            SetNow(_rootScale, ScaleTransform.ScaleYProperty, 1);
        }
    }

    public void CloseMenu()
    {
        if (!IsVisible) return;
        HideMessage();
        Hide();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            CloseMenu();
        }
        base.OnClosing(e);
    }

    /// <summary>カーソル位置を中心に表示し、作業領域からはみ出す場合は内側に補正する。</summary>
    private void PositionAtCursor()
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.GetCursorPos(out var pt);
        var monitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);

        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        var work = info.rcWork;

        double scale = 1.0;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
            scale = dpiX / 96.0;

        int size = (int)Math.Round(WindowSize * scale);
        int x = pt.X - size / 2;
        int y = pt.Y - size / 2;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size));

        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, size, size, NativeMethods.SWP_NOACTIVATE);
    }

    // =====================================================================
    // 構築
    // =====================================================================

    private void BuildChrome()
    {
        Root.Width = WindowSize;
        Root.Height = WindowSize;
        Root.RenderTransform = _rootScale;

        // 背景ディスク（ホームでは縮小、カテゴリ選択で拡大）
        _disc.Width = _disc.Height = DiscRadiusFull * 2;
        _disc.Fill = DiscFill;
        _disc.Stroke = DiscStroke;
        _disc.StrokeThickness = 1;
        _disc.RenderTransform = _discScale;
        Place(_disc, Center - DiscRadiusFull, Center - DiscRadiusFull);
        Root.Children.Add(_disc);

        // 第1リングの軌道線
        Root.Children.Add(Ring(InnerRadius));

        _outerLayer.RenderTransform = _outerScale;
        Root.Children.Add(_outerLayer);
        Root.Children.Add(_innerLayer);

        // 中央ハブ
        _hubGlyph.FontFamily = IconFont;
        _hubGlyph.FontSize = 13;
        _hubGlyph.Foreground = TextDim;
        _hubGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        _hubGlyph.Text = ""; // 戻る

        _hubTitle.FontSize = 13;
        _hubTitle.FontWeight = FontWeights.SemiBold;
        _hubTitle.Foreground = TextMain;
        _hubTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _hubTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _hubTitle.MaxWidth = HubRadius * 2 - 16;

        _hubSub.FontSize = 10;
        _hubSub.Foreground = TextDim;
        _hubSub.HorizontalAlignment = HorizontalAlignment.Center;
        _hubSub.TextAlignment = TextAlignment.Center;
        _hubSub.TextWrapping = TextWrapping.Wrap;
        _hubSub.MaxWidth = HubRadius * 2 - 20;
        _hubSub.Margin = new Thickness(0, 2, 0, 0);

        _hub.Width = _hub.Height = HubRadius * 2;
        _hub.CornerRadius = new CornerRadius(HubRadius);
        _hub.Background = NodeFill;
        _hub.BorderBrush = NodeStroke;
        _hub.BorderThickness = new Thickness(1);
        _hub.Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _hubGlyph, _hubTitle, _hubSub },
        };
        _hub.MouseEnter += (_, _) => { if (_current != null) _hub.Background = NodeHover; };
        _hub.MouseLeave += (_, _) => _hub.Background = NodeFill;
        OnClick(_hub, () => { if (_current != null) GoHome(); });
        Place(_hub, Center - HubRadius, Center - HubRadius);
        Root.Children.Add(_hub);

        // エラーメッセージ（上端）
        _messageText.FontSize = 11.5;
        _messageText.Foreground = ErrorText;
        _messageText.TextWrapping = TextWrapping.Wrap;
        _messageText.TextTrimming = TextTrimming.CharacterEllipsis;
        _messageText.MaxHeight = 34;
        _message.Width = 380;
        _message.Padding = new Thickness(12, 5, 12, 5);
        _message.CornerRadius = new CornerRadius(8);
        _message.Background = ErrorFill;
        _message.Child = _messageText;
        _message.Visibility = Visibility.Collapsed;
        Place(_message, Center - 190, 2);
        Root.Children.Add(_message);
    }

    private void BuildInner()
    {
        _innerLayer.Children.Clear();
        var categories = _getSettings().Categories;

        for (int slot = 0; slot < 8; slot++)
        {
            var (x, y) = Polar(InnerRadius, slot * SlotAngle);
            var cat = categories.FirstOrDefault(c => c.Slot == slot);

            if (cat == null)
            {
                // 空きスロット: 軌道上の小さな点
                var dot = new Ellipse { Width = 6, Height = 6, Fill = NodeStroke, IsHitTestVisible = false };
                Place(dot, x - 3, y - 3);
                _innerLayer.Children.Add(dot);
                continue;
            }

            bool selected = _current?.Id == cat.Id;
            var node = CreateNodeShell(CategoryRadius, selected ? AccentFill : NodeFill, selected ? Accent : NodeStroke);
            node.Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = cat.Glyph, FontFamily = IconFont, FontSize = 19,
                        Foreground = selected ? Accent : TextMain,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                    new TextBlock
                    {
                        Text = cat.Name, FontSize = 10.5, Margin = new Thickness(0, 3, 0, 0),
                        Foreground = selected ? Accent : TextDim,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = CategoryRadius * 2 - 8,
                    },
                },
            };
            OnClick(node, () => SelectCategory(cat));
            Place(node, x - CategoryRadius, y - CategoryRadius);
            _innerLayer.Children.Add(node);
        }
    }

    private void BuildOuter(bool animate)
    {
        _outerLayer.Children.Clear();
        if (_current == null) return;

        _outerLayer.Children.Add(Ring(OuterRadius));

        var pageItems = _currentItems.Skip(_page * ItemsPerPage).Take(ItemsPerPage).ToList();
        // 選択カテゴリの方向を中心に左右へ並べる（マウス移動を短くする）
        double baseAngle = _current.Slot * SlotAngle - (pageItems.Count - 1) / 2.0 * SlotAngle;

        for (int i = 0; i < pageItems.Count; i++)
        {
            var item = pageItems[i];
            var (x, y) = Polar(OuterRadius, baseAngle + i * SlotAngle);

            var node = CreateNodeShell(ItemRadius, NodeFill, ParseColor(item.Color) ?? NodeStroke);
            var icon = _icons.Get(item);
            node.Child = icon != null
                ? new Image { Source = icon, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock
                {
                    Text = GlyphFor(item.Type), FontFamily = IconFont, FontSize = 20, Foreground = TextMain,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
            node.ToolTip = $"{item.Name}\n{item.Target}";
            OnClick(node, () => RunItem(item));
            Place(node, x - ItemRadius, y - ItemRadius);
            _outerLayer.Children.Add(node);

            var label = new TextBlock
            {
                Text = item.Name,
                FontSize = 11,
                Foreground = TextMain,
                Width = 104,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                IsHitTestVisible = false,
            };
            Place(label, x - 52, y + ItemRadius + 3);
            _outerLayer.Children.Add(label);
        }

        if (animate && AnimationEnabled)
        {
            Animate(_outerLayer, OpacityProperty, 0, 1);
            Animate(_outerScale, ScaleTransform.ScaleXProperty, 0.92, 1);
            Animate(_outerScale, ScaleTransform.ScaleYProperty, 0.92, 1);
        }
        else
        {
            SetNow(_outerLayer, OpacityProperty, 1);
            SetNow(_outerScale, ScaleTransform.ScaleXProperty, 1);
            SetNow(_outerScale, ScaleTransform.ScaleYProperty, 1);
        }
    }

    private void UpdateHub()
    {
        if (_current == null)
        {
            _hubGlyph.Visibility = Visibility.Collapsed;
            _hubTitle.Text = "Desk-Orbis";
            _hubSub.Text = "";
            _hub.Cursor = null;
            return;
        }

        _hubGlyph.Visibility = Visibility.Visible;
        _hubTitle.Text = _current.Name;
        int pages = PageCount;
        _hubSub.Text = _currentItems.Count == 0 ? "項目がありません"
            : pages > 1 ? $"{_page + 1} / {pages}  ホイールで切替"
            : "";
        _hub.Cursor = Cursors.Hand;
    }

    // =====================================================================
    // 操作
    // =====================================================================

    private int PageCount => Math.Max(1, (_currentItems.Count + ItemsPerPage - 1) / ItemsPerPage);

    private void SelectCategory(Category cat)
    {
        if (_current?.Id == cat.Id)
        {
            GoHome();
            return;
        }

        bool wasHome = _current == null;
        _current = cat;
        _page = 0;
        _currentItems = _getSettings().Items
            .Where(i => i.Enabled && i.CategoryId == cat.Id)
            .OrderBy(i => i.Order)
            .ToList();

        BuildInner();
        if (wasHome) AnimateDisc(1.0);
        BuildOuter(animate: true);
        UpdateHub();
    }

    private void GoHome()
    {
        _current = null;
        _currentItems = new();
        BuildInner();
        _outerLayer.Children.Clear();
        AnimateDisc(DiscRadiusHome / DiscRadiusFull);
        UpdateHub();
    }

    private void RunItem(LaunchItem item)
    {
        var result = Launcher.Launch(item);
        if (result.Success) CloseMenu();
        else ShowMessage(result.Error ?? "起動に失敗しました");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_current != null) GoHome();
            else CloseMenu();
            e.Handled = true;
        }
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_current == null || PageCount <= 1) return;
        int step = e.Delta < 0 ? 1 : -1;
        _page = (_page + step + PageCount) % PageCount;
        BuildOuter(animate: true);
        UpdateHub();
        e.Handled = true;
    }

    private void ShowMessage(string text)
    {
        _messageText.Text = text;
        _message.ToolTip = text;
        _message.Visibility = Visibility.Visible;
        _messageTimer.Stop();
        _messageTimer.Start();
    }

    private void HideMessage()
    {
        _messageTimer.Stop();
        _message.Visibility = Visibility.Collapsed;
    }

    // =====================================================================
    // ヘルパー
    // =====================================================================

    /// <summary>角度は 0°=12時、時計回り。</summary>
    private static (double x, double y) Polar(double radius, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return (Center + radius * Math.Sin(rad), Center - radius * Math.Cos(rad));
    }

    private static Ellipse Ring(double radius)
    {
        var e = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Stroke = OrbitLine,
            StrokeThickness = 1,
            IsHitTestVisible = false,
        };
        Place(e, Center - radius, Center - radius);
        return e;
    }

    private static Border CreateNodeShell(double radius, Brush fill, Brush stroke)
    {
        var b = new Border
        {
            Width = radius * 2,
            Height = radius * 2,
            CornerRadius = new CornerRadius(radius),
            Background = fill,
            BorderBrush = stroke,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };
        b.MouseEnter += (_, _) => { if (fill == NodeFill) b.Background = NodeHover; };
        b.MouseLeave += (_, _) => b.Background = fill;
        return b;
    }

    /// <summary>押した要素の上で離したときだけ実行する（クリック確定方式）。</summary>
    private static void OnClick(FrameworkElement element, Action action)
    {
        element.MouseLeftButtonDown += (_, e) =>
        {
            element.CaptureMouse();
            e.Handled = true;
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (!element.IsMouseCaptured) return;
            element.ReleaseMouseCapture();
            var p = e.GetPosition(element);
            if (p.X >= 0 && p.Y >= 0 && p.X <= element.ActualWidth && p.Y <= element.ActualHeight)
                action();
            e.Handled = true;
        };
    }

    private void AnimateDisc(double target)
    {
        if (AnimationEnabled)
        {
            Animate(_discScale, ScaleTransform.ScaleXProperty, null, target);
            Animate(_discScale, ScaleTransform.ScaleYProperty, null, target);
        }
        else
        {
            SetNow(_discScale, ScaleTransform.ScaleXProperty, target);
            SetNow(_discScale, ScaleTransform.ScaleYProperty, target);
        }
    }

    private static void Animate(IAnimatable target, DependencyProperty dp, double? from, double to)
    {
        var anim = new DoubleAnimation
        {
            To = to,
            Duration = new Duration(AnimTime),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        if (from.HasValue) anim.From = from.Value;
        target.BeginAnimation(dp, anim);
    }

    /// <summary>アニメーションの保持値を外してから即時に値を設定する。</summary>
    private static void SetNow(DependencyObject target, DependencyProperty dp, double value)
    {
        ((IAnimatable)target).BeginAnimation(dp, null);
        target.SetValue(dp, value);
    }

    private static void Place(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
    }

    private static string GlyphFor(ItemType type) => type switch
    {
        ItemType.Url => "",
        ItemType.Folder => "",
        ItemType.File => "",
        _ => "",
    };

    private static SolidColorBrush? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static SolidColorBrush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
