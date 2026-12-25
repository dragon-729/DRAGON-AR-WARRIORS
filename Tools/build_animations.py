"""
Builds the fighter rigs and animation clips with Blender.

  blender -b --python Tools/build_animations.py -- <rocketbox repo> <cmu-mocap repo> <project root>

Output:
  Assets/Resources/Fighters/<id>/model.fbx      rig with a Humanoid-friendly bone hierarchy
  Assets/Resources/Animations/fighter_anims.fbx one take per clip, shared by all fighters

Locomotion comes from Microsoft Rocketbox motion capture, punches / kicks / falls come from the
CMU motion capture database. Flight, beam and reaction poses are keyframed here by hand
because neither library contains flying.
"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix, Quaternion

args = sys.argv[sys.argv.index("--") + 1:]
ROCKETBOX, CMU, PROJECT = args[0], args[1], args[2]
FPS = 30

FIGHTERS = {"kai": "Adults/Male_Adult_10", "mira": "Professions/Sports_Female_02"}
ROCK_ANIM = ROCKETBOX + "/Assets/Animations/all_animations_max_motextr_"


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = FPS


def import_fbx(path, animation=False):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path, use_anim=animation, ignore_leaf_bones=False)
    return [o for o in bpy.data.objects if o not in before]


def fix_hierarchy(arm):
    """3ds Max biped parents the thighs under the spine; Unity Humanoid needs them under the hips."""
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones
    for child, parent in (("Bip01 L Thigh", "Bip01 Pelvis"), ("Bip01 R Thigh", "Bip01 Pelvis"),
                          ("Bip01 L Clavicle", "Bip01 Spine2"), ("Bip01 R Clavicle", "Bip01 Spine2")):
        if child in eb and parent in eb:
            eb[child].use_connect = False
            eb[child].parent = eb[parent]
    bpy.ops.object.mode_set(mode="OBJECT")


def load_rig(path):
    objs = import_fbx(path)
    arm = next(o for o in objs if o.type == "ARMATURE")
    arm.animation_data_clear()
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    fix_hierarchy(arm)
    keep = ("AK_09_EyeBlinkLeft", "AK_10_EyeBlinkRight", "AK_25_JawOpen", "AK_01_BrowDownLeft", "AK_02_BrowDownRight")
    for o in objs:
        if o.type == "MESH" and o.data.shape_keys:
            for block in reversed(list(o.data.shape_keys.key_blocks)[1:]):   # [0] is the basis
                if block.name not in keep:
                    o.shape_key_remove(block)
    for pb in arm.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    return arm, objs


def triangles(mesh):
    return sum(len(p.vertices) - 2 for p in mesh.polygons)


def refine(obj, fraction):
    """Subdivides the largest faces and rounds the new vertices (Phong tessellation).
    Shape keys and skin weights are interpolated, and keys get the same rounding offset."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.normal_update()
    faces = sorted(bm.faces, key=lambda f: -f.calc_area())[:int(len(bm.faces) * fraction)]
    edges = list({e for f in faces for e in f.edges})
    offsets = {}
    for e in edges:
        a, b = e.verts
        mid = (a.co + b.co) * 0.5
        move = Vector((0, 0, 0))
        if not e.is_boundary and e.smooth:
            for v in (a, b):
                move += (v.co - mid).dot(v.normal) * v.normal
            move *= 0.5 * 0.65
            if move.length > e.calc_length() * 0.15:
                move *= e.calc_length() * 0.15 / move.length
        offsets[(round(mid.x, 5), round(mid.y, 5), round(mid.z, 5))] = move
    old = set(bm.verts)
    bmesh.ops.subdivide_edges(bm, edges=edges, cuts=1, use_grid_fill=True)
    layers = list(bm.verts.layers.shape.values())
    for v in bm.verts:
        if v in old:
            continue
        move = offsets.get((round(v.co.x, 5), round(v.co.y, 5), round(v.co.z, 5)))
        if move:
            v.co += move
            for layer in layers:
                v[layer] = v[layer] + move
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def copy_mesh(obj, name):
    c = obj.copy()
    c.data = obj.data.copy()
    c.name = name
    c.data.name = name
    bpy.context.scene.collection.objects.link(c)
    return c


def make_lods(objs):
    """LOD0 about 25k triangles, LOD1 the original mesh, LOD2 about 4k. Unity reads the _LODn suffix."""
    meshes = [o for o in objs if o.type == "MESH"]
    total = sum(triangles(m.data) for m in meshes)
    fraction = max(0.0, min(1.0, (25000 - total) / (3.3 * total)))
    out = [o for o in objs if o.type != "MESH"]
    counts = [0, 0, 0]
    for i, m in enumerate(meshes):
        base = "Body%d" % i
        lod0 = copy_mesh(m, base + "_LOD0")
        refine(lod0, fraction)
        lod2 = copy_mesh(m, base + "_LOD2")
        if lod2.data.shape_keys:
            for block in reversed(list(lod2.data.shape_keys.key_blocks)):
                lod2.shape_key_remove(block)
        modifier = lod2.modifiers.new("decimate", "DECIMATE")
        modifier.ratio = min(1.0, 4000 / total)
        bpy.context.view_layer.objects.active = lod2
        bpy.ops.object.modifier_move_to_index(modifier=modifier.name, index=0)
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        m.name = base + "_LOD1"
        m.data.name = base + "_LOD1"
        out += [lod0, m, lod2]
        for level, o in enumerate((lod0, m, lod2)):
            counts[level] += triangles(o.data)
    print("LOD triangles", counts)
    return out


