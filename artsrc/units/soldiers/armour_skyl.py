"""
Sky Lancer power armour (rules/skylancer.yaml SKYL, IDEA-53), built in Blender over e1's Mixamo body and rig:
hard plates (bevelled boxes, cylinders, ellipsoids) each pinned to one bone, so they move rigidly like armour while
the e1 body underneath becomes the black flexible undersuit. Original design: graphite / gunmetal plates, a rounded
helmet with one wraparound cyan visor band, shoulder micro-missile pods, palm emitters, a slim finned backpack and
jet boots; team-colour green stripes on the shoulders, chest and thighs (PlayerColorShift finds the green).

Used by render_soldier.py (ARMOUR table): build(arm, body) after the body is on the rig, in the rest pose.
Coordinates: metres, the model faces -Y, z up, rest pose of e1 (1.78 m).
"""

import math

import bpy
from mathutils import Matrix, Vector

_mats = {}


def _mat(name, rgb, metal=0.0, rough=0.5, emit=None, strength=0.0):
    if name in _mats:
        return _mats[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1)
    b.inputs["Metallic"].default_value = metal
    b.inputs["Roughness"].default_value = rough
    if emit:
        b.inputs["Emission Color"].default_value = (*emit, 1)
        b.inputs["Emission Strength"].default_value = strength
    _mats[name] = m
    return m


def materials():
    return {
        "plate": _mat("SkylPlate", (0.3, 0.315, 0.34), 0.7, 0.34),
        "dark": _mat("SkylDark", (0.07, 0.074, 0.082), 0.6, 0.42),
        "steel": _mat("SkylSteel", (0.55, 0.57, 0.6), 0.9, 0.28),
        "team": _mat("SkylTeam", (0.0, 1.0, 0.0), 0.0, 0.55, (0.0, 1.0, 0.0), 0.35),
        "visor": _mat("SkylVisor", (0.25, 0.85, 1.0), 0.2, 0.15, (0.35, 0.9, 1.0), 3.0),
        "glow": _mat("SkylGlow", (0.5, 0.9, 1.0), 0.0, 0.3, (0.55, 0.9, 1.0), 6.0),
        "suit": _mat("SkylSuit", (0.025, 0.026, 0.03), 0.0, 0.7),
    }


def _finish(obj, mat, bevel, smooth=False):
    obj.data.materials.append(mat)
    if bevel:
        m = obj.modifiers.new("bevel", "BEVEL")
        m.width = bevel
        m.segments = 2
        m.limit_method = "ANGLE"
    if smooth:
        for p in obj.data.polygons:
            p.use_smooth = True
    return obj


def box(center, size, mat, bevel=0.012, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=center, rotation=[math.radians(a) for a in rot])
    o = bpy.context.object
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return _finish(o, mat, bevel)


def ellipsoid(center, radii, mat, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=14, radius=1, location=center,
                                         rotation=[math.radians(a) for a in rot])
    o = bpy.context.object
    o.scale = radii
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return _finish(o, mat, 0, smooth=True)


def cyl(a, b, r0, mat, r1=None, verts=16, bevel=0.008):
    """Cylinder (or cone, r1) from point a to point b."""
    a, b = Vector(a), Vector(b)
    d = b - a
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r0, radius2=r1 if r1 is not None else r0, depth=d.length,
                                    location=(a + b) / 2)
    o = bpy.context.object
    o.rotation_mode = "QUATERNION"
    o.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)
    return _finish(o, mat, bevel, smooth=True)


def limb_box(a, b, width, depth, mat, frm=0.0, to=1.0, offset=(0, 0, 0), bevel=0.014):
    """A plate wrapping the segment a-b between fractions frm..to, its long axis along the bone, offset sideways."""
    a, b = Vector(a), Vector(b)
    p0, p1 = a.lerp(b, frm), a.lerp(b, to)
    d = p1 - p0
    bpy.ops.mesh.primitive_cube_add(size=1, location=(p0 + p1) / 2 + Vector(offset))
    o = bpy.context.object
    o.scale = (width, depth, d.length)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    # the mesh is centred on the object: turn it to lie along the bone
    o.data.transform(Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4())
    return _finish(o, mat, bevel)


