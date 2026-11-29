using System;
using System.Windows;
using DeskOrbis.Localization;

namespace DeskOrbis.Views;

/// <summary>
/// 初回の案内（「Desk-Orbis へようこそ」）。初めて起動したときに1回だけ表示し、通知領域の「使い方...」からいつでも開ける。
/// </summary>
public partial class GuideWindow : Window
{
    private readonly Action _openMenu;
    private readonly Action _openSettings;
    private readonly Action _openSupport;

    /// <param name="hotkeyText">今のホットキー（例: Alt+Space）。</param>
    public GuideWindow(string hotkeyText, Action openMenu, Action openSettings, Action openSupport)
    {
        InitializeComponent();
        Palette.ApplyTo(this);
        L.Apply(this);
        // 画面の作業領域より高くならないように（超えた分は本文をスクロール）
        MaxHeight = SystemParameters.WorkArea.Height;
        _openMenu = openMenu;
        _openSettings = openSettings;
        _openSupport = openSupport;
        OpenText.Text = L.F("{0} を押すと、マウスポインターのある画面の中央に開きます（ホットキーは設定で変えられます）。", hotkeyText) + (L.IsJapanese ? "" : " ") +
                        L.T("スタートメニューやタスクバーにピン留めした Desk-Orbis のアイコン、通知領域のアイコンのクリックでも開けます。");
    }

    private void OpenMenu_Click(object sender, RoutedEventArgs e)
    {
        Close();
        // 案内を閉じてからメニューを開く（案内が前面に残らないように）
        Dispatcher.BeginInvoke(_openMenu);
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        Close();
        Dispatcher.BeginInvoke(_openSettings);
    }

    // 案内は閉じずに、応援の画面を前に出す（読み終えてから閉じられるように）
    private void Support_Click(object sender, RoutedEventArgs e) => _openSupport();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