def export(objs, path, anim):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, add_leaf_bones=False, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
        bake_anim=anim, bake_anim_use_all_actions=anim, bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.3,
        object_types={"ARMATURE", "MESH"}, path_mode="STRIP")


# --------------------------------------------------------------------------- source motions

CMU_MAP = {
    "hips": "Hips", "spine": "Spine", "chest": "Spine1", "neck": "Neck1", "head": "Head",
    "lupper": "LeftArm", "lfore": "LeftForeArm", "lhand": "LeftHand", "lfinger": "LeftFingerBase",
    "rupper": "RightArm", "rfore": "RightForeArm", "rhand": "RightHand", "rfinger": "RightFingerBase",
    "lthigh": "LeftUpLeg", "lcalf": "LeftLeg", "lfoot": "LeftFoot", "ltoe": "LeftToeBase",
    "rthigh": "RightUpLeg", "rcalf": "RightLeg", "rfoot": "RightFoot", "rtoe": "RightToeBase",
}
BIP_MAP = {
    "hips": "Bip01 Pelvis", "spine": "Bip01 Spine", "chest": "Bip01 Spine2", "neck": "Bip01 Neck", "head": "Bip01 Head",
    "lupper": "Bip01 L UpperArm", "lfore": "Bip01 L Forearm", "lhand": "Bip01 L Hand", "lfinger": "Bip01 L Finger2",
    "rupper": "Bip01 R UpperArm", "rfore": "Bip01 R Forearm", "rhand": "Bip01 R Hand", "rfinger": "Bip01 R Finger2",
    "lthigh": "Bip01 L Thigh", "lcalf": "Bip01 L Calf", "lfoot": "Bip01 L Foot", "ltoe": "Bip01 L Toe0",
    "rthigh": "Bip01 R Thigh", "rcalf": "Bip01 R Calf", "rfoot": "Bip01 R Foot", "rtoe": "Bip01 R Toe0",
}


def sample(path, bvh):
    """Returns a list of frames: {key: world position}. Also the source frame rate."""
    before = set(bpy.data.objects)
    if bvh:
        bpy.ops.import_anim.bvh(filepath=path, axis_forward="-Z", axis_up="Y", update_scene_fps=False,
                                update_scene_duration=False, rotate_mode="NATIVE")
        arm = next(o for o in bpy.data.objects if o not in before)
        names, rate = CMU_MAP, 120.0
    else:
        import_fbx(path, animation=True)
        arm = next(o for o in bpy.data.objects if o not in before and o.type == "ARMATURE")
        names, rate = BIP_MAP, float(FPS)
    start, end = [int(v) for v in arm.animation_data.action.frame_range]
    arm.animation_data.action.use_fake_user = False
    frames = []
    for f in range(start, end + 1):
        bpy.context.scene.frame_set(f)
        bpy.context.view_layer.update()
        frames.append({k: (arm.matrix_world @ arm.pose.bones[n].head).copy() for k, n in names.items()})
    for o in [o for o in bpy.data.objects if o not in before]:
        bpy.data.objects.remove(o, do_unlink=True)
    return frames, rate


def basis(up, right):
    u = up.normalized()
    r = (right - u * right.dot(u)).normalized()
    f = u.cross(r)
    return Matrix((r, u, f)).transposed()


def yaw_fix(frame):
    """Rotation about Z that makes the character in `frame` face -Y (its right side towards -X)."""
    r = frame["rthigh"] - frame["lthigh"]
    return Matrix.Rotation(math.pi - math.atan2(r.y, r.x), 3, "Z")


def strike_peaks(frames, limb, rate, count=6):
    """Frames where a hand or foot is furthest from the body in the direction the chest faces."""
    scores = []
    for f in frames:
        right = (f["rthigh"] - f["lthigh"]); right.z = 0
        fwd = Vector((0, 0, 1)).cross(right).normalized()
        if limb.endswith("hand"):
            d = f[limb] - f[limb[0] + "upper"]
            scores.append(d.dot(fwd))
        else:
            d = f[limb] - f[limb[0] + "thigh"]
            scores.append(d.dot(fwd) + 0.8 * d.z)
    lo, hi = int(rate * 0.45), len(frames) - int(rate * 0.55)
    order = sorted(range(lo, max(lo + 1, hi)), key=lambda i: -scores[i])
    picked = []
    for i in order:
        if all(abs(i - j) > rate * 0.8 for j in picked):
            picked.append(i)
        if len(picked) == count:
            break
    return picked


def warp(frames, rate, peak, before, after, lead, tail):
    """Time-warps [peak-before, peak+after] seconds so the strike lands `lead` seconds into the clip."""
    out_count = max(2, int(round((lead + tail) * FPS)) + 1)
    out = []
    for n in range(out_count):
        t = n / FPS
        if t <= lead:
            src = peak - before * rate * (1 - t / lead)
        else:
            src = peak + after * rate * min(1.0, (t - lead) / tail)
        i = max(0, min(len(frames) - 1, src))
        a, b = int(i), min(len(frames) - 1, int(i) + 1)
        out.append({k: frames[a][k].lerp(frames[b][k], i - a) for k in frames[a]})
    return out


# --------------------------------------------------------------------------- retargeting

