using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hyperway.Input;
using UnityEngine;

namespace Hyperway.World
{
    /// <summary>Drives the same motor and grab intent as the Player's input adapters.</summary>
    public sealed class M0RouteProbe : MonoBehaviour
    {
        [Serializable]
        public sealed class Report
        {
            public string input = "synthetic-operation-intent";
            public bool completed;
            public bool passed;
            public string failure = "";
            public string[] crossings;
            public string cartridgeId;
            public Vector3 scale;
            public float mass;
            public int previewFrames;
            public bool landed;
            public bool released;
            public float floorHeight;
            public float liftedHeight;
            public float pickupDistance;
            public bool repicked;
            public ExplorationWalk.Evidence exploration;
        }

        public Report Result { get; } = new Report();
        private readonly List<string> _crossings = new List<string>();

        public void Begin(M0Corridor route, string screenshot)
        {
            route.Network.Traversed += RecordStationCrossing;
            StartCoroutine(Run(route, screenshot));
        }

        private void RecordStationCrossing(PortalEndpoint entrance) => _crossings.Add(entrance.Id);

        private IEnumerator Run(M0Corridor route, string screenshot)
        {
            yield return new WaitForFixedUpdate();
            RuntimeWorld world = route.World;
            Rigidbody actor = world.Explorer;
            ObjectBinding sample = world.Objects.Single();
            Vector3 scale = sample.Body.transform.lossyScale;
            Result.cartridgeId = sample.Id;
            Result.scale = scale;
            Result.mass = sample.Body.mass;
            Capture(screenshot, 1);
            route.Carry.RequestHold(true);
            if (world.HeldBody != sample.Body)
            {
                Finish("cartridge not grabbable from spawn");
                yield break;
            }

            var steps = new[]
            {
                route.SharedFace,
                route.StationEntrance,
                route.StationEntrance.Target,
                route.SharedFace.Target,
            };
            for (int i = 0; i < steps.Length; i++)
            {
                PortalEndpoint step = steps[i];
                Vector2 move = i < 2 ? Vector2.up : Vector2.down;
                route.Motor.Read(new OperationIntent(move, Vector2.zero, hold: true), 0);
                float deadline = Time.realtimeSinceStartup + 15;
                while (
                    !world.Session.CurrentNode.Equals(step.Target.Node)
                    && Time.realtimeSinceStartup < deadline
                )
                    yield return new WaitForFixedUpdate();

                if (
                    !world.Session.CurrentNode.Equals(step.Target.Node)
                    || world.HeldBody != sample.Body
                    || !world.Session.Object(sample.Id).Node.Equals(step.Target.Node)
                    || sample.Body.transform.lossyScale != scale
                    || Vector3.Dot(actor.rotation * Vector3.up, Vector3.up) < 0.999f
                    || world.BlockedTransfers > 0
                )
                {
                    route.Motor.ClearIntent();
                    Finish($"transfer {step.Id}: {world.Feedback}");
                    yield break;
                }
                if (i == 1 || i == 3)
                    yield return new WaitForSeconds(0.55f);
                route.Motor.ClearIntent();
                if (i == 0)
                {
                    yield return new WaitForSeconds(0.5f);
                    var view = route.StationEntrance.Frame.GetComponentInChildren<PortalView>();
                    Result.previewFrames = view == null ? 0 : view.RenderedFrames;
                    Capture(screenshot, 2);
                }
                if (i == 1)
                {
                    yield return new WaitForSeconds(0.5f);
                    Result.landed =
                        Mathf.Abs(actor.position.y - 0.9f) < 0.04f
                        && actor.rotation * Vector3.forward == Vector3.back
                        && WorldPlacement.Support(actor.position, Vector3.up, 1f)
                        && Mathf.Abs(sample.Gravity.CurrentAcceleration.y + 9.81f) < 0.001f;
                    Capture(screenshot, 3);
                    yield return PickUpFromFloor(route, sample.Body);
                    if (!Result.repicked)
                    {
                        Finish("The same station cartridge did not settle and lift.");
                        yield break;
                    }
                }
            }
            Capture(screenshot, 4);
            route.Carry.RequestHold(false);
            Result.released =
                world.HeldBody == null
                && !sample.Body.isKinematic
                && world.Session.Object(sample.Id).Node.Equals(M0Corridor.Origin);
            route.Network.Traversed -= RecordStationCrossing;
            if (
                Result.previewFrames <= 0
                || !Result.landed
                || !Result.released
                || _crossings.Count != 4
            )
            {
                Finish("missing entrance render, landing, station round trip or release evidence");
                yield break;
            }

            // Begin the independent all-cell journey at the same normal spawn as a user reset.
            world.ResetExperiments();
            route.Motor.ResetLook();
            route.Carry.RequestHold(false);
            yield return new WaitForSeconds(0.16f);
            var walk = new ExplorationWalk(route);
            Result.exploration = walk.Result;
            yield return walk.RoundTrip(cellCount => Capture(screenshot, 4 + cellCount));
            Finish(walk.Result.failure);
        }

        private IEnumerator PickUpFromFloor(M0Corridor route, Rigidbody item)
        {
            route.Carry.RequestHold(false);
            yield return new WaitForSeconds(1.3f);
            Result.floorHeight = item.position.y;
            Vector3 offset = item.worldCenterOfMass - route.View.transform.position;
            Result.pickupDistance = offset.magnitude;
            // Aim using ordinary pointer displacement, including the active comfort/sensitivity settings.
            for (int tick = 0; tick < 80; tick++)
            {
                Vector3 sight = route.View.transform.forward;
                if (Vector3.Angle(sight, offset) < 1f)
                    break;
                float yaw = Vector3.SignedAngle(
                    Vector3.ProjectOnPlane(sight, Vector3.up),
                    Vector3.ProjectOnPlane(offset, Vector3.up),
                    Vector3.up
                );
                float pitch =
                    (Mathf.Asin(offset.normalized.y) - Mathf.Asin(sight.y)) * Mathf.Rad2Deg;
                route.Motor.Read(
                    default,
                    Time.fixedDeltaTime,
                    Vector2.ClampMagnitude(new Vector2(yaw, pitch), 3f)
                );
                yield return new WaitForFixedUpdate();
            }
            route.Carry.RequestHold(false, previewTarget: true);
            if (!route.Carry.CanGrabTarget)
                yield break;
            route.Carry.RequestHold(true);
            route.Motor.ResetLook();
            yield return new WaitForSeconds(0.75f);
            Result.liftedHeight = item.position.y;
            Result.repicked =
                route.World.HeldBody == item
                && Result.floorHeight < 0.35f
                && Result.floorHeight > 0.02f
                && Result.liftedHeight > Result.floorHeight + 0.55f;
        }

        private static void Capture(string path, int step)
        {
            if (string.IsNullOrEmpty(path))
                return;
            string directory = Path.GetDirectoryName(path) ?? "";
            string name = Path.GetFileNameWithoutExtension(path);
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, $"{name}-{step}.png"));
        }

        private void Finish(string failure)
        {
            Result.crossings = _crossings.ToArray();
            Result.failure = failure;
            Result.passed = failure == "";
            Result.completed = true;
        }
    }
}
