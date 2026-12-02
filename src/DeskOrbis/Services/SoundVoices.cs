using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DeskOrbis.Services;

/// <summary>
/// 操作音を重ねて鳴らす（Windows 標準の waveOut。追加の部品は使わない）。
/// 以前の SoundPlayer は同時に1つしか鳴らせず、次の音で前の音が途中で切れ、その切れ目が「プチッ」という雑音になっていた。
/// ここでは音ごとに再生の口を開き、前の音は自然に消えるまで鳴らしたまま重ねる（重なった音は Windows が混ぜる）。
/// 回転の音は重なりすぎると濁るので、同時に鳴らすのは MaxSkippable 個までにし、超えた分は鳴らさない。
/// </summary>
internal static class SoundVoices
{
    /// <summary>16bit ステレオの音のデータ（固定したメモリに置く）。</summary>
    public sealed record Pcm(byte[] Data, int Rate, double Seconds);

    private const int MaxSkippable = 3;   // 回転の音を同時に鳴らす数
    private const int MaxVoices = 8;      // すべての音を合わせた上限（開く・起動の音のための余裕）
    private static int _skippable;
    private static int _voices;

    /// <param name="skippable">鳴らしている数が多いときは鳴らさなくてよい音（回転の音）。</param>
    public static void Play(Pcm pcm, bool skippable)
    {
        if (Interlocked.Increment(ref _voices) > MaxVoices)
        {
            Interlocked.Decrement(ref _voices);
            return;
        }
        if (skippable && Interlocked.Increment(ref _skippable) > MaxSkippable)
        {
            Interlocked.Decrement(ref _skippable);
            Interlocked.Decrement(ref _voices);
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await PlayAsync(pcm);
            }
            catch (Exception)
            {
                // 音が鳴らせなくても操作には影響しない
            }
            finally
            {
                if (skippable) Interlocked.Decrement(ref _skippable);
                Interlocked.Decrement(ref _voices);
            }
        });
    }

    private static async Task PlayAsync(Pcm pcm)
    {
        var format = new WAVEFORMATEX
        {
            wFormatTag = 1, nChannels = 2, nSamplesPerSec = pcm.Rate, nAvgBytesPerSec = pcm.Rate * 4,
            nBlockAlign = 4, wBitsPerSample = 16, cbSize = 0,
        };
        if (waveOutOpen(out var device, WAVE_MAPPER, ref format, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) != 0) return;

        int headerSize = Marshal.SizeOf<WAVEHDR>();
        var header = Marshal.AllocHGlobal(headerSize);
        bool prepared = false;
        try
        {
            Marshal.StructureToPtr(new WAVEHDR
            {
                lpData = Marshal.UnsafeAddrOfPinnedArrayElement(pcm.Data, 0),
                dwBufferLength = (uint)pcm.Data.Length,
            }, header, false);
            if (waveOutPrepareHeader(device, header, headerSize) != 0) return;
            prepared = true;
            if (waveOutWrite(device, header, headerSize) != 0) return;

            // 鳴り終わるまで待つ（念のため、長さ＋2秒で打ち切る）
            await Task.Delay(TimeSpan.FromSeconds(pcm.Seconds));
            var limit = Environment.TickCount64 + 2000;
            while ((Marshal.PtrToStructure<WAVEHDR>(header).dwFlags & WHDR_DONE) == 0 && Environment.TickCount64 < limit)
                await Task.Delay(20);
        }
        finally
        {
            waveOutReset(device);
            if (prepared) waveOutUnprepareHeader(device, header, headerSize);
            waveOutClose(device);
            Marshal.FreeHGlobal(header);
            GC.KeepAlive(pcm);
        }
    }

    // ---- winmm ----
    private const uint WAVE_MAPPER = unchecked((uint)-1);
    private const uint CALLBACK_NULL = 0;
    private const uint WHDR_DONE = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr hWaveOut, uint uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint dwFlags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hWaveOut);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hWaveOut);
}
