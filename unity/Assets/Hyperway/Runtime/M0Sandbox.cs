using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Hyperway.Input;
using Hyperway.UI;
using Hyperway.World;
using UnityEngine;
using UnityEngine.Rendering;
using Keyboard = UnityEngine.Input;

namespace Hyperway
{
    /// <summary>Engineering scene host; world state, motion, carrying and entrances have separate owners.</summary>
    public sealed class M0Sandbox : MonoBehaviour
    {
        [SerializeField]
        private Material _fixtureMaterial;

        [SerializeField]
        private Material _portalMaterial;

        [SerializeField]
        private RenderPipelineAsset _highPipeline;

        [SerializeField]
        private RenderPipelineAsset _lowPipeline;

        [SerializeField]
        private GameObject _stationAsset;
        private M0Corridor _route;
        private InteriorAssets _interior;
        private readonly GestureMotion _eraGestures = new GestureMotion();
        private int _actionChoice = -1;
        private double _victorySince = -1;
        private bool _victoryFired;
        private static readonly string[] EraChoices =
        {
            "显现身边历史",
            "前一阶段",
            "后一阶段",
            "播放 / 暂停",
            "回溯",
            "正常重力",
            "重力反转",
            "侧向重力",
            "零重力",
            "区域重力场",
            "结构观察",
            "重置实验",
        };
        private bool EraControls => _route?.Journey?.InDestination == true;
        private bool _lowQuality;
        public ExplorationProfile Profile { get; private set; }
        private float _nextProfileFlush;
        private float _settingsFeedbackUntil;
        private Rigidbody _hintHeldBody;
        private float _releaseHintUntil;
        private string _settingsFeedback;
        private CameraSupervisor _cameraProcess;
        private RouteGestures _routeGestures;
        private bool _previewVisible = true;

        private ArrivalTitle _arrivalTitle;
        private readonly GestureIntents _gestures = new GestureIntents();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private string _inputStatus = "not_started";
        private bool _focused = true;
        private bool _cancelingPreview;
        private bool _pointerCaptured;
        private bool _guideChanged;
        private bool _guideEscape;
        private bool _keyboardHolding;
        private bool _handHolding;
        private string _reportPath;
        private string _screenshotPath;
        private float _smokeSeconds;
        private bool _captured;
        private int _frames;
        private double _frameSeconds;
        private float _maxFrameSeconds;
        private M0Hud _hud;
        private ExplorationTasks _gameplayTasks;
        private RevisitNavigator _revisit;
        private bool _recordPlayerExit;
        private PendingAction _pending;
        private Vector3 _pendingGravity;
        private M0RuntimeProbe _probe;
        private M0RuntimeProbe.Report _probeReport;
        private M0RouteProbe.Report _routeProbeReport;
        private JunctionRecording _interiorRecording;
        private PlayerMetrics _metrics;
        private PlayerMetrics.Report _finalMetrics;
        private int _runtimeCycles = 1;
        private CameraRecoveryProbe.Report _cameraProbeReport;
        private readonly InputEvidence _inputEvidence = new InputEvidence();
        private DiagnosticRequest _diagnostics;
        public bool ProbeCameraEnabled { get; private set; }
        private double _probeFinishedAt = -1;
        public M0Fixture Fixture { get; private set; }
        public bool AutomatedDrive { get; set; }
        public string ScreenshotPath => _screenshotPath;
        private RuntimeWorld World => _route != null ? _route.World : Fixture.World;
        private ExplorerMotor Motor => _route != null ? _route.Motor : Fixture.Motor;
        private CarryController Carry => _route != null ? _route.Carry : Fixture.Carry;
        private Camera View => _route != null ? _route.View : Fixture.View;

        private enum PendingAction
        {
            None,
            Gravity,
            Earlier,
            Later,
            Play,
            Reverse,
            Reset,
            Regions,
        }

        public void SetFixtureMaterials(
            Material surface,
            Material portal,
            RenderPipelineAsset high = null,
            RenderPipelineAsset low = null
        )
        {
            _fixtureMaterial = surface;
            _portalMaterial = portal;
            _highPipeline = high;
            _lowPipeline = low;
        }

        public void SetRouteAsset(GameObject station) => _stationAsset = station;

