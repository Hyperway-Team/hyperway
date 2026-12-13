"""Pose and export the Blender Studio CC0 realistic hand with Blender --background --python scripts/build_explorer_glove.py.

The relaxed and grasped shapes share one mesh. Coordinates below are in metres in
the Player grip frame, whose origin is the centre of the original station filter.
The adapted Dan Ulrich source mesh and its origin record are in assets/source/blender.
"""

import math
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[1]
RESOURCE = ROOT / "unity/Assets/Hyperway/Resources/ExplorerGlove.glb"
SOURCE = ROOT / "assets/source/explorer-glove.blend"
V = Vector
bpy.ops.wm.read_factory_settings(use_empty=True)

materials = []
verts, closed, faces, surface = [], [], [], []


def material(name, color, roughness, metallic=0.0):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*color, 1)
    shader.inputs["Roughness"].default_value = roughness
    shader.inputs["Metallic"].default_value = metallic
    materials.append(mat)
    return len(materials) - 1


cloth = material("Dusk blue brushed twill", (0.082, 0.117, 0.143), 0.89)
fold = material("Deep indigo knitted cuff", (0.035, 0.054, 0.071), 0.94)
skin = material("Fair skin with warm undertone", (0.78, 0.57, 0.47), 0.72)
nail = material("Translucent rose nail bed", (0.72, 0.48, 0.43), 0.56)
edge = material("Ivory free nail edge", (0.82, 0.70, 0.62), 0.60)


def add_skin_texture():
    # A packed original diffuse map. Noise varies over a few millimetres and
    # fine shallow lines follow each finger joint across its dorsal surface.
    import os
    import tempfile

    n = 512
    y, x = np.mgrid[0:n, 0:n]
    along = x / (n - 1) * 0.34 - 0.20
    height = y / (n - 1) * 0.22 - 0.11
    rng = np.random.default_rng(7331)
    grain = rng.normal(0, 0.007, size=(n, n))
    marbling = 0.012 * np.sin(90 * along + 42 * height) + 0.008 * np.cos(
        174 * height - 65 * along
    )
    pores = np.maximum(0, rng.normal(0.03, 0.23, (n, n)) - 0.37)
    colour = np.empty((n, n, 4), dtype=np.float32)
    for k, base in enumerate((0.905, 0.767, 0.697)):
        colour[:, :, k] = base + grain + marbling - pores * 0.09
    # Small soft red variations at finger joints; shallow, broken skin folds.
    for h in (0.034, 0.013, -0.008, -0.029):
        for z in (0.017, 0.052, 0.070):
            across = height - h
            dz = along - z
            band = np.exp(-((across / 0.010) ** 4) - ((dz / 0.008) ** 2))
            colour[:, :, 1] -= 0.027 * band
            colour[:, :, 2] -= 0.023 * band
            for shift in (-0.0023, 0.0016):
                line = np.exp(
                    -(((dz - shift - 7 * across * across) / 0.00071) ** 2)
                ) * np.exp(-((across / 0.008) ** 4))
                colour[:, :, :3] -= 0.031 * line[:, :, None]
    # Creases have an irregular relief pattern, with a little blood colour
    # where the finger pads and knuckles meet the palm.
    for z, h, w in (
        (-0.027, 0.006, 0.013),
        (-0.038, 0.017, 0.010),
        (-0.075, 0.013, 0.010),
        (0.056, 0.004, 0.042),
    ):
        tone = np.exp(-(((along - z) / 0.030) ** 2) - ((height - h) / w) ** 2)
        colour[:, :, 1] -= 0.015 * tone
        colour[:, :, 2] -= 0.013 * tone
    for z, h, slope in (
        (-0.035, 0.005, 0.34),
        (-0.048, 0.001, -0.17),
        (-0.087, 0, -0.07),
    ):
        dz = along - z - slope * (height - h) - 2.8 * (height - h) ** 2
        fold = np.exp(-((dz / 0.00065) ** 2) - ((height - h) / 0.026) ** 4)
        colour[:, :, :3] -= 0.035 * fold[:, :, None]
    colour[:, :, 3] = 1
    image = bpy.data.images.new(
        "Palm grain and knuckle creases", width=n, height=n, alpha=False
    )
    image.colorspace_settings.name = "sRGB"
    image.pixels.foreach_set(np.ascontiguousarray(np.clip(colour, 0, 1).ravel()))
    with tempfile.TemporaryDirectory() as scratch:
        image.filepath_raw = os.path.join(scratch, "skin.png")
        image.file_format = "PNG"
        image.save()
        image.pack()
    node = materials[skin].node_tree.nodes.new("ShaderNodeTexImage")
    node.image = image
    materials[skin].node_tree.links.new(
        node.outputs["Color"],
        materials[skin].node_tree.nodes.get("Principled BSDF").inputs["Base Color"],
    )