SEGMENTS = [  # target bone, source from, source to, target child used to measure the rest direction
    ("Bip01 L UpperArm", "lupper", "lfore", "Bip01 L Forearm"),
    ("Bip01 L Forearm", "lfore", "lhand", "Bip01 L Hand"),
    ("Bip01 L Hand", "lhand", "lfinger", "Bip01 L Finger2"),
    ("Bip01 R UpperArm", "rupper", "rfore", "Bip01 R Forearm"),
    ("Bip01 R Forearm", "rfore", "rhand", "Bip01 R Hand"),
    ("Bip01 R Hand", "rhand", "rfinger", "Bip01 R Finger2"),
    ("Bip01 L Thigh", "lthigh", "lcalf", "Bip01 L Calf"),
    ("Bip01 L Calf", "lcalf", "lfoot", "Bip01 L Foot"),
    ("Bip01 L Foot", "lfoot", "ltoe", "Bip01 L Toe0"),
    ("Bip01 R Thigh", "rthigh", "rcalf", "Bip01 R Calf"),
    ("Bip01 R Calf", "rcalf", "rfoot", "Bip01 R Foot"),
    ("Bip01 R Foot", "rfoot", "rtoe", "Bip01 R Toe0"),
    ("Bip01 Neck", "neck", "head", "Bip01 Head"),
]


class Rig:
    def __init__(self, arm):
        self.arm = arm
        self.bones = []
        stack = [b for b in arm.data.bones if b.parent is None]
        while stack:
            b = stack.pop(0)
            self.bones.append(b)
            stack.extend(b.children)
        self.rest = {b.name: b.matrix_local.copy() for b in self.bones}
        p = {k: self.rest[n].translation for k, n in BIP_MAP.items()}
        self.hip_height = p["hips"].z - min(p["ltoe"].z, p["rtoe"].z)
        self.pelvis_rest = p["hips"].copy()
        self.toe_height = min(p["ltoe"].z, p["rtoe"].z)
        self.pelvis_basis = basis(p["spine"] - p["hips"], p["rthigh"] - p["lthigh"])
        self.chest_basis = basis(p["neck"] - p["chest"], p["rupper"] - p["lupper"])
        self.curl = {s: self.curl_axis(s) for s in "LR"}

    def curl_axis(self, side):
        hand = self.rest[f"Bip01 {side} Hand"].translation
        along = (self.rest[f"Bip01 {side} Finger2"].translation - hand).normalized()
        thumb = (self.rest[f"Bip01 {side} Finger0"].translation - hand).normalized()
        palm = along.cross(thumb).normalized()
        inward = Vector((-1 if side == "L" else 1, 0, -0.4))
        if palm.dot(inward) < 0:
            palm.negate()
        return along.cross(palm).normalized()

    def pose(self, pelvis_rot, chest_rot, dirs, offset, fist=1.0, head_tilt=0.0):
        """pelvis_rot / chest_rot are world deltas from the rest pose, dirs maps bone -> world direction."""
        world, heads, result = {}, {}, {}
        spine_steps = {"Bip01 Spine": 0.33, "Bip01 Spine1": 0.66, "Bip01 Spine2": 1.0}
        qp, qc = pelvis_rot.to_quaternion(), chest_rot.to_quaternion()
        aim = {seg[0]: seg[3] for seg in SEGMENTS}
        for b in self.bones:
            rest = self.rest[b.name]
            rest_rot = rest.to_3x3()
            if b.parent:
                pname = b.parent.name
                parent_delta = world[pname] @ self.rest[pname].to_3x3().inverted()
                head = heads[pname] + parent_delta @ (rest.translation - self.rest[pname].translation)
            else:
                parent_delta = Matrix.Identity(3)
                head = rest.translation.copy()
            rot = parent_delta @ rest_rot
            if b.name == "Bip01 Pelvis":
                rot = pelvis_rot @ rest_rot
                head = self.pelvis_rest + offset
            elif b.name in spine_steps:
                rot = qp.slerp(qc, spine_steps[b.name]).to_matrix() @ rest_rot
            elif b.name in dirs:
                child = self.rest[aim[b.name]].translation
                current = rot @ (rest_rot.inverted() @ (child - rest.translation))
                rot = current.rotation_difference(dirs[b.name]).to_matrix() @ rot
            elif b.name == "Bip01 Head" and head_tilt:
                rot = Matrix.Rotation(head_tilt, 3, parent_delta @ Vector((1, 0, 0))) @ rot
            elif " Finger" in b.name and fist > 0:
                side = b.name.split()[1]
                digits = b.name.split("Finger")[1]
                if not digits.startswith("0"):
                    axis = world[f"Bip01 {side} Hand"] @ self.rest[f"Bip01 {side} Hand"].to_3x3().inverted() @ self.curl[side]
                    # Child bones already inherit the parent's curl, so each joint only adds its own bend.
                    angle = math.radians(62 if len(digits) == 1 else 75 if len(digits) == 2 else 50) * fist
                    rot = Matrix.Rotation(angle, 3, axis) @ rot
            world[b.name], heads[b.name] = rot, head
            result[b.name] = Matrix.Translation(head) @ rot.to_4x4()
        return result

    def from_source(self, f, fix, floor, scale, root_motion=0.0, anchor=None):
        p = {k: fix @ v for k, v in f.items()}
        pelvis = basis(p["spine"] - p["hips"], p["rthigh"] - p["lthigh"]) @ self.pelvis_basis.inverted()
        chest = basis(p["neck"] - p["chest"], p["rupper"] - p["lupper"]) @ self.chest_basis.inverted()
        dirs = {bone: (p[b] - p[a]).normalized() for bone, a, b, _ in SEGMENTS}
        height = (p["hips"].z - floor) * scale + self.toe_height
        offset = Vector((0, 0, height - self.pelvis_rest.z))
        if anchor is not None and root_motion > 0:
            d = (p["hips"] - anchor) * scale * root_motion
            offset.x += d.x; offset.y += d.y
        return self.pose(pelvis, chest, dirs, offset)


