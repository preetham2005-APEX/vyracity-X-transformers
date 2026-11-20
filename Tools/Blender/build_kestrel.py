"""
VEYRA CITY - Kestrel, the Arden Kite's robot mode (transformer, card TF1). Blender 5.2 LTS.

Builds a rigged, animated transforming robot from the Arden Kite's own parts, deterministically:

    blender -b --factory-startup --python build_kestrel.py -- [--kite <ArdenKite_Stock.blend>] [--out <dir>]
            [--renders <dir>] [--stage split|full] [--render] [--video] [--export]

  * Car mode   = frame 1 of the action "Kestrel_CarToRobot": every car part sits exactly where it is on the Arden Kite.
  * Robot mode = frame 72 (3 s at 24 fps) = the armature's rest pose: a 5 m sleek street-racer robot facing Blender -Y
    (the car's front), feet on the ground, standing on the car's centre.
  * Car part -> robot part: hood -> chest plate, nose + headlights -> upper chest, front fenders + wheels -> shoulders,
    doors + mirrors -> forearm shields, side skirts -> thigh plates, roof + glass -> back plate, rear halves (quarter
    panels, boot, tail, rear wheels, tail lights) -> lower legs. Underbody and interior are car-only and shrink away.
  * New robot parts (frame, helmet head with a cyan visor, hands, feet, neon strips) are hidden in car mode: each has
    its origin on its joint, and its object scale grows from 0.001 to 1 during the transformation (object scale, never
    bone scale: FBX importers can bake a bone's scale into the bind pose). The car-only parts shrink away the same way.
  * --render writes stills and --video an MP4 to Screenshots/<date>_TF1_Kestrel. --export writes export/Kestrel.fbx
    (VC_Unity_Prop, animation baked) and export/Kestrel_carmode_reference.txt; in Unity, Veyra/Vehicles/Import Kestrel
    (Transformer) (Assets/_Veyra/Editor/KestrelImport.cs) copies the FBX in and checks it against that reference.

Conventions as build_arden_kite.py: 1 Blender unit = 1 m, front = -Y, up = +Z, the car's left = +X.
Original design: no third-party characters, names or logos.
"""
import json
import math
import os
import sys
import time

import bmesh
import bpy
from mathutils import Matrix, Quaternion, Vector

# ----------------------------------------------------------------------------------------------------------------------
# Paths and arguments
# ----------------------------------------------------------------------------------------------------------------------
_here = os.path.dirname(os.path.abspath(globals().get("__file__") or os.path.join(os.getcwd(), "x")))


def _project():
    p = os.environ.get("VEYRA_PROJECT")
    if p:
        return p
    cand = os.path.dirname(os.path.dirname(_here))  # <project>/Tools/Blender -> <project>
    if os.path.isfile(os.path.join(cand, "ProjectSettings", "ProjectVersion.txt")):
        return cand
    return os.getcwd()


PROJECT = _project()


def args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []

    def opt(name, default=None):
        return argv[argv.index(name) + 1] if name in argv and argv.index(name) + 1 < len(argv) else default

    return {
        "kite": opt("--kite", os.path.join(PROJECT, "ArtSource", "Vehicles", "ArdenKite", "ArdenKite_Stock.blend")),
        "out": opt("--out", os.path.join(PROJECT, "ArtSource", "Vehicles", "Kestrel")),
        "renders": opt("--renders", os.path.join(PROJECT, "Screenshots", time.strftime("%Y-%m-%d") + "_TF1_Kestrel")),
        "stage": opt("--stage", "full"),
        "render": "--render" in argv,
        "export": "--export" in argv,
    }


# ----------------------------------------------------------------------------------------------------------------------
# Spec
# ----------------------------------------------------------------------------------------------------------------------
FPS, F_CAR, F_ROBOT = 24, 1, 72
CAR_CENTRE = Vector((0.0, 0.0, 0.55))

# Body panel regions on the Arden Kite (metres, car space).
NOSE_Y, TAIL_Y = -1.78, 1.86          # nose: bumper + fascia; tail: rear bumper + tail panel
CABIN_Y0, CABIN_Y1 = -0.62, 1.66      # windscreen base .. rear window end
DOOR_Y0, DOOR_Y1 = -0.86, 0.50        # door shut lines
BELT_Z, SILL_Z = 0.86, 0.30           # window line, sill line
HOOD_W, BOOT_W, CORE_W = 0.66, 0.66, 0.62

# Robot skeleton, rest pose = robot mode (head, tail). Left side; .R is mirrored.
JOINTS = {
    "Root": ((0, 0, 0), (0, 0, 0.5)),
    "Hips": ((0, 0.02, 2.42), (0, 0.03, 2.78)),
    "Spine": ((0, 0.03, 2.78), (0, 0.05, 3.22)),
    "Chest": ((0, 0.05, 3.22), (0, 0.03, 4.10)),
    "Neck": ((0, 0.03, 4.10), (0, 0.02, 4.34)),
    "Head": ((0, 0.02, 4.34), (0, 0.02, 4.92)),
    "Shoulder.L": ((0.20, 0.05, 3.92), (0.98, 0.06, 3.92)),
    "UpperArm.L": ((1.08, 0.06, 3.86), (1.27, 0.10, 2.94)),
    "Forearm.L": ((1.27, 0.10, 2.94), (1.38, 0.02, 2.04)),
    "Hand.L": ((1.38, 0.02, 2.04), (1.42, -0.02, 1.64)),
    "Thigh.L": ((0.40, 0.02, 2.36), (0.45, -0.04, 1.30)),
    "Shin.L": ((0.45, -0.04, 1.30), (0.46, 0.08, 0.34)),
    "Foot.L": ((0.46, 0.08, 0.34), (0.46, -0.46, 0.07)),
}
PARENTS = {"Root": None, "Hips": "Root", "Spine": "Hips", "Chest": "Spine", "Neck": "Chest", "Head": "Neck",
           "Shoulder.L": "Chest", "UpperArm.L": "Shoulder.L", "Forearm.L": "UpperArm.L", "Hand.L": "Forearm.L",
           "Thigh.L": "Hips", "Shin.L": "Thigh.L", "Foot.L": "Shin.L"}


def mirror_name(n):
    return n[:-2] + ".R" if n.endswith(".L") else n


for _n in [k for k in JOINTS if k.endswith(".L")]:
    (h, t) = JOINTS[_n]
    JOINTS[mirror_name(_n)] = ((-h[0], h[1], h[2]), (-t[0], t[1], t[2]))
    PARENTS[mirror_name(_n)] = mirror_name(PARENTS[_n])
