"""Extract the P02 route survey and footing for offline Tidal Court rebuilds.

Blender --background --python scripts/prepare_cliff_walk_source.py -- P02.glb v0.3.4.glb road.glb.gz
"""

import gzip
import hashlib
import mmap
import shutil
import sys
import tempfile
from pathlib import Path

import numpy as np

if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import repair_tide_walkway as road
    from repair_tide_court import Court

    pavement, base, output = map(Path, sys.argv[sys.argv.index("--") + 1 :])
    with pavement.open("rb") as src, base.open("rb") as origin:
        if hashlib.file_digest(src, "sha256").hexdigest() != road.ARCHIVE_SHA256:
            raise ValueError("Unexpected P02 source file")
        with (
            mmap.mmap(src.fileno(), 0, access=mmap.ACCESS_READ) as source_map,
            mmap.mmap(origin.fileno(), 0, access=mmap.ACCESS_READ) as base_map,
        ):
            donor, installed = Court(source_map), Court(base_map)
            # Common materials are resolved by name against the sealed base.
            # Surface maps are always supplied by the original v0.3.4 scene.
            common = {m["name"] for m in installed.doc["materials"]}
            names = {
                donor.doc["materials"][q["material"]]["name"]
                for mesh in (road.SOURCE_ROAD, road.SOURCE_FOOTING)
                for q in donor.prims(mesh)
            }
            result = Court.__new__(Court)
            result.doc = dict(
                asset=dict(
                    version="2.0", extras=dict(registeredSource=road.ARCHIVE_SHA256)
                ),
                buffers=[dict(byteLength=0)],
                scenes=[dict(nodes=[])],
                scene=0,
                nodes=[],
                meshes=[],
                materials=[dict(name=name) for name in sorted(common & names)],
                images=[],
                textures=[],
                samplers=[],
                accessors=[],
                bufferViews=[],
            )
            result.original_size = result.start = 0
            result.extra = bytearray()
            result.data = b""
            result.nodes = {}
            for name in (road.SOURCE_ROAD, road.SOURCE_FOOTING):
                selected = []
                for q in donor.prims(name):
                    mat = donor.doc["materials"][q["material"]]["name"]
                    if name == road.SOURCE_ROAD and not mat.startswith(
                        ("TC05 ", "TC16 ")
                    ):
                        continue
                    attributes = q["attributes"]
                    pos = road.array(donor, attributes["POSITION"])
                    tris = road.array(donor, q["indices"]).reshape((-1, 3))
                    station = pos @ road.N
                    at = station[tris]
                    # Preserve a margin at both boundaries for the final clipping pass.
                    active = tris[(at.max(axis=1) > 1.8) & (at.min(axis=1) < 43.5)]
                    if not len(active):
                        continue
                    ids, ix = np.unique(active.reshape(-1), return_inverse=True)
                    attrs = {}
                    # Only the cross section of the archived paving is sampled.
                    # The foundation also keeps its own surface and metre UVs.
                    channels = (
                        ("POSITION",)
                        if name == road.SOURCE_ROAD
                        else ("POSITION", "NORMAL", "TEXCOORD_0")
                    )
                    for channel in channels:
                        values = road.array(donor, attributes[channel])[ids].astype(
                            "<f4"
                        )
                        attrs[channel] = result.append(
                            values,
                            5126,
                            "VEC2" if channel == "TEXCOORD_0" else "VEC3",
                            34962,
                            channel == "POSITION",
                        )
                    selected.append(
                        dict(
                            attributes=attrs,
                            indices=result.append(
                                ix.astype("<u4"), 5125, "SCALAR", 34963
                            ),
                            material=next(
                                i
                                for i, m in enumerate(result.doc["materials"])
                                if m["name"] == mat
                            ),
                        )
                    )
                road.add_node(result, name, selected)
            output.parent.mkdir(parents=True, exist_ok=True)
            with tempfile.TemporaryDirectory() as folder:
                raw = Path(folder) / "cliff-walk.glb"
                result.write(raw)
                with (
                    raw.open("rb") as src,
                    output.open("wb") as dst,
                    gzip.GzipFile(
                        filename="", fileobj=dst, mode="wb", compresslevel=7, mtime=0
                    ) as packed,
                ):
                    shutil.copyfileobj(src, packed)
    print(output, output.stat().st_size)
