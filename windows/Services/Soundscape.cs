using System.IO;
using System.Windows.Media;
using LanMediaController.Models;

namespace LanMediaController.Services;

// Entirely local. The soundscape never enters the LAN announcement or controls another player.
internal sealed class Soundscape : IDisposable
{
    public const string Id = "local:soundscape";
    private readonly MediaPlayer _player = new();
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "LanMediaController", "Audio-v4");
    private readonly Dictionary<int, Task<string>> _files = new();
    private int _opened = -1;
    private bool _disposed;
    public const int Seconds = 96;
    public static readonly string[] Names = { "落日航线", "极光之夜", "晴空海岸" };
    public static readonly string[] Artists = { "海浪与钢琴", "夜雨与弦乐", "微风与风铃" };
    public double Volume { get => _player.Volume; set => _player.Volume = Math.Clamp(value, 0, 1); }
    public int Index { get; private set; }
    public bool Playing { get; private set; }
    public bool Loading { get; private set; }
    private double _pending;
    private int _request;
    public event Action? Changed;
    public event Action<Exception>? Failed;

    public Soundscape()
    {
        _player.MediaOpened += (_, _) =>
        {
            if (_disposed || _opened != Index) return;
            Loading = false;
            _player.Position = TimeSpan.FromSeconds(_pending);
            if (Playing) _player.Play();
            Changed?.Invoke();
        };
        _player.MediaEnded += (_, _) =>
        {
            if (!Playing || _disposed) return;
            _player.Position = TimeSpan.Zero;
            _player.Play();
            Changed?.Invoke();
        };
        _player.MediaFailed += (_, e) => Error(e.ErrorException);
    }

    public PlayerState Current => new()
    {
        SourceId = Id,
        Title = Names[Index],
        AppName = "本地声景",
        Artist = Loading ? "正在准备声音…" : Artists[Index],
        Position = Loading || _opened != Index ? _pending : _player.Position.TotalSeconds,
        Duration = Seconds,
        HasMedia = true,
        IsPlaying = Playing
    };

    public void Select(int index)
    {
        if (Index == index) return;
        Pause();
        Index = index;
        _pending = 0;
        _opened = -1;
        _player.Close();
    }

    public void Pause()
    {
        ++_request;
        Playing = false;
        if (Loading) { _opened = -1; Loading = false; _player.Close(); }
        else if (_opened >= 0) _player.Pause();
    }

    public async Task PlayAsync(double? target = null)
    {
        int request = ++_request;
        if (target.HasValue) _pending = Math.Clamp(target.Value, 0, Seconds - .05);
        Playing = true;
        if (_opened == Index)
        {
            if (Loading) return;
            if (target.HasValue) _player.Position = TimeSpan.FromSeconds(_pending);
            _player.Play();
            Changed?.Invoke();
            return;
        }
        Loading = true;
        Changed?.Invoke();
        try
        {
            int index = Index;
            if (!_files.TryGetValue(index, out var task))
                _files[index] = task = Task.Run(() => CreateTrack(index));
            var path = await task;
            if (_disposed || request != _request) return;
            _opened = index;
            _player.Open(new Uri(path));
        }
        catch (Exception ex) { if (!_disposed && request == _request) Error(ex); }
    }

    private void Error(Exception error)
    {
        if (_disposed) return;
        _files.Remove(Index);
        _opened = -1;
        Playing = Loading = false;
        Changed?.Invoke();
        Failed?.Invoke(error);
    }

    private string CreateTrack(int index)
    {
        Directory.CreateDirectory(_cache);
        string path = Path.Combine(_cache, $"coast-{index}.wav");
        if (File.Exists(path) && new FileInfo(path).Length == 44 + Seconds * Composer.Rate * 4) return path;
        string partial = path + ".partial";
        using (var output = File.Create(partial)) Composer.Write(output, index, Seconds);
        File.Move(partial, path, true);
        return path;
    }

    public void Dispose()
    {
        _disposed = true;
        _player.Close();
    }
}

