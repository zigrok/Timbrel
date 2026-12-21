using System.Text.Json;
using System.Runtime.InteropServices;

namespace Timbrel;

/// <summary>Single-owner, pull-based score. The caller owns both input streams.
/// Render complete stereo frames on one thread. Pause by suspending pulls.</summary>
public sealed partial class AdaptiveScore
{
    private sealed record Layer(string Name, int Control, float Min, float Max, float Left, float Right, int Channels);
    private sealed record Section(string Name, long Start, long Length, int Quantum, float[] Gains, int Accent);
    private readonly Stream pcm;
    private readonly Layer[] layers;
    private readonly Section[] sections;
    private readonly string[] controls;
    private readonly float[] values, gains;
    private readonly short[] current, outgoing;
    private readonly int fade, width;
    private readonly float slew;
    private readonly ReleaseMixer? release;
    private long anticipate = long.MaxValue;
    private int active, requested, previous, remaining;
    private long position, prior, due, entered;
    public int SampleRate { get; }
    public int FramesPerBeat { get; }
    public int BeatsPerBar { get; }
    public double Bpm => SampleRate * 60d / FramesPerBeat;
    public long Frame { get; private set; }
    public string Marker => sections[active].Name;
    public long SectionFrame => position;
    public int LayerCount => layers.Length;