        private void Awake()
        {
            _interior = GetComponent<InteriorAssets>();
            bool playerRoute = _stationAsset != null;
            _cameraProcess = new CameraSupervisor(() => new CameraProcess(preview: playerRoute));
            if (playerRoute)
                _routeGestures = new RouteGestures();
            string[] arguments = Environment.GetCommandLineArgs();
            string profilePath = null;
            for (int i = 0; i + 1 < arguments.Length; i++)
            {
                if (arguments[i] == "--profile")
                    profilePath = arguments[i + 1];
                if (arguments[i] == "--smoke-report")
                    _reportPath = arguments[i + 1];
                if (arguments[i] == "--smoke-screenshot")
                    _screenshotPath = arguments[i + 1];
                if (
                    arguments[i] == "--smoke-seconds"
                    && float.TryParse(
                        arguments[i + 1],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float seconds
                    )
                )
                    _smokeSeconds = Mathf.Clamp(seconds, 1, 3600);
                if (
                    arguments[i] == "--runtime-cycles"
                    && int.TryParse(arguments[i + 1], out int cycles)
                )
                    _runtimeCycles = Mathf.Clamp(cycles, 1, 200);
            }
            int soak = Array.IndexOf(arguments, "--soak-player");
            int soakMinutes = 30;
            int soakDuration = Array.IndexOf(arguments, "--soak-minutes");
            if (
                soak >= 0
                && (
                    _interior == null
                    || soak + 1 >= arguments.Length
                    || arguments[soak + 1].StartsWith("-")
                    || (
                        soakDuration >= 0
                        && (
                            soakDuration + 1 >= arguments.Length
                            || !int.TryParse(arguments[soakDuration + 1], out soakMinutes)
                            || soakMinutes < 1
                            || soakMinutes > 45
                        )
                    )
                )
            )
            {
                UnityEngine.Debug.LogError(
                    "Use --soak-player <output directory> [--soak-minutes 1..45]."
                );
                enabled = false;
                Application.Quit(2);
                return;
            }
            bool probe = Array.IndexOf(arguments, "--runtime-probe") >= 0;
            bool cameraProbe = Array.IndexOf(arguments, "--camera-probe") >= 0;
            if (
                soak >= 0
                && (
                    probe
                    || cameraProbe
                    || _smokeSeconds > 0
                    || Array.IndexOf(arguments, "--junction-record") >= 0
                    || Array.IndexOf(arguments, "--exploration-record") >= 0
                )
            )
            {
                UnityEngine.Debug.LogError(
                    "Start the soak run without other timed or automated probes."
                );
                enabled = false;
                Application.Quit(2);
                return;
            }
            _diagnostics = new DiagnosticRequest(
                probe,
                cameraProbe,
                Array.IndexOf(arguments, "--no-camera") >= 0
            );
            if (_diagnostics.Failure != "")
            {
                enabled = false;
                Application.Quit(2);
                return;
            }
            if (cameraProbe && _smokeSeconds == 0)
                _smokeSeconds = 55;
            if (_smokeSeconds > 0 || probe)
                _metrics = new PlayerMetrics();
            if (probe && _smokeSeconds == 0)
                _smokeSeconds =
                    _interior != null ? 600
                    : playerRoute ? 240
                    : 90;
            if (
                _interior != null
                && (
                    Array.IndexOf(arguments, "--junction-preview") >= 0
                    || Array.IndexOf(arguments, "--junction-record") >= 0
                )
            )
                _interior.LayoutReview = true;
            int observe = Array.IndexOf(arguments, "--observe-player");
            bool observePlayer =
                _interior != null && observe >= 0 && observe + 1 < arguments.Length;
            bool diagnosticRun =
                observePlayer
                || soak >= 0
                || Array.IndexOf(arguments, "--junction-record") >= 0
                || Array.IndexOf(arguments, "--exploration-record") >= 0
                || probe
                || cameraProbe
                || _smokeSeconds > 0
                || _reportPath != null
                || Application.isEditor
                || Array.IndexOf(arguments, "--trace-route") >= 0
                || Application.isBatchMode
                || Array.Exists(
                    arguments,
                    a => string.Equals(a, "-runTests", StringComparison.OrdinalIgnoreCase)
                );
            if (
                playerRoute
                && profilePath == null
                && !diagnosticRun
                && _interior?.LayoutReview != true
            )
                // Unity includes the display name in its default path. Keep existing profiles
                // at their established locations across application renames and reinstalls.
                profilePath = Path.Combine(
                    Path.GetDirectoryName(Application.persistentDataPath),
                    _interior != null ? "Hyperway" : "Hyperway M1",
                    "exploration.json"
                );
            Profile = new ExplorationProfile(playerRoute ? profilePath : null);
            _lowQuality = Profile.LowQuality || Array.IndexOf(arguments, "--low-quality") >= 0;
            _previewVisible = Profile.PreviewVisible;
            Application.targetFrameRate = 60;
            if (_smokeSeconds > 0)
                Application.runInBackground = true;
            var root = new GameObject(playerRoute ? "M0 corridor route" : "M0 world fixture");
            root.transform.SetParent(transform, false);
            bool renderViews = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            if (playerRoute)
            {
                _route = root.AddComponent<M0Corridor>();
                if (_interior != null)
                    _route.ConfigureInterior(
                        _interior,
                        _stationAsset,
                        (
                            _interior.LayoutReview
                            || Array.IndexOf(arguments, "--junction-preview") >= 0
                            || Array.IndexOf(arguments, "--junction-record") >= 0
                        ),
                        renderViews ? _portalMaterial : null
                    );
                else
                    _route.Configure(
                        _stationAsset,
                        _fixtureMaterial,
                        _portalMaterial,
                        renderViews,
                        Array.IndexOf(arguments, "--trace-route") >= 0
                    );
            }
            else
            {
                Fixture = root.AddComponent<M0Fixture>();
                Fixture.Configure(_fixtureMaterial, _portalMaterial, renderViews);
            }
            Motor.TurnSensitivity = Profile.Sensitivity;
            Motor.ComfortTurn = Profile.ComfortTurn;
            ApplyQuality();
            if (_route?.Journey != null && renderViews)
                root.AddComponent<ExplorationScore>().Configure(_route.Journey, Profile);
            var overlay = new GameObject("M0 overlay", typeof(RectTransform));
            _hud = overlay.AddComponent<M0Hud>();
            _hud.Configure(playerRoute);
            if (playerRoute)
            {
                _hud.ConfigureNavigation(_route, Profile);
                if (
                    _route.Journey != null
                    && !_interior.LayoutReview
                    && Array.IndexOf(arguments, "--junction-preview") < 0
                )
                {
                    _gameplayTasks = new ExplorationTasks(_route, Profile);
                    _revisit = root.AddComponent<RevisitNavigator>();
                    _revisit.Configure(_route);
                    _hud.ConfigureHandbook(_route, _gameplayTasks, Profile, _revisit.Navigate);
                    _hud.ConfigureRevisitMap(_revisit);
                    _recordPlayerExit = !diagnosticRun || (profilePath != null && observePlayer);
                }
                _hud.ConfigurePlayerControls(ToggleCameraPanel, StartCamera, RecenterInput);
                _hud.HelpChanged += OnHelpChanged;
                if (Profile.Notice.Length > 0)
                    ShowSetting(Profile.Notice);
                _hud.Button(12, 138, "复位本次实验", () => _pending = PendingAction.Reset);
                _hud.Button(158, 74, "退出", () => QuitWithReport(0));
            }
            else
            {
                _hud.Button(12, 108, "前一阶段", () => _pending = PendingAction.Earlier);
                _hud.Button(126, 108, "后一阶段", () => _pending = PendingAction.Later);
                _hud.Button(240, 108, "暂停年代", () => World.Timeline.Pause());
                _hud.Button(354, 176, "重置全部本次实验", () => _pending = PendingAction.Reset);
                _hud.Button(536, 90, "退出", () => QuitWithReport(0));
                _hud.Button(632, 190, "区域重力示例（Z）", () => _pending = PendingAction.Regions);
            }
            ProbeCameraEnabled = Array.IndexOf(arguments, "--no-camera") < 0;
            if (ProbeCameraEnabled)
                StartCamera();
            if (cameraProbe && ProbeCameraEnabled)
            {
                CameraRecoveryProbe recovery = root.AddComponent<CameraRecoveryProbe>();
                _cameraProbeReport = recovery.Result;
                recovery.Configure(_cameraProcess, StartCamera);
            }
            if (observePlayer)
            {
                var observation = root.AddComponent<PlayerObservation>();
                string observationFolder = arguments[observe + 1];
                StartCoroutine(
                    observation.Record(_route, Profile, observationFolder, _gameplayTasks, _revisit)
                );
                if (renderViews && Array.IndexOf(arguments, "--record-player") >= 0)
                    _route.View.gameObject.AddComponent<PlayerRecording>().Begin(observationFolder);
            }
            int junctionRecord = Array.IndexOf(arguments, "--junction-record");
            int fullRecord = Array.IndexOf(arguments, "--exploration-record");
            if (soak >= 0 && renderViews && _route?.Journey != null)
            {
                AutomatedDrive = true;
                Application.runInBackground = true;
                _interiorRecording = root.AddComponent<JunctionRecording>();
                _interiorRecording.BeginSoak(_route, arguments[soak + 1], soakMinutes);
            }
            else if (soak >= 0)
            {
                UnityEngine.Debug.LogError("The soak run requires the rendered interior Player.");
                enabled = false;
                Application.Quit(2);
            }
            else if (_interior != null && (probe || junctionRecord >= 0 || fullRecord >= 0))
            {
                AutomatedDrive = true;
                Application.runInBackground = true;
                overlay.SetActive(false);
                int recordFlag = fullRecord >= 0 ? fullRecord : junctionRecord;
                if (recordFlag == arguments.Length - 1)
                    throw new ArgumentException("Recording requires an output directory.");
                string output =
                    recordFlag >= 0
                        ? arguments[recordFlag + 1]
                        : Path.Combine(
                            Path.GetDirectoryName(
                                Path.GetFullPath(
                                    _reportPath
                                        ?? Path.Combine(
                                            Application.temporaryCachePath,
                                            "probe.json"
                                        )
                                )
                            ),
                            "interior-probe"
                        );
                _interiorRecording = root.AddComponent<JunctionRecording>();
                _interiorRecording.Begin(_route, output, junctionRecord < 0, recordFlag >= 0);
            }
            else if (probe)
            {
                AutomatedDrive = true;
                if (playerRoute)
                {
                    var routeProbe = root.AddComponent<M0RouteProbe>();
                    _routeProbeReport = routeProbe.Result;
                    routeProbe.Begin(_route, _screenshotPath);
                }
                else
                {
                    _probe = root.AddComponent<M0RuntimeProbe>();
                    _probe.Configure(this, _runtimeCycles);
                    _probeReport = _probe.Result;
                }
            }
            if (
                _interior != null
                && !_interior.LayoutReview
                && !AutomatedDrive
                && !Application.isEditor
                && !Application.isBatchMode
            )
                _arrivalTitle = ArrivalTitle.Create(transform);
        }

