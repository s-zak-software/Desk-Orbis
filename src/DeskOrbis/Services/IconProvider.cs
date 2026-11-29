using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

/// <summary>
/// アプリ・ファイルの関連付けアイコンを取得してキャッシュする。取れない場合は null（グリフ表示）。
/// ネットワーク上のパスは存在確認で長く待たされることがあるため、<see cref="GetAsync"/> で裏で取得する。
/// </summary>
public sealed class IconProvider
{
    // キーは環境変数を展開した設定上の文字列（キャッシュを引くためにファイルへアクセスしない）
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>同期で取得する。ローカルのパス向け。</summary>
    public ImageSource? Get(LaunchItem item)
    {
        if (item.Type is ItemType.Url or ItemType.Folder or ItemType.Text or ItemType.Command) return null;

        var key = Key(item.Target);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var image = Load(item.Target);
        _cache[key] = image;
        return image;
    }

    /// <summary>キャッシュ済みならその値を返す（ファイルにはアクセスしない）。</summary>
    public bool TryGetCached(LaunchItem item, out ImageSource? icon)
    {
        icon = null;
        if (item.Type is ItemType.Url or ItemType.Folder or ItemType.Text or ItemType.Command) return true;
        return _cache.TryGetValue(Key(item.Target), out icon);
    }

    /// <summary>裏のスレッドで取得する。ネットワーク上のパス向け。</summary>
    public Task<ImageSource?> GetAsync(LaunchItem item) => Task.Run(() => Get(item));

    public void Clear() => _cache.Clear();

    /// <summary>
    /// UNC パス（\\server\share）またはネットワークドライブ上のパスか。
    /// ドライブの種類の判定は通信しないため、UI スレッドで呼んでも止まらない。
    /// </summary>
    public static bool IsNetworkPath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        var p = Environment.ExpandEnvironmentVariables(target.Trim());
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        try
        {
            if (p.Length >= 2 && p[1] == ':')
                return new DriveInfo(p[..1]).DriveType == DriveType.Network;
        }
        catch (ArgumentException)
        {
            // ドライブ名として不正
        }
        return false;
    }

    private static string Key(string target) => Environment.ExpandEnvironmentVariables((target ?? "").Trim());

    private static ImageSource? Load(string target)
    {
        if (target.StartsWith(CatalogApp.TargetPrefix, StringComparison.OrdinalIgnoreCase)) return LoadShellIcon(target);
        var path = ResolvePath(target);
        if (path == null) return null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var bmp = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze(); // 裏のスレッドで作っても UI で使えるように
            return bmp;
        }
        catch
        {
            // アイコンが取れなくても動作には影響しない
            return null;
        }
    }

    // ---- シェルの項目（スタートメニューのアプリ）のアイコン ----
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(IntPtr pidl, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const uint SHGFI_ICON = 0x100, SHGFI_LARGEICON = 0x0, SHGFI_PIDL = 0x8;

    private static ImageSource? LoadShellIcon(string parsingName)
    {
        if (SHParseDisplayName(parsingName, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return null;
        try
        {
            var info = new SHFILEINFO();
            SHGetFileInfo(pidl, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>(), SHGFI_PIDL | SHGFI_ICON | SHGFI_LARGEICON);
            if (info.hIcon == IntPtr.Zero) return null;
            try
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                return bmp;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeCoTaskMem(pidl);
        }
    }

    /// <summary>"notepad.exe" のような指定を System32 / Windows / PATH から探す。</summary>
    public static string? ResolvePath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var expanded = Environment.ExpandEnvironmentVariables(target.Trim());

        try
        {
            if (Path.IsPathRooted(expanded))
                return File.Exists(expanded) ? expanded : null;

            var dirs = new List<string> { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));

            foreach (var dir in dirs)
            {
                var candidate = Path.Combine(dir, expanded);
                if (File.Exists(candidate)) return candidate;
                if (!Path.HasExtension(expanded) && File.Exists(candidate + ".exe")) return candidate + ".exe";
            }
        }
        catch (ArgumentException)
        {
            // 不正なパス文字
        }
        return null;
    }
}
