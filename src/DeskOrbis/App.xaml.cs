using System;
using System.Diagnostics;
using System.IO;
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
    private IconProvider _icons = null!;
    private HistoryStore _history = null!;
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
            MessageBox.Show("Desk-Orbis は既に起動しています。", "Desk-Orbis", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // 常駐アプリなので想定外の例外でも落とさない
        DispatcherUnhandledException += OnUnhandledException;

        _store = new SettingsStore();
        var load = _store.Load();
        _settings = load.Settings;
        _icons = new IconProvider();
        _history = new HistoryStore();

        _orbit = new OrbitWindow(() => _settings, _icons,
            applySettings: ApplySettings,
            canEdit: () => _settingsWindow == null, // 設定画面と同時に編集すると上書きし合うため
            openSettings: OpenSettings,
            history: _history);
        _tray = new TrayIcon(ShowMenu, OpenSettings, OpenSettingsFile, ReloadSettings, ExitApp);
        _hotkey = new HotkeyManager();
        _hotkey.Pressed += ToggleMenu;

        var hotkeyMessage = RegisterHotkey();
        AutoStart.RefreshPathIfRegistered();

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

        _tray!.SetToolTip($"Desk-Orbis（{gesture.Text}）");
        return ($"{gesture.Text} でメニューを表示します。", false);
    }

    private void ToggleMenu()
    {
        if (_orbit == null) return;
        if (_orbit.IsVisible) _orbit.CloseMenu();
        else _orbit.Open();
    }

    private void ShowMenu() => _orbit?.Open();

    private void OpenSettings()
    {
        if (_settingsWindow != null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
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
            reopen: () => Dispatcher.BeginInvoke(OpenSettings));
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

    /// <summary>設定画面からの保存。新しいホットキーを登録できた場合のみ保存する。</summary>
    private string? ApplySettings(AppSettings next)
    {
        if (!HotkeyGesture.TryParse(next.Hotkey, out var gesture))
            return "ホットキーの形式が正しくありません。";

        if (!_hotkey!.Register(gesture))
        {
            RegisterHotkey(); // 元のホットキーに戻す
            return $"ホットキー {gesture.Text} は他のアプリが使用中のため登録できません。別のキーを指定してください。";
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

    private void ReloadSettings()
    {
        var load = _store.Load();
        _settings = load.Settings;
        _icons.Clear();
        var hotkeyMessage = RegisterHotkey();

        if (load.Warning != null) _tray?.ShowBalloon(load.Warning, warning: true);
        else _tray?.ShowBalloon("設定を再読み込みしました。" + (hotkeyMessage.warning ? "\n" + hotkeyMessage.text : ""), hotkeyMessage.warning);
    }

    private void ExitApp()
    {
        _orbit?.ForceClose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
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
