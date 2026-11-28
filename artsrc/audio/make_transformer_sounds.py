#!/usr/bin/env python3
"""
Transformer titan sounds (rules/titans.yaml ^Transformer) -> mods/rapx/audio/titans/. All synthesised here (numpy), no
recordings, nothing taken from the films:

  transform-robot1/2    vehicle -> robot, in the films' style (made here, not taken from them): a cascade of ratchet
                        clicks, servo sweeps rising, sliding plates, locks that speed up into a final triple lock and a
                        bass boom, in a metallic room (two takes, so back-to-back transformations differ)
  transform-vehicle1/2  robot -> vehicle: the same, quicker (1.1 s) and falling
  transform1/2          the plain version for the other transformers (same design, rising)
  transformer-blast     an energy shot: a falling, ringing zap
  transformer-cannon    Megatron's fusion cannon: a charge whine into a deep, wide blast
  transformer-drive     the vehicle engine, a seamless loop (AmbientSound while driving)
  transformer-jet       Starscream's jet engine, a seamless loop

  python3 artsrc/audio/make_transformer_sounds.py
"""
import os
import sys
import tempfile
import wave

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ogg  # noqa: E402

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "mods", "rapx", "audio", "titans")
SR = 44100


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


def lowpass(x, cutoff):
    """One-pole low-pass (cheap, smooth)."""
    a = np.exp(-2 * np.pi * cutoff / SR)
    y = np.empty_like(x)
    acc = 0.0
    for i, v in enumerate(x):
        acc = (1 - a) * v + a * acc
        y[i] = acc
    return y


def resonator(x, freq, decay):
    """Two-pole resonance: a struck metal plate ringing at freq."""
    r = np.exp(-1 / (decay * SR))
    c = 2 * r * np.cos(2 * np.pi * freq / SR)
    y = np.zeros_like(x)
    for i in range(2, len(x)):
        y[i] = x[i] + c * y[i - 1] - r * r * y[i - 2]
    return y / (np.max(np.abs(y)) + 1e-9)


def servo(sec, f0, f1, rng):
    t = t_axis(sec)
    f = np.geomspace(f0, f1, len(t)) * (1 + 0.012 * np.sin(2 * np.pi * 37 * t))
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = 0.6 * np.sign(np.sin(ph)) * 0.35 + 0.5 * np.sin(ph) + 0.25 * np.sin(2 * ph + 0.3)
    x += 0.08 * rng.standard_normal(len(t))
    return lowpass(x, 3200) * env(len(t), 0.04, sec * 0.4)


def clank(rng, freq, decay, gain=1.0):
    hit = np.zeros(int(decay * 6 * SR))
    burst = rng.standard_normal(int(0.004 * SR)) * np.linspace(1, 0, int(0.004 * SR))
    hit[:len(burst)] = burst
    ring = resonator(hit, freq, decay) * 0.7 + resonator(hit, freq * 2.76, decay * 0.5) * 0.35
    th = np.arange(len(hit)) / SR
    thump = np.sin(2 * np.pi * 70 * th) * np.exp(-th * 22) * 0.8
    return (ring + thump) * gain


def place(track, sound, at):
    i = int(at * SR)
    j = min(len(track), i + len(sound))
    track[i:j] += sound[:j - i]


def slide(rng, sec, f0, f1, gain):
    """A metal plate sliding over another: noise through a resonance that sweeps from f0 to f1, in short chunks."""
    n = int(sec * SR)
    noise = rng.standard_normal(n)
    out = np.zeros(n)
    chunk = int(0.02 * SR)
    for i in range(0, n, chunk):
        f = f0 * (f1 / f0) ** (i / n)
        seg = noise[i:i + chunk]
        out[i:i + len(seg)] = resonator(seg, f, 0.004) * 0.6 + lowpass(seg, f * 1.5) * 0.4
    return out * env(n, 0.03, sec * 0.5) * gain


def whoosh(sec, rising, gain):
    rng = np.random.default_rng(11)
    n = int(sec * SR)
    x = rng.standard_normal(n)
    cut = np.linspace(400, 5000, n) if rising else np.linspace(5000, 400, n)
    y = np.zeros(n)
    acc, step = 0.0, 64
    for i in range(0, n, step):
        a = np.exp(-2 * np.pi * cut[i] / SR)
        for j in range(i, min(n, i + step)):
            acc = (1 - a) * x[j] + a * acc
            y[j] = acc
    shape = np.sin(np.linspace(0, np.pi, n)) ** 1.5
    return y * shape * gain


def boom(gain):
    t = t_axis(0.9)
    return (np.sin(2 * np.pi * np.cumsum(55 * np.exp(-t * 2.5) + 28) / SR) * np.exp(-t * 4.5)) * gain


def reverb(x, sec=0.55, wet=0.28):
    """A metallic room: an exponentially decaying noise tail with a few early reflections, convolved by FFT."""
    rng = np.random.default_rng(13)
    n = int(sec * SR)
    ir = rng.standard_normal(n) * np.exp(-np.arange(n) / (0.12 * SR))
    for d, g in ((0.011, 0.5), (0.019, 0.35), (0.031, 0.25)):
        ir[int(d * SR)] += g * 8
    ir /= np.sqrt(np.sum(ir ** 2))
    m = len(x) + n
    tail = np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(ir, m), m)
    out = np.zeros(m)
    out[:len(x)] = x
    return out + wet * tail / (np.max(np.abs(tail)) + 1e-9) * np.max(np.abs(x))


