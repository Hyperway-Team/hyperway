using System;
using System.Collections.Generic;
using UnityEngine;
using PhysicsApi = UnityEngine.Physics;

namespace Hyperway.World
{
    /// <summary>Resolves authored points against the active epoch and observes actual world state.</summary>
    public sealed class ExplorationTasks
    {
        private sealed class EpochState
        {
            public ObjectBinding Item;
            public Vector3? Lookout;
            public Vector3? WalkTo;
            public Vector3? Target;
            public (Renderer Part, Vector3 Point)[] Landmarks;
            public bool WasSuspended;
            public float SettledFor;
        }

        private readonly ExplorationProfile _profile;
        private readonly M0Corridor _route;
        private readonly Dictionary<NodeId, EpochState> _epochs =
            new Dictionary<NodeId, EpochState>();
        private RuntimeWorld World => _route.World;
        private NodeId _observedNode;
        private Vector3 _previousPosition;
        private float _distance;
        private float _feedbackUntil;
        private string _feedback;
        private readonly RaycastHit[] _sightHits = new RaycastHit[24];
        private int _shownClues;
        private float _clueUntil;
        private string _clue;

        public string Feedback => Time.unscaledTime < _feedbackUntil ? _feedback : null;
        public NodeId Current => World.Session.CurrentNode;
        private Vector3 Eye =>
            World.Explorer.position + World.Explorer.rotation * _route.View.transform.localPosition;

        public ExplorationTasks(M0Corridor route, ExplorationProfile profile)
        {
            _route = route;
            _profile = profile;
            World.ResetPerformed += ForgetPhysicalSteps;
        }

        public void Observe(float elapsedSeconds)
        {
            NodeId node = Current;
            Vector3 player = World.Explorer.position;
            _profile.Visit(node);
            if (!node.Equals(_observedNode))
            {
                _observedNode = node;
                _previousPosition = player;
                _distance = 0;
                _shownClues = 0;
                _clueUntil = 0;
            }
            float step = Vector3.Distance(player, _previousPosition);
            // A stage transition, recovery or floating origin adjustment is not a walk.
            if (step < 1f)
                _distance += step;
            _previousPosition = player;

            if (!ExplorationTaskCatalog.TryGet(node, out ExplorationTaskSet tasks))
                return;

            EpochState state = Prepare(tasks);
            if (
                !_profile.CompletedTask(tasks.ObservationId)
                && Near(player, state.Lookout, 1.25f)
                && SeesLandmarks(state, Eye)
            )
                ObserveLandmark(tasks);

            if (_distance >= 1.5f && Near(player, state.WalkTo, .85f))
                Award(tasks.JourneyId, "移动", ExplorationTaskCatalog.WalkExperience);

            if (!_profile.CompletedTask(tasks.ExperimentId) && state.Item != null)
                ObserveObject(tasks, state, elapsedSeconds);
        }

        private void ObserveLandmark(ExplorationTaskSet tasks)
        {
            if (!tasks.IsTowerComparison)
            {
                Award(tasks.ObservationId, "观察", ExplorationTaskCatalog.ObserveExperience);
                return;
            }

            if (
                _profile.ReachTaskCheckpoint(
                    ExplorationTaskCatalog.ComparisonCheckpoint(tasks.Node)
                )
            )
                Show("已记录城楼位置，可前往另一时刻对照。");
            if (
                _profile.TaskCheckpoint(
                    ExplorationTaskCatalog.ComparisonCheckpoint(ExplorationTaskCatalog.TowerPresent)
                )
                && _profile.TaskCheckpoint(
                    ExplorationTaskCatalog.ComparisonCheckpoint(ExplorationTaskCatalog.TowerAbsent)
                )
            )
                Award(
                    tasks.ObservationId,
                    "城楼原来在哪？",
                    ExplorationTaskCatalog.ComparisonExperience
                );
        }

