using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeskOrbis.Models;
using DeskOrbis.Localization;

namespace DeskOrbis.Services;

/// <summary>
/// 操作音（メニューを開く・リングを回す・起動する）の場面。
/// </summary>
public enum SoundKind
{
    Open,
    Launch,
    /// <summary>時計回りに回す（少し高い音）。</summary>
    RotateClockwise,
    /// <summary>反時計回りに回す（少し低い音）。</summary>
    RotateCounterClockwise,
}

/// <summary>
/// 操作音（メニューを開く・リングを回す・起動する）。宇宙・神秘的な雰囲気の短い音を、その場で波形から作って鳴らす（音声ファイルを同梱しない）。
/// 音色は種類ごとに「開く音」「回転の音」「起動する音」の組。どれも残響（宇宙の広がり）を付けたステレオ音。
/// </summary>
public static class UiSounds
{
    private const int Rate = 44100;

    /// <summary>作った音の控え（種類・場面・音量ごと）。1つ作るのに数十ミリ秒かかるので、使い回す。</summary>
    private static readonly ConcurrentDictionary<(SoundTheme, SoundKind, int), Lazy<SoundVoices.Pcm?>> Cache = new();

    /// <summary>回転の音を続けて鳴らすときの最短の間隔（これより速く回したときは間引く。1秒に約10回まで）。</summary>
    private const int RotateMinIntervalMs = 90;
    private static long _lastRotateTicks;

    /// <summary>設定画面の一覧用の名前。</summary>
    public static readonly (SoundTheme Theme, string Label)[] Themes =
    {
        (SoundTheme.Stardust, L.T("星くず（きらめく鈴）")),
        (SoundTheme.CosmicBell, L.T("宇宙の鐘（長い余韻）")),
        (SoundTheme.Nebula, L.T("星雲（ふわっと広がる和音）")),
        (SoundTheme.ShootingStar, L.T("流れ星（左右に流れる）")),
        (SoundTheme.DeepSpace, L.T("深宇宙（遠くの信号音）")),
        (SoundTheme.Crystal, L.T("水晶（澄んだガラス）")),
    };

    public static void PlayOpen(AppSettings s)
    {
        if (s.Sounds && s.SoundOnOpen) Play(s.SoundTheme, SoundKind.Open, s.SoundVolume);
    }

    public static void PlayLaunch(AppSettings s)
    {
        if (s.Sounds && s.SoundOnLaunch) Play(s.SoundTheme, SoundKind.Launch, s.SoundVolume);
    }

