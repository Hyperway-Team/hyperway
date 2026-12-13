"""Launch a real camera adapter and report bounded local protocol evidence."""

from __future__ import annotations

import argparse
import json
import os
import secrets
import socket
import subprocess
import sys
import time
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from gesture.protocol import FrameReader, ObservationGate  # noqa: E402


def smoke(command: list[str], duration: int, camera: int, model: Path | None) -> dict:
    session = secrets.token_hex(16)
    counts: Counter = Counter()
    gestures: Counter = Counter()
    ages: list[int] = []
    errors: set[str] = set()
    protocol_error = ""
    max_hands = 0
    with socket.socket() as server:
        server.bind(("127.0.0.1", 0))
        server.listen(1)
        server.settimeout(45)
        arguments = command + [
            "--port",
            str(server.getsockname()[1]),
            "--session",
            session,
            "--duration",
            str(duration),
            "--camera",
            str(camera),
        ]
        if model is not None:
            arguments += ["--model", str(model.resolve())]
        process = subprocess.Popen(
            arguments,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
        )
        try:
            connection, _ = server.accept()
            with connection:
                connection.settimeout(1)
                reader = FrameReader()
                gate = ObservationGate(session)
                deadline = time.monotonic() + duration + 45
                while time.monotonic() < deadline:
                    try:
                        data = connection.recv(16384)
                    except TimeoutError:
                        # Host input is cleared during stalls, independently of TCP.
                        gate.current(time.monotonic() * 1000)
                        continue
                    if not data:
                        reader.finish()
                        break
                    for observation in reader.feed(data):
                        now_ms = time.time_ns() // 1_000_000
                        if not gate.accept(
                            observation,
                            utc_ms=now_ms,
                            monotonic_ms=time.monotonic() * 1000,
                        ):
                            raise ValueError(
                                "Rejected session, sequence, source or age"
                            )
                        counts[observation.status] += 1
                        if observation.error_code:
                            errors.add(observation.error_code)
                        if observation.status in {"tracking", "no_hands"}:
                            ages.append(now_ms - observation.captured_at_unix_ms)
                        max_hands = max(max_hands, len(observation.hands))
                        gestures.update(hand.gesture for hand in observation.hands)
                else:
                    protocol_error = "receive_deadline"
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                protocol_error = "exit_timeout"
        except (OSError, ValueError):
            protocol_error = "connection_or_protocol_failed"
        finally:
            if process.poll() is None:
                process.kill()
            process.wait(timeout=10)
    return {
        "source": "camera",
        "exitCode": process.returncode,
        "statuses": dict(counts),
        "gestureCategories": dict(gestures),
        "maxHands": max_hands,
        "frameAgeMs": {
            "count": len(ages),
            "mean": round(sum(ages) / len(ages), 1) if ages else None,
            "max": max(ages) if ages else None,
        },
        "errorCodes": sorted(errors),
        "protocolError": protocol_error,
        "passed": process.returncode == 0 and bool(ages) and not protocol_error,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--python", type=Path)
    target.add_argument("--exe", type=Path)
    parser.add_argument("--model", type=Path)
    parser.add_argument("--duration", type=int, default=10, choices=range(1, 301))
    parser.add_argument("--camera", type=int, default=0)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    if args.camera < 0:
        parser.error("Camera index must be non-negative")
    command = (
        [str(args.exe.resolve())]
        if args.exe
        else [str(args.python.resolve()), "-m", "gesture"]
    )
    report = smoke(command, args.duration, args.camera, args.model)
    rendered = json.dumps(report, ensure_ascii=True, indent=2) + "\n"
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(rendered, encoding="utf-8", newline="\n")
    print(rendered, end="")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
