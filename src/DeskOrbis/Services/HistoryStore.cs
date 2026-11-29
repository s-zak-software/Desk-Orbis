using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DeskOrbis.Services;

/// <param name="Count">起動した回数（よく使う項目の判断に使う。以前の履歴では 0 = 1回とみなす）。</param>
public sealed record HistoryEntry(string ItemId, DateTime LaunchedAt, int Count = 0);

/// <summary>
/// 起動履歴（F11）。%AppData%\Desk-Orbis\history.json に保存する。
/// 起動のたびに書き込むため、settings.json（とそのバックアップ）とは分けている。
/// 履歴は失っても困らない情報なので、読み書きの失敗は無視して動作を続ける。
/// </summary>
public sealed class HistoryStore
{
    public const int MaxEntries = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _path = Path.Combine(SettingsStore.DataDirectory, "history.json");
    private List<HistoryEntry> _entries;

    public HistoryStore()
    {
        _entries = Load();
    }

    /// <summary>新しい順。</summary>
    public IReadOnlyList<HistoryEntry> Entries => _entries;

    /// <summary>起動した項目を先頭に記録する（同じ項目は1件にまとめる）。</summary>
    public void Record(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return;
        var previous = _entries.FirstOrDefault(e => e.ItemId == itemId);
        int count = previous == null ? 1 : Math.Max(1, previous.Count) + 1;
        _entries.RemoveAll(e => e.ItemId == itemId);
        _entries.Insert(0, new HistoryEntry(itemId, DateTime.Now, count));
        if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        Save();
    }

    public void Clear()
    {
        _entries.Clear();
        Save();
    }

    private List<HistoryEntry> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<HistoryEntry>();
            var list = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_path), JsonOptions);
            return list?
                .Where(e => e != null && !string.IsNullOrEmpty(e.ItemId))
                .OrderByDescending(e => e.LaunchedAt)
                .Take(MaxEntries)
                .ToList() ?? new List<HistoryEntry>();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new List<HistoryEntry>(); // 壊れていたら空から始める
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 保存できなくても起動自体には影響しない
        }
    }
}
