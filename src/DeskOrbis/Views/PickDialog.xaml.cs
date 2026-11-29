using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>一覧の1行。Text が主、SubText が補足（場所など）、Tag が選択結果。</summary>
public sealed record PickEntry(string Text, string SubText, object Tag);

/// <summary>
/// 一覧から1つ選ぶ汎用ダイアログ（リンクする項目や、リンクを置く場所の選択に使う）。
/// 上の欄に入力すると絞り込める（大文字小文字・かなの種類・全角半角を区別しない）。
/// </summary>
public partial class PickDialog : Window
{
    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
    private const CompareOptions Options =
        CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    private readonly IReadOnlyList<PickEntry> _entries;

    public object? SelectedTag { get; private set; }

    public PickDialog(string title, string prompt, IReadOnlyList<PickEntry> entries)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        Title = title;
        PromptText.Text = prompt;
        _entries = entries;
        Refresh();
        Loaded += (_, _) => FilterBox.Focus();
    }

    private void Refresh()
    {
        var q = FilterBox.Text.Trim();
        EntryList.Items.Clear();
        foreach (var e in _entries)
        {
            if (q.Length > 0 &&
                Compare.IndexOf(e.Text, q, Options) < 0 &&
                Compare.IndexOf(e.SubText, q, Options) < 0) continue;

            EntryList.Items.Add(new ListBoxItem
            {
                Tag = e.Tag,
                Content = new StackPanel
                {
                    Margin = new Thickness(2, 2, 2, 2),
                    Children =
                    {
                        new TextBlock { Text = e.Text },
                        new TextBlock { Text = e.SubText, FontSize = 11, Opacity = 0.65, Visibility = e.SubText.Length > 0 ? Visibility.Visible : Visibility.Collapsed },
                    },
                },
            });
        }
        if (EntryList.Items.Count > 0) EntryList.SelectedIndex = 0;
        OkButton.IsEnabled = EntryList.SelectedItem != null;
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsInitialized) Refresh();
    }

    /// <summary>絞り込み欄から ↑↓ で一覧を選べるように。</summary>
    private void FilterBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int n = EntryList.Items.Count;
        if (n == 0) return;
        if (e.Key == Key.Down) EntryList.SelectedIndex = System.Math.Min(n - 1, EntryList.SelectedIndex + 1);
        else if (e.Key == Key.Up) EntryList.SelectedIndex = System.Math.Max(0, EntryList.SelectedIndex - 1);
        else return;
        EntryList.ScrollIntoView(EntryList.SelectedItem);
        e.Handled = true;
    }

    private void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        OkButton.IsEnabled = EntryList.SelectedItem != null;

    private void EntryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryList.SelectedItem != null) Ok_Click(sender, e);
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (EntryList.SelectedItem is not ListBoxItem item) return;
        SelectedTag = item.Tag;
        DialogResult = true;
    }
}
