"""Analyze the imported Runtime against actual editor references with the pinned .NET SDK."""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SDK = "8.0.427"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet-root", type=Path, required=True)
    parser.add_argument("--failure-probe", action="store_true")
    args = parser.parse_args()
    dotnet_root = args.dotnet_root.resolve(strict=True)
    sdk = dotnet_root / "sdk" / SDK
    csc = sdk / "Roslyn/bincore/csc.dll"
    analyzers = sdk / "Sdks/Microsoft.NET.Sdk/analyzers"
    candidates = list(
        (ROOT / "unity/Library/Bee/artifacts").glob("*.dag/Hyperway.Runtime.rsp")
    )
    candidates = [p for p in candidates if "PDev" not in str(p)]
    if not candidates or not csc.is_file():
        parser.error("Run engine.py edit first and use the pinned SDK 8.0.427")
    response = max(candidates, key=lambda p: p.stat().st_mtime)
    lines = response.read_text(encoding="utf-8-sig").splitlines()
    # Reject stale imported responses that omit a new Runtime source file.
    sources = [
        p.relative_to(ROOT / "unity").as_posix()
        for p in (ROOT / "unity/Assets/Hyperway/Runtime").rglob("*.cs")
    ]
    if any(f'"{p}"' not in lines for p in sources):
        parser.error("Stale editor response; reimport the current Runtime sources")
    output = ROOT / "build/csharp-analysis"
    output.mkdir(parents=True, exist_ok=True)
    label = "failure-probe" if args.failure_probe else "runtime"
    rewritten = [line for line in lines if not line.startswith(("-out:", "-refout:"))]
    rewritten += [
        f'-out:"{output / (label + ".dll")}"',
        "/warnaserror+",
        f'/analyzerconfig:"{ROOT / "csharp-analysis.globalconfig"}"',
    ]
    for name in (
        "Microsoft.CodeAnalysis.NetAnalyzers.dll",
        "Microsoft.CodeAnalysis.CSharp.NetAnalyzers.dll",
    ):
        rewritten.append(f'/analyzer:"{analyzers / name}"')
    if args.failure_probe:
        probe = output / "IntentionalAnalyzerFailure.cs"
        probe.write_text(
            "using System; static class AnalyzerFailure { static void Run() { try { throw new Exception(); } catch (Exception error) { throw error; } } }\n",
            encoding="utf-8",
        )
        rewritten.append(f'"{probe}"')
    target = output / f"{label}.rsp"
    target.write_text("\n".join(rewritten) + "\n", encoding="utf-8", newline="\n")
    result = subprocess.run(
        [str(dotnet_root / "dotnet.exe"), "exec", str(csc), f"@{target}"],
        cwd=ROOT / "unity",
        capture_output=True,
        text=True,
        encoding="utf-8",
        timeout=120,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
    )
    diagnostics = result.stdout + result.stderr
    (output / f"{label}.log").write_text(diagnostics, encoding="utf-8", newline="\n")
    codes = re.findall(r"error ([A-Z]+[0-9]+):", diagnostics)
    passed = (
        result.returncode != 0 and codes == ["CA2200"]
        if args.failure_probe
        else result.returncode == 0
    )
    report = {
        "passed": passed,
        "sdk": SDK,
        "assembly": "Hyperway.Runtime",
        "sourceCount": len(sources),
        "failureProbe": args.failure_probe,
        "exitCode": result.returncode,
    }
    (output / f"{label}.json").write_text(
        json.dumps(report, indent=2) + "\n", encoding="utf-8", newline="\n"
    )
    print(json.dumps(report))
    if not passed:
        print(diagnostics)
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
