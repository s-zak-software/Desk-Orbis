using System.Windows;
using System.Windows.Controls;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>カテゴリの追加・編集ダイアログ（名前とアイコン）。</summary>
public partial class CategoryEditDialog : Window
{
    public static readonly string[] DirectionNames = { L.T("上"), L.T("右上"), L.T("右"), L.T("右下"), L.T("下"), L.T("左下"), L.T("左"), L.T("左上") };

    private readonly ComboBox _glyphBox;

    public string CategoryName { get; private set; } = "";
    public string Glyph { get; private set; } = GlyphPresets.Default;

    public CategoryEditDialog(Category? existing, int slot)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        Title = existing == null ? L.T("カテゴリの追加") : L.T("カテゴリの編集");
        DirectionText.Text = DirectionNames[slot];
        NameBox.Text = existing?.Name ?? "";
        _glyphBox = GlyphPicker.Create(existing?.Glyph ?? GlyphPresets.Default);
        _glyphBox.MinWidth = 200;
        GlyphHost.Content = _glyphBox;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    /// <summary>グループの追加・編集に使う（方向の代わりに置く場所を表示）。</summary>
    public CategoryEditDialog(string title, string location, string? name, string? glyph)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        Title = title;
        DirectionLabel.Text = L.T("場所");
        DirectionText.Text = location;
        NameBox.Text = name ?? "";
        _glyphBox = GlyphPicker.Create(string.IsNullOrEmpty(glyph) ? ItemTree.GroupGlyph : glyph);
        _glyphBox.MinWidth = 200;
        GlyphHost.Content = _glyphBox;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ErrorText.Text = L.T("名前を入力してください。");
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        CategoryName = name;
        Glyph = GlyphPicker.Selected(_glyphBox) ?? GlyphPresets.Default;
        DialogResult = true;
    }
}