SKELETON = list(JOINTS)


def Rx(deg):
    return Matrix.Rotation(math.radians(deg), 4, "X")


def Rz(deg):
    return Matrix.Rotation(math.radians(deg), 4, "Z")


IDENT = Matrix.Identity(4)
# Armour groups: robot-mode placement of each group of car parts. pivot "bbox" = centre of the group's car-space box.
ARMOUR = {
    "Hood": dict(bone="Chest", pivot="bbox", rot=Rz(180) @ Rx(-90), target=(0, -0.40, 3.30)),
    "Nose": dict(bone="Chest", pivot="bbox", rot=IDENT, target=(0, -0.48, 3.98)),
    "Back": dict(bone="Chest", pivot="bbox", rot=Rx(-90), target=(0, 0.62, 3.28)),
    "Shoulder.L": dict(bone="Shoulder.L", pivot=(0.75, -1.275, 0.316), rot=IDENT, target=(1.30, 0.05, 3.96)),
    "Forearm.L": dict(bone="Forearm.L", pivot="bbox", rot=Rx(90), target=(1.56, 0.07, 2.50)),
    "Thigh.L": dict(bone="Thigh.L", pivot="bbox", rot=Rx(90), target=(0.66, -0.02, 1.84)),
    "Shin.L": dict(bone="Shin.L", pivot="bbox", rot=Rx(90), target=(0.55, -0.06, 1.02)),
}
for _n in [k for k in ARMOUR if k.endswith(".L")]:
    a = dict(ARMOUR[_n])
    a["bone"] = mirror_name(a["bone"])
    if a["pivot"] != "bbox":
        a["pivot"] = (-a["pivot"][0], a["pivot"][1], a["pivot"][2])
    a["target"] = (-a["target"][0], a["target"][1], a["target"][2])
    ARMOUR[mirror_name(_n)] = a


# ----------------------------------------------------------------------------------------------------------------------
# Helpers
# ----------------------------------------------------------------------------------------------------------------------
def link(ob, col=None):
    (col or bpy.context.scene.collection).objects.link(ob)
    return ob


def world_bbox(objs):
    """World box from the mesh vertices (bound_box is stale right after a bmesh edit)."""
    mn = Vector((1e9, 1e9, 1e9))
    mx = Vector((-1e9, -1e9, -1e9))
    for o in objs:
        mw = o.matrix_world
        pts = [mw @ v.co for v in o.data.vertices] if o.type == "MESH" else [mw.translation]
        for w in pts:
            mn = Vector(map(min, mn, w))
            mx = Vector(map(max, mx, w))
    return mn, mx


def side(x):
    return "L" if x > 0 else "R"


def split_mesh(src, classify, prefix):
    """Split src into one object per class returned by classify(centre, normal, material_name)."""
    me = src.data
    mw = src.matrix_world
    nm = mw.to_3x3().inverted().transposed()
    names = [m.name if m else "" for m in me.materials]
    groups = {}
    for p in me.polygons:
        g = classify(mw @ p.center, (nm @ p.normal).normalized(), names[p.material_index] if names else "")
        groups.setdefault(g, set()).add(p.index)
    out = {}
    for g, keep in sorted(groups.items()):
        ob = src.copy()
        ob.data = me.copy()
        ob.name = ob.data.name = prefix + g
        for c in src.users_collection:
            c.objects.link(ob)
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        bm.faces.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.index not in keep], context="FACES")
        bm.to_mesh(ob.data)
        bm.free()
        out[g] = ob
    bpy.data.objects.remove(src, do_unlink=True)
    return out


def classify_body(c, n, mat):
    x, y, z = c
    ax, s = abs(x), side(x)
    flat = abs(n.z) > 0.5
    if mat == "M_Interior" and ax < CORE_W and z < BELT_Z:
        return "Core"
    if y < NOSE_Y:
        return "Nose"
    if y > TAIL_Y:
        return "Tail_" + s
    if z > BELT_Z and CABIN_Y0 < y < CABIN_Y1:
        return "Roof"
    # Inner faces (floor pan, firewall, engine bay and boot walls) are car-only: they would drag the outer panels'
    # pivots inwards and show as stray strips on the robot.
    deep_inside = ax < 0.45 or (ax < 0.62 and z < 0.55)
    if y < CABIN_Y0:
        if flat and ax < HOOD_W and z > 0.55:
            return "Hood"
        if y < DOOR_Y0:  # the strips under the hood shut line would poke out of the shoulders
            return "Core" if ax < 0.62 else "Fender_" + s
    elif y > CABIN_Y1 - 0.05 and flat and ax < BOOT_W and z > 0.55:
        return "Boot_" + s
    if y < DOOR_Y1:  # door and sill zone, including the cowl sides in front of the windscreen
        if ax < 0.70:
            return "Core"
        return ("Door_" if z > SILL_Z else "Skirt_") + s
    return "Core" if deep_inside else "Quarter_" + s


# Which armour group each car part (or split piece) joins. "CarOnly" parts shrink away during the transformation.
def group_of(name):
    table = {
        "Panel_Hood": "Hood", "Panel_Nose": "Nose", "Panel_Roof": "Back", "Panel_Core": "CarOnly",
        "Lights_Head": "Nose", "Glass": "Back", "Interior": "CarOnly", "Underbody": "CarOnly",
        "Wheel_FL": "Shoulder.L", "Caliper_FL": "Shoulder.L", "Wheel_FR": "Shoulder.R", "Caliper_FR": "Shoulder.R",
        "Wheel_RL": "Shin.L", "Caliper_RL": "Shin.L", "Wheel_RR": "Shin.R", "Caliper_RR": "Shin.R",
        "Mirror_L": "Forearm.L", "Mirror_R": "Forearm.R", "Exhaust_Tip": "Shin.R",
    }
    if name in table:
        return table[name]
    for key, g in (("Fender_", "Shoulder"), ("Door_", "Forearm"), ("Skirt_", "Thigh"), ("Quarter_", "Shin"),
                   ("Boot_", "Shin"), ("Tail_", "Shin")):
        if name.startswith("Panel_" + key):
            return g + "." + name[-1]
    for key in ("Lights_Tail_", "Lights_Brake_", "Lights_Reverse_", "Indicator_L_Rear", "Indicator_R_Rear"):
        if name.startswith(key):
            return "Shin." + ("L" if name.endswith("_L") or "Indicator_L" in name else "R")
    if name.startswith("Indicator_") and name.endswith("_Front"):
        return "Nose"
    raise KeyError(name)