        private void StartCamera()
        {
            _gestures.Reset();
            _eraGestures.Reset();
            _actionChoice = -1;
            _victorySince = -1;
            _victoryFired = false;
            _routeGestures?.Reset();
            // The Windows Mono path parser can collapse a forward-slash UNC prefix.
            string dataPath = Application.dataPath.Replace('/', Path.DirectorySeparatorChar);
            string directory = Application.isEditor
                ? Path.GetFullPath(Path.Combine(dataPath, "../.."))
                : Path.GetDirectoryName(dataPath);
            _cameraProcess.Start(directory, Application.isEditor);
        }

        public void RestartCameraForProbe()
        {
            if (AutomatedDrive && ProbeCameraEnabled)
                StartCamera();
        }

        private void FixedUpdate()
        {
            if (!AutomatedDrive && _arrivalTitle == null)
                _gameplayTasks?.Observe(Time.fixedDeltaTime);
        }

        private void Update()
        {
            if (_arrivalTitle != null)
                return;
            _frames++;
            if (Time.unscaledTime >= _nextProfileFlush)
            {
                Profile.Flush();
                _nextProfileFlush = Time.unscaledTime + 2f;
            }
            _metrics?.Sample(Time.unscaledDeltaTime);
            _frameSeconds += Time.unscaledDeltaTime;
            _maxFrameSeconds = Mathf.Max(_maxFrameSeconds, Time.unscaledDeltaTime);
            if (!AutomatedDrive && _focused && Keyboard.GetKeyDown(KeyCode.R))
                StartCamera();
            if (_guideEscape && !Keyboard.GetKey(KeyCode.Escape))
                _guideEscape = false;
            if (!AutomatedDrive && _focused && _route != null)
            {
                if (Keyboard.GetKeyDown(KeyCode.F1))
                    _hud.ToggleFieldGuide();
                else if (_hud.HelpOpen && Keyboard.GetKeyDown(KeyCode.Escape))
                    _hud.CloseOrBack();
                if (Keyboard.GetKeyDown(KeyCode.J))
                    _hud.ToggleRevisit();
                if (Keyboard.GetKeyDown(KeyCode.F4))
                    ToggleCameraPanel();
            }
            HandObservation observation = _cameraProcess.Current(out _inputStatus);
            float forwardCommand = 0;
            if (!AutomatedDrive && (_hud.HelpOpen || _guideChanged || _guideEscape))
            {
                _guideChanged = false;
                // Keep only the grip that brought this body into the guide. Camera
                // traffic cannot prolong a keyboard grip or initiate a new grab here.
                if (_handHolding)
                    _handHolding = _routeGestures
                        .ReadCurrent(
                            observation,
                            _inputStatus,
                            _focused,
                            _clock.Elapsed.TotalMilliseconds
                        )
                        .Hold;
                bool held =
                    World.HeldBody != null && _focused && (_keyboardHolding || _handHolding);
                ReadCarry(held, _handHolding);
                _hud.NavigationInput(null, false, false, false);
                if (_focused)
                {
                    ReadSettingsKeys();
                    if (_hud.RevisitOpen)
                        ReadRevisitMenu(observation);
                    if (_hud.HandbookVisible)
                        _hud.ReadHandbookKeys(
                            (Keyboard.GetKeyDown(KeyCode.DownArrow) ? 1 : 0)
                                - (Keyboard.GetKeyDown(KeyCode.UpArrow) ? 1 : 0),
                            Keyboard.GetKeyDown(KeyCode.Return)
                        );
                }
            }
            else if (!AutomatedDrive)
            {
                HandObservation tracked = _focused ? observation : null;
                double now = _clock.Elapsed.TotalMilliseconds;
                OperationIntent gesture =
                    _routeGestures != null
                        ? _routeGestures.ReadCurrent(
                            observation,
                            _inputStatus,
                            _focused,
                            now,
                            _pending == PendingAction.None
                                && !_gestures.Calibration.Collecting
                                && _route.Journey?.WithinBookshelfReach == true
                        )
                        : _gestures.Read(tracked, now);
                float moveScale =
                    _interior != null && Keyboard.GetKey(KeyCode.LeftShift) ? .2f : 1f;
                var keyboard = new OperationIntent(
                    _focused
                        ? new Vector2(
                            MoveAxis(KeyCode.A, KeyCode.D, "StickHorizontal"),
                            MoveAxis(KeyCode.S, KeyCode.W, "StickVertical")
                        ) * moveScale
                        : Vector2.zero,
                    _focused ? KeyboardLook() : Vector2.zero,
                    cancel: Keyboard.GetKey(KeyCode.Escape),
                    confirm: _focused && Keyboard.GetKeyDown(KeyCode.Return),
                    stageStep: _focused && (_route == null || EraControls)
                        ? (Keyboard.GetKeyDown(KeyCode.RightBracket) ? 1 : 0)
                            - (Keyboard.GetKeyDown(KeyCode.LeftBracket) ? 1 : 0)
                        : 0,
                    gravityStep: _focused
                    && (_route == null || EraControls)
                    && Keyboard.GetKeyDown(KeyCode.G)
                        ? 1
                        : 0,
                    viewChange: _focused
                        ? (
                            (Keyboard.GetKey(KeyCode.Equals) ? 1 : 0)
                            - (Keyboard.GetKey(KeyCode.Minus) ? 1 : 0)
                        ) * Time.deltaTime
                        : 0,
                    jump: _focused && Keyboard.GetKeyDown(KeyCode.Space)
                );
                if (_interior != null)
                {
                    bool trackedInput = _focused && _inputStatus == "tracking";
                    bool single =
                        trackedInput
                        && tracked?.Hands.Count == 1
                        && tracked.Hands[0].GestureScore >= 0.72;
                    bool victory = EraControls && single && tracked.Hands[0].Gesture == "Victory";
                    if (!victory)
                    {
                        _victorySince = -1;
                        _victoryFired = false;
                    }
                    else if (_victorySince < 0)
                        _victorySince = now;
                    bool choose = victory && !_victoryFired && now - _victorySince >= 700;
                    if (choose || (EraControls && _focused && Keyboard.GetKeyDown(KeyCode.Tab)))
                    {
                        _victoryFired = choose;
                        _actionChoice = (_actionChoice + 1) % EraChoices.Length;
                        _pending = PendingAction.None;
                    }
                    if (!EraControls)
                        _actionChoice = -1;
                    GestureActions discrete = _eraGestures.Read(
                        _inputStatus == "tracking" && !_routeGestures.JumpGestureActive
                            ? tracked
                            : null,
                        now
                    );
                    gesture = new OperationIntent(
                        gesture.Move,
                        gesture.Look,
                        gesture.Cancel || (single && tracked.Hands[0].Gesture == "Thumb_Down"),
                        gesture.Confirm
                            || (
                                discrete.Confirm
                                && (!_route.Journey.InBedroom || _pending != PendingAction.None)
                            ),
                        gesture.Hold,
                        _route.Journey.InBedroom ? 0 : discrete.StageStep,
                        _route.Journey.InBedroom ? 0 : discrete.GravityStep,
                        discrete.ViewChange,
                        gesture.Jump
                    );
                }
                _inputEvidence.Observe(gesture, _routeGestures?.Turn.sqrMagnitude > 0);
                OperationIntent intent = GestureIntents.Combine(keyboard, gesture);
                if (
                    _revisit?.Active == true
                    && (
                        intent.Cancel
                        || intent.Confirm
                        || intent.Move.sqrMagnitude > .015f
                        || intent.Look.sqrMagnitude > .04f
                        || intent.StageStep != 0
                        || intent.GravityStep != 0
                        || Keyboard.GetKeyDown(KeyCode.H)
                        || Keyboard.GetKeyDown(KeyCode.F)
                        || Keyboard.GetKeyDown(KeyCode.Backspace)
                        || intent.Jump
                        || Keyboard.GetKeyDown(KeyCode.LeftControl)
                    )
                )
                    _revisit.Cancel();
                ReadPreviewKeys();
                if (_gestures.Calibration.Collecting)
                    intent = new OperationIntent(Vector2.zero, Vector2.zero, cancel: intent.Cancel);
                if (_actionChoice < 0)
                    ApplyPreviewIntent(intent);
                else
                    intent = new OperationIntent(
                        Vector2.zero,
                        Vector2.zero,
                        intent.Cancel,
                        intent.Confirm,
                        intent.Hold,
                        jump: intent.Jump
                    );
                if (!intent.Cancel)
                    _cancelingPreview = false;
                if (intent.Cancel)
                {
                    _cancelingPreview |=
                        _pending != PendingAction.None
                        || _actionChoice >= 0
                        || _route?.Journey?.Selecting == true;
                    _route?.Journey?.Cancel();
                    _actionChoice = -1;
                    _pending = PendingAction.None;
                    Motor.ClearIntent();
                    if (keyboard.Cancel)
                        _routeGestures?.Reset();
                    World.Timeline.Pause();
                    _gestures.Calibration.Cancel();
                }
                else if (_focused && _interior != null && Keyboard.GetKeyDown(KeyCode.F))
                    FocusHistory();
                else if (intent.Confirm && intent.StageStep == 0 && intent.GravityStep == 0)
                    ConfirmPending();
                bool canLook = _focused && !intent.Cancel && !_gestures.Calibration.Collecting;
                Vector2 pointerTurn = ReadPointerTurn(canLook);
                if (canLook && _routeGestures != null)
                {
                    if (pointerTurn.x == 0)
                        pointerTurn.x = _routeGestures.Turn.x;
                    if (pointerTurn.y == 0)
                        pointerTurn.y = _routeGestures.Turn.y;
                }
                if (_revisit?.Active == true && pointerTurn.sqrMagnitude > 1f)
                    _revisit.Cancel();
                if (_revisit?.Active != true)
                {
                    Motor.Roll =
                        canLook && _route?.Journey?.InHistory == true
                            ? (Keyboard.GetKey(KeyCode.Q) ? 1 : 0)
                                - (Keyboard.GetKey(KeyCode.X) ? 1 : 0)
                                + intent.GravityStep
                            : 0;
                    Motor.Lift =
                        canLook && _interior != null
                            ? (
                                (Keyboard.GetKey(KeyCode.Space) ? 1 : 0)
                                - (Keyboard.GetKey(KeyCode.LeftControl) ? 1 : 0)
                            ) * moveScale
                            : 0;
                    Motor.Read(intent, Time.deltaTime, pointerTurn);
                }
                _hud.NavigationInput(
                    tracked,
                    canLook && _pending == PendingAction.None && _revisit?.Active != true,
                    intent.Move.sqrMagnitude > 0.0001f,
                    intent.Look.sqrMagnitude + pointerTurn.sqrMagnitude > 0.0001f
                );
                forwardCommand = intent.Move.y;
                bool canCarry =
                    _focused && (canLook || (_cancelingPreview && World.HeldBody != null));
                bool toggleCarry = canLook && Keyboard.GetKeyDown(KeyCode.E);
                if (toggleCarry)
                    _keyboardHolding = World.HeldBody == null;
                bool gestureHeld = !_keyboardHolding && !toggleCarry && gesture.Hold;
                ReadCarry(
                    canCarry && (_keyboardHolding || gestureHeld),
                    gestureHeld,
                    _focused && _route != null
                );
                if (_route != null)
                    _hud.ShowPickupTarget(_focused && Carry.CanGrabTarget);
                World.AdvanceTimeline(Time.deltaTime);
            }
            if (_route != null)
                _hud.CameraPreview(
                    _previewVisible,
                    (_inputStatus == "tracking" || _inputStatus == "no_hands")
                        ? _cameraProcess.Receiver?.Preview()
                        : null,
                    _inputStatus,
                    _focused ? _routeGestures.Status : "切回游戏窗口以启用操作",
                    forwardCommand,
                    World.Explorer.velocity.magnitude,
                    World.Explorer.rotation.eulerAngles.y
                );
            if (_route == null)
                _hud.Status(StatusText());
            else
                _hud.Status(RoutePrompt(World), View);
            if (_cameraProbeReport != null && _cameraProbeReport.completed)
            {
                Capture();
                QuitWithReport(_cameraProbeReport.passed ? 0 : 1);
            }
            if (_probe?.Completed == true || _routeProbeReport?.completed == true)
            {
                if (_probeFinishedAt < 0)
                {
                    _probeFinishedAt = _clock.Elapsed.TotalSeconds;
                    Capture();
                }
                if (_clock.Elapsed.TotalSeconds - _probeFinishedAt >= 1)
                    QuitWithReport((_probe?.Result.passed ?? _routeProbeReport.passed) ? 0 : 1);
            }
            else if (_smokeSeconds > 0 && _clock.Elapsed.TotalSeconds >= _smokeSeconds)
            {
                Capture();
                if (_clock.Elapsed.TotalSeconds >= _smokeSeconds + 1)
                    QuitWithReport(_diagnostics.DeadlineExitCode);
            }
        }

