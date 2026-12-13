"""Rebuild the Tidal Court substrate in the coordinates of the sealed Blender export.

Run in Blender with -- <original.glb> <repaired.glb>. Retain the original finely
modelled pool bottoms, surface animation, materials and props. Replace only the
large backing slab, fit the banks and continue the original cliff-side paving.
"""

import json
import math
import mmap
import random
import struct
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import kdtree
from mathutils.bvhtree import BVHTree


def ease(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


class Court:
    def __init__(self, data):
        json_length = struct.unpack_from("<I", data, 12)[0]
        self.doc = json.loads(data[20 : 20 + json_length])
        self.start = 28 + json_length
        self.data = data
        self.original_size = self.doc["buffers"][0]["byteLength"]
        self.extra = bytearray()
        self.nodes = {n.get("name"): n for n in self.doc["nodes"]}

    def array(self, index):
        a = self.doc["accessors"][index]
        v = self.doc["bufferViews"][a["bufferView"]]
        dtype = {5123: "<u2", 5125: "<u4", 5126: "<f4"}[a["componentType"]]
        n = {"VEC3": 3, "SCALAR": 1}[a["type"]]
        size = np.dtype(dtype).itemsize
        return np.ndarray(
            (a["count"], n),
            dtype,
            self.data,
            self.start + v.get("byteOffset", 0) + a.get("byteOffset", 0),
            strides=(v.get("byteStride", size * n), size),
        )

    def prims(self, name):
        return self.doc["meshes"][self.nodes[name]["mesh"]]["primitives"]

    def append(self, data, component, kind, target, bounds=False):
        self.extra.extend(bytes(-(self.original_size + len(self.extra)) % 4))
        offset = self.original_size + len(self.extra)
        raw = data.tobytes()
        views, access = self.doc["bufferViews"], self.doc["accessors"]
        views.append(
            dict(buffer=0, byteOffset=offset, byteLength=len(raw), target=target)
        )
        self.extra.extend(raw)
        a = dict(
            bufferView=len(views) - 1,
            componentType=component,
            count=len(data),
            type=kind,
        )
        if bounds:
            a.update(min=data.min(axis=0).tolist(), max=data.max(axis=0).tolist())
        access.append(a)
        return len(access) - 1

    def bvh(self, names):
        verts, polys = [], []
        for name in names:
            for p in self.prims(name):
                positions = self.array(p["attributes"]["POSITION"])
                index = self.array(p["indices"]).reshape(-1, 3)
                # These authored meshes have identity transforms and use glTF Y-up.
                assert not any(
                    k in self.nodes[name]
                    for k in ("matrix", "translation", "rotation", "scale")
                )
                polys.extend((index + len(verts)).tolist())
                verts.extend(
                    np.column_stack(
                        (positions[:, 0], -positions[:, 2], positions[:, 1])
                    ).tolist()
                )
        return BVHTree.FromPolygons(verts, polys, all_triangles=True)

    def remove_slab(self):
        p = self.prims("ruin.court.pool-bed")[0]
        pos = self.array(p["attributes"]["POSITION"])
        tris = self.array(p["indices"]).reshape(-1, 3)
        outer = (np.abs(pos[:, 0]) > 37.35) | (pos[:, 2] < -46.85) | (pos[:, 2] > 26.85)
        slab = outer[tris].all(axis=1)
        if not 12 <= slab.sum() <= 400:
            raise ValueError(f"Unexpected substrate topology: {slab.sum()} triangles")
        p["indices"] = self.append(
            tris[~slab].astype("<u4").reshape(-1), 5125, "SCALAR", 34963
        )
        return int(slab.sum())

    def mesh(self, name, verts, faces, material, tiling):
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(verts, [], faces)
        mesh.update()
        mesh.calc_loop_triangles()
        pos = np.array([v.co[:] for v in mesh.vertices], np.float32)
        normal = np.array([v.normal[:] for v in mesh.vertices], np.float32)

        def gltf(v):
            return np.ascontiguousarray(
                np.column_stack((v[:, 0], v[:, 2], -v[:, 1])), dtype="<f4"
            )

        uv = np.ascontiguousarray(
            np.column_stack(
                (pos[:, 0] + pos[:, 2] * 0.22, -pos[:, 1] + pos[:, 2] * 0.33)
            )
            * tiling,
            dtype="<f4",
        )
        ix = np.array(
            [t.vertices[:] for t in mesh.loop_triangles], dtype="<u4"
        ).reshape(-1)
        attr = dict(
            POSITION=self.append(gltf(pos), 5126, "VEC3", 34962, True),
            NORMAL=self.append(gltf(normal), 5126, "VEC3", 34962),
            TEXCOORD_0=self.append(uv, 5126, "VEC2", 34962),
        )
        primitive = dict(
            attributes=attr,
            indices=self.append(ix, 5125, "SCALAR", 34963),
            material=material,
        )
        meshes, nodes = self.doc["meshes"], self.doc["nodes"]
        meshes.append(dict(name=name, primitives=[primitive]))
        nodes.append(dict(name=name, mesh=len(meshes) - 1))
        self.doc["scenes"][self.doc.get("scene", 0)]["nodes"].append(len(nodes) - 1)
        self.nodes[name] = nodes[-1]
        bpy.data.meshes.remove(mesh)

    def write(self, path):
        self.extra.extend(bytes(-(self.original_size + len(self.extra)) % 4))
        size = self.original_size + len(self.extra)
        self.doc["buffers"][0]["byteLength"] = size
        header = json.dumps(
            self.doc, ensure_ascii=False, separators=(",", ":")
        ).encode()
        header += b" " * (-len(header) % 4)
        tmp = path.with_suffix(".incoming")
        with tmp.open("wb") as out:
            out.write(
                struct.pack(
                    "<4sIIII",
                    b"glTF",
                    2,
                    28 + len(header) + size,
                    len(header),
                    0x4E4F534A,
                )
            )
            out.write(header)
            out.write(struct.pack("<II", size, 0x004E4942))
            for at in range(0, self.original_size, 8 << 20):
                out.write(
                    self.data[
                        self.start + at : self.start
                        + min(at + (8 << 20), self.original_size)
                    ]
                )
            out.write(self.extra)
        tmp.replace(path)


def seat_pool_wall(court):
    """Carry the upper pool's western coping into the solid foot of the east fin."""
    from repair_tide_walkway import mapped

    # Blender plan coordinates in metres. At the final overflow the surveyed
    # bank changes heading, from dx/dy = -0.566 to +0.453. Continue the incoming
    # course through the toe, then return to the original bank behind the fin.
    north = [1.907, 2.876, 3.24, 3.95, 4.819, 5.85]
    original = [-0.589, -0.150, -0.021, 0.231, 0.538, 0.573]
    fitted = [-0.589, -1.137, -1.343, -1.28, -0.12, 0.573]

    def fit(p):
        x, y = p[:, 0], -p[:, 2]  # glTF Y is up
        bank = np.interp(y, north, original)
        t = np.clip((abs(x - bank) - 0.18) / 3.25, 0.0, 1.0)
        weight = 1.0 - t * t * (3.0 - 2.0 * t)
        result = p.copy()
        result[:, 0] += weight * (np.interp(y, north, fitted) - bank)
        return result

    # The scene export has independent vertex streams. Editing its private
    # copy keeps the bank generator's later raycasts on the fitted water, and
    # preserves indices, UVs, material slots and relative wave animation.
    for name in (
        "ruin.tide-court.overflow-sills",
        "ruin.tide-court.tidal-flow",
        "ruin.court.pool-bed",
        "ruin.tide-court.bed-caustics",
        "ruin.tide-court.spill-crests",
        "ruin.tide-court.aeration",
        "ruin.tide-court.transported-foam",
    ):
        for primitive in court.prims(name):
            attrs = primitive["attributes"]
            pos = court.array(attrs["POSITION"])
            normals = court.array(attrs["NORMAL"])
            near = (
                (-pos[:, 2] >= north[0] - 0.003)
                & (-pos[:, 2] <= north[-1] + 0.003)
                & (abs(pos[:, 0]) < 4.1)
            )
            if near.any():
                pos[near], normals[near] = mapped(
                    pos[near].astype(np.float64), normals[near], fit
                )
                court.doc["accessors"][attrs["POSITION"]].update(
                    min=pos.min(axis=0).tolist(), max=pos.max(axis=0).tolist()
                )


def bank_mesh(court):
    water = court.bvh(["ruin.tide-court.tidal-flow"])
    paths = court.bvh(["ruin.processional-way", "ruin.bridge.deck"])

    def height(tree, x, y):
        hit = tree.ray_cast((x, y, 10), (0, 0, -1), 16)[0]
        return None if hit is None else hit.z

    # Project the boundaries of the existing stepped water. Draw banks up to
    # their actual water levels, leaving room below the pools and the walkway.
    step = 0.45
    wet = {}
    for j in range(-30, 70):
        for i in range(-54, 31):
            z = height(water, i * step, j * step)
            if z is not None:
                wet[i, j] = z
    edge = [
        (i * step, j * step, z)
        for (i, j), z in wet.items()
        if any(
            (i + di, j + dj) not in wet for di, dj in ((0, 1), (0, -1), (1, 0), (-1, 0))
        )
    ]
    tree = kdtree.KDTree(len(edge))
    for k, (x, y, _) in enumerate(edge):
        tree.insert((x, y, 0), k)
    tree.balance()

    # Low tapered rock aprons surround solid feet. Between them the archways
    # and the channel below the bridge stay open.
    bars = [
        (-5.8, 2.1, 3.1, 1.05, 0.35, 1.48),
        (4.0, 5.4, 3.6, 0.95, 0.41, 1.13),
        (-9.9, 11.1, 3.4, 1.25, 0.62, 1.43),
        (-13.2, 18.6, 4.2, 1.4, 0.56, 1.30),
        (4.9, 13.4, 4.5, 1.45, -0.36, 1.10),
        (-16.3, 3.0, 5.1, 1.45, -0.71, 1.26),
        (-12.0, -4.2, 4.5, 1.4, 0.36, 1.17),
        (-1.0, -8.0, 4.8, 1.42, -0.37, 1.13),
    ]

    def relief(x, y):
        small = math.sin(2.19 * x + 0.71 * y) * math.sin(0.68 * x - 2.57 * y)
        broad = math.sin(0.69 * x + 0.31 * y + 0.64 * math.sin(0.30 * y))
        ribs = max(0, broad) ** 3
        return 0.12 * small + 0.29 * ribs + 0.16 * math.sin(0.32 * x - 0.53 * y)

    def surface(x, y):
        _, k, dist = tree.find((x, y, 0))
        water_z = height(water, x, y)
        inner = water_z is not None
        z = water_z if inner else edge[k][2]
        h = relief(x, y)
        bank = (
            z - 0.51 - 0.30 * ease(0, 2.2, dist)
            if inner
            else z - 0.51 + 1.28 * ease(0, 4.3, dist)
        )
        bar = 0
        for cx, cy, length, width, ang, crest in bars:
            dx, dy = x - cx, y - cy
            a = (math.cos(ang) * dx + math.sin(ang) * dy) / length
            b = (-math.sin(ang) * dx + math.cos(ang) * dy) / width
            bar = max(bar, crest * math.exp(-0.85 * a * a - 1.28 * b * b))
        z = bank + h * (0.90 if inner else 1.45) + bar
        # Outside the existing diorama descend below the separate open sea.
        fade = ease(22, 39, abs(x)) + ease(32, 49, y) + ease(14, 29, -y)
        z -= min(1, fade) * 4.8
        # Talus below the distant basalt scarp ties its sheer foot to the court.
        # The coast turns down into open water on either side of this shelf.
        if not inner:
            inland = y - 24 - 3.7 * math.sin(0.083 * x) - 1.9 * math.cos(0.21 * x)
            headland = 1 - ease(36, 69, abs(x - 3))
            shelf = ease(-2, 19, inland) * (
                7.5 + 1.7 * math.sin(0.17 * x + 0.13 * y) + 1.2 * math.cos(0.26 * y)
            )
            shoulder = (
                ease(12, 23, abs(x))
                * (1 - ease(27, 48, abs(x)))
                * ease(-8, 9, y)
                * (1 - ease(39, 55, y))
            )
            z += headland * shelf * (1 - ease(68, 97, y)) + shoulder * (
                3.6 + 0.8 * math.sin(0.31 * y)
            )
        top = height(paths, x, y)
        if top is not None:
            z = min(z, top - 0.39 if top < 0.5 else -0.59)
        return z, water_z

    # Use a non-rectangular shoreline embedded below the distant sea. All
    # triangles underfoot form a single terrain surface in local metres.
    rng = random.Random(2973)
    verts, faces = [], []
    # Extend to the far foot of the gorge at a coarser spacing.
    xs = np.r_[
        np.arange(-82, -26, 1.4), np.arange(-26, 25, 0.42), np.arange(25, 84, 1.4)
    ]
    ys = np.r_[
        np.arange(-48, -13, 1.4), np.arange(-13, 31, 0.42), np.arange(31, 103, 1.4)
    ]
    cols = len(xs)
    for j, cy in enumerate(ys):
        for i, cx in enumerate(xs):
            x = cx + rng.uniform(-0.07, 0.07)
            y = cy + rng.uniform(-0.07, 0.07)
            z, _ = surface(x, y)
            verts.append((x, y, z))
            if i and j:
                a = j * cols + i
                faces.extend(((a - cols - 1, a - cols, a), (a - cols - 1, a, a - 1)))
    mats = {m["name"].split(" ")[0]: i for i, m in enumerate(court.doc["materials"])}
    court.mesh("ruin.court.pool-bed.continuous-shore", verts, faces, mats["TC07"], 0.78)

    # Water-polished shingle follows the tide line in intermittent bars.
    # Keep the central channel and the top of the original route clear.
    verts, faces = [], []
    for _ in range(6800):
        x, y = rng.uniform(-24, 18), rng.uniform(-14, 30)
        z, water_z = surface(x, y)
        _, k, dist = tree.find((x, y, 0))
        level = water_z if water_z is not None else edge[k][2]
        if not -0.28 < z - level < 0.75 or height(paths, x, y) is not None:
            continue
        if math.sin(x * 0.78 + y * 0.94) + math.sin(0.43 * x - 0.28 * y) < -0.36:
            continue
        radius = 0.08 + 0.45 * rng.random() ** 3
        if rng.random() < 0.036:
            radius *= 2.0
        first = len(verts)
        angle = rng.uniform(-math.pi, math.pi)
        for ring, (span, dz) in enumerate(((0.70, -0.36), (1.0, 0.08), (0.56, 0.41))):
            for i in range(7):
                a = angle + 2 * math.pi * i / 7
                rr = radius * span * rng.uniform(0.88, 1.12)
                verts.append(
                    (x + rr * math.cos(a), y + 0.70 * rr * math.sin(a), z + dz * radius)
                )
                if ring:
                    a0 = first + 7 * (ring - 1) + i
                    a1 = first + 7 * (ring - 1) + (i + 1) % 7
                    faces.append((a0, a1, a1 + 7, a0 + 7))
        faces.append(tuple(first + 14 + i for i in range(7)))
    court.mesh("ruin.court.shore-shingle", verts, faces, mats["TC16"], 1.16)


if __name__ == "__main__":
    import argparse
    import gzip
    import hashlib
    import shutil
    import tempfile

    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from repair_tide_walkway import ARCHIVE_SHA256, restore_walkway

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument(
        "--walkway-source",
        type=Path,
        default=Path(__file__).resolve().parents[1]
        / "assets/tidal-court/cliff-walk-p02.glb.gz",
    )
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1 :])
    source, dest = args.source, args.output
    with (
        source.open("rb") as f,
        mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_COPY) as data,
    ):
        court = Court(data)
        seat_pool_wall(court)
        removed = court.remove_slab()
        bank_mesh(court)
        if args.walkway_source.suffix == ".gz":
            with tempfile.TemporaryDirectory() as folder:
                raw = Path(folder) / "pavement.glb"
                with gzip.open(args.walkway_source, "rb") as src, raw.open("wb") as dst:
                    shutil.copyfileobj(src, dst)
                with raw.open("rb") as check:
                    if (
                        hashlib.file_digest(check, "sha256").hexdigest()
                        != "7ffe52ad19162620171d25ea33cceb03f4a741f8878c389ab044b6218e154abd"
                    ):
                        raise ValueError("Unexpected cliff walkway geometry")
                restore_walkway(court, raw)
        else:
            with args.walkway_source.open("rb") as check:
                if hashlib.file_digest(check, "sha256").hexdigest() != ARCHIVE_SHA256:
                    raise ValueError("Expected the original P02 route survey")
            restore_walkway(court, args.walkway_source)
        court.write(dest)
    print(
        f"Replaced {removed} backing triangles with fitted banks and shingle in {dest}"
    )
