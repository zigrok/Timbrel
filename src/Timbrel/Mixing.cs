namespace Timbrel;

/// <summary>Reusable linear level and mute state. A default snapshot is silent.</summary>
public readonly record struct BusSnapshot(float Gain, bool Muted = false);

/// <summary>Host-controlled group gain. Apply once per frame, then reuse Gain for each voice.</summary>
public sealed class MixBus
{
    public BusSnapshot Target { get; private set; } = new(1);
    public float Gain { get; private set; } = 1;

    public void Recall(BusSnapshot state, float fadeSeconds = 0)
    {
        if (!float.IsFinite(state.Gain) || state.Gain is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(state));
        if (!float.IsFinite(fadeSeconds) || fadeSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds));
        Target = state;
        remaining = fadeSeconds;
        if (remaining == 0) Gain = Destination;
    }

    private float remaining;
    private float Destination => Target.Muted ? 0 : Target.Gain;

    public void Advance(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (remaining <= 0) return;
        Gain = seconds >= remaining ? Destination : Gain + (Destination - Gain) * (seconds / remaining);
        remaining = Math.Max(0, remaining - seconds);
    }
}

/// <summary>A token prevents an old completion callback from freeing a replacement voice.</summary>
public readonly record struct VoiceLease(int Slot, long Generation);

/// <summary>Single-threaded bounded admission. Replace the oldest lowest-priority voice first.</summary>
public sealed class VoiceBudget
{
    private readonly (int Priority, long Generation)[] voices;
    private long serial;
    public int Active { get; private set; }
    public int Peak { get; private set; }
    public long Rejected { get; private set; }
    public long Stolen { get; private set; }

    public VoiceBudget(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        voices = new (int, long)[capacity];
    }

    public bool TryAcquire(int priority, out VoiceLease lease)
    {
        int slot = 0;
        for (int i = 0; i < voices.Length; i++)
        {
            var current = voices[i];
            if (current.Generation == 0) { slot = i; break; }
            var best = voices[slot];
            if (current.Priority < best.Priority ||
                current.Priority == best.Priority && current.Generation < best.Generation) slot = i;
        }
        if (voices[slot].Generation == 0)
        {
            Active++;
            Peak = Math.Max(Active, Peak);
        }
        else if (voices[slot].Priority > priority)
        {
            Rejected++;
            lease = default;
            return false;
        }
        else Stolen++;
        voices[slot] = (priority, ++serial);
        lease = new(slot, serial);
        return true;
    }

    public bool Release(VoiceLease lease)
    {
        if (lease.Generation == 0 || (uint)lease.Slot >= voices.Length ||
            voices[lease.Slot].Generation != lease.Generation) return false;
        voices[lease.Slot] = default;
        Active--;
        return true;
    }
}
