"""Transport boundaries and stop/recovery rules, without camera dependencies."""

from __future__ import annotations

import json
import unittest
from dataclasses import replace

from gesture.protocol import (
    MAX_FRAME_BYTES,
    FrameReader,
    Hand,
    Landmark,
    Observation,
    ObservationGate,
    decode,
    encode,
)

SESSION = "1" * 32


def sample(*, sequence: int = 0, status: str = "tracking") -> Observation:
    points = tuple(Landmark(0.4 + index * 0.01, 0.5, 0.0) for index in range(21))
    hands = (
        (Hand("Left", 0.96, "Victory", 0.91, points),) if status == "tracking" else ()
    )
    return Observation(SESSION, sequence, 5000, "camera", status, hands)


class FramingTests(unittest.TestCase):
    def test_round_trip_and_split_tcp_reads(self) -> None:
        expected = sample()
        self.assertEqual(decode(encode(expected)), expected)
        reader = FrameReader()
        actual = []
        for value in encode(expected):
            actual.extend(reader.feed(bytes([value])))
        self.assertEqual(actual, [expected])
        reader.finish()

    def test_optional_palm_center_round_trips_and_rejects_invalid_depth(self) -> None:
        base = sample()
        hand = replace(base.hands[0], palm_center_meters=Landmark(0.15, -0.1, 0.8))
        expected = replace(base, hands=(hand,))
        self.assertEqual(decode(encode(expected)), expected)
        document = json.loads(encode(expected))
        for value in [-0.8, 6, None, "0.8"]:
            document["hands"][0]["palmCenterMeters"]["z"] = value
            with self.assertRaises(ValueError):
                decode((json.dumps(document) + "\n").encode())

    def test_coalesced_tcp_reads_preserve_order(self) -> None:
        reader = FrameReader()
        frames = reader.feed(encode(sample()) + encode(sample(sequence=1)))
        self.assertEqual([frame.sequence for frame in frames], [0, 1])

    def test_length_limit_and_recovery(self) -> None:
        frame = encode(sample())
        exact = b" " * (MAX_FRAME_BYTES - len(frame)) + frame
        self.assertEqual(decode(exact), sample())
        with self.assertRaises(ValueError):
            decode(b" " + exact)
        reader = FrameReader()
        with self.assertRaises(ValueError):
            reader.feed(b"x" * (MAX_FRAME_BYTES + 1))
        self.assertEqual(reader.feed(frame), [sample()])

    def test_truncated_connection_and_invalid_utf8_fail(self) -> None:
        reader = FrameReader()
        reader.feed(encode(sample())[:-1])
        with self.assertRaises(ValueError):
            reader.finish()
        with self.assertRaises(ValueError):
            decode(b"\xff\n")

    def test_invalid_schema_types_status_and_duplicate_keys(self) -> None:
        original = json.loads(encode(sample()))
        cases = [
            ("schemaVersion", True),
            ("schemaVersion", 2),
            ("sessionId", "invalid"),
            ("sequence", True),
            ("sequence", -1),
            ("capturedAtUnixMs", 1.5),
            ("source", "remote"),
            ("status", "unknown"),
            ("status", "no_hands"),
            ("hands", []),
            ("errorCode", "C:/private/path"),
        ]
        for field, value in cases:
            with self.subTest(field=field, value=value):
                document = {**original, field: value}
                with self.assertRaises(ValueError):
                    decode((json.dumps(document) + "\n").encode())
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            decode(
                encode(sample()).replace(
                    b'{"schemaVersion":1,', b'{"schemaVersion":1,"schemaVersion":1,'
                )
            )

    def test_invalid_hands_and_nonfinite_coordinates_fail(self) -> None:
        for value in [b"NaN", b"Infinity", b"-Infinity", b"1e999"]:
            with self.assertRaises(ValueError):
                decode(b'{"unused":' + value + b"," + encode(sample())[1:])
        for mutate in [
            lambda hand: hand.update(landmarks=[]),
            lambda hand: hand.update(gestureScore=1.1),
            lambda hand: hand.update(handednessScore=True),
            lambda hand: hand.update(gesture="invented"),
            lambda hand: hand["landmarks"][0].update(x=float("nan")),
            lambda hand: hand["landmarks"][0].update(z=float("inf")),
        ]:
            document = json.loads(encode(sample()))
            mutate(document["hands"][0])
            with self.assertRaises(ValueError):
                decode((json.dumps(document) + "\n").encode())
        document = json.loads(encode(sample()))
        document["hands"].append(document["hands"][0])
        with self.assertRaises(ValueError):
            decode((json.dumps(document) + "\n").encode())

    def test_unknown_fields_obey_container_depth_limit(self) -> None:
        document = json.loads(encode(sample()))
        nested = 0
        for _ in range(15):
            nested = {"nested": nested}
        document["unused"] = nested
        self.assertEqual(decode((json.dumps(document) + "\n").encode()), sample())
        document["unused"] = {"nested": nested}
        with self.assertRaises(ValueError):
            decode((json.dumps(document) + "\n").encode())


