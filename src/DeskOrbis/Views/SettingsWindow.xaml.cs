using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskOrbis.Models;
using DeskOrbis.Services;

namespace DeskOrbis.Views;

/// <summary>項目一覧の1行。</summary>
public sealed class ItemRow
{
    public ItemRow(LaunchItem item) => Item = item;
    public LaunchItem Item { get; }
    public string Name => Item.Name;
    public string TypeText => ItemTypeText.Of(Item.Type);
    public string Target => Item.Target;
    public string StateText => Item.Enabled ? "表示" : "非表示";
}

/// <summary>
/// 設定画面。設定の複製を編集し、保存時に apply コールバックで反映する。
/// apply はエラーメッセージ（ホットキー登録失敗など）を返し、null なら成功。
/// </summary>
public partial class SettingsWindow : Window
{
    private const int Slots = 8;
    private static readonly string[] DirectionNames = { "上", "右上", "右", "右下", "下", "左下", "左", "左上" };
    private static readonly int[] SlotPriority = { 0, 2, 4, 6, 1, 3, 5, 7 };
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly AppSettings _work;
    private readonly Func<AppSettings, string?> _apply;
    private readonly Action _suspendHotkey;
    private readonly Action _resumeHotkey;
    private readonly HistoryStore _history;

    // カテゴリはスロット単位で管理（名前を空にした分は _removed に退避し、同じ欄に再入力したら復元）
    private readonly Category?[] _slots = new Category?[Slots];
    private readonly Category?[] _removed = new Category?[Slots];
    private readonly ComboBox[] _glyphBoxes = new ComboBox[Slots];
    private readonly TextBox[] _nameBoxes = new TextBox[Slots];
    private readonly TextBlock[] _countTexts = new TextBlock[Slots];

    private bool _loading;
    private bool _dirty;
    private bool _closingConfirmed;
    private bool _autoStartInitial; // 開いた時点の状態（変更したときだけレジストリを書き換える）

    public SettingsWindow(AppSettings work, string settingsPath,
        Func<AppSettings, string?> apply, Action suspendHotkey, Action resumeHotkey, HistoryStore history)
    {
        InitializeComponent();
        _work = work;
        _apply = apply;
        _suspendHotkey = suspendHotkey;
        _resumeHotkey = resumeHotkey;
        _history = history;

        _loading = true;
        LoadSlots();
        BuildCategoryGrid();
        RefreshCategoryList();

        HotkeyBox.Text = work.Hotkey;
        AnimationCheck.IsChecked = work.Animation;
        HoverCheck.IsChecked = work.HoverExpand;
        HoverDelaySlider.Value = Math.Clamp(work.HoverDelayMs, 0, 500);
        UpdateHoverDelayUi();
        SettingsPathText.Text = settingsPath;
        HistoryCheck.IsChecked = work.HistoryEnabled;
        UpdateHistoryCount();

        var autoStart = AutoStart.GetState();
        _autoStartInitial = autoStart == AutoStartState.Enabled;
        AutoStartCheck.IsChecked = _autoStartInitial;
        AutoStartNote.Visibility = autoStart == AutoStartState.DisabledByUser ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;

        AnimationCheck.Click += (_, _) => MarkDirty();
        AutoStartCheck.Click += (_, _) => MarkDirty();
        HistoryCheck.Click += (_, _) => MarkDirty();
        HoverCheck.Click += (_, _) => { UpdateHoverDelayUi(); MarkDirty(); };
        UpdateItemButtons();
    }