# ----------------------------------------------------------------------------------------------------------------------
# Stage 1: load the Arden Kite and cut it into transformable parts
# ----------------------------------------------------------------------------------------------------------------------
def load_and_split(kite_path):
    bpy.ops.wm.open_mainfile(filepath=kite_path)
    sc = bpy.context.scene
    sc.render.fps = FPS
    root = bpy.data.objects.get("ArdenKite_Stock")
    for o in list(bpy.data.objects):
        if o.name.startswith(("Body_LOD1", "Body_LOD2", "UCX_", "UBX_", "Socket_")):
            bpy.data.objects.remove(o, do_unlink=True)
    for o in list(bpy.data.objects):
        if o.parent is root and root is not None:
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = mw
    if root is not None:
        bpy.data.objects.remove(root, do_unlink=True)
    body = bpy.data.objects["Body_LOD0"]
    split_mesh(body, classify_body, "Panel_")
    for nm in ("Lights_Tail", "Lights_Brake", "Lights_Reverse"):
        split_mesh(bpy.data.objects[nm], lambda c, n, m: side(c.x), nm + "_")
    for nm in ("Indicator_L", "Indicator_R"):
        split_mesh(bpy.data.objects[nm], lambda c, n, m: "Front" if c.y < 0 else "Rear", nm + "_")
    parts = [o for o in bpy.data.objects if o.type == "MESH"]
    original = {o.name: o.matrix_world.copy() for o in parts}
    groups = {}
    for o in parts:
        groups.setdefault(group_of(o.name), []).append(o)
    return parts, original, groups


def explode_render(groups, folder):
    """Debug view: every armour group pushed away from the car centre, to check the cut lines."""
    os.makedirs(folder, exist_ok=True)
    for g, objs in groups.items():
        mn, mx = world_bbox(objs)
        c = (mn + mx) / 2
        d = c - CAR_CENTRE
        d.z *= 0.6
        for o in objs:
            o.matrix_world = Matrix.Translation(d * 0.9) @ o.matrix_world
    cam, target = setup_studio()
    out = []
    for k, (loc, tgt, lens) in {"explode_front34": ((7.5, -9.0, 4.0), (0, 0, 0.6), 40),
                                "explode_top": ((0, 0.01, 14.0), (0, 0, 0), 35),
                                "explode_rear34": ((-7.5, 9.0, 4.0), (0, 0, 0.6), 40)}.items():
        cam.location, target.location, cam.data.lens = loc, tgt, lens
        p = os.path.join(folder, f"kestrel_{k}.png")
        bpy.context.scene.render.filepath = p
        bpy.ops.render.render(write_still=True)
        out.append(p)
    return out


# ----------------------------------------------------------------------------------------------------------------------
# Studio for preview renders (same look as the Arden Kite previews)
# ----------------------------------------------------------------------------------------------------------------------
def make_mat(name, color, metallic=0.0, rough=0.5, emission=None, strength=0.0):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)  # Blender 5: new materials come with nodes
    p = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value = (*color, 1.0)
    p.inputs["Metallic"].default_value = metallic
    p.inputs["Roughness"].default_value = rough
    if emission:
        p.inputs["Emission Color"].default_value = (*emission, 1.0)
        p.inputs["Emission Strength"].default_value = strength
    m.diffuse_color = (*(emission or color), 1.0)
    return m


def setup_studio():
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE"
    sc.render.resolution_x, sc.render.resolution_y = 1280, 720
    sc.render.film_transparent = False
    try:
        sc.eevee.taa_render_samples = 32
        sc.eevee.use_raytracing = True
    except Exception:
        pass
    try:
        sc.view_settings.view_transform = "AgX"
    except Exception:
        pass
    if bpy.data.objects.get("Cam"):
        return bpy.data.objects["Cam"], bpy.data.objects["CamTarget"]
    w = bpy.data.worlds.new("Studio")
    sc.world = w
    bg = next(n for n in w.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.30, 0.32, 0.35, 1.0)
    bg.inputs[1].default_value = 0.55
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=30)
    me = bpy.data.meshes.new("StudioFloor")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(make_mat("M_StudioFloor", (0.16, 0.16, 0.17), rough=0.45))
    link(bpy.data.objects.new("StudioFloor", me))

    def area(name, loc, energy, size, rot, shape="SQUARE", size_y=None):
        ld = bpy.data.lights.new(name, "AREA")
        ld.energy, ld.size = energy, size
        if shape != "SQUARE":
            ld.shape, ld.size_y = shape, size_y
        o = bpy.data.objects.new(name, ld)
        o.location, o.rotation_euler = loc, rot
        link(o)

    area("Key", (5.0, -6.0, 8.0), 1800, 5.0, (math.radians(40), 0, math.radians(40)))
    area("Fill", (-7.0, 3.0, 5.5), 700, 6.0, (math.radians(55), 0, math.radians(-110)))
    area("Top", (0.0, 0.0, 9.0), 500, 2.0, (0, 0, 0), shape="RECTANGLE", size_y=8.0)
    sun = bpy.data.lights.new("Sun", "SUN")
    sun.energy, sun.angle = 1.2, math.radians(8)
    so = bpy.data.objects.new("Sun", sun)
    so.rotation_euler = (math.radians(50), 0, math.radians(30))
    link(so)
    target = link(bpy.data.objects.new("CamTarget", None))
    cam = link(bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam")))
    sc.camera = cam
    con = cam.constraints.new("TRACK_TO")
    con.target, con.track_axis, con.up_axis = target, "TRACK_NEGATIVE_Z", "UP_Y"
    return cam, target


# ----------------------------------------------------------------------------------------------------------------------
# Stage 2: robot-only parts (frame, head, hands, feet, neon), built in robot mode (rest pose) world space
# ----------------------------------------------------------------------------------------------------------------------
SLOTS = ["M_RobotFrame", "M_RobotJoint", "M_Neon", "M_Visor", "M_Paint"]
FRAME, JOINT, NEON, VISOR, PAINT = range(5)


def robot_materials():
    make_mat("M_RobotFrame", (0.045, 0.048, 0.055), metallic=0.9, rough=0.32)
    make_mat("M_RobotJoint", (0.018, 0.018, 0.02), metallic=0.7, rough=0.5)
    make_mat("M_Neon", (0.0, 0.0, 0.0), rough=0.4, emission=(0.05, 0.85, 1.0), strength=3.5)
    make_mat("M_Visor", (0.01, 0.02, 0.03), rough=0.08, emission=(0.10, 0.90, 1.0), strength=4.0)
    return [bpy.data.materials[n] for n in SLOTS]


def _faces_of(verts):
    return {f for v in verts for f in v.link_faces}


def _finish(bm, verts, mat, bevel, smooth=False):
    for f in _faces_of(verts):
        f.material_index = mat
        f.smooth = smooth
    if bevel > 0:
        vs = set(verts)
        edges = [e for e in bm.edges if e.verts[0] in vs and e.verts[1] in vs]
        bmesh.ops.bevel(bm, geom=edges, offset=bevel, segments=2, profile=0.5, affect="EDGES", clamp_overlap=True)


def box(bm, mat, centre, size, rot=None, bevel=0.015):
    m = Matrix.Translation(Vector(centre)) @ (rot or IDENT) @ Matrix.Diagonal((*size, 1.0))
    _finish(bm, bmesh.ops.create_cube(bm, size=1.0, matrix=m)["verts"], mat, bevel)


def _along(a, b):
    """Frame along a -> b: local Z = the segment, local Y = 'depth' (towards the robot's front for upright limbs, up for
    flat ones such as feet), local X = across. Returns a, b, length and the rotation matrix."""
    a, b = Vector(a), Vector(b)
    z = (b - a).normalized()
    ref = Vector((0, -1, 0)) if abs(z.y) < 0.7 else Vector((0, 0, 1))
    y = (ref - z * ref.dot(z)).normalized()
    x = y.cross(z)
    return a, b, (b - a).length, Matrix((x, y, z)).transposed().to_4x4()


def limb(bm, mat, a, b, w0, d0, w1=None, d1=None, bevel=0.025):
    """Box from a to b whose cross-section (w across, d deep) tapers from (w0, d0) to (w1, d1)."""
    a, b, length, rot = _along(a, b)
    w1, d1 = w1 or w0, d1 or d0
    verts = bmesh.ops.create_cube(bm, size=1.0)["verts"]
    m = Matrix.Translation((a + b) / 2) @ rot
    for v in verts:
        t = v.co.z + 0.5
        v.co = m @ Vector((v.co.x * (w0 + (w1 - w0) * t), v.co.y * (d0 + (d1 - d0) * t), v.co.z * length))
    _finish(bm, verts, mat, bevel)


def cyl(bm, mat, a, b, r, seg=20):
    a, b, length, rot = _along(a, b)
    m = Matrix.Translation((a + b) / 2) @ rot
    ret = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=seg, radius1=r, radius2=r, depth=length,
                                matrix=m)
    verts = ret["verts"]
    _finish(bm, verts, mat, 0, smooth=True)
    for f in _faces_of(verts):  # flat caps, smooth sides
        if len(f.verts) > 4:
            f.smooth = False


