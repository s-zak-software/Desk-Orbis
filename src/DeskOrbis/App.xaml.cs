using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DeskOrbis.Models;
using DeskOrbis.Services;
using DeskOrbis.Views;

namespace DeskOrbis;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private SettingsStore _store = null!;
    private AppSettings _settings = null!;
    private readonly UpdateChecker _updates = new();
    private DispatcherTimer? _updateTimer;
    private IconProvider _icons = null!;
    private HistoryStore _history = null!;
    private readonly AppCatalog _apps = new();
    private HotkeyManager? _hotkey;
    private TrayIcon? _tray;
    private OrbitWindow? _orbit;
    private SettingsWindow? _settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\DeskOrbis.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            // 常駐中にもう一度起動された（スタートメニュー・タスクバー・ショートカットのクリックなど）:
            // 常駐している方にメニュー（--settings なら設定画面）を開いてもらい、こちらは何も出さずに終わる
            SignalRunningInstance(e.Args);
            Shutdown();
            return;
        }

        try
        {
            Start(e);
        }
        catch (Exception ex)
        {
            LogError(ex);
            MessageBox.Show($"Desk-Orbis を起動できませんでした。\n{ex.Message}", "Desk-Orbis", MessageBoxButton.OK, MessageBoxImage.Error);
            _tray?.Dispose();
            Shutdown();
        }
    }

    private void Start(StartupEventArgs e)
    {
        _store = new SettingsStore();
        var load = _store.Load();
        _settings = load.Settings;
        _store.DailyBackup();
        Palette.Apply(_settings);
        UiSounds.Prepare(_settings);
        _icons = new IconProvider();
        _history = new HistoryStore();

        _orbit = new OrbitWindow(() => _settings, _icons,
            applySettings: ApplySettings,
            canEdit: () => _settingsWindow == null, // 設定画面と同時に編集すると上書きし合うため
            openSettings: OpenSettings,
            history: _history,
            apps: _apps,
            notify: message => _tray?.ShowBalloon(message, warning: true));
        // スタートメニューのアプリの一覧は裏で読み込んでおく（検索ですぐ使えるように）
        if (_settings.SearchStartMenuApps) _apps.Refresh();
        _tray = new TrayIcon(ShowMenu, OpenSettings, OpenSettingsFile, ReloadSettings, ExitApp, ShowGuide,
            // 右クリックメニューが閉じてから実行する（確認や名前の入力の画面を、メニューの処理の中で開かないように）
            new ItemSetActions(() => ItemSets.List(_settings),
                index => Dispatcher.BeginInvoke(() => SwitchItemSet(index)),
                () => Dispatcher.BeginInvoke(CreateItemSet),
                () => Dispatcher.BeginInvoke(RenameItemSet),
                () => Dispatcher.BeginInvoke(DeleteItemSet)));
        _hotkey = new HotkeyManager();
        _hotkey.Pressed += ToggleMenu;

        var hotkeyMessage = RegisterHotkey();
        StartUpdateChecks();
        AutoStart.RefreshPathIfRegistered();
        ListenForOtherInstances();

        // 自動起動のときは静かに常駐する（問題があるときだけ通知）
        bool quiet = Array.Exists(e.Args, a => a.Equals(AutoStart.Argument, StringComparison.OrdinalIgnoreCase));
        if (load.Warning != null) _tray.ShowBalloon(load.Warning, warning: true);
        else if (hotkeyMessage.warning || !quiet) _tray.ShowBalloon(hotkeyMessage.text, hotkeyMessage.warning);

        // DeskOrbis.exe --settings で起動直後に設定画面を開く
        if (Array.Exists(e.Args, a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            OpenSettings();
        // 開発用: DeskOrbis.exe --menu で起動直後にメニューを開く
        else if (Array.Exists(e.Args, a => a.Equals("--menu", StringComparison.OrdinalIgnoreCase)))
            ShowMenu();

        // 初めての起動: 案内を表示する（1回だけ）
        if (!_settings.GuideShown && !quiet)
        {
            var next = SettingsStore.Clone(_settings);
            next.GuideShown = true;
            ApplySettings(next);
            ShowGuide();
        }

        // 常駐アプリなので、起動後の想定外の例外では落とさない（起動途中の例外は OnStartup で扱う）
        DispatcherUnhandledException += OnUnhandledException;
    }

    private GuideWindow? _guide;

    /// <summary>初回の案内（通知領域の「使い方...」からも）。</summary>
    private void ShowGuide()
    {
        if (_guide != null)
        {
            _guide.Activate();
            return;
        }
        var hotkey = HotkeyGesture.TryParse(_settings.Hotkey, out var g) ? g.Text : _settings.Hotkey;
        _guide = new GuideWindow(hotkey, ShowMenu, OpenSettings);
        _guide.Closed += (_, _) => _guide = null;
        _guide.Show();
        _guide.Activate();
    }

    // =====================================================================
    // 2つ目の起動 → 常駐している方で開く
    // =====================================================================

    private const string ShowMenuEventName = @"Local\DeskOrbis.ShowMenu";
    private const string ShowSettingsEventName = @"Local\DeskOrbis.ShowSettings";
    private EventWaitHandle? _showMenuEvent;
    private EventWaitHandle? _showSettingsEvent;
    private RegisteredWaitHandle? _showMenuWait;
    private RegisteredWaitHandle? _showSettingsWait;

    /// <summary>常駐している方へ「開いて」と知らせる。</summary>
    private static void SignalRunningInstance(string[] args)
    {
        // 自動起動で重なって起動しただけなら何もしない
        if (Array.Exists(args, a => a.Equals(AutoStart.Argument, StringComparison.OrdinalIgnoreCase))) return;
        bool settings = Array.Exists(args, a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase));
        try
        {
            // クリックで起動されたこちらは前面に出る権利を持っているので、常駐している方へ譲る
            Native.NativeMethods.AllowSetForegroundWindow(Native.NativeMethods.ASFW_ANY);
            using var ev = EventWaitHandle.OpenExisting(settings ? ShowSettingsEventName : ShowMenuEventName);
            ev.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
        {
            // 常駐している方がまだ起動途中など。何もしない
        }
    }

    /// <summary>2つ目の起動からの知らせを待ち受ける（別スレッドで待ち、UI スレッドで開く）。</summary>
    private void ListenForOtherInstances()
    {
        _showMenuEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowMenuEventName);
        _showSettingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        _showMenuWait = ThreadPool.RegisterWaitForSingleObject(_showMenuEvent, (_, _) => Dispatcher.BeginInvoke(ShowMenuFromOutside), null, Timeout.Infinite, false);
        _showSettingsWait = ThreadPool.RegisterWaitForSingleObject(_showSettingsEvent, (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, Timeout.Infinite, false);
    }

    /// <summary>外から開かれたとき: 設定画面を開いていればそちらを前に出し、そうでなければメニューを開く。</summary>
    private void ShowMenuFromOutside()
    {
        if (_settingsWindow != null) OpenSettings();
        else ShowMenu();
    }

    private (string text, bool warning) RegisterHotkey()
    {
        if (!HotkeyGesture.TryParse(_settings.Hotkey, out var gesture))
        {
            _tray!.SetToolTip("Desk-Orbis（ホットキー無効）");
            return ($"ホットキー \"{_settings.Hotkey}\" を解釈できません。設定ファイルを確認してください。", true);
        }

        if (!_hotkey!.Register(gesture))
        {
            _tray!.SetToolTip("Desk-Orbis（ホットキー無効）");
            return ($"ホットキー {gesture.Text} は他のアプリが使用中のため登録できません。設定ファイルで変更してください。", true);
        }

        _tray!.SetToolTip(_settings.OtherItemSets.Count > 0
            ? $"Desk-Orbis（{gesture.Text}・{_settings.ActiveItemSet}）"
            : $"Desk-Orbis（{gesture.Text}）");
        return ($"{gesture.Text} でメニューを表示します。", false);
    }

    private void ToggleMenu()
    {
        if (_orbit == null || _exiting) return;
        if (_orbit.IsOpen) _orbit.CloseMenu();
        else ShowMenu();
    }

    /// <summary>メニューを開く。メニューで編集中（右クリックメニュー・編集画面）は開き直さない（編集中の画面がリセットされるため）。</summary>
    private void ShowMenu()
    {
        if (_orbit == null || _exiting || _orbit.IsBusy) return;
        _orbit.Open();
    }

    private void OpenSettings()
    {
        if (_exiting) return;
        if (_settingsWindow != null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }
        // メニューで編集中に設定画面も開くと、後から保存した方が先の編集を上書きしてしまうため開かない
        if (_orbit?.IsBusy == true)
        {
            _tray?.ShowBalloon("メニューで編集中です。編集を終えてから設定画面を開いてください。", warning: true);
            return;
        }

        _orbit?.CloseMenu();
        _settingsWindow = new SettingsWindow(
            SettingsStore.Clone(_settings),
            _store.FilePath,
            ApplySettings,
            suspendHotkey: () => _hotkey?.Unregister(),
            resumeHotkey: () => RegisterHotkey(),
            history: _history,
            import: ImportSettings,
            reopen: () => Dispatcher.BeginInvoke(OpenSettings),
            checkUpdates: CheckUpdatesNowAsync,
            openUpdatePage: OpenUpdatePage);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    /// <summary>
    /// 設定のインポート。今の設定をバックアップしてから置き換える。
    /// 読み込んだホットキーが使えない場合は、今のホットキーのまま読み込む。
    /// </summary>
    private (bool Ok, string Message) ImportSettings(AppSettings next)
    {
        var backup = _store.BackupCurrent("import");
        string? note = null;
        var current = _settings.Hotkey;
        var error = ApplySettings(next);
        if (error != null && next.Hotkey != current)
        {
            note = $"読み込んだホットキー {next.Hotkey} は使えないため、今のホットキー {current} のままにしました。";
            next.Hotkey = current;
            error = ApplySettings(next);
        }
        if (error != null) return (false, error);

        var message = "設定を読み込みました。";
        if (note != null) message += "\n" + note;
        if (backup != null) message += $"\n\n置き換える前の設定のバックアップ:\n{backup}";
        return (true, message);
    }

    /// <summary>
    /// 設定の保存。ホットキーを変えた場合は、新しいホットキーを登録できたときだけ保存する。
    /// 変えていない場合は（他のアプリに使われていて今も無効でも）そのまま保存する。項目の編集などができなくならないように。
    /// </summary>
    private string? ApplySettings(AppSettings next)
    {
        bool hotkeyChanged = !string.Equals(next.Hotkey, _settings.Hotkey, StringComparison.OrdinalIgnoreCase);
        if (!HotkeyGesture.TryParse(next.Hotkey, out var gesture))
        {
            if (hotkeyChanged) return "ホットキーの形式が正しくありません。";
        }
        else if (!_hotkey!.Register(gesture))
        {
            if (hotkeyChanged)
            {
                RegisterHotkey(); // 元のホットキーに戻す
                return $"ホットキー {gesture.Text} は他のアプリが使用中のため登録できません。別のキーを指定してください。";
            }
        }

        try
        {
            _store.Save(next);
        }
        catch (Exception ex)
        {
            RegisterHotkey();
            return $"設定を保存できませんでした: {ex.Message}";
        }

        _settings = next;
        _icons.Clear();
        Palette.Apply(next);
        UiSounds.Prepare(next);
        RegisterHotkey();
        return null;
    }

    private void OpenSettingsFile()
    {
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { _store.FilePath }, UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon($"設定ファイルを開けませんでした: {ex.Message}", warning: true);
        }
    }

    // =====================================================================
    // 新しいバージョンの確認
    // =====================================================================

    /// <summary>
    /// 自動確認: 起動の1分半後（起動を遅くしないように）と、その後1時間ごとに「前回から1日たったか」を見て、たっていれば確認する。
    /// 前に見つけた新しい版があれば、通知領域のメニューにすぐ出す。
    /// </summary>
    private void StartUpdateChecks()
    {
        if (_updates.Available is { } known) _tray?.SetUpdate(known.LatestVersion, () => OpenUpdatePage(known.PageUrl));
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            if (!_settings.CheckForUpdates || _exiting || !_updates.IsDue()) return;
            ShowUpdateResult(await _updates.CheckAsync(), manual: false);
        };
        _updateTimer.Start();
    }

    /// <summary>設定画面の「今すぐ確認」。</summary>
    private async System.Threading.Tasks.Task<UpdateResult> CheckUpdatesNowAsync()
    {
        var result = await _updates.CheckAsync();
        ShowUpdateResult(result, manual: true);
        return result;
    }

    /// <summary>結果を通知領域に反映する。新しい版は、自動確認では同じ版を1回だけ通知する（毎日知らせない）。</summary>
    private void ShowUpdateResult(UpdateResult result, bool manual)
    {
        if (_tray == null) return;
        if (result.Status == UpdateStatus.Available)
        {
            _tray.SetUpdate(result.LatestVersion, () => OpenUpdatePage(result.PageUrl));
            if (!manual && _updates.MarkNotified(result.LatestVersion!))
                _tray.ShowBalloon(
                    $"新しいバージョン {result.LatestVersion} が公開されています（今は {UpdateChecker.CurrentText}）。\nここをクリックするとダウンロードページを開きます。",
                    onClick: () => OpenUpdatePage(result.PageUrl));
        }
        else if (result.Status is UpdateStatus.UpToDate or UpdateStatus.NoRelease)
        {
            _tray.SetUpdate(null, null);
        }
    }

    private void OpenUpdatePage(string? url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url ?? UpdateChecker.ReleasesPage) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _tray?.ShowBalloon($"ダウンロードページを開けませんでした: {ex.Message}", warning: true);
        }
    }

    // =====================================================================
    // 項目セット（仕事用・自宅用など）
    // =====================================================================

    /// <summary>項目セットを変えてよいか。設定画面・メニューで編集中は、編集内容と上書きし合うため変えない。</summary>
    private bool CanChangeItemSet()
    {
        if (_exiting) return false;
        if (_settingsWindow != null)
        {
            _tray?.ShowBalloon("設定画面を閉じてから、項目セットを変えてください（設定画面の編集内容と上書きし合わないように）。", warning: true);
            _settingsWindow.Activate();
            return false;
        }
        if (_orbit?.IsBusy == true)
        {
            _tray?.ShowBalloon("メニューで編集中です。編集を終えてから、項目セットを変えてください。", warning: true);
            return false;
        }
        _orbit?.CloseMenu();
        return true;
    }

    private void ApplyItemSet(AppSettings next, string message)
    {
        var error = ApplySettings(next);
        _tray?.ShowBalloon(error ?? message, warning: error != null);
    }

    private void SwitchItemSet(int index)
    {
        if (!CanChangeItemSet()) return;
        var next = ItemSets.SwitchTo(_settings, index);
        ApplyItemSet(next, $"項目セット「{next.ActiveItemSet}」に切り替えました。");
    }

    private void CreateItemSet()
    {
        if (!CanChangeItemSet()) return;
        var (names, _) = ItemSets.List(_settings);
        string suggestion = "セット";
        for (int n = names.Count + 1; names.Contains(suggestion); n++) suggestion = $"セット{n}";
        var dialog = new ItemSetDialog(create: true, _settings.ActiveItemSet, suggestion, name => ItemSets.ValidateName(_settings, name));
        if (dialog.ShowDialog() != true || !CanChangeItemSet()) return;
        var next = ItemSets.Create(_settings, dialog.SetName, dialog.NewContent);
        ApplyItemSet(next, $"項目セット「{next.ActiveItemSet}」を作って切り替えました。項目はメニューの右クリックや設定画面から追加できます。");
    }

    private void RenameItemSet()
    {
        if (!CanChangeItemSet()) return;
        var current = _settings.ActiveItemSet;
        var dialog = new ItemSetDialog(create: false, current, current, name => ItemSets.ValidateName(_settings, name, exceptCurrent: current));
        if (dialog.ShowDialog() != true || dialog.SetName == current || !CanChangeItemSet()) return;
        var next = ItemSets.RenameActive(_settings, dialog.SetName);
        ApplyItemSet(next, $"項目セットの名前を「{next.ActiveItemSet}」に変えました。");
    }

    private void DeleteItemSet()
    {
        if (!CanChangeItemSet() || _settings.OtherItemSets.Count == 0) return;
        var name = _settings.ActiveItemSet;
        int items = _settings.Items.Count(i => i.Type is not (ItemType.Group or ItemType.Link));
        var answer = MessageBox.Show(
            $"項目セット「{name}」を削除しますか？\nこのセットのカテゴリ {_settings.Categories.Count} 個・項目 {items} 個も削除されます（ほかのセットは残ります）。\n\n削除する前の設定は自動でバックアップします。",
            "項目セットの削除", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, MessageBoxOptions.DefaultDesktopOnly);
        if (answer != MessageBoxResult.Yes || !CanChangeItemSet()) return;
        _store.BackupCurrent("delete-set");
        var next = ItemSets.DeleteActive(_settings);
        ApplyItemSet(next, $"項目セット「{name}」を削除し、「{next.ActiveItemSet}」に切り替えました。");
    }

    private void ReloadSettings()
    {
        if (_settingsWindow != null)
        {
            _tray?.ShowBalloon("設定画面を閉じてから再読み込みしてください。", warning: true);
            return;
        }
        // 読めない（書き間違いなど）ときは今の設定のまま動かし、ファイルにも触れない（直してもう一度読み込める）
        if (!_store.TryReadCurrent(out var settings, out var error))
        {
            _tray?.ShowBalloon($"設定ファイルを読み込めなかったため、今の設定のまま動作しています。ファイルを直してから、もう一度再読み込みしてください。\n({error})", warning: true);
            return;
        }
        _settings = settings!;
        _icons.Clear();
        Palette.Apply(_settings);
        UiSounds.Prepare(_settings);
        _orbit?.CloseMenu();
        var hotkeyMessage = RegisterHotkey();
        if (_store.SaveBlockedReason != null) _tray?.ShowBalloon(_store.SaveBlockedReason, warning: true);
        else _tray?.ShowBalloon("設定を再読み込みしました。" + (hotkeyMessage.warning ? "\n" + hotkeyMessage.text : ""), hotkeyMessage.warning);
    }

    private void ExitApp()
    {
        // 設定画面に未保存の変更があれば確認する（「いいえ」なら終了しない）
        if (_settingsWindow != null)
        {
            _settingsWindow.Close();
            if (_settingsWindow != null) return;
        }
        _exiting = true;
        _hotkey?.Unregister();
        _showMenuWait?.Unregister(null);
        _showSettingsWait?.Unregister(null);
        _orbit?.ForceClose();
        _orbit = null;
        Shutdown();
    }

    private bool _exiting;

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _showMenuEvent?.Dispose();
        _showSettingsEvent?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            File.AppendAllText(Path.Combine(SettingsStore.DataDirectory, "error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // ログ失敗は無視
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            File.AppendAllText(Path.Combine(SettingsStore.DataDirectory, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n\n");
        }
        catch
        {
            // ログ失敗は無視
        }
        _tray?.ShowBalloon($"エラーが発生しました: {e.Exception.Message}", warning: true);
    }
}
