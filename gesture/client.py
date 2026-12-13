"""Camera owner and CPU recognizer; sends observations only to a local host."""

from __future__ import annotations

import argparse
import hashlib
import math
import re
import socket
import sys
import time
from contextlib import suppress
from pathlib import Path
from typing import Any

from gesture.protocol import GESTURES, Hand, Landmark, Observation, encode
from gesture.spatial import palm_center_meters

MODEL_SHA256 = "97952348cf6a6a4915c2ea1496b4b37ebabc50cbbf80571435643c455f2b0482"


def is_packet_ownership_error(error: Exception) -> bool:
    message = str(error)
    return (
        isinstance(error, RuntimeError)
        and "ConcatenateTensorVectorCalculator" in message
        and "Packet isn't the sole owner of the holder" in message
    )


def recognized_hands(result: Any, width: int = 0, height: int = 0) -> tuple[Hand, ...]:
    """Keep actual classifier scores; resolve duplicate labels by handedness score."""
    selected: dict[str, Hand] = {}
    world = result.hand_world_landmarks if width > 0 and height > 0 else ()
    for index, (points, labels, gestures) in enumerate(
        zip(result.hand_landmarks, result.handedness, result.gestures, strict=True)
    ):
        if not labels or not gestures or len(points) != 21:
            continue
        label = max(labels, key=lambda category: category.score)
        gesture = max(gestures, key=lambda category: category.score)
        if label.category_name not in {"Left", "Right"}:
            continue
        hand = Hand(
            label.category_name,
            float(label.score),
            gesture.category_name if gesture.category_name in GESTURES else "Unknown",
            float(gesture.score),
            tuple(Landmark(float(p.x), float(p.y), float(p.z)) for p in points),
            palm_center_meters(points, world[index], width, height)
            if index < len(world)
            else None,
        )
        previous = selected.get(hand.handedness)
        if previous is None or hand.handedness_score > previous.handedness_score:
            selected[hand.handedness] = hand
    return tuple(selected[label] for label in sorted(selected))


def camera_preview(cv2: Any, rgb: Any, hand_landmarks: Any) -> bytes:
    """Fit the original sensor image and its own inference together, then mirror once."""
    width, height = 192, 144
    source_height, source_width = rgb.shape[:2]
    scale = min(width / source_width, height / source_height)
    fitted = (max(1, round(source_width * scale)), max(1, round(source_height * scale)))
    image = cv2.resize(rgb, fitted, interpolation=cv2.INTER_AREA)
    links = (
        (0, 1, 2, 3, 4),
        (0, 5, 6, 7, 8),
        (5, 9, 10, 11, 12),
        (9, 13, 14, 15, 16),
        (13, 17, 18, 19, 20),
        (17, 0),
    )
    for landmarks in hand_landmarks:
        points = [
            (round(p.x * fitted[0] - 0.5), round(p.y * fitted[1] - 0.5))
            for p in landmarks
        ]
        for chain in links:
            for start, end in zip(chain[:-1], chain[1:], strict=True):
                cv2.line(
                    image, points[start], points[end], (184, 153, 98), 1, cv2.LINE_AA
                )
        for index, point in enumerate(points):
            radius = 2 if index in (4, 8, 12, 16, 20) else 1
            cv2.circle(image, point, radius + 1, (72, 59, 41), -1, cv2.LINE_AA)
            cv2.circle(image, point, radius, (255, 237, 193), -1, cv2.LINE_AA)
    dx, dy = width - fitted[0], height - fitted[1]
    image = cv2.copyMakeBorder(
        image,
        dy // 2,
        dy - dy // 2,
        dx // 2,
        dx - dx // 2,
        cv2.BORDER_CONSTANT,
        value=(21, 23, 22),
    )
    return cv2.flip(image, -1).tobytes()


