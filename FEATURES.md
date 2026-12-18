# Capability tracker

A planning comparison, not a compatibility claim. Y means documented in the
linked product family, ? means unverified. Recheck references before scoping
a feature. Update this table and the regression suite together.

| Capability | Timbrel 0.1 | FMOD Studio | Wwise | Amplitude | Next milestone |
| --- | --- | --- | --- | --- | --- |
| Game parameters and curves | Linear interpolation, gain and pitch | Y | Y | Y | 0.2 nonlinear and labeled controls |
| Concurrent emitters | Isolated event state | Y | Y | ? | 0.2 listener transforms |
| Voice limits | Fixed slots and no immediate repeats | Y | Y | ? | 0.2 priorities and stealing tests |
| Layer blending | Host mixes curve outputs | Y | Y | ? | 0.2 persistent buses and snapshots |
| Adaptive score | Shared playhead in the web demo | Y | Y | ? | 0.3 beat clock, markers and transitions |
| Spatial audio | Host responsibility | Y | Y | Y | 0.3 distance, panning, occlusion |
| Visual authoring | Mobile web audition and live controls | Y | Y | ? | 0.2 curve editing and saved recipes |
| Runtime profiling | CPU and allocation check only | Y | Y | ? | 0.3 live meters and timeline |
| Streaming and compression | No | Y | Y | ? | Later, decoder and memory budgets |

References for periodic review:
[FMOD parameters](https://www.fmod.com/docs/tutorials/parameters.html),
[FMOD Studio API](https://www.fmod.com/docs/api/studio-guide.html),
[Wwise documentation](https://www.audiokinetic.com/en/library/),
[Wwise project examples](https://www.audiokinetic.com/download/documents/WwiseProjectAdventure_en.pdf),
[Amplitude RTPC](https://docs.amplitudeaudiosdk.com/nightly/api/class_sparky_studios_1_1_audio_1_1_amplitude_1_1_rtpc/),
[Amplitude project](https://github.com/SparkyStudios/AmplitudeAudioSDK).
