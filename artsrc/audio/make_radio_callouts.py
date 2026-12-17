#!/usr/bin/env python3
"""Builds the USA radio call-outs (mods/rapx/audio/radio/usa/*.ogg) played by PxRadioChatter.

Each line is cut from the source recordings in artsrc/audio/radio/source (see SOURCE.md there), gets the short radio
click in front, is levelled to the announcer's loudness (-16 LUFS; the pack is ~9 dB louder) and saved as mono Ogg.

Run:  python3 artsrc/audio/make_radio_callouts.py
"""

import os
import re
import subprocess
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ogg  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC = os.path.join(ROOT, 'artsrc', 'audio', 'radio', 'source')
OUT = os.path.join(ROOT, 'mods', 'rapx', 'audio', 'radio', 'usa')

PACK = 'voicebosch-radio-soldier-announcer-pack-197724.mp3'
CLICK = 'alexis_gaming_cam-radio-338296.mp3'

# output name: (source file, start, end in seconds or None for the whole file), spoken line in the comment
LINES = {
	'tango-down': (PACK, 10.67, 11.86),  # "Tango down."
	'target-neutralized': (PACK, 24.37, 25.88),  # "Target neutralized."
	'sniper-down': (PACK, 44.33, 45.45),  # "Sniper down."
	'chopper-down': (PACK, 38.00, 39.41),  # "Enemy chopper down."
	'heli-inbound': (PACK, 20.64, 22.43),  # "Enemy helicopter inbound."
	'uav-overhead': (PACK, 27.75, 29.55),  # "Enemy UAV overhead."
	'hostiles-inbound': (PACK, 3.89, 5.25),  # "Hostiles inbound."
	'enemy-on-the-move': (PACK, 50.42, 51.67),  # "Enemy on the move."
	'air-support-inbound': (PACK, 66.96, 68.37),  # "Air support inbound."
	'artillery-inbound': (PACK, 31.49, 33.15),  # "Artillery strike inbound."
	'losing-ground': (PACK, 47.33, 48.60),  # "We're losing ground."
	'good-work': (PACK, 41.27, 42.45),  # "Good work, soldier."
	'fire-at-will': (PACK, 76.62, 77.83),  # "Fire at will."
	'engaging-enemy': ('applehillstudios-military-radio-voice-engaging-enemy-543326.mp3', None, None),
	'send-cavalry': ('applehillstudios-military-radio-voice-send-in-the-calvary-543329.mp3', None, None),
}

LOUDNESS = -16
CLICK_GAIN_DB = -8


def run(*args):
	subprocess.run(['ffmpeg', '-v', 'error', '-y', *args], check=True)


def loudness(path):
	err = subprocess.run(['ffmpeg', '-nostats', '-i', path, '-af', 'ebur128', '-f', 'null', '-'],
		capture_output=True, text=True).stderr
	return float(re.findall(r'I:\s+(-?[\d.]+) LUFS', err)[-1])


def main():
	os.makedirs(OUT, exist_ok=True)
	with tempfile.TemporaryDirectory() as tmp:
		click = os.path.join(tmp, 'click.wav')
		run('-i', os.path.join(SRC, CLICK), '-ac', '1', '-ar', '24000', '-af', f'volume={CLICK_GAIN_DB}dB', click)
		for name, (src, start, end) in LINES.items():
			line = os.path.join(tmp, name + '.wav')
			cut = ['-ss', f'{start:.2f}', '-to', f'{end:.2f}'] if start is not None else []
			# Trim leading/trailing silence of the single-line files, level the voice, mono 24 kHz like the announcer
			raw = os.path.join(tmp, name + '-raw.wav')
			run('-i', os.path.join(SRC, src), *cut, '-ac', '1', '-ar', '24000', '-af',
				'silenceremove=start_periods=1:start_threshold=-45dB,areverse,'
				'silenceremove=start_periods=1:start_threshold=-45dB,areverse', raw)
			gain = LOUDNESS - loudness(raw)
			run('-i', raw, '-af', f'volume={gain:.1f}dB,alimiter=limit=0.9', line)
			joined = os.path.join(tmp, name + '-click.wav')
			run('-i', click, '-i', line, '-filter_complex', '[0][1]concat=n=2:v=0:a=1', '-ac', '1', joined)
			out = os.path.join(OUT, name + '.ogg')
			ogg.encode(joined, out)
			print(out)


if __name__ == '__main__':
	main()
