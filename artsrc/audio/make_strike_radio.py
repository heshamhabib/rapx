#!/usr/bin/env python3
"""
Strike package radio (IDEA-61): pilot / AWACS voice lines from strike_radio_lines.py, made with Gemini TTS and put
through a fighter-radio treatment, plus the cockpit warning tones the package plays under some calls.

  export GEMINI_API_KEY=...
  ~/.venvs/rapx-qwen-tts/bin/python artsrc/audio/make_strike_radio.py --local  # 1. local Qwen3-TTS takes (skips existing)
  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_strike_radio.py --takes      #    or Gemini takes (10 a day on free tier)
  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_strike_radio.py --process    # 2. radio treatment -> .ogg
  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_strike_radio.py --sfx        # 3. RWR / seeker tones -> .ogg
  ~/.venvs/rapx-tts/bin/python artsrc/audio/make_strike_radio.py --yaml       # 4. rules/strike-radio.yaml
  ... --takes --side union --only lead-pickle --force                         # redo some lines

Raw takes: assets/sounds/strike-radio/<side>/<key>[-v].wav (24 kHz mono, as Gemini returns them).
Game files: mods/rapx/audio/radio/strike/<side>/<key>[-v].ogg and .../strike/sfx/*.ogg.

The radio treatment, by speaker:
- AWACS: a clean wide-band link (300-3400 Hz), light compression, a touch of digital grit, faint static.
- Pilots: an oxygen-mask mic (boxy 1.1 kHz resonance and a tiny cavity echo), narrow band (350-2900 Hz), hard
  compression and soft clipping, the cockpit roar leaking into the mic, static. Stressed calls clip harder, carry
  louder static and drop out for a few milliseconds here and there.
- Everyone: the press-to-talk click and a moment of open carrier before the voice, and a squelch tail after it.
"""
import argparse
import os
import subprocess
import sys
import time

import numpy as np
import soundfile as sf

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(ROOT, "artsrc", "prompts"))
import ogg  # noqa: E402
import strike_radio_lines as L  # noqa: E402

RAW = os.path.join(ROOT, "assets", "sounds", "strike-radio")
GAME = os.path.join(ROOT, "mods", "rapx", "audio", "radio", "strike")
RATE = 24000
CLICK_SRC = os.path.join(HERE, "radio", "source", "alexis_gaming_cam-radio-338296.mp3")

PILOT = ("highpass=f=350,lowpass=f=2900,equalizer=f=1100:t=q:w=1.2:g=6,aecho=0.8:0.55:2.5:0.35,"
	"acompressor=threshold=-26dB:ratio=9:attack=1:release=40,asoftclip=type=atan:param={clip},"
	"highpass=f=380,lowpass=f=3000")
CHAINS = {
	"awacs": "highpass=f=300,lowpass=f=3400,acompressor=threshold=-20dB:ratio=4:attack=3:release=60,"
		"acrusher=bits=11:mix=0.25,highpass=f=300,lowpass=f=3400",
	"pilot": PILOT.format(clip=2),
	"stress": PILOT.format(clip=3),
}
# speaker/mood -> (chain, static dB, cockpit roar dB, dropouts)
TREATMENT = {
	"awacs": ("awacs", -40, None, 0),
	"pilot": ("pilot", -33, -30, 0),
	"stress": ("stress", -27, -25, 3),
}


def ff(*args):
	subprocess.run(["ffmpeg", "-loglevel", "error", "-y", *args], check=True)


def raw_path(side, key, v):
	return os.path.join(RAW, side, key + (f"-{v + 1}" if v else "") + ".wav")


def game_path(side, key, v):
	return os.path.join(GAME, side, key + (f"-{v + 1}" if v else "") + ".ogg")


# ---- 1. takes ----
def takes(args):
	import generate_sounds as g
	key = os.environ.get("GEMINI_API_KEY") or sys.exit("GEMINI_API_KEY is not set")
	for side in sides(args):
		todo = [j for j in L.jobs(side) if not args.only or j[0] in args.only.split(",")]
		for i, (k, v, text, speaker, mood) in enumerate(todo, 1):
			out = raw_path(side, k, v)
			if os.path.exists(out) and not args.force:
				continue
			style = L.STYLE[mood] + L.ACCENT[side]
			print(f"[{side} {i}/{len(todo)}] {os.path.basename(out)}: \"{text}\"", flush=True)
			wav = g.synthesize_with_retry(key, g.MODEL, L.VOICES[side][speaker], text, style)
			os.makedirs(os.path.dirname(out), exist_ok=True)
			open(out, "wb").write(wav)
			time.sleep(args.delay)


