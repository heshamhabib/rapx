#!/bin/sh
# Titans (rules/titans.yaml): render every pose of the giants, then pack one trimmed sheet per animation into
# mods/rapx/bits/hd/units/titans/<titan>-<anim>.png (sequences/titans.yaml). Rendering is resumable (existing frames
# are kept): delete render/<titan>/<anim>/ to redo an animation.
#   sh artsrc/units/titans/make.sh [godz|kong|opti|megt|bbee|scrm ...]
# godz and kong are posed by render_titan.py; the transformers play their own clips in render_transformer.py.
set -e
cd "$(dirname "$0")/../../.."
OUT=mods/rapx/bits/hd/units/titans
mkdir -p "$OUT"
for t in ${@:-godz kong mrex opti megt bbee scrm}; do
	case "$t" in
		godz|kong|mrex) script=render_titan.py ;;
		*) script=render_transformer.py ;;
	esac
	blender -b -P artsrc/units/meshes/$script -- "$t" "artsrc/units/titans/render/$t" 2>&1 | grep -E "size|done|Error|Traceback" || true
	for d in artsrc/units/titans/render/$t/*/; do
		a=$(basename "$d")
		PX_ALPHA_FLOOR=12 PX_SHEET_WIDTH=$([ "$t" = kong ] && echo 2048 || echo 4096) python3 artsrc/units/pack_trimmed.py "$OUT/$t-$a.png" "$d"
	done
done