def run(
    port: int,
    session: str,
    model: Path,
    camera_index: int,
    duration: float,
    preview: bool = False,
) -> int:
    """Return a stable exit code and send frames only to the paired local Player."""
    if (
        not 1 <= port <= 65535
        or not re.fullmatch(r"[0-9a-f]{32}", session)
        or camera_index < 0
        or not math.isfinite(duration)
        or duration < 0
    ):
        raise ValueError("Invalid camera process configuration")
    sequence = 0
    camera = None
    recognizer = None
    try:
        connection = socket.create_connection(("127.0.0.1", port), timeout=2)
    except OSError:
        return 2
    with connection:

        def send(
            status: str,
            hands: tuple[Hand, ...] = (),
            code: str = "",
            captured_ms: int | None = None,
            preview_rgb: bytes | None = None,
        ) -> None:
            nonlocal sequence
            message = Observation(
                session,
                sequence,
                captured_ms if captured_ms is not None else time.time_ns() // 1_000_000,
                "camera",
                status,
                hands,
                code,
                preview_rgb,
            )
            connection.sendall(encode(message))
            sequence += 1

        try:
            send("starting")
            model_hash = ""
            if model.is_file():
                with model.open("rb") as stream:
                    model_hash = hashlib.file_digest(stream, "sha256").hexdigest()
            if model_hash != MODEL_SHA256:
                send("error", code="model_missing_or_invalid")
                return 3
            # Native dependencies stay at the adapter boundary; protocol tests need none.
            import cv2
            import mediapipe as mp

            options = mp.tasks.vision.GestureRecognizerOptions(
                base_options=mp.tasks.BaseOptions(
                    model_asset_buffer=model.read_bytes()
                ),
                running_mode=mp.tasks.vision.RunningMode.VIDEO,
                num_hands=2,
                min_hand_detection_confidence=0.5,
                min_hand_presence_confidence=0.5,
                min_tracking_confidence=0.5,
            )
            recognizer = mp.tasks.vision.GestureRecognizer.create_from_options(options)
            camera = cv2.VideoCapture(camera_index)
            if not camera.isOpened():
                send("camera_unavailable", code="camera_open_failed")
                return 4
            camera.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
            camera.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
            started = time.monotonic()
            last_timestamp = -1
            next_preview = 0
            previous_count = -1
            while duration == 0 or time.monotonic() - started < duration:
                ok, frame = camera.read()
                captured_ms = time.time_ns() // 1_000_000
                if not ok or frame is None:
                    send("camera_unavailable", code="camera_read_failed")
                    return 4
                timestamp = max(last_timestamp + 1, time.monotonic_ns() // 1_000_000)
                last_timestamp = timestamp
                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
                result = recognizer.recognize_for_video(image, timestamp)
                hands = recognized_hands(result, rgb.shape[1], rgb.shape[0])
                pixels = None
                count = len(result.hand_landmarks)
                if preview and (timestamp >= next_preview or count != previous_count):
                    pixels = camera_preview(cv2, rgb, result.hand_landmarks)
                    next_preview = timestamp + 80
                    previous_count = count
                send(
                    "tracking" if hands else "no_hands",
                    hands,
                    captured_ms=captured_ms,
                    preview_rgb=pixels,
                )
            # Report a graph error discovered at shutdown before sending "stopping".
            completed_recognizer, recognizer = recognizer, None
            completed_recognizer.close()
            send("stopping")
            return 0
        except (OSError, TimeoutError):
            return 2
        except KeyboardInterrupt:
            try:
                send("stopping")
            except OSError:
                pass  # The host can exit first; resource cleanup still runs below.
            return 0
        except Exception as error:
            # MediaPipe issue #6396 leaves the graph unusable. A fresh process
            # also reclaims the native handle when the failed graph cannot close.
            can_restart = is_packet_ownership_error(error)
            code = "recognizer_packet_ownership" if can_restart else "recognizer_failed"
            with suppress(OSError):
                send("error", code=code)
            return 6 if can_restart else 5
        finally:
            # Cleanup can report the same graph error. Preserve the original outcome.
            if camera is not None:
                with suppress(Exception):
                    camera.release()
            if recognizer is not None:
                with suppress(Exception):
                    recognizer.close()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", required=True, type=int)
    parser.add_argument("--session", required=True)
    parser.add_argument("--camera", type=int, default=0)
    parser.add_argument("--duration", type=float, default=0)
    parser.add_argument("--preview", action="store_true")
    resource_root = Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parent))
    parser.add_argument(
        "--model", type=Path, default=resource_root / "gesture_recognizer.task"
    )
    args = parser.parse_args()
    try:
        return run(
            args.port,
            args.session,
            args.model,
            args.camera,
            args.duration,
            args.preview,
        )
    except ValueError:
        parser.error("Invalid port, session, camera, or duration")


if __name__ == "__main__":
    raise SystemExit(main())