        private void ReadRevisitMenu(HandObservation observation)
        {
            var keyboard = new OperationIntent(
                Vector2.zero,
                Vector2.zero,
                confirm: Keyboard.GetKeyDown(KeyCode.Return),
                stageStep: (Keyboard.GetKeyDown(KeyCode.DownArrow) ? 1 : 0)
                    - (Keyboard.GetKeyDown(KeyCode.UpArrow) ? 1 : 0)
            );
            HandObservation tracked = _inputStatus == "tracking" ? observation : null;
            var discrete = _eraGestures.Read(tracked, _clock.Elapsed.TotalMilliseconds);
            bool cancel =
                tracked?.Hands.Count == 1
                && tracked.Hands[0].Gesture == "Thumb_Down"
                && tracked.Hands[0].GestureScore >= .72;
            var gesture = new OperationIntent(
                Vector2.zero,
                Vector2.zero,
                cancel: cancel,
                confirm: discrete.Confirm,
                stageStep: discrete.StageStep
            );
            _hud.ReadRevisitMenu(
                GestureIntents.Combine(keyboard, gesture),
                Keyboard.GetKeyDown(KeyCode.Tab),
                Keyboard.GetKeyDown(KeyCode.B)
            );
        }

        private static float MoveAxis(KeyCode negative, KeyCode positive, string stick)
        {
            bool back = Keyboard.GetKey(negative);
            bool forward = Keyboard.GetKey(positive);
            return back || forward
                ? (forward ? 1 : 0) - (back ? 1 : 0)
                : Keyboard.GetAxisRaw(stick);
        }

