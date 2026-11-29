using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

public enum UpdateStatus
{
    /// <summary>今のバージョンが最新。</summary>
    UpToDate,
    /// <summary>新しいバージョンがある。</summary>
    Available,
    /// <summary>公開されたバージョンがまだ無い（リポジトリやリリースが無い）。</summary>
    NoRelease,
    /// <summary>確認できなかった（ネットにつながらないなど）。</summary>
    Failed,
}

public sealed record UpdateResult(UpdateStatus Status, string? LatestVersion = null, string? PageUrl = null, string? Error = null);

/// <summary>
/// 新しいバージョンの確認。GitHub の「最新のリリース」を1回問い合わせ、番号を今のバージョンと比べる。
/// 送るのは問い合わせだけ（使い方などの情報は送らない）。名乗り（User-Agent）は「Desk-Orbis/版」だけ。
/// 結果（最後に確認した日時・通知した版）は %APPDATA%\Desk-Orbis\update.json に控える（設定ファイルは書き換えない）。
/// </summary>
public sealed class UpdateChecker
{
    public const string Repository = "s-zak-software/Desk-Orbis";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/" + Repository + "/releases/latest";

    /// <summary>自動確認の間隔。</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>テスト用: 問い合わせ先を差し替える（環境変数 DESKORBIS_UPDATE_URL）。</summary>
    private static string ApiUrl => Environment.GetEnvironmentVariable("DESKORBIS_UPDATE_URL") is { Length: > 0 } url ? url : LatestReleaseApi;

    /// <summary>今のバージョン（例: 0.1.0）。</summary>
    public static Version Current { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    public static string CurrentText => Format(Current);

    // Current より後に作る（名乗りに版を使うため）
    private static readonly HttpClient Http = CreateClient();

    private readonly string _statePath = Path.Combine(SettingsStore.DataDirectory, "update.json");

    /// <summary>最後に分かった新しいバージョン（無ければ null）。通知領域のメニューに出す。</summary>
    public UpdateResult? Available { get; private set; }

    public sealed class State
    {
        public DateTime? LastCheck { get; set; }
        public string? LastNotifiedVersion { get; set; }
        /// <summary>見つけた新しい版（アプリを起動し直しても、通知領域のメニューに出せるように）。</summary>
        public string? AvailableVersion { get; set; }
        public string? AvailablePage { get; set; }
    }

    public UpdateChecker()
    {
        var state = LoadState();
        if (state.AvailableVersion is { } v && TryParseVersion(v, out var version) && version > Current)
            Available = new UpdateResult(UpdateStatus.Available, v, state.AvailablePage ?? ReleasesPage);
    }

    public State LoadState()
    {
        try
        {
            if (File.Exists(_statePath))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(_statePath)) ?? new State();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new State();
    }

    public void SaveState(State state)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            File.WriteAllText(_statePath, JsonSerializer.Serialize(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>前回の確認から間隔が空いていれば確認する時期。</summary>
    public bool IsDue() => LoadState().LastCheck is not DateTime last || DateTime.Now - last >= Interval || last > DateTime.Now;

    /// <summary>最新のリリースを問い合わせる。結果を控え、新しいバージョンがあれば Available に入れる。</summary>
    public async Task<UpdateResult> CheckAsync(CancellationToken cancel = default)
    {
        var result = await QueryAsync(cancel);
        if (result.Status != UpdateStatus.Failed)
        {
            var state = LoadState();
            state.LastCheck = DateTime.Now;
            state.AvailableVersion = result.Status == UpdateStatus.Available ? result.LatestVersion : null;
            state.AvailablePage = result.Status == UpdateStatus.Available ? result.PageUrl : null;
            SaveState(state);
        }
        if (result.Status == UpdateStatus.Available) Available = result;
        else if (result.Status is UpdateStatus.UpToDate or UpdateStatus.NoRelease) Available = null;
        return result;
    }

    /// <summary>この版をまだ通知していなければ true（通知済みとして控える）。同じ版を毎日知らせないように。</summary>
    public bool MarkNotified(string version)
    {
        var state = LoadState();
        if (state.LastNotifiedVersion == version) return false;
        state.LastNotifiedVersion = version;
        SaveState(state);
        return true;
    }

    private static async Task<UpdateResult> QueryAsync(CancellationToken cancel)
    {
        try
        {
            using var response = await Http.GetAsync(ApiUrl, cancel);
            if (response.StatusCode == HttpStatusCode.NotFound) return new UpdateResult(UpdateStatus.NoRelease);
            if (!response.IsSuccessStatusCode)
                return new UpdateResult(UpdateStatus.Failed, Error: L.F("サーバーの応答 {0}", (int)response.StatusCode));

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            if (tag == null || !TryParseVersion(tag, out var latest))
                return new UpdateResult(UpdateStatus.Failed, Error: L.F("バージョンの番号を読み取れませんでした（{0}）", tag));

            // ダウンロードページはこのリポジトリのものだけを開く（念のため）
            var page = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
            if (page == null || !page.StartsWith("https://github.com/" + Repository + "/", StringComparison.OrdinalIgnoreCase))
                page = ReleasesPage;

            return latest > Current
                ? new UpdateResult(UpdateStatus.Available, Format(latest), page)
                : new UpdateResult(UpdateStatus.UpToDate, Format(latest), page);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new UpdateResult(UpdateStatus.Failed, Error: L.T("時間内に応答がありませんでした"));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            return new UpdateResult(UpdateStatus.Failed, Error: ex.Message);
        }
    }

    /// <summary>
    /// "v0.2.0"・"0.2"・"Desk-Orbis 1.0.3" などから番号を読む。番号の形（1〜4桁の数字を . でつないだもの）だけを受け付け、
    /// "v1.1.0-beta"（試験版）や "release-2026-01" のような番号でないタグは読まない（誤って「新しい版がある」と知らせないように）。
    /// </summary>
    public static bool TryParseVersion(string text, out Version version)
    {
        version = new Version(0, 0, 0);
        var s = text.Trim();
        int space = s.LastIndexOf(' ');
        if (space >= 0) s = s[(space + 1)..];
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        if (!System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d+(\.\d+){0,3}$")) return false;
        if (Version.TryParse(s, out var v)) version = Normalize(v);
        else if (int.TryParse(s, out var major)) version = new Version(major, 0, 0, 0);
        else return false;
        return true;
    }

    /// <summary>比べられるよう、足りない桁を 0 で埋める（1.2 → 1.2.0.0）。</summary>
    private static Version Normalize(Version v) =>
        new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>表示用（0.1.0。4桁目は 0 なら省く）。</summary>
    private static string Format(Version v) => v.Revision > 0 ? v.ToString(4) : v.ToString(3);

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Desk-Orbis/{CurrentText}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
}