def transform(seed, to_robot=True):
    """The film-style transformation: a cascade of ratchets, servo sweeps, sliding plates and locks that speed up into
    a final triple lock and a bass boom. to_robot: rising, about 2 s; otherwise a quicker, falling 1.1 s."""
    rng = np.random.default_rng(seed)
    sec = 2.1 if to_robot else 1.15
    track = np.zeros(int((sec + 0.8) * SR))
    k = 1 if to_robot else -1
    place(track, whoosh(sec * 0.9, to_robot, 0.35), 0.0)
    # servos: overlapping motors sweeping up (or down), each with its own gear whine
    for i in range(5 if to_robot else 3):
        f0, f1 = 220 + 70 * i, 1300 + 260 * i
        a, b = (f0, f1) if to_robot else (f1, f0)
        place(track, servo(sec * (0.32 + 0.05 * i), a, b, rng) * 0.42, sec * 0.06 + i * sec * 0.15)
    # sliding plates
    for i in range(4 if to_robot else 2):
        f0, f1 = 900 + 400 * i, 2800 + 300 * i
        place(track, slide(rng, sec * 0.22, f0 if to_robot else f1, f1 if to_robot else f0, 0.35),
              sec * (0.12 + 0.2 * i))
    # the ratchet cascade: dense, quick clicks that bunch up in the middle
    clicks = 90 if to_robot else 45
    for i in range(clicks):
        u = rng.beta(2.2, 2.2)
        place(track, clank(rng, rng.uniform(1800, 4600), 0.006, rng.uniform(0.12, 0.3)), u * sec * 0.9)
    # heavy locks speeding up towards the end, then the final "chk-chk-chhk" and the boom
    locks = [0.30, 0.52, 0.68, 0.80, 0.88] if to_robot else [0.35, 0.62, 0.78]
    for j, at in enumerate(locks):
        place(track, clank(rng, rng.uniform(260, 480), 0.07, 0.75), at * sec)
    end = sec * 0.93
    for j, (dt, f, g) in enumerate(((0.0, 520, 0.9), (0.075, 430, 0.95), (0.16, 300, 1.25))):
        place(track, clank(rng, f, 0.09 + 0.03 * j, g), end + dt)
    place(track, boom(1.1 if to_robot else 0.7), end + 0.16)
    _ = k
    return reverb(track)


def blast():
    rng = np.random.default_rng(3)
    t = t_axis(0.45)
    f = 1900 * np.exp(-t * 7) + 180
    x = np.sin(2 * np.pi * np.cumsum(f) / SR) + 0.4 * np.sin(4 * np.pi * np.cumsum(f) / SR)
    x += 0.25 * rng.standard_normal(len(t)) * np.exp(-t * 30)
    return x * np.exp(-t * 6.5)


def cannon():
    rng = np.random.default_rng(5)
    charge = servo(0.4, 300, 2400, rng) * 0.35
    t = t_axis(1.6)
    boom = lowpass(rng.standard_normal(len(t)), 900) * np.exp(-t * 3.2) * 3.0
    boom += np.sin(2 * np.pi * np.cumsum(70 * np.exp(-t * 1.5) + 30) / SR) * np.exp(-t * 2.5) * 0.9
    track = np.zeros(int(2.0 * SR))
    place(track, charge, 0)
    place(track, boom, 0.36)
    return track


def loop(sec, make):
    """A seamless loop: render a bit longer and cross-fade the tail into the head."""
    x = make(sec + 0.3)
    n = int(sec * SR)
    fade = min(int(0.3 * SR), len(x) - n)
    out = x[:n].copy()
    w = np.linspace(0, 1, fade)
    out[:fade] = x[n:n + fade] * (1 - w) + out[:fade] * w
    return out


def drive(sec):
    rng = np.random.default_rng(7)
    t = t_axis(sec)
    f = 46 * (1 + 0.03 * np.sin(2 * np.pi * 0.7 * t))
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = 0.7 * np.sin(ph) + 0.5 * np.sign(np.sin(ph * 2)) * 0.3 + 0.3 * np.sin(ph * 3)
    x += 0.15 * lowpass(rng.standard_normal(len(t)), 400)
    return lowpass(x, 700)


def jet(sec):
    rng = np.random.default_rng(9)
    t = t_axis(sec)
    roar = lowpass(rng.standard_normal(len(t)), 1800) * 1.2
    whine = 0.18 * np.sin(2 * np.pi * 3100 * t + 0.4 * np.sin(2 * np.pi * 0.5 * t))
    return roar + whine


def write(name, x, peak=0.9):
    x = x / (np.max(np.abs(x)) + 1e-9) * peak
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        path = tmp.name
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype(np.int16).tobytes())
    ogg.encode(path, os.path.join(OUT, name + ".ogg"))
    os.remove(path)
    print("wrote", name)


def main():
    os.makedirs(OUT, exist_ok=True)
    write("transform1", transform(1))
    write("transform2", transform(2))
    write("transform-robot1", transform(3, True))
    write("transform-robot2", transform(4, True))
    write("transform-vehicle1", transform(5, False))
    write("transform-vehicle2", transform(6, False))
    write("transformer-blast", blast(), 0.8)
    write("transformer-cannon", cannon())
    write("transformer-drive", loop(2.0, drive), 0.5)
    write("transformer-jet", loop(2.0, jet), 0.45)


if __name__ == "__main__":
    main()
