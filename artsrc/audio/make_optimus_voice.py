#!/usr/bin/env python3
"""
Optimus Prime's voice (rules/titans.yaml OPTI, audio/voices.yaml OptimusVoice) -> mods/rapx/audio/titans/opti-*.ogg.

An original voice, not the films' actor: macOS text-to-speech ("Daniel", a calm, deep British reading) pitched down
about four semitones, then made a robot: a faint ring modulation, a short metallic comb (the voice resonating in a
steel chest), a sub-octave layer for weight, warm lows and a big hall. The lines are written for the game.

  python3 artsrc/audio/make_optimus_voice.py
"""
import os
import subprocess
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ogg  # noqa: E402

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT = os.path.join(ROOT, "mods", "rapx", "audio", "titans")
SR = 44100
VOICE, RATE = "Daniel", 150
PITCH = 0.79  # about four semitones down, same speed

LINES = {
    "opti-select1": "Optimus Prime. Standing by.",
    "opti-select2": "I am here.",
    "opti-select3": "What are your orders?",
    "opti-move1": "Rolling out.",
    "opti-move2": "On my way.",
    "opti-move3": "Moving to position.",
    "opti-attack1": "Engaging the enemy.",
    "opti-attack2": "Open fire!",
    "opti-attack3": "Stand and fight.",
    "opti-transform": "Transform.",
    "opti-die": "I... will... return.",
}


def tts(text, path):
    aiff = path + ".aiff"
    subprocess.run(["say", "-v", VOICE, "-r", str(RATE), "-o", aiff, text.replace("...", " [[slnc 260]] ")],
                   check=True)
    # pitch down at the same speed, mono 44.1 kHz
    raw = subprocess.run(["ffmpeg", "-v", "error", "-i", aiff, "-af",
                          f"aresample={SR},asetrate={SR * PITCH:.0f},aresample={SR},atempo={1 / PITCH:.4f}",
                          "-ac", "1", "-f", "f32le", "-"], capture_output=True, check=True).stdout
    os.remove(aiff)
    return np.frombuffer(raw, dtype=np.float32).copy()


def robot(x):
    t = np.arange(len(x)) / SR
    x = x / (np.max(np.abs(x)) + 1e-9)
    ring = x * np.sin(2 * np.pi * 52 * t)                      # metallic ring modulation, faint
    d = int(0.0042 * SR)                                      # steel-chest comb resonance
    comb = x.copy()
    comb[d:] += 0.55 * x[:-d]
    # sub-octave weight: the same voice an octave down, quiet
    sub = np.interp(np.arange(len(x)) * 0.5, np.arange(len(x)), x)[:len(x)]
    y = 0.78 * comb + 0.16 * ring + 0.12 * sub
    return y / (np.max(np.abs(y)) + 1e-9)


def finish(x, out):
    with tempfile.NamedTemporaryFile(suffix=".f32", delete=False) as tmp:
        tmp.write(x.astype(np.float32).tobytes())
        raw = tmp.name
    wav = raw + ".wav"
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(SR), "-ac", "1", "-i", raw, "-af",
                    "highpass=f=70,lowshelf=g=5:f=160,equalizer=f=2600:t=q:w=1.2:g=3,"
                    "acompressor=threshold=0.12:ratio=4:attack=4:release=120:makeup=2.2,"
                    "aecho=0.85:0.55:60|130|240:0.30|0.20|0.12,apad=pad_dur=0.35,"
                    "loudnorm=I=-15:TP=-1.5", wav], check=True)
    ogg.encode(wav, out, ["-ac", "1"])
    os.remove(raw)
    os.remove(wav)


def main():
    os.makedirs(OUT, exist_ok=True)
    tmp = tempfile.mkdtemp()
    for name, text in LINES.items():
        finish(robot(tts(text, os.path.join(tmp, name))), os.path.join(OUT, name + ".ogg"))
        print("wrote", name, "-", text)


if __name__ == "__main__":
    main()
