using GameLibrary.Application.Ports;

namespace GameLibrary.Desktop.Design;

/// <summary>Render the whole sound set once, away from input and audio deadlines.</summary>
internal static class Instruments
{
    private static readonly int[] Scale = [0, 2, 4, 7, 9, 12, 14, 16, 19, 21, 24];
    private static readonly int[] Round = [0, 7, 12, 7, 0, 7, 12];
    private static readonly int[] Major = [0, 4, 7, 12, 16];
    private static readonly Lazy<Task<Dictionary<(Cue, int), float[]>>> Bank = new(() => Task.Run(Build));
    public static void Warm() => _ = Bank.Value;
    public static void Ready() => Bank.Value.GetAwaiter().GetResult();

    internal static bool Pitched(Cue cue) => cue is Cue.Organ or Cue.Strings or Cue.Piano or Cue.Pizzicato or Cue.Horn or Cue.Flute or Cue.Bells;

    public static float[] Get(Cue kind, int step = 0) => Bank.Value.GetAwaiter().GetResult()[(kind, kind switch
    {
        Cue.Action => Math.Clamp(step, 0, ActionScore.Notes.Length - 1),
        Cue.Melody or Cue.Ensemble => Math.Clamp(step, 0, Canon.Length - 1),
        Cue.Tick => Math.Clamp(step, 0, 10),
        Cue.Retune => Math.Clamp(step, 0, 1),
        Cue.Key => step >= 5 ? 5 : Random.Shared.Next(5),
        Cue.Click or Cue.Drop => Random.Shared.Next(4),
        Cue.Moonlight => Math.Clamp(step, 0, Songbook.Find(HoverTune.ClairDeLune).Length - 1),
        _ => Pitched(kind) ? step : 0,
    })];

    private static Dictionary<(Cue, int), float[]> Build()
    {
        var clips = new Dictionary<(Cue, int), float[]>();
        foreach (var cue in Enum.GetValues<Cue>())
        {
            if (Pitched(cue))
            {
                var pitches = Songbook.Songs.Where(song => song.Voice == cue).SelectMany(song => song.Notes);
                foreach (var pitch in pitches.Distinct()) clips.Add((cue, pitch), Render(cue, pitch));
                continue;
            }
            var count = cue switch
            {
                Cue.Action => ActionScore.Notes.Length,
                Cue.Melody or Cue.Ensemble => Canon.Length,
                Cue.Tick => Scale.Length,
                Cue.Click or Cue.Drop => 4,
                Cue.Retune => 2,
                Cue.Key => 6,
                Cue.Moonlight => Songbook.Find(HoverTune.ClairDeLune).Length,
                _ => 1,
            };
            for (var i = 0; i < count; i++) clips.Add((cue, i), Render(cue, i));
        }
        return clips;
    }