        private Vector2 KeyboardLook()
        {
            var look = new Vector2(
                (Keyboard.GetKey(KeyCode.RightArrow) ? 1 : 0)
                    - (Keyboard.GetKey(KeyCode.LeftArrow) ? 1 : 0),
                (Keyboard.GetKey(KeyCode.UpArrow) ? 1 : 0)
                    - (Keyboard.GetKey(KeyCode.DownArrow) ? 1 : 0)
            );
            return look;
        }

        private void ReadCarry(bool hold, bool gestureHeld, bool previewTarget = false)
        {
            var primary =
                gestureHeld && _routeGestures != null ? _routeGestures.PrimaryHand : GripHand.Right;
            bool support =
                (_keyboardHolding && Keyboard.GetKey(KeyCode.LeftAlt))
                || (gestureHeld && _routeGestures?.SupportGrip == true);
            Carry.RequestHold(hold, previewTarget, primary, support);
            bool carried = World.HeldBody != null;
            _keyboardHolding &= carried;
            _handHolding = gestureHeld && carried;
            _routeGestures?.ConfirmHeldObject(_handHolding);
        }

        private void ReleaseCarry()
        {
            _keyboardHolding = false;
            ReadCarry(false, false);
        }

        private Vector2 ReadPointerTurn(bool acceptInput)
        {
            if (!acceptInput || _route == null)
            {
                ReleasePointer();
                return Vector2.zero;
            }
            if (_pointerCaptured && Cursor.lockState == CursorLockMode.Locked)
                return new Vector2(Keyboard.GetAxisRaw("Mouse X"), Keyboard.GetAxisRaw("Mouse Y"))
                    * 2f;

            ReleasePointer();
            Vector3 pointer = Keyboard.mousePosition;
            if (
                (Keyboard.GetMouseButtonDown(0) || Keyboard.GetMouseButtonDown(1))
                && new Rect(0, 0, Screen.width, Screen.height).Contains(pointer)
                && !_hud.IsPointerOverButton(pointer)
            )
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                _pointerCaptured = true;
            }
            return Vector2.zero;
        }

