"""Register the archived cliff-side flagstones to the three feet of the runtime Tidal Court.

restore_walkway(court, pavement_source) runs after bank_mesh and before Court.write.
The pavement source is the P02 GLB or the same selected meshes in a compact GLB.
Route limits, ground elevation and the causeway footing come
from that asset. P02 registers the middle and far fins farther apart than v0.3.4.
"""

import copy
import mmap

import numpy as np
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

ROAD = "ruin.processional-way.cliff-walk"
FOOTING = "ruin.processional-way.cliff-footing"
SOURCE_ROAD = "ruin.processional-way"
SOURCE_FOOTING = "ruin.court.causeway-foundation"
ARCHIVE_SHA256 = "7797d725def40719677588e762b6bad6a0dd1faa932cbf59311c6a5ab11c6b3f"

# Original P02 survey axes in glTF (Y up). S measures out from the cliff.
S = np.array((0.859, 0.0, -0.512))
S /= np.linalg.norm(S)
N = np.array((S[2], 0.0, -S[0]))
UP = np.array((0.0, 1.0, 0.0))
# P02 station, v0.3.4 station, lateral translation, grade correction,
# surveyed P02 road centre. Only the first and last cross-sections are cut.
STATIONS = np.array(
    [
        (3.40, 2.84, 0.08, 0.055, -4.88),
        (5.00, 3.93, 0.00, 0.050, -4.78),
        (6.15, 4.76, -0.26, 0.045, -5.19),
        (8.00, 6.12, -0.02, 0.050, -5.22),
        (14.0, 9.90, -0.18, 0.030, -3.98),
        (22.8, 15.38, -2.49, 0.015, -1.75),
        (28.0, 19.05, -1.50, 0.045, -3.13),
        (35.7, 24.60, 0.10, 0.360, -5.10),
        (38.0, 26.18, 0.04, 0.300, -5.58),
        (41.2, 28.45, 0.00, 0.160, -6.24),
    ]
)
CLIFF_REGISTER = np.array(
    [
        (1.8, 0.0),
        (3.6, 0.65),
        (4.9, 1.8),
        (7.0, 1.9),
        (10.0, 2.0),
        (13.0, 1.9),
        (15.4, 1.55),
        (17.0, 1.8),
        (19.1, 2.55),
        (21.0, 3.1),
        (22.6, 3.85),
        (24.6, 4.85),
        (25.55, 4.55),
        (26.60, 3.00),
        (28.35, 0.0),
    ]
)


