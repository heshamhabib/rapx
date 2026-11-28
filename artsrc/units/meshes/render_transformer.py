"""
Transformer titans (lobby choice, rules/titans.yaml): imports a rigged Sketchfab robot that comes with its own
animations (vehicle idle, both transformations, robot idle, attacks) and renders frames of those clips with the HD
light, like render_titan.py does for its hand-posed giants.

  Blender -b -P artsrc/units/meshes/render_transformer.py -- <titan> <out dir> [anim ...]
  env PX_TITAN_FACINGS=0,4 / PX_TITAN_STEPS=0,4 (previews: only these), PX_SAMPLES (default 48)

  opti  Optimus Prime: red semi truck            megt  Megatron: tank
  bbee  Bumblebee: yellow sports car              scrm  Starscream: fighter jet (flies: lifted off the ground in jet
                                                        mode, it lands as it transforms, its shadow on the ground)
  Models: "Transformers Alliance ..." by orangesauceu, CC-BY (mods/rapx/CREDITS).

Animations (frames per facing):
  vehicle    the vehicle-mode idle loop (driving)            torobot    vehicle -> robot (transform_r)
  tovehicle  robot -> vehicle (transform_v)                  idle       robot idle loop
  shoot      ranged attack (attack_long01)                   smash      melee blow (smash)
  die        knocked back (emo_stagger), one facing    walk       robot on foot (the dash run cycle, looped)
  art / cameo (anim names) the lobby banner + portrait into artsrc/px-ui/titans/ and the catalogue cameo into
             assets/units/renders/<titan>.png

Writes <out dir>/<anim>/frame-NNN.png facing-major (facing * steps + step) for pack_trimmed.py. Frames are rendered at
half the vehicle density (PX_UNIT_PX 3.5), so the sequences use Scale 0.4667 like the other titans.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import render_sprites  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
FACINGS = 16
DIE_FACING = 3

# anim: (clip, steps, loop). loop: steps spread over the whole clip without repeating its first frame at the end.
CLIPS = {"vehicle": ("vehicle_idle01", 4, True), "torobot": ("transform_r", 10, False),
         "tovehicle": ("transform_v", 6, False), "idle": ("idle01", 8, True),
         "shoot": ("attack_long01", 8, False), "smash": ("smash", 8, False), "die": ("emo_stagger", 8, False),
         "walk": ("dash", 8, True)}

# height: robot height in render units (Kong is 14, Godzilla ~16); yaw 180: the models face -Y, the facings want +Y; idle: its robot idle clip; lift: render units the jet flies at
TITANS = {
    "opti": {"src": "titans/optimus/scene.gltf", "height": 15.0, "yaw": 180, "frame": 704},
    "megt": {"src": "titans/megatron/scene.gltf", "height": 15.5, "yaw": 180, "frame": 832},
    "bbee": {"src": "titans/bumblebee/scene.gltf", "height": 12.0, "yaw": 180, "frame": 704},
    "scrm": {"src": "titans/starscream/scene.gltf", "height": 13.0, "yaw": 180, "frame": 704, "lift": 8.0,
             "suffix": "_Garage"},
}
IDLE = {"opti": "idle02"}


def action(name, clip, cfg):
    clip = IDLE.get(name, clip) if clip == "idle01" else clip
    if cfg.get("suffix") and clip.startswith(("transform", "vehicle")):
        clip += cfg["suffix"]
    exact = [a for a in bpy.data.actions if a.name == clip]
    starts = [a for a in bpy.data.actions if a.name.startswith(clip)]
    return (exact or starts)[0]


def import_model(name, cfg):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=os.path.join(HERE, "glb", "sketchfab", cfg["src"]))
    # Game helpers that are not the robot: a stray sphere, the flat blob-shadow plane, faction emblem cards
    for o in list(bpy.data.objects):
        if o.name.startswith(("Icosphere", "Shadow", "Symbol")):
            bpy.data.objects.remove(o)
    arms = [o for o in bpy.data.objects]  # every object a clip may drive (armatures and the Bip001 root)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    tops = [o for o in bpy.data.objects if o.parent is None]
    body = bpy.data.objects.new("Body", None)
    bpy.context.scene.collection.objects.link(body)
    turn = bpy.data.objects.new("Turn", None)  # yaw, scale, ground offset and jet lift; Body turns it to the facings
    bpy.context.scene.collection.objects.link(turn)
    turn.parent = body
    for o in tops:
        o.parent = turn
    for a in arms:
        a.animation_data_create()
    return body, turn, arms, meshes


def set_pose(arms, act, frame):
    """Each clip drives several objects (the armature and its Bip001 root) through one slot each, "OB<name>"."""
    for a in arms:
        slot = next((sl for sl in act.slots if sl.identifier == "OB" + a.name), None)
        if slot is None:
            continue
        a.animation_data.action = act
        a.animation_data.action_slot = slot
    scene = bpy.context.scene
    # No root motion: the clips slide the Bip001 root across the ground (a car driving off as it transforms, a lunge);
    # in the game the unit's own position does the moving, so the root is held where the clip starts, height kept
    roots = [a for a in arms if a.name.startswith("Bip001") and a.type != "ARMATURE"]
    scene.frame_set(int(act.frame_range[0]))
    start = {r.name: (r.location.x, r.location.y) for r in roots}
    scene.frame_set(int(frame), subframe=frame - int(frame))
    for r in roots:
        r.location.x, r.location.y = start[r.name]
    bpy.context.view_layer.update()


def bounds(meshes):
    dg = bpy.context.evaluated_depsgraph_get()
    lo, hi = Vector((math.inf,) * 3), Vector((-math.inf,) * 3)
    for o in meshes:
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        mw = ev.matrix_world
        for v in me.vertices:
            p = mw @ v.co
            lo = Vector(map(min, lo, p))
            hi = Vector(map(max, hi, p))
        ev.to_mesh_clear()
    return lo, hi


def fit(name, cfg, turn, arms, meshes):
    """Scale so the robot (idle pose) is cfg height tall, centred over the origin, feet on the ground."""
    turn.rotation_euler = (0, 0, math.radians(cfg["yaw"]))
    act = action(name, "idle01", cfg)
    set_pose(arms, act, act.frame_range[0])
    lo, hi = bounds(meshes)
    s = cfg["height"] / (hi.z - lo.z)
    turn.scale = (s, s, s)
    bpy.context.view_layer.update()
    lo, hi = bounds(meshes)
    c = (lo + hi) / 2
    turn.location = (-c.x, -c.y, -lo.z)
    bpy.context.view_layer.update()
    base = Vector(turn.location)
    print(f"{name}: robot size {(hi - lo).to_tuple(1)}", flush=True)
    return base


def lift_for(anim, t, cfg):
    """Starscream: up at jet height in jet mode, down to the ground as he transforms (and back up)."""
    h = cfg.get("lift", 0.0)
    if not h:
        return 0.0
    if anim == "vehicle":
        return h
    if anim == "torobot":
        k = min(1.0, t / 0.7)
        return h * (1 - (3 * k * k - 2 * k * k * k))
    if anim == "tovehicle":
        k = max(0.0, (t - 0.3) / 0.7)
        return h * (3 * k * k - 2 * k * k * k)
    return 0.0


def samples(act, steps, loop):
    f0, f1 = act.frame_range
    if loop:
        return [(f0 + (f1 - f0) * i / steps, i / steps) for i in range(steps)]
    return [(f0 + (f1 - f0) * i / (steps - 1), i / (steps - 1)) for i in range(steps)]


def render_still(name, cfg, body, turn, arms, meshes, base, out_png, kind):
    """Catalogue cameo (whole robot) or lobby banner/portrait: idle robot, low three-quarter camera, no ground."""
    import numpy as np
    scene = bpy.context.scene
    for o in scene.objects:
        if o.type == "MESH" and o not in meshes:
            o.hide_render = True
    act = action(name, "attack_long01" if kind != "cameo" else "idle01", cfg)
    f0, f1 = act.frame_range
    set_pose(arms, act, f0 + (f1 - f0) * (0.45 if kind != "cameo" else 0))
    turn.location = base
    render_sprites.face(body, 6 if kind == "cameo" else 7, FACINGS)
    cam = scene.camera
    elev = math.radians(28 if kind == "cameo" else 14)
    cam.location = Vector((0, -50 * math.cos(elev), 50 * math.sin(elev)))
    cam.rotation_euler = (math.radians(90) - elev, 0, 0)
    bpy.context.view_layer.update()
    right = cam.matrix_world.to_3x3() @ Vector((1, 0, 0))
    up = cam.matrix_world.to_3x3() @ Vector((0, 1, 0))
    dg = bpy.context.evaluated_depsgraph_get()
    pts = []
    for o in meshes:
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        co = np.empty(len(me.vertices) * 3)
        me.vertices.foreach_get("co", co)
        m = np.array(ev.matrix_world)
        pts.append(co.reshape(-1, 3) @ m[:3, :3].T + m[:3, 3])
        ev.to_mesh_clear()
    pts = np.concatenate(pts)
    w, h, keep, margin = {"cameo": (960, 640, None, 1.06), "banner": (1800, 900, None, 1.04),
                          "portrait": (960, 640, 0.5, 1.04)}[kind]
    if keep is not None:
        pts = pts[pts[:, 2] > keep * cfg["height"]]
    u, v = pts @ np.array(right), pts @ np.array(up)
    cu, cv = (u.min() + u.max()) / 2, (v.min() + v.max()) / 2
    scene.render.resolution_x, scene.render.resolution_y = w, h
    scene.cycles.samples = 160
    cam.data.ortho_scale = max(u.max() - u.min(), (v.max() - v.min()) * w / h) * margin
    loc = Vector(cam.location)
    cam.location = loc + right * cu + up * cv - (loc @ right) * right - (loc @ up) * up
    render_sprites.render_to(out_png)
    print(kind, out_png, flush=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    name, out = argv[0], argv[1]
    cfg = TITANS[name]
    anims = argv[2:] or cfg.get("anims", list(CLIPS))
    only = [int(f) for f in os.environ.get("PX_TITAN_FACINGS", "").split(",") if f]

    body, turn, arms, meshes = import_model(name, cfg)
    os.environ.setdefault("PX_LIGHT", "hd")
    os.environ.setdefault("PX_UNIT_PX", "3.5")
    render_sprites.setup(cfg["frame"], int(os.environ.get("PX_SAMPLES", "48")))
    base = fit(name, cfg, turn, arms, meshes)

    for anim in anims:
        if anim in ("cameo", "art"):
            root = os.path.normpath(os.path.join(HERE, "..", "..", ".."))
            if anim == "cameo":
                render_still(name, cfg, body, turn, arms, meshes, base,
                             os.path.join(root, "assets", "units", "renders", name + ".png"), "cameo")
            else:
                for kind in ("banner", "portrait"):
                    render_still(name, cfg, body, turn, arms, meshes, base,
                                 os.path.join(root, "artsrc", "px-ui", "titans", f"{name}-{kind}.png"), kind)
            continue
        clip, steps, loop = CLIPS[anim]
        steps = cfg.get("steps", {}).get(anim, steps)
        facings_n = cfg.get("facings", FACINGS)
        act = action(name, clip, cfg)
        scene = bpy.context.scene
        scene.render.resolution_x = scene.render.resolution_y = cfg["frame"]
        scene.camera.data.ortho_scale = cfg["frame"] / (float(os.environ["PX_UNIT_PX"]) * render_sprites.DENSITY)
        facings = [DIE_FACING] if anim == "die" else (only or range(facings_n))
        pick = [int(v) for v in os.environ.get("PX_TITAN_STEPS", "").split(",") if v]
        for step, (frame, t) in enumerate(samples(act, steps, loop)):
            if pick and step not in pick:
                continue
            set_pose(arms, act, frame)
            turn.location = base + Vector((0, 0, lift_for(anim, t, cfg)))
            bpy.context.view_layer.update()
            for f in facings:
                index = step if anim == "die" else f * steps + step
                path = os.path.join(out, anim, f"frame-{index:03d}.png")
                if os.path.exists(path):  # resumable
                    continue
                render_sprites.face(body, f, facings_n)
                render_sprites.render_to(path)
        print(anim, "done", flush=True)


if __name__ == "__main__":
    main()
