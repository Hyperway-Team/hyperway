#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hyperway.Geometry;
using Hyperway.Input;
using Hyperway.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Hyperway.Tests
{
    public class InteriorJourneyTests
    {
        private GameObject _root;
        private M0Corridor _route;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            foreach (M0Sandbox existing in UnityEngine.Object.FindObjectsOfType<M0Sandbox>())
                UnityEngine.Object.Destroy(existing.gameObject);
            yield return null;
            _root = new GameObject("Interior journey test");
            var assets = _root.AddComponent<InteriorAssets>();
            GameObject Load(string name) =>
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/External/Interior/" + name + ".glb"
                );
            assets.Bedroom = Load("origin-bedroom");
            if (assets.Bedroom == null)
                Assert.Ignore(
                    "Restore the accepted origin bedroom and scene exports to run the interior integration tests."
                );
            assets.EpochWorlds = HistoryJunction
                .Places.SelectMany(place =>
                    Enumerable
                        .Range(0, DestinationHistory.StageCount)
                        .Select(age =>
                            AssetDatabase.LoadAssetAtPath<GameObject>(
                                $"Assets/External/Interior/world-{place}-{DestinationHistory.AssetSuffix(age)}.prefab"
                            )
                        )
                )
                .ToArray();
            Assert.That(
                assets.EpochWorlds,
                Has.None.Null,
                "Bake the complete destinations with WindowsInterior"
            );
            assets.Gate = Load("yongdingmen-modern");
            assets.GateGuardians = Load("yongdingmen-modern-guardians");
            assets.Court = Load("tide-court");
            assets.Stages = new[]
            {
                "yongdingmen-before-demolition",
                "yongdingmen-tower-absent",
                "station-construction",
                "station-retired",
                "ruin-intact",
                "ruin-eroded",
                "station-operational",
            }
                .Select(Load)
                .ToArray();
            var meshes = HistoryJunction
                .Places.Select(place => place + "-fabric")
                .Concat(HistoryJunction.Fabric.Select(id => id + "-distant"))
                .Concat(HistoryJunction.Places.Select(place => place + "-far-fabric"));
            assets.Walls = meshes
                .Select(name =>
                    AssetDatabase.LoadAssetAtPath<Mesh>(
                        "Assets/External/Interior/" + name + ".asset"
                    )
                )
                .ToArray();
            var names = new[]
            {
                "yongdingmen.original.pavilion-bay-4",
                "station.service.platform-rails",
                "ruin.tide-court.west-fin",
            };
            assets.Frontages = names
                .Select(name =>
                    AssetDatabase.LoadAssetAtPath<Mesh>(
                        "Assets/External/Interior/" + name + "-native-front.asset"
                    )
                )
                .ToArray();
            assets.Reveals = HistoryJunction
                .Places.Select(id =>
                    AssetDatabase.LoadAssetAtPath<Mesh>(
                        "Assets/External/Interior/" + id + "-reveal.asset"
                    )
                )
                .ToArray();
            _route = _root.AddComponent<M0Corridor>();
            _route.ConfigureInterior(
                assets,
                AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath),
                false
            );
            yield return new WaitForFixedUpdate();
        }

        [UnityTest]
        public IEnumerator EmptyHandsStayFixedWhileMovingInZeroGravity()
        {
            var world = _route.World;
            Assert.True(world.EnterAt(M0Corridor.Origin, Vector3.zero, Quaternion.identity, false));
            Assert.That(
                world.GravityAt(world.Session.CurrentNode, world.Explorer.position),
                Is.EqualTo(Vector3.zero)
            );
            yield return null;
            yield return null;

            Transform gloves = _route.View.transform.Find("Explorer's gloves");
            Transform left = gloves.Find("LeftGlove");
            Transform right = gloves.Find("RightGlove");
            Vector3 leftPosition = left.localPosition;
            Vector3 rightPosition = right.localPosition;
            Quaternion leftRotation = left.localRotation;
            Quaternion rightRotation = right.localRotation;

            foreach (var move in new[] { Vector3.forward, Vector3.right, Vector3.up })
            {
                Vector3 from = world.Explorer.position;
                _route.Motor.Read(
                    new OperationIntent(new Vector2(move.x, move.z), Vector2.zero),
                    .02f
                );
                _route.Motor.Lift = move.y;
                for (int tick = 0; tick < 10; tick++)
                    yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(Vector3.Distance(world.Explorer.position, from), Is.GreaterThan(.25f));
                Assert.That(
                    Vector3.Distance(left.localPosition, leftPosition),
                    Is.LessThan(.00001f)
                );
                Assert.That(
                    Vector3.Distance(right.localPosition, rightPosition),
                    Is.LessThan(.00001f)
                );
                Assert.That(Quaternion.Angle(left.localRotation, leftRotation), Is.LessThan(.01f));
                Assert.That(
                    Quaternion.Angle(right.localRotation, rightRotation),
                    Is.LessThan(.01f)
                );
            }
            _route.Motor.ClearIntent();
        }

        [UnityTest]
        public IEnumerator RevisitAllocatesSpeedByDistanceWithinTheSameTraversalTime()
        {
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var world = _route.World;
            NodeSpace room = _route.Journey.Room;
            var from = new Vector3(.38f, .925f, 3.45f);
            float shortWalk = 0f;
            foreach (float z in new[] { 2.40f, .70f })
            {
                Assert.True(
                    world.EnterAt(
                        room.Id,
                        room.Frame.TransformPoint(from),
                        Quaternion.Euler(0, 180, 0),
                        true
                    )
                );
                yield return new WaitForFixedUpdate();
                var to = new Vector3(from.x, from.y, z);
                float duration = RevisitNavigator.TraversalSeconds;
                double started = Time.unscaledTimeAsDouble;
                navigator.Navigate(new RevisitPoint(room.Id, to, DateTimeOffset.UtcNow));
                yield return new WaitForSecondsRealtime(duration * .5f);
                Vector3 midpoint = room.Frame.InverseTransformPoint(world.Explorer.position);
                float travel = from.z - midpoint.z;
                Assert.That(midpoint.z, Is.InRange(z + .22f, from.z - .12f));
                if (shortWalk == 0f)
                    shortWalk = travel;
                else
                    Assert.That(travel, Is.GreaterThan(shortWalk * 1.8f));
                while (navigator.Active && Time.unscaledTimeAsDouble < started + duration + 2)
                    yield return null;
                Assert.That(navigator.Arrived, Is.True, navigator.Status);
                Assert.That(
                    Time.unscaledTimeAsDouble - started,
                    Is.InRange(duration - .10, duration + .65)
                );
                Assert.That(
                    Vector3.Distance(room.Frame.InverseTransformPoint(world.Explorer.position), to),
                    Is.LessThan(.27f)
                );
            }
        }

        [UnityTest]
        public IEnumerator EveryTidalCourtArrivalCanWalkForwardAlongTheShore()
        {
            var world = _route.World;
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                NodeId id = DestinationHistory.Id(2, age);
                var frame = world.Node(id).Frame;
                world.Explorer.velocity = Vector3.zero;
                Assert.True(
                    world.EnterAt(
                        id,
                        frame.TransformPoint(DestinationHistory.Landing(2)),
                        DestinationHistory.LandingFacing(2),
                        true
                    ),
                    world.Feedback
                );
                for (int tick = 0; tick < 12; tick++)
                    yield return new WaitForFixedUpdate();
                Vector3 start = frame.InverseTransformPoint(world.Explorer.position);
                Assert.That(start.y, Is.InRange(.65f, 1.35f), id.ToString());
                _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), .02f);
                for (int tick = 0; tick < 18; tick++)
                    yield return new WaitForFixedUpdate();
                _route.Motor.ClearIntent();
                Vector3 end = frame.InverseTransformPoint(world.Explorer.position);
                Assert.That(end.z, Is.LessThan(start.z - .55f), $"{id}: {start} → {end}");
            }
        }

        [UnityTest]
        public IEnumerator TidalCourtRevisitFollowsTheShoreFromItsNewArrival(
            [Values(0, 1, 2, 3, 4, 5)] int age
        )
        {
            using var profile = new ExplorationProfile();
            var world = _route.World;
            var gameplay = new ExplorationTasks(_route, profile);
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            NodeId id = DestinationHistory.Id(2, age);
            var frame = world.Node(id).Frame;
            Assert.True(
                world.EnterAt(
                    id,
                    frame.TransformPoint(DestinationHistory.Landing(2)),
                    DestinationHistory.LandingFacing(2),
                    true
                ),
                world.Feedback
            );
            yield return new WaitForFixedUpdate();
            var task = ExplorationTaskCatalog.All[2 * DestinationHistory.StageCount + age];
            gameplay.Observe(0);
            Vector3 goal = frame.InverseTransformPoint(
                gameplay.Hint(task, 1).Value + Vector3.up * .925f
            );
            navigator.Navigate(new RevisitPoint(id, goal, DateTimeOffset.UtcNow));
            float until = Time.realtimeSinceStartup + 24;
            while (navigator.Active && Time.realtimeSinceStartup < until)
            {
                yield return new WaitForFixedUpdate();
                gameplay.Observe(Time.fixedDeltaTime);
            }
            Assert.That(
                navigator.Arrived,
                Is.True,
                $"{id}: {frame.InverseTransformPoint(world.Explorer.position)} {navigator.Status}"
            );
            Assert.That(profile.CompletedTask(task.JourneyId), Is.True, id.ToString());
        }

        [Test]
        public void EachEpochHasARealFloorTaskItemAndObservationAndMovementLocations()
        {
            using var profile = new ExplorationProfile();
            var gameplay = new ExplorationTasks(_route, profile);
            var world = _route.World;
            var missing = new List<string>();
            Assert.That(ExplorationTaskCatalog.All.Count, Is.EqualTo(18));
            foreach (var entry in ExplorationTaskCatalog.All)
            {
                var node = world.Node(entry.Node);
                int site = Array.IndexOf(HistoryJunction.Places, entry.Node.Place);
                Assert.True(
                    world.EnterAt(
                        entry.Node,
                        node.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.identity,
                        true
                    ),
                    node.Label
                );
                gameplay.Observe(0);
                for (int activity = 0; activity < 3; activity++)
                    if (!gameplay.Hint(entry, activity).HasValue)
                        missing.Add(node.Label + " — " + activity);
            }
            Assert.IsEmpty(missing, string.Join("\n", missing));
        }

        [UnityTest]
        [Timeout(600_000)] // All 18 timed routes outlast the test runner's three-minute default.
        public IEnumerator EveryObservationIsVisibleFromItsReachableLookoutWithoutOpeningTheHandbook()
        {
            using var profile = new ExplorationProfile();
            var gameplay = new ExplorationTasks(_route, profile);
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var failures = new List<string>();
            foreach (var entry in ExplorationTaskCatalog.All)
            {
                NodeSpace node = world.Node(entry.Node);
                int site = Array.IndexOf(HistoryJunction.Places, entry.Node.Place);
                Assert.True(
                    world.EnterAt(
                        entry.Node,
                        node.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.identity,
                        true
                    ),
                    node.Label
                );
                gameplay.Observe(0);
                Vector3? floor = gameplay.Hint(entry, 0);
                Assert.That(floor.HasValue, Is.True, node.Label);
                var lookout = node.Frame.InverseTransformPoint(floor.Value) + Vector3.up * .93f;
                navigator.Navigate(new RevisitPoint(entry.Node, lookout, DateTimeOffset.UtcNow));
                float walkDistance = Vector3.Distance(
                    world.Explorer.position,
                    node.Frame.TransformPoint(lookout)
                );
                float deadline = Time.realtimeSinceStartup + 25 + walkDistance / 2.5f;
                while (navigator.Active && Time.realtimeSinceStartup < deadline)
                {
                    gameplay.Observe(Time.deltaTime);
                    yield return null;
                }
                if (navigator.Active)
                    navigator.Cancel();
                if (!navigator.Arrived)
                    failures.Add(node.Label + " — 路线：" + navigator.Status);
                gameplay.Observe(Time.fixedDeltaTime);
                bool seen = entry.IsTowerComparison
                    ? profile.TaskCheckpoint(
                        ExplorationTaskCatalog.ComparisonCheckpoint(entry.Node)
                    )
                    : profile.CompletedTask(entry.ObservationId);
                if (!seen)
                    failures.Add(
                        node.Label
                            + " at "
                            + node.Frame.InverseTransformPoint(world.Explorer.position)
                    );
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
            Assert.That(profile.CompletedTask(ExplorationTaskCatalog.TowerComparison), Is.True);
        }

        [UnityTest]
        public IEnumerator AllEpochsOfferObservationMovementAndCartridgeCluesOnSite()
        {
            using var profile = new ExplorationProfile();
            var gameplay = new ExplorationTasks(_route, profile);
            var world = _route.World;
            float now = 0;
            var failures = new List<string>();
            foreach (var entry in ExplorationTaskCatalog.All)
            {
                var node = world.Node(entry.Node);
                int site = Array.IndexOf(HistoryJunction.Places, entry.Node.Place);
                Assert.True(
                    world.EnterAt(
                        entry.Node,
                        node.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.identity,
                        true
                    ),
                    node.Label
                );
                gameplay.Observe(0);
                var seen = new HashSet<string>();
                for (int activity = 0; activity < 3; activity++)
                {
                    Vector3 hint = gameplay.Hint(entry, activity).Value;
                    Vector3 point =
                        activity == 2
                            ? hint + new Vector3(-.75f, .65f, 0)
                            : hint + Vector3.up * .93f;
                    if (!world.EnterAt(entry.Node, point, Quaternion.identity, false))
                        continue;
                    yield return new WaitForFixedUpdate();
                    gameplay.Observe(Time.fixedDeltaTime);
                    for (int check = 0; check < 3; check++)
                    {
                        now += 3;
                        string clue = gameplay.NearbyClue(now);
                        if (!string.IsNullOrEmpty(clue))
                            seen.Add(clue);
                    }
                }
                if (seen.Count != 3)
                    failures.Add(node.Id + ": " + string.Join(" / ", seen));
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void ComparisonRewardsAbsenceFirstAndReturningDoesNotAwardAgain()
        {
            using var profile = new ExplorationProfile();
            var gameplay = new ExplorationTasks(_route, profile);
            var world = _route.World;
            void VisitLookout(NodeId id)
            {
                NodeSpace node = world.Node(id);
                Assert.True(
                    world.EnterAt(
                        id,
                        node.Frame.TransformPoint(DestinationHistory.Landing(0)),
                        Quaternion.identity,
                        true
                    ),
                    world.Feedback
                );
                gameplay.Observe(0);
                Assert.True(ExplorationTaskCatalog.TryGet(id, out var entry));
                Vector3 goal = gameplay.Hint(entry, 0).Value + Vector3.up * .93f;
                Assert.True(world.EnterAt(id, goal, Quaternion.identity, false), world.Feedback);
                gameplay.Observe(0);
            }
            VisitLookout(ExplorationTaskCatalog.TowerAbsent);
            Assert.False(profile.CompletedTask(ExplorationTaskCatalog.TowerComparison));
            VisitLookout(ExplorationTaskCatalog.TowerPresent);
            VisitLookout(ExplorationTaskCatalog.TowerAbsent);
            Assert.True(profile.CompletedTask(ExplorationTaskCatalog.TowerComparison));
            Assert.That(
                profile.Experience,
                Is.EqualTo(ExplorationTaskCatalog.ComparisonExperience)
            );
        }

        [UnityTest]
        public IEnumerator RevisitWalksOutOfBedroomThroughTheBookshelfAndEntersAnEra()
        {
            ConfigureShapedCorridor();
            yield return null;
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            NodeId era = DestinationHistory.Id(0, 2);
            navigator.Navigate(
                new RevisitPoint(era, DestinationHistory.Landing(0), DateTimeOffset.UtcNow)
            );
            bool traversed = false;
            _route.Network.Traversed += door => traversed |= door.Id == "bookshelf-out";
            float limit = Time.realtimeSinceStartup + 60;
            while (navigator.Active && Time.realtimeSinceStartup < limit)
                yield return null;
            Assert.That(traversed, Is.True, navigator.Status);
            Assert.That(world.Session.CurrentNode, Is.EqualTo(era), navigator.Status);
            Assert.That(navigator.Arrived, Is.True, navigator.Status);
        }

        [UnityTest]
        public IEnumerator TaskCartridgeCrossesAnEraAndCanBeReturnedToItsOriginalSupport()
        {
            using var profile = new ExplorationProfile();
            var world = _route.World;
            var gameplay = new ExplorationTasks(_route, profile);
            NodeId origin = DestinationHistory.Id(0, 2);
            NodeId otherEra = DestinationHistory.Id(0, 1);
            var frame = world.Node(origin).Frame;
            Assert.True(
                world.EnterAt(
                    origin,
                    frame.TransformPoint(DestinationHistory.Landing(0)),
                    Quaternion.LookRotation(Vector3.back),
                    true
                ),
                world.Feedback
            );
            gameplay.Observe(0);
            Assert.True(ExplorationTaskCatalog.TryGet(origin, out var entry));
            var cartridge = world.Objects.First(item => item.Id == entry.ObjectId);
            Vector3 home = cartridge.Body.position;
            Assert.True(world.Grab(entry.ObjectId));
            Assert.True(world.ShiftStage(-1), world.Feedback);
            Assert.That(world.Session.CurrentNode, Is.EqualTo(otherEra));
            Assert.That(world.Session.Object(entry.ObjectId).Node, Is.EqualTo(otherEra));
            Assert.That(world.HeldBody, Is.SameAs(cartridge.Body));
            Assert.True(gameplay.RestoreObject(entry));
            Assert.That(world.HeldBody, Is.Null);
            Assert.That(world.Session.Object(entry.ObjectId).Node, Is.EqualTo(origin));
            Assert.That(cartridge.Body.position, Is.EqualTo(home));

            Assert.True(world.ShiftStage(1), world.Feedback);
            Assert.True(world.Grab(entry.ObjectId));
            Vector3 target = gameplay.Hint(entry, 2).Value;
            world.Release();
            cartridge.Body.position = target + Vector3.up * .45f;
            cartridge.Body.velocity = Vector3.zero;
            UnityEngine.Physics.SyncTransforms();
            for (int i = 0; i < 100 && !profile.CompletedTask(entry.ExperimentId); i++)
            {
                yield return new WaitForFixedUpdate();
                gameplay.Observe(Time.fixedDeltaTime);
            }
            Assert.True(
                profile.CompletedTask(entry.ExperimentId),
                $"Cartridge at {cartridge.Body.position}, target {target}."
            );
            int experience = profile.Experience;
            Assert.True(gameplay.RestoreObject(entry));
            gameplay.Observe(Time.fixedDeltaTime);
            Assert.That(profile.Experience, Is.EqualTo(experience));
        }

        [UnityTest]
        public IEnumerator RevisitCancelsThroughTheSameControllerAndFindsSupportedGroundInEra()
        {
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            NodeId era = DestinationHistory.Id(0, 2);
            var space = world.Node(era);
            Vector3 local = DestinationHistory.Landing(0);
            Assert.True(
                world.EnterAt(
                    era,
                    space.Frame.TransformPoint(local),
                    Quaternion.LookRotation(Vector3.back),
                    true
                ),
                world.Feedback
            );

            navigator.Navigate(
                new RevisitPoint(era, local + Vector3.forward * 10, DateTimeOffset.UtcNow)
            );
            yield return null;
            navigator.Cancel();
            Assert.False(navigator.Active);
            Assert.False(navigator.Arrived);

            var unsupported = new Vector3(0, 5, 8);
            navigator.Navigate(new RevisitPoint(era, unsupported, DateTimeOffset.UtcNow));
            float limit = Time.realtimeSinceStartup + RevisitNavigator.TraversalSeconds + 2;
            while (navigator.Active && Time.realtimeSinceStartup < limit)
                yield return null;
            Assert.That(world.Session.CurrentNode, Is.EqualTo(era));
            Assert.That(navigator.Arrived, Is.True, navigator.Status);
            Assert.That(navigator.Status, Does.Contain("安全处"));
            Assert.That(WorldPlacement.Support(world.Explorer.position, Vector3.up, 1.2f), Is.True);
        }

        [UnityTest]
        public IEnumerator RevisitFindsTheReachableEdgeOfAnObstructionWiderThanTheOldSearch()
        {
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var era = DestinationHistory.Id(0, 2);
            var frame = world.Node(era).Frame;
            var recorded = new Vector3(0, .93f, 7);
            Assert.True(
                world.EnterAt(
                    era,
                    frame.TransformPoint(new Vector3(0, .93f, 14)),
                    Quaternion.identity,
                    true
                ),
                world.Feedback
            );
            var obstruction = new GameObject("Revisit obstruction");
            obstruction.transform.SetParent(frame, false);
            obstruction.transform.localPosition = recorded + Vector3.up;
            obstruction.AddComponent<BoxCollider>().size = new Vector3(10, 4, 10);
            UnityEngine.Physics.SyncTransforms();

            navigator.Navigate(new RevisitPoint(era, recorded, DateTimeOffset.UtcNow));
            float limit = Time.realtimeSinceStartup + RevisitNavigator.TraversalSeconds + 2;
            while (navigator.Active && Time.realtimeSinceStartup < limit)
                yield return null;

            Assert.That(world.Session.CurrentNode, Is.EqualTo(era));
            Assert.That(
                navigator.Arrived,
                Is.True,
                navigator.Status
                    + " at "
                    + frame.InverseTransformPoint(world.Explorer.position).ToString("F3")
            );
            Assert.That(navigator.Status, Does.Contain("安全处"));
            Vector3 stop = frame.InverseTransformPoint(world.Explorer.position);
            Assert.That(
                Vector3.Distance(stop, recorded),
                Is.InRange(5.25f, 5.65f),
                stop.ToString()
            );
            Assert.That(WorldPlacement.Support(world.Explorer.position, Vector3.up, 1.2f), Is.True);
        }

        [UnityTest]
        public IEnumerator RevisitUsesTheEntranceWhenTheChangeOfEraDisconnectsTwoFloors()
        {
            ConfigureShapedCorridor();
            yield return null;
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var stripout = DestinationHistory.Id(1, 4);
            var retired = DestinationHistory.Id(1, 5);
            Vector3 nearServicePlatform = new Vector3(-11.992f, 1.41f, -8.657f);
            Vector3 mainWalkway = new Vector3(0, .93f, 7.1f);
            navigator.Navigate(
                new RevisitPoint(stripout, nearServicePlatform, DateTimeOffset.UtcNow)
            );
            float limit = Time.realtimeSinceStartup + 85f;
            while (navigator.Active && Time.realtimeSinceStartup < limit)
                yield return null;
            Assert.That(navigator.Arrived, Is.True, navigator.Status);
            Assert.That(world.Session.CurrentNode, Is.EqualTo(stripout));
            Assert.That(
                Vector3.Distance(navigator.RecordPosition().LocalPosition, nearServicePlatform),
                Is.LessThan(.4f)
            );

            var visited = new List<NodeId>();
            world.Changed += () => visited.Add(world.Session.CurrentNode);
            navigator.Navigate(new RevisitPoint(retired, mainWalkway, DateTimeOffset.UtcNow));
            limit = Time.realtimeSinceStartup + 60f;
            while (navigator.Active && Time.realtimeSinceStartup < limit)
                yield return null;
            Assert.That(navigator.Arrived, Is.True, navigator.Status);
            Assert.That(world.Session.CurrentNode, Is.EqualTo(retired));
            Assert.That(visited.Any(node => node.Place == "corridor"), Is.True);
            Assert.That(
                Vector3.Distance(navigator.RecordPosition().LocalPosition, mainWalkway),
                Is.LessThan(.4f)
            );
        }

        [UnityTest]
        public IEnumerator AutomaticRevisitEntersEveryEpochWithoutJumpingBetweenPlaces()
        {
            ConfigureShapedCorridor();
            yield return null;
            var world = _route.World;
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var sequence = new List<NodeId>();
            world.Changed += () => sequence.Add(world.Session.CurrentNode);
            for (int place = 0; place < HistoryJunction.Places.Length; place++)
            for (int stage = 0; stage < DestinationHistory.StageCount; stage++)
            {
                NodeId target = DestinationHistory.Id(place, stage);
                navigator.Navigate(
                    new RevisitPoint(
                        target,
                        DestinationHistory.Landing(place),
                        DateTimeOffset.UtcNow
                    )
                );
                float limit = Time.realtimeSinceStartup + 40;
                while (navigator.Active && Time.realtimeSinceStartup < limit)
                    yield return null;
                Assert.That(world.Session.CurrentNode, Is.EqualTo(target), navigator.Status);
                Assert.That(navigator.Arrived, Is.True, target + " " + navigator.Status);
            }
            Assert.That(sequence.Any(node => node.Place == "corridor"), Is.True);
            for (int i = 1; i < sequence.Count; i++)
            {
                var previous = sequence[i - 1];
                var next = sequence[i];
                Assert.That(
                    previous.Place == next.Place
                        || previous.Place == "corridor"
                        || next.Place == "corridor",
                    Is.True,
                    $"{previous} → {next}"
                );
            }
        }

        [UnityTest]
        public IEnumerator EveryTaskCartridgeHasAWorkingPhysicalResultAndCanBeRestored()
        {
            using var profile = new ExplorationProfile();
            var world = _route.World;
            var gameplay = new ExplorationTasks(_route, profile);
            var failures = new List<string>();
            foreach (var tasks in ExplorationTaskCatalog.All)
            {
                var node = world.Node(tasks.Node);
                int site = Array.IndexOf(HistoryJunction.Places, tasks.Node.Place);
                Assert.True(
                    world.EnterAt(
                        tasks.Node,
                        node.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.LookRotation(Vector3.back),
                        true
                    ),
                    node.Label
                );
                gameplay.Observe(0);
                var body = world.Objects.Single(item => item.Id == tasks.ObjectId).Body;
                Assert.That(world.Grab(tasks.ObjectId), Is.True, node.Label);
                Vector3 target = gameplay.Hint(tasks, 2).Value;
                world.Release();

                if (tasks.Result == TaskObjectResult.Reversed)
                    world.SetGravity(Vector3.up * 9.81f);
                else
                {
                    body.position = target + Vector3.up * .24f;
                    body.velocity = Vector3.zero;
                    if (tasks.Result == TaskObjectResult.SuspendedAndRecovered)
                    {
                        world.SetGravity(Vector3.zero);
                        UnityEngine.Physics.SyncTransforms();
                        gameplay.Observe(Time.fixedDeltaTime);
                        Assert.True(world.Grab(tasks.ObjectId), node.Label);
                        world.Release();
                        body.position = world.Session.Object(tasks.ObjectId).InitialState.Position;
                        world.SetGravity(Vector3.down * 9.81f);
                    }
                }
                UnityEngine.Physics.SyncTransforms();
                for (int tick = 0; tick < 82 && !profile.CompletedTask(tasks.ExperimentId); tick++)
                {
                    yield return new WaitForFixedUpdate();
                    gameplay.Observe(Time.fixedDeltaTime);
                }
                world.SetGravity(Vector3.down * 9.81f);
                if (!profile.CompletedTask(tasks.ExperimentId))
                    failures.Add(
                        node.Label + " at " + node.Frame.InverseTransformPoint(body.position)
                    );
                Assert.That(gameplay.RestoreObject(tasks), Is.True, node.Label);
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [UnityTest]
        [Timeout(600_000)]
        public IEnumerator AllMovementTargetsCanBeReachedFromTheArrivalFloor()
        {
            using var profile = new ExplorationProfile();
            var world = _route.World;
            var gameplay = new ExplorationTasks(_route, profile);
            var navigator = _root.AddComponent<RevisitNavigator>();
            navigator.Configure(_route);
            var failures = new List<string>();
            foreach (var tasks in ExplorationTaskCatalog.All)
            {
                var node = world.Node(tasks.Node);
                int site = Array.IndexOf(HistoryJunction.Places, tasks.Node.Place);
                Assert.True(
                    world.EnterAt(
                        tasks.Node,
                        node.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.LookRotation(Vector3.back),
                        true
                    ),
                    node.Label
                );
                yield return new WaitForFixedUpdate();
                gameplay.Observe(Time.fixedDeltaTime);
                Vector3 floor = gameplay.Hint(tasks, 1).Value;
                Vector3 point = node.Frame.InverseTransformPoint(floor + Vector3.up * .925f);
                navigator.Navigate(new RevisitPoint(tasks.Node, point, DateTimeOffset.UtcNow));
                float walkDistance = Vector3.Distance(
                    world.Explorer.position,
                    node.Frame.TransformPoint(point)
                );
                float limit = Time.realtimeSinceStartup + 22 + walkDistance / 2.5f;
                while (navigator.Active && Time.realtimeSinceStartup < limit)
                {
                    yield return new WaitForFixedUpdate();
                    gameplay.Observe(Time.fixedDeltaTime);
                }
                if (!navigator.Arrived || !profile.CompletedTask(tasks.JourneyId))
                    failures.Add(
                        node.Label
                            + " at "
                            + node.Frame.InverseTransformPoint(world.Explorer.position)
                            + " vs. "
                            + point
                            + " "
                            + navigator.Status
                    );
                navigator.Cancel();
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void LocalMapLandmarksFollowTheCurrentEraGeometry()
        {
            using var survey = new Hyperway.UI.LocalMapSurvey();
            var world = _route.World;
            var projection = Quaternion.Euler(90f, 0, 0);

            void Survey(int place, int stage)
            {
                NodeSpace node = world.Node(DestinationHistory.Id(place, stage));
                var landing = node.Frame.TransformPoint(DestinationHistory.Landing(place));
                Assert.True(
                    world.EnterAt(node.Id, landing, Quaternion.identity, true),
                    world.Feedback
                );
                survey.Refresh(
                    node,
                    world.Explorer.position,
                    Quaternion.identity,
                    projection,
                    20f,
                    1.5f,
                    false
                );
            }

            Survey(1, 2);
            Assert.That(
                survey.Landmarks.Select(item => item.Label),
                Is.EquivalentTo(new[] { "主步道", "舷窗", "联络桥", "检修台" })
            );
            Survey(0, 0);
            Assert.That(survey.Landmarks.Select(item => item.Label), Does.Contain("城楼"));
            Survey(0, 2);
            Assert.That(survey.Landmarks.Select(item => item.Label), Does.Not.Contain("城楼"));
        }

        [Test]
        public void HandbookShowsCurrentRankBadgeAndProgressToNextRank()
        {
            using var profile = new ExplorationProfile();
            var overlay = new GameObject(
                "Handbook rank HUD test",
                typeof(RectTransform),
                typeof(Hyperway.UI.M0Hud)
            );
            overlay.transform.SetParent(_root.transform, false);
            var hud = overlay.GetComponent<Hyperway.UI.M0Hud>();
            hud.Configure(true);
            hud.ConfigureNavigation(_route, profile);
            hud.ConfigureHandbook(_route, new ExplorationTasks(_route, profile), profile, _ => { });
            hud.ToggleFieldGuide();

            var list = overlay.transform.Find("Exploration handbook/All tasks");
            var progress = list.Find("Exploration progress");
            var badge = progress.Find("Rank badge").GetComponent<UnityEngine.UI.RawImage>();
            var rank = progress.Find("Current rank").GetComponent<UnityEngine.UI.Text>();
            var experience = progress.Find("Total experience").GetComponent<UnityEngine.UI.Text>();
            var next = progress.Find("Next rank").GetComponent<UnityEngine.UI.Text>();
            var fill = (RectTransform)progress.Find("Rank progress track/Rank progress fill");
            Assert.That(
                ((RectTransform)progress).anchoredPosition.y,
                Is.GreaterThan(((RectTransform)list.Find("Task scroll")).anchoredPosition.y)
            );
            Assert.That(badge.texture?.name, Is.EqualTo("FirstVisit"));
            Assert.That(rank.text, Is.EqualTo("初访者"));
            Assert.That(experience.text, Is.EqualTo("0 经验"));
            Assert.That(next.text, Is.EqualTo("距回廊寻迹者 100"));

            void Refresh()
            {
                hud.ToggleFieldGuide();
                hud.ToggleFieldGuide();
            }

            Assert.True(profile.CompleteTask("rank-progress-observation", 50));
            Refresh();
            Assert.That(fill.anchorMax.x, Is.EqualTo(.5f));
            Assert.That(next.text, Is.EqualTo("距回廊寻迹者 50"));

            Assert.True(profile.CompleteTask("rank-progress-route", 50));
            Refresh();
            Assert.That(rank.text, Is.EqualTo("回廊寻迹者"));
            Assert.That(badge.texture?.name, Is.EqualTo("CorridorTrail"));
            Assert.That(experience.text, Is.EqualTo("100 经验"));
            Assert.That(fill.anchorMax.x, Is.Zero);

            Assert.True(profile.CompleteTask("rank-progress-era", 180));
            Refresh();
            Assert.That(rank.text, Is.EqualTo("年代观察员"));
            Assert.That(badge.texture?.name, Is.EqualTo("EraObserver"));

            Assert.True(profile.CompleteTask("rank-progress-survey", 280));
            Refresh();
            Assert.That(rank.text, Is.EqualTo("时空测绘员"));
            Assert.That(badge.texture?.name, Is.EqualTo("SpacetimeSurveyor"));

            Assert.True(profile.CompleteTask("rank-progress-completion", 400));
            Refresh();
            Assert.That(rank.text, Is.EqualTo("时空领航员"));
            Assert.That(badge.texture?.name, Is.EqualTo("SpacetimeNavigator"));
            Assert.That(next.text, Is.EqualTo("已达最高段位"));
            Assert.That(fill.anchorMax.x, Is.EqualTo(1f));
        }

        [Test]
        public void HandbookListsAndOpensEveryTaskWithoutChangingItsProgress()
        {
            using var profile = new ExplorationProfile();
            var gameplay = new ExplorationTasks(_route, profile);
            var overlay = new GameObject(
                "Handbook HUD test",
                typeof(RectTransform),
                typeof(Hyperway.UI.M0Hud)
            );
            overlay.transform.SetParent(_root.transform, false);
            var hud = overlay.GetComponent<Hyperway.UI.M0Hud>();
            hud.Configure(true);
            hud.ConfigureNavigation(_route, profile);
            hud.ConfigureHandbook(
                _route,
                gameplay,
                profile,
                _ => Assert.Fail("Handbook launched a trip")
            );

            hud.ToggleFieldGuide();
            var handbook = overlay.transform.Find("Exploration handbook");
            var content = handbook.Find("All tasks/Task scroll/Task viewport/54 task entries");
            var rows = content.GetComponentsInChildren<UnityEngine.UI.Button>();
            Assert.That(rows.Length, Is.EqualTo(54));
            var list = handbook.Find("All tasks");
            var details = handbook.Find("Task details");
            var title = details.Find("Task title").GetComponent<UnityEngine.UI.Text>();
            var back = details.Find("‹  全部任务").GetComponent<UnityEngine.UI.Button>();
            Assert.That(list.gameObject.activeInHierarchy, Is.True);
            var titles = new HashSet<string>();
            foreach (var row in rows)
            {
                row.onClick.Invoke();
                Assert.That(details.gameObject.activeInHierarchy, Is.True);
                Assert.That(list.gameObject.activeInHierarchy, Is.False);
                Assert.That(title.text, Is.EqualTo(row.name));
                titles.Add(title.text);
                back.onClick.Invoke();
                Assert.That(list.gameObject.activeInHierarchy, Is.True);
            }
            Assert.That(titles.Count, Is.EqualTo(53));
            Assert.That(profile.Experience, Is.Zero);
            var controls = handbook.Find("操作指南").GetComponent<UnityEngine.UI.Button>();
            controls.onClick.Invoke();
            Assert.True(hud.HelpOpen);
            Assert.False(handbook.gameObject.activeSelf);
            Assert.True(overlay.transform.Find("Field guide/手势").gameObject.activeInHierarchy);

            var aboutShortcut = overlay.transform.Find("Field guide/关于");
            aboutShortcut.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            var about = handbook.Find("About");
            Assert.True(about.gameObject.activeInHierarchy);
            Assert.That(
                about.Find("Application name").GetComponent<UnityEngine.UI.Text>().text,
                Is.EqualTo("维途")
            );
            Assert.That(
                about.Find("Application version").GetComponent<UnityEngine.UI.Text>().text,
                Is.EqualTo($"版本 {Application.version}")
            );
            Assert.False(list.gameObject.activeInHierarchy);
            handbook.Find("任务").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            Assert.False(about.gameObject.activeInHierarchy);
            Assert.True(list.gameObject.activeInHierarchy);
            handbook.Find("关于").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            Assert.True(about.gameObject.activeInHierarchy);
            hud.ToggleFieldGuide();
            Assert.False(hud.HelpOpen);
        }

        [Test]
        public void GuardianPairStandsClearOfTheDoorwayOnlyInTheModernGateEpoch()
        {
            var assets = _root.GetComponent<InteriorAssets>();
            int modern = DestinationHistory.StageCount - 1;
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                var colliders = assets
                    .EpochWorlds[age]
                    .GetComponentsInChildren<MeshCollider>(true)
                    .Where(collider =>
                        collider.name.StartsWith("yongdingmen.reconstruction.guardian-")
                    )
                    .ToArray();
                Assert.That(colliders.Length, Is.EqualTo(age == modern ? 2 : 0));
                if (age != modern)
                    continue;

                var bounds = colliders
                    .Select(collider =>
                    {
                        var meshBounds = collider.sharedMesh.bounds;
                        return collider.transform.TransformPoint(meshBounds.center);
                    })
                    .OrderBy(point => point.x)
                    .ToArray();
                Assert.That(bounds[0].x, Is.LessThan(-6f));
                Assert.That(bounds[1].x, Is.GreaterThan(6f));
                Assert.That(bounds.All(point => point.z > 2f), Is.True);
                foreach (var collider in colliders)
                {
                    float bottom = collider
                        .transform.TransformPoint(collider.sharedMesh.bounds.min)
                        .y;
                    Assert.That(bottom, Is.EqualTo(.032f).Within(.003f));
                    Assert.That(
                        collider.sharedMesh,
                        Is.SameAs(collider.GetComponent<MeshFilter>().sharedMesh)
                    );
                }
            }
        }

        [Test]
        public void EveryGateEraProvidesGroundContactOffTheMainRoad()
        {
            var world = _route.World;
            foreach (var node in world.Nodes.Where(node => node.Id.Place == "yongdingmen"))
            {
                var landing = node.Frame.TransformPoint(DestinationHistory.Landing(0));
                Assert.True(
                    world.EnterAt(node.Id, landing, Quaternion.identity, true),
                    world.Feedback
                );
                var ground = node
                    .Frame.GetComponentsInChildren<MeshFilter>()
                    .Single(part => part.name == "Ground and distant slopes");
                var floor = ground.GetComponent<MeshCollider>();
                Assert.NotNull(floor, node.Id.ToString());
                Assert.That(floor.sharedMesh, Is.SameAs(ground.sharedMesh), node.Id.ToString());

                const float x = 43f;
                const float z = 32f;
                var origin = node.Frame.TransformPoint(new Vector3(x, 3f, z));
                Assert.True(
                    floor.Raycast(new Ray(origin, Vector3.down), out var hit, 5f),
                    node.Id.ToString()
                );
                Assert.That(
                    hit.point.y,
                    Is.EqualTo(DestinationEnvironment.GateSurface(x, z)).Within(.01f)
                );
                Assert.That(hit.normal.y, Is.GreaterThan(.65f));
            }
        }

        [Test]
        public void StationAccessBridgeAndRearCorridorsSupportWalkingWhenPresent()
        {
            string[] deckNames =
            {
                "station.habitation.access-bridge",
                "station.habitation.rear-corridors",
            };
            var world = _route.World;
            var verified = new HashSet<string>();
            foreach (var node in world.Nodes.Where(node => node.Id.Place == "station"))
            {
                var landing = node.Frame.TransformPoint(DestinationHistory.Landing(1));
                Assert.True(
                    world.EnterAt(node.Id, landing, Quaternion.identity, true),
                    world.Feedback
                );
                foreach (var part in node.Frame.GetComponentsInChildren<MeshFilter>())
                {
                    if (!deckNames.Contains(part.name))
                        continue;
                    var floor = part.GetComponent<MeshCollider>();
                    string detail = node.Id + " " + part.name;
                    Assert.NotNull(floor, detail);
                    Assert.That(floor.sharedMesh, Is.SameAs(part.sharedMesh), detail);
                    Assert.True(HasUpwardContact(floor), detail);
                    verified.Add(part.name);
                }
            }
            CollectionAssert.AreEquivalent(deckNames, verified);
        }

        [UnityTest]
        public IEnumerator ExplorerWalksOffTheShortGateRoadOntoTheLocalGround()
        {
            // The short road ends at local Z=9.5 m in the tower-absent epoch.
            yield return WalkAcrossFloor(
                0,
                2,
                new Vector3(0, .029f, 7.4f),
                new Vector3(0, .006f, 12.2f),
                "yongdingmen.interval.road-surface",
                "Ground and distant slopes"
            );
        }

        [UnityTest]
        public IEnumerator ExplorerWalksStraightAlongTheStationPromenadeInEveryEra()
        {
            for (int age = 0; age < DestinationHistory.StageCount; age++)
                yield return WalkAcrossFloor(
                    1,
                    age,
                    new Vector3(0, 0, 4.8f),
                    new Vector3(0, 0, -2.5f),
                    "station.gallery.promenade",
                    "station.gallery.promenade"
                );
        }

        [Test]
        public void StationChannelCoversAndBothReturnHoodsHaveWalkableSurfaces()
        {
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                NodeSpace node = _route.World.Node(DestinationHistory.Id(1, age));
                Assert.True(
                    _route.World.EnterAt(
                        node.Id,
                        node.Frame.TransformPoint(DestinationHistory.Landing(1)),
                        DestinationHistory.LandingFacing(1),
                        true
                    ),
                    _route.World.Feedback
                );
                int mask = 1 << DestinationHistory.RenderLayer(1, age);
                foreach (float side in new[] { -1f, 1f })
                {
                    AssertSupport(side * 3.2f, 2.1f, "station.gallery.channel-glazing", .516f);
                    AssertSupport(
                        side * 10.15f,
                        -16.05f,
                        side < 0
                            ? "station.gallery.return-hood-1"
                            : "station.gallery.return-hood--1",
                        1.04f
                    );
                }

                void AssertSupport(float x, float z, string name, float height)
                {
                    var above = node.Frame.TransformPoint(new Vector3(x, height + .25f, z));
                    Assert.True(
                        UnityEngine.Physics.Raycast(above, Vector3.down, out var hit, .40f, mask),
                        $"{node.Label} {name}"
                    );
                    Assert.That(hit.collider.name, Is.EqualTo(name), node.Label);
                    Assert.That(hit.point.y, Is.EqualTo(height).Within(.02f), node.Label);
                    Assert.That(hit.normal.y, Is.GreaterThan(.65f), node.Label);
                }
            }
        }

        [UnityTest]
        public IEnumerator ExplorerJumpsForwardAndLandsOnTheStationReturnHood()
        {
            var world = _route.World;
            NodeSpace node = world.Node(DestinationHistory.Id(1, 2));
            var body = world.Explorer;
            Quaternion towardHood = Quaternion.LookRotation(Vector3.left);
            // Use the clear window walk so the jump has room to rise before the hood lip.
            var start = node.Frame.TransformPoint(new Vector3(-8.80f, 1.40f, -16.05f));
            Assert.True(world.EnterAt(node.Id, start, towardHood, false), world.Feedback);
            var tick = new WaitForFixedUpdate();
            for (int i = 0; i < 14; i++)
                yield return tick;

            float initialHeight = body.position.y;
            float peak = initialHeight;
            _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero, jump: true), 0f);
            _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0f);
            for (int i = 0; i < 55; i++)
            {
                if (node.Frame.InverseTransformPoint(body.position).x <= -10.12f)
                    _route.Motor.Read(default, 0f);
                yield return tick;
                peak = Mathf.Max(peak, body.position.y);
            }
            _route.Motor.ClearIntent();
            Assert.That(peak - initialHeight, Is.InRange(.75f, 1.12f));
            var landing = node.Frame.InverseTransformPoint(body.position);
            Assert.That(landing.x, Is.InRange(-10.35f, -9.95f));
            Assert.That(landing.z, Is.EqualTo(-16.05f).Within(.15f));
            Assert.That(body.position.y, Is.EqualTo(1.94f).Within(.08f));
            Assert.That(
                UnityEngine.Physics.Raycast(body.position, Vector3.down, out var support, 1.1f),
                Is.True
            );
            Assert.That(support.collider.name, Is.EqualTo("station.gallery.return-hood-1"));

            body.position = node.Frame.TransformPoint(new Vector3(-10.15f, -1.65f, -16.05f));
            yield return tick;
            yield return tick;
            Assert.That(world.Session.CurrentNode, Is.EqualTo(node.Id));
            Assert.That(
                Vector3.Distance(
                    body.position,
                    node.Frame.TransformPoint(DestinationHistory.Landing(1))
                ),
                Is.LessThan(.25f)
            );
        }

        [Test]
        public void StationFrameAssemblyIsSupportedOnTheSideDeckInEveryEraWhereItAppears()
        {
            var world = _route.World;
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                NodeSpace node = world.Node(DestinationHistory.Id(1, age));
                Assert.True(
                    world.EnterAt(
                        node.Id,
                        node.Frame.TransformPoint(DestinationHistory.Landing(1)),
                        Quaternion.identity,
                        true
                    ),
                    world.Feedback
                );
                var parts = node.Frame.GetComponentsInChildren<Renderer>();
                var ribs = parts
                    .Where(part => part.name.StartsWith("station.gallery.porthole-rib."))
                    .ToArray();
                if (age == 2)
                {
                    Assert.That(ribs, Is.Empty, node.Label);
                    continue;
                }

                Assert.That(ribs.Length, Is.EqualTo(1), node.Label);
                Assert.That(
                    node.Frame.InverseTransformPoint(ribs[0].bounds.center).x,
                    Is.GreaterThan(12),
                    node.Label
                );
                var keel = parts.Single(part => part.name.StartsWith("station.split-bridge.keel."));
                var collider = keel.GetComponent<MeshCollider>();
                Assert.True(collider != null && collider.enabled, node.Label);
                Assert.That(collider.bounds.center, Is.EqualTo(keel.bounds.center), node.Label);
                Vector3 foot = new Vector3(
                    keel.bounds.center.x,
                    keel.bounds.min.y,
                    keel.bounds.center.z
                );
                var decks = node
                    .Frame.GetComponentsInChildren<MeshCollider>()
                    .Where(part =>
                        part.name == "station.gallery.window-walk"
                        || part.name == "station.habitation.outer-walks"
                    );
                Assert.True(
                    decks.Any(deck =>
                        deck.Raycast(
                            new Ray(foot + Vector3.up * .08f, Vector3.down),
                            out var hit,
                            .16f
                        )
                        && hit.normal.y > .65f
                    ),
                    node.Label
                );
            }
        }

        [UnityTest]
        public IEnumerator ExplorerWalksAcrossTheFittedAccessBridgeToTheTerrace()
        {
            // These surveyed centres lie 0.75 m before and after the bridge ends.
            // The line clears both handrails. The graphite plate overlaps the enamel terrace.
            yield return WalkAcrossFloor(
                1,
                1,
                new Vector3(-13.587f, .48f, -12.963f),
                new Vector3(-11.992f, .48f, -8.657f),
                "station.habitation.access-bridge",
                "station.habitation.terraces"
            );
            var frame = _route.World.Node(DestinationHistory.Id(1, 1)).Frame;
            var deck = frame
                .GetComponentsInChildren<MeshCollider>()
                .Single(c => c.name == "station.habitation.access-bridge");
            var terrace = frame
                .GetComponentsInChildren<MeshCollider>()
                .Single(c => c.name == "station.habitation.terraces");
            var witness = new Ray(
                frame.TransformPoint(new Vector3(-12.79f, 1.1f, -10.81f)),
                Vector3.down
            );
            Assert.True(deck.Raycast(witness, out var tread, 1f));
            Assert.True(terrace.Raycast(witness, out var enamel, 1f));
            Assert.That(
                tread.point.y - enamel.point.y,
                Is.InRange(.008f, .020f),
                "The graphite bridge plate must clear the enamel terrace without a visible step."
            );
        }

        [UnityTest]
        public IEnumerator PanoramaDeckEndsStopTheExplorerBeforeTheDrop()
        {
            var world = _route.World;
            var body = world.Explorer;
            var window = new WaitForFixedUpdate();
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                NodeSpace node = world.Node(DestinationHistory.Id(1, age));
                foreach (float side in new[] { -1f, 1f })
                {
                    var start = node.Frame.TransformPoint(new Vector3(side * 16.6f, 1.39f, -17.3f));
                    Assert.True(
                        world.EnterAt(node.Id, start, Quaternion.LookRotation(Vector3.back), false),
                        world.Feedback
                    );
                    var guards = node
                        .Frame.GetComponentsInChildren<MeshCollider>()
                        .Where(collider => collider.name == "station.gallery.window-walk-end-guard")
                        .ToArray();
                    Assert.That(guards.Length, Is.EqualTo(2), node.Label);
                    foreach (var guard in guards)
                        Assert.That(
                            guard.sharedMesh,
                            Is.SameAs(guard.GetComponent<MeshFilter>().sharedMesh)
                        );

                    _route.Motor.Read(
                        new OperationIntent(Vector2.left * side, Vector2.zero),
                        Time.fixedDeltaTime
                    );
                    for (int step = 0; step < 85; step++)
                    {
                        yield return window;
                        Vector3 position = node.Frame.InverseTransformPoint(body.position);
                        Assert.That(
                            position.y,
                            Is.InRange(1.28f, 1.58f),
                            $"{node.Id} {position:F3}"
                        );
                        Assert.That(
                            position.x,
                            Is.InRange(-19.55f, 18.38f),
                            $"{node.Id} {position:F3}"
                        );
                    }
                    _route.Motor.ClearIntent();
                    Assert.That(
                        Mathf.Abs(node.Frame.InverseTransformPoint(body.position).x),
                        Is.GreaterThan(17.5f)
                    );
                }
            }
        }

        [Test]
        public void TheVisibleStationLinerStopsAPathTowardEveryOuterFaceInEveryEra()
        {
            var world = _route.World;
            for (int age = 0; age < DestinationHistory.StageCount; age++)
            {
                NodeSpace node = world.Node(DestinationHistory.Id(1, age));
                var start = node.Frame.TransformPoint(DestinationHistory.Landing(1));
                Assert.True(
                    world.EnterAt(node.Id, start, Quaternion.identity, true),
                    world.Feedback
                );
                var liner = node
                    .Frame.GetComponentsInChildren<MeshCollider>()
                    .Single(collider => collider.name == "Sealed gallery inner liner");
                Assert.True(liner.enabled, node.Label);
                Assert.That(
                    liner.sharedMesh,
                    Is.SameAs(liner.GetComponent<MeshFilter>().sharedMesh)
                );
                foreach (
                    Vector3 axis in new[]
                    {
                        Vector3.left,
                        Vector3.right,
                        Vector3.up,
                        Vector3.down,
                        Vector3.forward,
                        Vector3.back,
                    }
                )
                {
                    var ray = new Ray(liner.bounds.center, axis);
                    Assert.True(liner.Raycast(ray, out var hit, 35f), $"{node.Id} {axis}");
                    Assert.That(Vector3.Dot(hit.normal, axis), Is.LessThan(-.95f), node.Label);
                }
            }
        }

        [UnityTest]
        public IEnumerator StationFittedBridgeLeadsIntoTheCabinAndBack([Values(1, 2, 3, 4)] int age)
        {
            var world = _route.World;
            var node = world.Node(DestinationHistory.Id(1, age));
            var body = world.Explorer;
            var start = new Vector3(-13.587f, 1.41f, -12.963f);
            Assert.True(
                world.EnterAt(node.Id, node.Frame.TransformPoint(start), Quaternion.identity, true),
                world.Feedback
            );
            var cabin = node
                .Frame.GetComponentsInChildren<MeshCollider>()
                .Single(collider => collider.name == "station.habitation.cabins");
            Assert.True(cabin.enabled);

            var route = new[]
            {
                new Vector3(-11.992f, .48f, -8.657f),
                new Vector3(-12.79f, .492f, -10.81f),
                new Vector3(-13.587f, .48f, -12.963f),
                new Vector3(-19.575f, .809f, -12.76f),
                new Vector3(-19.575f, 1.795f, -15.92f),
                new Vector3(-17.54f, 1.795f, -15.92f),
                new Vector3(-17.54f, 3.11f, -11.82f),
                new Vector3(-16.32f, 3.11f, -11.82f),
                new Vector3(-14.68f, 3.11f, -12.78f),
                new Vector3(-12.25f, 3.11f, -12.78f),
                new Vector3(-12.25f, 3.11f, -11.63f),
            };
            var wait = new WaitForFixedUpdate();
            foreach (Vector3 point in route.Concat(route.Reverse().Skip(1)))
            {
                Vector3 goal = node.Frame.TransformPoint(point);
                for (int frame = 0; frame < 220; frame++)
                {
                    Vector3 advance = Vector3.ProjectOnPlane(goal - body.position, Vector3.up);
                    if (advance.magnitude < .14f)
                        break;
                    _route.Motor.Reorient(advance);
                    _route.Motor.Read(
                        new OperationIntent(Vector2.up * .75f, Vector2.zero),
                        Time.fixedDeltaTime
                    );
                    yield return wait;
                }
                _route.Motor.ClearIntent();
                for (int settle = 0; settle < 12; settle++)
                    yield return wait;
                Vector3 stopped = node.Frame.InverseTransformPoint(body.position);
                Assert.That(
                    Vector3.Distance(stopped, point + Vector3.up * .9f),
                    Is.LessThan(.24f),
                    $"Could not walk to {point:F3}. Stopped at {stopped:F3}."
                );
            }
        }

        private IEnumerator WalkAcrossFloor(
            int site,
            int age,
            Vector3 startFoot,
            Vector3 endFoot,
            string crossedName,
            string arrivalName
        )
        {
            var world = _route.World;
            var node = world.Node(DestinationHistory.Id(site, age));
            Vector3 start = node.Frame.TransformPoint(startFoot);
            Vector3 end = node.Frame.TransformPoint(endFoot);
            Vector3 route = Vector3.ProjectOnPlane(end - start, Vector3.up);
            Vector3 forward = route.normalized;
            Assert.True(
                world.EnterAt(node.Id, start + Vector3.up, Quaternion.LookRotation(forward), true),
                world.Feedback
            );
            world.SetGravity(Vector3.down * 9.81f);
            var body = world.Explorer;
            var contacts = body.gameObject.AddComponent<WalkingFloorContacts>();
            var crossed = node
                .Frame.GetComponentsInChildren<MeshCollider>()
                .Single(c => c.name == crossedName);
            var wait = new WaitForFixedUpdate();
            for (int i = 0; i < 15; i++)
                yield return wait;
            Vector3 initial = body.position;
            Assert.Less(Vector3.ProjectOnPlane(initial - start, Vector3.up).magnitude, .20f);

            float halfHeight = body.GetComponent<CapsuleCollider>().height * .5f;
            int mask = 1 << DestinationHistory.RenderLayer(site, age);
            int stepsOnCrossed = 0;
            float travelled = 0;
            RaycastHit floor = default;
            _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), Time.fixedDeltaTime);
            for (int step = 0; step < 220 && travelled < route.magnitude - .06f; step++)
            {
                yield return wait;
                travelled = Vector3.Dot(body.position - initial, forward);
                Vector3 relative = node.Frame.InverseTransformPoint(body.position);
                var ray = new Ray(body.position, Vector3.down);
                Assert.True(
                    UnityEngine.Physics.Raycast(
                        ray,
                        out floor,
                        halfHeight + .12f,
                        mask,
                        QueryTriggerInteraction.Ignore
                    ),
                    $"Foot lost support at {relative:F3}, after {travelled:F2} m"
                );
                Assert.That(floor.normal.y, Is.GreaterThan(.65f), floor.collider.name);
                Assert.That(
                    floor.distance,
                    Is.InRange(halfHeight - .08f, halfHeight + .12f),
                    floor.collider.name
                );
                if (crossed.Raycast(ray, out var deck, halfHeight + .12f) && deck.normal.y > .65f)
                    stepsOnCrossed++;
            }
            _route.Motor.ClearIntent();
            Assert.That(
                travelled,
                Is.GreaterThanOrEqualTo(route.magnitude - .06f),
                $"Stopped at {node.Frame.InverseTransformPoint(body.position):F3} on {floor.collider?.name}"
            );
            Assert.That(
                Vector3.ProjectOnPlane(end - body.position, Vector3.up).magnitude,
                Is.LessThan(.20f)
            );
            Assert.That(stepsOnCrossed, Is.GreaterThan(10), crossedName);
            Assert.That(floor.collider.name, Is.EqualTo(arrivalName));
            Assert.That(contacts.Supports, Does.Contain(arrivalName), "Final physical contact");
            TestContext.WriteLine(
                $"{node.Id}: walked {travelled:F2} m; start {node.Frame.InverseTransformPoint(initial):F3}, "
                    + $"end {node.Frame.InverseTransformPoint(body.position):F3}; "
                    + $"{stepsOnCrossed} moving fixed-steps over {crossedName}; "
                    + $"foot clearance {floor.distance - halfHeight:F3} m; contacts {string.Join(", ", contacts.Supports)}"
            );
        }

        private static bool HasUpwardContact(MeshCollider floor)
        {
            const int samples = 12;
            var box = floor.bounds;
            for (int x = 0; x < samples; x++)
            for (int z = 0; z < samples; z++)
            {
                var point = new Vector3(
                    Mathf.Lerp(box.min.x, box.max.x, (x + .5f) / samples),
                    box.max.y + 1f,
                    Mathf.Lerp(box.min.z, box.max.z, (z + .5f) / samples)
                );
                if (
                    floor.Raycast(new Ray(point, Vector3.down), out var hit, box.size.y + 2f)
                    && hit.normal.y > .65f
                )
                    return true;
            }
            return false;
        }

        [Test]
        public void ColdAndRepeatedVisitsActivateTheWholeEpochTogether()
        {
            var assets = _root.GetComponent<InteriorAssets>();
            var holder = new GameObject("Isolated history").transform;
            holder.SetParent(_root.transform, false);
            var history = new DestinationHistory(holder, assets);
            foreach (var node in history.Nodes)
            {
                Assert.AreEqual(0, node.Frame.childCount);
                history.Prepare(node.Id);
                var scene = node.Frame.GetComponentInChildren<DestinationEnvironment>();
                Assert.NotNull(scene);
                int site = Array.IndexOf(HistoryJunction.Places, node.Id.Place);
                var prefab = assets.EpochWorlds[
                    site * DestinationHistory.StageCount + node.StageOrder
                ];
                var expected = prefab
                    .GetComponentsInChildren<Renderer>(true)
                    .Count(r => r.enabled && ActiveUnder(r.transform, prefab.transform));
                var actual = scene
                    .GetComponentsInChildren<Renderer>()
                    .Where(r => r.enabled)
                    .ToArray();
                Assert.AreEqual(expected, actual.Length, node.Id.ToString());
                Assert.IsTrue(
                    actual.All(r =>
                        r.gameObject.layer == DestinationHistory.RenderLayer(site, node.StageOrder)
                    )
                );
                history.ShowOnly(InteriorJourney.Bedroom);
                Assert.IsFalse(scene.gameObject.activeInHierarchy);
                history.Prepare(node.Id);
                Assert.AreSame(scene, node.Frame.GetComponentInChildren<DestinationEnvironment>());
                Assert.AreEqual(1, node.Frame.childCount);
            }
        }

        private static bool ActiveUnder(Transform part, Transform root)
        {
            for (var t = part; t != root; t = t.parent)
                if (!t.gameObject.activeSelf)
                    return false;
            return true;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            UnityEngine.Object.Destroy(_root);
            yield return null;
        }

        [Test]
        public void ReferenceViewKeepsTheMarkedCrossAndAnOpenInclinedPath()
        {
            var layout = new GameObject(
                "Reference layout test"
            ).AddComponent<ReferenceFiberLayout>();
            layout.transform.SetParent(_root.transform, false);
            layout.Build(
                AssetDatabase.LoadAssetAtPath<Material>("Assets/External/Interior/layout-fiber.mat")
            );
            var camera = _route.View;
            camera.transform.SetPositionAndRotation(ReferenceFiberLayout.Eye, Quaternion.identity);
            camera.fieldOfView = ReferenceFiberLayout.FieldOfView;
            camera.aspect = 16f / 9;
            var projected = camera.WorldToViewportPoint(layout.Cross);
            Assert.That(projected.x, Is.EqualTo(.472f).Within(.002f));
            Assert.That(1 - projected.y, Is.EqualTo(.404f).Within(.002f));
            Assert.That(
                Vector3.Angle(layout.Across, layout.Upright),
                Is.EqualTo(90f).Within(.001f)
            );
            Assert.Greater(layout.ClearDiameter(ReferenceFiberLayout.Eye), 1.8f);
            var angles = layout.RightRingAngles();
            Assert.AreEqual(6, angles.Length);
            foreach (float angle in angles)
                Assert.That(angle, Is.EqualTo(90f).Within(.01f));
            Assert.Less(layout.RightRingJointGap(), .001f);
            foreach (float difference in layout.RightRingFaceSteps())
                Assert.Less(difference, .001f);
            Assert.Less(layout.MaxGrainAxisError(out int measured), .01f);
            Assert.Greater(measured, angles.Length);
            var mouth = layout.Point(.25f, .25f, -.5f);
            Assert.Greater(layout.Step.normalized.y, .12f);
            float baseline = layout.ClearDiameter(mouth);
            foreach (
                var point in new[]
                {
                    mouth + layout.Step * 18,
                    mouth + layout.Across * ReferenceFiberLayout.AcrossPitch * 12,
                    mouth - layout.Upright * ReferenceFiberLayout.UprightPitch * 14,
                    mouth,
                }
            )
            {
                layout.Follow(point);
                Assert.That(layout.ClearDiameter(point), Is.EqualTo(baseline).Within(.10f));
                Assert.Greater(baseline, 1.8f);
            }
        }

        [Test]
        public void OffCenterSamplesRetainTwoDistinctPassableHeadings()
        {
            var layout = new GameObject(
                "Repeated weave sample"
            ).AddComponent<ReferenceFiberLayout>();
            layout.transform.SetParent(_root.transform, false);
            layout.Build(
                AssetDatabase.LoadAssetAtPath<Material>("Assets/External/Interior/layout-fiber.mat")
            );
            // Use a distant repeat so only this layout participates in physics.
            var from = layout.Point(20, 14, 0);
            layout.Follow(from);
            UnityEngine.Physics.SyncTransforms();
            var headings = new List<Vector3>();
            for (float pitch = -82.5f; pitch < 90; pitch += 15)
            for (float yaw = 0; yaw < 360; yaw += 15)
            {
                float elevation = pitch * Mathf.Deg2Rad,
                    azimuth = yaw * Mathf.Deg2Rad;
                Vector3 horizontal =
                    layout.Across * Mathf.Cos(azimuth) + layout.Normal * Mathf.Sin(azimuth);
                headings.Add(
                    horizontal * Mathf.Cos(elevation) + layout.Upright * Mathf.Sin(elevation)
                );
            }
            int sampled = 0;
            for (int x = 0; x < 9; x++)
            for (int y = 0; y < 7; y++)
            for (int z = 0; z < 11; z++)
            {
                var eye = layout.Point(
                    20 + (x + .37f) / 9,
                    14 + (y + .63f) / 7,
                    (z + .43f) * 2 / 11
                );
                if (UnityEngine.Physics.CheckSphere(eye, .72f, ~0, QueryTriggerInteraction.Ignore))
                    continue;
                var clear = new List<Vector3>();
                bool pair = false;
                foreach (var direction in headings)
                {
                    if (
                        UnityEngine.Physics.SphereCast(
                            eye,
                            .7f,
                            direction,
                            out _,
                            60,
                            ~0,
                            QueryTriggerInteraction.Ignore
                        )
                    )
                        continue;
                    // A 28–50 degree separation fits inside the 57 degree vertical
                    // field at its bisector, independently of roll or aspect.
                    pair = clear.Any(other =>
                    {
                        float dot = Vector3.Dot(other, direction);
                        return dot > .643f && dot < .882f;
                    });
                    if (pair)
                        break;
                    clear.Add(direction);
                }
                Assert.IsTrue(
                    pair,
                    $"No separated pair of 60 m paths from sample {x}/{y}/{z} at {eye}"
                );
                sampled++;
            }
            Assert.Greater(sampled, 250);
            Debug.Log($"Repeated weave sampled {sampled} open player positions across two layers.");
        }

        [Test]
        public void JunctionDrawsOnlySourceMeshesAndTheirMaterialSections()
        {
            var assets = _root.GetComponent<InteriorAssets>();
            Assert.AreEqual(3, assets.Frontages.Length);
            Assert.AreEqual(9, assets.Walls.Length);
            var sources = new HashSet<Mesh>(
                assets.Frontages.Concat(assets.Walls).Concat(assets.Reveals)
            );
            foreach (var piece in _route.Junction.GetComponentsInChildren<MeshFilter>(true))
            {
                Assert.That(sources.Contains(piece.sharedMesh), Is.True, piece.name);
                Assert.That(
                    (piece.transform.lossyScale - Vector3.one).magnitude,
                    Is.LessThan(0.0001f)
                );
            }
            Assert.True(
                _route.World.EnterAt(M0Corridor.Origin, Vector3.zero, Quaternion.identity, false)
            );
            _route.Junction.gameObject.SetActive(false);
            var gloveModel = _route.View.transform.Find("Explorer's gloves");
            var authoredGloves = Resources
                .Load<GameObject>("ExplorerGlove")
                .GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var gloves = authoredGloves
                .Select(source =>
                {
                    var instance = gloveModel.Find(source.name).GetComponent<SkinnedMeshRenderer>();
                    Assert.That(instance.sharedMesh, Is.SameAs(source.sharedMesh));
                    return (Renderer)instance;
                })
                .ToArray();
            Assert.That(gloves.Length, Is.EqualTo(2));
            var visible = _route
                .GetComponentsInChildren<Renderer>()
                .Where(renderer =>
                    renderer.enabled
                    && !gloves.Contains(renderer)
                    && renderer.bounds.SqrDistance(Vector3.zero) < 150f * 150f
                    && renderer != _route.World.Objects.Single().Body.GetComponent<Renderer>()
                );
            Assert.IsEmpty(visible);
            var crossings = _route
                .Network.Endpoints.Where(e =>
                    e.Node.Place == "corridor" && e.Target.Node.Place == "corridor"
                )
                .ToArray();
            Assert.AreEqual(24, crossings.Length);
            Assert.AreEqual(8, crossings.Select(e => e.Node).Distinct().Count());
            foreach (var endpoint in crossings)
            {
                var from = CellGraph.Cells.Single(c => c.ToString() == endpoint.Node.Stage);
                var to = CellGraph.Cells.Single(c => c.ToString() == endpoint.Target.Node.Stage);
                Assert.True(CellGraph.ShareFace(from, to));
                Assert.That(
                    Vector3.Distance(endpoint.Frame.position, endpoint.Target.Frame.position),
                    Is.LessThan(0.001f)
                );
                Assert.That(
                    Vector3.Dot(endpoint.Frame.forward, endpoint.Target.Frame.forward),
                    Is.LessThan(-0.999f)
                );
            }
        }

        [Test]
        public void AllSixDirectionsContinueWithTheSameSpacingWhenGeometryStreams()
        {
            var junction = _route.Junction;
            Assert.True(
                _route.World.EnterAt(M0Corridor.Origin, Vector3.zero, Quaternion.identity, false)
            );
            var cols = junction.GetComponentsInChildren<MeshCollider>();
            var horizon = cols.Where(c => c.name.StartsWith("远处的", StringComparison.Ordinal))
                .ToArray();
            Assert.AreEqual(6, horizon.Length);
            int directions = 0;
            foreach (float index in new[] { 0f, 1f, 3f, -4f, 107f, -1053f })
            {
                var eye = junction.Point(
                    0,
                    index * HistoryJunction.Spacing,
                    -index * HistoryJunction.Spacing,
                    index * HistoryJunction.Spacing
                );
                junction.Follow(eye);
                UnityEngine.Physics.SyncTransforms();
                foreach (var dir in Directions())
                {
                    Assert.True(
                        horizon.Any(c => c.Raycast(new Ray(eye, dir), out _, 280f)),
                        "Unenclosed at " + eye + " " + dir
                    );
                    directions++;
                }
                for (int site = 0; site < 3; site++)
                    foreach (int sign in new[] { -1, 1 })
                    foreach (int lane in new[] { 0, 1 })
                    {
                        var turn = HistoryJunction.BankRotation(site);
                        var p = eye + turn * Vector3.right * (lane * HistoryJunction.Spacing);
                        var hits = UnityEngine.Physics.SphereCastAll(
                            p,
                            .35f,
                            turn * Vector3.forward * sign,
                            23
                        );
                        Assert.IsFalse(
                            hits.Any(hit =>
                                hit.collider.transform.IsChildOf(junction.VisibleFabric)
                            ),
                            "Parallel passage blocked at " + p
                        );
                    }
            }
            // The same near physical surface remains fixed on either side of a streaming seam.
            var look = junction.Point(0, 10, 10, 20);
            float Hit(float position)
            {
                var eye = junction.Point(0, 0, 0, position);
                junction.Follow(eye);
                UnityEngine.Physics.SyncTransforms();
                var ray = new Ray(
                    junction.Point(0, 0, 0, 20),
                    (look - junction.Point(0, 0, 0, 20)).normalized
                );
                Assert.True(UnityEngine.Physics.Raycast(ray, out var hit, 16));
                return hit.distance;
            }
            Assert.That(Mathf.Abs(Hit(19.99f) - Hit(20.01f)), Is.LessThan(.004f));
            Debug.Log(
                "Infinite interior: "
                    + directions
                    + " enclosed directions and 72 capsule-width sweeps."
            );
        }

        [Test]
        public void EachFiberKeepsItsEarliestAndLatestEpochOutsideTheDefinedHistory()
        {
            for (int site = 0; site < 3; site++)
                foreach (int direction in new[] { -1, 1 })
                    for (int i = -20; i <= 20; i++)
                    {
                        int step = i * direction;
                        Assert.AreEqual(
                            Mathf.Clamp(step, 0, DestinationHistory.StageCount - 1),
                            ReferenceFiberLayout.EpochAt(site, step, step - 2, 2 * (step - 2))
                        );
                    }
        }

        [Test]
        public void RebasingBeyondBothEndsPreservesTheOriginalAgeOnTheWayBack()
        {
            var layout = new GameObject(
                "Unbounded history test"
            ).AddComponent<ReferenceFiberLayout>();
            layout.transform.SetParent(_root.transform, false);
            layout.Build(null);
            for (int site = 0; site < 3; site++)
            {
                var start = layout.SliceCenter(site);
                var direction = layout.EpochStep(site);
                foreach (int sign in new[] { -1, 1 })
                {
                    var far = start + direction * (45 * sign);
                    var shift = layout.Rebase(far);
                    Assert.That(shift.sqrMagnitude, Is.GreaterThan(1));
                    Assert.That((far - shift).magnitude, Is.LessThan(350));
                    Assert.AreEqual(sign, layout.BoundaryAt(site, far - shift));
                    Assert.AreEqual(0, layout.BoundaryAt(site, start - shift));
                    var back = layout.Rebase(start - shift);
                    var physicalStart = start - shift - back;
                    Assert.That(
                        (physicalStart + layout.OriginOffset - start).magnitude,
                        Is.LessThan(.02f)
                    );
                    Assert.AreEqual(0, layout.BoundaryAt(site, physicalStart));
                    layout.ResetAddress();
                }
            }
        }

        private void ConfigureShapedCorridor()
        {
            var assets = _root.GetComponent<InteriorAssets>();
            assets.SceneSlices = HistoryJunction
                .Places.SelectMany(place =>
                    Enumerable
                        .Range(0, DestinationHistory.StageCount)
                        .Select(age =>
                            AssetDatabase.LoadAssetAtPath<GameObject>(
                                $"Assets/External/Interior/slice-{place}-{DestinationHistory.AssetSuffix(age)}.prefab"
                            )
                        )
                )
                .ToArray();
            assets.FiberMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/External/Interior/layout-fiber.mat"
            );
            var old = _root;
            old.SetActive(false);
            _root = new GameObject("Shaped corridor integration test");
            _route = _root.AddComponent<M0Corridor>();
            _route.ConfigureInterior(
                assets,
                AssetDatabase.LoadAssetAtPath<GameObject>(M0Corridor.StationAssetPath),
                false
            );
            old.transform.SetParent(_root.transform, true);
        }

        [UnityTest]
        public IEnumerator DistantAisleCrossesTheSameSharedFaceBothWays()
        {
            ConfigureShapedCorridor();
            var layout = _route.Junction.Layout;
            var world = _route.World;
            var center = layout.Point(1.25f, .25f, .5f);
            Assert.That((layout.DistantAisle(center) - center).magnitude, Is.LessThan(.001f));
            var edge = _route.Network.Endpoints.Single(d => d.Id == "outer-aisle-0-1-10-out");
            Assert.False(edge.Open);
            Assert.True(
                world.EnterAt(
                    M0Corridor.Origin,
                    center + layout.Across * 8f,
                    Quaternion.LookRotation(layout.Across, layout.Upright),
                    false
                ),
                world.Feedback
            );
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.True(edge.Open);
            Assert.That(
                (edge.Frame.position - center - layout.Across * 10f).magnitude,
                Is.LessThan(.01f)
            );
            _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), .02f);
            for (int i = 0; i < 30 && world.Session.CurrentNode.Equals(M0Corridor.Origin); i++)
                yield return new WaitForFixedUpdate();
            Assert.AreEqual(edge.Target.Node, world.Session.CurrentNode, world.Feedback);
            _route.Motor.Read(new OperationIntent(Vector2.down, Vector2.zero), .02f);
            for (int i = 0; i < 30 && !world.Session.CurrentNode.Equals(M0Corridor.Origin); i++)
                yield return new WaitForFixedUpdate();
            Assert.AreEqual(M0Corridor.Origin, world.Session.CurrentNode, world.Feedback);
        }

        [Test]
        public void OpeningsMapMovementInMetresIntoThePlayableDestination()
        {
            for (int site = 0; site < 3; site++)
            {
                var peek = _route.Junction.Study(site);
                _route.Journey.PreparePeek(peek);
                var node = _route.World.Node(peek.Target);
                Assert.That((node.Frame.lossyScale - Vector3.one).magnitude, Is.LessThan(0.0001f));
                var eye = peek.transform.position - peek.transform.forward;
                foreach (
                    var step in new[] { Vector3.right * 0.85f, Vector3.up, Vector3.forward * 2 }
                )
                {
                    var expected = peek.DestinationRotation * step;
                    var actual =
                        peek.MapPoint(eye + peek.transform.rotation * step) - peek.MapPoint(eye);
                    Assert.That((actual - expected).magnitude, Is.LessThan(0.002f));
                }
                if (site == 0)
                    Assert.That(
                        node.Frame.InverseTransformPoint(peek.DestinationEye).magnitude,
                        Is.GreaterThan(35)
                    );
            }
        }

        [Test]
        public void CabinViewsUseOneRigidEyeAndClipAtTheOccupiedHullInterior()
        {
            var room = new GameObject("Station crossing").AddComponent<HistoryPeek>();
            room.transform.SetParent(_root.transform, false);
            room.Site = 1;
            room.Stage = 2;
            room.Volume = true;
            room.transform.rotation = ReferenceFiberLayout.FrameRotation;
            room.CreateSurface(
                AssetDatabase.LoadAssetAtPath<Material>("Assets/Hyperway/Settings/M0Portal.mat")
            );
            var assets = _root.GetComponent<InteriorAssets>();
            assets.WorldSky = Shader.Find("Hyperway/DestinationSky");
            assets.WorldGround = Shader.Find("Hyperway/DestinationLandscape");
            assets.StationWindow = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/External/Interior/habitat-window.mat"
            );
            var camera = _route.View;
            foreach (
                Vector3 direction in new[]
                {
                    Vector3.up,
                    Vector3.down,
                    Vector3.forward,
                    Vector3.back,
                    Vector3.left,
                    Vector3.right,
                }
            )
            {
                Vector3 eye = room.transform.position + room.transform.rotation * direction * 90f;
                camera.transform.SetPositionAndRotation(
                    eye,
                    Quaternion.LookRotation(room.transform.position - eye)
                );
                _route.Journey.PreparePeek(room, 96);
                var frame = _route.World.Node(room.Target).Frame;
                var lens = room.SceneCamera;
                var face = room.transform.TransformPoint(
                    Vector3.Scale(direction, ReferenceFiberLayout.SliceHalf)
                );
                var entrance = room.MapPoint(face);
                var local = frame.InverseTransformPoint(entrance);
                Assert.That(local.x, Is.InRange(-13f, 12f));
                Assert.That(local.y, Is.InRange(1.6f, 11.6f));
                Assert.That(local.z, Is.InRange(-13.4f, 12.2f));
                Assert.Less(Vector3.Distance(room.MapPoint(eye), lens.transform.position), .003f);
                var centre = lens.WorldToViewportPoint(entrance);
                Assert.Less(Vector2.Distance(centre, new Vector2(.5f, .5f)), .002f);
                Assert.That(centre.z, Is.EqualTo(lens.nearClipPlane).Within(.003f));
                var side =
                    room.transform.rotation
                    * (Mathf.Abs(direction.x) > .5f ? Vector3.forward : Vector3.right);
                var nearMark = entrance + lens.transform.forward * 1f;
                var farMark = entrance + lens.transform.forward * 15f;
                var nearBefore = lens.WorldToViewportPoint(nearMark);
                var farBefore = lens.WorldToViewportPoint(farMark);
                camera.transform.position += side * 8f;
                _route.Journey.PreparePeek(room, 96);
                var nearShift = (Vector2)(lens.WorldToViewportPoint(nearMark) - nearBefore);
                var farShift = (Vector2)(lens.WorldToViewportPoint(farMark) - farBefore);
                Assert.Greater(
                    (nearShift - farShift).magnitude,
                    .01f,
                    "foreground/background parallax"
                );
                Assert.Less(Vector3.Distance(room.MapPoint(face), entrance), .002f);
                var hull = frame
                    .GetComponentsInChildren<Renderer>()
                    .Single(r => r.name == "station.gallery.pressure-arc");
                Assert.IsTrue(
                    hull.enabled
                        && (room.SceneCamera.cullingMask & (1 << hull.gameObject.layer)) != 0
                );
                Assert.NotNull(
                    frame
                        .GetComponentInChildren<DestinationEnvironment>(true)
                        .transform.Find("Sealed gallery inner liner")
                );
            }
            var half = ReferenceFiberLayout.SliceHalf;
            var seam = room.transform.TransformPoint(new Vector3(half.x, half.y, 0));
            var diagonal = room.transform.right + room.transform.up;
            camera.transform.SetPositionAndRotation(
                seam + diagonal * 28f,
                Quaternion.LookRotation(-diagonal)
            );
            _route.Journey.PreparePeek(room, 512);
            var eyes = _route.World.Node(room.Target).Frame.GetComponentsInChildren<Camera>(true);
            var sideEye = eyes.Single(c => c.name == "World beyond " + room.Target + " face 0");
            var topEye = eyes.Single(c => c.name == "World beyond " + room.Target + " face 2");
            var origin = room.MapPoint(camera.transform.position);
            var entry = room.MapPoint(seam);
            foreach (float offset in new[] { 0f, 3f, 18f })
            {
                var point = entry + (entry - origin).normalized * offset;
                Assert.Less(
                    Vector2.Distance(sideEye.WorldToViewportPoint(point), new Vector2(.5f, 1)),
                    .003f
                );
                Assert.Less(
                    Vector2.Distance(topEye.WorldToViewportPoint(point), new Vector2(1, .5f)),
                    .003f
                );
            }
        }

        [Test]
        public void NoDestinationAddsAnObservationStructure()
        {
            for (int site = 0; site < 3; site++)
            {
                var peek = _route.Junction.Study(site);
                _route.Journey.PreparePeek(peek);
                Assert.IsNull(_route.World.Node(peek.Target).Frame.Find("场景边缘观察处"));
            }
        }

        [Test]
        public void FrontAndOverheadViewsReachTheWholeMetricSite()
        {
            for (int site = 0; site < 3; site++)
            {
                int epoch = site == 0 ? 0 : 2;
                string asset =
                    "Assets/External/Interior/slice-"
                    + HistoryJunction.Places[site]
                    + "-"
                    + epoch
                    + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
                Assert.NotNull(
                    prefab,
                    "Build the layout before checking the complete site geometry: " + asset
                );
                var at = new Vector3(800, 300, 900);
                var cut = UnityEngine.Object.Instantiate(
                    prefab,
                    at,
                    Quaternion.identity,
                    _root.transform
                );
                var collider = cut.GetComponent<MeshCollider>();
                Assert.That(cut.transform.lossyScale, Is.EqualTo(Vector3.one));
                Assert.NotNull(collider.sharedMesh);
                Assert.IsEmpty(
                    cut.GetComponentsInChildren<Renderer>(true),
                    "A crossing must only draw the camera view of the complete destination"
                );
                Assert.Greater(collider.sharedMesh.bounds.size.magnitude, 38f, asset);
                var original = _root.GetComponent<InteriorAssets>();
                var station = AssetDatabase.LoadAssetAtPath<GameObject>(
                    M0Corridor.StationAssetPath
                );
                var expected = new Bounds();
                bool first = true;
                var toSpace = Matrix4x4
                    .TRS(
                        DestinationHistory.SpaceOrigin(site),
                        DestinationHistory.SpaceRotation(site),
                        Vector3.one
                    )
                    .inverse;
                DestinationHistory.VisitModels(
                    original,
                    station,
                    site,
                    epoch,
                    (model, keep) =>
                    {
                        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                        {
                            if (
                                !keep(renderer.name)
                                || (site == 1 && DestinationHistory.CabinEnvelope(renderer.name))
                                || (
                                    site == 1
                                    && renderer.name.StartsWith(
                                        "station.exterior.",
                                        StringComparison.Ordinal
                                    )
                                )
                                || renderer.bounds.size.magnitude > 180f
                                || renderer.name.Contains("limb")
                                || renderer.name.Contains("star-field")
                                || renderer.name.Contains("storm-sky")
                                || renderer.name == "yongdingmen.reconstruction.visit-plaza"
                                || renderer.name == "ruin.court.pool-bed"
                                || renderer.name == "ruin.tide-court.tidal-flow"
                                || renderer.name.Contains("far-basalt-escarpment")
                            )
                                continue;
                            var mesh = renderer is SkinnedMeshRenderer skin
                                ? skin.sharedMesh
                                : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                            if (mesh == null)
                                continue;
                            float depth = DestinationHistory.SettlementDepth(
                                site,
                                epoch,
                                renderer.name
                            );
                            foreach (var vertex in mesh.vertices)
                            {
                                var point = renderer.transform.TransformPoint(vertex);
                                var v = toSpace.MultiplyPoint3x4(point + Vector3.down * depth);
                                if (first)
                                {
                                    expected = new Bounds(v, Vector3.zero);
                                    first = false;
                                }
                                else
                                    expected.Encapsulate(v);
                            }
                        }
                    }
                );
                Assert.IsFalse(first);
                Assert.Less(
                    Vector3.Distance(expected.min, collider.sharedMesh.bounds.min),
                    .35f,
                    asset
                );
                Assert.Less(
                    Vector3.Distance(expected.max, collider.sharedMesh.bounds.max),
                    .35f,
                    asset
                );
                UnityEngine.Physics.SyncTransforms();
                foreach (
                    var eye in new[]
                    {
                        at + Vector3.back * 77,
                        at + Vector3.up * 89 + Vector3.back * 26,
                    }
                )
                {
                    var frame = Quaternion.LookRotation(at - eye);
                    int samples = 0;
                    float near = float.PositiveInfinity,
                        far = float.NegativeInfinity;
                    for (int x = -9; x <= 9; x++)
                    for (int y = -7; y <= 7; y++)
                    {
                        var target = at + frame * new Vector3(x * 3.4f, y * 2.8f, 0);
                        var ray = new Ray(eye, target - eye);
                        if (!collider.Raycast(ray, out var hit, 190))
                            continue;
                        float depth = Vector3.Dot(hit.point - at, frame * Vector3.forward);
                        near = Mathf.Min(near, depth);
                        far = Mathf.Max(far, depth);
                        samples++;
                    }
                    Assert.Greater(samples, 15, asset);
                    Assert.Greater(
                        far - near,
                        .75f,
                        "Expected overlapping surfaces in depth, " + asset
                    );
                }
            }
        }

        [Test]
        public void EachPlayableSceneIsOnTwoPerpendicularMaterialBundles()
        {
            var junction = _route.Junction;
            Assert.True(
                _route.World.EnterAt(M0Corridor.Origin, Vector3.zero, Quaternion.identity, false)
            );
            for (int site = 0; site < 3; site++)
            {
                Vector3 center = HistoryJunction.Basis * HistoryJunction.Knot(site);
                var hits = UnityEngine
                    .Physics.OverlapSphere(center, .08f)
                    .OfType<BoxCollider>()
                    .Where(c => c.transform.IsChildOf(junction.VisibleFabric))
                    .ToArray();
                Assert.AreEqual(2, hits.Length, HistoryJunction.Labels[site]);
                Assert.That(
                    Mathf.Abs(Vector3.Dot(hits[0].transform.forward, hits[1].transform.forward)),
                    Is.LessThan(.0001f)
                );
                var surface = junction.Study(site).transform.position;
                Assert.Less((surface - center).magnitude, 5.4f);
                var face = junction.Study(site).transform;
                foreach (var member in hits)
                    Assert.Less(
                        Mathf.Abs(Vector3.Dot(face.forward, member.transform.forward)),
                        .0001f
                    );
                Assert.Less(
                    Vector3.ProjectOnPlane(surface - center, face.forward).magnitude,
                    .001f
                );
            }
        }

        [UnityTest]
        public IEnumerator DistantTravelRebasesThePhysicsWithoutChangingItsAddress()
        {
            var j = _route.Junction;
            var world = _route.World;
            var logical = new Vector3(0, 0, HistoryJunction.Repeat * 14 + .75f);
            var start = j.Point(0, logical.x, logical.y, logical.z);
            Assert.True(world.EnterAt(M0Corridor.Origin, start, Quaternion.identity, false));
            var originalItem = world.Objects.Single().Body;
            originalItem.position = start + Vector3.right * 2;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.Less(world.Explorer.position.magnitude, 25);
            Assert.Less((j.Local(0, world.Explorer.position) - logical).magnitude, .012f);
            Assert.That(
                Vector3.Distance(originalItem.position, world.Explorer.position),
                Is.EqualTo(2).Within(.02f)
            );
            world.ResetExperiments();
            Assert.Less(j.Point(0, 0, 0, 0).magnitude, .001f);
        }

        private static IEnumerable<Vector3> Directions()
        {
            yield return Vector3.up;
            yield return Vector3.down;
            for (int site = 0; site < 3; site++)
            {
                var along = HistoryJunction.BankRotation(site) * Vector3.forward;
                yield return along;
                yield return -along;
            }
            for (int i = 0; i < 128; i++)
            {
                float y = 1 - (2 * i + 1) / 128f;
                float r = Mathf.Sqrt(1 - y * y),
                    a = i * 2.39996323f;
                yield return new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a));
            }
        }

        [Test]
        public void ShaftsAndSideOpeningsFitTheExplorerCapsule()
        {
            Assert.True(
                _route.World.EnterAt(M0Corridor.Origin, Vector3.zero, Quaternion.identity, false)
            );
            Assert.True(_route.Junction.gameObject.activeInHierarchy);
            var failures = new List<string>();
            void Clear(Vector3 a, Vector3 b, string label)
            {
                var hits = UnityEngine
                    .Physics.CapsuleCastAll(
                        a + Vector3.up * 0.6f,
                        a - Vector3.up * 0.6f,
                        0.30f,
                        (b - a).normalized,
                        (b - a).magnitude
                    )
                    .Where(hit => hit.collider.attachedRigidbody == null)
                    .Select(hit => hit.collider.transform.parent.name + "/" + hit.collider.name)
                    .Distinct()
                    .ToArray();
                if (hits.Length > 0)
                    failures.Add(label + " " + string.Join(", ", hits));
            }
            for (int site = 0; site < 3; site++)
            {
                Vector3 P(float x, float z) => _route.Junction.Point(site, x, 0, z);
                const float opening = -3.35f;
                Clear(Vector3.zero, P(-4.2f, opening), site + " approach");
                Clear(
                    P(-4.2f, opening),
                    P(HistoryJunction.LaneSpacing, opening),
                    site + " side passage"
                );
                foreach (float lane in new[] { 0f, HistoryJunction.LaneSpacing })
                {
                    Clear(P(lane, -35), P(lane, 0), site + " near length, x=" + lane);
                    Clear(P(lane, 0), P(lane, 35), site + " far length, x=" + lane);
                }
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator BothEdgesOfTheBedroomDoorEnterZeroGravityAndStayLevelHandsOff()
        {
            Transform room = _route.Journey.Room.Frame;
            Rigidbody actor = _route.World.Explorer;
            foreach (float x in new[] { .23f, -.27f, 0f })
            {
                _route.World.ResetExperiments();
                actor.position = room.TransformPoint(new Vector3(-.90f, .90f, -1.70f));
                actor.rotation = Quaternion.Euler(0, 180, 0);
                UnityEngine.Physics.SyncTransforms();
                _route.Journey.Focus();
                for (int i = 0; i < 65; i++)
                    yield return new WaitForFixedUpdate();
                Assert.True(
                    _route.Network.Endpoints.Single(door => door.Id == "bookshelf-out").Open
                );
                actor.position = room.TransformPoint(new Vector3(x, .90f, -2.84f));
                UnityEngine.Physics.SyncTransforms();
                _route.Motor.ResetLook(65);
                _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), .02f);
                for (int i = 0; i < 75 && _route.Journey.InBedroom; i++)
                    yield return new WaitForFixedUpdate();
                Assert.True(
                    _route.Journey.InHistory,
                    $"edge {x}, local {room.InverseTransformPoint(actor.position):F3}"
                );
                float enteredAt = actor.position.y;
                for (int i = 0; i < 12; i++)
                    yield return new WaitForFixedUpdate();
                Assert.That(
                    Mathf.Abs(actor.position.y - enteredAt),
                    Is.LessThan(.015f),
                    "walk-in height while looking down"
                );
                _route.Motor.ClearIntent();
                Assert.AreEqual(
                    Vector3.zero,
                    _route.World.GravityAt(_route.World.Session.CurrentNode, actor.position)
                );
                yield return new WaitForFixedUpdate();
                Vector3 arrival = actor.position;
                for (int i = 0; i < 100; i++)
                    yield return new WaitForFixedUpdate();
                Assert.That(Vector3.Distance(arrival, actor.position), Is.LessThan(.015f));
                Assert.That(actor.velocity.magnitude, Is.LessThan(.015f));
                _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), .02f);
                for (int i = 0; i < 3; i++)
                    yield return new WaitForFixedUpdate();
                Assert.That(
                    actor.velocity.y,
                    Is.LessThan(-1f),
                    "A new forward stroke can intentionally dive"
                );
                _route.Motor.ClearIntent();
                TestContext.WriteLine(
                    $"entry x={x}; hover height={arrival.y:F5} m; initial height={enteredAt:F5} m"
                );
            }
        }

        [UnityTest]
        public IEnumerator BedroomShelfOpensFromThreeMetresAndWhileStandingInItsSwing()
        {
            Rigidbody actor = _route.World.Explorer;
            Transform room = _route.Journey.Room.Frame;
            var door = _route.Network.Endpoints.Single(d => d.Id == "bookshelf-out");
            Assert.False(_route.Journey.WithinBookshelfReach);
            _route.Journey.Focus();
            Assert.False(door.Open);
            foreach (
                var point in new[] { new Vector3(.3f, .9f, .32f), new Vector3(0, .9f, -2.35f) }
            )
            {
                _route.World.ResetExperiments();
                actor.position = room.TransformPoint(point);
                actor.velocity = Vector3.zero;
                UnityEngine.Physics.SyncTransforms();
                Assert.True(_route.Journey.WithinBookshelfReach);
                _route.Journey.Focus();
                for (int i = 0; i < 65; i++)
                    yield return new WaitForFixedUpdate();
                Assert.True(door.Open);
                Vector3 local = room.InverseTransformPoint(actor.position);
                Assert.That(
                    Vector2.Distance(new Vector2(local.x, local.z), new Vector2(point.x, point.z)),
                    Is.LessThan(.12f)
                );
                Assert.That(local.y, Is.InRange(.86f, .96f));
            }
        }

        [UnityTest]
        public IEnumerator OpenBookcaseLeavesAnApproachFromTheFootOfTheBed()
        {
            Transform room = _route.Journey.Room.Frame;
            Rigidbody actor = _route.World.Explorer;
            actor.position = room.TransformPoint(new Vector3(.48f, .90f, .20f));
            actor.rotation = Quaternion.Euler(0, 180, 0);
            UnityEngine.Physics.SyncTransforms();
            _route.Journey.Focus();
            for (int i = 0; i < 75; i++)
                yield return new WaitForFixedUpdate();
            foreach (
                var point in new[]
                {
                    new Vector2(.41f, -1.18f),
                    new Vector2(.17f, -1.62f),
                    new Vector2(-.15f, -1.76f),
                    new Vector2(-.15f, -3.4f),
                }
            )
            {
                for (int i = 0; i < 100 && _route.Journey.InBedroom; i++)
                {
                    Vector3 local = room.InverseTransformPoint(actor.position);
                    var offset = point - new Vector2(local.x, local.z);
                    if (offset.magnitude < .08f)
                        break;
                    // The player faces bedroom-local -Z.
                    _route.Motor.Read(new OperationIntent(-offset.normalized, Vector2.zero), .02f);
                    yield return new WaitForFixedUpdate();
                }
                if (!_route.Journey.InBedroom)
                    break;
                Vector3 reached = room.InverseTransformPoint(actor.position);
                Assert.That(
                    Vector2.Distance(point, new Vector2(reached.x, reached.z)),
                    Is.LessThan(.12f),
                    $"Approach {point} reached {reached}"
                );
            }
            _route.Motor.ClearIntent();
            Assert.True(_route.Journey.InHistory);
        }

        [UnityTest]
        public IEnumerator FallingOutsideBedroomRestoresPlayerWithoutResettingExperiments()
        {
            var world = _route.World;
            Rigidbody actor = world.Explorer;
            actor.position = _route.Journey.Room.Frame.TransformPoint(new Vector3(0, -8, -3.6f));
            actor.transform.position = actor.position;
            UnityEngine.Physics.SyncTransforms();
            actor.velocity = Vector3.down * 35;
            int resets = world.Resets;
            for (int i = 0; i < 20; i++)
                yield return new WaitForFixedUpdate();
            Assert.True(_route.Journey.InBedroom);
            Assert.That(world.Resets, Is.EqualTo(resets));
            Vector3 local = _route.Journey.Room.Frame.InverseTransformPoint(actor.position);
            TestContext.WriteLine($"Recovered on bedroom floor at {local:F3}");
            Assert.That(local.y, Is.InRange(.87f, .94f));
            Assert.That(local.z, Is.InRange(-.1f, 4.1f));
            Assert.That(actor.velocity.magnitude, Is.LessThan(.02f));
        }

        [UnityTest]
        public IEnumerator BookshelfOpensAndPlayerWalksThroughAndBack()
        {
            Assert.That(_route.World.Session.CurrentNode, Is.EqualTo(InteriorJourney.Bedroom));
            Transform room = _route.Journey.Room.Frame;
            _route.World.Explorer.position = room.TransformPoint(
                new Vector3(-0.90f, 0.93f, -1.70f)
            );
            _route.World.Explorer.rotation = Quaternion.Euler(0, 180, 0);
            UnityEngine.Physics.SyncTransforms();
            _route.Journey.Focus();
            for (int i = 0; i < 65; i++)
                yield return new WaitForFixedUpdate();
            var door = _route.Network.Endpoints.Single(d => d.Id == "bookshelf-out");
            Assert.True(door.Open);
            _route.World.Explorer.position = room.TransformPoint(
                new Vector3(-0.18f, 0.94f, -1.94f)
            );
            UnityEngine.Physics.SyncTransforms();
            _route.Motor.Read(new OperationIntent(Vector2.up, Vector2.zero), 0.02f);
            for (
                int i = 0;
                i < 100 && _route.World.Session.CurrentNode.Equals(InteriorJourney.Bedroom);
                i++
            )
                yield return new WaitForFixedUpdate();
            Assert.AreEqual(
                M0Corridor.Origin,
                _route.World.Session.CurrentNode,
                _route.World.Explorer.position + " " + _route.World.Feedback
            );
            for (int i = 0; i < 8; i++)
                yield return new WaitForFixedUpdate();
            _route.Motor.Read(new OperationIntent(Vector2.down, Vector2.zero), 0.02f);
            for (
                int i = 0;
                i < 55 && !_route.World.Session.CurrentNode.Equals(InteriorJourney.Bedroom);
                i++
            )
                yield return new WaitForFixedUpdate();
            Assert.AreEqual(InteriorJourney.Bedroom, _route.World.Session.CurrentNode);
        }

        [Test]
        public void EachTimelineStepsBothDirectionsAndRestoresItsGravityFields()
        {
            var world = _route.World;
            for (int place = 0; place < 3; place++)
            {
                NodeId first = DestinationHistory.Id(place, 0);
                Assert.IsTrue(
                    world.EnterAt(
                        first,
                        world.Node(first).Frame.TransformPoint(DestinationHistory.Landing(place)),
                        Quaternion.identity,
                        true
                    ),
                    world.Feedback
                );
                Vector3 start = world.Explorer.position;
                _route.Journey.SetRegions();
                for (int stage = 1; stage < DestinationHistory.StageCount; stage++)
                {
                    Assert.IsTrue(world.ShiftStage(1), world.Feedback);
                    Assert.AreEqual(DestinationHistory.Id(place, stage), world.Session.CurrentNode);
                }
                for (int stage = DestinationHistory.StageCount - 2; stage >= 0; stage--)
                {
                    Assert.IsTrue(world.ShiftStage(-1), world.Feedback);
                    Assert.AreEqual(DestinationHistory.Id(place, stage), world.Session.CurrentNode);
                }
                Assert.That(
                    world.GravityAt(first, start + Vector3.left * 2),
                    Is.EqualTo(Vector3.up * 9.81f)
                );
                Assert.That(
                    world.GravityAt(first, start + Vector3.right * 2),
                    Is.EqualTo(Vector3.right * 9.81f)
                );
            }
            world.ResetExperiments();
            Assert.IsFalse(_route.Journey.Regions);
        }

        [Test]
        public void ComparisonUsesRegisteredStageMeshesWithoutChangingCollisions()
        {
            var world = _route.World;
            for (int site = 0; site < 3; site++)
            {
                var current = world.Node(DestinationHistory.Id(site, 3));
                var neighbor = world.Node(DestinationHistory.Id(site, 4));
                Assert.True(
                    world.EnterAt(
                        current.Id,
                        current.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.identity,
                        true
                    )
                );
                var colliders = current
                    .Frame.GetComponentsInChildren<Collider>()
                    .Where(c => c.enabled)
                    .ToArray();
                _route.Journey.Focus();
                var overlay = current.Frame.Find("身边构件的相邻时刻");
                Assert.NotNull(overlay);
                Assert.IsEmpty(overlay.GetComponentsInChildren<Collider>());
                var echoes = overlay.GetComponentsInChildren<MeshFilter>();
                var comparisonParts = neighbor
                    .Frame.GetComponentInChildren<DestinationEnvironment>()
                    .transform.Find(DestinationHistory.StructureRoot)
                    .GetComponentsInChildren<MeshFilter>();
                foreach (
                    var part in comparisonParts.Where(p =>
                        p.GetComponent<MeshRenderer>()?.enabled == true
                    )
                )
                {
                    Vector3 position = neighbor.Frame.InverseTransformPoint(
                        part.transform.position
                    );
                    Assert.That(
                        echoes.Any(echo =>
                            echo.sharedMesh == part.sharedMesh
                            && echo.name == part.name
                            && (echo.transform.localPosition - position).sqrMagnitude < .0001f
                        ),
                        Is.True,
                        part.name
                    );
                }
                Assert.That(
                    overlay
                        .GetComponentsInChildren<MeshRenderer>()
                        .Any(r => r.sharedMaterial.shader.name == "Hyperway/HistoryComparison"),
                    Is.True
                );
                _route.Journey.Cancel();
                Assert.False(overlay.gameObject.activeSelf);
                _route.Journey.ObserveStructure();
                var authored = current
                    .Frame.GetComponentInChildren<DestinationEnvironment>()
                    .transform.Find(DestinationHistory.StructureRoot)
                    .GetComponentsInChildren<MeshRenderer>();
                Assert.That(authored.Any(r => r.forceRenderingOff), Is.True, current.Label);
                _route.Journey.ObserveStructure();
                Assert.That(authored.Count(r => r.enabled && !r.forceRenderingOff), Is.EqualTo(1));
                _route.Journey.ObserveStructure();
                Assert.That(authored.Any(r => r.forceRenderingOff), Is.False);
                CollectionAssert.AreEquivalent(
                    colliders,
                    current.Frame.GetComponentsInChildren<Collider>().Where(c => c.enabled)
                );
            }
        }

        [Test]
        public void TimelinePlaysPausesAndRewindsToTheEarliestDefinedStage()
        {
            var world = _route.World;
            for (int site = 0; site < 3; site++)
            {
                var first = world.Node(DestinationHistory.Id(site, 0));
                Assert.True(
                    world.EnterAt(
                        first.Id,
                        first.Frame.TransformPoint(DestinationHistory.Landing(site)),
                        Quaternion.identity,
                        true
                    )
                );
                Assert.False(world.Timeline.Playing);
                world.Timeline.Play(1);
                float interval = (float)world.Timeline.IntervalSeconds;
                world.AdvanceTimeline(interval);
                Assert.That(world.Session.CurrentNode, Is.EqualTo(DestinationHistory.Id(site, 1)));
                Assert.True(world.Timeline.Playing);
                world.Timeline.Pause();
                world.AdvanceTimeline(interval * 2);
                Assert.That(world.Session.CurrentNode, Is.EqualTo(DestinationHistory.Id(site, 1)));
                world.Timeline.Play(-1);
                world.AdvanceTimeline(interval);
                world.AdvanceTimeline(interval);
                Assert.That(world.Session.CurrentNode, Is.EqualTo(first.Id));
                Assert.False(world.Timeline.Playing);
            }
        }

        [TestCase(0f, 1f)]
        [TestCase(1f, 0f)]
        [TestCase(0f, 0f)]
        public void OutdoorEraCanBeRevisitedAfterChangingItsGravity(float x, float y)
        {
            var world = _route.World;
            NodeId era = DestinationHistory.Id(0, 2);
            Vector3 landing = world.Node(era).Frame.TransformPoint(DestinationHistory.Landing(0));
            Assert.True(world.EnterAt(era, landing, Quaternion.identity, true), world.Feedback);
            Vector3 gravity = new Vector3(x, y, 0) * 9.81f;
            world.SetGravity(gravity);

            Assert.True(world.ShiftStage(1), world.Feedback);
            Assert.True(world.ShiftStage(-1), world.Feedback);
            Assert.AreEqual(era, world.Session.CurrentNode);
            Assert.AreEqual(gravity, world.GravityAt(era, world.Explorer.position));
            Assert.True(
                WorldPlacement.Clear(
                    world.Explorer,
                    BodyState.Read(world.Explorer),
                    new HashSet<Rigidbody> { world.Explorer }
                )
            );
            if (gravity != Vector3.zero)
                Assert.That(
                    Vector3.Dot(world.Explorer.rotation * Vector3.up, -gravity.normalized),
                    Is.GreaterThan(0.999f)
                );
        }

        [Test]
        public void ChangingToAZeroGravityEraPreservesTheClearAirbornePose()
        {
            var world = _route.World;
            NodeId first = DestinationHistory.Id(0, 1);
            NodeId second = DestinationHistory.Id(0, 2);
            Vector3 offset = Vector3.up * 45f;
            Vector3 position =
                world.Node(second).Frame.TransformPoint(DestinationHistory.Landing(0)) + offset;
            Assert.True(
                world.EnterAt(second, position, Quaternion.identity, false),
                world.Feedback
            );
            world.SetGravity(Vector3.zero);
            Vector3 source =
                world.Node(first).Frame.TransformPoint(DestinationHistory.Landing(0)) + offset;
            Assert.True(world.EnterAt(first, source, Quaternion.identity, false), world.Feedback);
            world.Explorer.velocity = Vector3.right;

            Assert.True(world.ShiftStage(1), world.Feedback);
            Assert.AreEqual(second, world.Session.CurrentNode);
            Assert.That(Vector3.Distance(world.Explorer.position, position), Is.LessThan(0.01f));
            Assert.That(
                Vector3.Distance(world.Explorer.velocity, Vector3.right),
                Is.LessThan(0.01f)
            );
        }

        [Test]
        public void AllDefinedErasHaveAnActualLandingAndLocalGravity()
        {
            var failed = new List<string>();
            for (int place = 0; place < 3; place++)
            for (int stage = 0; stage < DestinationHistory.StageCount; stage++)
            {
                NodeId id = DestinationHistory.Id(place, stage);
                NodeSpace node = _route.World.Node(id);
                if (
                    !_route.World.EnterAt(
                        id,
                        node.Frame.TransformPoint(DestinationHistory.Landing(place)),
                        Quaternion.identity,
                        true
                    )
                )
                    failed.Add(id + " " + _route.World.Feedback);
                else
                    Assert.That(
                        _route.World.GravityAt(id, _route.World.Explorer.position).y,
                        Is.LessThan(-9f)
                    );
            }
            Assert.IsEmpty(failed, string.Join("\n", failed));
        }
    }

    public sealed class WalkingFloorContacts : MonoBehaviour
    {
        public readonly HashSet<string> Supports = new HashSet<string>();

        private void OnCollisionEnter(Collision collision) => Record(collision);

        private void OnCollisionStay(Collision collision) => Record(collision);

        private void Record(Collision collision)
        {
            for (int index = 0; index < collision.contactCount; index++)
            {
                var contact = collision.GetContact(index);
                if (contact.normal.y > .65f && contact.point.y < transform.position.y - .45f)
                    Supports.Add(collision.collider.name);
            }
        }
    }
}

#endif
