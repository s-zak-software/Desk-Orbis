using System;
using Microsoft.Win32;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

public enum AutoStartState
{
    Disabled,
    Enabled,
    /// <summary>登録はあるが、タスクマネージャーの「スタートアップ アプリ」で無効にされている。</summary>
    DisabledByUser,
}

/// <summary>
/// Windows 起動時の自動起動。HKCU\...\Run に登録する（管理者権限不要）。
/// 状態はレジストリを正とし、settings.json には保存しない（タスクマネージャーからも変更されるため）。
/// </summary>
public static class AutoStart
{
    /// <summary>自動起動で立ち上がったことを示す引数（起動時の通知を出さない）。</summary>
    public const string Argument = "--autostart";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Desk-Orbis";

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static AutoStartState GetState()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(ValueName) is not string) return AutoStartState.Disabled;
            return IsDisabledInTaskManager() ? AutoStartState.DisabledByUser : AutoStartState.Enabled;
        }
        catch (Exception)
        {
            return AutoStartState.Disabled;
        }
    }

    /// <summary>有効化・無効化する。失敗時はエラーメッセージを返す。</summary>
    public static string? SetEnabled(bool enabled)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                run.SetValue(ValueName, Command, RegistryValueKind.String);
                // タスクマネージャーで無効化されていた場合は、その記録を消して有効に戻す
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
                approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return null;
        }
        catch (Exception ex)
        {
            return L.F("自動起動の設定を変更できませんでした: {0}", ex.Message);
        }
    }

    /// <summary>
    /// 登録済みで、登録先の実行ファイルが無くなっていたら（移動・再インストールなど）、現在の場所に更新する。
    /// 登録先が残っている場合は変えない（別の場所の exe を一度動かしただけで登録先が移らないように）。
    /// </summary>
    public static void RefreshPathIfRegistered()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (run?.GetValue(ValueName) is string current && !string.Equals(current, Command, StringComparison.OrdinalIgnoreCase)
                && !System.IO.File.Exists(ExePathOf(current)))
                run.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        catch (Exception)
        {
            // 更新できなくても常駐には影響しない
        }
    }

    /// <summary>登録されたコマンドから実行ファイルのパスを取り出す（"C:\…\DeskOrbis.exe" --autostart）。</summary>
    private static string ExePathOf(string command)
    {
        command = command.Trim();
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            return end > 0 ? command[1..end] : command.Trim('"');
        }
        int space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    /// <summary>StartupApproved の先頭バイトが奇数（0x03 など）なら無効化されている。</summary>
    private static bool IsDisabledInTaskManager()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return approved?.GetValue(ValueName) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
    }
}
