"""
Synthesises every sound of the game (original, no samples) and records the announcer with
the pico2wave speech engine (package libttspico-utils, Apache 2.0).

  python3 Tools/make_audio.py <project root>
"""
import os, sys, subprocess, tempfile, wave
import numpy as np
from scipy.signal import butter, lfilter, fftconvolve

SR = 22050
OUT = os.path.join(sys.argv[1], "Assets/Resources/Audio")
rng = np.random.default_rng(7)


def t(seconds):
    return np.arange(int(seconds * SR)) / SR


def noise(seconds):
    return rng.uniform(-1, 1, int(seconds * SR))


def band(x, low=None, high=None, order=2):
    if low and high:
        b, a = butter(order, [low / (SR / 2), high / (SR / 2)], "bandpass")
    elif low:
        b, a = butter(order, low / (SR / 2), "highpass")
    else:
        b, a = butter(order, high / (SR / 2), "lowpass")
    return lfilter(b, a, x)


def sweep(seconds, f0, f1, shape="sine"):
    x = t(seconds)
    freq = f0 * (f1 / f0) ** (x / seconds)
    phase = 2 * np.pi * np.cumsum(freq) / SR
    if shape == "saw":
        return 2 * ((phase / (2 * np.pi)) % 1) - 1
    if shape == "square":
        return np.sign(np.sin(phase))
    return np.sin(phase)


def env(x, attack=0.005, decay=None):
    n = len(x)
    e = np.ones(n)
    a = max(1, int(attack * SR))
    e[:a] = np.linspace(0, 1, a)
    if decay:
        e *= np.exp(-np.arange(n) / (decay * SR))
    r = min(n, int(0.01 * SR))
    e[-r:] *= np.linspace(1, 0, r)
    return x * e


def mix(*parts):
    n = max(len(p) for p in parts)
    out = np.zeros(n)
    for p in parts:
        out[:len(p)] += p
    return out


def at(seconds, x):
    return np.concatenate([np.zeros(int(seconds * SR)), x])


def seamless(x, fade=0.15):
    """Cross-fades the end into the start so the clip loops without a click."""
    n = int(fade * SR)
    ramp = np.linspace(0, 1, n)
    head = x[:n] * ramp + x[-n:] * (1 - ramp)
    return np.concatenate([head, x[n:-n]])


def save(name, x, peak=0.9):
    x = np.asarray(x, dtype=float)
    x = x / max(1e-9, np.abs(x).max()) * peak
    with wave.open(os.path.join(OUT, name + ".wav"), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype(np.int16).tobytes())


def effects():
    save("swing", env(band(noise(.16), 500, 3200), .06, .05), .5)
    save("punch", mix(env(sweep(.18, 180, 55), .002, .05), env(band(noise(.09), 800, 4000), .001, .018) * .8), .9)
    save("kick", mix(env(sweep(.26, 140, 40), .002, .08), env(band(noise(.12), 300, 2500), .001, .03) * .9), .95)
    save("block", mix(env(sweep(.2, 900, 700, "square"), .001, .03) * .25, env(band(noise(.1), 1500, 6000), .001, .02),
                      env(sweep(.15, 160, 90), .001, .04)), .7)
    save("hit", mix(env(sweep(.2, 220, 70), .001, .05), env(band(noise(.14), 600, 3000), .001, .035)), .85)
    save("hitheavy", mix(env(sweep(.5, 120, 30), .002, .16), env(band(noise(.3), 200, 2500), .001, .07),
                         env(band(noise(.04), 2000), .001, .01) * .7), 1.0)
    base = t(2.0)
    charge = (np.sin(2 * np.pi * 110 * base) + .6 * np.sin(2 * np.pi * 221.5 * base) + .4 * np.sin(2 * np.pi * 333 * base))
    charge = charge * (0.7 + 0.3 * np.sin(2 * np.pi * 9 * base)) + band(noise(2.0), 1800, 5000) * (0.5 + 0.5 * np.sin(2 * np.pi * 13 * base))
    save("charge", seamless(charge), .55)
    save("fire", mix(env(sweep(.4, 900, 180, "saw"), .005, .13) * .5, env(band(noise(.3), 700, 5000), .01, .09),
                     env(sweep(.3, 300, 80), .005, .1)), .8)
    base = t(1.6)
    beam = sum(np.sin(2 * np.pi * f * base + rng.uniform(0, 6)) for f in (73, 146.7, 220.9, 441.3)) * .5
    beam += band(noise(1.6), 400, 3500) * (1.0 + 0.4 * np.sin(2 * np.pi * 23 * base))
    save("beam", seamless(beam), .8)
    boom = mix(env(sweep(.9, 90, 28), .002, .28), env(band(noise(1.1), None, 900), .002, .3) * 1.4,
               env(band(noise(.25), 1000, 6000), .001, .05) * .7)
    save("explosion", boom, 1.0)
    wind = band(noise(2.2), 250, 1400) * (0.8 + 0.2 * np.sin(2 * np.pi * 1.4 * t(2.2)))
    save("fly", seamless(wind, .3), .35)
    save("boost", mix(env(band(noise(.7), 500, 4500), .08, .25), env(sweep(.6, 120, 620, "saw"), .05, .2) * .35), .75)
    save("dash", env(band(noise(.28), 900, 6000), .04, .08), .6)
    base = t(1.5)
    shield = (np.sin(2 * np.pi * 392 * base) + np.sin(2 * np.pi * 397 * base) + .5 * np.sin(2 * np.pi * 784 * base))
    save("shield", seamless(shield * (0.75 + 0.25 * np.sin(2 * np.pi * 6 * base))), .35)
    save("shockwave", mix(env(sweep(.7, 400, 35), .003, .2), env(band(noise(.7), None, 1800), .02, .2)), 1.0)
    save("ultimate", mix(env(sweep(1.1, 60, 900, "saw"), .9) * .4, env(band(noise(1.1), 800, 5000), 1.0) * .5,
                         at(1.08, mix(env(sweep(1.4, 100, 30), .002, .5), env(band(noise(1.4), 150, 3000), .002, .55)))), 1.0)
    save("aura", mix(env(sweep(.9, 160, 640), .3, .5), env(sweep(.9, 241, 962), .3, .5) * .6,
                     env(band(noise(.9), 2000, 6000), .4, .4) * .5), .7)
    save("land", mix(env(sweep(.2, 110, 45), .002, .06), env(band(noise(.25), None, 700), .002, .07)), .6)
    save("takeoff", env(band(noise(.45), 300, 2500), .15, .15), .6)
    save("clash", mix(env(band(noise(1.0), 1000, 7000), .002, .35), env(sweep(1.0, 700, 250, "square"), .002, .3) * .25,
                      env(sweep(.8, 80, 35), .002, .25)), .9)
    save("click", env(sweep(.07, 1400, 900), .001, .018), .5)
    save("ko", mix(env(sweep(1.2, 75, 26), .003, .45), env(band(noise(.5), 100, 1200), .002, .15),
                   at(.02, env(sweep(1.0, 520, 515), .002, .35)) * .3), 1.0)