# ---- 1b. local takes (Qwen3-TTS: no daily limit; the Gemini free tier allows only 10 lines a day) ----
QWEN_DESIGN = "mlx-community/Qwen3-TTS-12Hz-1.7B-VoiceDesign-8bit"
QWEN_BASE = "mlx-community/Qwen3-TTS-12Hz-1.7B-Base-8bit"


def anchor_path(side, speaker, group):
	return os.path.join(RAW, "anchors", f"{side}-{speaker}-{group}.wav")


def qwen_audio(results):
	r = list(results)[-1]
	return np.asarray(r.audio, dtype=np.float32).squeeze(), int(getattr(r, "sample_rate", RATE))


def local_takes(args):
	import mlx.core as mx
	from mlx_audio.tts.utils import load_model

	# 1. One calm and one stressed anchor per speaker, designed from the description in strike_radio_lines.DESIGN
	model = None
	for side in sides(args):
		for i, (speaker, desc) in enumerate(L.DESIGN[side].items()):
			for group in ("normal", "stress"):
				out = anchor_path(side, speaker, group)
				if os.path.exists(out) and not args.redesign:
					continue
				model = model or load_model(QWEN_DESIGN)
				mx.random.seed(args.seed + i * 31 + (7 if group == "stress" else 0))
				instruct = desc + (L.DESIGN_STRESS if group == "stress" else "")
				audio, sr = qwen_audio(model.generate_voice_design(text=L.ANCHOR_TEXT[group], language="English",
					instruct=instruct))
				os.makedirs(os.path.dirname(out), exist_ok=True)
				sf.write(out, audio, sr, subtype="PCM_16")
				print(f"anchor {side}-{speaker}-{group}: {len(audio) / sr:.1f}s", flush=True)
	del model

	# 2. Every line cloned from its speaker's anchor (the stressed one for stressed calls)
	model = load_model(QWEN_BASE)
	for side in sides(args):
		todo = [j for j in L.jobs(side) if not args.only or j[0] in args.only.split(",")]
		for i, (k, v, text, speaker, mood) in enumerate(todo, 1):
			out = raw_path(side, k, v)
			if os.path.exists(out) and not args.force:
				continue
			group = "stress" if mood == "stress" else "normal"
			mx.random.seed(args.seed + i)
			audio, sr = qwen_audio(model.generate(text=text, ref_audio=anchor_path(side, speaker, group),
				ref_text=L.ANCHOR_TEXT[group]))
			os.makedirs(os.path.dirname(out), exist_ok=True)
			sf.write(out, audio, sr, subtype="PCM_16")
			print(f"[{side} {i}/{len(todo)}] {os.path.basename(out)} {len(audio) / sr:.1f}s \"{text}\"", flush=True)


# ---- 2. radio treatment ----
_fx = {}


def noise(color, seconds, seed, band):
	tmp = os.path.join(RAW, f"_noise_{color}_{seed}.wav")
	ff("-f", "lavfi", "-i", f"anoisesrc=color={color}:sample_rate={RATE}:duration={seconds}:seed={seed}", "-af", band, tmp)
	a = sf.read(tmp, dtype="float32")[0]
	os.remove(tmp)
	return a / (np.max(np.abs(a)) + 1e-9)


def radio_fx():
	if not _fx:
		os.makedirs(RAW, exist_ok=True)
		tmp = os.path.join(RAW, "_click.wav")
		trim = "silenceremove=start_periods=1:start_threshold=-42dB:start_silence=0.02"
		ff("-i", CLICK_SRC, "-ac", "1", "-ar", str(RATE), "-af", f"{trim},volume=-8dB", tmp)
		_fx["click"] = sf.read(tmp, dtype="float32")[0][: int(RATE * 0.16)]
		os.remove(tmp)
		_fx["static"] = noise("pink", 6, 7, "highpass=f=600,lowpass=f=3200")
		# Jet engine roar as an oxygen-mask mic hears it: low rumble with a faint turbine whine
		roar = noise("brown", 6, 11, "highpass=f=120,lowpass=f=900")
		t = np.arange(len(roar)) / RATE
		whine = 0.12 * np.sin(2 * np.pi * 1450 * t + 0.4 * np.sin(2 * np.pi * 0.7 * t))
		_fx["roar"] = (roar + whine) / 1.12
	return _fx