    /// <summary>リングを1つ回したとき。時計回りは少し高く、反時計回りは少し低く鳴らす。</summary>
    public static void PlayRotate(AppSettings s, bool clockwise)
    {
        if (!s.Sounds || !s.SoundOnRotate) return;
        // ホイールなどで速く回したときは間引く（全部鳴らすと音が重なりすぎて濁る）
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastRotateTicks) < RotateMinIntervalMs) return;
        Interlocked.Exchange(ref _lastRotateTicks, now);
        Play(s.SoundTheme, clockwise ? SoundKind.RotateClockwise : SoundKind.RotateCounterClockwise, s.SoundVolume);
    }

    /// <summary>今の設定の音を裏で作っておく（初めて鳴らすときに待たせないように）。</summary>
    public static void Prepare(AppSettings s)
    {
        if (!s.Sounds) return;
        var (theme, volume) = (s.SoundTheme, s.SoundVolume);
        int step = Math.Clamp(volume / 10 * 10, 10, 100);
        foreach (var key in Cache.Keys)
            if (key.Item1 != theme || key.Item3 != step) Cache.TryRemove(key, out _);
        Task.Run(() =>
        {
            foreach (var kind in Enum.GetValues<SoundKind>()) Get(theme, kind, volume);
        });
    }

    /// <summary>指定の音を鳴らす（設定画面の試し聞きにも使う）。</summary>
    public static void Play(SoundTheme theme, SoundKind kind, int volume)
    {
        try
        {
            // 鳴らし終わりを待たない。前の音は止めずに重ねる（途中で切ると、その切れ目が「プチッ」という雑音になるため）
            if (Get(theme, kind, volume) is { } pcm)
                SoundVoices.Play(pcm, skippable: kind is SoundKind.RotateClockwise or SoundKind.RotateCounterClockwise);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            // 音が鳴らせなくても操作には影響しない
        }
    }

    private static SoundVoices.Pcm? Get(SoundTheme theme, SoundKind kind, int volume)
    {
        volume = Math.Clamp(volume / 10 * 10, 10, 100);
        if (!Enum.IsDefined(theme)) theme = SoundTheme.Nebula;
        return Cache.GetOrAdd((theme, kind, volume), key => new Lazy<SoundVoices.Pcm?>(() => Build(key.Item1, key.Item2, key.Item3))).Value;
    }

    private static SoundVoices.Pcm? Build(SoundTheme theme, SoundKind kind, int volume)
    {
        try
        {
            bool rotate = kind is SoundKind.RotateClockwise or SoundKind.RotateCounterClockwise;
            var mix = rotate
                ? ComposeRotate(theme, kind == SoundKind.RotateClockwise)
                : Compose(theme, kind == SoundKind.Launch);
            // 回転の音は何度も続けて鳴るので、開く・起動の音より小さめに
            return ToPcm(mix, volume / 100.0 * (rotate ? 0.7 : 1));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            return null;
        }
    }

    // =====================================================================
    // 音の組み立て
    // =====================================================================

    /// <summary>MIDI のノート番号 → 周波数（69 = ラ 440Hz）。</summary>
    private static double N(double midi) => 440 * Math.Pow(2, (midi - 69) / 12);

    /// <summary>鈴・鐘のような倍音（倍率・強さ・減衰の速さの倍率）。</summary>
    private static readonly (double Ratio, double Amp, double Decay)[] BellPartials =
        { (1, 1, 1), (2.0, 0.28, 1.7), (3.01, 0.12, 2.4), (4.17, 0.05, 3.2) };

    /// <summary>教会の鐘に近い、整数倍からずれた倍音（低いうなり・短三度・五度…）。</summary>
    private static readonly (double Ratio, double Amp, double Decay)[] ChurchBellPartials =
        { (0.5, 0.45, 0.55), (1, 1, 1), (1.19, 0.35, 1.2), (1.5, 0.22, 1.4), (2.0, 0.3, 1.8), (2.52, 0.12, 2.3), (3.0, 0.08, 2.8), (4.07, 0.04, 3.5) };

    private static readonly (double Ratio, double Amp, double Decay)[] SoftPartials =
        { (1, 1, 1), (2, 0.14, 1.3), (3, 0.04, 1.6) };

    /// <summary>
    /// リングを回す音: ホイールで続けて回しても邪魔にならない、ごく短い音。
    /// 続けて回すと音が重なるので、余韻は短め。時計回りは少し高く、反時計回りは少し低く。
    /// </summary>
    private static Mix ComposeRotate(SoundTheme theme, bool clockwise)
    {
        double up = clockwise ? 2 : 0; // 半音2つ分の高さの違い
        var m = new Mix(0.5);
        switch (theme)
        {
            case SoundTheme.CosmicBell:
                m.Tone(N(84 + up), 0, 0.3, amp: 1, decay: 7, partials: ChurchBellPartials, detuneCents: 5);
                m.Reverb(wet: 0.28, room: 0.78);
                break;
            case SoundTheme.Nebula:
                // 静かで落ち着いた音: 低めの丸い純音（倍音なし）を5度で重ね、ふわっと立ち上げる。
                // 短いまま（約0.25秒）にして、続けて回しても前の音の途切れが雑音にならないようにする
                m.Tone(N(69 + up), 0, 0.26, amp: 0.8, attack: 0.03, decay: 3.2, detuneCents: 6, pan: -0.25);
                m.Tone(N(76 + up), 0.015, 0.26, amp: 0.55, attack: 0.03, decay: 3.4, detuneCents: 6, pan: 0.25);
                m.Reverb(wet: 0.22, room: 0.7, damp: 0.45);
                break;
            case SoundTheme.ShootingStar:
                // 回す向きに、すっと流れる
                m.Tone(clockwise ? 1700 : 2500, 0, 0.08, amp: 0.8, attack: 0.004, decay: 3, partials: SoftPartials,
                    hzEnd: clockwise ? 2500 : 1700, pan: clockwise ? -0.5 : 0.5, panEnd: clockwise ? 0.5 : -0.5);
                m.Reverb(wet: 0.26, room: 0.76);
                break;
            case SoundTheme.DeepSpace:
                m.Tone(N(76 + up), 0, 0.14, amp: 0.9, attack: 0.003, decay: 7, partials: SoftPartials, fmRatio: 1.5, fmIndex: 0.5);
                m.PingPong(delay: 0.09, feedback: 0.3, wet: 0.4);
                m.Reverb(wet: 0.2, room: 0.76);
                break;
            case SoundTheme.Crystal:
                m.Tone(N(100 + up), 0, 0.18, amp: 0.8, decay: 6.5, fmRatio: 3.5, fmIndex: 1.1, partials: SoftPartials);
                m.Reverb(wet: 0.26, room: 0.78);
                break;
            default: // 星くず
                m.Tone(N(96 + up), 0, 0.14, amp: 0.9, decay: 6, partials: BellPartials);
                m.Reverb(wet: 0.24, room: 0.78);
                break;
        }
        return m;
    }

    private static Mix Compose(SoundTheme theme, bool launch)
    {
        var rng = new Random(((int)theme * 2 + (launch ? 1 : 0)) * 7919 + 17); // 毎回同じ音になるよう固定
        Mix m;
        switch (theme)
        {
            case SoundTheme.CosmicBell:
                m = new Mix(1.9);
                if (!launch)
                {
                    m.Tone(N(76), 0, 1.6, amp: 1, decay: 4.2, partials: ChurchBellPartials, detuneCents: 5, pan: -0.1);
                }
                else
                {
                    m.Tone(N(81), 0, 1.5, amp: 0.9, decay: 4.6, partials: ChurchBellPartials, detuneCents: 5, pan: -0.25);
                    m.Tone(N(88), 0.08, 1.3, amp: 0.45, decay: 5, partials: ChurchBellPartials, detuneCents: 6, pan: 0.3);
                }
                m.Reverb(wet: 0.42, room: 0.86);
                break;

            case SoundTheme.Nebula:
                m = new Mix(1.7);
                {
                    double root = launch ? 74 : 69; // ラの sus2 和音（起動はレの和音に上がる）
                    double[] chord = { 0, 7, 12, 14, 19 };
                    for (int i = 0; i < chord.Length; i++)
                    {
                        double hz = N(root + chord[i]);
                        m.Tone(hz, i * 0.025, 1.0, amp: i == 0 ? 0.8 : 0.55, attack: launch ? 0.05 : 0.14, decay: 3.2,
                            partials: SoftPartials, detuneCents: 10, vibHz: 4.5 + i * 0.4, vibDepth: 0.0018,
                            pan: -0.7 + 1.4 * i / (chord.Length - 1), hzEnd: launch ? hz * 1.012 : 0);
                    }
                    if (launch) m.Sparkle(rng, 0.06, 0.45, 9, 2600, 5200, 0.16);
                }
                m.Reverb(wet: 0.5, room: 0.88);
                break;

            case SoundTheme.ShootingStar:
                m = new Mix(1.4);
                if (!launch)
                {
                    // 左下から右上へ、すっと昇る
                    m.Tone(700, 0, 0.32, amp: 0.7, attack: 0.03, decay: 2.2, partials: SoftPartials, hzEnd: 1500, pan: -0.7, panEnd: 0.5);
                    m.Tone(N(93), 0.2, 0.7, amp: 0.55, decay: 5, partials: BellPartials, pan: 0.55);
                    m.Sparkle(rng, 0.18, 0.4, 5, 3500, 6500, 0.12, panFrom: 0.2, panTo: 0.8);
                }
                else
                {
                    // 右上から左下へ、光の尾を引いて流れる
                    m.Tone(2600, 0, 0.42, amp: 0.6, attack: 0.008, decay: 3.2, partials: SoftPartials, hzEnd: 950, pan: 0.75, panEnd: -0.75);
                    m.Sparkle(rng, 0.02, 0.45, 14, 2800, 7000, 0.16, panFrom: 0.7, panTo: -0.7, falling: true);
                }
                m.Reverb(wet: 0.36, room: 0.84);
                break;

            case SoundTheme.DeepSpace:
                m = new Mix(1.8);
                if (!launch)
                {
                    m.Tone(N(64), 0, 0.6, amp: 0.9, attack: 0.004, decay: 6, partials: SoftPartials, fmRatio: 1.5, fmIndex: 0.6);
                    m.Tone(N(40), 0, 0.55, amp: 0.4, attack: 0.06, decay: 3);
                }
                else
                {
                    m.Tone(N(71), 0, 0.5, amp: 0.85, attack: 0.004, decay: 6.5, partials: SoftPartials, fmRatio: 1.5, fmIndex: 0.6, pan: -0.2);
                    m.Tone(N(78), 0.09, 0.5, amp: 0.6, attack: 0.004, decay: 6.5, partials: SoftPartials, fmRatio: 1.5, fmIndex: 0.5, pan: 0.2);
                }
                m.PingPong(delay: 0.17, feedback: 0.5, wet: 0.55);
                m.Reverb(wet: 0.3, room: 0.82);
                break;

            case SoundTheme.Crystal:
                m = new Mix(1.4);
                if (!launch)
                {
                    m.Tone(N(88), 0, 0.8, amp: 0.8, decay: 5, fmRatio: 3.5, fmIndex: 1.4, partials: SoftPartials, pan: -0.3);
                    m.Tone(N(95), 0.05, 0.8, amp: 0.6, decay: 5.5, fmRatio: 3.5, fmIndex: 1.2, partials: SoftPartials, pan: 0.3);
                }
                else
                {
                    double[] notes = { 88, 92, 95, 100 };
                    for (int i = 0; i < notes.Length; i++)
                        m.Tone(N(notes[i]), i * 0.035, 0.75, amp: i == notes.Length - 1 ? 0.75 : 0.55, decay: 5.5,
                            fmRatio: 3.5, fmIndex: 1.3, partials: SoftPartials, pan: -0.5 + i / 3.0);
                }
                m.Reverb(wet: 0.34, room: 0.85);
                break;

            default: // 星くず
                m = new Mix(1.3);
                if (!launch)
                {
                    double[] notes = { 84, 91, 96 };
                    for (int i = 0; i < notes.Length; i++)
                        m.Tone(N(notes[i]), i * 0.05, 0.5, amp: 0.8, decay: 5, partials: BellPartials, pan: -0.45 + i * 0.45);
                    m.Sparkle(rng, 0.08, 0.32, 6, 3200, 6200, 0.13);
                }
                else
                {
                    m.Tone(N(91), 0, 0.45, amp: 0.75, decay: 5.5, partials: BellPartials, pan: -0.3);
                    m.Tone(N(98), 0.06, 0.55, amp: 0.8, decay: 5, partials: BellPartials, pan: 0.3);
                    m.Sparkle(rng, 0.04, 0.4, 11, 3000, 7000, 0.15);
                }
                m.Reverb(wet: 0.32, room: 0.84);
                break;
        }
        return m;
    }

    /// <summary>ステレオの波形を組み立てる作業台。</summary>
    private sealed class Mix
    {
        public readonly double[] L, R;
        public int Length => L.Length;

        public Mix(double seconds)
        {
            int n = (int)(seconds * Rate);
            L = new double[n];
            R = new double[n];
        }

        /// <summary>
        /// 1つの音を重ねる。周波数は hzEnd へ滑らかに移り（0 なら一定）、左右の位置も pan → panEnd へ動く。
        /// detuneCents は左右でわずかにずらして揺らぎ（広がり）を出す。fmRatio/fmIndex はガラスのような金属的な響き。
        /// </summary>
        public void Tone(double hz, double start, double length, double amp = 1, double attack = 0.004, double decay = 4,
            (double Ratio, double Amp, double Decay)[]? partials = null, double detuneCents = 0,
            double vibHz = 0, double vibDepth = 0, double pan = 0, double panEnd = double.NaN, double hzEnd = 0,
            double fmRatio = 0, double fmIndex = 0)
        {
            partials ??= new[] { (1.0, 1.0, 1.0) };
            if (double.IsNaN(panEnd)) panEnd = pan;
            int s0 = (int)(start * Rate), len = (int)(length * Rate);
            double phaseL = 0, phaseR = 0;
            double detL = Math.Pow(2, -detuneCents / 2400), detR = Math.Pow(2, detuneCents / 2400);
            for (int i = 0; i < len && s0 + i < Length; i++)
            {
                double t = (double)i / Rate, p = (double)i / len;
                double f = hzEnd > 0 ? hz * Math.Pow(hzEnd / hz, p) : hz;
                if (vibDepth > 0) f *= 1 + vibDepth * Math.Sin(2 * Math.PI * vibHz * t);
                phaseL += 2 * Math.PI * f * detL / Rate;
                phaseR += 2 * Math.PI * f * detR / Rate;

                double a = Math.Min(1, t / attack);
                a = a * a * (3 - 2 * a); // なめらかな立ち上がり
                double tail = Math.Min(1, (length - t) / 0.012); // 終わりのプチッという音を防ぐ
                double env = a * tail * amp;
                if (env <= 0) continue;

                // FM の揺らし役は基音の fmRatio 倍に固定（倍音ごとに掛けると高すぎて折り返しの雑音になる）
                double modDecay = fmIndex > 0 ? fmIndex * Math.Exp(-decay * 2.2 * p) : 0;
                double modL = modDecay > 0 ? modDecay * Math.Sin(phaseL * fmRatio) : 0;
                double modR = modDecay > 0 ? modDecay * Math.Sin(phaseR * fmRatio) : 0;
                double vl = 0, vr = 0;
                foreach (var (ratio, pa, pd) in partials)
                {
                    double e = pa * Math.Exp(-decay * pd * p);
                    vl += e * Math.Sin(phaseL * ratio + modL);
                    vr += e * Math.Sin(phaseR * ratio + modR);
                }
                double pp = pan + (panEnd - pan) * p;
                double angle = (Math.Clamp(pp, -1, 1) + 1) * Math.PI / 4; // 音量を保ったまま左右へ
                L[s0 + i] += vl * env * Math.Cos(angle);
                R[s0 + i] += vr * env * Math.Sin(angle);
            }
        }

        /// <summary>光の粒（ごく短い高い音）を散らす。falling なら時間とともに低くなる（流れ星の尾）。</summary>
        public void Sparkle(Random rng, double from, double to, int count, double lowHz, double highHz, double amp,
            double panFrom = -0.8, double panTo = 0.8, bool falling = false)
        {
            for (int i = 0; i < count; i++)
            {
                double k = count == 1 ? 0 : (double)i / (count - 1);
                double at = from + (to - from) * k + (rng.NextDouble() - 0.5) * 0.03;
                double hz = falling
                    ? highHz - (highHz - lowHz) * k * (0.7 + 0.3 * rng.NextDouble())
                    : lowHz + (highHz - lowHz) * rng.NextDouble();
                double pan = panFrom + (panTo - panFrom) * (falling ? k : rng.NextDouble());
                Grain(hz, Math.Max(0, at), 0.05 + 0.06 * rng.NextDouble(), amp * (0.5 + 0.5 * rng.NextDouble()), pan);
            }
        }

        private void Grain(double hz, double start, double length, double amp, double pan) =>
            Tone(hz, start, length, amp: amp, attack: 0.002, decay: 5, pan: pan);

        /// <summary>左右に跳ね返るこだま。少しずつこもらせて、遠ざかって聞こえるようにする。</summary>
        public void PingPong(double delay, double feedback, double wet)
        {
            int d = (int)(delay * Rate);
            var eL = new double[Length];
            var eR = new double[Length];
            double lpL = 0, lpR = 0;
            for (int i = d; i < Length; i++)
            {
                double input = (L[i - d] + R[i - d]) * 0.5;
                lpL += (input + feedback * eR[i - d] - lpL) * 0.45;
                lpR += (feedback * eL[i - d] - lpR) * 0.45;
                eL[i] = lpL;
                eR[i] = lpR;
            }
            for (int i = 0; i < Length; i++)
            {
                L[i] += eL[i] * wet;
                R[i] += eR[i] * wet;
            }
        }

        /// <summary>残響（Freeverb 方式: 8つのくし形フィルタ + 4つのオールパス）。左右で長さを少し変えて広がりを出す。</summary>
        public void Reverb(double wet, double room = 0.84, double damp = 0.25)
        {
            int[] combs = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
            int[] allpasses = { 556, 441, 341, 225 };
            var input = new double[Length];
            for (int i = 0; i < Length; i++) input[i] = (L[i] + R[i]) * 0.015;

            double[] Channel(int spread)
            {
                var output = new double[Length];
                foreach (var c in combs)
                {
                    var buf = new double[c + spread];
                    int idx = 0;
                    double filter = 0;
                    for (int i = 0; i < Length; i++)
                    {
                        double y = buf[idx];
                        filter = y * (1 - damp) + filter * damp;
                        buf[idx] = input[i] + filter * room;
                        if (++idx >= buf.Length) idx = 0;
                        output[i] += y;
                    }
                }
                foreach (var a in allpasses)
                {
                    var buf = new double[a + spread];
                    int idx = 0;
                    for (int i = 0; i < Length; i++)
                    {
                        double b = buf[idx];
                        double x = output[i];
                        output[i] = b - x;
                        buf[idx] = x + b * 0.5;
                        if (++idx >= buf.Length) idx = 0;
                    }
                }
                return output;
            }

            var wl = Channel(0);
            var wr = Channel(23);
            for (int i = 0; i < Length; i++)
            {
                L[i] += wl[i] * wet * 3;
                R[i] += wr[i] * wet * 3;
            }
        }
    }

    /// <summary>16bit ステレオの音のデータにする。一番大きいところを揃えてから音量を掛け、最後は静かに消す。</summary>
    private static SoundVoices.Pcm ToPcm(Mix m, double volume)
    {
        int n = m.Length;
        double peak = 1e-9;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Max(Math.Abs(m.L[i]), Math.Abs(m.R[i])));
        // 聞こえ方の大きさに近づけるため、音量は2乗に近い曲線で掛ける（100% でも控えめに）
        double gain = 0.5 * Math.Pow(volume, 1.6) / peak;
        int fadeOut = (int)(0.15 * Rate);

        // 再生中に場所が動かないよう、固定したメモリに置く（Windows の再生がこのデータを直接読む）
        var data = GC.AllocateArray<byte>(n * 4, pinned: true);
        for (int i = 0; i < n; i++)
        {
            double f = i > n - fadeOut ? (double)(n - i) / fadeOut : 1;
            BitConverter.TryWriteBytes(data.AsSpan(i * 4), ToShort(m.L[i] * gain * f));
            BitConverter.TryWriteBytes(data.AsSpan(i * 4 + 2), ToShort(m.R[i] * gain * f));
        }
        return new SoundVoices.Pcm(data, Rate, (double)n / Rate);
    }

    private static short ToShort(double v) => (short)Math.Clamp(v * short.MaxValue, short.MinValue, short.MaxValue);
}
