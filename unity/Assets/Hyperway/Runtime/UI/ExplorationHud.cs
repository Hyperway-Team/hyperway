using Hyperway.Input;
using Hyperway.World;
using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    public sealed class ExplorationHud : MonoBehaviour
    {
        private const float SampleSpacing = 0.5f;
        private const float CaptionHold = 2.8f;
        private const float CaptionFade = .65f;
        private const int MapHeight = 170;
        private readonly ExplorationTutorial _tutorial = new ExplorationTutorial();
        private readonly NavigationPointHold _pointHold = new NavigationPointHold();
        private M0Corridor _route;
        private CapsuleCollider _capsule;
        private ExplorationProfile _profile;
        private M0Hud _hud;
        internal RevisitNavigator Revisit { private get; set; }
        private GameObject _panel;
        private GameObject _mapBox;
        private LocalMapGraphic _map;
        private CanvasGroup _captions;
        private Text _mapTitle;
        private Text _title;
        private Text _detail;
        private Text _opening;
        private bool _mapRequested = true;
        private bool _firstPlayerInput = true;
        private float _captionUntil = float.NegativeInfinity;
        private GameObject _lesson;
        private Text _lessonAction;
        internal bool TutorialActive => _tutorial.Step != TutorialStep.Free;
        internal bool MapVisible => _mapBox.activeInHierarchy;
        internal string Prompt { get; private set; } = "";
        private PortalEndpoint _returnDoor;
        internal bool Guiding => _guiding;
        internal Vector3? GuidanceTarget { get; private set; }
        private bool _guiding;
        private string _notice;
        private float _noticeEnd;
        private float _nextRefresh;
        private Vector3 _lastFoot;

        public void Configure(M0Hud hud, M0Corridor route, ExplorationProfile profile)
        {
            _route = route;
            _capsule = route.World.Explorer.GetComponent<CapsuleCollider>();
            _hud = hud;
            _profile = profile;
            BuildPanel(hud);
            _route.World.Changed += Enter;
            _route.World.ResetPerformed += ResetGuide;
            _route.Network.Traversed += Crossed;
            Enter();
            if (!_profile.TutorialDone)
                BeginTutorial();
            Refresh();
        }

        private void BuildPanel(M0Hud hud)
        {
            _panel = new GameObject("Local exploration", typeof(RectTransform));
            var rect = M0Hud.Rect(_panel, transform, Vector2.zero, new Vector2(497, MapHeight));
            M0Hud.Anchor(rect, Vector2.zero, Vector2.zero, 21, 20);
            _mapBox = new GameObject("Nearby space", typeof(RectTransform), typeof(RectMask2D));
            M0Hud.Rect(_mapBox, _panel.transform, Vector2.zero, new Vector2(218, MapHeight));
            FieldGraphic.Create(
                _mapBox.transform,
                "Survey shading",
                FieldGraphic.Shape.Wash,
                0,
                0,
                218,
                MapHeight,
                M0Hud.FieldInk
            );
            _mapTitle = hud.Label(_mapBox.transform, "Map title", 10, 3, 198, 23, 15);
            _mapTitle.fontStyle = FontStyle.Bold;
            _mapTitle.color = M0Hud.Accent;
            _mapTitle.text = "地图   M";
            var terrain = new GameObject(
                "Surveyed surfaces",
                typeof(RectTransform),
                typeof(RawImage)
            );
            M0Hud.Rect(terrain, _mapBox.transform, new Vector2(8, 28), new Vector2(202, 134));
            var surface = terrain.GetComponent<RawImage>();
            surface.raycastTarget = false;
            var drawing = new GameObject(
                "Local section",
                typeof(RectTransform),
                typeof(LocalMapGraphic)
            );
            M0Hud.Rect(drawing, _mapBox.transform, new Vector2(8, 28), new Vector2(202, 134));
            _map = drawing.GetComponent<LocalMapGraphic>();
            _map.raycastTarget = false;
            var landmarks = new Text[4];
            for (int i = 0; i < landmarks.Length; i++)
            {
                Vector2 size = LocalMapGraphic.LandmarkLabelSize;
                var label = hud.Label(
                    drawing.transform,
                    "Map landmark",
                    0,
                    0,
                    (int)size.x,
                    (int)size.y,
                    13
                );
                label.alignment = TextAnchor.MiddleCenter;
                label.color = M0Hud.Pale;
                var outline = label.gameObject.AddComponent<Outline>();
                outline.effectColor = M0Hud.FieldInk;
                outline.effectDistance = new Vector2(1f, -1f);
                M0Hud.Anchor(label.rectTransform, Vector2.one * .5f, Vector2.one * .5f, 0, 0);
                label.gameObject.SetActive(false);
                landmarks[i] = label;
            }
            _map.SetSurface(surface, landmarks);
            var labels = new GameObject("Map captions", typeof(RectTransform), typeof(CanvasGroup));
            M0Hud.Rect(labels, _panel.transform, Vector2.zero, new Vector2(497, MapHeight));
            _captions = labels.GetComponent<CanvasGroup>();
            _captions.alpha = 0;
            _captions.interactable = false;
            _captions.blocksRaycasts = false;
            _title = hud.Label(labels.transform, "Current place", 229, 52, 258, 27, 19);
            _detail = hud.Label(labels.transform, "Current epoch", 229, 77, 258, 22, 14);
            _opening = hud.Label(labels.transform, "Return direction", 229, 96, 258, 26, 14);
            _opening.color = M0Hud.Accent;

            _lesson = hud.Panel(
                "First exploration tutorial",
                transform,
                0,
                0,
                347,
                129,
                M0Hud.FieldInk
            );
            _lesson.GetComponent<Image>().raycastTarget = false;
            M0Hud.Anchor(
                (RectTransform)_lesson.transform,
                new Vector2(0, 1),
                new Vector2(0, 1),
                20,
                -18
            );
            var lessonTitle = hud.Label(_lesson.transform, "Tutorial title", 13, 7, 220, 24, 17);
            lessonTitle.text = "初次探索";
            lessonTitle.fontStyle = FontStyle.Bold;
            var guide = hud.Label(_lesson.transform, "Guide location", 13, 35, 321, 24, 15);
            guide.text = "F1  打开右下角的探索手册";
            var controls = hud.Label(_lesson.transform, "Controls location", 13, 60, 321, 24, 15);
            controls.text = "手册上方可打开操作指南和关于";
            _lessonAction = hud.Label(_lesson.transform, "Practice", 13, 91, 321, 27, 15);
            _lessonAction.color = M0Hud.Accent;
            var skip = hud.Label(_lesson.transform, "Skip shortcut", 238, 7, 94, 24, 13);
            skip.alignment = TextAnchor.MiddleRight;
            skip.text = "T 跳过";
            _lesson.SetActive(false);
        }

        private void ToggleMap()
        {
            _mapRequested = !_mapRequested;
            SyncVisibility();
            RevealCaptions();
        }

        private void RevealCaptions()
        {
            _captionUntil = Time.unscaledTime + CaptionHold;
            _captions.alpha = 1;
        }

        internal void SyncVisibility()
        {
            _mapBox.SetActive(_mapRequested);
            _panel.SetActive(!_hud.HelpOpen || _hud.RevisitOpen);
            float left = _mapRequested ? 229 : 0;
            _title.rectTransform.anchoredPosition = new Vector2(left, _mapRequested ? -52 : -89);
            _detail.rectTransform.anchoredPosition = new Vector2(left, _mapRequested ? -77 : -114);
            _opening.rectTransform.anchoredPosition = new Vector2(left, _mapRequested ? -96 : -59);
            _nextRefresh = 0;
        }

        private void Enter()
        {
            RuntimeWorld world = _route.World;
            NodeSpace space = world.Node(world.Session.CurrentNode);
            _profile.Visit(space.Id);
            bool cutaway = space.Id.Place == "corridor";
            _mapTitle.text = cutaway ? "回廊局部剖视   M" : "地图   M";
            int separator = space.Label.IndexOf(" · ", System.StringComparison.Ordinal);
            _title.text = separator < 0 ? space.Label : space.Label.Substring(0, separator);
            _detail.text = separator < 0 ? "" : space.Label.Substring(separator + 3);
            _map.Invalidate();
            SyncVisibility();
            if (!_firstPlayerInput)
                RevealCaptions();
            _lastFoot = space.Frame.InverseTransformPoint(world.Explorer.position);
            _profile.AddFootprint(space.Id, _lastFoot);
            _tutorial.ResetPose(world.Explorer.position, _route.View.transform.forward);
            if (_guiding && space.Id.Equals(_route.Home))
            {
                _guiding = false;
                SyncVisibility();
                Announce("已沿通路回到起源之室");
            }
            UpdateReturnDoor();
            _nextRefresh = 0;
        }

        private void Crossed(PortalEndpoint from)
        {
            _profile.MarkPath(from.Id);
            _profile.MarkPath(from.Target.Id);
            UpdateReturnDoor();
            _nextRefresh = 0;
        }

        private void UpdateReturnDoor() =>
            _returnDoor =
                _guiding && _route.Journey?.InDestination != true
                    ? ExplorationNavigation.NextHome(
                        _route.World.Session.CurrentNode,
                        _route.Home,
                        _route.Network.Endpoints,
                        _profile.Walked
                    )
                    : null;

        private void ResetGuide()
        {
            _guiding = false;
            _returnDoor = null;
            _map.Invalidate();
            _nextRefresh = 0;
        }

        private void BeginTutorial()
        {
            _tutorial.Begin(_route.World.Explorer.position, _route.View.transform.forward);
        }

        private void Announce(string text)
        {
            _notice = text;
            _noticeEnd = Time.unscaledTime + 4;
        }

        public void ReadInput(HandObservation observation, bool enabled, bool moving, bool looking)
        {
            if (_firstPlayerInput && enabled)
            {
                _firstPlayerInput = false;
                RevealCaptions();
            }
            NavigationAction gesture = _pointHold.Read(
                enabled ? observation : null,
                Time.unscaledTime
            );
            if (enabled)
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.M))
                    ToggleMap();
                if (UnityEngine.Input.GetKeyDown(KeyCode.H))
                    gesture = NavigationAction.Return;
                else if (UnityEngine.Input.GetKeyDown(KeyCode.T))
                    gesture = NavigationAction.Tutorial;
                Activate(gesture);
            }
            if (
                _tutorial.Observe(
                    _route.World.Explorer.position,
                    _route.View.transform.forward,
                    moving,
                    looking,
                    Time.unscaledTime,
                    enabled
                )
            )
            {
                _profile.FinishTutorial();
                Announce("移动与观察已掌握");
                _nextRefresh = 0;
            }
        }

        internal void Activate(NavigationAction action)
        {
            if (action == NavigationAction.None)
                return;
            if (action == NavigationAction.Return)
            {
                RevealCaptions();
                if (_route.World.Session.CurrentNode.Equals(_route.Home))
                    Announce("你已在起源之室。进入回廊后可开启返程。");
                else
                {
                    _guiding = !_guiding;
                    if (_guiding)
                        _mapRequested = true;
                    SyncVisibility();
                    _route.Journey?.SetReturnGuide(_guiding);
                    UpdateReturnDoor();
                }
            }
            else if (_tutorial.Step == TutorialStep.Free)
            {
                _noticeEnd = 0;
                BeginTutorial();
            }
            else
            {
                _tutorial.Finish();
                _profile.FinishTutorial();
                Announce("已跳过教程　·　自由探索");
            }
            _nextRefresh = 0;
        }

        private void LateUpdate()
        {
            if (_route == null)
                return;
            float now = Time.unscaledTime;
            if (_captions.alpha > 0)
                _captions.alpha = 1 - Mathf.SmoothStep(0, 1, (now - _captionUntil) / CaptionFade);
            if (now >= _nextRefresh)
                Refresh();
        }

        private void Refresh()
        {
            _nextRefresh = Time.unscaledTime + 0.12f;
            RuntimeWorld world = _route.World;
            NodeSpace space = world.Node(world.Session.CurrentNode);
            Vector3 player = world.Explorer.position;
            Vector3 local = space.Frame.InverseTransformPoint(player);
            if ((local - _lastFoot).sqrMagnitude >= SampleSpacing * SampleSpacing)
            {
                _profile.AddFootprint(space.Id, local);
                _lastFoot = local;
            }
            Vector3 forward = world.Explorer.rotation * Vector3.forward;
            PortalEndpoint door = _guiding ? _returnDoor : null;
            Vector3 target =
                door == null ? player : ExplorationNavigation.ThroughPoint(door, player, _capsule);
            Vector3 waypoint = default;
            bool followingTrail =
                _guiding
                && _route.Journey != null
                && _route.Journey.TryReturnWaypoint(out waypoint);
            if (followingTrail)
                target = waypoint;
            GuidanceTarget = _guiding && (followingTrail || door != null) ? target : (Vector3?)null;
            if (Revisit?.Active == true)
            {
                GuidanceTarget = Revisit.Waypoint;
                followingTrail = true;
                RevealCaptions();
            }
            if (MapVisible)
                _map.Refresh(
                    space,
                    player,
                    forward,
                    world.Explorer.rotation * Vector3.up,
                    _route.Network.Endpoints,
                    _profile,
                    followingTrail ? null : _returnDoor,
                    GuidanceTarget
                );
            if ((_guiding || Revisit?.Active == true) && GuidanceTarget.HasValue)
            {
                Vector3 offset = Quaternion.Inverse(world.Explorer.rotation) * (target - player);
                string distance = offset.magnitude.ToString(offset.magnitude < 1f ? "F1" : "F0");
                _opening.text =
                    (Revisit?.Active == true ? "再访 · " : "返程 · ")
                    + ExplorationNavigation.Bearing(offset)
                    + $"  {distance} m";
            }
            else if (_guiding)
                _opening.text =
                    _route.Journey?.InDestination == true ? "返程 · 返回交界" : "暂无返程通路";
            else
                _opening.text = "";
            _lesson.SetActive(TutorialActive && !_hud.HelpOpen && !_firstPlayerInput);
            _lessonAction.text = _tutorial.Step switch
            {
                TutorialStep.Move => "WASD 移动 / 左拳前推",
                TutorialStep.Look => "鼠标观察 / 拖动右拳",
                _ => "",
            };
            Prompt = Time.unscaledTime < _noticeEnd ? _notice : "";
        }

        private void OnDestroy()
        {
            if (_route == null)
                return;
            if (_route.World != null)
            {
                _route.World.Changed -= Enter;
                _route.World.ResetPerformed -= ResetGuide;
            }
            if (_route.Network != null)
                _route.Network.Traversed -= Crossed;
        }
    }
}
