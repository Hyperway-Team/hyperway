"""Export the modeling handoff's authored stage meshes with Blender in background mode."""

import sys
from pathlib import Path

import bpy

modeling, destination = map(Path, sys.argv[sys.argv.index("--") + 1 :])
sys.path.insert(0, str(modeling.resolve()))
import destination_histories  # noqa: E402
import yongdingmen_history  # noqa: E402

destination.mkdir(parents=True, exist_ok=True)
for place, stages in {
    "yongdingmen": yongdingmen_history.STAGES,
    **destination_histories.STAGES,
}.items():
    for index, stage in enumerate(stages):
        if (place, index) in {("yongdingmen", 2), ("ruin", 1)}:
            continue
        bpy.ops.wm.read_factory_settings(use_empty=True)
        author = (
            yongdingmen_history if place == "yongdingmen" else destination_histories
        )
        objects = author.build_history(place, index)
        if place == "station" and index == 1:
            objects = [
                obj
                for obj in objects
                if "porthole-rib" in obj.name or "handrail" in obj.name
            ]
        bpy.ops.object.select_all(action="DESELECT")
        for obj in objects:
            obj.select_set(True)
        bpy.ops.export_scene.gltf(
            filepath=str(destination / f"{place}-{stage}.glb"),
            export_format="GLB",
            use_selection=True,
            export_extras=True,
            export_animations=False,
        )
