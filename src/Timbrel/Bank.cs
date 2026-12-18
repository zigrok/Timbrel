using System.Text.Json;

namespace Timbrel;

/// <summary>Validated immutable event definitions. Parse once on the loading path.</summary>
public sealed class Bank
{
    private readonly Dictionary<string, Layer[]> events = new(StringComparer.Ordinal);

    public static Bank Load(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("Unsupported bank version");
        var bank = new Bank();
        foreach (var item in doc.RootElement.GetProperty("events").EnumerateObject())
        {
            var layers = item.Value.EnumerateArray().Select(layer => new Layer(
                Name(layer, "clip"), Name(layer, "gainFrom"), Curve(layer, "gain", 0),
                Name(layer, "pitchFrom"), Curve(layer, "pitch", -1))).ToArray();
            if (layers.Length == 0 || !bank.events.TryAdd(item.Name, layers))
                throw new InvalidDataException("Empty or duplicate event: " + item.Name);
        }
        if (bank.events.Count == 0) throw new InvalidDataException("No events");
        return bank;
    }

    private static string Name(JsonElement layer, string key) =>
        layer.GetProperty(key).GetString() is { Length: > 0 } name
            && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? name : throw new InvalidDataException("Invalid " + key);

    private static float[] Curve(JsonElement layer, string key, float min)
    {
        var points = layer.GetProperty(key).EnumerateArray().Select(p => p.GetSingle()).ToArray();
        if (points.Length < 4 || points.Length % 2 != 0 || points[0] != 0 || points[^2] != 1)
            throw new InvalidDataException("Expected x,y pairs spanning 0..1");
        for (int i = 0; i < points.Length; i += 2)
            if ((i > 0 && points[i] <= points[i - 2]) || !float.IsFinite(points[i]) ||
                !float.IsFinite(points[i + 1]) || points[i + 1] < min || points[i + 1] > 1)
                throw new InvalidDataException("Invalid curve point");
        return points;
    }

    public EventInstance Create(string name) => new(events[name]);
}

internal sealed record Layer(string Clip, string GainFrom, float[] Gain, string PitchFrom, float[] Pitch);

/// <summary>Linear amplitude and pitch offset in octaves for an output voice.</summary>
public readonly record struct Voice(string Clip, float Gain, float Pitch);

/// <summary>One isolated set of parameters per emitter. Zero allocation after construction.</summary>
public sealed class EventInstance
{
    private readonly Layer[] layers;
    private readonly Voice[] voices;
    private readonly Dictionary<string, float> parameters = new(StringComparer.Ordinal);

    internal EventInstance(Layer[] definitions)
    {
        layers = definitions;
        voices = new Voice[layers.Length];
        foreach (var layer in layers)
        {
            parameters[layer.GainFrom] = 0;
            parameters[layer.PitchFrom] = 0;
        }
        Advance(0, false);
    }

    public void Set(string parameter, float value)
    {
        if (!parameters.ContainsKey(parameter)) throw new KeyNotFoundException(parameter);
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        parameters[parameter] = Math.Clamp(value, 0, 1);
    }

    public ReadOnlySpan<Voice> Voices => voices;

    /// <summary>Advance by elapsed seconds. Zero smoothing snaps to the requested gain.</summary>
    public void Advance(float seconds, bool active = true, float smoothing = 0)
    {
        if (!float.IsFinite(seconds) || seconds < 0 || !float.IsFinite(smoothing) || smoothing < 0)
            throw new ArgumentOutOfRangeException();
        var amount = smoothing == 0 ? 1 : 1 - MathF.Exp(-seconds / smoothing);
        for (int i = 0; i < layers.Length; i++)
        {
            var l = layers[i];
            float target = active ? Evaluate(l.Gain, parameters[l.GainFrom]) : 0;
            float gain = voices[i].Gain + (target - voices[i].Gain) * amount;
            voices[i] = new(l.Clip, gain, Evaluate(l.Pitch, parameters[l.PitchFrom]));
        }
    }

    private static float Evaluate(float[] curve, float x)
    {
        int i = 2;
        while (x > curve[i]) i += 2;
        var f = (x - curve[i-2]) / (curve[i] - curve[i-2]);
        return curve[i-1] + f * (curve[i+1] - curve[i-1]);
    }
}

/// <summary>Bounded round-robin voice slots and seeded choices with no immediate repeats.</summary>
public sealed class VoicePool
{
    private readonly Random random;
    private readonly int slots;
    private int previous = -1, next;

    public VoicePool(int capacity, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        slots = capacity;
        random = new Random(seed);
    }

    public (int Slot, int Variation) Acquire(int choices)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(choices);
        int slot = next;
        next = (next + 1) % slots;
        int index = random.Next(choices > 1 && previous >= 0 && previous < choices ? choices - 1 : choices);
        if (choices > 1 && index >= previous && previous >= 0) index++;
        previous = index;
        return (slot, index);
    }
}
