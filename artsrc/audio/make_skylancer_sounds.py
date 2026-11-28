#!/usr/bin/env python3
"""
Sky Lancer sounds (rules/skylancer.yaml SKYL / SKYL.AIR) -> mods/rapx/audio/skylancer/. Original: the lines are
written for the game, the voice is Kokoro (am_michael) and every effect is synthesised here (numpy), nothing taken
from films or other games.

  voice  skyl-select1..3, -move1..3, -attack1..3, -takeoff, -land, -die
         The pilot speaking through the suit: helmet comms band, a light channel vocoder on a buzzy synth carrier
         (the "robot synth" layer, mixed under the real voice so the words stay clear), a short metal-shell comb,
         faint ring modulation and a small hard room.
  sfx    skyl-repulsor1/2  charge whine snapping into a bright, falling energy zap
         skyl-missile      shoulder micro-missile: a hard pop and a hiss
         skyl-ignite       take-off: servo whine rising, thrusters catching, then a roaring burst
         skyl-touchdown    landing: thrust spooling down, armoured boots hitting the ground, servo settle
         skyl-hover        boot thrusters while flying, a seamless loop (AmbientSound)

  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_skylancer_sounds.py           # everything
  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_skylancer_sounds.py --sfx     # effects only (no Kokoro)

Raw voice takes are kept in assets/sounds/skylancer/<name>.wav and reused unless --force.
"""
import argparse
import os
import subprocess
import sys
import tempfile
import wave

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import ogg  # noqa: E402

ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "mods", "rapx", "audio", "skylancer")
RAW = os.path.join(ROOT, "assets", "sounds", "skylancer")
SR = 44100
VOICE, SPEED = "am_michael", 1.02

LINES = {
    "skyl-select1": "Sky Lancer online.",
    "skyl-select2": "All systems green.",
    "skyl-select3": "Suit's ready. Talk to me.",
    "skyl-move1": "Thrusters hot.",
    "skyl-move2": "On my way.",
    "skyl-move3": "Moving out.",
    "skyl-attack1": "Repulsors charged.",
    "skyl-attack2": "Target locked. Firing.",
    "skyl-attack3": "Lighting them up.",
    "skyl-takeoff": "Going airborne.",
    "skyl-land": "Touching down.",
    "skyl-die": "Power... failing...",
}


# --- helpers ---------------------------------------------------------------------------------------------------

def t_axis(sec):
    return np.arange(int(sec * SR)) / SR


def env(n, attack, release):
    e = np.ones(n)
    a, r = int(attack * SR), int(release * SR)
    if a:
        e[:a] = np.linspace(0, 1, a)
    if r:
        e[-r:] *= np.linspace(1, 0, r)
    return e


def fft_band(x, lo, hi):
    """Brick-wall band-pass in the frequency domain (fine for short one-shots)."""
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / SR)
    spec[(f < lo) | (f > hi)] = 0
    return np.fft.irfft(spec, len(x))


def sweep_noise(rng, sec, f0, f1, q=6.0):
    """Noise through a band that sweeps f0 -> f1 (block-wise FFT band-pass)."""
    n = int(sec * SR)
    out = np.zeros(n)
    blk = 1024
    win = np.hanning(blk * 2)
    for i in range(0, n, blk):
        f = f0 * (f1 / f0) ** (i / max(1, n))
        seg = fft_band(rng.standard_normal(blk * 2), f * (1 - 1 / q), f * (1 + 1 / q)) * win
        j = min(n, i + blk * 2)
        out[i:j] += seg[:j - i]
    return out / (np.max(np.abs(out)) + 1e-9)


def tone(sec, f0, f1, harm=(1.0,), wobble=0.0):
    t = t_axis(sec)
    f = np.geomspace(f0, f1, len(t)) * (1 + wobble * np.sin(2 * np.pi * 29 * t))
    ph = 2 * np.pi * np.cumsum(f) / SR
    return sum(a * np.sin((k + 1) * ph) for k, a in enumerate(harm))


def place(track, sound, at, gain=1.0):
    i = int(at * SR)
    j = min(len(track), i + len(sound))
    track[i:j] += sound[:j - i] * gain


def norm(x, peak=0.95):
    return x * (peak / (np.max(np.abs(x)) + 1e-9))


def write(x, name, chain="loudnorm=I=-16:TP=-1.5"):
    os.makedirs(OUT, exist_ok=True)
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        path = tmp.name
    pcm = (np.clip(norm(x), -1, 1) * 32767).astype(np.int16)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    ogg.encode(path, os.path.join(OUT, name + ".ogg"), ["-af", chain, "-ac", "1"] if chain else ["-ac", "1"])
    os.remove(path)
    print("wrote", name)


