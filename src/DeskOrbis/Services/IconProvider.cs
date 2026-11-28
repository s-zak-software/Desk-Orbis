using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskOrbis.Models;

namespace DeskOrbis.Services;

/// <summary>アプリ・ファイルの関連付けアイコンを取得してキャッシュする。取れない場合は null（グリフ表示）。</summary>
public sealed class IconProvider
{
    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? Get(LaunchItem item)
    {
        if (item.Type is ItemType.Url or ItemType.Folder) return null;

        var path = ResolvePath(item.Target);
        if (path == null) return null;
        if (_cache.TryGetValue(path, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon != null)
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                image = bmp;
            }
        }
        catch
        {
            // アイコンが取れなくても動作には影響しない
        }

        _cache[path] = image;
        return image;
    }

    public void Clear() => _cache.Clear();

    /// <summary>"notepad.exe" のような指定を System32 / Windows / PATH から探す。</summary>
    private static string? ResolvePath(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var expanded = Environment.ExpandEnvironmentVariables(target.Trim());

        try
        {
            if (Path.IsPathRooted(expanded))
                return File.Exists(expanded) ? expanded : null;

            var dirs = new List<string> { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries));

            foreach (var dir in dirs)
            {
                var candidate = Path.Combine(dir, expanded);
                if (File.Exists(candidate)) return candidate;
                if (!Path.HasExtension(expanded) && File.Exists(candidate + ".exe")) return candidate + ".exe";
            }
        }
        catch (ArgumentException)
        {
            // 不正なパス文字
        }
        return null;
    }
}