def ball(bm, mat, c, r, scale=(1, 1, 1)):
    m = Matrix.Translation(Vector(c)) @ Matrix.Diagonal((*scale, 1.0))
    verts = bmesh.ops.create_uvsphere(bm, u_segments=28, v_segments=16, radius=r, matrix=m)["verts"]
    _finish(bm, verts, mat, 0, smooth=True)


def visor(bm, centre, r, height, yscale):
    m = Matrix.Translation(Vector(centre)) @ Matrix.Diagonal((1.0, yscale, 1.0, 1.0))
    verts = bmesh.ops.create_cone(bm, cap_ends=False, segments=40, radius1=r, radius2=r, depth=height, matrix=m)["verts"]
    faces = _faces_of(verts)
    back = [f for f in faces if f.calc_center_median().y > centre[1] - 0.6 * r * yscale]
    bmesh.ops.delete(bm, geom=back, context="FACES")
    _finish(bm, [v for v in verts if v.is_valid], VISOR, 0, smooth=True)


def mirror_x(p):
    return (-p[0], p[1], p[2])


def build_robot_parts():
    """{bone: bmesh} of the robot-only geometry, in robot mode world space."""
    parts = {}

    def bm_for(bone):
        return parts.setdefault(bone, bmesh.new())

    bm = bm_for("Hips")
    box(bm, FRAME, (0, 0.04, 2.44), (0.92, 0.52, 0.40), bevel=0.05)
    box(bm, PAINT, (0, -0.20, 2.32), (0.30, 0.12, 0.22), bevel=0.03)
    box(bm, NEON, (0, -0.225, 2.52), (0.70, 0.02, 0.035), bevel=0)
    bm = bm_for("Spine")
    for i, z in enumerate((2.84, 2.98, 3.12)):
        box(bm, FRAME if i % 2 == 0 else JOINT, (0, 0.06, z), (0.60, 0.38, 0.12), bevel=0.02)
    bm = bm_for("Chest")
    box(bm, FRAME, (0, 0.20, 3.62), (1.12, 0.60, 0.96), bevel=0.05)
    box(bm, JOINT, (0, 0.25, 4.06), (0.80, 0.46, 0.14), bevel=0.03)
    for x in (0.50, -0.50):
        box(bm, NEON, (x, -0.105, 3.55), (0.025, 0.02, 0.60), bevel=0)
    cyl(bm_for("Neck"), JOINT, (0, 0.03, 4.08), (0, 0.02, 4.38), 0.10)
    bm = bm_for("Head")  # racing-helmet head: paint shell, wrap-around cyan visor, crest blade, swept fins
    ball(bm, PAINT, (0, 0.03, 4.64), 0.25, scale=(0.84, 1.12, 1.0))
    visor(bm, (0, 0.03, 4.655), 0.25 * 0.84 + 0.008, 0.10, 1.12 / 0.84)
    box(bm, FRAME, (0, -0.215, 4.735), (0.30, 0.06, 0.035), rot=Rx(-12), bevel=0.01)
    box(bm, FRAME, (0, -0.225, 4.555), (0.20, 0.07, 0.07), rot=Rx(10), bevel=0.012)
    box(bm, JOINT, (0, -0.195, 4.475), (0.13, 0.08, 0.06), bevel=0.012)
    box(bm, PAINT, (0, 0.05, 4.905), (0.028, 0.44, 0.07), rot=Rx(-8), bevel=0.008)
    for s in (1, -1):
        box(bm, FRAME, (0.205 * s, 0.10, 4.70), (0.025, 0.24, 0.10), rot=Rz(-12 * s) @ Rx(18), bevel=0.006)
        box(bm, PAINT, (0.19 * s, -0.08, 4.53), (0.035, 0.16, 0.12), rot=Rz(10 * s), bevel=0.01)
    for s, suf in ((1, ".L"), (-1, ".R")):
        def X(p):
            return p if s == 1 else mirror_x(p)

        bm = bm_for("Shoulder" + suf)
        cyl(bm, FRAME, X((0.30, 0.08, 3.95)), X((1.00, 0.07, 3.90)), 0.08)
        ball(bm, JOINT, X((1.06, 0.06, 3.88)), 0.17)
        bm = bm_for("UpperArm" + suf)
        cyl(bm, FRAME, X((1.08, 0.06, 3.86)), X((1.27, 0.10, 2.94)), 0.13)
        cyl(bm, JOINT, X((1.10, 0.20, 3.75)), X((1.26, 0.23, 3.05)), 0.035, seg=12)
        ball(bm, JOINT, X((1.27, 0.10, 2.94)), 0.13)
        bm = bm_for("Forearm" + suf)
        limb(bm, FRAME, X((1.27, 0.10, 2.94)), X((1.38, 0.02, 2.04)), 0.27, 0.27, 0.22, 0.22)
        limb(bm, NEON, X((1.135, 0.08, 2.85)), X((1.245, 0.0, 2.12)), 0.02, 0.02, bevel=0)
        cyl(bm, JOINT, X((1.37, 0.03, 2.10)), X((1.38, 0.02, 2.00)), 0.13)
        bm = bm_for("Hand" + suf)
        h, t = Vector(X((1.38, 0.02, 2.04))), Vector(X((1.42, -0.02, 1.64)))
        limb(bm, FRAME, h, h.lerp(t, 0.45), 0.10, 0.22, bevel=0.02)
        limb(bm, JOINT, h.lerp(t, 0.45), t, 0.11, 0.22, 0.10, 0.18, bevel=0.02)
        box(bm, FRAME, h.lerp(t, 0.30) + Vector((0, -0.13, 0)), (0.08, 0.07, 0.14), bevel=0.015)
        bm = bm_for("Thigh" + suf)
        limb(bm, FRAME, X((0.40, 0.02, 2.36)), X((0.45, -0.04, 1.30)), 0.34, 0.38, 0.30, 0.32, bevel=0.04)
        limb(bm, NEON, X((0.42, -0.175, 2.20)), X((0.45, -0.205, 1.45)), 0.025, 0.012, bevel=0)
        ball(bm, JOINT, X((0.40, 0.02, 2.36)), 0.17)
        ball(bm, JOINT, X((0.45, -0.04, 1.30)), 0.15)
        bm = bm_for("Shin" + suf)
        limb(bm, FRAME, X((0.45, -0.04, 1.30)), X((0.46, 0.08, 0.34)), 0.28, 0.30, 0.24, 0.26, bevel=0.03)
        ball(bm, JOINT, X((0.46, 0.08, 0.34)), 0.12)
        bm = bm_for("Foot" + suf)
        limb(bm, FRAME, X((0.46, 0.26, 0.12)), X((0.46, -0.42, 0.10)), 0.34, 0.20, bevel=0.03)
        box(bm, PAINT, X((0.46, -0.44, 0.10)), (0.36, 0.14, 0.16), bevel=0.03)
        box(bm, NEON, X((0.46, -0.10, 0.215)), (0.03, 0.50, 0.012), bevel=0)
    return parts