# --- voice -----------------------------------------------------------------------------------------------------

def kokoro(text):
    from kokoro import KPipeline
    p = KPipeline(lang_code="a")
    parts = [np.asarray(r.audio, dtype=np.float32) for r in p(text, voice=VOICE, speed=SPEED)]
    return np.concatenate(parts), 24000


def load_raw(name, text, force):
    import soundfile as sf
    raw = os.path.join(RAW, name + ".wav")
    if force or not os.path.exists(raw):
        os.makedirs(RAW, exist_ok=True)
        audio, rate = kokoro(text)
        sf.write(raw, audio, rate)
    x, rate = sf.read(raw, dtype="float32")
    if rate != SR:
        x = np.interp(np.arange(int(len(x) * SR / rate)) * rate / SR, np.arange(len(x)), x).astype(np.float32)
    # trim silence
    idx = np.where(np.abs(x) > 0.01)[0]
    return x[max(0, idx[0] - 400):idx[-1] + 2000] if len(idx) else x


def vocoder(x, bands=24, carrier_hz=98.0):
    """Channel vocoder (STFT): the voice's spectral envelope imposed on a buzzy saw + noise carrier."""
    n_fft, hop = 1024, 256
    win = np.hanning(n_fft)
    pad = np.concatenate([np.zeros(n_fft), x, np.zeros(n_fft)])
    t = np.arange(len(pad)) / SR
    saw = 2 * ((carrier_hz * t) % 1.0) - 1
    saw += 0.5 * (2 * ((carrier_hz * 1.5 * t) % 1.0) - 1)       # a fifth above: the synth "chord"
    carrier = saw + 0.15 * np.random.default_rng(3).standard_normal(len(pad))
    out = np.zeros(len(pad))
    edges = np.geomspace(80, 8000, bands + 1)
    freqs = np.fft.rfftfreq(n_fft, 1 / SR)
    band_of = np.clip(np.searchsorted(edges, freqs) - 1, 0, bands - 1)
    for i in range(0, len(pad) - n_fft, hop):
        v = np.fft.rfft(pad[i:i + n_fft] * win)
        c = np.fft.rfft(carrier[i:i + n_fft] * win)
        ve = np.bincount(band_of, np.abs(v), bands) / np.maximum(1, np.bincount(band_of, None, bands))
        ce = np.bincount(band_of, np.abs(c), bands) / np.maximum(1, np.bincount(band_of, None, bands))
        gain = ve[band_of] / (ce[band_of] + 1e-6)
        out[i:i + n_fft] += np.fft.irfft(c * gain, n_fft) * win
    return out[n_fft:n_fft + len(x)]


def suit_voice(x):
    x = norm(x)
    t = np.arange(len(x)) / SR
    synth = norm(vocoder(x))
    d = int(0.0028 * SR)                                       # metal shell comb
    comb = x.copy()
    comb[d:] += 0.45 * x[:-d]
    ring = x * np.sin(2 * np.pi * 38 * t)
    return norm(0.72 * comb + 0.34 * synth + 0.08 * ring)


VOICE_CHAIN = ("highpass=f=220,lowpass=f=5200,equalizer=f=1800:t=q:w=1.0:g=4,"
               "acompressor=threshold=0.1:ratio=5:attack=3:release=90:makeup=2.5,"
               "aecho=0.8:0.4:18|37:0.25|0.15,apad=pad_dur=0.2,loudnorm=I=-15:TP=-1.5")


# --- effects ---------------------------------------------------------------------------------------------------

def repulsor(seed):
    rng = np.random.default_rng(seed)
    out = np.zeros(int(0.75 * SR))
    charge = tone(0.14, 900, 3200 + 300 * seed, (1.0, 0.3, 0.15), 0.01) * env(int(0.14 * SR), 0.1, 0.01)
    place(out, charge, 0.0, 0.35)
    zap = tone(0.5, 2600 + 200 * seed, 180, (1.0, 0.5, 0.35, 0.2), 0.03)
    zap *= np.exp(-t_axis(0.5) * 9)
    crack = rng.standard_normal(int(0.05 * SR)) * np.exp(-t_axis(0.05) * 70)
    thump = np.sin(2 * np.pi * 85 * t_axis(0.3)) * np.exp(-t_axis(0.3) * 16)
    place(out, zap, 0.13, 0.9)
    place(out, crack, 0.13, 0.7)
    place(out, thump, 0.13, 0.6)
    return out