        private void ObserveObject(ExplorationTaskSet tasks, EpochState state, float elapsed)
        {
            Rigidbody item = state.Item.Body;
            if (item.isKinematic || !World.Session.Object(tasks.ObjectId).Node.Equals(tasks.Node))
            {
                state.SettledFor = 0;
                return;
            }

            bool released = World.HeldBody != item;
            Vector3 center = item.worldCenterOfMass;
            Vector3 gravity = World.GravityAt(tasks.Node, center);
            Vector3 up = World.Node(tasks.Node).Frame.up;
            if (tasks.Result == TaskObjectResult.Reversed)
            {
                if (
                    released
                    && Vector3.Dot(gravity, up) > 8
                    && state.Target.HasValue
                    && Vector3.Distance(center, state.Target.Value) < 1.2f
                    && Vector3.Dot(item.velocity, up) > .5f
                )
                    Award(tasks.ExperimentId, "重力反转", ExplorationTaskCatalog.ObjectExperience);
                return;
            }

            if (tasks.Result == TaskObjectResult.SuspendedAndRecovered)
            {
                if (
                    released
                    && gravity.sqrMagnitude < .01f
                    && state.Target.HasValue
                    && Vector3.Distance(center, state.Target.Value) < 1.45f
                )
                {
                    if (!state.WasSuspended)
                        Show("滤芯已悬浮。抓回道路侧，再恢复重力放稳。");
                    state.WasSuspended = true;
                }
                if (!state.WasSuspended)
                    return;
            }

            Vector3? goal =
                tasks.Result == TaskObjectResult.SuspendedAndRecovered
                    ? World.Session.Object(tasks.ObjectId).InitialState.Position
                    : state.Target;
            bool settled =
                released
                && goal.HasValue
                && PlanarDistance(center, goal.Value, up) < .8f
                && Mathf.Abs(Vector3.Dot(center - goal.Value, up)) < .65f
                && Vector3.Dot(gravity, up) < -8
                && item.velocity.sqrMagnitude < .07f
                && item.angularVelocity.sqrMagnitude < .24f
                && WorldPlacement.Support(center, up, .48f);
            state.SettledFor = settled ? state.SettledFor + elapsed : 0;
            if (state.SettledFor >= .35f)
                Award(tasks.ExperimentId, "物体操作", ExplorationTaskCatalog.ObjectExperience);
        }

        private EpochState Prepare(ExplorationTaskSet tasks)
        {
            if (_epochs.TryGetValue(tasks.Node, out EpochState state))
                return state;

            Transform frame = World.Node(tasks.Node).Frame;
            state = new EpochState
            {
                Lookout = Ground(frame, tasks.Lookout),
                Landmarks = BindLandmarks(frame, tasks.ObservationTargets),
                WalkTo = Ground(frame, tasks.WalkTo),
                Target =
                    tasks.Result == TaskObjectResult.Reversed
                        ? frame.TransformPoint(tasks.ObjectTarget)
                        : Ground(frame, tasks.ObjectTarget),
            };

            Vector3? home = Ground(frame, tasks.ObjectHome);
            if (home.HasValue)
            {
                state.Item = _route.CreateCartridge(
                    tasks.ObjectId,
                    tasks.Node,
                    home.Value + frame.up * .28f
                );
                World.AddExplorationObject(state.Item);
                PhysicsApi.SyncTransforms();
            }
            _epochs.Add(tasks.Node, state);
            return state;
        }

        private static (Renderer, Vector3)[] BindLandmarks(
            Transform frame,
            IReadOnlyList<ObservationTarget> targets
        )
        {
            var bindings = new (Renderer, Vector3)[targets.Count];
            var parts = frame.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                bindings[i] = (
                    Array.Find(parts, part => part.name == target.Part),
                    frame.TransformPoint(target.Point)
                );
            }
            return bindings;
        }

        private bool SeesLandmarks(EpochState state, Vector3 eye)
        {
            foreach (var target in state.Landmarks)
            {
                if (
                    target.Part == null
                    || !target.Part.enabled
                    || !target.Part.gameObject.activeInHierarchy
                    || target.Part.bounds.SqrDistance(target.Point) > .1f
                    || !SeesSurface(eye, target.Point, target.Part.transform)
                )
                    return false;
            }
            return state.Landmarks.Length != 0;
        }

        private bool SeesSurface(Vector3 eye, Vector3 point, Transform feature)
        {
            Vector3 ray = point - eye;
            int count = PhysicsApi.RaycastNonAlloc(
                eye,
                ray.normalized,
                _sightHits,
                ray.magnitude - .015f,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            RaycastHit[] hits = _sightHits;
            if (count == _sightHits.Length)
            {
                hits = PhysicsApi.RaycastAll(
                    eye,
                    ray.normalized,
                    ray.magnitude - .015f,
                    ~0,
                    QueryTriggerInteraction.Ignore
                );
                count = hits.Length;
            }
            RaycastHit nearest = default;
            float min = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hits[i];
                if (
                    hit.rigidbody == World.Explorer
                    || hit.rigidbody == World.HeldBody && hit.rigidbody != null
                )
                    continue;
                if (hit.distance < min)
                {
                    nearest = hit;
                    min = hit.distance;
                }
            }
            return nearest.collider == null || nearest.transform == feature;
        }

