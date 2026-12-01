using System;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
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
    /// <summary>
    /// (ボタンの文言, ページの URL, QR コードの画像（Assets の中。無ければ null）, 日本語のサービスか)。文言は表示の言語で引く。
    /// 地域で分けた文言（「日本から」など）にすると、1つしか出ていないときに「海外からは応援できない」と読めるため、サービス名で書く。
    /// </summary>
    private static (string Label, string Url, string? Qr, bool JapaneseSite)[] Links => new[]
    {
        (L.T("OFUSE で応援する"), "https://ofuse.me/c3ac3f49", (string?)"ofuse_qrcode.png", true),
        (L.T("Ko-fi で応援する"), "https://ko-fi.com/szaksoftware", null, false), // 海外から（PayPal で受け取る）
    };

    public SupportWindow()
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        // 日本語では日本のサービス（OFUSE）を先に、ほかの言語では海外から使いやすいもの（Ko-fi）を先に並べる
        foreach (var (label, url, qr, japaneseSite) in Links.OrderBy(l => l.JapaneseSite == L.IsJapanese ? 0 : 1))
        {
            if (string.IsNullOrEmpty(url)) continue;
            LinkPanel.Children.Add(LinkColumn(label, url, qr, japaneseSite && !L.IsJapanese));
        }
    }

    private UIElement LinkColumn(string label, string url, string? qr, bool noteJapaneseSite)
    {
        var column = new StackPanel { Margin = new Thickness(12, 0, 12, 0), MinWidth = 190, MaxWidth = 260 };
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        button.Click += (_, _) => Open(url);
        column.Children.Add(button);
        if (noteJapaneseSite)
            column.Children.Add(new TextBlock
            {
                Text = L.T("（日本のサービスです。ページは日本語で表示されます）"),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
                Opacity = 0.7,
            });
        if (qr != null)
        {
            try
            {
                var image = new BitmapImage(new Uri($"pack://application:,,,/Assets/{qr}"));
                var qrImage = new Image { Source = image, Width = 150, Height = 150 };
                // 読み上げソフト向けの名前
                AutomationProperties.SetName(qrImage, L.T("応援のページの QR コード"));
                // QR コードは白地で読み取りやすくする（ダークの配色でも）
                column.Children.Add(new Border
                {
                    Background = Brushes.White,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 12, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = qrImage,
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
