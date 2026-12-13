"""Bounded NDJSON observations with explicit session, freshness, and failure states."""

from __future__ import annotations

import base64
import json
import math
import re
from dataclasses import dataclass
from typing import Any

MAX_FRAME_BYTES = 131072
STATUSES = {
    "starting",
    "tracking",
    "no_hands",
    "camera_unavailable",
    "error",
    "stopping",
}
GESTURES = {
    "Closed_Fist",
    "Open_Palm",
    "Pointing_Up",
    "Thumb_Down",
    "Thumb_Up",
    "Victory",
    "ILoveYou",
    "None",
    "Unknown",
}


@dataclass(frozen=True, slots=True)
class Landmark:
    x: float
    y: float
    z: float


@dataclass(frozen=True, slots=True)
class Hand:
    handedness: str
    handedness_score: float
    gesture: str
    gesture_score: float
    landmarks: tuple[Landmark, ...]
    palm_center_meters: Landmark | None = None


@dataclass(frozen=True, slots=True)
class Observation:
    session_id: str
    sequence: int
    captured_at_unix_ms: int
    source: str
    status: str
    hands: tuple[Hand, ...] = ()
    error_code: str = ""
    preview_rgb: bytes | None = None


def number(value: Any, minimum: float, maximum: float) -> float:
    if (
        type(value) not in {int, float}
        or not math.isfinite(value)
        or not minimum <= value <= maximum
    ):
        raise ValueError("Observation contains an invalid numeric value")
    return float(value)


def integer(value: Any, minimum: int = 0) -> int:
    if type(value) is not int or not minimum <= value <= 2**53 - 1:
        raise ValueError("Observation contains an invalid integer")
    return value


