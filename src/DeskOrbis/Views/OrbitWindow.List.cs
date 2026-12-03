using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// リングの横の一覧と、キー操作のヒント。
/// 円は「どこから読めばよいか」が決まっていないので、今のリングの項目を縦にも並べて読みやすくする。
/// 一覧は2つのリングと同じ形: 内側のリング（カテゴリ、またはグループの中で並んでいる項目）を並べ、
/// 選んでいるものの下に、外側のリングの項目を字下げして並べる。行を押すとリングの項目を押したのと同じ。
/// ヒントは今の向きに合わせて、どの矢印で何が起きるかを示す。どちらも設定で消せる。
/// </summary>
public partial class OrbitWindow
{
    private const double PanelWidth = 232;        // 一覧の幅（ふだん）
    private const double PanelMaxWidth = PanelWidth * 2; // 長い名前に合わせて広げるときの上限
    /// <summary>行の名前以外の幅（字下げ・色の印・アイコン・余白・スクロールバー・「›」）。</summary>
    private const double PanelRowChrome = 104;
    private double _panelWidth = PanelWidth;
    private const double PanelGap = 18;          // 円の縁から一覧までの間
    private const double PanelMaxHeight = 560;
    /// <summary>一覧を出すとき、ウィンドウを右へ広げる幅（円の右の余白の外側に一覧を置く）。</summary>
    private double PanelExtra => _panelWidth + 8;
    private const double PanelRowIndent = 16;

    private readonly Border _panel = new();
    private readonly TranslateTransform _panelShift = new();
    private readonly TextBlock _panelTitle = new();
    private readonly StackPanel _panelRows = new();
    private readonly ScrollViewer _panelScroll = new();
    private readonly Border _hintSeparator = new();
    private readonly Grid _hints = new();

    private sealed class PanelRow
    {
        public required Border Row { get; init; }
        public required TextBlock Name { get; init; }
        public object? Node { get; init; }       // CategoryNode / ItemNode（よく使う項目は null）
        public Color? Tint { get; init; }
        public required Action Click { get; init; }
        public TextBlock? Glyph { get; init; }     // アイコンが文字（記号）のとき
        public Brush? GlyphBrush { get; init; }
    }

    private readonly List<PanelRow> _panelRowList = new();
    private readonly List<object> _panelKey = new();   // 今の一覧を作ったときのノード（変わったら作り直す）
    private string _hintKey = "";

    private bool ShowListPanel => _getSettings().ShowListPanel;
    private bool ShowKeyHints => _getSettings().ShowKeyHints;
    private bool PanelEnabled => ShowListPanel || ShowKeyHints;

    /// <summary>ウィンドウの幅（倍率前）。一覧やヒントを出すときは右へ広げる。</summary>
    private double WindowWidth => PanelEnabled ? WindowSize + PanelExtra : WindowSize;

    private void InitPanel()
    {
        _panelTitle.FontSize = 11;
        _panelTitle.Foreground = TextDim;
        _panelTitle.Margin = new Thickness(8, 2, 8, 6);
        _panelTitle.TextTrimming = TextTrimming.CharacterEllipsis;

        _panelScroll.Content = _panelRows;
        _panelScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _panelScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _panelScroll.Focusable = false; // キー操作はメニュー（見えない検索欄）が受け取る

        _hintSeparator.Height = 1;
        _hintSeparator.Margin = new Thickness(6, 6, 6, 6);
        _hintSeparator.Background = Palette.MenuSeparator;

        _hints.Margin = new Thickness(4, 0, 4, 2);
        _hints.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _hints.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_panelTitle, 0);
        Grid.SetRow(_panelScroll, 1);
        Grid.SetRow(_hintSeparator, 2);
        Grid.SetRow(_hints, 3);
        layout.Children.Add(_panelTitle);
        layout.Children.Add(_panelScroll);
        layout.Children.Add(_hintSeparator);
        layout.Children.Add(_hints);

