# Sound sources

The rail, arc, spray and four impact takes are generated entirely by
`tools/render.py` from seeded noise, modeled resonances and envelopes.
There are no sample packs, external recordings or proprietary plugins.

Glass and Pulse are two looping electronic orchestrations of the opening
eleven measures of J. S. Bach's Prelude in C major, BWV 846, from *The
Well-Tempered Clavier* I. Source: Franz Kroll, ed., Bach-Gesellschaft
Ausgabe, vol. 14, Leipzig, Breitkopf und Härtel, 1866, plate B.W. XIV,
[score no. 2206](https://imslp.org/wiki/Special:ReverseLookup/2206).
The historical score is public domain. Changes include register, duration,
voicing, dynamics, synthesized timbre, tempo and a return to the opening.
No modern performance or edition was sampled. The MIT permission covers
our code and contributions to the generated audio. It claims no ownership
of the underlying score.

The reference renderer uses Python 3.12, NumPy and SciPy. These are
development tools. The runtime has no dependency on their binaries.
Generated files have SHA-256 checksums in studio/audio/manifest.json.
Regenerate in one environment for byte comparisons. Compare decoded signal
properties across machines because floating-point libraries can differ.
