"""Verify real camera observations, owned-process failure and explicit Player restart."""

from __future__ import annotations

import argparse
import json
import secrets
import subprocess
from datetime import UTC, datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def assess(report: object, code: int) -> list[str]:
    if not isinstance(report, dict):
        return ["missing_camera_player_report"]
    errors = []
    probe = report.get("cameraProbe")
    if not isinstance(probe, dict):
        return ["camera_probe_missing"]
    if code != 0:
        errors.append("player_exit_nonzero")
    for key in ("completed", "passed", "processExitObserved"):
        if probe.get(key) is not True:
            errors.append("camera_probe_" + key)
    for key in ("framesBefore", "framesAfter"):
        if type(probe.get(key)) is not int or probe[key] < 10:
            errors.append("camera_probe_" + key)
    if type(report.get("cameraStarts")) is not int or report["cameraStarts"] < 2:
        errors.append("camera_restart_missing")
    if (
        report.get("cameraCleanupFailure") is not False
        or report.get("receiverFailure") != ""
    ):
        errors.append("camera_cleanup_or_receive_failure")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--player", type=Path, required=True)
    args = parser.parse_args()
    player = args.player.resolve(strict=True)
    name = datetime.now(UTC).strftime("%Y%m%d-%H%M%S") + "-" + secrets.token_hex(3)
    output = ROOT / "build/camera-player" / name
    output.mkdir(parents=True, exist_ok=False)
    report_path = output / "player.json"
    process = subprocess.Popen(
        [
            str(player),
            "--camera-probe",
            "--smoke-seconds",
            "55",
            "--smoke-report",
            str(report_path),
            "-logFile",
            str(output / "player.log"),
        ],
        cwd=player.parent,
    )
    try:
        code = process.wait(timeout=75)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=10)
        code = -1
    try:
        report = json.loads(report_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        report = None
    errors = assess(report, code)
    summary = {
        "passed": not errors,
        "exitCode": code,
        "errors": errors,
        "report": report,
    }
    (output / "summary.json").write_text(
        json.dumps(summary, indent=2) + "\n", encoding="utf-8", newline="\n"
    )
    print(json.dumps({**summary, "output": str(output)}, indent=2))
    return int(bool(errors))


if __name__ == "__main__":
    raise SystemExit(main())
