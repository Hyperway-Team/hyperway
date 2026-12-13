"""Do not accept missing camera/restart evidence just because the Player exited normally."""

import copy
import unittest

from scripts.camera_player_smoke import assess


class CameraPlayerEvidenceTests(unittest.TestCase):
    def report(self) -> dict:
        return {
            "cameraProbe": {
                "completed": True,
                "passed": True,
                "processExitObserved": True,
                "framesBefore": 10,
                "framesAfter": 10,
            },
            "cameraStarts": 2,
            "cameraCleanupFailure": False,
            "receiverFailure": "",
        }

    def test_complete_evidence_and_zero_exit(self) -> None:
        self.assertEqual(assess(self.report(), 0), [])
        self.assertTrue(assess(self.report(), 1))

    def test_missing_fault_frames_and_restart_are_rejected(self) -> None:
        for key, value in (
            ("completed", False),
            ("processExitObserved", False),
            ("framesBefore", 0),
            ("framesAfter", True),
        ):
            report = copy.deepcopy(self.report())
            report["cameraProbe"][key] = value
            self.assertTrue(assess(report, 0))
        report = self.report()
        report["cameraStarts"] = 1
        self.assertTrue(assess(report, 0))
        self.assertTrue(assess(None, 0))
        self.assertTrue(assess({}, 0))

    def test_cleanup_failure_is_rejected(self) -> None:
        report = self.report()
        report["cameraCleanupFailure"] = True
        self.assertTrue(assess(report, 0))
