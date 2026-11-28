using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskOrbis.Models;
using Microsoft.Win32;

namespace DeskOrbis.Views;

/// <summary>登録項目の追加・編集ダイアログ。OK で <see cref="Result"/> に編集結果が入る。</summary>
public partial class ItemEditDialog : Window
{
    private readonly LaunchItem? _existing;

    public LaunchItem Result { get; private set; } = new();

    public ItemEditDialog(LaunchItem? existing, IReadOnlyList<Category> categories, string defaultCategoryId)
    {
        InitializeComponent();
        _existing = existing;
        Title = existing == null ? "項目の追加" : "項目の編集";

        foreach (var type in new[] { ItemType.App, ItemType.File, ItemType.Folder, ItemType.Url })
            TypeBox.Items.Add(new ComboBoxItem { Content = ItemTypeText.Of(type), Tag = type });

        foreach (var cat in categories)
            CategoryBox.Items.Add(new ComboBoxItem { Content = cat.Name, Tag = cat.Id });

        var type0 = existing?.Type ?? ItemType.App;
        TypeBox.SelectedItem = TypeBox.Items.Cast<ComboBoxItem>().First(i => (ItemType)i.Tag == type0);

        var catId = existing?.CategoryId ?? defaultCategoryId;
        CategoryBox.SelectedItem = CategoryBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == catId)
                                   ?? CategoryBox.Items.Cast<ComboBoxItem>().FirstOrDefault();

        NameBox.Text = existing?.Name ?? "";
        TargetBox.Text = existing?.Target ?? "";
        ArgsBox.Text = existing?.Arguments ?? "";
        WorkDirBox.Text = existing?.WorkingDirectory ?? "";
        ColorBox.Text = existing?.Color ?? "";
        EnabledCheck.IsChecked = existing?.Enabled ?? true;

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
        var appVisibility = isApp ? Visibility.Visible : Visibility.Collapsed;
        ArgsLabel.Visibility = ArgsBox.Visibility = appVisibility;
        WorkDirLabel.Visibility = WorkDirBox.Visibility = WorkDirButton.Visibility = appVisibility;
        BrowseButton.Visibility = type == ItemType.Url ? Visibility.Collapsed : Visibility.Visible;
        TargetLabel.Text = type switch
        {
            ItemType.Url => "URL",
            ItemType.Folder => "フォルダ",
            ItemType.File => "ファイル",
            _ => "アプリ",
        };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        string? path = null;
        if (SelectedType == ItemType.Folder)
        {
            var dlg = new OpenFolderDialog { Title = "フォルダを選択" };
            if (dlg.ShowDialog(this) == true) path = dlg.FolderName;
        }
        else
        {
            var dlg = new OpenFileDialog
            {
                Title = SelectedType == ItemType.App ? "アプリを選択" : "ファイルを選択",
                Filter = SelectedType == ItemType.App
                    ? "プログラム・ショートカット|*.exe;*.lnk;*.bat;*.cmd;*.msc;*.appref-ms|すべてのファイル|*.*"
                    : "すべてのファイル|*.*",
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
        var dlg = new OpenFolderDialog { Title = "作業フォルダを選択" };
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
        var target = TargetBox.Text.Trim().Trim('"');

        string? error = null;
        if (target.Length == 0) error = $"{TargetLabel.Text}を入力してください。";
        else if (name.Length == 0) error = "名前を入力してください。";
        else if (CategoryBox.SelectedItem == null) error = "カテゴリを選択してください。";
        else if (type == ItemType.Url &&
                 (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                  (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
            error = "URL は http:// または https:// で始まる形式で入力してください。";
        else if (!TryParseColor(ColorBox.Text, out _))
            error = "色は #RRGGBB の形式で入力してください。";

        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        bool isApp = type == ItemType.App;
        Result = new LaunchItem
        {
            Id = _existing?.Id ?? "",
            CategoryId = (string)((ComboBoxItem)CategoryBox.SelectedItem!).Tag,
            Name = name,
            Type = type,
            Target = target,
            Arguments = isApp && ArgsBox.Text.Trim().Length > 0 ? ArgsBox.Text.Trim() : null,
            WorkingDirectory = isApp && WorkDirBox.Text.Trim().Length > 0 ? WorkDirBox.Text.Trim() : null,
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