        public string NearbyClue(float now)
        {
            if (
                !ExplorationTaskCatalog.TryGet(Current, out var tasks)
                || !_epochs.TryGetValue(Current, out var state)
            )
                return null;
            if (now < _clueUntil)
                return _clue;

            Vector3 position = World.Explorer.position;
            Vector3 eye = Eye;
            if (
                (_shownClues & 1) == 0
                && Near(position, state.Lookout, 2.5f)
                && SeesLandmarks(state, eye)
            )
                return RevealClue(1, now, "观察线索　" + tasks.ObservationTitle);
            if ((_shownClues & 2) == 0 && Near(position, state.WalkTo, 3.2f))
                return RevealClue(2, now, "通路线索　" + tasks.JourneyTitle);
            if (
                (_shownClues & 4) == 0
                && state.Item != null
                && World.Session.Object(tasks.ObjectId).Node.Equals(Current)
                && (position - state.Item.Body.position).sqrMagnitude < 12.25f
                && SeesSurface(eye, state.Item.Body.worldCenterOfMass, state.Item.Body.transform)
            )
                return RevealClue(4, now, "滤芯实验　" + tasks.ExperimentTitle);
            return null;
        }

        private string RevealClue(int clue, float now, string label)
        {
            _shownClues |= clue;
            _clue = label;
            _clueUntil = now + 2.8f;
            return label;
        }

        private static Vector3? Ground(Transform frame, Vector3 local)
        {
            Vector3 up = frame.up;
            Vector3 origin = frame.TransformPoint(local) + up * .8f;
            float distance = float.PositiveInfinity;
            Vector3? foot = null;
            foreach (
                RaycastHit hit in PhysicsApi.RaycastAll(
                    origin,
                    -up,
                    2.5f,
                    ~0,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                if (
                    hit.distance < distance
                    && hit.rigidbody == null
                    && hit.transform.IsChildOf(frame)
                    && Vector3.Dot(hit.normal, up) > .65f
                )
                {
                    distance = hit.distance;
                    foot = hit.point;
                }
            }
            return foot;
        }

        private static bool Near(Vector3 player, Vector3? ground, float radius) =>
            ground.HasValue
            && (player - ground.Value - Vector3.up * .9f).sqrMagnitude <= radius * radius;

        private static float PlanarDistance(Vector3 from, Vector3 to, Vector3 up) =>
            Vector3.ProjectOnPlane(from - to, up).magnitude;

        public Vector3? Hint(ExplorationTaskSet tasks, int activity)
        {
            if (!Current.Equals(tasks.Node))
                return null;
            EpochState state = Prepare(tasks);
            if (activity == 0)
                return state.Lookout;
            if (activity == 1)
                return state.WalkTo;
            if (state.Item == null)
                return null;

            var item = World.Session.Object(tasks.ObjectId);
            if (!item.Node.Equals(tasks.Node))
                return item.InitialState.Position;
            return World.HeldBody == state.Item.Body && state.Target.HasValue
                ? state.Target
                : state.Item.Body.position;
        }

        public bool RestoreObject(ExplorationTaskSet tasks)
        {
            if (!_epochs.TryGetValue(tasks.Node, out EpochState state) || state.Item == null)
            {
                Show("到访该年代后即可复位这里的滤芯。");
                return false;
            }
            if (!World.RestoreExplorationObject(tasks.ObjectId))
            {
                Show("滤芯原位被挡住了，请让开原位后再试。");
                return false;
            }
            state.WasSuspended = false;
            state.SettledFor = 0;
            Show("滤芯已复位到原来的年代和位置。");
            return true;
        }

        private void ForgetPhysicalSteps()
        {
            _distance = 0;
            _shownClues = 0;
            _clueUntil = 0;
            foreach (EpochState state in _epochs.Values)
            {
                state.WasSuspended = false;
                state.SettledFor = 0;
            }
        }

        private void Award(string id, string title, int amount)
        {
            string rank = _profile.Rank;
            if (_profile.CompleteTask(id, amount))
            {
                string nextRank = rank == _profile.Rank ? "" : " · 晋升 " + _profile.Rank;
                Show($"{title}完成　+{amount} 经验{nextRank}");
                _profile.Flush();
            }
        }

        public void Show(string message)
        {
            _feedback = message;
            _feedbackUntil = Time.unscaledTime + 4f;
        }
    }
}
