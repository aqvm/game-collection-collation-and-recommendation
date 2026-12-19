using System.Runtime.InteropServices;
using GameLibrary.Application.Ports;

namespace GameLibrary.Desktop.Design;

internal enum Cue
{
    Click, Tick, LowEdge, HighEdge, Paper, Pin, Reveal, Accept, Finish, Deal, Fuse, Split, Shake, Drop, Menu,
    Library, Tonight, Backlog, Tags, Connections, Duplicates, Settings,
    Pick, Melody, Ensemble, Land, Row, Shimmer, Wind, Spin, Wave, Flip, Notify, Warning, Action, Bloom,
    Banish, Return, Splash, Snap, Organ, Moonlight, Piano, Pizzicato, Strings, Horn, Flute, Bells, Retune, Refuse, Rewind, Key, Empty,
    Start, Hold, Farewell, Loop, Arrival, Connect, Clear, Home, Charts
}

/// <summary>Only the mixer thread touches the Windows device. The UI only queues note requests.</summary>
internal static partial class Sound
{
    internal const int Rate = 48000;
    private const int Frames = 480;
    private const int Blocks = 5;
    private static readonly Lock Gate = new();
    private static readonly Queue<(Cue Kind, int Step)> Pending = new(32);
    private static readonly long[] Last = new long[Enum.GetValues<Cue>().Length];
    private static bool _running;
    private static bool _stopReveal;
    private static bool _clear;
    private static volatile int _volume = AppSettings.Default.Volume;
    private static volatile bool _enabled;
    public static HoverTune Tune { get; private set; }
    public static int Volume => _volume;
    public static bool Enabled => _enabled;

    /// <summary>How many sounds are waiting to play, for tests.</summary>
    internal static int Queued { get { lock (Gate) return Pending.Count; } }

    public static void Configure(AppSettings settings)
    {
        Tune = settings.Tune;
        _volume = Math.Clamp(settings.Volume, 0, 100);
        _enabled = settings.Sound;
        if (Enabled && Volume > 0)
        {
            Instruments.Warm();
            return;
        }
        lock (Gate)
        {
            Pending.Clear();
            _clear = true;
        }
    }

    public static void StopReveal()
    {
        lock (Gate)
        {
            _stopReveal = true;
            for (var i = Pending.Count; i > 0; i--)
            {
                var request = Pending.Dequeue();
                if (request.Kind != Cue.Reveal) Pending.Enqueue(request);
            }
        }
    }

    public static void Play(Cue kind, int step = 0)
    {
        if (!Enabled || Volume == 0 || !OperatingSystem.IsWindows()) return;
        lock (Gate)
        {
            var now = Environment.TickCount64;
            var gap = kind switch
            {
                Cue.Melody or Cue.Ensemble or Cue.Organ or Cue.Moonlight or Cue.Piano or Cue.Pizzicato or Cue.Strings or Cue.Horn or Cue.Flute or Cue.Bells => 0,
                Cue.Shimmer or Cue.Wind => 160,
                Cue.Notify or Cue.Flip or Cue.Bloom => 320,
                Cue.Spin or Cue.Warning => 240,
                Cue.Key => 18,
                Cue.Tick or Cue.Action => 26,
                _ => 42,
            };
            if (now - Last[(int)kind] < gap) return;
            Last[(int)kind] = now;
            if (Pending.Count == 32) Pending.Dequeue();
            Pending.Enqueue((kind, step));
            if (!_running) Start();
        }
    }

    private static void Start()
    {
        _running = true;
        new Thread(Pump) { Name = "Library effects", IsBackground = true }.Start();
    }

    internal sealed class Voice(Cue kind, float[] samples)
    {
        private int _at;
        private int _release = -1;
        public Cue Kind => kind;
        public bool Done => _at >= samples.Length || _release == 0;
        public void Release() => _release = Frames;