class FreshnessTests(unittest.TestCase):
    def setUp(self) -> None:
        self.gate = ObservationGate(SESSION)

    def accept(
        self, frame: Observation, *, utc_ms: int = 5000, monotonic_ms: float = 10.0
    ) -> bool:
        return self.gate.accept(frame, utc_ms=utc_ms, monotonic_ms=monotonic_ms)

    def test_monotonic_timeout_clears_input_at_boundary(self) -> None:
        self.assertTrue(self.accept(sample()))
        self.assertIsNotNone(self.gate.current(259.9))
        self.assertIsNone(self.gate.current(260))
        self.assertTrue(self.accept(sample(sequence=1), utc_ms=5000, monotonic_ms=300))
        self.assertIsNotNone(self.gate.current(301))

    def test_invalid_session_old_or_future_timestamp_stops_input(self) -> None:
        cases = [
            replace(sample(sequence=1), session_id="2" * 32),
            replace(sample(sequence=1), captured_at_unix_ms=3999),
            replace(sample(sequence=1), captured_at_unix_ms=5101),
        ]
        for frame in cases:
            self.gate = ObservationGate(SESSION)
            self.accept(sample())
            self.assertFalse(self.accept(frame))
            self.assertIsNone(self.gate.current(11))

    def test_no_hands_and_old_tracking_cannot_reactivate(self) -> None:
        self.assertTrue(self.accept(sample()))
        self.assertTrue(self.accept(sample(sequence=2, status="no_hands")))
        self.assertIsNone(self.gate.current(11))
        self.assertFalse(self.accept(sample(sequence=1)))
        self.assertIsNone(self.gate.current(12))
        self.assertTrue(self.accept(sample(sequence=3)))
        self.assertIsNotNone(self.gate.current(13))

    def test_duplicate_or_synthetic_frames_cannot_refresh_input(self) -> None:
        self.accept(sample())
        self.assertFalse(self.accept(sample(), monotonic_ms=100))
        self.assertIsNone(self.gate.current(101))
        self.assertFalse(self.accept(replace(sample(sequence=1), source="synthetic")))
        diagnostic = ObservationGate(SESSION, allow_synthetic=True)
        self.assertTrue(
            diagnostic.accept(
                replace(sample(), source="synthetic"), utc_ms=5000, monotonic_ms=10
            )
        )

    def test_process_exit_and_error_status_stop(self) -> None:
        self.accept(sample())
        self.gate.clear()
        self.assertIsNone(self.gate.current(11))
        self.accept(sample(sequence=1))
        self.assertTrue(self.accept(sample(sequence=2, status="error")))
        self.assertIsNone(self.gate.current(12))


if __name__ == "__main__":
    unittest.main()
