"""Build a Windows onedir camera process using the locked build environment."""

from __future__ import annotations

import argparse
import hashlib
import importlib.metadata
import json
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from gesture.client import MODEL_SHA256  # noqa: E402


def build(model: Path) -> None:
    model = model.resolve(strict=True)
    with model.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != MODEL_SHA256:
            raise ValueError("Model hash does not match the pinned model")
    if sys.platform != "win32" or sys.version_info[:2] != (3, 11):
        raise ValueError("Use the locked Windows CPython 3.11 build environment")
    subprocess.run(
        [
            sys.executable,
            "-m",
            "PyInstaller",
            "--noconfirm",
            "--onedir",
            "--noconsole",
            "--name",
            "HyperwayGesture",
            "--paths",
            str(ROOT),
            "--collect-all",
            "mediapipe",
            "--collect-all",
            "cv2",
            "--recursive-copy-metadata",
            "mediapipe",
            "--add-data",
            f"{model};.",
            "--distpath",
            str(ROOT / "dist/gesture"),
            "--workpath",
            str(ROOT / "build/gesture"),
            "--specpath",
            str(ROOT / "build/gesture"),
            str(ROOT / "gesture/__main__.py"),
        ],
        cwd=ROOT,
        check=True,
    )
    destination = ROOT / "dist/gesture/HyperwayGesture/ThirdParty"
    destination.mkdir(exist_ok=True)
    packages = []
    for distribution in importlib.metadata.distributions():
        name = distribution.metadata["Name"]
        copied = []
        for file in distribution.files or ():
            if file.is_absolute() or ".." in file.parts or "__pycache__" in file.parts:
                continue
            if any(
                part.lower().startswith(("license", "copying", "notice"))
                for part in file.parts
            ):
                source = Path(distribution.locate_file(file))
                if source.is_file():
                    target = destination / name / str(file)
                    target.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(source, target)
                    copied.append(target.relative_to(destination).as_posix())
        packages.append(
            {"name": name, "version": distribution.version, "notices": copied}
        )
    python_license = Path(sys.base_prefix) / "LICENSE.txt"
    if not python_license.is_file():
        raise ValueError("Python license missing; packaging is incomplete")
    shutil.copyfile(python_license, destination / "Python-LICENSE.txt")
    (destination / "inventory.json").write_text(
        json.dumps({"python": sys.version.split()[0], "packages": packages}, indent=2)
        + "\n",
        encoding="utf-8",
        newline="\n",
    )
    (destination / "MODEL-STATUS.txt").write_text(
        "LOCAL VALIDATION BUILD. Model redistribution evidence is pending.\n"
        "Do not publish this package before the release license review.\n"
        f"gesture_recognizer.task SHA-256: {MODEL_SHA256}\n",
        encoding="utf-8",
        newline="\n",
    )


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    args = parser.parse_args()
    build(args.model)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