CLIP_NAMES = []


def write_action(rig, name, poses):
    CLIP_NAMES.append(name)
    arm = rig.arm
    action = bpy.data.actions.new(name)
    action.use_fake_user = True
    arm.animation_data_create()
    arm.animation_data.action = action
    previous = {}
    for frame, pose in enumerate(poses, start=1):
        for b in rig.bones:
            rest = rig.rest[b.name]
            if b.parent:
                parent = pose[b.parent.name] @ rig.rest[b.parent.name].inverted() @ rest
            else:
                parent = rest
            local = parent.inverted() @ pose[b.name]
            loc, rot, _ = local.decompose()
            if b.name in previous:
                rot.make_compatible(previous[b.name])
            previous[b.name] = rot
            pb = arm.pose.bones[b.name]
            pb.rotation_mode = "QUATERNION"
            pb.rotation_quaternion = rot
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            if b.name == "Bip01 Pelvis":
                pb.location = loc
                pb.keyframe_insert("location", frame=frame)
    arm.animation_data.action = None


# --------------------------------------------------------------------------- hand keyframed poses

def V(right, up, forward):
    """Character space -> Blender space (the rig faces -Y, its right side is -X)."""
    return Vector((-right, -forward, up)).normalized()


def key(lean=0.0, twist=0.0, chest=0.0, drop=0.0, rise=0.0, fist=1.0, head=0.0,
        lu=(-.35, -.9, .15), lf=(.25, .35, .9), ru=(.35, -.9, .1), rf=(-.25, .35, .9),
        lt=(-.2, -1, .25), lc=(-.05, -1, -.2), rt=(.2, -1, -.15), rc=(.05, -1, -.25),
        lft=(-.25, -.45, .85), rft=(.35, -.45, .8), lh=None, rh=None):
    return dict(lean=lean, twist=twist, chest=chest, drop=drop, rise=rise, fist=fist, head=head,
                lu=lu, lf=lf, ru=ru, rf=rf, lt=lt, lc=lc, rt=rt, rc=rc, lft=lft, rft=rft,
                lh=lh or lf, rh=rh or rf)


def mix(a, b, t):
    out = {}
    for k in a:
        if isinstance(a[k], tuple):
            out[k] = tuple(x + (y - x) * t for x, y in zip(a[k], b[k]))
        else:
            out[k] = a[k] + (b[k] - a[k]) * t
    return out


def authored(rig, k, breathe=0.0):
    lean = Matrix.Rotation(math.radians(k["lean"]), 3, "X")          # positive = lean forward
    twist = Matrix.Rotation(math.radians(k["twist"]), 3, "Z")
    pelvis = lean @ twist
    chest = Matrix.Rotation(math.radians(k["chest"] + breathe), 3, "X") @ pelvis
    d = {}
    for bone, name, upper_body in (("Bip01 L UpperArm", "lu", 1), ("Bip01 L Forearm", "lf", 1),
                                   ("Bip01 L Hand", "lh", 1), ("Bip01 R UpperArm", "ru", 1),
                                   ("Bip01 R Forearm", "rf", 1), ("Bip01 R Hand", "rh", 1),
                                   ("Bip01 L Thigh", "lt", 0), ("Bip01 L Calf", "lc", 0),
                                   ("Bip01 L Foot", "lft", 0), ("Bip01 R Thigh", "rt", 0),
                                   ("Bip01 R Calf", "rc", 0), ("Bip01 R Foot", "rft", 0)):
        d[bone] = (chest if upper_body else pelvis) @ V(*k[name])
    d["Bip01 Neck"] = Matrix.Rotation(math.radians(k["head"]), 3, "X") @ V(0, 1, .12)
    offset = Vector((0, 0, k["rise"] - k["drop"]))
    return rig.pose(pelvis, chest, d, offset, fist=k["fist"])


def timeline(rig, keys, loop_breath=0.0):
    """keys = [(seconds, pose), ...] -> eased frames."""
    total = keys[-1][0]
    frames = []
    for n in range(int(round(total * FPS)) + 1):
        t = n / FPS
        i = 0
        while i < len(keys) - 2 and t > keys[i + 1][0]:
            i += 1
        t0, a = keys[i]; t1, b = keys[i + 1]
        u = min(1.0, max(0.0, (t - t0) / (t1 - t0)))
        u = u * u * (3 - 2 * u)
        breathe = math.sin(t / total * math.pi * 2) * loop_breath
        k = mix(a, b, u)
        k["rise"] += breathe * 0.008
        frames.append(authored(rig, k, breathe))
    return frames


GUARD = key(lean=6, twist=18, drop=.05,
            lu=(-.3, -.8, .5), lf=(.3, .75, .6), ru=(.3, -.85, .3), rf=(-.35, .8, .5),
            lt=(-.25, -1, .3), lc=(-.05, -1, -.15), rt=(.25, -1, -.25), rc=(.1, -1, -.3))
