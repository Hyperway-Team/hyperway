"""Check staged content, portable text, and documentation links before commit."""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path
from urllib.parse import unquote

MAX_BLOB_BYTES = 25 * 1024 * 1024
PRIVATE_PREFIXES = ("docs/", "tmp/", "output/", "asset-cache/", "build/", "dist/")
TEXT_SUFFIXES = {
    ".md",
    ".py",
    ".json",
    ".toml",
    ".txt",
    ".yml",
    ".yaml",
    ".cs",
    ".meta",
    ".asmdef",
    ".shader",
    ".hlsl",
    ".globalconfig",
}


def git(root: Path, *args: str) -> bytes:
    result = subprocess.run(
        ["git", "-C", str(root), *args], capture_output=True, check=False
    )
    if result.returncode:
        raise ValueError(result.stderr.decode("utf-8", errors="replace").strip())
    return result.stdout


def local_only(name: str) -> bool:
    """Report whether a path is kept out of GitHub."""
    return name.startswith(PRIVATE_PREFIXES) or Path(name).name.startswith(".env")


def check(root: Path) -> list[str]:
    errors: list[str] = []
    for record in git(root, "ls-files", "--stage", "-z").split(b"\0"):
        if not record:
            continue
        metadata, raw_name = record.split(b"\t", 1)
        mode, oid, stage = metadata.decode().split()
        name = raw_name.decode("utf-8")
        if stage != "0":
            errors.append(f"Unresolved merge entry: {name}")
            continue
        if local_only(name):
            errors.append(f"Local-only file is staged: {name}")
        if mode not in {"100644", "100755"}:
            errors.append(f"Unsupported staged entry: {name} ({mode})")
            continue
        size = int(git(root, "cat-file", "-s", oid))
        if size >= MAX_BLOB_BYTES:
            errors.append(f"File reaches 25 MiB package threshold: {name}")
            continue
        if (
            Path(name).suffix in TEXT_SUFFIXES
            or name.startswith(".")
            and "/" not in name
        ):
            blob = git(root, "cat-file", "blob", oid)
            try:
                text = blob.decode("utf-8")
            except UnicodeDecodeError:
                errors.append(f"Text file is not UTF-8: {name}")
                continue
            if (
                text.startswith("\ufeff")
                or "\r" in text
                or text
                and not text.endswith("\n")
            ):
                errors.append(f"Use UTF-8 without BOM, LF, and final newline: {name}")
            if name.endswith(".md"):
                for target in re.findall(r"!?\[[^\]]*\]\(([^)]+)\)", text):
                    target = target.strip("<>")
                    if re.match(
                        r"[a-zA-Z][a-zA-Z0-9+.-]*:", target
                    ) or target.startswith("#"):
                        continue
                    path = unquote(target.split("#")[0])
                    if path and not (root / name).parent.joinpath(path).exists():
                        errors.append(f"Missing working-tree link in {name}: {target}")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--root", type=Path, default=Path(__file__).resolve().parents[1]
    )
    args = parser.parse_args()
    try:
        errors = check(args.root.resolve())
    except (OSError, ValueError) as error:
        print(f"Repository check stopped: {error}", file=sys.stderr)
        return 1
    for error in errors:
        print(error, file=sys.stderr)
    if errors:
        return 1
    print("Staged repository content, text, and local link targets passed.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
