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
