using System;
using System.Windows.Interop;
using DeskOrbis.Native;

namespace DeskOrbis.Views;

/// <summary>
/// メニューを開いたときの日本語入力（IME）の状態。
/// Windows 11 の IME は、入力先が切り替わってオン／オフが変わると画面の中央に「A」「あ」を表示する。
/// メニューを開くたびにそれが出ないよう、直前に使っていたアプリの状態（オン／オフと入力モード）をそのまま引き継ぐ。
/// </summary>
public partial class OrbitWindow
{
    private readonly record struct ImeState(bool Open, int Conversion);

    /// <summary>今の前面のアプリの IME の状態。読めなければ null（応答しないアプリでも待たない）。</summary>
    private ImeState? CaptureForegroundIme()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == new WindowInteropHelper(this).Handle) return null;
        var ime = NativeMethods.ImmGetDefaultIMEWnd(foreground);
        if (ime == IntPtr.Zero) return null;
        if (!SendImeControl(ime, NativeMethods.IMC_GETOPENSTATUS, 0, out var open)) return null;
        SendImeControl(ime, NativeMethods.IMC_GETCONVERSIONMODE, 0, out var conversion);
        return new ImeState(open != 0, conversion);
    }

    /// <summary>メニューの IME を指定の状態にする（前面に出す前に行う）。</summary>
    private void ApplyIme(ImeState? state)
    {
        if (state is not { } s) return;
        var ime = NativeMethods.ImmGetDefaultIMEWnd(new WindowInteropHelper(this).Handle);
        if (ime == IntPtr.Zero) return;
        if (s.Open) SendImeControl(ime, NativeMethods.IMC_SETCONVERSIONMODE, s.Conversion, out _);
        SendImeControl(ime, NativeMethods.IMC_SETOPENSTATUS, s.Open ? 1 : 0, out _);
    }

    private static bool SendImeControl(IntPtr imeWindow, int command, int value, out int result)
    {
        var ok = NativeMethods.SendMessageTimeout(imeWindow, NativeMethods.WM_IME_CONTROL, (IntPtr)command, (IntPtr)value,
            NativeMethods.SMTO_ABORTIFHUNG, 100, out var r) != IntPtr.Zero;
        result = ok ? (int)r : 0;
        return ok;
    }
}
