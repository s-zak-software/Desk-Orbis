using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 「開いているウィンドウ」のリング（Tab キー）。開いているウィンドウを最近使った順に、12時から時計回りに8つずつ並べる。
/// 選ぶとそのウィンドウを前面に出す。9つ以上は PageDown / PageUp（または矢印で端を越える）で次の8つへ。
/// 登録項目のリングとは別の表示（検索と同じく、リングを隠して入れ替える）。Tab・Esc・中央でリングへ戻る。
/// </summary>
public partial class OrbitWindow
{
    private sealed class WindowEntry
    {
        public required OpenWindow Window { get; init; }
        public required int Index { get; init; }
        public ImageSource? Icon { get; set; }
        public Border? Shell { get; set; }
        public Border? LabelPill { get; set; }
        public TextBlock? Label { get; set; }
    }

    private const int WindowSlots = 8;
    private const double WindowRingRadius = 206;
    private const double WindowNodeRadius = 28;
    private const double WindowLabelWidth = 124;

    private readonly Canvas _windowLayer = new() { Visibility = Visibility.Collapsed };
    private readonly Canvas _windowNodes = new();
    private readonly Border _windowHub = new();
    private readonly TextBlock _windowHubTitle = new();
    private readonly TextBlock _windowHubSub = new();
    private readonly List<WindowEntry> _windows = new();
    private int _windowFocus;
    private int _windowPageShown = -1;
    private bool _windowsActive;
    private Point? _windowMouse;

    /// <summary>リングを隠しているか（検索中・ウィンドウのリングの表示中）。</summary>
    private bool RingsHidden => _searchActive || _windowsActive;

    private int WindowPage => _windowFocus / WindowSlots;
    private int WindowPageCount => Math.Max(1, (_windows.Count + WindowSlots - 1) / WindowSlots);
    private WindowEntry? FocusedWindow => _windowFocus >= 0 && _windowFocus < _windows.Count ? _windows[_windowFocus] : null;

