"""Restore the three sealed scene exports and the accepted origin room from local handoffs."""

import argparse
import hashlib
import shutil
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
INPUTS = {
    "origin-bedroom-review-20261120-r3/origin-bedroom.glb": "0d5323a4f6f6271f18e3e5dd696f1e1577cf93d0fe1d1425a2fb5722370f2146",
    "v0.3.4/export/yongdingmen-modern.glb": "55572194b28658bca39595aa02670c20ec932fb7dccfddcf1024c2f3d857e009",
    "v0.3.4/export/tide-court.glb": "b6ad36253f880f6880c6973545925f6bd7ccedefe9226dbf78796b059af24da3",
}
STATION = "003ed9b3d7e2b3ff00fe79bc9c1238d5cab86a855672911290a3126fdd012d2a"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def restore(source, target, expected):
    if digest(source) != expected:
        raise ValueError(f"Unexpected source file: {source}")
    if target.is_file() and digest(target) == expected:
        return
    target.parent.mkdir(parents=True, exist_ok=True)
    temporary = target.with_suffix(".incoming")
    shutil.copyfile(source, temporary)
    if digest(temporary) != expected:
        raise OSError(f"Incomplete copy: {target}")
    temporary.replace(target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--modeling-repo", required=True, type=Path)
    parser.add_argument("--station", required=True, type=Path)
    parser.add_argument("--blender", required=True, type=Path)
    parser.add_argument(
        "--walkway-source", type=Path, help="Optional original P02 pavement GLB"
    )
    args = parser.parse_args()
    package = args.modeling_repo / "content/external/m0-representative"
    directory = ROOT / "unity/Assets/External/Interior"
    for filename, expected in INPUTS.items():
        source = package / filename
        target = directory / source.name
        if source.name == "tide-court.glb":
            if digest(source) != expected:
                raise ValueError(f"Unexpected source file: {source}")
            directory.mkdir(parents=True, exist_ok=True)
            subprocess.run(
                [
                    str(args.blender),
                    "--background",
                    "--factory-startup",
                    "--python-exit-code",
                    "1",
                    "--python",
                    str(ROOT / "scripts/repair_tide_court.py"),
                    "--",
                    str(source),
                    str(target),
                    *(
                        ["--walkway-source", str(args.walkway_source.resolve())]
                        if args.walkway_source
                        else []
                    ),
                ],
                check=True,
            )
        else:
            restore(source, target, expected)
    restore(args.station, directory.parent / "M0Route/orbital-gallery.glb", STATION)
    subprocess.run(
        [
            str(args.blender),
            "--background",
            "--factory-startup",
            "--python-exit-code",
            "1",
            "--python",
            str(ROOT / "scripts/export_history_stages.py"),
            "--",
            str(args.modeling_repo / "modeling/scripts"),
            str(directory),
        ],
        check=True,
    )


if __name__ == "__main__":
    main()
