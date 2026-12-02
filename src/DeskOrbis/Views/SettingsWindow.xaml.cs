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
using Container = DeskOrbis.Models.Container;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>項目一覧の1行。</summary>
public sealed class ItemRow
{
    public ItemRow(LaunchItem item, string name, string target)
    {
        Item = item;
        Name = name;
        Target = target;
    }

    public LaunchItem Item { get; }
    public string Name { get; }
    public string TypeText => ItemTypeText.Of(Item.Type);
    public string Target { get; }
    public string StateText => Item.Enabled ? L.T("表示") : L.T("非表示");
}

/// <summary>
/// 設定画面。設定の複製を編集し、保存時に apply コールバックで反映する。
/// apply はエラーメッセージ（ホットキー登録失敗など）を返し、null なら成功。
/// </summary>
public partial class SettingsWindow : Window
{
    private const int Slots = 8;
    private static readonly string[] DirectionNames = { L.T("上"), L.T("右上"), L.T("右"), L.T("右下"), L.T("下"), L.T("左下"), L.T("左"), L.T("左上") };
    private static readonly int[] SlotPriority = { 0, 2, 4, 6, 1, 3, 5, 7 };
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly AppSettings _work;
    private readonly Func<AppSettings, string?> _apply;
    private readonly Action _suspendHotkey;
    private readonly Action _resumeHotkey;
    private readonly HistoryStore _history;
    private readonly Func<AppSettings, (bool Ok, string Message)> _import;
    private readonly Action _reopen;

    // カテゴリはスロット単位で管理（名前を空にした分は _removed に退避し、同じ欄に再入力したら復元）
    private readonly Category?[] _slots = new Category?[Slots];
    private readonly Category?[] _removed = new Category?[Slots];
    // 空きスロットが無く表示できないカテゴリ（設定ファイルを手で編集して9個以上にした場合など）。保存で消さずにそのまま残す
    private readonly List<Category> _overflow = new();
    private readonly ComboBox[] _glyphBoxes = new ComboBox[Slots];
    private readonly TextBox[] _nameBoxes = new TextBox[Slots];
    private readonly TextBlock[] _countTexts = new TextBlock[Slots];

    private bool _loading;
    private bool _dirty;
    private bool _closingConfirmed;
    private bool _autoStartInitial; // 開いた時点の状態（変更したときだけレジストリを書き換える）
    private bool _autoStartTouched; // この画面でチェックを操作したか

    public SettingsWindow(AppSettings work, string settingsPath,
        Func<AppSettings, string?> apply, Action suspendHotkey, Action resumeHotkey, HistoryStore history,
        Func<AppSettings, (bool Ok, string Message)> import, Action reopen,
        Func<System.Threading.Tasks.Task<UpdateResult>>? checkUpdates = null, Action<string?>? openUpdatePage = null)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        System.Windows.Automation.AutomationProperties.SetName(SupportButton, L.T("開発を応援する"));
        _work = work;
        _apply = apply;
        _suspendHotkey = suspendHotkey;
        _resumeHotkey = resumeHotkey;
        _history = history;
        _import = import;
        _reopen = reopen;
        _checkUpdates = checkUpdates;
        _openUpdatePage = openUpdatePage;

        _loading = true;
        LoadSlots();
        BuildCategoryGrid();
        RefreshCategoryList();

