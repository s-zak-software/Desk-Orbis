using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>カテゴリ用アイコンを選ぶコンボボックス（設定画面とカテゴリ編集ダイアログで共用）。</summary>
public static class GlyphPicker
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static ComboBox Create(string glyph)
    {
        var box = new ComboBox { MaxDropDownHeight = 360 };
        var presets = GlyphPresets.All.ToList();
        if (presets.All(p => p.Glyph != glyph)) presets.Insert(0, new GlyphPreset(glyph, L.T("（現在）")));

        foreach (var p in presets)
        {
            box.Items.Add(new ComboBoxItem
            {
                Tag = p.Glyph,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = p.Glyph, FontFamily = IconFont, FontSize = 16, Width = 26, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            });
        }
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == glyph);
        return box;
    }

    public static string? Selected(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;
}