def unique_keys(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    document: dict[str, Any] = {}
    for key, value in pairs:
        if key in document:
            raise ValueError("Duplicate JSON key")
        document[key] = value
    return document


def invalid_constant(value: str) -> None:
    raise ValueError("Non-finite JSON constant")


def finite_float(value: str) -> float:
    parsed = float(value)
    if not math.isfinite(parsed):
        raise ValueError("Non-finite JSON number")
    return parsed


def validate_depth(document: Any) -> None:
    pending = [(document, 1)]
    while pending:
        value, depth = pending.pop()
        if isinstance(value, (dict, list)):
            if depth > 16:
                raise ValueError("JSON container depth exceeds 16")
            children = value.values() if isinstance(value, dict) else value
            pending.extend((child, depth + 1) for child in children)


def decode(data: bytes) -> Observation:
    if not data.endswith(b"\n") or len(data) > MAX_FRAME_BYTES:
        raise ValueError("Observation is truncated or exceeds the frame limit")
    try:
        document = json.loads(
            data.decode("utf-8"),
            object_pairs_hook=unique_keys,
            parse_constant=invalid_constant,
            parse_float=finite_float,
        )
        validate_depth(document)
        if (
            not isinstance(document, dict)
            or type(document.get("schemaVersion")) is not int
            or document["schemaVersion"] != 1
        ):
            raise ValueError("Unsupported observation schema")
        session = document["sessionId"]
        if not isinstance(session, str) or not re.fullmatch(r"[0-9a-f]{32}", session):
            raise ValueError("Invalid observation session")
        source, status = document["source"], document["status"]
        if source not in {"camera", "synthetic"} or status not in STATUSES:
            raise ValueError("Invalid observation source or status")
        raw_hands = document["hands"]
        if (
            not isinstance(raw_hands, list)
            or len(raw_hands) > 2
            or (status == "tracking") != bool(raw_hands)
        ):
            raise ValueError("Hand count and tracking status disagree")
        hands: list[Hand] = []
        labels: set[str] = set()
        for raw in raw_hands:
            label = raw["handedness"]
            if label not in {"Left", "Right"} or label in labels:
                raise ValueError("Invalid or duplicate handedness")
            labels.add(label)
            if (
                raw["gesture"] not in GESTURES
                or not isinstance(raw["landmarks"], list)
                or len(raw["landmarks"]) != 21
            ):
                raise ValueError("Invalid gesture or landmark count")
            points = tuple(
                Landmark(
                    number(point["x"], -2, 3),
                    number(point["y"], -2, 3),
                    number(point["z"], -10, 10),
                )
                for point in raw["landmarks"]
            )
            palm = None
            if "palmCenterMeters" in raw:
                center = raw["palmCenterMeters"]
                palm = Landmark(
                    number(center["x"], -4, 4),
                    number(center["y"], -4, 4),
                    number(center["z"], 0.15, 3),
                )
            hands.append(
                Hand(
                    label,
                    number(raw["handednessScore"], 0, 1),
                    raw["gesture"],
                    number(raw["gestureScore"], 0, 1),
                    points,
                    palm,
                )
            )
        error_code = document["errorCode"]
        if not isinstance(error_code, str) or not re.fullmatch(
            r"[a-z0-9_]{0,64}", error_code
        ):
            raise ValueError("Invalid diagnostic code")
        preview = None
        if "previewRgb" in document:
            encoded = document["previewRgb"]
            if (
                source != "camera"
                or status not in {"tracking", "no_hands"}
                or not isinstance(encoded, str)
                or len(encoded) not in {128 * 96 * 4, 192 * 144 * 4}
            ):
                raise ValueError("Invalid preview field")
            preview = base64.b64decode(encoded, validate=True)
            if len(preview) * 4 != len(encoded) * 3:
                raise ValueError("Invalid preview size")
        return Observation(
            session,
            integer(document["sequence"]),
            integer(document["capturedAtUnixMs"]),
            source,
            status,
            tuple(hands),
            error_code,
            preview,
        )
    except (UnicodeError, KeyError, TypeError, OverflowError, RecursionError) as error:
        raise ValueError("Malformed observation") from error


def _coordinates(point: Landmark) -> dict[str, float]:
    return {"x": point.x, "y": point.y, "z": point.z}


def encode(observation: Observation) -> bytes:
    document = {
        "schemaVersion": 1,
        "sessionId": observation.session_id,
        "sequence": observation.sequence,
        "capturedAtUnixMs": observation.captured_at_unix_ms,
        "source": observation.source,
        "status": observation.status,
        "hands": [
            {
                "handedness": hand.handedness,
                "handednessScore": hand.handedness_score,
                "gesture": hand.gesture,
                "gestureScore": hand.gesture_score,
                "landmarks": [_coordinates(point) for point in hand.landmarks],
                **(
                    {"palmCenterMeters": _coordinates(hand.palm_center_meters)}
                    if hand.palm_center_meters is not None
                    else {}
                ),
            }
            for hand in observation.hands
        ],
        "errorCode": observation.error_code,
    }
    if observation.preview_rgb is not None:
        document["previewRgb"] = base64.b64encode(observation.preview_rgb).decode(
            "ascii"
        )
    data = (
        json.dumps(document, ensure_ascii=True, allow_nan=False, separators=(",", ":"))
        + "\n"
    ).encode("utf-8")
    decode(data)
    return data


class FrameReader:
    """Bound memory even when a peer sends an unterminated frame."""

    def __init__(self) -> None:
        self._buffer = bytearray()

    def feed(self, data: bytes) -> list[Observation]:
        frames: list[Observation] = []
        try:
            for chunk in data.splitlines(keepends=True):
                self._buffer.extend(chunk)
                if len(self._buffer) > MAX_FRAME_BYTES:
                    raise ValueError("Frame exceeds the receive limit")
                if self._buffer.endswith(b"\n"):
                    frames.append(decode(bytes(self._buffer)))
                    self._buffer.clear()
            return frames
        except ValueError:
            self._buffer.clear()
            raise

    def finish(self) -> None:
        if self._buffer:
            self._buffer.clear()
            raise ValueError("Connection ended during an observation")


class ObservationGate:
    """Reference receive policy; it never performs scene actions."""

    def __init__(
        self, session_id: str, *, allow_synthetic: bool = False, timeout_ms: int = 250
    ) -> None:
        if not re.fullmatch(r"[0-9a-f]{32}", session_id) or timeout_ms <= 0:
            raise ValueError("Invalid receiver configuration")
        self.session_id = session_id
        self.allow_synthetic = allow_synthetic
        self.timeout_ms = timeout_ms
        self._sequence = -1
        self._observation: Observation | None = None
        self._arrived_ms = 0.0

    def accept(
        self, observation: Observation, *, utc_ms: int, monotonic_ms: float
    ) -> bool:
        valid = (
            observation.session_id == self.session_id
            and observation.sequence > self._sequence
            and -100 <= utc_ms - observation.captured_at_unix_ms <= 1000
            and (observation.source == "camera" or self.allow_synthetic)
        )
        if not valid:
            self.clear()
            return False
        self._sequence = observation.sequence
        self._arrived_ms = monotonic_ms
        self._observation = observation if observation.status == "tracking" else None
        return True

    def current(self, monotonic_ms: float) -> Observation | None:
        if not 0 <= monotonic_ms - self._arrived_ms < self.timeout_ms:
            self.clear()
        return self._observation

    def clear(self) -> None:
        self._observation = None
