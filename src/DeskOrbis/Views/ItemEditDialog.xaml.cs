using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskOrbis.Models;
using Microsoft.Win32;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>登録項目の追加・編集ダイアログ。OK で <see cref="Result"/> に編集結果が入る。</summary>
public partial class ItemEditDialog : Window
{
    private readonly LaunchItem? _existing;

    public LaunchItem Result { get; private set; } = new();

    /// <param name="containers">置ける場所（カテゴリ直下とグループ）。</param>
    /// <param name="defaultCategoryId">初期の場所（カテゴリ）。</param>
    /// <param name="defaultGroupId">初期の場所（グループ。null ならカテゴリ直下）。</param>
    public ItemEditDialog(LaunchItem? existing, IReadOnlyList<Container> containers, string defaultCategoryId, string? defaultGroupId)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        _existing = existing;
        // Id が空の項目を渡したときは、入力済みの状態からの「追加」（スタートメニューのアプリの登録など）
        Title = existing == null || existing.Id.Length == 0 ? L.T("項目の追加") : L.T("項目の編集");

        foreach (var type in new[] { ItemType.App, ItemType.File, ItemType.Folder, ItemType.Url, ItemType.Command, ItemType.Text })
            TypeBox.Items.Add(new ComboBoxItem { Content = ItemTypeText.Of(type), Tag = type });

        foreach (var c in containers)
            CategoryBox.Items.Add(new ComboBoxItem { Content = c.Label, Tag = c });

        var type0 = existing?.Type ?? ItemType.App;
        TypeBox.SelectedItem = TypeBox.Items.Cast<ComboBoxItem>().First(i => (ItemType)i.Tag == type0);

