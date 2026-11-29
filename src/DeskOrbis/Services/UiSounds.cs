using System;
using System.IO;
using System.Media;

namespace DeskOrbis.Services;

/// <summary>
/// 操作音（メニューを開く・起動する）。控えめな短い音を、その場で波形から作って鳴らす（音声ファイルを同梱しない）。
/// </summary>
public static class UiSounds
{
    private const int SampleRate = 44100;
    private static readonly Lazy<SoundPlayer> OpenSound = new(() => Make((1046.5, 0.000, 0.07), (1318.5, 0.055, 0.09)));
    private static readonly Lazy<SoundPlayer> LaunchSound = new(() => Make((1568.0, 0.000, 0.06), (2093.0, 0.045, 0.11)));

    public static void PlayOpen() => Play(OpenSound);

    public static void PlayLaunch() => Play(LaunchSound);

    private static void Play(Lazy<SoundPlayer> sound)
    {
        try
        {
            sound.Value.Play(); // 非同期（鳴らし終わりを待たない）
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            // 音が鳴らせなくても操作には影響しない
        }
    }

    /// <summary>短い音（周波数・開始秒・長さ秒）を重ねた WAV を作る。音量は控えめ、立ち上がり・消え際は滑らかに。</summary>
    private static SoundPlayer Make(params (double Hz, double Start, double Length)[] tones)
    {
        double total = 0;
        foreach (var t in tones) total = Math.Max(total, t.Start + t.Length);
        int n = (int)(SampleRate * (total + 0.02));
        var samples = new double[n];
        foreach (var (hz, start, length) in tones)
        {
            int s0 = (int)(start * SampleRate), len = (int)(length * SampleRate);
            for (int i = 0; i < len && s0 + i < n; i++)
            {
                double t = (double)i / SampleRate;
                double attack = Math.Min(1, i / (SampleRate * 0.004));
                double release = Math.Exp(-4.5 * i / (double)len);
                samples[s0 + i] += Math.Sin(2 * Math.PI * hz * t) * attack * release * 0.16;
            }
        }

        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int dataBytes = n * 2;
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataBytes);
            foreach (var v in samples) w.Write((short)Math.Clamp(v * short.MaxValue, short.MinValue, short.MaxValue));
        }
        ms.Position = 0;
        var player = new SoundPlayer(ms);
        player.Load();
        return player;
    }
}