        LanguageBox.Items.Add(new ComboBoxItem
        {
            Content = L.F("自動（{0}）", L.All.First(l => l.Code == L.Resolve(L.Auto)).NativeName),
            Tag = L.Auto,
        });
        foreach (var language in L.All)
            LanguageBox.Items.Add(new ComboBoxItem { Content = language.NativeName, Tag = language.Code });
        var currentLanguage = L.Normalize(work.Language) ?? L.Auto;
        LanguageBox.SelectedItem = LanguageBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == currentLanguage)
                                   ?? LanguageBox.Items[0];
        HotkeyBox.Text = work.Hotkey;
        AnimationCheck.IsChecked = work.Animation;
        HoverCheck.IsChecked = work.HoverExpand;
        HoverDelaySlider.Value = Math.Clamp(work.HoverDelayMs, 0, 500);
        UpdateHoverDelayUi();
        SettingsPathText.Text = settingsPath;
        CurrentVersionText.Text = L.F("今のバージョン: {0}", UpdateChecker.CurrentText);
        UpdateCheck.IsChecked = work.CheckForUpdates;
        UpdateCheck.Click += (_, _) => MarkDirty();
        CheckUpdateButton.IsEnabled = checkUpdates != null;
        HistoryCheck.IsChecked = work.HistoryEnabled;
        ShowRecentCheck.IsChecked = work.ShowRecent;
        ShowFrequentCheck.IsChecked = work.ShowFrequentOnHome;
        SearchAppsCheck.IsChecked = work.SearchStartMenuApps;
        BrowseFoldersCheck.IsChecked = work.BrowseFolders;
        SwitchRunningCheck.IsChecked = work.SwitchToRunning;
        UpdateHistoryUi();
        UpdateHistoryCount();
        _discDark = AppearancePresets.Normalize(work.DiscColor) ?? AppearancePresets.DefaultDiscColor;
        _discLight = AppearancePresets.Normalize(work.DiscColorLight) ?? AppearancePresets.DefaultLightDiscColor;
        foreach (var (theme, label) in new[] { (ColorTheme.Dark, L.T("ダーク")), (ColorTheme.Light, L.T("ライト")), (ColorTheme.System, L.T("Windows の設定に合わせる")) })
            ThemeBox.Items.Add(new ComboBoxItem { Content = label, Tag = theme });
        ThemeBox.SelectedItem = ThemeBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (ColorTheme)i.Tag == work.Theme) ?? ThemeBox.Items[0];
        // 円の色は、今の配色の分から見せる
        _discEditingLight = Palette.ResolveLight(work.Theme);
        (_discEditingLight ? DiscLightRadio : DiscDarkRadio).IsChecked = true;
        BuildDiscColorPresets();
        DiscColorBox.Text = _discEditingLight ? _discLight : _discDark;
        _themeUiReady = true;
        DiscOpacitySlider.Value = Math.Clamp(work.DiscOpacity, 50, 100);
        MenuScaleSlider.Value = Math.Clamp(work.MenuScale, 80, 130);
        MenuScaleText.Text = $"{(int)MenuScaleSlider.Value} %";
        SoundThemeBox.Items.Add(new ComboBoxItem { Content = L.T("なし（鳴らさない）"), Tag = null });
        foreach (var (theme, label) in UiSounds.Themes)
            SoundThemeBox.Items.Add(new ComboBoxItem { Content = label, Tag = theme });
        SoundThemeBox.SelectedItem = work.Sounds
            ? SoundThemeBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is SoundTheme t && t == work.SoundTheme) ?? SoundThemeBox.Items.Cast<ComboBoxItem>().First(i => i.Tag is SoundTheme.Nebula)
            : SoundThemeBox.Items[0];
        SoundVolumeSlider.Value = Math.Clamp(work.SoundVolume, 10, 100);
        SoundOnOpenCheck.IsChecked = work.SoundOnOpen;
        SoundOnRotateCheck.IsChecked = work.SoundOnRotate;
        SoundOnLaunchCheck.IsChecked = work.SoundOnLaunch;
        foreach (var check in new[] { SoundOnOpenCheck, SoundOnRotateCheck, SoundOnLaunchCheck })
            check.Click += (_, _) => MarkDirty();
        UpdateSoundUi();
        _soundUiReady = true;
        StarCheck.IsChecked = work.StarEffect;
        ListPanelCheck.IsChecked = work.ShowListPanel;
        KeyHintsCheck.IsChecked = work.ShowKeyHints;
        foreach (var (effect, label) in new[]
        {
            (LaunchEffect.None, L.T("なし（すぐに閉じる）")),
            (LaunchEffect.Shine, L.T("輝く")),
            (LaunchEffect.Supernova, L.T("超新星（爆発）")),
            (LaunchEffect.ShootingStar, L.T("流れ星")),
            (LaunchEffect.Random, L.T("ランダム（毎回いずれか）")),
        })
            LaunchEffectBox.Items.Add(new ComboBoxItem { Content = label, Tag = effect });
        LaunchEffectBox.SelectedItem = LaunchEffectBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (LaunchEffect)i.Tag == work.LaunchEffect)
                                       ?? LaunchEffectBox.Items[0];
        UpdateDiscColorUi();

        var autoStart = AutoStart.GetState();
        _autoStartInitial = autoStart == AutoStartState.Enabled;
        AutoStartCheck.IsChecked = _autoStartInitial;
        AutoStartNote.Visibility = autoStart == AutoStartState.DisabledByUser ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;

        AnimationCheck.Click += (_, _) => MarkDirty();
        AutoStartCheck.Click += (_, _) => { _autoStartTouched = true; MarkDirty(); };
        Activated += (_, _) => SyncAutoStart();
        HistoryCheck.Click += (_, _) => { UpdateHistoryUi(); MarkDirty(); };
        ShowRecentCheck.Click += (_, _) => MarkDirty();
        ShowFrequentCheck.Click += (_, _) => MarkDirty();
        SearchAppsCheck.Click += (_, _) => MarkDirty();
        BrowseFoldersCheck.Click += (_, _) => MarkDirty();
        SwitchRunningCheck.Click += (_, _) => MarkDirty();
        StarCheck.Click += (_, _) => MarkDirty();
        ListPanelCheck.Click += (_, _) => MarkDirty();
        KeyHintsCheck.Click += (_, _) => MarkDirty();
        HoverCheck.Click += (_, _) => { UpdateHoverDelayUi(); MarkDirty(); };
        UpdateItemButtons();
    }

    // =====================================================================
    // 共通
    // =====================================================================

    /// <summary>この画面でチェックを触っていなければ、常駐アイコンなど外で変えた今の状態に合わせる。</summary>
    private void SyncAutoStart()
    {
        if (_autoStartTouched) return;
        var state = AutoStart.GetState();
        _autoStartInitial = state == AutoStartState.Enabled;
        AutoStartCheck.IsChecked = _autoStartInitial;
        AutoStartNote.Visibility = state == AutoStartState.DisabledByUser ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        StatusText.Text = L.T("未保存の変更があります");
    }

    private IEnumerable<Category> ActiveCategories => _slots.Where(c => c != null).Select(c => c!);

    /// <summary>保存で残すカテゴリ（表示中のものと、表示できない9個目以降）。</summary>
    private IEnumerable<Category> KeptCategories => ActiveCategories.Concat(_overflow);

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 子要素の SelectionChanged もバブルしてくるので、タブ自体の切替だけ扱う
        if (e.OriginalSource != Tabs || CategoryList == null) return;
        if (Tabs.SelectedIndex == 0) RefreshCategoryList();
        else if (Tabs.SelectedIndex == 1)
            for (int slot = 0; slot < Slots; slot++) UpdateCount(slot); // 項目タブでの追加・削除を件数に反映
    }

    // =====================================================================
    // 項目タブ
    // =====================================================================

    private Category? CurrentCategory => (CategoryList.SelectedItem as ListBoxItem)?.Tag as Category;
    private ItemRow? CurrentRow => ItemList.SelectedItem as ItemRow;

    /// <summary>一覧で開いているグループ（外側から順）。空ならカテゴリの直下。</summary>
    private readonly List<LaunchItem> _groupPath = new();
    private string? CurrentGroupId => _groupPath.Count == 0 ? null : _groupPath[^1].Id;

    /// <summary>編集中のカテゴリ（未保存の追加・削除を含む）と項目をまとめた見え方。</summary>
    private AppSettings View => new() { Categories = ActiveCategories.ToList(), Items = _work.Items };

    private bool _refreshingCategories;

    private void RefreshCategoryList()
    {
        var keepId = CurrentCategory?.Id;
        // 一覧を作り直す間の選択変更では、開いているグループを閉じない（同じカテゴリならそのまま戻す）
        _refreshingCategories = true;
        try { RefreshCategoryListCore(keepId); }
        finally { _refreshingCategories = false; }
        RefreshItems();
    }

    private void RefreshCategoryListCore(string? keepId)
    {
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
        // 同じカテゴリでも、開いていたグループが無くなっていたら（削除・別カテゴリへの移動）閉じる
        if (target == null || ((Category)target.Tag).Id != keepId || _groupPath.Any(g => !_work.Items.Contains(g) || g.CategoryId != keepId))
            _groupPath.Clear();
        CategoryList.SelectedItem = target;
    }

    private void RefreshItems(LaunchItem? select = null)
    {
        var cat = CurrentCategory;
        var keep = select ?? CurrentRow?.Item;
        var view = View;
        var rows = new List<ItemRow>();
        if (cat != null)
        {
            foreach (var item in ItemTree.Children(view, cat.Id, CurrentGroupId))
            {
                switch (item.Type)
                {
                    case ItemType.Group:
                        rows.Add(new ItemRow(item, item.Name + "  ›", L.F("{0} 件", ItemTree.Children(view, cat.Id, item.Id).Count)));
                        break;
                    case ItemType.Link:
                        var target = ItemTree.Resolve(view, item);
                        rows.Add(target == null
                            ? new ItemRow(item, L.T("（リンク先がありません）"), "")
                            : new ItemRow(item, "⤷ " + target.Name, L.F("リンク元: {0}", ItemTree.LocationLabel(view, target))));
                        break;
                    default:
                        rows.Add(new ItemRow(item, item.Name, item.Type == ItemType.Text ? L.T("定型文: ") + FirstLine(item.Target) : item.Target));
                        break;
                }
            }
        }
        ItemList.ItemsSource = rows;
        ItemList.SelectedItem = rows.FirstOrDefault(r => r.Item == keep);
        if (ItemList.SelectedItem != null) ItemList.ScrollIntoView(ItemList.SelectedItem);

        PathText.Text = cat == null ? "" :
            string.Join(ItemTree.PathSeparator, new[] { cat.Name }.Concat(_groupPath.Select(g => g.Name)));
        UpButton.IsEnabled = _groupPath.Count > 0;
        UpdateItemButtons();
    }

    /// <summary>定型文などの複数行の文章の1行目（一覧の補足用）。</summary>
    private static string FirstLine(string text)
    {
        var line = (text ?? "").Replace("\r", "").Split('\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        return line.Length > 60 ? line[..60] + "…" : line;
    }

    private void UpdateItemButtons()
    {
        bool hasCat = CurrentCategory != null;
        bool hasRow = CurrentRow != null;
        AddItemButton.IsEnabled = hasCat;
        AddGroupButton.IsEnabled = hasCat;
        AddLinkButton.IsEnabled = hasCat;
        EditItemButton.IsEnabled = hasRow;
        DeleteItemButton.IsEnabled = hasRow;
        MoveUpButton.IsEnabled = hasRow && ItemList.SelectedIndex > 0;
        MoveDownButton.IsEnabled = hasRow && ItemList.SelectedIndex < ItemList.Items.Count - 1;
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingCategories)
        {
            e.Handled = true;
            return;
        }
        _groupPath.Clear();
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
        if (CurrentRow != null) OpenRow(CurrentRow.Item);
    }

    private void ItemList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Back && _groupPath.Count > 0) { GoUp(); e.Handled = true; return; }
        if (CurrentRow == null) return;
        if (e.Key == Key.Enter) { OpenRow(CurrentRow.Item); e.Handled = true; }
        else if (e.Key == Key.Delete) { DeleteItem(CurrentRow.Item); e.Handled = true; }
    }

    /// <summary>行を開く: グループは中に入り、それ以外は編集する。</summary>
    private void OpenRow(LaunchItem item)
    {
        if (item.Type == ItemType.Group)
        {
            _groupPath.Add(item);
            RefreshItems();
            if (ItemList.Items.Count > 0) ItemList.SelectedIndex = 0;
        }
        else
        {
            EditItem(item);
        }
    }

    private void Up_Click(object sender, RoutedEventArgs e) => GoUp();

    private void GoUp()
    {
        if (_groupPath.Count == 0) return;
        var left = _groupPath[^1];
        _groupPath.RemoveAt(_groupPath.Count - 1);
        RefreshItems(left);
    }

    /// <summary>指定したまとまりを一覧に表示する。</summary>
    private void NavigateTo(string categoryId, string? groupId, LaunchItem? select = null)
    {
        var target = CategoryList.Items.Cast<ListBoxItem>().FirstOrDefault(i => ((Category)i.Tag).Id == categoryId);
        if (target != null && CategoryList.SelectedItem != target) CategoryList.SelectedItem = target; // ここで _groupPath は空になる
        _groupPath.Clear();
        var view = View;
        var group = groupId == null ? null : view.Items.FirstOrDefault(i => i.Id == groupId && i.Type == ItemType.Group);
        if (group != null) _groupPath.AddRange(ItemTree.Ancestors(view, group));
        RefreshItems(select);
    }

    private string CurrentLocationLabel()
    {
        var cat = CurrentCategory;
        return cat == null ? "" : string.Join(ItemTree.PathSeparator, new[] { cat.Name }.Concat(_groupPath.Select(g => g.Name)));
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var cat = CurrentCategory;
        if (cat == null) return;

        var dlg = new ItemEditDialog(null, ItemTree.Containers(View), cat.Id, CurrentGroupId) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var item = dlg.Result;
        item.Id = Guid.NewGuid().ToString("N");
        item.Order = ItemTree.NextOrder(View, item.CategoryId, item.ParentId);
        _work.Items.Add(item);
        MarkDirty();
        NavigateTo(item.CategoryId, item.ParentId, item);
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var cat = CurrentCategory;
        if (cat == null) return;
        if (_groupPath.Count >= ItemTree.MaxGroupDepth)
        {
            MessageBox.Show(this, ItemTree.GroupDepthMessage, L.T("グループの追加"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new CategoryEditDialog(L.T("グループの追加"), CurrentLocationLabel(), null, null) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var group = new LaunchItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CategoryId = cat.Id,
            ParentId = CurrentGroupId,
            Type = ItemType.Group,
            Name = dlg.CategoryName,
            Icon = dlg.Glyph,
            Color = dlg.Color,
            Order = ItemTree.NextOrder(View, cat.Id, CurrentGroupId),
        };
        _work.Items.Add(group);
        MarkDirty();
        RefreshItems(group);
    }

    private void AddLink_Click(object sender, RoutedEventArgs e)
    {
        var cat = CurrentCategory;
        if (cat == null) return;

        var view = View;
        var activeIds = ActiveCategories.Select(c => c.Id).ToHashSet();
        var entries = view.Items
            .Where(ItemTree.IsLaunchable)
            .Where(i => activeIds.Contains(i.CategoryId)) // 削除予定のカテゴリの項目は除く
            .Select(i => new PickEntry(i.Name, ItemTree.LocationLabel(view, i), i.Id))
            .OrderBy(x => x.SubText).ThenBy(x => x.Text)
            .ToList();
        var dlg = new PickDialog(L.T("リンクを追加"), L.F("「{0}」に置く項目を選んでください。", CurrentLocationLabel()), entries) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.SelectedTag is not string targetId) return;

        var target = view.Items.First(i => i.Id == targetId);
        bool exists = ItemTree.Children(view, cat.Id, CurrentGroupId)
            .Any(i => i.Id == targetId || (i.Type == ItemType.Link && i.LinkTargetId == targetId));
        if (exists)
        {
            MessageBox.Show(this, L.F("「{0}」には、すでに「{1}」があります。", CurrentLocationLabel(), target.Name), L.T("リンクを追加"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var link = new LaunchItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CategoryId = cat.Id,
            ParentId = CurrentGroupId,
            Type = ItemType.Link,
            LinkTargetId = targetId,
            Name = target.Name,
            Order = ItemTree.NextOrder(view, cat.Id, CurrentGroupId),
        };
        _work.Items.Add(link);
        MarkDirty();
        RefreshItems(link);
    }

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentRow != null) EditItem(CurrentRow.Item);
    }

    /// <summary>編集。グループは名前とアイコン、リンクはリンク元の項目を編集する。</summary>
    private void EditItem(LaunchItem item)
    {
        var view = View;
        if (item.Type == ItemType.Group)
        {
            var location = ItemTree.Containers(view).FirstOrDefault(c => c.CategoryId == item.CategoryId && c.GroupId == item.ParentId)?.Label ?? "";
            var gd = new CategoryEditDialog(L.T("グループの編集"), location, item.Name, item.Icon ?? ItemTree.GroupGlyph, item.Color) { Owner = this };
            if (gd.ShowDialog() != true) return;
            item.Name = gd.CategoryName;
            item.Icon = gd.Glyph;
            item.Color = gd.Color;
            MarkDirty();
            RefreshItems(item);
            return;
        }

        var original = item.Type == ItemType.Link ? ItemTree.Resolve(view, item) : item;
        if (original == null) return;
        if (!ActiveCategories.Any(c => c.Id == original.CategoryId))
        {
            MessageBox.Show(this, L.T("リンク元の項目は、削除するカテゴリにあります。カテゴリタブで名前を入れ直すと元に戻せます。"),
                L.T("項目の編集"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new ItemEditDialog(original, ItemTree.Containers(view), original.CategoryId, original.ParentId) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var edited = dlg.Result;
        if (edited.CategoryId != original.CategoryId || edited.ParentId != original.ParentId)
        {
            if (ItemTree.CheckMove(view, original, edited.CategoryId, edited.ParentId) is { } moveError)
            {
                MessageBox.Show(this, moveError.Message, L.T("項目の編集"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            edited.Order = ItemTree.NextOrder(view, edited.CategoryId, edited.ParentId);
        }
        int index = _work.Items.IndexOf(original);
        _work.Items[index] = edited;
        MarkDirty();

        // リンクから編集した場合は今の一覧のまま、本体を編集した場合は移動先を表示
        if (item.Type == ItemType.Link) RefreshItems(item);
        else NavigateTo(edited.CategoryId, edited.ParentId, edited);
    }

    private void DeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentRow != null) DeleteItem(CurrentRow.Item);
    }

    private void DeleteItem(LaunchItem item)
    {
        string title, message;
        if (item.Type == ItemType.Link)
        {
            title = L.T("リンクを外す");
            message = L.T("このリンクを外しますか？\n（リンク元の項目はそのまま残ります）");
        }
        else
        {
            var (contents, links) = ItemTree.CountDeletion(View, item);
            bool isGroup = item.Type == ItemType.Group;
            title = isGroup ? L.T("グループの削除") : L.T("項目の削除");
            message = isGroup ? L.F("グループ「{0}」を削除しますか？", item.Name) : L.F("「{0}」を削除しますか？", item.Name);
            if (contents > 0) message += L.F("\n中の項目 {0} 件も削除されます。", contents);
            if (links > 0) message += L.F("\nほかの場所にあるリンク {0} 件も削除されます。", links);
            message += L.T("\n（登録先のファイルやフォルダ自体は削除されません）");
        }
        var answer = MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        int index = ItemList.SelectedIndex;
        ItemTree.Delete(View, item);
        ItemTree.Normalize(View);
        MarkDirty();
        RefreshItems();
        if (ItemList.Items.Count > 0)
        {
            ItemList.SelectedIndex = Math.Min(Math.Max(index, 0), ItemList.Items.Count - 1);
            UpdateItemButtons();
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveItem(-1);

    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveItem(1);

    private void MoveItem(int delta)
    {
        var row = CurrentRow;
        var cat = CurrentCategory;
        if (row == null || cat == null) return;

        var list = ItemTree.Children(View, cat.Id, CurrentGroupId);
        for (int n = 0; n < list.Count; n++) list[n].Order = n;
        int i0 = list.IndexOf(row.Item);
        int i1 = i0 + delta;
        if (i0 < 0 || i1 < 0 || i1 >= list.Count) return;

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
            item.ParentId = CurrentGroupId;
            item.Order = ItemTree.NextOrder(View, cat.Id, CurrentGroupId);
            _work.Items.Add(item);
            last = item;
        }
        if (last == null) return;
        MarkDirty();
        RefreshItems(last);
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
            bool placed = false;
            foreach (var s in SlotPriority)
            {
                if (_slots[s] != null) continue;
                c.Slot = s;
                _slots[s] = c;
                placed = true;
                break;
            }
            if (!placed) _overflow.Add(c);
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
        AddCell(new TextBlock { Text = L.T("方向"), Opacity = 0.6, Margin = new Thickness(2, 0, 0, 6) }, 0, 0);
        AddCell(new TextBlock { Text = L.T("アイコン"), Opacity = 0.6, Margin = new Thickness(0, 0, 0, 6) }, 0, 1);
        AddCell(new TextBlock { Text = L.T("名前（空欄で空き）"), Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 2);
        AddCell(new TextBlock { Text = L.T("項目数"), Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 3);
        AddCell(new TextBlock { Text = L.T("入れ替え"), Opacity = 0.6, Margin = new Thickness(12, 0, 0, 6) }, 0, 4);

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

            var glyphBox = GlyphPicker.Create((cat ?? _removed[slot])?.Glyph ?? GlyphPresets.Default);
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
            swap.Children.Add(IconButton("", L.T("前の方向（反時計回り）と入れ替え"), () => SwapSlots(s, (s + Slots - 1) % Slots)));
            swap.Children.Add(IconButton("", L.T("次の方向（時計回り）と入れ替え"), () => SwapSlots(s, (s + 1) % Slots)));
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
            ? (n > 0 ? L.F("{0} 件（削除）", n) : "—")
            : L.F("{0} 件", n);
        if (_slots[slot] == null && n > 0) _countTexts[slot].Foreground = Palette.DialogError;
        else UseDefaultText(_countTexts[slot]);
    }

    /// <summary>文字色を、テーマの標準の文字色に戻す（明暗を切り替えても追従するよう、リソースを参照する）。</summary>
    private static void UseDefaultText(TextBlock text) =>
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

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
        UseDefaultText(HotkeyMessage);
        HotkeyMessage.Text = L.T("キーを押してください（Esc で入力を終了）");
        _hotkeyPromptShown = true;
    }

    /// <summary>「キーを押してください」を表示中か。</summary>
    private bool _hotkeyPromptShown;

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _resumeHotkey();
        if (_hotkeyPromptShown) HotkeyMessage.Text = "";
        _hotkeyPromptShown = false;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey, // 日本語入力がオンのときも、押したキーそのもので扱う
            _ => e.Key,
        };
        // Alt+F4 はウィンドウを閉じる操作として通す（ホットキーにすると全アプリで Alt+F4 が使えなくなる）
        if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt) return;
        e.Handled = true;

        if (key == Key.Escape || key == Key.Tab)
        {
            bool back = key == Key.Tab && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            HotkeyBox.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
            return;
        }
        if (key is Key.ImeProcessed or Key.DeadCharProcessed or Key.ImeConvert or Key.ImeNonConvert
            or Key.KanaMode or Key.KanjiMode or Key.ImeModeChange or Key.OemAuto or Key.OemEnlw or Key.OemCopy)
        {
            ShowHotkeyError(L.T("日本語入力の切り替えに使うキーは、ホットキーにできません。"));
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift
            or Key.RightShift or Key.LWin or Key.RWin or Key.None)
            return; // 修飾キーのみ

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && !IsStandaloneKey(key))
        {
            ShowHotkeyError(L.T("文字キーなどは単独では使えません。Ctrl・Alt・Shift・Win のいずれかと組み合わせてください（F1〜F24、Pause などは単独でも可）。"));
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
            ShowHotkeyError(L.F("{0} はホットキーとして使えません。", text));
            return;
        }

        HotkeyBox.Text = gesture.Text;
        UseDefaultText(HotkeyMessage);
        HotkeyMessage.Text = L.F("{0} に設定します（保存で反映）", gesture.Text);
        _hotkeyPromptShown = false;
        MarkDirty();
    }

    private static bool IsStandaloneKey(Key key) =>
        key is >= Key.F1 and <= Key.F24 or Key.Pause or Key.Scroll or Key.Apps;

    private void ShowHotkeyError(string message)
    {
        HotkeyMessage.Foreground = Palette.DialogError;
        HotkeyMessage.Text = message;
        _hotkeyPromptShown = false;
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

    // ---- 見た目 ----

    private readonly List<Border> _discSwatches = new();

    /// <summary>円の色の見本（クリックでその色を選ぶ）。</summary>
    private void BuildDiscColorPresets()
    {
        DiscColorPresets.Children.Clear();
        _discSwatches.Clear();
        foreach (var (name, color) in _discEditingLight ? AppearancePresets.LightDiscColors : AppearancePresets.DiscColors)
        {
            AppearancePresets.TryParseRgb(color, out var r, out var g, out var b);
            var swatch = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromRgb(r, g, b)),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand, ToolTip = $"{name}  {color}", Tag = color,
            };
            swatch.MouseLeftButtonUp += (_, _) => DiscColorBox.Text = color;
            _discSwatches.Add(swatch);
            DiscColorPresets.Children.Add(swatch);
        }
    }

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        MarkDirty();
        e.Handled = true; // タブの切り替えとして扱われないように
    }

    private void LaunchEffectBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        MarkDirty();
        e.Handled = true; // タブの切り替えとして扱われないように
    }

    private void DiscColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (DiscColorPreview == null) return; // InitializeComponent 中
        UpdateDiscColorUi();
        MarkDirty();
    }

    // ---------------- 更新 ----------------

    private readonly Func<System.Threading.Tasks.Task<UpdateResult>>? _checkUpdates;
    private readonly Action<string?>? _openUpdatePage;
    private string? _updatePage;

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_checkUpdates == null) return;
        CheckUpdateButton.IsEnabled = false;
        OpenUpdatePageButton.Visibility = Visibility.Collapsed;
        UseDefaultText(UpdateResultText);
        UpdateResultText.Text = L.T("確認しています...");
        var result = await _checkUpdates();
        CheckUpdateButton.IsEnabled = true;
        _updatePage = result.PageUrl;
        switch (result.Status)
        {
            case UpdateStatus.Available:
                UpdateResultText.Text = L.F("新しいバージョン {0} があります。", result.LatestVersion);
                OpenUpdatePageButton.Visibility = Visibility.Visible;
                break;
            case UpdateStatus.UpToDate:
                UpdateResultText.Text = L.T("最新のバージョンです。");
                break;
            case UpdateStatus.NoRelease:
                UpdateResultText.Text = L.T("公開されているバージョンはまだありません。");
                break;
            default:
                UpdateResultText.Foreground = Palette.DialogError;
                UpdateResultText.Text = L.F("確認できませんでした（{0}）。インターネットにつながっているか確かめてください。", result.Error);
                break;
        }
    }

    private void OpenUpdatePage_Click(object sender, RoutedEventArgs e) => _openUpdatePage?.Invoke(_updatePage);

    // ---------------- 操作音 ----------------

    /// <summary>初期表示が終わったか（それまでの選択変更では音を鳴らさない）。</summary>
    private bool _soundUiReady;

    /// <summary>音量を動かしている間は鳴らさず、止まってから1回だけ試しに鳴らす。</summary>
    private System.Windows.Threading.DispatcherTimer? _soundPreviewTimer;

    private SoundTheme? SelectedSoundTheme => SoundThemeBox.SelectedItem is ComboBoxItem { Tag: SoundTheme t } ? t : null;

    private void UpdateSoundUi()
    {
        bool on = SelectedSoundTheme != null;
        SoundVolumePanel.IsEnabled = on;
        SoundVolumePanel.Opacity = on ? 1 : 0.45; // ライト配色のスライダーは無効でも色が残るため、薄くして分かるように
        SoundScenesPanel.IsEnabled = on;
        SoundVolumeText.Text = $"{(int)SoundVolumeSlider.Value} %";
    }

    private void PreviewSound(SoundKind kind)
    {
        if (!IsLoaded) return;
        if (SelectedSoundTheme is SoundTheme theme) UiSounds.Play(theme, kind, (int)SoundVolumeSlider.Value);
    }

    private void SoundThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true; // タブの切り替えとして扱われないように
        if (!_soundUiReady) return;
        UpdateSoundUi();
        MarkDirty();
        PreviewSound(SoundKind.Open); // 選んだらすぐ試しに鳴らす
    }

    private void SoundVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_soundUiReady) return;
        UpdateSoundUi();
        MarkDirty();
        if (_soundPreviewTimer == null)
        {
            _soundPreviewTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _soundPreviewTimer.Tick += (_, _) => { _soundPreviewTimer.Stop(); PreviewSound(SoundKind.Open); };
        }
        _soundPreviewTimer.Stop();
        _soundPreviewTimer.Start();
    }

    private void PlayOpenSound_Click(object sender, RoutedEventArgs e) => PreviewSound(SoundKind.Open);

    private void PlayLaunchSound_Click(object sender, RoutedEventArgs e) => PreviewSound(SoundKind.Launch);

    /// <summary>回転の音: 時計回りを3回、続けて反時計回りを3回（ホイールで回したときの感じ）。</summary>
    private async void PlayRotateSound_Click(object sender, RoutedEventArgs e)
    {
        foreach (var kind in new[] { SoundKind.RotateClockwise, SoundKind.RotateClockwise, SoundKind.RotateClockwise,
                     SoundKind.RotateCounterClockwise, SoundKind.RotateCounterClockwise, SoundKind.RotateCounterClockwise })
        {
            if (!IsLoaded) return; // 閉じたら止める
            PreviewSound(kind);
            await System.Threading.Tasks.Task.Delay(kind == SoundKind.RotateClockwise ? 160 : 170);
        }
    }

    private void MenuScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MenuScaleText == null) return; // InitializeComponent 中
        MenuScaleText.Text = $"{(int)MenuScaleSlider.Value} %";
        MarkDirty();
    }

    private void DiscOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (DiscOpacityText == null) return; // InitializeComponent 中
        UpdateDiscColorUi();
        MarkDirty();
    }

    /// <summary>見本の選択表示・プレビュー（濃さも反映）・入力エラーを更新する。</summary>
    private void UpdateDiscColorUi()
    {
        var normalized = AppearancePresets.Normalize(DiscColorBox.Text);
        DiscOpacityText.Text = $"{(int)DiscOpacitySlider.Value} %";
        DiscColorError.Text = normalized == null ? L.T("#RRGGBB の形式で入力してください") : "";
        if (normalized != null && AppearancePresets.TryParseRgb(normalized, out var r, out var g, out var b))
            DiscColorPreview.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(DiscOpacitySlider.Value * 2.55), r, g, b));
        foreach (var s in _discSwatches)
            s.BorderBrush = (string)s.Tag == normalized ? Palette.Accent : Palette.DialogOutline;
    }

    // ---- 配色 ----

    /// <summary>円の色（ダーク用・ライト用）。入力欄には、選んでいる方を出す。</summary>
    private string _discDark = AppearancePresets.DefaultDiscColor;
    private string _discLight = AppearancePresets.DefaultLightDiscColor;
    private bool _discEditingLight;
    private bool _themeUiReady;

    /// <summary>入力欄の色を、編集中の方（ダーク用／ライト用）へ書き戻す。読めない入力なら書き戻さない。</summary>
    private void StoreDiscColorText()
    {
        var normalized = AppearancePresets.Normalize(DiscColorBox.Text);
        if (normalized == null) return;
        if (_discEditingLight) _discLight = normalized;
        else _discDark = normalized;
    }

    private void SwitchDiscVariant(bool light)
    {
        if (light == _discEditingLight) return;
        if (AppearancePresets.Normalize(DiscColorBox.Text) == null)
        {
            // 読めない入力のまま切り替えると消えてしまうので、元の方に戻してエラーを見せる
            (_discEditingLight ? DiscLightRadio : DiscDarkRadio).IsChecked = true;
            UpdateDiscColorUi();
            return;
        }
        StoreDiscColorText();
        _discEditingLight = light;
        BuildDiscColorPresets();
        DiscColorBox.Text = light ? _discLight : _discDark; // 書き換えで MarkDirty されるが、値は変わらない
        UpdateDiscColorUi();
    }

    private void DiscVariant_Checked(object sender, RoutedEventArgs e)
    {
        if (!_themeUiReady) return;
        bool wasDirty = _dirty;
        SwitchDiscVariant(DiscLightRadio.IsChecked == true);
        if (!wasDirty)
        {
            // 見る方を切り替えただけでは「未保存の変更」にしない
            _dirty = false;
            StatusText.Text = "";
        }
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true; // タブの切り替えとして扱われないように
        if (!_themeUiReady || ThemeBox.SelectedItem is not ComboBoxItem { Tag: ColorTheme theme }) return;
        MarkDirty();
        // 円の色は、選んだ配色で実際に使う方を見せる
        (Palette.ResolveLight(theme) ? DiscLightRadio : DiscDarkRadio).IsChecked = true;
    }

    // ---- 履歴 ----

    private void UpdateHistoryCount()
    {
        int n = _history.Entries.Count;
        HistoryCountText.Text = n == 0 ? L.T("履歴はありません") : L.F("{0} 件", n);
        ClearHistoryButton.IsEnabled = n > 0;
    }

    /// <summary>履歴の消去は保存を待たずにすぐ行う（取り消せないため確認する）。</summary>
    /// <summary>記録しないときは「表示する」も選べないようにする。</summary>
    private void UpdateHistoryUi() =>
        ShowRecentCheck.IsEnabled = ShowFrequentCheck.IsEnabled = HistoryCheck.IsChecked == true;

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, L.T("起動の履歴をすべて消去しますか？\n（登録した項目は消えません）"), L.T("履歴の消去"),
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
            ShowHotkeyError(L.T("ホットキーを設定してください。"));
            return;
        }

        if (AppearancePresets.Normalize(DiscColorBox.Text) == null)
        {
            Tabs.SelectedIndex = 3; // 見た目
            DiscColorError.Text = L.T("#RRGGBB の形式で入力してください");
            return;
        }

        var ids = KeptCategories.Select(c => c.Id).ToHashSet();
        var removedCategoryIds = _removed.Where(c => c != null && !ids.Contains(c.Id)).Select(c => c!.Id).ToHashSet();
        var orphaned = _work.Items.Where(i => removedCategoryIds.Contains(i.CategoryId)).ToList();
        if (orphaned.Count > 0)
        {
            // 削除するカテゴリの項目を参照している、ほかのカテゴリのリンクも一緒に消える
            var removedIds = orphaned.Select(i => i.Id).ToHashSet();
            int links = _work.Items.Count(i => ids.Contains(i.CategoryId) && i.Type == ItemType.Link && removedIds.Contains(i.LinkTargetId ?? ""));
            var answer = MessageBox.Show(this,
                L.F("削除したカテゴリに登録されていた項目 {0} 件も削除されます。", orphaned.Count) +
                (links > 0 ? L.F("\nほかのカテゴリにある、これらへのリンク {0} 件も削除されます。", links) : "") +
                L.T("\nよろしいですか？\n（登録先のファイルやフォルダ自体は削除されません）"),
                L.T("カテゴリの削除"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        var next = BuildSettings();
        var error = _apply(next);
        if (error != null)
        {
            MessageBox.Show(this, error, L.T("保存できませんでした"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool autoStart = AutoStartCheck.IsChecked == true;
        if (autoStart != _autoStartInitial)
        {
            var autoStartError = AutoStart.SetEnabled(autoStart);
            if (autoStartError != null)
                MessageBox.Show(this, autoStartError + L.T("\n（その他の設定は保存されました）"), L.T("Desk-Orbis 設定"),
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _closingConfirmed = true;
        Close();
    }

    /// <summary>画面の内容から保存する設定を組み立てる（保存とエクスポートで共用）。</summary>
    private AppSettings BuildSettings()
    {
        var categories = KeptCategories.ToList();
        var ids = categories.Select(c => c.Id).ToHashSet();
        var next = SettingsStore.Clone(_work);
        next.Hotkey = HotkeyGesture.TryParse(HotkeyBox.Text, out _) ? HotkeyBox.Text : _work.Hotkey;
        next.Animation = AnimationCheck.IsChecked == true;
        next.HoverExpand = HoverCheck.IsChecked == true;
        next.HoverDelayMs = (int)HoverDelaySlider.Value;
        next.HistoryEnabled = HistoryCheck.IsChecked == true;
        next.ShowRecent = ShowRecentCheck.IsChecked == true;
        next.ShowFrequentOnHome = ShowFrequentCheck.IsChecked == true;
        next.SearchStartMenuApps = SearchAppsCheck.IsChecked == true;
        next.BrowseFolders = BrowseFoldersCheck.IsChecked == true;
        next.SwitchToRunning = SwitchRunningCheck.IsChecked == true;
        StoreDiscColorText();
        next.DiscColor = _discDark;
        next.DiscColorLight = _discLight;
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: ColorTheme colorTheme }) next.Theme = colorTheme;
        next.DiscOpacity = (int)DiscOpacitySlider.Value;
        next.MenuScale = (int)MenuScaleSlider.Value;
        if (SoundThemeBox.SelectedItem is ComboBoxItem { Tag: SoundTheme soundTheme })
        {
            next.Sounds = true;
            next.SoundTheme = soundTheme;
        }
        else next.Sounds = false; // 「なし」でも、前に選んでいた種類は残す
        next.SoundVolume = (int)SoundVolumeSlider.Value;
        next.CheckForUpdates = UpdateCheck.IsChecked == true;
        if (LanguageBox.SelectedItem is ComboBoxItem { Tag: string languageCode }) next.Language = languageCode;
        next.SoundOnOpen = SoundOnOpenCheck.IsChecked == true;
        next.SoundOnRotate = SoundOnRotateCheck.IsChecked == true;
        next.SoundOnLaunch = SoundOnLaunchCheck.IsChecked == true;
        next.StarEffect = StarCheck.IsChecked == true;
        next.ShowListPanel = ListPanelCheck.IsChecked == true;
        next.ShowKeyHints = KeyHintsCheck.IsChecked == true;
        if (LaunchEffectBox.SelectedItem is ComboBoxItem { Tag: LaunchEffect launchEffect }) next.LaunchEffect = launchEffect;
        next.Categories = categories.OrderBy(c => c.Slot).Select(c => new Category
        {
            Id = c.Id, Name = c.Name, Glyph = c.Glyph, Slot = c.Slot, Color = c.Color,
        }).ToList();
        next.Items = next.Items.Where(i => ids.Contains(i.CategoryId)).ToList();
        ItemTree.Normalize(next); // 並び順の整理と、参照先が無くなったリンクの削除
        return next;
    }

    // =====================================================================
    // 設定の移行（F15）
    // =====================================================================

    /// <summary>画面に表示中の内容（未保存の変更を含む）をファイルに書き出す。</summary>
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = L.T("設定のエクスポート"),
            Filter = L.T("Desk-Orbis の設定 (*.json)|*.json"),
            FileName = L.F("Desk-Orbis-設定-{0:yyyyMMdd}.json", DateTime.Now),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var settings = BuildSettings();
            SettingsStore.Export(settings, dlg.FileName);
            int groups = settings.Items.Count(i => i.Type == ItemType.Group);
            int links = settings.Items.Count(i => i.Type == ItemType.Link);
            int items = settings.Items.Count - groups - links;
            var note = _dirty ? L.T("\n（未保存の変更も含めて書き出しました）") : "";
            MessageBox.Show(this,
                L.F("設定を書き出しました。\nカテゴリ {0}・項目 {1}・グループ {2}・リンク {3}\n\n{4}{5}", settings.Categories.Count, items, groups, links, dlg.FileName, note),
                L.T("設定のエクスポート"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.F("書き出せませんでした: {0}", ex.Message), L.T("設定のエクスポート"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>ファイルから設定を読み込み、今の設定と置き換える。</summary>
    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("設定のインポート"),
            Filter = L.T("Desk-Orbis の設定 (*.json;*.bak)|*.json;*.bak|すべてのファイル|*.*"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true) return;
        ImportFrom(dlg.FileName, L.T("設定のインポート"));
    }

    /// <summary>毎日の自動バックアップ（直近14日分）やインポート前の控えから、設定を戻す。</summary>
    private void RestoreBackup_Click(object sender, RoutedEventArgs e)
    {
        var backups = SettingsStore.ListBackups();
        if (backups.Count == 0)
        {
            MessageBox.Show(this, L.T("戻せるバックアップはまだありません。\n（設定は毎日1回、自動でバックアップされます）"),
                L.T("バックアップから戻す"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var entries = backups.Select(b => new PickEntry($"{b.At:yyyy/MM/dd HH:mm}", b.Label, b.Path)).ToList();
        var pick = new PickDialog(L.T("バックアップから戻す"), L.T("戻すバックアップを選んでください（新しい順）。"), entries) { Owner = this };
        if (pick.ShowDialog() != true || pick.SelectedTag is not string path) return;
        ImportFrom(path, L.T("バックアップから戻す"));
    }

    /// <summary>ファイルから設定を読み込み、確認してから今の設定と置き換える（インポート・バックアップから戻す）。</summary>
    private void ImportFrom(string path, string title)
    {
        var imported = SettingsStore.Import(path, out var error);
        if (imported == null)
        {
            MessageBox.Show(this, error ?? L.T("読み込めませんでした。"), title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int groups = imported.Items.Count(i => i.Type == ItemType.Group);
        int links = imported.Items.Count(i => i.Type == ItemType.Link);
        int items = imported.Items.Count - groups - links;
        var confirm = L.F("次の内容で、今の設定を置き換えます。\n\n") +
                      L.F("カテゴリ {0}・項目 {1}・グループ {2}・リンク {3}\n", imported.Categories.Count, items, groups, links) +
                      L.F("ホットキー {0}\n\n", imported.Hotkey) +
                      L.T("置き換える前の設定は自動でバックアップします。") +
                      (_dirty ? L.T("\nこの画面の未保存の変更は破棄されます。") : "") +
                      L.T("\n\nよろしいですか？");
        if (MessageBox.Show(this, confirm, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;

        var (ok, message) = _import(imported);
        if (!ok)
        {
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int missing = CountMissingTargets(imported);
        if (missing > 0)
            message += L.F("\n\n対象のファイルやフォルダが見つからない項目が {0} 件あります。", missing) +
                       L.T("\n別の PC の設定の場合は、パスが違う可能性があります。項目タブで確認してください。");
        MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

        // 読み込んだ内容で設定画面を開き直す
        _closingConfirmed = true;
        Close();
        _reopen();
    }

    /// <summary>この PC で対象が見つからない項目の数（URL とネットワーク上のパスは数えない）。</summary>
    private static int CountMissingTargets(AppSettings s)
    {
        int missing = 0;
        foreach (var item in s.Items.Where(ItemTree.IsLaunchable))
        {
            if (item.Type == ItemType.Url || IconProvider.IsNetworkPath(item.Target ?? "")) continue;
            var target = Environment.ExpandEnvironmentVariables(item.Target ?? "");
            if (item.Type is ItemType.Text or ItemType.Command) continue; // 定型文・コマンドはファイルではない
            bool exists = item.Type switch
            {
                ItemType.Folder => Directory.Exists(target),
                ItemType.App => IconProvider.ResolvePath(target) != null || !Path.IsPathRooted(target),
                _ => File.Exists(target),
            };
            if (!exists) missing++;
        }
        return missing;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>開発の応援の案内（この画面の上に出す）。</summary>
    private void Support_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ShowSupport(this);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_dirty && !_closingConfirmed)
        {
            var answer = MessageBox.Show(this, L.T("変更を保存せずに閉じますか？"), L.T("Desk-Orbis 設定"),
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
