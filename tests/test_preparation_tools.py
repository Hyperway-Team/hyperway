"""Failure-path checks for repository preparation and local asset recovery."""

from __future__ import annotations

import hashlib
import json
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path

from scripts import asset_packages, check_repository


def git(root: Path, *args: str) -> None:
    subprocess.run(["git", "-C", str(root), *args], check=True, capture_output=True)


class AssetRecoveryTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        git(self.root, "init", "-b", "main")
        (self.root / ".gitignore").write_text(
            "/content/external/**\n!/content/external/**/\n!/content/external/**/*.meta\n"
            "/unity/Assets/External/**\n!/unity/Assets/External/**/\n!/unity/Assets/External/**/*.meta\n",
            encoding="utf-8",
        )
        self.cache = self.root / "asset-cache"
        self.cache.mkdir()
        self.manifest = self.root / "manifest.json"
        self.data = b"synthetic asset, not a model\n"

    def package(
        self,
        *,
        target: str = "content/external/example.bin",
        member: str = "example.bin",
    ) -> dict:
        archive = self.cache / "example-1.zip"
        with zipfile.ZipFile(archive, "w") as bundle:
            bundle.writestr(member, self.data)
        document = {
            "schema_version": 1,
            "packages": [
                {
                    "id": "example",
                    "version": "1",
                    "archive": archive.name,
                    "sha256": asset_packages.sha256(archive),
                    "source": "synthetic fixture",
                    "license": "fixture created by test",
                    "files": [
                        {
                            "path": member,
                            "target": target,
                            "size": len(self.data),
                            "sha256": hashlib.sha256(self.data).hexdigest(),
                        }
                    ],
                }
            ],
        }
        self.save(document)
        return document

    def save(self, document: dict) -> None:
        self.manifest.write_text(json.dumps(document), encoding="utf-8")

    def run_restore(self, *, write: bool = True) -> dict:
        return asset_packages.restore(self.root, self.manifest, self.cache, write=write)

    def test_round_trip_and_idempotent_restore(self) -> None:
        self.package()
        self.assertEqual(self.run_restore()["restored"], 1)
        self.assertEqual(
            (self.root / "content/external/example.bin").read_bytes(), self.data
        )
        self.assertEqual(self.run_restore()["restored"], 0)
        self.assertEqual(self.run_restore(write=False)["files"], 1)

    def test_missing_and_corrupt_archives_fail_without_writing(self) -> None:
        self.package()
        archive = self.cache / "example-1.zip"
        original = archive.read_bytes()
        archive.unlink()
        with self.assertRaisesRegex(ValueError, "Missing or corrupt"):
            self.run_restore()
        archive.write_bytes(original + b"damage")
        with self.assertRaisesRegex(ValueError, "Missing or corrupt"):
            self.run_restore()
        self.assertFalse((self.root / "content").exists())

    def test_file_checksum_and_size_fail_before_writes(self) -> None:
        document = self.package()
        document["packages"][0]["files"][0]["sha256"] = "0" * 64
        self.save(document)
        with self.assertRaisesRegex(ValueError, "checksum"):
            self.run_restore()
        document["packages"][0]["files"][0]["size"] = 999
        self.save(document)
        with self.assertRaisesRegex(ValueError, "size"):
            self.run_restore()
        self.assertFalse((self.root / "content").exists())

    def test_local_asset_and_metadata_are_preserved(self) -> None:
        self.package()
        target = self.root / "content/external/example.bin"
        target.parent.mkdir(parents=True)
        target.write_bytes(b"local edit")
        meta = target.with_name(target.name + ".meta")
        meta.write_bytes(b"stable GUID")
        with self.assertRaisesRegex(ValueError, "Preserve local changes"):
            self.run_restore()
        self.assertEqual(target.read_bytes(), b"local edit")
        self.assertEqual(meta.read_bytes(), b"stable GUID")

    def test_traversal_windows_aliases_and_metadata_targets_are_rejected(self) -> None:
        for target in (
            "../outside.bin",
            "content/external/../outside.bin",
            "content/external/CON.bin",
            "content/external/a.bin:secret",
            "content/external/a.meta",
            "README.md",
        ):
            with self.subTest(target=target):
                self.package(target=target)
                with self.assertRaises(ValueError):
                    self.run_restore()

    def test_unlisted_archive_member_is_rejected(self) -> None:
        document = self.package()
        archive = self.cache / "example-1.zip"
        with zipfile.ZipFile(archive, "a") as bundle:
            bundle.writestr("../surprise.bin", b"unexpected")
        document["packages"][0]["sha256"] = asset_packages.sha256(archive)
        self.save(document)
        with self.assertRaises(ValueError):
            self.run_restore()
        self.assertFalse((self.root / "content").exists())

    def test_duplicate_targets_are_rejected(self) -> None:
        document = self.package()
        document["packages"][0]["files"].append(
            dict(document["packages"][0]["files"][0])
        )
        self.save(document)
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.run_restore()

    def test_unignored_payload_is_rejected(self) -> None:
        self.package()
        (self.root / ".gitignore").write_text("", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "ignore policy"):
            self.run_restore()
        self.assertFalse((self.root / "content").exists())

    def test_unity_metadata_must_exist_and_be_committed(self) -> None:
        document = self.package(target="unity/Assets/External/example.bin")
        entry = document["packages"][0]["files"][0]
        meta = self.root / (entry["target"] + ".meta")
        data = b"fileFormatVersion: 2\nguid: fixture\n"
        entry["meta_sha256"] = hashlib.sha256(data).hexdigest()
        self.save(document)
        with self.assertRaisesRegex(ValueError, "metadata"):
            self.run_restore()
        meta.parent.mkdir(parents=True)
        meta.write_bytes(data)
        with self.assertRaisesRegex(ValueError, "not committed"):
            self.run_restore()
        git(self.root, "config", "user.name", "Preparation fixture")
        git(self.root, "config", "user.email", "fixture@example.invalid")
        git(self.root, "config", "commit.gpgsign", "false")
        git(self.root, "add", str(meta.relative_to(self.root)))
        git(self.root, "commit", "-m", "Record fixture metadata")
        self.assertEqual(self.run_restore()["restored"], 1)
        self.assertEqual(meta.read_bytes(), data)


class RepositoryPolicyTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        git(self.root, "init", "-b", "main")
        git(self.root, "config", "core.autocrlf", "false")

    def stage(self, name: str, data: bytes) -> None:
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        git(self.root, "add", "-f", "--", name)

    def test_excluded_inputs_are_detected(self) -> None:
        for name in (".env", "tmp/input.csv", "build/out.bin", "asset-cache/pack.zip"):
            with self.subTest(name=name):
                self.stage(name, b"local\n")
                self.assertIn(
                    f"Local-only file is staged: {name}",
                    check_repository.check(self.root),
                )

    def test_threshold_and_bad_text_are_detected(self) -> None:
        self.stage("oversized.bin", b"\0" * check_repository.MAX_BLOB_BYTES)
        self.stage("bad.txt", b"\xef\xbb\xbftext\r\n")
        errors = check_repository.check(self.root)
        self.assertTrue(any("25 MiB" in error for error in errors))
        self.assertTrue(any("UTF-8" in error for error in errors))

    def test_missing_local_links_are_detected(self) -> None:
        self.stage("README.md", b"[missing](absent.md)\n")
        self.assertTrue(
            any(
                "Missing working-tree link" in error
                for error in check_repository.check(self.root)
            )
        )


if __name__ == "__main__":
    unittest.main()