    private static float[] Render(Cue kind, int step)
    {
        const int rate = Sound.Rate;
        var musical = Pitched(kind) || kind is Cue.Melody or Cue.Ensemble or Cue.Moonlight;
        var mono = new double[musical ? rate / 2 : kind == Cue.Action ? rate / 3 : rate * 2];
        var length = 0;
        var random = new Random(179 + (int)kind * 31 + step);

        // A short mallet attack followed by a resonant body and faster-decaying glass overtones.
        void Strike(double key, double start, double sustain, double gain, double bend = 0)
        {
            var frequency = 293.665 * Math.Pow(2, key / 12);
            var offset = (int)(start * rate);
            var frames = Math.Min(mono.Length - offset, (int)(sustain * rate));
            length = Math.Max(length, offset + frames);
            var phase = 0d;
            for (var i = 0; i < frames; i++)
            {
                var age = i / (double)rate;
                phase += Math.Tau * frequency * (1 + bend * Math.Exp(-age * 52)) / rate;
                var decay = Math.Exp(-6.8 * i / frames);
                var envelope = (1 - Math.Exp(-age * 950)) * decay;
                var body = Math.Sin(phase) + 0.16 * Math.Sin(phase * 1.003);
                var glass = 0.27 * Math.Sin(phase * 2.01) + 0.14 * Math.Sin(phase * 3.97);
                mono[offset + i] += gain * envelope * (body + decay * glass);
            }
        }

        void Brush(double start, double duration, double level)
        {
            var offset = (int)(start * rate);
            var frames = (int)(duration * rate);
            length = Math.Max(length, offset + frames);
            double low = 0, high = 0;
            for (var i = 0; i < frames; i++)
            {
                var n = random.NextDouble() * 2 - 1;
                low += 0.06 * (n - low);
                high += 0.38 * (n - high);
                var arc = Math.Sin(Math.PI * i / frames);
                mono[offset + i] += level * arc * arc * (high - low);
            }
        }

        // Integrate pitch for a continuous slide. The ends fade to zero, even on very short gestures.
        void Glide(double from, double to, double start, double duration, double gain)
        {
            var offset = (int)(start * rate);
            var frames = (int)(duration * rate);
            length = Math.Max(length, offset + frames);
            var phase = 0d;
            for (var i = 0; i < frames; i++)
            {
                var t = (double)i / frames;
                var key = from + (to - from) * t * (2 - t);
                phase += Math.Tau * 293.665 * Math.Pow(2, key / 12) / rate;
                mono[offset + i] += gain * Math.Sin(Math.PI * t) * (Math.Sin(phase) + 0.13 * Math.Sin(2 * phase));
            }
        }

        switch (kind)
        {
            case Cue.Bells:
                Strike(step, 0, 0.48, 0.29);
                Strike(step + 12.08, 0.002, 0.32, 0.11);
                Strike(step + 19, 0.003, 0.14, 0.07);
                break;
            case Cue.Horn:
            case Cue.Flute:
                var horn = kind == Cue.Horn;
                var frequency = 293.665 * Math.Pow(2, step / 12d);
                length = (int)(rate * (horn ? 0.48 : 0.38));
                for (var i = 0; i < length; i++)
                {
                    var t = i / (double)rate;
                    var phase = Math.Tau * frequency * t + 0.12 * Math.Sin(32 * t);
                    var attack = 1 - Math.Exp(-t * (horn ? 63 : 108));
                    var tone = horn
                        ? Math.Sin(phase) + 0.46 * Math.Sin(2 * phase) + 0.23 * attack * Math.Sin(3 * phase) + 0.29 * Math.Sin(phase / 2)
                        : Math.Sin(phase) + 0.09 * Math.Sin(2.001 * phase);
                    mono[i] = (horn ? 0.24 : 0.26) * tone * attack * Math.Exp(-5 * t) * Math.Min(1, (length - i) / 4300d);
                }
                break;
            case Cue.Organ:
            case Cue.Strings:
                var organ = kind == Cue.Organ;
                var hz = 293.665 * Math.Pow(2, step / 12d);
                length = (int)(rate * (organ ? 0.42 : 0.235));
                for (var i = 0; i < length; i++)
                {
                    var t = i / (double)rate;
                    var phase = Math.Tau * hz * t;
                    var tone = organ
                        ? Math.Sin(phase) + 0.55 * Math.Sin(phase / 2) + 0.4 * Math.Sin(2 * phase) + 0.23 * Math.Sin(3 * phase) + 0.11 * Math.Sin(4 * phase)
                        : Math.Sin(phase + 0.1 * Math.Sin(32 * t)) + 0.38 * Math.Sin(2.004 * phase) + 0.18 * Math.Sin(3 * phase);
                    var env = (1 - Math.Exp(-t * 240)) * Math.Exp(-t * (organ ? 4 : 9)) * Math.Min(1, (length - i) / 3600d);
                    mono[i] = 0.19 * env * tone;
                }
                break;
            case Cue.Moonlight:
                var moon = Songbook.Find(HoverTune.ClairDeLune).Notes[step];
                Strike(moon, 0, 0.49, 0.28);
                Strike(moon - (step is 0 or 1 or 7 or 13 ? 3 : 4), 0.014, 0.46, 0.16);
                Strike(moon - 12, 0.026, 0.43, 0.12);
                break;
            case Cue.Piano:
                Strike(step, 0, 0.44, 0.36);
                Strike(step - 12, 0.003, 0.28, 0.105);
                break;
            case Cue.Pizzicato:
                Strike(step, 0, 0.21, 0.43, 0.05);
                Strike(step - 12, 0.004, 0.29, 0.27);
                break;
            case Cue.Banish:
                Glide(-1, -28, 0, 0.75, 0.23);
                Strike(-12, 0, 1.18, 0.59);
                Strike(-5, 0.025, 1.09, 0.34);
                Brush(0.21, 0.65, 0.14);
                Strike(-19, 0.62, 0.93, 0.69, 0.37);
                break;
            case Cue.Return:
                Glide(-19, 7, 0, 0.61, 0.15);
                for (var i = 0; i < 4; i++) Strike(Scale[i + 2], 0.27 + i * 0.085, 0.85, 0.42);
                break;
            case Cue.Splash:
                for (var i = 0; i < 5; i++) Glide(i - 10, 8 + i * 3, i * 0.023, 0.048, 0.13);
                break;
            case Cue.Snap:
                Strike(10, 0, 0.034, 0.36, 0.54);
                Strike(-5, 0.014, 0.056, 0.36);
                break;
            case Cue.Action:
                var (_, root, answer, delay) = ActionScore.Notes[step];
                Strike(root, 0, 0.135, 0.42);
                Strike(answer, delay / 1000d, 0.24, 0.32);
                break;
            case Cue.Pick:
                Strike(12, 0, 0.105, 0.58);
                Strike(19, 0.008, 0.14, 0.29);
                break;
            case Cue.Melody:
            case Cue.Ensemble:
                var note = Canon.Lead(step);
                Strike(note, 0, 0.33, 0.27);
                if (kind == Cue.Ensemble)
                {
                    // A rubbery pizzicato bass, then a miniature glass violin joins one ground later.
                    Strike(Canon.Bass(step), 0, 0.40, 0.33, 0.24);
                    Strike(note + 12, 0.009, 0.16, 0.083, -0.14);
                    if (Canon.Echo(step) is { } echo)
                        Strike(echo, 0.029, 0.42, 0.14);
                }
                break;
            case Cue.Land:
                Strike(-5, 0, 0.28, 0.52);
                Strike(7, 0.009, 0.43, 0.45);
                Strike(16, 0.032, 0.54, 0.26);
                break;
            case Cue.Row:
                Strike(2, 0, 0.16, 0.47);
                Strike(9, 0.022, 0.27, 0.43);
                Strike(21, 0.05, 0.37, 0.25);
                break;
            case Cue.Library:
                for (var i = 0; i < 4; i++) Strike(Scale[i] - 5, i * 0.041, 0.36, 0.48, -0.08);
                Strike(14, 0.17, 0.56, 0.26);
                break;
            case Cue.Tonight:
                Glide(-12, -5, 0, 0.45, 0.11);
                Strike(7, 0, 1.1, 0.43);
                Strike(16, 0.085, 0.92, 0.31);
                Strike(21, 0.205, 1.17, 0.29);
                break;
            case Cue.Tags:
                // Two interleaved halves of a deck, accelerating into a squared-up stack.
                for (var i = 0; i < 18; i++)
                {
                    var at = i * (0.023 - i * 0.0005);
                    Brush(at, 0.014, 0.46);
                    Strike((i % 2 == 0 ? 3 : 10) + i * 0.39, at, 0.032, 0.37, -0.17);
                }
                Strike(-7, 0.272, 0.22, 0.62);
                Strike(5, 0.28, 0.12, 0.35);
                break;
            case Cue.Connections:
                Glide(-12, 16, 0, 0.43, 0.28);
                Glide(-5, 16, 0, 0.42, 0.11);
                Strike(19, 0.475, 0.36, 0.55);
                break;
            case Cue.Duplicates:
                Strike(9, 0, 0.54, 0.49);
                Strike(-3, 0.175, 0.32, 0.61, 0.22);
                break;
            case Cue.Backlog:
                Strike(-12, 0, 0.26, 0.67);
                Brush(0.018, 0.34, 0.18);
                for (var i = 0; i < 8; i++)
                    Strike(3 - i * 1.5, 0.016 + i * i * 0.006, 0.078, 0.36, 0.17);
                Strike(-17, 0.376, 0.34, 0.74);
                break;
            case Cue.Home:
                // A door opened onto a warm room: a low note, then a chord settling over it.
                Strike(-10, 0, 0.5, 0.55);
                Strike(2, 0.09, 0.62, 0.4);
                Strike(9, 0.13, 0.7, 0.3);
                break;
            case Cue.Charts:
                // Four bars rising, each a little taller, and the tallest left ringing.
                for (var i = 0; i < 4; i++) Strike(-5 + i * 5, i * 0.085, 0.09 + i * 0.03, 0.46);
                Strike(14, 0.34, 0.48, 0.5);
                break;
            case Cue.Settings:
                for (var i = 0; i < 4; i++) Strike(7 + i * 3, 0.035 * i, 0.073, 0.43);
                Strike(0, 0.17, 0.32, 0.53);
                break;
            case Cue.Bloom:
                Strike(-10, 0, 0.23, 0.135, 0.7);
                for (var i = 0; i < 4; i++) Strike(Scale[i + 5], 0.03 + i * 0.025, 0.4, 0.041);
                break;
            case Cue.Notify: Strike(16, 0, 0.28, 0.18); break;
            case Cue.Warning: Strike(3, 0, 0.32, 0.41); Strike(-4, 0.11, 0.45, 0.43); break;
            case Cue.Shimmer: Strike(19, 0, 0.62, 0.045); Strike(26, 0.13, 0.51, 0.038); break;
            case Cue.Wind: Glide(-15, -7, 0, 0.13, 0.09); break;
            case Cue.Spin: Glide(-7, 9, 0, 0.16, 0.16); Glide(9, -7, 0.13, 0.16, 0.12); break;
            case Cue.Wave:
                for (var i = 0; i < 5; i++) Strike(Scale[i], i * 0.034, 0.18, 0.22);
                break;
            case Cue.Flip: Glide(12, 4, 0, 0.17, 0.08); Strike(16, 0.18, 0.25, 0.1); break;
            case Cue.Click:
                Strike(5 + step * 0.5, 0, 0.11, 0.52, 0.7);
                Strike(-10, 0.003, 0.08, 0.4);
                break;
            case Cue.Drop: Strike(Scale[step], 0, 0.27, 0.34, -0.62); break;
            case Cue.Tick: Strike(Scale[step], 0, 0.165, 0.38); break;
            case Cue.LowEdge:
                Strike(-5, 0, 0.25, 0.62, 0.26);
                Strike(-12, 0.038, 0.42, 0.8);
                break;
            case Cue.HighEdge:
                Strike(19, 0, 0.23, 0.48);
                Strike(24, 0.033, 0.45, 0.52);
                break;
            case Cue.Menu: Strike(4, 0, 0.18, 0.44); Strike(9, 0.032, 0.24, 0.32); break;
            case Cue.Pin: Strike(-16, 0, 0.25, 1, 1.6); Strike(7, 0.024, 0.24, 0.51); Brush(0, 0.02, 0.44); break;
            case Cue.Paper: Brush(0, 0.135, 0.33); Brush(0.052, 0.14, 0.2); break;
            case Cue.Shake: Brush(0, 0.084, 0.31); Strike(19, 0, 0.2, 0.3); Strike(24, 0.04, 0.24, 0.25); break;
            case Cue.Deal:
                for (var i = 0; i < 9; i++) Brush(0.032 * i, 0.05, 0.46);
                Strike(7, 0.31, 0.26, 0.48);
                break;
            case Cue.Reveal:
                for (var i = 0; i < 6; i++) Strike(Scale[i] - 5, i * 0.16, 0.91, 0.43 + i * 0.045);
                break;
            case Cue.Accept:
            case Cue.Finish:
                var flourish = kind == Cue.Finish;
                Strike(-12, 0, 1.25, 0.64);
                for (var i = 0; i < (flourish ? 6 : 4); i++)
                    Strike(Scale[i + 2], (flourish ? 0.092 : 0.045) * i, 0.94, 0.44);
                if (flourish) Strike(12, 0.46, 1.28, 0.52);
                break;
            // Press start: a quick run up a bright scale, each note bent up into place.
            case Cue.Start:
                for (var i = 0; i < 4; i++) Strike(Scale[i * 2] + 7, i * 0.055, 0.5, 0.36, 0.25);
                Glide(-5, 19, 0, 0.22, 0.07);
                break;
            // Paused: two soft notes, the second left hanging.
            case Cue.Hold:
                Strike(7, 0, 0.35, 0.34);
                Strike(12, 0.16, 1.3, 0.3);
                break;
            // Set aside: a kind goodbye, three notes falling gently in minor.
            case Cue.Farewell:
                Strike(7, 0, 0.7, 0.3);
                Strike(3, 0.2, 0.8, 0.3);
                Strike(0, 0.42, 1.2, 0.34);
                Strike(-12, 0.42, 1.2, 0.2);
                break;
            // Endless: a little figure that goes round and could go on.
            case Cue.Loop:
                for (var i = 0; i < Round.Length; i++)
                    Strike(Round[i] + 4, i * 0.09, 0.36, 0.26 - i * 0.015);
                break;
            // Arrival: a rising rush of paper, then a full chord as it all lands.
            case Cue.Arrival:
                Brush(0, 0.9, 0.22);
                Glide(-12, 12, 0, 0.9, 0.06);
                Strike(-12, 0.95, 1.0, 0.6);
                foreach (var chord in Major) Strike(chord, 0.95 + chord * 0.004, 0.9, 0.3);
                break;
            // Connected: a low and a high note snapping together.
            case Cue.Connect:
                Strike(-5, 0, 0.3, 0.42, 0.3);
                Strike(14, 0.06, 0.4, 0.36, -0.2);
                Strike(19, 0.13, 0.6, 0.32);
                break;
            // All clear: a sparkle running upward and settling on a bright fifth.
            case Cue.Clear:
                for (var i = 0; i < 6; i++) Strike(Scale[i + 3] + 2, i * 0.04, 0.4, 0.22);
                Strike(14, 0.3, 0.9, 0.3);
                Strike(21, 0.3, 0.9, 0.22);
                break;
            // A soft key: a tick of felt and a faint high note, a little different each time. Erasing is lower.
            case Cue.Key:
                Brush(0, 0.014, step == 5 ? 0.16 : 0.2);
                Strike(step == 5 ? 7 : 19 + Scale[step % 5] / 2.0, 0.002, 0.05, 0.09, 0.2);
                break;
            // A hollow knock on an empty box.
            case Cue.Empty:
                Strike(-17, 0, 0.3, 0.4, -0.12);
                Strike(-10, 0.07, 0.22, 0.2, -0.12);
                break;
            // Shaking its head: two low notes, the second lower, each scooped up from below.
            case Cue.Refuse:
                Brush(0, 0.04, 0.22);
                Strike(-2, 0, 0.15, 0.46, -0.18);
                Strike(-7, 0.13, 0.26, 0.5, -0.18);
                break;
            // Tape wound back: a falling whirr with chattering reels, then the clunk of arriving.
            case Cue.Rewind:
                Glide(16, -9, 0, 0.34, 0.11);
                for (var i = 0; i < 9; i++) Brush(i * 0.034, 0.018, 0.3 * (1 - i / 10.0));
                Strike(-12, 0.32, 0.32, 0.5, 0.4);
                Strike(7, 0.33, 0.22, 0.22);
                break;
            // A dial turned through the stations, then a suspended chord that settles: the meaning lands.
            case Cue.Retune when step == 0:
                Glide(-14, 10, 0, 0.42, 0.14);
                Glide(-7, 17, 0.05, 0.38, 0.07);
                Brush(0, 0.3, 0.18);
                break;
            case Cue.Retune:
                Strike(-12, 0, 1.3, 0.55);
                Strike(0, 0, 0.5, 0.32);
                Strike(5, 0.01, 0.34, 0.3);
                Strike(7, 0.02, 0.9, 0.3);
                Strike(4, 0.2, 1.0, 0.4);
                Strike(12, 0.24, 1.0, 0.34);
                Strike(16, 0.3, 0.9, 0.2);
                break;
            case Cue.Fuse:
            case Cue.Split:
                for (var i = 0; i < 3; i++) Strike(Scale[kind == Cue.Fuse ? i * 2 : 4 - i * 2], i * 0.072, 0.54, 0.57);
                break;
        }

        // Wide early reflections with an identical direct signal in both channels.
        var stereo = new float[2 * (length + 3200)];
        for (var i = 0; i < length; i++)
        {
            var sample = (float)(mono[i] * Math.Min(1, (length - i) / 480d));
            stereo[2 * i] += sample;
            stereo[2 * i + 1] += sample;
            stereo[2 * (i + 811)] += sample * 0.13f;
            stereo[2 * (i + 1217) + 1] += sample * 0.13f;
            stereo[2 * (i + 2579)] += sample * 0.06f;
            stereo[2 * (i + 2939) + 1] += sample * 0.06f;
        }
        return stereo;
    }
}