add_skin_texture()


def blender(v):
    return (-v.x, -v.z, v.y)


# The CC0 source is the evaluated level-one sculpture from Dan Ulrich's
# "Hand  - Realistic". Keep its topology, including nail beds and first web.
BASE = ROOT / "assets/source/blender/realistic-hand-v1.4.1.blend"
with bpy.data.libraries.load(str(BASE)) as (available, imported):
    imported.objects = ["Dan Ulrich - Realistic hand"]
hand_asset = imported.objects[0]
source = np.array([v.co[:] for v in hand_asset.data.vertices], dtype=np.float64)
polygons = [tuple(p.vertices) for p in hand_asset.data.polygons]
source_normals = np.array([v.normal[:] for v in hand_asset.data.vertices])
scale = 0.90


def frame_points(xyz):
    xyz = np.asarray(xyz)
    x, y, z = xyz.T
    forward = scale * (-z - 0.1)
    return np.column_stack(
        (
            0.090 - scale * y + 0.26 * np.maximum(0, -forward - 0.023),
            scale * (x - 0.004),
            forward,
        )
    )


def smooth(lo, hi, value):
    t = np.clip((value - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def unit(a):
    return a / np.maximum(1e-10, np.linalg.norm(a, axis=-1, keepdims=True))


def joint(x, z, width):
    # Cross-sections of the actual sculpt give the digit centre and thickness
    # at MCP, PIP, DIP and the distal pad. Units are source metres.
    region = source[(abs(source[:, 0] - x) < width) & (abs(source[:, 2] - z) < 0.0045)]
    if len(region) < 2:
        raise ValueError(("missing phalanx", x, z))
    lo, hi = np.min(region, axis=0), np.max(region, axis=0)
    return ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, z)


# Centres along the original digit silhouettes. The little finger knuckle
# starts nearer the wrist; its last joint clears the ring finger in the rest pose.
chains = [
    [
        (0.033, -0.014, 0.016),
        (0.056, -0.046, 0.011),
        (0.072, -0.074, 0.010),
        (0.085, -0.095, 0.009),
    ],
    [
        (0.038, -0.099, 0.012),
        (0.046, -0.144, 0.010),
        (0.051, -0.169, 0.009),
        (0.054, -0.187, 0.009),
    ],
    [
        (0.013, -0.102, 0.011),
        (0.015, -0.151, 0.011),
        (0.018, -0.179, 0.010),
        (0.019, -0.201, 0.009),
    ],
    [
        (-0.012, -0.099, 0.011),
        (-0.014, -0.143, 0.010),
        (-0.012, -0.169, 0.009),
        (-0.013, -0.189, 0.009),
    ],
    [
        (-0.032, -0.086, 0.011),
        (-0.043, -0.122, 0.009),
        (-0.048, -0.143, 0.008),
        (-0.052, -0.158, 0.008),
    ],
]
paths = [frame_points([joint(*j) for j in chain]) for chain in chains]
base = frame_points(source)


def transported(query, path, target):
    # Sweep the source bone frame along its posed centreline. Smooth frames
    # over the joints keep the authored knuckle loops and volar folds intact.
    a, b = path[:-1], path[1:]
    bone = b - a
    t_raw = ((query[:, None, :] - a) * bone).sum(2) / (bone * bone).sum(1)
    t = np.clip(t_raw, 0, 1)
    closest = a + t[:, :, None] * bone
    sq = ((query[:, None, :] - closest) ** 2).sum(2)
    seg = sq.argmin(1)
    rows = np.arange(len(query))
    u = t[rows, seg]
    origin = closest[rows, seg]

    # Blend neighbouring segment tangents around hinges, without scaling tissue.
    def bases(poly):
        segments = unit(np.diff(poly, axis=0))
        directions = unit(
            np.vstack((segments[0], segments[:-1] + segments[1:], segments[-1]))
        )
        f = unit(directions[seg] * (1 - u[:, None]) + directions[seg + 1] * u[:, None])
        across = np.array((0.0, 1.0, 0.0))
        up = unit(across - (f @ across)[:, None] * f)
        dorsal = unit(np.cross(up, f))
        return np.stack((dorsal, up, f), axis=2)

    before = bases(path)
    after = bases(target)
    dst = target[seg] * (1 - u[:, None]) + target[seg + 1] * u[:, None]
    local = np.einsum("nji,nj->ni", before, query - origin)
    result = dst + np.einsum("nij,nj->ni", after, local)
    progress = seg + u
    progress = np.where((seg == 0) & (u == 0), t_raw[:, 0], progress)
    return result, sq[rows, seg], progress


def posed(gripped):
    offsets = []
    influences = []
    for d, path in enumerate(paths):
        lengths = np.linalg.norm(np.diff(path, axis=0), axis=1)
        arc = np.r_[0, np.cumsum(lengths)]
        if d == 0:
            # Opposition rotates the thumb across the front of the barrel while
            # the index and remaining digits close around the opposite quadrant.
            if gripped:
                target = np.array(
                    [
                        path[0],
                        (0.090, 0.026, -0.057),
                        (0.061, 0.036, -0.061),
                        (0.033, 0.034, -0.071),
                    ]
                )
            else:
                target = path.copy()
                target[1:] += np.array(
                    [
                        [0.002, -0.006, 0.002],
                        [0.001, -0.016, 0.008],
                        [-0.003, -0.027, 0.010],
                    ]
                )
        elif gripped:
            radius = (0.0794, 0.0794, 0.0791, 0.0776)[d - 1]
            start = (0.12, 0.15, 0.10, -0.045)[d - 1]
            theta = start + arc / radius
            target = np.column_stack(
                (
                    radius * np.cos(theta),
                    path[0, 1] - 0.003 * arc / arc[-1],
                    radius * np.sin(theta),
                )
            )
        else:
            target = path.copy()
            # Bring the splayed reference fingers together, retaining their bone
            # lengths. The MCP, PIP and distal joints form a relaxed cascade;
            # each digit keeps its own skin surface and a little clearance.
            end_y = (0.0275, 0.0090, -0.0085, -0.0235)[d - 1]
            angles = ((10, 20, 28), (12, 23, 32), (14, 26, 36), (13, 28, 39))[d - 1]
            for j in range(1, 4):
                fraction = arc[j] / arc[-1]
                y = path[0, 1] + fraction * (end_y - path[0, 1])
                dy = y - target[j - 1, 1]
                projected = math.sqrt(lengths[j - 1] ** 2 - dy**2)
                angle = math.radians(angles[j - 1])
                target[j] = target[j - 1] + np.array(
                    (-math.sin(angle) * projected, dy, math.cos(angle) * projected)
                )
        mapped, sq, progress = transported(base, path, target)
        # The first web blends across the CMC region; distal phalanges keep
        # their own topology and cannot borrow a neighbouring digit's bend.
        sigma = (0.014 if d == 0 else 0.012) - 0.007 * smooth(0.02, 0.75, progress)
        proximity = np.exp(-sq / (2 * sigma * sigma))
        root = smooth(-0.72, 0.45, progress)
        offsets.append(mapped - base)
        influences.append((proximity, root))
    weights = np.asarray([v[0] for v in influences])
    roots = np.asarray([v[1] for v in influences])
    weights /= np.maximum(np.sum(weights, axis=0), 1e-18)
    return base + (np.asarray(offsets) * (weights * roots)[:, :, None]).sum(0)


def rest_wrist(pose):
    # Blend the small deviation through the carpus. The cuff and forearm lie
    # behind the pivot; all five digits share the same rigid rotation beyond it.
    pivot_x, pivot_z = 0.11759997, -0.1178
    angle = np.radians(-2.65) * smooth(pivot_z, -0.094, pose[:, 2])
    x, z = pose[:, 0] - pivot_x, pose[:, 2] - pivot_z
    result = pose.copy()
    result[:, 0] = pivot_x + np.cos(angle) * x + np.sin(angle) * z
    result[:, 2] = pivot_z - np.sin(angle) * x + np.cos(angle) * z
    return result


straight_wrist = posed(False)
relaxed = rest_wrist(straight_wrist)
grasp = posed(True)
verts.extend(blender(V(row)) for row in relaxed)
closed.extend(blender(V(row)) for row in grasp)
faces.extend(polygons)
# Assign colour to the original sculpted nail plates, retaining the existing
# nail-fold loops. Pad colouring is part of the packed skin map.
for poly in hand_asset.data.polygons:
    indices = list(poly.vertices)
    c = source[indices].mean(0)
    normal = source_normals[indices].mean(0)
    mat = skin
    for d, path in enumerate(chains):
        x, z, width = path[-1]
        z0 = z + 0.006
        if ((c[0] - x) / (0.0066 if d < 4 else 0.0056)) ** 2 + (
            (c[2] - z0) / 0.0095
        ) ** 2 < 1 and normal[1] < -0.45:
            mat = edge if c[2] < z + 0.0002 else nail
            break
    surface.append(mat)
bpy.data.objects.remove(hand_asset, do_unlink=True)

# Match the actual forearm cross-sections. The lip rolls inward through the
# skin and the lining continues over the complete end of the sculpted wrist.
# Rays are in the transverse plane; the arm section is star-shaped here.
angles = np.arange(48) * 2 * np.pi / 48
directions = np.column_stack((np.cos(angles), np.sin(angles)))
edges = np.array(
    sorted(
        {
            tuple(sorted((a, b)))
            for face in polygons
            for a, b in zip(face, (*face[1:], face[0]), strict=True)
        }
    )
)
starts, ends = straight_wrist[edges[:, 0]], straight_wrist[edges[:, 1]]


def wrist_profile(plane, clearance, z=None):
    crosses = (starts[:, 2] > plane) != (ends[:, 2] > plane)
    a, b = starts[crosses], ends[crosses]
    hits = (
        a[:, :2]
        + (b[:, :2] - a[:, :2]) * ((plane - a[:, 2]) / (b[:, 2] - a[:, 2]))[:, None]
    )
    center = (hits.min(axis=0) + hits.max(axis=0)) / 2
    offset = hits - center
    radii = np.interp(
        angles,
        np.arctan2(offset[:, 1], offset[:, 0]),
        np.linalg.norm(offset, axis=1),
        period=2 * np.pi,
    )
    return np.column_stack(
        (
            center + directions * (radii + clearance)[:, None],
            np.full(len(angles), plane if z is None else z),
        )
    )


# Extend the forearm along the metacarpal axis. The earlier shirt path
# deflected downward before the wrist; the sleeve taper should describe
# fabric around two straight forearm bones rather than bend their centreline.
cuff_start = wrist_profile(-0.151, 0.007).mean(axis=0)
lip_center = wrist_profile(-0.1178, 0.0013).mean(axis=0)
metacarpals = (paths[2][0] + paths[3][0]) / 2
axis = (metacarpals[:2] - lip_center[:2]) / (metacarpals[2] - lip_center[2])
rings = []
for z, rx, ry in (
    (-0.430, 0.058, 0.061),
    (-0.345, 0.053, 0.056),
    (-0.264, 0.048, 0.051),
    (-0.222, 0.045, 0.047),
    (-0.199, 0.043, 0.045),
    (-0.186, 0.042, 0.043),
    (-0.174, 0.040, 0.041),
):
    center = cuff_start[:2] + (z - cuff_start[2]) * axis
    rings.append(
        np.column_stack((center + directions * (rx, ry), np.full(len(angles), z)))
    )
entry = wrist_profile(-0.151, 0.008, -0.163)
entry[:, :2] += (-0.163 - cuff_start[2]) * axis
rings.append(entry)
for plane, clearance in (
    (-0.151, 0.007),
    (-0.145, 0.006),
    (-0.136, 0.0055),
    (-0.129, 0.0045),
    (-0.123, 0.0038),
    (-0.119, 0.003),
    (-0.1178, 0.0013),
    (-0.1185, -0.0015),
    (-0.123, -0.0017),
    (-0.135, -0.0019),
    (-0.153, -0.002),
):
    rings.append(wrist_profile(plane, clearance))
start = len(verts)
for ring in rings:
    positions = [blender(V(point)) for point in ring]
    verts.extend(positions)
    closed.extend(positions)
count = len(angles)
for i in range(len(rings) - 1):
    for j in range(count):
        a, b = start + i * count + j, start + i * count + (j + 1) % count
        faces.append((a, b, b + count, a + count))
        surface.append(cloth if i < 7 else fold)
for i in (0, len(rings) - 1):
    faces.append(tuple(start + i * count + j for j in range(count)))
    surface.append(cloth if i == 0 else fold)

mesh = bpy.data.meshes.new("Anatomical explorer hand")
mesh.from_pydata(verts, [], faces)
for mat in materials:
    mesh.materials.append(mat)
for poly, mat in zip(mesh.polygons, surface, strict=True):
    poly.material_index = mat
    poly.use_smooth = True
# Consistent orientation across the independently closed sewn components.
bm = bmesh.new()
bm.from_mesh(mesh)
bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
bm.to_mesh(mesh)
bm.free()
uv = mesh.uv_layers.new(name="Skin")
for loop in mesh.loops:
    co = mesh.vertices[loop.vertex_index].co
    uv.data[loop.index].uv = ((0.20 - co.y) / 0.34, (co.z + 0.11) / 0.22)
obj = bpy.data.objects.new("RightGlove", mesh)
bpy.context.collection.objects.link(obj)
bpy.context.view_layer.objects.active = obj
obj.select_set(True)
obj.shape_key_add(name="Relaxed")
shape = obj.shape_key_add(name="Grip")
for vertex, co in zip(shape.data, closed, strict=True):
    vertex.co = co
# Mirror the finished geometry and both morph frames in the source. Positive
# instance scale keeps every skinned renderer and its winding consistent.
left_mesh = mesh.copy()
left_mesh.name = "Left anatomical explorer hand"
for v in left_mesh.vertices:
    v.co.x *= -1
for key in left_mesh.shape_keys.key_blocks:
    for point in key.data:
        point.co.x *= -1
for poly in left_mesh.polygons:
    poly.flip()
left = bpy.data.objects.new("LeftGlove", left_mesh)
bpy.context.collection.objects.link(left)
SOURCE.parent.mkdir(exist_ok=True, parents=True)
RESOURCE.parent.mkdir(exist_ok=True, parents=True)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE), compress=True)
bpy.ops.export_scene.gltf(
    filepath=str(RESOURCE),
    export_format="GLB",
    # Share one vertex and morph stream across the five material sections on each hand.
    export_shared_accessors=True,
    export_try_sparse_sk=False,
    export_morph=True,
    export_morph_normal=True,
    export_animations=False,
    export_yup=True,
)
