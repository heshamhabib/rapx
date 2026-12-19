"""
Radio lines for strike packages (IDEA-61, OpenRA.Mods.RAPX/Traits/World/PxStrikePackages.cs). One cast per side:
Union (English, NATO brevity) and Vanguard (the same calls in Russian-accented English). make_strike_radio.py turns
them into game files and rules/strike-radio.yaml.

Keys are "<speaker>-<event>" and must match the code. Lines with "{cs}" are made once per callsign; lines with "{n}"
once per clock position 1-12 (said as "two o'clock"). Several texts for one key = random variants in game.
Mood "stress" = shouted under G, with heavier radio break-up.
"""

CLOCK = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"]

# (speaker, event, [texts], mood)
LINES = {
	"union": [
		("awacs", "cleared", ["{CS} flight, Overlord. You are cleared hot on the target. Push when ready."], "calm"),
		("awacs", "picture-hot", ["Overlord. Be advised, SAM sites along your route."], "calm"),
		("awacs", "picture-clean", ["Overlord, picture clean. No threats on your route."], "calm"),
		("awacs", "hold", ["Strike package, hold. Weasels go in first to clear the SAMs."], "calm"),
		("awacs", "corridor", ["Overlord copies, SAM threat is down. The corridor is open."], "calm"),
		("awacs", "push", ["Strike package, push, push! You are cleared in."], "calm"),
		("awacs", "good-hits", ["Overlord copies, good hits. Target destroyed."], "calm"),
		("awacs", "complete", ["{CS} flight, Overlord. Package complete. All players, return to base."], "calm"),
		("awacs", "lost", ["Overlord copies. We lost one. Stay sharp."], "calm"),
		("awacs", "bandits", ["Overlord. Bandits, bandits! {N} o'clock, closing fast!"], "alert"),
		("lead", "rolling", ["{CS} One, cleared hot. Rolling now."], "pilot"),
		("lead", "waypoint", ["Passing the waypoint, coming around.", "Waypoint. Turning onto the next leg."], "pilot"),
		("lead", "ip", ["IP inbound. Thirty seconds to target."], "pilot"),
		("lead", "in-hot", ["In hot!", "Lead is in hot. Master arm on."], "pilot"),
		("lead", "pickle", ["Pickle, pickle! Bombs away.", "Bombs away!"], "pilot"),
		("lead", "rifle", ["Rifle, rifle!", "Rifle! Missile away."], "pilot"),
		("lead", "guns", ["Guns, guns!"], "pilot"),
		("lead", "shack", ["Shack! Direct hit!", "Shack! Target is burning."], "pilot"),
		("lead", "reattack", ["Target still standing. Coming around for another pass."], "pilot"),
		("lead", "off-target", ["Off target. Egressing, heading home."], "pilot"),
		("lead", "winchester", ["Winchester. Out of weapons, returning to base."], "pilot"),
		("lead", "mud", ["Mud spike, {N} o'clock! SAM radar is tracking us."], "pilot"),
		("lead", "sam-launch", ["SAM launch, SAM launch! Defending! Chaff, flares!", "Missile in the air! Breaking left!"], "stress"),
		("lead", "hit", ["I'm hit! I'm hit! Still flying.", "Taking damage! I've lost hydraulics!"], "stress"),
		("lead", "down-wing", ["Two is down! I've lost my wingman!"], "stress"),
		("lead", "eject", ["Eject, eject, eject!"], "stress"),
		("wing", "two", ["Two.", "Two, rolling."], "wing"),
		("wing", "in-hot", ["Two, in hot."], "wing"),
		("wing", "pickle", ["Two, bombs away."], "wing"),
		("wing", "rifle", ["Two, rifle!"], "wing"),
		("wing", "guns", ["Two, guns, guns."], "wing"),
		("wing", "winchester", ["Two, Winchester."], "wing"),
		("wing", "sam-launch", ["Two is defending! Missile on me!"], "stress"),
		("wing", "hit", ["Two is hit! I'm hit!"], "stress"),
		("wing", "down-lead", ["Lead is down! Lead is down! No chute!"], "stress"),
		("wing", "eject", ["Two is punching out! Eject, eject!"], "stress"),
		("sead", "in", ["Weasel One, pushing ahead to hunt the SAMs. Magnum on my call."], "sead"),
		("sead", "magnum", ["Magnum! Magnum!", "Weasel, Magnum!"], "sead"),
		("sead", "mud", ["Mud spike! SAM radar is up, I've got him."], "sead"),
		("sead", "sam-down", ["Weasel, SAM site is down!", "Good kill! The SAM radar is off the air."], "sead"),
		("sead", "winchester", ["Weasel, Winchester. The corridor is yours."], "sead"),
		("sead", "sam-launch", ["SAM launch! Weasel defending!"], "stress"),
		("sead", "hit", ["Weasel is hit!"], "stress"),
		("escort", "up", ["Eagle flight airborne. Sweeping ahead of the package."], "escort"),
		("escort", "engaged", ["Eagle, engaged!", "Tally bandits! Eagle engaging!"], "escort"),
		("escort", "fox2", ["Fox two!", "Eagle, fox two!"], "escort"),
		("escort", "fox3", ["Fox three!", "Eagle, fox three!"], "escort"),
		("escort", "guns", ["Guns, guns!"], "escort"),
		("escort", "splash", ["Splash one! Splash one!", "Splash! Bandit is going down."], "escort"),
		("escort", "winchester", ["Eagle, Winchester. Heading home."], "escort"),
		("escort", "sam-launch", ["Missile on me! Eagle defending!"], "stress"),
		("escort", "hit", ["Eagle is hit!"], "stress"),
	],
	"vanguard": [
		("awacs", "cleared", ["{CS} group, this is Granit. Target confirmed. You are cleared to attack."], "calm"),
		("awacs", "picture-hot", ["Granit. Warning, enemy SAM sites on your route."], "calm"),
		("awacs", "picture-clean", ["Granit. Air is clean. No threats on your route."], "calm"),
		("awacs", "hold", ["Strike group, hold. Kinzhal goes first to kill the SAMs."], "calm"),
		("awacs", "corridor", ["Granit confirms, SAM is destroyed. The corridor is open."], "calm"),
		("awacs", "push", ["Strike group, go, go! You are cleared in."], "calm"),
		("awacs", "good-hits", ["Granit confirms. Target destroyed. Good work."], "calm"),
		("awacs", "complete", ["{CS} group, Granit. Mission complete. All aircraft, return to base."], "calm"),
		("awacs", "lost", ["Granit. We have lost an aircraft. Stay focused."], "calm"),
		("awacs", "bandits", ["Granit. Enemy fighters! {N} o'clock, closing fast!"], "alert"),
		("lead", "rolling", ["{CS} One, understood. Taking off now."], "pilot"),
		("lead", "waypoint", ["Waypoint passed. Turning.", "Next leg. Turning now."], "pilot"),
		("lead", "ip", ["On attack course. Thirty seconds to target."], "pilot"),
		("lead", "in-hot", ["Attacking!", "Lead attacking. Weapons armed."], "pilot"),
		("lead", "pickle", ["Bombs released!", "Bombs away!"], "pilot"),
		("lead", "rifle", ["Missile launched!", "Launch! Missile away."], "pilot"),
		("lead", "guns", ["Cannon, cannon!"], "pilot"),
		("lead", "shack", ["Direct hit! Target is burning!", "Hit! Target destroyed!"], "pilot"),
		("lead", "reattack", ["Target still standing. Coming around again."], "pilot"),
		("lead", "off-target", ["Attack complete. Leaving the target, going home."], "pilot"),
		("lead", "winchester", ["Weapons empty. Returning to base."], "pilot"),
		("lead", "mud", ["Radar warning, {N} o'clock! SAM is tracking us."], "pilot"),
		("lead", "sam-launch", ["Missile launch! Evading! Flares, flares!", "Missile in the air! Breaking left!"], "stress"),
		("lead", "hit", ["I am hit! I am hit! Still flying.", "Damage! I have lost hydraulics!"], "stress"),
		("lead", "down-wing", ["Two is down! I have lost my wingman!"], "stress"),
		("lead", "eject", ["Eject, eject, eject!"], "stress"),
		("wing", "two", ["Two, understood.", "Two, taking off."], "wing"),
		("wing", "in-hot", ["Two, attacking."], "wing"),
		("wing", "pickle", ["Two, bombs released."], "wing"),
		("wing", "rifle", ["Two, launch!"], "wing"),
		("wing", "guns", ["Two, cannon!"], "wing"),
		("wing", "winchester", ["Two, weapons empty."], "wing"),
		("wing", "sam-launch", ["Two evading! Missile on me!"], "stress"),
		("wing", "hit", ["Two is hit! I am hit!"], "stress"),
		("wing", "down-lead", ["Leader is down! Leader is down! No parachute!"], "stress"),
		("wing", "eject", ["Two ejecting! Eject, eject!"], "stress"),
		("sead", "in", ["Kinzhal One, going ahead to hunt the SAMs."], "sead"),
		("sead", "magnum", ["Anti-radar missile away!", "Kinzhal, launch! Anti-radar!"], "sead"),
		("sead", "mud", ["Radar warning! SAM radar is on, I see him."], "sead"),
		("sead", "sam-down", ["Kinzhal, SAM site destroyed!", "Good kill! Enemy radar is silent."], "sead"),
		("sead", "winchester", ["Kinzhal, weapons empty. The corridor is yours."], "sead"),
		("sead", "sam-launch", ["Missile launch! Kinzhal evading!"], "stress"),
		("sead", "hit", ["Kinzhal is hit!"], "stress"),
		("escort", "up", ["Sokol group in the air. Covering the strike group."], "escort"),
		("escort", "engaged", ["Sokol, engaging!", "Enemy in sight! Sokol attacking!"], "escort"),
		("escort", "fox2", ["Short range missile, launch!", "Sokol, launch!"], "escort"),
		("escort", "fox3", ["Long range missile, launch!", "Sokol, missile away!"], "escort"),
		("escort", "guns", ["Cannon, cannon!"], "escort"),
		("escort", "splash", ["Kill! Enemy fighter down!", "Hit! He is going down!"], "escort"),
		("escort", "winchester", ["Sokol, weapons empty. Going home."], "escort"),
		("escort", "sam-launch", ["Missile on me! Sokol evading!"], "stress"),
		("escort", "hit", ["Sokol is hit!"], "stress"),
	],
}

