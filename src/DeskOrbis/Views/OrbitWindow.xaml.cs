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
using Container = DeskOrbis.Models.Container;
using DeskOrbis.Localization;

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
    private const double TransitionMs = 250;   // 階層を移るときの動き（目で追える長さ）
    private const double DimOpacity = 0.42;    // 選んでいない項目の明るさ
    private const double TrailTop = 16;        // 軌跡バーの位置（円の上部）

    /// <summary>カテゴリ配置の優先順: 上→右→下→左→右上→右下→左下→左上。</summary>
    private static readonly int[] SlotPriority = { 0, 2, 4, 6, 1, 3, 5, 7 };

    // ---- 配色（ダーク／ライトは Palette で切り替える。ブラシは共有で、色だけが変わる） ----
    private static SolidColorBrush DiscStroke => Palette.DiscStroke;
    private static SolidColorBrush OrbitLine => Palette.OrbitLine;
    private static SolidColorBrush NodeFill => Palette.NodeFill;
    private static SolidColorBrush NodeStroke => Palette.NodeStroke;
    private static SolidColorBrush HoverFill => Palette.HoverFill;
    private static SolidColorBrush HoverStroke => Palette.HoverStroke;
    private static SolidColorBrush Accent => Palette.Accent;
    private static SolidColorBrush SelectedFill => Palette.SelectedFill;
    private static SolidColorBrush FocusFill => Palette.FocusFill;
    private static SolidColorBrush FocusStroke => Palette.FocusStroke;
    private static SolidColorBrush FocusRingStroke => Palette.FocusRingStroke;
    private static SolidColorBrush TextMain => Palette.TextMain;
    private static SolidColorBrush TextDim => Palette.TextDim;
    private static SolidColorBrush TextOnFocus => Palette.TextOnFocus;
    private static SolidColorBrush ErrorFill => Palette.ErrorFill;
    private static SolidColorBrush ErrorText => Palette.ErrorText;
    private static SolidColorBrush InfoFill => Palette.InfoFill;
    private static SolidColorBrush GroupStroke => Palette.GroupStroke;
    private static SolidColorBrush SpokeStroke => Palette.SpokeStroke;
    private static SolidColorBrush SpokeFlowStroke => Palette.SpokeFlowStroke;
    private static SolidColorBrush TrailFill => Palette.TrailFill;
    private const double SpokeDashPeriod = 5;      // 粒の間隔（線の太さの倍数）
    private const double SpokeFlowMs = 450;        // 粒が1間隔ぶん進む時間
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
        /// <summary>カテゴリで指定した色（無ければ null）。枠・塗りに使う。</summary>
        public Color? Tint { get; init; }
    }

    private sealed class ItemNode
    {
        /// <summary>リングに置かれている項目そのもの（グループ・リンクを含む）。</summary>
        public required LaunchItem Item { get; init; }
        /// <summary>起動する項目（リンクは参照先）。グループは null。</summary>
        public LaunchItem? Resolved { get; init; }
        public required string DisplayName { get; init; }
        public bool IsGroup => Item.Type == ItemType.Group;
        /// <summary>中に入れるか（グループ、または中身をリングに並べるフォルダ）。マウスを乗せる・進むと中へ。</summary>
        public bool CanEnter { get; init; }
        public required int Index { get; init; }
        public required Border Shell { get; init; }
        public required Grid LabelHost { get; init; }     // 位置決め用（固定幅）
        public required Border LabelPill { get; init; }   // フォーカス時の背景
        public required TextBlock Label { get; init; }
        public required Brush BaseStroke { get; init; }
        /// <summary>項目・グループで指定した色（無ければ null）。枠・塗りに使う。</summary>
        public Color? Tint { get; init; }
        public NodeState? State { get; set; }
        /// <summary>カルーセルの端でのフェード（配置で決まる）。</summary>
        public double BaseOpacity { get; set; } = 1;
        /// <summary>選んでいない項目を暗くする係数（1 = 通常）。</summary>
        public double Dim { get; set; } = 1;
        /// <summary>ドラッグ中の並べ替えの見本: リング上でずらしている段数（表示中の値と、向かう先）。</summary>
        public double DragShift { get; set; }
        public double DragShiftTarget { get; set; }
    }

    /// <summary>回転用の簡易トゥイーン（イーズアウト）。</summary>
    private sealed class Tween
    {
        private readonly Action<double> _apply;
        private double _from;
        private double _startMs;
        private double _durationMs = AnimMs;

        public Tween(Action<double> apply) => _apply = apply;

        public bool Active { get; private set; }
        public double Target { get; private set; }

        public void Start(double from, double to, double nowMs, double durationMs = AnimMs)
        {
            _durationMs = durationMs;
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
            double t = Math.Min(1, (nowMs - _startMs) / _durationMs);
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
    private readonly Tween _innerItemsTween;   // 階層表示中の内側リングの回転
    private readonly Tween _groupAnchorTween;  // 階層表示中の内側リングの基準角

    // ---- 階層を移るときの動き（案C） ----
    private enum Transition { None, Enter, Back }
    private Transition _transition;
    private double _transProgress = 1;          // 0 → 1（イーズアウト済み）
    private readonly Tween _transTween;
    private Point _spawnOrigin;                  // 深く入るとき、外周の中身が広がり始める位置
    private readonly Canvas _ghostLayer = new(); // 消えていく階層を一時的に表示する
    private readonly ScaleTransform _ghostScale = new(1, 1, 0, 0);
    private int _ghostGeneration;
    private readonly ScaleTransform _innerLayerScale = new(1, 1, 0, 0);

    // ---- つながりの線と軌跡（案B） ----
    private readonly Canvas _spoke = new();          // つながりの線（下地＋流れる粒）
    private readonly Line _spokeBase = new();
    private readonly Line _spokeFlow = new();
    private readonly Border _trail = new();
    private readonly StackPanel _trailItems = new() { Orientation = Orientation.Horizontal };
    private bool _renderingHooked;

    private readonly Ellipse _disc = new();

    // ---- 星のきらめき（円を宇宙に見立てた演出） ----
    private readonly Canvas _starLayer = new();
    private readonly List<(UIElement Element, double BaseOpacity, DoubleAnimation Twinkle, ScaleTransform? Glint, DoubleAnimation? GlintScale)> _stars = new();
    private bool _starsRunning;
    private const int StarCount = 80;
    private const int GlintCount = 5;
    private readonly ScaleTransform _discScale = new(1, 1, DiscRadiusFull, DiscRadiusFull);
    private readonly ScaleTransform _rootScale = new(1, 1, Center, Center);
    private readonly Canvas _innerLayer = new();
    private readonly Canvas _outerLayer = new();
    private readonly Canvas _outerItems = new();
    private readonly TextBlock _outerMore = new(); // 9個以上のときの切れ目の「…」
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
    private bool HoldOpen => _contextMenuOpen || _dialogDepth > 0 || _effectPlaying;

    /// <summary>メニューで編集中か（右クリックメニュー・編集画面を表示中）。</summary>
    public bool IsBusy => _contextMenuOpen || _dialogDepth > 0;

    private readonly Func<AppSettings, string?> _applySettings;
    private readonly Func<bool> _canEdit;
    private readonly Action _openSettings;
    private readonly HistoryStore _history;
    private readonly AppCatalog _apps;
    private readonly RunningApps _running = new();
    private static SolidColorBrush RunningDot => Palette.RunningDot;
    /// <summary>メニューが閉じているときの知らせ（通知領域の通知）。</summary>
    private readonly Action<string> _notify;
    private const int MaxAppResults = 20;

    /// <param name="applySettings">編集結果を保存・反映する。エラー時はメッセージを返す。</param>
    /// <param name="canEdit">メニューから編集してよいか（設定画面を開いている間は false）。</param>
    /// <param name="openSettings">設定画面を開く。</param>
    public OrbitWindow(Func<AppSettings> getSettings, IconProvider icons,
        Func<AppSettings, string?> applySettings, Func<bool> canEdit, Action openSettings, HistoryStore history, AppCatalog apps,
        Action<string> notify)
    {
        _apps = apps;
        _notify = notify;
        // 一覧を読み込み終えたら、表示中の検索結果に反映する
        _apps.Updated += () => Dispatcher.BeginInvoke(() => { if (_searchActive) _search.RefreshResults(); });
        _getSettings = getSettings;
        _icons = icons;
        _applySettings = applySettings;
        _canEdit = canEdit;
        _openSettings = openSettings;
        _history = history;
        _innerTween = new Tween(v => { _innerRotation = v; LayoutInner(); LayoutOuter(); });
        _outerTween = new Tween(v => { _outerPos = v; LayoutOuter(); });
        _innerItemsTween = new Tween(v => { _innerItemsPos = v; LayoutInnerItems(); LayoutOuter(); });
        _groupAnchorTween = new Tween(v => { _groupAnchor = v; LayoutInnerItems(); LayoutOuter(); });
        _transTween = new Tween(v => { _transProgress = v; LayoutInnerItems(); LayoutOuter(); });
        _outerRing = Ring(OuterRadius);
        InitializeComponent();
        L.ApplyFont(this); // 日本語以外では欧文の字体を先に（パスの「\」が「¥」に見えないように）

        Width = WindowSize;
        Height = WindowSize;
        BuildChrome();

        Deactivated += (_, _) => { if (!HoldOpen) CloseMenu(); };
        // Alt+Space で開くと、Space はホットキーとして消費され、このウィンドウには「Alt を離した」だけが届く。
        // Windows はそれを Alt の単独押しとみなしてシステムメニューの操作中（SC_KEYMENU）に入り、
        // キー操作が効かなくなる（↓ でシステムメニューが開く）。メニューにはメニューバーもシステムメニューも要らないので受け付けない
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(BlockKeyMenu);
        PreviewMouseRightButtonUp += OnPreviewMouseRightButtonUp;
        PreviewKeyDown += OnPreviewKeyDown;
        // 右クリックメニューのキー（アプリケーションキー・Shift+F10）は離したときに開くため、そちらも止める
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key is Key.LeftCtrl or Key.RightCtrl) UpdateNumberBadges();
            if (_searchActive) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Apps || (key == Key.F10 && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) e.Handled = true;
        };
        PreviewMouseWheel += OnPreviewMouseWheel;
        PreviewMouseMove += OnPreviewMouseMove;
        PreviewTextInput += OnPreviewTextInput;
        _messageTimer.Tick += (_, _) => HideMessage();
        _hoverTimer.Tick += (_, _) => CommitHover();
    }

    private static IntPtr BlockKeyMenu(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_KEYMENU = 0xF100;
        if (msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_KEYMENU) handled = true;
        return IntPtr.Zero;
    }

    private bool AnimationEnabled => _getSettings().Animation;

    private int FocusedIndex => _items.Count == 0 ? -1 : Mod(_outerCenter, _items.Count);

    // =====================================================================
    // 表示・非表示
    // =====================================================================

    /// <summary>メニューを表示しているか（閉じる途中の、透明になって隠れるのを待っている間は含まない）。</summary>
    public bool IsOpen => IsVisible && !_hidePending;

    public void Open()
    {
        FolderBrowser.ClearCache();
        _browsableCache.Clear();
        if (_getSettings().SwitchToRunning) _running.Refresh();
        else _running.Clear();
        // 直前に使っていたアプリの日本語入力の状態（画面中央の「A」「あ」が出ないよう引き継ぐ）
        var ime = IsOpen ? null : CaptureForegroundIme();
        // 定型文の貼り付け先（メニューを開く直前に使っていたアプリ）
        // 閉じる途中（透明にして隠すまで）に開き直したときは前面がまだメニュー自身なので、前の貼り付け先を使う
        if (!IsOpen && NativeMethods.GetForegroundWindow() is var fg && fg != new WindowInteropHelper(this).Handle) _pasteTarget = fg;
        CancelPendingHide();
        _openGeneration++;
        _launching = false;
        CancelDrag();
        ClearFx();
        _effectPlaying = false;
        ResetSearch();
        ResetWindows();
        EndTransition();
        CancelHover();
        HideMessage();
        _selected = null;
        _level = Level.Home;
        ResetGroupMode();
        _outerCenter = 0;
        _outerTween.Jump(0);
        _innerTween.Jump(0);

        Palette.Apply(_getSettings());
        BuildCategoryNodes(_getSettings());
        ClearItems();
        _categoryFocusRing.Visibility = Visibility.Collapsed;
        _categoryPlanet.Visibility = Visibility.Collapsed;
        BuildHomeNodes();
        _homeLayer.Visibility = Visibility.Collapsed;
        UpdateHomeLayer();
        SetNow(_discScale, ScaleTransform.ScaleXProperty, HomeDiscScale);
        SetNow(_discScale, ScaleTransform.ScaleYProperty, HomeDiscScale);
        MovePanelWithDisc(HomeDiscScale, animate: false);
        _hintKey = "";
        UpdateHub();

        UpdatePanelWidth(); // 一覧の幅（ウィンドウの幅に関わるので、大きさを決める前に）
        ApplyMenuScale();
        SetNow(Root, OpacityProperty, 0);
        Root.IsHitTestVisible = true;
        Show();
        EnsurePlanetAnimation(); // 表示してから惑星を動かす（閉じている間は止めている）
        // DPI の異なるモニターへ移動すると WPF がサイズを再計算するため、2回位置合わせする
        var monitor = MonitorAtCursor();
        var center = PositionOnMonitor(monitor);
        center = PositionOnMonitor(monitor);
        // マウスポインターを中央ハブへ移動
        NativeMethods.SetCursorPos(center.X, center.Y);

        ApplyIme(ime);
        Activate();
        var self = new WindowInteropHelper(this).Handle;
        // 前面に出るのを Windows に断られたら（Alt を長めに押していたときなど）、すぐに取り直す
        if (!NativeMethods.SetForegroundWindow(self) || NativeMethods.GetForegroundWindow() != self)
            NativeMethods.ForceForeground(self);
        Focus();
        FocusForTyping();
        _ = KeepForegroundAsync(_openGeneration);
        _lastMouse = CursorInWindow();
        _hubHover = false; // 開いた直後はポインターを中央に移しただけなので、ホバー扱いしない
        HidePointer();     // 同じ理由で、マウスを動かすまでポインターは隠しておく（ホットキーで開いてキー操作を続けるとき邪魔にならないように）
        _openedAt = DateTime.UtcNow;
        _ = HidePointerAfterShownAsync(_openGeneration);

        StartSpokeFlow();
        ApplyAppearance();
        UiSounds.PlayOpen(_getSettings());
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
        if (!IsOpen || HoldOpen) return;
        CancelDrag();
        CancelHover();
        HideMessage();
        HideNameOverlay();
        HideNumberBadges();
        ShowPointer();
        StopSpokeFlow();
        StopStars();
        StopPlanetAnimation(); // 隠れている間は動かさない（CPU を使い続けないように）
        HideAfterTransparentFrame();
    }

    // ---- 閉じ方 ----
    // 背景を透明にできるウィンドウは、隠したときの最後の画面を覚えていて、次に表示した瞬間（新しい画面を描くまでの間）
    // それを映してしまう。そのままだと、開くたびに前回閉じたときのメニューが一瞬濃く映ってちらつく。
    // そこで閉じるときは、先に中身を透明にし、透明な画面が描かれてから隠す（次に開いた瞬間に映るのは透明な画面になる）。
    private bool _hidePending;
    private int _hideFrames;
    private const int HideAfterFrames = 3;

    private void HideAfterTransparentFrame()
    {
        SetNow(Root, OpacityProperty, 0);
        Root.IsHitTestVisible = false; // 透明になって隠れるまでの間、クリックを受けない
        if (_hidePending) return;
        _hidePending = true;
        _hideFrames = 0;
        CompositionTarget.Rendering += OnHideFrame;
    }

    private void OnHideFrame(object? sender, EventArgs e)
    {
        if (++_hideFrames < HideAfterFrames) return;
        CompositionTarget.Rendering -= OnHideFrame;
        if (!_hidePending) return;
        _hidePending = false;
        Hide();
    }

    /// <summary>閉じる途中で開き直されたら、隠すのをやめる。</summary>
    private void CancelPendingHide()
    {
        if (!_hidePending) return;
        _hidePending = false;
        CompositionTarget.Rendering -= OnHideFrame;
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

        // 円を作業領域の中央に置く（一覧を出すときはウィンドウを右へ広げ、はみ出すなら左へ寄せる）
        int size = (int)Math.Round(WindowSize * MenuScale * scale);
        int width = (int)Math.Round(WindowWidth * MenuScale * scale);
        int x = (work.Left + work.Right) / 2 - size / 2;
        int y = (work.Top + work.Bottom) / 2 - size / 2;
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size));

        NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, width, size, NativeMethods.SWP_NOACTIVATE);
        return new NativeMethods.POINT { X = x + size / 2, Y = y + size / 2 };
    }

    /// <summary>
    /// 開いた直後に、メニューが本当に前面（キー操作の相手）になっているかを数回確かめる。
    /// Alt を早めに押したときなど、元のアプリ（VS Code など）がフォーカスを取り戻していることがあるため、
    /// そのときは取り戻す。ほかのアプリへ移った（クリックしたなど）ときは何もしない。
    /// </summary>
    private async Task KeepForegroundAsync(int generation)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        foreach (int delay in new[] { 60, 150, 300 })
        {
            await Task.Delay(delay);
            if (generation != _openGeneration || !IsOpen || _launching) return;
            var fg = NativeMethods.GetForegroundWindow();
            if (fg == hwnd) continue;
            if (fg != _pasteTarget && fg != IntPtr.Zero) return; // 別のアプリへ移った
            if (NativeMethods.ForceForeground(hwnd))
            {
                Activate();
                Focus();
                FocusForTyping();
            }
        }
    }

    /// <summary>設定の「メニューの大きさ」（0.8〜1.3）。</summary>
    private double MenuScale => Math.Clamp(_getSettings().MenuScale, 80, 130) / 100.0;

    /// <summary>
    /// メニューの大きさを反映する: ウィンドウの大きさと、中身（Root）の表示倍率を同じ割合にする。
    /// 配置やマウス位置の計算は中身の座標（倍率前の 640×640）で行うので、倍率を変えても操作は変わらない。
    /// </summary>
    private void ApplyMenuScale()
    {
        double s = MenuScale;
        Width = WindowWidth * s;
        Height = WindowSize * s;
        if (Root.LayoutTransform is ScaleTransform current && Math.Abs(current.ScaleX - s) < 0.001) return;
        Root.LayoutTransform = Math.Abs(s - 1) < 0.001 ? Transform.Identity : new ScaleTransform(s, s);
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
        Root.HorizontalAlignment = HorizontalAlignment.Left; // 一覧の分だけウィンドウを広げても、円は左端から
        Root.VerticalAlignment = VerticalAlignment.Top;
        Root.RenderTransform = _rootScale;

        // 背景ディスク（ホームでは縮小、カテゴリ選択で拡大）
        _disc.Width = _disc.Height = DiscRadiusFull * 2;
        _disc.Fill = BuildDiscFill(AppearancePresets.DefaultDiscColor, 95, AppearancePresets.DefaultDiscColor);
        _disc.Stroke = DiscStroke;
        _disc.StrokeThickness = 1;
        _disc.RenderTransform = _discScale;
        Place(_disc, Center - DiscRadiusFull, Center - DiscRadiusFull);
        Root.Children.Add(_disc);

        // 星のレイヤー（円と同じ大きさ・同じ拡大縮小で、円の内側だけに描く）
        _starLayer.Width = _starLayer.Height = DiscRadiusFull * 2;
        _starLayer.Clip = new EllipseGeometry(new Point(DiscRadiusFull, DiscRadiusFull), DiscRadiusFull - 1, DiscRadiusFull - 1);
        _starLayer.RenderTransform = _discScale;
        _starLayer.IsHitTestVisible = false;
        Place(_starLayer, Center - DiscRadiusFull, Center - DiscRadiusFull);
        BuildStars();
        Root.Children.Add(_starLayer);

        Root.Children.Add(_innerRing);

        // ハブ → 選んだ項目 → 外周の中心 を結ぶ線（親子関係を見せる）
        // 中央から外へまっすぐ伸びる1本の線。薄い下地の上を、光の粒が内側から外側へ流れる
        _spokeBase.Stroke = SpokeStroke;
        _spokeBase.StrokeThickness = 2;
        _spokeBase.StrokeStartLineCap = PenLineCap.Round;
        _spokeBase.StrokeEndLineCap = PenLineCap.Round;
        _spokeFlow.Stroke = SpokeFlowStroke;
        _spokeFlow.StrokeThickness = 3;
        _spokeFlow.StrokeDashArray = new DoubleCollection { 0, SpokeDashPeriod };
        _spokeFlow.StrokeDashCap = PenLineCap.Round;
        _spoke.Children.Add(_spokeBase);
        _spoke.Children.Add(_spokeFlow);
        _spoke.IsHitTestVisible = false;
        _spoke.Visibility = Visibility.Collapsed;
        Root.Children.Add(_spoke);

        // 消えていく階層（中央へ縮みながら消える）
        _ghostLayer.RenderTransform = _ghostScale;
        _ghostLayer.IsHitTestVisible = false;
        Root.Children.Add(_ghostLayer);

        _innerLayerScale.CenterX = Center;
        _innerLayerScale.CenterY = Center;
        _innerLayer.RenderTransform = _innerLayerScale;

        _outerLayer.RenderTransform = _outerScale;
        _outerLayer.Children.Add(_outerRing);
        _outerLayer.Children.Add(_outerItems);
        _outerMore.Text = "…";
        _outerMore.FontSize = 22;
        _outerMore.Foreground = TextDim;
        _outerMore.IsHitTestVisible = false;
        _outerMore.Visibility = Visibility.Collapsed;
        _outerMore.ToolTip = null;
        _outerLayer.Children.Add(_outerMore);
        Root.Children.Add(_outerLayer);
        Root.Children.Add(_innerLayer);
        _innerItemsLayer.Visibility = Visibility.Collapsed;
        Root.Children.Add(_innerItemsLayer);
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
            if (_selected == null) OpenSearch("");
            else GoHome();
        });
        // ホームでは中央を惑星に見せる（中央の円の後ろに置く）
        BuildPlanet();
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
            RecentItems, SearchApps);
        _search.LaunchRequested += (item, source) => RunItem(item, source);
        _search.CopyAnswerRequested += CopyAnswer;
        _search.WebSearchRequested += OpenWebSearch;
        _search.CloseRequested += CloseSearch;
        _search.TypedWhileHidden += () => { if (IsOpen && !_searchActive && _drag == null) OpenSearch("", keepInput: true); };
        Place(_search, Center - 210, Center - 206);
        Root.Children.Add(_search);

        // 軌跡バー（通ってきた階層。クリックでその階層へ戻る）
        _trail.Background = TrailFill;
        _trail.BorderBrush = NodeStroke;
        _trail.BorderThickness = new Thickness(1);
        _trail.CornerRadius = new CornerRadius(14);
        _trail.Padding = new Thickness(4, 2, 4, 2);
        _trail.Child = _trailItems;
        _trail.Visibility = Visibility.Collapsed;
        Root.Children.Add(_trail);

        InitEffects();
        InitDrag();
        InitHome();
        InitFileDrop();
        InitPanel();
        InitWindows();
        InitNumbers();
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

        var node = new CategoryNode { Category = cat, Slot = slot, Shell = shell, Glyph = glyph, Label = label, Tint = ParseColor(cat.Color)?.Color };
        shell.MouseEnter += (_, _) => ApplyCategoryStyle(node);
        shell.MouseLeave += (_, _) => ApplyCategoryStyle(node);
        OnClickOrDrag(shell, () =>
        {
            CancelHover();
            SelectCategory(node);
        }, node);
        ApplyCategoryStyle(node);
        return node;
    }

    // ---- グループの階層表示 ----
    // 表示するのは常に隣り合う2段。内側のリング＝1つ上の階層、外側のリング＝選んだグループの中身。
    // 深く入るたびに1段ずつ内側へずれる（第3階層の表示中は第2階層を、第4階層の表示中は第3階層を内側に）。

    /// <summary>さらに上の階層へ戻るときに復元する、内側リングの状態。</summary>
    private sealed record InnerFrame(LaunchItem Item, double Anchor, int Center);

    private readonly Canvas _innerItemsLayer = new();
    private readonly List<ItemNode> _innerNodes = new();
    private readonly List<InnerFrame> _innerPath = new();
    private LaunchItem? _innerSelected;   // 内側のリングで選んでいる項目。null ならカテゴリのリングを表示
    private double _groupAnchor;          // 内側のリングで _innerCenter 番目の項目が来る向き
    private double _innerItemsPos;
    private int _innerCenter;
    private ItemNode? _hoverInner;
    private ItemNode? _hoverOuter;   // 外周のグループ（マウスを乗せると中へ）

    /// <summary>外周のグループは開くとリング全体が動くため、横切っただけで開かないよう少し長めに待つ。</summary>
    private const int OuterGroupHoverMinMs = 250;

    private bool InGroupMode => _innerSelected != null;

    /// <summary>外周に中身を出すか（内側で選んでいるのがグループ以外なら外周は空）。</summary>
    private bool OuterHasContainer => !InGroupMode || IsContainerItem(_innerSelected);

    /// <summary>外周に並べるまとまりのグループ Id（カテゴリ直下なら null）。</summary>
    private string? OuterContainerId => InGroupMode && IsContainerItem(_innerSelected) ? ContainerIdOf(_innerSelected!) : null;

    /// <summary>内側のリングに並んでいるまとまりのグループ Id（カテゴリ直下なら null）。</summary>
    private string? InnerContainerId => _innerPath.Count > 0 ? ContainerIdOf(_innerPath[^1].Item) : null;

    /// <summary>
    /// 中に入れる項目か: グループ、または（設定でオンのとき）フォルダ（リンクは参照先で判断）。
    /// 「ほか N 件…」は入れない（クリックでエクスプローラー）。
    /// </summary>
    private bool IsContainerItem(LaunchItem? item)
    {
        if (item == null) return false;
        if (item.Type == ItemType.Group) return true;
        var settings = _getSettings();
        if (!settings.BrowseFolders || FolderBrowser.IsMore(item)) return false;
        var folder = ItemTree.Resolve(settings, item);
        if (folder?.Type != ItemType.Folder) return false;
        // 線や表示の更新で何度も呼ばれるので、確かめた結果はメニューを開いている間だけ覚えておく
        if (!_browsableCache.TryGetValue(folder.Target, out bool ok))
            _browsableCache[folder.Target] = ok = IsBrowsableFolder(folder.Target);
        return ok;
    }

    private readonly Dictionary<string, bool> _browsableCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 中身を並べられる、実際のフォルダか。「shell:AppsFolder\…」（アプリを起動する指定）などを「フォルダ」の項目として
    /// 登録していることがあるので、そういうものは中を開かず、ふつうの項目として起動する。
    /// ネットワーク上のフォルダは確かめると待たされることがあるので、確かめずにフォルダとして扱う。
    /// </summary>
    private static bool IsBrowsableFolder(string target)
    {
        var path = Environment.ExpandEnvironmentVariables((target ?? "").Trim());
        if (path.Length == 0 || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || path.Contains("://")) return false;
        if (IconProvider.IsNetworkPath(path)) return true;
        try
        {
            return System.IO.Directory.Exists(path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>まとまりの Id: グループはその Id、フォルダは "fs:" + パス。</summary>
    private string ContainerIdOf(LaunchItem item) =>
        item.Type == ItemType.Group ? item.Id : FolderBrowser.ContainerId((ItemTree.Resolve(_getSettings(), item) ?? item).Target);

    /// <summary>まとまりの中身（カテゴリ直下・グループは登録項目、フォルダは実際のフォルダの中身）。</summary>
    private List<LaunchItem> ChildrenOf(Category cat, string? containerId)
    {
        if (FolderBrowser.IsFolderContainer(containerId))
        {
            var (items, error) = FolderBrowser.List(containerId![FolderBrowser.IdPrefix.Length..], cat.Id);
            if (error != null) ShowMessage(error, isError: false);
            return items;
        }
        return ItemTree.Children(_getSettings(), cat.Id, containerId, enabledOnly: true);
    }

    /// <summary>編集で使う「今のまとまり」。</summary>
    private string? CurrentGroupId =>
        !InGroupMode ? null : _innerSelected!.Type == ItemType.Group ? _innerSelected.Id : InnerContainerId;

    /// <summary>今、フォルダの中を表示しているか（項目の追加・リンク・ドラッグはできない）。</summary>
    private bool InFolder =>
        FolderBrowser.IsFolderContainer(OuterHasContainer ? OuterContainerId : null) || FolderBrowser.IsFolderContainer(InnerContainerId);

    private ItemNode? InnerSelectedNode =>
        _innerSelected == null ? null : _innerNodes.FirstOrDefault(n => n.Item.Id == _innerSelected.Id);

    /// <summary>
    /// カルーセルで見せる範囲（アンカーからの段数）。
    /// 9個以上のときは、アンカーの真後ろの1か所を空けて切れ目にする（7か所に並べ、回すと切れ目で入れ替わる）。
    /// ちょうど8個なら一周すべて、7個以下ならアンカーを中心に並べる。
    /// </summary>
    private static (int KMin, int KMax) RingWindow(int n) =>
        n > RingSlots ? (-(RingSlots / 2 - 1), RingSlots / 2 - 1)
        : n == RingSlots ? (-(RingSlots / 2 - 1), RingSlots / 2)
        : (-((n - 1) / 2), -((n - 1) / 2) + n - 1);

    /// <summary>カルーセルでの位置（アンカーからの段数）。</summary>
    private static double RingOffset(int index, double pos, int n)
    {
        double lo = RingWindow(n).KMin - 0.5;
        return Mod(index - pos - lo, n) + lo;
    }

    /// <summary>見せる範囲にあるか（範囲の外へ出る項目はフェードして消える）。0〜1。</summary>
    private static double RingOpacity(double k, int n)
    {
        if (n == RingSlots) return 1;
        var (kMin, kMax) = RingWindow(n);
        double outside = Math.Max(0, Math.Max(kMin - k, k - kMax));
        return Math.Clamp(1 - 2 * outside, 0, 1);
    }

    /// <summary>
    /// 9個以上のとき、アンカーから離れるほど薄くする（端の項目ほど薄く、回すと端で入れ替わるのが分かるように）。
    /// アンカーとその両隣は 1、2段目 0.75、3段目（切れ目の手前）0.5。
    /// </summary>
    private static double RingEmphasis(double k, int n) =>
        n > RingSlots ? 1 - 0.25 * Math.Clamp(Math.Abs(k) - 1, 0, 2) : 1;

    /// <summary>外周の中心の向き（カテゴリ表示中はカテゴリの向き、階層表示中は内側で選んだ項目の向き）。</summary>
    private double OuterAnchor =>
        InGroupMode && InnerSelectedNode is { } s ? InnerNodeAngle(s)
        : _selected != null ? _selected.Slot * SlotAngle + _innerRotation : 0;

    private double InnerNodeAngle(ItemNode node) =>
        _groupAnchor + RingOffset(node.Index, _innerItemsPos, _innerNodes.Count) * SlotAngle;

    private double OuterNodeAngle(ItemNode node) =>
        OuterAnchor + RingOffset(node.Index, _outerPos, _items.Count) * SlotAngle;

    /// <summary>外周の項目の、回転し終えた後の角度。</summary>
    private double OuterNodeTargetAngle(ItemNode node)
    {
        double anchor = InGroupMode && InnerSelectedNode is { } s ? InnerNodeTargetAngle(s)
            : _selected != null ? _selected.Slot * SlotAngle + _innerTween.Target : 0;
        return Mod(anchor + RingOffset(node.Index, _outerTween.Target, _items.Count) * SlotAngle, 360);
    }

    /// <summary>回転し終えた後の角度（キー操作の判断用）。</summary>
    private double InnerNodeTargetAngle(ItemNode node) =>
        Mod(_groupAnchorTween.Target + RingOffset(node.Index, _innerItemsTween.Target, _innerNodes.Count) * SlotAngle, 360);

    private ItemNode? FocusedNode => FocusedIndex >= 0 ? _items[FocusedIndex] : null;

    /// <summary>外周に、選択カテゴリ（またはその中の開いているグループ）の項目を並べる。</summary>
    private void BuildItemNodes(Category cat, int focusIndex = 0)
    {
        _outerItems.Children.Clear();
        _items.Clear();

        var settings = _getSettings();
        var list = OuterHasContainer ? ChildrenOf(cat, OuterContainerId) : new List<LaunchItem>();

        foreach (var item in list)
        {
            bool isGroup = item.Type == ItemType.Group;
            var resolved = isGroup ? null : ItemTree.Resolve(settings, item);
            if (!isGroup && resolved == null) continue; // 参照先が無くなったリンク

            var shell = CreateShell(ItemRadius);
            string name;
            if (isGroup)
            {
                name = item.Name;
                shell.Child = GroupGlyphElement(item.Icon);
                shell.ToolTip = L.F("{0}（グループ）", item.Name);
            }
            else
            {
                var target = resolved!;
                name = target.Name;
                // ネットワーク上のパスは存在確認で待たされることがあるため、まずグリフを出して裏でアイコンを取得する。
                // フォルダの中身（数が多い）も同じく裏で取得する
                ImageSource? icon;
                if ((IconProvider.IsNetworkPath(target.Target) || FolderBrowser.IsVirtual(target)) && !_icons.TryGetCached(target, out icon))
                {
                    icon = null;
                    _ = LoadIconLaterAsync(shell, target);
                }
                else
                {
                    icon = _icons.Get(target);
                }
                bool running = _running.IsRunning(target);
                shell.Child = WithRunningDot(icon != null ? IconImage(icon) : ItemGlyph(target.Type), running, 4);
                if (running) shell.Tag = RunningTag;
                shell.ToolTip = (running ? L.T("（起動中: クリックでウィンドウに切り替え）\n") : "") + (item.Type == ItemType.Link
                    ? L.F("{0}\n{1}\n（リンク元: {2}）", name, target.Target, ItemTree.LocationLabel(settings, target))
                    : L.F("{0}\n{1}", name, (target.Type == ItemType.Text ? L.T("定型文（選ぶと貼り付け）") : target.Target)))
                    + (target.RunAsAdmin ? L.T("\n（管理者として実行）") : "");
            }

            // 名前は3行まで折り返す（入りきらない分は「…」）。円の下の方では、円の縁を越えない行数にする（LayoutOuter）
            var label = new TextBlock
            {
                Text = isGroup || IsContainerItem(item) ? name + " ›" : name,
                FontSize = 11,
                Foreground = TextMain,
                MaxWidth = 104,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                LineHeight = LabelLineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                MaxHeight = LabelLineHeight * LabelMaxLines,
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
                Item = item, Resolved = resolved, DisplayName = name, Index = _items.Count, Shell = shell, CanEnter = IsContainerItem(item),
                LabelHost = labelHost, LabelPill = pill, Label = label,
                BaseStroke = isGroup ? ParseColor(item.Color) ?? GroupStroke : ParseColor(resolved!.Color) ?? NodeStroke,
                Tint = ParseColor(isGroup ? item.Color : resolved!.Color)?.Color,
            };
            shell.MouseEnter += (_, _) => { ApplyItemStyle(node); if (_items.Count > RingSlots) LayoutOuter(); };
            shell.MouseLeave += (_, _) => { ApplyItemStyle(node); if (_items.Count > RingSlots) LayoutOuter(); };
            OnClickOrDrag(shell, () => ActivateNode(node), node);
            ApplyItemStyle(node);

            _items.Add(node);
            _outerItems.Children.Add(shell);
            _outerItems.Children.Add(labelHost);
        }

        _outerCenter = _items.Count == 0 ? 0 : Math.Clamp(focusIndex, 0, _items.Count - 1);
        _outerTween.Jump(_outerCenter);
        _outerRing.Visibility = OuterHasContainer ? Visibility.Visible : Visibility.Collapsed;
        LayoutOuter();
    }

    /// <summary>軌跡バーのアイコン: グループはそのアイコン、フォルダはフォルダのアイコン。</summary>
    private static string TrailGlyph(LaunchItem item) =>
        item.Type == ItemType.Group ? (string.IsNullOrEmpty(item.Icon) ? ItemTree.GroupGlyph : item.Icon!) : "";

    private const string RunningTag = "running";

    /// <summary>起動中のアプリの印（アイコンの下の小さな点。タスクバーと同じ考え方）。</summary>
    private static UIElement WithRunningDot(UIElement content, bool running, double bottom)
    {
        if (!running) return content;
        var dot = new Ellipse
        {
            Width = 6, Height = 6, Fill = RunningDot, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, bottom),
        };
        return new Grid { Children = { content, dot } };
    }

    private static TextBlock GroupGlyphElement(string? glyph) => new()
    {
        Text = string.IsNullOrEmpty(glyph) ? ItemTree.GroupGlyph : glyph,
        FontFamily = IconFont, FontSize = 20, Foreground = Accent,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>外周の項目を選んだとき: グループなら中に入り、それ以外は起動する。</summary>
    private void ActivateNode(ItemNode node)
    {
        if (node.IsGroup && ShiftDown) LaunchGroup(node.Item, node.Shell);
        else if (node.IsGroup) EnterGroup(node, keyboard: _level == Level.Item);
        else if (node.Resolved != null) RunItem(node.Resolved, node.Shell);
    }

    // =====================================================================
    // グループの階層表示（リングを1段ずつ内側へずらす）
    // =====================================================================

    /// <summary>
    /// 内側をカテゴリのリングにするか、階層（項目）のリングにするか。
    /// animate のときは、カテゴリのリングを中央へ縮めて消す／中央から広げて出す。
    /// </summary>
    private void SetInnerMode(bool group, bool animate = false)
    {
        bool anim = animate && AnimationEnabled;
        if (group)
        {
            _innerItemsLayer.Visibility = Visibility.Visible;
            SetNow(_innerItemsLayer, OpacityProperty, 1);
            if (anim && _innerLayer.Visibility == Visibility.Visible)
            {
                _innerLayer.IsHitTestVisible = false;
                var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(TransitionMs)));
                fade.Completed += (_, _) => { if (InGroupMode) _innerLayer.Visibility = Visibility.Collapsed; };
                _innerLayer.BeginAnimation(OpacityProperty, fade);
                Animate(_innerLayerScale, ScaleTransform.ScaleXProperty, 1, 0.55, TransitionMs);
                Animate(_innerLayerScale, ScaleTransform.ScaleYProperty, 1, 0.55, TransitionMs);
            }
            else
            {
                _innerLayer.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            _innerItemsLayer.Visibility = Visibility.Collapsed;
            _innerLayer.Visibility = Visibility.Visible;
            _innerLayer.IsHitTestVisible = true;
            if (anim)
            {
                Animate(_innerLayer, OpacityProperty, 0, 1, TransitionMs);
                Animate(_innerLayerScale, ScaleTransform.ScaleXProperty, 0.55, 1, TransitionMs);
                Animate(_innerLayerScale, ScaleTransform.ScaleYProperty, 0.55, 1, TransitionMs);
            }
            else
            {
                SetNow(_innerLayer, OpacityProperty, 1);
                SetNow(_innerLayerScale, ScaleTransform.ScaleXProperty, 1);
                SetNow(_innerLayerScale, ScaleTransform.ScaleYProperty, 1);
            }
        }
    }

    /// <summary>カテゴリのリング表示に戻す（状態のみ。外周は呼び出し側で作り直す）。</summary>
    private void ResetGroupMode(bool animate = false)
    {
        _innerSelected = null;
        _innerPath.Clear();
        _innerNodes.Clear();
        _innerItemsLayer.Children.Clear();
        _hoverInner = null;
        SetInnerMode(false, animate);
    }

    /// <summary>階層を移る動きを始める（Enter: 深く入る、Back: 戻る）。</summary>
    private void StartTransition(Transition kind)
    {
        _transition = kind;
        _transTween.Jump(0);
        if (AnimationEnabled) AnimateTween(_transTween, 0, 1, TransitionMs);
        else _transTween.Jump(1);
    }

    private void EndTransition()
    {
        _transition = Transition.None;
        _transTween.Jump(1);
        ClearGhost();
    }

    /// <summary>消えていく階層の部品を一時レイヤーへ移し、center へ縮めながら消す。</summary>
    private void MoveToGhost(Panel source, Point center, double toScale)
    {
        ClearGhost();
        var children = source.Children.Cast<UIElement>().ToList();
        source.Children.Clear();
        if (!AnimationEnabled) return;

        foreach (var c in children)
        {
            c.IsHitTestVisible = false;
            _ghostLayer.Children.Add(c);
        }
        int generation = ++_ghostGeneration;
        _ghostScale.CenterX = center.X;
        _ghostScale.CenterY = center.Y;
        var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(TransitionMs * 0.8)));
        fade.Completed += (_, _) => { if (generation == _ghostGeneration) ClearGhost(); };
        _ghostLayer.BeginAnimation(OpacityProperty, fade);
        Animate(_ghostScale, ScaleTransform.ScaleXProperty, 1, toScale, TransitionMs * 0.8);
        Animate(_ghostScale, ScaleTransform.ScaleYProperty, 1, toScale, TransitionMs * 0.8);
    }

    private void ClearGhost()
    {
        _ghostGeneration++;
        _ghostLayer.Children.Clear();
        SetNow(_ghostLayer, OpacityProperty, 1);
        SetNow(_ghostScale, ScaleTransform.ScaleXProperty, 1);
        SetNow(_ghostScale, ScaleTransform.ScaleYProperty, 1);
    }

    private void ShowOuterNow()
    {
        SetNow(_outerLayer, OpacityProperty, 1);
        SetNow(_outerScale, ScaleTransform.ScaleXProperty, 1);
        SetNow(_outerScale, ScaleTransform.ScaleYProperty, 1);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Point ShellCenter(Border shell, double radius) =>
        new(Canvas.GetLeft(shell) + radius, Canvas.GetTop(shell) + radius);

    /// <summary>内側のリングに、指定したまとまりの項目を並べる（カテゴリと同じ大きさのボタン）。</summary>
    private void BuildInnerItemNodes(Category cat, string? containerId)
    {
        _innerItemsLayer.Children.Clear();
        _innerNodes.Clear();
        var settings = _getSettings();
        foreach (var item in ChildrenOf(cat, containerId))
        {
            bool isGroup = item.Type == ItemType.Group;
            var resolved = isGroup ? null : ItemTree.Resolve(settings, item);
            if (!isGroup && resolved == null) continue;
            string name = isGroup ? item.Name : resolved!.Name;

            FrameworkElement iconElement;
            if (isGroup)
            {
                var glyph = GroupGlyphElement(item.Icon);
                glyph.FontSize = 19;
                iconElement = glyph;
            }
            else
            {
                ImageSource? icon = IconProvider.IsNetworkPath(resolved!.Target) || FolderBrowser.IsVirtual(resolved)
                    ? (_icons.TryGetCached(resolved, out var cached) ? cached : null)
                    : _icons.Get(resolved);
                if (icon != null)
                {
                    iconElement = new Image { Source = icon, Width = 22, Height = 22 };
                }
                else
                {
                    var glyph = ItemGlyph(resolved.Type);
                    glyph.FontSize = 17;
                    iconElement = glyph;
                }
            }
            iconElement.HorizontalAlignment = HorizontalAlignment.Center;
            iconElement.VerticalAlignment = VerticalAlignment.Center;

            var label = new TextBlock
            {
                Text = name,
                FontSize = 10,
                Margin = new Thickness(0, 2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = CategoryRadius * 2 - 10,
            };
            var shell = CreateShell(CategoryRadius);
            bool innerRunning = !isGroup && _running.IsRunning(resolved!);
            shell.Child = WithRunningDot(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { iconElement, label } }, innerRunning, 2);
            shell.ToolTip = isGroup ? L.F("{0}（グループ）", name) : $"{name}\n{resolved!.Target}";

            var node = new ItemNode
            {
                Item = item, Resolved = resolved, DisplayName = name, Index = _innerNodes.Count, Shell = shell, CanEnter = IsContainerItem(item),
                LabelHost = new Grid(), LabelPill = new Border(), Label = label,
                BaseStroke = isGroup ? ParseColor(item.Color) ?? GroupStroke : ParseColor(resolved?.Color) ?? NodeStroke,
                Tint = ParseColor(isGroup ? item.Color : resolved?.Color)?.Color,
            };
            shell.MouseEnter += (_, _) => ApplyInnerStyle(node);
            shell.MouseLeave += (_, _) => ApplyInnerStyle(node);
            OnClickOrDrag(shell, () => OnInnerNodeClick(node), node);
            _innerNodes.Add(node);
            _innerItemsLayer.Children.Add(shell);
        }
    }

    private void LayoutInnerItems()
    {
        int n = _innerNodes.Count;
        if (!InGroupMode || n == 0) return;
        // 深く入るとき: 外周にあった項目が内側の半径へ移る。戻るとき: 1つ上の階層が中央から広がって出る
        double radius = InnerRadius, fade = 1;
        if (_transition == Transition.Enter) radius = Lerp(OuterRadius, InnerRadius, _transProgress);
        else if (_transition == Transition.Back)
        {
            radius = Lerp(HubRadius + 16, InnerRadius, _transProgress);
            fade = _transProgress;
        }

        foreach (var node in _innerNodes)
        {
            double k = RingOffset(node.Index, _innerItemsPos, n) + node.DragShift;
            double presence = RingOpacity(k, n) * fade;
            bool emphasized = node.Item.Id == _innerSelected!.Id || node.Shell.IsMouseOver;
            node.BaseOpacity = emphasized ? presence : presence * RingEmphasis(k, n);
            var (x, y) = Polar(radius, _groupAnchor + k * SlotAngle);
            Place(node.Shell, x - CategoryRadius, y - CategoryRadius);
            node.Shell.Opacity = node.BaseOpacity * node.Dim;
            node.Shell.IsHitTestVisible = presence > 0.5;
            if (node.Item.Id == _innerSelected!.Id)
            {
                PlaceCentered(_categoryFocusRing, x, y);
                PlaceCentered(_categoryPlanet, x, y);
            }
        }
        UpdateSpoke();
    }

    private void ApplyInnerStyle(ItemNode node)
    {
        bool selected = _innerSelected != null && node.Item.Id == _innerSelected.Id;
        var state = selected
            ? (_level == Level.Item ? NodeState.Selected : NodeState.Focused)
            : node.Shell.IsMouseOver ? NodeState.Hover : NodeState.Normal;
        ApplyShellState(node.Shell, state, node.BaseStroke, node.State, node.Tint);
        node.State = state;
        node.Label.Foreground = state switch
        {
            NodeState.Focused => node.Tint is { } t ? OnTint(t) : TextOnFocus,
            NodeState.Selected => node.Tint != null ? TextMain : Accent,
            _ => TextDim,
        };
        SetShellGlyphs(node.Shell, state == NodeState.Focused && node.Tint is { } ft ? OnTint(ft) : null);
        // 選んでいない項目は暗く（マウスを乗せたときは明るく）
        node.Dim = selected || state == NodeState.Hover ? 1 : DimOpacity;
        node.Shell.Opacity = node.BaseOpacity * node.Dim;
    }

    private void AnimateInnerIn()
    {
        if (AnimationEnabled) Animate(_innerItemsLayer, OpacityProperty, 0, 1);
        else SetNow(_innerItemsLayer, OpacityProperty, 1);
    }

    /// <summary>
    /// 外周のグループに入る: 外周の項目がそのままの向きで内側のリングへ移り、
    /// グループの中身はグループの位置から扇形に広がって外周に並ぶ。それまでの内側は中央へ縮んで消える。
    /// </summary>
    private void EnterGroup(ItemNode groupNode, bool keyboard)
    {
        if (_selected == null || !groupNode.CanEnter) return;
        CancelHover();
        EndTransition();
        double angle = keyboard ? OuterNodeTargetAngle(groupNode) : OuterNodeAngle(groupNode);
        string? containerId = OuterContainerId; // グループがあったまとまり（＝今の外周）
        bool fromCategories = !InGroupMode;
        if (InGroupMode)
        {
            _innerPath.Add(new InnerFrame(_innerSelected!, _groupAnchor, _innerCenter));
            MoveToGhost(_innerItemsLayer, new Point(Center, Center), 0.55);
        }

        _innerSelected = groupNode.Item;
        BuildInnerItemNodes(_selected.Category, containerId);
        _innerCenter = Math.Max(0, _innerNodes.FindIndex(n => n.Item.Id == groupNode.Item.Id));
        _innerItemsTween.Jump(_innerCenter);
        _groupAnchorTween.Jump(angle);
        SetInnerMode(true, animate: fromCategories);

        _spawnOrigin = new Point(Polar(InnerRadius, angle).x, Polar(InnerRadius, angle).y);
        BuildItemNodes(_selected.Category);
        _level = keyboard && _items.Count > 0 ? Level.Item : Level.Category;
        ShowOuterNow();
        RefreshFocus();
        StartTransition(Transition.Enter);
    }

    /// <summary>
    /// 1段上の階層へ戻る: 外周の中身は選んでいたグループへ吸い込まれるように消え、
    /// 内側のリングの項目が外周へ戻り、内側には1つ上の階層（最上段ならカテゴリ）が中央から広がって出る。
    /// </summary>
    private void SlideBack(bool keyboard)
    {
        if (_selected == null || !InGroupMode) return;
        CancelHover();
        EndTransition();
        var leaving = _innerSelected!;
        var leavingNode = InnerSelectedNode;
        double leavingAngle = leavingNode != null ? InnerNodeAngle(leavingNode) : OuterAnchor;
        var leavingPos = leavingNode != null ? ShellCenter(leavingNode.Shell, CategoryRadius) : new Point(Center, Center);
        MoveToGhost(_outerItems, leavingPos, 0.3);

        if (_innerPath.Count == 0)
        {
            ResetGroupMode(animate: true); // カテゴリのリングに戻る
        }
        else
        {
            var frame = _innerPath[^1];
            _innerPath.RemoveAt(_innerPath.Count - 1);
            _innerSelected = frame.Item;
            BuildInnerItemNodes(_selected.Category, InnerContainerId);
            _innerCenter = frame.Center;
            _innerItemsTween.Jump(frame.Center);
            _groupAnchorTween.Jump(frame.Anchor);
        }

        BuildItemNodes(_selected.Category);
        int index = _items.FindIndex(n => n.Item.Id == leaving.Id);
        if (index >= 0)
        {
            // キー操作では戻った項目にフォーカス（基準の向きへ）、マウスでは見た目の位置を保つ
            int center = keyboard
                ? index
                : index - (int)Math.Round(NormalizeSigned(leavingAngle - OuterAnchor) / SlotAngle);
            _outerCenter = center;
            _outerTween.Jump(center);
        }
        _level = keyboard ? Level.Item : Level.Category;
        ShowOuterNow();
        RefreshFocus();
        StartTransition(Transition.Back);
    }

    /// <summary>今の深さ（0 = カテゴリの直下、1 以上 = グループの中）。</summary>
    private int CurrentDepth => InGroupMode ? _innerPath.Count + 1 : 0;

    /// <summary>軌跡バーから、指定した深さの階層へ一気に戻る。</summary>
    private void JumpToDepth(int depth)
    {
        if (_selected == null) return;
        while (CurrentDepth > depth && InGroupMode) SlideBack(keyboard: false);
        _level = Level.Category;
        RefreshFocus();
    }

    /// <summary>内側のリングで項目を選ぶ。グループなら外周にその中身を出し、それ以外は外周を空にする。</summary>
    private void SelectInnerSibling(ItemNode node)
    {
        if (_selected == null) return;
        EndTransition();
        _innerSelected = node.Item;
        _level = Level.Category;
        BuildItemNodes(_selected.Category);
        AnimateOuterIn();
        RefreshFocus();
    }

    private void OnInnerNodeClick(ItemNode node)
    {
        CancelHover();
        if (node.IsGroup && ShiftDown)
        {
            LaunchGroup(node.Item, node.Shell);
        }
        else if (node.IsGroup)
        {
            if (_innerSelected?.Id != node.Item.Id)
            {
                SelectInnerSibling(node);
            }
            else
            {
                _level = Level.Category;
                RefreshFocus();
            }
        }
        else if (node.Resolved != null)
        {
            RunItem(node.Resolved, node.Shell);
        }
    }

    /// <summary>右クリックの「開く」: 外周のグループなら中へ、内側のグループなら選ぶ。</summary>
    private void OpenGroupNode(ItemNode node)
    {
        if (_innerNodes.Contains(node)) SelectInnerSibling(node);
        else EnterGroup(node, keyboard: false);
    }

    /// <summary>内側のリングを1つ回し、基準の向きに来た項目を選ぶ。</summary>
    private void RotateInnerItems(int step)
    {
        int n = _innerNodes.Count;
        if (n <= 1) return;
        _innerCenter += step;
        AnimateTween(_innerItemsTween, _innerItemsPos, _innerCenter);
        SelectInnerSibling(_innerNodes[Mod(_innerCenter, n)]);
        PlayRotateSound(step > 0);
    }

    /// <summary>指定した項目が dir の向きに来るよう、内側のリングを回す（最短方向）。</summary>
    private void RotateInnerItemsTo(ItemNode node, double dir)
    {
        int n = _innerNodes.Count;
        int k = (int)Math.Round(RingOffset(node.Index, _innerItemsTween.Target, n));
        double angle = InnerNodeTargetAngle(node);
        double newAnchor = _groupAnchorTween.Target + k * SlotAngle + NormalizeSigned(dir - angle);
        double turn = newAnchor - _groupAnchorTween.Target;
        _innerCenter = (int)Math.Round(_innerItemsTween.Target) + k;
        AnimateTween(_innerItemsTween, _innerItemsPos, _innerCenter);
        AnimateTween(_groupAnchorTween, _groupAnchor, newAnchor);
        if (k != 0 || Math.Abs(turn) > 0.5) PlayRotateSound(k != 0 ? k > 0 : turn < 0);
    }

    /// <summary>階層表示中の方向キー。内側のリング＝カテゴリのリングと同じ考え方で扱う。</summary>
    private void HandleDirectionInGroup(double dir)
    {
        var sel = InnerSelectedNode;
        int n = _innerNodes.Count;
        if (sel == null || n == 0) return;

        double selAngle = InnerNodeTargetAngle(sel);
        bool centered = Mod(_innerCenter, n) == sel.Index;
        if (!centered || !IsCardinal(selAngle))
        {
            // マウスで選んだ位置などから: 押した方向に最も近い項目を選び、その向きへ回す
            var node = _innerNodes
                .Where(x => x.Shell.IsHitTestVisible)
                .OrderBy(x => AngleDistance(InnerNodeTargetAngle(x), dir))
                .ThenBy(x => x == sel ? 0 : 1)
                .FirstOrDefault() ?? sel;
            RotateInnerItemsTo(node, dir);
            if (node != sel)
            {
                SelectInnerSibling(node);
            }
            else
            {
                _level = Level.Category;
                RefreshFocus();
            }
            return;
        }

        double rel = NormalizeSigned(dir - selAngle);
        if (Math.Abs(rel) < 1)
        {
            // 同じ向き: 外周へ／フォーカス中のグループの中へ
            if (_level == Level.Category && _items.Count > 0)
            {
                _level = Level.Item;
                RefreshFocus();
            }
            else if (_level == Level.Item && FocusedNode is { CanEnter: true } group)
            {
                EnterGroup(group, keyboard: true);
            }
        }
        else if (Math.Abs(rel) > 179)
        {
            // 反対の向き: 外周 → 内側 → 1段上の階層
            if (_level == Level.Item)
            {
                _level = Level.Category;
                RefreshFocus();
            }
            else
            {
                SlideBack(keyboard: true);
            }
        }
        else
        {
            int step = ListStep(dir);
            if (_level == Level.Item) RotateOuter(step);
            else RotateInnerItems(step);
        }
    }

    private ItemNode? InnerItemAt(Point p)
    {
        if (!InGroupMode) return null;
        foreach (var node in _innerNodes)
        {
            if (!node.Shell.IsHitTestVisible) continue;
            double x = Canvas.GetLeft(node.Shell) + CategoryRadius;
            double y = Canvas.GetTop(node.Shell) + CategoryRadius;
            double dx = p.X - x, dy = p.Y - y;
            if (dx * dx + dy * dy <= CategoryRadius * CategoryRadius) return node;
        }
        return null;
    }

    /// <summary>階層表示中のホバー: 内側のリングのグループに乗せると、その中身を外周に出す。</summary>
    private void HoverInGroup(Point p, AppSettings settings)
    {
        var node = InnerItemAt(p);
        if (node == null || !node.CanEnter || node.Item.Id == _innerSelected?.Id)
        {
            CancelHover();
            return;
        }
        if (node == _hoverInner) return;

        _hoverCandidate = null;
        _hoverInner = node;
        _hoverTimer.Stop();
        if (settings.HoverDelayMs <= 0)
        {
            CommitHover();
            return;
        }
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(settings.HoverDelayMs);
        _hoverTimer.Start();
    }

    private void AnimateOuterIn()
    {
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
    }

    private void ClearItems()
    {
        _outerMore.Visibility = Visibility.Collapsed;
        _outerItems.Children.Clear();
        _items.Clear();
        _outerRing.Visibility = Visibility.Collapsed;
        _itemFocusRing.Visibility = Visibility.Collapsed;
        _itemPlanet.Visibility = Visibility.Collapsed;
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
            if (node == _selected && !InGroupMode)
            {
                PlaceCentered(_categoryFocusRing, x, y);
                PlaceCentered(_categoryPlanet, x, y);
            }
        }
        foreach (var (slot, dot) in _emptySlots)
        {
            var (x, y) = Polar(InnerRadius, slot * SlotAngle + _innerRotation);
            Place(dot, x - 3, y - 3);
        }
        UpdateSpoke();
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

        double anchor = OuterAnchor;
        int focused = FocusedIndex;

        foreach (var node in _items)
        {
            double k = RingOffset(node.Index, _outerPos, n) + node.DragShift;
            double presence = RingOpacity(k, n);
            double opacity = presence * RingEmphasis(k, n);

            // 深く入るとき: グループの位置から扇形に広がる。戻るとき: 内側の半径から外周へ移る
            double radius = _transition == Transition.Back ? Lerp(InnerRadius, OuterRadius, _transProgress) : OuterRadius;
            var (x, y) = Polar(radius, anchor + k * SlotAngle);
            if (_transition == Transition.Enter)
            {
                x = Lerp(_spawnOrigin.X, x, _transProgress);
                y = Lerp(_spawnOrigin.Y, y, _transProgress);
                opacity *= _transProgress;
                presence *= _transProgress;
            }
            Place(node.Shell, x - ItemRadius, y - ItemRadius);
            double labelTop = y + ItemRadius * FocusScale + 2;
            Place(node.LabelHost, x - 60, labelTop);
            FitLabelLines(node.Label, x, labelTop);
            // 操作対象（キーボードのフォーカス）とマウスを乗せた項目は、端でも薄くしない
            bool emphasized = node.Index == focused && _level == Level.Item || node.Shell.IsMouseOver;
            node.Shell.Opacity = emphasized ? presence : opacity;
            node.LabelHost.Opacity = emphasized ? presence : opacity;
            node.Shell.IsHitTestVisible = presence > 0.5; // 薄くした端の項目もクリックできる

            if (node.Index == focused)
            {
                PlaceCentered(_itemFocusRing, x, y);
                _itemFocusRing.Opacity = presence;
                PlaceCentered(_itemPlanet, x, y);
                _itemPlanet.Opacity = presence;
            }
        }

        // 9個以上: 切れ目（アンカーの真後ろ）に「…」を出して、続きがあることを示す
        bool more = n > RingSlots && _transition == Transition.None;
        _outerMore.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        if (more)
        {
            var (mx, my) = Polar(OuterRadius, anchor + (RingWindow(n).KMax + 1) * SlotAngle);
            _outerMore.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Place(_outerMore, mx - _outerMore.DesiredSize.Width / 2, my - _outerMore.DesiredSize.Height / 2);
        }
        UpdateSpoke();
    }

    private const double LabelLineHeight = 14;
    private const int LabelMaxLines = 3;

    /// <summary>
    /// 外周の項目名の行数の上限: ふだんは3行。円の下の方では、円（背景）の縁を越えない行数にする
    /// （下の端の項目は名前の下に余裕がないため）。
    /// </summary>
    private static void FitLabelLines(TextBlock label, double x, double top)
    {
        double dx = Math.Min(Math.Abs(x - Center), DiscRadiusFull - 1);
        double discBottom = Center + Math.Sqrt(DiscRadiusFull * DiscRadiusFull - dx * dx);
        int lines = Math.Clamp((int)((discBottom - top - 2) / LabelLineHeight), 1, LabelMaxLines);
        double max = lines * LabelLineHeight;
        if (label.MaxHeight != max) label.MaxHeight = max;
    }

    // =====================================================================
    // 状態遷移
    // =====================================================================

    private void SelectCategory(CategoryNode node)
    {
        EndTransition();
        _level = Level.Category;
        if (node == _selected)
        {
            // 階層表示中なら、カテゴリの直下に戻る
            if (InGroupMode)
            {
                ResetGroupMode();
                BuildItemNodes(node.Category);
                AnimateOuterIn();
            }
            RefreshFocus();
            return;
        }

        bool wasHome = _selected == null;
        var prev = _selected;
        _selected = node;
        if (prev != null) ApplyCategoryStyle(prev);
        ApplyCategoryStyle(node);

        ResetGroupMode();
        BuildItemNodes(node.Category);
        if (wasHome) AnimateDisc(1.0);
        AnimateOuterIn();
        RefreshFocus();
    }

    private void GoHome()
    {
        EndTransition();
        var prev = _selected;
        _selected = null;
        _level = Level.Home;
        ResetGroupMode();
        if (prev != null) ApplyCategoryStyle(prev);
        ClearItems();
        AnimateDisc(HomeDiscScale);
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
        if (icon != null && shell.Parent != null) shell.Child = WithRunningDot(IconImage(icon), Equals(shell.Tag, RunningTag), 4);
    }

    private bool _launching;
    /// <summary>メニューを開いた回数。遅れて終わった起動などが、開き直したメニューを閉じないように使う。</summary>
    private int _openGeneration;

    /// <summary>
    /// 起動。存在確認（ネットワーク上だと長く待つことがある）を含めて裏で行い、UI を止めない。
    /// 時間がかかっているときは「確認しています…」を表示する。
    /// </summary>
    /// <param name="source">演出の起点にする要素（選んだ項目のアイコンなど）。</param>
    private void RunItem(LaunchItem item, FrameworkElement? source = null, bool forceNew = false)
    {
        if (item.Type == ItemType.Text) PasteText(item, copyOnly: false);
        else RunItems(new[] { item }, source, forceNew: forceNew);
    }

    /// <summary>右クリックの「管理者として実行」: その回だけ管理者として、新しく起動する。</summary>
    private void RunAsAdmin(LaunchItem item, FrameworkElement? source)
    {
        var elevated = item.CopyForLaunch();
        elevated.RunAsAdmin = true;
        RunItem(elevated, source, forceNew: true);
    }

    /// <summary>定型文の貼り付け先（メニューを開く直前に前面だったウィンドウ）。</summary>
    private IntPtr _pasteTarget;

    /// <summary>
    /// 定型文: 文章をクリップボードに入れ、メニューを閉じて、開く前のアプリに貼り付ける（Ctrl+V を送る）。
    /// copyOnly のとき、または貼り付け先が無いときはコピーだけ。
    /// </summary>
    private async void PasteText(LaunchItem item, bool copyOnly)
    {
        if (_launching) return;
        if (!TrySetClipboard(item.Target))
        {
            ShowMessage(L.T("クリップボードに入れられませんでした（ほかのアプリが使用中の可能性があります）。もう一度試してください。"));
            return;
        }
        if (_getSettings().HistoryEnabled && !FolderBrowser.IsVirtual(item)) _history.Record(item.Id);

        var target = _pasteTarget;
        bool canPaste = !copyOnly && NativeMethods.IsPasteTarget(target);
        int generation = _openGeneration;
        CloseMenu();
        if (!canPaste)
        {
            _notify(L.F("「{0}」をコピーしました。貼り付けたい場所で Ctrl+V を押してください。", item.Name));
            return;
        }
        // メニューが隠れてから、元のアプリを前面に戻して貼り付ける
        await Task.Delay(150);
        if (generation != _openGeneration || IsOpen)
        {
            // 待つ間にメニューを開き直した: 前面を奪わず、コピーしたことだけ知らせる
            _notify(L.F("「{0}」をコピーしました。貼り付けたい場所で Ctrl+V を押してください。", item.Name));
            return;
        }
        NativeMethods.SetForegroundWindow(target);
        await Task.Delay(120);
        if (generation != _openGeneration || IsOpen) return;
        if (NativeMethods.GetForegroundWindow() != target)
        {
            _notify(L.F("「{0}」をコピーしました（元のアプリに戻れなかったため、Ctrl+V で貼り付けてください）。", item.Name));
            return;
        }
        NativeMethods.SendCtrlV();
    }

    /// <summary>検索欄の計算: 答えをクリップボードに入れてメニューを閉じる。</summary>
    private void CopyAnswer(string text, string display)
    {
        if (_launching) return;
        if (!TrySetClipboard(text))
        {
            ShowMessage(L.T("クリップボードに入れられませんでした（ほかのアプリが使用中の可能性があります）。もう一度試してください。"));
            return;
        }
        CloseMenu();
        _notify(L.F("答え「{0}」をコピーしました。", display));
    }

    /// <summary>検索欄の Web 検索: ブラウザで開いてメニューを閉じる。</summary>
    private void OpenWebSearch(string url)
    {
        if (_launching) return;
        var result = Launcher.Launch(new LaunchItem { Type = ItemType.Url, Target = url });
        if (!result.Success)
        {
            ShowMessage(result.Error ?? "");
            return;
        }
        CloseMenu();
    }

    private static bool TrySetClipboard(string text)
    {
        // ほかのアプリがクリップボードを開いていると失敗することがあるため、少し待って試し直す
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                System.Threading.Thread.Sleep(60);
            }
        }
        return false;
    }

    /// <summary>まとめて起動するとき、次の項目を起動するまでの間隔（一度に立ち上がって重くならないように）。</summary>
    private const int GroupLaunchIntervalMs = 150;

    /// <summary>
    /// 項目を順に起動する（1件なら通常の起動、複数ならグループのまとめて起動）。
    /// すべて起動できたら演出の後にメニューを閉じ、起動できなかった項目があればメニューに残して知らせる。
    /// </summary>
    /// <param name="progressText">時間がかかっているときに表示する文（null なら「確認しています…」）。</param>
    /// <param name="forceNew">起動中でも新しく起動する（右クリックの「新しく起動」）。</param>
    private async void RunItems(IReadOnlyList<LaunchItem> items, FrameworkElement? source, string? progressText = null, bool forceNew = false)
    {
        if (_launching || items.Count == 0) return;
        _launching = true;
        int generation = _openGeneration;
        var slow = StartSlowNotice(progressText);
        var clock = Stopwatch.StartNew();

        // 起動中のアプリ: 1件ならそのウィンドウへ切り替える。まとめて起動では、起動中のものは起動し直さない
        var already = new List<(LaunchItem Item, LaunchResult Result)>();
        var toLaunch = items;
        if (!forceNew && _getSettings().SwitchToRunning)
        {
            if (items.Count == 1 && _running.WindowOf(items[0]) is var hwnd && hwnd != IntPtr.Zero && RunningApps.Activate(hwnd))
            {
                already.Add((items[0], LaunchResult.Ok));
                toLaunch = Array.Empty<LaunchItem>();
            }
            else if (items.Count > 1)
            {
                already.AddRange(items.Where(_running.IsRunning).Select(i => (i, LaunchResult.Ok)));
                toLaunch = items.Where(i => !_running.IsRunning(i)).ToList();
            }
        }

        // 起動と同時に演出を始める（アプリが立ち上がるまでの時間を延ばさない）
        var effect = StartLaunchEffect(source);
        UiSounds.PlayLaunch(_getSettings());
        try
        {
            var launch = Task.Run(() =>
            {
                var list = new List<(LaunchItem Item, LaunchResult Result)>(already);
                foreach (var item in toLaunch)
                {
                    if (list.Count > already.Count) System.Threading.Thread.Sleep(GroupLaunchIntervalMs);
                    list.Add((item, Launcher.Launch(item)));
                }
                return list;
            });
            if (effect != null && await Task.WhenAny(launch, effect) != launch && generation == _openGeneration)
            {
                // 起動が演出より長引いた: いつもどおり閉じられるようにし、ほかのアプリへ移っていたら閉じる
                _effectPlaying = false;
                if (!IsActive) CloseMenu();
            }
            var results = await launch;
            slow.Stop();
            if (_getSettings().HistoryEnabled)
                foreach (var (item, result) in results)
                    if (result.Success && !FolderBrowser.IsVirtual(item)) _history.Record(item.Id);
            var failed = results.Where(r => !r.Result.Success).ToList();
            if (generation != _openGeneration)
            {
                // メニューを開き直していたら、そちらには触れない（失敗だけは通知で知らせる）
                if (failed.Count > 0)
                    _notify(results.Count == 1
                        ? failed[0].Result.Error ?? L.T("起動に失敗しました")
                        : L.F("{0} 件中 {1} 件を起動しました。起動できなかった項目: ", results.Count, results.Count - failed.Count) +
                          string.Join(L.ListSeparator, failed.Select(f => f.Item.Name)) + L.F("（{0}）", failed[0].Result.Error));
                return;
            }
            if (failed.Count == 0)
            {
                if (effect != null && IsOpen)
                {
                    _effectPlaying = true;
                    await FadeOutAfterLaunch(clock.Elapsed.TotalMilliseconds);
                    if (generation != _openGeneration) return;
                }
                _effectPlaying = false;
                CloseMenu();
            }
            else
            {
                if (effect != null) CancelLaunchEffect();
                var message = results.Count == 1
                    ? failed[0].Result.Error ?? L.T("起動に失敗しました")
                    : L.F("{0} 件中 {1} 件を起動しました。起動できなかった項目: ", results.Count, results.Count - failed.Count) +
                      string.Join(L.ListSeparator, failed.Select(f => f.Item.Name)) + L.F("（{0}）", failed[0].Result.Error);
                if (IsOpen && IsActive)
                {
                    ShowMessage(message);
                }
                else
                {
                    // 起動したアプリが前面に出た・ほかのアプリへ移ったなどでメニューが閉じた（閉じる）ときは、通知で知らせる
                    // （メニューを前面に戻さない）
                    CloseMenu();
                    _notify(message);
                }
            }
        }
        finally
        {
            slow.Stop();
            if (generation == _openGeneration)
            {
                _launching = false;
                _effectPlaying = false;
            }
        }
    }

    /// <summary>まとめて起動するとき、確かめてから起動する件数（これより多いと確認する）。</summary>
    private const int GroupLaunchConfirmCount = 10;

    /// <summary>グループの直下にある、起動できる項目（リンクは参照先。中のグループは含めない）。</summary>
    private List<LaunchItem> GroupLaunchables(LaunchItem group)
    {
        var settings = _getSettings();
        return ItemTree.Children(settings, group.CategoryId, group.Id, enabledOnly: true)
            .Where(i => i.Type != ItemType.Group)
            .Select(i => ItemTree.Resolve(settings, i))
            .OfType<LaunchItem>()
            .Where(i => i.Type != ItemType.Text) // 定型文は貼り付けなので、まとめて起動はしない
            .GroupBy(i => i.Id).Select(g => g.First()) // 同じ項目へのリンクが重なっていても1回だけ
            .ToList();
    }

    /// <summary>グループの直下の項目をまとめて起動する（右クリック「まとめて起動」、Shift+クリック、Shift+Enter）。</summary>
    private void LaunchGroup(LaunchItem group, FrameworkElement? source)
    {
        // 起動中（演出中）は受け付けない（確認を出している間に先の起動が終わると、透明になったメニューが前面に残るため）
        if (_launching || _effectPlaying) return;
        CancelHover();
        var items = GroupLaunchables(group);
        if (items.Count == 0)
        {
            ShowMessage(L.F("「{0}」には、まとめて起動できる項目がありません。", group.Name), isError: false);
            return;
        }
        if (items.Count > GroupLaunchConfirmCount)
        {
            var answer = WithDialog(() => MessageBox.Show(this, L.F("「{0}」の {1} 件をまとめて起動しますか？", group.Name, items.Count),
                L.T("まとめて起動"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes));
            if (answer != MessageBoxResult.Yes) return;
        }
        RunItems(items, source, L.F("「{0}」の {1} 件を起動しています…", group.Name, items.Count));
    }

    private static bool ShiftDown => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    /// <summary>300ms 以上かかったら「確認しています…」を表示するタイマー。</summary>
    private DispatcherTimer StartSlowNotice(string? text = null)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ShowMessage(text ?? L.T("確認しています…"), isError: false);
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
        PlayRotateSound(step > 0);
    }

    private void RotateInnerBy(double delta)
    {
        if (Math.Abs(delta) < 0.001) return;
        AnimateTween(_innerTween, _innerRotation, _innerTween.Target + delta);
        PlayRotateSound(delta < 0); // 角度が減る＝時計回り側の隣が来る
    }

    /// <summary>リングを回したときの操作音（設定でオンのとき）。</summary>
    private void PlayRotateSound(bool clockwise)
    {
        _rotateSounds++;
        UiSounds.PlayRotate(_getSettings(), clockwise);
    }

    /// <summary>回転の音を鳴らした回数（矢印キーで動いたのに回転の音が鳴らなかったかを見分ける）。</summary>
    private int _rotateSounds;

    /// <summary>今のフォーカスの位置（矢印キーの前後で比べ、動いたかを見分ける）。</summary>
    private (CategoryNode?, Level, string?, int, int) FocusState() =>
        (_selected, _level, _innerSelected?.Id, _innerPath.Count, _items.Count == 0 ? -1 : FocusedIndex);

    /// <summary>回転完了後の角度（アニメーション途中でも最終値で判断する）。</summary>
    private double TargetAngle(CategoryNode node) => Mod(node.Slot * SlotAngle + _innerTween.Target, 360);

    // =====================================================================
    // 入力: キーボード
    // =====================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 閉じる途中（透明になって隠れるのを待つ間）のキーは受け取らない
        if (!IsOpen)
        {
            e.Handled = true;
            return;
        }
        // キーボードで操作している間はマウスポインターを隠す（検索中の入力・選択も含む。修飾キーだけのときは除く）
        if (e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            && !(e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt) && _drag == null)
            HidePointer();
        // Alt+Space（ホットキー）でウィンドウのシステムメニュー（移動・閉じる）を出さない。検索中も同じ
        if (e.Key == Key.System && e.SystemKey == Key.Space)
        {
            e.Handled = true;
            return;
        }
        // ドラッグ中は Esc で取り消すだけ（ほかのキーは無視）
        if (_drag != null)
        {
            if (e.Key == Key.Escape) CancelDrag();
            e.Handled = true;
            return;
        }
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
        // 開いているウィンドウのリング
        if (_windowsActive)
        {
            if (HandleWindowsKey(e.Key == Key.System ? e.SystemKey : e.Key)) e.Handled = true;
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
            case Key.F2: RenameFocused(); break;
            case Key.Tab when Keyboard.Modifiers == ModifierKeys.None: ToggleWindows(); break; // 開いているウィンドウのリング
            case Key.Tab: e.Handled = true; return;
            case Key.Escape: HandleEscape(); break;
            case Key.Back or Key.Delete or Key.Space or Key.Home or Key.End or Key.PageUp or Key.PageDown
                or Key.Insert or Key.Apps:
                e.Handled = true; // 待機中の（見えない）検索欄を書き換えないように
                return;
            case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift: // 右クリックメニューを開くキー
                e.Handled = true;
                return;
            case Key.LeftCtrl or Key.RightCtrl:
                UpdateNumberBadges(); // Ctrl を押している間は、位置の番号を出す
                return;
            case var k when DigitOf(k) is { } digit && Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                HandleNumber(digit); // Ctrl+数字: その位置の項目（テンキーの並び）
                break;
            case not Key.V when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                e.Handled = true; // Ctrl+Z（元に戻す）など。Ctrl+V（貼り付け）だけは検索を始めるため通す
                return;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// 表示した直後は、Windows がまだポインターの形を切り替えていないことがあるので、少し待って隠し直す
    /// （その間にマウスを動かしていれば、出したままにする）。
    /// </summary>
    private async Task HidePointerAfterShownAsync(int generation)
    {
        // 開いた直後は透明から浮かび上がる途中で、透明な間は Windows がポインターを後ろのウィンドウの上とみなす。
        // 浮かび上がった後に、同じ位置へポインターを置き直して、このウィンドウの上だと確かめ直させる（形が描き直される）
        foreach (int delay in new[] { 60, 200, 260 })
        {
            await Task.Delay(delay);
            if (generation != _openGeneration || !IsOpen || Mouse.OverrideCursor == null) return;
            NativeMethods.GetCursorPos(out var pt);
            NativeMethods.SetCursorPos(pt.X, pt.Y);
            HidePointer();
        }
    }

    /// <summary>開いた時刻（直後のマウスの移動を、ユーザーの操作として扱わないため）。</summary>
    private DateTime _openedAt;
    private const double OpenSettleMs = 300;

    /// <summary>キーボード操作中はマウスポインターを隠す（このアプリのウィンドウ上のみ）。</summary>
    /// <remarks>
    /// OverrideCursor だけでは、マウスが止まっている間は Windows がポインターの形を描き直さない（開いた直後など）ので、
    /// その場で消す（SetCursor。このアプリのウィンドウの上にあるときだけ効き、ほかのアプリには影響しない）。
    /// </remarks>
    private static void HidePointer()
    {
        Mouse.OverrideCursor = Cursors.None;
        NativeMethods.SetCursor(IntPtr.Zero);
    }

    /// <summary>マウスを実際に動かしたとき、またはメニューを閉じたときに再表示する。</summary>
    private static void ShowPointer()
    {
        if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
    }

    private void HandleDirection(double dir)
    {
        if (_categories.Count == 0) return;
        WithMoveSound(() => HandleDirectionCore(dir));
    }

    /// <summary>
    /// 別のリング・階層へ移ったとき（回転しないとき）も、回転と同じ音を鳴らす。
    /// 外側・中へ進むときは高い音、内側・上の階層へ戻るときは低い音。
    /// 回転の音が既に鳴ったとき・メニューが閉じたときは鳴らさない。
    /// </summary>
    private void WithMoveSound(Action act)
    {
        var before = FocusState();
        int depthBefore = CurrentDepth * 3 + (int)_level;
        int sounds = _rotateSounds;
        act();
        if (IsOpen && !_searchActive && _rotateSounds == sounds && !FocusState().Equals(before))
            PlayRotateSound(CurrentDepth * 3 + (int)_level >= depthBefore);
    }

    private void HandleDirectionCore(double dir)
    {
        CancelHover();
        if (InGroupMode)
        {
            HandleDirectionInGroup(dir);
            return;
        }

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
            // 同じ向き: 次のリングへ／フォーカス中のグループの中へ
            if (_level == Level.Category && _items.Count > 0)
            {
                _level = Level.Item;
                RefreshFocus();
            }
            else if (_level == Level.Item && FocusedNode is { CanEnter: true } group)
            {
                EnterGroup(group, keyboard: true);
            }
        }
        else if (Math.Abs(rel) > 179)
        {
            // 反対の向き: 戻る（グループの中なら1つ外側へ）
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
            // 直角の向き: 回転（↓→ は一覧の次、↑← は一覧の前がアンカーへ来る）
            int step = ListStep(dir);
            if (_level == Level.Item) RotateOuter(step);
            else RotateCategory(step > 0, anchor);
        }
    }

    /// <summary>
    /// 横の向きの矢印で、リングをどちらへ回すか: ↓ と → は次（横の一覧で下）、↑ と ← は前（一覧で上）。
    /// リングの左側・下側でも、一覧と同じ向きに動くようにする（時計回りで決めると、左側では ↓ で一覧が上へ動いてしまう）。
    /// </summary>
    private static int ListStep(double dir) => dir is 90 or 180 ? 1 : -1;

    private void HandleEnter()
    {
        // Shift+Enter: 選んでいるグループの中身をまとめて起動
        if (ShiftDown)
        {
            if (_level == Level.Item && FocusedNode is { IsGroup: true } group) LaunchGroup(group.Item, group.Shell);
            else if (_level == Level.Category && InGroupMode && _innerSelected!.Type == ItemType.Group)
                LaunchGroup(_innerSelected, InnerSelectedNode?.Shell);
            return;
        }
        if (_level == Level.Item && FocusedNode is { } node)
        {
            ActivateNode(node);
        }
        else if (_level == Level.Category && InGroupMode && !OuterHasContainer)
        {
            // 内側で選んでいるのがグループ以外なら、それを起動
            if (InnerSelectedNode is { Resolved: { } target } innerNode) RunItem(target, innerNode.Shell);
        }
        else if (_level == Level.Category && InGroupMode && InnerSelectedNode is { IsGroup: false, Resolved: { Type: ItemType.Folder } folder } folderNode)
        {
            // 内側で選んでいるフォルダ（中身を外周に並べている）は、Enter でエクスプローラーで開く（クリックと同じ）。
            // 中身へ進むのは、進んできた向きの矢印キー
            RunItem(folder, folderNode.Shell);
        }
        else if (_level == Level.Category && _items.Count > 0)
        {
            // マウスで斜めのカテゴリを選んでいたら、近い上下左右へ回してから外周へ進む
            // （斜めのままだと、次の矢印キーが外周を回さずに別のカテゴリを選んでしまうため。キー操作で選んだときと同じ形にそろえる）
            if (_selected != null && !InGroupMode && !IsCardinal(TargetAngle(_selected)))
            {
                double angle = TargetAngle(_selected);
                RotateInnerBy(NormalizeSigned(Math.Round(angle / 90, MidpointRounding.AwayFromZero) * 90 - angle));
            }
            _level = Level.Item;
            RefreshFocus();
        }
        else if (_level == Level.Home)
        {
            // ホームの Enter は「中央を押す」と同じ: 検索を空欄で開く（＝最近使った項目の一覧）
            OpenSearch("");
        }
    }

    private void HandleEscape() => WithMoveSound(HandleEscapeCore);

    private void HandleEscapeCore()
    {
        switch (_level)
        {
            case Level.Item:
                _level = Level.Category;
                RefreshFocus();
                break;
            case Level.Category:
                if (InGroupMode) SlideBack(keyboard: true);
                else GoHome();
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
        ShowPointer(); // ホイールを回したらマウスの操作に戻ったとみなす
        if (_searchActive) return; // 検索結果の一覧をスクロールさせる
        if (IsOverPanel && _drag == null) return; // 横の一覧をスクロールさせる
        if (_windowsActive)
        {
            StepWindow(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
            return;
        }
        if (_selected == null || _items.Count <= 1) return;
        RotateOuter(e.Delta < 0 ? 1 : -1);
        e.Handled = true;
        if (_drag != null) UpdateDrag(e.GetPosition(Root)); // ドラッグ中に回して、隠れていた位置へも置ける
    }

    /// <summary>
    /// ホバー展開。実際にマウスが動いたときだけ判定する
    /// （回転でアイコンが静止カーソルの下に来ても反応させない）。
    /// </summary>
    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_lastMouse is Point last && Math.Abs(p.X - last.X) < 0.5 && Math.Abs(p.Y - last.Y) < 0.5) return;
        // 開いた直後のマウスの移動は、表示・中央への移動で起きたもの（ユーザーが動かしたものではない）ので、ポインターを出さない
        if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < OpenSettleMs)
        {
            _lastMouse = CursorInWindow(); // 知らせの位置は表示前の古いことがあるので、今の本当の位置を控える
            return;
        }
        // ポインターを出すのは、実際にマウスを動かしたとき（わずかな揺れでは出さない）
        if (Mouse.OverrideCursor != null && _lastMouse is Point from && (p - from).Length < 3) return;
        _lastMouse = p;
        ShowPointer();
        if (RingsHidden) return; // リングは隠れているのでホバー展開しない
        if (HandleDragMove(e.GetPosition(Root)) || _press != null) return; // 押している間・ドラッグ中はホバー展開しない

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

        // 外周のグループにマウスを乗せると、その中へ入る（クリックで実行する項目以外はホバーで展開）
        if (HoverOuterGroup(e.GetPosition(Root), settings)) return;

        if (InGroupMode)
        {
            HoverInGroup(e.GetPosition(Root), settings);
            return;
        }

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
        if (_press != null || _drag != null) return;
        if (ShiftDown && (_hoverOuter != null || _hoverInner != null))
        {
            _hoverTimer.Start(); // Shift を離すまで待つ（その間にクリックすれば、まとめて起動）
            return;
        }
        if (_hoverOuter != null)
        {
            var outer = _hoverOuter;
            _hoverOuter = null;
            if (IsOpen && _items.Contains(outer) && ItemAt(Mouse.GetPosition(Root)) == outer) EnterGroup(outer, keyboard: false);
            return;
        }
        if (_hoverInner != null)
        {
            var inner = _hoverInner;
            _hoverInner = null;
            if (IsOpen && InGroupMode && InnerItemAt(Mouse.GetPosition(Root)) == inner) SelectInnerSibling(inner);
            return;
        }
        var node = _hoverCandidate;
        _hoverCandidate = null;
        if (node == null || !IsOpen) return;
        if (CategoryAt(Mouse.GetPosition(Root)) != node) return;
        SelectCategory(node);
    }

    private void CancelHover()
    {
        _hoverTimer.Stop();
        _hoverCandidate = null;
        _hoverInner = null;
        _hoverOuter = null;
    }

    /// <summary>外周のグループへのホバー。グループの上なら待ち時間の後に中へ入る。扱ったら true。</summary>
    private bool HoverOuterGroup(Point p, AppSettings settings)
    {
        var node = ItemAt(p);
        if (node == null || !node.CanEnter)
        {
            if (_hoverOuter != null) CancelHover(); // グループから離れたら取り消す
            return false;
        }
        if (node == _hoverOuter) return true;

        CancelHover();
        _hoverOuter = node;
        _hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(settings.HoverDelayMs, OuterGroupHoverMinMs));
        _hoverTimer.Start();
        return true;
    }

    private CategoryNode? CategoryAt(Point p)
    {
        if (InGroupMode) return null; // 階層表示中はカテゴリのリングを隠している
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
        if (!IsOpen)
        {
            if (IsVisible) e.Handled = true; // 閉じる途中の入力は受け取らない（見えない検索を始めない）
            return;
        }
        if (string.IsNullOrEmpty(e.Text)) return;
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

        e.Handled = true;
        if (char.IsWhiteSpace(c)) return; // 空白では検索を始めない（待機中の検索欄にも入れない）
        OpenSearch(e.Text);
    }

    /// <summary>
    /// 検索を始める。keepInput のときは、待機中の検索欄に打ち始めた入力（日本語の変換中の文字など）をそのまま続ける。
    /// </summary>
    private void OpenSearch(string initialText, bool keepInput = false)
    {
        if (_searchActive) return;
        ResetWindows(); // ウィンドウのリングで文字を打ったときも検索へ
        CancelHover();
        HideMessage();
        _searchActive = true;
        if (_getSettings().SearchStartMenuApps) _apps.RefreshIfStale(TimeSpan.FromMinutes(5));

        var prev = _selected;
        _selected = null;
        _level = Level.Home;
        ResetGroupMode();
        if (prev != null) ApplyCategoryStyle(prev);
        ClearItems();

        SetRingsVisible(false);
        AnimateDisc(1.0);
        _search.Visibility = Visibility.Visible;
        _search.IsHitTestVisible = true;
        if (AnimationEnabled) Animate(_search, OpacityProperty, 0, 1);
        else SetNow(_search, OpacityProperty, 1);
        if (keepInput) _search.Reveal();
        else _search.Start(initialText);
    }

    /// <summary>
    /// リングを表示している間の入力先: 見えない検索欄（待機）。
    /// 日本語入力がオンでも、打ち始めた文字の変換が最初から検索欄の中で行われ、表示されるようになる。
    /// </summary>
    private void FocusForTyping()
    {
        if (_searchActive)
        {
            _search.FocusQuery();
            return;
        }
        SetNow(_search, OpacityProperty, 0);
        _search.IsHitTestVisible = false;
        _search.Visibility = Visibility.Visible;
        _search.Standby();
    }

    /// <summary>最近使った項目（新しい順）。削除・非表示にした項目と、カテゴリが無くなった項目は除く。</summary>
    private IReadOnlyList<RecentItem> RecentItems()
    {
        var settings = _getSettings();
        if (!settings.HistoryEnabled || !settings.ShowRecent) return Array.Empty<RecentItem>();

        var items = settings.Items.Where(i => i.Enabled && ItemTree.IsLaunchable(i)).GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        var categories = settings.Categories.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var list = new List<RecentItem>();
        var apps = settings.SearchStartMenuApps
            ? _apps.Apps.GroupBy(a => a.HistoryId).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<string, CatalogApp>();
        foreach (var entry in _history.Entries)
        {
            if (items.TryGetValue(entry.ItemId, out var item) && categories.ContainsKey(item.CategoryId))
                list.Add(new RecentItem(item, ItemTree.LocationLabel(settings, item), entry.LaunchedAt));
            else if (apps.TryGetValue(entry.ItemId, out var app))
                list.Add(new RecentItem(app.ToItem(), L.T("スタートメニューのアプリ"), entry.LaunchedAt));
            else continue;
            if (list.Count >= MaxRecentShown) break;
        }
        return list;
    }

    private const int MaxRecentShown = 20;

    /// <summary>
    /// 検索: スタートメニューのアプリ（登録していないもの）。登録済みと同じ対象のもの、登録済みの「アプリ」と同じ名前のものは出さない。
    /// 名前で除くのはアプリの項目だけ（URL の「YouTube」を登録していても、ブラウザでインストールした YouTube のアプリは出す）。
    /// </summary>
    private IReadOnlyList<LaunchItem> SearchApps(string query)
    {
        var settings = _getSettings();
        if (!settings.SearchStartMenuApps) return Array.Empty<LaunchItem>();
        var registered = settings.Items.Where(ItemTree.IsLaunchable).ToList();
        var skipNames = new HashSet<string>(registered.Where(i => i.Type == ItemType.App).Select(i => i.Name), StringComparer.CurrentCultureIgnoreCase);
        var skipTargets = new HashSet<string>(registered.Select(i => i.Target), StringComparer.OrdinalIgnoreCase);
        return ItemSearch.SearchApps(_apps.Apps.Where(a => !skipTargets.Contains(a.Target)), query, skipNames, MaxAppResults)
            .Select(a => a.ToItem())
            .ToList();
    }

    /// <summary>検索を閉じてホームに戻る。</summary>
    private void CloseSearch()
    {
        if (!_searchActive) return;
        ResetSearch();
        AnimateDisc(HomeDiscScale);
        RefreshFocus();
        FocusForTyping();
    }

    /// <summary>アニメーションなしで検索を終える（メニューを開き直すときなど）。</summary>
    private void ResetSearch()
    {
        if (!_searchActive) return;
        _searchActive = false;
        SetNow(_search, OpacityProperty, 0);
        _search.IsHitTestVisible = false;
        SetRingsVisible(true);
    }

    private void SetRingsVisible(bool visible)
    {
        if (!visible) _homeLayer.Visibility = Visibility.Collapsed;
        var v = visible ? Visibility.Visible : Visibility.Collapsed;
        _innerLayer.Visibility = visible && !InGroupMode ? Visibility.Visible : Visibility.Collapsed;
        _innerItemsLayer.Visibility = visible && InGroupMode ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            _spoke.Visibility = Visibility.Collapsed;
            _trail.Visibility = Visibility.Collapsed;
            _panel.Visibility = Visibility.Collapsed;
            HideNameOverlay();
            HideNumberBadges();
        }
        _innerRing.Visibility = v;
        _hub.Visibility = v;
        _planet.Visibility = visible && _planetShown ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            _categoryFocusRing.Visibility = Visibility.Collapsed;
            _categoryPlanet.Visibility = Visibility.Collapsed;
            _itemPlanet.Visibility = Visibility.Collapsed;
        }
    }

    // =====================================================================
    // 入力: 右クリック（その場で編集）
    // =====================================================================

    private void OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_drag != null || _launching || _effectPlaying) return;
        if (_searchActive)
        {
            ShowSearchContextMenu();
            return;
        }
        if (_windowsActive) return;
        CancelHover();
        var p = e.GetPosition(Root);

        // 横の一覧の行は、リングの同じ項目と同じメニュー（行の無い所では出さない）
        var panelNode = PanelNodeAt(e.OriginalSource);
        if (IsOverPanel && panelNode == null) return;
        var node = panelNode as ItemNode ?? (IsOverPanel ? null : ItemAt(p) ?? InnerItemAt(p) ?? ItemLabelAt(p));
        if (node != null)
        {
            var it = node.Item;
            if (FolderBrowser.IsVirtual(it))
            {
                // フォルダの中身は登録項目ではないので、編集・削除・リンクはできない
                ShowContextMenu(
                    ("\uE768", it.Type == ItemType.Folder ? L.T("エクスプローラーで開く") : L.T("開く"), () => RunItem(it, node.Shell), true),
                    ("\uE838", L.T("対象の場所を開く"), () => OpenLocation(it), !FolderBrowser.IsMore(it)),
                    ("\uE8AC", L.T("名前の変更 (F2)"), () => RenameNode(node), CanRename(it)));
                return;
            }
            if (node.IsGroup)
            {
                ShowContextMenu(
                    ("\uE768", L.T("まとめて起動（Shift+クリック）"), () => LaunchGroup(it, node.Shell), GroupLaunchables(it).Count > 0),
                    ("\uE8E5", L.T("開く"), () => OpenGroupNode(node), true),
                    ("\uE70F", L.T("グループを編集..."), () => EditGroup(it), true),
                    ("\uE8AC", L.T("名前の変更 (F2)"), () => RenameNode(node), true),
                    null,
                    ("\uE74D", L.T("グループを削除..."), () => DeleteItem(it), true));
            }
            else if (node.Resolved!.Type == ItemType.Text)
            {
                var text = node.Resolved!;
                bool isLink = it.Type == ItemType.Link;
                ShowContextMenu(
                    ("\uE77F", L.T("貼り付け"), () => PasteText(text, copyOnly: false), true),
                    ("\uE8C8", L.T("コピーだけ"), () => PasteText(text, copyOnly: true), true),
                    ("\uE70F", isLink ? L.T("リンク元を編集...") : L.T("編集..."), () => EditItem(text), true),
                    ("\uE71B", L.T("ほかの場所にリンク..."), () => LinkElsewhere(text), true),
                    ("\uE8AC", L.T("名前の変更 (F2)"), () => RenameNode(node), true),
                    null,
                    isLink
                        ? ("\uE711", L.T("リンクを外す"), () => DeleteItem(it), true)
                        : ("\uE74D", L.T("削除..."), () => DeleteItem(it), true));
            }
            else
            {
                var target = node.Resolved!;
                bool isLink = it.Type == ItemType.Link;
                ShowContextMenu(
                    ("\uE768", _running.IsRunning(target) && _getSettings().SwitchToRunning ? L.T("ウィンドウに切り替え") : L.T("起動"), () => RunItem(target, node.Shell), true),
                    ("\uE8A7", L.T("新しく起動"), () => RunItem(target, node.Shell, forceNew: true), _running.IsRunning(target) && _getSettings().SwitchToRunning),
                    ("\uE7EF", L.T("管理者として実行"), () => RunAsAdmin(target, node.Shell), target.Type is ItemType.App or ItemType.Command && !target.RunAsAdmin),
                    ("\uE70F", isLink ? L.T("リンク元を編集...") : L.T("編集..."), () => EditItem(target), true),
                    ("\uE838", L.T("対象の場所を開く"), () => OpenLocation(target), target.Type != ItemType.Url),
                    ("\uE71B", L.T("ほかの場所にリンク..."), () => LinkElsewhere(target), true),
                    ("\uE8AC", L.T("名前の変更 (F2)"), () => RenameNode(node), true),
                    null,
                    isLink
                        ? ("\uE711", L.T("リンクを外す"), () => DeleteItem(it), true)
                        : ("\uE74D", L.T("削除..."), () => DeleteItem(it), true));
            }
            return;
        }

        var cat = panelNode as CategoryNode ?? (IsOverPanel ? null : CategoryAt(p));
        if (cat != null)
        {
            var c = cat.Category;
            ShowContextMenu(
                ("\uE710", L.F("「{0}」に項目を追加...", c.Name), () => AddItem(c.Id, null), true),
                ("\uE8F4", L.T("グループを追加..."), () => AddGroup(c.Id, null), true),
                ("\uE70F", L.T("カテゴリを編集..."), () => EditCategory(c, cat.Slot), true),
                ("\uE8AC", L.T("名前の変更 (F2)"), () => RenameCategory(c), true),
                null,
                ("\uE74D", L.T("カテゴリを削除..."), () => DeleteCategory(c), true));
            return;
        }

        int? emptySlot = EmptySlotAt(p);
        if (emptySlot != null)
        {
            int slot = emptySlot.Value;
            ShowContextMenu(("", L.F("{0}にカテゴリを追加...", CategoryEditDialog.DirectionNames[slot]), () => EditCategory(null, slot), true));
            return;
        }

        double dx = p.X - Center, dy = p.Y - Center;
        double r = Math.Sqrt(dx * dx + dy * dy);
        if (_selected != null && r > InnerRadius + CategoryRadius + 8 && r <= DiscRadiusFull && InFolder)
        {
            ShowContextMenu(("\uE713", L.T("設定を開く..."), OpenSettingsFromMenu, true));
            return;
        }
        if (_selected != null && r > InnerRadius + CategoryRadius + 8 && r <= DiscRadiusFull)
        {
            var c = _selected.Category;
            var g = CurrentGroupId;
            var where = ContainerLabel(_getSettings(), c.Id, g);
            ShowContextMenu(
                ("\uE710", L.F("「{0}」に項目を追加...", where), () => AddItem(c.Id, g), true),
                ("\uE8F4", L.T("グループを追加..."), () => AddGroup(c.Id, g), true),
                ("\uE71B", L.T("リンクを追加..."), () => AddLinkHere(c.Id, g), true),
                null,
                ("\uE713", L.T("設定を開く..."), OpenSettingsFromMenu, true));
            return;
        }

        ShowContextMenu(("", L.T("設定を開く..."), OpenSettingsFromMenu, true));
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
            mi.Click += (_, _) =>
            {
                _contextMenuOpen = false;
                Dispatcher.BeginInvoke(action, DispatcherPriority.Background);
            };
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

    /// <summary>
    /// 項目名（アイコンの下の文字）の上にある外周の項目。右クリックだけで使う（名前の上でも「編集...」などが出るように）。
    /// マウスを乗せたときの判定には使わない（名前の上を通るだけでグループが開かないように）。
    /// </summary>
    private ItemNode? ItemLabelAt(Point p)
    {
        foreach (var node in _items)
        {
            if (!node.Shell.IsHitTestVisible || node.LabelPill.ActualWidth <= 0) continue;
            double left = Canvas.GetLeft(node.LabelHost) + (node.LabelHost.Width - node.LabelPill.ActualWidth) / 2;
            double top = Canvas.GetTop(node.LabelHost);
            if (p.X >= left && p.X <= left + node.LabelPill.ActualWidth && p.Y >= top && p.Y <= top + node.LabelPill.ActualHeight)
                return node;
        }
        return null;
    }

    private int? EmptySlotAt(Point p)
    {
        if (InGroupMode) return null;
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
        ShowPointer(); // キー操作で隠していても、ダイアログの上では見えるように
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
                FocusForTyping();
            }
        }
    }

    private bool EnsureEditable()
    {
        if (_canEdit()) return true;
        ShowMessage(L.T("設定画面を開いている間は、メニューからは編集できません。"));
        return false;
    }

    /// <summary>設定の複製を編集して保存し、表示を作り直す。保存できたら true（失敗したらメッセージを出して false）。</summary>
    private bool ApplyEdit(Action<AppSettings> mutate, string? showCategoryId, string? showGroupId = null)
    {
        // 編集画面を開いている間に設定画面が開かれていたら、上書きし合わないよう保存しない
        if (!EnsureEditable()) return false;
        var next = SettingsStore.Clone(_getSettings());
        mutate(next);
        ItemTree.Normalize(next);
        var error = _applySettings(next);
        if (error != null)
        {
            ShowMessage(error);
            return false;
        }
        RebuildAfterEdit(showCategoryId, showGroupId);
        return true;
    }

    /// <summary>今表示しているまとまり（カテゴリ・グループ）のまま作り直す。</summary>
    private bool ApplyEditHere(Action<AppSettings> mutate) =>
        ApplyEdit(mutate, _selected?.Category.Id, CurrentGroupId);

    private void RebuildAfterEdit(string? categoryId, string? groupId)
    {
        var prev = _selected;
        _selected = null;
        ResetGroupMode();
        BuildHomeNodes();
        var settings = _getSettings();
        BuildCategoryNodes(settings);
        ClearItems();

        var node = categoryId == null ? null : _categories.FirstOrDefault(c => c.Category.Id == categoryId);
        if (node != null)
        {
            SelectCategory(node);
            // 開いていたグループが残っていれば、その中に戻る
            var group = groupId == null ? null : settings.Items.FirstOrDefault(i =>
                i.Id == groupId && i.Type == ItemType.Group && i.CategoryId == categoryId);
            if (group != null)
            {
                // 外側から順にグループへ入り直す
                foreach (var g in ItemTree.Ancestors(settings, group))
                {
                    var groupNode = _items.FirstOrDefault(n => n.Item.Id == g.Id);
                    if (groupNode == null) break;
                    EnterGroup(groupNode, keyboard: false);
                }
            }
        }
        else
        {
            if (prev != null) AnimateDisc(HomeDiscScale);
            _level = Level.Home;
            RefreshFocus();
        }

        // 検索中に編集・登録した場合（検索結果の右クリックなど）は、リングを隠したまま検索を続ける
        if (_searchActive)
        {
            SetRingsVisible(false);
            AnimateDisc(1.0);
        }
    }

    private static string ContainerLabel(AppSettings s, string categoryId, string? groupId) =>
        ItemTree.Containers(s).FirstOrDefault(c => c.CategoryId == categoryId && c.GroupId == groupId)?.Label ?? "";

    /// <summary>検索結果の右クリック: 起動、スタートメニューのアプリはリングに登録、登録項目は編集。</summary>
    private void ShowSearchContextMenu()
    {
        var item = _search.ItemUnderMouse();
        if (item == null) return;
        if (CatalogApp.IsCatalogItem(item))
            ShowContextMenu(
                ("\uE768", L.T("起動"), () => RunItem(item), true),
                ("\uE710", L.T("リングに登録..."), () => RegisterApp(item), true));
        else
            ShowContextMenu(
                ("\uE768", L.T("起動"), () => RunItem(item), true),
                ("\uE70F", L.T("編集..."), () => EditItem(item), true));
    }

    /// <summary>スタートメニューのアプリを、入力済みの追加画面から登録する。</summary>
    private void RegisterApp(LaunchItem app)
    {
        if (!EnsureEditable()) return;
        var settings = _getSettings();
        var first = settings.Categories.OrderBy(c => c.Slot).FirstOrDefault();
        if (first == null)
        {
            ShowMessage(L.T("先にカテゴリを作ってください（ホームで空いている方向を右クリック）。"), isError: false);
            return;
        }
        var template = new LaunchItem { Id = "", Name = app.Name, Type = ItemType.App, Target = app.Target };
        var dlg = new ItemEditDialog(template, ItemTree.Containers(settings), first.Id, null) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var item = dlg.Result;
        item.Id = Guid.NewGuid().ToString("N");
        bool saved = ApplyEdit(s =>
        {
            item.Order = ItemTree.NextOrder(s, item.CategoryId, item.ParentId);
            s.Items.Add(item);
        }, null);
        if (saved)
        {
            ShowMessage(L.F("「{0}」を「{1}」に登録しました。", item.Name, ContainerLabel(_getSettings(), item.CategoryId, item.ParentId)), isError: false);
            _search.RefreshResults();
        }
    }

    private void AddItem(string categoryId, string? groupId)
    {
        if (!EnsureEditable()) return;
        var dlg = new ItemEditDialog(null, ItemTree.Containers(_getSettings()), categoryId, groupId) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var item = dlg.Result;
        item.Id = Guid.NewGuid().ToString("N");
        ApplyEditHere(s =>
        {
            item.Order = ItemTree.NextOrder(s, item.CategoryId, item.ParentId);
            s.Items.Add(item);
        });
    }

    /// <summary>項目（リンクの場合はリンク元）を編集する。</summary>
    private void EditItem(LaunchItem item)
    {
        if (!EnsureEditable()) return;
        var dlg = new ItemEditDialog(item, ItemTree.Containers(_getSettings()), item.CategoryId, item.ParentId) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        var edited = dlg.Result;
        ApplyEditHere(s =>
        {
            int index = s.Items.FindIndex(i => i.Id == item.Id);
            if (index < 0) return;
            if (edited.CategoryId != item.CategoryId || edited.ParentId != item.ParentId)
                edited.Order = ItemTree.NextOrder(s, edited.CategoryId, edited.ParentId);
            s.Items[index] = edited;
        });
        if (_searchActive) _search.RefreshResults();
    }

    /// <summary>項目・グループの削除、またはリンクを外す。消える中身とリンクの件数を確認してから行う。</summary>
    private void DeleteItem(LaunchItem item)
    {
        if (!EnsureEditable()) return;
        string title, message;
        if (item.Type == ItemType.Link)
        {
            title = L.T("リンクを外す");
            message = L.T("このリンクを外しますか？\n（リンク元の項目はそのまま残ります）");
        }
        else
        {
            var (contents, links) = ItemTree.CountDeletion(_getSettings(), item);
            bool isGroup = item.Type == ItemType.Group;
            title = isGroup ? L.T("グループの削除") : L.T("項目の削除");
            message = isGroup ? L.F("グループ「{0}」を削除しますか？", item.Name) : L.F("「{0}」を削除しますか？", item.Name);
            if (contents > 0) message += L.F("\n中の項目 {0} 件も削除されます。", contents);
            if (links > 0) message += L.F("\nほかの場所にあるリンク {0} 件も削除されます。", links);
            message += L.T("\n（登録先のファイルやフォルダ自体は削除されません）");
        }
        var answer = WithDialog(() => MessageBox.Show(this, message, title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No));
        if (answer != MessageBoxResult.Yes) return;

        ApplyEditHere(s =>
        {
            var target = s.Items.FirstOrDefault(i => i.Id == item.Id);
            if (target != null) ItemTree.Delete(s, target);
        });
    }

    private void AddGroup(string categoryId, string? groupId)
    {
        if (!EnsureEditable()) return;
        if (ItemTree.Depth(_getSettings(), groupId) >= ItemTree.MaxGroupDepth)
        {
            ShowMessage(ItemTree.GroupDepthMessage, isError: false);
            return;
        }
        var location = ContainerLabel(_getSettings(), categoryId, groupId);
        var dlg = new CategoryEditDialog(L.T("グループの追加"), location, null, null) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        ApplyEditHere(s => s.Items.Add(new LaunchItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CategoryId = categoryId,
            ParentId = groupId,
            Type = ItemType.Group,
            Name = dlg.CategoryName,
            Icon = dlg.Glyph,
            Color = dlg.Color,
            Order = ItemTree.NextOrder(s, categoryId, groupId),
        }));
    }

    private void EditGroup(LaunchItem group)
    {
        if (!EnsureEditable()) return;
        var settings = _getSettings();
        var location = ContainerLabel(settings, group.CategoryId, group.ParentId);
        var dlg = new CategoryEditDialog(L.T("グループの編集"), location, group.Name, group.Icon ?? ItemTree.GroupGlyph, group.Color) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true) return;

        ApplyEditHere(s =>
        {
            var g = s.Items.FirstOrDefault(i => i.Id == group.Id);
            if (g == null) return;
            g.Name = dlg.CategoryName;
            g.Icon = dlg.Glyph;
            g.Color = dlg.Color;
        });
    }

    /// <summary>今のまとまりに、既存の項目へのリンクを置く。</summary>
    private void AddLinkHere(string categoryId, string? groupId)
    {
        if (!EnsureEditable()) return;
        var settings = _getSettings();
        var entries = settings.Items
            .Where(ItemTree.IsLaunchable)
            .Select(i => new PickEntry(i.Name, ItemTree.LocationLabel(settings, i), i.Id))
            .OrderBy(e => e.SubText).ThenBy(e => e.Text)
            .ToList();
        var dlg = new PickDialog(L.T("リンクを追加"),
            L.F("「{0}」に置く項目を選んでください。", ContainerLabel(settings, categoryId, groupId)), entries) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true || dlg.SelectedTag is not string targetId) return;
        CreateLink(targetId, categoryId, groupId);
    }

    /// <summary>項目を、ほかのまとまりにリンクとして置く（お気に入りへの追加など）。</summary>
    private void LinkElsewhere(LaunchItem target)
    {
        if (!EnsureEditable()) return;
        var entries = ItemTree.Containers(_getSettings())
            .Select(c => new PickEntry(c.Label, c.GroupId == null ? L.T("カテゴリ") : L.T("グループ"), c))
            .ToList();
        var dlg = new PickDialog(L.T("ほかの場所にリンク"), L.F("「{0}」を置く場所を選んでください。", target.Name), entries) { Owner = this };
        if (WithDialog(() => dlg.ShowDialog()) != true || dlg.SelectedTag is not Container c) return;
        CreateLink(target.Id, c.CategoryId, c.GroupId);
    }

    private void CreateLink(string targetId, string categoryId, string? groupId)
    {
        var settings = _getSettings();
        var target = settings.Items.FirstOrDefault(i => i.Id == targetId);
        if (target == null) return;
        bool exists = ItemTree.Children(settings, categoryId, groupId)
            .Any(i => i.Id == targetId || (i.Type == ItemType.Link && i.LinkTargetId == targetId));
        if (exists)
        {
            ShowMessage(L.F("「{0}」には、すでに「{1}」があります。", ContainerLabel(settings, categoryId, groupId), target.Name), isError: false);
            return;
        }
        bool saved = ApplyEditHere(s => s.Items.Add(new LaunchItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CategoryId = categoryId,
            ParentId = groupId,
            Type = ItemType.Link,
            LinkTargetId = targetId,
            Name = target.Name,
            Order = ItemTree.NextOrder(s, categoryId, groupId),
        }));
        if (saved) ShowMessage(L.F("「{0}」を「{1}」にリンクしました。", target.Name, ContainerLabel(_getSettings(), categoryId, groupId)), isError: false);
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
            cat.Color = dlg.Color;
        }, id);
    }

    private void DeleteCategory(Category category)
    {
        if (!EnsureEditable()) return;
        int count = _getSettings().Items.Count(i => i.CategoryId == category.Id);
        var message = count > 0
            ? L.F("カテゴリ「{0}」を削除しますか？\n登録されている項目 {1} 件も削除されます。\n（登録先のファイルやフォルダ自体は削除されません）", category.Name, count)
            : L.F("カテゴリ「{0}」を削除しますか？", category.Name);
        var answer = WithDialog(() => MessageBox.Show(this, message, L.T("カテゴリの削除"),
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
        int generation = _openGeneration;
        // 存在確認はネットワーク上だと長く待つことがあるため裏で行う
        var slow = StartSlowNotice();
        string? path = await Task.Run(() => item.Type == ItemType.Folder
            ? (System.IO.Directory.Exists(target) ? target.TrimEnd('\\') : null)
            : IconProvider.ResolvePath(target));
        slow.Stop();
        if (generation != _openGeneration) return; // 待つ間にメニューを開き直していたら何もしない

        if (path == null)
        {
            ShowMessage(L.F("場所が見つかりません: {0}", target));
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
            ShowMessage(L.F("場所を開けませんでした: {0}", ex.Message));
        }
    }

    private void OpenSettingsFromMenu()
    {
        // 右クリックメニューの「設定を開く」から: そのメニューは閉じるところなので、編集中の扱いを先に外す
        // （閉じた通知が遅れて届くと、設定画面が「メニューで編集中」として開けないため）
        _contextMenuOpen = false;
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
        foreach (var node in _innerNodes) ApplyInnerStyle(node);
        _categoryFocusRing.Visibility = _selected != null && _level == Level.Category ? Visibility.Visible : Visibility.Collapsed;
        _itemFocusRing.Visibility = _level == Level.Item && FocusedIndex >= 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFocusPlanets();
        LayoutInner();
        LayoutInnerItems();
        LayoutOuter();
        UpdateHub();
        UpdateHomeLayer();
        if (_badgeLayer.Visibility == Visibility.Visible) UpdateNumberBadges();
    }

    private void ApplyCategoryStyle(CategoryNode node)
    {
        var state = node == _selected
            ? (_level == Level.Item ? NodeState.Selected : NodeState.Focused)
            : node.Shell.IsMouseOver ? NodeState.Hover : NodeState.Normal;

        ApplyShellState(node.Shell, state, NodeStroke, node.State, node.Tint);
        node.State = state;
        node.Shell.Opacity = _selected != null && node != _selected && state != NodeState.Hover ? DimOpacity : 1;
        // 色を付けたカテゴリは、塗りの色に合わせて読みやすい文字色にする
        node.Glyph.Foreground = state switch
        {
            NodeState.Focused => node.Tint is { } t ? OnTint(t) : TextOnFocus,
            NodeState.Selected => node.Tint != null ? TextMain : Accent,
            _ => TextMain,
        };
        node.Label.Foreground = state switch
        {
            NodeState.Focused => node.Tint is { } t2 ? OnTint(t2) : TextOnFocus,
            NodeState.Selected => node.Tint != null ? TextMain : Accent,
            _ => TextDim,
        };
    }

    private void ApplyItemStyle(ItemNode node)
    {
        bool focused = _level == Level.Item && node.Index == FocusedIndex;
        var state = focused ? NodeState.Focused : node.Shell.IsMouseOver ? NodeState.Hover : NodeState.Normal;

        ApplyShellState(node.Shell, state, node.BaseStroke, node.State, node.Tint);
        node.State = state;
        // 色を付けた項目は、選んでいる間も同じ色（名前の下地も同じ色）にして、どの項目を選んでいるか分かるようにする
        node.LabelPill.Background = !focused ? null : node.Tint is { } t ? Solid(t) : FocusFill;
        node.Label.Foreground = !focused ? TextMain : node.Tint is { } t2 ? OnTint(t2) : TextOnFocus;
        SetShellGlyphs(node.Shell, focused && node.Tint is { } t3 ? OnTint(t3) : null);
        node.Label.FontWeight = focused ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <param name="tint">項目・グループ・カテゴリで指定した色。あれば、ふだんは薄く塗って太い枠にし、選んでいる間はその色で塗る。</param>
    private void ApplyShellState(Border shell, NodeState state, Brush baseStroke, NodeState? previous, Color? tint = null)
    {
        if (tint is { } t)
        {
            shell.Background = state switch
            {
                NodeState.Hover => Solid(t, 0x5C),
                NodeState.Selected => Solid(t, 0x8C),
                NodeState.Focused => Brushes.Transparent, // 下の惑星（その色）を見せる
                _ => Solid(t, 0x3D),
            };
            shell.BorderBrush = state == NodeState.Focused ? FocusStroke : Solid(t);
            shell.BorderThickness = new Thickness(state == NodeState.Focused ? 2 : 2.5);
        }
        else
        {
            shell.Background = state switch
            {
                NodeState.Hover => HoverFill,
                NodeState.Selected => SelectedFill,
                NodeState.Focused => Brushes.Transparent, // 下の惑星（フォーカスの青）を見せる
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
        }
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
        UpdateTrail();
        UpdatePanel();
        UpdateSpoke();
        _hub.Cursor = Cursors.Hand;
        UpdatePlanet(_selected == null);
        SetHubTextOnPlanet(_selected == null && !_hubHover);
        if (_selected == null)
        {
            if (_hubHover)
            {
                _hub.Background = HoverFill;
                _hubGlyph.Text = ""; // 検索
                _hubGlyph.Visibility = Visibility.Visible;
                _hubTitle.Text = L.T("検索");
                _hubSub.Text = "";
                return;
            }
            _hubGlyph.Visibility = Visibility.Collapsed;
            _hubTitle.Text = "Desk-Orbis";
            _hubSub.Text = L.T("文字入力で検索\nEnter で履歴");
            _hub.Background = Brushes.Transparent; // 後ろの惑星を見せる
            return;
        }

        bool inGroup = InGroupMode;
        if (_hubHover)
        {
            // カテゴリの直下でもグループの中でも、クリックでホームへ（1段戻るのは軌跡バーか Esc）
            _hub.Background = HoverFill;
            _hubGlyph.Text = "\uE80F";
            _hubGlyph.Visibility = Visibility.Visible;
            _hubTitle.Text = L.T("ホームへ");
            _hubSub.Text = "";
            return;
        }

        _hub.Background = NodeFill;
        _hubGlyph.Visibility = Visibility.Collapsed;
        _hubTitle.Text = inGroup ? (InnerSelectedNode?.DisplayName ?? _innerSelected!.Name) : _selected.Category.Name;
        string parentName = _innerPath.Count > 0 ? _innerPath[^1].Item.Name : _selected.Category.Name;
        int n = _items.Count;
        _hubSub.Text = !OuterHasContainer ? L.T("Enter で起動")
            : n == 0 ? L.T("項目がありません")
            : _level == Level.Item && FocusedNode is { } focused ? focused.DisplayName
            : n > RingSlots ? $"{FocusedIndex + 1} / {n}"
            : inGroup ? L.F("{0} の中", parentName)
            : "";
    }

    // =====================================================================
    // つながりの線と軌跡（案B）
    // =====================================================================

    /// <summary>
    /// ハブから、内側で選んでいる項目の向きへまっすぐ線を引く（外周の中身があれば外周まで）。
    /// 終点を外周の項目そのものではなく「同じ向きの外周の位置」にするので、リングを回しても折れ曲がらない。
    /// </summary>
    private void UpdateSpoke()
    {
        if (_selected == null || RingsHidden)
        {
            _spoke.Visibility = Visibility.Collapsed;
            return;
        }

        double angle;
        if (InGroupMode)
        {
            if (InnerSelectedNode is not { } sel)
            {
                _spoke.Visibility = Visibility.Collapsed;
                return;
            }
            angle = InnerNodeAngle(sel);
        }
        else
        {
            angle = _selected.Slot * SlotAngle + _innerRotation;
        }

        // 外周の中身があれば外周まで。階層を移る動きの間は、外周の動きに合わせて伸び縮みする
        double end = InnerRadius;
        if (OuterHasContainer && _items.Count > 0)
            end = _transition is Transition.Enter or Transition.Back
                ? Lerp(InnerRadius, OuterRadius, _transProgress)
                : OuterRadius;

        var (x1, y1) = Polar(HubRadius, angle);
        var (x2, y2) = Polar(end, angle);
        foreach (var line in new[] { _spokeBase, _spokeFlow })
        {
            line.X1 = x1;
            line.Y1 = y1;
            line.X2 = x2;
            line.Y2 = y2;
        }
        _spoke.Visibility = Visibility.Visible;
    }

    // =====================================================================
    // 円の色と星のきらめき
    // =====================================================================

    /// <summary>設定の色・濃さ・星の有無を反映する（メニューを開くたび）。</summary>
    private void ApplyAppearance()
    {
        var s = _getSettings();
        _disc.Fill = Palette.IsLight
            ? BuildDiscFill(s.DiscColorLight, s.DiscOpacity, AppearancePresets.DefaultLightDiscColor)
            : BuildDiscFill(s.DiscColor, s.DiscOpacity, AppearancePresets.DefaultDiscColor);
        _starLayer.Visibility = s.StarEffect ? Visibility.Visible : Visibility.Collapsed;
        if (s.StarEffect && s.Animation) StartStars();
        else StopStars();
    }

    /// <summary>円の塗り。中心をわずかに明るくしたグラデーションで奥行きを出す。</summary>
    private static Brush BuildDiscFill(string color, int opacityPercent, string fallback)
    {
        if (!AppearancePresets.TryParseRgb(color, out var r, out var g, out var b))
            AppearancePresets.TryParseRgb(fallback, out r, out g, out b);
        byte a = (byte)Math.Round(Math.Clamp(opacityPercent, 50, 100) * 2.55);
        static byte Lighten(byte v) => (byte)Math.Min(255, v + (255 - v) * 0.08);

        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.42),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(a, Lighten(r), Lighten(g), Lighten(b)), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(a, r, g, b), 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// 星を配置する（位置は毎回同じになるよう乱数の種を固定）。
    /// 淡い星雲のにじみ、またたく小さな星、十字に光る明るい星の3種類。
    /// </summary>
    private void BuildStars()
    {
        var rng = new Random(20261128);
        double R = DiscRadiusFull;
        Point RandomPoint(double margin)
        {
            double rr = (R - margin) * Math.Sqrt(rng.NextDouble());
            double th = rng.NextDouble() * Math.PI * 2;
            return new Point(R + rr * Math.Cos(th), R + rr * Math.Sin(th));
        }

        // 星雲（動かない淡いにじみ）
        var nebulaColors = new[] { Color.FromRgb(0x6A, 0x5A, 0xFF), Color.FromRgb(0x3A, 0x9B, 0xFF), Color.FromRgb(0xC0, 0x5A, 0xD8) };
        foreach (var c in nebulaColors)
        {
            double size = 220 + rng.NextDouble() * 160;
            var p = RandomPoint(size / 3);
            var fill = new RadialGradientBrush(Color.FromArgb(0x26, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            fill.Freeze();
            var blob = new Ellipse { Width = size, Height = size, Fill = fill };
            Place(blob, p.X - size / 2, p.Y - size / 2);
            _starLayer.Children.Add(blob);
        }

        // またたく小さな星
        for (int i = 0; i < StarCount; i++)
        {
            double d = 0.9 + rng.NextDouble() * 1.8;
            var brush = Palette.StarTints[rng.Next(Palette.StarTints.Length)]; // 配色で色が変わる
            var star = new Ellipse { Width = d, Height = d, Fill = brush };
            var p = RandomPoint(4);
            Place(star, p.X - d / 2, p.Y - d / 2);
            double baseOpacity = 0.25 + rng.NextDouble() * 0.6;
            star.Opacity = baseOpacity;
            var twinkle = new DoubleAnimation(baseOpacity * 0.2, baseOpacity, new Duration(TimeSpan.FromSeconds(1.2 + rng.NextDouble() * 2.6)))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(rng.NextDouble() * 3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            twinkle.Freeze();
            _starLayer.Children.Add(star);
            _stars.Add((star, baseOpacity, twinkle, null, null));
        }

        // 十字に光る明るい星（きらっと光ってはしばらく暗くなる）
        for (int i = 0; i < GlintCount; i++)
        {
            double len = 9 + rng.NextDouble() * 7;
            var glow = Palette.Glint;
            var g = new Canvas { Width = len * 2, Height = len * 2 };
            g.Children.Add(new Line { X1 = 0, Y1 = len, X2 = len * 2, Y2 = len, Stroke = glow, StrokeThickness = 0.8, Opacity = 0.8 });
            g.Children.Add(new Line { X1 = len, Y1 = 0, X2 = len, Y2 = len * 2, Stroke = glow, StrokeThickness = 0.8, Opacity = 0.8 });
            var core = new Ellipse { Width = 3, Height = 3, Fill = glow };
            Place(core, len - 1.5, len - 1.5);
            g.Children.Add(core);
            var scale = new ScaleTransform(1, 1, len, len);
            g.RenderTransform = scale;
            var p = RandomPoint(len + 6);
            Place(g, p.X - len, p.Y - len);
            g.Opacity = 0.15;

            var duration = TimeSpan.FromSeconds(2.5 + rng.NextDouble() * 3);
            var begin = TimeSpan.FromSeconds(rng.NextDouble() * 4);
            var twinkle = new DoubleAnimation(0.05, 1, new Duration(duration))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            };
            twinkle.Freeze();
            var grow = new DoubleAnimation(0.4, 1.15, new Duration(duration))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = begin,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            };
            grow.Freeze();
            _starLayer.Children.Add(g);
            _stars.Add((g, 0.15, twinkle, scale, grow));
        }
    }

    private void StartStars()
    {
        if (_starsRunning) return;
        _starsRunning = true;
        foreach (var (element, _, twinkle, glint, grow) in _stars)
        {
            element.BeginAnimation(OpacityProperty, twinkle);
            if (glint != null && grow != null)
            {
                glint.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                glint.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
        }
    }

    /// <summary>メニューを閉じている間や、演出・アニメーションがオフのときは止める（負荷を抑える）。</summary>
    private void StopStars()
    {
        if (!_starsRunning) return;
        _starsRunning = false;
        foreach (var (element, baseOpacity, _, glint, _) in _stars)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = baseOpacity;
            if (glint != null)
            {
                glint.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                glint.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
        }
    }

    /// <summary>線の上の光の粒を、内側から外側へ流し続ける（アニメーションがオフなら止めておく）。</summary>
    private void StartSpokeFlow()
    {
        if (!AnimationEnabled)
        {
            StopSpokeFlow();
            return;
        }
        var flow = new DoubleAnimation(0, -SpokeDashPeriod, new Duration(TimeSpan.FromMilliseconds(SpokeFlowMs)))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        _spokeFlow.BeginAnimation(Shape.StrokeDashOffsetProperty, flow);
    }

    private void StopSpokeFlow()
    {
        _spokeFlow.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        _spokeFlow.StrokeDashOffset = 0;
    }

    /// <summary>
    /// 軌跡バー: ⌂ › カテゴリ › グループ … を円の上部に表示する。クリックでその階層へ戻る。
    /// 深い場合は途中を「…」にまとめる（最初のカテゴリと最後の2段を残す）。
    /// </summary>
    private void UpdateTrail()
    {
        if (_selected == null || RingsHidden)
        {
            _trail.Visibility = Visibility.Collapsed;
            return;
        }

        var entries = new List<(string Glyph, string Text, Action? Action)>
        {
            (_selected.Category.Glyph, _selected.Category.Name, () => JumpToDepth(0)),
        };
        for (int i = 0; i < _innerPath.Count; i++)
        {
            int depth = i + 1;
            var g = _innerPath[i].Item;
            entries.Add((TrailGlyph(g), g.Name, () => JumpToDepth(depth)));
        }
        if (InGroupMode && IsContainerItem(_innerSelected))
        {
            int depth = _innerPath.Count + 1;
            entries.Add((TrailGlyph(_innerSelected!), _innerSelected!.Name, () => JumpToDepth(depth)));
        }
        if (entries.Count > 4)
            entries = new[] { entries[0], ("", "…", (Action?)null) }.Concat(entries.Skip(entries.Count - 2)).ToList();

        _trailItems.Children.Clear();
        _trailItems.Children.Add(TrailChip("\uE80F", "", GoHome, isCurrent: false));
        for (int i = 0; i < entries.Count; i++)
        {
            _trailItems.Children.Add(new TextBlock
            {
                Text = "›", Foreground = TextDim, FontSize = 12, Margin = new Thickness(3, 0, 3, 1),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var (glyph, text, action) = entries[i];
            _trailItems.Children.Add(TrailChip(glyph, text, action, isCurrent: i == entries.Count - 1));
        }

        _trail.Visibility = Visibility.Visible;
        _trail.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = Math.Min(_trail.DesiredSize.Width, WindowSize - 120);
        _trail.MaxWidth = WindowSize - 120;
        Place(_trail, Center - width / 2, TrailTop);
    }

    private FrameworkElement TrailChip(string glyph, string text, Action? action, bool isCurrent)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph.Length > 0)
            panel.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = IconFont, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                Foreground = isCurrent ? Accent : TextDim, Margin = new Thickness(0, 0, text.Length > 0 ? 4 : 0, 0),
            });
        if (text.Length > 0)
            panel.Children.Add(new TextBlock
            {
                Text = text, FontSize = 11, MaxWidth = 110, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = isCurrent ? Accent : TextMain,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
            });

        var chip = new Border { Child = panel, CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 3, 7, 3), Background = Brushes.Transparent };
        if (action != null && !isCurrent)
        {
            chip.Cursor = Cursors.Hand;
            chip.ToolTip = text.Length > 0 ? L.F("「{0}」へ戻る", text) : L.T("ホームへ");
            chip.MouseEnter += (_, _) => chip.Background = HoverFill;
            chip.MouseLeave += (_, _) => chip.Background = Brushes.Transparent;
            OnClick(chip, () => { CancelHover(); action(); });
        }
        return chip;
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

    private void AnimateTween(Tween tween, double current, double target, double durationMs = AnimMs)
    {
        if (!AnimationEnabled)
        {
            tween.Jump(target);
            return;
        }
        tween.Start(current, target, _clock.Elapsed.TotalMilliseconds, durationMs);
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
        _innerItemsTween.Update(now);
        _groupAnchorTween.Update(now);
        _transTween.Update(now);
        _outerTween.Update(now);
        if (!_innerTween.Active && !_outerTween.Active && !_innerItemsTween.Active && !_groupAnchorTween.Active && !_transTween.Active)
        {
            CompositionTarget.Rendering -= OnRendering;
            _renderingHooked = false;
        }
    }

    private void AnimateDisc(double target)
    {
        MovePanelWithDisc(target, AnimationEnabled);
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

    private static void Animate(IAnimatable target, DependencyProperty dp, double? from, double to, double durationMs = AnimMs)
    {
        var anim = new DoubleAnimation
        {
            To = to,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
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
        ItemType.Text => "\uE8C8",
        ItemType.Command => "\uE756",
        ItemType.Url => "",
        ItemType.Folder => "",
        ItemType.File => "",
        _ => "",
    };

    /// <summary>指定の色の塗り（alpha で薄さ）。</summary>
    private static SolidColorBrush Solid(Color c, byte alpha = 0xFF)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private static readonly SolidColorBrush DarkOnTint = Solid(Color.FromRgb(0x1B, 0x1F, 0x27));
    private static readonly SolidColorBrush LightOnTint = Solid(Colors.White);

    /// <summary>その色で塗ったところに載せる文字・アイコンの色（明るい色には濃い文字、暗い色には白）。</summary>
    private static SolidColorBrush OnTint(Color c) =>
        (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.62 ? DarkOnTint : LightOnTint;

    /// <summary>
    /// 丸の中のアイコン文字（アプリのアイコンが無い項目・グループ）の色を変える。null で元の色に戻す。
    /// 元の色は Tag に控える。
    /// </summary>
    private static void SetShellGlyphs(Border shell, Brush? brush)
    {
        foreach (var tb in TextBlocksIn(shell.Child))
        {
            if (tb.FontFamily != IconFont) continue;
            if (tb.Tag is not Brush original) tb.Tag = original = tb.Foreground;
            tb.Foreground = brush ?? original;
        }
    }

    private static System.Collections.Generic.IEnumerable<TextBlock> TextBlocksIn(object? element)
    {
        if (element is TextBlock tb) { yield return tb; yield break; }
        if (element is not DependencyObject d) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            foreach (var inner in TextBlocksIn(child)) yield return inner;
    }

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
