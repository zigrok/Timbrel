"""Render original physical sound effects and two timbres of a historical score.
No downloaded recordings or plugin presets. See SOURCES.md for score credit.
"""
import hashlib
import json
from pathlib import Path

import numpy as np
from scipy import signal
from scipy.io import wavfile

ROOT = Path(__file__).resolve().parents[1] / 'studio'
OUT = ROOT / 'audio'
RATE = 44100
TAU = 2 * np.pi


def time(seconds):
    return np.arange(round(seconds * RATE)) / RATE


def normalize(x):
    return x / max(1e-9, np.sqrt(np.mean(x**2)))


def band(x, low, high):
    sos = signal.butter(3, [low, high], btype='bandpass', fs=RATE, output='sos')
    return normalize(signal.sosfilt(sos, x))


def modes(excitation, freqs, decay):
    t = time(decay * 6)
    response = sum(np.sin(TAU * f * t) * np.exp(-t * (1 + i * .32) / decay)
                   / (1 + .2 * i) for i, f in enumerate(freqs))
    return normalize(signal.oaconvolve(excitation, response)[:len(excitation)])


def seam(x, seconds):
    n = round(seconds * RATE)
    a = np.linspace(0, np.pi / 2, n)
    x[:n] = x[-n:] * np.cos(a) + x[:n] * np.sin(a)
    return x[:-n]


def contact():
    rng = np.random.default_rng(421)
    t = time(5.8)
    # A rough wheel excites a flexing plate. Vary slip intervals continuously.
    noise = rng.standard_normal(len(t))
    slip = np.zeros(len(t))
    p = 0
    while p < len(t):
        slip[p] = rng.uniform(.08, 1) ** 2
        p += int(RATE * rng.uniform(.0006, .004) * (1 + .43 * np.sin(11 * t[p])))
    load = .68 + .22 * np.tanh(band(noise, .9, 6)) + .10 * np.tanh(band(noise, 14, 32))
    metal = modes(slip, [192, 317, 532, 883, 1432, 2005], .014)
    rail = (.56 * metal + .59 * band(noise, 105, 860) + .22 * band(slip, 1020, 4000)) * load
    drift = 116 + 23 * band(noise, .9, 4) + 9 * band(noise, 16, 60)
    rotor = TAU * np.cumsum(drift) / RATE
    corona = np.sin(rotor + 2.15 * np.sin(2.31 * rotor) * load)
    arc = (.78 * corona + .28 * band(noise, 520, 2600)) * (.32 + load**2)
    spray = np.zeros_like(t)
    for start in rng.uniform(0, t[-1] - .13, 52):
        for _ in range(rng.integers(2, 9)):
            k = int((start + rng.exponential(.007)) * RATE)
            a = spray[k:k + 2000]
            u = t[:len(a)]
            f = rng.uniform(1400, 5600)
            a += rng.random() * np.minimum(u * 5000, 1) * np.exp(-u * rng.uniform(95, 380)) * (
                np.sin(TAU * f * u * (1 - 1.8 * u)) + .65 * rng.standard_normal(len(u)))
    return {key: seam(x, .4) for key, x in [('rail', rail), ('arc', arc), ('spray', spray)]}


def impact(seed):
    rng = np.random.default_rng(seed)
    t = time(1.65)
    noise = rng.standard_normal(len(t))
    strike = band(noise, 310, 7400) * np.exp(-t * 54)
    punch = np.sin(TAU * (rng.uniform(44, 61) * t + 6.3 * (1 - np.exp(-t * 47))))
    burst = np.maximum(0, t - .026)
    bloom = band(noise, 48, 320) * (1 - np.exp(-burst * 120)) * np.exp(-burst * 6.7)
    fracture = modes(strike, rng.uniform(230, 2210, 9), .14)
    shards = np.zeros_like(t)
    for _ in range(26):
        start = rng.uniform(.035, .84)
        f = rng.uniform(720, 4700)
        for bounce in range(3):
            k = int(start * RATE)
            a = shards[k:k+7500]
            u = t[:len(a)]
            a += .56**bounce * np.exp(-start * 2.5) * np.exp(-u * rng.uniform(26, 115)) * (
                np.sin(TAU * f * u) + .43 * np.sin(1.73 * TAU * f * u)
                + rng.standard_normal(len(u)) * np.exp(-u * 520))
            start += .11 * (.58 ** bounce) * rng.uniform(.45, 1.65)
    rip = np.sin(TAU * (83 * t + 54 * (1 - np.exp(-t * 18)))) * np.exp(-t * 15)
    x = .68*strike + punch*np.exp(-t*8) + .55*bloom + .107*fracture + .48*shards + .42*rip
    return x * np.minimum(1, t*5400) * np.minimum(1, (t[-1]-t)*9)


