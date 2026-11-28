"""
Flight poses for the Sky Lancer (IDEA-53), layered on top of e1's Mixamo clips by render_soldier.py (PX_POSE):

  hover       legs together and straight, toes pointed down, arms a little out for balance, a slow sway
  fly         pitched forward into the flight, legs trailing, arms back along the body
  hovershoot  hover legs under the aim clip's arms (the repulsor shot)
  takeoff     crouch, then spring up onto the toes with the arms thrown down and back (the thrusters light)
  land        from the hover pose: boots hit, knees give, recover to standing

apply(arm, root, pose, t): t = 0..1 through the output frames. Rotations are in each bone's local space (degrees);
the clip's own pose underneath is kept.
"""
import math
import os

import bpy
from mathutils import Euler

L, R = "Left", "Right"


_curves = None


def _eval_clip(arm):
    """Poses the rig from the clip at the current frame by evaluating its curves here, with the action detached:
    otherwise the render evaluates the action again and throws away the pose layer."""
    global _curves
    if _curves is None:
        act = arm.animation_data.action
        act.use_fake_user = True
        if hasattr(act, "fcurves"):
            fcs = list(act.fcurves)
        else:  # Blender 4.4+: layered actions
            fcs = [fc for layer in act.layers for strip in layer.strips for bag in strip.channelbags for fc in bag.fcurves]
        _curves = [(arm.path_resolve(fc.data_path), fc.array_index, fc) for fc in fcs
                   if fc.data_path.startswith("pose.bones")]
        arm.animation_data.action = None
    f = bpy.context.scene.frame_current
    for prop, i, fc in _curves:
        prop[i] = fc.evaluate(f)


def _rot(arm, bone, x=0.0, y=0.0, z=0.0):
    pb = arm.pose.bones.get("mixamorig:" + bone)
    if pb is None:
        return
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = pb.rotation_quaternion @ Euler((math.radians(x), math.radians(y), math.radians(z))).to_quaternion()


def _hips_drop(arm, metres):
    pb = arm.pose.bones["mixamorig:Hips"]
    pb.location.y -= metres


THIGH, SHIN = 0.39, 0.36  # e1's leg bones (metres)


def _crouch(arm, c, thigh=62.0, knee=105.0):
    """Knees bent by c (0..1) with the hips lowered exactly as much as the legs shorten, so the boots stay put and
    flat on the ground."""
    a1, a2 = math.radians(thigh * c), math.radians(knee * c)
    for side in (L, R):
        _rot(arm, side + "UpLeg", thigh * c, 0, 0)
        _rot(arm, side + "Leg", -knee * c, 0, 0)
        _rot(arm, side + "Foot", -(knee - thigh) * c, 0, 0)
    _hips_drop(arm, THIGH + SHIN - (THIGH * math.cos(a1) + SHIN * math.cos(a2 - a1)))


def _toward(arm, bone, w, x=0.0, y=0.0, z=0.0):
    """Blend a bone from the clip's pose toward an absolute pose (degrees from the rest pose) by weight w."""
    pb = arm.pose.bones.get("mixamorig:" + bone)
    if pb is None or w <= 0:
        return
    pb.rotation_mode = "QUATERNION"
    target = Euler((math.radians(x), math.radians(y), math.radians(z))).to_quaternion()
    pb.rotation_quaternion = pb.rotation_quaternion.slerp(target, min(1.0, w))


def _smooth(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3 - 2 * x)


def _bump(t, start, peak, end):
    """0 before start, rises to 1 at peak, back to 0 at end (smooth)."""
    if t <= start or t >= end:
        return 0.0
    return _smooth((t - start) / (peak - start)) if t < peak else 1.0 - _smooth((t - peak) / (end - peak))


# Hover: the rest A-pose arms (out from the body, for balance), legs straight and together-ish, toes pointed down
def _hover_legs(arm, w, sway=0.0):
    for side, sg in ((L, 1), (R, -1)):
        _toward(arm, side + "UpLeg", w, 6 + sg * sway, 0, 0)
        _toward(arm, side + "Leg", w, -16 - sg * sway, 0, 0)
        _toward(arm, side + "Foot", w, 48, 0, 0)
        _toward(arm, side + "ToeBase", w, 18, 0, 0)


