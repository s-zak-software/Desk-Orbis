using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

public readonly record struct LaunchResult(bool Success, string? Error)
{
    public static LaunchResult Ok => new(true, null);
    public static LaunchResult Fail(string error) => new(false, error);
}

/// <summary>
/// 登録項目の起動。シェルコマンドとしての解釈はせず、対象と引数を分けて ShellExecute に渡す。
/// </summary>
public static class Launcher
{
    private const int ERROR_CANCELLED = 1223;

    public static LaunchResult Launch(LaunchItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
            return LaunchResult.Fail(L.T("起動対象が設定されていません"));

        var target = Environment.ExpandEnvironmentVariables(item.Target.Trim());
        var psi = new ProcessStartInfo { UseShellExecute = true };

        switch (item.Type)
        {
            case ItemType.Url:
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    return LaunchResult.Fail(L.T("URL は http / https のみ対応しています"));
                psi.FileName = uri.AbsoluteUri;
                break;

            case ItemType.Folder:
                if (!Directory.Exists(target))
                    return LaunchResult.Fail(L.F("フォルダが見つかりません: {0}", target));
                psi.FileName = target;
                break;

            case ItemType.File:
                if (!File.Exists(target))
                    return LaunchResult.Fail(L.F("ファイルが見つかりません: {0}", target));
                psi.FileName = target;
                // 作業フォルダはそのファイルのあるフォルダ（エクスプローラーで開いたときと同じ）。
                // 指定しないと Desk-Orbis のフォルダになり、インストーラーなどがそこにログを書いてしまう
                if (Path.GetDirectoryName(target) is { Length: > 0 } dir) psi.WorkingDirectory = dir;
                break;

            case ItemType.App:
                // "notepad.exe" のようなパス無し指定はシェルの検索に任せる
                if (Path.IsPathRooted(target) && !File.Exists(target))
                    return LaunchResult.Fail(L.F("アプリが見つかりません: {0}", target));
                psi.FileName = target;
                if (!string.IsNullOrWhiteSpace(item.Arguments))
                    psi.Arguments = Environment.ExpandEnvironmentVariables(item.Arguments);

                // 作業フォルダ: 指定 → アプリのあるフォルダ → （パス無し指定なら）ユーザーのフォルダ（「ファイル名を指定して実行」と同じ）
                var wd = !string.IsNullOrWhiteSpace(item.WorkingDirectory)
                    ? Environment.ExpandEnvironmentVariables(item.WorkingDirectory)
                    : Path.IsPathRooted(target) ? Path.GetDirectoryName(target)
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(wd) && Directory.Exists(wd))
                    psi.WorkingDirectory = wd;
                break;

            case ItemType.Command:
                // コマンドの文はコマンドプロンプトに渡す（/k は実行後もウィンドウを開いたまま）
                psi.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                psi.Arguments = (item.KeepWindowOpen ? "/k " : "/c ") + Environment.ExpandEnvironmentVariables(item.Target.Trim());
                var cwd = !string.IsNullOrWhiteSpace(item.WorkingDirectory)
                    ? Environment.ExpandEnvironmentVariables(item.WorkingDirectory)
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (Directory.Exists(cwd)) psi.WorkingDirectory = cwd;
                break;

            default:
                return LaunchResult.Fail(L.T("未対応の種類です"));
        }

        // 管理者として実行（アプリ・コマンド）
        if (item.RunAsAdmin && item.Type is ItemType.App or ItemType.Command) psi.Verb = "runas";

        try
        {
            Process.Start(psi)?.Dispose();
            return LaunchResult.Ok;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return LaunchResult.Fail(L.T("起動がキャンセルされました"));
        }
        catch (Exception ex)
        {
            return LaunchResult.Fail(L.F("起動に失敗しました: {0}", ex.Message));
        }
    }
}
