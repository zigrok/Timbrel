using System.Text.Json;
using Timbrel;

if (args.Length is < 3 or > 4)
    throw new ArgumentException("Album BANK_DIRECTORY PERFORMANCE.json OUTPUT.s16le [BLOCK_FRAMES]");
using var manifest = File.OpenRead(Path.Combine(args[0], "score.json"));
using var audio = File.OpenRead(Path.Combine(args[0], "score.pcm"));
var score = new AdaptiveScore(manifest, audio);
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
    UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
};
var take = JsonSerializer.Deserialize<Performance>(File.ReadAllBytes(args[1]), options)!;
int block = args.Length == 4 ? int.Parse(args[3]) : 1024;
if (take.Version != 1 || take.EndBar < 1 || take.TailBeats <= 0 || block is < 1 or > 65536 ||
    take.Cues is not { Length: > 0 } || !BitConverter.IsLittleEndian)
    throw new InvalidDataException("Unsupported performance");
int beat = score.FramesPerBeat;
long end = checked((long)take.EndBar * score.BeatsPerBar * beat);
long length = checked(end + (long)take.TailBeats * beat);
long Frame(Cue c) => checked(((long)c.Bar * score.BeatsPerBar + c.Beat) * beat);
long prior = -1;
foreach (var cue in take.Cues)
{
    long at = Frame(cue);
    if (cue.Bar < 0 || cue.Beat < 0 || cue.Beat >= score.BeatsPerBar || at <= prior ||
        at >= end || (prior < 0 && at != 0) || cue.Values is null ||
        !take.Cues[0].Values.Keys.ToHashSet().SetEquals(cue.Values.Keys))
        throw new InvalidDataException("Use ordered cues from zero with complete automation values");
    score.Request(cue.Section);
    foreach (var (name, value) in cue.Values)
    {
        if (value is < 0 or > 1) throw new InvalidDataException("Parameter outside unit interval");
        score.Set(name, value);
    }
    prior = at;
}
score.Reset();
var buffer = new short[block * 2];
using var output = new FileStream(args[2], FileMode.CreateNew);
for (int i = 0; i < take.Cues.Length; i++)
{
    var cue = take.Cues[i];
    var next = i + 1 < take.Cues.Length ? take.Cues[i + 1] : null;
    long start = Frame(cue), stop = next == null ? length : Frame(next);
    score.Request(cue.Section);
    var change = take.Cues.Skip(i + 1).FirstOrDefault(c => c.Section != cue.Section);
    score.Anticipate(change == null ? null : Frame(change) / beat);
    // Anchor control updates to the score clock, independent of output buffering.
    while (score.Frame < stop)
    {
        long tick = score.Frame;
        float t = cue.Linear ? (float)(tick - start) / (stop - start) : 0;
        foreach (var (key, value) in cue.Values)
            score.Set(key, value + ((next ?? cue).Values[key] - value) * t);
        long boundary = Math.Min(stop, tick + 64);
        while (score.Frame < boundary)
        {
            long first = score.Frame;
            int frames = (int)Math.Min(block, boundary - first);
            var samples = buffer.AsSpan(0, frames * 2);
            score.Render(samples);
            for (int j = 0; j < frames; j++)
            {
                if (first + j < end) continue;
                double phase = (double)(first + j - end) / (length - end - 1);
                double gain = 0.5 + 0.5 * Math.Cos(Math.PI * phase);
                for (int ch = 0; ch < 2; ch++)
                    samples[j * 2 + ch] = (short)Math.Round(samples[j * 2 + ch] * gain);
            }
            output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples));
        }
    }
}
Console.WriteLine($"{length} stereo frames at {score.SampleRate} Hz");

record Performance(int Version, int EndBar, int TailBeats, Cue[] Cues);
record Cue(int Bar, int Beat, string Section, Dictionary<string, float> Values, bool Linear = false);