HOVER = key(lean=4, rise=0,
            lu=(-.55, -.8, .05), lf=(-.1, -.55, .8), ru=(.55, -.8, .05), rf=(.1, -.55, .8),
            lt=(-.14, -1, .3), lc=(-.04, -.8, -.55), rt=(.14, -1, .05), rc=(.05, -1, -.2),
            lft=(-.1, -1, .15), rft=(.1, -1, .1))
FLY_F = key(lean=62, chest=8, head=-52, lu=(-.3, -.7, -.65), lf=(-.15, -.65, -.75), ru=(.2, .75, .65),
            rf=(.05, .7, .72), lt=(-.12, -1, -.02), lc=(-.06, -.95, -.25), rt=(.12, -.95, .25),
            rc=(.06, -.7, -.7), lft=(-.1, -1, -.1), rft=(.1, -1, -.1))
FLY_B = key(lean=-28, chest=-6, head=18, lu=(-.6, -.45, .65), lf=(-.2, .1, 1), ru=(.6, -.45, .65),
            rf=(.2, .1, 1), lt=(-.15, -.75, .65), lc=(-.05, -.95, .1), rt=(.15, -.9, .4),
            rc=(.05, -1, -.1), lft=(-.1, -.7, .7), rft=(.1, -.7, .7))
FLY_L = mix(HOVER, key(lu=(-1, -.2, 0), lf=(-.9, .2, .3), ru=(.15, -1, .1), rf=(-.5, -.3, .8),
                       lt=(-.5, -.85, .1), lc=(-.2, -1, -.2), rt=(-.15, -1, 0), rc=(.2, -.8, -.5)), .8)
FLY_R = mix(HOVER, key(ru=(1, -.2, 0), rf=(.9, .2, .3), lu=(-.15, -1, .1), lf=(.5, -.3, .8),
                       rt=(.5, -.85, .1), rc=(.2, -1, -.2), lt=(.15, -1, 0), lc=(-.2, -.8, -.5)), .8)
ASCEND = key(lean=-4, head=-14, lu=(-.3, -1, -.1), lf=(-.2, -1, 0), ru=(.3, -1, -.1), rf=(.2, -1, 0),
             lt=(-.08, -1, .12), lc=(-.04, -1, -.15), rt=(.08, -1, 0), rc=(.04, -1, -.1),
             lft=(0, -1, .1), rft=(0, -1, .1))
DESCEND = key(lean=8, head=12, lu=(-.85, -.35, .1), lf=(-.6, .3, .5), ru=(.85, -.35, .1), rf=(.6, .3, .5),
              lt=(-.2, -.85, .5), lc=(-.05, -.9, -.4), rt=(.2, -1, .15), rc=(.05, -.8, -.6))
CHARGE = key(lean=8, drop=.16, head=-8,
             lu=(-.65, -.75, -.1), lf=(-.05, -.15, 1), ru=(.65, -.75, -.1), rf=(.05, -.15, 1),
             lt=(-.5, -.85, .3), lc=(.05, -1, -.3), rt=(.5, -.85, -.05), rc=(-.05, -.95, -.35),
             lft=(-.45, -.4, .8), rft=(.55, -.4, .7))
BEAM_WIND = key(twist=42, lean=4, drop=.12,
                lu=(.35, -.75, .35), lf=(.9, -.1, -.1), ru=(.45, -.85, -.35), rf=(.15, .05, -.6),
                lt=(-.4, -.9, .4), lc=(0, -1, -.25), rt=(.4, -.9, -.2), rc=(.05, -1, -.3))
BEAM_FIRE = key(twist=0, lean=12, drop=.14,
                lu=(.05, -.22, 1), lf=(.12, .05, 1), ru=(-.05, -.22, 1), rf=(-.12, .05, 1),
                lh=(-.25, .55, .8), rh=(.25, -.55, .8), fist=0.1,
                lt=(-.3, -.85, .5), lc=(0, -1, -.1), rt=(.3, -.9, -.45), rc=(.05, -.95, -.35))
BLOCK = key(lean=10, twist=8, drop=.08, head=8,
            lu=(-.15, -.55, .85), lf=(.45, .9, .2), ru=(.15, -.55, .85), rf=(-.45, .9, .2),
            lt=(-.3, -.9, .35), lc=(-.05, -1, -.3), rt=(.3, -.95, -.25), rc=(.1, -.95, -.35))
HIT = key(lean=-16, chest=-12, twist=-14, head=-26, drop=.04,
          lu=(-.7, -.7, -.15), lf=(-.4, -.2, .7), ru=(.75, -.6, -.2), rf=(.5, 0, .7),
          lt=(-.2, -.95, .35), lc=(-.05, -1, -.25), rt=(.2, -1, -.2), rc=(.1, -.9, -.4), fist=.4)
DODGE = key(lean=18, chest=10, twist=-25, drop=.2, head=-10,
            lu=(-.6, -.7, .2), lf=(.2, .4, .8), ru=(.6, -.6, -.2), rf=(-.1, .3, .9),
            lt=(-.55, -.75, .3), lc=(.05, -.9, -.45), rt=(.45, -.9, -.2), rc=(-.05, -.8, -.6))
