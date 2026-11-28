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
        bool preserved = false;
        try
        {
            File.Copy(FilePath, corrupt, overwrite: true);
            preserved = true;
        }
        catch
        {
            // 退避失敗は致命的ではない（その場合は壊れたファイルを上書きしない）
        }

        if (File.Exists(BackupPath) && TryRead(BackupPath, out var backup, out _))
        {
            RewriteAfterCorruption(backup!, preserved);
            return new LoadResult(backup!, $"設定ファイルを読み込めなかったため、バックアップから復元しました。\n({error})");
        }

        var defaults = DefaultSettings.Create();
        RewriteAfterCorruption(defaults, preserved);
        return new LoadResult(defaults,
            $"設定ファイルを読み込めなかったため、初期設定で起動しました。元のファイルは退避済みです。\n({error})");
    }

    /// <summary>
    /// 復元した内容で settings.json を書き直す（次回起動時に同じ通知が出続けないように）。
    /// 先に壊れたファイルを消してから保存する。そのまま保存すると .bak が壊れたファイルで上書きされるため。
    /// 壊れたファイルを退避できていない場合は、内容を失わないよう何もしない。
    /// </summary>
    private void RewriteAfterCorruption(AppSettings restored, bool corruptPreserved)
    {
        if (!corruptPreserved) return;
        try
        {
            File.Delete(FilePath);
            Save(restored);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 書き直せなくても起動は続ける（次回また復元される）
        }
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