        public void Add(Span<float> mix)
        {
            for (var i = 0; i < mix.Length && !Done; i += 2)
            {
                var level = _release < 0 ? 1f : _release-- / (float)Frames;
                mix[i] += samples[_at++] * level;
                mix[i + 1] += samples[_at++] * level;
            }
        }
    }

    private static void Fill(List<Voice> active, Span<short> buffer)
    {
        Span<float> mix = stackalloc float[Frames * 2];
        mix.Clear();
        lock (Gate)
        {
            if (_clear) active.Clear();
            if (_stopReveal)
                foreach (var voice in active)
                    if (voice.Kind == Cue.Reveal) voice.Release();
            _clear = _stopReveal = false;
            while (Pending.TryDequeue(out var request))
            {
                if (active.Count >= 24) active.RemoveAt(0);
                active.Add(new Voice(request.Kind, Instruments.Get(request.Kind, request.Step)));
            }
        }
        foreach (var voice in active) voice.Add(mix);
        active.RemoveAll(v => v.Done);
        var gain = Volume * 0.0075;
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = (short)(short.MaxValue * Math.Tanh(mix[i] * gain));
    }

    // CALLBACK_EVENT wakes the writer when a buffer is returned. Keep silence queued between
    // gestures so a short break in a slider sweep never drains and restarts the device.
    private static unsafe void Pump()
    {
        using var returned = new AutoResetEvent(false);
        var active = new List<Voice>(24);
        nint device = 0;
        var headers = stackalloc Header[Blocks];
        var samples = stackalloc short[Blocks * Frames * 2];
        var prepared = 0;
        var failed = true;
        try
        {
            Instruments.Ready();
            var format = new Format { Tag = 1, Channels = 2, Samples = Rate, Bytes = Rate * 4, Align = 4, Bits = 16 };
            if (waveOutOpen(&device, uint.MaxValue, &format, returned.SafeWaitHandle.DangerousGetHandle(), 0, 0x50000) != 0) return;
            for (; prepared < Blocks; prepared++)
            {
                headers[prepared] = new Header { Data = samples + prepared * Frames * 2, Length = Frames * 4 };
                if (waveOutPrepareHeader(device, headers + prepared, (uint)sizeof(Header)) != 0) return;
            }
            var idle = Environment.TickCount64;
            for (var index = 0; ; index = (index + 1) % Blocks)
            {
                var header = headers + index;
                while ((Volatile.Read(ref header->Flags) & 16) != 0)
                    if (!returned.WaitOne(1500)) return;
                Fill(active, new Span<short>(header->Data, Frames * 2));
                if (active.Count != 0) idle = Environment.TickCount64;
                if (Environment.TickCount64 - idle > 3000) break;
                if (waveOutWrite(device, header, (uint)sizeof(Header)) != 0) return;
            }
            failed = false;
        }
        finally
        {
            if (device != 0)
            {
                _ = waveOutReset(device);
                for (var i = 0; i < prepared; i++) _ = waveOutUnprepareHeader(device, headers + i, (uint)sizeof(Header));
                _ = waveOutClose(device);
            }
            lock (Gate)
            {
                if (failed) Pending.Clear();
                _running = false;
                if (Pending.Count != 0) Start();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format { public ushort Tag, Channels; public uint Samples, Bytes; public ushort Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Header { public short* Data; public uint Length, Recorded; public nuint User; public uint Flags, Loops; public nint Next, Reserved; }

    [LibraryImport("winmm.dll")] private static unsafe partial uint waveOutOpen(nint* device, uint id, Format* format, nint callback, nint instance, uint flags);
    [LibraryImport("winmm.dll")] private static unsafe partial uint waveOutPrepareHeader(nint device, Header* block, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial uint waveOutWrite(nint device, Header* block, uint size);
    [LibraryImport("winmm.dll")] private static unsafe partial uint waveOutUnprepareHeader(nint device, Header* block, uint size);
    [LibraryImport("winmm.dll")] private static partial uint waveOutReset(nint device);
    [LibraryImport("winmm.dll")] private static partial uint waveOutClose(nint device);
}
