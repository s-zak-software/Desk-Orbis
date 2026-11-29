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
using DeskOrbis.Localization;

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
        // 言語はいちばん最初に決める（以降に作る文言・画面はすべてこの言語）
        L.Init(SettingsStore.PeekLanguage());

        bool createdNew;
        try
        {
            _singleInstance = new Mutex(true, @"Local\DeskOrbis.SingleInstance", out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            // 管理者として動いている Desk-Orbis がある（権限の違う Mutex は開けない）: 起動中とみなす
            SignalRunningInstance(e.Args);
            Shutdown();
            return;
        }
        // 言語の切り替えで再起動したとき: 前のアプリが終わるのを待ってから引き継ぐ
        if (!createdNew && Array.Exists(e.Args, a => a.Equals(RestartArgument, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                createdNew = _singleInstance.WaitOne(TimeSpan.FromSeconds(60));
            }
            catch (AbandonedMutexException)
            {
                createdNew = true; // 前のアプリが手放さずに終わった（引き継げている）
            }
        }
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
            MessageBox.Show(L.F("Desk-Orbis を起動できませんでした。\n{0}", ex.Message), "Desk-Orbis", MessageBoxButton.OK, MessageBoxImage.Error);
            _tray?.Dispose();
            Shutdown();
        }
    }

    private void Start(StartupEventArgs e)
    {
        _store = new SettingsStore();
        var load = _store.Load();
        _settings = load.Settings;
        if (L.Resolve(_settings.Language) != L.Current) L.Init(_settings.Language);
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
        _tray = new TrayIcon(ShowMenu, OpenSettings, OpenSettingsFile, ReloadSettings, ExitApp, ShowGuide, ShowSupport,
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
        if (load.Warning != null)
            _tray.ShowBalloon(load.Warning + (hotkeyMessage.warning ? "\n\n" + hotkeyMessage.text : ""), warning: true);
        else if (hotkeyMessage.warning || !quiet) _tray.ShowBalloon(hotkeyMessage.text, hotkeyMessage.warning);

        // DeskOrbis.exe --settings で起動直後に設定画面を開く
        if (Array.Exists(e.Args, a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            OpenSettings();
        // 開発用: DeskOrbis.exe --menu で起動直後にメニューを開く
        else if (Array.Exists(e.Args, a => a.Equals("--menu", StringComparison.OrdinalIgnoreCase)))
            ShowMenu();

        // 初めての起動: 案内を表示する（1回だけ）。インストール後に開かずに再起動して、最初の起動が自動起動になった場合も出す
        // （出さないと、その後にスタートメニューから開いても2つ目の起動としてメニューが開くだけで、案内を見る機会がない）
        if (!_settings.GuideShown)
        {
            var next = SettingsStore.Clone(_settings);
            next.GuideShown = true;
            ApplySettings(next);
            ShowGuide();
        }

        // 常駐アプリなので、起動後の想定外の例外では落とさない（起動途中の例外は OnStartup で扱う）
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) LogError(ex); };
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
        Palette.Apply(_settings);
        _guide = new GuideWindow(hotkey, ShowMenu, OpenSettings, ShowSupport);
        _guide.Closed += (_, _) => _guide = null;
        _guide.Show();
        _guide.Activate();
    }

    private SupportWindow? _support;

    /// <summary>
    /// 開発の応援の案内（通知領域の「開発を応援する...」、初回の案内、設定画面から）。開いていれば前に出すだけ（2枚開かない）。
    /// 設定画面から開くときは、その上に出してタスクバーにボタンを増やさない。
    /// </summary>
    internal void ShowSupport() => ShowSupport(null);

    internal void ShowSupport(Window? owner)
    {
        if (_support != null)
        {
            _support.Activate();
            return;
        }
        Palette.Apply(_settings);
        _support = new SupportWindow();
        if (owner != null && owner.IsVisible)
        {
            _support.Owner = owner;
            _support.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _support.ShowInTaskbar = false;
        }
        _support.Closed += (_, _) => _support = null;
        _support.Show();
        _support.Activate();
    }

    // =====================================================================
    // 2つ目の起動 → 常駐している方で開く
    // =====================================================================

    private const string ShowMenuEventName = @"Local\DeskOrbis.ShowMenu";
    private const string ShowSettingsEventName = @"Local\DeskOrbis.ShowSettings";
    /// <summary>インストーラー（上書き更新・アンインストール）からの終了の依頼。強制終了の前に、通知領域のアイコンの片付けや未保存の確認をさせる。</summary>
    private const string ExitEventName = @"Local\DeskOrbis.Exit";
    private EventWaitHandle? _showMenuEvent;
    private EventWaitHandle? _showSettingsEvent;
    private EventWaitHandle? _exitEvent;
    private RegisteredWaitHandle? _showMenuWait;
    private RegisteredWaitHandle? _showSettingsWait;
    private RegisteredWaitHandle? _exitWait;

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
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => Dispatcher.BeginInvoke(ExitApp), null, Timeout.Infinite, false);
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
            _tray!.SetToolTip(L.T("Desk-Orbis（ホットキー無効）"));
            return (L.F("ホットキー \"{0}\" を解釈できません。設定ファイルを確認してください。", _settings.Hotkey), true);
        }

        if (!_hotkey!.Register(gesture))
        {
            _tray!.SetToolTip(L.T("Desk-Orbis（ホットキー無効）"));
            return (L.F("ホットキー {0} は他のアプリが使用中のため登録できません。設定ファイルで変更してください。", gesture.Text), true);
        }

        _tray!.SetToolTip(_settings.OtherItemSets.Count > 0
            ? L.F("Desk-Orbis（{0}・{1}）", gesture.Text, _settings.ActiveItemSet)
            : L.F("Desk-Orbis（{0}）", gesture.Text));
        return (L.F("{0} でメニューを表示します。", gesture.Text), false);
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
            _tray?.ShowBalloon(L.T("メニューで編集中です。編集を終えてから設定画面を開いてください。"), warning: true);
            return;
        }

        _orbit?.CloseMenu();
        Palette.Apply(_settings);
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
            note = L.F("読み込んだホットキー {0} は使えないため、今のホットキー {1} のままにしました。", next.Hotkey, current);
            next.Hotkey = current;
            error = ApplySettings(next);
        }
        if (error != null) return (false, error);

        var message = L.T("設定を読み込みました。");
        if (note != null) message += "\n" + note;
        if (backup != null) message += L.F("\n\n置き換える前の設定のバックアップ:\n{0}", backup);
        return (true, message);
    }

    /// <summary>
    /// 設定の保存。ホットキーを変えた場合は、新しいホットキーを登録できたときだけ保存する。
    /// 変えていない場合は（他のアプリに使われていて今も無効でも）そのまま保存する。項目の編集などができなくならないように。
    /// </summary>
    private const string RestartArgument = "--restart";

    /// <summary>言語を変えたら、確認してから再起動する（文言は起動時に決めるため）。</summary>
    private void OfferRestartForLanguage()
    {
        var question = L.T("言語の変更は、Desk-Orbis を再起動すると反映されます。今すぐ再起動しますか？");
        // 新しい言語の文言は再起動するまで読めないので、英語も添える
        if (L.Current != L.English) question += "\n\nDesk-Orbis needs to restart to change the language. Restart now?";
        if (MessageBox.Show(question, "Desk-Orbis", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
                MessageBoxOptions.DefaultDesktopOnly) != MessageBoxResult.Yes) return;
        // 先に終われるかを確かめる（設定画面の未保存の確認で「いいえ」なら、再起動しない）
        if (_settingsWindow != null)
        {
            _settingsWindow.Close();
            if (_settingsWindow != null) return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { RestartArgument, "--settings" }, UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _tray?.ShowBalloon(L.F("再起動できませんでした: {0}", ex.Message), warning: true);
            return;
        }
        ExitApp();
    }

    /// <summary>言語の再起動の確認を出すか。保存する前の設定の言語と比べる（断ったあと、関係のない保存で何度も出ないように）。</summary>
    private static bool LanguageChanged(AppSettings before, AppSettings after) =>
        L.Resolve(after.Language) != L.Resolve(before.Language) && L.Resolve(after.Language) != L.Current;

    private string? ApplySettings(AppSettings next)
    {
        if (_settings.GuideShown) next.GuideShown = true;
        bool languageChanged = LanguageChanged(_settings, next);
        bool hotkeyChanged = !string.Equals(next.Hotkey, _settings.Hotkey, StringComparison.OrdinalIgnoreCase);
        if (!HotkeyGesture.TryParse(next.Hotkey, out var gesture))
        {
            if (hotkeyChanged) return L.T("ホットキーの形式が正しくありません。");
        }
        else if (!_hotkey!.Register(gesture))
        {
            if (hotkeyChanged)
            {
                RegisterHotkey(); // 元のホットキーに戻す
                return L.F("ホットキー {0} は他のアプリが使用中のため登録できません。別のキーを指定してください。", gesture.Text);
            }
        }

        try
        {
            _store.Save(next);
        }
        catch (Exception ex)
        {
            RegisterHotkey();
            return L.F("設定を保存できませんでした: {0}", ex.Message);
        }

        _settings = next;
        _icons.Clear();
        Palette.Apply(next);
        UiSounds.Prepare(next);
        RegisterHotkey();
        ShowKnownUpdate();
        if (languageChanged) Dispatcher.BeginInvoke(OfferRestartForLanguage);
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
            _tray?.ShowBalloon(L.F("設定ファイルを開けませんでした: {0}", ex.Message), warning: true);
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
        ShowKnownUpdate();
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(1);
            if (!_settings.CheckForUpdates || _exiting || !_updates.IsDue()) return;
            ShowUpdateResult(await _updates.CheckAsync(), manual: false);
        };
        _updateTimer.Start();
    }

    /// <summary>前に見つけた新しい版を通知領域のメニューに出す（確認をオフにしているときは出さない）。</summary>
    private void ShowKnownUpdate()
    {
        if (_settings.CheckForUpdates && _updates.Available is { } known) _tray?.SetUpdate(known.LatestVersion, () => OpenUpdatePage(known.PageUrl));
        else _tray?.SetUpdate(null, null);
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
                    L.F("新しいバージョン {0} が公開されています（今は {1}）。\nここをクリックするとダウンロードページを開きます。", result.LatestVersion, UpdateChecker.CurrentText),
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
            _tray?.ShowBalloon(L.F("ダウンロードページを開けませんでした: {0}", ex.Message), warning: true);
        }
    }

    // =====================================================================
    // 項目セット（仕事用・自宅用など）
    // =====================================================================

    /// <summary>項目セットを変えてよいか。設定画面・メニューで編集中は、編集内容と上書きし合うため変えない。</summary>
    /// <summary>項目セットの操作（確認・名前の入力の画面を出している間）の途中か。通知領域から重ねて操作できないように。</summary>
    private bool _itemSetBusy;

    private bool CanChangeItemSet()
    {
        if (_exiting || _itemSetBusy) return false;
        if (_settingsWindow != null)
        {
            _tray?.ShowBalloon(L.T("設定画面を閉じてから、項目セットを変えてください（設定画面の編集内容と上書きし合わないように）。"), warning: true);
            _settingsWindow.Activate();
            return false;
        }
        if (_orbit?.IsBusy == true)
        {
            _tray?.ShowBalloon(L.T("メニューで編集中です。編集を終えてから、項目セットを変えてください。"), warning: true);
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
        ApplyItemSet(next, L.F("項目セット「{0}」に切り替えました。", next.ActiveItemSet));
    }

    private void CreateItemSet()
    {
        if (!CanChangeItemSet()) return;
        var (names, _) = ItemSets.List(_settings);
        string suggestion = L.T("セット");
        for (int n = names.Count + 1; names.Contains(suggestion); n++) suggestion = L.F("セット{0}", n);
        Palette.Apply(_settings);
        var dialog = new ItemSetDialog(create: true, _settings.ActiveItemSet, suggestion, name => ItemSets.ValidateName(_settings, name));
        _itemSetBusy = true;
        bool ok;
        try { ok = dialog.ShowDialog() == true; } finally { _itemSetBusy = false; }
        if (!ok || !CanChangeItemSet()) return;
        var next = ItemSets.Create(_settings, dialog.SetName, dialog.NewContent);
        ApplyItemSet(next, L.F("項目セット「{0}」を作って切り替えました。項目はメニューの右クリックや設定画面から追加できます。", next.ActiveItemSet));
    }

    private void RenameItemSet()
    {
        if (!CanChangeItemSet()) return;
        var current = _settings.ActiveItemSet;
        Palette.Apply(_settings);
        var dialog = new ItemSetDialog(create: false, current, current, name => ItemSets.ValidateName(_settings, name, exceptCurrent: current));
        _itemSetBusy = true;
        bool ok;
        try { ok = dialog.ShowDialog() == true; } finally { _itemSetBusy = false; }
        if (!ok || dialog.SetName == current || !CanChangeItemSet() || _settings.ActiveItemSet != current) return;
        var next = ItemSets.RenameActive(_settings, dialog.SetName);
        ApplyItemSet(next, L.F("項目セットの名前を「{0}」に変えました。", next.ActiveItemSet));
    }

    private void DeleteItemSet()
    {
        if (!CanChangeItemSet() || _settings.OtherItemSets.Count == 0) return;
        var name = _settings.ActiveItemSet;
        int items = _settings.Items.Count(i => i.Type is not (ItemType.Group or ItemType.Link));
        _itemSetBusy = true;
        MessageBoxResult answer;
        try
        {
            answer = MessageBox.Show(
                L.F("項目セット「{0}」を削除しますか？\nこのセットのカテゴリ {1} 個・項目 {2} 個も削除されます（ほかのセットは残ります）。\n\n削除する前の設定は自動でバックアップします。", name, _settings.Categories.Count, items),
                L.T("項目セットの削除"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, MessageBoxOptions.DefaultDesktopOnly);
        }
        finally { _itemSetBusy = false; }
        if (answer != MessageBoxResult.Yes || !CanChangeItemSet() || _settings.ActiveItemSet != name) return;
        _store.BackupCurrent("delete-set");
        var next = ItemSets.DeleteActive(_settings);
        ApplyItemSet(next, L.F("項目セット「{0}」を削除し、「{1}」に切り替えました。", name, next.ActiveItemSet));
    }

    private void ReloadSettings()
    {
        if (_settingsWindow != null)
        {
            _tray?.ShowBalloon(L.T("設定画面を閉じてから再読み込みしてください。"), warning: true);
            return;
        }
        if (_orbit?.IsBusy == true || _itemSetBusy)
        {
            _tray?.ShowBalloon(L.T("メニューで編集中です。編集を終えてから再読み込みしてください。"), warning: true);
            return;
        }
        // 読めない（書き間違いなど）ときは今の設定のまま動かし、ファイルにも触れない（直してもう一度読み込める）
        if (!_store.TryReadCurrent(out var settings, out var error))
        {
            _tray?.ShowBalloon(L.F("設定ファイルを読み込めなかったため、今の設定のまま動作しています。ファイルを直してから、もう一度再読み込みしてください。\n({0})", error), warning: true);
            return;
        }
        bool languageChanged = LanguageChanged(_settings, settings!);
        _settings = settings!;
        _icons.Clear();
        Palette.Apply(_settings);
        UiSounds.Prepare(_settings);
        _orbit?.CloseMenu();
        if (languageChanged) Dispatcher.BeginInvoke(OfferRestartForLanguage);
        var hotkeyMessage = RegisterHotkey();
        if (_store.SaveBlockedReason != null) _tray?.ShowBalloon(_store.SaveBlockedReason, warning: true);
        else _tray?.ShowBalloon(L.T("設定を再読み込みしました。") + (hotkeyMessage.warning ? "\n" + hotkeyMessage.text : ""), hotkeyMessage.warning);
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
        _exitWait?.Unregister(null);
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
        _exitEvent?.Dispose();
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
        _tray?.ShowBalloon(L.F("エラーが発生しました: {0}", e.Exception.Message), warning: true);
    }
}
