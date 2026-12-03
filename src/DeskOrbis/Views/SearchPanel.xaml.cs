using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>検索欄の初期表示に出す、最近使った項目。</summary>
public sealed record RecentItem(LaunchItem Item, string Location, DateTime LaunchedAt);

/// <summary>
/// メニュー内の検索パネル。入力に合わせて結果を絞り込み、↑↓で選択・Enter で起動する。
/// キーボードフォーカスは常に検索欄に置く（結果の一覧はフォーカスを取らない）。
/// </summary>
public partial class SearchPanel : UserControl
{
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static Brush TextMain => Palette.TextMain;
    private static Brush TextDim => Palette.TextDim;
    private const int PageSize = 7;

    private Func<AppSettings>? _getSettings;
    private Func<LaunchItem, ImageSource?>? _getIcon;
    private Func<IReadOnlyList<RecentItem>>? _getRecent;
    private Func<string, IReadOnlyList<LaunchItem>>? _searchApps;
    private Point? _lastMouse;

    /// <summary>項目の起動を求められた。</summary>
    public event Action<LaunchItem, FrameworkElement?>? LaunchRequested;

    /// <summary>計算の答えのコピーを求められた（コピーする文字・表示用の答え）。</summary>
    public event Action<string, string>? CopyAnswerRequested;

    /// <summary>Web 検索を求められた（ブラウザで開く URL）。</summary>
    public event Action<string>? WebSearchRequested;

    /// <summary>登録項目ではない行（計算の答え・Web 検索）。選ぶと Run を行う。</summary>
    private sealed record SpecialRow(Action Run);

    /// <summary>検索を閉じてホームに戻るよう求められた（Esc、空欄での Backspace）。</summary>
    public event Action? CloseRequested;

    /// <summary>待機中（隠れている間）に文字が入り始めた（日本語入力の変換中の文字・貼り付けなど）。</summary>
    public event Action? TypedWhileHidden;

    // 待機中: メニューのリングを表示している間も、入力先は（見えない）検索欄に置いておく。
    // 日本語入力がオンのとき、打ち始めた文字の変換が最初から検索欄の中で行われ、入力先を移して変換が途切れることがない
    private bool _standby;

    public SearchPanel()
    {
        InitializeComponent();
        L.Apply(this);
    }

    /// <param name="getRecent">検索欄が空のときに表示する最近使った項目（新しい順）。</param>
    /// <param name="searchApps">スタートメニューのアプリ（登録していないもの）の検索。結果は登録項目の後に並べる。</param>
    public void Initialize(Func<AppSettings> getSettings, Func<LaunchItem, ImageSource?> getIcon,
        Func<IReadOnlyList<RecentItem>> getRecent, Func<string, IReadOnlyList<LaunchItem>> searchApps)
    {
        _getSettings = getSettings;
        _getIcon = getIcon;
        _getRecent = getRecent;
        _searchApps = searchApps;
    }

    /// <summary>表示中の結果を作り直す（スタートメニューのアプリの一覧を読み込み終えたときなど）。待機中は何もしない。</summary>
    public void RefreshResults()
    {
        if (_standby || !IsVisible) return;
        var selected = (ResultList.SelectedItem as ListBoxItem)?.Tag is (LaunchItem item, FrameworkElement _) ? item.Id : null;
        Refresh();
        // 選んでいた行があれば選び直す（並びが変わっても選択が飛ばないように）
        for (int i = 0; i < ResultList.Items.Count; i++)
            if (ResultList.Items[i] is ListBoxItem { Tag: (LaunchItem it, FrameworkElement _) } && it.Id == selected) Select(i);
    }