VICTORY = key(lean=-4, head=-8, ru=(.35, .9, .2), rf=(.02, 1, .08), lu=(-.35, -.93, 0), lf=(.15, -.9, .3),
              lt=(-.18, -1, .02), lc=(-.04, -1, -.03), rt=(.18, -1, .02), rc=(.04, -1, -.03))
DOWN = key(lean=42, chest=25, head=30, drop=.42, fist=.2,
           lu=(-.25, -.95, .2), lf=(-.05, -.8, .6), ru=(.25, -.95, .2), rf=(.05, -.8, .6),
           lt=(-.2, -.25, .97), lc=(0, -.98, -.2), rt=(.15, -1, -.05), rc=(.05, -.08, -1),
           rft=(.1, -.3, -.9))


# attack name -> (source file, limb, which peak, lead seconds, total seconds) ; leads match Attacks in C#
STRIKES = {
    "LightPunch":    ("data/014/14_01.bvh", "lhand", 0, .12, .30),
    "LightPunch2":   ("data/014/14_01.bvh", "rhand", 0, .12, .31),
    "HeavyPunch":    ("data/014/14_02.bvh", "rhand", 0, .23, .54),
    "LeftKick":      ("data/144/144_09.bvh", "lfoot", 0, .17, .40),
    "RightKick":     ("data/135/135_04.bvh", "rfoot", 0, .17, .42),
    "HeavyKick":     ("data/144/144_05.bvh", "rfoot", 0, .28, .64),
    "ComboFinisher": ("data/086/86_01.bvh", "rfoot", 0, .21, .62),
    "DashAttack":    ("data/014/14_02.bvh", "lhand", 0, .21, .56),
}


CROUCH = key(lean=22, chest=10, drop=.3, head=-12,
             lu=(-.5, -.85, -.1), lf=(-.2, -.6, .75), ru=(.5, -.85, -.1), rf=(.2, -.6, .75),
             lt=(-.3, -.6, .75), lc=(.05, -.75, -.65), rt=(.3, -.65, .7), rc=(-.05, -.75, -.65))
BOOSTF = key(lean=74, chest=10, head=-64, lu=(-.05, .9, .45), lf=(.02, .9, .42), ru=(.05, .9, .45),
             rf=(-.02, .9, .42), lh=(.02, .9, .4), rh=(-.02, .9, .4), lt=(-.06, -1, -.05), lc=(-.02, -1, -.1),
             rt=(.06, -1, -.05), rc=(.02, -1, -.1), lft=(0, -1, -.1), rft=(0, -1, -.1))
BRAKE = key(lean=-22, head=12, lu=(-.7, -.2, .7), lf=(-.35, .3, .9), ru=(.7, -.2, .7), rf=(.35, .3, .9),
            lt=(-.15, -.7, .72), lc=(-.05, -.9, .4), rt=(.15, -.95, .3), rc=(.05, -.9, -.4))
PALM_WIND = key(twist=32, lean=4, drop=.12, ru=(.4, -.8, -.45), rf=(0, .1, .3), lu=(-.3, -.5, .8), lf=(.3, .4, .85),
                lt=(-.3, -.9, .35), lc=(0, -1, -.25), rt=(.3, -.9, -.3), rc=(.05, -1, -.3))
PALM = key(twist=-24, lean=14, drop=.14, ru=(0, -.1, 1), rf=(-.08, 0, 1), rh=(0, .8, .6), fist=.15,
           lu=(-.55, -.8, -.25), lf=(-.1, .1, .6), lt=(-.3, -.85, .55), lc=(0, -1, -.1),
           rt=(.3, -.9, -.45), rc=(.05, -.95, -.35))
THROW_WIND = key(twist=50, lean=-6, drop=.08, ru=(.75, .1, -.65), rf=(.3, .9, -.2), fist=.3,
                 lu=(-.25, -.35, .9), lf=(.1, .1, 1), lt=(-.3, -.9, .35), lc=(0, -1, -.25),
                 rt=(.3, -.9, -.3), rc=(.05, -1, -.3))
THROW = key(twist=-32, lean=18, drop=.12, ru=(.05, -.05, 1), rf=(-.1, -.05, 1), fist=.15,
            lu=(-.7, -.7, -.2), lf=(-.3, -.3, .7), lt=(-.3, -.85, .5), lc=(0, -1, -.1),
            rt=(.3, -.9, -.45), rc=(.05, -.95, -.35))
OVERHEAD = key(lean=-12, chest=-8, head=-14, drop=.08, fist=.2,
               lu=(-.35, .92, .1), lf=(.4, .9, -.15), ru=(.35, .92, .1), rf=(-.4, .9, -.15),
               lt=(-.3, -.9, .3), lc=(0, -1, -.2), rt=(.3, -.9, -.2), rc=(0, -1, -.3))
WAVE_WIND = key(lean=2, drop=.14, lu=(-1, 0, -.2), lf=(-.9, .1, -.35), ru=(1, 0, -.2), rf=(.9, .1, -.35), fist=.2,
                lt=(-.4, -.9, .3), lc=(0, -1, -.25), rt=(.4, -.9, -.2), rc=(0, -1, -.3))
WAVE = key(lean=16, drop=.16, lu=(-.4, -.1, .9), lf=(.15, 0, 1), ru=(.4, -.1, .9), rf=(-.15, 0, 1), fist=.1,
           lt=(-.35, -.85, .45), lc=(0, -1, -.15), rt=(.35, -.9, -.35), rc=(0, -1, -.35))
