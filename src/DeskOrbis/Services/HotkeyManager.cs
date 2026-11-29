using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using System.Windows.Interop;
using DeskOrbis.Native;

namespace DeskOrbis.Services;

/// <summary>"Alt+Space" のような文字列表現のホットキー。</summary>
public readonly record struct HotkeyGesture(uint Modifiers, uint VirtualKey, string Text)
{
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        uint mods = 0;
        Key? key = null;
        var parts = new List<string>();

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "alt": mods |= NativeMethods.MOD_ALT; parts.Add("Alt"); break;
                case "ctrl":
                case "control": mods |= NativeMethods.MOD_CONTROL; parts.Add("Ctrl"); break;
                case "shift": mods |= NativeMethods.MOD_SHIFT; parts.Add("Shift"); break;
                case "win": mods |= NativeMethods.MOD_WIN; parts.Add("Win"); break;
                default:
                    // 数字だけの名前は Enum.TryParse が数値として受け付けてしまう（"5" → Key.Clear）ため除く。数字キーは "D5"
                    if (key != null || raw.All(char.IsDigit) || !Enum.TryParse(raw, true, out Key k) || k == Key.None || !Enum.IsDefined(k)
                        || k is Key.ImeProcessed or Key.DeadCharProcessed or Key.System)
                        return false;
                    key = k;
                    parts.Add(k.ToString());
                    break;
            }
        }

        if (key == null) return false;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key.Value);
        if (vk == 0) return false;

        gesture = new HotkeyGesture(mods, vk, string.Join("+", parts));
        return true;
    }
}

/// <summary>RegisterHotKey によるグローバルホットキー。メッセージ専用ウィンドウで WM_HOTKEY を受ける。</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x4F52;
    private readonly HwndSource _source;
    private bool _registered;

    public event Action? Pressed;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("DeskOrbisHotkey")
        {
            ParentWindow = NativeMethods.HWND_MESSAGE,
            WindowStyle = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public bool Register(HotkeyGesture gesture)
    {
        Unregister();
        _registered = NativeMethods.RegisterHotKey(
            _source.Handle, HotkeyId, gesture.Modifiers | NativeMethods.MOD_NOREPEAT, gesture.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
