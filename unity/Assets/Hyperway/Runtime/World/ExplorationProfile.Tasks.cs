using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Hyperway.World
{
    public readonly struct RevisitPoint
    {
        public NodeId Node { get; }
        public Vector3 LocalPosition { get; }
        public DateTimeOffset RecordedAt { get; }

        public RevisitPoint(NodeId node, Vector3 localPosition, DateTimeOffset recordedAt)
        {
            if (string.IsNullOrWhiteSpace(node.Place) || string.IsNullOrWhiteSpace(node.Stage))
                throw new ArgumentException("A revisit point needs a spacetime node", nameof(node));
            BodyState.Validate(localPosition);
            Node = node;
            LocalPosition = localPosition;
            RecordedAt = recordedAt.ToUniversalTime();
        }
    }

    public sealed partial class ExplorationProfile
    {
        private const int RecentExitCount = 3;
        private const int MaxBookmarks = 512;
        private const int MaxTaskExperience = 10000;
        private TaskProgress _progress = new TaskProgress();

        public int Experience => _progress.Experience;

        private static readonly (int Minimum, string Name)[] RankTiers =
        {
            (0, "初访者"),
            (100, "回廊寻迹者"),
            (280, "年代观察员"),
            (560, "时空测绘员"),
            (960, "时空领航员"),
        };

        internal (
            int Index,
            string Name,
            int Minimum,
            string NextName,
            int? NextMinimum
        ) RankProgress
        {
            get
            {
                int index = RankTiers.Length - 1;
                while (Experience < RankTiers[index].Minimum)
                    index--;

                var tier = RankTiers[index];
                bool hasNext = index + 1 < RankTiers.Length;
                return (
                    index,
                    tier.Name,
                    tier.Minimum,
                    hasNext ? RankTiers[index + 1].Name : null,
                    hasNext ? RankTiers[index + 1].Minimum : (int?)null
                );
            }
        }

        public string Rank => RankProgress.Name;

        public int CompletedTaskCount => _progress.Awards.Count;
        public IReadOnlyList<RevisitPoint> RecentExits => _progress.Exits.AsReadOnly();
        public IReadOnlyList<RevisitPoint> Bookmarks => _progress.Bookmarks.AsReadOnly();

        public bool CompletedTask(string id) => _progress.Awards.ContainsKey(id);

        public bool TaskCheckpoint(string id) => _progress.Checkpoints.Contains(id);

        public bool ReachTaskCheckpoint(string id) =>
            !string.IsNullOrWhiteSpace(id) && Changed(_progress.Checkpoints.Add(id));

        public bool CompleteTask(string id, int experience)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("A task needs a stable ID", nameof(id));
            if (experience < 1 || experience > MaxTaskExperience)
                throw new ArgumentOutOfRangeException(nameof(experience));
            if (CompletedTask(id))
                return false;
            int total = checked(_progress.Experience + experience);
            _progress.Awards.Add(id, experience);
            _progress.Experience = total;
            return Changed(true);
        }

        public void RecordExit(RevisitPoint point)
        {
            _progress.Exits.Insert(0, point);
            if (_progress.Exits.Count > RecentExitCount)
                _progress.Exits.RemoveAt(RecentExitCount);
            Changed(true);
        }

        public bool AddBookmark(RevisitPoint point)
        {
            if (_progress.Bookmarks.Count >= MaxBookmarks)
                return false;
            _progress.Bookmarks.Insert(0, point);
            return Changed(true);
        }

        public bool RemoveBookmark(int index)
        {
            if (index < 0 || index >= _progress.Bookmarks.Count)
                return false;
            _progress.Bookmarks.RemoveAt(index);
            return Changed(true);
        }

        private sealed class TaskProgress
        {
            public readonly Dictionary<string, int> Awards = new Dictionary<string, int>(
                StringComparer.Ordinal
            );
            public readonly HashSet<string> Checkpoints = new HashSet<string>(
                StringComparer.Ordinal
            );
            public readonly List<RevisitPoint> Exits = new List<RevisitPoint>();
            public readonly List<RevisitPoint> Bookmarks = new List<RevisitPoint>();
            public int Experience;

            public static TaskProgress Read(JToken token)
            {
                if (!(token is JObject data) || !(data["awards"] is JObject awards))
                    throw new FormatException("Missing exploration task progress");

                var progress = new TaskProgress();
                foreach (var award in awards.Properties())
                {
                    if (
                        string.IsNullOrWhiteSpace(award.Name)
                        || award.Value.Type != JTokenType.Integer
                    )
                        throw new FormatException("Invalid task award");

                    long amount = (long)award.Value;
                    if (amount < 1 || amount > MaxTaskExperience)
                        throw new FormatException("Invalid experience");

                    progress.Awards.Add(award.Name, (int)amount);
                    progress.Experience = checked(progress.Experience + (int)amount);
                }
                progress.Checkpoints.UnionWith(Strings(data["checkpoints"]));
                progress.Exits.AddRange(ReadPoints(data["exits"], RecentExitCount));
                progress.Bookmarks.AddRange(ReadPoints(data["bookmarks"], MaxBookmarks));
                return progress;
            }

            private static IEnumerable<RevisitPoint> ReadPoints(JToken token, int max)
            {
                if (!(token is JArray array) || array.Count > max)
                    throw new FormatException("Invalid saved locations");

                foreach (var value in array)
                {
                    if (
                        !(value is JObject point)
                        || !(point["position"] is JArray xyz)
                        || xyz.Count != 3
                        || point["place"]?.Type != JTokenType.String
                        || point["stage"]?.Type != JTokenType.String
                        || point["time"]?.Type != JTokenType.Integer
                    )
                        throw new FormatException("Invalid saved location");

                    string place = (string)point["place"];
                    string stage = (string)point["stage"];
                    long time = (long)point["time"];
                    if (
                        string.IsNullOrWhiteSpace(place)
                        || string.IsNullOrWhiteSpace(stage)
                        || time < -62135596800L
                        || time > 253402300799L
                    )
                        throw new FormatException("Invalid saved location identity");

                    yield return new RevisitPoint(
                        new NodeId(place, stage),
                        new Vector3(Number(xyz[0]), Number(xyz[1]), Number(xyz[2])),
                        DateTimeOffset.FromUnixTimeSeconds(time)
                    );
                }
            }

            private static JObject WritePoint(RevisitPoint point) =>
                new JObject
                {
                    ["place"] = point.Node.Place,
                    ["stage"] = point.Node.Stage,
                    ["position"] = new JArray(
                        point.LocalPosition.x,
                        point.LocalPosition.y,
                        point.LocalPosition.z
                    ),
                    ["time"] = point.RecordedAt.ToUnixTimeSeconds(),
                };

            public JObject Write()
            {
                var awards = new JObject();
                foreach (var award in Awards.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                    awards[award.Key] = award.Value;
                return new JObject
                {
                    ["awards"] = awards,
                    ["checkpoints"] = new JArray(
                        Checkpoints.OrderBy(id => id, StringComparer.Ordinal)
                    ),
                    ["exits"] = new JArray(Exits.Select(WritePoint)),
                    ["bookmarks"] = new JArray(Bookmarks.Select(WritePoint)),
                };
            }
        }
    }
}
