# Offline performance

Run from the repository root with a directory containing score.json and score.pcm.

    dotnet run --project tools/Album -- BANK take.json take.s16le
    ffmpeg -n -f s16le -ar 48000 -ac 2 -i take.s16le take.flac

Replace 48000 with the printed rate. Use a fresh output path. Example for
a bank with a single pressure parameter and two sections in 4/4

```json
{"version":1,"endBar":8,"tailBeats":4,"cues":[
  {"bar":0,"beat":0,"section":"intro","values":{"pressure":0},"linear":true},
  {"bar":4,"beat":0,"section":"lift","values":{"pressure":1}}
]}
```

Positions are zero-based. Start at zero and supply the same control names
at each keyframe. Linear ramps update every 64 frames until the next cue.
Otherwise values hold. Requests follow the bank's quantization and entry
accents. Place changes on bar boundaries for bar-quantized sections.
The last section keeps playing under a raised cosine fade starting at
endBar for tailBeats. This is a performance preview at bank precision.
Archive the bank and timeline together. No random choices are made.