def missile():
    rng = np.random.default_rng(21)
    out = np.zeros(int(0.9 * SR))
    pop = rng.standard_normal(int(0.03 * SR)) * np.exp(-t_axis(0.03) * 90)
    thump = np.sin(2 * np.pi * 70 * t_axis(0.25)) * np.exp(-t_axis(0.25) * 18)
    hiss = sweep_noise(rng, 0.8, 2500, 900, 2.5) * env(int(0.8 * SR), 0.02, 0.6)
    place(out, pop, 0.0, 0.9)
    place(out, thump, 0.0, 0.8)
    place(out, hiss, 0.02, 0.5)
    return out


def roar(rng, sec):
    """Thruster roar: low rumble + broadband hiss + a tonal jet whine."""
    n = int(sec * SR)
    rumble = fft_band(rng.standard_normal(n), 30, 260)
    hiss = fft_band(rng.standard_normal(n), 900, 9000)
    whine = tone(sec, 1450, 1500, (1.0, 0.4), 0.004)
    return norm(rumble) * 0.9 + norm(hiss) * 0.35 + whine * 0.06


def ignite():
    rng = np.random.default_rng(31)
    out = np.zeros(int(2.0 * SR))
    servo = tone(0.45, 300, 1400, (1.0, 0.4, 0.2), 0.02) * env(int(0.45 * SR), 0.05, 0.1)
    place(out, servo, 0.0, 0.25)
    for k, at in enumerate((0.28, 0.36)):                      # two boots catching
        pop = rng.standard_normal(int(0.04 * SR)) * np.exp(-t_axis(0.04) * 60)
        place(out, pop, at, 0.6 - 0.1 * k)
    r = roar(rng, 1.55)
    shape = np.minimum(1, t_axis(1.55) / 0.18) * np.exp(-np.maximum(0, t_axis(1.55) - 0.5) * 1.8)
    place(out, r * shape, 0.38, 0.9)
    boom = np.sin(2 * np.pi * 55 * t_axis(0.5)) * np.exp(-t_axis(0.5) * 7)
    place(out, boom, 0.4, 0.7)
    return out


def land():
    rng = np.random.default_rng(41)
    out = np.zeros(int(1.5 * SR))
    r = roar(rng, 0.7) * np.linspace(1, 0, int(0.7 * SR)) ** 1.5
    place(out, r, 0.0, 0.7)
    for at, f in ((0.62, 120), (0.70, 105)):                   # armoured boots: heavy thud + metal ring
        th = t_axis(0.5)
        thud = np.sin(2 * np.pi * f * th) * np.exp(-th * 14)
        ring = sum(np.sin(2 * np.pi * f * m * th) * np.exp(-th * (25 + 8 * m)) for m in (6.1, 9.3, 13.7)) * 0.25
        grit = fft_band(rng.standard_normal(len(th)), 200, 3000) * np.exp(-th * 30) * 0.3
        place(out, thud + ring + norm(grit) * 0.3, at, 0.9)
    settle = tone(0.35, 900, 350, (1.0, 0.3), 0.02) * env(int(0.35 * SR), 0.03, 0.15)
    place(out, settle, 0.85, 0.2)
    return out


def hover():
    """3 s seamless loop: render 4 s and crossfade the tail into the head."""
    rng = np.random.default_rng(51)
    loop, fade = 3.0, 1.0
    x = roar(rng, loop + fade)
    t = t_axis(loop + fade)
    x *= 1 + 0.08 * np.sin(2 * np.pi * 0.66 * t)               # slight surge, 2 cycles per loop
    n, f = int(loop * SR), int(fade * SR)
    head = x[:n].copy()
    ramp = np.linspace(0, 1, f)
    head[:f] = head[:f] * ramp + x[n:n + f] * (1 - ramp)
    return head


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--sfx", action="store_true", help="effects only")
    ap.add_argument("--force", action="store_true", help="re-generate raw voice takes")
    args = ap.parse_args()

    write(repulsor(1), "skyl-repulsor1")
    write(repulsor(2), "skyl-repulsor2")
    write(missile(), "skyl-missile")
    write(ignite(), "skyl-ignite")
    write(land(), "skyl-touchdown")
    write(hover(), "skyl-hover", "volume=0.6")  # no loudnorm: it would change the loop seam
    if args.sfx:
        return
    for name, text in LINES.items():
        write(suit_voice(load_raw(name, text, args.force)), name, VOICE_CHAIN)


if __name__ == "__main__":
    main()