        CategoryBox.SelectedItem = CategoryBox.Items.Cast<ComboBoxItem>()
                                       .FirstOrDefault(i => i.Tag is Container c && c.CategoryId == defaultCategoryId && c.GroupId == defaultGroupId)
                                   ?? CategoryBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is Container c && c.CategoryId == defaultCategoryId)
                                   ?? CategoryBox.Items.Cast<ComboBoxItem>().FirstOrDefault();

        NameBox.Text = existing?.Name ?? "";
        TargetBox.Text = existing?.Target ?? "";
        ArgsBox.Text = existing?.Arguments ?? "";
        WorkDirBox.Text = existing?.WorkingDirectory ?? "";
        ColorBox.Text = existing?.Color ?? "";
        EnabledCheck.IsChecked = existing?.Enabled ?? true;
        AdminCheck.IsChecked = existing?.RunAsAdmin ?? false;
        KeepOpenCheck.IsChecked = existing?.KeepWindowOpen ?? false;

        UpdateTypeUi();
        Loaded += (_, _) => (existing == null ? TargetBox : NameBox).Focus();
    }

    private ItemType SelectedType => (ItemType)((ComboBoxItem)TypeBox.SelectedItem).Tag;

    private void TypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized) UpdateTypeUi();
    }

    private void UpdateTypeUi()
    {
        if (TypeBox.SelectedItem == null) return;
        var type = SelectedType;
        bool isApp = type == ItemType.App;
        bool isCommand = type == ItemType.Command;
        var appVisibility = isApp ? Visibility.Visible : Visibility.Collapsed;
        ArgsLabel.Visibility = ArgsBox.Visibility = appVisibility;
        WorkDirLabel.Visibility = WorkDirBox.Visibility = WorkDirButton.Visibility = isApp || isCommand ? Visibility.Visible : Visibility.Collapsed;
        AdminCheck.Visibility = isApp || isCommand ? Visibility.Visible : Visibility.Collapsed;
        KeepOpenCheck.Visibility = isCommand ? Visibility.Visible : Visibility.Collapsed;
        BrowseButton.Visibility = type is ItemType.Url or ItemType.Text or ItemType.Command ? Visibility.Collapsed : Visibility.Visible;
        // 定型文は複数行の文章
        bool isText = type == ItemType.Text;
        TargetBox.AcceptsReturn = isText;
        TargetBox.TextWrapping = isText ? TextWrapping.Wrap : TextWrapping.NoWrap;
        TargetBox.Height = isText ? 110 : double.NaN;
        TargetBox.VerticalContentAlignment = isText ? VerticalAlignment.Top : VerticalAlignment.Center;
        TargetBox.VerticalScrollBarVisibility = isText ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
        TargetLabel.Text = type switch
        {
            ItemType.Text => L.T("文章"),
            ItemType.Command => L.T("コマンド"),
            ItemType.Url => "URL",
            ItemType.Folder => L.T("フォルダ"),
            ItemType.File => L.T("ファイル"),
            _ => L.T("アプリ"),
        };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        string? path = null;
        if (SelectedType == ItemType.Folder)
        {
            var dlg = new OpenFolderDialog { Title = L.T("フォルダを選択") };
            if (dlg.ShowDialog(this) == true) path = dlg.FolderName;
        }
        else
        {
            var dlg = new OpenFileDialog
            {
                Title = SelectedType == ItemType.App ? L.T("アプリを選択") : L.T("ファイルを選択"),
                Filter = SelectedType == ItemType.App
                    ? L.T("プログラム・ショートカット|*.exe;*.lnk;*.bat;*.cmd;*.msc;*.appref-ms|すべてのファイル|*.*")
                    : L.T("すべてのファイル|*.*"),
                DereferenceLinks = false, // .lnk はショートカットのまま登録する
            };
            if (dlg.ShowDialog(this) == true) path = dlg.FileName;
        }

        if (path == null) return;
        TargetBox.Text = path;
        if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Text = ItemFactory.GuessName(path);
    }

    private void BrowseWorkDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("作業フォルダを選択") };
        if (dlg.ShowDialog(this) == true) WorkDirBox.Text = dlg.FolderName;
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ColorSwatch.Background = TryParseColor(ColorBox.Text, out var c) && c.HasValue
            ? new SolidColorBrush(c.Value)
            : Brushes.Transparent;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var type = SelectedType;
        var name = NameBox.Text.Trim();
        // 定型文は書いたとおりに（前後の空白・引用符も文章の一部）。それ以外はパスなので前後の空白と引用符を除く
        var target = type == ItemType.Text ? TargetBox.Text : TargetBox.Text.Trim().Trim('"');

        string? error = null;
        if (target.Trim().Length == 0) error = L.F("{0}を入力してください。", TargetLabel.Text);
        else if (name.Length == 0) error = L.T("名前を入力してください。");
        else if (CategoryBox.SelectedItem == null) error = L.T("場所を選択してください。");
        else if (type == ItemType.Url &&
                 (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                  (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
            error = L.T("URL は http:// または https:// で始まる形式で入力してください。");
        else if (!TryParseColor(ColorBox.Text, out _))
            error = L.T("色は #RRGGBB の形式で入力してください。");

        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        bool isApp = type == ItemType.App;
        var container = (Container)((ComboBoxItem)CategoryBox.SelectedItem!).Tag;
        Result = new LaunchItem
        {
            Id = _existing?.Id ?? "",
            CategoryId = container.CategoryId,
            ParentId = container.GroupId,
            Name = name,
            Type = type,
            Target = target,
            Arguments = isApp && ArgsBox.Text.Trim().Length > 0 ? ArgsBox.Text.Trim() : null,
            WorkingDirectory = (isApp || type == ItemType.Command) && WorkDirBox.Text.Trim().Length > 0 ? WorkDirBox.Text.Trim() : null,
            RunAsAdmin = (isApp || type == ItemType.Command) && AdminCheck.IsChecked == true,
            KeepWindowOpen = type == ItemType.Command && KeepOpenCheck.IsChecked == true,
            Icon = _existing?.Icon,
            Color = ColorBox.Text.Trim().Length > 0 ? ColorBox.Text.Trim() : null,
            Order = _existing?.Order ?? 0,
            Enabled = EnabledCheck.IsChecked == true,
        };
        DialogResult = true;
    }

    /// <summary>空欄は「指定なし」として成功扱い（color = null）。</summary>
    private static bool TryParseColor(string text, out Color? color)
    {
        color = null;
        var t = text.Trim();
        if (t.Length == 0) return true;
        try
        {
            color = (Color)ColorConverter.ConvertFromString(t);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return false;
        }
    }
}
