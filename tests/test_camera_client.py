"""Camera adapter failures release ownership without requiring a real camera in CI."""

from __future__ import annotations

import hashlib
import importlib.util
import math
import socket
import tempfile
import threading
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import MagicMock, patch

from gesture.client import camera_preview, recognized_hands, run
from gesture.protocol import FrameReader, Landmark
from gesture.spatial import palm_center_meters


class CameraClientTests(unittest.TestCase):
    @unittest.skipUnless(
        importlib.util.find_spec("cv2") and importlib.util.find_spec("numpy"),
        "The locked camera environment supplies OpenCV",
    )
    def test_mirrored_preview_fits_sensor_and_uses_only_this_frames_landmarks(self):
        import cv2
        import numpy as np

        for width, height in ((640, 360), (320, 480)):
            with self.subTest(width=width, height=height):
                sensor = np.full((height, width, 3), 38, dtype=np.uint8)
                positions = [(0.19, 0.38), (0.72, 0.81)]
                hands = [[Landmark(x, y, 0)] * 21 for x, y in positions]
                scale = min(192 / width, 144 / height)
                w, h = round(width * scale), round(height * scale)
                for count in (2, 1, 0):
                    raw = camera_preview(cv2, sensor, hands[:count])
                    displayed = np.frombuffer(raw, np.uint8).reshape(144, 192, 3)[::-1]
                    for i, (x, y) in enumerate(positions):
                        col = 191 - ((192 - w) // 2 + round(x * w - 0.5))
                        row = (144 - h) // 2 + round(y * h - 0.5)
                        expected = (255, 237, 193) if i < count else (38, 38, 38)
                        self.assertEqual(tuple(displayed[row, col]), expected)

    def exchange(self, model: Path, *, modules: dict | None = None) -> tuple[int, list]:
        frames = []
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            listener.listen(1)
            listener.settimeout(3)

            def receive() -> None:
                connection, _ = listener.accept()
                with connection:
                    connection.settimeout(3)
                    reader = FrameReader()
                    while data := connection.recv(8192):
                        frames.extend(reader.feed(data))
                    reader.finish()

            worker = threading.Thread(target=receive, daemon=True)
            worker.start()
            with patch.dict("sys.modules", modules or {}):
                code = run(listener.getsockname()[1], "a" * 32, model, 0, 1)
            worker.join(timeout=5)
            self.assertFalse(worker.is_alive())
        return code, frames

    def test_invalid_model_fails_without_starting_camera(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "missing.task"
            code, frames = self.exchange(path)
        self.assertEqual(code, 3)
        self.assertEqual([frame.status for frame in frames], ["starting", "error"])
        self.assertEqual(frames[-1].error_code, "model_missing_or_invalid")

    def test_camera_open_and_read_failures_release_camera_and_recognizer(self) -> None:
        for opens in [False, True]:
            cv2, mediapipe = MagicMock(), MagicMock()
            camera = cv2.VideoCapture.return_value
            camera.isOpened.return_value = opens
            camera.read.return_value = (False, None)
            recognizer = mediapipe.tasks.vision.GestureRecognizer.create_from_options.return_value
            with tempfile.TemporaryDirectory() as directory:
                model = Path(directory) / "fixture.task"
                model.write_bytes(b"test model")
                with patch(
                    "gesture.client.MODEL_SHA256",
                    hashlib.sha256(b"test model").hexdigest(),
                ):
                    code, frames = self.exchange(
                        model, modules={"cv2": cv2, "mediapipe": mediapipe}
                    )
            self.assertEqual(code, 4)
            self.assertEqual(frames[-1].status, "camera_unavailable")
            self.assertEqual(frames[-1].hands, ())
            camera.release.assert_called_once()
            recognizer.close.assert_called_once()

    def test_recognizer_packet_error_survives_close_and_requests_process_restart(
        self,
    ) -> None:
        message = (
            "ConcatenateTensorVectorCalculator failed: "
            "Packet isn't the sole owner of the holder."
        )
        for failure_source in ("recognition", "close", "unrelated"):
            with self.subTest(failure_source=failure_source):
                cv2, mediapipe = MagicMock(), MagicMock()
                camera = cv2.VideoCapture.return_value
                camera.isOpened.return_value = True
                camera.read.return_value = (True, object())
                recognizer = mediapipe.tasks.vision.GestureRecognizer.create_from_options.return_value
                recognizer.close.side_effect = RuntimeError(message)
                if failure_source != "close":
                    recognizer.recognize_for_video.side_effect = RuntimeError(
                        message if failure_source == "recognition" else "Other fault"
                    )

                with tempfile.TemporaryDirectory() as directory:
                    model = Path(directory) / "fixture.task"
                    model.write_bytes(b"test model")
                    with (
                        patch(
                            "gesture.client.MODEL_SHA256",
                            hashlib.sha256(b"test model").hexdigest(),
                        ),
                        patch(
                            "gesture.client.time.monotonic",
                            side_effect=[0, 2 if failure_source == "close" else 0],
                        ),
                    ):
                        code, frames = self.exchange(
                            model, modules={"cv2": cv2, "mediapipe": mediapipe}
                        )
                restartable = failure_source != "unrelated"
                self.assertEqual(code, 6 if restartable else 5)
                self.assertEqual(
                    [frame.status for frame in frames], ["starting", "error"]
                )
                self.assertEqual(
                    frames[-1].error_code,
                    "recognizer_packet_ownership"
                    if restartable
                    else "recognizer_failed",
                )
                camera.release.assert_called_once()
                recognizer.close.assert_called_once()

    def test_camera_depth_recovers_a_rotated_pair_with_smaller_image_gap(self) -> None:
        local = [Landmark(0, 0, 0)] * 21
        local[0] = Landmark(0, 0.05, 0.01)
        local[5] = Landmark(-0.03, 0, 0.003)
        local[13] = Landmark(0.025, 0, -0.008)
        local[17] = Landmark(0.04, 0.012, 0.005)
        focal = 320 / math.tan(math.radians(35))

        def observe(yaw: float) -> tuple[Landmark, Landmark, float]:
            angle = math.radians(yaw)
            dx, dz = 0.2 * math.cos(angle), 0.2 * math.sin(angle)
            world = []
            image = []
            centers = [Landmark(-dx, 0.03, 0.8 - dz), Landmark(dx, 0.03, 0.8 + dz)]
            for center in centers:
                # The local palm points move with the body and keep their 3D shape.
                shape = [
                    Landmark(
                        p.x * math.cos(angle) - p.z * math.sin(angle),
                        p.y,
                        p.x * math.sin(angle) + p.z * math.cos(angle),
                    )
                    for p in local
                ]
                world.append(shape)
                image.append(
                    [
                        Landmark(
                            0.5 + focal * (p.x + center.x) / (p.z + center.z) / 640,
                            0.5 + focal * (p.y + center.y) / (p.z + center.z) / 480,
                            0,
                        )
                        for p in shape
                    ]
                )
            result = SimpleNamespace(
                hand_landmarks=image,
                hand_world_landmarks=world,
                handedness=[
                    [SimpleNamespace(category_name=side, score=0.95)]
                    for side in ("Left", "Right")
                ],
                gestures=[[SimpleNamespace(category_name="Open_Palm", score=0.95)]] * 2,
            )
            left, right = [
                h.palm_center_meters for h in recognized_hands(result, 640, 480)
            ]
            self.assertIsNotNone(left)
            self.assertIsNotNone(right)
            return left, right, abs(image[0][9].x - image[1][9].x)

        _, _, straight_image_gap = observe(0)
        left, right, turned_image_gap = observe(60)
        self.assertLess(turned_image_gap, straight_image_gap * 0.6)
        self.assertAlmostEqual(math.hypot(right.x - left.x, right.z - left.z), 0.4)
        self.assertAlmostEqual(
            math.degrees(math.atan2(right.z - left.z, right.x - left.x)), 60
        )

    def test_camera_depth_omits_unusable_palm_fit(self) -> None:
        image = [Landmark(0.5, 0.5, 0.0)] * 21
        world = [Landmark(0.0, 0.0, 0.0)] * 21
        self.assertIsNone(palm_center_meters(image, world, 640, 480))

    def test_duplicate_handedness_preserves_best_actual_score_and_unknown_category(
        self,
    ) -> None:
        point = SimpleNamespace(x=0.2, y=0.3, z=-0.01)
        result = SimpleNamespace(
            hand_landmarks=[[point] * 21, [point] * 21],
            handedness=[
                [SimpleNamespace(category_name="Right", score=0.6)],
                [SimpleNamespace(category_name="Right", score=0.95)],
            ],
            gestures=[
                [SimpleNamespace(category_name="Victory", score=0.9)],
                [SimpleNamespace(category_name="unrecognized", score=0.3)],
            ],
        )
        hands = recognized_hands(result)
        self.assertEqual(len(hands), 1)
        self.assertEqual(hands[0].handedness_score, 0.95)
        self.assertEqual(hands[0].gesture, "Unknown")
        self.assertEqual(hands[0].gesture_score, 0.3)


if __name__ == "__main__":
    unittest.main()
