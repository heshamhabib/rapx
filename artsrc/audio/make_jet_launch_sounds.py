#!/usr/bin/env python3
"""Jet missile and rocket-pod launch sounds, cut from a real rocket-launch recording (replaces RA's missile1/missile6).

The source (aircraft/source/pixabay-76003-rocket-launch.mp3) holds three launches, each a sharp ignition and a long
roar. Each one becomes:
  - mods/rapx/audio/aircraft/jet-launch1-3.ogg: ignition + ~2 s of roar, for the air-to-air and air-to-ground missiles
  - mods/rapx/audio/aircraft/jet-rocket1-3.ogg: ignition + a short tail, for rocket pods (they fire several a second)
Mono, peak-normalised, tail faded out. Encoded as Ogg (artsrc/audio/ogg.py; never MP3).
"""
import os

from ogg import encode

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, 'aircraft', 'source', 'pixabay-76003-rocket-launch.mp3')
OUT = os.path.join(HERE, '..', '..', 'mods', 'rapx', 'audio', 'aircraft')

ONSETS = [0.55, 7.30, 19.04]  # where each launch's ignition starts (silencedetect at -50 dB)


def cut(onset, seconds, fade, out):
    encode(SRC, out, ["-af", f"atrim={onset}:{onset + seconds},asetpts=PTS-STARTPTS,afade=t=in:d=0.005,"
                            f"afade=t=out:st={seconds - fade}:d={fade},loudnorm=I=-14:TP=-1.5,aresample=22050",
                      "-ac", "1"])
    print(os.path.basename(out))


if __name__ == '__main__':
    for i, onset in enumerate(ONSETS, 1):
        cut(onset, 2.4, 1.2, os.path.join(OUT, f'jet-launch{i}.ogg'))
        cut(onset, 0.9, 0.5, os.path.join(OUT, f'jet-rocket{i}.ogg'))