# J.S. Bach, BWV 846, Prelude mm. 1–11 (Bach-Gesellschaft XIV, 1866).
# Each half-measure has five pitches, then repeats the upper three.
BACH = [
    (60,64,67,72,76), (60,62,69,74,77), (59,62,67,74,77), (60,64,67,72,76),
    (60,64,69,76,81), (60,62,66,69,74), (59,62,67,74,79), (59,60,64,67,72),
    (57,60,64,67,72), (50,57,62,66,72), (55,59,62,67,71),
]


def prelude():
    # Wrap decay tails onto the start, for a phase-continuous musical loop.
    step = 6300  # 105 BPM
    length = step * 16 * len(BACH)
    glass, pulse = np.zeros(length), np.zeros(length)
    for bar, notes in enumerate(BACH):
        for j, note in enumerate((notes + notes[2:]) * 2):
            k = (bar * 16 + j) * step
            bass = j % 8 < 2
            f = 440 * 2 ** ((note - 69) / 12) * (.5 if bass else 1)
            t = time(2.25)
            ph = TAU * f * t
            ix = (k + np.arange(len(t))) % length
            tail = np.minimum(1, (t[-1] - t) * 6)
            weight = (1.18 if bass else .65) * (1 if j < 8 else .88)
            pad = (.55*np.sin(ph) + .26*np.sin(ph*1.002) + .24*np.sin(ph*.998)
                   + .12*np.sin(ph*2.003)*np.exp(-4*t))
            glass[ix] += weight * pad * (1-np.exp(-t*65)) * np.exp(-t*(1.8 if bass else 3)) * tail
            grit = sum(np.sin(h*ph)*np.exp(-h*t*6)/h for h in range(1, 11))
            pulse[ix] += weight * grit * (1-np.exp(-t*800)) * np.exp(-t*(.5 if bass else 4)) * tail
    return dict(glass=glass, pulse=pulse)


def gymnopedie():
    """Opening of Satie's first Gymnopédie (1888), shortened to ten bars."""
    beat = 36750  # 72 BPM
    size = beat * 30
    haze, prism = np.zeros(size), np.zeros(size)

    def note(at, midi, beats, weight):
        t = time(beats * beat / RATE + 2.1)
        ph = TAU * 440 * 2**((midi - 69) / 12) * t
        ix = (at * beat + np.arange(len(t))) % size
        env = weight * np.exp(-np.maximum(t - beats * beat / RATE, 0) * 3.1)
        env *= np.minimum(1, (t[-1] - t) * 8)
        soft = (.62 * np.sin(ph) + .25 * np.sin(ph * 1.002) + .13 * np.sin(2 * ph))
        bright = np.sin(ph + 1.85 * np.sin(2 * ph) * np.exp(-t * 4)) + .23 * np.sin(ph*3.002)
        haze[ix] += soft * env * (1-np.exp(-t*11)) * np.exp(-t*.47)
        prism[ix] += bright * env * (1-np.exp(-t*170)) * (.72+.28*np.cos(TAU*t*2*RATE/beat)) * np.exp(-t*.86)

    for bar in range(10):
        root, chord = (43, (59, 62, 66)) if bar%2 == 0 else (38, (57, 61, 66))
        note(3*bar, root, 2.7, .85)
        for pitch in chord:
            note(3*bar+1, pitch, 1.85, .29)
    for i, pitch in enumerate([78, 81, 79, 78, 73, 71, 73, 74, 69]):
        note(13+i, pitch, 4 if i == 8 else 1, .58)
    return dict(haze=haze, prism=prism)


def main():
    OUT.mkdir(exist_ok=True)
    sounds = {**contact(), **{'hit'+str(i): impact(5752+i) for i in range(1,5)}, **prelude(), **gymnopedie()}
    clips = {l['clip'] for event in json.loads((ROOT/'bank.json').read_text())['events'].values() for l in event}
    assert set(sounds) == clips
    report = {}
    for name, x in sounds.items():
        x = x - np.mean(x)
        x = np.tanh(x / max(abs(x)) * (1.7 if name.startswith('hit') else 1.3))
        pcm = np.rint(x * (27000 / max(abs(x)))).astype('<i2')
        assert np.isfinite(x).all() and abs(int(pcm[0])-int(pcm[-1])) < 5000
        path = OUT / (name+'.wav')
        wavfile.write(path, RATE, pcm)
        report[name] = dict(sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                            seconds=len(pcm)/RATE, rmsDb=round(20*np.log10(np.std(pcm)/32768),2))
        print(name, report[name]['rmsDb'])
    (OUT/'manifest.json').write_text(json.dumps(report,indent=2)+'\n')


if __name__ == '__main__':
    main()