GATHER = key(lean=30, chest=22, head=16, drop=.3, lu=(-.2, -.8, .55), lf=(.75, .4, .5), ru=(.2, -.8, .55),
             rf=(-.75, .4, .5), lt=(-.45, -.65, .6), lc=(.05, -.8, -.6), rt=(.45, -.7, .55), rc=(-.05, -.8, -.6))
BURST = key(lean=-14, chest=-12, head=-22, rise=.02, lu=(-.9, -.4, 0), lf=(-.95, -.15, .2), ru=(.9, -.4, 0),
            rf=(.95, -.15, .2), lt=(-.3, -.95, .05), lc=(-.1, -1, -.1), rt=(.3, -.95, -.1), rc=(.1, -1, -.2))
CLASH = key(lean=17, drop=.18, twist=3,
            lu=(.05, -.26, 1), lf=(.14, .02, 1), ru=(-.05, -.26, 1), rf=(-.14, .02, 1),
            lh=(-.25, .55, .8), rh=(.25, -.55, .8), fist=0.1,
            lt=(-.3, -.8, .58), lc=(0, -1, -.14), rt=(.3, -.85, -.55), rc=(.05, -.92, -.42))
HIT_HEAVY = key(lean=-34, chest=-20, twist=-26, head=-38, drop=.1, fist=.25,
                lu=(-.9, -.1, -.35), lf=(-.7, .3, .1), ru=(.95, -.2, -.25), rf=(.7, .4, .1),
                lt=(-.2, -.8, .6), lc=(-.05, -1, -.1), rt=(.2, -1, -.3), rc=(.1, -.7, -.7))
TUMBLE = key(lean=-52, chest=-10, twist=12, head=20, fist=.3,
             lu=(-.6, .1, .8), lf=(-.3, .4, .85), ru=(.7, .25, .65), rf=(.4, .5, .75),
             lt=(-.2, -.45, .88), lc=(-.05, -.95, .2), rt=(.25, -.75, .65), rc=(.05, -.9, -.4))


def mocap(rig, name, path, start=0.0, length=None):
    """A Rocketbox motion capture clip, played in place."""
    frames, rate = sample(path, False)
    fix = yaw_fix(frames[0])
    floor = min(min((fix @ f["ltoe"]).z, (fix @ f["rtoe"]).z) for f in frames)
    stand = sorted((fix @ f["hips"]).z - floor for f in frames)[int(len(frames) * .7)]
    scale = rig.hip_height / stand
    a = int(start * rate)
    b = len(frames) if length is None else min(len(frames), a + int(length * rate))
    write_action(rig, name, [rig.from_source(f, fix, floor, scale) for f in frames[a:b]])
    print("CLIP", name, "frames", b - a, "of", len(frames))


