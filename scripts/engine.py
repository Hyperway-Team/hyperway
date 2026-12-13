"""Run the pinned editor locally and check exit codes plus NUnit result evidence."""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import xml.etree.ElementTree as ET
from pathlib import Path

# Preserve mapped drive letters for the editor.
ROOT = Path(__file__).absolute().parents[1]


def run(editor: Path, action: str, timeout: int) -> int:
    output = ROOT / "build/engine"
    output.mkdir(parents=True, exist_ok=True)
    log = output / f"{action}.log"
    results = output / f"{action}.xml"
    if results.exists():
        results.unlink()  # A prior successful run must never satisfy this invocation.
    arguments = [
        str(editor.resolve(strict=True)),
        "-batchmode",
        "-nographics",
        "-projectPath",
        str(ROOT / "unity"),
        "-logFile",
        str(log),
    ]
    test = action in {"edit", "play", "failure-probe"}
    if test:
        mode = "PlayMode" if action == "play" else "EditMode"
        arguments += [
            "-runTests",
            "-testPlatform",
            mode,
            "-testResults",
            str(results),
            "-assemblyNames",
            f"Hyperway.{mode}Tests",
        ]
        if action == "failure-probe":
            arguments += [
                "-testFilter",
                "Hyperway.Tests.FailureProbe.IntentionalFailure",
            ]
    else:
        method = {
            "build": "Windows",
            "build-route": "WindowsRoute",
            "build-interior": "WindowsInterior",
            "build-layout": "WindowsLayout",
            "configure": "Configure",
        }[action]
        arguments += ["-quit", "-executeMethod", f"Hyperway.Editor.M0Build.{method}"]
    report = {"action": action, "exitCode": None, "passed": False}
    environment = os.environ.copy()
    environment["HYPERWAY_FAILURE_PROBE"] = "1" if action == "failure-probe" else "0"
    process = subprocess.Popen(
        arguments,
        env=environment,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
    )
    try:
        report["exitCode"] = process.wait(timeout=timeout)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait(timeout=15)
        report["error"] = "editor_timeout"
    if test and results.is_file():
        try:
            root = ET.parse(results).getroot()
            total = int(root.get("total", "0"))
            passed = int(root.get("passed", "0"))
            failed = int(root.get("failed", "0"))
            report.update(total=total, passedTests=passed, failedTests=failed)
            if action == "failure-probe":
                failures = [
                    case.get("fullname")
                    for case in root.iter("test-case")
                    if case.get("result") == "Failed"
                ]
                report["passed"] = (
                    report["exitCode"] not in {None, 0}
                    and failed == 1
                    and failures == ["Hyperway.Tests.FailureProbe.IntentionalFailure"]
                )
            else:
                report["passed"] = (
                    report["exitCode"] == 0 and passed > 0 and failed == 0
                )
        except (ET.ParseError, ValueError):
            report["error"] = "invalid_test_results"
    elif test:
        report["error"] = "test_results_missing"
    else:
        report["passed"] = report["exitCode"] == 0
        # The editor can return success while substituting the pink error shader.
        if action.startswith("build") and log.is_file():
            errors = [
                line
                for line in log.read_text("utf-8", errors="replace").splitlines()
                if line.lstrip().startswith("Shader error in ")
            ]
            if errors:
                report.update(
                    passed=False, error="shader_compilation_failed", shaderErrors=errors
                )
    (output / f"{action}.json").write_text(
        json.dumps(report, indent=2) + "\n", encoding="utf-8", newline="\n"
    )
    print(json.dumps(report, indent=2))
    return 0 if report["passed"] else 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "action",
        choices=[
            "configure",
            "edit",
            "play",
            "failure-probe",
            "build",
            "build-route",
            "build-interior",
            "build-layout",
        ],
    )
    parser.add_argument(
        "--editor", type=Path, default=os.environ.get("HYPERWAY_EDITOR")
    )
    parser.add_argument("--timeout", type=int, default=900)
    args = parser.parse_args()
    if args.editor is None or args.timeout < 1:
        parser.error("Provide --editor or HYPERWAY_EDITOR, and a positive timeout")
    return run(Path(args.editor), args.action, args.timeout)


if __name__ == "__main__":
    raise SystemExit(main())