    /// <summary>Load a mono v1 or mixed mono/stereo v2 manifest and seekable, frame-interleaved signed 16-bit LE lanes.</summary>
    public AdaptiveScore(Stream manifest, Stream samples)
    {
        if (!BitConverter.IsLittleEndian || !samples.CanSeek || !samples.CanRead)
            throw new NotSupportedException("A seekable PCM source and little-endian host are required");
        pcm = samples;
        using var doc = JsonDocument.Parse(manifest);
        var root = doc.RootElement;
        static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid score bank");
        }
        static string Name(JsonElement e) => e.GetProperty("name").GetString() ?? "";
        int version = root.GetProperty("version").GetInt32();
        Require(version is 1 or 2);
        SampleRate = root.GetProperty("rate").GetInt32();
        FramesPerBeat = root.GetProperty("framesPerBeat").GetInt32();
        BeatsPerBar = root.GetProperty("meter").GetInt32();
        fade = root.GetProperty("fadeFrames").GetInt32();
        Require(SampleRate is >= 8000 and <= 48000 && BeatsPerBar is >= 1 and <= 16 &&
            FramesPerBeat >= SampleRate / 5 && FramesPerBeat <= SampleRate * 3 && fade >= 1 && fade <= FramesPerBeat);
        var lanes = root.GetProperty("layers");
        Require(lanes.GetArrayLength() is >= 1 and <= 16);
        controls = lanes.EnumerateArray().Select(l => l.GetProperty("control").GetString() ?? "").Distinct().ToArray();
        values = new float[controls.Length];
        layers = lanes.EnumerateArray().Select(l =>
        {
            float pan = l.GetProperty("pan").GetSingle();
            float min = l.GetProperty("min").GetSingle(), max = l.GetProperty("max").GetSingle();
            int control = Array.IndexOf(controls, l.GetProperty("control").GetString());
            Require(control >= 0 && controls[control].Length > 0 && min is >= 0 and <= 1 &&
                max is >= 0 and <= 1 && pan is >= -1 and <= 1 && Name(l).Length > 0);
            int channels = l.TryGetProperty("channels", out var layout) ? layout.GetInt32() : version == 1 ? 1 : 0;
            Require(channels >= 1 && channels <= version);
            return new Layer(Name(l), control, min, max, Math.Min(1, 1 - pan), Math.Min(1, 1 + pan), channels);
        }).ToArray();
        Require(layers.Select(l => l.Name).Distinct().Count() == layers.Length);
        width = layers.Sum(l => l.Channels);
        int stride = width * 2;
        long frames = pcm.Length / stride;
        Require(pcm.Length % stride == 0 && frames == root.GetProperty("frames").GetInt64());
        var list = root.GetProperty("sections");
        Require(list.GetArrayLength() is >= 1 and <= 256);
        sections = list.EnumerateArray().Select(s =>
        {
            long start = (long)s.GetProperty("start").GetInt32() * FramesPerBeat;
            long length = (long)s.GetProperty("beats").GetInt32() * FramesPerBeat;
            int quantum = s.GetProperty("quantize").GetInt32();
            int accent = s.GetProperty("accent").GetInt32();
            var mix = s.GetProperty("gains").EnumerateArray().Select(x => x.GetSingle()).ToArray();
            Require(start >= 0 && length > 0 && start + length <= frames && Name(s).Length > 0 &&
                (quantum == 1 || quantum == BeatsPerBar) && accent >= -1 && accent < layers.Length &&
                mix.Length == layers.Length && mix.All(x => x is >= 0 and <= 1));
            return new Section(Name(s), start, length, quantum, mix, accent);
        }).ToArray();
        Require(sections.Select(s => s.Name).Distinct().Count() == sections.Length);
        gains = new float[layers.Length];
        current = new short[1024 * width];
        outgoing = new short[current.Length];
        slew = 1 - MathF.Exp(-1f / (.06f * SampleRate));
        if (root.TryGetProperty("release", out var profile))
            release = new ReleaseMixer(this, profile);
        Reset();
    }

    public void Reset()
    {
        Frame = entered = position = prior = due = 0;
        previous = active = requested = remaining = 0;
        release?.Reset();
        anticipate = long.MaxValue;
        Array.Clear(values);
        Array.Clear(gains);
    }

    public void Set(string parameter, float value)
    {
        int i = Array.IndexOf(controls, parameter);
        if (i < 0 || !float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(parameter));
        values[i] = Math.Clamp(value, 0, 1);
    }

    /// <summary>Last request wins until the next eligible beat or bar. Repeating a request does not defer it.</summary>
    public void Request(string marker)
    {
        if (sections[requested].Name == marker) return;
        for (int i = 0; i < sections.Length; i++)
        {
            if (sections[i].Name != marker) continue;
            requested = i;
            int grid = sections[i].Quantum * FramesPerBeat;
            due = (Frame + grid - 1) / grid * grid;
            return;
        }
        throw new ArgumentException("Unknown marker", nameof(marker));
    }

    /// <summary>Optional absolute beat of the next known change. Only shapes the exit,
    /// never changes the requested marker. Pass null to cancel the hint.</summary>
    public void Anticipate(long? beat)
    {
        if (beat < 0) throw new ArgumentOutOfRangeException(nameof(beat));
        anticipate = beat.HasValue ? checked(beat.Value * FramesPerBeat) : long.MaxValue;
    }

    private void Read(short[] block, long start, int count)
    {
        long offset = start * width * 2;
        if (pcm.Position != offset) pcm.Position = offset;
        pcm.ReadExactly(MemoryMarshal.AsBytes(block.AsSpan(0, count * width)));
    }

    public void Render(Span<short> stereo)
    {
        if (stereo.Length % 2 != 0) throw new ArgumentException("Incomplete frame");
        while (!stereo.IsEmpty)
        {
            if (active != requested && Frame == due)
            {
                previous = active;
                prior = position;
                active = requested;
                entered = Frame;
                position = 0;
                remaining = Frame == 0 || release != null ? 0 : fade;
                release?.Enter();
            }
            var section = sections[active];
            var old = sections[previous];
            int n = (int)Math.Min(Math.Min(1024, stereo.Length / 2), section.Length - position);
            if (active != requested) n = (int)Math.Min(n, due - Frame);
            if (remaining > 0)
            {
                n = (int)Math.Min(Math.Min(n, remaining), old.Length - prior);
                Read(outgoing, old.Start + prior, n);
            }
            Read(current, section.Start + position, n);
            if (release != null)
            {
                release.Mix(this, stereo, n);
            }
            else for (int j = 0, k = 0; j < n; j++)
            {
                float left = 0, right = 0;
                float blend = (float)remaining / fade;
                for (int i = 0; i < layers.Length; i++)
                {
                    var lane = layers[i];
                    float target = lane.Min + (lane.Max - lane.Min) * values[lane.Control];
                    gains[i] += (target - gains[i]) * slew;
                    float gain = i == section.Accent && Frame + j - entered >= FramesPerBeat ? 0 : section.Gains[i];
                    int side = k + lane.Channels - 1;
                    float a = current[k] * gain, b = current[side] * gain;
                    if (remaining > 0)
                    {
                        float before = i == old.Accent ? 0 : old.Gains[i];
                        a += (outgoing[k] * before - a) * blend;
                        b += (outgoing[side] * before - b) * blend;
                    }
                    left += a * gains[i] * lane.Left;
                    right += b * gains[i] * lane.Right;
                    k += lane.Channels;
                }
                stereo[j * 2] = (short)Math.Clamp(left, -32768, 32767);
                stereo[j * 2 + 1] = (short)Math.Clamp(right, -32768, 32767);
                if (remaining > 0) remaining--;
            }
            Frame += n;
            position = (position + n) % section.Length;
            prior = (prior + n) % old.Length;
            stereo = stereo[(2 * n)..];
        }
    }
}
