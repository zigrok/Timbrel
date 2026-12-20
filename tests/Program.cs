using Timbrel;
using System.Diagnostics;
using System.Text;

static void Check(bool condition, string what)
{
    if (!condition) throw new InvalidOperationException(what);
}

using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory,"bank.json"));
var bank = Bank.Load(stream);
var a = bank.Create("contact");
var b = bank.Create("contact");
a.Set("pressure", .6f);
a.Set("speed", .5f);
a.Advance(.016f);
Check(a.Voices[0].Gain == .56f && Math.Abs(a.Voices[0].Pitch + .025f) < 1e-5f,"curve");
Check(b.Voices[0].Gain == 0,"isolation");
a.Advance(.04f, false, .04f);
Check(Math.Abs(a.Voices[0].Gain - .56f / MathF.E) < 1e-5f,"release");
a.Set("pressure",2);
a.Advance(.02f);
Check(a.Voices[0].Gain == .63f,"clamp");
try { a.Set("speed",float.NaN); throw new Exception("accepted NaN"); }
catch(ArgumentOutOfRangeException) {}
var bad = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"bank.json")).Replace("0.09,0.31","0,0.31");
try { Bank.Load(new MemoryStream(Encoding.UTF8.GetBytes(bad))); throw new Exception("duplicate x"); }
catch(InvalidDataException) {}
var pool = new VoicePool(3,55);
int prev=-1;
for(int n=0;n<1000;n++)
{
    var (slot, variation)=pool.Acquire(4);
    Check(slot==n%3 && variation is >=0 and <4 && prev!=variation,"voice pool");
    prev=variation;
}
var score=bank.Create("prelude");
score.Set("energy",1);
score.Advance(.016f);
Check(score.Voices[1].Gain==.74f && score.Voices[1].Pitch==0,"phase");
var samples=new double[1000];
void Run()
{
    for(int i=0;i<100;i++){
        a.Set("pressure",i*.01f);
        a.Set("speed",.8f);
        a.Advance(.016f,true,.04f);
    }
}
for(int i=0;i<1000;i++)Run();
long start=GC.GetAllocatedBytesForCurrentThread();
for(int i=0;i<samples.Length;i++){
    long t=Stopwatch.GetTimestamp();
    Run();
    samples[i]=Stopwatch.GetElapsedTime(t).TotalNanoseconds/100;
}
long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
Array.Sort(samples);
Console.WriteLine($"100k updates, ns per update in batches of 100: median {samples[500]}, p95 {samples[950]}, worst {samples[^1]}, allocated {bytes} B");
Check(bytes==0,"allocation");

var bus = new MixBus();
var full = bus.Target;
bus.Recall(new(.7f, true), .5f);
bus.Advance(.25f);
Check(bus.Gain == .5f, "mute fade");
bus.Recall(full, .125f);
bus.Advance(1);
Check(bus.Gain == 1, "retarget");
try { bus.Recall(new(float.NaN)); throw new Exception("accepted invalid bus"); }
catch (ArgumentOutOfRangeException) {}
var budget = new VoiceBudget(2);
Check(budget.TryAcquire(3, out var lead), "lead");
Check(budget.TryAcquire(1, out var old), "background");
Check(!budget.TryAcquire(0, out _), "reject");
Check(budget.TryAcquire(3, out var next) && next.Slot == old.Slot, "steal");
Check(!budget.Release(old) && !budget.Release(default), "stale callback");
Check(budget.TryAcquire(3, out var last) && last.Slot == lead.Slot, "age");
Check(budget.Release(last) && budget.Release(next) && budget.Active == 0 &&
      budget.Peak == 2 && budget.Stolen == 2 && budget.Rejected == 1, "meters");

ScoreChecks.Run();
ReleaseChecks.Run();
