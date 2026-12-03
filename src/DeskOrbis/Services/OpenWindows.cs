using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskOrbis.Services;

/// <summary>開いているウィンドウ（タスクバーに出るもの）。</summary>
public sealed record OpenWindow(IntPtr Hwnd, string Title, string? ExePath, string AppName);

/// <summary>
/// 開いているウィンドウの一覧（「開いているウィンドウ」のリング用）。並びは最近使った順（Alt+Tab と同じ、前面に近い順）。
/// </summary>
public static class OpenWindows
{
    private const int MaxWindows = 64;

    /// <summary>今のウィンドウの一覧。skipPid のプロセス（Desk-Orbis 自身）のウィンドウは除く。</summary>
    public static List<OpenWindow> List(int skipPid)
    {
        var list = new List<OpenWindow>();
        var paths = new Dictionary<uint, string?>();
        EnumWindows((hwnd, _) =>
        {
            if (list.Count >= MaxWindows) return false;
            if (!RunningApps.IsAppWindow(hwnd) || IsShellWindow(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == (uint)skipPid) return true;
            if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = RunningApps.ProcessPath(pid);
            list.Add(new OpenWindow(hwnd, Title(hwnd), path, AppName(path)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>そのウィンドウがまだあるか。</summary>
    public static bool Exists(IntPtr hwnd) => IsWindow(hwnd);

    private static string Title(IntPtr hwnd)
    {
        int n = GetWindowTextLength(hwnd);
        var sb = new StringBuilder(n + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>デスクトップ（Program Manager）など、切り替えの対象にならないシェルのウィンドウ。</summary>
    private static bool IsShellWindow(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd";
    }

    private static readonly ConcurrentDictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>アプリの名前（実行ファイルの説明。無ければファイル名）。</summary>
    private static string AppName(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        return AppNames.GetOrAdd(path, p =>
        {
            try
            {
                var desc = FileVersionInfo.GetVersionInfo(p).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) return desc.Trim();
            }
            catch (Exception)
            {
                // 読めないときはファイル名
            }
            return Path.GetFileNameWithoutExtension(p);
        });
    }

    /// <summary>ウィンドウ自身のアイコン（文書ごとのアイコンなど）。取れなければ null。</summary>
    public static ImageSource? IconOf(IntPtr hwnd)
    {
        IntPtr h = IntPtr.Zero;
        foreach (var kind in new[] { ICON_BIG, ICON_SMALL2, ICON_SMALL })
        {
            // 応答しないウィンドウで止まらないように、待つのは短く
            if (SendMessageTimeout(hwnd, WM_GETICON, (IntPtr)kind, IntPtr.Zero, SMTO_ABORTIFHUNG, 50, out h) != IntPtr.Zero && h != IntPtr.Zero) break;
            h = IntPtr.Zero;
        }
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICON);
        if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICONSM);
        if (h == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---- Win32 ----
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);

    private const uint WM_GETICON = 0x007F;
    private const int ICON_SMALL = 0, ICON_BIG = 1, ICON_SMALL2 = 2;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const int GCLP_HICON = -14, GCLP_HICONSM = -34;
}
