using Timbrel;
using System.Text;

internal static class ScoreChecks
{
    static void Require(bool ok) { if (!ok) throw new Exception("Score regression"); }

    public static void Run()
    {
        const string json = """
        {"version":1,"rate":8000,"frames":16000,"framesPerBeat":2000,"meter":4,"fadeFrames":80,
        "layers":[{"name":"pad","control":"pressure","min":1,"max":0,"pan":-1},
        {"name":"bell","control":"pressure","min":1,"max":1,"pan":1}],
        "sections":[{"name":"intro","start":0,"beats":4,"quantize":1,"accent":-1,"gains":[1,0]},
        {"name":"lift","start":4,"beats":4,"quantize":4,"accent":1,"gains":[1,1]}]}
        """;
        var data = new short[32000];
        for (int i = 0; i < data.Length; i += 2) { data[i] = (short)(i < 16000 ? 8000 : -8000); data[i + 1] = 4000; }
        var pcm = System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()).ToArray();
        AdaptiveScore New(int trim = 0) => new(new MemoryStream(Encoding.UTF8.GetBytes(json)), new MemoryStream(pcm, 0, pcm.Length - trim));
        try { New(2); throw new Exception("Accepted truncated audio"); } catch (InvalidDataException) { }
        var score = New();
        var first = new short[16000];
        score.Render(first.AsSpan(0, 130));
        score.Request("lift");
        score.Render(first.AsSpan(130));
        Require(score.Marker == "intro" && score.Frame == 8000);
        var next = new short[24000];
        score.Render(next);
        Require(score.Marker == "lift" && next[0] > 7800 && next[160] < -7800 && next[161] > 3900);
        Require(next[4001] == 0 && next[16001] == 0);
        score.Reset();
        var split = new short[first.Length];
        score.Render(split);
        Require(split.SequenceEqual(first));
        score.Request("lift");
        for (int i = 0; i < next.Length; i += 30)
        {
            Span<short> part = split.AsSpan(0, 30);
            score.Render(part);
            Require(part.SequenceEqual(next.AsSpan(i, 30)));
        }
        score.Request("intro");
        score.Request("lift");
        score.Set("pressure", 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) score.Render(split);
        Require(GC.GetAllocatedBytesForCurrentThread() == before && score.SectionFrame == 4000 && Math.Abs(split[0]) <= 1);
    }
}
