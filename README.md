# Timbrel

MIT-licensed interactive audio for .NET 10. Describe layers in JSON and
drive them with game parameters. The runtime produces voice settings.
The host supplies the audio device and playback clock. The browser studio
uses Web Audio and the same bank format, with no server-side audio engine.

## Run locally

With Python 3.12, the .NET 10 SDK and a browser:

```sh
python3 -m venv .venv
. .venv/bin/activate
python -m pip install -r tools/requirements.txt
python tools/render.py
dotnet run -c Release --project tests
python tools/serve.py
```

Open http://127.0.0.1:18473/ and tap Play scene. The local server exposes
only studio assets. Playback starts with a user gesture. Adjust contact
pressure and speed, mute individual layers, test four impact variations,
or select Bach or Satie and blend the synchronized keyboard timbres. Reset restores defaults.

## Use the runtime

Reference src/Timbrel/Timbrel.csproj. Load the bank once. Create one instance
per emitter and cache audio voices by clip before the first update.

```csharp
using Timbrel;
using var json = File.OpenRead("studio/bank.json");
var contact = Bank.Load(json).Create("contact");
contact.Set("pressure", .7f);
contact.Set("speed", .4f);
contact.Advance(1f / 60, active: true, smoothing: .04f);
foreach (var voice in contact.Voices)
    Console.WriteLine($"{voice.Clip} {voice.Gain} {voice.Pitch}");
```

Call Advance on the game thread each frame. For a release set active to false
and keep advancing while the gain falls. Each curve has alternating x,y values
with increasing normalized x coordinates from 0 to 1. Gain is linear amplitude
and pitch is an octave offset from -1 to 1. The host decides which clips loop,
when to start a synchronized group and how to release resources. VoicePool
selects a bounded slot and a variation index for one-shot playback.

[Feature comparisons and roadmap](FEATURES.md) · [Sound credits](SOURCES.md)

### Mixing and limits

Use one `MixBus` per group. Save its `Target`, call `Recall(new BusSnapshot(.4f), .1f)`,
advance in seconds and multiply each voice by the current `Gain`. A new recall
starts at the current interpolated gain. The host owns routing and output.

Call `VoiceBudget.TryAcquire(priority, out var lease)` on the mixer owner thread.
On success replace the source in `lease.Slot`. Higher numbers win. Enqueue
completion on the owner thread and call `Release(lease)` with the original token.
Active, peak, stolen and rejected counters describe admission, not device output.

In Studio expand a contact layer to edit its gain points. Save and recall one
preset per browser origin. Defaults restores the bank without deleting that
preset. The live readout shows active web sources and a sampled post-compressor
peak. It is not a true-peak loudness measurement.

## AdaptiveScore

Pass a UTF-8 JSON manifest stream and a separate seekable raw PCM stream to
`new AdaptiveScore(manifest, samples)`. Keep the samples open until playback
ends. The host owns disposal and serialization of calls. Use a buffered
producer for slow storage. The mixer pulls at most 1,024 frames per lane
at a time, with two blocks during a crossfade. It does synchronous reads.

```json
{"version":1,"rate":32000,"frames":60000,"framesPerBeat":15000,"meter":4,
 "fadeFrames":640,
 "layers":[{"name":"pulse","control":"energy","min":0.2,"max":1,"pan":0}],
 "sections":[{"name":"start","start":0,"beats":4,"quantize":4,"accent":-1,"gains":[1]}]}
```

Version 1 stores a signed 16-bit little-endian sample per layer per frame.
Version 2 declares `channels` (1 or 2) on each layer. Pack frames in layer
order, left then right for stereo. Stereo pan is balance, with both sides
at unity in the center. Release sends preserve independent channel signals
before cross-feedback. Use 1–16 lanes. Tempo is 60 × rate / framesPerBeat. Use an integral
beat length and align the source to this grid. Each named section loops
its beat range from a zero-based start. Prepare seamless endpoints and
leave headroom at maximum combined gain. An accent index plays that lane
only during the first beat on entry. Set −1 for no accent.

Call `Set("energy", value)` with normalized values and `Request("start")`
to select a section on the next beat (quantize 1) or bar (quantize meter).
Gains follow a 60 ms exponential envelope. Render into interleaved stereo
PCM16 blocks with `Render(span)`. Queue these at SampleRate, freeze pulls
and device together to pause, flush the device before Reset. Frame counts
produced samples, so account for the host's queued latency.

### Sustained transitions

Either bank version may opt into a different transition algorithm with a root
`release` object. The default linear crossfade still applies to older banks.
For example, a single layer in a single section could use

```json
{"attack":[0.75],"level":[0.9],"duck":[0.5],"send":[0.35],
 "entry":[[0.2]],"bed":[0.45],"tones":[[60,0.025]]}
```

The first four arrays follow lane order. Attack is in beats (0.01–16).
Level, exit attenuation and echo send are fractions. Entry gives the
initial gain fraction per section and lane. Bed gives a per-section
sustain multiplier from 0 to 2. Each optional tone is an integer cycle
count over two beats and a peak amplitude up to 0.25. Use an empty tone
array for echoes alone. Include all fields and leave room for the returns.

An incoming section plays from its own first frame. A filtered stereo echo
at ¾ and 1¼ beats carries tonal tails across changes. Leave percussive
sends at zero to avoid retriggers. For scripted playback call
`Anticipate(absoluteBeat)` ahead of a known transition, then Request at
the boundary. Clear unused hints with null. For live playback Request
uses the time left before its quantized boundary. Reset clears all tails.