# ------------------------------------------------------------------ music (original loops)

def note(midi):
    return 440.0 * 2 ** ((midi - 69) / 12)


def tone(midi, seconds, shape, decay, cutoff=3500):
    x = t(seconds)
    f = note(midi)
    if shape == "saw":
        w = (2 * ((x * f) % 1) - 1) + (2 * ((x * f * 1.006) % 1) - 1)
    elif shape == "square":
        w = np.sign(np.sin(2 * np.pi * f * x))
    else:
        w = np.sin(2 * np.pi * f * x) + .3 * np.sin(4 * np.pi * f * x)
    return env(band(w, None, cutoff), .008, decay)


def kick_drum():
    return env(sweep(.22, 150, 42), .001, .07)


def snare():
    return mix(env(band(noise(.18), 900, 5000), .001, .05), env(sweep(.1, 220, 160), .001, .03) * .6)


def hat():
    return env(band(noise(.06), 6000), .001, .012)


def place(out, when, x, gain):
    i = int(when * SR) % len(out)
    end = min(len(out), i + len(x))
    out[i:end] += x[:end - i] * gain
    rest = len(x) - (end - i)
    if rest > 0:                       # wrap the tail so the loop is seamless
        out[:rest] += x[end - i:] * gain


def music(name, bpm, bars, chords, drums, arp_gain):
    beat = 60.0 / bpm
    out = np.zeros(int(bars * 4 * beat * SR))
    for bar in range(bars):
        root, third, fifth = chords[bar % len(chords)]
        start = bar * 4 * beat
        for n in (root, third, fifth):
            place(out, start, tone(n, 4 * beat, "saw", None, 1100), .07)
        for step in range(8):
            when = start + step * beat / 2
            place(out, when, tone(root - 24, beat / 2 * .9, "square" if drums else "sine", .18, 500), .28 if drums else .2)
            arp = (root, third, fifth, root + 12, fifth, third, root + 12, fifth)[step]
            place(out, when, tone(arp + 12, beat * .7, "sine", .16), arp_gain)
        if drums:
            for b in range(4):
                place(out, start + b * beat, kick_drum(), .75)
                if b % 2:
                    place(out, start + b * beat, snare(), .45)
                place(out, start + (b + .5) * beat, hat(), .22)
            if bar % 4 == 3:
                for s in range(4):
                    place(out, start + 3 * beat + s * beat / 4, snare(), .3)
    save(name, np.tanh(out * 1.1), .6)


# ------------------------------------------------------------------ announcer

def say(name, text):
    with tempfile.TemporaryDirectory() as d:
        path = os.path.join(d, "v.wav")
        subprocess.run(["pico2wave", "-l", "en-US", "-w", path, f"<pitch level='72'><speed level='88'>{text}</speed></pitch>"], check=True)
        with wave.open(path) as w:
            rate = w.getframerate()
            x = np.frombuffer(w.readframes(w.getnframes()), np.int16).astype(float) / 32768
    x = np.interp(np.arange(0, len(x), rate / SR), np.arange(len(x)), x)
    loud = np.nonzero(np.abs(x) > 0.02)[0]
    x = x[loud[0]:loud[-1] + 1]
    x = np.tanh(x * 3.0)                                             # arena loudness
    impulse = noise(.45) * np.exp(-t(.45) / .09) * .06
    impulse[0] = 1
    save("say_" + name, fftconvolve(x, impulse), .95)


os.makedirs(OUT, exist_ok=True)
effects()
music("music_menu", 92, 8, [(57, 60, 64), (53, 57, 60), (55, 59, 62), (52, 55, 59)], False, .16)
music("music_battle", 138, 8, [(50, 53, 57), (46, 50, 53), (48, 52, 55), (45, 49, 52)], True, .12)
for key, words in (("ready", "Ready?"), ("fight", "Fight!"), ("victory", "Victory!"), ("defeat", "Defeat."),
                   ("ko", "K. O.!"), ("timeup", "Time up!"), ("draw", "Draw.")):
    say(key, words)
print(sorted(os.listdir(OUT)))