def build(arm, body):
    """Adds the armour to the e1 body on its rig (rest pose). Returns the new objects."""
    M = materials()
    w = arm.matrix_world
    arm.data.pose_position = "REST"
    bpy.context.view_layer.update()

    def head(bone):
        return w @ arm.data.bones[bone].head_local

    def tail(bone):
        return w @ arm.data.bones[bone].tail_local

    # The e1 body becomes the black undersuit, pulled in under the plates so his vest, pouches and helmet don't poke
    # through (hands keep their size: the gauntlets only cover their backs)
    import numpy as np
    me = body.data
    hand = {g.index for g in body.vertex_groups if "Hand" in g.name}
    co = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    nor = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("normal", nor)
    co, nor = co.reshape(-1, 3), nor.reshape(-1, 3)
    keep = np.array([bool(v.groups) and max(v.groups, key=lambda g: g.weight).group in hand for v in me.vertices])
    # mesh space may be scaled (FBX centimetres): shrink by 5 cm in world units
    k = 0.05 / max(body.matrix_world.to_scale())
    co[~keep] -= nor[~keep] * k
    me.vertices.foreach_set("co", co.ravel())
    me.update()
    body.data.materials.clear()
    body.data.materials.append(M["suit"])
    for a in list(body.data.color_attributes):
        body.data.color_attributes.remove(a)

    parts = []   # (object, bone)

    def add(o, bone):
        parts.append((o, bone))
        return o

    # --- head: rounded helmet, wraparound visor band, crest, jaw guard -------------------------------------------
    hb = "mixamorig:Head"
    add(ellipsoid((0, 0.0, 1.69), (0.13, 0.145, 0.15), M["plate"]), hb)
    add(ellipsoid((0, -0.05, 1.705), (0.136, 0.112, 0.028), M["visor"], rot=(3, 0, 0)), hb)
    add(box((0, 0.02, 1.835), (0.026, 0.17, 0.022), M["steel"], 0.008), hb)
    add(box((0, -0.085, 1.6), (0.15, 0.08, 0.07), M["plate"], 0.02, rot=(-12, 0, 0)), hb)
    for s in (1, -1):  # ear modules
        add(cyl((s * 0.12, 0.0, 1.69), (s * 0.145, 0.0, 1.69), 0.045, M["steel"]), hb)

    # --- torso: collar, chest plate with team band, abdomen, back plate, finned backpack ---------------------------
    add(cyl((0, 0.01, 1.46), (0, 0.01, 1.54), 0.105, M["dark"], 0.085), "mixamorig:Neck")
    sp2 = "mixamorig:Spine2"
    add(box((0, -0.05, 1.36), (0.36, 0.17, 0.24), M["plate"], 0.04), sp2)
    add(box((0, -0.137, 1.385), (0.30, 0.012, 0.045), M["team"], 0.004), sp2)
    add(box((0, -0.14, 1.31), (0.10, 0.012, 0.06), M["steel"], 0.008), sp2)
    add(box((0, 0.085, 1.34), (0.33, 0.1, 0.26), M["plate"], 0.035), sp2)
    add(box((0, 0.16, 1.31), (0.22, 0.1, 0.28), M["dark"], 0.03), sp2)
    for s in (1, -1):
        add(box((s * 0.09, 0.25, 1.42), (0.022, 0.17, 0.11), M["plate"], 0.008, rot=(-28, 0, s * 6)), sp2)
        add(cyl((s * 0.065, 0.17, 1.17), (s * 0.065, 0.18, 1.12), 0.04, M["steel"], 0.032), sp2)
        add(cyl((s * 0.065, 0.181, 1.122), (s * 0.065, 0.182, 1.112), 0.026, M["glow"]), sp2)
        # micro-missile pod on top of each shoulder (on the torso, so it stays put when the arm swings)
        add(box((s * 0.21, 0.035, 1.49), (0.11, 0.17, 0.085), M["dark"], 0.012), sp2)
        add(box((s * 0.21, -0.052, 1.49), (0.085, 0.006, 0.06), M["steel"], 0.002), sp2)
    add(box((0, -0.03, 1.21), (0.33, 0.22, 0.15), M["plate"], 0.035), "mixamorig:Spine1")
    add(box((0, -0.01, 1.105), (0.31, 0.22, 0.09), M["dark"], 0.03), "mixamorig:Spine")
    add(box((0, -0.005, 0.99), (0.37, 0.26, 0.15), M["dark"], 0.035), "mixamorig:Hips")
    add(box((0, -0.01, 1.07), (0.36, 0.25, 0.07), M["steel"], 0.03), "mixamorig:Spine")  # armoured belt
    add(box((0, -0.125, 0.95), (0.17, 0.04, 0.14), M["plate"], 0.015), "mixamorig:Hips")
    for s in (1, -1):  # hip guards
        add(box((s * 0.19, -0.005, 0.95), (0.05, 0.2, 0.16), M["plate"], 0.015, rot=(0, s * 8, 0)), "mixamorig:Hips")

    for side, s in (("Left", 1), ("Right", -1)):
        # --- arms: pauldron with team stripe, upper-arm plate, gauntlet, armoured hand with palm emitter ----------
        ab, fb, hd = f"mixamorig:{side}Arm", f"mixamorig:{side}ForeArm", f"mixamorig:{side}Hand"
        add(ellipsoid((s * 0.255, 0.015, 1.38), (0.11, 0.115, 0.075), M["plate"], rot=(0, s * -18, 0)), ab)
        add(box((s * 0.265, 0.015, 1.445), (0.045, 0.2, 0.014), M["team"], 0.004, rot=(0, s * -18, 0)), ab)
        add(limb_box(head(ab), tail(ab), 0.1, 0.1, M["plate"], 0.25, 1.0), ab)
        add(limb_box(head(fb), tail(fb), 0.105, 0.105, M["plate"], 0.2, 1.0), fb)
        add(limb_box(head(fb), tail(fb), 0.06, 0.04, M["steel"], 0.5, 0.95, offset=(s * 0.045, 0, 0)), fb)
        h0, h1 = head(hd), head(hd) + (tail(hd) - head(hd)) * 2.2
        add(limb_box(h0, h1, 0.085, 0.06, M["dark"], 0.0, 1.0), hd)
        palm = h0.lerp(h1, 0.45) + Vector((-s * 0.0, 0, 0))
        add(ellipsoid(palm + Vector((s * -0.033, 0, 0)), (0.012, 0.022, 0.022), M["glow"]), hd)

        # --- legs: thigh plate with team stripe, knee cap, shin guard, jet boot with heel nozzle ---------------
        ub, lb, ft, toe = (f"mixamorig:{side}UpLeg", f"mixamorig:{side}Leg", f"mixamorig:{side}Foot",
                           f"mixamorig:{side}ToeBase")
        add(limb_box(head(ub), tail(ub), 0.165, 0.175, M["plate"], 0.1, 0.92), ub)
        add(limb_box(head(ub), tail(ub), 0.04, 0.014, M["team"], 0.2, 0.85, offset=(0, -0.095, 0), bevel=0.003), ub)
        add(ellipsoid(head(lb) + Vector((0, -0.06, 0)), (0.07, 0.05, 0.075), M["steel"]), lb)
        add(limb_box(head(lb), tail(lb), 0.145, 0.155, M["plate"], 0.1, 0.95), lb)
        fh, tt = head(ft), tail(toe)
        add(box(((fh.x + tt.x) / 2, (fh.y + tt.y) / 2 + 0.03, 0.075), (0.13, abs(tt.y - fh.y) + 0.04, 0.15),
                M["plate"], 0.03), ft)
        add(box(((fh.x + tt.x) / 2, (fh.y + tt.y) / 2 + 0.03, 0.012), (0.135, abs(tt.y - fh.y) + 0.05, 0.025),
                M["dark"], 0.008), ft)
        add(cyl((fh.x, fh.y + 0.06, 0.09), (fh.x, fh.y + 0.11, 0.05), 0.04, M["steel"], 0.03), ft)
        add(cyl((fh.x, fh.y + 0.11, 0.05), (fh.x, fh.y + 0.115, 0.046), 0.024, M["glow"]), ft)

    # Pin every plate to its bone, keeping where it is in the rest pose
    for o, bone in parts:
        mw = o.matrix_world.copy()
        o.parent = arm
        o.parent_type = "BONE"
        o.parent_bone = bone
        bpy.context.view_layer.update()
        o.matrix_world = mw
    arm.data.pose_position = "POSE"
    bpy.context.view_layer.update()
    print("armour:", len(parts), "plates")
    return [o for o, _ in parts]