def build_clips(rig):
    loops = {
        "idle": (GUARD, 2.4, 2.0), "hover": (HOVER, 2.6, 2.5), "flyF": (FLY_F, 1.6, 1.2), "flyB": (FLY_B, 1.6, 1.2),
        "flyL": (FLY_L, 1.6, 1.2), "flyR": (FLY_R, 1.6, 1.2), "flyUp": (ASCEND, 1.2, 1.0),
        "flyDown": (DESCEND, 1.2, 1.0), "charge": (CHARGE, .8, 3.0), "block": (BLOCK, 1.4, 1.0),
    }
    for name, (pose, length, breath) in loops.items():
        write_action(rig, name, timeline(rig, [(0, pose), (length, pose)], breath))

    write_action(rig, "beam", timeline(rig, [(0, GUARD), (.25, BEAM_WIND), (.45, BEAM_WIND), (.56, BEAM_FIRE),
                                             (1.15, BEAM_FIRE), (1.5, GUARD)]))
    write_action(rig, "hit", timeline(rig, [(0, GUARD), (.07, HIT), (.16, HIT), (.45, GUARD)]))
    write_action(rig, "dodge", timeline(rig, [(0, GUARD), (.1, DODGE), (.24, DODGE), (.36, GUARD)]))
    write_action(rig, "dash", timeline(rig, [(0, GUARD), (.06, FLY_F), (.16, FLY_F), (.24, GUARD)]))
    mocap(rig, "victory", ROCK_ANIM + "xy/m_cheer_02.max.fbx", 0.0, 4.0)
    mocap(rig, "stop", ROCK_ANIM + "xy/m_run_stop.max.fbx")
    write_action(rig, "defeat", timeline(rig, [(0, HIT), (.7, DOWN), (2.0, DOWN)]))

    write_action(rig, "takeoff", timeline(rig, [(0, GUARD), (.12, CROUCH), (.24, ASCEND), (.45, HOVER)]))
    write_action(rig, "land", timeline(rig, [(0, DESCEND), (.14, CROUCH), (.22, CROUCH), (.45, GUARD)]))
    write_action(rig, "boost", timeline(rig, [(0, BOOSTF), (1.0, BOOSTF)], 1.0))
    write_action(rig, "brake", timeline(rig, [(0, FLY_F), (.14, BRAKE), (.26, BRAKE), (.45, HOVER)]))
    write_action(rig, "counter", timeline(rig, [(0, BLOCK), (.1, PALM_WIND), (.2, PALM), (.34, PALM), (.55, GUARD)]))

    # Energy powers. Release times match the attack start-up times in Definitions.cs.
    write_action(rig, "energyball", timeline(rig, [(0, GUARD), (.14, THROW_WIND), (.24, THROW), (.34, THROW), (.5, GUARD)]))
    write_action(rig, "chargedblast", timeline(rig, [(0, GUARD), (.12, OVERHEAD), (.16, OVERHEAD), (.24, BEAM_FIRE),
                                                     (.4, BEAM_FIRE), (.6, GUARD)]))
    write_action(rig, "wave", timeline(rig, [(0, GUARD), (.28, WAVE_WIND), (.4, WAVE), (.55, WAVE), (.76, GUARD)]))
    write_action(rig, "shockwave", timeline(rig, [(0, GUARD), (.2, GATHER), (.26, GATHER), (.34, BURST),
                                                  (.55, BURST), (.75, GUARD)]))
    write_action(rig, "ultimate", timeline(rig, [(0, GUARD), (.3, OVERHEAD), (.55, GATHER), (.85, BEAM_WIND),
                                                 (1.0, BEAM_WIND), (1.12, BEAM_FIRE), (2.1, BEAM_FIRE), (2.7, GUARD)]))
    write_action(rig, "aura", timeline(rig, [(0, GUARD), (.22, CHARGE), (.4, BURST), (.6, GUARD)]))
    write_action(rig, "clash", timeline(rig, [(0, BEAM_FIRE), (.1, CLASH), (.2, BEAM_FIRE), (.3, CLASH), (.4, BEAM_FIRE)]))
    write_action(rig, "hitheavy", timeline(rig, [(0, GUARD), (.08, HIT_HEAVY), (.22, HIT_HEAVY), (.6, GUARD)]))
    write_action(rig, "knockback", timeline(rig, [(0, GUARD), (.1, TUMBLE), (.45, TUMBLE), (.65, HOVER)]))

    # Locomotion: Rocketbox mocap, played in place.
    for name, path in (("walk", ROCK_ANIM + "xy/m_walk_neutral_01.max.fbx"),
                       ("run", ROCK_ANIM + "xy/m_run_neutral.max.fbx")):
        frames, _ = sample(path, False)
        fix = yaw_fix(frames[0])
        floor = min(min((fix @ f["ltoe"]).z, (fix @ f["rtoe"]).z) for f in frames)
        stand = max((fix @ f["hips"]).z for f in frames) - floor
        scale = rig.hip_height / stand
        write_action(rig, name, [rig.from_source(f, fix, floor, scale) for f in frames])
        print("CLIP", name, "frames", len(frames))

    cache = {}
    for name, (path, limb, which, lead, total) in STRIKES.items():
        if path not in cache:
            cache[path] = sample(CMU + "/" + path, True)
        frames, rate = cache[path]
        peak = strike_peaks(frames, limb, rate)[which]
        window = warp(frames, rate, peak, .30, .36, lead, total - lead)
        fix = yaw_fix(window[0])
        floor = min(min((fix @ f["ltoe"]).z, (fix @ f["rtoe"]).z) for f in frames)
        standing = sorted((fix @ f["hips"]).z - floor for f in frames)[int(len(frames) * .7)]
        scale = rig.hip_height / standing
        anchor = fix @ window[0]["hips"]
        poses = [rig.from_source(f, fix, floor, scale, 0.25, anchor) for f in window]
        write_action(rig, name, poses)
        print("CLIP", name, "source", path, "peak frame", peak)

    # Knockdown and get-up: fall keyframes blend into the same ground pose the get-up starts from.
    FLOOR = key(lean=-84, head=20, drop=.78, fist=.2,
                lu=(-.8, -.55, .1), lf=(-.5, -.8, .1), ru=(.8, -.55, .1), rf=(.5, -.8, .1),
                lt=(-.2, -.9, .45), lc=(-.05, -.9, -.45), rt=(.2, -1, .15), rc=(.05, -1, -.1))
    SIT = key(lean=14, chest=18, drop=.5, fist=.3,
              lu=(-.4, -.9, .2), lf=(-.1, -.8, .6), ru=(.4, -.9, -.3), rf=(.2, -1, .1),
              lt=(-.25, -.2, .95), lc=(0, -.98, -.2), rt=(.2, -.9, .3), rc=(.05, -.15, -1))
    write_action(rig, "knockdown", timeline(rig, [(0, HIT), (.32, FLOOR), (.9, FLOOR)]))
    write_action(rig, "getup", timeline(rig, [(0, FLOOR), (.18, SIT), (.4, GUARD)]))


def main():
    for fid, src in FIGHTERS.items():
        reset()
        name = src.split("/")[-1]
        arm, objs = load_rig(f"{ROCKETBOX}/Assets/Avatars/{src}/Export/{name}_facial.fbx")
        objs = make_lods(objs)
        export(objs, f"{PROJECT}/Assets/Resources/Fighters/{fid}/model.fbx", False)

    reset()
    arm, objs = load_rig(f"{ROCKETBOX}/Assets/Avatars/{FIGHTERS['kai']}/Export/Male_Adult_10.fbx")
    build_clips(Rig(arm))
    for action in list(bpy.data.actions):
        if action.name not in CLIP_NAMES:   # actions that came in with the source files
            bpy.data.actions.remove(action)
    export([arm], f"{PROJECT}/Assets/Resources/Animations/fighter_anims.fbx", True)
    bpy.ops.wm.save_as_mainfile(filepath="/tmp/anims.blend")
    print("DONE", len(bpy.data.actions), "actions")


main()
