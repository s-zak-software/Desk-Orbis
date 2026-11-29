using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 開発の応援（寄付）の案内。通知領域の「開発を応援する...」、設定画面、初回の案内から開く。
/// 押すと各サービスのページをブラウザで開く。
/// ・機能の制限やお礼の品は付けない（付けると販売扱いになり、特定商取引法の表示などが必要になるため）
/// ・Ko-fi などを足すときは Links に1行加える（URL が空のものは表示しない）
/// </summary>
public partial class SupportWindow : Window
{
    /// <summary>(ボタンの文言, ページの URL, QR コードの画像（Assets の中。無ければ null）)。文言は表示の言語で引く。</summary>
    private static (string Label, string Url, string? Qr)[] Links => new[]
    {
        (L.T("日本から（OFUSE）"), "https://ofuse.me/c3ac3f49", (string?)"ofuse_qrcode.png"),
        (L.T("海外から（Ko-fi）"), "", null), // アカウントができたら URL を入れる
    };

    public SupportWindow()
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        foreach (var (label, url, qr) in Links)
        {
            if (string.IsNullOrEmpty(url)) continue;
            LinkPanel.Children.Add(LinkColumn(label, url, qr));
        }
    }

    private UIElement LinkColumn(string label, string url, string? qr)
    {
        var column = new StackPanel { Margin = new Thickness(12, 0, 12, 0), MinWidth = 190 };
        var button = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Style = (Style)FindResource("AccentButtonStyle"),
        };
        button.Click += (_, _) => Open(url);
        column.Children.Add(button);
        if (qr != null)
        {
            try
            {
                var image = new BitmapImage(new Uri($"pack://application:,,,/Assets/{qr}"));
                // QR コードは白地で読み取りやすくする（ダークの配色でも）
                column.Children.Add(new Border
                {
                    Background = Brushes.White,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 12, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new Image { Source = image, Width = 150, Height = 150 },
                });
                column.Children.Add(new TextBlock
                {
                    Text = L.T("スマートフォンで読み取れます"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 0),
                    Opacity = 0.65,
                });
            }
            catch (Exception)
            {
                // 画像が読めなくてもボタンは使える
            }
        }
        return column;
    }

    private void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.F("ページを開けませんでした: {0}", ex.Message), "Desk-Orbis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