def _hover_arms(arm, w, sway=0.0):
    for side, sg in ((L, 1), (R, -1)):
        _toward(arm, side + "Shoulder", w)
        _toward(arm, side + "Arm", w, sway, 0, sg * -6)
        _toward(arm, side + "ForeArm", w)
        _toward(arm, side + "Hand", w)


def _hover_body(arm, w):
    _toward(arm, "Hips", w)
    for b, a in (("Spine", 4), ("Spine1", 2), ("Spine2", 0), ("Neck", 0), ("Head", -3)):
        _toward(arm, b, w, a, 0, 0)


def hover(arm, t):
    sway = 4 * math.sin(2 * math.pi * t)
    _hover_body(arm, 1)
    _hover_legs(arm, 1, sway)
    _hover_arms(arm, 1, sway * 0.6)


def fly(arm, t):
    sway = 3 * math.sin(2 * math.pi * t)
    hover(arm, t)
    _rot(arm, "Hips", 38, 0, 0)            # pitched into the flight
    _rot(arm, "Neck", -18, 0, 0)            # still looking ahead
    _rot(arm, "Head", -16, 0, 0)
    for side, sg in ((L, 1), (R, -1)):
        _toward(arm, side + "UpLeg", 1, -6 + sg * sway, 0, 0)   # legs trail
        _toward(arm, side + "Leg", 1, -10, 0, 0)
        _toward(arm, side + "Arm", 1, -30, 0, sg * -14)         # arms swept back along the body


def hovershoot(arm, t):
    _hover_body(arm, 0.6)
    _hover_legs(arm, 1)


def takeoff(arm, t):
    """Crouch (0-0.55), spring up onto the toes with the arms thrown down and back (0.55-1); ends in the hover."""
    c = _smooth(t / 0.55) if t < 0.55 else 1.0 - _smooth((t - 0.55) / 0.25)
    e = _smooth((t - 0.55) / 0.45)
    # rest pose underneath for a clean start, then the crouch
    _hover_body(arm, 1)
    _hover_arms(arm, 1)
    for side in (L, R):
        _toward(arm, side + "UpLeg", 1)
        _toward(arm, side + "Leg", 1)
        _toward(arm, side + "Foot", 1)
        _rot(arm, side + "Foot", 48 * e, 0, 0)
        _rot(arm, side + "ToeBase", 18 * e, 0, 0)
        _rot(arm, side + "Arm", -40 * c - 25 * e, 0, 0)
    _crouch(arm, c)
    _rot(arm, "Spine", 26 * c, 0, 0)
    _rot(arm, "Spine1", 10 * c, 0, 0)
    _rot(arm, "Head", -20 * c, 0, 0)


def land(arm, t):
    """Arrives in the hover pose, boots hit (0.25), knees give (0.45), stands up into the clip's pose."""
    h = 1.0 - _smooth(t / 0.3)
    c = 0.75 * _bump(t, 0.15, 0.45, 1.0)
    _hover_body(arm, h)
    _hover_legs(arm, h)
    _hover_arms(arm, h)
    for side in (L, R):
        _rot(arm, side + "Arm", -20 * c, 0, 0)
    _crouch(arm, c)
    _rot(arm, "Spine", 22 * c, 0, 0)
    _rot(arm, "Head", -18 * c, 0, 0)


POSES = {"hover": hover, "fly": fly, "hovershoot": hovershoot, "takeoff": takeoff, "land": land}


def test(arm):
    """PX_POSE_TEST="LeftUpLeg:40,0,0;Spine:20,0,0" for finding the axes."""
    for item in os.environ.get("PX_POSE_TEST", "").split(";"):
        if ":" in item:
            b, v = item.split(":")
            _rot(arm, b, *[float(a) for a in v.split(",")])


def apply(arm, root, pose, t):
    _eval_clip(arm)
    if pose == "test":
        test(arm)
    else:
        POSES[pose](arm, t)
