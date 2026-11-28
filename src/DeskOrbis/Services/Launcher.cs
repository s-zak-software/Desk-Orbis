using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DeskOrbis.Models;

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
            return LaunchResult.Fail("起動対象が設定されていません");

        var target = Environment.ExpandEnvironmentVariables(item.Target.Trim());
        var psi = new ProcessStartInfo { UseShellExecute = true };

        switch (item.Type)
        {
            case ItemType.Url:
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    return LaunchResult.Fail("URL は http / https のみ対応しています");
                psi.FileName = uri.AbsoluteUri;
                break;

            case ItemType.Folder:
                if (!Directory.Exists(target))
                    return LaunchResult.Fail($"フォルダが見つかりません: {target}");
                psi.FileName = target;
                break;

            case ItemType.File:
                if (!File.Exists(target))
                    return LaunchResult.Fail($"ファイルが見つかりません: {target}");
                psi.FileName = target;
                break;

            case ItemType.App:
                // "notepad.exe" のようなパス無し指定はシェルの検索に任せる
                if (Path.IsPathRooted(target) && !File.Exists(target))
                    return LaunchResult.Fail($"アプリが見つかりません: {target}");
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

            default:
                return LaunchResult.Fail("未対応の種類です");
        }

        try
        {
            Process.Start(psi)?.Dispose();
            return LaunchResult.Ok;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return LaunchResult.Fail("起動がキャンセルされました");
        }
        catch (Exception ex)
        {
            return LaunchResult.Fail($"起動に失敗しました: {ex.Message}");
        }
    }
}