        private void ReleasePointer()
        {
            if (!_pointerCaptured)
                return;
            _pointerCaptured = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void ReadPreviewKeys()
        {
            if (!_focused)
                return;
            if (_interior != null && _interior.LayoutReview)
            {
                if (_route.Journey.InHistory && Keyboard.GetKeyDown(KeyCode.F8))
                    _route.ReturnToReferenceView();
            }
            if (Keyboard.GetKeyDown(KeyCode.Backspace))
            {
                _actionChoice = -1;
                _pending = PendingAction.Reset;
            }
            if (_route == null || EraControls)
                ReadFixtureKeys();
            if (EraControls && Keyboard.GetKeyDown(KeyCode.V))
                _route.Journey.ObserveStructure();
            ReadSettingsKeys();
        }

        private void OnHelpChanged()
        {
            // Both a mouse click and F1/Esc pass through here. Consume the transition
            // frame before accepting world controls, regardless of EventSystem order.
            if (_hud.HelpOpen)
                _revisit?.Cancel();
            _guideChanged = true;
            _guideEscape = _focused && Keyboard.GetKey(KeyCode.Escape);
            ReleasePointer();
            Motor.ClearIntent();
            _routeGestures.Recenter();
            _eraGestures.Reset();
        }

        private void RecenterInput()
        {
            _pending = PendingAction.None;
            _gestures.Reset();
            if (_routeGestures == null)
                _gestures.Calibration.Begin(_clock.Elapsed.TotalMilliseconds);
            else
            {
                _routeGestures.Recenter();
                ShowSetting("手势中位已重设");
            }
            Motor.ClearIntent();
            ReleaseCarry();
        }

        private void ToggleCameraPanel()
        {
            _previewVisible = _hud.ToggleCamera();
            SavePreferences();
        }

        private void ReadSettingsKeys()
        {
            if (_route != null && Keyboard.GetKeyDown(KeyCode.Home))
            {
                Motor.Reorient(
                    World.Node(World.Session.CurrentNode).Frame.forward,
                    _interior != null
                );
                _routeGestures.Recenter();
                ShowSetting("已对齐到当前位置的参照前方");
            }
            if (Keyboard.GetKeyDown(KeyCode.C))
                RecenterInput();
            if (_route != null)
            {
                if (Keyboard.GetKeyDown(KeyCode.F5))
                {
                    Motor.TurnSensitivity =
                        Motor.TurnSensitivity < 1f ? 1f
                        : Motor.TurnSensitivity < 1.5f ? 1.5f
                        : 0.65f;
                    ShowSetting($"转向灵敏度 {Motor.TurnSensitivity:0.##} 倍");
                    SavePreferences();
                }
                if (Keyboard.GetKeyDown(KeyCode.F6))
                {
                    Motor.ComfortTurn = !Motor.ComfortTurn;
                    ShowSetting("舒适限速转向" + (Motor.ComfortTurn ? "已开启" : "已关闭"));
                    SavePreferences();
                }
            }
            if (_interior != null && Keyboard.GetKeyDown(KeyCode.F7))
            {
                Profile.CycleMusicLevel();
                Profile.Flush();
                ShowSetting(
                    Profile.MusicLevel == 0 ? "音乐已关闭" : $"音乐音量 {Profile.MusicLevel} / 3"
                );
            }
            if (Keyboard.GetKeyDown(KeyCode.F2))
            {
                _lowQuality = !_lowQuality;
                ApplyQuality();
                ShowSetting(_lowQuality ? "已切换至低画质" : "已切换至高画质");
                SavePreferences();
            }
        }

        private void SavePreferences()
        {
            Profile.SetPreferences(
                _lowQuality,
                _previewVisible,
                Motor.TurnSensitivity,
                Motor.ComfortTurn
            );
            Profile.Flush();
        }

        private void ShowSetting(string message)
        {
            _settingsFeedback = message;
            _settingsFeedbackUntil = Time.unscaledTime + 4;
        }

        private void ReadFixtureKeys()
        {
            if (Keyboard.GetKeyDown(KeyCode.Alpha1))
                PreviewGravity(Vector3.down * 9.81f);
            if (Keyboard.GetKeyDown(KeyCode.Alpha2))
                PreviewGravity(Vector3.up * 9.81f);
            if (Keyboard.GetKeyDown(KeyCode.Alpha3))
                PreviewGravity(Vector3.right * 9.81f);
            if (Keyboard.GetKeyDown(KeyCode.Alpha4))
                PreviewGravity(Vector3.zero);
            if (Keyboard.GetKeyDown(KeyCode.B))
                _pending = PendingAction.Reverse;
            if (Keyboard.GetKeyDown(KeyCode.P))
            {
                if (World.Timeline.Playing)
                    World.Timeline.Pause();
                else
                    _pending = PendingAction.Play;
            }
            if (Keyboard.GetKeyDown(KeyCode.Z))
                _pending = PendingAction.Regions;
        }

        private void ApplyQuality()
        {
            RenderPipelineAsset pipeline = _lowQuality ? _lowPipeline : _highPipeline;
            if (pipeline != null)
                QualitySettings.renderPipeline = pipeline;
            _route?.Journey?.PeekResolution(_lowQuality);
            foreach (PortalView entrance in GetComponentsInChildren<PortalView>(true))
                entrance.SetResolution(_lowQuality ? 320 : 640);
        }

        private void ApplyPreviewIntent(OperationIntent intent)
        {
            if (_interior != null && _interior.LayoutReview && !_route.Journey.InDestination)
                return;
            if ((_route == null || EraControls) && intent.StageStep != 0)
                _pending = intent.StageStep > 0 ? PendingAction.Later : PendingAction.Earlier;
            if ((_route == null || EraControls) && intent.GravityStep != 0)
            {
                Vector3 gravity =
                    _pending == PendingAction.Gravity
                        ? _pendingGravity
                        : World.Session.Gravity(World.Session.CurrentNode);
                if (gravity.sqrMagnitude < 0.01f)
                    gravity = Vector3.down * 9.81f;
                PreviewGravity(
                    Quaternion.AngleAxis(
                        intent.GravityStep * 90,
                        World.Explorer.rotation * Vector3.forward
                    ) * gravity
                );
            }
            View.fieldOfView = Mathf.Clamp(
                View.fieldOfView + intent.ViewChange * 18,
                _route?.Journey?.InBedroom == true ? 30 : 40,
                85
            );
        }

        private void PreviewGravity(Vector3 gravity)
        {
            _pendingGravity = gravity;
            _pending = PendingAction.Gravity;
        }

        private void FocusHistory()
        {
            _actionChoice = -1;
            _pending = PendingAction.None;
            _route.Journey.Focus();
        }

        private void ConfirmPending()
        {
            if (_actionChoice >= 0)
            {
                int choice = _actionChoice;
                _actionChoice = -1;
                if (choice == 0)
                    FocusHistory();
                else if (choice == 10)
                    _route.Journey.ObserveStructure();
                else if (choice >= 5 && choice <= 8)
                    PreviewGravity(
                        new[] { Vector3.down, Vector3.up, Vector3.right, Vector3.zero }[choice - 5]
                            * 9.81f
                    );
                else if (choice == 3 && World.Timeline.Playing)
                    World.Timeline.Pause();
                else
                    _pending = choice switch
                    {
                        1 => PendingAction.Earlier,
                        2 => PendingAction.Later,
                        3 => PendingAction.Play,
                        4 => PendingAction.Reverse,
                        9 => PendingAction.Regions,
                        _ => PendingAction.Reset,
                    };
                return;
            }
            switch (_pending)
            {
                case PendingAction.None:
                    _route?.Journey?.Confirm();
                    break;
                case PendingAction.Gravity:
                    World.SetGravity(_pendingGravity);
                    break;
                case PendingAction.Earlier:
                    World.ShiftStage(-1);
                    break;
                case PendingAction.Later:
                    World.ShiftStage(1);
                    break;
                case PendingAction.Play:
                    World.Timeline.Play(1);
                    break;
                case PendingAction.Reverse:
                    World.Timeline.Play(-1);
                    break;
                case PendingAction.Reset:
                    ReleaseCarry();
                    _routeGestures?.Reset();
                    World.ResetExperiments();
                    Motor.ResetLook();
                    break;
                case PendingAction.Regions:
                    if (_interior != null)
                        _route.Journey.SetRegions();
                    else
                        Fixture.SetRegionDemo(!Fixture.RegionsEnabled);
                    break;
            }
            _pending = PendingAction.None;
        }

        private void Capture()
        {
            if (_captured)
                return;
            _captured = true;
            if (!string.IsNullOrEmpty(_screenshotPath))
                ScreenCapture.CaptureScreenshot(_screenshotPath);
        }

        private void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            _cancelingPreview = false;
            if (!focused)
            {
                _revisit?.Cancel();
                Profile?.Flush();
            }
            ReleasePointer();
            _gestures.Reset();
            _eraGestures.Reset();
            _actionChoice = -1;
            _victorySince = -1;
            _victoryFired = false;
            _routeGestures?.Reset();
            if (!AutomatedDrive && (Fixture?.Motor != null || _route?.Motor != null))
            {
                Motor.ClearIntent();
                ReleaseCarry();
            }
        }

