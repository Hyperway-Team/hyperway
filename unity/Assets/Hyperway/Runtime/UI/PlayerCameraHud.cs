using System;
using Hyperway.Input;
using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    public sealed class PlayerCameraHud : MonoBehaviour
    {
        private M0Hud _hud;
        private GameObject _panel;
        private RawImage _image;
        private GameObject _details;
        private HandDial _leftHand;
        private HandDial _rightHand;
        private TrackingInstrument _instrument;
        private Text _message;
        private Texture2D _texture;
        private HandObservation _displayed;
        public bool IsOpen { get; private set; }

        public void Configure(M0Hud hud, Action retry, Action recenter)
        {
            _hud = hud;
            _panel = new GameObject("Camera panel", typeof(RectTransform));
            var panel = M0Hud.Rect(_panel, hud.transform, Vector2.zero, new Vector2(216, 152));
            M0Hud.Anchor(panel, Vector2.one, Vector2.one, -22, -50);
            var frame = new GameObject(
                "Viewfinder rim",
                typeof(RectTransform),
                typeof(ViewfinderRim)
            );
            M0Hud.Rect(frame, panel, Vector2.zero, new Vector2(216, 152));
            frame.GetComponent<ViewfinderRim>().raycastTarget = false;
            var video = new GameObject("Camera preview", typeof(RectTransform), typeof(RawImage));
            M0Hud.Rect(video, panel, new Vector2(12, 4), new Vector2(192, 144));
            _image = video.GetComponent<RawImage>();
            _image.raycastTarget = false;
            _details = new GameObject(
                "Recognition details",
                typeof(RectTransform),
                typeof(TrackingInstrument)
            );
            M0Hud.Rect(_details, panel, new Vector2(0, 158), new Vector2(216, 170));
            _instrument = _details.GetComponent<TrackingInstrument>();
            _instrument.raycastTarget = false;
            _leftHand = new HandDial(hud, _details.transform, 0, "左");
            _rightHand = new HandDial(hud, _details.transform, 110, "右");
            _message = Readout("Camera message", 9, 63);
            hud.AddButton(_details.transform, new Vector2(5, 154), 101, "R  重启", retry);
            hud.AddButton(_details.transform, new Vector2(110, 154), 101, "C  校准", recenter);
            _panel.SetActive(false);
        }

        private Text Readout(string name, int top, int height)
        {
            Text line = _hud.Label(_details.transform, name, 10, top, 197, height, 14);
            line.color = new Color(.85f, .92f, .92f);
            line.alignment = TextAnchor.MiddleCenter;
            return line;
        }

        public bool ToggleRequested() => IsOpen = !IsOpen;

        public void Refresh(HandObservation observation, string status)
        {
            bool live = observation?.PreviewRgb != null;
            _hud.SetCameraCaption(live ? "摄像头在线" : "摄像头待机");
            _panel.SetActive(live || IsOpen);
            _panel.transform.GetChild(0).gameObject.SetActive(live);
            _image.enabled = live;
            _details.SetActive(IsOpen);
            if (live && !ReferenceEquals(observation, _displayed))
            {
                int width =
                    observation.PreviewRgb.Length == 128 * 96 * 3
                        ? 128
                        : HandObservation.PreviewWidth;
                if (_texture == null || _texture.width != width)
                {
                    if (_texture != null)
                        Destroy(_texture);
                    _texture = new Texture2D(width, width * 3 / 4, TextureFormat.RGB24, false)
                    {
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                    };
                    _image.texture = _texture;
                }
                _texture.LoadRawTextureData(observation.PreviewRgb);
                _texture.Apply(false);
            }
            _displayed = observation;
            if (!IsOpen)
                return;
            var panelRect = (RectTransform)_details.transform;
            panelRect.anchoredPosition = new Vector2(0, live ? -158 : 0);
            panelRect.sizeDelta = new Vector2(216, live ? 157 : 94);
            for (int i = panelRect.childCount - 2; i < panelRect.childCount; i++)
            {
                var button = (RectTransform)panelRect.GetChild(i);
                button.anchoredPosition = new Vector2(button.anchoredPosition.x, live ? -123 : -64);
            }
            _message.enabled = !live;
            _leftHand.Show(live);
            _rightHand.Show(live);
            if (!live)
            {
                _message.text = status switch
                {
                    "input_timeout" or "disconnected" or "camera_process_exited" =>
                        "摄像头画面中断\n按 R 重新连接",
                    "camera_restarting" => "正在重启手势识别",
                    "recognizer_failed" => "手势识别中断\n按 R 重试识别",
                    "starting" => "正在等待摄像头画面",
                    "camera_program_missing" => "识别组件缺失\n请从完整试玩目录启动",
                    _ => "未收到摄像头画面\n检查设备连接后按 R 重试",
                };
                _instrument.Read(false, 0, 0);
                return;
            }
            ObservedHand left = null,
                right = null;
            foreach (var hand in observation.Hands)
            {
                if (hand.Handedness == "Left")
                    left = hand;
                else
                    right = hand;
            }
            double leftValue = _leftHand.Write(left, observation.CapturedAtUnixMs);
            double rightValue = _rightHand.Write(right, observation.CapturedAtUnixMs);
            _instrument.Read(true, leftValue, rightValue);
        }

        private void OnDestroy()
        {
            if (_texture != null)
                Destroy(_texture);
        }

        private sealed class HandDial
        {
            private readonly Text _score,
                _pose,
                _movement,
                _position;
            private readonly string _side;
            private long _sample;
            private Vector2 _previous;
            private float? _depth;

            public HandDial(M0Hud hud, Transform parent, int offset, string side)
            {
                _side = side;
                Text Line(string label, int y, int height, int size)
                {
                    Text t = hud.Label(parent, side + label, offset, y, 106, height, size);
                    t.alignment = TextAnchor.MiddleCenter;
                    t.color = new Color(.85f, .96f, .95f);
                    return t;
                }
                _score = Line("概率", 14, 33, 17);
                _pose = Line("姿态", 51, 21, 14);
                _movement = Line("移动", 74, 21, 14);
                _position = Line("位置", 97, 23, 13);
            }

            public void Show(bool live)
            {
                _score.enabled = _pose.enabled = _movement.enabled = _position.enabled = live;
                if (!live)
                    _sample = 0;
            }

            public double Write(ObservedHand hand, long time)
            {
                if (hand == null)
                {
                    _sample = 0;
                    _pose.text = _side + "手";
                    _score.text = "—";
                    _movement.text = _position.text = "";
                    return 0;
                }
                string pose = hand.Gesture switch
                {
                    "Open_Palm" => "张掌",
                    "Closed_Fist" => "握拳",
                    "Pointing_Up" => "指向",
                    "Victory" => "V 字",
                    "Thumb_Up" => "竖拇指",
                    "Thumb_Down" => "拇指向下",
                    "ILoveYou" => "我爱你",
                    _ => hand.IsIndexPinch ? "捏合" : "未分类",
                };
                bool classified = hand.Gesture is not ("None" or "Unknown");
                _pose.text = _side + " · " + pose;
                _score.text = classified ? hand.GestureScore.ToString("P0") : "—";
                Vector2 palm = hand.PalmImageCenter;
                Vector2 screen = new Vector2(1 - palm.x, 1 - palm.y);
                float? depth = hand.PalmCenterMeters?.z;
                if (_sample == 0 || time < _sample || time - _sample > 550)
                {
                    _movement.text = "定位中";
                    Remember(screen, depth, time);
                }
                else if (time - _sample >= 140)
                {
                    Vector2 d = (screen - _previous) * (1000f / (time - _sample));
                    float dz =
                        (depth.HasValue && _depth.HasValue)
                            ? (depth.Value - _depth.Value) * 1000f / (time - _sample)
                            : 0;
                    _movement.text =
                        Mathf.Abs(dz) > .17f && d.magnitude < .24f ? (dz < 0 ? "靠近" : "远离")
                        : d.magnitude < .085f ? "静止"
                        : Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (d.x > 0 ? "向右" : "向左")
                        : d.y > 0 ? "上移"
                        : "下移";
                    Remember(screen, depth, time);
                }
                string z = depth.HasValue ? $"{depth.Value * 100:F0} cm" : "—";
                string lateral =
                    screen.x < .4f ? "偏左"
                    : screen.x > .6f ? "偏右"
                    : "居中";
                _position.text = _side == "左" ? $"深度  {z}" : $"{lateral}  {screen.x:P0}";
                return classified ? hand.GestureScore : 0;
            }

            private void Remember(Vector2 screen, float? depth, long time)
            {
                _previous = screen;
                _depth = depth;
                _sample = time;
            }
        }
    }
}
