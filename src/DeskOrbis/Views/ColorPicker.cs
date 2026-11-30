using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 枠の色を見本から選ぶ部品（項目・グループ・カテゴリの編集画面で使う）。
/// 「なし（既定の色）」と12色の見本、見本に無い色を使っていればその色を並べ、「その他の色...」で Windows の色の選択画面も開ける。
/// 見本はボタンなので、クリック・Enter・Space・読み上げソフト・自動操作で選べる。
/// </summary>
public sealed class ColorPicker : StackPanel
{
    private readonly WrapPanel _palette = new();
    private string? _color;

    /// <summary>ダーク・ライトどちらの配色でも見分けやすい色。名前は表示の言語で引く。</summary>
    private static (string Name, string Hex)[] PaletteColors => new[]
    {
        (L.T("赤"), "#EF5350"), (L.T("オレンジ"), "#FF9800"), (L.T("黄"), "#FDD835"), (L.T("黄緑"), "#9CCC65"),
        (L.T("緑"), "#43A047"), (L.T("青緑"), "#26A69A"), (L.T("水色"), "#29B6F6"), (L.T("青"), "#1E88E5"),
        (L.T("インディゴ"), "#5C6BC0"), (L.T("紫"), "#AB47BC"), (L.T("ピンク"), "#EC407A"), (L.T("灰色"), "#90A4AE"),
    };

    /// <param name="color">今の色（"#RRGGBB"）。null・空は既定の色。</param>
    public ColorPicker(string? color)
    {
        _color = string.IsNullOrWhiteSpace(color) ? null : color.Trim();
        Children.Add(_palette);
        var more = new Button { Content = L.T("その他の色..."), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        more.Click += (_, _) => PickMore();
        Children.Add(more);
        Build();
    }

    /// <summary>選んでいる色（"#RRGGBB"）。null は既定の色。</summary>
    public string? Color => _color;

    private void Build()
    {
        _palette.Children.Clear();
        _palette.Children.Add(Swatch(null, L.T("なし（既定の色）")));
        foreach (var (name, hex) in PaletteColors) _palette.Children.Add(Swatch(hex, $"{name}  {hex}"));
        if (_color != null && !PaletteColors.Any(c => Same(c.Hex, _color)) && TryParse(_color) != null)
            _palette.Children.Add(Swatch(_color, _color));
    }

    private Button Swatch(string? hex, string name)
    {
        bool selected = hex == null ? _color == null : _color != null && Same(hex, _color);
        var circle = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(selected ? 3 : 1),
            BorderBrush = selected ? Palette.Accent : Palette.DialogOutline,
            Background = Brushes.Transparent,
        };
        if (hex != null && TryParse(hex) is { } c)
        {
            // 選んでいる色は、枠との間に少し隙間を空けて見やすくする
            if (selected) circle.Child = new Border { CornerRadius = new CornerRadius(8), Margin = new Thickness(2), Background = new SolidColorBrush(c) };
            else circle.Background = new SolidColorBrush(c);
        }
        else
        {
            // 既定の色: × の入った丸
            circle.Child = new TextBlock
            {
                Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Opacity = 0.6,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
        }
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var button = new Button { Content = circle, Template = template, Margin = new Thickness(0, 0, 6, 4), Cursor = Cursors.Hand, ToolTip = name };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) =>
        {
            // 作り直すとフォーカスが外れるので、同じ位置の見本に戻す
            bool hadFocus = button.IsKeyboardFocused;
            int index = _palette.Children.IndexOf(button);
            _color = hex;
            Build();
            if (hadFocus && index >= 0 && index < _palette.Children.Count) _palette.Children[index].Focus();
        };
        return button;
    }

    /// <summary>見本に無い色を Windows の色の選択画面で選ぶ。</summary>
    private void PickMore()
    {
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true };
        if (_color != null && TryParse(_color) is { } c) dlg.Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        var window = Window.GetWindow(this);
        var owner = window == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (dlg.ShowDialog(new Win32Owner(owner)) != System.Windows.Forms.DialogResult.OK) return;
        _color = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
        Build();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static System.Windows.Media.Color? TryParse(string text)
    {
        try
        {
            return (System.Windows.Media.Color)ColorConverter.ConvertFromString(text.Trim());
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>WinForms の画面の親を、WPF の画面にする。</summary>
    private sealed class Win32Owner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
}