# ----------------------------------------------------------------------------------------------------------------------
# Stage 3: armature, parenting, car-mode pose and the transformation action
# ----------------------------------------------------------------------------------------------------------------------
def car_fold(p):
    """Where a robot joint sits in car mode: the robot lies face down inside the car, head under the hood."""
    p = Vector(p)
    return Vector((0.62 * p.x, 1.98 - 0.78 * p.z, 0.55 + 0.5 * p.y))


STAGE = {"Hips": (10, 40), "Spine": (14, 44), "Chest": (16, 46), "Neck": (36, 58), "Head": (40, 62),
         "Shoulder": (22, 52), "UpperArm": (24, 54), "Forearm": (26, 56), "Hand": (30, 58),
         "Thigh": (12, 42), "Shin": (14, 44), "Foot": (18, 46)}
HIDE_STAGE = {"Head": (42, 60), "Neck": (40, 58), "Hand": (30, 52)}
HIDE_DEFAULT = (12, 36)
CARONLY_STAGE = (4, 18)
TINY = 0.001


def base(name):
    return name.split(".")[0]


def build_rig(groups, original, robot_bms, mats):
    col = bpy.context.scene.collection
    arm_data = bpy.data.armatures.new("Kestrel_Rig")
    arm = link(bpy.data.objects.new("Kestrel_Rig", arm_data), col)
    bpy.context.view_layer.update()  # objects removed while splitting leave stale view-layer entries until an update
    for o in bpy.context.view_layer.objects:
        if o is not None:
            o.select_set(False)
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_data.edit_bones

    def new_bone(name, head, tail, parent):
        b = eb.new(name)
        b.head, b.tail, b.roll = Vector(head), Vector(tail), 0.0
        b.parent = eb[parent] if parent else None
        b.use_connect = False
        return b

    for n in SKELETON:
        new_bone(n, *JOINTS[n], PARENTS[n])
    deltas = {}
    for g, spec in ARMOUR.items():
        objs = groups[g]
        if spec["pivot"] == "bbox":
            mn, mx = world_bbox(objs)
            pivot = (mn + mx) / 2
        else:
            pivot = Vector(spec["pivot"])
        deltas[g] = Matrix.Translation(Vector(spec["target"])) @ spec["rot"] @ Matrix.Translation(-pivot)
        t = Vector(spec["target"])
        new_bone("Armour_" + g, t, t + Vector((0, 0, 0.25)), spec["bone"])
    bpy.ops.object.mode_set(mode="OBJECT")

    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"

    def parent_to(o, bone):
        mw = o.matrix_world.copy()
        o.parent, o.parent_type, o.parent_bone = arm, "BONE", bone
        o.matrix_parent_inverse = Matrix.Identity(4)
        bpy.context.view_layer.update()
        o.matrix_world = mw

    car_only = []
    for g, objs in groups.items():
        for o in objs:
            if g == "CarOnly":
                parent_to(o, "Root")
                car_only.append(o)
            else:
                o.matrix_world = deltas[g] @ original[o.name]
                parent_to(o, "Armour_" + g)
    robot_objs = []
    for n, bm in robot_bms.items():
        # Origin on the joint, so the part shrinks into its joint when it is hidden (object scale, never bone scale:
        # FBX importers can bake a tiny bone scale into the bind pose and blow its children up by the inverse).
        joint = Vector(JOINTS[n][0])
        bmesh.ops.translate(bm, verts=bm.verts, vec=-joint)
        me = bpy.data.meshes.new("Robot_" + n)
        bm.normal_update()
        bm.to_mesh(me)
        bm.free()
        for m in mats:
            me.materials.append(m)
        o = link(bpy.data.objects.new("Robot_" + n, me), col)
        o.location = joint
        bpy.context.view_layer.update()
        parent_to(o, n)
        robot_objs.append(o)
    return arm, deltas, robot_objs, car_only


