using System.Collections.Generic;
using CineHDMI.Ambilight;
using CineHDMI.Frames;
using CineHDMI.Screen;
using CineHDMI.Video;
using CineHDMI.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    /// <summary>
    /// Lightweight world-space raycaster and sleek gradient laser + ring cursor visualizer
    /// for Meta Quest Touch controllers and OVRHand tracking. Hidden during gameplay.
    /// </summary>
    public sealed class XrUiPointer : MonoBehaviour
    {
        private const float MaxRayLength = 10f;

        [SerializeField] private Transform trackingSpace;
        [SerializeField] private Transform rightControllerAnchor;
        [SerializeField] private Transform leftControllerAnchor;
        [SerializeField] private OVRHand rightHand;
        [SerializeField] private OVRHand leftHand;
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private RectTransform panelRect;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private ScreenBubbleDock bubbleDock;
        [SerializeField] private RoomLightManager roomLightManager;
        [SerializeField] private PictureFrameManager pictureFrameManager;
        [SerializeField] private RoomWidgetManager roomWidgetManager;
        [SerializeField] private ContextualWidgetOverlay contextualOverlay;
        [SerializeField] private FloatingOrbBar menuOrbBar;
        [SerializeField] private MediaSourceManager mediaSourceManager;
        [SerializeField] private OnboardingController onboardingController;

        private readonly List<Selectable> _interactables = new List<Selectable>(40);
        private readonly Dictionary<Graphic, Color> _baseColors = new Dictionary<Graphic, Color>(40);

        private LineRenderer _laser;
        private Transform _cursorRing;
        private Selectable _hovered;
        private Slider _draggingSlider;
        private bool _lastRightPinch;
        private bool _lastLeftPinch;
        private bool _lastRightTrigger;
        private bool _lastLeftTrigger;
        private bool _selectDownThisFrame;
        private bool _selectHeldThisFrame;
        private bool _activeIsHand;
        private bool _hasActiveRay;
        private Ray _activeRay;

        // Grab-and-move Settings Panel state
        private bool _isDraggingPanel;
        private float _panelDragDist;
        private Vector3 _panelGrabOffset;
        private Image _moveHandleImg;
        private Color _moveHandleBaseColor = new Color(0.96f, 0.97f, 1.0f, 0.62f);

        public void SetMenuOrbBar(FloatingOrbBar orbBar) => menuOrbBar = orbBar;

        public void SetPanelMoveHandle(Image handleImg)
        {
            // Legacy bottom drag handle removed in v3.0.0 (F-006 uses Menu FloatingOrbBar)
            _moveHandleImg = handleImg;
            if (_moveHandleImg != null) _moveHandleImg.gameObject.SetActive(false);
        }

        public bool IsPointerOverPanel { get; private set; }
        public bool IsPointerOverBubble { get; private set; }
        public bool IsPointerOverLamp { get; private set; }
        public bool IsPointerOverFrame { get; private set; }
        public bool IsPointerOverWidget { get; private set; }
        public bool IsUiBlocking => IsPointerOverPanel || IsPointerOverBubble || IsPointerOverLamp || IsPointerOverFrame || IsPointerOverWidget;
        public bool ActiveIsHand => _activeIsHand;
        public bool HandPointerEnabled { get; private set; } = true;
        public OVRHand LeftHand => leftHand;
        public OVRHand RightHand => rightHand;

        private void Awake()
        {
            if (trackingSpace == null)
            {
                var rig = FindFirstObjectByType<OVRCameraRig>();
                if (rig != null) trackingSpace = rig.trackingSpace;
            }
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (bubbleDock == null) bubbleDock = FindFirstObjectByType<ScreenBubbleDock>();
            if (roomLightManager == null) roomLightManager = FindFirstObjectByType<RoomLightManager>();
            if (pictureFrameManager == null) pictureFrameManager = FindFirstObjectByType<PictureFrameManager>();
            if (roomWidgetManager == null) roomWidgetManager = FindFirstObjectByType<RoomWidgetManager>();
            if (contextualOverlay == null) contextualOverlay = FindFirstObjectByType<ContextualWidgetOverlay>();
            if (mediaSourceManager == null) mediaSourceManager = FindFirstObjectByType<MediaSourceManager>();
            if (onboardingController == null) onboardingController = FindFirstObjectByType<OnboardingController>();
            EnsurePointerPoseParent(rightHand);
            EnsurePointerPoseParent(leftHand);
            CreateVisuals();
            RefreshInteractables();
        }

        public void SetHandPointerEnabled(bool enabled)
        {
            if (HandPointerEnabled == enabled) return;
            HandPointerEnabled = enabled;
            if (!enabled)
            {
                ClearHover();
                _draggingSlider = null;
            }
        }

        private void EnsurePointerPoseParent(OVRHand hand)
        {
            if (trackingSpace != null && hand != null && hand.PointerPose != null && hand.PointerPose.parent != trackingSpace)
            {
                hand.PointerPose.SetParent(trackingSpace, false);
            }
        }

        private void CreateVisuals()
        {
            var beamShader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var beamMat = new Material(beamShader);
            beamMat.color = Color.white;

            var laserGo = new GameObject("XrUiLaser");
            laserGo.transform.SetParent(transform, false);
            _laser = laserGo.AddComponent<LineRenderer>();
            _laser.positionCount = 2;
            _laser.startWidth = 0.0022f;
            _laser.endWidth = 0.0012f;
            _laser.useWorldSpace = true;
            _laser.material = beamMat;
            _laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _laser.receiveShadows = false;
            _laser.numCapVertices = 2;

            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.15f, 0.78f, 0.96f), 0f),
                    new GradientColorKey(new Color(0.88f, 0.97f, 1.0f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.18f, 0f),
                    new GradientAlphaKey(0.88f, 0.75f),
                    new GradientAlphaKey(0.95f, 1f)
                });
            _laser.colorGradient = grad;
            _laser.enabled = false;

            // Flat glowing ring cursor quad aligned to panel surface
            var cursorGo = new GameObject("XrUiCursorRing");
            cursorGo.transform.SetParent(transform, false);
            var sr = cursorGo.AddComponent<SpriteRenderer>();
            sr.sprite = UiSkinGenerator.RingCursorSprite;
            sr.color = new Color(0.32f, 0.92f, 1.0f, 0.95f);
            sr.sortingOrder = 100;
            cursorGo.transform.localScale = Vector3.one * 0.028f;
            _cursorRing = cursorGo.transform;
            _cursorRing.gameObject.SetActive(false);
        }

        public void RefreshInteractables()
        {
            _interactables.Clear();
            _baseColors.Clear();
            _hovered = null;
            _draggingSlider = null;

            if (targetCanvas == null) return;
            targetCanvas.GetComponentsInChildren(true, _interactables);
            foreach (var sel in _interactables)
            {
                if (sel != null && sel.targetGraphic != null && !_baseColors.ContainsKey(sel.targetGraphic))
                {
                    _baseColors[sel.targetGraphic] = sel.targetGraphic.color;
                }
            }
        }

        public void CacheBaseColor(Selectable sel)
        {
            if (sel != null && sel.targetGraphic != null)
            {
                _baseColors[sel.targetGraphic] = sel.targetGraphic.color;
            }
        }

        public bool TryGetActiveRay(out Ray ray, out bool isHand)
        {
            ray = _activeRay;
            isHand = _activeIsHand;
            return _hasActiveRay;
        }

        public bool TryGetControllerRay(bool right, out Ray ray)
        {
            Transform anchor = right ? rightControllerAnchor : leftControllerAnchor;
            if (anchor != null)
            {
                ray = new Ray(anchor.position, anchor.forward);
                return true;
            }
            ray = default;
            return false;
        }

        public bool GetSelectDown() => _selectDownThisFrame;
        public bool GetSelectHeld() => _selectHeldThisFrame;

        private void Update()
        {
            bool panelOpen = targetCanvas != null && targetCanvas.gameObject.activeInHierarchy && panelRect != null;
            bool wallAim = screenPlacement != null && screenPlacement.IsWallSnapModeActive;
            bool lampAim = roomLightManager != null && roomLightManager.IsInteracting;
            bool frameAim = pictureFrameManager != null && pictureFrameManager.IsPlacingFrame;
            bool widgetAim = roomWidgetManager != null && roomWidgetManager.IsPlacingWidget;
            bool browserActive = mediaSourceManager != null && mediaSourceManager.ActiveKind == MediaSourceKind.Browser;
            bool onboardActive = onboardingController != null && onboardingController.IsActive;
            bool allowHandRay = HandPointerEnabled || panelOpen || wallAim || lampAim || frameAim || widgetAim || browserActive || onboardActive;
            UpdateActiveRayAndSelect(allowHandRay);

            IsPointerOverPanel = false;
            Vector3 hitPoint = Vector3.zero;
            bool hasHit = false;

            // F-009: Interactive Onboarding Card pointer interaction
            bool onboardHit = false;
            Vector3 onboardHitPt = Vector3.zero;
            if (onboardActive && onboardingController != null)
            {
                onboardingController.ProcessPointer(_activeRay, _hasActiveRay, _selectDownThisFrame, out onboardHit, out onboardHitPt);
                if (onboardHit)
                {
                    IsPointerOverPanel = true;
                    hitPoint = onboardHitPt;
                    hasHit = true;
                }
            }

            if (!panelOpen)
            {
                _isDraggingPanel = false;
                if (_moveHandleImg != null) _moveHandleImg.color = _moveHandleBaseColor;
            }

            if (_isDraggingPanel && panelOpen && _hasActiveRay)
            {
                if (!_selectHeldThisFrame)
                {
                    _isDraggingPanel = false;
                    if (_moveHandleImg != null) _moveHandleImg.color = _moveHandleBaseColor;
                }
                else
                {
                    IsPointerOverPanel = true;
                    hasHit = true;
                    Vector3 desiredPos = _activeRay.GetPoint(_panelDragDist) + _panelGrabOffset;
                    Camera cam = Camera.main;
                    Transform ct = targetCanvas.transform;
                    if (cam != null)
                    {
                        Vector3 fromCam = desiredPos - cam.transform.position;
                        float dist = Mathf.Clamp(fromCam.magnitude, 0.45f, 2.60f);
                        desiredPos = cam.transform.position + fromCam.normalized * dist;
                        Vector3 flatFwd = Vector3.ProjectOnPlane(desiredPos - cam.transform.position, Vector3.up);
                        if (flatFwd.sqrMagnitude > 0.001f)
                        {
                            ct.rotation = Quaternion.Slerp(ct.rotation, Quaternion.LookRotation(flatFwd.normalized, Vector3.up), 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
                        }
                    }
                    ct.position = Vector3.Lerp(ct.position, desiredPos, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
                    hitPoint = _activeRay.GetPoint(_panelDragDist);
                }
            }
            else if (panelOpen && !onboardHit && _hasActiveRay)
            {
                Plane plane = new Plane(-panelRect.forward, panelRect.position);
                if (plane.Raycast(_activeRay, out float enter) && enter > 0.05f && enter < MaxRayLength)
                {
                    Vector3 worldHit = _activeRay.GetPoint(enter);
                    Vector3 localHit = panelRect.InverseTransformPoint(worldHit);

                    Rect pr = panelRect.rect;
                    if (pr.Contains(new Vector2(localHit.x, localHit.y)) || _draggingSlider != null)
                    {
                        IsPointerOverPanel = true;
                        hitPoint = worldHit;
                        hasHit = true;
                        UpdatePanelInteraction(worldHit);
                    }
                    else
                    {
                        ClearHover();
                    }
                }
                else
                {
                    ClearHover();
                    if (_moveHandleImg != null) _moveHandleImg.color = _moveHandleBaseColor;
                }
            }
            else
            {
                ClearHover();
                _draggingSlider = null;
                if (_moveHandleImg != null) _moveHandleImg.color = _moveHandleBaseColor;
            }

            if (!_selectHeldThisFrame)
            {
                _draggingSlider = null;
            }

            // F-006: Menu FloatingOrbBar (Resize, Move, red-hover Close X)
            bool menuOrbHit = false;
            Vector3 menuOrbPt = Vector3.zero;
            if (panelOpen && menuOrbBar != null)
            {
                menuOrbBar.ProcessPointer(_activeRay, _hasActiveRay, _activeRay.origin, _selectDownThisFrame, _selectHeldThisFrame, false, out menuOrbHit, out menuOrbPt);
                if (menuOrbHit) IsPointerOverPanel = true;
            }

            // F-015: Selection-only ContextualWidgetOverlay orbs
            bool ctxOrbHit = false;
            Vector3 ctxOrbPt = Vector3.zero;
            if (contextualOverlay != null)
            {
                contextualOverlay.ProcessPointer(_activeRay, _hasActiveRay, _activeRay.origin, _selectDownThisFrame, _selectHeldThisFrame, IsPointerOverPanel || menuOrbHit, out ctxOrbHit, out ctxOrbPt);
            }

            bool bubbleHit = false;
            bool nearDock = false;
            Vector3 bubbleHitPoint = Vector3.zero;
            if (bubbleDock != null)
            {
                bubbleDock.ProcessPointer(
                    _activeRay,
                    _hasActiveRay,
                    _activeRay.origin,
                    _selectDownThisFrame,
                    _selectHeldThisFrame,
                    IsPointerOverPanel || menuOrbHit || ctxOrbHit,
                    out bubbleHit,
                    out nearDock,
                    out bubbleHitPoint);
            }
            IsPointerOverBubble = bubbleHit || ctxOrbHit;

            bool lampHit = false;
            Vector3 lampHitPoint = Vector3.zero;
            if (roomLightManager != null)
            {
                roomLightManager.ProcessPointer(
                    _activeRay,
                    _hasActiveRay,
                    _selectDownThisFrame,
                    IsPointerOverPanel || menuOrbHit || ctxOrbHit || bubbleHit || wallAim,
                    panelOpen,
                    out lampHit,
                    out lampHitPoint);
            }
            IsPointerOverLamp = lampHit;

            bool frameHit = false;
            Vector3 frameHitPoint = Vector3.zero;
            if (pictureFrameManager != null)
            {
                pictureFrameManager.ProcessPointer(
                    _activeRay,
                    _hasActiveRay,
                    _selectDownThisFrame,
                    IsPointerOverPanel || menuOrbHit || ctxOrbHit || bubbleHit || wallAim || lampAim || lampHit,
                    panelOpen,
                    out frameHit,
                    out frameHitPoint);
            }
            IsPointerOverFrame = frameHit;

            bool widgetHit = false;
            Vector3 widgetHitPoint = Vector3.zero;
            if (roomWidgetManager != null)
            {
                roomWidgetManager.ProcessPointer(
                    _activeRay,
                    _hasActiveRay,
                    _selectDownThisFrame,
                    IsPointerOverPanel || menuOrbHit || ctxOrbHit || bubbleHit || wallAim || lampAim || lampHit || frameHit,
                    out widgetHit,
                    out widgetHitPoint);
            }
            IsPointerOverWidget = widgetHit;

            // F-002: WebBrowser screen click & thumbstick scroll forwarding
            if (browserActive && _hasActiveRay && !IsUiBlocking && !wallAim && !lampAim && !frameAim && !widgetAim)
            {
                if (roomLightManager != null && roomLightManager.TryRaycastScreenUV(_activeRay, out Vector2 webUv, out Vector3 webPt))
                {
                    hitPoint = webPt;
                    hasHit = true;
                    if (_selectDownThisFrame)
                        mediaSourceManager.BrowserSource?.HandleScreenClick(webUv);
                }
                Vector2 stick = OVRInput.Get(OVRInput.RawAxis2D.RThumbstick);
                if (Mathf.Abs(stick.y) > 0.25f)
                {
                    mediaSourceManager.BrowserSource?.ScrollPage(Mathf.RoundToInt(-stick.y * 55f));
                }
            }

            bool showBeam = _hasActiveRay && (panelOpen || onboardActive || wallAim || lampAim || frameAim || widgetAim || menuOrbHit || ctxOrbHit || bubbleHit || nearDock || lampHit || frameHit || widgetHit || (browserActive && hasHit));
            if (_laser != null)
            {
                _laser.enabled = showBeam;
                if (showBeam)
                {
                    Vector3 beamEnd;
                    if (onboardHit) beamEnd = onboardHitPt;
                    else if (menuOrbHit) beamEnd = menuOrbPt;
                    else if (ctxOrbHit) beamEnd = ctxOrbPt;
                    else if (widgetHit) beamEnd = widgetHitPoint;
                    else if (frameHit) beamEnd = frameHitPoint;
                    else if (lampHit) beamEnd = lampHitPoint;
                    else if (bubbleHit) beamEnd = bubbleHitPoint;
                    else if (hasHit) beamEnd = hitPoint;
                    else beamEnd = _activeRay.GetPoint((wallAim || lampAim || frameAim || widgetAim) ? 5.0f : 1.5f);
                    _laser.SetPosition(0, _activeRay.origin);
                    _laser.SetPosition(1, beamEnd);
                }
            }

            if (_cursorRing != null)
            {
                bool showDot = hasHit && panelOpen && !bubbleHit;
                _cursorRing.gameObject.SetActive(showDot);
                if (showDot)
                {
                    _cursorRing.position = hitPoint - panelRect.forward * 0.0035f;
                    _cursorRing.rotation = panelRect.rotation;
                    float targetScale = _selectHeldThisFrame ? 0.022f : (_hovered != null ? 0.032f : 0.026f);
                    _cursorRing.localScale = Vector3.one * targetScale;
                }
            }
        }

        private void UpdateActiveRayAndSelect(bool allowHandRay)
        {
            _hasActiveRay = false;
            _activeIsHand = false;
            _selectDownThisFrame = false;
            _selectHeldThisFrame = false;

            OVRInput.Controller active = OVRInput.GetActiveController();
            bool rCtrl = (active & OVRInput.Controller.RTouch) != 0 ||
                         active == OVRInput.Controller.Touch ||
                         OVRInput.GetActiveControllerForHand(OVRInput.Handedness.RightHanded) == OVRInput.Controller.RTouch;
            bool lCtrl = (active & OVRInput.Controller.LTouch) != 0 ||
                         OVRInput.GetActiveControllerForHand(OVRInput.Handedness.LeftHanded) == OVRInput.Controller.LTouch;
            bool rCtrlInHand = OVRInput.GetControllerIsInHandState(OVRInput.Hand.HandRight) != OVRInput.ControllerInHandState.ControllerNotInHand;
            bool lCtrlInHand = OVRInput.GetControllerIsInHandState(OVRInput.Hand.HandLeft) != OVRInput.ControllerInHandState.ControllerNotInHand;

            // Use RawButton + RawAxis1D so triggers work identically whether 1 or 2 controllers are active
            bool rTrigNow = OVRInput.Get(OVRInput.RawButton.RIndexTrigger) || OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger) > 0.65f;
            bool lTrigNow = OVRInput.Get(OVRInput.RawButton.LIndexTrigger) || OVRInput.Get(OVRInput.RawAxis1D.LIndexTrigger) > 0.65f;
            bool rTrigDown = OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger) || (rTrigNow && !_lastRightTrigger);
            bool lTrigDown = OVRInput.GetDown(OVRInput.RawButton.LIndexTrigger) || (lTrigNow && !_lastLeftTrigger);
            _lastRightTrigger = rTrigNow;
            _lastLeftTrigger = lTrigNow;

            bool rPinchNow = rightHand != null && rightHand.IsTracked && !rightHand.IsSystemGestureInProgress &&
                             rightHand.GetFingerIsPinching(OVRHand.HandFinger.Index);
            bool lPinchNow = leftHand != null && leftHand.IsTracked && !leftHand.IsSystemGestureInProgress &&
                             leftHand.GetFingerIsPinching(OVRHand.HandFinger.Index);

            bool rPinchDown = rPinchNow && !_lastRightPinch;
            bool lPinchDown = lPinchNow && !_lastLeftPinch;
            _lastRightPinch = rPinchNow;
            _lastLeftPinch = lPinchNow;

            if (rCtrl && rCtrlInHand && rightControllerAnchor != null)
            {
                _activeRay = new Ray(rightControllerAnchor.position, rightControllerAnchor.forward);
                _hasActiveRay = true;
                _selectDownThisFrame = rTrigDown;
                _selectHeldThisFrame = rTrigNow;
            }
            else if (lCtrl && lCtrlInHand && leftControllerAnchor != null)
            {
                _activeRay = new Ray(leftControllerAnchor.position, leftControllerAnchor.forward);
                _hasActiveRay = true;
                _selectDownThisFrame = lTrigDown;
                _selectHeldThisFrame = lTrigNow;
            }
            else if (allowHandRay && rightHand != null && rightHand.IsTracked && rightHand.IsPointerPoseValid && rightHand.PointerPose != null)
            {
                EnsurePointerPoseParent(rightHand);
                _activeRay = new Ray(rightHand.PointerPose.position, rightHand.PointerPose.forward);
                _hasActiveRay = true;
                _activeIsHand = true;
                _selectDownThisFrame = rPinchDown;
                _selectHeldThisFrame = rPinchNow;
            }
            else if (allowHandRay && leftHand != null && leftHand.IsTracked && leftHand.IsPointerPoseValid && leftHand.PointerPose != null)
            {
                EnsurePointerPoseParent(leftHand);
                _activeRay = new Ray(leftHand.PointerPose.position, leftHand.PointerPose.forward);
                _hasActiveRay = true;
                _activeIsHand = true;
                _selectDownThisFrame = lPinchDown;
                _selectHeldThisFrame = lPinchNow;
            }
        }

        private void UpdatePanelInteraction(Vector3 worldHit)
        {
            if (_draggingSlider != null && _selectHeldThisFrame)
            {
                ApplySliderDrag(_draggingSlider, worldHit);
                return;
            }

            Selectable best = null;
            for (int i = _interactables.Count - 1; i >= 0; i--)
            {
                Selectable sel = _interactables[i];
                if (sel == null || !sel.gameObject.activeInHierarchy || !sel.interactable) continue;
                RectTransform rt = sel.transform as RectTransform;
                if (rt == null) continue;
                Vector3 local = rt.InverseTransformPoint(worldHit);
                if (rt.rect.Contains(new Vector2(local.x, local.y)))
                {
                    best = sel;
                    break;
                }
            }

            if (best != _hovered)
            {
                ClearHover();
                _hovered = best;
                if (_hovered != null && _hovered.targetGraphic != null)
                {
                    Color baseCol = _baseColors.TryGetValue(_hovered.targetGraphic, out Color c)
                        ? c
                        : _hovered.targetGraphic.color;
                    _hovered.targetGraphic.color = Color.Lerp(baseCol, new Color(0.88f, 0.96f, 1.0f, baseCol.a), 0.24f);
                }
            }

            if (_hovered != null && _selectDownThisFrame)
            {
                if (_hovered is Button btn)
                {
                    btn.onClick.Invoke();
                }
                else if (_hovered is Toggle tog)
                {
                    tog.isOn = !tog.isOn;
                }
                else if (_hovered is Slider sld)
                {
                    _draggingSlider = sld;
                    ApplySliderDrag(sld, worldHit);
                }
            }
        }

        private static void ApplySliderDrag(Slider slider, Vector3 worldHit)
        {
            RectTransform rt = slider.fillRect != null && slider.fillRect.parent is RectTransform areaRt
                ? areaRt
                : slider.transform as RectTransform;
            if (rt == null) return;
            Vector3 local = rt.InverseTransformPoint(worldHit);
            Rect r = rt.rect;
            if (r.width <= 0.001f) return;
            float norm = Mathf.InverseLerp(r.xMin, r.xMax, local.x);
            slider.normalizedValue = norm;
        }

        private void ClearHover()
        {
            if (_hovered != null && _hovered.targetGraphic != null &&
                _baseColors.TryGetValue(_hovered.targetGraphic, out Color baseCol))
            {
                _hovered.targetGraphic.color = baseCol;
            }
            _hovered = null;
        }
    }
}
