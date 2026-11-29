using System;
using System.Collections.Generic;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

/// <summary>通知領域の「項目セット」から呼ぶ操作。</summary>
public sealed record ItemSetActions(
    Func<(List<string> Names, int Active)> List,
    Action<int> SwitchTo,
    Action Create,
    Action Rename,
    Action Delete);

/// <summary>通知領域アイコン。左クリックでメニュー表示、右クリックでコンテキストメニュー。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _updateItem;
    private readonly Forms.ToolStripSeparator _updateSeparator;
    private Action? _openUpdate;
    /// <summary>今出している通知をクリックしたときの動作（新しいバージョンの通知など）。</summary>
    private Action? _balloonClick;

    public TrayIcon(Action show, Action openSettings, Action openSettingsFile, Action reload, Action exit, Action showGuide,
        Action showSupport, ItemSetActions itemSets)
    {
        var menu = new Forms.ContextMenuStrip();
        // 新しいバージョンがあるときだけ、いちばん上に出す
        _updateItem = new Forms.ToolStripMenuItem(L.T("新しいバージョン")) { Visible = false };
        _updateItem.Font = new Drawing.Font(_updateItem.Font, Drawing.FontStyle.Bold);
        _updateItem.Click += (_, _) => _openUpdate?.Invoke();
        _updateSeparator = new Forms.ToolStripSeparator { Visible = false };
        menu.Items.Add(_updateItem);
        menu.Items.Add(_updateSeparator);
        menu.Items.Add(L.T("メニューを表示"), null, (_, _) => show());
        menu.Items.Add(L.T("設定..."), null, (_, _) => openSettings());
        menu.Items.Add(L.T("使い方..."), null, (_, _) => showGuide());
        menu.Items.Add(L.T("開発を応援する..."), null, (_, _) => showSupport());
        menu.Items.Add(new Forms.ToolStripSeparator());

        // 項目セット（開くたびに一覧を作り直す）
        var sets = new Forms.ToolStripMenuItem(L.T("項目セット"));
        sets.DropDownItems.Add(L.T("（読み込み中）")); // 中身が無いと ▶ が出ないため
        menu.Items.Add(sets);
        menu.Items.Add(new Forms.ToolStripSeparator());

        // 状態はタスクマネージャーからも変わるため、開くたびにレジストリから読み直す
        var autoStart = new Forms.ToolStripMenuItem(L.T("Windows 起動時に自動起動"));
        autoStart.Click += (_, _) =>
        {
            var error = AutoStart.SetEnabled(AutoStart.GetState() != AutoStartState.Enabled);
            if (error != null) ShowBalloon(error, warning: true);
        };
        menu.Items.Add(autoStart);
        menu.Opening += (_, _) =>
        {
            BuildItemSetMenu(sets, itemSets);
            var state = AutoStart.GetState();
            autoStart.Checked = state == AutoStartState.Enabled;
            autoStart.ToolTipText = state == AutoStartState.DisabledByUser
                ? L.T("タスクマネージャーで無効にされています。クリックで有効に戻します。")
                : null;
        };
        menu.Items.Add(new Forms.ToolStripSeparator());

        var advanced = new Forms.ToolStripMenuItem(L.T("詳細"));
        advanced.DropDownItems.Add(L.T("設定ファイルを開く"), null, (_, _) => openSettingsFile());
        advanced.DropDownItems.Add(L.T("設定ファイルを再読み込み"), null, (_, _) => reload());
        menu.Items.Add(advanced);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("終了"), null, (_, _) => exit());

        _icon = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "Desk-Orbis",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) show();
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            var action = _balloonClick;
            _balloonClick = null;
            action?.Invoke();
        };
    }

    /// <summary>項目セットのサブメニュー: セットの一覧（使っているものに印）と、作成・名前の変更・削除。</summary>
    private static void BuildItemSetMenu(Forms.ToolStripMenuItem parent, ItemSetActions actions)
    {
        parent.DropDownItems.Clear();
        var (names, active) = actions.List();
        parent.Text = names.Count > 1 ? L.F("項目セット（{0}）", names[active]) : L.T("項目セット");
        for (int i = 0; i < names.Count; i++)
        {
            int index = i;
            var item = new Forms.ToolStripMenuItem(names[i].Replace("&", "&&")) { Checked = i == active };
            if (i != active) item.Click += (_, _) => actions.SwitchTo(index);
            parent.DropDownItems.Add(item);
        }
        parent.DropDownItems.Add(new Forms.ToolStripSeparator());
        parent.DropDownItems.Add(L.T("新しいセットを作る..."), null, (_, _) => actions.Create());
        parent.DropDownItems.Add(L.F("「{0}」の名前を変更...", names[active]).Replace("&", "&&"), null, (_, _) => actions.Rename());
        var delete = new Forms.ToolStripMenuItem(L.F("「{0}」を削除...", names[active]).Replace("&", "&&")) { Enabled = names.Count > 1 };
        delete.Click += (_, _) => actions.Delete();
        if (names.Count <= 1) delete.ToolTipText = L.T("項目セットが1つだけのときは削除できません。");
        parent.DropDownItems.Add(delete);
    }

    /// <summary>アプリアイコンから、画面の拡大率に合ったサイズを選ぶ（基準 × 拡大率）。</summary>
    private static Drawing.Icon? LoadAppIcon(int basePx)
    {
        try
        {
            using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("DeskOrbis.App.ico");
            if (stream == null) return null;

            float dpi;
            using (var g = Drawing.Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            int px = (int)Math.Round(basePx * dpi / 96f);
            return new Drawing.Icon(stream, px, px);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Drawing.Icon LoadTrayIcon() => LoadAppIcon(16) ?? Drawing.SystemIcons.Application;

    /// <summary>新しいバージョンがあれば、メニューのいちばん上に「ダウンロード」を出す（null で消す）。</summary>
    public void SetUpdate(string? version, Action? open)
    {
        _openUpdate = open;
        bool show = version != null && open != null;
        _updateItem.Text = show ? L.F("新しいバージョン {0} をダウンロード...", version) : L.T("新しいバージョン");
        _updateItem.Visible = show;
        _updateSeparator.Visible = show;
    }

    public void SetToolTip(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    /// <summary>
    /// 通知を表示する。通常はアプリのアイコンを大きく表示し、警告時は Windows の警告アイコンを使う。
    /// WinForms の NotifyIcon はアイコン指定の通知に対応していないため、Shell_NotifyIcon を直接呼ぶ。
    /// 失敗した場合は標準の方法で表示する。
    /// </summary>
    public void ShowBalloon(string text, bool warning = false, Action? onClick = null)
    {
        _balloonClick = onClick;
        if (TryShowNativeBalloon(text, warning)) return;
        _icon.ShowBalloonTip(4000, "Desk-Orbis", text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.None);
    }

    // 通知用の大きいアイコン（表示中はハンドルを保持しておく必要がある）
    private readonly Lazy<Drawing.Icon?> _balloonIcon = new(() => LoadAppIcon(32));

    private bool TryShowNativeBalloon(string text, bool warning)
    {
        try
        {
            // NotifyIcon 内部のウィンドウと ID（.NET 10 の WinForms で確認済みのフィールド名）
            var type = typeof(Forms.NotifyIcon);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            if (type.GetField("_window", flags)?.GetValue(_icon) is not Forms.NativeWindow window ||
                type.GetField("_id", flags)?.GetValue(_icon) is not uint id ||
                window.Handle == IntPtr.Zero)
                return false;

            var icon = warning ? null : _balloonIcon.Value;
            var data = new NOTIFYICONDATAW
            {
                cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = window.Handle,
                uID = id,
                uFlags = NIF_INFO,
                szTip = "",
                szInfo = text.Length > 255 ? text[..255] : text,
                szInfoTitle = "Desk-Orbis",
                dwInfoFlags = warning ? NIIF_WARNING
                    : icon != null ? NIIF_USER | NIIF_LARGE_ICON
                    : NIIF_NONE,
                hBalloonIcon = icon?.Handle ?? IntPtr.Zero,
            };
            return Shell_NotifyIconW(NIM_MODIFY, ref data);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        if (_balloonIcon.IsValueCreated) _balloonIcon.Value?.Dispose();
    }

    // ---- Shell_NotifyIcon ----

    private const uint NIM_MODIFY = 0x1;
    private const uint NIF_INFO = 0x10;
    private const uint NIIF_NONE = 0x0;
    private const uint NIIF_WARNING = 0x2;
    private const uint NIIF_USER = 0x4;
    private const uint NIIF_LARGE_ICON = 0x20;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersionOrTimeout;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);
}