def pose_locals(arm, deltas):
    """Local (loc, quat, scale) of every bone in car mode and in the armour 'unlock' pose."""
    vl = bpy.context.view_layer
    car, unlock = {}, {}

    def assign(name, m):
        pb = arm.pose.bones[name]
        pb.matrix = m
        vl.update()
        return pb.location.copy(), pb.rotation_quaternion.copy(), pb.scale.copy()

    rx90 = Rx(90).to_3x3()
    for n in SKELETON:
        if n == "Root":
            continue
        rest = arm.data.bones[n].matrix_local
        m = (rx90 @ rest.to_3x3()).to_4x4()
        m.translation = car_fold(JOINTS[n][0])
        car[n] = assign(n, m)
    centre = CAR_CENTRE
    for g in ARMOUR:
        n = "Armour_" + g
        m_car = deltas[g].inverted() @ arm.data.bones[n].matrix_local
        car[n] = assign(n, m_car)
        d = m_car.translation - centre
        d.z = 0.0
        off = (d.normalized() * 0.08 if d.length > 1e-6 else Vector()) + Vector((0, 0, 0.04))
        unlock[n] = assign(n, Matrix.Translation(off) @ m_car)
        assign(n, m_car)
    for pb in arm.pose.bones:
        pb.location, pb.rotation_quaternion, pb.scale = Vector(), Quaternion(), Vector((1, 1, 1))
    vl.update()
    return car, unlock


def animate(arm, car, unlock, robot_objs, car_only):
    sc = bpy.context.scene
    sc.frame_start, sc.frame_end = F_CAR, F_ROBOT
    ident = (Vector(), Quaternion(), Vector((1, 1, 1)))
    one, tiny_v = Vector((1, 1, 1)), Vector((TINY, TINY, TINY))

    def key_scale(o, frame, s):
        o.scale = s
        o.keyframe_insert("scale", frame=frame)

    for o in robot_objs:  # robot-only parts grow out of their joints
        s, e = HIDE_STAGE.get(base(o.parent_bone), HIDE_DEFAULT)
        for f, v in ((F_CAR, tiny_v), (s, tiny_v), (e, one), (F_ROBOT, one)):
            key_scale(o, f, v)
    for o in car_only:  # underbody, interior and inner panels shrink away
        s, e = CARONLY_STAGE
        for f, v in ((F_CAR, one), (s, one), (e, tiny_v), (F_ROBOT, tiny_v)):
            key_scale(o, f, v)

    def key(name, frame, lqs):
        pb = arm.pose.bones[name]
        loc, q, s = lqs
        if q.w < 0:
            q = -q
        pb.location, pb.rotation_quaternion, pb.scale = loc, q, s
        for path in ("location", "rotation_quaternion", "scale"):
            pb.keyframe_insert(path, frame=frame, group=name)

    for pb in arm.pose.bones:
        n = pb.name
        if n == "Root":
            key(n, F_CAR, ident)
            key(n, F_ROBOT, ident)
        elif n.startswith("Armour_"):
            ps, pe = STAGE[base(ARMOUR[n[7:]]["bone"])]
            for f, v in ((F_CAR, car[n]), (8, unlock[n]), (max(ps, 9), unlock[n]), (min(pe + 6, F_ROBOT - 2), ident),
                         (F_ROBOT, ident)):
                key(n, f, v)
        else:
            s, e = STAGE[base(n)]
            for f, v in ((F_CAR, car[n]), (s, car[n]), (e, ident), (F_ROBOT, ident)):
                key(n, f, v)
    act = arm.animation_data.action
    act.name = "Kestrel_CarToRobot"
    return act


def verify(arm, parts, original, robot_objs, car_only):
    sc = bpy.context.scene
    vl = bpy.context.view_layer
    rep = {}
    sc.frame_set(F_CAR)
    vl.update()
    worst, worst_name = 0.0, ""
    for o in parts:
        mw, orig = o.matrix_world, original[o.name]
        err = max(abs(mw[i][j] - orig[i][j]) for i in range(3) for j in range(4))
        if err > worst:
            worst, worst_name = err, o.name
    rep["car_mode_max_matrix_error"] = round(worst, 6)
    rep["car_mode_worst_part"] = worst_name
    rep["car_mode_robot_parts_max_scale"] = round(max(max(o.matrix_world.to_scale()) for o in robot_objs), 5)
    sc.frame_set(F_ROBOT)
    vl.update()
    vis = [o for o in parts if o not in car_only] + robot_objs
    mn, mx = world_bbox(vis)
    rep["robot_bbox_min"] = [round(v, 3) for v in mn]
    rep["robot_bbox_max"] = [round(v, 3) for v in mx]
    rep["robot_height_m"] = round(mx.z - mn.z, 3)
    rep["robot_mode_caronly_max_scale"] = round(max(max(o.matrix_world.to_scale()) for o in car_only), 5)
    rep["max_bone_scale_any_frame"] = round(max(max(pb.scale) for f in (F_CAR, F_ROBOT)
                                                for pb in [sc.frame_set(f) or p for p in arm.pose.bones]), 5)
    rep["bones"] = len(arm.data.bones)
    rep["triangles"] = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in parts + robot_objs)
    return rep


