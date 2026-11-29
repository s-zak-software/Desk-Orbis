using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

/// <summary>
/// スタートメニューの「すべてのアプリ」にあるアプリ（登録していないもの）。検索で見つけて起動できるようにする。
/// </summary>
/// <param name="ParsingName">アプリの識別名（shell:AppsFolder 内の名前。ストアアプリは AppUserModelID）。</param>
public sealed record CatalogApp(string Name, string ParsingName)
{
    public const string TargetPrefix = @"shell:AppsFolder\";
    public const string IdPrefix = "app:";

    /// <summary>起動するときの対象（ShellExecute で開ける）。</summary>
    public string Target => TargetPrefix + ParsingName;

    /// <summary>起動履歴に記録するときの Id（登録項目の Id とは重ならない）。</summary>
    public string HistoryId => IdPrefix + ParsingName;

    /// <summary>起動・表示に使う一時的な項目（設定には保存しない）。</summary>
    public LaunchItem ToItem() => new() { Id = HistoryId, Name = Name, Type = ItemType.App, Target = Target };

    /// <summary>スタートメニューのアプリから作った一時的な項目か（登録項目ではない）。</summary>
    public static bool IsCatalogItem(LaunchItem item) => item.Id.StartsWith(IdPrefix, StringComparison.Ordinal);
}

/// <summary>
/// スタートメニューの「すべてのアプリ」（shell:AppsFolder）の一覧。読み込みは数百ミリ秒かかることがあるため裏のスレッドで行う。
/// </summary>
public sealed class AppCatalog
{
    private volatile IReadOnlyList<CatalogApp> _apps = Array.Empty<CatalogApp>();
    private DateTime _loadedAt = DateTime.MinValue;
    private int _loading;

    /// <summary>読み込み済みの一覧（名前順）。まだ読み込んでいなければ空。</summary>
    public IReadOnlyList<CatalogApp> Apps => _apps;

    /// <summary>一覧が新しくなった（裏のスレッドから呼ばれる）。</summary>
    public event Action? Updated;

    /// <summary>前回の読み込みから maxAge 以上たっていれば読み直す（アプリのインストール・削除に追従する）。</summary>
    public void RefreshIfStale(TimeSpan maxAge)
    {
        if (DateTime.UtcNow - _loadedAt >= maxAge) Refresh();
    }

    public void Refresh()
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        // シェルの COM オブジェクトは STA のスレッドで使う
        var thread = new Thread(() =>
        {
            try
            {
                _apps = Enumerate();
                _loadedAt = DateTime.UtcNow;
                Updated?.Invoke();
            }
            catch (Exception)
            {
                // 一覧が取れなくても、登録項目の検索には影響しない
                _loadedAt = DateTime.UtcNow;
            }
            finally
            {
                Interlocked.Exchange(ref _loading, 0);
            }
        })
        {
            IsBackground = true,
            Name = "AppCatalog",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static List<CatalogApp> Enumerate()
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application");
        dynamic shell = Activator.CreateInstance(shellType)!;
        var list = new List<CatalogApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name ?? "";
                string path = item.Path ?? "";
                if (name.Length == 0 || path.Length == 0 || IsNoise(name, path) || !seen.Add(path)) continue;
                list.Add(new CatalogApp(name, path));
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
        return list.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static readonly string[] NoiseWords =
    {
        "アンインストール", "uninstall", "Uninstaller", "deinstallieren", "Deinstallation", "désinstaller", "désinstallation",
        "desinstalar", "desinstalación", "desinstalação", "gỡ cài đặt", "卸载", "解除安裝", "解除安装", "제거",
    };
    private static readonly string[] DocumentExtensions = { ".url", ".txt", ".chm", ".pdf", ".htm", ".html", ".rtf", ".ico", ".log", ".ini" };

    /// <summary>アプリではない項目（アンインストール・説明書・Web へのリンクなど）。</summary>
    private static bool IsNoise(string name, string path)
    {
        if (NoiseWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return true;
        if (path.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) return true;
        var ext = Path.GetExtension(path);
        return ext.Length > 0 && DocumentExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }
}
