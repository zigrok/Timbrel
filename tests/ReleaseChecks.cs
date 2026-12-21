using Timbrel;
using System.Text;
using System.Runtime.InteropServices;

internal static class ReleaseChecks
{
    static void Check(bool ok) { if (!ok) throw new Exception("Release regression"); }
    public static void Run()
    {
        const string json = """
        {"version":1,"rate":8000,"frames":4000,"framesPerBeat":2000,"meter":4,"fadeFrames":120,
        "layers":[{"name":"tone","control":"value","min":1,"max":1,"pan":0}],
        "sections":[{"name":"pulse","start":0,"beats":1,"quantize":1,"accent":-1,"gains":[1]},
                    {"name":"rest","start":1,"beats":1,"quantize":1,"accent":-1,"gains":[0]}],
        "release":{"attack":[0.5],"duck":[0.5],"level":[1],"send":[1],"bed":[0,0],"entry":[[0],[0]],"tones":[]}}
        """;
        var samples = new short[4000];
        Array.Fill(samples, (short)16000, 0, 100);
        Array.Fill(samples, (short)12000, 1500, 400);
        var raw = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
        AdaptiveScore New(string text = json) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)), new MemoryStream(raw));
        try { New(json.Replace("[0.5]", "[-1]")); throw new Exception("Invalid profile"); } catch (InvalidDataException) { }
        var stereo = json.Replace("\"version\":1", "\"version\":2")
            .Replace("\"pan\":0", "\"channels\":2,\"pan\":0");
        var pair = new short[8000];
        for (int i = 1500; i < 1900; i++) pair[2*i + 1] = 12000;
        var right = new AdaptiveScore(new MemoryStream(Encoding.UTF8.GetBytes(stereo)),
            new MemoryStream(MemoryMarshal.AsBytes(pair.AsSpan()).ToArray()));
        var output = new short[4000];
        right.Render(output);
        Check(output[3200] == 0 && output[3201] > 2000);
        right.Request("rest");
        right.Render(output);
        Check(output.All(x => x == 0)); // right delay is 1.25 beats, no early left echo
        right.Render(output);
        Check(output[200] == 0 && output[201] > 100);
        right.Reset();
        right.Render(output);
        Check(output[201] == 0);
        var score = New();
        var first = new short[4000];
        score.Render(first);
        Check(first[2] == 0 && first[3200] > 2000);
        score.Request("rest");
        var result = new short[4000];
        score.Render(result);
        Check(result.Take(200).All(x => x == 0)); // no retrigger
        Check(result[2200] > 100 && result[2201] == 0); // delayed left channel
        score.Reset();
        var block = new short[4000];
        score.Render(block);
        Check(first.SequenceEqual(block));
        score.Request("rest");
        for (int j = 0; j < 4000; j += 40) score.Render(block.AsSpan(j, 40));
        Check(result.SequenceEqual(block));
        score.Reset();
        score.Request("rest");
        score.Render(block);
        Check(block.All(v => v == 0));
        score.Reset();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) score.Render(block);
        Check(GC.GetAllocatedBytesForCurrentThread() == before);
    }
}
