#!/bin/sh
# Sky Lancer test (IDEA-53: PxFlightToggle, WithPxThrusterFx, flight sequences): starts a skirmish on Agenda with a
# Sky Lancer east of your base. It takes off (F: crouch, thruster charge, lift-off blast), hovers, flies a few cells
# (fly pose), then lands (F: touchdown dust, land sequence); screenshots follow it. Shots land in ~/Library/Application Support/OpenRA/Screenshots/rapx/<version>/.
#
#   sh tools/test-skylancer.sh          (from the repo root)
#
# Your saved skirmish lobby and settings.yaml are backed up and restored when the game closes.
set -e
ROOT=$(cd "$(dirname "$0")/.." && pwd)
SUPPORT_DIR="${HOME}/Library/Application Support/OpenRA"
SKIRMISH="${SUPPORT_DIR}/skirmish.rapx.yaml"
SETTINGS="${SUPPORT_DIR}/settings.yaml"
# The UID changes whenever the map is edited: compute it, a stale one silently loads another map
AGENDA=$(python3 "${ROOT}/tools/map_uid.py" "${ROOT}/mods/rapx/maps/agenda.oramap")

mkdir -p "${SUPPORT_DIR}"
[ -f "${SKIRMISH}" ] && cp "${SKIRMISH}" "${SKIRMISH}.before-skylancer"
[ -f "${SETTINGS}" ] && cp "${SETTINGS}" "${SETTINGS}.before-skylancer"
restore() {
	if [ -f "${SKIRMISH}.before-skylancer" ]; then mv "${SKIRMISH}.before-skylancer" "${SKIRMISH}"; else rm -f "${SKIRMISH}"; fi
	if [ -f "${SETTINGS}.before-skylancer" ]; then mv "${SETTINGS}.before-skylancer" "${SETTINGS}"; fi
}
trap restore EXIT INT TERM

# Agenda, you on spawn 1 (36,48), one easy bot far away on spawn 2 (92,48)
python3 - "${SKIRMISH}" "${AGENDA}" <<'PYEOF'
import os, sys
path, uid = sys.argv[1], sys.argv[2]
old = open(path).read().splitlines() if os.path.exists(path) else []
options = []
inside = False
for line in old:
    if line.startswith("Options:"):
        inside = True
        continue
    if inside and line.startswith("\t"):
        options.append(line)
        continue
    inside = False
out = ["Map: " + uid, "Options:"] + options + [
    "Player: Multi0", "\tColor: 1E3CD2", "\tFaction: usa", "\tSpawnPoint: 1", "\tTeam: 0", "\tHandicap: 0",
    "Bots:", "\teasy: Multi1", "\t\tColor: F25FA0", "\t\tFaction: turkey", "\t\tSpawnPoint: 2", "\t\tTeam: 0",
    "\t\tHandicap: 0"]
open(path, "w").write("\n".join(out) + "\n")
PYEOF

# A Sky Lancer on foot near the base
export RAPX_SPAWN="skyl@+5,+1"
export RAPX_WEATHER=Clear
export RAPX_TEST_EXTRA="37000:focus skyl 2;37500:shot;38000:order PxFlightToggle skyl +5,+1;38250:shot;38500:shot;\
39000:shot;39600:shot;41000:shot;42000:order Move skyl.air +9,+3;42500:follow skyl.air;43000:shot;44500:shot;\
46000:order PxFlightToggle skyl.air +9,+3;46600:shot;47400:shot;48200:shot;49000:shot;51000:shot;53000:quit"

sh "${ROOT}/launch-game-test.sh" --start
