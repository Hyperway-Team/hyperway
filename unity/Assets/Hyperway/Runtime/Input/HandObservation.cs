using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Hyperway.Input
{
    public sealed class ObservedHand
    {
        public string Handedness { get; }
        public double HandednessScore { get; }
        public string Gesture { get; }
        public double GestureScore { get; }
        public IReadOnlyList<Vector3> Landmarks { get; }
        public Vector3? PalmCenterMeters { get; }

        // Midpoint between the wrist and the row of four knuckles.
        public Vector2 PalmImageCenter =>
            0.5f
            * (
                Landmarks[0] + 0.25f * (Landmarks[5] + Landmarks[9] + Landmarks[13] + Landmarks[17])
            );
        public float PalmImageX => PalmImageCenter.x;

        public float PalmSpan =>
            Mathf.Max(
                Vector3.Distance(Landmarks[5], Landmarks[17]),
                Vector3.Distance(Landmarks[0], Landmarks[9])
            );

        internal const float PinchStartRatio = .28f;
        internal const float OpenFingerRatio = .42f;
        internal bool IsIndexPinch =>
            PalmSpan >= .025f
            && Vector3.Distance(Landmarks[4], Landmarks[8]) <= PalmSpan * PinchStartRatio
            && Vector3.Distance(Landmarks[4], Landmarks[12]) >= PalmSpan * OpenFingerRatio;

        internal ObservedHand(
            string handedness,
            double handednessScore,
            string gesture,
            double gestureScore,
            Vector3[] landmarks,
            Vector3? palmCenterMeters
        )
        {
            Handedness = handedness;
            HandednessScore = handednessScore;
            Gesture = gesture;
            GestureScore = gestureScore;
            Landmarks = Array.AsReadOnly(landmarks);
            PalmCenterMeters = palmCenterMeters;
        }
    }

    public sealed class HandObservation
    {
        public const int MaxFrameBytes = 131072;
        public const int PreviewWidth = 192;
        public const int PreviewHeight = 144;
        private static readonly HashSet<string> Statuses = new HashSet<string>
        {
            "starting",
            "tracking",
            "no_hands",
            "camera_unavailable",
            "error",
            "stopping",
        };
        private static readonly HashSet<string> Gestures = new HashSet<string>
        {
            "Closed_Fist",
            "Open_Palm",
            "Pointing_Up",
            "Thumb_Down",
            "Thumb_Up",
            "Victory",
            "ILoveYou",
            "None",
            "Unknown",
        };
        public string SessionId { get; private set; }
        public long Sequence { get; private set; }
        public long CapturedAtUnixMs { get; private set; }
        public string Source { get; private set; }
        public string Status { get; private set; }
        public string ErrorCode { get; private set; }
        public IReadOnlyList<ObservedHand> Hands { get; private set; }
        public byte[] PreviewRgb { get; private set; }

        private static string Text(JToken token) =>
            token?.Type == JTokenType.String
                ? (string)token
                : throw new FormatException("Expected a string");

        private static long Integer(JToken token)
        {
            if (token?.Type != JTokenType.Integer)
                throw new FormatException("Expected integer");
            long value = token.Value<long>();
            if (value < 0 || value > 9007199254740991L)
                throw new FormatException("Integer range");
            return value;
        }

        private static double Number(JToken token, double minimum, double maximum)
        {
            if (
                token == null
                || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
            )
                throw new FormatException("Expected number");
            double value = token.Value<double>();
            if (
                double.IsNaN(value)
                || double.IsInfinity(value)
                || value < minimum
                || value > maximum
            )
                throw new FormatException("Numeric range");
            return value;
        }

        public static HandObservation Parse(byte[] frame)
        {
            if (
                frame == null
                || frame.Length == 0
                || frame.Length > MaxFrameBytes
                || frame[frame.Length - 1] != 10
            )
                throw new FormatException("Frame boundary");
            string json = new UTF8Encoding(false, true).GetString(frame);
            JsonSyntax.Validate(json);
            using var reader = new JsonTextReader(new StringReader(json))
            {
                DateParseHandling = DateParseHandling.None,
                MaxDepth = 16,
            };
            var document = JObject.Load(
                reader,
                new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                    CommentHandling = CommentHandling.Load,
                }
            );
            if (
                reader.Read()
                || document
                    .Descendants()
                    .Any(t =>
                        t.Type == JTokenType.Comment
                        || (
                            t.Type == JTokenType.Float
                            && (
                                double.IsNaN(t.Value<double>())
                                || double.IsInfinity(t.Value<double>())
                            )
                        )
                    )
            )
                throw new FormatException("Trailing content or comments");
            if (Integer(document["schemaVersion"]) != 1)
                throw new FormatException("Schema version");
            string session = Text(document["sessionId"]);
            if (
                session.Length != 32
                || session.Any(c => !(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
            )
                throw new FormatException("Session ID");
            string source = Text(document["source"]);
            string status = Text(document["status"]);
            if ((source != "camera" && source != "synthetic") || !Statuses.Contains(status))
                throw new FormatException("Source or status");
            if (
                !(document["hands"] is JArray rawHands)
                || rawHands.Count > 2
                || (status == "tracking") != (rawHands.Count > 0)
            )
                throw new FormatException("Hand count");
            var hands = new List<ObservedHand>();
            var labels = new HashSet<string>();
            foreach (JToken hand in rawHands)
            {
                string label = Text(hand["handedness"]);
                string gesture = Text(hand["gesture"]);
                if (
                    (label != "Left" && label != "Right")
                    || !labels.Add(label)
                    || !Gestures.Contains(gesture)
                    || !(hand["landmarks"] is JArray points)
                    || points.Count != 21
                )
                    throw new FormatException("Hand structure");
                Vector3? palmCenter = null;
                if (hand["palmCenterMeters"] is JToken center)
                {
                    if (center is not JObject)
                        throw new FormatException("Palm center structure");
                    palmCenter = new Vector3(
                        (float)Number(center["x"], -4, 4),
                        (float)Number(center["y"], -4, 4),
                        (float)Number(center["z"], 0.15, 3)
                    );
                }
                hands.Add(
                    new ObservedHand(
                        label,
                        Number(hand["handednessScore"], 0, 1),
                        gesture,
                        Number(hand["gestureScore"], 0, 1),
                        points
                            .Select(point => new Vector3(
                                (float)Number(point["x"], -2, 3),
                                (float)Number(point["y"], -2, 3),
                                (float)Number(point["z"], -10, 10)
                            ))
                            .ToArray(),
                        palmCenter
                    )
                );
            }
            string errorCode = Text(document["errorCode"]);
            if (
                errorCode.Length > 64
                || errorCode.Any(c =>
                    !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '_'
                )
            )
                throw new FormatException("Diagnostic code");
            byte[] preview = null;
            if (document.TryGetValue("previewRgb", out JToken picture))
            {
                string encoded = Text(picture);
                if (
                    source != "camera"
                    || (status != "tracking" && status != "no_hands")
                    || (
                        encoded.Length != PreviewWidth * PreviewHeight * 4
                        && encoded.Length != 128 * 96 * 4
                    )
                )
                    throw new FormatException("Camera preview field");
                preview = Convert.FromBase64String(encoded);
                if (preview.Length * 4 != encoded.Length * 3)
                    throw new FormatException("Camera preview size");
            }
            return new HandObservation
            {
                SessionId = session,
                Sequence = Integer(document["sequence"]),
                CapturedAtUnixMs = Integer(document["capturedAtUnixMs"]),
                Source = source,
                Status = status,
                ErrorCode = errorCode,
                Hands = hands.AsReadOnly(),
                PreviewRgb = preview,
            };
        }
    }

    public sealed class ObservationGate
    {
        private readonly string _session;
        private readonly bool _allowSynthetic;
        private long _sequence = -1;
        private double _arrivalMs;
        private HandObservation _current;
        private HandObservation _preview;
        private double _previewArrivalMs;
        public string Status { get; private set; } = "starting";

        public ObservationGate(string session, bool allowSynthetic = false)
        {
            _session = session;
            _allowSynthetic = allowSynthetic;
        }

        public bool Accept(HandObservation observation, long utcMs, double monotonicMs)
        {
            long age = utcMs - observation.CapturedAtUnixMs;
            if (
                observation.SessionId != _session
                || observation.Sequence <= _sequence
                || age < -100
                || age > 1000
                || (observation.Source != "camera" && !_allowSynthetic)
            )
            {
                Clear("invalid_observation");
                return false;
            }
            _sequence = observation.Sequence;
            _arrivalMs = monotonicMs;
            _current = observation.Status == "tracking" ? observation : null;
            if (observation.PreviewRgb != null)
            {
                _preview = observation;
                _previewArrivalMs = monotonicMs;
            }
            if (observation.Status != "tracking" && observation.Status != "no_hands")
                _preview = null;
            Status = observation.Status;
            return true;
        }

        public HandObservation Current(double monotonicMs)
        {
            if (
                (Status == "tracking" || Status == "no_hands")
                && (monotonicMs - _arrivalMs < 0 || monotonicMs - _arrivalMs >= 250)
            )
                Clear("input_timeout");
            return _current;
        }

        public HandObservation Preview(double monotonicMs)
        {
            Current(monotonicMs);
            return monotonicMs >= _previewArrivalMs && monotonicMs - _previewArrivalMs < 500
                ? _preview
                : null;
        }

        public void Clear(string status)
        {
            _current = null;
            _preview = null;
            Status = status;
        }
    }
}