def process_one(side, key, v, speaker, mood, rng):
	src = raw_path(side, key, v)
	if not os.path.exists(src):
		return False
	kind = "awacs" if speaker == "awacs" else ("stress" if mood == "stress" else "pilot")
	chain, static_db, roar_db, drops = TREATMENT[kind]
	trim = ("silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.02,"
		"areverse,silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.06,areverse")
	tmp = os.path.join(RAW, "_proc.wav")
	ff("-i", src, "-af", f"aresample={RATE},{trim},{CHAINS[chain]}", "-ar", str(RATE), "-ac", "1", tmp)
	a = sf.read(tmp, dtype="float32")[0]
	a = a / (np.max(np.abs(a)) + 1e-9) * 0.85

	fx = radio_fx()
	pre, tail = int(RATE * 0.07), int(RATE * 0.14)
	body = np.concatenate([np.zeros(pre, "float32"), a, np.zeros(int(RATE * 0.03), "float32")])
	off = rng.integers(0, len(fx["static"]) - len(body) - tail - 1)
	bed = fx["static"][off:off + len(body)] * 10 ** ((static_db + rng.uniform(-2, 2)) / 20)
	if roar_db is not None:
		off = rng.integers(0, len(fx["roar"]) - len(body) - 1)
		bed = bed + fx["roar"][off:off + len(body)] * 10 ** (roar_db / 20)
	body = body + bed

	# Stressed calls break up: a few 20-60 ms holes where the signal drops to static
	for _ in range(drops):
		start = rng.integers(pre, max(pre + 1, len(body) - int(RATE * 0.1)))
		n = int(RATE * rng.uniform(0.02, 0.06))
		body[start:start + n] = fx["static"][:n] * 0.3

	squelch = fx["static"][:tail] * np.linspace(0.45, 0, tail)
	out = np.concatenate([fx["click"], body, squelch]).astype("float32")
	out = out / (np.max(np.abs(out)) + 1e-9) * 0.89
	fade = int(RATE * 0.008)
	out[-fade:] *= np.linspace(1, 0, fade)
	sf.write(tmp, out, RATE, subtype="PCM_16")
	dst = game_path(side, key, v)
	os.makedirs(os.path.dirname(dst), exist_ok=True)
	ogg.encode(tmp, dst, ["-af", "loudnorm=I=-16:TP=-1.5:LRA=7", "-ar", str(RATE), "-ac", "1"])
	os.remove(tmp)
	return True


def process(args):
	rng = np.random.default_rng(5)
	for side in sides(args):
		done = missing = 0
		for k, v, _, speaker, mood in L.jobs(side):
			if args.only and k not in args.only.split(","):
				continue
			if process_one(side, k, v, speaker, mood, rng):
				done += 1
			else:
				missing += 1
		print(f"{side}: {done} files processed, {missing} takes missing")


# ---- 3. cockpit tones ----
def tone_file(name, a, gain=0.5):
	a = np.asarray(a, "float32")
	fade = int(RATE * 0.005)
	a[:fade] *= np.linspace(0, 1, fade)
	a[-fade:] *= np.linspace(1, 0, fade)
	tmp = os.path.join(RAW, "_tone.wav")
	os.makedirs(RAW, exist_ok=True)
	sf.write(tmp, a / (np.max(np.abs(a)) + 1e-9) * gain, RATE, subtype="PCM_16")
	dst = os.path.join(GAME, "sfx", name + ".ogg")
	os.makedirs(os.path.dirname(dst), exist_ok=True)
	ogg.encode(tmp, dst, ["-af", "highpass=f=300,lowpass=f=4500"])
	os.remove(tmp)


