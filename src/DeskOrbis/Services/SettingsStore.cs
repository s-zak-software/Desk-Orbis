using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskOrbis.Models;
using DeskOrbis.Localization;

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

    /// <summary>
    /// 保存を止めている理由（null なら保存できる）。設定ファイルを一時的に読み取れなかったとき、
    /// または新しいバージョンの設定ファイルのとき。上書きすると最新の内容や新しい項目が失われるため。
    /// 再読み込みで正しく読めたら解除する。
    /// </summary>
    public string? SaveBlockedReason { get; private set; }

    private static string UnreadableBlock =>
        L.T("設定ファイルを読み取れなかったため、設定を守るために保存を止めています。通知領域のアイコンから「設定を再読み込み」を選んでください。");
    private static string NewerBlock =>
        L.T("新しいバージョンの Desk-Orbis で保存された設定ファイルのため、保存を止めています（このバージョンで保存すると、新しい機能の設定が失われます）。アプリを更新してください。");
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

    /// <summary>
    /// 起動の最初に、設定ファイルから言語だけを読む（ほかの画面や文言を作る前に言語を決めるため）。
    /// 読めなければ auto。
    /// </summary>
    public static string PeekLanguage()
    {
        try
        {
            var path = Path.Combine(DataDirectory, "settings.json");
            if (!File.Exists(path)) return "auto";
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("language", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "auto" : "auto";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return "auto";
        }
    }

    /// <summary>設定画面で編集するための複製（キャンセル時に元へ影響させない）。</summary>
    public static AppSettings Clone(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;

    // =====================================================================
    // 設定の移行（F15）
    // =====================================================================

    private const string ExportFormat = "desk-orbis-settings";
    private const int ExportFormatVersion = 1;

    /// <summary>エクスポートファイルの外側。中身の設定に、形式名と書き出した日時・アプリのバージョンを添える。</summary>
    private sealed class ExportFile
    {
        public string Format { get; set; } = ExportFormat;
        public int FormatVersion { get; set; } = ExportFormatVersion;
        public string? AppVersion { get; set; }
        public DateTime ExportedAt { get; set; }
        public AppSettings? Settings { get; set; }
    }

    /// <summary>設定をファイルに書き出す（起動履歴と自動起動は含まない）。</summary>
    public static void Export(AppSettings settings, string path)
    {
        var file = new ExportFile
        {
            AppVersion = typeof(SettingsStore).Assembly.GetName().Version?.ToString(3),
            ExportedAt = DateTime.Now,
            Settings = settings,
        };
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// 設定ファイルを読み込む。エクスポートしたファイルのほか、settings.json そのもの（バックアップ含む）も読める。
    /// 読めなければ null と理由を返す。
    /// </summary>
    public static AppSettings? Import(string path, out string? error)
    {
        error = null;
        try
        {
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = L.T("Desk-Orbis の設定ファイルではありません。");
                return null;
            }

            AppSettings? settings;
            if (root.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String && format.GetString() == ExportFormat)
            {
                var file = JsonSerializer.Deserialize<ExportFile>(text, JsonOptions);
                if (file?.FormatVersion > ExportFormatVersion)
                {
                    error = L.T("新しいバージョンの Desk-Orbis で書き出されたファイルです。アプリを更新してから読み込んでください。");
                    return null;
                }
                settings = file?.Settings;
            }
            else if (root.TryGetProperty("categories", out _))
            {
                settings = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions); // settings.json そのもの
            }
            else
            {
                error = L.T("Desk-Orbis の設定ファイルではありません。");
                return null;
            }

            if (settings == null)
            {
                error = L.T("設定の内容が空です。");
                return null;
            }
            if (settings.SchemaVersion > AppSettings.CurrentSchemaVersion)
            {
                error = L.T("新しいバージョンの Desk-Orbis の設定です。アプリを更新してから読み込んでください。");
                return null;
            }
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
            Sanitize(settings);
            if (settings.Categories.Count > MaxCategories)
            {
                error = L.F("カテゴリが {0} 個あります。Desk-Orbis で使えるカテゴリは {1} 個までです。", settings.Categories.Count, MaxCategories);
                return null;
            }
            var tooMany = settings.OtherItemSets.FirstOrDefault(x => x.Categories.Count > MaxCategories);
            if (tooMany != null)
            {
                error = L.F("項目セット「{0}」のカテゴリが {1} 個あります。Desk-Orbis で使えるカテゴリは {2} 個までです。", tooMany.Name, tooMany.Categories.Count, MaxCategories);
                return null;
            }
            return settings;
        }
        catch (Exception ex)
        {
            error = L.F("ファイルを読み込めませんでした: {0}", ex.Message);
            return null;
        }
    }

    // =====================================================================
    // 毎日の自動バックアップ
    // =====================================================================

    /// <summary>自動バックアップの保存先（%APPDATA%\Desk-Orbis\backups）。</summary>
    public static readonly string BackupDirectory = Path.Combine(DataDirectory, "backups");

    /// <summary>自動バックアップを残す日数。</summary>
    public const int DailyBackupDays = 14;

    /// <summary>
    /// その日の分がまだなければ、今の設定ファイルを backups\settings-yyyyMMdd.json に控える。古いものは DailyBackupDays 日分を残して消す。
    /// 起動時と保存のたびに呼ぶ（1日1回だけ実際に書く）。失敗しても動作には影響しない。
    /// </summary>
    public void DailyBackup()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            Directory.CreateDirectory(BackupDirectory);
            var today = Path.Combine(BackupDirectory, $"settings-{DateTime.Now:yyyyMMdd}.json");
            if (File.Exists(today)) return;
            File.Copy(FilePath, today);
            foreach (var old in Directory.GetFiles(BackupDirectory, "settings-????????.json")
                         .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                         .Skip(DailyBackupDays))
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 控えられなくても動作には影響しない
        }
    }

    /// <summary>戻せるバックアップ（新しい順）: 毎日の自動バックアップと、インポート前の控え。</summary>
    public static List<(DateTime At, string Label, string Path)> ListBackups()
    {
        var list = new List<(DateTime, string, string)>();
        try
        {
            if (Directory.Exists(BackupDirectory))
                foreach (var f in Directory.GetFiles(BackupDirectory, "settings-????????.json"))
                    list.Add((File.GetLastWriteTime(f), L.T("毎日の自動バックアップ"), f));
            if (Directory.Exists(DataDirectory))
                foreach (var f in Directory.GetFiles(DataDirectory, "settings.before-*.json"))
                    list.Add((File.GetLastWriteTime(f), L.T("インポート・復元する前の設定"), f));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return list.OrderByDescending(b => b.Item1).ToList();
    }

    /// <summary>今の設定をデータフォルダに控えておく（インポートで置き換える前など）。保存先を返す。</summary>
    public string? BackupCurrent(string reason)
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var path = Path.Combine(DataDirectory, $"settings.before-{reason}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, path, overwrite: true);
            PruneBeforeCopies();
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>「インポート・復元する前の設定」の控えは、新しいものから20個だけ残す（項目セットの削除などのたびに増え続けないように）。</summary>
    private const int KeepBeforeCopies = 20;

    private void PruneBeforeCopies()
    {
        try
        {
            foreach (var old in Directory.GetFiles(DataDirectory, "settings.before-*.json")
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Skip(KeepBeforeCopies))
                File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 消せなくても控えが残るだけ
        }
    }

    /// <summary>リングに置けるカテゴリの数。</summary>
    public const int MaxCategories = 8;

    /// <summary>
    /// 手で編集したファイルなどの不正な値を補正する。
    /// null の文字列、空や重複した Id（重複は新しい Id を振り直す）、並び順・グループの整合性。
    /// </summary>
    public static void Sanitize(AppSettings s)
    {
        s.Categories ??= new();
        s.Items ??= new();
        s.Categories.RemoveAll(c => c == null);
        s.Items.RemoveAll(i => i == null);
        s.Hotkey ??= "";
        s.DiscColor ??= AppearancePresets.DefaultDiscColor;

        var categoryIds = new HashSet<string>();
        foreach (var c in s.Categories)
        {
            c.Name ??= "";
            c.Glyph ??= "";
            if (string.IsNullOrEmpty(c.Id) || !categoryIds.Add(c.Id))
            {
                c.Id = Guid.NewGuid().ToString("N");
                categoryIds.Add(c.Id);
            }
        }
        var itemIds = new HashSet<string>();
        foreach (var i in s.Items)
        {
            i.Name ??= "";
            i.Target ??= "";
            i.CategoryId ??= "";
            if (string.IsNullOrEmpty(i.Id) || !itemIds.Add(i.Id))
            {
                i.Id = Guid.NewGuid().ToString("N");
                itemIds.Add(i.Id);
            }
        }
        ItemTree.Normalize(s);
        ItemSets.Sanitize(s, Sanitize);
    }

    /// <summary>
    /// 再読み込み用: 今の settings.json を読む。読めなければ false（今の設定のまま動かすため、ファイルには触れない）。
    /// </summary>
    public bool TryReadCurrent(out AppSettings? settings, out string? error)
    {
        settings = null;
        if (!File.Exists(FilePath))
        {
            error = L.T("設定ファイルが見つかりません");
            return false;
        }
        if (!TryRead(FilePath, out settings, out error, out _)) return false;
        SaveBlockedReason = settings!.SchemaVersion > AppSettings.CurrentSchemaVersion ? NewerBlock : null;
        RememberWriteTime();
        return true;
    }

    public LoadResult Load()
    {
        Directory.CreateDirectory(DataDirectory);

        if (!File.Exists(FilePath))
        {
            // 消えた・移動された場合でも、バックアップがあればそこから戻す
            if (File.Exists(BackupPath) && TryRead(BackupPath, out var fromBackup, out _, out _))
            {
                try { Save(fromBackup!); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return new LoadResult(fromBackup!, L.T("設定ファイルが見つからなかったため、バックアップから復元しました。"));
            }
            var created = DefaultSettings.Create();
            try
            {
                Save(created);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new LoadResult(created, L.F("設定ファイルを保存できませんでした: {0}", ex.Message));
            }
            return new LoadResult(created, null);
        }

        if (TryRead(FilePath, out var settings, out var error, out var unreadable))
        {
            RememberWriteTime();
            if (settings!.SchemaVersion > AppSettings.CurrentSchemaVersion)
            {
                SaveBlockedReason = NewerBlock;
                return new LoadResult(settings, NewerBlock);
            }
            return new LoadResult(settings, null);
        }

        // 一時的に読めない（ほかのアプリが使用中・アクセス拒否など）: 壊れたとは扱わない。
        // バックアップ（なければ初期設定）で動かしつつ、保存を止めて今のファイルを上書きしない
        if (unreadable)
        {
            SaveBlockedReason = UnreadableBlock;
            var fallback = File.Exists(BackupPath) && TryRead(BackupPath, out var b, out _, out _) ? b! : ExistingUserDefaults();
            return new LoadResult(fallback,
                L.F("設定ファイルを読み取れませんでした（ほかのアプリが使用中の可能性があります）。設定を守るため、変更の保存を止めています。少し待ってから、通知領域のアイコンの「設定を再読み込み」を選んでください。\n({0})", error));
        }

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

        if (!preserved) SaveBlockedReason = UnreadableBlock;

        if (File.Exists(BackupPath) && TryRead(BackupPath, out var backup, out _, out _))
        {
            RewriteAfterCorruption(backup!, preserved);
            return new LoadResult(backup!, L.F("設定ファイルを読み込めなかったため、バックアップから復元しました。\n({0})", error));
        }

        var defaults = ExistingUserDefaults();
        RewriteAfterCorruption(defaults, preserved);
        return new LoadResult(defaults,
            L.T("設定ファイルを読み込めなかったため、初期設定で起動しました。") + (L.IsJapanese ? "" : " ") +
            (preserved ? L.F("元のファイルは {0} に退避済みです。", Path.GetFileName(corrupt)) : L.T("元のファイルはそのまま残しています。")) +
            $"\n({error})");
    }

    /// <summary>
    /// 読めない・壊れたときの代わりの初期設定。使っていた人なので、初回の案内は出さない
    /// （保存が止まっていると「案内を出した」記録も残らず、直るまで毎回出てしまうため）。
    /// </summary>
    private static AppSettings ExistingUserDefaults()
    {
        var s = DefaultSettings.Create();
        s.GuideShown = true;
        return s;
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

    /// <summary>
    /// 最後に読み込んだ・保存したときの設定ファイルの更新日時。保存の前に比べ、メモ帳などで書き換えられていたら上書きしない
    /// （手で直した内容を、アプリの保存で黙って消さないように）。
    /// </summary>
    private DateTime? _knownWriteTime;

    private void RememberWriteTime()
    {
        try { _knownWriteTime = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _knownWriteTime = null; }
    }

    /// <summary>読み込んだ後に、ほかのアプリ（メモ帳など）で設定ファイルが書き換えられたか。</summary>
    public bool ChangedOutside()
    {
        try
        {
            return _knownWriteTime is DateTime known && File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) != known;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Save(AppSettings settings)
    {
        if (SaveBlockedReason != null) throw new IOException(SaveBlockedReason);
        if (ChangedOutside())
            throw new IOException(L.T("設定ファイルがほかのアプリで書き換えられています。上書きしないよう保存を止めました。通知領域のアイコンから「設定ファイルを再読み込み」を選んでから、もう一度操作してください。"));
        Directory.CreateDirectory(DataDirectory);
        // その日のバックアップは、書き換える前の内容で取る
        DailyBackup();
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));

        if (File.Exists(FilePath))
            File.Replace(temp, FilePath, BackupPath, ignoreMetadataErrors: true);
        else
            File.Move(temp, FilePath);
        RememberWriteTime();
        DailyBackup(); // 初めて保存したとき（その日の分がまだ無いとき）
    }

    /// <param name="unreadable">ファイルの中身ではなく、読み取り自体に失敗した（使用中・アクセス拒否など）。</param>
    private static bool TryRead(string path, out AppSettings? settings, out string? error, out bool unreadable)
    {
        settings = null;
        error = null;
        unreadable = false;
        string text;
        // ウイルス対策・同期ソフトなどが一瞬つかんでいるだけのことがあるため、少し待って読み直す
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                text = File.ReadAllText(path);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 4)
                {
                    System.Threading.Thread.Sleep(150);
                    continue;
                }
                error = ex.Message;
                unreadable = true;
                return false;
            }
        }
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions);
            if (settings == null)
            {
                error = L.T("内容が空です");
                return false;
            }
            Sanitize(settings);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            settings = null;
            return false;
        }
    }
}
