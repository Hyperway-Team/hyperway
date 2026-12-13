using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace Hyperway.World
{
    // Read-only telemetry for external keyboard replays, using the current player camera.
    public sealed class PlayerObservation : MonoBehaviour
    {
        private static float[] Coordinates(Vector3 v) => new[] { v.x, v.y, v.z };

        public IEnumerator Record(
            M0Corridor route,
            ExplorationProfile profile,
            string folder,
            ExplorationTasks gameplay = null,
            RevisitNavigator navigator = null
        )
        {
            Directory.CreateDirectory(folder);
            var navigation = FindObjectOfType<Hyperway.UI.ExplorationHud>();
            var hud = FindObjectOfType<Hyperway.UI.M0Hud>();
            var path = Path.Combine(folder, "pose.json");
            var sights = new Dictionary<string, float[]>();
            float[][] floorPath = null;
            bool open = false;
            float refresh = -1;
            while (true)
            {
                var world = route.World;
                var node = world.Session.CurrentNode;
                var eye = route.View.transform;
                var player = world.Explorer;
                var layout = route.Junction.Layout;
                if (Time.unscaledTime >= refresh)
                {
                    refresh = Time.unscaledTime + 0.7f;
                    sights.Clear();
                    if (route.Journey.InHistory && layout != null)
                    {
                        foreach (
                            var peek in layout.Views.OrderBy(s =>
                                (s.transform.position - eye.position).sqrMagnitude
                            )
                        )
                        {
                            var key = peek.Site + "/" + peek.Stage;
                            if (sights.ContainsKey(key))
                                continue;
                            var direction = (peek.transform.position - eye.position).normalized;
                            if (
                                Mathf.Abs(direction.y) < .94f
                                && layout.TargetSpace(new Ray(eye.position, direction)) == peek
                            )
                                sights[key] = Coordinates(peek.transform.position);
                        }
                    }
                }
                var item = world.Objects.First().Body;
                var from = world.Node(node).Frame;
                var home = route.Journey.Doors.First(d => d.Id == "bookshelf-home");
                var seen = route.Journey.InHistory ? route.Junction.AimedAt(route.View) : null;
                if (
                    route.Journey.InBedroom
                    && (floorPath == null || open != route.Journey.BedroomPassageOpen)
                )
                {
                    open = route.Journey.BedroomPassageOpen;
                    var localGoal = open
                        ? new Vector3(-.17f, .93f, -2.83f)
                        : new Vector3(-.90f, .93f, -1.70f);
                    floorPath = JunctionRecording
                        .BedroomPath(route, route.Journey.Room.Frame.TransformPoint(localGoal))
                        .Select(Coordinates)
                        .ToArray();
                }
                var text = JsonConvert.SerializeObject(
                    new
                    {
                        focused = Application.isFocused,
                        w = UnityEngine.Input.GetKey(KeyCode.W),
                        a = UnityEngine.Input.GetKey(KeyCode.A),
                        frame = Time.frameCount,
                        node = node.ToString(),
                        age = world.Node(node).StageOrder,
                        p = Coordinates(player.position),
                        local = Coordinates(from.InverseTransformPoint(player.position)),
                        eye = Coordinates(eye.position),
                        forward = Coordinates(eye.forward),
                        vel = Coordinates(player.velocity),
                        item = Coordinates(item.position),
                        held = world.HeldBody == item,
                        gripClosure = route.Carry.GripClosure,
                        gripSide = world.HeldBody == null ? "none"
                        : route.Carry.PrimaryHand == Hyperway.Input.GripHand.Left ? "left"
                        : "right",
                        supportGrip = route.Carry.SupportGrip,
                        leftClosure = route.Carry.LeftClosure,
                        rightClosure = route.Carry.RightClosure,
                        leftSleeveMidViewport = Coordinates(
                            route.Carry.SleeveViewport(Hyperway.Input.GripHand.Left, false)
                        ),
                        rightSleeveMidViewport = Coordinates(
                            route.Carry.SleeveViewport(Hyperway.Input.GripHand.Right, false)
                        ),
                        leftSleeveNearViewport = Coordinates(
                            route.Carry.SleeveViewport(Hyperway.Input.GripHand.Left, true)
                        ),
                        rightSleeveNearViewport = Coordinates(
                            route.Carry.SleeveViewport(Hyperway.Input.GripHand.Right, true)
                        ),
                        leftPalmViewport = Coordinates(
                            route.Carry.PalmViewport(Hyperway.Input.GripHand.Left)
                        ),
                        rightPalmViewport = Coordinates(
                            route.Carry.PalmViewport(Hyperway.Input.GripHand.Right)
                        ),
                        leftWristViewport = Coordinates(
                            route.Carry.WristViewport(Hyperway.Input.GripHand.Left)
                        ),
                        rightWristViewport = Coordinates(
                            route.Carry.WristViewport(Hyperway.Input.GripHand.Right)
                        ),
                        leftKnuckleViewport = Coordinates(
                            route.Carry.KnuckleViewport(Hyperway.Input.GripHand.Left)
                        ),
                        rightKnuckleViewport = Coordinates(
                            route.Carry.KnuckleViewport(Hyperway.Input.GripHand.Right)
                        ),
                        holdKey = UnityEngine.Input.GetKey(KeyCode.E),
                        mapVisible = navigation != null && navigation.MapVisible,
                        dynamicItem = !item.isKinematic,
                        itemVelocity = Coordinates(item.velocity),
                        itemId = item.GetInstanceID(),
                        open = route.Journey.BedroomPassageOpen,
                        home = Coordinates(home.Frame.position),
                        homeForward = Coordinates(home.Frame.forward),
                        shelves = Coordinates(route.Journey.Room.Frame.position),
                        guiding = navigation != null && navigation.Guiding,
                        nextHome = navigation?.GuidanceTarget is Vector3 guide
                            ? Coordinates(guide)
                            : null,
                        origin = Coordinates(route.Junction.Point(0, 0, 0, 0)),
                        shafts = Enumerable
                            .Range(0, 6)
                            .Select(i =>
                                Coordinates(
                                    route.Junction.Point(i / 2, 0, 0, i % 2 == 0 ? 30f : -30f)
                                )
                            )
                            .ToArray(),
                        floorPath,
                        sights,
                        aim = seen == null ? "" : seen.Site + "/" + seen.Stage,
                        history = route.Journey.Selecting,
                        timeline = world.Timeline.Direction,
                        gravity = Coordinates(world.Session.Gravity(node)),
                        regions = route.Journey.Regions,
                        music = profile.MusicLevel,
                        handbook = hud?.HandbookMode,
                        openTask = hud?.OpenTaskId,
                        handbookScroll = hud?.HandbookScroll,
                        experience = profile.Experience,
                        rank = profile.Rank,
                        tasksCompleted = profile.CompletedTaskCount,
                        taskFeedback = gameplay?.Feedback,
                        navigationActive = navigator?.Active == true,
                        navigationArrived = navigator?.Arrived == true,
                        navigationStatus = navigator?.Status,
                        exits = profile.RecentExits.Count,
                        bookmarks = profile.Bookmarks.Count,
                        hint = route.Journey.Hint(),
                        feedback = world.Feedback,
                    }
                );
                File.WriteAllText(path, text);
                yield return new WaitForSecondsRealtime(.07f);
            }
        }
    }
}
