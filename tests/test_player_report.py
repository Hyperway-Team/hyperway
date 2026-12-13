"""A successful process exit alone must not turn incomplete Player evidence green."""

from __future__ import annotations

import copy
import unittest

from scripts.player_smoke import REQUIRED_STEPS, assess


class PlayerEvidenceTests(unittest.TestCase):
    def report(self) -> dict:
        return {
            "runtimeProbe": {
                "source": "synthetic",
                "completed": True,
                "passed": True,
                "steps": sorted(REQUIRED_STEPS),
                "portalRenderFrames": 20,
                "cyclesRequested": 1,
                "cyclesCompleted": 1,
                "traversals": 5,
            },
            "cameraCleanupFailure": False,
            "receiverFailure": "",
        }

    def test_complete_synthetic_evidence_is_accepted(self) -> None:
        self.assertEqual(assess(self.report(), 0, True), [])

    def test_success_exit_cannot_hide_missing_or_failed_cases(self) -> None:
        original = self.report()
        for field, value in [
            ("steps", []),
            ("steps", [{}]),
            ("completed", False),
            ("passed", False),
            ("source", "camera"),
            ("portalRenderFrames", 0),
        ]:
            with self.subTest(field=field):
                report = copy.deepcopy(original)
                report["runtimeProbe"][field] = value
                self.assertTrue(assess(report, 0, True))
        self.assertTrue(assess({}, 0, True))
        self.assertTrue(assess(None, 0, True))

    def test_cleanup_failure_nonzero_exit_and_missing_screenshot_are_rejected(
        self,
    ) -> None:
        report = self.report()
        report["cameraCleanupFailure"] = True
        self.assertIn("process_cleanup_or_receive_failure", assess(report, 0, True))
        self.assertIn("player_exit_nonzero", assess(self.report(), 1, True))
        self.assertIn("screenshot_missing", assess(self.report(), 0, False))

    def test_incomplete_cycles_camera_and_resource_growth_fail_even_after_exit_zero(
        self,
    ) -> None:
        report = self.report()
        self.assertIn("incomplete_cycles", assess(report, 0, True, cycles=2))
        self.assertIn(
            "camera_observations_missing", assess(report, 0, True, camera=True)
        )
        report["runtimeProbe"].update(
            cyclesRequested=2, cyclesCompleted=2, traversals=10
        )
        report["metrics"] = {"steadyFrames": 60, "peakWorkingSetBytes": 1024}
        for suffix in ("Objects", "Materials", "Cameras", "RenderTextures"):
            report["metrics"]["first" + suffix] = 10
            report["metrics"]["final" + suffix] = 10
        self.assertEqual(assess(report, 0, True, cycles=2), [])
        report["metrics"]["finalCameras"] = 20
        self.assertIn("resource_growth_Cameras", assess(report, 0, True, cycles=2))


if __name__ == "__main__":
    unittest.main()
