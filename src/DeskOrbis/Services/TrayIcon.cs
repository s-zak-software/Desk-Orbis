using System;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DeskOrbis.Services;

/// <summary>通知領域アイコン。左クリックでメニュー表示、右クリックでコンテキストメニュー。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action show, Action openSettings, Action openSettingsFile, Action reload, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("メニューを表示", null, (_, _) => show());
        menu.Items.Add("設定...", null, (_, _) => openSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var advanced = new Forms.ToolStripMenuItem("詳細");
        advanced.DropDownItems.Add("設定ファイルを開く", null, (_, _) => openSettingsFile());
        advanced.DropDownItems.Add("設定ファイルを再読み込み", null, (_, _) => reload());
        menu.Items.Add(advanced);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => exit());

        _icon = new Forms.NotifyIcon
        {
            Icon = Drawing.SystemIcons.Application, // 試作用。専用アイコンは後で作る
            Text = "Desk-Orbis",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) show();
        };
    }

    public void SetToolTip(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    public void ShowBalloon(string text, bool warning = false) =>
        _icon.ShowBalloonTip(4000, "Desk-Orbis", text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
