using System.Collections.Generic;
using System.Threading.Tasks;
using Meta.XR.MRUtilityKit;
using CineHDMI.Core;
using CineHDMI.UI;
using CineHDMI.Video;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace CineHDMI.Screen
{
    /// <summary>
    /// Manages display quality, OVROverlay vs 3D URP presentation, Passthrough dimming,
    /// MRUK WALL_FACE raycast snapping, grip-grabbing, resizing, locking, and pose persistence.
    /// </summary>
    public sealed class ScreenPlacement : MonoBehaviour
    {
        private const float WallRayMaxDistance = 12f;
        private const float DefaultSpawnDistance = 2.4f;

        [Header("Scene References")]
        [SerializeField] private Transform screenRoot;
        [SerializeField] private MeshRenderer screenRenderer;
        [SerializeField] private MeshRenderer bezelRenderer;
        [SerializeField] private CurvedScreenMesh curvedScreenMesh;
        [SerializeField] private BoxCollider screenCollider;
        [SerializeField] private OVROverlay screenOverlay;
        [SerializeField] private OVRPassthroughLayer passthroughLayer;
        [SerializeField] private GameObject wallSnapReticle;

        [Header("System References")]
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private UvcVideoBridge uvcBridge;
        [SerializeField] private MockVideoSource mockSource;
        [SerializeField] private PermissionCoordinator permissionCoordinator;
        [SerializeField] private XrUiPointer xrUiPointer;
        [SerializeField] private MRUK mruk;
        [SerializeField] private RoomAnchorRecalibrator recalibrator;
        [SerializeField] private MediaSourceManager mediaSourceManager;

        [Header("Display Quality")]
        [SerializeField] private float eyeBufferScale = 1.45f;

        private Material _screenMaterial;
        private Texture _lastOverlayTex;
        private bool _forceTestPattern;
        private bool _initializedPose;
        private bool _loadingMruk;

        // Wall snap aim state
        private bool _wallSnapModeActive;
        private bool _hasWallHit;
        private float _wallSnapArmTime;
        private RaycastHit _lastWallHit;
        private MRUKAnchor _lastWallHitAnchor;

        private string _transientNotice = string.Empty;
        private float _transientNoticeUntil;

        private bool _externalForce3DMesh;
        private float[] _availableRefreshRates;
        private readonly List<XRDisplaySubsystem> _xrDisplays = new List<XRDisplaySubsystem>();
        private float _appliedSrpFoveation = -1f;
        private bool _foveationAppliedToDisplay;
        private float _appliedRefreshRate = -1f;

        public event System.Action OnScreenTransformed;

        /// <summary>Phase 3 Occlusion sets this true to bypass OVROverlay so depth shaders run.</summary>
        public bool ExternalForce3DMesh
        {
            get => _externalForce3DMesh;
            set
            {
                if (_externalForce3DMesh == value) return;
                _externalForce3DMesh = value;
                UpdateAdaptivePerformanceSettings();
            }
        }

        public bool ForceTestPattern => _forceTestPattern;
        public bool IsShowingLiveHdmi { get; private set; }
        public Texture ActiveVideoTexture { get; private set; }
        public bool IsUsingHardwareOverlay { get; private set; }
        public float ActiveRefreshRate { get; private set; }
        public bool IsRoomLoaded { get; private set; }
        public int WallCount { get; private set; }
        public string MrukStatus { get; private set; } = "MRUK initializing...";
        public MRUKAnchor SnappedWallAnchor { get; private set; }
        public bool IsWallSnapModeActive => _wallSnapModeActive;
        public bool HasValidWallAimHit => _wallSnapModeActive && _hasWallHit;
        public bool IsGrabbing => false;
        public bool IsScreenLocked => settingsStore != null && settingsStore.Current.lockScreen;

        public string ActiveNotice => Time.unscaledTime < _transientNoticeUntil ? _transientNotice : string.Empty;
        public float ScreenWidthMeters => settingsStore != null ? settingsStore.Current.screenWidthMeters : 2.2f;
        public float ScreenHeightMeters => ScreenWidthMeters / CurvedScreenMesh.Aspect16x9;
        public Transform ScreenRoot => screenRoot;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (uvcBridge == null) uvcBridge = FindFirstObjectByType<UvcVideoBridge>();
            if (mockSource == null) mockSource = FindFirstObjectByType<MockVideoSource>();
            if (permissionCoordinator == null) permissionCoordinator = FindFirstObjectByType<PermissionCoordinator>();
            if (xrUiPointer == null) xrUiPointer = FindFirstObjectByType<XrUiPointer>();
            if (passthroughLayer == null) passthroughLayer = FindFirstObjectByType<OVRPassthroughLayer>();
            if (mruk == null) mruk = FindFirstObjectByType<MRUK>();
            if (recalibrator == null) recalibrator = FindFirstObjectByType<RoomAnchorRecalibrator>();
            if (mediaSourceManager == null) mediaSourceManager = FindFirstObjectByType<MediaSourceManager>();
            if (screenOverlay == null && screenRenderer != null) screenOverlay = screenRenderer.GetComponent<OVROverlay>();
            if (curvedScreenMesh == null && screenRenderer != null) curvedScreenMesh = screenRenderer.GetComponent<CurvedScreenMesh>();
            if (screenCollider == null && screenRenderer != null) screenCollider = screenRenderer.GetComponent<BoxCollider>();

            if (screenRenderer != null)
            {
                _screenMaterial = screenRenderer.material;
            }

            if (wallSnapReticle != null)
            {
                wallSnapReticle.SetActive(false);
            }

            ApplyDisplayQualitySettings();
            ConfigureOverlayDefaults();
            ApplySettingsVisuals();
        }

        private void OnEnable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged += OnSettingsChanged;
            if (permissionCoordinator != null) permissionCoordinator.OnPermissionsReady += OnPermissionsReady;
            if (recalibrator != null) recalibrator.OnRoomRecalibrated += OnRoomRecalibrated;
        }

        private void OnDisable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged -= OnSettingsChanged;
            if (permissionCoordinator != null) permissionCoordinator.OnPermissionsReady -= OnPermissionsReady;
            if (recalibrator != null) recalibrator.OnRoomRecalibrated -= OnRoomRecalibrated;
        }

        private void OnRoomRecalibrated()
        {
            if (settingsStore == null || screenRoot == null || recalibrator == null) return;
            AppSettings s = settingsStore.Current;
            if (!s.snappedToWall || !s.screenHasWallBinding) return;
            if (recalibrator.ResolveWallPose(
                s.screenWallAnchorUuid,
                s.screenLocalWallX,
                s.screenLocalWallY,
                s.wallStandOffMeters,
                s.SavedPosition,
                s.SavedRotation * Vector3.back,
                out Vector3 pos,
                out Vector3 normal))
            {
                screenRoot.position = pos;
                screenRoot.rotation = Quaternion.LookRotation(-normal, Vector3.up);
                s.SetSavedPose(pos, screenRoot.rotation, true);
                settingsStore.NotifyChanged(immediateSave: false);
                Debug.Log($"[ScreenPlacement] Recalibrated wall-snapped screen to {pos}");
            }
        }

        private void Start()
        {
            if (permissionCoordinator != null && permissionCoordinator.HasScenePermission)
            {
                _ = LoadMrukRoomAsync(requestCapture: false);
            }
            else
            {
                MrukStatus = "Waiting for Scene permission";
            }
        }

        private void OnPermissionsReady()
        {
            if (permissionCoordinator != null && permissionCoordinator.HasScenePermission)
            {
                if (!IsRoomLoaded && !_loadingMruk)
                {
                    _ = LoadMrukRoomAsync(requestCapture: false);
                }
            }
            else
            {
                MrukStatus = "Scene permission denied (grant in Settings)";
            }
        }

        private void OnSettingsChanged(AppSettings _)
        {
            ApplySettingsVisuals();
        }

        private float _appliedRenderScale = -1f;

        private void ApplyDisplayQualitySettings()
        {
            QualitySettings.globalTextureMipmapLimit = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;

            float targetScale = settingsStore != null ? settingsStore.Current.renderScale : eyeBufferScale;
            ApplyRenderScale(targetScale, forceLog: true);

            OVRManager.suggestedGpuPerfLevel = OVRManager.ProcessorPerformanceLevel.SustainedHigh;
            if (OVRManager.instance != null)
            {
                OVRManager.instance.sharpenType = OVRPlugin.LayerSharpenType.Quality;
            }
            OVRPlugin.SetEyeBufferSharpenType(OVRPlugin.LayerSharpenType.Quality);

            _availableRefreshRates = OVRPlugin.systemDisplayFrequenciesAvailable;
            UpdateAdaptivePerformanceSettings(forceLog: true);

            Debug.Log($"[ScreenPlacement] Display quality configured: urpRenderScale={targetScale:F2}, eyeTex={UnityEngine.XR.XRSettings.eyeTextureWidth}x{UnityEngine.XR.XRSettings.eyeTextureHeight}, targetHz={ActiveRefreshRate:F0}, sharpen=Quality, srpFov={Mathf.Max(0f, _appliedSrpFoveation):F2}, GPU=SustainedHigh");
        }

        private void UpdateAdaptivePerformanceSettings(bool forceLog = false)
        {
            AppSettings s = settingsStore != null ? settingsStore.Current : null;
            bool ambEnabled = s != null && s.ambilightEnabled;
            bool heavyCombo = _externalForce3DMesh && ambEnabled;
            float scale = s != null ? s.renderScale : eyeBufferScale;

            // F-017 Tier 1: Auto GPU Clocks vs SustainedHigh
            bool autoClocks = s == null || s.powerAutoGpuClocks;
            OVRManager.suggestedGpuPerfLevel = autoClocks
                ? OVRManager.ProcessorPerformanceLevel.PowerSavings
                : OVRManager.ProcessorPerformanceLevel.SustainedHigh;

            // F-017 Tier 1: Higher Peripheral Foveation toggle
            float targetSrpFov = 0.0f;
            if (s != null && s.powerHighFoveation)
            {
                targetSrpFov = heavyCombo ? 0.78f : 0.55f;
            }
            else if (heavyCombo && scale >= 1.70f)
            {
                targetSrpFov = 0.45f;
            }
            else if (ambEnabled && scale >= 1.50f)
            {
                targetSrpFov = 0.25f;
            }

            bool changed = false;
            bool pushedToDisplay = false;
            if (!_foveationAppliedToDisplay || Mathf.Abs(_appliedSrpFoveation - targetSrpFov) > 0.01f)
            {
                _xrDisplays.Clear();
                SubsystemManager.GetSubsystems(_xrDisplays);
                for (int i = 0; i < _xrDisplays.Count; i++)
                {
                    if (_xrDisplays[i] != null && _xrDisplays[i].running)
                    {
                        _xrDisplays[i].foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.None;
                        _xrDisplays[i].foveatedRenderingLevel = targetSrpFov;
                        pushedToDisplay = true;
                    }
                }

                if (pushedToDisplay)
                {
                    _appliedSrpFoveation = targetSrpFov;
                    _foveationAppliedToDisplay = true;
                    changed = true;
                }
            }
            else
            {
                pushedToDisplay = true;
            }

            // F-017 Tier 1: User-selectable Refresh Rate (72 / 90 / 120 Hz)
            float requestedHz = s != null ? s.powerRefreshRateHz : 90f;
            float targetHz = SelectNearestRefreshRate(requestedHz);
            if (Mathf.Abs(_appliedRefreshRate - targetHz) > 0.5f)
            {
                _appliedRefreshRate = targetHz;
                ActiveRefreshRate = targetHz;
                if (_availableRefreshRates != null && _availableRefreshRates.Length > 0)
                {
                    OVRPlugin.systemDisplayFrequency = targetHz;
                }
                changed = true;
            }

            // F-017 Tier 1: Lightweight Screen Shader toggle
            if (_screenMaterial != null)
            {
                if (s != null && s.powerLightweightShader)
                    _screenMaterial.EnableKeyword("LIGHTWEIGHT_SCREEN");
                else
                    _screenMaterial.DisableKeyword("LIGHTWEIGHT_SCREEN");
            }

            if (changed || forceLog)
            {
                Debug.Log($"[ScreenPlacement] Adaptive perf: srpFov={targetSrpFov:F2} (applied={pushedToDisplay}), targetHz={ActiveRefreshRate:F0}, autoGpu={autoClocks}, lightShader={s?.powerLightweightShader}");
            }
        }

        private float SelectNearestRefreshRate(float requestedHz)
        {
            float[] freqs = _availableRefreshRates;
            if (freqs == null || freqs.Length == 0)
            {
                return requestedHz;
            }

            float best = freqs[0];
            float bestDiff = Mathf.Abs(best - requestedHz);
            for (int i = 1; i < freqs.Length; i++)
            {
                float d = Mathf.Abs(freqs[i] - requestedHz);
                if (d < bestDiff)
                {
                    bestDiff = d;
                    best = freqs[i];
                }
            }
            return best;
        }

        private void ApplyRenderScale(float targetScale, bool forceLog = false)
        {
            targetScale = Mathf.Clamp(targetScale, 1.0f, 1.80f);
            if (!forceLog && Mathf.Abs(_appliedRenderScale - targetScale) <= 0.01f)
            {
                return;
            }
            _appliedRenderScale = targetScale;

            // Update URP Asset renderScale so URP never silently resets XRSystem back to 1.0x
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset gUrp)
            {
                gUrp.renderScale = targetScale;
            }
            if (QualitySettings.renderPipeline is UniversalRenderPipelineAsset qUrp)
            {
                qUrp.renderScale = targetScale;
            }
            UnityEngine.XR.XRSettings.eyeTextureResolutionScale = targetScale;

            if (!forceLog)
            {
                Debug.Log($"[ScreenPlacement] RenderScale updated: urpRenderScale={targetScale:F2}, eyeTex={UnityEngine.XR.XRSettings.eyeTextureWidth}x{UnityEngine.XR.XRSettings.eyeTextureHeight}");
            }
        }

        private void ConfigureOverlayDefaults()
        {
            if (screenOverlay == null) return;
            screenOverlay.currentOverlayType = OVROverlay.OverlayType.Overlay;
            screenOverlay.currentOverlayShape = OVROverlay.OverlayShape.Quad;
            screenOverlay.isDynamic = true;
            screenOverlay.useBicubicFiltering = true;
            screenOverlay.useExpensiveSharpen = true;
            screenOverlay.noDepthBufferTesting = true;
        }

        private void ApplySettingsVisuals()
        {
            if (settingsStore == null) return;
            AppSettings s = settingsStore.Current;

            if (curvedScreenMesh != null)
            {
                curvedScreenMesh.ApplyGeometry(s.screenWidthMeters, s.curvedScreen, s.curveRadiusMeters);
            }

            if (_screenMaterial != null)
            {
                _screenMaterial.SetFloat("_Sharpness", s.sharpness);
                _screenMaterial.SetFloat("_Brightness", s.screenBrightness);
                if (_screenMaterial.HasProperty("_CornerRadius"))
                    _screenMaterial.SetFloat("_CornerRadius", CurvedScreenMesh.CornerRadiusRatio);
                if (_screenMaterial.HasProperty("_ScreenAspect"))
                    _screenMaterial.SetFloat("_ScreenAspect", CurvedScreenMesh.Aspect16x9);
            }

            ApplyRenderScale(s.renderScale);
            UpdateAdaptivePerformanceSettings();
            ApplyPassthroughBrightness(s.passthroughBrightness);
        }

        public void ApplyPassthroughBrightness(float normalizedBrightness)
        {
            if (passthroughLayer == null) return;
            float clamped = Mathf.Clamp(normalizedBrightness, 0.1f, 1.0f);
            if (clamped >= 0.995f)
            {
                passthroughLayer.DisableColorMap();
            }
            else
            {
                passthroughLayer.SetBrightnessContrastSaturation(Mathf.Clamp(clamped - 1f, -0.95f, 0f), 0f, 0f);
            }
        }

        private void Update()
        {
            if (!_foveationAppliedToDisplay)
            {
                UpdateAdaptivePerformanceSettings();
            }

            if (!_initializedPose && Camera.main != null && Time.unscaledTime > 0.25f)
            {
                RestoreOrRecenterPose();
                _initializedPose = true;
            }

            HandleShortcutsAndPlacement();
            UpdateVideoPresentation();
        }

        private void RestoreOrRecenterPose()
        {
            if (settingsStore != null && settingsStore.Current.hasSavedPose && screenRoot != null)
            {
                Vector3 savedPos = settingsStore.Current.SavedPosition;
                if (Vector3.Distance(Camera.main.transform.position, savedPos) < 15f)
                {
                    screenRoot.position = savedPos;
                    screenRoot.rotation = settingsStore.Current.SavedRotation;
                    ApplySettingsVisuals();
                    return;
                }
            }
            RecenterInFrontOfUser(savePose: false);
        }

        private void UpdateVideoPresentation()
        {
            AppSettings s = settingsStore != null ? settingsStore.Current : null;
            int sourceMode = s != null ? s.activeMediaSource : 0;
            bool usingExternalSource = mediaSourceManager != null && sourceMode != 0;

            Texture activeTex = null;
            bool isPackedYuy2 = false;
            int packedFmt = 0;

            if (usingExternalSource)
            {
                activeTex = mediaSourceManager.ActiveTexture;
                IsShowingLiveHdmi = false;
            }
            else
            {
                uvcBridge?.Tick();
                bool useLive = !_forceTestPattern && uvcBridge != null && uvcBridge.IsLiveSignal;
                IsShowingLiveHdmi = useLive;
                if (useLive)
                {
                    activeTex = uvcBridge.CurrentTexture;
                    isPackedYuy2 = uvcBridge.IsPackedYuy2;
                    packedFmt = uvcBridge.PackedPixelFormat;
                }
                else
                {
                    mockSource?.Tick();
                    activeTex = mockSource != null ? mockSource.CurrentTexture : null;
                }
            }
            ActiveVideoTexture = activeTex;

            // F-017: Always-on GPU YUY2->RGB runs in the 3D URP screen shader (half bandwidth, zero CPU libyuv).
            bool overlayAllowed = s != null && s.useHardwareOverlay && !s.curvedScreen && !ExternalForce3DMesh && !isPackedYuy2;
            bool overlayActive = overlayAllowed && screenOverlay != null && activeTex != null;
            IsUsingHardwareOverlay = overlayActive;

            bool flipY = s != null && s.userFlipY;

            if (screenOverlay != null)
            {
                screenOverlay.enabled = overlayActive;
                if (overlayActive)
                {
                    screenOverlay.overrideTextureRectMatrix = flipY;
                    screenOverlay.invertTextureRects = flipY;
                    if (_lastOverlayTex != activeTex)
                    {
                        screenOverlay.textures = new Texture[] { activeTex, null };
                        _lastOverlayTex = activeTex;
                    }
                }
            }

            if (screenRenderer != null)
            {
                screenRenderer.enabled = !overlayActive;
            }

            if (!overlayActive && _screenMaterial != null && activeTex != null)
            {
                _screenMaterial.mainTexture = activeTex;
                _screenMaterial.SetFloat("_FlipY", flipY ? 1f : 0f);
                if (isPackedYuy2)
                {
                    _screenMaterial.EnableKeyword("UVC_YUY2_PACKED");
                    _screenMaterial.SetFloat("_UvcYuy2SwapUV", packedFmt == 2 ? 1f : 0f);
                }
                else
                {
                    _screenMaterial.DisableKeyword("UVC_YUY2_PACKED");
                    _screenMaterial.SetFloat("_UvcYuy2SwapUV", 0f);
                }
            }
        }

        private void HandleShortcutsAndPlacement()
        {
            bool panelBlocking = xrUiPointer != null && xrUiPointer.IsUiBlocking;

            if (!_wallSnapModeActive)
            {
                if (wallSnapReticle != null && wallSnapReticle.activeSelf)
                {
                    wallSnapReticle.SetActive(false);
                }
                return;
            }

            // While wall-snap aim mode is active: [B] cancels, [A] (controller) or Pinch/Trigger confirms
            if (OVRInput.GetDown(OVRInput.RawButton.B))
            {
                CancelWallSnapMode();
                ShowNotice("Wall snap canceled");
                return;
            }

            UpdateWallSnapAim();

            bool isHand = xrUiPointer != null && xrUiPointer.ActiveIsHand;
            if (!panelBlocking && Time.unscaledTime >= _wallSnapArmTime && !isHand && OVRInput.GetDown(OVRInput.RawButton.A))
            {
                if (_hasWallHit) ConfirmWallSnap();
                else ShowNotice("Point at a scanned wall first");
            }
        }

        private void UpdateWallSnapAim()
        {
            _hasWallHit = false;
            _lastWallHitAnchor = null;

            MRUKRoom room = mruk != null ? mruk.GetCurrentRoom() : null;
            if (room == null)
            {
                if (wallSnapReticle != null) wallSnapReticle.SetActive(false);
                return;
            }

            Ray ray;
            if (xrUiPointer != null && xrUiPointer.TryGetActiveRay(out Ray ptrRay, out _))
            {
                ray = ptrRay;
            }
            else if (Camera.main != null)
            {
                ray = new Ray(Camera.main.transform.position, Camera.main.transform.forward);
            }
            else
            {
                return;
            }

            var filter = new LabelFilter(MRUKAnchor.SceneLabels.WALL_FACE | MRUKAnchor.SceneLabels.INNER_WALL_FACE);
            if (room.Raycast(ray, WallRayMaxDistance, filter, out RaycastHit hit, out MRUKAnchor anchor))
            {
                _hasWallHit = true;
                _lastWallHit = hit;
                _lastWallHitAnchor = anchor;

                if (wallSnapReticle != null)
                {
                    wallSnapReticle.SetActive(true);
                    Vector3 flatNormal = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                    if (flatNormal.sqrMagnitude < 0.001f) flatNormal = hit.normal;
                    flatNormal.Normalize();

                    wallSnapReticle.transform.position = hit.point + hit.normal * 0.012f;
                    wallSnapReticle.transform.rotation = Quaternion.LookRotation(-flatNormal, Vector3.up);
                }

                // Confirm snap with Trigger / Pinch when not hovering UI and after arming delay
                bool hoveringPanel = xrUiPointer != null && xrUiPointer.IsUiBlocking;
                if (!hoveringPanel && Time.unscaledTime >= _wallSnapArmTime && xrUiPointer != null && xrUiPointer.GetSelectDown())
                {
                    ConfirmWallSnap();
                }
            }
            else if (wallSnapReticle != null)
            {
                wallSnapReticle.SetActive(false);
            }
        }

        private void ConfirmWallSnap()
        {
            if (!_hasWallHit || screenRoot == null || settingsStore == null) return;

            AppSettings s = settingsStore.Current;
            Vector3 flatNormal = Vector3.ProjectOnPlane(_lastWallHit.normal, Vector3.up);
            if (flatNormal.sqrMagnitude < 0.001f) flatNormal = _lastWallHit.normal;
            flatNormal.Normalize();

            // Screen front faces -Z, so +Z points INTO the wall (-flatNormal)
            Vector3 intoWall = -flatNormal;
            screenRoot.rotation = Quaternion.LookRotation(intoWall, Vector3.up);
            screenRoot.position = _lastWallHit.point + flatNormal * s.wallStandOffMeters;

            SnappedWallAnchor = _lastWallHitAnchor;
            if (recalibrator != null && recalibrator.BindToWall(screenRoot.position, flatNormal, out string uuid, out float lx, out float ly))
            {
                s.screenWallAnchorUuid = uuid;
                s.screenLocalWallX = lx;
                s.screenLocalWallY = ly;
                s.screenHasWallBinding = true;
            }
            s.SetSavedPose(screenRoot.position, screenRoot.rotation, true);
            settingsStore.NotifyChanged(immediateSave: true);

            CancelWallSnapMode();
            OnScreenTransformed?.Invoke();
            ShowNotice("Snapped to wall");
            Debug.Log($"[ScreenPlacement] Snapped screen to wall anchor={(_lastWallHitAnchor != null ? _lastWallHitAnchor.Label.ToString() : "null")} pos={screenRoot.position}");
        }

        public void StartWallSnapMode()
        {
            if (settingsStore != null && settingsStore.Current.lockScreen)
            {
                ShowNotice("Unlock screen first");
                return;
            }
            if (!IsRoomLoaded)
            {
                if (!_loadingMruk)
                {
                    _ = LoadMrukRoomAsync(requestCapture: false);
                }
                ShowNotice("No Space Setup scan found — tap Scan Room");
                return;
            }

            _wallSnapModeActive = true;
            _hasWallHit = false;
            _wallSnapArmTime = Time.unscaledTime + 0.25f;
            ShowNotice("Aim at a wall & Pinch (or [A] Confirm · [B] Cancel)");
        }

        public void CancelWallSnapMode()
        {
            _wallSnapModeActive = false;
            _hasWallHit = false;
            if (wallSnapReticle != null)
            {
                wallSnapReticle.SetActive(false);
            }
        }

        public void RequestRoomScan()
        {
            if (!_loadingMruk)
            {
                _ = LoadMrukRoomAsync(requestCapture: true);
            }
        }

        public void RecenterInFrontOfUser(bool savePose = true)
        {
            if (screenRoot == null || Camera.main == null) return;
            Transform cam = Camera.main.transform;
            Vector3 flatForward = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;
            flatForward.Normalize();

            screenRoot.position = cam.position + flatForward * DefaultSpawnDistance;
            screenRoot.rotation = Quaternion.LookRotation(flatForward, Vector3.up);
            SnappedWallAnchor = null;

            if (savePose && settingsStore != null)
            {
                settingsStore.Current.SetSavedPose(screenRoot.position, screenRoot.rotation, false);
                settingsStore.NotifyChanged(immediateSave: true);
            }
        }

        public void ToggleForceTestPattern()
        {
            _forceTestPattern = !_forceTestPattern;
        }

        public void InvalidateOverlayTexture()
        {
            _lastOverlayTex = null;
        }

        public void SetScreenSizeFromDock(float widthMeters, bool commitSave)
        {
            if (settingsStore == null) return;
            AppSettings s = settingsStore.Current;
            s.screenWidthMeters = Mathf.Clamp(widthMeters, 0.8f, 5.0f);
            settingsStore.NotifyChanged(immediateSave: commitSave);
            if (commitSave) OnScreenTransformed?.Invoke();
        }

        public void SetScreenPoseFromDock(Vector3 worldPos, Quaternion worldRot, bool commitSave)
        {
            if (screenRoot == null || settingsStore == null) return;
            screenRoot.position = worldPos;
            screenRoot.rotation = worldRot;
            SnappedWallAnchor = null;
            settingsStore.Current.screenHasWallBinding = false;
            settingsStore.Current.SetSavedPose(worldPos, worldRot, false);
            if (commitSave)
            {
                settingsStore.NotifyChanged(immediateSave: true);
                OnScreenTransformed?.Invoke();
            }
        }

        public void ShowDockNotice(string text)
        {
            ShowNotice(text);
        }

        private void ShowNotice(string text, float durationSeconds = 3.5f)
        {
            _transientNotice = text;
            _transientNoticeUntil = Time.unscaledTime + durationSeconds;
        }

        private async Task LoadMrukRoomAsync(bool requestCapture)
        {
            if (mruk == null)
            {
                MrukStatus = "MRUK component missing";
                return;
            }

            _loadingMruk = true;
            MrukStatus = requestCapture ? "Opening Space Setup..." : "Loading room scan...";

            try
            {
                MRUK.LoadDeviceResult result = await mruk.LoadSceneFromDevice(requestCapture, true);
                MRUKRoom room = mruk.GetCurrentRoom();
                if (result == MRUK.LoadDeviceResult.Success && room != null)
                {
                    int walls = 0;
                    foreach (var anchor in room.Anchors)
                    {
                        if (anchor != null &&
                            (anchor.Label == MRUKAnchor.SceneLabels.WALL_FACE ||
                             anchor.Label == MRUKAnchor.SceneLabels.INNER_WALL_FACE))
                        {
                            walls++;
                        }
                    }
                    IsRoomLoaded = true;
                    WallCount = walls;
                    MrukStatus = $"Room: {walls} wall{(walls == 1 ? "" : "s")}";
                    Debug.Log($"[MRUK] Loaded room successfully ({walls} walls)");
                }
                else
                {
                    IsRoomLoaded = false;
                    WallCount = 0;
                    MrukStatus = "No Room Scan — tap Scan Room";
                    Debug.LogWarning($"[MRUK] LoadSceneFromDevice returned {result}");
                }
            }
            catch (System.Exception e)
            {
                IsRoomLoaded = false;
                WallCount = 0;
                MrukStatus = "MRUK load error";
                Debug.LogWarning($"[MRUK] LoadSceneFromDevice exception: {e.Message}");
            }
            finally
            {
                _loadingMruk = false;
            }
        }
    }
}