CALLSIGNS = {
	"union": ["viper", "hammer", "saber", "raven"],
	"vanguard": ["berkut", "grom", "strela", "volga"],
}

# Gemini voices: one per speaker, so each is easy to tell apart on the net
VOICES = {
	"union": {"awacs": "Charon", "lead": "Orus", "wing": "Puck", "sead": "Algenib", "escort": "Fenrir"},
	"vanguard": {"awacs": "Iapetus", "lead": "Alnilam", "wing": "Umbriel", "sead": "Rasalgethi", "escort": "Sadaltager"},
}

STYLE = {
	"calm": "A calm, professional AWACS air battle controller on a military radio net. Level, precise, unhurried, "
		"authoritative, quick clipped delivery.",
	"alert": "An AWACS controller on a military radio warning the pilots of enemy fighters. Urgent, sharp and fast, "
		"but in control.",
	"pilot": "A fighter pilot speaking on the radio through an oxygen mask. Clipped, confident, fast and "
		"matter-of-fact, a little breathy.",
	"wing": "A young wingman fighter pilot on the radio through an oxygen mask. Short, clipped and keyed-up.",
	"sead": "A gravelly veteran Wild Weasel pilot on the radio through an oxygen mask. Cool, dry and focused.",
	"escort": "An aggressive, excited fighter pilot in a dogfight, on the radio through an oxygen mask. Fast and punchy.",
	"stress": "A fighter pilot pulling hard G while a missile chases him, straining and shouting over the radio, "
		"breathless, urgent and scared.",
}
ACCENT = {"union": "", "vanguard": " He speaks English with a thick Russian accent."}


