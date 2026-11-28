using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

public readonly record struct LoadResult(AppSettings Settings, string? Warning);

/// <summary>
/// %AppData%\Desk-Orbis\settings.json の読み書き。
/// 書き込みは一時ファイル → 置換（旧ファイルは .bak に退避）。
/// </summary>
public sealed class SettingsStore
{
    public static readonly string DataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Desk-Orbis");

    public string FilePath { get; } = Path.Combine(DataDirectory, "settings.json");
    private string BackupPath => FilePath + ".bak";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>設定画面で編集するための複製（キャンセル時に元へ影響させない）。</summary>
    public static AppSettings Clone(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;

    public LoadResult Load()
    {
        Directory.CreateDirectory(DataDirectory);

        if (!File.Exists(FilePath))
        {
            var created = DefaultSettings.Create();
            Save(created);
            return new LoadResult(created, null);
        }

        if (TryRead(FilePath, out var settings, out var error))
            return new LoadResult(settings!, null);

        // 破損: 退避してバックアップから復元を試みる
        var corrupt = Path.Combine(DataDirectory, $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try { File.Copy(FilePath, corrupt, overwrite: true); } catch { /* 退避失敗は致命的ではない */ }

        if (File.Exists(BackupPath) && TryRead(BackupPath, out var backup, out _))
            return new LoadResult(backup!, $"設定ファイルを読み込めなかったため、バックアップから復元しました。\n({error})");

        return new LoadResult(DefaultSettings.Create(),
            $"設定ファイルを読み込めなかったため、初期設定で起動しました。元のファイルは退避済みです。\n({error})");
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(DataDirectory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));

        if (File.Exists(FilePath))
            File.Replace(temp, FilePath, BackupPath, ignoreMetadataErrors: true);
        else
            File.Move(temp, FilePath);
    }

    private static bool TryRead(string path, out AppSettings? settings, out string? error)
    {
        settings = null;
        error = null;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions);
            if (settings == null)
            {
                error = "内容が空です";
                return false;
            }
            settings.Categories ??= new();
            settings.Items ??= new();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }
}