def ease(lo, hi, value):
    t = np.clip((value - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def register(p):
    s, n = p @ S, p @ N
    target, shift, lift = (
        np.interp(n, STATIONS[:, 0], STATIONS[:, j]) for j in (1, 2, 3)
    )
    # Register the waterward edge beside the original flagstone approach. Its
    # cliff-side outline was surveyed in the sealed model. At the closest
    # approach to the fan stair (N=4.96) the coping stays on the cliff side of
    # the entire stair, including its bevelled lower riser. The beginning is
    # bedded beneath the old flagstones so the branch grows out of their edge.
    donor_edge = np.interp(
        n,
        [3.4, 4.0, 4.96, 5.05, 5.16, 6.1, 7.0, 7.4, 8.0],
        [-3.64, -3.60, -3.595, -3.36, -3.16, -3.16, -3.18, -3.18, -3.55],
    )
    boundary = np.interp(
        target,
        [2.84, 3.45, 3.93, 4.7, 4.96, 5.32, 5.52, 5.72, 6.12],
        [-5.00, -5.24, -5.21, -5.07, -5.12, -5.12, -5.11, -4.72, -3.58],
    )
    width = np.interp(
        target,
        [2.84, 3.45, 3.93, 4.33, 4.76, 5.32, 6.12],
        [0.13, 0.22, 0.41, 0.45, 0.51, 0.64, 1.0],
    )
    near_s = boundary + (s - donor_edge) * width
    blend = 1 - ease(5.65, 6.12, target)
    shifted_s = (s + shift) * (1 - blend) + near_s * blend
    # Bring the added curb just below the preserved stones through the seam.
    # Neither the original road nor the stair receives a position or material edit.
    lift -= 0.19 * (1 - ease(4.9, 6.12, target))
    return (
        p
        + (shifted_s - s)[:, None] * S
        + (target - n)[:, None] * N
        + lift[:, None] * UP
    )


def centreline():
    """Blender XY route samples for physics or inspection; raycast Z on the mesh."""
    stations = STATIONS[:-2, 1]
    centres = STATIONS[:-2, 4] + STATIONS[:-2, 2]
    centres[:3] = [-4.78, -5.24, -6.06]
    # Follow the middle of the bypass through the gap between the landing and
    # the cliff. Its seaward edge separates from the retained staircase here.
    stations = np.insert(stations, 3, 5.5)
    centres = np.insert(centres, 3, -6.15)
    return [
        (float(p[0]), float(-p[2]))
        for p in stations[:, None] * N + centres[:, None] * S
    ]


def cliff(p):
    s, n = p @ S, p @ N
    shift = np.interp(n, *CLIFF_REGISTER.T, left=0, right=0)
    shift *= ease(-15, -9, s) * (1 - ease(-0.5, 3.5, s))
    return p - shift[:, None] * S


def array(asset, index):
    a = asset.doc["accessors"][index]
    view = asset.doc["bufferViews"][a["bufferView"]]
    dtype = np.dtype({5123: "<u2", 5125: "<u4", 5126: "<f4"}[a["componentType"]])
    size = {"VEC3": 3, "VEC2": 2, "SCALAR": 1}[a["type"]]
    offset = view.get("byteOffset", 0) + a.get("byteOffset", 0)
    fresh = offset >= asset.original_size
    buf = asset.extra if fresh else asset.data
    at = offset - asset.original_size if fresh else asset.start + offset
    v = np.ndarray(
        (a["count"], size),
        dtype,
        buf,
        offset=at,
        strides=(view.get("byteStride", size * dtype.itemsize), dtype.itemsize),
    )
    # Never leave a memoryview on the bytearray across later appends.
    return v.copy() if fresh else v


def normalised(v):
    return v / np.maximum(1e-12, np.linalg.norm(v, axis=1, keepdims=True))


def mapped(vertices, normals, warp):
    # Transform original split normals by the local inverse transpose. These
    # include the angular breaks between individual stones and basalt columns.
    eps = 0.002
    dx, dy, dz = [
        (warp(vertices + e * eps) - warp(vertices - e * eps)) / (2 * eps)
        for e in np.eye(3)
    ]
    n = (
        np.cross(dy, dz) * normals[:, :1]
        + np.cross(dz, dx) * normals[:, 1:2]
        + np.cross(dx, dy) * normals[:, 2:3]
    )
    return warp(vertices), normalised(n)


def clip(data, faces, low, high):
    """Clip only boundary triangles and interpolate their normals and UVs."""
    stations = data[:, :3] @ N
    ns = stations[faces]
    use = (ns.max(axis=1) >= low) & (ns.min(axis=1) <= high)
    faces, ns = faces[use], ns[use]
    full = (ns.min(axis=1) >= low) & (ns.max(axis=1) <= high)
    ids, inside = np.unique(faces[full].reshape(-1), return_inverse=True)
    boundary, triangles = [], []
    for tri in faces[~full]:
        polygon = list(data[tri])
        for limit, sign in ((low, 1), (high, -1)):
            if not polygon:
                break
            output = []
            for a, b in zip(polygon, polygon[1:] + polygon[:1], strict=True):
                da, db = sign * (a[:3] @ N - limit), sign * (b[:3] @ N - limit)
                if da >= 0:
                    output.append(a)
                if da * db < 0:
                    output.append(a + (b - a) * (da / (da - db)))
            polygon = output
        if len(polygon) >= 3:
            start = len(ids) + len(boundary)
            triangles.extend(
                (start, start + k, start + k + 1) for k in range(1, len(polygon) - 1)
            )
            boundary.extend(polygon)
    values = np.vstack((data[ids], np.asarray(boundary).reshape(-1, data.shape[1])))
    indices = np.concatenate(
        (inside.reshape(-1), np.asarray(triangles, dtype=int).reshape(-1))
    )
    return values, indices


def cut_primitive(court, donor, primitive, low, high, warp=None):
    attrs = primitive["attributes"]
    values = np.column_stack(
        [array(donor, attrs[k]) for k in ("POSITION", "NORMAL", "TEXCOORD_0")]
    )
    faces = array(donor, primitive["indices"]).reshape(-1, 3)
    values, ids = clip(values.astype(np.float64), faces, low, high)
    if not len(ids):
        return None
    p, n = values[:, :3], normalised(values[:, 3:6])
    if warp:
        p, n = mapped(p, n, warp)
    attribute = {}
    for key, v, kind in (
        ("POSITION", p, "VEC3"),
        ("NORMAL", n, "VEC3"),
        ("TEXCOORD_0", values[:, 6:8], "VEC2"),
    ):
        attribute[key] = court.append(
            np.ascontiguousarray(v, dtype="<f4"), 5126, kind, 34962, key == "POSITION"
        )
    return dict(
        attributes=attribute,
        indices=court.append(ids.astype("<u4"), 5125, "SCALAR", 34963),
        material=primitive["material"],
    )


def add_node(court, name, primitives):
    meshes, nodes = court.doc["meshes"], court.doc["nodes"]
    meshes.append(dict(name=name, primitives=primitives))
    nodes.append(dict(name=name, mesh=len(meshes) - 1))
    court.doc["scenes"][court.doc.get("scene", 0)]["nodes"].append(len(nodes) - 1)
    court.nodes[name] = nodes[-1]


def clear_cliff(court):
    source_meshes = {name: node.get("mesh") for name, node in court.nodes.items()}
    for name, node in court.nodes.items():
        if name not in {
            "ruin.court.columnar-basalt",
            "ruin.court.cliff-ledges.02",
            "ruin.court.cliff-ledges.03",
            "ruin.court.cliff-ledges.04",
            "ruin.court.cliff-ledges.05",
        }:
            continue
        x, y, z, w = node.get("rotation", (0, 0, 0, 1))
        matrix = np.array(
            Matrix.LocRotScale(
                Vector(node.get("translation", (0, 0, 0))),
                Quaternion((w, x, y, z)),
                Vector(node.get("scale", (1, 1, 1))),
            )
        )
        rotation, origin = matrix[:3, :3], matrix[:3, 3]
        inv = np.linalg.inv(rotation)

        def local_warp(points, rotation=rotation, origin=origin, inv=inv):
            return (cliff(points @ rotation.T + origin) - origin) @ inv.T

        # Several imported ledges instance one mesh at different rotations.
        # Each displaced instance needs its own vertices.
        mesh = copy.deepcopy(court.doc["meshes"][source_meshes[name]])
        changed = False
        for prim in mesh["primitives"]:
            attrs = prim["attributes"]
            p = array(court, attrs["POSITION"]).astype(np.float64)
            moved = local_warp(p)
            if np.max(np.abs(moved - p)) < 0.001:
                continue
            changed = True
            n = array(court, attrs["NORMAL"]).astype(np.float64)
            p, n = mapped(p, n, local_warp)
            attrs["POSITION"] = court.append(p.astype("<f4"), 5126, "VEC3", 34962, True)
            attrs["NORMAL"] = court.append(n.astype("<f4"), 5126, "VEC3", 34962)
        if changed:
            node["mesh"] = len(court.doc["meshes"])
            court.doc["meshes"].append(mesh)


def fit_bank_under_paving(court):
    positions, triangles = [], []
    for prim in court.prims(ROAD):
        v = array(court, prim["attributes"]["POSITION"])
        ix = array(court, prim["indices"]).reshape(-1, 3).astype(np.int64)
        triangles.extend((ix + len(positions)).tolist())
        positions.extend(v.tolist())
    paving = BVHTree.FromPolygons(positions, triangles, all_triangles=True)

    # The bank grid and loose stones predate this access route. Use its actual
    # flagstone surface to bed the road while keeping the seaward rock exposed.
    for name in (
        "ruin.court.pool-bed.continuous-shore",
        "ruin.court.wet-scree",
        "ruin.court.shore-shingle",
    ):
        for prim in court.prims(name):
            attrs = prim["attributes"]
            v = array(court, attrs["POSITION"]).copy()
            n, s = v @ N, v @ S
            middle = np.interp(n, STATIONS[:, 1], STATIONS[:, 4] + STATIONS[:, 2])
            candidates = (
                (n > 2.65) & (n < 28.6) & (abs(s - middle) < 2.8) & (v[:, 1] > -0.36)
            )
            raised = np.zeros(len(v), dtype=bool)
            for i in np.flatnonzero(candidates):
                x, y, z = v[i]
                hit = paving.ray_cast((x, 5, z), (0, -1, 0), 6)[0]
                if hit is not None and y > hit.y - 0.18:
                    raised[i] = True
                    v[i, 1] = hit.y - 0.18
            if not raised.any():
                continue
            ix = array(court, prim["indices"]).reshape(-1, 3)
            if name.endswith("shore-shingle"):
                # bank_mesh emits each complete shingle cobble as three rings.
                if len(v) % 21 or not np.all(ix // 21 == ix[:, :1] // 21):
                    raise ValueError("Unexpected shingle topology")
                sunk = raised.reshape(-1, 21).any(axis=1)
                kept = ix[~sunk[ix[:, 0] // 21]]
                prim["indices"] = court.append(
                    kept.ravel().astype("<u4"), 5125, "SCALAR", 34963
                )
            elif name.endswith("wet-scree"):
                # Original scree carries several large material slots. Retain their
                # vertex streams and remove triangles hidden inside the causeway.
                kept = ix[~raised[ix].any(axis=1)]
                prim["indices"] = court.append(
                    kept.ravel().astype("<u4"), 5125, "SCALAR", 34963
                )
            else:
                attrs["POSITION"] = court.append(
                    v.astype("<f4"), 5126, "VEC3", 34962, True
                )


def restore_walkway(court, pavement_source):
    """Append the registered road and footing to this Court before writing."""
    from tide_shore_flags import shore_paving

    if ROAD in court.nodes:
        raise ValueError("The cliff walkway is already present")
    with (
        pavement_source.open("rb") as stream,
        mmap.mmap(stream.fileno(), 0, access=mmap.ACCESS_READ) as data,
    ):
        donor = type(court)(data)
        add_node(court, ROAD, shore_paving(court, donor))
        primitives = []
        for original in donor.prims(SOURCE_FOOTING):
            part = cut_primitive(
                court, donor, original, STATIONS[0, 0], STATIONS[-1, 0], register
            )
            if part:
                name = donor.doc["materials"][original["material"]]["name"]
                part["material"] = next(
                    i for i, m in enumerate(court.doc["materials"]) if m["name"] == name
                )
                primitives.append(part)
        add_node(court, FOOTING, primitives)

    clear_cliff(court)
    fit_bank_under_paving(court)