    // =====================================================================
    // 共通
    // =====================================================================

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        StatusText.Text = "未保存の変更があります";
    }

    private IEnumerable<Category> ActiveCategories => _slots.Where(c => c != null).Select(c => c!);

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 子要素の SelectionChanged もバブルしてくるので、タブ自体の切替だけ扱う
        if (e.OriginalSource != Tabs || CategoryList == null) return;
        if (Tabs.SelectedIndex == 0) RefreshCategoryList();
    }

    // =====================================================================
    // 項目タブ
    // =====================================================================

    private Category? CurrentCategory => (CategoryList.SelectedItem as ListBoxItem)?.Tag as Category;
    private ItemRow? CurrentRow => ItemList.SelectedItem as ItemRow;

    private void RefreshCategoryList()
    {
        var keepId = CurrentCategory?.Id;
        CategoryList.Items.Clear();

        for (int slot = 0; slot < Slots; slot++)
        {
            var cat = _slots[slot];
            if (cat == null) continue;
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = cat.Glyph, FontFamily = IconFont, FontSize = 16, Width = 26, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = cat.Name, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = "  " + DirectionNames[slot], Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center },
                },
            };
            CategoryList.Items.Add(new ListBoxItem { Content = content, Tag = cat });
        }

        var target = CategoryList.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Category)i.Tag).Id == keepId)
                     ?? CategoryList.Items.Cast<ListBoxItem>().FirstOrDefault();
        CategoryList.SelectedItem = target;
        RefreshItems();
    }

    private void RefreshItems(LaunchItem? select = null)
    {
        var cat = CurrentCategory;
        var keep = select ?? CurrentRow?.Item;
        var rows = cat == null
            ? new List<ItemRow>()
            : _work.Items.Where(i => i.CategoryId == cat.Id).OrderBy(i => i.Order).Select(i => new ItemRow(i)).ToList();
        ItemList.ItemsSource = rows;
        ItemList.SelectedItem = rows.FirstOrDefault(r => r.Item == keep);
        if (ItemList.SelectedItem != null) ItemList.ScrollIntoView(ItemList.SelectedItem);
        UpdateItemButtons();
    }

    private void UpdateItemButtons()
    {
        bool hasCat = CurrentCategory != null;
        bool hasRow = CurrentRow != null;
        AddItemButton.IsEnabled = hasCat;
        EditItemButton.IsEnabled = hasRow;
        DeleteItemButton.IsEnabled = hasRow;
        MoveUpButton.IsEnabled = hasRow && ItemList.SelectedIndex > 0;
        MoveDownButton.IsEnabled = hasRow && ItemList.SelectedIndex < ItemList.Items.Count - 1;
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshItems();
        e.Handled = true;
    }

    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateItemButtons();
        e.Handled = true;
    }

    private void ItemList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CurrentRow != null) EditItem(CurrentRow.Item);
    }

    private void ItemList_KeyDown(object sender, KeyEventArgs e)
    {
        if (CurrentRow == null) return;
        if (e.Key == Key.Enter) { EditItem(CurrentRow.Item); e.Handled = true; }
        else if (e.Key == Key.Delete) { DeleteItem(CurrentRow.Item); e.Handled = true; }
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var cat = CurrentCategory;
        if (cat == null) return;

        var dlg = new ItemEditDialog(null, ActiveCategories.ToList(), cat.Id) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var item = dlg.Result;
        item.Id = Guid.NewGuid().ToString("N");
        item.Order = NextOrder(item.CategoryId);
        _work.Items.Add(item);
        MarkDirty();
        SelectCategory(item.CategoryId);
        RefreshItems(item);
    }

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentRow != null) EditItem(CurrentRow.Item);
    }

    private void EditItem(LaunchItem item)
    {
        var dlg = new ItemEditDialog(item, ActiveCategories.ToList(), item.CategoryId) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var edited = dlg.Result;
        if (edited.CategoryId != item.CategoryId) edited.Order = NextOrder(edited.CategoryId);
        int index = _work.Items.IndexOf(item);
        _work.Items[index] = edited;
        MarkDirty();
        SelectCategory(edited.CategoryId);
        RefreshItems(edited);
    }

    private void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentRow != null) DeleteItem(CurrentRow.Item);
    }

    private void DeleteItem(LaunchItem item)
    {
        var answer = MessageBox.Show(this,
            $"「{item.Name}」を削除しますか？\n（登録先のファイルやフォルダ自体は削除されません）",
            "項目の削除", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        int index = ItemList.SelectedIndex;
        _work.Items.Remove(item);
        NormalizeOrder(item.CategoryId);
        MarkDirty();
        RefreshItems();
        if (ItemList.Items.Count > 0)
        {
            ItemList.SelectedIndex = Math.Min(index, ItemList.Items.Count - 1);
            UpdateItemButtons();
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveItem(-1);

    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveItem(1);

    private void MoveItem(int delta)
    {
        var row = CurrentRow;
        if (row == null) return;
        NormalizeOrder(row.Item.CategoryId);

        var list = _work.Items.Where(i => i.CategoryId == row.Item.CategoryId).OrderBy(i => i.Order).ToList();
        int i0 = list.IndexOf(row.Item);
        int i1 = i0 + delta;
        if (i1 < 0 || i1 >= list.Count) return;

        (list[i0].Order, list[i1].Order) = (list[i1].Order, list[i0].Order);
        MarkDirty();
        RefreshItems(row.Item);
    }

    private void ItemList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = CurrentCategory != null && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void ItemList_Drop(object sender, DragEventArgs e)
    {
        var cat = CurrentCategory;
        if (cat == null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        LaunchItem? last = null;
        foreach (var path in paths)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            var item = ItemFactory.FromPath(path, cat.Id);
            item.Order = NextOrder(cat.Id);
            _work.Items.Add(item);
            last = item;
        }
        if (last == null) return;
        MarkDirty();
        RefreshItems(last);
    }

    private void SelectCategory(string categoryId)
    {
        var target = CategoryList.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Category)i.Tag).Id == categoryId);
        if (target != null && CategoryList.SelectedItem != target) CategoryList.SelectedItem = target;
    }

    private int NextOrder(string categoryId) =>
        _work.Items.Where(i => i.CategoryId == categoryId).Select(i => i.Order + 1).DefaultIfEmpty(0).Max();

    private void NormalizeOrder(string categoryId)
    {
        int n = 0;
        foreach (var item in _work.Items.Where(i => i.CategoryId == categoryId).OrderBy(i => i.Order).ToList())
            item.Order = n++;
    }

    // =====================================================================
    // カテゴリタブ
    // =====================================================================

    private void LoadSlots()
    {
        var pending = new List<Category>();
        foreach (var c in _work.Categories)
        {
            if (c.Slot is >= 0 and < Slots && _slots[c.Slot] == null) _slots[c.Slot] = c;
            else pending.Add(c);
        }
        foreach (var c in pending)
        {
            foreach (var s in SlotPriority)
            {
                if (_slots[s] != null) continue;
                c.Slot = s;
                _slots[s] = c;
                break;
            }
        }
    }

    private void BuildCategoryGrid()
    {
        bool wasLoading = _loading;
        _loading = true;

        CategoryGrid.Children.Clear();
        CategoryGrid.RowDefinitions.Clear();
        CategoryGrid.ColumnDefinitions.Clear();
        foreach (var w in new[] { new GridLength(70), new GridLength(190), new GridLength(1, GridUnitType.Star), new GridLength(70), GridLength.Auto })
            CategoryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });

        CategoryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AddCell(new TextBlock { Text = "方向", Opacity = 0.6, Margin = new Thickness(2, 0, 0, 6) }, 0, 0);
        AddCell(new TextBlock { Text = "アイコン", Opacity = 0.6, Margin = new Thickness(0, 0, 0, 6) }, 0, 1);
        AddCell(new TextBlock { Text = "名前（空欄で空き）", Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 2);
        AddCell(new TextBlock { Text = "項目数", Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 3);
        AddCell(new TextBlock { Text = "入れ替え", Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 4);

        for (int slot = 0; slot < Slots; slot++)
        {
            int row = slot + 1;
            int s = slot;
            CategoryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cat = _slots[slot];
            bool cardinal = slot % 2 == 0;

            AddCell(new TextBlock
            {
                Text = DirectionNames[slot],
                FontWeight = cardinal ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = cardinal ? 1 : 0.75,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 4, 0, 4),
            }, row, 0);

            var glyphBox = GlyphPicker.Create(cat?.Glyph ?? GlyphPresets.Default);
            glyphBox.IsEnabled = cat != null;
            glyphBox.Margin = new Thickness(0, 4, 0, 4);
            glyphBox.SelectionChanged += (_, _) =>
            {
                if (_loading || _slots[s] == null || glyphBox.SelectedItem is not ComboBoxItem ci) return;
                _slots[s]!.Glyph = (string)ci.Tag;
                MarkDirty();
            };
            _glyphBoxes[slot] = glyphBox;
            AddCell(glyphBox, row, 1);

            var nameBox = new TextBox { Text = cat?.Name ?? "", Margin = new Thickness(12, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            nameBox.TextChanged += (_, _) => OnCategoryNameChanged(s, nameBox.Text);
            _nameBoxes[slot] = nameBox;
            AddCell(nameBox, row, 2);

            var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Opacity = 0.75 };
            _countTexts[slot] = count;
            UpdateCount(slot);
            AddCell(count, row, 3);

            var swap = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 4, 0, 4) };
            swap.Children.Add(IconButton("", "前の方向（反時計回り）と入れ替え", () => SwapSlots(s, (s + Slots - 1) % Slots)));
            swap.Children.Add(IconButton("", "次の方向（時計回り）と入れ替え", () => SwapSlots(s, (s + 1) % Slots)));
            AddCell(swap, row, 4);
        }

        _loading = wasLoading;
    }

    private void AddCell(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        CategoryGrid.Children.Add(element);
    }

    private static Button IconButton(string glyph, string tooltip, Action onClick)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 12 },
            ToolTip = tooltip,
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(10, 6, 10, 6),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OnCategoryNameChanged(int slot, string text)
    {
        if (_loading) return;
        var name = text.Trim();
        var cat = _slots[slot];

        if (name.Length == 0)
        {
            if (cat != null)
            {
                _removed[slot] = cat;
                _slots[slot] = null;
            }
        }
        else if (cat == null)
        {
            cat = _removed[slot] ?? new Category
            {
                Id = Guid.NewGuid().ToString("N"),
                Glyph = _glyphBoxes[slot].SelectedItem is ComboBoxItem ci ? (string)ci.Tag : GlyphPresets.Default,
            };
            _removed[slot] = null;
            cat.Name = name;
            cat.Slot = slot;
            _slots[slot] = cat;
        }
        else
        {
            cat.Name = name;
        }

        _glyphBoxes[slot].IsEnabled = _slots[slot] != null;
        UpdateCount(slot);
        MarkDirty();
    }

    private void UpdateCount(int slot)
    {
        var cat = _slots[slot] ?? _removed[slot];
        int n = cat == null ? 0 : _work.Items.Count(i => i.CategoryId == cat.Id);
        _countTexts[slot].Text = _slots[slot] == null
            ? (n > 0 ? $"{n} 件（削除）" : "—")
            : $"{n} 件";
        _countTexts[slot].Foreground = _slots[slot] == null && n > 0
            ? new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80))
            : DefaultTextBrush();
    }

    private Brush DefaultTextBrush() =>
        (Brush?)TryFindResource("TextFillColorPrimaryBrush") ?? Brushes.White;

    private void SwapSlots(int a, int b)
    {
        (_slots[a], _slots[b]) = (_slots[b], _slots[a]);
        (_removed[a], _removed[b]) = (_removed[b], _removed[a]);
        if (_slots[a] != null) _slots[a]!.Slot = a;
        if (_slots[b] != null) _slots[b]!.Slot = b;
        if (_removed[a] != null) _removed[a]!.Slot = a;
        if (_removed[b] != null) _removed[b]!.Slot = b;
        BuildCategoryGrid();
        MarkDirty();
    }

    // =====================================================================
    // 全般タブ
    // =====================================================================

    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _suspendHotkey();
        HotkeyMessage.Foreground = DefaultTextBrush();
        HotkeyMessage.Text = "キーを押してください（Esc で入力を終了）";
    }

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _resumeHotkey();
        if (HotkeyMessage.Text.StartsWith("キーを押して", StringComparison.Ordinal)) HotkeyMessage.Text = "";
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape || key == Key.Tab)
        {
            HotkeyBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift
            or Key.RightShift or Key.LWin or Key.RWin or Key.None)
            return; // 修飾キーのみ

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && !IsStandaloneKey(key))
        {
            ShowHotkeyError("文字キーなどは単独では使えません。Ctrl・Alt・Shift・Win のいずれかと組み合わせてください（F1〜F24、Pause などは単独でも可）。");
            return;
        }

        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        var text = string.Join("+", parts);

        if (!HotkeyGesture.TryParse(text, out var gesture))
        {
            ShowHotkeyError($"{text} はホットキーとして使えません。");
            return;
        }

        HotkeyBox.Text = gesture.Text;
        HotkeyMessage.Foreground = DefaultTextBrush();
        HotkeyMessage.Text = $"{gesture.Text} に設定します（保存で反映）";
        MarkDirty();
    }

    private static bool IsStandaloneKey(Key key) =>
        key is >= Key.F1 and <= Key.F24 or Key.Pause or Key.Scroll or Key.Apps;

    private void ShowHotkeyError(string message)
    {
        HotkeyMessage.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80));
        HotkeyMessage.Text = message;
    }

    private void HoverDelaySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HoverDelayText == null) return; // InitializeComponent 中
        UpdateHoverDelayUi();
        MarkDirty();
    }

    private void UpdateHoverDelayUi()
    {
        HoverDelayText.Text = $"{(int)HoverDelaySlider.Value} ms";
        HoverDelayPanel.IsEnabled = HoverCheck.IsChecked == true;
        HoverDelayPanel.Opacity = HoverDelayPanel.IsEnabled ? 1 : 0.5;
    }

    // ---- 履歴 ----

    private void UpdateHistoryCount()
    {
        int n = _history.Entries.Count;
        HistoryCountText.Text = n == 0 ? "履歴はありません" : $"{n} 件";
        ClearHistoryButton.IsEnabled = n > 0;
    }

    /// <summary>履歴の消去は保存を待たずにすぐ行う（取り消せないため確認する）。</summary>
    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "起動の履歴をすべて消去しますか？\n（登録した項目は消えません）", "履歴の消去",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _history.Clear();
        UpdateHistoryCount();
    }

    // =====================================================================
    // 保存・キャンセル
    // =====================================================================

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!HotkeyGesture.TryParse(HotkeyBox.Text, out _))
        {
            Tabs.SelectedIndex = 2;
            ShowHotkeyError("ホットキーを設定してください。");
            return;
        }

        var categories = ActiveCategories.ToList();
        var ids = categories.Select(c => c.Id).ToHashSet();
        var orphaned = _work.Items.Where(i => !ids.Contains(i.CategoryId)).ToList();
        if (orphaned.Count > 0)
        {
            var answer = MessageBox.Show(this,
                $"削除したカテゴリに登録されていた項目 {orphaned.Count} 件も削除されます。よろしいですか？\n（登録先のファイルやフォルダ自体は削除されません）",
                "カテゴリの削除", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        var next = SettingsStore.Clone(_work);
        next.Hotkey = HotkeyBox.Text;
        next.Animation = AnimationCheck.IsChecked == true;
        next.HoverExpand = HoverCheck.IsChecked == true;
        next.HoverDelayMs = (int)HoverDelaySlider.Value;
        next.HistoryEnabled = HistoryCheck.IsChecked == true;
        next.Categories = categories.OrderBy(c => c.Slot).Select(c => new Category
        {
            Id = c.Id, Name = c.Name, Glyph = c.Glyph, Slot = c.Slot,
        }).ToList();
        next.Items = next.Items.Where(i => ids.Contains(i.CategoryId)).ToList();
        foreach (var group in next.Items.GroupBy(i => i.CategoryId))
        {
            int n = 0;
            foreach (var item in group.OrderBy(i => i.Order)) item.Order = n++;
        }

        var error = _apply(next);
        if (error != null)
        {
            MessageBox.Show(this, error, "保存できませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool autoStart = AutoStartCheck.IsChecked == true;
        if (autoStart != _autoStartInitial)
        {
            var autoStartError = AutoStart.SetEnabled(autoStart);
            if (autoStartError != null)
                MessageBox.Show(this, autoStartError + "\n（その他の設定は保存されました）", "Desk-Orbis 設定",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _closingConfirmed = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_dirty && !_closingConfirmed)
        {
            var answer = MessageBox.Show(this, "変更を保存せずに閉じますか？", "Desk-Orbis 設定",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        base.OnClosing(e);
    }
}