        private string StatusText()
        {
            RuntimeWorld world = World;
            return "维途 · 集成夹具（虚构阶段，非正式资产）\n"
                + $"当前位置：{world.Node(world.Session.CurrentNode).Label}；年代：{(world.Timeline.Playing ? "播放中" : "停驻")}\n"
                + "WASD 移动 / 方向键观察；按 E 拾取，再按 E 放下。空格跳跃；捏合抓取，松开释放；握拳 / Esc 停止。\n"
                + "[ / ] 预览阶段；P 播放/暂停，B 回溯；Enter / 稳定张掌确认。\n"
                + $"重力：{world.Session.Gravity(world.Session.CurrentNode)} m/s²；1–4 预览修改\n"
                + $"摄像头：{_inputStatus}（R 重启）；携物：{world.Session.HeldId ?? "无"}\n"
                + "挥手预览阶段；拇指向上后旋腕 / G 预览重力；双掌拉开/靠近 / +/- 观察范围\n"
                + _gestures.Calibration.Status
                + "\n"
                + $"画质：{(_lowQuality ? "低" : "高")}（F2 切换）；校准仅在本次运行保留\n"
                + (
                    Fixture.RegionsEnabled
                        ? "区域示例开启：房间左侧向上，右侧朝右，区外遵循节点重力\n"
                        : ""
                )
                + (AutomatedDrive ? "当前为模拟操作诊断，不能作为真实手势验收。\n" : "")
                + (_pending != PendingAction.None ? $"待确认：{PendingLabel()}；Esc 取消\n" : "")
                + (
                    world.ParkedObjects > 0
                        ? $"异常冻结物体：{world.ParkedObjects}；可重置实验恢复\n"
                        : ""
                )
                + world.Feedback;
        }