def jobs(side):
	"""(key, variant, text, speaker, mood) for every file of a side."""
	for speaker, event, texts, mood in LINES[side]:
		if any("{CS}" in t for t in texts):
			expand = [(cs, {"CS": cs.capitalize(), "N": ""}) for cs in CALLSIGNS[side]]
		elif any("{N}" in t for t in texts):
			expand = [(str(i + 1), {"CS": "", "N": CLOCK[i].capitalize()}) for i in range(12)]
		else:
			expand = [(None, {"CS": "", "N": ""})]
		for suffix, fill in expand:
			key = f"{speaker}-{event}" + (f"-{suffix}" if suffix else "")
			for v, t in enumerate(texts):
				yield key, v, t.replace("{CS}", fill["CS"]).replace("{N}", fill["N"]), speaker, mood

# Local voices (Qwen3-TTS, make_strike_radio.py --local): each speaker is designed once from a description (a calm and
# a stressed anchor clip), then every line is cloned from its anchor, so a speaker sounds the same in every call.
DESIGN = {
	"union": {
		"awacs": "A calm American man in his forties, a military air battle controller, deep steady baritone voice, "
			"precise and unhurried, speaking clearly on a radio.",
		"lead": "An American male fighter pilot in his thirties, confident mid-low voice, clipped fast delivery, "
			"slightly breathy as if speaking through an oxygen mask.",
		"wing": "A young American male fighter pilot in his twenties, brighter and higher voice, eager and keyed-up, "
			"short clipped delivery.",
		"sead": "A veteran American male pilot in his fifties, rough low raspy gravelly voice, dry and focused.",
		"escort": "An aggressive American male fighter pilot in his thirties, energetic punchy voice, fast and excited.",
	},
	"vanguard": {
		"awacs": "A calm Russian man in his forties, a military air controller, deep steady voice, speaking English "
			"with a thick Russian accent, precise and cold.",
		"lead": "A Russian male fighter pilot in his thirties, firm mid-low voice, speaking English with a thick "
			"Russian accent, clipped and confident, slightly breathy through an oxygen mask.",
		"wing": "A young Russian male fighter pilot in his twenties, higher voice, speaking English with a strong "
			"Russian accent, eager and fast.",
		"sead": "A veteran Russian male pilot in his fifties, rough low gravelly voice, speaking English with a heavy "
			"Russian accent, dry and grim.",
		"escort": "An aggressive Russian male fighter pilot in his thirties, energetic hard voice, speaking English "
			"with a thick Russian accent, fast and fierce.",
	},
}
DESIGN_STRESS = (" Now he is shouting in panic while pulling hard G, straining against the force, breathless, "
	"fast and urgent.")
ANCHOR_TEXT = {
	"normal": "Copy that. Target in sight, rolling in now. Two minutes to the waypoint, weapons armed.",
	"stress": "Missile, missile! I'm defending! Breaking hard left, flares, flares!",
}