    /// <summary>マウスの下にある結果の項目（右クリック用）。</summary>
    public LaunchItem? ItemUnderMouse()
    {
        for (var d = Mouse.DirectlyOver as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem { Tag: (LaunchItem item, FrameworkElement _) } row)
            {
                row.IsSelected = true;
                return item;
            }
            if (d == this) break;
        }
        return null;
    }

    /// <summary>検索を始める。最初に打たれた文字を引き継ぐ。</summary>
    public void Start(string initialText)
    {
        _standby = false;
        ContextMenuService.SetIsEnabled(QueryBox, true);
        _lastMouse = null;
        QueryBox.Text = initialText;
        QueryBox.CaretIndex = QueryBox.Text.Length;
        Refresh();
        // 非表示から表示に切り替えた直後は配置が済んでおらずフォーカスを移せないため、配置してから移す
        UpdateLayout();
        FocusQuery();
        Dispatcher.BeginInvoke(FocusQuery, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public bool IsQueryFocused => QueryBox.IsKeyboardFocused;

    /// <summary>待機する: 検索欄を空にして入力先にする（パネル自体は呼び出し側が見えなくしておく）。</summary>
    public void Standby()
    {
        _standby = true;
        // 待機中は検索欄の右クリックメニュー（切り取り・コピー・貼り付け）を出さない（アプリケーションキー・Shift+F10 でも）
        ContextMenuService.SetIsEnabled(QueryBox, false);
        QueryBox.Text = "";
        // 「元に戻す」の履歴を消す（リング表示中に Ctrl+Z で前の検索語が戻らないように）
        QueryBox.IsUndoEnabled = false;
        QueryBox.IsUndoEnabled = true;
        ResultList.Items.Clear();
        UpdateLayout();
        FocusQuery();
    }

    /// <summary>待機中に打ち始めた入力をそのまま続けて、検索を始める（変換中の文字はそのまま）。</summary>
    public void Reveal()
    {
        _standby = false;
        ContextMenuService.SetIsEnabled(QueryBox, true);
        _lastMouse = null;
        Refresh();
    }

    public void FocusQuery()
    {
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
        QueryBox.CaretIndex = QueryBox.Text.Length;
    }

    /// <summary>検索欄にフォーカスが移る前に打たれた文字を、取りこぼさずに追加する。</summary>
    public void AppendText(string text)
    {
        QueryBox.Text += text;
        FocusQuery();
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_standby)
        {
            if (QueryBox.Text.Length == 0) return;
            if (string.IsNullOrWhiteSpace(QueryBox.Text))
            {
                // 日本語入力がオンのときのスペースは全角の空白として直接入るため、ここで取り除く
                Dispatcher.BeginInvoke(() => { if (_standby && string.IsNullOrWhiteSpace(QueryBox.Text)) QueryBox.Text = ""; });
                return;
            }
            TypedWhileHidden?.Invoke();
            return;
        }
        Refresh();
    }

    private void Refresh()
    {
        Placeholder.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultList.Items.Clear();
        if (_getSettings == null) return;

        var query = QueryBox.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            // 未入力のときは最近使った項目（F11 履歴）。先頭を選んでおくので Enter ですぐ再起動できる
            var recent = _getRecent?.Invoke() ?? Array.Empty<RecentItem>();
            StatusText.Text = recent.Count == 0
                ? L.T("↑↓ で選択、Enter で起動、Esc で戻る")
                : L.T("最近使った項目");
            foreach (var r in recent)
                ResultList.Items.Add(CreateRow(r.Item, $"{r.Location}  ·  {RelativeTime(r.LaunchedAt)}"));
            if (ResultList.Items.Count > 0) Select(0);
            return;
        }

        // 頭文字での Web 検索（g 東京 天気）と計算（1280*1.1）は、登録項目より先に出す
        var web = QuickAnswers.PrefixedSearch(query);
        var answer = web == null ? QuickAnswers.Calculate(query) : null;
        if (web != null)
            ResultList.Items.Add(CreateSpecialRow("\uE774", web.Label, L.T("Enter でブラウザで開く"), () => WebSearchRequested?.Invoke(web.Url)));
        if (answer is var (display, copy))
            ResultList.Items.Add(CreateSpecialRow("\uE8EF", "= " + display, L.T("Enter で答えをコピー"), () => CopyAnswerRequested?.Invoke(copy, display)));

        var results = ItemSearch.Search(_getSettings(), query);
        // 登録した項目の後に、スタートメニューのアプリ（登録していないもの）を並べる
        var apps = _searchApps?.Invoke(query) ?? Array.Empty<LaunchItem>();
        StatusText.Text = web != null ? L.T("Web で検索")
            : answer != null ? L.T("計算")
            : results.Count + apps.Count == 0 ? L.T("見つかりません")
            : apps.Count == 0 ? L.F("{0} 件", results.Count)
            : L.F("{0} 件（スタートメニューのアプリ {1} 件を含む）　右クリックでリングに登録", results.Count + apps.Count, apps.Count);
        foreach (var r in results) ResultList.Items.Add(CreateRow(r.Item, $"{r.Location}  ·  {TargetText(r.Item)}"));
        foreach (var app in apps) ResultList.Items.Add(CreateRow(app, L.T("スタートメニューのアプリ")));
        // 何も見つからなかったときは、Google で検索できるようにする
        if (ResultList.Items.Count == 0)
        {
            var google = QuickAnswers.GoogleSearch(query);
            ResultList.Items.Add(CreateSpecialRow("\uE721", google.Label, L.T("Enter でブラウザで開く"), () => WebSearchRequested?.Invoke(google.Url)));
        }
        if (ResultList.Items.Count > 0) Select(0);
    }

    /// <summary>行の補足に出す対象。スタートメニューのアプリは内部名（shell:AppsFolder\…）の代わりに分かる言葉で。</summary>
    private static string TargetText(LaunchItem item) =>
        item.Type == ItemType.Text ? L.T("定型文: ") + FirstLine(item.Target)
        : item.Target.StartsWith(CatalogApp.TargetPrefix, StringComparison.OrdinalIgnoreCase) ? L.T("スタートメニューのアプリ") : item.Target;

    private static string FirstLine(string text)
    {
        var line = (text ?? "").Replace("\r", "").Split('\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        return line.Length > 40 ? line[..40] + "…" : line;
    }

    /// <summary>「たった今」「5分前」「3時間前」「昨日」「11/20」。</summary>
    private static string RelativeTime(DateTime at)
    {
        var span = DateTime.Now - at;
        if (span.TotalMinutes < 1) return L.T("たった今");
        if (span.TotalMinutes < 60) return L.F("{0}分前", (int)span.TotalMinutes);
        if (at.Date == DateTime.Today) return L.F("{0}時間前", (int)span.TotalHours);
        if (at.Date == DateTime.Today.AddDays(-1)) return L.T("昨日");
        return at.Year == DateTime.Today.Year ? at.ToString("M/d") : at.ToString("yyyy/M/d");
    }

    private ListBoxItem CreateRow(LaunchItem item, string detailText)
    {
        var icon = _getIcon?.Invoke(item);
        FrameworkElement iconElement = icon != null
            ? new Image { Source = icon, Width = 24, Height = 24 }
            : new TextBlock { Text = GlyphFor(item.Type), FontFamily = IconFont, FontSize = 18, Foreground = TextMain };
        return CreateRow(iconElement, item.Name, detailText, (item, iconElement), $"{item.Name}\n{item.Target}",
            () => LaunchRequested?.Invoke(item, iconElement));
    }

    /// <summary>登録項目ではない行（計算の答え・Web 検索）。</summary>
    private ListBoxItem CreateSpecialRow(string glyph, string name, string detailText, Action run) =>
        CreateRow(new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 18, Foreground = TextMain },
            name, detailText, new SpecialRow(run), null, run);

    private ListBoxItem CreateRow(FrameworkElement iconElement, string nameText, string detailText, object tag, string? tip, Action run)
    {
        iconElement.VerticalAlignment = VerticalAlignment.Center;
        iconElement.Margin = new Thickness(0, 0, 12, 0);

        var name = new TextBlock
        {
            Text = nameText,
            FontSize = 13.5,
            Foreground = TextMain,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var detail = new TextBlock
        {
            Text = detailText,
            FontSize = 10.5,
            Foreground = TextDim,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1, 0, 0),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, detail } };
        Grid.SetColumn(texts, 1);
        grid.Children.Add(iconElement);
        grid.Children.Add(texts);

        var row = new ListBoxItem { Content = grid, Tag = tag, ToolTip = tip };
        // 実際にマウスを動かしたときだけ選択を移す（絞り込みで行が動いても選択が飛ばないように）
        row.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (_lastMouse is Point last && Math.Abs(p.X - last.X) < 0.5 && Math.Abs(p.Y - last.Y) < 0.5) return;
            _lastMouse = p;
            row.IsSelected = true;
        };
        row.PreviewMouseLeftButtonDown += (_, _) => _pressedRow = row;
        row.MouseLeftButtonUp += (_, _) =>
        {
            bool pressedHere = _pressedRow == row;
            _pressedRow = null;
            if (pressedHere) run();
        };
        return row;
    }

    /// <summary>マウスのボタンを押した行（離したときに同じ行なら起動する）。</summary>
    private ListBoxItem? _pressedRow;

    private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_standby) return; // 待機中のキー操作はメニューが扱う
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(PageSize); break;
            case Key.PageUp: Move(-PageSize); break;
            case Key.Enter:
                if (ResultList.SelectedItem is ListBoxItem { Tag: (LaunchItem item, FrameworkElement icon) }) LaunchRequested?.Invoke(item, icon);
                else if (ResultList.SelectedItem is ListBoxItem { Tag: SpecialRow special }) special.Run();
                break;
            case Key.Escape:
                CloseRequested?.Invoke();
                break;
            case Key.Back when QueryBox.Text.Length == 0:
                CloseRequested?.Invoke();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int delta)
    {
        int n = ResultList.Items.Count;
        if (n == 0) return;
        int i = ResultList.SelectedIndex < 0 ? 0 : ResultList.SelectedIndex + delta;
        Select(Math.Clamp(i, 0, n - 1));
    }

    private void Select(int index)
    {
        ResultList.SelectedIndex = index;
        ResultList.ScrollIntoView(ResultList.Items[index]);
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

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
