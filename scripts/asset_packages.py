"""Verify and restore local, versioned ZIP payloads without network access."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path, PurePosixPath
from typing import Any

RESTORE_ROOTS = ("content/external/", "unity/Assets/External/")


def sha256(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def relative_path(value: str) -> str:
    """Accept portable paths, rejecting Windows aliases as well as ZIP traversal."""
    if not isinstance(value, str) or not value or "\\" in value:
        raise ValueError(f"Invalid relative path: {value!r}")
    parts = PurePosixPath(value).parts
    if (
        PurePosixPath(value).is_absolute()
        or str(PurePosixPath(value)) != value
        or any(
            part in {".", ".."}
            or part.endswith((".", " "))
            or re.search(r'[<>:"|?*\x00-\x1f]', part)
            or part.split(".")[0].upper()
            in {
                "CON",
                "PRN",
                "AUX",
                "NUL",
                *(f"COM{i}" for i in range(10)),
                *(f"LPT{i}" for i in range(10)),
            }
            for part in parts
        )
    ):
        raise ValueError(f"Unsafe relative path: {value!r}")
    return value


def contained(root: Path, value: str) -> Path:
    relative_path(value)
    candidate = root / value
    if not candidate.resolve().is_relative_to(root.resolve()):
        raise ValueError(f"Path escapes root through a link: {value}")
    for item in [candidate, *candidate.parents]:
        if item == root:
            break
        try:
            attributes = getattr(item.lstat(), "st_file_attributes", 0)
        except FileNotFoundError:
            attributes = 0
        if item.is_symlink() or attributes & getattr(
            stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0
        ):
            raise ValueError(f"Links are not allowed in restore paths: {value}")
    return candidate


def digest(value: Any) -> str:
    if not isinstance(value, str) or not re.fullmatch(r"[0-9a-f]{64}", value):
        raise ValueError("Expected a lowercase SHA-256 digest")
    return value


def read_manifest(root: Path, manifest: Path) -> list[dict[str, Any]]:
    document = json.loads(manifest.read_text(encoding="utf-8"))
    if document.get("schema_version") != 1 or not isinstance(
        document.get("packages"), list
    ):
        raise ValueError("Unsupported asset manifest")
    package_ids: set[str] = set()
    archives: set[str] = set()
    targets: set[str] = set()
    for package in document["packages"]:
        for field in ("id", "version"):
            if not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9._-]*", package[field]):
                raise ValueError(f"Invalid package {field}")
        if package["id"].casefold() in package_ids:
            raise ValueError("Duplicate package ID")
        package_ids.add(package["id"].casefold())
        archive = relative_path(package["archive"])
        if "/" in archive or archive.casefold() in archives:
            raise ValueError("Archive filenames must be unique basenames")
        archives.add(archive.casefold())
        digest(package["sha256"])
        if not package.get("source") or not package.get("license"):
            raise ValueError("Every package needs source and license records")
        if not isinstance(package["files"], list) or not package["files"]:
            raise ValueError("A package must enumerate its files")
        members: set[str] = set()
        for entry in package["files"]:
            member = relative_path(entry["path"])
            target = relative_path(entry["target"])
            if member.casefold() in members or target.casefold() in targets:
                raise ValueError("Duplicate archive member or restore target")
            members.add(member.casefold())
            targets.add(target.casefold())
            if not target.startswith(RESTORE_ROOTS) or target.lower().endswith(".meta"):
                raise ValueError(
                    f"Target is outside payload roots or is metadata: {target}"
                )
            contained(root, target)
            ignored = subprocess.run(
                [
                    "git",
                    "-C",
                    str(root),
                    "check-ignore",
                    "--no-index",
                    "-q",
                    "--",
                    target,
                ],
                capture_output=True,
                check=False,
            )
            if ignored.returncode != 0:
                raise ValueError(
                    f"Payload target is not covered by Git ignore policy: {target}"
                )
            digest(entry["sha256"])
            if type(entry["size"]) is not int or entry["size"] < 0:
                raise ValueError("File size must be a nonnegative integer")
            if target.startswith("unity/"):
                meta = contained(root, target + ".meta")
                if not meta.is_file() or sha256(meta) != digest(entry["meta_sha256"]):
                    raise ValueError(
                        f"Missing or mismatched committed metadata: {target}.meta"
                    )
                committed = subprocess.run(
                    ["git", "-C", str(root), "show", f"HEAD:{target}.meta"],
                    capture_output=True,
                    check=False,
                )
                if (
                    committed.returncode
                    or hashlib.sha256(committed.stdout).hexdigest()
                    != entry["meta_sha256"]
                ):
                    raise ValueError(
                        f"Metadata is not committed at HEAD: {target}.meta"
                    )
    # A file cannot also be the parent directory of another payload.
    for target in targets:
        if any(
            parent.as_posix().casefold() in targets
            for parent in PurePosixPath(target).parents
        ):
            raise ValueError("Conflicting payload file/directory targets")
    return document["packages"]


def restore(root: Path, manifest: Path, cache: Path, *, write: bool) -> dict[str, int]:
    root = root.resolve()
    cache = cache.resolve()
    packages = read_manifest(root, manifest)
    if not packages:
        return {"packages": 0, "files": 0, "restored": 0}
    if not cache.is_dir():
        raise ValueError(f"Asset cache is missing: {cache}")
    restored = 0
    file_count = 0
    # Stage and verify every package before writing any payload. No extractall.
    with tempfile.TemporaryDirectory(prefix=".restore-", dir=cache) as temporary:
        staged: list[tuple[Path, Path, dict[str, Any]]] = []
        for package in packages:
            archive = contained(cache, package["archive"])
            if not archive.is_file() or sha256(archive) != package["sha256"]:
                raise ValueError(f"Missing or corrupt archive: {package['archive']}")
            with zipfile.ZipFile(archive) as bundle:
                entries = package["files"]
                infos = bundle.infolist()
                files = [info for info in infos if not info.is_dir()]
                for info in infos:
                    relative_path(info.filename.rstrip("/"))
                    if stat.S_ISLNK(info.external_attr >> 16):
                        raise ValueError("Symlinks are not accepted in asset archives")
                if len(files) != len(entries) or {info.filename for info in files} != {
                    entry["path"] for entry in entries
                }:
                    raise ValueError("Archive files do not match the manifest exactly")
                for entry in entries:
                    info = bundle.getinfo(entry["path"])
                    if info.file_size != entry["size"]:
                        raise ValueError(f"Unexpected unpacked size: {entry['path']}")
                    staged_path = Path(temporary) / str(file_count)
                    file_count += 1
                    with (
                        bundle.open(info) as source,
                        staged_path.open("wb") as destination,
                    ):
                        remaining = entry["size"]
                        while chunk := source.read(min(1024 * 1024, remaining + 1)):
                            remaining -= len(chunk)
                            if remaining < 0:
                                raise ValueError("Archive exceeds declared file size")
                            destination.write(chunk)
                    if remaining or sha256(staged_path) != entry["sha256"]:
                        raise ValueError(f"Payload checksum mismatch: {entry['path']}")
                    target = contained(root, entry["target"])
                    if target.exists() and (
                        not target.is_file() or sha256(target) != entry["sha256"]
                    ):
                        raise ValueError(
                            f"Preserve local changes; refusing to replace: {entry['target']}"
                        )
                    if not write and not target.is_file():
                        raise ValueError(f"Payload not restored: {entry['target']}")
                    staged.append((staged_path, target, entry))
        if write:
            for staged_path, target, entry in staged:
                # Recheck immediately before mutation in case a tool changed the path.
                contained(root, entry["target"])
                if target.exists():
                    if sha256(target) != entry["sha256"]:
                        raise ValueError(
                            f"Target changed during restore: {entry['target']}"
                        )
                    continue
                target.parent.mkdir(parents=True, exist_ok=True)
                # Publishing a verified staged inode is atomic and refuses existing targets.
                # Cache and target are within the same project filesystem.
                os.link(staged_path, target)
                restored += 1
    return {"packages": len(packages), "files": file_count, "restored": restored}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("validate-manifest", "verify", "restore"))
    parser.add_argument(
        "--root", type=Path, default=Path(__file__).resolve().parents[1]
    )
    parser.add_argument("--manifest", default="assets/packages.lock.json")
    parser.add_argument("--cache", default="asset-cache")
    args = parser.parse_args()
    try:
        root = args.root.resolve()
        manifest = contained(root, args.manifest)
        if args.command == "validate-manifest":
            packages = read_manifest(root, manifest)
            result = {
                "packages": len(packages),
                "files": sum(len(package["files"]) for package in packages),
            }
        else:
            result = restore(
                root,
                manifest,
                contained(root, args.cache),
                write=args.command == "restore",
            )
    except (
        OSError,
        ValueError,
        KeyError,
        TypeError,
        zipfile.BadZipFile,
        RuntimeError,
    ) as error:
        print(f"Asset operation stopped: {error}", file=sys.stderr)
        return 1
    print(json.dumps(result))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
