using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Hyperway.Input;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Hyperway.World
{
    /// <summary>Only durable preferences and exploration history live here. A null path is a memory-only profile.</summary>
    public sealed partial class ExplorationProfile : IDisposable
    {
        private const int Version = 3;
        private const int MaxSamplesPerNode = 256;
        private readonly string _path;
        private FileStream _writerLock;
        private bool _dirty;
        private bool _preserveBackup;
        private bool _readOnly;
        private readonly HashSet<string> _visited = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _paths = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Vector3>> _traces =
            new Dictionary<string, List<Vector3>>();
        public bool TutorialDone { get; private set; }
        public int MusicLevel { get; private set; } = 2;

        public void CycleMusicLevel()
        {
            MusicLevel = (MusicLevel + 1) % 4;
            Changed(true);
        }

        public bool LowQuality { get; private set; }
        public bool PreviewVisible { get; private set; }
        public bool ComfortTurn { get; private set; }
        public float Sensitivity { get; private set; } = 1f;
        public string Notice { get; private set; } = "";

        public ExplorationProfile(string path = null)
        {
            if (path == null)
                return;
            try
            {
                _path = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                _writerLock = new FileStream(
                    _path + ".lock",
                    FileMode.OpenOrCreate,
                    FileAccess.Write,
                    FileShare.None
                );
            }
            catch (Exception error)
                when (StorageError(error)
                    || error is ArgumentException
                    || error is NotSupportedException
                )
            {
                _readOnly = true;
                Notice = "存档被占用或不可写，本次更改仅在当前窗口保留。";
            }

            if (_path == null)
                return;

            bool newer = false;
            bool primary = TryRead(_path, ref newer);
            if (primary)
                return;
            _preserveBackup = true;
            if (!newer && TryRead(_path + ".bak", ref newer))
            {
                _dirty = true;
                if (!_readOnly)
                    Notice = "已从上一份备份恢复探索进度。";
            }
            else if (newer)
            {
                _readOnly = true;
                Notice = "此存档来自更新版本。当前窗口使用临时进度，原文件已保留。";
            }
            else if (!_readOnly && (File.Exists(_path) || File.Exists(_path + ".bak")))
                Notice = "探索存档无法读取，已从初始设置开始。";
        }

        private static bool StorageError(Exception error) =>
            error is IOException
            || error is UnauthorizedAccessException
            || error is System.Security.SecurityException;

        private static string Key(NodeId node) =>
            Uri.EscapeDataString(node.Place) + "/" + Uri.EscapeDataString(node.Stage);

        public bool Visit(NodeId node) => Changed(_visited.Add(Key(node)));

        public bool Visited(NodeId node) => _visited.Contains(Key(node));

        public bool MarkPath(string endpointId) =>
            !string.IsNullOrWhiteSpace(endpointId) && Changed(_paths.Add(endpointId));

        public bool Walked(string endpointId) => _paths.Contains(endpointId);

        public bool AddFootprint(NodeId node, Vector3 localPosition)
        {
            BodyState.Validate(localPosition);
            string key = Key(node);
            if (!_traces.TryGetValue(key, out List<Vector3> points))
                _traces[key] = points = new List<Vector3>();
            if (points.Count > 0 && points[points.Count - 1] == localPosition)
                return false;
            if (points.Count == MaxSamplesPerNode)
                points.RemoveAt(0);
            points.Add(localPosition);
            return Changed(true);
        }

        public IReadOnlyList<Vector3> Footprints(NodeId node) =>
            _traces.TryGetValue(Key(node), out List<Vector3> points)
                ? (IReadOnlyList<Vector3>)points
                : Array.Empty<Vector3>();

        public void FinishTutorial()
        {
            Changed(!TutorialDone);
            TutorialDone = true;
        }

        public void SetPreferences(
            bool lowQuality,
            bool previewVisible,
            float sensitivity,
            bool comfortTurn
        )
        {
            if (float.IsNaN(sensitivity) || sensitivity < 0.5f || sensitivity > 2f)
                throw new ArgumentOutOfRangeException(nameof(sensitivity));
            Changed(
                LowQuality != lowQuality
                    || PreviewVisible != previewVisible
                    || Sensitivity != sensitivity
                    || ComfortTurn != comfortTurn
            );
            LowQuality = lowQuality;
            PreviewVisible = previewVisible;
            Sensitivity = sensitivity;
            ComfortTurn = comfortTurn;
        }

        private bool Changed(bool changed)
        {
            _dirty |= changed;
            return changed;
        }

        private bool TryRead(string path, ref bool newer)
        {
            try
            {
                if (!File.Exists(path))
                    return false;
                if (new FileInfo(path).Length > 4 * 1024 * 1024)
                    throw new FormatException("Profile too large");
                string json = File.ReadAllText(path, new UTF8Encoding(false, true));
                JsonSyntax.Validate(json);
                var root = JObject.Parse(
                    json,
                    new JsonLoadSettings
                    {
                        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                    }
                );
                var version = root["schemaVersion"];
                if (version?.Type != JTokenType.Integer)
                    return false;
                if ((long)version > Version)
                {
                    newer = true;
                    return false;
                }
                int schema = (int)version;
                if (schema < 1)
                    return false;

                // V1 contains the tutorial, quality, preview and visited nodes. V2 adds controls, paths and traces.
                bool legacy = schema == 1;
                bool tutorial = Boolean(root["tutorialDone"]);
                bool quality = Boolean(root["lowQuality"]);
                bool preview = Boolean(root["previewVisible"]);
                var visited = Strings(root["visited"]);
                bool comfort = !legacy && Boolean(root["comfortTurn"]);
                float sensitivity = legacy ? 1f : Number(root["sensitivity"]);
                if (sensitivity < 0.5f || sensitivity > 2f)
                    return false;
                var paths = legacy ? new List<string>() : Strings(root["paths"]);
                var traces = new Dictionary<string, List<Vector3>>();
                if (!legacy)
                {
                    if (!(root["footprints"] is JObject groups))
                        throw new FormatException("Missing footprints");
                    foreach (JProperty group in groups.Properties())
                    {
                        if (!(group.Value is JArray samples) || samples.Count > MaxSamplesPerNode)
                            throw new FormatException("Invalid footprint samples");
                        var points = new List<Vector3>(samples.Count);
                        foreach (var sample in samples)
                        {
                            if (!(sample is JArray xyz) || xyz.Count != 3)
                                throw new FormatException("Invalid footprint position");
                            points.Add(new Vector3(Number(xyz[0]), Number(xyz[1]), Number(xyz[2])));
                        }
                        traces.Add(group.Name, points);
                    }
                }
                var progress =
                    schema >= 3 ? TaskProgress.Read(root["exploration"]) : new TaskProgress();
                // Commit only a complete, validated document. A failed primary cannot leak state into its backup.
                _progress = progress;
                TutorialDone = tutorial;
                var level = root["musicLevel"];
                MusicLevel =
                    level?.Type == JTokenType.Integer
                        ? (int)Math.Max(0L, Math.Min(3L, (long)level))
                        : 2;
                LowQuality = quality;
                PreviewVisible = preview;
                ComfortTurn = comfort;
                Sensitivity = sensitivity;
                _visited.UnionWith(visited);
                _paths.UnionWith(paths);
                foreach (var entry in traces)
                    _traces.Add(entry.Key, entry.Value);
                if (schema < Version)
                {
                    _dirty = true;
                    if (!_readOnly)
                        Notice = "已读取旧版探索存档并保留原有进度。";
                }
                return true;
            }
            catch (Exception error)
                when (StorageError(error)
                    || error is JsonException
                    || error is FormatException
                    || error is OverflowException
                    || error is DecoderFallbackException
                    || error is InvalidCastException
                )
            {
                return false;
            }
        }

        private static bool Boolean(JToken token) =>
            token?.Type == JTokenType.Boolean
                ? (bool)token
                : throw new FormatException("Expected boolean");

        private static float Number(JToken token)
        {
            if (token?.Type != JTokenType.Integer && token?.Type != JTokenType.Float)
                throw new FormatException("Expected number");
            float value = (float)token;
            if (float.IsInfinity(value) || float.IsNaN(value))
                throw new FormatException("Nonfinite number");
            return value;
        }

        private static List<string> Strings(JToken token)
        {
            if (!(token is JArray array))
                throw new FormatException("Expected array");
            var values = new List<string>();
            foreach (JToken element in array)
            {
                if (element.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)element))
                    throw new FormatException("Invalid identifier");
                values.Add((string)element);
            }
            return values;
        }

        public void Flush()
        {
            if (!_dirty || _path == null || _readOnly || _writerLock == null)
                return;
            try
            {
                var traces = new JObject();
                foreach (var entry in _traces)
                    traces[entry.Key] = new JArray(
                        entry.Value.Select(p => new JArray(p.x, p.y, p.z))
                    );
                var data = new JObject
                {
                    ["schemaVersion"] = Version,
                    ["tutorialDone"] = TutorialDone,
                    ["lowQuality"] = LowQuality,
                    ["musicLevel"] = MusicLevel,
                    ["previewVisible"] = PreviewVisible,
                    ["sensitivity"] = Sensitivity,
                    ["comfortTurn"] = ComfortTurn,
                    ["visited"] = new JArray(_visited.OrderBy(s => s, StringComparer.Ordinal)),
                    ["paths"] = new JArray(_paths.OrderBy(s => s, StringComparer.Ordinal)),
                    ["footprints"] = traces,
                    ["exploration"] = _progress.Write(),
                };
                byte[] bytes = Encoding.UTF8.GetBytes(data.ToString(Formatting.None));
                string temp = _path + ".tmp";
                using (
                    var file = new FileStream(
                        temp,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                if (File.Exists(_path))
                    File.Replace(temp, _path, _preserveBackup ? null : _path + ".bak");
                else
                    File.Move(temp, _path);
                _dirty = false;
                _preserveBackup = false;
                if (Notice == WriteFailure)
                    Notice = "";
            }
            catch (Exception error) when (StorageError(error))
            {
                Notice = WriteFailure;
            }
        }

        private const string WriteFailure = "暂时无法写入探索存档；将自动重试。";

        public void Dispose()
        {
            Flush();
            _writerLock?.Dispose();
            _writerLock = null;
        }
    }
}
