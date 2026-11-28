using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskOrbis.Models;
using DeskOrbis.Native;
using DeskOrbis.Services;

namespace DeskOrbis.Views;

/// <summary>
/// 円形メニュー本体。中央ハブ・第1リング（カテゴリ8方向）・第2リング（項目）。
/// 寸法はすべて DIP。角度は 0°=12時、時計回り。
///
/// キーボード操作（進入方向を「アンカー」とする）:
///   アンカーと同じ向き → 次のリングへ進む
///   直角の向き         → リングを回転し、アンカー位置のアイコンを切り替える
///   反対の向き         → 1階層戻る
/// 回転はメニューを開くたびに初期配置へ戻す（マウス操作の位置記憶を崩さないため）。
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
    private const int RingSlots = 8;
    private const double SlotAngle = 360.0 / RingSlots;
    private const double AnimMs = 160;

    /// <summary>カテゴリ配置の優先順: 上→右→下→左→右上→右下→左下→左上。</summary>
    private static readonly int[] SlotPriority = { 0, 2, 4, 6, 1, 3, 5, 7 };

    // ---- 配色（ダーク基調） ----
    private static readonly SolidColorBrush DiscFill = MakeBrush("#F2171A20");
    private static readonly SolidColorBrush DiscStroke = MakeBrush("#30FFFFFF");
    private static readonly SolidColorBrush OrbitLine = MakeBrush("#22FFFFFF");
    private static readonly SolidColorBrush NodeFill = MakeBrush("#FF252931");
    private static readonly SolidColorBrush NodeStroke = MakeBrush("#38FFFFFF");
    private static readonly SolidColorBrush HoverFill = MakeBrush("#FF363D4C");
    private static readonly SolidColorBrush HoverStroke = MakeBrush("#80FFFFFF");
    private static readonly SolidColorBrush Accent = MakeBrush("#FF5AB0FF");
    private static readonly SolidColorBrush SelectedFill = MakeBrush("#FF1D3350");   // 展開中だがフォーカスは外周
    private static readonly SolidColorBrush FocusFill = MakeBrush("#FF2F6FDB");      // キーボード/操作の対象
    private static readonly SolidColorBrush FocusStroke = MakeBrush("#FFB8DCFF");
    private static readonly SolidColorBrush FocusRingStroke = MakeBrush("#B35AB0FF");
    private static readonly SolidColorBrush TextMain = MakeBrush("#FFE6EAF0");
    private static readonly SolidColorBrush TextDim = MakeBrush("#FF8C95A3");
    private static readonly SolidColorBrush TextOnFocus = MakeBrush("#FFFFFFFF");
    private static readonly SolidColorBrush ErrorFill = MakeBrush("#F03A1F22");
    private static readonly SolidColorBrush ErrorText = MakeBrush("#FFFFB4AB");
    private static readonly SolidColorBrush InfoFill = MakeBrush("#F0222A36");
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly DropShadowEffect FocusGlow = MakeGlow();

    private const double HoverScale = 1.06;
    private const double FocusScale = 1.12;
    private const double FocusRingGap = 5;

    private enum NodeState
    {
        Normal,
        Hover,
        Selected,   // カテゴリ展開中・フォーカスは外周の項目
        Focused,    // 現在の操作対象
    }

    private enum Level
    {
        Home,       // カテゴリ未選択
        Category,   // カテゴリ選択中（第2リング展開）
        Item,       // 第2リングの項目にキーボードフォーカス
    }

    private sealed class CategoryNode
    {
        public required Category Category { get; init; }
        public required int Slot { get; init; }
        public required Border Shell { get; init; }
        public required TextBlock Glyph { get; init; }
        public required TextBlock Label { get; init; }
        public NodeState? State { get; set; }
    }

    private sealed class ItemNode
    {
        public required LaunchItem Item { get; init; }
        public required int Index { get; init; }
        public required Border Shell { get; init; }
        public required Grid LabelHost { get; init; }     // 位置決め用（固定幅）
        public required Border LabelPill { get; init; }   // フォーカス時の背景
        public required TextBlock Label { get; init; }
        public required Brush BaseStroke { get; init; }
        public NodeState? State { get; set; }
    }

    /// <summary>回転用の簡易トゥイーン（イーズアウト）。</summary>
    private sealed class Tween
    {
        private readonly Action<double> _apply;
        private double _from;
        private double _startMs;

        public Tween(Action<double> apply) => _apply = apply;

        public bool Active { get; private set; }
        public double Target { get; private set; }

        public void Start(double from, double to, double nowMs)
        {
            _from = from;
            Target = to;
            _startMs = nowMs;
            Active = true;
        }

        public void Jump(double to)
        {
            Target = to;
            Active = false;
            _apply(to);
        }

        public void Update(double nowMs)
        {
            if (!Active) return;
            double t = Math.Min(1, (nowMs - _startMs) / AnimMs);
            double eased = 1 - Math.Pow(1 - t, 3);
            _apply(_from + (Target - _from) * eased);
            if (t >= 1) Active = false;
        }
    }

    private readonly Func<AppSettings> _getSettings;
    private readonly IconProvider _icons;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Tween _innerTween;
    private readonly Tween _outerTween;
    private bool _renderingHooked;

    private readonly Ellipse _disc = new();
    private readonly ScaleTransform _discScale = new(1, 1, DiscRadiusFull, DiscRadiusFull);
    private readonly ScaleTransform _rootScale = new(1, 1, Center, Center);
    private readonly Canvas _innerLayer = new();
    private readonly Canvas _outerLayer = new();
    private readonly Canvas _outerItems = new();
    private readonly Ellipse _outerRing;
    private readonly Ellipse _innerRing = Ring(InnerRadius);
    private readonly SearchPanel _search = new();
    private bool _searchActive;
    private readonly ScaleTransform _outerScale = new(1, 1, Center, Center);
    private readonly Ellipse _categoryFocusRing = FocusRing(CategoryRadius);
    private readonly Ellipse _itemFocusRing = FocusRing(ItemRadius);
    private readonly Border _hub = new();
    private readonly TextBlock _hubGlyph = new();
    private readonly TextBlock _hubTitle = new();
    private readonly TextBlock _hubSub = new();
    private readonly Border _message = new();
    private readonly TextBlock _messageText = new();
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _hoverTimer = new();

    private readonly List<CategoryNode> _categories = new();   // Slot 昇順（=時計回り）
    private readonly List<(int Slot, Ellipse Dot)> _emptySlots = new();
    private readonly List<ItemNode> _items = new();

    private CategoryNode? _selected;
    private Level _level;
    private double _innerRotation;   // 第1リングの回転角（表示中の値）
    private double _outerPos;        // 第2リングの位置（表示中の値、項目インデックス単位）
    private int _outerCenter;        // 第2リングの論理位置。アンカーにある項目 = _outerCenter mod n
    private Point? _lastMouse;
    private CategoryNode? _hoverCandidate;
    private bool _hubHover;   // 実際にマウスを動かして中央ハブに乗せているか
    private bool _allowClose;
    // 右クリックメニューや編集ダイアログの表示中は、非アクティブになっても閉じない。
    // メニューの Closed 通知はダイアログ表示後に遅れて届くことがあるため、フラグを分けて管理する。
    private bool _contextMenuOpen;
    private int _dialogDepth;
    private bool HoldOpen => _contextMenuOpen || _dialogDepth > 0;

    private readonly Func<AppSettings, string?> _applySettings;
    private readonly Func<bool> _canEdit;
    private readonly Action _openSettings;
    private readonly HistoryStore _history;

    /// <param name="applySettings">編集結果を保存・反映する。エラー時はメッセージを返す。</param>
    /// <param name="canEdit">メニューから編集してよいか（設定画面を開いている間は false）。</param>
    /// <param name="openSettings">設定画面を開く。</param>
    public OrbitWindow(Func<AppSettings> getSettings, IconProvider icons,
        Func<AppSettings, string?> applySettings, Func<bool> canEdit, Action openSettings, HistoryStore history)
    {
        _getSettings = getSettings;
        _icons = icons;
        _applySettings = applySettings;
        _canEdit = canEdit;
        _openSettings = openSettings;
        _history = history;
        _innerTween = new Tween(v => { _innerRotation = v; LayoutInner(); LayoutOuter(); });
        _outerTween = new Tween(v => { _outerPos = v; LayoutOuter(); });
        _outerRing = Ring(OuterRadius);
        InitializeComponent();

        Width = WindowSize;
        Height = WindowSize;
        BuildChrome();

        Deactivated += (_, _) => { if (!HoldOpen) CloseMenu(); };
        PreviewMouseRightButtonUp += OnPreviewMouseRightButtonUp;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseWheel += OnPreviewMouseWheel;
        PreviewMouseMove += OnPreviewMouseMove;
        PreviewTextInput += OnPreviewTextInput;
        _messageTimer.Tick += (_, _) => HideMessage();
        _hoverTimer.Tick += (_, _) => CommitHover();
    }

    private bool AnimationEnabled => _getSettings().Animation;

    private int FocusedIndex => _items.Count == 0 ? -1 : Mod(_outerCenter, _items.Count);

    // =====================================================================
    // 表示・非表示
    // =====================================================================

    public void Open()
    {
        ResetSearch();
        CancelHover();
        HideMessage();
        _selected = null;
        _level = Level.Home;
        _outerCenter = 0;
        _outerTween.Jump(0);
        _innerTween.Jump(0);

        BuildCategoryNodes(_getSettings());
        ClearItems();
        SetNow(_discScale, ScaleTransform.ScaleXProperty, DiscRadiusHome / DiscRadiusFull);
        SetNow(_discScale, ScaleTransform.ScaleYProperty, DiscRadiusHome / DiscRadiusFull);
        UpdateHub();

        SetNow(Root, OpacityProperty, 0);
        Show();
        // DPI の異なるモニターへ移動すると WPF がサイズを再計算するため、2回位置合わせする
        var monitor = MonitorAtCursor();
        var center = PositionOnMonitor(monitor);
        center = PositionOnMonitor(monitor);
        // マウスポインターを中央ハブへ移動
        NativeMethods.SetCursorPos(center.X, center.Y);

        Activate();
        NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Focus();
        _lastMouse = CursorInWindow();
        _hubHover = false; // 開いた直後はポインターを中央に移しただけなので、ホバー扱いしない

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
        if (!IsVisible || HoldOpen) return;
        CancelHover();
        HideMessage();
        ShowPointer();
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

    /// <summary>マウスポインターがあるモニター（複数モニター対応）。</summary>
    private static IntPtr MonitorAtCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        return NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>
    /// 指定モニターの作業領域（タスクバーを除く）の中央に表示する。
    /// 作業領域より大きい場合は内側に補正する。戻り値はメニュー中心の画面座標（物理ピクセル）。
    /// </summary>
    private NativeMethods.POINT PositionOnMonitor(IntPtr monitor)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();

        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        var work = info.rcWork;

        double scale = 1.0;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
            scale = dpiX / 96.0;

        int size = (int)Math.Round(WindowSize * scale);
        int x = (work.Left + work.Right) / 2 - size / 2;
        int y = (work.Top + work.Bottom) / 2 - size / 2;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size));

        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, size, size, NativeMethods.SWP_NOACTIVATE);
        return new NativeMethods.POINT { X = x + size / 2, Y = y + size / 2 };
    }

    private Point CursorInWindow()
    {
        NativeMethods.GetCursorPos(out var pt);
        return PointFromScreen(new Point(pt.X, pt.Y));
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

        Root.Children.Add(_innerRing);

        _outerLayer.RenderTransform = _outerScale;
        _outerLayer.Children.Add(_outerRing);
        _outerLayer.Children.Add(_outerItems);
        Root.Children.Add(_outerLayer);
        Root.Children.Add(_innerLayer);
        Root.Children.Add(_categoryFocusRing);
        _outerLayer.Children.Add(_itemFocusRing);

        // 中央ハブ
        _hubGlyph.FontFamily = IconFont;
        _hubGlyph.FontSize = 18;
        _hubGlyph.Foreground = TextMain;
        _hubGlyph.Margin = new Thickness(0, 0, 0, 2);
        _hubGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        _hubGlyph.Text = ""; // ホーム（マウスを乗せたときだけ表示）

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
        _hubSub.TextTrimming = TextTrimming.CharacterEllipsis;
        _hubSub.TextWrapping = TextWrapping.Wrap; // ホームの案内は2行
        _hubSub.MaxWidth = HubRadius * 2 - 18;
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
        _hub.MouseLeave += (_, _) =>
        {
            if (!_hubHover) return;
            _hubHover = false;
            UpdateHub();
        };
        OnClick(_hub, () =>
        {
            if (_selected != null) GoHome();
            else OpenSearch("");
        });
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
        // 検索パネル（円の中央。メッセージより下に重ねる）
        _search.Visibility = Visibility.Collapsed;
        _search.Initialize(_getSettings, item =>
            IconProvider.IsNetworkPath(item.Target)
                ? (_icons.TryGetCached(item, out var cached) ? cached : null) // ネットワーク上は待たせない
                : _icons.Get(item),
            RecentItems);
        _search.LaunchRequested += RunItem;
        _search.CloseRequested += CloseSearch;
        Place(_search, Center - 210, Center - 206);
        Root.Children.Add(_search);

        Root.Children.Add(_message);
    }

    /// <summary>第1リングのノードを作る。Slot が無効・重複のカテゴリは優先順で空きに置く。</summary>
    private void BuildCategoryNodes(AppSettings settings)
    {
        _innerLayer.Children.Clear();
        _categories.Clear();
        _emptySlots.Clear();

        var used = new HashSet<int>();
        var placed = new List<(Category Cat, int Slot)>();
        var pending = new List<Category>();

        foreach (var c in settings.Categories)
        {
            if (c.Slot is >= 0 and < RingSlots && used.Add(c.Slot)) placed.Add((c, c.Slot));
            else pending.Add(c);
        }
        foreach (var c in pending)
        {
            foreach (var s in SlotPriority)
            {
                if (used.Add(s))
                {
                    placed.Add((c, s));
                    break;
                }
            }
            // 9個目以降は表示しない
        }

        for (int slot = 0; slot < RingSlots; slot++)
        {
            if (used.Contains(slot)) continue;
            var dot = new Ellipse { Width = 6, Height = 6, Fill = NodeStroke, IsHitTestVisible = false };
            _emptySlots.Add((slot, dot));
            _innerLayer.Children.Add(dot);
        }

        foreach (var (cat, slot) in placed.OrderBy(p => p.Slot))
        {
            var node = CreateCategoryNode(cat, slot);
            _categories.Add(node);
            _innerLayer.Children.Add(node.Shell);
        }

        LayoutInner();
    }

    private CategoryNode CreateCategoryNode(Category cat, int slot)
    {
        var glyph = new TextBlock
        {
            Text = cat.Glyph,
            FontFamily = IconFont,
            FontSize = 19,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var label = new TextBlock
        {
            Text = cat.Name,
            FontSize = 10.5,
            Margin = new Thickness(0, 3, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = CategoryRadius * 2 - 8,
        };
        var shell = CreateShell(CategoryRadius);
        shell.Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { glyph, label } };

        var node = new CategoryNode { Category = cat, Slot = slot, Shell = shell, Glyph = glyph, Label = label };
        shell.MouseEnter += (_, _) => ApplyCategoryStyle(node);
        shell.MouseLeave += (_, _) => ApplyCategoryStyle(node);
        OnClick(shell, () =>
        {
            CancelHover();
            SelectCategory(node);
        });
        ApplyCategoryStyle(node);
        return node;
    }

    private void BuildItemNodes(Category cat)
    {
        _outerItems.Children.Clear();
        _items.Clear();
        _outerCenter = 0;
        _outerTween.Jump(0);

        var list = _getSettings().Items
            .Where(i => i.Enabled && i.CategoryId == cat.Id)
            .OrderBy(i => i.Order)
            .ToList();

        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var shell = CreateShell(ItemRadius);
            // ネットワーク上のパスは存在確認で待たされることがあるため、まずグリフを出して裏でアイコンを取得する
            ImageSource? icon;
            if (IconProvider.IsNetworkPath(item.Target) && !_icons.TryGetCached(item, out icon))
            {
                icon = null;
                _ = LoadIconLaterAsync(shell, item);
            }
            else
            {
                icon = _icons.Get(item);
            }
            shell.Child = icon != null ? IconImage(icon) : ItemGlyph(item.Type);
            shell.ToolTip = $"{item.Name}\n{item.Target}";

            var label = new TextBlock
            {
                Text = item.Name,
                FontSize = 11,
                Foreground = TextMain,
                MaxWidth = 104,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var pill = new Border
            {
                Child = label,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1, 7, 2),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var labelHost = new Grid { Width = 120, Children = { pill }, IsHitTestVisible = false };

            var node = new ItemNode
            {
                Item = item, Index = i, Shell = shell,
                LabelHost = labelHost, LabelPill = pill, Label = label,
                BaseStroke = ParseColor(item.Color) ?? NodeStroke,
            };
            shell.MouseEnter += (_, _) => ApplyItemStyle(node);
            shell.MouseLeave += (_, _) => ApplyItemStyle(node);
            OnClick(shell, () => RunItem(item));
            ApplyItemStyle(node);

            _items.Add(node);
            _outerItems.Children.Add(shell);
            _outerItems.Children.Add(labelHost);
        }

        _outerRing.Visibility = Visibility.Visible;
        LayoutOuter();
    }

    private void ClearItems()
    {
        _outerItems.Children.Clear();
        _items.Clear();
        _outerRing.Visibility = Visibility.Collapsed;
        _itemFocusRing.Visibility = Visibility.Collapsed;
    }

    // =====================================================================
    // 配置
    // =====================================================================

    private void LayoutInner()
    {
        foreach (var node in _categories)
        {
            var (x, y) = Polar(InnerRadius, node.Slot * SlotAngle + _innerRotation);
            Place(node.Shell, x - CategoryRadius, y - CategoryRadius);
            if (node == _selected) PlaceCentered(_categoryFocusRing, x, y);
        }
        foreach (var (slot, dot) in _emptySlots)
        {
            var (x, y) = Polar(InnerRadius, slot * SlotAngle + _innerRotation);
            Place(dot, x - 3, y - 3);
        }
    }

    /// <summary>
    /// 第2リングは選択カテゴリの方向（アンカー）を中心にしたカルーセル。
    /// アンカー位置に _outerPos 番目の項目、時計回りに次の項目が並ぶ。
    /// 端から押し出された項目はフェードして反対側から入る。
    /// </summary>
    private void LayoutOuter()
    {
        int n = _items.Count;
        if (_selected == null || n == 0) return;

        double anchor = _selected.Slot * SlotAngle + _innerRotation;
        int kMin = n >= RingSlots ? -(RingSlots / 2 - 1) : -((n - 1) / 2);
        int kMax = n >= RingSlots ? RingSlots / 2 : kMin + n - 1;
        double lo = kMin - 0.5;
        int focused = FocusedIndex;

        foreach (var node in _items)
        {
            double k = Mod(node.Index - _outerPos - lo, n) + lo;
            double outside = Math.Max(0, Math.Max(kMin - k, k - kMax));
            double opacity = n == RingSlots ? 1 : Math.Clamp(1 - 2 * outside, 0, 1);

            var (x, y) = Polar(OuterRadius, anchor + k * SlotAngle);
            Place(node.Shell, x - ItemRadius, y - ItemRadius);
            Place(node.LabelHost, x - 60, y + ItemRadius * FocusScale + 4);
            node.Shell.Opacity = opacity;
            node.LabelHost.Opacity = opacity;
            node.Shell.IsHitTestVisible = opacity > 0.5;

            if (node.Index == focused)
            {
                PlaceCentered(_itemFocusRing, x, y);
                _itemFocusRing.Opacity = opacity;
            }
        }
    }

    // =====================================================================
    // 状態遷移
    // =====================================================================

    private void SelectCategory(CategoryNode node)
    {
        _level = Level.Category;
        if (node == _selected)
        {
            RefreshFocus();
            return;
        }

        bool wasHome = _selected == null;
        var prev = _selected;
        _selected = node;
        if (prev != null) ApplyCategoryStyle(prev);
        ApplyCategoryStyle(node);

        BuildItemNodes(node.Category);
        if (wasHome) AnimateDisc(1.0);

        if (AnimationEnabled)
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
        RefreshFocus();
    }

    private void GoHome()
    {
        var prev = _selected;
        _selected = null;
        _level = Level.Home;
        if (prev != null) ApplyCategoryStyle(prev);
        ClearItems();
        AnimateDisc(DiscRadiusHome / DiscRadiusFull);
        RefreshFocus();
    }

    private static Image IconImage(ImageSource icon) => new()
    {
        Source = icon, Width = 28, Height = 28,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock ItemGlyph(ItemType type) => new()
    {
        Text = GlyphFor(type), FontFamily = IconFont, FontSize = 20, Foreground = TextMain,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private async Task LoadIconLaterAsync(Border shell, LaunchItem item)
    {
        var icon = await _icons.GetAsync(item);
        // 取得中にカテゴリが切り替わっていたら（リングから外れていたら）何もしない
        if (icon != null && shell.Parent != null) shell.Child = IconImage(icon);
    }

    private bool _launching;

    /// <summary>
    /// 起動。存在確認（ネットワーク上だと長く待つことがある）を含めて裏で行い、UI を止めない。
    /// 時間がかかっているときは「確認しています…」を表示する。
    /// </summary>
    private async void RunItem(LaunchItem item)
    {
        if (_launching) return;
        _launching = true;
        var slow = StartSlowNotice();
        try
        {
            var result = await Task.Run(() => Launcher.Launch(item));
            slow.Stop();
            if (result.Success)
            {
                if (_getSettings().HistoryEnabled) _history.Record(item.Id);
                CloseMenu();
            }
            else ShowMessage(result.Error ?? "起動に失敗しました");
        }
        finally
        {
            slow.Stop();
            _launching = false;
        }
    }

    /// <summary>300ms 以上かかったら「確認しています…」を表示するタイマー。</summary>
    private DispatcherTimer StartSlowNotice()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ShowMessage("確認しています…", isError: false);
        };
        timer.Start();
        return timer;
    }

    /// <summary>第1リングを回転し、隣のカテゴリをアンカー位置に持ってくる。</summary>
    private void RotateCategory(bool clockwise, double anchor)
    {
        int n = _categories.Count;
        if (n < 2 || _selected == null) return;

        int i = _categories.IndexOf(_selected);
        var next = _categories[Mod(i + (clockwise ? 1 : -1), n)];
        double angle = TargetAngle(next);
        double delta = clockwise ? -Mod(angle - anchor, 360) : Mod(anchor - angle, 360);

        RotateInnerBy(delta);
        SelectCategory(next);
    }

    /// <summary>第2リングを1つ回転。step=+1 で時計回り側の項目がアンカーへ来る。</summary>
    private void RotateOuter(int step)
    {
        if (_items.Count <= 1) return;
        _outerCenter += step;
        AnimateTween(_outerTween, _outerPos, _outerCenter);
        RefreshFocus();
    }

    private void RotateInnerBy(double delta)
    {
        if (Math.Abs(delta) < 0.001) return;
        AnimateTween(_innerTween, _innerRotation, _innerTween.Target + delta);
    }

    /// <summary>回転完了後の角度（アニメーション途中でも最終値で判断する）。</summary>
    private double TargetAngle(CategoryNode node) => Mod(node.Slot * SlotAngle + _innerTween.Target, 360);

    // =====================================================================
    // 入力: キーボード
    // =====================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 検索中のキー操作は検索パネルが扱う。検索欄にフォーカスが無いときも Esc で閉じられるようにする
        if (_searchActive)
        {
            if (!_search.IsQueryFocused)
            {
                if (e.Key == Key.Escape)
                {
                    CloseSearch();
                    e.Handled = true;
                }
                else
                {
                    _search.FocusQuery();
                }
            }
            return;
        }

        // Alt を押したままの場合は SystemKey に入る
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Up: HandleDirection(0); break;
            case Key.Right: HandleDirection(90); break;
            case Key.Down: HandleDirection(180); break;
            case Key.Left: HandleDirection(270); break;
            case Key.Enter: HandleEnter(); break;
            case Key.Escape: HandleEscape(); break;
            default: return;
        }
        e.Handled = true;
        if (IsVisible) HidePointer();
    }

    /// <summary>キーボード操作中はマウスポインターを隠す（このアプリのウィンドウ上のみ）。</summary>
    private static void HidePointer() => Mouse.OverrideCursor = Cursors.None;

    /// <summary>マウスを実際に動かしたとき、またはメニューを閉じたときに再表示する。</summary>
    private static void ShowPointer()
    {
        if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
    }

    private void HandleDirection(double dir)
    {
        if (_categories.Count == 0) return;
        CancelHover();

        // ホーム、またはマウスで斜め位置のカテゴリを選んでいる場合:
        // 押した方向に最も近いカテゴリを選び、その方向へ回転させる
        if (_selected == null || !IsCardinal(TargetAngle(_selected)))
        {
            var node = _categories
                .OrderBy(c => AngleDistance(TargetAngle(c), dir))
                .ThenBy(c => c == _selected ? 0 : 1)
                .First();
            RotateInnerBy(NormalizeSigned(dir - TargetAngle(node)));
            SelectCategory(node);
            return;
        }

        double anchor = TargetAngle(_selected);
        double rel = NormalizeSigned(dir - anchor);

        if (Math.Abs(rel) < 1)
        {
            // 同じ向き: 次のリングへ
            if (_level == Level.Category && _items.Count > 0)
            {
                _level = Level.Item;
                RefreshFocus();
            }
        }
        else if (Math.Abs(rel) > 179)
        {
            // 反対の向き: 戻る
            if (_level == Level.Item)
            {
                _level = Level.Category;
                RefreshFocus();
            }
            else
            {
                GoHome();
            }
        }
        else
        {
            // 直角の向き: 回転（rel>0 なら時計回り側の隣がアンカーへ来る）
            bool clockwise = rel > 0;
            if (_level == Level.Item) RotateOuter(clockwise ? 1 : -1);
            else RotateCategory(clockwise, anchor);
        }
    }

    private void HandleEnter()
    {
        if (_level == Level.Item && FocusedIndex >= 0)
        {
            RunItem(_items[FocusedIndex].Item);
        }
        else if (_level == Level.Category && _items.Count > 0)
        {
            _level = Level.Item;
            RefreshFocus();
        }
        else if (_level == Level.Home)
        {
            // ホームの Enter は「中央を押す」と同じ: 検索を空欄で開く（＝最近使った項目の一覧）
            OpenSearch("");
        }
    }

    private void HandleEscape()
    {
        switch (_level)
        {
            case Level.Item:
                _level = Level.Category;
                RefreshFocus();
                break;
            case Level.Category:
                GoHome();
                break;
            default:
                CloseMenu();
                break;
        }
    }

    // =====================================================================
    // 入力: マウス
    // =====================================================================

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_searchActive) return; // 検索結果の一覧をスクロールさせる
        if (_selected == null || _items.Count <= 1) return;
        RotateOuter(e.Delta < 0 ? 1 : -1);
        e.Handled = true;
    }

    /// <summary>
    /// ホバー展開。実際にマウスが動いたときだけ判定する
    /// （回転でアイコンが静止カーソルの下に来ても反応させない）。
    /// </summary>
    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_lastMouse is Point last && Math.Abs(p.X - last.X) < 0.5 && Math.Abs(p.Y - last.Y) < 0.5) return;
        _lastMouse = p;
        ShowPointer();
        if (_searchActive) return; // リングは隠れているのでホバー展開しない

        var rootPos = e.GetPosition(Root);
        double hx = rootPos.X - Center, hy = rootPos.Y - Center;
        bool overHub = hx * hx + hy * hy <= HubRadius * HubRadius;
        if (overHub != _hubHover)
        {
            _hubHover = overHub;
            UpdateHub();
        }

        var settings = _getSettings();
        if (!settings.HoverExpand) return;

        var node = CategoryAt(e.GetPosition(Root));
        if (node == null || node == _selected)
        {
            CancelHover();
            return;
        }
        if (node == _hoverCandidate) return;

        _hoverCandidate = node;
        _hoverTimer.Stop();
        if (settings.HoverDelayMs <= 0)
        {
            CommitHover();
            return;
        }
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(settings.HoverDelayMs);
        _hoverTimer.Start();
    }

    private void CommitHover()
    {
        _hoverTimer.Stop();
        var node = _hoverCandidate;
        _hoverCandidate = null;
        if (node == null || !IsVisible) return;
        if (CategoryAt(Mouse.GetPosition(Root)) != node) return;
        SelectCategory(node);
    }

    private void CancelHover()
    {
        _hoverTimer.Stop();
        _hoverCandidate = null;
    }

    private CategoryNode? CategoryAt(Point p)
    {
        foreach (var node in _categories)
        {
            var (x, y) = Polar(InnerRadius, node.Slot * SlotAngle + _innerRotation);
            double dx = p.X - x, dy = p.Y - y;
            if (dx * dx + dy * dy <= CategoryRadius * CategoryRadius) return node;
        }
        return null;
    }

    // =====================================================================
    // 検索（F10）
    // =====================================================================

    /// <summary>メニュー上で文字を打つと検索を始める（最初の文字を引き継ぐ）。</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!IsVisible || string.IsNullOrEmpty(e.Text)) return;
        char c = e.Text[0];
        if (char.IsControl(c)) return;

        if (_searchActive)
        {
            // 検索欄にフォーカスが移る前に打たれた文字は、検索欄へ引き継ぐ
            if (!_search.IsQueryFocused)
            {
                e.Handled = true;
                _search.AppendText(e.Text);
            }
            return;
        }

        if (char.IsWhiteSpace(c)) return;
        e.Handled = true;
        OpenSearch(e.Text);
    }

    private void OpenSearch(string initialText)
    {
        if (_searchActive) return;
        CancelHover();
        HideMessage();
        _searchActive = true;

        var prev = _selected;
        _selected = null;
        _level = Level.Home;
        if (prev != null) ApplyCategoryStyle(prev);
        ClearItems();

        SetRingsVisible(false);
        AnimateDisc(1.0);
        _search.Visibility = Visibility.Visible;
        if (AnimationEnabled) Animate(_search, OpacityProperty, 0, 1);
        else SetNow(_search, OpacityProperty, 1);
        _search.Start(initialText);
    }

    /// <summary>最近使った項目（新しい順）。削除・非表示にした項目と、カテゴリが無くなった項目は除く。</summary>
    private IReadOnlyList<RecentItem> RecentItems()
    {
        var settings = _getSettings();
        if (!settings.HistoryEnabled) return Array.Empty<RecentItem>();

        var items = settings.Items.Where(i => i.Enabled).ToDictionary(i => i.Id);
        var categories = settings.Categories.ToDictionary(c => c.Id);
        var list = new List<RecentItem>();
        foreach (var entry in _history.Entries)
        {
            if (!items.TryGetValue(entry.ItemId, out var item) ||
                !categories.TryGetValue(item.CategoryId, out var category)) continue;
            list.Add(new RecentItem(item, category, entry.LaunchedAt));
            if (list.Count >= MaxRecentShown) break;
        }
        return list;
    }

    private const int MaxRecentShown = 20;

    /// <summary>検索を閉じてホームに戻る。</summary>
    private void CloseSearch()
    {
        if (!_searchActive) return;
        ResetSearch();
        AnimateDisc(DiscRadiusHome / DiscRadiusFull);
        RefreshFocus();
        Focus();
        Keyboard.Focus(this);
    }

    /// <summary>アニメーションなしで検索を終える（メニューを開き直すときなど）。</summary>
    private void ResetSearch()
    {
        if (!_searchActive) return;
        _searchActive = false;
        _search.Visibility = Visibility.Collapsed;
        SetRingsVisible(true);
    }

    private void SetRingsVisible(bool visible)
    {
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        _innerLayer.Visibility = v;
        _innerRing.Visibility = v;
        _hub.Visibility = v;
        if (!visible) _categoryFocusRing.Visibility = Visibility.Collapsed;
    }

    // =====================================================================
    // 入力: 右クリック（その場で編集）
    // =====================================================================

    private void OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_searchActive) return;
        CancelHover();
        var p = e.GetPosition(Root);

        var item = ItemAt(p);
        if (item != null)
        {
            var it = item.Item;
            ShowContextMenu(
                ("", "起動", () => RunItem(it), true),
                ("", "編集...", () => EditItem(it), true),
                ("", "対象の場所を開く", () => OpenLocation(it), it.Type != ItemType.Url),
                null,
                ("", "削除...", () => DeleteItem(it), true));
            return;
        }

        var cat = CategoryAt(p);
        if (cat != null)
        {
            var c = cat.Category;
            ShowContextMenu(
                ("", $"「{c.Name}」に項目を追加...", () => AddItem(c.Id), true),
                ("", "カテゴリを編集...", () => EditCategory(c, cat.Slot), true),
                null,
                ("", "カテゴリを削除...", () => DeleteCategory(c), true));
            return;
        }

        int? emptySlot = EmptySlotAt(p);
        if (emptySlot != null)
        {
            int slot = emptySlot.Value;
            ShowContextMenu(("", $"{CategoryEditDialog.DirectionNames[slot]}にカテゴリを追加...", () => EditCategory(null, slot), true));
            return;
        }

        double dx = p.X - Center, dy = p.Y - Center;
        double r = Math.Sqrt(dx * dx + dy * dy);
        if (_selected != null && r > InnerRadius + CategoryRadius + 8 && r <= DiscRadiusFull)
        {
            var c = _selected.Category;
            ShowContextMenu(
                ("", $"「{c.Name}」に項目を追加...", () => AddItem(c.Id), true),
                null,
                ("", "設定を開く...", OpenSettingsFromMenu, true));
            return;
        }

        ShowContextMenu(("", "設定を開く...", OpenSettingsFromMenu, true));
    }

    /// <summary>右クリックメニューを表示する。null は区切り線。</summary>
    private void ShowContextMenu(params (string Glyph, string Header, Action Action, bool Enabled)?[] entries)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("OrbitContextMenu"),
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint,
            PlacementTarget = this,
        };
        var itemStyle = (Style)FindResource("OrbitMenuItem");
        var separatorStyle = (Style)FindResource("OrbitMenuSeparator");

        foreach (var entry in entries)
        {
            if (entry == null)
            {
                menu.Items.Add(new Separator { Style = separatorStyle });
                continue;
            }
            var (glyph, header, action, enabled) = entry.Value;
            var mi = new MenuItem { Header = header, Tag = glyph, Style = itemStyle, IsEnabled = enabled };
            // メニューが閉じてから実行する（ダイアログを開く処理があるため）
            mi.Click += (_, _) => Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
            menu.Items.Add(mi);
        }

        _contextMenuOpen = true;
        menu.Closed += (_, _) =>
        {
            _contextMenuOpen = false;
            // メニュー表示中に他のアプリへ移っていたら閉じる。
            // 選んだ操作（Background 優先度で実行）より後に判定する。ダイアログ表示中は HoldOpen で閉じない。
            Dispatcher.BeginInvoke(() => { if (!HoldOpen && !IsActive) CloseMenu(); }, DispatcherPriority.ApplicationIdle);
        };
        menu.IsOpen = true;
    }

    private ItemNode? ItemAt(Point p)
    {
        foreach (var node in _items)
        {
            if (!node.Shell.IsHitTestVisible) continue;
            double x = Canvas.GetLeft(node.Shell) + ItemRadius;
            double y = Canvas.GetTop(node.Shell) + ItemRadius;
            double dx = p.X - x, dy = p.Y - y;
            if (dx * dx + dy * dy <= ItemRadius * ItemRadius * 1.3) return node;
        }
        return null;
    }

    private int? EmptySlotAt(Point p)
    {
        foreach (var (slot, _) in _emptySlots)
        {
            var (x, y) = Polar(InnerRadius, slot * SlotAngle + _innerRotation);
            double dx = p.X - x, dy = p.Y - y;
            if (dx * dx + dy * dy <= CategoryRadius * CategoryRadius) return slot;
        }
        return null;
    }

    /// <summary>ダイアログ表示中はメニューを閉じずに残す。</summary>
    private T WithDialog<T>(Func<T> show)
    {
        _dialogDepth++;
        try
        {
            return show();
        }
        finally
        {
            _dialogDepth--;
            if (IsVisible)
            {
                Activate();
                Focus();
            }
        }
    }

    private bool EnsureEditable()
    {
        if (_canEdit()) return true;
        ShowMessage("設定画面を開いている間は、メニューからは編集できません。");
        return false;
    }

    /// <summary>設定の複製を編集して保存し、表示を作り直す。</summary>
    private void ApplyEdit(Action<AppSettings> mutate, string? showCategoryId)
    {
        var next = SettingsStore.Clone(_getSettings());
        mutate(next);
        var error = _applySettings(next);
        if (error != null)
        {
            ShowMessage(error);
            return;
        }
        RebuildAfterEdit(showCategoryId);
    }

    private void RebuildAfterEdit(string? categoryId)
    {
        var prev = _selected;
        _selected = null;
        BuildCategoryNodes(_getSettings());
        ClearItems();

        var node = categoryId == null ? null : _categories.FirstOrDefault(c => c.Category.Id == categoryId);
        if (node != null)
        {
            SelectCategory(node);
        }
        else
        {
            if (prev != null) AnimateDisc(DiscRadiusHome / DiscRadiusFull);
            _level = Level.Home;
            RefreshFocus();
        }
    }

    private List<Category> CurrentCategories() => _getSettings().Categories.OrderBy(c => c.Slot).ToList();

    private void AddItem(string categoryId)
    {
        if (!EnsureEditable()) return;
        var dlg = new ItemEditDialog(null, CurrentCategories(), categoryId) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var item = dlg.Result;
        item.Id = Guid.NewGuid().ToString("N");
        ApplyEdit(s =>
        {
            item.Order = s.Items.Where(i => i.CategoryId == item.CategoryId).Select(i => i.Order + 1).DefaultIfEmpty(0).Max();
            s.Items.Add(item);
        }, item.CategoryId);
    }

    private void EditItem(LaunchItem item)
    {
        if (!EnsureEditable()) return;
        var dlg = new ItemEditDialog(item, CurrentCategories(), item.CategoryId) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var edited = dlg.Result;
        ApplyEdit(s =>
        {
            int index = s.Items.FindIndex(i => i.Id == item.Id);
            if (index < 0) return;
            if (edited.CategoryId != item.CategoryId)
                edited.Order = s.Items.Where(i => i.CategoryId == edited.CategoryId).Select(i => i.Order + 1).DefaultIfEmpty(0).Max();
            s.Items[index] = edited;
        }, edited.CategoryId);
    }

    private void DeleteItem(LaunchItem item)
    {
        if (!EnsureEditable()) return;
        var answer = WithDialog(() => MessageBox.Show(this,
            $"「{item.Name}」を削除しますか？\n（登録先のファイルやフォルダ自体は削除されません）",
            "項目の削除", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No));
        if (answer != MessageBoxResult.Yes) return;

        ApplyEdit(s => s.Items.RemoveAll(i => i.Id == item.Id), item.CategoryId);
    }

    private void EditCategory(Category? existing, int slot)
    {
        if (!EnsureEditable()) return;
        var dlg = new CategoryEditDialog(existing, slot) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var id = existing?.Id ?? Guid.NewGuid().ToString("N");
        ApplyEdit(s =>
        {
            var cat = s.Categories.FirstOrDefault(c => c.Id == id);
            if (cat == null)
            {
                cat = new Category { Id = id, Slot = slot };
                s.Categories.Add(cat);
            }
            cat.Name = dlg.CategoryName;
            cat.Glyph = dlg.Glyph;
        }, id);
    }

    private void DeleteCategory(Category category)
    {
        if (!EnsureEditable()) return;
        int count = _getSettings().Items.Count(i => i.CategoryId == category.Id);
        var message = count > 0
            ? $"カテゴリ「{category.Name}」を削除しますか？\n登録されている項目 {count} 件も削除されます。\n（登録先のファイルやフォルダ自体は削除されません）"
            : $"カテゴリ「{category.Name}」を削除しますか？";
        var answer = WithDialog(() => MessageBox.Show(this, message, "カテゴリの削除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No));
        if (answer != MessageBoxResult.Yes) return;

        ApplyEdit(s =>
        {
            s.Categories.RemoveAll(c => c.Id == category.Id);
            s.Items.RemoveAll(i => i.CategoryId == category.Id);
        }, null);
    }

    /// <summary>エクスプローラーで対象を選択した状態で開く。</summary>
    private async void OpenLocation(LaunchItem item)
    {
        var target = Environment.ExpandEnvironmentVariables(item.Target.Trim());
        // 存在確認はネットワーク上だと長く待つことがあるため裏で行う
        var slow = StartSlowNotice();
        string? path = await Task.Run(() => item.Type == ItemType.Folder
            ? (System.IO.Directory.Exists(target) ? target.TrimEnd('\\') : null)
            : IconProvider.ResolvePath(target));
        slow.Stop();

        if (path == null)
        {
            ShowMessage($"場所が見つかりません: {target}");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = false,
            })?.Dispose();
            CloseMenu();
        }
        catch (Exception ex)
        {
            ShowMessage($"場所を開けませんでした: {ex.Message}");
        }
    }

    private void OpenSettingsFromMenu()
    {
        CloseMenu();
        _openSettings();
    }

    // =====================================================================
    // 表示更新
    // =====================================================================

    /// <summary>
    /// 操作対象（フォーカス）は常に1つだけ強調する。
    /// カテゴリ選択中はカテゴリ、外周に入ったら項目がフォーカスで、カテゴリは「選択中」の控えめな表示に下がる。
    /// </summary>
    private void RefreshFocus()
    {
        foreach (var node in _categories) ApplyCategoryStyle(node);
        foreach (var node in _items) ApplyItemStyle(node);
        _categoryFocusRing.Visibility = _selected != null && _level == Level.Category ? Visibility.Visible : Visibility.Collapsed;
        _itemFocusRing.Visibility = _level == Level.Item && FocusedIndex >= 0 ? Visibility.Visible : Visibility.Collapsed;
        LayoutInner();
        LayoutOuter();
        UpdateHub();
    }

    private void ApplyCategoryStyle(CategoryNode node)
    {
        var state = node == _selected
            ? (_level == Level.Item ? NodeState.Selected : NodeState.Focused)
            : node.Shell.IsMouseOver ? NodeState.Hover : NodeState.Normal;

        ApplyShellState(node.Shell, state, NodeStroke, node.State);
        node.State = state;
        node.Glyph.Foreground = state switch
        {
            NodeState.Focused => TextOnFocus,
            NodeState.Selected => Accent,
            _ => TextMain,
        };
        node.Label.Foreground = state switch
        {
            NodeState.Focused => TextOnFocus,
            NodeState.Selected => Accent,
            _ => TextDim,
        };
    }

    private void ApplyItemStyle(ItemNode node)
    {
        bool focused = _level == Level.Item && node.Index == FocusedIndex;
        var state = focused ? NodeState.Focused : node.Shell.IsMouseOver ? NodeState.Hover : NodeState.Normal;

        ApplyShellState(node.Shell, state, node.BaseStroke, node.State);
        node.State = state;
        node.LabelPill.Background = focused ? FocusFill : null;
        node.Label.Foreground = focused ? TextOnFocus : TextMain;
        node.Label.FontWeight = focused ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void ApplyShellState(Border shell, NodeState state, Brush baseStroke, NodeState? previous)
    {
        shell.Background = state switch
        {
            NodeState.Hover => HoverFill,
            NodeState.Selected => SelectedFill,
            NodeState.Focused => FocusFill,
            _ => NodeFill,
        };
        shell.BorderBrush = state switch
        {
            NodeState.Hover => HoverStroke,
            NodeState.Selected => Accent,
            NodeState.Focused => FocusStroke,
            _ => baseStroke,
        };
        shell.BorderThickness = new Thickness(state is NodeState.Selected or NodeState.Focused ? 1.5 : 1);
        shell.Effect = state == NodeState.Focused ? FocusGlow : null;

        if (previous == state) return; // 同じ状態ならアニメーションを再開しない
        double scale = state switch
        {
            NodeState.Hover => HoverScale,
            NodeState.Focused => FocusScale,
            _ => 1.0,
        };
        var st = (ScaleTransform)shell.RenderTransform;
        if (AnimationEnabled)
        {
            Animate(st, ScaleTransform.ScaleXProperty, null, scale);
            Animate(st, ScaleTransform.ScaleYProperty, null, scale);
        }
        else
        {
            SetNow(st, ScaleTransform.ScaleXProperty, scale);
            SetNow(st, ScaleTransform.ScaleYProperty, scale);
        }
    }

    /// <summary>
    /// 中央ハブ。通常は名前だけを表示し、マウスを乗せたときだけクリックでできること
    /// （ホームでは「検索」、カテゴリ選択中は「ホームへ」）を示す。
    /// </summary>
    private void UpdateHub()
    {
        _hub.Cursor = Cursors.Hand;
        if (_selected == null)
        {
            if (_hubHover)
            {
                _hub.Background = HoverFill;
                _hubGlyph.Text = ""; // 検索
                _hubGlyph.Visibility = Visibility.Visible;
                _hubTitle.Text = "検索";
                _hubSub.Text = "";
                return;
            }
            _hubGlyph.Visibility = Visibility.Collapsed;
            _hubTitle.Text = "Desk-Orbis";
            _hubSub.Text = "文字入力で検索\nEnter で履歴";
            _hub.Background = NodeFill;
            return;
        }

        if (_hubHover)
        {
            _hub.Background = HoverFill;
            _hubGlyph.Text = ""; // ホーム
            _hubGlyph.Visibility = Visibility.Visible;
            _hubTitle.Text = "ホームへ";
            _hubSub.Text = "";
            return;
        }

        _hub.Background = NodeFill;
        _hubGlyph.Visibility = Visibility.Collapsed;
        _hubTitle.Text = _selected.Category.Name;
        int n = _items.Count;
        _hubSub.Text = n == 0 ? "項目がありません"
            : _level == Level.Item ? _items[FocusedIndex].Item.Name
            : n > RingSlots ? $"{FocusedIndex + 1} / {n}"
            : "";
    }

    private void ShowMessage(string text, bool isError = true)
    {
        _messageText.Foreground = isError ? ErrorText : TextMain;
        _message.Background = isError ? ErrorFill : InfoFill;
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
    // アニメーション
    // =====================================================================

    private void AnimateTween(Tween tween, double current, double target)
    {
        if (!AnimationEnabled)
        {
            tween.Jump(target);
            return;
        }
        tween.Start(current, target, _clock.Elapsed.TotalMilliseconds);
        if (!_renderingHooked)
        {
            CompositionTarget.Rendering += OnRendering;
            _renderingHooked = true;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        _innerTween.Update(now);
        _outerTween.Update(now);
        if (!_innerTween.Active && !_outerTween.Active)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderingHooked = false;
        }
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
            Duration = new Duration(TimeSpan.FromMilliseconds(AnimMs)),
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

    // =====================================================================
    // ヘルパー
    // =====================================================================

    private static (double x, double y) Polar(double radius, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return (Center + radius * Math.Sin(rad), Center - radius * Math.Cos(rad));
    }

    private static double Mod(double a, double m) => ((a % m) + m) % m;

    private static int Mod(int a, int m) => ((a % m) + m) % m;

    /// <summary>(-180, 180] に正規化。</summary>
    private static double NormalizeSigned(double a)
    {
        a = Mod(a, 360);
        return a > 180 ? a - 360 : a;
    }

    private static double AngleDistance(double a, double b) => Math.Abs(NormalizeSigned(a - b));

    private static bool IsCardinal(double a) => Math.Abs(NormalizeSigned(Math.Round(a / 90) * 90 - a)) < 0.5;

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

    private static Border CreateShell(double radius) => new()
    {
        Width = radius * 2,
        Height = radius * 2,
        CornerRadius = new CornerRadius(radius),
        Background = NodeFill,
        BorderBrush = NodeStroke,
        BorderThickness = new Thickness(1),
        Cursor = Cursors.Hand,
        RenderTransformOrigin = new Point(0.5, 0.5),
        RenderTransform = new ScaleTransform(1, 1),
    };

    /// <summary>フォーカス中のノードを囲むリング（拡大後のサイズ＋すき間）。</summary>
    private static Ellipse FocusRing(double nodeRadius)
    {
        double r = nodeRadius * FocusScale + FocusRingGap;
        return new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Stroke = FocusRingStroke,
            StrokeThickness = 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
    }

    private static void PlaceCentered(FrameworkElement element, double x, double y) =>
        Place(element, x - element.Width / 2, y - element.Height / 2);

    private static DropShadowEffect MakeGlow()
    {
        var glow = new DropShadowEffect
        {
            Color = Color.FromRgb(0x4D, 0xA3, 0xFF),
            BlurRadius = 24,
            ShadowDepth = 0,
            Opacity = 0.9,
        };
        glow.Freeze();
        return glow;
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
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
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