// Three original 96-second stereo arrangements, synthesised on demand and cached as PCM.
internal static class Composer
{
    public const int Rate = 24000;
    private static readonly int[][] Chords =
    {
        new[] { 38,45,52,54,57,61 }, new[] { 33,40,47,52,56,59 },
        new[] { 35,42,49,50,54,57 }, new[] { 31,38,45,47,50,54 },
        new[] { 38,45,50,54,57,64 }, new[] { 37,45,49,52,57,59 },
        new[] { 35,42,47,50,54,61 }, new[] { 31,38,45,47,52,57 }
    };

    public static void Write(Stream output, int track, int seconds)
    {
        int total = Rate * seconds;
        var left = new float[total];
        var right = new float[total];
        var random = new Random(112 + track);
        void Note(double start, int midi, float gain, double length, double attack, bool bell = false)
        {
            double freq = 440 * Math.Pow(2, (midi - 69) / 12.0);
            double omega = Math.Tau * freq / Rate;
            var pan = (float)(random.NextDouble() * .8 + .1);
            double d = 1, fall = Math.Exp(-5.8 / (length * Rate));
            int samples = (int)(length * Rate);
            int offset = (int)(start * Rate);
            for (int j = 0; j < samples; j++)
            {
                int k = (j + offset) % total;
                double phase = j * omega;
                double value = Math.Sin(phase) + .4 * Math.Sin(phase * 1.002) + .35 * d * Math.Sin(phase * 2.003) + .14 * d * Math.Sin(phase * (bell ? 3.78 : 3.006));
                var env = d * Math.Min(1, j / (attack * Rate)) * Math.Min(1, (samples - j) / 1200.0);
                float v = (float)(value * gain * env);
                left[k] += v * (1.28f - pan * .56f);
                right[k] += v * (.72f + pan * .56f);
                d *= fall;
            }
        }

        for (int bar = 0; bar < seconds / 6; bar++)
        {
            var notes = Chords[bar % 8];
            if (track != 2)
                for (int n = 0; n < 5; n++)
                    Note(bar * 6 + n * .06, notes[n] - (track == 1 ? 5 : 0), track == 1 ? .085f : .048f, 17, 2.1);
            if (track == 0)
            {
                int[] line = { 0, 2, 3, 5, 4, 2, 5, 3 };
                for (int i = 0; i < 8; i++)
                {
                    if (i > 4 && (bar + i) % 3 == 1) continue;
                    Note(bar * 6 + i * .75, notes[line[i]] + (i == 0 ? 0 : 12), i == 0 ? .115f : .063f, 6, .012);
                }
            }
            if (track == 2 || bar % 2 == 0)
                for (int n = 0; n < (track == 2 ? 4 : 1); n++)
                    Note(bar * 6 + n * 1.35 + random.NextDouble() * .52, notes[random.Next(2, 6)] + 24, track == 2 ? .033f : .019f, 5, .008, true);
        }

        // Cross-channel early reflections and diffuse tail.
        foreach (int delay in new[] { 2573, 3961, 5693, 8219 })
            for (int i = delay; i < total; i++)
            {
                left[i] += right[i - delay] * .215f;
                right[i] += left[i - delay] * .215f;
            }
        using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, true);
        writer.Write("RIFF"u8); writer.Write(total * 4 + 36); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)1); writer.Write((short)2); writer.Write(Rate); writer.Write(Rate * 4);
        writer.Write((short)4); writer.Write((short)16); writer.Write("data"u8); writer.Write(total * 4);
        double lp = 0, rp = 0, lb = 0, rb = 0;
        for (int i = 0; i < total; i++)
        {
            double t = i / (double)Rate;
            double swell = .55 + .27 * Math.Sin(t * .89) + .18 * Math.Sin(t * 1.61);
            double amplitude = track == 1 ? .088 : track == 2 ? .047 : .055 + swell * swell * .28;
            double cutoff = track == 1 ? .25 : .04 + .14 * swell;
            lp += cutoff * (random.NextDouble() * 2 - 1 - lp);
            rp += cutoff * (random.NextDouble() * 2 - 1 - rp);
            lb += .012 * (lp - lb);
            rb += .012 * (rp - rb);
            double fade = Math.Min(1, Math.Min(t, seconds - t) * 1.5);
            short Sample(double v) => (short)(Math.Tanh(v * 1.22) * fade * 27400);
            writer.Write(Sample(left[i] + amplitude * (lp + lb)));
            writer.Write(Sample(right[i] + amplitude * (rp + rb)));
        }
    }
}