def sfx(_args):
	t = lambda s: np.arange(int(RATE * s)) / RATE  # noqa: E731
	sq = lambda f, x: np.tanh(4 * np.sin(2 * np.pi * f * x))  # noqa: E731  soft square
	# New search radar: the radar warning receiver's short "deedle-deedle"
	beep = lambda f: np.concatenate([sq(f, t(0.045)), np.zeros(int(RATE * 0.012))])  # noqa: E731
	spike = np.concatenate([beep(1250), beep(1750)] * 3 + [np.zeros(int(RATE * 0.12))] + [beep(1250), beep(1750)] * 3)
	tone_file("rwr-spike", spike, 0.4)
	# Missile launch: fast high warble for 1.6 s
	x = t(1.6)
	f = np.where((x * 12).astype(int) % 2 == 0, 1050, 1650)
	tone_file("rwr-launch", np.tanh(4 * np.sin(2 * np.pi * np.cumsum(f) / RATE)), 0.45)
	# Heat-seeker growl rising to the lock tone
	x = t(1.1)
	growl = np.sin(2 * np.pi * (700 + 500 * np.clip(x / 0.7, 0, 1)) * x) * (0.6 + 0.4 * np.sin(2 * np.pi * 31 * x))
	growl += 0.15 * np.random.default_rng(3).normal(size=len(x))
	tone_file("seeker-tone", growl, 0.35)
	print("wrote rwr-spike, rwr-launch, seeker-tone")


# ---- 4. yaml ----
FACTIONS = {
	"union": "allies, usa, england, france, germany, japan, southkorea, italy, egypt",
	"vanguard": "soviet, russia, ukraine, cuba, india, china, turkey, pakistan, iran",
}


def write_yaml(_args):
	out = ["# GENERATED by artsrc/audio/make_strike_radio.py --yaml (lines in strike_radio_lines.py).",
		"# Strike package radio nets (IDEA-61): one per side; PxStrikePackages picks the net by the player's faction.", "",
		"World:"]
	for side in L.LINES:
		out += [f"\tPxStrikeRadio@{side}:", f"\t\tFactions: {FACTIONS[side]}",
			f"\t\tPrefix: ra|audio/radio/strike/{side}/", "\t\tSfxPrefix: ra|audio/radio/strike/sfx/",
			f"\t\tCallsigns: {', '.join(L.CALLSIGNS[side])}", "\t\tLines:"]
		files = {}
		for k, v, *_ in L.jobs(side):
			if os.path.exists(game_path(side, k, v)):
				files.setdefault(k, []).append(os.path.basename(game_path(side, k, v)))
		out += [f"\t\t\t{k}: {', '.join(fs)}" for k, fs in files.items()]
		total = sum(1 for _ in L.jobs(side))
		print(f"{side}: {sum(len(f) for f in files.values())}/{total} files listed")
	path = os.path.join(ROOT, "mods", "rapx", "rules", "strike-radio.yaml")
	open(path, "w", encoding="utf-8").write("\n".join(out) + "\n")
	print("wrote", os.path.relpath(path, ROOT))


def sides(args):
	return [args.side] if args.side else list(L.LINES)


def main():
	ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
	ap.add_argument("--takes", action="store_true", help="Gemini takes (free tier: 10 a day)")
	ap.add_argument("--local", action="store_true", help="local Qwen3-TTS takes (rapx-qwen-tts venv)")
	ap.add_argument("--redesign", action="store_true", help="--local: design the speaker anchors again")
	ap.add_argument("--seed", type=int, default=21)
	ap.add_argument("--process", action="store_true")
	ap.add_argument("--sfx", action="store_true")
	ap.add_argument("--yaml", action="store_true")
	ap.add_argument("--side", choices=list(L.LINES))
	ap.add_argument("--only", help="keys, comma separated (e.g. lead-pickle,awacs-bandits-2)")
	ap.add_argument("--force", action="store_true")
	ap.add_argument("--delay", type=float, default=0.5)
	args = ap.parse_args()
	if not (args.takes or args.local or args.process or args.sfx or args.yaml):
		ap.error("pick at least one step")
	for step, fn in (("takes", takes), ("local", local_takes), ("process", process), ("sfx", sfx), ("yaml", write_yaml)):
		if getattr(args, step):
			fn(args)


if __name__ == "__main__":
	main()
