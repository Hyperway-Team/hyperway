using System;
using System.Collections;
using UnityEngine;

namespace Hyperway.Input
{
    /// <summary>Explicit real-camera process fault/restart diagnostic, not a hand-pose test.</summary>
    public sealed class CameraRecoveryProbe : MonoBehaviour
    {
        [Serializable]
        public sealed class Report
        {
            public bool completed,
                passed,
                processExitObserved;
            public long framesBefore,
                framesAfter;
            public string failure = "";
        }

        public Report Result { get; } = new Report();

        public void Configure(CameraSupervisor camera, Action restart) =>
            StartCoroutine(Run(camera, restart));

        private IEnumerator Run(CameraSupervisor camera, Action restart)
        {
            float deadline = Time.realtimeSinceStartup + 22;
            while (camera.AcceptedFrames < 10 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Result.framesBefore = camera.CurrentSessionFrames;
            if (Result.framesBefore < 10)
            {
                Result.failure = "initial-camera-observations-missing";
                Result.completed = true;
                yield break;
            }
            camera.TerminateOwnedProcessForDiagnostic();
            yield return new WaitForSeconds(0.5f);
            HandObservation observation = camera.Current(out string status);
            Result.processExitObserved = observation == null && status == "camera_process_exited";
            int startsBefore = camera.Starts;
            restart();
            deadline = Time.realtimeSinceStartup + 22;
            while (
                (camera.Starts <= startsBefore || camera.CurrentSessionFrames < 10)
                && Time.realtimeSinceStartup < deadline
            )
                yield return null;
            Result.framesAfter = camera.CurrentSessionFrames;
            Result.passed =
                Result.processExitObserved
                && Result.framesAfter >= 10
                && camera.Starts > startsBefore;
            if (!Result.passed)
                Result.failure = "camera-fault-or-restart-not-proven";
            Result.completed = true;
        }
    }
}
