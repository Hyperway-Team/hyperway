"""Run the real Windows Player's explicit synthetic integration route, without a camera."""

from __future__ import annotations

import argparse
import json
import secrets
import subprocess
from datetime import UTC, datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REQUIRED_STEPS = {
    "initial-paused-unique-registry",
    "ray-grab-sample",
    "physical-crossing-future-0",
    "carried-identity-scale-node",
    "paused-timeline-keeps-physics",
    "physical-crossing-past-1",
    "released-object-stays-away",
    "revisit-restores-experiment",
    "regrab-same-instance",
    "defined-stage-transfer",
    "blocked-exit-is-atomic",
    "physical-crossing-side-2",
    "turning-entrance-carry",
    "physical-crossing-side-3",
    "space-return-keeps-scale",
    "reset-is-unique-and-complete",
}


def assess(
    report: object,
    exit_code: int,
    screenshot_exists: bool,
    cycles: int = 1,
    camera: bool = False,
) -> list[str]:
    errors = []
    if exit_code != 0:
        errors.append("player_exit_nonzero")
    if not isinstance(report, dict):
        return errors + ["invalid_player_report"]
    probe = report.get("runtimeProbe")
    if not isinstance(probe, dict):
        return errors + ["runtime_probe_missing"]
    steps = probe.get("steps", [])
    if not isinstance(steps, list) or not all(isinstance(step, str) for step in steps):
        errors.append("invalid_probe_steps")
    elif not REQUIRED_STEPS.issubset(steps):
        errors.append("incomplete_probe_route")
    if probe.get("source") != "synthetic":
        errors.append("unexpected_probe_source")
    if probe.get("completed") is not True or probe.get("passed") is not True:
        errors.append("runtime_probe_failed")
    if probe.get("cyclesRequested") != cycles or probe.get("cyclesCompleted") != cycles:
        errors.append("incomplete_cycles")
    if type(probe.get("traversals")) is not int or probe["traversals"] < cycles * 5:
        errors.append("insufficient_physical_crossings")
    if camera and (
        type(report.get("cameraObservations")) is not int
        or report["cameraObservations"] < 10
    ):
        errors.append("camera_observations_missing")
    if camera and (
        type(report.get("cameraStarts")) is not int
        or report["cameraStarts"] < 1 + (cycles - 1) // 15
    ):
        errors.append("camera_restarts_incomplete")
    if cycles > 1:
        metrics = report.get("metrics", {})
        if not isinstance(metrics, dict) or metrics.get("steadyFrames", 0) <= 0:
            errors.append("steady_metrics_missing")
        else:
            if (
                type(metrics.get("peakWorkingSetBytes")) is not int
                or metrics["peakWorkingSetBytes"] <= 0
            ):
                errors.append("native_memory_evidence_missing")
            for suffix in ("Objects", "Materials", "Cameras", "RenderTextures"):
                first, final = (
                    metrics.get("first" + suffix),
                    metrics.get("final" + suffix),
                )
                if (
                    type(first) is not int
                    or type(final) is not int
                    or first <= 0
                    or final > first + 1
                ):
                    errors.append("resource_growth_" + suffix)
    if (
        type(probe.get("portalRenderFrames")) is not int
        or probe["portalRenderFrames"] <= 0
    ):
        errors.append("portal_render_evidence_missing")
    if (
        report.get("cameraCleanupFailure") is not False
        or report.get("receiverFailure") != ""
    ):
        errors.append("process_cleanup_or_receive_failure")
    if not screenshot_exists:
        errors.append("screenshot_missing")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--player", required=True, type=Path)
    parser.add_argument("--output", type=Path, default=ROOT / "build/player-smoke")
    parser.add_argument("--cycles", type=int, default=1)
    parser.add_argument(
        "--camera",
        action="store_true",
        help="Explicitly open the real camera during the synthetic route",
    )
    parser.add_argument("--quality", choices=("high", "low"), default="high")
    args = parser.parse_args()
    if not 1 <= args.cycles <= 200:
        parser.error("cycles must be 1..200")
    player = args.player.resolve(strict=True)
    name = datetime.now(UTC).strftime("%Y%m%d-%H%M%S") + "-" + secrets.token_hex(3)
    output = args.output.resolve() / name
    output.mkdir(parents=True, exist_ok=False)
    report_path, screenshot = output / "player.json", output / "player.png"
    arguments = [
        str(player),
        "--runtime-probe",
        "--runtime-cycles",
        str(args.cycles),
        "--smoke-seconds",
        str(min(3600, args.cycles * 20 + 55)),
        "--smoke-report",
        str(report_path),
        "--smoke-screenshot",
        str(screenshot),
        "-logFile",
        str(output / "player.log"),
    ]
    if not args.camera:
        arguments.append("--no-camera")
    if args.quality == "low":
        arguments.append("--low-quality")
    process = subprocess.Popen(arguments, cwd=player.parent)
    try:
        code = process.wait(timeout=min(3700, args.cycles * 20 + 80))
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=10)
        code = -1
    try:
        report = json.loads(report_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        report = None
    errors = assess(
        report,
        code,
        screenshot.is_file() and screenshot.stat().st_size > 100,
        args.cycles,
        args.camera,
    )
    if isinstance(report, dict) and report.get("quality") != args.quality:
        errors.append("wrong_quality_profile")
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
    return 1 if errors else 0


if __name__ == "__main__":
    raise SystemExit(main())
