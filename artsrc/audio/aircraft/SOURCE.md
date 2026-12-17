# Aircraft sound sources

Downloaded 2026-10-31 into `source/`, turned into game sounds by `artsrc/audio/make_aircraft_sounds.py`
(-> mods/rapx/audio/aircraft/). Freesound files are the site's high-quality MP3 previews of CC0 sounds.

| File | Original | Author | Licence | Used for |
|---|---|---|---|---|
| fs187678-helicopter-loop.mp3 | https://freesound.org/s/187678/ "Helicopter Loop.flac" | qubodup | CC0 | rotor.wav, drone-buzz.wav |
| fs454052-heli-hover.mp3 | https://freesound.org/s/454052/ "helicopter police chopper hovering 500m above city" | kyles | CC0 | rotor.wav (texture) |
| wm-chinook-greenwich.ogg | https://commons.wikimedia.org/wiki/File:Chinook_helicopter_flying_over_Greenwich_in_London.ogg | JoBrodie | CC0 | rotor-heavy.wav |
| fs269064-jet-loop.mp3 | https://freesound.org/s/269064/ "Jet loop 01" | MickBoere | CC0 | jet-engine.wav |
| fs135495-f18-pass01.mp3 | https://freesound.org/s/135495/ "F-18 hornet pass 01.wav" | FreqMan | CC0 | jet-pass1.wav |
| fs135496-f18-pass02.mp3 | https://freesound.org/s/135496/ "F-18 pass 02.wav" | FreqMan | CC0 | jet-pass2.wav |
| fs324370-f15-flyover.mp3 | https://freesound.org/s/324370/ "F15 Eagle flyover.wav" | klangfabrik | CC0 | jet-pass3.wav |
| fs343747-f16-flyby.mp3 | https://freesound.org/s/343747/ "2 RNLAF F-16 Fighting Falcons flyby" | Rudmer_Rotteveel | CC0 | jet-pass4.wav |
| fs187734-f22-idle.mp3 | https://freesound.org/s/187734/ "Idle F-22 Jet Plane.flac" | qubodup | CC0 | airship.wav |
| oga-airplane-prop-antumdeluge.ogg | https://opengameart.org/content/airplane-prop-loop | AntumDeluge | CC-BY 3.0 (credit in mods/rapx/CREDITS) | prop-engine.wav |

Downloaded but not used yet (all CC0): fs147819 F-18 flybys (Ears68), fs189446 Jet Plane Flyby (qubodup),
fs172667 Military Rotor Loop (UnderlinedDesigns), fs584326 Helicopter Loop (AntumDeluge), fs156906 UH-1 (Rmutt),
fs241190 Helicopter Flyby (mil0001), fs322179 NH90 flyby (ikbenraar), oga-heli-wuxiascrub.ogg
(https://opengameart.org/content/helicopter-sfx), oga-helicopter-aquinn.mp3 (https://opengameart.org/content/helicopter-sounds).

## Jet missile launches (2026-12-16)

`source/pixabay-76003-rocket-launch.mp3` = "Rocket Launch" (freesound_community, Pixabay id 76003, Pixabay Content License: free use, no credit needed), supplied by the user. Cut by `artsrc/audio/make_jet_launch_sounds.py` into jet-launch1-3.ogg (missiles) and jet-rocket1-3.ogg (rocket pods).