        _panel.MaxHeight = PanelMaxHeight;
        _panel.Padding = new Thickness(6, 8, 6, 8);
        _panel.CornerRadius = new CornerRadius(12);
        _panel.Background = TrailFill;
        _panel.BorderBrush = NodeStroke;
        _panel.BorderThickness = new Thickness(1);
        _panel.Child = layout;
        _panel.RenderTransform = _panelShift;
        _panel.Visibility = Visibility.Collapsed;
        // 高さが変わったら、円の中心と縦の中央をそろえ直す
        _panel.SizeChanged += (_, _) => Canvas.SetTop(_panel, Center - _panel.ActualHeight / 2);
        Canvas.SetTop(_panel, Center - 40);
        Root.Children.Add(_panel);
        InitNameOverlay();
    }

    /// <summary>
    /// 一覧の幅を、登録している名前の長さに合わせる（メニューを開くたび。開いている間は変えない）。
    /// 長い名前も最初から全文で読めるように、一番長い名前が入る幅まで広げる（上限は、ふだんの約2倍）。
    /// それでも入らない名前（フォルダの中身など）は、フォーカスしたときに一覧の外まで帯を伸ばして見せる。
    /// </summary>
    private void UpdatePanelWidth()
    {
        var s = _getSettings();
        double width = PanelWidth;
        if (s.ShowListPanel)
        {
            var names = s.Categories.Select(c => c.Name)
                .Concat(s.Items.Where(i => i.Enabled).Select(i => i.Name))
                .Concat(_homeNodes.Select(h => h.Item.Name));
            var typeface = new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double longest = 0;
            foreach (var name in names.Distinct())
            {
                if (string.IsNullOrEmpty(name)) continue;
                var text = new FormattedText(name, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 12, Brushes.White, dip);
                longest = Math.Max(longest, text.WidthIncludingTrailingWhitespace);
                if (longest + PanelRowChrome >= PanelMaxWidth) break;
            }
            width = Math.Clamp(Math.Ceiling(longest + PanelRowChrome), PanelWidth, PanelMaxWidth);
        }
        _panelWidth = width;
        _panel.Width = width;
    }

    /// <summary>一覧の左端を、円の縁に合わせる（円が大きくなると一緒に右へ動く）。</summary>
    private void MovePanelWithDisc(double discScale, bool animate)
    {
        if (animate) _panelSlideUntil = Environment.TickCount64 + (long)AnimMs + 20;
        double left = Center + DiscRadiusFull * discScale + PanelGap;
        Canvas.SetLeft(_panel, 0);
        if (animate) Animate(_panelShift, TranslateTransform.XProperty, null, left);
        else SetNow(_panelShift, TranslateTransform.XProperty, left);
    }

    /// <summary>マウスが一覧の上にあるか（ホイールで一覧をスクロールする・右クリックの対象を決める）。</summary>
    private bool IsOverPanel => _panel.Visibility == Visibility.Visible && _panel.IsMouseOver;

    /// <summary>右クリックした所が一覧の行なら、その行の項目（CategoryNode / ItemNode）。</summary>
    private object? PanelNodeAt(object? source)
    {
        if (!IsOverPanel) return null;
        for (var d = source as DependencyObject; d != null && d != _panel; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is Border b && _panelRowList.FirstOrDefault(r => r.Row == b) is { } row) return row.Node;
        return null;
    }

    /// <summary>一覧とヒントを今の状態に合わせる（中央ハブを更新するたびに呼ぶ）。</summary>
    private void UpdatePanel()
    {
        if (_windowsActive)
        {
            UpdateWindowPanel();
            return;
        }
        bool show = PanelEnabled && !_searchActive && _categories.Count > 0;
        _panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || !ShowListPanel) HideNameOverlay();
        if (!show) return;

        bool list = ShowListPanel;
        _panelTitle.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        _panelScroll.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        _hintSeparator.Visibility = list && ShowKeyHints ? Visibility.Visible : Visibility.Collapsed;
        _hints.Visibility = ShowKeyHints ? Visibility.Visible : Visibility.Collapsed;

        if (list)
        {
            var inner = InGroupMode ? _innerNodes.Cast<object>().ToList() : _categories.Cast<object>().ToList();
            object? selected = InGroupMode ? InnerSelectedNode : _selected;
            var key = new List<object>(inner);
            if (selected != null) key.Add(selected);
            key.AddRange(_items);
            if (_selected == null) key.AddRange(_homeNodes.Select(h => (object)h.Shell));
            if (!key.SequenceEqual(_panelKey, ReferenceEqualityComparer.Instance))
            {
                _panelKey.Clear();
                _panelKey.AddRange(key);
                BuildPanelRows(inner, selected);
            }
            StylePanelRows();
        }
        if (ShowKeyHints) UpdateHints();
    }

    /// <summary>ウィンドウのリングの表示中: 一覧は開いているウィンドウ（すべて）。</summary>
    private void UpdateWindowPanel()
    {
        _panel.Visibility = PanelEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!PanelEnabled || !ShowListPanel) HideNameOverlay();
        if (!PanelEnabled) return;
        bool list = ShowListPanel;
        _panelTitle.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        _panelScroll.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        _hintSeparator.Visibility = list && ShowKeyHints ? Visibility.Visible : Visibility.Collapsed;
        _hints.Visibility = ShowKeyHints ? Visibility.Visible : Visibility.Collapsed;
        if (list)
        {
            var key = _windows.Cast<object>().ToList();
            if (!key.SequenceEqual(_panelKey, ReferenceEqualityComparer.Instance))
            {
                _panelKey.Clear();
                _panelKey.AddRange(key);
                BuildWindowRows();
            }
            StylePanelRows();
        }
        if (ShowKeyHints) UpdateHints();
    }

    private void BuildPanelRows(List<object> inner, object? selected)
    {
        _panelRows.Children.Clear();
        _panelRowList.Clear();
        _panelTitle.Text = !InGroupMode ? L.T("カテゴリ")
            : _innerPath.Count > 0 ? _innerPath[^1].Item.Name
            : _selected!.Category.Name;

        foreach (var node in inner)
        {
            AddPanelRow(node, indent: 0);
            if (node == selected)
                foreach (var item in _items) AddPanelRow(item, indent: 1);
        }

        // ホームのよく使う項目（外側のリング）も並べる
        if (_selected == null && _homeNodes.Count > 0)
        {
            _panelRows.Children.Add(new TextBlock
            {
                Text = L.T("よく使う項目"), FontSize = 11, Foreground = TextDim, Margin = new Thickness(8, 10, 8, 4),
            });
            foreach (var (item, shell) in _homeNodes)
            {
                var captured = item;
                AddRow(IconFor(item), item.Name, 0, null, null, () => RunItem(captured, shell));
            }
        }
        _panelScroll.ScrollToTop();
    }

    private void AddPanelRow(object node, int indent)
    {
        switch (node)
        {
            case CategoryNode c:
                AddRow(GlyphIcon(c.Category.Glyph, TextMain), c.Category.Name, indent, c, c.Tint, () =>
                {
                    CancelHover();
                    SelectCategory(c);
                });
                break;
            case ItemNode n:
                bool innerNode = _innerNodes.Contains(n);
                var icon = n.IsGroup
                    ? GlyphIcon(string.IsNullOrEmpty(n.Item.Icon) ? ItemTree.GroupGlyph : n.Item.Icon!, Accent)
                    : IconFor(n.Resolved!);
                AddRow(icon, n.CanEnter ? n.DisplayName + " ›" : n.DisplayName, indent, n, n.Tint, () =>
                {
                    CancelHover();
                    if (innerNode) OnInnerNodeClick(n);
                    else if (_items.Contains(n)) ActivateNode(n);
                });
                break;
        }
    }

    private void AddRow(FrameworkElement icon, string name, int indent, object? node, Color? tint, Action action)
    {
        var text = new TextBlock
        {
            Text = name, FontSize = 12, Foreground = TextMain, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 0, 0),
        };
        icon.VerticalAlignment = VerticalAlignment.Center;
        var mark = new Border
        {
            Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 2, 5, 2),
            Background = tint is { } t ? Solid(t) : Brushes.Transparent,
        };
        var grid = new Grid { Margin = new Thickness(indent * PanelRowIndent, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(icon, 1);
        Grid.SetColumn(text, 2);
        grid.Children.Add(mark);
        grid.Children.Add(icon);
        grid.Children.Add(text);

        var row = new Border
        {
            Child = grid, CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 4, 6, 4),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = name.TrimEnd(' ', '›'),
        };
        var glyph = icon as TextBlock;
        var entry = new PanelRow { Row = row, Name = text, Node = node, Tint = tint, Glyph = glyph, GlyphBrush = glyph?.Foreground, Click = action };
        row.MouseEnter += (_, _) => StylePanelRow(entry);
        row.MouseLeave += (_, _) => StylePanelRow(entry);
        OnClick(row, action);
        _panelRowList.Add(entry);
        _panelRows.Children.Add(row);
    }

    private FrameworkElement IconFor(LaunchItem item)
    {
        ImageSource? icon = IconProvider.IsNetworkPath(item.Target) || FolderBrowser.IsVirtual(item)
            ? (_icons.TryGetCached(item, out var cached) ? cached : null) // ネットワーク上・フォルダの中身は待たせない
            : _icons.Get(item);
        return icon != null
            ? new Image { Source = icon, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center }
            : GlyphIcon(GlyphFor(item.Type), TextMain);
    }

    private static TextBlock GlyphIcon(string glyph, Brush brush) => new()
    {
        Text = glyph, FontFamily = IconFont, FontSize = 14, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>行の見た目: リングと同じく、操作の対象はフォーカスの色、外側へ進んでいるときの内側は選択の色。</summary>
    private void StylePanelRows()
    {
        PanelRow? current = null;
        foreach (var row in _panelRowList)
            if (StylePanelRow(row) == NodeState.Focused) current = row;
        if (current != null)
        {
            var target = current.Row;
            Dispatcher.BeginInvoke(() => { if (target.IsLoaded) target.BringIntoView(); }, DispatcherPriority.Loaded);
        }
        ScheduleNameOverlay(current);
    }

    private NodeState StylePanelRow(PanelRow row)
    {
        var state = PanelRowState(row.Node);
        if (state == NodeState.Normal && row.Row.IsMouseOver) state = NodeState.Hover;
        row.Row.Background = state switch
        {
            NodeState.Focused => row.Tint is { } t ? Solid(t) : FocusFill,
            NodeState.Selected => SelectedFill,
            NodeState.Hover => HoverFill,
            _ => Brushes.Transparent,
        };
        row.Name.Foreground = state switch
        {
            NodeState.Focused => row.Tint is { } t2 ? OnTint(t2) : TextOnFocus,
            NodeState.Selected => Accent,
            _ => TextMain,
        };
        row.Name.FontWeight = state is NodeState.Focused or NodeState.Selected ? FontWeights.SemiBold : FontWeights.Normal;
        if (row.Glyph != null) row.Glyph.Foreground = state == NodeState.Focused ? row.Name.Foreground : row.GlyphBrush;
        return state;
    }

    private NodeState PanelRowState(object? node)
    {
        switch (node)
        {
            case CategoryNode c when c == _selected && !InGroupMode:
                return _level == Level.Item ? NodeState.Selected : NodeState.Focused;
            case ItemNode n when _innerNodes.Contains(n) && _innerSelected != null && n.Item.Id == _innerSelected.Id:
                return _level == Level.Item ? NodeState.Selected : NodeState.Focused;
            case ItemNode n when _level == Level.Item && FocusedNode == n:
                return NodeState.Focused;
            case WindowEntry w when _windowsActive && w.Index == _windowFocus:
                return NodeState.Focused;
            default:
                return NodeState.Normal;
        }
    }

    // =====================================================================
    // キー操作のヒント
    // =====================================================================

    private static readonly string[] Arrows = { "↑", "→", "↓", "←" };

    /// <summary>
    /// 今の状態で、どのキーで何が起きるか。矢印は向きで意味が変わるので（進んできた向き＝進む、横＝隣へ、反対＝戻る）、
    /// 実際の矢印で示す。
    /// </summary>
    private List<(string Keys, string Text)> KeyHints()
    {
        if (_windowsActive) return WindowHints();
        var list = new List<(string, string)>();
        if (_selected == null)
        {
            list.Add(("↑ → ↓ ←", L.T("カテゴリを選ぶ")));
            list.Add(("Enter", L.T("最近使った項目")));
            list.Add((L.T("文字"), L.T("検索")));
            list.Add(NumberHint());
            list.Add(("Tab", L.T("開いているウィンドウ")));
            list.Add(("Esc", L.T("閉じる")));
            return list;
        }

        double? anchor = InGroupMode ? (InnerSelectedNode is { } s ? InnerNodeTargetAngle(s) : null) : TargetAngle(_selected);
        string back = _level == Level.Item ? L.T("内側へ戻る") : InGroupMode ? L.T("1つ上へ戻る") : L.T("ホームへ戻る");
        if (anchor is { } a && IsCardinal(a))
        {
            int d = Mod((int)Math.Round(Mod(a, 360) / 90), 4);
            string forward = Arrows[d], sides = d % 2 == 1 ? "↑ ↓" : "← →";
            if (_level == Level.Item)
            {
                list.Add((sides, L.T("となりの項目へ")));
                if (FocusedNode is { CanEnter: true }) list.Add((forward, L.T("中へ進む")));
            }
            else
            {
                list.Add((sides, InGroupMode ? L.T("となりの項目へ") : L.T("となりのカテゴリへ")));
                if (_items.Count > 0) list.Add((forward, L.T("外側の項目へ")));
            }
            list.Add((Arrows[Mod(d + 2, 4)] + " / Esc", back));
        }
        else
        {
            list.Add(("↑ → ↓ ←", L.T("近いものを選ぶ")));
            list.Add(("Esc", back));
        }

        string? enter = null;
        if (_level == Level.Item && FocusedNode is { } f)
            enter = f.IsGroup ? L.T("中へ進む")
                : f.Resolved?.Type == ItemType.Text ? L.T("貼り付け")
                : f.Resolved?.Type == ItemType.Folder ? L.T("開く")
                : L.T("起動");
        else if (_level == Level.Category && InGroupMode && !OuterHasContainer)
            enter = InnerSelectedNode?.Resolved?.Type == ItemType.Text ? L.T("貼り付け") : L.T("起動");
        else if (_level == Level.Category && InGroupMode && InnerSelectedNode is { IsGroup: false, Resolved.Type: ItemType.Folder })
            enter = L.T("開く");
        else if (_level == Level.Category && _items.Count > 0)
            enter = L.T("外側の項目へ");
        list.Insert(list.Count - 1, NumberHint());
        // F2: 名前の変更（外周の項目、内側で選んでいる項目、カテゴリ）
        if (_level == Level.Item ? FocusedNode is { } r && CanRename(r.Item) : _level == Level.Category)
            list.Insert(list.Count - 1, ("F2", L.T("名前の変更")));
        if (enter != null)
        {
            // 矢印と同じことなら1行にまとめる（「→ / Enter 外側の項目へ」）
            int same = list.FindIndex(h => h.Item2 == enter);
            if (same >= 0) list[same] = (list[same].Item1 + " / Enter", enter);
            else list.Insert(list.Count - 1, ("Enter", enter));
        }
        return list;
    }

    private void UpdateHints()
    {
        var hints = KeyHints();
        string key = string.Join("\n", hints.Select(h => h.Keys + "\t" + h.Text));
        if (key == _hintKey) return;
        _hintKey = key;
        _hints.Children.Clear();
        _hints.RowDefinitions.Clear();
        for (int i = 0; i < hints.Count; i++)
        {
            _hints.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var chip = new Border
            {
                Child = new TextBlock { Text = hints[i].Keys, FontSize = 10.5, Foreground = TextMain },
                Background = SelectedFill, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1),
                Margin = new Thickness(2, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            var text = new TextBlock
            {
                Text = hints[i].Text, FontSize = 11, Foreground = TextDim, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetRow(chip, i);
            Grid.SetRow(text, i);
            Grid.SetColumn(text, 1);
            _hints.Children.Add(chip);
            _hints.Children.Add(text);
        }
    }

    // =====================================================================
    // 長い名前の全文（フォーカス中の行だけ、選択の色の帯ごと一覧の外まで伸ばす）
    // =====================================================================

    /// <summary>一覧の外へ伸ばすときの最大の幅（一覧の幅の約2倍）。</summary>
    private const double NameOverlayMaxWidth = PanelMaxWidth;
    /// <summary>行が決まってから出すまでの間（続けて回している間や、一覧が動いている間は出さない）。</summary>
    private const int NameOverlayDelayMs = 30;
    /// <summary>一覧が円と一緒に動いている間（この時刻まで）は、全文の帯を出さない（位置がずれるため）。</summary>
    private long _panelSlideUntil;

    // メニューの窓の外にも出せるよう、別の小さな窓（Popup）に出す。前面にはならない
    private readonly Popup _nameOverlay = new()
    {
        AllowsTransparency = true, Placement = PlacementMode.Relative, StaysOpen = true, Focusable = false,
    };
    private readonly Border _nameOverlayPill = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 4, 10, 4) };
    private readonly TextBlock _nameOverlayText = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DispatcherTimer _nameOverlayTimer = new() { Interval = TimeSpan.FromMilliseconds(NameOverlayDelayMs) };
    private PanelRow? _nameOverlayRow;

    private void InitNameOverlay()
    {
        _nameOverlayPill.Child = _nameOverlayText;
        _nameOverlayPill.MaxWidth = NameOverlayMaxWidth;
        _nameOverlayPill.Cursor = Cursors.Hand;
        _nameOverlay.Child = _nameOverlayPill;
        _nameOverlay.PlacementTarget = _panel;
        // 帯を押したら、その行を押したのと同じ
        _nameOverlayPill.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var row = _nameOverlayRow;
            HideNameOverlay();
            if (row != null && IsOpen) row.Click();
        };
        _nameOverlayTimer.Tick += (_, _) =>
        {
            _nameOverlayTimer.Stop();
            ShowNameOverlay();
        };
        // 一覧をスクロールしたら、位置がずれるので出し直す
        _panelScroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange == 0 || _nameOverlayRow == null) return;
            var row = _nameOverlayRow;
            HideNameOverlay();
            ScheduleNameOverlay(row);
        };
    }

    private void ScheduleNameOverlay(PanelRow? row)
    {
        if (row == _nameOverlayRow && (_nameOverlay.IsOpen || _nameOverlayTimer.IsEnabled)) return;
        HideNameOverlay();
        if (row == null || !ShowListPanel) return;
        _nameOverlayRow = row;
        long wait = Math.Max(NameOverlayDelayMs, _panelSlideUntil - Environment.TickCount64);
        _nameOverlayTimer.Interval = TimeSpan.FromMilliseconds(wait);
        _nameOverlayTimer.Start();
    }

    private void HideNameOverlay()
    {
        _nameOverlayTimer.Stop();
        _nameOverlay.IsOpen = false;
        _nameOverlayRow = null;
    }

    private void ShowNameOverlay()
    {
        var row = _nameOverlayRow;
        if (row == null || !IsOpen || _searchActive || _panel.Visibility != Visibility.Visible || !row.Row.IsLoaded
            || !_panelRowList.Contains(row) || PanelRowState(row.Node) != NodeState.Focused)
        {
            HideNameOverlay();
            return;
        }
        // 名前が行に収まっているなら出さない
        var name = row.Name;
        var probe = new TextBlock { Text = name.Text, FontSize = name.FontSize, FontWeight = name.FontWeight, FontFamily = name.FontFamily };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); // 行の名前そのものは測り直さない（配置が崩れるため）
        double full = probe.DesiredSize.Width;
        if (full <= name.ActualWidth + 0.5)
        {
            _nameOverlayRow = null;
            return;
        }
        // 行が一覧の見えている範囲から外れていれば出さない
        var inScroll = name.TransformToAncestor(_panelScroll).TransformBounds(new Rect(0, 0, name.ActualWidth, name.ActualHeight));
        if (inScroll.Top < 0 || inScroll.Bottom > _panelScroll.ViewportHeight + 0.5)
        {
            _nameOverlayRow = null;
            return;
        }

        _nameOverlayText.Text = name.Text;
        _nameOverlayText.FontWeight = name.FontWeight;
        _nameOverlayText.FontFamily = name.FontFamily;
        _nameOverlayText.Foreground = name.Foreground;
        _nameOverlayPill.Background = row.Row.Background;
        _nameOverlayPill.LayoutTransform = Root.LayoutTransform; // メニューの大きさに合わせる
        // 一覧の中の名前の位置に、帯の文字がちょうど重なるように置く
        var at = name.TranslatePoint(new Point(0, 0), _panel);
        double s = MenuScale;
        _nameOverlay.HorizontalOffset = (at.X - _nameOverlayPill.Padding.Left) * s;
        _nameOverlay.VerticalOffset = (at.Y - _nameOverlayPill.Padding.Top) * s;
        _nameOverlay.IsOpen = true;
    }
}