def render_set(folder):
    os.makedirs(folder, exist_ok=True)
    cam, target = setup_studio()
    sc = bpy.context.scene
    out = []
    shots = [("car_front34", F_CAR, (4.6, -6.2, 1.55), (0, -0.2, 0.55), 50)]
    for f in (1, 14, 26, 38, 50, 62, 72):
        shots.append((f"transform_f{f:02d}", f, (8.5, -11.0, 3.6), (0, 0, 1.9), 40))
    shots += [("robot_front34", F_ROBOT, (6.0, -8.5, 3.4), (0, 0, 2.6), 45),
              ("robot_front", F_ROBOT, (0, -11.5, 2.7), (0, 0, 2.5), 45),
              ("robot_side", F_ROBOT, (11.5, 0, 2.7), (0, 0, 2.5), 45),
              ("robot_back34", F_ROBOT, (-6.5, 8.5, 3.4), (0, 0, 2.6), 45),
              ("robot_head", F_ROBOT, (1.6, -2.8, 4.75), (0, 0, 4.55), 70)]
    for name, f, loc, tgt, lens in shots:
        sc.frame_set(f)
        cam.location, target.location, cam.data.lens = loc, tgt, lens
        p = os.path.join(folder, f"kestrel_{name}.png")
        sc.render.filepath = p
        bpy.ops.render.render(write_still=True)
        out.append(p)
    return out


def render_video(folder, hold=24):
    """MP4 of the transformation (plus a 1 s hold on the robot), 960x540."""
    os.makedirs(folder, exist_ok=True)
    cam, target = setup_studio()
    sc = bpy.context.scene
    cam.location, target.location, cam.data.lens = (8.5, -11.0, 3.6), (0, 0, 1.9), 40
    old = (sc.frame_end, sc.render.resolution_x, sc.render.resolution_y, sc.eevee.taa_render_samples)
    sc.frame_start, sc.frame_end = F_CAR, F_ROBOT + hold
    sc.render.resolution_x, sc.render.resolution_y = 960, 540
    sc.eevee.taa_render_samples = 16
    im = sc.render.image_settings
    try:
        im.media_type = "VIDEO"  # Blender 5: images and videos are separate media types
    except Exception:
        pass
    im.file_format = "FFMPEG"
    sc.render.ffmpeg.format = "MPEG4"
    sc.render.ffmpeg.codec = "H264"
    sc.render.ffmpeg.constant_rate_factor = "HIGH"
    path = os.path.join(folder, "kestrel_transform.mp4")
    sc.render.filepath = path
    bpy.ops.render.render(animation=True)
    sc.frame_end, sc.render.resolution_x, sc.render.resolution_y, sc.eevee.taa_render_samples = old
    return path


# ----------------------------------------------------------------------------------------------------------------------
# Stage 4: FBX for Unity, and a round-trip check of the file
# ----------------------------------------------------------------------------------------------------------------------
def export_fbx(arm, path):
    """Unity FBX with the project's prop facing (vc_tools VC_Unity_Prop: pivot at the origin, turned 180 deg about Z,
    so the front faces Unity +Z), the armature and the baked action. bake_space_transform stays off for this file:
    Blender documents it as broken with armatures and animations; Unity's Bake Axis Conversion (on by default in this
    project) converts the axes on import instead."""
    sys.path.insert(0, _here)
    import vc_tools
    a = dict(vc_tools.BASE_ARGS)
    a.update(vc_tools.PRESETS["prop"])
    a.update(object_types={"ARMATURE", "MESH", "EMPTY"}, bake_space_transform=False, path_mode="AUTO",
             bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
             bake_anim_use_all_actions=False, bake_anim_force_startend_keying=True, bake_anim_step=1.0,
             bake_anim_simplify_factor=0.0, add_leaf_bones=False, primary_bone_axis="Y", secondary_bone_axis="X",
             armature_nodetype="NULL")
    sc = bpy.context.scene
    sc.frame_start, sc.frame_end = F_CAR, F_ROBOT
    sc.name = "Kestrel_CarToRobot"  # the FBX take (Unity clip) is named after the scene
    sc.frame_set(F_ROBOT)  # static pose in the file = robot mode
    os.makedirs(os.path.dirname(path), exist_ok=True)
    saved = arm.matrix_world.copy()
    arm.matrix_world = Matrix.Rotation(math.radians(vc_tools.PROP_TURN_DEG), 4, "Z") @ saved
    vl = bpy.context.view_layer
    # Triangulate on export (keeping the car's custom normals): Unity discards self-intersecting n-gons it cannot
    # triangulate, which would leave holes in the panels.
    tri = []
    for o in arm.children_recursive:
        if o.type == "MESH":
            m = o.modifiers.new("VC_ExportTriangulate", "TRIANGULATE")
            m.quad_method, m.ngon_method, m.keep_custom_normals = "BEAUTY", "BEAUTY", True
            tri.append((o, m))
    try:
        for o in vl.objects:
            if o is not None:
                o.select_set(False)
        for o in [arm] + list(arm.children_recursive):
            o.hide_set(False)
            o.select_set(True)
        vl.objects.active = arm
        bpy.ops.export_scene.fbx(filepath=path, **a)
    finally:
        arm.matrix_world = saved
        for o, m in tri:
            o.modifiers.remove(m)
    return {k: (sorted(v) if isinstance(v, set) else v) for k, v in a.items()}


CAR_ONLY_NAMES = ("Interior", "Underbody", "Panel_Core")


def fbx_scale_curves(path):
    """Read the baked scale curves straight from the FBX: robot parts must go 0.001 -> 1, car-only parts 1 -> 0.001.
    (Blender's FBX importer does not re-apply object scale on bone-parented children, so a re-import alone cannot
    show this; Unity's importer reads these curves.)"""
    from io_scene_fbx import parse_fbx
    root, _ = parse_fbx.parse(path)
    objects = next(e for e in root.elems if e.id == b"Objects")
    conns = next(e for e in root.elems if e.id == b"Connections")
    name = {e.props[0]: (e.id, e.props[1].split(b"\x00\x01")[0].decode()) for e in objects.elems
            if e.id in (b"Model", b"AnimationCurveNode")}
    curve = {e.props[0]: e for e in objects.elems if e.id == b"AnimationCurve"}
    node_model, curve_node = {}, {}
    for c in conns.elems:
        if c.id != b"C" or c.props[0] != b"OP":
            continue
        src, dst = c.props[1], c.props[2]
        if src in curve:
            curve_node[src] = (dst, c.props[3].decode())
        elif name.get(src, (None,))[0] == b"AnimationCurveNode" and name.get(dst, (None,))[0] == b"Model":
            node_model[src] = name[dst][1]
    ends = {}
    for cu, (node, axis) in curve_node.items():
        if name.get(node, (None, ""))[1] == "S" and axis == "d|X" and node in node_model:
            vals = next(e for e in curve[cu].elems if e.id == b"KeyValueFloat").props[0]
            ends[node_model[node]] = (round(vals[0], 4), round(vals[-1], 4), len(vals))
    robot = {k: v for k, v in ends.items() if k.startswith("Robot_")}
    car_only = {k: v for k, v in ends.items() if k in CAR_ONLY_NAMES}
    return {"robot_parts": len(robot), "robot_parts_hidden_then_shown": all(v[0] <= 0.0011 and v[1] >= 0.999
                                                                           for v in robot.values()),
            "car_only_parts": len(car_only), "car_only_shown_then_hidden": all(v[0] >= 0.999 and v[1] <= 0.0011
                                                                              for v in car_only.values()),
            "keys_per_curve": sorted({v[2] for v in ends.values()})}


