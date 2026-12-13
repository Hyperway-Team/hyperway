using System;
using System.Collections.Generic;
using Hyperway.Input;
using Hyperway.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hyperway.UI
{
    /// <summary>Overlay HUD stays outside all entrance RenderTextures and their camera ordering.</summary>
    public sealed partial class M0Hud : MonoBehaviour
    {
        private Font _font;
        private ExplorationHud _navigation;
        private Text _status;
        private RectTransform _mark;
        private RectTransform _markCaption;
        private RectTransform _keyFrame;
        private Text _keyText;
        private Text _objectText;
        private FieldGraphic _objectWash;
        private RectTransform _notice;
        private FieldGraphic _noticeWash;
        private GameObject _help;
        private Text[] _rowKeys;
        private Text[] _rowDescriptions;
        private Text[] _tabs;
        private FieldGraphic[] _tabRules;
        private Text _helpToggle;
        private FieldGraphic _signalDot;
        private Text _tutorialButton;
        private Transform _helpActions;
        private PlayerCameraHud _camera;
        private RectTransform _cameraBounds;
        private Action _togglePreview;
        private Action _restartCamera;
        private Action _recenter;
        private int _helpPage;
        private int _helpButtonCount;
        private bool _playerStyle;
        public event Action HelpChanged;
        public bool HelpOpen => (_help != null && _help.activeSelf) || HandbookOpen || RevisitOpen;
        public bool CameraOpen => _camera != null && _camera.IsOpen;
        private static readonly Color Ink = new Color(.041f, .058f, .065f, .90f);
        internal static readonly Color Accent = new Color(1f, .842f, .58f);
        internal static readonly Color Pale = new Color(.995f, .926f, .76f);
        internal static readonly Color Muted = new Color(.83f, .76f, .63f);
        internal static readonly Color FieldInk = new Color(.10f, .072f, .048f, .94f);
        private FieldGraphic _aimPoint;
        private bool _hasPickupTarget;
        private float _buttonTop;
        private GraphicRaycaster _raycaster;
        private readonly List<RaycastResult> _pointerHits = new List<RaycastResult>();

        internal static RectTransform Rect(
            GameObject item,
            Transform parent,
            Vector2 position,
            Vector2 size
        )
        {
            item.transform.SetParent(parent, false);
            var rect = item.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(position.x, -position.y);
            rect.sizeDelta = size;
            return rect;
        }

        internal static RectTransform Anchor(
            RectTransform rect,
            Vector2 anchor,
            Vector2 pivot,
            float x,
            float y
        )
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        internal GameObject Panel(
            string name,
            Transform parent,
            int x,
            int y,
            int width,
            int height,
            Color color
        )
        {
            var panel = new GameObject(name, typeof(RectTransform), typeof(Image));
            Rect(panel, parent, new Vector2(x, y), new Vector2(width, height));
            var image = panel.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return panel;
        }

        internal Text Label(
            Transform parent,
            string name,
            int x,
            int y,
            int width,
            int height,
            int size
        )
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(Text));
            Rect(item, parent, new Vector2(x, y), new Vector2(width, height));
            var label = item.GetComponent<Text>();
            label.font = _font;
            label.fontSize = size;
            label.raycastTarget = false;
            label.color = Pale;
            label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = false;
            if (_playerStyle)
            {
                var shadow = item.AddComponent<Shadow>();
                shadow.effectColor = new Color(.025f, .03f, .035f, .9f);
                shadow.effectDistance = new Vector2(.8f, -1.15f);
            }
            return label;
        }

        public void Configure(bool compact = false)
        {
            _playerStyle = compact;
            _font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei UI", "Microsoft YaHei", "DengXian", "Segoe UI", "Arial" },
                16
            );
            Canvas canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = compact
                ? gameObject.AddComponent<PlayerHudScaler>()
                : gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            _raycaster = gameObject.AddComponent<GraphicRaycaster>();
            if (compact)
            {
                Crosshair();
                BuildPrompts();
                ConfigureHelp();
                _camera = gameObject.AddComponent<PlayerCameraHud>();
                _camera.Configure(this, () => _restartCamera?.Invoke(), () => _recenter?.Invoke());
                _cameraBounds = transform.Find("Camera panel") as RectTransform;
            }
            else
            {
                _buttonTop = 290;
                var panel = Panel("Status panel", transform, 12, 12, 895, 270, Ink);
                _status = Label(panel.transform, "Status", 12, 9, 871, 254, 16);
                _status.alignment = TextAnchor.UpperLeft;
                _status.verticalOverflow = VerticalWrapMode.Overflow;
            }
            if (FindObjectOfType<EventSystem>() == null)
            {
                var events = new GameObject(
                    "HUD input",
                    typeof(EventSystem),
                    typeof(StandaloneInputModule)
                );
                events.transform.SetParent(transform, false);
            }
        }

        public void ConfigurePlayerControls(
            Action togglePreview,
            Action restartCamera,
            Action recenter
        )
        {
            _togglePreview = togglePreview;
            _restartCamera = restartCamera;
            _recenter = recenter;
        }

        private static RectTransform Group(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height
        )
        {
            var item = new GameObject(name, typeof(RectTransform));
            return Rect(item, parent, new Vector2(x, y), new Vector2(width, height));
        }

        private void BuildPrompts()
        {
            _mark = Group(transform, "World action", 0, 0, 0, 0);
            Anchor(_mark, Vector2.zero, Vector2.zero, 0, 0);
            _markCaption = Group(_mark, "Inscription", 12, -15, 200, 30);
            _objectWash = FieldGraphic.Create(
                _markCaption,
                "Soft contrast",
                FieldGraphic.Shape.Wash,
                -22,
                -10,
                230,
                50,
                new Color(.04f, .027f, .018f, .69f)
            );
            FieldGraphic.Create(
                _mark,
                "Focus diamond",
                FieldGraphic.Shape.Diamond,
                -6,
                -6,
                12,
                12,
                Accent
            );
            _keyFrame = FieldGraphic
                .Create(
                    _markCaption,
                    "Control outline",
                    FieldGraphic.Shape.Key,
                    2,
                    3,
                    28,
                    24,
                    Accent
                )
                .rectTransform;
            _keyText = Label(_keyFrame, "Control", 0, -1, 28, 26, 18);
            _keyText.alignment = TextAnchor.MiddleCenter;
            _objectText = Label(_markCaption, "Action", 40, -2, 175, 33, 22);
            _objectText.color = Pale;
            _objectText.fontSize = 19;
            _mark.gameObject.SetActive(false);
            _notice = Group(transform, "Exploration cue", 0, 0, 320, 40);
            Anchor(_notice, new Vector2(.5f, 0), new Vector2(.5f, 0), 0, 32);
            _noticeWash = FieldGraphic.Create(
                _notice,
                "Soft contrast",
                FieldGraphic.Shape.Wash,
                -24,
                -5,
                368,
                50,
                new Color(.045f, .032f, .022f, .73f)
            );
            _status = Label(_notice, "Message", 0, 0, 320, 40, 18);
            _status.alignment = TextAnchor.MiddleCenter;
            FieldGraphic line = FieldGraphic.Create(
                _notice,
                "Gold hairline",
                FieldGraphic.Shape.Rule,
                0,
                0,
                72,
                1,
                Accent
            );
            Anchor(line.rectTransform, new Vector2(.5f, 0), new Vector2(.5f, 0), 0, 2);
            _notice.gameObject.SetActive(false);
        }

        private void ConfigureHelp()
        {
            _helpToggle = AddButton(transform, Vector2.zero, 56, "F1  探索手册", ToggleFieldGuide);
            var guideButton = (RectTransform)_helpToggle.transform.parent;
            Anchor(guideButton, new Vector2(1, 0), new Vector2(1, 0), -20, 16);
            StyleHudShortcut(_helpToggle, "F1", 27, 27);
            FieldGraphic.Create(
                guideButton,
                "Field guide symbol",
                FieldGraphic.Shape.Guide,
                0,
                5,
                23,
                22,
                Muted
            );

            var cameraToggle = AddButton(
                transform,
                Vector2.zero,
                70,
                "F4  摄像头",
                () => _togglePreview?.Invoke()
            );
            var cameraButton = (RectTransform)cameraToggle.transform.parent;
            Anchor(cameraButton, Vector2.one, Vector2.one, -23, -17);
            StyleHudShortcut(cameraToggle, "F4", 44, 26);
            cameraToggle.alignment = TextAnchor.MiddleLeft;
            FieldGraphic.Create(
                cameraButton,
                "Camera body",
                FieldGraphic.Shape.Camera,
                1,
                4,
                26,
                23,
                Accent
            );
            _signalDot = FieldGraphic.Create(
                cameraButton,
                "Signal light",
                FieldGraphic.Shape.Light,
                30,
                12,
                7,
                7,
                Muted
            );
            _help = Group(transform, "Field guide", 0, 0, 540, 400).gameObject;
            Anchor((RectTransform)_help.transform, new Vector2(0, .5f), new Vector2(0, .5f), 12, 0);
            FieldGraphic.Create(
                _help.transform,
                "Smoked glass",
                FieldGraphic.Shape.Wash,
                -84,
                -60,
                702,
                528,
                Ink
            );
            FieldGraphic.Create(
                _help.transform,
                "Title ornament",
                FieldGraphic.Shape.Diamond,
                19,
                26,
                14,
                14,
                Accent
            );
            var heading = Label(_help.transform, "Title", 44, 9, 166, 44, 25);
            heading.fontStyle = FontStyle.Bold;
            heading.text = "操作指南";
            FieldGraphic.Create(
                _help.transform,
                "Upper cut",
                FieldGraphic.Shape.Cut,
                16,
                2,
                81,
                14,
                Accent
            );
            FieldGraphic.Create(
                _help.transform,
                "Lower cut",
                FieldGraphic.Shape.Cut,
                434,
                389,
                80,
                9,
                Muted
            );

            AddButton(_help.transform, new Vector2(416, 16), 100, "关闭  Esc", ToggleHelp);
            string[] names = { "漫游", "手势", "设置" };
            _tabs = new Text[names.Length];
            _tabRules = new FieldGraphic[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                int page = i;
                _tabs[i] = AddButton(
                    _help.transform,
                    new Vector2(26 + 162 * i, 62),
                    158,
                    names[i],
                    () => SelectHelpPage(page)
                );
                _tabs[i].fontSize = 17;
                _tabRules[i] = FieldGraphic.Create(
                    _help.transform,
                    "Tab underline",
                    FieldGraphic.Shape.Rule,
                    44 + 162 * i,
                    96,
                    122,
                    1.5f,
                    Accent
                );
            }
            _rowKeys = new Text[6];
            _rowDescriptions = new Text[6];
            for (int i = 0; i < 6; i++)
            {
                _rowKeys[i] = Label(_help.transform, "Control", 36, 108 + 30 * i, 153, 28, 16);
                _rowKeys[i].color = Accent;
                _rowDescriptions[i] = Label(
                    _help.transform,
                    "Meaning",
                    193,
                    108 + 30 * i,
                    328,
                    28,
                    17
                );
            }
            FieldGraphic.Create(
                _help.transform,
                "Footer rule",
                FieldGraphic.Shape.Rule,
                28,
                304,
                484,
                1,
                Accent
            );
            _helpActions = _help.transform;
            _tutorialButton = AddButton(
                _helpActions,
                new Vector2(28, 315),
                234,
                "教程",
                () =>
                {
                    ToggleHelp();
                    _navigation?.Activate(NavigationAction.Tutorial);
                }
            );
            AddButton(
                _helpActions,
                new Vector2(278, 315),
                234,
                "返程引导  H",
                () =>
                {
                    ToggleHelp();
                    _navigation?.Activate(NavigationAction.Return);
                }
            );
            SelectHelpPage(0);
            _help.SetActive(false);
        }

        private static void StyleHudShortcut(Text label, string shortcut, int x, int width)
        {
            label.rectTransform.anchoredPosition = new Vector2(x, 0);
            label.rectTransform.sizeDelta = new Vector2(width, 32);
            label.color = Muted;
            label.fontSize = 12;
            label.text = shortcut;
        }

        public void SetCameraCaption(string caption)
        {
            if (_signalDot == null)
                return;
            _signalDot.color = caption.Contains("在线") ? Accent : new Color(.52f, .50f, .43f, .8f);
        }

        private static readonly string[][] HelpRows =
        {
            new[]
            {
                "W A S D  /  Shift",
                "移动，按住 Shift 缓行",
                "鼠标  /  方向键",
                "观察四周，Esc 释放鼠标",
                "空格  /  Ctrl",
                "空格跳跃；失重时空格上升、Ctrl 下降",
                "F  /  Enter",
                "操作书架、查看历史或进入时刻",
                "E  /  左 Alt",
                "按 E 拾取，再按 E 放下。左 Alt 辅助握持",
                "M 地图  /  H 返程",
                "箭头指向视线，点为足迹，金色虚线引路",
            },
            new[]
            {
                "左拳  /  右拳",
                "推拉左拳移动，右拳观察，张手停步",
                "捏合抓取",
                "同手再捏放下，另一只手捏合辅助",
                "竖拇指  /  张掌",
                "拇指保持半秒开合书架，稳定张掌确认",
                "单食指  1.2 秒",
                "左手返程，右手开始或跳过教程",
                "F4  /  R  /  C",
                "设备详情、重启摄像头、校准中位",
                "右掌上抬",
                "右手张掌快速上抬跳跃，左拳可同时移动",
            },
            new[]
            {
                "F2  /  F5  /  F6",
                "画质、转向灵敏度、舒适转向",
                "F7  /  Home",
                "调整音乐音量，或重新对齐前方",
                "[   ]  /  P  /  B",
                "切换年代、播放与暂停、时间回溯",
                "1–4  /  Z  /  V",
                "重力方向、区域重力、结构观察",
                "Tab  /  Enter  /  Esc",
                "切换年代选项、确认、取消",
                "T  /  Backspace",
                "开始或跳过教程，预览复位本次实验",
            },
        };

        private void SelectHelpPage(int page)
        {
            _helpPage = page;
            for (int i = 0; i < _tabs.Length; i++)
            {
                _tabs[i].color = i == page ? Pale : Muted;
                _tabs[i].fontStyle = i == page ? FontStyle.Bold : FontStyle.Normal;
                _tabRules[i].gameObject.SetActive(i == page);
            }
            string[] rows = HelpRows[page];
            for (int i = 0; i < _rowKeys.Length; i++)
            {
                _rowKeys[i].text = rows[i * 2];
                _rowDescriptions[i].text = rows[i * 2 + 1];
            }
        }

        public void ToggleHelp()
        {
            bool open = !_help.activeSelf;
            _help.SetActive(open);
            _helpToggle.color = open ? Accent : Muted;
            if (open)
            {
                _tutorialButton.text =
                    _navigation?.TutorialActive == true ? "跳过教程  T" : "重播教程  T";
                SelectHelpPage(_helpPage);
                _help.transform.SetAsLastSibling();
            }
            NotifyGuideChanged();
            if (open)
            {
                _mark.gameObject.SetActive(false);
                _notice.gameObject.SetActive(false);
            }
        }

        private void NotifyGuideChanged()
        {
            HelpChanged?.Invoke();
            _navigation?.SyncVisibility();
        }

        public void ConfigureNavigation(M0Corridor route, ExplorationProfile profile)
        {
            _navigation = gameObject.AddComponent<ExplorationHud>();
            _navigation.Configure(this, route, profile);
        }

        public void NavigationInput(
            HandObservation observation,
            bool enabled,
            bool moving,
            bool looking
        )
        {
            _navigation?.ReadInput(observation, enabled, moving, looking);
        }

        private void Crosshair()
        {
            _aimPoint = FieldGraphic.Create(
                transform,
                "Aim point",
                FieldGraphic.Shape.Diamond,
                0,
                0,
                5,
                5,
                Accent
            );
            Anchor(_aimPoint.rectTransform, Vector2.one * .5f, Vector2.one * .5f, 0, 0);
            _aimPoint.gameObject.SetActive(false);
        }

        public void ShowPickupTarget(bool available)
        {
            _hasPickupTarget = available;
        }

        public bool IsPointerOverButton(Vector2 position)
        {
            if (EventSystem.current == null)
                return false;
            var pointer = new PointerEventData(EventSystem.current) { position = position };
            _pointerHits.Clear();
            _raycaster.Raycast(pointer, _pointerHits);
            return _pointerHits.Count > 0;
        }

        public bool ToggleCamera() => _camera.ToggleRequested();

        public void CameraPreview(
            bool visible,
            HandObservation observation,
            string status,
            string action,
            float forwardCommand = 0,
            float bodySpeed = 0,
            float headingDegrees = 0
        ) => _camera?.Refresh(observation, status);

        public void Status(string text) => _status.text = text;

        public void Status(PlayerPrompt prompt, Camera view)
        {
            Rect canvas = ((RectTransform)transform).rect;
            if (HelpOpen)
            {
                var guide = (RectTransform)_help.transform;
                float margin = Mathf.Clamp(canvas.width * .045f, 16, 60);
                float available = canvas.width - 2 * margin;
                if (_cameraBounds != null && _cameraBounds.gameObject.activeSelf)
                {
                    // Use the live viewfinder's actual extent at this window size, including
                    // its readouts, so the guide remains clear even when F4 details are closed.
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                        (RectTransform)transform,
                        _cameraBounds
                    );
                    available = Mathf.Min(available, bounds.min.x - canvas.xMin - margin - 8);
                }
                guide.localScale =
                    Vector3.one * Mathf.Min(1, available / 540, (canvas.height - 40) / 400);
                guide.anchoredPosition = new Vector2(margin, 0);
                LayoutHandbook(margin, available, canvas.height);
                _mark.gameObject.SetActive(false);
                _notice.gameObject.SetActive(false);
                _aimPoint.gameObject.SetActive(false);
                return;
            }
            bool objectPrompt = prompt.Position.HasValue && !string.IsNullOrEmpty(prompt.Text);
            bool showMark = false;
            if (objectPrompt && view != null)
            {
                Vector3 p = view.WorldToViewportPoint(prompt.Position.Value);
                if (
                    p.z > view.nearClipPlane
                    && p.x > .025f
                    && p.x < .975f
                    && p.y > .055f
                    && p.y < .95f
                )
                {
                    showMark = true;
                    PlaceMark(prompt, p, canvas);
                }
            }
            if (_mark.gameObject.activeSelf != showMark)
                _mark.gameObject.SetActive(showMark);
            bool showAim = _hasPickupTarget && !showMark;
            if (_aimPoint.gameObject.activeSelf != showAim)
                _aimPoint.gameObject.SetActive(showAim);
            string notice =
                objectPrompt || string.IsNullOrEmpty(prompt.Text)
                    ? _navigation?.Prompt
                    : prompt.Text;
            if (!objectPrompt && !string.IsNullOrEmpty(prompt.Control))
                notice = prompt.Control + "    " + notice;
            bool visible = !string.IsNullOrEmpty(notice);
            if (_notice.gameObject.activeSelf != visible)
                _notice.gameObject.SetActive(visible);
            if (!visible)
                return;
            _status.text = notice;
            float width = Mathf.Clamp(
                _status.preferredWidth + 22,
                100,
                Mathf.Min(610, canvas.width - 310)
            );
            _status.rectTransform.sizeDelta = new Vector2(width, 36);
            float height = Mathf.Max(38, _status.preferredHeight + 12);
            _notice.sizeDelta = _status.rectTransform.sizeDelta = new Vector2(width, height);
            _noticeWash.rectTransform.sizeDelta = new Vector2(width + 48, height + 12);
        }

        private void PlaceMark(PlayerPrompt prompt, Vector3 viewport, Rect canvas)
        {
            _mark.anchoredPosition = new Vector2(
                viewport.x * canvas.width,
                viewport.y * canvas.height
            );
            _markCaption.gameObject.SetActive(!CameraOpen);
            _objectText.text = prompt.Text;
            bool key = !string.IsNullOrEmpty(prompt.Control);
            _keyFrame.gameObject.SetActive(key);
            _keyText.text = prompt.Control ?? "";
            float keyWidth = key ? Mathf.Max(26, _keyText.preferredWidth + 13) : 0;
            _keyFrame.sizeDelta = new Vector2(keyWidth, 25);
            _keyText.rectTransform.sizeDelta = new Vector2(keyWidth, 26);
            float textStart = key ? keyWidth + 11 : 2;
            float width = Mathf.Min(_objectText.preferredWidth + 5, canvas.width * .42f);
            _objectText.rectTransform.sizeDelta = new Vector2(width, 32);
            float height = Mathf.Max(31, _objectText.preferredHeight + 3);
            _objectText.rectTransform.sizeDelta = new Vector2(width, height);
            _objectText.rectTransform.anchoredPosition = new Vector2(textStart, height * .5f - 15);
            float total = textStart + width;
            bool left = viewport.x * canvas.width + total + 27 > canvas.width;
            _markCaption.anchoredPosition = new Vector2(left ? -total - 18 : 16, 15);
            _markCaption.sizeDelta = new Vector2(total, 30);
            _objectWash.rectTransform.sizeDelta = new Vector2(total + 45, height + 22);
        }

        public void Button(float left, float width, string text, Action action)
        {
            if (_helpActions == null)
            {
                AddButton(transform, new Vector2(left, _buttonTop), width, text, action);
                return;
            }
            // Destructive controls live inside the guide. Reset keeps the world confirmation.
            AddButton(
                _helpActions,
                new Vector2(28 + 250 * _helpButtonCount++, 355),
                234,
                text,
                () =>
                {
                    ToggleHelp();
                    action();
                }
            );
        }

        internal Text AddButton(
            Transform parent,
            Vector2 position,
            float width,
            string text,
            Action action
        )
        {
            var item = new GameObject(text, typeof(RectTransform), typeof(Image), typeof(Button));
            Rect(item, parent, position, new Vector2(width, 32));
            item.GetComponent<Image>().color = _playerStyle
                ? Color.clear
                : new Color(.075f, .119f, .131f, .90f);
            var button = item.GetComponent<Button>();
            // Enter belongs to the scene's explicit confirmation, not a second UI Submit.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                action();
                if (EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(null);
            });
            var value = Label(item.transform, "Label", 0, 0, (int)width, 32, 17);
            value.alignment = TextAnchor.MiddleCenter;
            button.targetGraphic = value;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.12f, .86f);
            colors.pressedColor = new Color(.85f, .71f, .46f);
            button.colors = colors;
            value.text = text;
            return value;
        }

        private void OnDestroy()
        {
            if (_font != null)
                Destroy(_font);
        }
    }
}
