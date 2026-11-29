using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

/// <summary>
/// フォルダの中身をリングに並べるための一覧（フォルダの項目にマウスを乗せたとき）。
/// 中身は登録項目ではない一時的な項目（Id が "fs:" で始まる）として扱い、設定には保存しない。
/// 数千ファイルのフォルダでも重くならないよう、更新日時の新しい順に上限件数まで。
/// </summary>
public static class FolderBrowser
{
    /// <summary>フォルダの中のファイル・フォルダの Id（"fs:" + フルパス）。まとまりの Id としても使う。</summary>
    public const string IdPrefix = "fs:";

    /// <summary>上限を超えた分をまとめた「ほか N 件…」の Id（クリックでエクスプローラーを開く）。</summary>
    public const string MorePrefix = "fsmore:";

    /// <summary>リングに並べる上限（更新日時の新しい順）。</summary>
    public const int MaxEntries = 100;

    /// <summary>読み込みを待つ上限（ネットワーク上のフォルダなどで止まらないように）。</summary>
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromMilliseconds(1500);

    /// <summary>同じフォルダを続けて開いたときに読み直さないための控え（短時間だけ）。</summary>
    private static readonly TimeSpan CacheAge = TimeSpan.FromSeconds(15);
    private static readonly ConcurrentDictionary<string, (DateTime At, List<LaunchItem> Items)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>フォルダの中身から作った一時的な項目か（登録項目ではない。編集・ドラッグはできない）。</summary>
    public static bool IsVirtual(LaunchItem item) =>
        item.Id.StartsWith(IdPrefix, StringComparison.Ordinal) || item.Id.StartsWith(MorePrefix, StringComparison.Ordinal);

    public static bool IsMore(LaunchItem item) => item.Id.StartsWith(MorePrefix, StringComparison.Ordinal);

    /// <summary>フォルダのまとまりの Id。</summary>
    public static string ContainerId(string folderTarget) => IdPrefix + Environment.ExpandEnvironmentVariables(folderTarget.Trim());

    public static bool IsFolderContainer(string? containerId) =>
        containerId != null && containerId.StartsWith(IdPrefix, StringComparison.Ordinal);

    /// <summary>メニューを開き直したときなどに控えを捨てる（フォルダの変更に追従する）。</summary>
    public static void ClearCache() => Cache.Clear();

    /// <summary>フォルダの中身（新しい順、上限まで）。読めなければ空の一覧と理由。</summary>
    public static (List<LaunchItem> Items, string? Error) List(string folderPath, string categoryId)
    {
        if (Cache.TryGetValue(folderPath, out var cached) && DateTime.UtcNow - cached.At < CacheAge)
            return (Retag(cached.Items, categoryId), null);

        var task = Task.Run(() => Enumerate(folderPath));
        if (!task.Wait(LoadTimeout))
            return (new List<LaunchItem>(), L.T("フォルダの読み込みに時間がかかっています（ネットワーク上のフォルダなど）。クリックするとエクスプローラーで開けます。"));
        var (items, error) = task.Result;
        if (error == null) Cache[folderPath] = (DateTime.UtcNow, items);
        return (Retag(items, categoryId), error);
    }

    private static List<LaunchItem> Retag(List<LaunchItem> items, string categoryId)
    {
        foreach (var i in items) i.CategoryId = categoryId;
        return items;
    }

    private static (List<LaunchItem> Items, string? Error) Enumerate(string folderPath)
    {
        try
        {
            var dir = new DirectoryInfo(folderPath);
            if (!dir.Exists) return (new List<LaunchItem>(), L.F("フォルダが見つかりません: {0}", folderPath));

            var entries = dir.EnumerateFileSystemInfos()
                .Where(e => (e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .ToList();
            var items = entries
                .OrderByDescending(e => e.LastWriteTime)
                .Take(MaxEntries)
                .Select((e, i) => e is DirectoryInfo
                    ? new LaunchItem { Id = IdPrefix + e.FullName, Name = e.Name, Type = ItemType.Folder, Target = e.FullName, Order = i }
                    : new LaunchItem { Id = IdPrefix + e.FullName, Name = DisplayName(e.Name), Type = ItemType.File, Target = e.FullName, Order = i })
                .ToList();
            if (entries.Count > MaxEntries)
            {
                items.Add(new LaunchItem
                {
                    Id = MorePrefix + folderPath, Name = L.F("ほか {0} 件…", entries.Count - MaxEntries),
                    Type = ItemType.Folder, Target = folderPath, Order = items.Count,
                });
            }
            return (items, null);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return (new List<LaunchItem>(), L.F("フォルダを開けません: {0}", ex.Message));
        }
    }

    /// <summary>ショートカット（.lnk）は拡張子を付けずに表示する（エクスプローラーと同じ）。</summary>
    private static string DisplayName(string fileName) =>
        fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(fileName) : fileName;
}