def check_fbx(path, ref=None):
    """Re-import the FBX into an empty scene (action, bones, sizes, per-part car-mode drift against ref) and read its
    scale curves."""
    curves = fbx_scale_curves(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    sc = bpy.context.scene
    arms = [o for o in sc.objects if o.type == "ARMATURE"]
    meshes = [o for o in sc.objects if o.type == "MESH"]
    out = {"armatures": len(arms), "meshes": len(meshes), "bones": len(arms[0].data.bones) if arms else 0}
    act = arms[0].animation_data.action if arms and arms[0].animation_data else None
    out["action"] = act.name if act else None
    out["action_frames"] = [round(v, 1) for v in act.frame_range] if act else None

    def dims(frame, keep):
        sc.frame_set(frame)
        bpy.context.view_layer.update()
        mn, mx = world_bbox([o for o in meshes if keep(o.name)])
        return [round(v, 3) for v in (mx - mn)]

    start = int(act.frame_range[0]) if act else 1  # Blender's importer shifts the take by one frame
    end = int(act.frame_range[1]) if act else 72
    out["car_mode_size_xyz_car_parts"] = dims(start, lambda n: not n.startswith("Robot_"))
    out["robot_mode_size_xyz"] = dims(end, lambda n: n not in CAR_ONLY_NAMES)
    if ref:
        sc.frame_set(start)
        bpy.context.view_layer.update()
        drift = []
        for o in meshes:
            if o.name in ref and o.name not in CAR_ONLY_NAMES and o.name != "__bones__":
                mn, mx = world_bbox([o])
                smn, smx = ref[o.name]  # the prop export turned the model 180 deg about Z: x -> -x, y -> -y
                rmn, rmx = (-smx.x, -smx.y, smn.z), (-smn.x, -smn.y, smx.z)
                d = max(max(abs(a - b) for a, b in zip(mn, rmn)), max(abs(a - b) for a, b in zip(mx, rmx)))
                drift.append((round(d, 4), o.name))
        drift.sort(reverse=True)
        out["car_mode_drift_m_worst"] = drift[:6]
        if arms and "__bones__" in ref:  # bone roots (FBX nodes) in car mode, against the source rig
            am = arms[0].matrix_world
            bd = []
            for n, h in ref["__bones__"].items():
                pb = arms[0].pose.bones.get(n)
                if pb:
                    w = am @ pb.head
                    bd.append((round(max(abs(w.x + h.x), abs(w.y + h.y), abs(w.z - h.z)), 5), n))
            bd.sort(reverse=True)
            out["car_mode_bone_root_error_m_worst"] = bd[:4]
    out["scale_curves"] = curves
    return out


# ----------------------------------------------------------------------------------------------------------------------
# Main
# ----------------------------------------------------------------------------------------------------------------------
def main():
    a = args()
    print("[Kestrel] project", PROJECT, "| kite", a["kite"], "| stage", a["stage"])
    parts, original, groups = load_and_split(a["kite"])
    report = {"parts": len(parts), "groups": {g: sorted(o.name for o in objs) for g, objs in sorted(groups.items())},
              "faces": {o.name: len(o.data.polygons) for o in parts if o.name.startswith("Panel_")}}
    if a["stage"] == "split":
        report["renders"] = explode_render(groups, a["renders"])
        print("[Kestrel] REPORT " + json.dumps(report))
        return
    mats = robot_materials()
    arm, deltas, robot_objs, car_only = build_rig(groups, original, build_robot_parts(), mats)
    car, unlock = pose_locals(arm, deltas)
    act = animate(arm, car, unlock, robot_objs, car_only)
    report.update(verify(arm, parts, original, robot_objs, car_only))
    report["action"] = act.name
    report["frames"] = [F_CAR, F_ROBOT, FPS]
    os.makedirs(a["out"], exist_ok=True)
    blend = os.path.join(a["out"], "Kestrel.blend")
    bpy.context.scene.frame_set(F_ROBOT)
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    report["blend"] = blend
    if a["render"]:
        report["renders"] = render_set(a["renders"])
        if "--video" in sys.argv:
            try:
                report["video"] = render_video(a["renders"])
            except Exception as e:  # a missing video codec must not fail the build
                report["video_error"] = repr(e)
    if a["export"]:
        fbx = os.path.join(a["out"], "export", "Kestrel.fbx")
        report["fbx"] = fbx
        bpy.context.scene.frame_set(F_CAR)
        bpy.context.view_layer.update()
        ref = {o.name: world_bbox([o]) for o in parts}
        ref["__bones__"] = {pb.name: arm.matrix_world @ pb.head for pb in arm.pose.bones}
        # Car-mode centre of every visible car part in Unity coordinates, for the Unity import check
        # (Assets/_Veyra/Editor/KestrelImport.cs). VC_Unity_Prop: Blender (x, y, z) -> Unity (-x, z, -y).
        with open(os.path.join(a["out"], "export", "Kestrel_carmode_reference.txt"), "w") as fh:
            fh.write("# part  unity_x unity_y unity_z  (car-mode bounds centre, metres)\n")
            for o in parts:
                if o.name not in CAR_ONLY_NAMES:
                    mn, mx = ref[o.name]
                    c = (mn + mx) / 2
                    fh.write(f"{o.name} {-c.x:.5f} {c.z:.5f} {-c.y:.5f}\n")
        report["fbx_args"] = export_fbx(arm, fbx)
        report["fbx_check"] = check_fbx(fbx, ref)
    with open(os.path.join(a["out"], "build_report.json"), "w") as fh:
        json.dump(report, fh, indent=1)
    print("[Kestrel] REPORT " + json.dumps({k: v for k, v in report.items() if k not in ("groups", "faces")}))


if __name__ == "__main__":
    main()