    private void InitWindows()
    {
        var ring = new Ellipse
        {
            Width = WindowRingRadius * 2, Height = WindowRingRadius * 2, Stroke = NodeStroke, StrokeThickness = 1,
            Opacity = 0.5, IsHitTestVisible = false,
        };
        Place(ring, Center - WindowRingRadius, Center - WindowRingRadius);
        _windowLayer.Children.Add(ring);

        _windowHubTitle.FontSize = 13;
        _windowHubTitle.FontWeight = FontWeights.SemiBold;
        _windowHubTitle.Foreground = TextMain;
        _windowHubTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _windowHubTitle.TextAlignment = TextAlignment.Center;
        _windowHubTitle.TextWrapping = TextWrapping.Wrap;
        _windowHubTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _windowHubTitle.MaxHeight = 36;
        _windowHubTitle.MaxWidth = HubRadius * 2 - 16;
        _windowHubSub.FontSize = 10;
        _windowHubSub.Foreground = TextDim;
        _windowHubSub.HorizontalAlignment = HorizontalAlignment.Center;
        _windowHubSub.TextAlignment = TextAlignment.Center;
        _windowHubSub.TextWrapping = TextWrapping.Wrap;
        _windowHubSub.MaxWidth = HubRadius * 2 - 18;
        _windowHubSub.Margin = new Thickness(0, 3, 0, 0);
        _windowHub.Width = _windowHub.Height = HubRadius * 2;
        _windowHub.CornerRadius = new CornerRadius(HubRadius);
        _windowHub.Background = NodeFill;
        _windowHub.BorderBrush = NodeStroke;
        _windowHub.BorderThickness = new Thickness(1.5);
        _windowHub.Cursor = Cursors.Hand;
        _windowHub.Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = "", FontFamily = IconFont, FontSize = 16, Foreground = Accent,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3),
                },
                _windowHubTitle, _windowHubSub,
            },
        };
        _windowHub.MouseEnter += (_, _) => _windowHub.Background = HoverFill;
        _windowHub.MouseLeave += (_, _) => _windowHub.Background = NodeFill;
        OnClick(_windowHub, CloseWindows);
        Place(_windowHub, Center - HubRadius, Center - HubRadius);

        _windowLayer.Children.Add(_windowNodes);
        _windowLayer.Children.Add(_windowHub);
        Root.Children.Add(_windowLayer);
    }

    /// <summary>Tab: ウィンドウのリングを開く（開いていれば閉じてリングへ戻る）。</summary>
    private void ToggleWindows()
    {
        if (_windowsActive) CloseWindows();
        else OpenWindowsRing();
    }

    private void OpenWindowsRing()
    {
        if (_windowsActive || _searchActive) return;
        CancelHover();
        HideMessage();

        var prev = _selected;
        _selected = null;
        _level = Level.Home;
        ResetGroupMode();
        if (prev != null) ApplyCategoryStyle(prev);
        ClearItems();
        SetRingsVisible(false);

        _windows.Clear();
        int pid = Environment.ProcessId;
        foreach (var w in OpenWindows.List(pid))
            _windows.Add(new WindowEntry { Window = w, Index = _windows.Count });
        // 先頭はメニューを開く直前に使っていたウィンドウなので、Alt+Tab と同じく、その1つ前のウィンドウを選んでおく
        _windowFocus = _windows.Count > 1 ? 1 : 0;
        _windowPageShown = -1;
        _windowMouse = null;
        _windowsActive = true;

        AnimateDisc(1.0);
        _windowLayer.Visibility = Visibility.Visible;
        if (AnimationEnabled) Animate(_windowLayer, OpacityProperty, 0, 1);
        else SetNow(_windowLayer, OpacityProperty, 1);
        UiSounds.PlayRotate(_getSettings(), true);
        UpdateWindowRing();
    }

    /// <summary>ウィンドウのリングを閉じて、ホームのリングへ戻る。</summary>
    private void CloseWindows()
    {
        if (!_windowsActive) return;
        ResetWindows();
        AnimateDisc(HomeDiscScale);
        UiSounds.PlayRotate(_getSettings(), false);
        RefreshFocus();
        FocusForTyping();
    }

    /// <summary>アニメーションなしでウィンドウのリングを終える（メニューを開き直す・検索を始めるときなど）。</summary>
    private void ResetWindows()
    {
        if (!_windowsActive) return;
        _windowsActive = false;
        _windowLayer.Visibility = Visibility.Collapsed;
        _windowNodes.Children.Clear();
        _windows.Clear();
        HideNumberBadges();
        HideNameOverlay();
        SetRingsVisible(true);
    }

    /// <summary>今のページの8つを並べ、フォーカスの見た目・中央・一覧を合わせる。</summary>
    private void UpdateWindowRing()
    {
        if (!_windowsActive) return;
        if (_windowPageShown != WindowPage) BuildWindowPage();
        foreach (var w in _windows) StyleWindowNode(w);

        if (_windows.Count == 0)
        {
            _windowHubTitle.Text = L.T("開いているウィンドウはありません");
            _windowHubSub.Text = "";
        }
        else
        {
            var f = FocusedWindow!;
            _windowHubTitle.Text = string.IsNullOrEmpty(f.Window.AppName) ? f.Window.Title : f.Window.AppName;
            _windowHubSub.Text = WindowPageCount > 1
                ? L.F("{0} / {1}（全 {2} 個）", WindowPage + 1, WindowPageCount, _windows.Count)
                : L.F("全 {0} 個", _windows.Count);
        }
        UpdatePanel();
        if (_badgeLayer.Visibility == Visibility.Visible) UpdateNumberBadges();
    }

    private void BuildWindowPage()
    {
        _windowPageShown = WindowPage;
        _windowNodes.Children.Clear();
        foreach (var w in _windows) { w.Shell = null; w.Label = null; w.LabelPill = null; }

        int start = WindowPage * WindowSlots;
        for (int i = start; i < Math.Min(start + WindowSlots, _windows.Count); i++)
        {
            var entry = _windows[i];
            double angle = (i - start) * SlotAngle;
            var (x, y) = Polar(WindowRingRadius, angle);

            entry.Icon ??= WindowIcon(entry);
            FrameworkElement icon = entry.Icon != null
                ? new Image { Source = entry.Icon, Width = 30, Height = 30 }
                : new TextBlock { Text = "", FontFamily = IconFont, FontSize = 20, Foreground = TextMain };
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            var shell = new Border
            {
                Width = WindowNodeRadius * 2, Height = WindowNodeRadius * 2, CornerRadius = new CornerRadius(WindowNodeRadius),
                Background = NodeFill, BorderBrush = NodeStroke, BorderThickness = new Thickness(1.5), Child = icon,
                Cursor = Cursors.Hand, ToolTip = entry.Window.Title,
            };
            Place(shell, x - WindowNodeRadius, y - WindowNodeRadius);

            var label = new TextBlock
            {
                Text = entry.Window.Title, FontSize = 11, Foreground = TextMain, TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 30,
            };
            var pill = new Border
            {
                Child = label, CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 1, 5, 2),
                MaxWidth = WindowLabelWidth, IsHitTestVisible = false,
            };
            pill.SizeChanged += (_, _) => Place(pill, x - pill.ActualWidth / 2, y + WindowNodeRadius + 3);
            Place(pill, x - WindowLabelWidth / 2, y + WindowNodeRadius + 3);

            var captured = entry;
            shell.MouseMove += (_, e) =>
            {
                // 実際にマウスを動かしたときだけ（ページを替えて項目がポインターの下に来ても選ばない）
                var p = e.GetPosition(this);
                if (_windowMouse is Point last && (p - last).Length < 1) return;
                _windowMouse = p;
                if (_windowFocus == captured.Index) return;
                _windowFocus = captured.Index;
                UpdateWindowRing();
            };
            OnClick(shell, () => ActivateWindow(captured));

            entry.Shell = shell;
            entry.Label = label;
            entry.LabelPill = pill;
            _windowNodes.Children.Add(shell);
            _windowNodes.Children.Add(pill);
        }
    }

    private ImageSource? WindowIcon(WindowEntry entry)
    {
        var icon = OpenWindows.IconOf(entry.Window.Hwnd);
        if (icon != null || entry.Window.ExePath == null) return icon;
        return _icons.Get(new LaunchItem { Type = ItemType.App, Target = entry.Window.ExePath });
    }

    private void StyleWindowNode(WindowEntry w)
    {
        if (w.Shell == null || w.Label == null || w.LabelPill == null) return;
        bool focused = w.Index == _windowFocus;
        w.Shell.Background = focused ? FocusFill : NodeFill;
        w.Shell.BorderBrush = focused ? Accent : NodeStroke;
        w.Shell.BorderThickness = new Thickness(focused ? 2.5 : 1.5);
        w.LabelPill.Background = focused ? FocusFill : Brushes.Transparent;
        w.Label.Foreground = focused ? TextOnFocus : TextMain;
        w.Label.FontWeight = focused ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <summary>そのウィンドウを前面に出して、メニューを閉じる。</summary>
    private void ActivateWindow(WindowEntry w)
    {
        if (_launching) return;
        if (!OpenWindows.Exists(w.Window.Hwnd) || !RunningApps.Activate(w.Window.Hwnd))
        {
            ShowMessage(L.F("「{0}」に切り替えられませんでした（閉じられた可能性があります）。", w.Window.Title), isError: false);
            return;
        }
        CloseMenu();
    }

    private void StepWindow(int delta)
    {
        if (_windows.Count == 0) return;
        int next = ((_windowFocus + delta) % _windows.Count + _windows.Count) % _windows.Count;
        if (next == _windowFocus) return;
        _windowFocus = next;
        PlayRotateSound(delta > 0);
        UpdateWindowRing();
    }

    private void PageWindows(int delta)
    {
        if (WindowPageCount <= 1) return;
        int page = ((WindowPage + delta) % WindowPageCount + WindowPageCount) % WindowPageCount;
        _windowFocus = Math.Min(page * WindowSlots, _windows.Count - 1);
        PlayRotateSound(delta > 0);
        UpdateWindowRing();
    }

    /// <summary>ウィンドウのリングを表示中のキー。扱ったら true（文字のキーは扱わず、検索へ回す）。</summary>
    private bool HandleWindowsKey(Key key)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (key)
        {
            case Key.Down or Key.Right: StepWindow(1); return true;
            case Key.Up or Key.Left: StepWindow(-1); return true;
            case Key.PageDown: PageWindows(1); return true;
            case Key.PageUp: PageWindows(-1); return true;
            case Key.Home: if (_windows.Count > 0) { _windowFocus = 0; UpdateWindowRing(); } return true;
            case Key.End: if (_windows.Count > 0) { _windowFocus = _windows.Count - 1; UpdateWindowRing(); } return true;
            case Key.Enter: if (FocusedWindow is { } w) ActivateWindow(w); return true;
            case Key.Tab or Key.Escape: CloseWindows(); return true;
            case Key.LeftCtrl or Key.RightCtrl: UpdateNumberBadges(); return false;
            case var k when ctrl && DigitOf(k) is { } digit: HandleNumber(digit); return true;
            case Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.ImeProcessed: return false;
            case >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.Divide or >= Key.Oem1 and <= Key.Oem102
                when !ctrl:
                return false; // 文字を打ったら検索へ
            default:
                return true;
        }
    }

    /// <summary>Ctrl+数字の対象（ウィンドウのリング）: 今のページのその位置のウィンドウ。</summary>
    private (Point Center, double Radius, Action Act)? WindowNumberTarget(double angle)
    {
        int slot = (int)Math.Round(angle / SlotAngle) % WindowSlots;
        int index = WindowPage * WindowSlots + slot;
        if (index >= _windows.Count) return null;
        var w = _windows[index];
        return (PolarPoint(WindowRingRadius, angle), WindowNodeRadius, () => ActivateWindow(w));
    }

    // ---- 横の一覧とヒント ----

    private void BuildWindowRows()
    {
        _panelRows.Children.Clear();
        _panelRowList.Clear();
        _panelTitle.Text = L.T("開いているウィンドウ");
        foreach (var w in _windows)
        {
            w.Icon ??= WindowIcon(w);
            FrameworkElement icon = w.Icon != null
                ? new Image { Source = w.Icon, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center }
                : GlyphIcon("", TextMain);
            var captured = w;
            AddRow(icon, w.Window.Title, 0, w, null, () => ActivateWindow(captured));
        }
        _panelScroll.ScrollToTop();
    }

    private List<(string Keys, string Text)> WindowHints()
    {
        var list = new List<(string, string)>
        {
            ("↓ →", L.T("次のウィンドウ")),
            ("↑ ←", L.T("前のウィンドウ")),
            ("Enter", L.T("前面に出す")),
            NumberHint(),
        };
        if (WindowPageCount > 1) list.Add(("PgDn PgUp", L.T("次・前の8つ")));
        list.Add(("Tab / Esc", L.T("リングへ戻る")));
        return list;
    }
}
