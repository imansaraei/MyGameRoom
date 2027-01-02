using System.Collections.Generic;
using CineHDMI.Ambilight;
using CineHDMI.Core;
using CineHDMI.Frames;
using CineHDMI.Occlusion;
using CineHDMI.Screen;
using CineHDMI.Video;
using CineHDMI.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    /// <summary>
    /// F-005, F-006, F-007: Apple visionOS frosted-glass tabbed Control Panel at 2x DPI.
    /// 7 Tabs: Sources | Screen | Occlusion | Ambilight | Frames | Power | Display.
    /// Menu floats with Resize / Move / red-hover Close X FloatingOrbBar underneath.
    /// Toggled by Controller B/Y or Left Hand Middle-Finger Pinch (0.25s hold);
    /// Right Hand Middle-Finger long hold (0.55s) toggles Hand Pointer on/off.
    /// </summary>
    public sealed partial class SettingsPanelController : MonoBehaviour
    {
        private const float PanelWidthPx = 1480f;
        private const float PanelHeightPx = 1140f;
        private const float PanelTargetScale = 0.00042f; // ~62 cm x 48 cm
        private const float PanelSpawnDistance = 0.74f;
        private const float PanelSpawnYOffset = -0.05f;
        private const float MidPinchMenuHoldSeconds = 0.25f;
        private const float RightMidPinchPointerHoldSeconds = 0.55f;
        private const float ToggleCooldownSeconds = 0.45f;
        private const float OpenAnimDuration = 0.14f;

        // Fluid Glass Palette (high-contrast frosted glass + lavender & mint liquid pills)
        private static readonly Color ColCard = new Color(0.14f, 0.16f, 0.22f, 0.46f);
        private static readonly Color ColTabBar = new Color(0.14f, 0.16f, 0.22f, 0.50f);
        private static readonly Color ColBtn = new Color(0.96f, 0.97f, 1.0f, 0.34f);
        private static readonly Color ColAccent = new Color(0.70f, 0.54f, 0.98f, 0.86f);
        private static readonly Color ColGreen = new Color(0.42f, 0.88f, 0.56f, 0.86f);
        private static readonly Color ColAmber = new Color(0.98f, 0.72f, 0.42f, 0.86f);
        private static readonly Color ColRose = new Color(0.95f, 0.46f, 0.54f, 0.84f);
        private static readonly Color ColTrack = new Color(0.96f, 0.97f, 1.0f, 0.34f);
        private static readonly Color ColTextPrimary = Color.white;
        private static readonly Color ColTextMuted = new Color(0.92f, 0.94f, 0.98f, 0.92f);
        private static readonly Color ColDotInactive = new Color(0.88f, 0.90f, 0.96f, 0.58f);

        [SerializeField] private Canvas panelCanvas;
        [SerializeField] private RectTransform panelRect;
        [SerializeField] private MeshRenderer glassBackplateRenderer;
        [SerializeField] private Font regularFont;
        [SerializeField] private Font boldFont;
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private OcclusionController occlusionController;
        [SerializeField] private RelightingController relightingController;
        [SerializeField] private RoomLightManager roomLightManager;
        [SerializeField] private PhotoLibraryStore photoLibrary;
        [SerializeField] private LocalPhotoServer photoServer;
        [SerializeField] private PictureFrameManager pictureFrameManager;
        [SerializeField] private UvcVideoBridge uvcBridge;
        [SerializeField] private PermissionCoordinator permissionCoordinator;
        [SerializeField] private XrUiPointer xrUiPointer;

        private bool _built;
        private bool _suppressCallbacks;
        private int _activeTab;
        private float _leftMidPinchTimer;
        private bool _leftMidFired;
        private float _rightMidPinchTimer;
        private bool _rightMidLongFired;
        private float _nextAllowedToggleTime;
        private float _nextStatusRefresh;
        private float _openAnimProgress = 1f;
        private Mesh _glassSlabMesh;

        // Tab containers & buttons (7 tabs: Sources | Screen | Occlusion | Ambilight | Frames | Power | Display)
        private readonly GameObject[] _tabContainers = new GameObject[7];
        private readonly Button[] _tabButtons = new Button[7];
        private readonly Text[] _tabTexts = new Text[7];

        // Header refs
        private Image _hdmiPillBg;
        private Image _hdmiPillDot;
        private Text _hdmiPillText;

        // Screen tab refs
        private Text _mrukStatusText;
        private Slider _sizeSlider;
        private Text _sizeValueText;
        private Slider _radiusSlider;
        private Text _radiusValueText;
        private Button _btnSnapWall;
        private Text _txtSnapWall;
        private Button _btnCurve;
        private Text _txtCurve;
        private Image _dotCurve;
        private Button _btnLock;
        private Text _txtLock;
        private Image _dotLock;
        private Button _btnOverlay;
        private Text _txtOverlay;
        private Image _dotOverlay;
        private Button _btnFlipY;
        private Text _txtFlipY;
        private Image _dotFlipY;

        // Occlusion tab refs
        private Text _occStatusText;
        private Button _btnOccOff;
        private Text _txtOccOff;
        private Button _btnOccHard;
        private Text _txtOccHard;
        private Button _btnOccSoft;
        private Text _txtOccSoft;
        private Button _btnRemoveHands;
        private Text _txtRemoveHands;
        private Image _dotRemoveHands;
        private Button _btnMaskWall;
        private Text _txtMaskWall;
        private Image _dotMaskWall;
        private Slider _depthBiasSlider;
        private Text _depthBiasValueText;

        // Ambilight tab refs
        private Text _ambStatusText;
        private Button _btnAmbViewMaster;
        private Text _txtAmbViewMaster;
        private Button _btnAmbViewLights;
        private Text _txtAmbViewLights;
        private GameObject _ambMasterView;
        private GameObject _ambLightsView;
        private bool _ambShowLightsView;

        private Button _btnAmbToggle;
        private Text _txtAmbToggle;
        private Image _dotAmbToggle;
        private Button _btnAmbPerSide;
        private Text _txtAmbPerSide;
        private Image _dotAmbPerSide;
        private GameObject _ambLinkedContainer;
        private GameObject _ambPerSideContainer;
        private Slider _ambIntensitySlider;
        private Text _ambIntensityValueText;
        private Slider _ambRangeSlider;
        private Text _ambRangeValueText;
        private Slider _ambSmoothingSlider;
        private Text _ambSmoothingValueText;
        private Slider _ambRoomBrightSlider;
        private Text _ambRoomBrightValueText;
        private Slider _ambPerSideIntensitySlider;
        private Text _ambPerSideIntensityValueText;
        private Slider _ambPerSideSmoothingSlider;
        private Text _ambPerSideSmoothingValueText;
        private Slider _ambPerSideRoomBrightSlider;
        private Text _ambPerSideRoomBrightValueText;
        private Slider _ambRangeLeftSlider;
        private Text _ambRangeLeftValueText;
        private Slider _ambRangeRightSlider;
        private Text _ambRangeRightValueText;
        private Slider _ambRangeTopSlider;
        private Text _ambRangeTopValueText;
        private Slider _ambRangeBottomSlider;
        private Text _ambRangeBottomValueText;
        private readonly Image[] _ambSwatches = new Image[AmbilightSampler.ZoneCount];

        // Lights & Orbs sub-view refs (14 ordered pre-made TV edge slots)
        private Text _lampCountText;
        private readonly Button[] _zoneSelButtons = new Button[ScreenEdgeLight.SlotCount];
        private readonly Text[] _zoneSelTexts = new Text[ScreenEdgeLight.SlotCount];
        private readonly Image[] _zoneSelDots = new Image[ScreenEdgeLight.SlotCount];
        private readonly Button[] _lampSelButtons = new Button[RoomLightManager.MaxCustomLights];
        private readonly Text[] _lampSelTexts = new Text[RoomLightManager.MaxCustomLights];
        private readonly Image[] _lampSelDots = new Image[RoomLightManager.MaxCustomLights];
        private Text _inspTitleText;
        private Image _inspColorSwatch;
        private Button _btnInspEnable;
        private Text _txtInspEnable;
        private Image _dotInspEnable;
        private Button _btnInspDelete;
        private GameObject _inspScreenBar;
        private Button _btnInspUseCustom;
        private Text _txtInspUseCustom;
        private Image _dotInspUseCustom;
        private GameObject _inspLampBar;
        private Button _btnInspMove;
        private Button _btnInspLink;
        private Button _btnInspSourceMode;
        private Text _txtInspSourceMode;
        private GameObject _inspFixedColorsRow;
        private Text _inspLinkInfoText;
        private Slider _inspThrowSlider;
        private Text _inspThrowValText;
        private Slider _inspGlowSlider;
        private Text _inspGlowValText;
        private Slider _inspSmoothSlider;
        private Text _inspSmoothValText;

        // Frames tab refs
        private Text _framesStatusText;
        private Text _framesCountHintText;
        private Button _btnWifiUpload;
        private Text _txtWifiUpload;
        private Image _dotWifiUpload;
        private Button _btnFramesViewInsp;
        private Text _txtFramesViewInsp;
        private Button _btnFramesViewSlide;
        private Text _txtFramesViewSlide;
        private Button _btnFramesViewCrop;
        private Text _txtFramesViewCrop;
        private Button _btnFramesViewQr;
        private Text _txtFramesViewQr;
        private GameObject _framesInspView;
        private GameObject _framesSlideView;
        private GameObject _framesCropView;
        private GameObject _framesQrView;
        private int _framesSubView; // 0=Frame, 1=Slideshow, 2=Crop/FX, 3=Phone QR
        private readonly Button[] _frameSelButtons = new Button[PictureFrameManager.MaxFrames];
        private readonly Text[] _frameSelTexts = new Text[PictureFrameManager.MaxFrames];
        private readonly Image[] _frameSelDots = new Image[PictureFrameManager.MaxFrames];
        private Text _frameTitleText;
        private Button _btnFrameEnable;
        private Text _txtFrameEnable;
        private Image _dotFrameEnable;
        private RawImage _framePreviewImg;
        private RawImage _cropPreviewImg;
        private Text _framePhotoNameText;
        private Button _btnFrameSlideshow;
        private Text _txtFrameSlideshow;
        private Image _dotFrameSlideshow;
        private Button _btnFrameSlideInterval;
        private Text _txtFrameSlideInterval;
        private Button _btnFramePickSlides;
        private Text _txtFramePickSlides;
        private static readonly float[] SlideshowIntervals = { 5f, 15f, 30f, 60f, 300f };
        private const int SlideGridPageSize = 8;
        private int _slideGridPage;
        private readonly List<string> _uiPlaylistBuf = new List<string>(32);
        private Text _slideViewTitleText;
        private Text _slideSelectionInfoText;
        private Button _btnSlideViewToggle;
        private Text _txtSlideViewToggle;
        private Image _dotSlideViewToggle;
        private Button _btnSlideViewInterval;
        private Text _txtSlideViewInterval;
        private Button _btnSlidePrevPage;
        private Button _btnSlideNextPage;
        private Text _slidePageText;
        private readonly Button[] _slideTileBtns = new Button[SlideGridPageSize];
        private readonly RawImage[] _slideTileThumbs = new RawImage[SlideGridPageSize];
        private readonly Image[] _slideTileBadges = new Image[SlideGridPageSize];
        private readonly Text[] _slideTileBadgeTexts = new Text[SlideGridPageSize];
        private readonly Text[] _slideTileNames = new Text[SlideGridPageSize];
        private readonly string[] _slideTileFileNames = new string[SlideGridPageSize];
        private readonly Button[] _frameStyleBtns = new Button[5];
        private readonly Text[] _frameStyleTexts = new Text[5];
        private readonly Button[] _cropAspectBtns = new Button[6];
        private readonly Text[] _cropAspectTexts = new Text[6];
        private readonly Button[] _filterBtns = new Button[9];
        private readonly Text[] _filterTexts = new Text[9];
        private Slider _frameWidthSlider;
        private Text _frameWidthValText;
        private Slider _frameWallOffsetSlider;
        private Text _frameWallOffsetValText;
        private Slider _frameSpillSlider;
        private Text _frameSpillValText;
        private Slider _cropZoomSlider;
        private Text _cropZoomValText;
        private Slider _cropPanXSlider;
        private Text _cropPanXValText;
        private Slider _cropPanYSlider;
        private Text _cropPanYValText;
        private RawImage _qrRawImage;
        private Text _qrUrlText;
        private Text _qrStatusText;

        private static readonly string[] ZoneLabels = { "TL1", "TL2", "TR1", "TR2", "L", "R", "BL1", "BL2", "BR1", "BR2" };
        private static readonly Color[] MoodPresetColors =
        {
            new Color(1.00f, 0.72f, 0.42f, 1f), // Warm
            new Color(1.00f, 0.85f, 0.28f, 1f), // Gold
            new Color(0.20f, 0.90f, 1.00f, 1f), // Cyan
            new Color(1.00f, 0.26f, 0.72f, 1f), // Magenta
            new Color(0.68f, 0.44f, 1.00f, 1f), // Violet
            new Color(0.96f, 0.98f, 1.00f, 1f)  // White
        };

        // Display tab refs
        private Slider _ptBrightnessSlider;
        private Text _ptBrightnessValueText;
        private Slider _sharpnessSlider;
        private Text _sharpnessValueText;
        private Button _btnRes125;
        private Text _txtRes125;
        private Button _btnRes155;
        private Text _txtRes155;
        private Button _btnRes175;
        private Text _txtRes175;
        private Button _btnAudio;
        private Text _txtAudio;
        private Button _btnTestPattern;
        private Text _txtTestPattern;

        // Footer refs
        private Button _btnHud;
        private Text _txtHud;
        private Image _dotHud;

        public bool IsOpen => panelCanvas != null && panelCanvas.gameObject.activeSelf;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (occlusionController == null) occlusionController = FindFirstObjectByType<OcclusionController>();
            if (relightingController == null) relightingController = FindFirstObjectByType<RelightingController>();
            if (roomLightManager == null) roomLightManager = FindFirstObjectByType<RoomLightManager>();
            if (photoLibrary == null) photoLibrary = FindFirstObjectByType<PhotoLibraryStore>();
            if (photoServer == null) photoServer = FindFirstObjectByType<LocalPhotoServer>();
            if (pictureFrameManager == null) pictureFrameManager = FindFirstObjectByType<PictureFrameManager>();
            if (uvcBridge == null) uvcBridge = FindFirstObjectByType<UvcVideoBridge>();
            if (permissionCoordinator == null) permissionCoordinator = FindFirstObjectByType<PermissionCoordinator>();
            if (xrUiPointer == null) xrUiPointer = FindFirstObjectByType<XrUiPointer>();
            if (panelCanvas == null) panelCanvas = GetComponentInChildren<Canvas>(true);
            if (panelRect == null && panelCanvas != null) panelRect = panelCanvas.GetComponent<RectTransform>();

            Font fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (regularFont == null) regularFont = fallback;
            if (boldFont == null) boldFont = regularFont;

            BuildUiIfNeeded();
            SetOpen(false);
        }

        private void OnEnable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged += OnSettingsChanged;
            if (roomLightManager != null)
            {
                roomLightManager.OnSelectionChanged += OnLightSelectionChanged;
                roomLightManager.OnLightsListChanged += OnLightsListChanged;
            }
            if (pictureFrameManager != null)
            {
                pictureFrameManager.OnSelectionChanged += OnFrameSelectionChanged;
                pictureFrameManager.OnFramesListChanged += OnFramesListChanged;
            }
            if (photoLibrary != null) photoLibrary.OnLibraryChanged += OnPhotoLibraryChanged;
            if (photoServer != null) photoServer.OnServerStateChanged += OnPhotoServerChanged;
        }

        private void OnDisable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged -= OnSettingsChanged;
            if (roomLightManager != null)
            {
                roomLightManager.OnSelectionChanged -= OnLightSelectionChanged;
                roomLightManager.OnLightsListChanged -= OnLightsListChanged;
            }
            if (pictureFrameManager != null)
            {
                pictureFrameManager.OnSelectionChanged -= OnFrameSelectionChanged;
                pictureFrameManager.OnFramesListChanged -= OnFramesListChanged;
            }
            if (photoLibrary != null) photoLibrary.OnLibraryChanged -= OnPhotoLibraryChanged;
            if (photoServer != null) photoServer.OnServerStateChanged -= OnPhotoServerChanged;
        }

        private void OnFrameSelectionChanged(string _) => SyncFramesInspector();
        private void OnFramesListChanged() { SyncFramesInspector(); xrUiPointer?.RefreshInteractables(); }
        private void OnPhotoLibraryChanged() => SyncFramesInspector();
        private void OnPhotoServerChanged() => SyncFramesInspector();

        private void OnLightSelectionChanged(string _)
        {
            SyncLightInspector();
        }

        private void OnLightsListChanged()
        {
            SyncLightInspector();
            xrUiPointer?.RefreshInteractables();
        }

        private void OnDestroy()
        {
            if (_glassSlabMesh != null) Destroy(_glassSlabMesh);
        }

        private void OnSettingsChanged(AppSettings _)
        {
            SyncFromSettings();
        }

        private void Update()
        {
            CheckToggleInput();

            if (IsOpen)
            {
                if (_openAnimProgress < 1f && panelCanvas != null)
                {
                    _openAnimProgress = Mathf.Clamp01(_openAnimProgress + Time.unscaledDeltaTime / OpenAnimDuration);
                    float ease = 1f - Mathf.Pow(1f - _openAnimProgress, 3f);
                    float menuScale = settingsStore != null ? settingsStore.Current.menuScale : 1.0f;
                    panelCanvas.transform.localScale = Vector3.one * (PanelTargetScale * menuScale * Mathf.Lerp(0.90f, 1.0f, ease));
                }

                if (Time.unscaledTime >= _nextStatusRefresh)
                {
                    _nextStatusRefresh = Time.unscaledTime + 0.25f;
                    RefreshDynamicLabels();
                }
            }
        }

        private void LateUpdate()
        {
            if (_menuOrbBar == null || panelCanvas == null) return;
            bool open = IsOpen;
            if (_menuOrbBar.gameObject.activeSelf != open) _menuOrbBar.gameObject.SetActive(open);
            if (!open) return;

            Transform ct = panelCanvas.transform;
            float menuScale = settingsStore != null ? settingsStore.Current.menuScale : 1.0f;
            float halfH = PanelHeightPx * 0.5f * PanelTargetScale * menuScale;
            _menuOrbBar.transform.position = ct.position - ct.up * (halfH + 0.052f) - ct.forward * 0.012f;
            _menuOrbBar.transform.rotation = ct.rotation;
            _menuOrbBar.transform.localScale = Vector3.one;
        }

        private void CheckToggleInput()
        {
            if (Time.unscaledTime < _nextAllowedToggleTime) return;

            OVRInput.Controller active = OVRInput.GetActiveController();
            bool hasController = (active & (OVRInput.Controller.RTouch | OVRInput.Controller.LTouch | OVRInput.Controller.Touch)) != 0 ||
                                 OVRInput.GetActiveControllerForHand(OVRInput.Handedness.RightHanded) == OVRInput.Controller.RTouch ||
                                 OVRInput.GetActiveControllerForHand(OVRInput.Handedness.LeftHanded) == OVRInput.Controller.LTouch;
            if (hasController)
            {
                bool wallSnapActive = screenPlacement != null && screenPlacement.IsWallSnapModeActive;
                bool lampInteracting = roomLightManager != null && roomLightManager.IsInteracting;
                bool framePlacing = pictureFrameManager != null && pictureFrameManager.IsPlacingFrame;
                // RawButton ensures [B] and [Y] work reliably even when only a single controller is active
                bool toggleB = !wallSnapActive && !lampInteracting && !framePlacing && OVRInput.GetDown(OVRInput.RawButton.B);
                bool toggleY = OVRInput.GetDown(OVRInput.RawButton.Y);
                if (toggleB || toggleY)
                {
                    TogglePanel();
                    return;
                }
            }

            // Left hand middle-finger hold pinch (0.25s) toggles the Controls Menu without controllers
            OVRHand leftHand = xrUiPointer != null ? xrUiPointer.LeftHand : null;
            if (leftHand != null && leftHand.IsTracked && !leftHand.IsSystemGestureInProgress &&
                leftHand.GetFingerIsPinching(OVRHand.HandFinger.Middle))
            {
                _leftMidPinchTimer += Time.unscaledDeltaTime;
                if (!_leftMidFired && _leftMidPinchTimer >= MidPinchMenuHoldSeconds)
                {
                    _leftMidFired = true;
                    TogglePanel();
                    return;
                }
            }
            else
            {
                _leftMidPinchTimer = 0f;
                _leftMidFired = false;
            }

            // Right hand middle-finger long hold (>=0.55s) = Hand Pointer toggle.
            OVRHand rightHand = xrUiPointer != null ? xrUiPointer.RightHand : null;
            if (rightHand != null && rightHand.IsTracked && !rightHand.IsSystemGestureInProgress &&
                rightHand.GetFingerIsPinching(OVRHand.HandFinger.Middle))
            {
                _rightMidPinchTimer += Time.unscaledDeltaTime;
                if (!_rightMidLongFired && _rightMidPinchTimer >= RightMidPinchPointerHoldSeconds)
                {
                    _rightMidLongFired = true;
                    ToggleHandPointer();
                    return;
                }
            }
            else
            {
                _rightMidPinchTimer = 0f;
                _rightMidLongFired = false;
            }
        }

        private void ToggleHandPointer()
        {
            if (xrUiPointer == null) return;
            _nextAllowedToggleTime = Time.unscaledTime + ToggleCooldownSeconds;
            bool next = !xrUiPointer.HandPointerEnabled;
            xrUiPointer.SetHandPointerEnabled(next);
            if (!next)
            {
                if (IsOpen) SetOpen(false);
                screenPlacement?.CancelWallSnapMode();
            }
            screenPlacement?.ShowDockNotice(next
                ? "Hand Pointer: ON"
                : "Hand Pointer: OFF · Hold right middle pinch to enable");
        }

        public void TogglePanel()
        {
            _nextAllowedToggleTime = Time.unscaledTime + ToggleCooldownSeconds;
            SetOpen(!IsOpen);
        }

        public void SetOpen(bool open)
        {
            if (panelCanvas == null) return;
            panelCanvas.gameObject.SetActive(open);
            if (_menuOrbBar != null) _menuOrbBar.gameObject.SetActive(open);

            if (open)
            {
                PositionInFrontOfUser();
                _openAnimProgress = 0f;
                float menuScale = settingsStore != null ? settingsStore.Current.menuScale : 1.0f;
                panelCanvas.transform.localScale = Vector3.one * (PanelTargetScale * menuScale * 0.90f);
                SelectTab(_activeTab);
                SyncFromSettings();
                RefreshDynamicLabels();
            }
        }

        public void SelectTab(int index)
        {
            _activeTab = Mathf.Clamp(index, 0, 6);
            for (int i = 0; i < 7; i++)
            {
                if (_tabContainers[i] != null)
                    _tabContainers[i].SetActive(i == _activeTab);
                if (_tabButtons[i] != null && _tabButtons[i].targetGraphic != null)
                {
                    _tabButtons[i].targetGraphic.color = (i == _activeTab) ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
                }
                if (_tabTexts[i] != null)
                {
                    _tabTexts[i].color = (i == _activeTab) ? Color.white : ColTextMuted;
                }
            }
            if (_activeTab == 4) SyncFramesInspector();
            if (_activeTab == 5) RefreshV3DynamicLabels();
            xrUiPointer?.RefreshInteractables();
        }

        private void PositionInFrontOfUser()
        {
            Camera cam = Camera.main;
            if (cam == null || panelCanvas == null) return;

            Vector3 flatFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            Transform t = panelCanvas.transform;
            t.position = cam.transform.position + flatFwd * PanelSpawnDistance + Vector3.up * PanelSpawnYOffset;
            t.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
        }

        private void BuildUiIfNeeded()
        {
            if (_built || panelCanvas == null || panelRect == null) return;
            _built = true;

            for (int i = panelRect.childCount - 1; i >= 0; i--)
            {
                Transform child = panelRect.GetChild(i);
                if (glassBackplateRenderer != null && child == glassBackplateRenderer.transform) continue;
                Destroy(child.gameObject);
            }

            panelRect.sizeDelta = new Vector2(PanelWidthPx, PanelHeightPx);
            panelCanvas.transform.localScale = Vector3.one * PanelTargetScale;

            var oldBg = panelRect.GetComponent<Image>();
            if (oldBg != null) Destroy(oldBg);

            if (glassBackplateRenderer != null)
            {
                Transform bt = glassBackplateRenderer.transform;
                bt.SetParent(panelCanvas.transform, false);
                bt.localPosition = Vector3.zero;
                bt.localRotation = Quaternion.identity;
                bt.localScale = Vector3.one;

                var glassFilter = glassBackplateRenderer.GetComponent<MeshFilter>();
                if (glassFilter != null)
                {
                    if (_glassSlabMesh == null)
                    {
                        _glassSlabMesh = new Mesh { name = "SettingsLiquidGlassSlab" };
                    }
                    float slabW = PanelWidthPx + 28f;
                    float slabH = PanelHeightPx + 28f;
                    float slabThickness = 0.010f / PanelTargetScale; // F-013: Exact 1.0 cm matching cinema screen
                    float slabBevel = 0.0015f / PanelTargetScale;    // 1.5 mm polished micro-bevel
                    float slabCornerR = 0.025f / PanelTargetScale;   // Matching ~2.5 cm corner curve
                    float slabFrontZ = 6f;                           // 2.5 mm behind Canvas UI graphics
                    CurvedScreenMesh.BuildFlatGlassSlabMesh(
                        _glassSlabMesh,
                        slabW,
                        slabH,
                        slabCornerR,
                        slabFrontZ,
                        slabThickness,
                        slabBevel,
                        includeFrontFace: true);
                    glassFilter.sharedMesh = _glassSlabMesh;
                }
            }

            // 1. Header bar (y: -30..-132) — F-007: Rebranded to My Cave
            MakeText(panelRect, "AppTitle", 48f, -40f, 620f, 70f, "My Cave", 46, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);

            RectTransform pill = MakeSlicedBox(panelRect, "HdmiPill", 860f, -46f, 360f, 66f, UiSkinGenerator.CapsuleSprite, new Color(0.10f, 0.14f, 0.21f, 0.90f));
            _hdmiPillBg = pill.GetComponent<Image>();
            _hdmiPillDot = MakeDot(pill, "PillDot", 28f, -21f, 24f, ColAmber);
            _hdmiPillText = MakeText(pill, "PillText", 62f, 0f, 282f, 66f, "NO HDMI SIGNAL", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);

            MakePillButton(panelRect, "CloseBtn", 1244f, -46f, 188f, 66f, "Close", ColRose, () => SetOpen(false), out _);

            // 2. Segmented 7-Tab Switcher (y: -146..-230)
            RectTransform tabBar = MakeSlicedBox(panelRect, "TabBar", 40f, -146f, 1400f, 84f, UiSkinGenerator.CapsuleSprite, ColTabBar);
            string[] tabLabels = { "Sources", "Screen", "Occlusion", "Ambilight", "Widgets", "Power", "Display" };
            for (int i = 0; i < 7; i++)
            {
                int idx = i;
                float tx = 10f + i * 197.5f;
                _tabButtons[i] = MakePillButton(tabBar, $"Tab_{tabLabels[i]}", tx, -10f, 192f, 64f, tabLabels[i], i == 0 ? ColAccent : new Color(0f, 0f, 0f, 0.01f), () => SelectTab(idx), out _tabTexts[i]);
                _tabTexts[i].fontSize = 21;
            }

            // 3. Tab Content Cards (y: -252..-976, height 724)
            _tabContainers[0] = BuildSourcesTab();
            _tabContainers[1] = BuildScreenTab();
            _tabContainers[2] = BuildOcclusionTab();
            _tabContainers[3] = BuildAmbilightTab();
            _tabContainers[4] = BuildFramesTab();
            _tabContainers[5] = BuildPowerTab();
            _tabContainers[6] = BuildDisplayTab();
            InjectV3Controls();

            // 4. Persistent Footer Card (y: -1004..-1104)
            RectTransform footCard = MakeSlicedBox(panelRect, "FooterCard", 40f, -1004f, 1400f, 100f, UiSkinGenerator.CardSprite, ColCard);
            _btnHud = MakeDotToggleButton(footCard, "HudBtn", 24f, -14f, 240f, 72f, "HUD: ON", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.showPerformanceHud = !settingsStore.Current.showPerformanceHud;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtHud, out _dotHud);

            MakePillButton(footCard, "RecalBtn", 280f, -14f, 220f, 72f, "Recalibrate Room", ColBtn, () =>
            {
                roomRecalibrator?.RecalibrateRoomNow();
            }, out _);

            MakePillButton(footCard, "OnboardBtn", 514f, -14f, 190f, 72f, "Guide Tour", ColBtn, () =>
            {
                onboardingController?.StartOnboarding();
            }, out _);

            MakePillButton(footCard, "ResetBtn", 718f, -14f, 220f, 72f, "Reset Defaults", ColBtn, () =>
            {
                settingsStore?.ResetToDefaults();
                screenPlacement?.RecenterInFrontOfUser(savePose: true);
            }, out _);

            MakeText(footCard, "RoadmapText", 954f, -14f, 416f, 72f, "My Cave v3.0.1", 22, regularFont, ColTextMuted, TextAnchor.MiddleRight);

            // 5. F-006: Menu FloatingOrbBar underneath (Resize | Move | red-hover Close X) — replaces legacy bottom bar
            BuildMenuOrbBar();

            SelectTab(1); // Open on Screen by default
            SyncFromSettings();
            RefreshDynamicLabels();
        }

        private GameObject BuildScreenTab()
        {
            RectTransform card = MakeSlicedBox(panelRect, "ScreenTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "PlaceTitle", 36f, -24f, 560f, 44f, "SCREEN PLACEMENT & SHAPE", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);
            _mrukStatusText = MakeText(card, "MrukStatus", 620f, -24f, 744f, 44f, "MRUK initializing...", 22, regularFont, ColTextMuted, TextAnchor.MiddleRight);

            _btnSnapWall = MakePillButton(card, "SnapWallBtn", 36f, -92f, 428f, 96f, "Snap to Wall", ColAccent, () =>
            {
                if (screenPlacement == null) return;
                if (screenPlacement.IsWallSnapModeActive) screenPlacement.CancelWallSnapMode();
                else screenPlacement.StartWallSnapMode();
                RefreshDynamicLabels();
            }, out _txtSnapWall);

            MakePillButton(card, "ScanRoomBtn", 486f, -92f, 428f, 96f, "Scan Room", ColBtn, () =>
            {
                screenPlacement?.RequestRoomScan();
                RefreshDynamicLabels();
            }, out _);

            MakePillButton(card, "RecenterBtn", 936f, -92f, 428f, 96f, "Recenter", ColBtn, () =>
            {
                if (settingsStore != null && settingsStore.Current.lockScreen) return;
                screenPlacement?.RecenterInFrontOfUser(savePose: true);
            }, out _);

            _sizeSlider = MakeModernSlider(card, "Size", 36f, -228f, 1328f, "Screen Size", 0.8f, 5.0f, 2.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.screenWidthMeters = val;
                settingsStore.NotifyChanged();
            }, out _sizeValueText);

            _btnCurve = MakeDotToggleButton(card, "CurveBtn", 36f, -384f, 316f, 96f, "Flat", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.curvedScreen = !settingsStore.Current.curvedScreen;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtCurve, out _dotCurve);

            _btnLock = MakeDotToggleButton(card, "LockBtn", 373f, -384f, 316f, 96f, "Unlocked", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.lockScreen = !settingsStore.Current.lockScreen;
                if (settingsStore.Current.lockScreen) screenPlacement?.CancelWallSnapMode();
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtLock, out _dotLock);

            _btnOverlay = MakeDotToggleButton(card, "OverlayBtn", 710f, -384f, 316f, 96f, "Overlay", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.useHardwareOverlay = !settingsStore.Current.useHardwareOverlay;
                screenPlacement?.InvalidateOverlayTexture();
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtOverlay, out _dotOverlay);

            _btnFlipY = MakeDotToggleButton(card, "FlipYBtn", 1047f, -384f, 317f, 96f, "Flip Y", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.userFlipY = !settingsStore.Current.userFlipY;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtFlipY, out _dotFlipY);

            _radiusSlider = MakeModernSlider(card, "CurveRadius", 36f, -522f, 1328f, "Curve Radius", 1.8f, 6.0f, 3.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.curveRadiusMeters = val;
                settingsStore.NotifyChanged();
            }, out _radiusValueText);

            return card.gameObject;
        }

        private GameObject BuildOcclusionTab()
        {
            RectTransform card = MakeSlicedBox(panelRect, "OcclusionTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "OccTitle", 36f, -24f, 560f, 44f, "REAL-WORLD DEPTH OCCLUSION", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);
            _occStatusText = MakeText(card, "OccStatus", 620f, -24f, 744f, 44f, "Off (GPU Saved)", 22, boldFont, ColTextMuted, TextAnchor.MiddleRight);

            MakeText(card, "OccModeLbl", 36f, -94f, 560f, 38f, "Occlusion Mode", 24, regularFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _btnOccOff = MakePillButton(card, "OccOffBtn", 36f, -142f, 428f, 96f, "Off", ColGreen, () => SetOcclusionMode(0), out _txtOccOff);
            _btnOccHard = MakePillButton(card, "OccHardBtn", 486f, -142f, 428f, 96f, "Hard (Cutout)", ColBtn, () => SetOcclusionMode(1), out _txtOccHard);
            _btnOccSoft = MakePillButton(card, "OccSoftBtn", 936f, -142f, 428f, 96f, "Soft (Blended)", ColBtn, () => SetOcclusionMode(2), out _txtOccSoft);

            _btnRemoveHands = MakeDotToggleButton(card, "RemoveHandsBtn", 36f, -274f, 648f, 96f, "Remove Hands (Crisp Fingers)", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.removeHands = !settingsStore.Current.removeHands;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtRemoveHands, out _dotRemoveHands);

            _btnMaskWall = MakeDotToggleButton(card, "MaskWallBtn", 716f, -274f, 648f, 96f, "Mask Wall Behind TV", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.maskWallBehindScreen = !settingsStore.Current.maskWallBehindScreen;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtMaskWall, out _dotMaskWall);

            _depthBiasSlider = MakeModernSlider(card, "DepthBias", 36f, -412f, 1328f, "Environment Depth Bias (wall z-fighting guard)", 0.0f, 0.25f, 0.06f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.depthBias = val;
                settingsStore.NotifyChanged();
            }, out _depthBiasValueText);

            return card.gameObject;
        }

        private GameObject BuildAmbilightTab()
        {
            RectTransform card = MakeSlicedBox(panelRect, "AmbilightTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "AmbTitle", 36f, -20f, 520f, 44f, "AMBILIGHT & ROOM LIGHTS", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);

            // Sub-view switcher: Master | Lights & Orbs
            RectTransform subBar = MakeSlicedBox(card, "AmbSubBar", 576f, -18f, 408f, 48f, UiSkinGenerator.CapsuleSprite, ColTabBar);
            _btnAmbViewMaster = MakePillButton(subBar, "SubMaster", 4f, -4f, 196f, 40f, "Master", ColAccent, () => SetAmbSubView(false), out _txtAmbViewMaster);
            _btnAmbViewLights = MakePillButton(subBar, "SubLights", 208f, -4f, 196f, 40f, "Lights & Orbs", new Color(0f, 0f, 0f, 0.01f), () => SetAmbSubView(true), out _txtAmbViewLights);
            _txtAmbViewMaster.fontSize = 20;
            _txtAmbViewLights.fontSize = 20;

            _ambStatusText = MakeText(card, "AmbStatus", 1000f, -20f, 364f, 44f, "Active · 10 Screen", 21, boldFont, ColTextMuted, TextAnchor.MiddleRight);

            // ---------- Sub-view A: Master Ambilight ----------
            var masterGo = new GameObject("AmbMasterView");
            masterGo.transform.SetParent(card, false);
            var masterRt = masterGo.AddComponent<RectTransform>();
            masterRt.anchorMin = Vector2.zero;
            masterRt.anchorMax = Vector2.one;
            masterRt.offsetMin = Vector2.zero;
            masterRt.offsetMax = Vector2.zero;
            _ambMasterView = masterGo;

            // Row 1: Main toggle + Per-Side toggle + quick room dimming presets
            _btnAmbToggle = MakeDotToggleButton(masterRt, "AmbToggleBtn", 36f, -80f, 316f, 76f, "Ambilight: ON", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.ambilightEnabled = !settingsStore.Current.ambilightEnabled;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _txtAmbToggle, out _dotAmbToggle);

            _btnAmbPerSide = MakeDotToggleButton(masterRt, "AmbPerSideBtn", 373f, -80f, 316f, 76f, "Per-Side: OFF", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.perSideAmbilightRange = !settingsStore.Current.perSideAmbilightRange;
                settingsStore.NotifyChanged(immediateSave: true);
                xrUiPointer?.RefreshInteractables();
            }, out _txtAmbPerSide, out _dotAmbPerSide);

            MakePillButton(masterRt, "AmbDimBtn", 710f, -80f, 316f, 76f, "Cinema Dim", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.passthroughBrightness = 0.35f;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _);

            MakePillButton(masterRt, "AmbBrightBtn", 1047f, -80f, 316f, 76f, "Bright Room", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.passthroughBrightness = 1.0f;
                settingsStore.NotifyChanged(immediateSave: true);
            }, out _);

            // Linked mode container (single shared throw distance)
            var linkedGo = new GameObject("AmbLinkedContainer");
            linkedGo.transform.SetParent(masterRt, false);
            var linkedRt = linkedGo.AddComponent<RectTransform>();
            linkedRt.anchorMin = Vector2.zero;
            linkedRt.anchorMax = Vector2.one;
            linkedRt.offsetMin = Vector2.zero;
            linkedRt.offsetMax = Vector2.zero;
            _ambLinkedContainer = linkedGo;

            _ambIntensitySlider = MakeModernSlider(linkedRt, "AmbIntensity", 36f, -186f, 640f, "Glow Intensity", 0.0f, 3.0f, 1.25f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightIntensity = val;
                settingsStore.NotifyChanged();
            }, out _ambIntensityValueText);

            _ambRangeSlider = MakeModernSlider(linkedRt, "AmbRange", 724f, -186f, 640f, "Light Range / Throw", 0.5f, 8.0f, 4.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightRange = val;
                settingsStore.NotifyChanged();
            }, out _ambRangeValueText);

            _ambSmoothingSlider = MakeModernSlider(linkedRt, "AmbSmooth", 36f, -336f, 640f, "Color Smoothing", 0.04f, 0.95f, 0.22f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightSmoothing = val;
                settingsStore.NotifyChanged();
            }, out _ambSmoothingValueText);

            _ambRoomBrightSlider = MakeModernSlider(linkedRt, "AmbRoomBright", 724f, -336f, 640f, "Room Brightness", 0.1f, 1.0f, 1.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.passthroughBrightness = val;
                settingsStore.NotifyChanged();
            }, out _ambRoomBrightValueText);

            // Per-Side mode container (individual Left, Right, Top, Bottom throw distances)
            var perSideGo = new GameObject("AmbPerSideContainer");
            perSideGo.transform.SetParent(masterRt, false);
            var perSideRt = perSideGo.AddComponent<RectTransform>();
            perSideRt.anchorMin = Vector2.zero;
            perSideRt.anchorMax = Vector2.one;
            perSideRt.offsetMin = Vector2.zero;
            perSideRt.offsetMax = Vector2.zero;
            _ambPerSideContainer = perSideGo;

            _ambPerSideIntensitySlider = MakeCompactSlider(perSideRt, "AmbPsIntensity", 36f, -172f, 420f, "Glow Intensity", 0.0f, 3.0f, 1.25f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightIntensity = val;
                settingsStore.NotifyChanged();
            }, out _ambPerSideIntensityValueText);

            _ambPerSideSmoothingSlider = MakeCompactSlider(perSideRt, "AmbPsSmooth", 490f, -172f, 420f, "Color Smoothing", 0.04f, 0.95f, 0.22f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightSmoothing = val;
                settingsStore.NotifyChanged();
            }, out _ambPerSideSmoothingValueText);

            _ambPerSideRoomBrightSlider = MakeCompactSlider(perSideRt, "AmbPsRoomBright", 944f, -172f, 420f, "Room Brightness", 0.1f, 1.0f, 1.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.passthroughBrightness = val;
                settingsStore.NotifyChanged();
            }, out _ambPerSideRoomBrightValueText);

            _ambRangeLeftSlider = MakeCompactSlider(perSideRt, "AmbRangeLeft", 36f, -288f, 640f, "Left Throw", 0.0f, 8.0f, 4.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightRangeLeft = val;
                settingsStore.NotifyChanged();
            }, out _ambRangeLeftValueText);

            _ambRangeRightSlider = MakeCompactSlider(perSideRt, "AmbRangeRight", 724f, -288f, 640f, "Right Throw", 0.0f, 8.0f, 4.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightRangeRight = val;
                settingsStore.NotifyChanged();
            }, out _ambRangeRightValueText);

            _ambRangeTopSlider = MakeCompactSlider(perSideRt, "AmbRangeTop", 36f, -410f, 640f, "Top Throw", 0.0f, 8.0f, 4.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightRangeTop = val;
                settingsStore.NotifyChanged();
            }, out _ambRangeTopValueText);

            _ambRangeBottomSlider = MakeCompactSlider(perSideRt, "AmbRangeBottom", 724f, -410f, 640f, "Bottom Throw", 0.0f, 8.0f, 4.2f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.ambilightRangeBottom = val;
                settingsStore.NotifyChanged();
            }, out _ambRangeBottomValueText);

            _ambPerSideContainer.SetActive(false);

            // Row 4: Live 10-zone clickable swatches (tap to jump straight to that zone's individual settings)
            MakeText(masterRt, "AmbSwatchTitle", 36f, -540f, 920f, 32f, "LIVE EDGE COLORS  (tap any zone to tune individually)", 19, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            for (int i = 0; i < AmbilightSampler.ZoneCount; i++)
            {
                int zIdx = i;
                float sx = 36f + i * 133.5f;
                RectTransform sw = MakeSlicedBox(masterRt, $"AmbSwatch_{ZoneLabels[i]}", sx, -582f, 124f, 92f, UiSkinGenerator.CardSprite, new Color(0.12f, 0.15f, 0.22f, 1f));
                _ambSwatches[i] = sw.GetComponent<Image>();
                var swBtn = sw.gameObject.AddComponent<Button>();
                swBtn.targetGraphic = _ambSwatches[i];
                swBtn.transition = Selectable.Transition.None;
                swBtn.onClick.AddListener(() =>
                {
                    roomLightManager?.SelectLight(RoomLightManager.ScreenLightPrefix + zIdx);
                    SetAmbSubView(true);
                });
                MakeText(sw, "Lbl", 0f, 0f, 124f, 92f, ZoneLabels[i], 20, boldFont, new Color(1f, 1f, 1f, 0.92f), TextAnchor.MiddleCenter);
            }

            // ---------- Sub-view B: Individual Lights & Placeable Orbs ----------
            _ambLightsView = BuildLightsAndOrbsView(card);
            _ambLightsView.SetActive(false);

            return card.gameObject;
        }

        private GameObject BuildLightsAndOrbsView(RectTransform card)
        {
            var viewGo = new GameObject("AmbLightsView");
            viewGo.transform.SetParent(card, false);
            var rt = viewGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            // Top spawn bar
            MakePillButton(rt, "AddOrbBtn", 36f, -82f, 190f, 64f, "+ Orb", ColAccent, () =>
            {
                roomLightManager?.AddLamp(0);
                SyncLightInspector();
                xrUiPointer?.RefreshInteractables();
            }, out _);
            MakePillButton(rt, "AddStickBtn", 242f, -82f, 190f, 64f, "+ Stick (60cm)", ColAccent, () =>
            {
                roomLightManager?.AddLamp(1, 0);
                SyncLightInspector();
                xrUiPointer?.RefreshInteractables();
            }, out _);
            MakePillButton(rt, "AddPuckBtn", 448f, -82f, 190f, 64f, "+ Puck", ColAccent, () =>
            {
                roomLightManager?.AddLamp(2);
                SyncLightInspector();
                xrUiPointer?.RefreshInteractables();
            }, out _);
            _lampCountText = MakeText(rt, "LampCountTxt", 658f, -82f, 200f, 64f, "0 / 14 Lamps", 22, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakeText(rt, "LampHintTxt", 870f, -82f, 494f, 64f, "Point at any orb in the room to select", 20, regularFont, ColTextMuted, TextAnchor.MiddleRight);

            // Left selector card: Ordered 14-slot TV perimeter diagram (4 Top, 3 Left, 3 Right, 4 Bottom) + up to 14 custom lamps
            RectTransform listCard = MakeSlicedBox(rt, "LightSelectorCard", 36f, -162f, 552f, 526f, UiSkinGenerator.CardSprite, new Color(0.10f, 0.12f, 0.18f, 0.42f));
            MakeText(listCard, "ZoneHdr", 18f, -10f, 340f, 26f, "TV EDGE AMBILIGHT (14 SLOTS)", 17, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            _edgeSummaryText = MakeText(listCard, "EdgeSummary", 360f, -10f, 174f, 26f, "4 / 14 Active", 16, boldFont, ColGreen, TextAnchor.MiddleRight);

            // Subtle TV screen rectangle inside the diagram
            RectTransform tvBox = MakeSlicedBox(listCard, "TvDiagramBox", 132f, -92f, 288f, 102f, UiSkinGenerator.CardSprite, new Color(0.06f, 0.08f, 0.13f, 0.62f));
            MakeText(tvBox, "TvLbl", 0f, -10f, 288f, 30f, "TV SCREEN", 17, boldFont, ColTextMuted, TextAnchor.MiddleCenter);
            _btnEdgeMarkers = MakeDotToggleButton(tvBox, "EdgeMarkBtn", 54f, -46f, 180f, 42f, "Dots: OFF", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.showEdgePointMarkers = !settingsStore.Current.showEdgePointMarkers;
                settingsStore.NotifyChanged(immediateSave: true);
                RefreshV3DynamicLabels();
            }, out _txtEdgeMarkers, out _dotEdgeMarkers);

            void MakeEdgeChip(int slot, float bx, float by, float bw, float bh)
            {
                string shortLbl = ScreenEdgeLight.GetSlotShortLabel(slot);
                _zoneSelButtons[slot] = MakeDotToggleButton(listCard, $"SelSlot_{slot}_{shortLbl}", bx, by, bw, bh, shortLbl, ColBtn, () =>
                {
                    roomLightManager?.SelectLight(RoomLightManager.ScreenLightPrefix + slot);
                    SyncLightInspector();
                }, out _zoneSelTexts[slot], out _zoneSelDots[slot]);
            }

            // Top row (4): TL, TM1, TM2, TR
            float[] topX = { 18f, 149f, 280f, 411f };
            for (int c = 0; c < 4; c++) MakeEdgeChip(c, topX[c], -42f, 123f, 38f);
            // Right column (3): RT, RM, RB
            MakeEdgeChip(4, 434f, -86f, 100f, 36f);
            MakeEdgeChip(5, 434f, -126f, 100f, 36f);
            MakeEdgeChip(6, 434f, -166f, 100f, 36f);
            // Bottom row (4): BL, BM1, BM2, BR
            for (int c = 0; c < 4; c++) MakeEdgeChip(7 + c, topX[c], -208f, 123f, 38f);
            // Left column (3): LT, LM, LB
            MakeEdgeChip(11, 18f, -86f, 100f, 36f);
            MakeEdgeChip(12, 18f, -126f, 100f, 36f);
            MakeEdgeChip(13, 18f, -166f, 100f, 36f);

            MakeText(listCard, "LampHdr", 18f, -254f, 516f, 24f, "ROOM LAMPS, STICKS & PUCKS", 16, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            for (int i = 0; i < RoomLightManager.MaxCustomLights; i++)
            {
                int slot = i;
                int row = i / 2;
                int col = i % 2;
                float bx = 18f + col * 262f;
                float by = -282f - row * 34f;
                _lampSelButtons[i] = MakeDotToggleButton(listCard, $"SelLamp_{i}", bx, by, 252f, 30f, $"Orb {i + 1}", ColBtn, () =>
                {
                    if (settingsStore == null || slot >= settingsStore.Current.customLights.Count) return;
                    roomLightManager?.SelectLight(settingsStore.Current.customLights[slot].id);
                    SyncLightInspector();
                }, out _lampSelTexts[i], out _lampSelDots[i]);
                _lampSelButtons[i].gameObject.SetActive(false);
            }

            // Right inspector card (edits selected screen zone OR custom lamp)
            RectTransform inspCard = MakeSlicedBox(rt, "LightInspectorCard", 612f, -162f, 752f, 526f, UiSkinGenerator.CardSprite, new Color(0.10f, 0.12f, 0.18f, 0.36f));
            _inspTitleText = MakeText(inspCard, "InspTitle", 24f, -16f, 340f, 52f, "TL1 · Screen Zone", 26, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            RectTransform swatchRt = MakeSlicedBox(inspCard, "InspSwatch", 376f, -22f, 58f, 40f, UiSkinGenerator.CapsuleSprite, Color.white);
            _inspColorSwatch = swatchRt.GetComponent<Image>();

            _btnInspEnable = MakeDotToggleButton(inspCard, "InspEnableBtn", 452f, -14f, 164f, 54f, "ON", ColGreen, OnToggleSelectedLightEnabled, out _txtInspEnable, out _dotInspEnable);
            _btnInspDelete = MakePillButton(inspCard, "InspDelBtn", 630f, -14f, 98f, 54f, "Del", ColRose, OnDeleteSelectedLamp, out _);

            // Sub-bar 1: Screen light inherit/override toggle
            var scrBarGo = new GameObject("InspScreenBar");
            scrBarGo.transform.SetParent(inspCard, false);
            var scrBarRt = scrBarGo.AddComponent<RectTransform>();
            scrBarRt.anchorMin = new Vector2(0f, 1f);
            scrBarRt.anchorMax = new Vector2(0f, 1f);
            scrBarRt.pivot = new Vector2(0f, 1f);
            scrBarRt.anchoredPosition = new Vector2(0f, -84f);
            scrBarRt.sizeDelta = new Vector2(752f, 112f);
            _inspScreenBar = scrBarGo;

            _btnInspUseCustom = MakeDotToggleButton(scrBarRt, "InspUseCustomBtn", 24f, -10f, 400f, 64f, "Mode: Inherit Master", ColBtn, OnToggleScreenLightCustom, out _txtInspUseCustom, out _dotInspUseCustom);
            MakeText(scrBarRt, "InspScreenHint", 442f, -10f, 288f, 64f, "Enable Custom to tune this zone's own throw, glow & smoothing.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            // Sub-bar 2: Custom lamp placement, screen-link & fixed mood color chips
            var lampBarGo = new GameObject("InspLampBar");
            lampBarGo.transform.SetParent(inspCard, false);
            var lampBarRt = lampBarGo.AddComponent<RectTransform>();
            lampBarRt.anchorMin = new Vector2(0f, 1f);
            lampBarRt.anchorMax = new Vector2(0f, 1f);
            lampBarRt.pivot = new Vector2(0f, 1f);
            lampBarRt.anchoredPosition = new Vector2(0f, -82f);
            lampBarRt.sizeDelta = new Vector2(752f, 122f);
            _inspLampBar = lampBarGo;

            _btnInspMove = MakePillButton(lampBarRt, "InspMoveBtn", 24f, -2f, 166f, 54f, "Move", ColBtn, () =>
            {
                if (roomLightManager != null) roomLightManager.StartMoveLamp(roomLightManager.SelectedLightId);
            }, out _);
            _btnInspLink = MakePillButton(lampBarRt, "InspLinkBtn", 202f, -2f, 206f, 54f, "Link Screen", ColAccent, () =>
            {
                if (roomLightManager != null) roomLightManager.StartPickScreenPoint(roomLightManager.SelectedLightId);
            }, out _);
            _btnInspSourceMode = MakePillButton(lampBarRt, "InspSrcModeBtn", 420f, -2f, 308f, 54f, "Source: Screen", ColGreen, OnToggleLampSourceMode, out _txtInspSourceMode);

            var fixedRowGo = new GameObject("InspFixedColorsRow");
            fixedRowGo.transform.SetParent(lampBarRt, false);
            var fixedRowRt = fixedRowGo.AddComponent<RectTransform>();
            fixedRowRt.anchorMin = new Vector2(0f, 1f);
            fixedRowRt.anchorMax = new Vector2(0f, 1f);
            fixedRowRt.pivot = new Vector2(0f, 1f);
            fixedRowRt.anchoredPosition = new Vector2(24f, -66f);
            fixedRowRt.sizeDelta = new Vector2(704f, 46f);
            _inspFixedColorsRow = fixedRowGo;

            string[] moodNames = { "Warm", "Gold", "Cyan", "Pink", "Violet", "White" };
            for (int c = 0; c < MoodPresetColors.Length; c++)
            {
                Color mc = MoodPresetColors[c];
                MakePillButton(fixedRowRt, $"Mood_{moodNames[c]}", c * 119f, 0f, 110f, 44f, moodNames[c], mc, () =>
                {
                    CustomRoomLight lamp = roomLightManager?.GetSelectedCustomLight();
                    if (lamp == null || settingsStore == null) return;
                    lamp.linkToScreen = false;
                    lamp.FixedColor = mc;
                    settingsStore.NotifyChanged(immediateSave: true);
                    SyncLightInspector();
                }, out Text mTxt);
                mTxt.fontSize = 18;
            }

            _inspLinkInfoText = MakeText(lampBarRt, "InspLinkInfo", 24f, -66f, 704f, 46f, "Linked to screen point (50%, 50%)", 19, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            // 3 Individual Visual Sliders (shared cleanly across Screen Lights & Custom Lamps)
            _inspThrowSlider = MakeCompactSlider(inspCard, "InspThrow", 24f, -214f, 704f, "Throw Distance", 0.0f, 8.0f, 4.2f, OnInspThrowChanged, out _inspThrowValText);
            _inspGlowSlider = MakeCompactSlider(inspCard, "InspGlow", 24f, -316f, 704f, "Glow Intensity", 0.0f, 3.0f, 1.25f, OnInspGlowChanged, out _inspGlowValText);
            _inspSmoothSlider = MakeCompactSlider(inspCard, "InspSmooth", 24f, -418f, 704f, "Color Smoothing", 0.04f, 0.95f, 0.22f, OnInspSmoothChanged, out _inspSmoothValText);

            return viewGo;
        }

        private void SetAmbSubView(bool showLights)
        {
            _ambShowLightsView = showLights;
            if (_ambMasterView != null) _ambMasterView.SetActive(!showLights);
            if (_ambLightsView != null) _ambLightsView.SetActive(showLights);
            if (_btnAmbViewMaster != null && _btnAmbViewMaster.targetGraphic != null)
                _btnAmbViewMaster.targetGraphic.color = !showLights ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
            if (_btnAmbViewLights != null && _btnAmbViewLights.targetGraphic != null)
                _btnAmbViewLights.targetGraphic.color = showLights ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
            if (_txtAmbViewMaster != null) _txtAmbViewMaster.color = !showLights ? Color.white : ColTextMuted;
            if (_txtAmbViewLights != null) _txtAmbViewLights.color = showLights ? Color.white : ColTextMuted;
            if (showLights) SyncLightInspector();
            xrUiPointer?.RefreshInteractables();
        }

        private void OnToggleSelectedLightEnabled()
        {
            if (settingsStore == null || roomLightManager == null) return;
            if (roomLightManager.IsScreenLightSelected(out int z))
            {
                settingsStore.Current.EnsureLightsInitialized();
                if (z >= 0 && z < settingsStore.Current.screenEdgeLights.Count)
                    settingsStore.Current.screenEdgeLights[z].enabled = !settingsStore.Current.screenEdgeLights[z].enabled;
            }
            else
            {
                CustomRoomLight lamp = roomLightManager.GetSelectedCustomLight();
                if (lamp == null) return;
                lamp.enabled = !lamp.enabled;
            }
            settingsStore.NotifyChanged(immediateSave: true);
            SyncLightInspector();
        }

        private void OnDeleteSelectedLamp()
        {
            CustomRoomLight lamp = roomLightManager?.GetSelectedCustomLight();
            if (lamp != null) roomLightManager.DeleteLamp(lamp.id);
        }

        private void OnToggleScreenLightCustom()
        {
            if (settingsStore == null || roomLightManager == null) return;
            if (!roomLightManager.IsScreenLightSelected(out int z)) return;
            settingsStore.Current.EnsureLightsInitialized();
            if (z < 0 || z >= settingsStore.Current.screenEdgeLights.Count) return;
            ScreenEdgeLight ov = settingsStore.Current.screenEdgeLights[z];
            if (!ov.useCustom)
            {
                // Seed custom values from current master defaults so the transition is seamless
                ov.throwRange = settingsStore.Current.ambilightRange;
                ov.glowIntensity = settingsStore.Current.ambilightIntensity;
                ov.smoothing = settingsStore.Current.ambilightSmoothing;
            }
            ov.useCustom = !ov.useCustom;
            settingsStore.NotifyChanged(immediateSave: true);
            SyncLightInspector();
        }

        private void OnToggleLampSourceMode()
        {
            CustomRoomLight lamp = roomLightManager?.GetSelectedCustomLight();
            if (lamp == null || settingsStore == null) return;
            lamp.linkToScreen = !lamp.linkToScreen;
            settingsStore.NotifyChanged(immediateSave: true);
            SyncLightInspector();
        }

        private void OnInspThrowChanged(float val)
        {
            if (_suppressCallbacks || settingsStore == null || roomLightManager == null) return;
            if (roomLightManager.IsScreenLightSelected(out int z))
            {
                if (z < 0 || z >= settingsStore.Current.screenEdgeLights.Count) return;
                var ov = settingsStore.Current.screenEdgeLights[z];
                ov.useCustom = true;
                ov.throwRange = val;
            }
            else
            {
                var lamp = roomLightManager.GetSelectedCustomLight();
                if (lamp == null) return;
                lamp.throwRange = val;
            }
            settingsStore.NotifyChanged();
        }

        private void OnInspGlowChanged(float val)
        {
            if (_suppressCallbacks || settingsStore == null || roomLightManager == null) return;
            if (roomLightManager.IsScreenLightSelected(out int z))
            {
                if (z < 0 || z >= settingsStore.Current.screenEdgeLights.Count) return;
                var ov = settingsStore.Current.screenEdgeLights[z];
                ov.useCustom = true;
                ov.glowIntensity = val;
            }
            else
            {
                var lamp = roomLightManager.GetSelectedCustomLight();
                if (lamp == null) return;
                lamp.glowIntensity = val;
            }
            settingsStore.NotifyChanged();
        }

        private void OnInspSmoothChanged(float val)
        {
            if (_suppressCallbacks || settingsStore == null || roomLightManager == null) return;
            if (roomLightManager.IsScreenLightSelected(out int z))
            {
                if (z < 0 || z >= settingsStore.Current.screenEdgeLights.Count) return;
                var ov = settingsStore.Current.screenEdgeLights[z];
                ov.useCustom = true;
                ov.smoothing = val;
            }
            else
            {
                var lamp = roomLightManager.GetSelectedCustomLight();
                if (lamp == null) return;
                lamp.smoothing = val;
            }
            settingsStore.NotifyChanged();
        }

        private void SyncLightInspector()
        {
            if (!_built || settingsStore == null || roomLightManager == null) return;
            AppSettings s = settingsStore.Current;
            s.EnsureLightsInitialized();

            bool prevSuppress = _suppressCallbacks;
            _suppressCallbacks = true;

            if (_lampCountText != null)
                _lampCountText.text = $"{s.customLights.Count} / {RoomLightManager.MaxCustomLights} Lamps";

            // Highlight all 14 ordered pre-made TV edge slot chips
            bool isScreenSel = roomLightManager.IsScreenLightSelected(out int selZone);
            int edgeCount = s.screenEdgeLights.Count;
            for (int i = 0; i < ScreenEdgeLight.SlotCount; i++)
            {
                if (_zoneSelButtons[i] == null) continue;
                bool active = i < edgeCount;
                _zoneSelButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                ScreenEdgeLight ov = s.screenEdgeLights[i];
                bool selected = isScreenSel && selZone == i;
                Color bg = selected ? ColAccent : (ov.useCustom ? new Color(0.42f, 0.56f, 0.92f, 0.68f) : (ov.enabled ? new Color(0.28f, 0.54f, 0.42f, 0.62f) : ColBtn));
                string chipLabel = ScreenEdgeLight.GetSlotShortLabel(i);
                SetToggleVisual(_zoneSelButtons[i], _zoneSelTexts[i], _zoneSelDots[i], chipLabel, bg, ov.enabled);
            }

            // Populate up to 14 custom lamp chips
            for (int i = 0; i < RoomLightManager.MaxCustomLights; i++)
            {
                if (_lampSelButtons[i] == null) continue;
                bool active = i < s.customLights.Count;
                _lampSelButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                CustomRoomLight l = s.customLights[i];
                bool selected = !isScreenSel && roomLightManager.SelectedLightId == l.id;
                Color bg = selected ? ColAccent : ColBtn;
                SetToggleVisual(_lampSelButtons[i], _lampSelTexts[i], _lampSelDots[i], l.label, bg, l.enabled);
            }

            // Fill right inspector
            if (isScreenSel && selZone >= 0 && selZone < s.screenEdgeLights.Count)
            {
                ScreenEdgeLight ov = s.screenEdgeLights[selZone];
                string eLabel = !string.IsNullOrEmpty(ov.label) ? ov.label : $"Edge {selZone + 1}";
                if (_inspTitleText != null) _inspTitleText.text = $"{eLabel} · {ov.EdgeSideName()} Edge";
                if (_btnInspDelete != null) _btnInspDelete.gameObject.SetActive(false);
                if (_inspScreenBar != null) _inspScreenBar.SetActive(true);
                if (_inspLampBar != null) _inspLampBar.SetActive(false);

                SetToggleVisual(_btnInspEnable, _txtInspEnable, _dotInspEnable, ov.enabled ? "ON" : "OFF", ov.enabled ? ColGreen : ColBtn, ov.enabled);
                SetToggleVisual(_btnInspUseCustom, _txtInspUseCustom, _dotInspUseCustom,
                    ov.useCustom ? "Mode: Custom Per-Point" : "Mode: Inherit Master",
                    ov.useCustom ? ColAccent : ColBtn, ov.useCustom);

                float tr = ov.useCustom ? ov.throwRange : s.ambilightRange;
                float gl = ov.useCustom ? ov.glowIntensity : s.ambilightIntensity;
                float sm = ov.useCustom ? ov.smoothing : s.ambilightSmoothing;
                if (_inspThrowSlider != null) { _inspThrowSlider.value = tr; _inspThrowSlider.interactable = ov.enabled; }
                if (_inspGlowSlider != null) { _inspGlowSlider.value = gl; _inspGlowSlider.interactable = ov.enabled; }
                if (_inspSmoothSlider != null) { _inspSmoothSlider.value = sm; _inspSmoothSlider.interactable = ov.enabled; }
                if (_inspThrowValText != null) _inspThrowValText.text = tr < 0.05f ? "Off" : $"{tr:F1} m";
                if (_inspGlowValText != null) _inspGlowValText.text = $"{gl:F2}x";
                if (_inspSmoothValText != null) _inspSmoothValText.text = $"{Mathf.RoundToInt(sm * 100f)}%";
            }
            else
            {
                CustomRoomLight lamp = roomLightManager.GetSelectedCustomLight();
                if (lamp == null)
                {
                    roomLightManager.SelectLight("screen_0");
                    _suppressCallbacks = prevSuppress;
                    return;
                }

                string kind = lamp.style == 1 ? (lamp.orientation == 1 ? "Stick V" : "Stick H") : (lamp.style == 2 ? "Wall Puck" : "Orb");
                if (_inspTitleText != null) _inspTitleText.text = $"{lamp.label} · {kind}";
                if (_btnInspDelete != null) _btnInspDelete.gameObject.SetActive(true);
                if (_inspScreenBar != null) _inspScreenBar.SetActive(false);
                if (_inspLampBar != null) _inspLampBar.SetActive(true);

                SetToggleVisual(_btnInspEnable, _txtInspEnable, _dotInspEnable, lamp.enabled ? "ON" : "OFF", lamp.enabled ? ColGreen : ColBtn, lamp.enabled);
                SetButtonVisual(_btnInspSourceMode, _txtInspSourceMode, lamp.linkToScreen ? "Source: Screen" : "Source: Fixed", lamp.linkToScreen ? ColGreen : ColAmber);

                if (_inspFixedColorsRow != null) _inspFixedColorsRow.SetActive(!lamp.linkToScreen);
                if (_inspLinkInfoText != null)
                {
                    _inspLinkInfoText.gameObject.SetActive(lamp.linkToScreen);
                    _inspLinkInfoText.text = $"Linked to screen point ({Mathf.RoundToInt(lamp.sampleU * 100f)}%, {Mathf.RoundToInt(lamp.sampleV * 100f)}%) · tap 'Link Screen' to re-aim";
                }

                if (_inspThrowSlider != null) { _inspThrowSlider.value = lamp.throwRange; _inspThrowSlider.interactable = lamp.enabled; }
                if (_inspGlowSlider != null) { _inspGlowSlider.value = lamp.glowIntensity; _inspGlowSlider.interactable = lamp.enabled; }
                if (_inspSmoothSlider != null) { _inspSmoothSlider.value = lamp.smoothing; _inspSmoothSlider.interactable = lamp.enabled; }
                if (_inspThrowValText != null) _inspThrowValText.text = lamp.throwRange < 0.05f ? "Off" : $"{lamp.throwRange:F1} m";
                if (_inspGlowValText != null) _inspGlowValText.text = $"{lamp.glowIntensity:F2}x";
                if (_inspSmoothValText != null) _inspSmoothValText.text = $"{Mathf.RoundToInt(lamp.smoothing * 100f)}%";
            }

            _suppressCallbacks = prevSuppress;
        }

        private GameObject BuildFramesTab()
        {
            RectTransform card = MakeSlicedBox(panelRect, "FramesTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "FramesTitle", 36f, -20f, 330f, 44f, "WALL PICTURE FRAMES", 22, boldFont, ColAccent, TextAnchor.MiddleLeft);

            // Sub-view switcher: Frame | Slideshow | Crop / FX | Phone QR
            RectTransform subBar = MakeSlicedBox(card, "FramesSubBar", 384f, -18f, 612f, 48f, UiSkinGenerator.CapsuleSprite, ColTabBar);
            _btnFramesViewInsp = MakePillButton(subBar, "FramesSubInsp", 4f, -4f, 148f, 40f, "Frame", ColAccent, () => SetFramesSubView(0), out _txtFramesViewInsp);
            _btnFramesViewSlide = MakePillButton(subBar, "FramesSubSlide", 156f, -4f, 148f, 40f, "Slideshow", new Color(0f, 0f, 0f, 0.01f), () => SetFramesSubView(1), out _txtFramesViewSlide);
            _btnFramesViewCrop = MakePillButton(subBar, "FramesSubCrop", 308f, -4f, 148f, 40f, "Crop / FX", new Color(0f, 0f, 0f, 0.01f), () => SetFramesSubView(2), out _txtFramesViewCrop);
            _btnFramesViewQr = MakePillButton(subBar, "FramesSubQr", 460f, -4f, 148f, 40f, "Phone QR", new Color(0f, 0f, 0f, 0.01f), () => SetFramesSubView(3), out _txtFramesViewQr);
            _txtFramesViewInsp.fontSize = 18;
            _txtFramesViewSlide.fontSize = 18;
            _txtFramesViewCrop.fontSize = 18;
            _txtFramesViewQr.fontSize = 18;

            _framesStatusText = MakeText(card, "FramesStatus", 1012f, -20f, 352f, 44f, "0 / 12 Frames · 0 Photos", 19, boldFont, ColTextMuted, TextAnchor.MiddleRight);

            // Top action bar
            MakePillButton(card, "AddFrameBtn", 36f, -80f, 230f, 62f, "+ Add Frame", ColAccent, () =>
            {
                pictureFrameManager?.AddFrame(0);
                SetFramesSubView(0);
                SyncFramesInspector();
                xrUiPointer?.RefreshInteractables();
            }, out _);

            _btnWifiUpload = MakeDotToggleButton(card, "WifiUploadBtn", 282f, -80f, 290f, 62f, "Wi-Fi Upload: OFF", ColBtn, () =>
            {
                if (photoServer == null) return;
                photoServer.ToggleServer();
                if (photoServer.IsRunning) SetFramesSubView(3);
                SyncFramesInspector();
            }, out _txtWifiUpload, out _dotWifiUpload);

            MakePillButton(card, "RefreshPhotosBtn", 588f, -80f, 224f, 62f, "Refresh", ColBtn, () =>
            {
                photoLibrary?.RefreshLibrary();
                SyncFramesInspector();
            }, out _);

            MakeText(card, "FramesHint", 826f, -80f, 538f, 62f, "Upload from phone via QR or copy to Pictures/MyGameRoom", 18, regularFont, ColTextMuted, TextAnchor.MiddleRight);

            // Left selector card (12 frame slots)
            RectTransform listCard = MakeSlicedBox(card, "FramesListCard", 36f, -158f, 520f, 530f, UiSkinGenerator.CardSprite, new Color(0.10f, 0.12f, 0.18f, 0.36f));
            MakeText(listCard, "FramesListHdr", 18f, -14f, 484f, 28f, "HUNG FRAMES (12 MAX)", 18, boldFont, ColTextMuted, TextAnchor.MiddleLeft);

            for (int i = 0; i < PictureFrameManager.MaxFrames; i++)
            {
                int slot = i;
                int row = i / 2;
                int col = i % 2;
                float bx = 18f + col * 248f;
                float by = -52f - row * 64f;
                _frameSelButtons[i] = MakeDotToggleButton(listCard, $"SelFrame_{i}", bx, by, 236f, 54f, $"Frame {i + 1}", ColBtn, () =>
                {
                    if (settingsStore == null || slot >= settingsStore.Current.pictureFrames.Count) return;
                    _slideGridPage = 0;
                    pictureFrameManager?.SelectFrame(settingsStore.Current.pictureFrames[slot].id);
                    if (_framesSubView == 3) SetFramesSubView(0);
                    else SyncFramesInspector();
                }, out _frameSelTexts[i], out _frameSelDots[i]);
                _frameSelTexts[i].fontSize = 19;
                _frameSelButtons[i].gameObject.SetActive(false);
            }

            _framesCountHintText = MakeText(listCard, "FramesCountHint", 18f, -456f, 484f, 56f, "No frames yet — tap '+ Add Frame' to hang one on a wall.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            // Right card (Inspector OR Phone QR)
            RectTransform rightCard = MakeSlicedBox(card, "FramesRightCard", 580f, -158f, 784f, 530f, UiSkinGenerator.CardSprite, new Color(0.10f, 0.12f, 0.18f, 0.36f));

            // Inspector view
            var inspGo = new GameObject("FramesInspectorView");
            inspGo.transform.SetParent(rightCard, false);
            var inspRt = inspGo.AddComponent<RectTransform>();
            inspRt.anchorMin = Vector2.zero; inspRt.anchorMax = Vector2.one;
            inspRt.offsetMin = Vector2.zero; inspRt.offsetMax = Vector2.zero;
            _framesInspView = inspGo;

            _frameTitleText = MakeText(inspRt, "FrameTitle", 24f, -16f, 296f, 54f, "No Frame Selected", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakePillButton(inspRt, "FrameMoveBtn", 332f, -16f, 132f, 54f, "Move", ColBtn, () =>
            {
                if (pictureFrameManager != null && !string.IsNullOrEmpty(pictureFrameManager.SelectedFrameId))
                    pictureFrameManager.StartPlaceFrame(pictureFrameManager.SelectedFrameId);
            }, out _);
            _btnFrameEnable = MakeDotToggleButton(inspRt, "FrameEnableBtn", 476f, -16f, 150f, 54f, "ON", ColGreen, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                f.enabled = !f.enabled;
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.SyncVisualsFromSettings();
                SyncFramesInspector();
            }, out _txtFrameEnable, out _dotFrameEnable);
            MakePillButton(inspRt, "FrameDelBtn", 638f, -16f, 122f, 54f, "Delete", ColRose, () =>
            {
                if (pictureFrameManager != null && !string.IsNullOrEmpty(pictureFrameManager.SelectedFrameId))
                    pictureFrameManager.DeleteFrame(pictureFrameManager.SelectedFrameId);
            }, out _);

            // Photo thumbnail preview + Prev/Next picker
            var prevBox = MakeSlicedBox(inspRt, "PhotoPreviewBox", 24f, -86f, 192f, 144f, UiSkinGenerator.CardSprite, new Color(0.06f, 0.08f, 0.12f, 0.9f));
            var prevGo = new GameObject("PhotoPreviewRaw");
            prevGo.transform.SetParent(prevBox, false);
            var prt = prevGo.AddComponent<RectTransform>();
            prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(4f, 4f); prt.offsetMax = new Vector2(-4f, -4f);
            _framePreviewImg = prevGo.AddComponent<RawImage>();
            _framePreviewImg.color = Color.white;

            MakePillButton(inspRt, "PhotoPrevBtn", 236f, -88f, 112f, 54f, "< Prev", ColBtn, () => pictureFrameManager?.CyclePhotoForSelected(-1), out _);
            MakePillButton(inspRt, "PhotoNextBtn", 356f, -88f, 112f, 54f, "Next >", ColBtn, () => pictureFrameManager?.CyclePhotoForSelected(1), out _);

            _btnFrameSlideshow = MakeDotToggleButton(inspRt, "FrameSlideshowBtn", 476f, -88f, 186f, 54f, "Slide: OFF", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                f.slideshowEnabled = !f.slideshowEnabled;
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.OnSlideshowConfigChanged(f.id);
                SyncFramesInspector();
            }, out _txtFrameSlideshow, out _dotFrameSlideshow);
            _txtFrameSlideshow.fontSize = 18;

            _btnFrameSlideInterval = MakePillButton(inspRt, "FrameSlideIntervalBtn", 670f, -88f, 90f, 54f, "15s", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                int curIdx = 1;
                float bestDiff = float.MaxValue;
                for (int k = 0; k < SlideshowIntervals.Length; k++)
                {
                    float diff = Mathf.Abs(f.slideshowIntervalSeconds - SlideshowIntervals[k]);
                    if (diff < bestDiff) { bestDiff = diff; curIdx = k; }
                }
                f.slideshowIntervalSeconds = SlideshowIntervals[(curIdx + 1) % SlideshowIntervals.Length];
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.ResetSlideshowTimer(f.id);
                SyncFramesInspector();
            }, out _txtFrameSlideInterval);
            _txtFrameSlideInterval.fontSize = 18;

            _framePhotoNameText = MakeText(inspRt, "PhotoNameTxt", 236f, -152f, 232f, 54f, "Default Art (upload via Phone QR)", 17, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            _btnFramePickSlides = MakePillButton(inspRt, "FramePickSlidesBtn", 476f, -152f, 148f, 54f, "Pick (All)", ColBtn, () =>
            {
                SetFramesSubView(1);
            }, out _txtFramePickSlides);
            _txtFramePickSlides.fontSize = 18;
            MakePillButton(inspRt, "PhotoOpenQrBtn", 632f, -152f, 128f, 54f, "Phone QR", ColAccent, () =>
            {
                if (photoServer != null && !photoServer.IsRunning) photoServer.StartServer();
                SetFramesSubView(3);
                SyncFramesInspector();
            }, out Text openQrTxt);
            openQrTxt.fontSize = 18;

            // Style row: Borderless | Glass | Black | Oak | Gallery
            MakeText(inspRt, "StyleLbl", 24f, -244f, 240f, 28f, "FRAME STYLE", 18, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            string[] styleNames = { "Borderless", "Glass", "Black", "Oak", "Gallery" };
            for (int st = 0; st < 5; st++)
            {
                int styleIdx = st;
                _frameStyleBtns[st] = MakePillButton(inspRt, $"Style_{styleNames[st]}", 24f + st * 149f, -278f, 138f, 50f, styleNames[st], ColBtn, () =>
                {
                    WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                    if (f == null || settingsStore == null) return;
                    f.frameStyle = styleIdx;
                    settingsStore.NotifyChanged(immediateSave: true);
                    pictureFrameManager?.SyncVisualsFromSettings();
                    SyncFramesInspector();
                }, out _frameStyleTexts[st]);
                _frameStyleTexts[st].fontSize = 18;
            }

            _frameWidthSlider = MakeCompactSlider(inspRt, "FrameWidth", 24f, -342f, 356f, "Frame Width", 0.25f, 2.40f, 0.65f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                f.widthMeters = val;
                pictureFrameManager?.SyncVisualsFromSettings();
                settingsStore.NotifyChanged();
            }, out _frameWidthValText);

            _frameWallOffsetSlider = MakeCompactSlider(inspRt, "FrameWallOffset", 404f, -342f, 356f, "Wall Distance", -0.05f, 0.30f, 0.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                f.wallOffsetMeters = val;
                pictureFrameManager?.SyncVisualsFromSettings();
                settingsStore.NotifyChanged();
            }, out _frameWallOffsetValText);

            _frameSpillSlider = MakeCompactSlider(inspRt, "FrameSpill", 24f, -428f, 736f, "Ambilight Spill Reflection", 0.0f, 1.0f, 0.55f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                f.ambilightGlow = val;
                settingsStore.NotifyChanged();
            }, out _frameSpillValText);

            // Slideshow photo picker view (visual 2x4 thumbnail grid per frame)
            var slideGo = new GameObject("FramesSlideshowView");
            slideGo.transform.SetParent(rightCard, false);
            var slideRt = slideGo.AddComponent<RectTransform>();
            slideRt.anchorMin = Vector2.zero; slideRt.anchorMax = Vector2.one;
            slideRt.offsetMin = Vector2.zero; slideRt.offsetMax = Vector2.zero;
            _framesSlideView = slideGo;

            _slideViewTitleText = MakeText(slideRt, "SlideViewTitle", 24f, -14f, 290f, 50f, "Slideshow Photos", 22, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _btnSlideViewToggle = MakeDotToggleButton(slideRt, "SlideViewToggleBtn", 322f, -14f, 166f, 50f, "Slide: OFF", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                f.slideshowEnabled = !f.slideshowEnabled;
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.OnSlideshowConfigChanged(f.id);
                SyncFramesInspector();
            }, out _txtSlideViewToggle, out _dotSlideViewToggle);
            _txtSlideViewToggle.fontSize = 18;

            _btnSlideViewInterval = MakePillButton(slideRt, "SlideViewIntervalBtn", 496f, -14f, 82f, 50f, "15s", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                int curIdx = 1;
                float bestDiff = float.MaxValue;
                for (int k = 0; k < SlideshowIntervals.Length; k++)
                {
                    float diff = Mathf.Abs(f.slideshowIntervalSeconds - SlideshowIntervals[k]);
                    if (diff < bestDiff) { bestDiff = diff; curIdx = k; }
                }
                f.slideshowIntervalSeconds = SlideshowIntervals[(curIdx + 1) % SlideshowIntervals.Length];
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.ResetSlideshowTimer(f.id);
                SyncFramesInspector();
            }, out _txtSlideViewInterval);
            _txtSlideViewInterval.fontSize = 18;

            MakePillButton(slideRt, "SlideAllBtn", 586f, -14f, 84f, 50f, "All", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                pictureFrameManager?.SetSlideshowUseAll(f.id);
                SyncFramesInspector();
            }, out Text allBtnTxt);
            allBtnTxt.fontSize = 18;

            MakePillButton(slideRt, "SlideNoneBtn", 678f, -14f, 82f, 50f, "None", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                pictureFrameManager?.ClearSlideshowSelection(f.id);
                SyncFramesInspector();
            }, out Text noneBtnTxt);
            noneBtnTxt.fontSize = 18;

            _slideSelectionInfoText = MakeText(slideRt, "SlideSelInfo", 24f, -70f, 736f, 30f, "Tap photos below to include or exclude them for this frame.", 17, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            for (int i = 0; i < SlideGridPageSize; i++)
            {
                int slot = i;
                int row = i / 4;
                int col = i % 4;
                float tx = 24f + col * 188f;
                float ty = -108f - row * 182f;
                RectTransform tile = MakeSlicedBox(slideRt, $"SlideTile_{i}", tx, ty, 172f, 166f, UiSkinGenerator.CardSprite, ColBtn);
                var btn = tile.gameObject.AddComponent<Button>();
                btn.targetGraphic = tile.GetComponent<Image>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() =>
                {
                    WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                    string file = _slideTileFileNames[slot];
                    if (f == null || string.IsNullOrEmpty(file)) return;
                    pictureFrameManager?.TogglePhotoInSlideshow(f.id, file);
                    SyncFramesInspector();
                });
                _slideTileBtns[i] = btn;

                var thumbGo = new GameObject("Thumb");
                thumbGo.transform.SetParent(tile, false);
                var trt = thumbGo.AddComponent<RectTransform>();
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(6f, 34f); trt.offsetMax = new Vector2(-6f, -6f);
                var thumb = thumbGo.AddComponent<RawImage>();
                thumb.color = Color.white;
                thumb.raycastTarget = false;
                _slideTileThumbs[i] = thumb;

                RectTransform badgeRt = MakeSlicedBox(tile, "Badge", 110f, -10f, 52f, 26f, UiSkinGenerator.CapsuleSprite, ColGreen);
                var badgeImg = badgeRt.GetComponent<Image>();
                badgeImg.raycastTarget = false;
                _slideTileBadges[i] = badgeImg;
                var badgeTxt = MakeText(badgeRt, "BadgeTxt", 0f, 0f, 52f, 26f, "IN", 15, boldFont, Color.white, TextAnchor.MiddleCenter);
                badgeTxt.raycastTarget = false;
                _slideTileBadgeTexts[i] = badgeTxt;

                var nameTxt = MakeText(tile, "FileName", 8f, -134f, 156f, 28f, "", 15, regularFont, Color.white, TextAnchor.MiddleCenter);
                nameTxt.raycastTarget = false;
                _slideTileNames[i] = nameTxt;
                tile.gameObject.SetActive(false);
            }

            _btnSlidePrevPage = MakePillButton(slideRt, "SlidePrevPageBtn", 24f, -468f, 160f, 46f, "< Prev Page", ColBtn, () =>
            {
                if (_slideGridPage > 0) _slideGridPage--;
                SyncFramesInspector();
                xrUiPointer?.RefreshInteractables();
            }, out Text prevPageTxt);
            prevPageTxt.fontSize = 18;

            _slidePageText = MakeText(slideRt, "SlidePageTxt", 196f, -468f, 392f, 46f, "Page 1 / 1", 18, boldFont, ColTextMuted, TextAnchor.MiddleCenter);

            _btnSlideNextPage = MakePillButton(slideRt, "SlideNextPageBtn", 600f, -468f, 160f, 46f, "Next Page >", ColBtn, () =>
            {
                _slideGridPage++;
                SyncFramesInspector();
                xrUiPointer?.RefreshInteractables();
            }, out Text nextPageTxt);
            nextPageTxt.fontSize = 18;

            _framesSlideView.SetActive(false);

            // Crop view (non-destructive aspect ratio, zoom & pan)
            var cropGo = new GameObject("FramesCropView");
            cropGo.transform.SetParent(rightCard, false);
            var cropRt = cropGo.AddComponent<RectTransform>();
            cropRt.anchorMin = Vector2.zero; cropRt.anchorMax = Vector2.one;
            cropRt.offsetMin = Vector2.zero; cropRt.offsetMax = Vector2.zero;
            _framesCropView = cropGo;

            RectTransform cropPrevBox = MakeSlicedBox(cropRt, "CropPreviewBox", 24f, -14f, 208f, 156f, UiSkinGenerator.CardSprite, new Color(0.06f, 0.08f, 0.12f, 0.9f));
            var cropRawGo = new GameObject("CropPreviewRaw");
            cropRawGo.transform.SetParent(cropPrevBox, false);
            var cprt = cropRawGo.AddComponent<RectTransform>();
            cprt.anchorMin = Vector2.zero; cprt.anchorMax = Vector2.one;
            cprt.offsetMin = new Vector2(4f, 4f); cprt.offsetMax = new Vector2(-4f, -4f);
            _cropPreviewImg = cropRawGo.AddComponent<RawImage>();
            _cropPreviewImg.color = Color.white;

            MakeText(cropRt, "CropHdr", 268f, -18f, 290f, 42f, "Crop & Photo Filters", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakePillButton(cropRt, "CropResetBtn", 574f, -16f, 186f, 48f, "Reset All", ColBtn, () =>
            {
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null || settingsStore == null) return;
                f.aspectMode = 0; f.filterMode = 0; f.cropZoom = 1.0f; f.cropPanX = 0f; f.cropPanY = 0f;
                settingsStore.NotifyChanged(immediateSave: true);
                pictureFrameManager?.SyncVisualsFromSettings();
                SyncFramesInspector();
            }, out _);

            MakeText(cropRt, "AspectLbl", 268f, -72f, 240f, 26f, "ASPECT RATIO", 17, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            string[] aspectLabels = { "Auto", "1:1", "4:3", "16:9", "3:4", "9:16" };
            for (int a = 0; a < 6; a++)
            {
                int modeIdx = a;
                int row = a / 3;
                int col = a % 3;
                _cropAspectBtns[a] = MakePillButton(cropRt, $"Aspect_{a}", 268f + col * 168f, -102f - row * 46f, 158f, 40f, aspectLabels[a], ColBtn, () =>
                {
                    WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                    if (f == null || settingsStore == null) return;
                    f.aspectMode = modeIdx;
                    settingsStore.NotifyChanged(immediateSave: true);
                    pictureFrameManager?.SyncVisualsFromSettings();
                    SyncFramesInspector();
                }, out _cropAspectTexts[a]);
                _cropAspectTexts[a].fontSize = 18;
            }

            MakeText(cropRt, "FilterLbl", 24f, -180f, 420f, 22f, "PHOTO FILTER (PER-PHOTO · LIVE ON WALL)", 15, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            string[] filterLabels = { "Orig", "Vivid", "Warm", "Cool", "Mono", "Sepia", "Duo", "Fade", "Paint" };
            for (int fl = 0; fl < 9; fl++)
            {
                int filterIdx = fl;
                int row = fl / 5;
                int col = fl % 5;
                _filterBtns[fl] = MakePillButton(cropRt, $"Filter_{fl}", 24f + col * 149f, -204f - row * 40f, 143f, 36f, filterLabels[fl], ColBtn, () =>
                {
                    WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                    if (f == null || settingsStore == null) return;
                    var pt = f.GetOrCreatePhotoTransform(f.imageFileName);
                    if (pt != null) pt.filterMode = filterIdx;
                    else f.filterMode = filterIdx;
                    settingsStore.NotifyChanged(immediateSave: true);
                    pictureFrameManager?.SyncVisualsFromSettings();
                    SyncFramesInspector();
                }, out _filterTexts[fl]);
                _filterTexts[fl].fontSize = 16;
            }

            _cropZoomSlider = MakeCompactSlider(cropRt, "CropZoom", 24f, -288f, 736f, "Zoom", 1.0f, 4.0f, 1.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                var pt = f.GetOrCreatePhotoTransform(f.imageFileName);
                if (pt != null) pt.cropZoom = val;
                else f.cropZoom = val;
                pictureFrameManager?.SyncVisualsFromSettings();
                SyncFramesCropPreview(f);
                settingsStore.NotifyChanged();
            }, out _cropZoomValText);

            _cropPanXSlider = MakeCompactSlider(cropRt, "CropPanX", 24f, -366f, 736f, "Pan Left / Right", -1.0f, 1.0f, 0.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                var pt = f.GetOrCreatePhotoTransform(f.imageFileName);
                if (pt != null) pt.cropPanX = val;
                else f.cropPanX = val;
                pictureFrameManager?.SyncVisualsFromSettings();
                SyncFramesCropPreview(f);
                settingsStore.NotifyChanged();
            }, out _cropPanXValText);

            _cropPanYSlider = MakeCompactSlider(cropRt, "CropPanY", 24f, -444f, 736f, "Pan Up / Down", -1.0f, 1.0f, 0.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                WallPictureFrame f = pictureFrameManager?.GetSelectedFrame();
                if (f == null) return;
                var pt = f.GetOrCreatePhotoTransform(f.imageFileName);
                if (pt != null) pt.cropPanY = val;
                else f.cropPanY = val;
                pictureFrameManager?.SyncVisualsFromSettings();
                SyncFramesCropPreview(f);
                settingsStore.NotifyChanged();
            }, out _cropPanYValText);

            _framesCropView.SetActive(false);

            // Phone QR view
            var qrGo = new GameObject("FramesQrView");
            qrGo.transform.SetParent(rightCard, false);
            var qrRt = qrGo.AddComponent<RectTransform>();
            qrRt.anchorMin = Vector2.zero; qrRt.anchorMax = Vector2.one;
            qrRt.offsetMin = Vector2.zero; qrRt.offsetMax = Vector2.zero;
            _framesQrView = qrGo;

            RectTransform qrBg = MakeSlicedBox(qrRt, "QrBg", 34f, -46f, 324f, 324f, UiSkinGenerator.CardSprite, Color.white);
            var qrImgGo = new GameObject("QrCodeRaw");
            qrImgGo.transform.SetParent(qrBg, false);
            var qrt = qrImgGo.AddComponent<RectTransform>();
            qrt.anchorMin = new Vector2(0.5f, 0.5f); qrt.anchorMax = new Vector2(0.5f, 0.5f);
            qrt.sizeDelta = new Vector2(292f, 292f);
            _qrRawImage = qrImgGo.AddComponent<RawImage>();
            _qrRawImage.color = Color.white;

            MakeText(qrRt, "QrTitle", 384f, -52f, 372f, 46f, "Scan with Phone Camera", 26, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _qrUrlText = MakeText(qrRt, "QrUrl", 384f, -104f, 372f, 44f, "Server is OFF", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);
            _qrStatusText = MakeText(qrRt, "QrStatus", 384f, -156f, 372f, 48f, "Tap 'Wi-Fi Upload' above to start.", 19, regularFont, ColGreen, TextAnchor.MiddleLeft);
            MakeText(qrRt, "QrSteps", 384f, -214f, 372f, 160f,
                "1. Connect phone & Quest 3 to the same Wi-Fi.\n2. Scan this QR code (no app or Google login).\n3. Pick JPG, PNG, WebP or iPhone HEIC photos.\n4. Photos appear automatically on your frames!",
                19, regularFont, ColTextMuted, TextAnchor.UpperLeft);

            MakeText(qrRt, "QrFolderNote", 34f, -404f, 720f, 92f,
                "Photos stay locally on your Quest 3 headset (Frames/ folder). You can also drop JPG/PNG files into /sdcard/Pictures/MyGameRoom over USB anytime.",
                18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            _framesQrView.SetActive(false);
            return card.gameObject;
        }

        private void SetFramesSubView(int viewIdx)
        {
            _framesSubView = Mathf.Clamp(viewIdx, 0, 3);
            if (_framesInspView != null) _framesInspView.SetActive(_framesSubView == 0);
            if (_framesSlideView != null) _framesSlideView.SetActive(_framesSubView == 1);
            if (_framesCropView != null) _framesCropView.SetActive(_framesSubView == 2);
            if (_framesQrView != null) _framesQrView.SetActive(_framesSubView == 3);

            if (_btnFramesViewInsp != null && _btnFramesViewInsp.targetGraphic != null)
                _btnFramesViewInsp.targetGraphic.color = _framesSubView == 0 ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
            if (_btnFramesViewSlide != null && _btnFramesViewSlide.targetGraphic != null)
                _btnFramesViewSlide.targetGraphic.color = _framesSubView == 1 ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
            if (_btnFramesViewCrop != null && _btnFramesViewCrop.targetGraphic != null)
                _btnFramesViewCrop.targetGraphic.color = _framesSubView == 2 ? ColAccent : new Color(0f, 0f, 0f, 0.01f);
            if (_btnFramesViewQr != null && _btnFramesViewQr.targetGraphic != null)
                _btnFramesViewQr.targetGraphic.color = _framesSubView == 3 ? ColAccent : new Color(0f, 0f, 0f, 0.01f);

            if (_txtFramesViewInsp != null) _txtFramesViewInsp.color = _framesSubView == 0 ? Color.white : ColTextMuted;
            if (_txtFramesViewSlide != null) _txtFramesViewSlide.color = _framesSubView == 1 ? Color.white : ColTextMuted;
            if (_txtFramesViewCrop != null) _txtFramesViewCrop.color = _framesSubView == 2 ? Color.white : ColTextMuted;
            if (_txtFramesViewQr != null) _txtFramesViewQr.color = _framesSubView == 3 ? Color.white : ColTextMuted;
            SyncFramesInspector();
            xrUiPointer?.RefreshInteractables();
        }

        private void SyncFramesCropPreview(WallPictureFrame sel)
        {
            if (sel == null) return;
            float photoAspect = sel.aspectRatio;
            if (photoLibrary != null && !string.IsNullOrEmpty(sel.imageFileName))
            {
                if (photoLibrary.GetOrLoadTexture(sel.imageFileName, out float loadedAspect) != null)
                    photoAspect = Mathf.Clamp(loadedAspect, 0.4f, 2.8f);
            }
            PictureFrameManager.ComputeFrameGeometryAndCrop(sel, photoAspect, out _, out Vector4 cropST);
            var uvRect = new Rect(cropST.z, cropST.w, cropST.x, cropST.y);
            if (_framePreviewImg != null) _framePreviewImg.uvRect = uvRect;
            if (_cropPreviewImg != null) _cropPreviewImg.uvRect = uvRect;
            if (_cropZoomValText != null) _cropZoomValText.text = $"{sel.cropZoom:F2}x";
            if (_cropPanXValText != null) _cropPanXValText.text = $"{Mathf.RoundToInt(sel.cropPanX * 100f):+0;-0;0}%";
            if (_cropPanYValText != null) _cropPanYValText.text = $"{Mathf.RoundToInt(sel.cropPanY * 100f):+0;-0;0}%";
        }

        private static string FormatSlideInterval(float sec)
        {
            if (sec >= 120f) return $"{Mathf.RoundToInt(sec / 60f)}m";
            return $"{Mathf.RoundToInt(sec)}s";
        }

        private void SyncFramesInspector()
        {
            if (!_built || settingsStore == null) return;
            AppSettings s = settingsStore.Current;
            s.EnsureLightsInitialized();

            bool prevSuppress = _suppressCallbacks;
            _suppressCallbacks = true;

            int photoCount = photoLibrary != null ? photoLibrary.Photos.Count : 0;
            if (_framesStatusText != null)
                _framesStatusText.text = $"{s.pictureFrames.Count} / {PictureFrameManager.MaxFrames} Frames · {photoCount} Photos";

            bool running = photoServer != null && photoServer.IsRunning;
            SetToggleVisual(_btnWifiUpload, _txtWifiUpload, _dotWifiUpload,
                running ? "Wi-Fi Upload: ON" : "Wi-Fi Upload: OFF",
                running ? ColGreen : ColBtn, running);

            if (_qrUrlText != null) _qrUrlText.text = running ? photoServer.ServerUrl : "Server is OFF";
            if (_qrStatusText != null) _qrStatusText.text = photoServer != null ? photoServer.LastEventMessage : "Unavailable";
            if (_qrRawImage != null)
            {
                _qrRawImage.texture = running ? photoServer.QrTexture : null;
                _qrRawImage.color = running && photoServer.QrTexture != null ? Color.white : new Color(0.88f, 0.90f, 0.95f, 0.4f);
            }

            string selId = pictureFrameManager != null ? pictureFrameManager.SelectedFrameId : string.Empty;
            for (int i = 0; i < PictureFrameManager.MaxFrames; i++)
            {
                if (_frameSelButtons[i] == null) continue;
                bool active = i < s.pictureFrames.Count;
                _frameSelButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                WallPictureFrame f = s.pictureFrames[i];
                bool selected = f.id == selId;
                SetToggleVisual(_frameSelButtons[i], _frameSelTexts[i], _frameSelDots[i], f.label, selected ? ColAccent : ColBtn, f.enabled);
            }

            if (_framesCountHintText != null)
            {
                _framesCountHintText.text = s.pictureFrames.Count == 0
                    ? "No frames yet — tap '+ Add Frame' to hang one on a wall."
                    : $"{photoCount} local photo(s) available · Point at a hung frame to select it.";
            }

            WallPictureFrame sel = pictureFrameManager?.GetSelectedFrame();
            bool hasSel = sel != null;
            if (_frameTitleText != null)
                _frameTitleText.text = hasSel ? sel.label : "No Frame Selected";
            SetToggleVisual(_btnFrameEnable, _txtFrameEnable, _dotFrameEnable,
                hasSel && sel.enabled ? "ON" : "OFF",
                hasSel && sel.enabled ? ColGreen : ColBtn, hasSel && sel.enabled);

            bool slideOn = hasSel && sel.slideshowEnabled;
            string ivLabel = hasSel ? FormatSlideInterval(sel.slideshowIntervalSeconds) : "15s";
            _uiPlaylistBuf.Clear();
            if (hasSel && pictureFrameManager != null)
                pictureFrameManager.BuildActiveSlideshowPlaylist(sel, _uiPlaylistBuf);
            int playlistCount = _uiPlaylistBuf.Count;

            SetToggleVisual(_btnFrameSlideshow, _txtFrameSlideshow, _dotFrameSlideshow,
                slideOn ? "Slide: ON" : "Slide: OFF",
                slideOn ? ColGreen : ColBtn, slideOn);
            SetButtonVisual(_btnFrameSlideInterval, _txtFrameSlideInterval, ivLabel, slideOn ? ColAccent : ColBtn);

            if (_btnFramePickSlides != null)
            {
                string pickLbl = !hasSel ? "Pick Photos" : (!sel.slideshowUseCustomPhotos ? "Pick (All)" : $"Pick ({playlistCount})");
                Color pickCol = (hasSel && sel.slideshowUseCustomPhotos) ? ColAccent : ColBtn;
                SetButtonVisual(_btnFramePickSlides, _txtFramePickSlides, pickLbl, pickCol);
                xrUiPointer?.CacheBaseColor(_btnFramePickSlides);
            }

            if (_framePhotoNameText != null)
            {
                if (!hasSel) _framePhotoNameText.text = "Tap '+ Add Frame' to place a picture frame.";
                else if (slideOn && playlistCount < 2)
                    _framePhotoNameText.text = sel.slideshowUseCustomPhotos
                        ? $"Slide ON (pick 2+, {playlistCount} chosen)"
                        : "Slideshow ON (upload 2+ photos)";
                else if (slideOn)
                    _framePhotoNameText.text = $"[Slide {ivLabel} · {playlistCount}] {(string.IsNullOrEmpty(sel.imageFileName) ? "Default Art" : sel.imageFileName)}";
                else if (string.IsNullOrEmpty(sel.imageFileName)) _framePhotoNameText.text = "Default Art (upload via Phone QR)";
                else _framePhotoNameText.text = sel.imageFileName;
            }

            // Sync Slideshow photo picker header & lazy-load current page thumbnails only when sub-view is open
            if (_slideViewTitleText != null)
                _slideViewTitleText.text = hasSel ? $"{sel.label} · Slideshow" : "Slideshow Photos";
            SetToggleVisual(_btnSlideViewToggle, _txtSlideViewToggle, _dotSlideViewToggle,
                slideOn ? "Slide: ON" : "Slide: OFF",
                slideOn ? ColGreen : ColBtn, slideOn);
            SetButtonVisual(_btnSlideViewInterval, _txtSlideViewInterval, ivLabel, slideOn ? ColAccent : ColBtn);

            if (_slideSelectionInfoText != null)
            {
                if (!hasSel)
                    _slideSelectionInfoText.text = "Select or add a frame first to choose its slideshow photos.";
                else if (photoCount == 0)
                    _slideSelectionInfoText.text = "No photos yet — upload images via Phone QR or copy to Pictures/MyGameRoom.";
                else if (!sel.slideshowUseCustomPhotos)
                    _slideSelectionInfoText.text = $"Using ALL {photoCount} photos · Tap any photo to exclude it from {sel.label}.";
                else if (playlistCount == 0)
                    _slideSelectionInfoText.text = $"0 selected for {sel.label} — tap photos below to include them.";
                else
                    _slideSelectionInfoText.text = $"{playlistCount} of {photoCount} selected for {sel.label} · Frame aspect & zoom stay locked.";
            }

            if (_framesSubView == 1)
            {
                int totalPages = Mathf.Max(1, (photoCount + SlideGridPageSize - 1) / SlideGridPageSize);
                _slideGridPage = Mathf.Clamp(_slideGridPage, 0, totalPages - 1);
                var photos = photoLibrary != null ? photoLibrary.Photos : null;

                for (int i = 0; i < SlideGridPageSize; i++)
                {
                    if (_slideTileBtns[i] == null) continue;
                    int idx = _slideGridPage * SlideGridPageSize + i;
                    bool active = photos != null && idx < photos.Count;
                    _slideTileBtns[i].gameObject.SetActive(active);
                    if (!active)
                    {
                        _slideTileFileNames[i] = null;
                        continue;
                    }

                    string fname = photos[idx].fileName;
                    _slideTileFileNames[i] = fname;
                    Texture2D tex = photoLibrary.GetOrLoadTexture(fname, out _);
                    bool included = hasSel && pictureFrameManager != null && pictureFrameManager.IsPhotoInSlideshow(sel, fname);

                    if (_slideTileBtns[i].targetGraphic != null)
                    {
                        _slideTileBtns[i].targetGraphic.color = included ? ColGreen : new Color(0.14f, 0.16f, 0.24f, 0.78f);
                        xrUiPointer?.CacheBaseColor(_slideTileBtns[i]);
                    }
                    if (_slideTileThumbs[i] != null)
                    {
                        _slideTileThumbs[i].texture = tex;
                        _slideTileThumbs[i].color = included ? Color.white : new Color(0.45f, 0.47f, 0.54f, 0.60f);
                    }
                    if (_slideTileBadges[i] != null)
                        _slideTileBadges[i].color = included ? ColGreen : new Color(0.15f, 0.17f, 0.24f, 0.88f);
                    if (_slideTileBadgeTexts[i] != null)
                        _slideTileBadgeTexts[i].text = included ? "IN" : "OUT";
                    if (_slideTileNames[i] != null)
                        _slideTileNames[i].text = fname.Length > 16 ? fname.Substring(0, 14) + ".." : fname;
                }

                if (_slidePageText != null)
                    _slidePageText.text = $"Page {_slideGridPage + 1} / {totalPages}  ({photoCount} photos)";
                if (_btnSlidePrevPage != null) _btnSlidePrevPage.interactable = _slideGridPage > 0;
                if (_btnSlideNextPage != null) _btnSlideNextPage.interactable = _slideGridPage + 1 < totalPages;
            }

            Texture2D preview = (hasSel && photoLibrary != null && !string.IsNullOrEmpty(sel.imageFileName))
                ? photoLibrary.GetOrLoadTexture(sel.imageFileName, out _)
                : null;
            if (_framePreviewImg != null)
            {
                _framePreviewImg.texture = preview;
                _framePreviewImg.color = preview != null ? Color.white : new Color(0.28f, 0.30f, 0.42f, 0.55f);
            }
            if (_cropPreviewImg != null)
            {
                _cropPreviewImg.texture = preview;
                _cropPreviewImg.color = preview != null ? Color.white : new Color(0.28f, 0.30f, 0.42f, 0.55f);
            }

            for (int st = 0; st < 5; st++)
            {
                if (_frameStyleBtns[st] == null || _frameStyleBtns[st].targetGraphic == null) continue;
                bool activeStyle = hasSel && sel.frameStyle == st;
                _frameStyleBtns[st].targetGraphic.color = activeStyle ? ColAccent : ColBtn;
                xrUiPointer?.CacheBaseColor(_frameStyleBtns[st]);
            }

            for (int a = 0; a < 6; a++)
            {
                if (_cropAspectBtns[a] == null || _cropAspectBtns[a].targetGraphic == null) continue;
                bool activeAspect = hasSel && sel.aspectMode == a;
                _cropAspectBtns[a].targetGraphic.color = activeAspect ? ColAccent : ColBtn;
                xrUiPointer?.CacheBaseColor(_cropAspectBtns[a]);
            }

            PhotoFrameTransform curPt = hasSel ? sel.GetOrCreatePhotoTransform(sel.imageFileName) : null;
            int activeFl = curPt != null ? curPt.filterMode : (hasSel ? sel.filterMode : 0);
            for (int fl = 0; fl < 9; fl++)
            {
                if (_filterBtns[fl] == null || _filterBtns[fl].targetGraphic == null) continue;
                bool activeFilter = hasSel && activeFl == fl;
                _filterBtns[fl].targetGraphic.color = activeFilter ? ColAccent : ColBtn;
                xrUiPointer?.CacheBaseColor(_filterBtns[fl]);
            }

            if (_cropZoomSlider != null) { _cropZoomSlider.value = curPt != null ? curPt.cropZoom : (hasSel ? sel.cropZoom : 1.0f); _cropZoomSlider.interactable = hasSel; }
            if (_cropPanXSlider != null) { _cropPanXSlider.value = curPt != null ? curPt.cropPanX : (hasSel ? sel.cropPanX : 0.0f); _cropPanXSlider.interactable = hasSel; }
            if (_cropPanYSlider != null) { _cropPanYSlider.value = curPt != null ? curPt.cropPanY : (hasSel ? sel.cropPanY : 0.0f); _cropPanYSlider.interactable = hasSel; }
            if (hasSel) SyncFramesCropPreview(sel);
            else
            {
                if (_cropZoomValText != null) _cropZoomValText.text = "—";
                if (_cropPanXValText != null) _cropPanXValText.text = "—";
                if (_cropPanYValText != null) _cropPanYValText.text = "—";
            }

            if (_frameWidthSlider != null) { _frameWidthSlider.value = hasSel ? sel.widthMeters : 0.65f; _frameWidthSlider.interactable = hasSel; }
            if (_frameWidthValText != null) _frameWidthValText.text = hasSel ? $"{sel.widthMeters:F2} m" : "—";
            if (_frameWallOffsetSlider != null) { _frameWallOffsetSlider.value = hasSel ? sel.wallOffsetMeters : 0.0f; _frameWallOffsetSlider.interactable = hasSel; }
            if (_frameWallOffsetValText != null) _frameWallOffsetValText.text = hasSel ? $"{sel.wallOffsetMeters * 100f:+0.0;-0.0;0.0} cm" : "—";
            if (_frameSpillSlider != null) { _frameSpillSlider.value = hasSel ? sel.ambilightGlow : 0.55f; _frameSpillSlider.interactable = hasSel; }
            if (_frameSpillValText != null) _frameSpillValText.text = hasSel ? $"{Mathf.RoundToInt(sel.ambilightGlow * 100f)}%" : "—";

            _suppressCallbacks = prevSuppress;
        }

        private GameObject BuildDisplayTab()
        {
            RectTransform card = MakeSlicedBox(panelRect, "DisplayTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "DispTitle", 36f, -24f, 560f, 44f, "DISPLAY, PASSTHROUGH & AUDIO", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);

            _ptBrightnessSlider = MakeModernSlider(card, "PtBright", 36f, -92f, 1328f, "Real Room (Passthrough) Brightness", 0.1f, 1.0f, 1.0f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.passthroughBrightness = val;
                settingsStore.NotifyChanged();
            }, out _ptBrightnessValueText);

            _sharpnessSlider = MakeModernSlider(card, "Sharpness", 36f, -228f, 1328f, "3D URP Contrast Sharpening (CAS)", 0.0f, 1.0f, 0.62f, val =>
            {
                if (_suppressCallbacks || settingsStore == null) return;
                settingsStore.Current.sharpness = val;
                settingsStore.NotifyChanged();
            }, out _sharpnessValueText);

            MakeText(card, "ResPresetLbl", 36f, -366f, 640f, 36f, "3D Eye Resolution (sharpness when Occlusion ON)", 23, regularFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _btnRes125 = MakePillButton(card, "Res125Btn", 36f, -412f, 428f, 84f, "1.25x Perf", ColBtn, () => SetRenderScale(1.25f), out _txtRes125);
            _btnRes155 = MakePillButton(card, "Res155Btn", 486f, -412f, 428f, 84f, "1.55x Crisp", ColAccent, () => SetRenderScale(1.55f), out _txtRes155);
            _btnRes175 = MakePillButton(card, "Res175Btn", 936f, -412f, 428f, 84f, "1.75x Ultra", ColBtn, () => SetRenderScale(1.75f), out _txtRes175);

            _btnAudio = MakePillButton(card, "AudioBtn", 36f, -536f, 648f, 96f, "Audio: ON", ColGreen, () =>
            {
                uvcBridge?.ToggleMute();
                RefreshDynamicLabels();
            }, out _txtAudio);

            _btnTestPattern = MakePillButton(card, "TestBtn", 716f, -536f, 648f, 96f, "Test Pattern", ColBtn, () =>
            {
                screenPlacement?.ToggleForceTestPattern();
                RefreshDynamicLabels();
            }, out _txtTestPattern);

            return card.gameObject;
        }

        private void SetOcclusionMode(int mode)
        {
            if (settingsStore == null) return;
            settingsStore.Current.occlusionMode = mode;
            settingsStore.NotifyChanged(immediateSave: true);
        }

        private void SetRenderScale(float scale)
        {
            if (settingsStore == null) return;
            settingsStore.Current.renderScale = scale;
            settingsStore.NotifyChanged(immediateSave: true);
        }

        private void SyncFromSettings()
        {
            if (!_built || settingsStore == null) return;
            AppSettings s = settingsStore.Current;
            _suppressCallbacks = true;

            if (_sizeSlider != null) _sizeSlider.value = s.screenWidthMeters;
            if (_sizeValueText != null) _sizeValueText.text = $"{s.screenWidthMeters:F2} m";

            if (_radiusSlider != null)
            {
                _radiusSlider.value = s.curveRadiusMeters;
                _radiusSlider.interactable = s.curvedScreen;
            }
            if (_radiusValueText != null)
            {
                _radiusValueText.text = s.curvedScreen ? $"{s.curveRadiusMeters:F1} m" : "Flat Mode";
                _radiusValueText.color = s.curvedScreen ? ColAccent : ColTextMuted;
            }

            if (_ptBrightnessSlider != null) _ptBrightnessSlider.value = s.passthroughBrightness;
            if (_ptBrightnessValueText != null) _ptBrightnessValueText.text = $"{Mathf.RoundToInt(s.passthroughBrightness * 100f)}%";

            if (_sharpnessSlider != null) _sharpnessSlider.value = s.sharpness;
            if (_sharpnessValueText != null) _sharpnessValueText.text = $"{Mathf.RoundToInt(s.sharpness * 100f)}%";

            if (_depthBiasSlider != null) _depthBiasSlider.value = s.depthBias;
            if (_depthBiasValueText != null) _depthBiasValueText.text = $"{s.depthBias:F3} m";

            if (_ambIntensitySlider != null) _ambIntensitySlider.value = s.ambilightIntensity;
            if (_ambIntensityValueText != null) _ambIntensityValueText.text = $"{s.ambilightIntensity:F2}x";
            if (_ambRangeSlider != null) _ambRangeSlider.value = s.ambilightRange;
            if (_ambRangeValueText != null) _ambRangeValueText.text = $"{s.ambilightRange:F1} m";
            if (_ambSmoothingSlider != null) _ambSmoothingSlider.value = s.ambilightSmoothing;
            if (_ambSmoothingValueText != null) _ambSmoothingValueText.text = $"{Mathf.RoundToInt(s.ambilightSmoothing * 100f)}%";
            if (_ambRoomBrightSlider != null) _ambRoomBrightSlider.value = s.passthroughBrightness;
            if (_ambRoomBrightValueText != null) _ambRoomBrightValueText.text = $"{Mathf.RoundToInt(s.passthroughBrightness * 100f)}%";

            if (_ambPerSideIntensitySlider != null) _ambPerSideIntensitySlider.value = s.ambilightIntensity;
            if (_ambPerSideIntensityValueText != null) _ambPerSideIntensityValueText.text = $"{s.ambilightIntensity:F2}x";
            if (_ambPerSideSmoothingSlider != null) _ambPerSideSmoothingSlider.value = s.ambilightSmoothing;
            if (_ambPerSideSmoothingValueText != null) _ambPerSideSmoothingValueText.text = $"{Mathf.RoundToInt(s.ambilightSmoothing * 100f)}%";
            if (_ambPerSideRoomBrightSlider != null) _ambPerSideRoomBrightSlider.value = s.passthroughBrightness;
            if (_ambPerSideRoomBrightValueText != null) _ambPerSideRoomBrightValueText.text = $"{Mathf.RoundToInt(s.passthroughBrightness * 100f)}%";

            if (_ambRangeLeftSlider != null) _ambRangeLeftSlider.value = s.ambilightRangeLeft;
            if (_ambRangeLeftValueText != null) _ambRangeLeftValueText.text = s.ambilightRangeLeft < 0.05f ? "Off" : $"{s.ambilightRangeLeft:F1} m";
            if (_ambRangeRightSlider != null) _ambRangeRightSlider.value = s.ambilightRangeRight;
            if (_ambRangeRightValueText != null) _ambRangeRightValueText.text = s.ambilightRangeRight < 0.05f ? "Off" : $"{s.ambilightRangeRight:F1} m";
            if (_ambRangeTopSlider != null) _ambRangeTopSlider.value = s.ambilightRangeTop;
            if (_ambRangeTopValueText != null) _ambRangeTopValueText.text = s.ambilightRangeTop < 0.05f ? "Off" : $"{s.ambilightRangeTop:F1} m";
            if (_ambRangeBottomSlider != null) _ambRangeBottomSlider.value = s.ambilightRangeBottom;
            if (_ambRangeBottomValueText != null) _ambRangeBottomValueText.text = s.ambilightRangeBottom < 0.05f ? "Off" : $"{s.ambilightRangeBottom:F1} m";

            bool containerStateChanged = false;
            if (_ambLinkedContainer != null && _ambLinkedContainer.activeSelf == s.perSideAmbilightRange)
            {
                _ambLinkedContainer.SetActive(!s.perSideAmbilightRange);
                containerStateChanged = true;
            }
            if (_ambPerSideContainer != null && _ambPerSideContainer.activeSelf != s.perSideAmbilightRange)
            {
                _ambPerSideContainer.SetActive(s.perSideAmbilightRange);
                containerStateChanged = true;
            }

            SetToggleVisual(_btnAmbToggle, _txtAmbToggle, _dotAmbToggle, s.ambilightEnabled ? "Ambilight: ON" : "Ambilight: OFF", s.ambilightEnabled ? ColGreen : ColBtn, s.ambilightEnabled);
            SetToggleVisual(_btnAmbPerSide, _txtAmbPerSide, _dotAmbPerSide, s.perSideAmbilightRange ? "Per-Side: ON" : "Per-Side: OFF", s.perSideAmbilightRange ? ColAccent : ColBtn, s.perSideAmbilightRange);

            if (containerStateChanged)
            {
                xrUiPointer?.RefreshInteractables();
            }

            if (_ambShowLightsView)
            {
                SyncLightInspector();
            }

            SetToggleVisual(_btnCurve, _txtCurve, _dotCurve, s.curvedScreen ? "Curved" : "Flat", s.curvedScreen ? ColAccent : ColBtn, s.curvedScreen);
            SetToggleVisual(_btnLock, _txtLock, _dotLock, s.lockScreen ? "Locked" : "Unlocked", s.lockScreen ? ColAmber : ColBtn, s.lockScreen);
            bool occActive = s.occlusionMode > 0;
            bool overlayActive = s.useHardwareOverlay && !s.curvedScreen && !occActive;
            SetToggleVisual(_btnOverlay, _txtOverlay, _dotOverlay, overlayActive ? "Overlay Quad" : (occActive ? "3D (Occlusion)" : "3D URP"), overlayActive ? ColGreen : ColBtn, overlayActive);
            SetToggleVisual(_btnFlipY, _txtFlipY, _dotFlipY, s.userFlipY ? "Flip Y: ON" : "Flip Y: OFF", s.userFlipY ? ColAmber : ColBtn, s.userFlipY);
            SetToggleVisual(_btnHud, _txtHud, _dotHud, s.showPerformanceHud ? "HUD: ON" : "HUD: OFF", s.showPerformanceHud ? ColGreen : ColBtn, s.showPerformanceHud);

            // Occlusion tab state
            SetButtonVisual(_btnOccOff, _txtOccOff, "Off", s.occlusionMode == 0 ? ColGreen : ColBtn);
            SetButtonVisual(_btnOccHard, _txtOccHard, "Hard (Cutout)", s.occlusionMode == 1 ? ColAccent : ColBtn);
            SetButtonVisual(_btnOccSoft, _txtOccSoft, "Soft (Blended)", s.occlusionMode == 2 ? ColAccent : ColBtn);
            SetButtonVisual(_btnRes125, _txtRes125, "1.25x Perf", Mathf.Abs(s.renderScale - 1.25f) < 0.1f ? ColAccent : ColBtn);
            SetButtonVisual(_btnRes155, _txtRes155, "1.55x Crisp", Mathf.Abs(s.renderScale - 1.55f) < 0.1f ? ColAccent : ColBtn);
            SetButtonVisual(_btnRes175, _txtRes175, "1.75x Ultra", Mathf.Abs(s.renderScale - 1.75f) < 0.1f ? ColAccent : ColBtn);
            SetToggleVisual(_btnRemoveHands, _txtRemoveHands, _dotRemoveHands, s.removeHands ? "Remove Hands: ON" : "Remove Hands: OFF", s.removeHands ? ColAccent : ColBtn, s.removeHands);
            SetToggleVisual(_btnMaskWall, _txtMaskWall, _dotMaskWall, s.maskWallBehindScreen ? "Mask Wall Behind TV: ON" : "Mask Wall Behind TV: OFF", s.maskWallBehindScreen ? ColGreen : ColBtn, s.maskWallBehindScreen);

            _suppressCallbacks = false;
        }

        private void RefreshDynamicLabels()
        {
            if (!_built) return;
            bool live = screenPlacement != null && screenPlacement.IsShowingLiveHdmi;
            if (_hdmiPillBg != null) _hdmiPillBg.color = live ? new Color(0.42f, 0.88f, 0.56f, 0.78f) : new Color(0.98f, 0.72f, 0.42f, 0.78f);
            if (_hdmiPillDot != null) _hdmiPillDot.color = live ? new Color(0.18f, 0.96f, 0.48f, 1f) : new Color(1.0f, 0.65f, 0.15f, 1f);
            if (_hdmiPillText != null)
            {
                if (live && uvcBridge != null)
                    _hdmiPillText.text = $"LIVE  {uvcBridge.MeasuredCaptureFps} fps";
                else if (screenPlacement != null && screenPlacement.ForceTestPattern)
                    _hdmiPillText.text = "TEST PATTERN";
                else
                    _hdmiPillText.text = "NO HDMI SIGNAL";
            }

            if (_mrukStatusText != null && screenPlacement != null)
            {
                _mrukStatusText.text = screenPlacement.IsWallSnapModeActive
                    ? "Aim at a wall & pull Trigger / Pinch"
                    : screenPlacement.MrukStatus;
            }

            if (_occStatusText != null && occlusionController != null)
            {
                _occStatusText.text = occlusionController.StatusLabel;
                _occStatusText.color = occlusionController.IsOcclusionActive
                    ? (occlusionController.IsDepthAvailable ? new Color(0.22f, 0.92f, 0.56f, 1f) : ColAmber)
                    : ColTextMuted;
            }

            if (_ambStatusText != null && relightingController != null)
            {
                _ambStatusText.text = relightingController.StatusLabel;
                bool ambOn = settingsStore != null && settingsStore.Current.ambilightEnabled;
                _ambStatusText.color = ambOn ? new Color(0.22f, 0.92f, 0.56f, 1f) : ColTextMuted;
            }

            if (relightingController != null)
            {
                RefreshV3DynamicLabels();
                for (int i = 0; i < AmbilightSampler.ZoneCount; i++)
                {
                    if (_ambSwatches[i] == null) continue;
                    Color c = relightingController.GetCurrentLightColor(i);
                    _ambSwatches[i].color = new Color(
                        Mathf.Clamp01(c.r + 0.08f),
                        Mathf.Clamp01(c.g + 0.08f),
                        Mathf.Clamp01(c.b + 0.08f),
                        0.95f);
                }

                if (_ambShowLightsView && _inspColorSwatch != null && roomLightManager != null)
                {
                    Color sc = roomLightManager.IsScreenLightSelected(out int sz)
                        ? relightingController.GetCurrentLightColor(sz)
                        : roomLightManager.GetCurrentCustomLightColor(roomLightManager.SelectedLightId);
                    _inspColorSwatch.color = new Color(
                        Mathf.Clamp01(sc.r + 0.10f),
                        Mathf.Clamp01(sc.g + 0.10f),
                        Mathf.Clamp01(sc.b + 0.10f),
                        0.96f);
                }
            }

            bool aiming = screenPlacement != null && screenPlacement.IsWallSnapModeActive;
            SetButtonVisual(_btnSnapWall, _txtSnapWall, aiming ? "Cancel Snap" : "Snap to Wall", aiming ? ColAmber : ColAccent);

            bool muted = uvcBridge != null && uvcBridge.IsAudioMuted;
            SetButtonVisual(_btnAudio, _txtAudio, muted ? "Audio: MUTED" : "Audio: ON", muted ? ColRose : ColGreen);

            bool testOn = screenPlacement != null && screenPlacement.ForceTestPattern;
            SetButtonVisual(_btnTestPattern, _txtTestPattern, testOn ? "Test Pattern: ON" : "Test Pattern: OFF", testOn ? ColAmber : ColBtn);
        }

        private void SetButtonVisual(Button btn, Text txt, string label, Color color)
        {
            if (txt != null) txt.text = label;
            if (btn != null && btn.targetGraphic != null)
            {
                btn.targetGraphic.color = color;
                xrUiPointer?.CacheBaseColor(btn);
            }
        }

        private void SetToggleVisual(Button btn, Text txt, Image dot, string label, Color color, bool active)
        {
            SetButtonVisual(btn, txt, label, color);
            if (dot != null)
            {
                dot.color = active ? new Color(1f, 1f, 1f, 0.96f) : ColDotInactive;
            }
        }

        private RectTransform MakeSlicedBox(RectTransform parent, string name, float x, float y, float w, float h, Sprite sprite, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            return rt;
        }

        private Image MakeDot(RectTransform parent, string name, float x, float y, float diameter, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(diameter, diameter);
            var img = go.AddComponent<Image>();
            img.sprite = UiSkinGenerator.CircleKnobSprite;
            img.color = color;
            return img;
        }

        private Text MakeText(RectTransform parent, string name, float x, float y, float w, float h, string content, int size, Font font, Color color, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.color = color;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.text = content;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0.03f, 0.05f, 0.10f, 0.72f);
            shadow.effectDistance = new Vector2(0f, -2f);
            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0.03f, 0.05f, 0.10f, 0.32f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            return txt;
        }

        private Button MakePillButton(RectTransform parent, string name, float x, float y, float w, float h, string label, Color color, UnityEngine.Events.UnityAction onClick, out Text labelOut)
        {
            RectTransform rt = MakeSlicedBox(parent, name, x, y, w, h, UiSkinGenerator.CapsuleSprite, color);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = rt.GetComponent<Image>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(onClick);
            float padX = Mathf.Min(12f, w * 0.10f);
            labelOut = MakeText(rt, "Label", padX, 0f, Mathf.Max(20f, w - padX * 2f), h, label, 23, boldFont, ColTextPrimary, TextAnchor.MiddleCenter);
            labelOut.resizeTextForBestFit = true;
            labelOut.resizeTextMinSize = 11;
            labelOut.resizeTextMaxSize = Mathf.Clamp(Mathf.RoundToInt(h * 0.44f), 14, 24);
            labelOut.horizontalOverflow = HorizontalWrapMode.Wrap;
            labelOut.verticalOverflow = VerticalWrapMode.Truncate;
            return btn;
        }

        private Button MakeDotToggleButton(RectTransform parent, string name, float x, float y, float w, float h, string label, Color color, UnityEngine.Events.UnityAction onClick, out Text labelOut, out Image dotOut)
        {
            RectTransform rt = MakeSlicedBox(parent, name, x, y, w, h, UiSkinGenerator.CapsuleSprite, color);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = rt.GetComponent<Image>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(onClick);
            float dotD = Mathf.Clamp(h * 0.34f, 11f, 20f);
            float dotX = Mathf.Clamp(h * 0.22f, 10f, 18f);
            dotOut = MakeDot(rt, "Dot", dotX, -(h - dotD) * 0.5f, dotD, ColDotInactive);
            float lblX = dotX + dotD + 6f;
            float lblW = Mathf.Max(20f, w - lblX - 8f);
            labelOut = MakeText(rt, "Label", lblX, 0f, lblW, h, label, 21, boldFont, ColTextPrimary, TextAnchor.MiddleCenter);
            labelOut.resizeTextForBestFit = true;
            labelOut.resizeTextMinSize = 10;
            labelOut.resizeTextMaxSize = Mathf.Clamp(Mathf.RoundToInt(h * 0.44f), 13, 22);
            labelOut.horizontalOverflow = HorizontalWrapMode.Wrap;
            labelOut.verticalOverflow = VerticalWrapMode.Truncate;
            return btn;
        }

        private Slider MakeModernSlider(RectTransform parent, string name, float x, float y, float w, string label, float min, float max, float value, UnityEngine.Events.UnityAction<float> onChanged, out Text valueText)
        {
            return BuildSliderInternal(parent, name, x, y, w, label, min, max, value, onChanged, out valueText,
                labelH: 40f, hitH: 62f, sliderOffsetY: -46f, trackH: 18f, handleSize: 44f, labelFontSize: 24, valueFontSize: 25);
        }

        private Slider MakeCompactSlider(RectTransform parent, string name, float x, float y, float w, string label, float min, float max, float value, UnityEngine.Events.UnityAction<float> onChanged, out Text valueText)
        {
            return BuildSliderInternal(parent, name, x, y, w, label, min, max, value, onChanged, out valueText,
                labelH: 34f, hitH: 54f, sliderOffsetY: -38f, trackH: 16f, handleSize: 38f, labelFontSize: 21, valueFontSize: 22);
        }

        private Slider BuildSliderInternal(
            RectTransform parent,
            string name,
            float x,
            float y,
            float w,
            string label,
            float min,
            float max,
            float value,
            UnityEngine.Events.UnityAction<float> onChanged,
            out Text valueText,
            float labelH,
            float hitH,
            float sliderOffsetY,
            float trackH,
            float handleSize,
            int labelFontSize,
            int valueFontSize)
        {
            MakeText(parent, name + "_Lbl", x, y, w * 0.70f, labelH, label, labelFontSize, regularFont, ColTextPrimary, TextAnchor.MiddleLeft);
            valueText = MakeText(parent, name + "_Val", x + w - 140f, y, 140f, labelH, "", valueFontSize, boldFont, ColAccent, TextAnchor.MiddleRight);

            var sldGo = new GameObject(name + "_Slider");
            sldGo.transform.SetParent(parent, false);
            var srt = sldGo.AddComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 1f);
            srt.anchorMax = new Vector2(0f, 1f);
            srt.pivot = new Vector2(0f, 1f);
            srt.anchoredPosition = new Vector2(x, y + sliderOffsetY);
            srt.sizeDelta = new Vector2(w, hitH);

            var hitImg = sldGo.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0.004f);

            RectTransform track = MakeSlicedBox(srt, "Track", 0f, -(hitH - trackH) * 0.5f, w, trackH, UiSkinGenerator.CapsuleSprite, ColTrack);
            track.GetComponent<Image>().raycastTarget = false;

            var fillArea = new GameObject("FillArea");
            fillArea.transform.SetParent(track, false);
            var fart = fillArea.AddComponent<RectTransform>();
            fart.anchorMin = Vector2.zero;
            fart.anchorMax = Vector2.one;
            fart.offsetMin = Vector2.zero;
            fart.offsetMax = Vector2.zero;

            var fill = new GameObject("Fill");
            fill.transform.SetParent(fillArea.transform, false);
            var frt = fill.AddComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            var fillImg = fill.AddComponent<Image>();
            fillImg.sprite = UiSkinGenerator.CapsuleSprite;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = ColAccent;

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(srt, false);
            var hart = handleArea.AddComponent<RectTransform>();
            hart.anchorMin = Vector2.zero;
            hart.anchorMax = Vector2.one;
            float inset = handleSize * 0.40f;
            hart.offsetMin = new Vector2(inset, 0f);
            hart.offsetMax = new Vector2(-inset, 0f);

            var handle = new GameObject("Handle");
            handle.transform.SetParent(handleArea.transform, false);
            var hrt = handle.AddComponent<RectTransform>();
            hrt.sizeDelta = new Vector2(handleSize, handleSize);
            var hImg = handle.AddComponent<Image>();
            hImg.sprite = UiSkinGenerator.CircleKnobSprite;
            hImg.color = Color.white;

            var slider = sldGo.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = value;
            slider.fillRect = frt;
            slider.handleRect = hrt;
            slider.targetGraphic = hImg;
            slider.transition = Selectable.Transition.None;
            slider.onValueChanged.AddListener(onChanged);
            return slider;
        }
    }
}
