using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

/// <summary>
/// 起動中のアプリ（画面に出ているウィンドウ）の一覧。メニューを開くたびに作り直す。
/// 登録したアプリの実行ファイルと、ウィンドウを持つプロセスの実行ファイルが一致すれば「起動中」とみなす。
/// </summary>
public sealed class RunningApps
{
    // 実行ファイルのフルパス（小文字）→ そのアプリのウィンドウ（前面に近い順の先頭）
    private readonly Dictionary<string, IntPtr> _windows = new(StringComparer.OrdinalIgnoreCase);
    // 項目の対象 → 実行ファイル（PATH の検索などを毎回しないように控える）
    private readonly Dictionary<string, string?> _paths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>一覧を空にする（設定でオフにしたとき）。</summary>
    public void Clear()
    {
        _windows.Clear();
        _paths.Clear();
    }

    /// <summary>今のウィンドウの一覧を読み直す（数ミリ秒）。</summary>
    public void Refresh()
    {
        _windows.Clear();
        _paths.Clear();
        var paths = new Dictionary<uint, string?>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsAppWindow(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (!paths.TryGetValue(pid, out var path))
            {
                path = ProcessPath(pid);
                paths[pid] = path;
            }
            // EnumWindows は前面に近い順なので、最初に見つかったウィンドウを使う
            if (path != null && !_windows.ContainsKey(path)) _windows[path] = hwnd;
            return true;
        }, IntPtr.Zero);
    }

    /// <summary>項目が起動中なら、そのウィンドウ。アプリ以外・判断できないものは IntPtr.Zero。</summary>
    public IntPtr WindowOf(LaunchItem item)
    {
        if (item.Type != ItemType.App || _windows.Count == 0) return IntPtr.Zero;
        // 引数付き（開くファイル・フォルダ・プロファイルなどの指定）、管理者として実行、エクスプローラーは、
        // 既にあるウィンドウとは別のものを開くことが多いので、切り替えずに起動する
        if (!string.IsNullOrWhiteSpace(item.Arguments) || item.RunAsAdmin) return IntPtr.Zero;
        if (string.Equals(System.IO.Path.GetFileName(item.Target ?? ""), "explorer.exe", StringComparison.OrdinalIgnoreCase)) return IntPtr.Zero;
        if (!_paths.TryGetValue(item.Target ?? "", out var path))
        {
            path = ExecutablePath(item.Target ?? "");
            _paths[item.Target ?? ""] = path;
        }
        return path != null && _windows.TryGetValue(path, out var hwnd) && IsWindow(hwnd) ? hwnd : IntPtr.Zero;
    }

    public bool IsRunning(LaunchItem item) => WindowOf(item) != IntPtr.Zero;

    /// <summary>そのウィンドウへ切り替える（最小化していれば元に戻す）。</summary>
    public static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        return SetForegroundWindow(hwnd);
    }

    /// <summary>
    /// 項目の対象から実行ファイルのフルパスを求める。"notepad.exe" のような指定は PATH から、
    /// スタートメニューのデスクトップアプリ（shell:AppsFolder\{既知フォルダの GUID}\…\app.exe）は実際の場所に直す。
    /// ストアアプリ（AppUserModelID）は判断できないので null。
    /// </summary>
    private static string? ExecutablePath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var t = target.Trim();
        // ネットワーク上のアプリは、サーバーに届かないとファイルの確認だけで長く止まるため、起動中の判定をしない
        if (IconProvider.IsNetworkPath(t)) return null;
        if (t.StartsWith(CatalogApp.TargetPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var rest = t[CatalogApp.TargetPrefix.Length..];
            if (rest.StartsWith('{'))
            {
                int end = rest.IndexOf('}');
                if (end > 0 && Guid.TryParse(rest[..(end + 1)], out var folderId) && KnownFolder(folderId) is { } folder)
                    rest = Path.Combine(folder, rest[(end + 1)..].TrimStart('\\'));
                else return null;
            }
            return Path.IsPathRooted(rest) && rest.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(rest) ? rest : null;
        }
        var path = IconProvider.ResolvePath(t);
        return path != null && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    /// <summary>既知のフォルダ（ダウンロードなど）の実際の場所。取れなければ null。</summary>
    internal static string? KnownFolder(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>タスクバーに出るような普通のアプリのウィンドウか。</summary>
    internal static bool IsAppWindow(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return false;
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((ex & WS_EX_TOOLWINDOW) != 0) return false;
        if (GetWindowTextLength(hwnd) == 0) return false;
        // 隠れている（別の仮想デスクトップ・中断中のストアアプリなど）ものは除く
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        return true;
    }

    internal static string? ProcessPath(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    // ---- Win32 ----
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    private const uint GW_OWNER = 4;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_RESTORE = 9;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
}