        private PlayerPrompt RoutePrompt(RuntimeWorld world)
        {
            if (_hintHeldBody != world.HeldBody)
            {
                _hintHeldBody = world.HeldBody;
                _releaseHintUntil = Time.unscaledTime + 1.2f;
            }
            bool usingHands = _inputStatus == "tracking";
            if (_actionChoice >= 0)
                return new PlayerPrompt(
                    EraChoices[_actionChoice]
                        + (
                            usingHands
                                ? "   ·   V 字换项  /  张掌选择"
                                : "   ·   Tab 换项  /  Enter 选择"
                        )
                );
            if (_pending != PendingAction.None)
                return new PlayerPrompt(
                    PendingLabel()
                        + (
                            usingHands
                                ? "   ·   张掌确认  /  拇指向下取消"
                                : "   ·   Enter 确认  /  Esc 取消"
                        )
                );
            if (Time.unscaledTime < _settingsFeedbackUntil)
                return new PlayerPrompt(_settingsFeedback);
            string clue = _hud.TaskHint();
            string taskMessage = _gameplayTasks?.Feedback ?? _revisit?.Status ?? clue;
            if (taskMessage != null)
                return new PlayerPrompt(taskMessage);
            if (_route.Journey?.Selecting == true)
                return _route.Journey.ActionPrompt(usingHands);
            if (_focused && world.HeldBody == null && Carry.TargetBody != null)
                return new PlayerPrompt(
                    "抓取滤芯",
                    usingHands ? "捏合" : "按 E",
                    Carry.TargetBody.worldCenterOfMass
                );
            if (!_hud.HelpOpen && _gameplayTasks?.NearbyClue(Time.unscaledTime) is string nearby)
                return new PlayerPrompt(nearby);
            PlayerPrompt action = _route.Journey?.ActionPrompt(usingHands) ?? default;
            if (!string.IsNullOrEmpty(action.Text))
                return action;
            if (world.HeldBody != null && Time.unscaledTime < _releaseHintUntil)
                return new PlayerPrompt(
                    "放下滤芯",
                    _handHolding ? "再捏合" : "再按 E",
                    world.HeldBody.worldCenterOfMass
                );
            return default;
        }

        private string PendingLabel()
        {
            switch (_pending)
            {
                case PendingAction.Gravity:
                    return _pendingGravity.sqrMagnitude < .01f ? "切换为零重力"
                        : _pendingGravity.y < -1 ? "恢复正常重力"
                        : _pendingGravity.y > 1 ? "反转重力"
                        : "切换为侧向重力";
                case PendingAction.Earlier:
                    return "进入前一已定义阶段";
                case PendingAction.Later:
                    return "进入后一已定义阶段";
                case PendingAction.Play:
                    return "主动播放年代演变";
                case PendingAction.Reverse:
                    return "主动回溯年代演变";
                case PendingAction.Reset:
                    return "全部节点实验与携物恢复初态（本次运行）";
                case PendingAction.Regions:
                    return (Fixture != null ? Fixture.RegionsEnabled : _route.Journey.Regions)
                        ? "关闭区域重力示例"
                        : "开启左/右两个区域重力示例";
                default:
                    return "";
            }
        }

        private void QuitWithReport(int code)
        {
            _finalMetrics = _metrics?.Finish(); // Count the live world, before destruction hides growth.
            Application.Quit(code);
        }

        private void OnApplicationQuit()
        {
            if (_recordPlayerExit && _revisit != null)
            {
                Profile.RecordExit(_revisit.RecordPosition());
                Profile.Flush();
            }
            if (_finalMetrics == null)
                _finalMetrics = _metrics?.Finish();
        }

        private void OnDestroy()
        {
            Profile?.Dispose();
            ReleasePointer();
            if (_hud != null)
                Destroy(_hud.gameObject);
            long observations = _cameraProcess.AcceptedFrames;
            long tracking = _cameraProcess.TrackingFrames;
            int hands = _cameraProcess.MaxHands;
            string failure = _cameraProcess.Receiver?.Failure ?? "";
            _cameraProcess.Dispose();
            if (!string.IsNullOrEmpty(_reportPath))
            {
                var report = new SmokeReport
                {
                    engine = Application.unityVersion,
                    frames = _frames,
                    meanFrameMs = _frames > 0 ? _frameSeconds / _frames * 1000 : 0,
                    maxFrameMs = _maxFrameSeconds * 1000,
                    cameraStatus = _inputStatus,
                    cameraObservations = observations,
                    cameraTrackingFrames = tracking,
                    cameraMaxHands = hands,
                    receiverFailure = failure,
                    cameraCleanupFailure = _cameraProcess.Failure == "camera_cleanup_failed",
                    runtimeProbe = _probeReport,
                    routeProbe = _routeProbeReport,
                    interiorProbe = _interiorRecording?.Result,
                    metrics = _finalMetrics ?? _metrics?.Finish(),
                    cameraProbe = _cameraProbeReport,
                    cameraStarts = _cameraProcess.Starts,
                    inputEvidence = _inputEvidence,
                    diagnosticFailure = _diagnostics.Failure,
                    quality = _lowQuality ? "low" : "high",
                };
                File.WriteAllText(_reportPath, JsonUtility.ToJson(report, true));
            }
        }

        [Serializable]
        private sealed class SmokeReport
        {
            public string engine;
            public int frames;
            public double meanFrameMs;
            public double maxFrameMs;
            public string cameraStatus;
            public long cameraObservations;
            public long cameraTrackingFrames;
            public int cameraMaxHands;
            public string receiverFailure;
            public bool cameraCleanupFailure;
            public M0RuntimeProbe.Report runtimeProbe;
            public M0RouteProbe.Report routeProbe;
            public string interiorProbe;
            public PlayerMetrics.Report metrics;
            public CameraRecoveryProbe.Report cameraProbe;
            public int cameraStarts;
            public InputEvidence inputEvidence;
            public string diagnosticFailure;
            public string quality;
        }
    }
}
