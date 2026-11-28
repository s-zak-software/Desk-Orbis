using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskOrbis.Models;
using DeskOrbis.Services;

namespace DeskOrbis.Views;

/// <summary>
/// メニュー内の検索パネル。入力に合わせて結果を絞り込み、↑↓で選択・Enter で起動する。
/// キーボードフォーカスは常に検索欄に置く（結果の一覧はフォーカスを取らない）。
/// </summary>
public partial class SearchPanel : UserControl
{
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush TextMain = Frozen(Color.FromRgb(0xE6, 0xEA, 0xF0));
    private static readonly Brush TextDim = Frozen(Color.FromRgb(0xA3, 0xAB, 0xB8));
    private const int PageSize = 7;

    private Func<AppSettings>? _getSettings;
    private Func<LaunchItem, ImageSource?>? _getIcon;
    private Point? _lastMouse;

    /// <summary>項目の起動を求められた。</summary>
    public event Action<LaunchItem>? LaunchRequested;

    /// <summary>検索を閉じてホームに戻るよう求められた（Esc、空欄での Backspace）。</summary>
    public event Action? CloseRequested;

    public SearchPanel()
    {
        InitializeComponent();
    }

    public void Initialize(Func<AppSettings> getSettings, Func<LaunchItem, ImageSource?> getIcon)
    {
        _getSettings = getSettings;
        _getIcon = getIcon;
    }

    /// <summary>検索を始める。最初に打たれた文字を引き継ぐ。</summary>
    public void Start(string initialText)
    {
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

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        Placeholder.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultList.Items.Clear();
        if (_getSettings == null) return;

        var query = QueryBox.Text;
        if (string.IsNullOrWhiteSpace(query))
        {
            StatusText.Text = "↑↓ で選択、Enter で起動、Esc で戻る";
            return;
        }

        var results = ItemSearch.Search(_getSettings(), query);
        StatusText.Text = results.Count == 0 ? "見つかりません" : $"{results.Count} 件";
        foreach (var r in results) ResultList.Items.Add(CreateRow(r));
        if (ResultList.Items.Count > 0) Select(0);
    }

    private ListBoxItem CreateRow(SearchResult r)
    {
        var icon = _getIcon?.Invoke(r.Item);
        FrameworkElement iconElement = icon != null
            ? new Image { Source = icon, Width = 24, Height = 24 }
            : new TextBlock { Text = GlyphFor(r.Item.Type), FontFamily = IconFont, FontSize = 18, Foreground = TextMain };
        iconElement.VerticalAlignment = VerticalAlignment.Center;
        iconElement.Margin = new Thickness(0, 0, 12, 0);

        var name = new TextBlock
        {
            Text = r.Item.Name,
            FontSize = 13.5,
            Foreground = TextMain,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var detail = new TextBlock
        {
            Text = $"{r.Category.Name}  ·  {r.Item.Target}",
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

        var row = new ListBoxItem { Content = grid, Tag = r.Item, ToolTip = $"{r.Item.Name}\n{r.Item.Target}" };
        // 実際にマウスを動かしたときだけ選択を移す（絞り込みで行が動いても選択が飛ばないように）
        row.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (_lastMouse is Point last && Math.Abs(p.X - last.X) < 0.5 && Math.Abs(p.Y - last.Y) < 0.5) return;
            _lastMouse = p;
            row.IsSelected = true;
        };
        row.MouseLeftButtonUp += (_, _) => LaunchRequested?.Invoke((LaunchItem)row.Tag);
        return row;
    }

    private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(PageSize); break;
            case Key.PageUp: Move(-PageSize); break;
            case Key.Enter:
                if (ResultList.SelectedItem is ListBoxItem { Tag: LaunchItem item }) LaunchRequested?.Invoke(item);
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
