using CineHDMI.Core;
using CineHDMI.Screen;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    /// <summary>
    /// Hand-first row of 6 small Liquid Glass control bubbles anchored beneath the cinema screen.
    /// Point & pinch without controllers:
    /// 0: Resize (Up/Down) | 1: Rotate (Left/Right) | 2: Distance (Left/Right) |
    /// 3: Move (Free) | 4: Snap to Wall | 5: Controls Menu.
    /// </summary>
    public sealed class ScreenBubbleDock : MonoBehaviour
    {
        public const int BubbleCount = 6;

        private const float VisualRadius = 0.022f;      // 4.4 cm diameter tactile glass droplet
        private const float FlattenZ = 0.78f;
        private const float HitRadius = 0.036f;         // Forgiving ray-sphere target for hand tracking
        private const float Spacing = 0.070f;
        private const float WakeDistanceFromBar = 0.26f;

        private static readonly int HoverAmountId = Shader.PropertyToID("_HoverAmount");
        private static readonly int ActiveAmountId = Shader.PropertyToID("_ActiveAmount");
        private static readonly int DepthBiasId = Shader.PropertyToID("_EnvironmentDepthBias");

        private enum BubbleAction
        {
            Resize = 0,
            Rotate = 1,
            Distance = 2,
            Move = 3,
            SnapWall = 4,
            Menu = 5
        }

        private sealed class BubbleItem
        {
            public BubbleAction action;
            public Transform root;
            public MeshRenderer glassRenderer;
            public MaterialPropertyBlock mpb;
            public float currentScale = 1f;
            public float currentHover;
            public float currentActive;
            public string idleTooltip;
        }

        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private SettingsPanelController settingsPanelController;
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private Shader bubbleShader;
        [SerializeField] private Font boldFont;

        private readonly BubbleItem[] _bubbles = new BubbleItem[BubbleCount];
        private Material _sharedGlassMat;
        private Texture2D[] _iconTextures;
        private Material[] _iconMaterials;
        private Mesh _sphereMesh;
        private Mesh _iconQuadMesh;

        private Canvas _tooltipCanvas;
        private Image _tooltipBg;
        private Text _tooltipText;
        private RectTransform _tooltipRect;

        private int _hoveredIndex = -1;
        private int _draggingIndex = -1;
        private Vector3 _dragStartHandPos;
        private Vector3 _dragStartScreenPos;
        private Quaternion _dragStartScreenRot;
        private float _dragStartWidth;
        private float _dragStartDist;
        private Vector3 _dragStartCamPos;
        private Vector3 _dragStartDirFromCam;
        private Vector3 _dragStartCamRight;

        private void Awake()
        {
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (settingsPanelController == null) settingsPanelController = FindFirstObjectByType<SettingsPanelController>();
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (bubbleShader == null) bubbleShader = Shader.Find("CineHDMI/LiquidGlassBubble");
            if (boldFont == null) boldFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            BuildDockVisuals();
            Debug.Log("[ScreenBubbleDock] Initialized 6 Liquid Glass bubbles");
        }

        private void OnDestroy()
        {
            if (_sharedGlassMat != null) Destroy(_sharedGlassMat);
            if (_sphereMesh != null) Destroy(_sphereMesh);
            if (_iconQuadMesh != null) Destroy(_iconQuadMesh);
            if (_iconTextures != null)
            {
                for (int i = 0; i < _iconTextures.Length; i++)
                    if (_iconTextures[i] != null) Destroy(_iconTextures[i]);
            }
            if (_iconMaterials != null)
            {
                for (int i = 0; i < _iconMaterials.Length; i++)
                    if (_iconMaterials[i] != null) Destroy(_iconMaterials[i]);
            }
        }

        private void BuildDockVisuals()
        {
            Shader glassSh = bubbleShader != null ? bubbleShader : Shader.Find("Universal Render Pipeline/Unlit");
            _sharedGlassMat = new Material(glassSh) { enableInstancing = true };

            var tempSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphereMesh = Instantiate(tempSphere.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tempSphere);

            var tempQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _iconQuadMesh = Instantiate(tempQuad.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tempQuad);

            _iconTextures = new Texture2D[BubbleCount];
            _iconMaterials = new Material[BubbleCount];
            Shader iconShader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");

            string[] tooltips =
            {
                "Resize · Pinch & Up/Down",
                "Rotate · Pinch & Left/Right",
                "Depth · Pinch & Left/Right",
                "Move · Pinch & Move Hand",
                "Snap to Wall · Pinch",
                "Controls Menu · Pinch"
            };

            float totalW = (BubbleCount - 1) * Spacing;
            for (int i = 0; i < BubbleCount; i++)
            {
                var action = (BubbleAction)i;
                var bGo = new GameObject($"Bubble_{action}");
                bGo.transform.SetParent(transform, false);
                bGo.transform.localPosition = new Vector3(-totalW * 0.5f + i * Spacing, 0f, 0f);

                // Liquid Glass oblate droplet
                var glassGo = new GameObject("Glass");
                glassGo.transform.SetParent(bGo.transform, false);
                glassGo.transform.localScale = new Vector3(VisualRadius * 2f, VisualRadius * 2f, VisualRadius * 2f * FlattenZ);
                var mf = glassGo.AddComponent<MeshFilter>();
                mf.sharedMesh = _sphereMesh;
                var mr = glassGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _sharedGlassMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // Crisp procedural SDF vector icon centered in the glass droplet
                Texture2D iconTex = BuildIconTexture(action);
                _iconTextures[i] = iconTex;
                var iconMat = new Material(iconShader) { mainTexture = iconTex, color = new Color(0.95f, 0.98f, 1.0f, 0.96f) };
                _iconMaterials[i] = iconMat;

                var iconGo = new GameObject("Icon");
                iconGo.transform.SetParent(bGo.transform, false);
                iconGo.transform.localPosition = new Vector3(0f, 0f, -VisualRadius * FlattenZ - 0.0018f);
                iconGo.transform.localScale = new Vector3(0.024f, 0.024f, 1f);
                var imf = iconGo.AddComponent<MeshFilter>();
                imf.sharedMesh = _iconQuadMesh;
                var imr = iconGo.AddComponent<MeshRenderer>();
                imr.sharedMaterial = iconMat;
                imr.shadowCastingMode = ShadowCastingMode.Off;
                imr.receiveShadows = false;

                _bubbles[i] = new BubbleItem
                {
                    action = action,
                    root = bGo.transform,
                    glassRenderer = mr,
                    mpb = new MaterialPropertyBlock(),
                    idleTooltip = tooltips[i]
                };
            }

            BuildTooltipCanvas();
        }

        private void BuildTooltipCanvas()
        {
            var go = new GameObject("BubbleTooltipCanvas");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, -0.050f, -0.012f);
            go.transform.localScale = Vector3.one * 0.00042f;

            _tooltipCanvas = go.AddComponent<Canvas>();
            _tooltipCanvas.renderMode = RenderMode.WorldSpace;
            _tooltipRect = _tooltipCanvas.GetComponent<RectTransform>();
            _tooltipRect.sizeDelta = new Vector2(520f, 74f);

            _tooltipBg = go.AddComponent<Image>();
            _tooltipBg.sprite = UiSkinGenerator.CapsuleSprite;
            _tooltipBg.type = Image.Type.Sliced;
            _tooltipBg.color = new Color(0.14f, 0.16f, 0.22f, 0.62f);
            _tooltipBg.raycastTarget = false;

            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            var trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(18f, 0f);
            trt.offsetMax = new Vector2(-18f, 0f);

            _tooltipText = txtGo.AddComponent<Text>();
            _tooltipText.font = boldFont;
            _tooltipText.fontSize = 26;
            _tooltipText.color = Color.white;
            _tooltipText.alignment = TextAnchor.MiddleCenter;
            _tooltipText.horizontalOverflow = HorizontalWrapMode.Overflow;
            _tooltipText.raycastTarget = false;

            var shadow = txtGo.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.45f);
            shadow.effectDistance = new Vector2(0f, -1.5f);

            go.SetActive(false);
        }

        private void LateUpdate()
        {
            if (screenPlacement == null) return;
            float targetY = -(screenPlacement.ScreenHeightMeters * 0.5f) - 0.068f;
            Vector3 targetPos = new Vector3(0f, targetY, -0.016f);
            transform.localPosition = Vector3.Lerp(transform.localPosition, targetPos, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));

            if (_sharedGlassMat != null && settingsStore != null && _sharedGlassMat.HasProperty(DepthBiasId))
            {
                _sharedGlassMat.SetFloat(DepthBiasId, settingsStore.Current.depthBias);
            }
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            Vector3 pointerOrigin,
            bool selectDown,
            bool selectHeld,
            bool blockedByPanel,
            out bool isHoveringOrDragging,
            out bool isNearDock,
            out Vector3 hitPoint)
        {
            isHoveringOrDragging = false;
            isNearDock = false;
            hitPoint = Vector3.zero;

            // Active drag continues even if ray drifts away from the sphere
            if (_draggingIndex >= 0)
            {
                BubbleItem item = _bubbles[_draggingIndex];
                if (!selectHeld || !hasRay)
                {
                    ApplyDragUpdate(item.action, pointerOrigin, commitSave: true);
                    _draggingIndex = -1;
                }
                else
                {
                    isHoveringOrDragging = true;
                    hitPoint = item.root.position;
                    string liveText = ApplyDragUpdate(item.action, pointerOrigin, commitSave: false);
                    UpdateTooltip(_draggingIndex, liveText);
                }
            }
            else if (hasRay && !blockedByPanel)
            {
                isNearDock = CheckNearDockBar(ray);
                int bestIdx = -1;
                float bestT = float.MaxValue;
                Vector3 bestHit = Vector3.zero;

                for (int i = 0; i < BubbleCount; i++)
                {
                    Vector3 center = _bubbles[i].root.position;
                    if (IntersectRaySphere(ray, center, HitRadius, out float t) && t < bestT)
                    {
                        bestT = t;
                        bestIdx = i;
                        bestHit = ray.GetPoint(t);
                    }
                }

                _hoveredIndex = bestIdx;
                if (bestIdx >= 0)
                {
                    isHoveringOrDragging = true;
                    hitPoint = bestHit;
                    if (selectDown)
                    {
                        HandleBubblePress(bestIdx, pointerOrigin);
                    }
                    else
                    {
                        UpdateTooltip(bestIdx, _bubbles[bestIdx].idleTooltip);
                    }
                }
                else if (_tooltipCanvas != null && _tooltipCanvas.gameObject.activeSelf)
                {
                    _tooltipCanvas.gameObject.SetActive(false);
                }
            }
            else
            {
                _hoveredIndex = -1;
                if (_tooltipCanvas != null && _tooltipCanvas.gameObject.activeSelf)
                {
                    _tooltipCanvas.gameObject.SetActive(false);
                }
            }

            AnimateBubbles();
        }

        private void HandleBubblePress(int index, Vector3 pointerOrigin)
        {
            BubbleAction action = _bubbles[index].action;
            if (action == BubbleAction.Menu)
            {
                settingsPanelController?.TogglePanel();
                return;
            }

            if (screenPlacement == null) return;
            if (screenPlacement.IsScreenLocked)
            {
                screenPlacement.ShowDockNotice("Unlock screen in Menu first");
                return;
            }

            if (action == BubbleAction.SnapWall)
            {
                if (screenPlacement.IsWallSnapModeActive)
                {
                    screenPlacement.CancelWallSnapMode();
                }
                else
                {
                    screenPlacement.StartWallSnapMode();
                }
                return;
            }

            // Continuous hand-pinch drag actions (Resize / Rotate / Distance / Move)
            _draggingIndex = index;
            _dragStartHandPos = pointerOrigin;
            _dragStartWidth = screenPlacement.ScreenWidthMeters;
            Transform sRoot = screenPlacement.ScreenRoot;
            if (sRoot != null)
            {
                _dragStartScreenPos = sRoot.position;
                _dragStartScreenRot = sRoot.rotation;
            }
            Camera cam = Camera.main;
            if (cam != null && sRoot != null)
            {
                _dragStartCamPos = cam.transform.position;
                Vector3 toScreen = sRoot.position - _dragStartCamPos;
                _dragStartDist = Mathf.Max(0.5f, toScreen.magnitude);
                _dragStartDirFromCam = toScreen.normalized;
                Vector3 rightFlat = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up);
                _dragStartCamRight = rightFlat.sqrMagnitude > 0.001f ? rightFlat.normalized : Vector3.right;
            }
            else
            {
                _dragStartCamPos = Vector3.zero;
                _dragStartDist = 2.4f;
                _dragStartDirFromCam = Vector3.forward;
                _dragStartCamRight = Vector3.right;
            }
        }

        private string ApplyDragUpdate(BubbleAction action, Vector3 handPos, bool commitSave)
        {
            if (screenPlacement == null) return string.Empty;
            Vector3 delta = handPos - _dragStartHandPos;

            switch (action)
            {
                case BubbleAction.Resize:
                {
                    float newWidth = Mathf.Clamp(_dragStartWidth + delta.y * 4.5f, 0.8f, 5.0f);
                    screenPlacement.SetScreenSizeFromDock(newWidth, commitSave);
                    return $"Size: {newWidth:F2} m";
                }
                case BubbleAction.Rotate:
                {
                    float dx = Vector3.Dot(delta, _dragStartCamRight);
                    float yaw = dx * 180f;
                    Quaternion newRot = Quaternion.AngleAxis(yaw, Vector3.up) * _dragStartScreenRot;
                    screenPlacement.SetScreenPoseFromDock(_dragStartScreenPos, newRot, commitSave);
                    return $"Angle: {yaw:+0;-0;0}°";
                }
                case BubbleAction.Distance:
                {
                    float dx = Vector3.Dot(delta, _dragStartCamRight);
                    float dist = Mathf.Clamp(_dragStartDist + dx * 6.0f, 0.65f, 7.5f);
                    Vector3 newPos = _dragStartCamPos + _dragStartDirFromCam * dist;
                    screenPlacement.SetScreenPoseFromDock(newPos, _dragStartScreenRot, commitSave);
                    return $"Distance: {dist:F2} m";
                }
                case BubbleAction.Move:
                {
                    float gain = Mathf.Clamp(_dragStartDist * 1.15f, 1.2f, 3.5f);
                    Vector3 targetPos = _dragStartScreenPos + delta * gain;
                    Transform sRoot = screenPlacement.ScreenRoot;
                    Vector3 newPos = commitSave || sRoot == null
                        ? targetPos
                        : Vector3.Lerp(sRoot.position, targetPos, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));

                    // Auto-rotate horizontally so the screen always faces the player while moving
                    Quaternion newRot = _dragStartScreenRot;
                    Camera cam = Camera.main;
                    if (cam != null)
                    {
                        Vector3 awayFromUser = Vector3.ProjectOnPlane(newPos - cam.transform.position, Vector3.up);
                        if (awayFromUser.sqrMagnitude > 0.001f)
                        {
                            Quaternion targetRot = Quaternion.LookRotation(awayFromUser.normalized, Vector3.up);
                            newRot = commitSave || sRoot == null
                                ? targetRot
                                : Quaternion.Slerp(sRoot.rotation, targetRot, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
                        }
                    }

                    screenPlacement.SetScreenPoseFromDock(newPos, newRot, commitSave);
                    return "Moving Screen";
                }
                default:
                    return string.Empty;
            }
        }

        private void UpdateTooltip(int index, string text)
        {
            if (_tooltipCanvas == null || _tooltipText == null || index < 0 || index >= BubbleCount) return;
            _tooltipCanvas.gameObject.SetActive(true);
            _tooltipText.text = text;
            float targetX = _bubbles[index].root.localPosition.x;
            _tooltipCanvas.transform.localPosition = new Vector3(targetX, -0.052f, -0.014f);
        }

        private void AnimateBubbles()
        {
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-16f * dt);
            bool wallSnapActive = screenPlacement != null && screenPlacement.IsWallSnapModeActive;
            bool menuOpen = settingsPanelController != null && settingsPanelController.IsOpen;

            for (int i = 0; i < BubbleCount; i++)
            {
                BubbleItem b = _bubbles[i];
                bool isDrag = _draggingIndex == i;
                bool isHover = _hoveredIndex == i && _draggingIndex < 0;
                bool isActive = isDrag ||
                                (b.action == BubbleAction.SnapWall && wallSnapActive) ||
                                (b.action == BubbleAction.Menu && menuOpen);

                float targetScale = isDrag ? 1.36f : (isHover ? 1.28f : (isActive ? 1.18f : 1.0f));
                float targetHover = isHover ? 1f : 0f;
                float targetActive = isActive ? 1f : 0f;

                b.currentScale = Mathf.Lerp(b.currentScale, targetScale, k);
                b.currentHover = Mathf.Lerp(b.currentHover, targetHover, k);
                b.currentActive = Mathf.Lerp(b.currentActive, targetActive, k);

                b.root.localScale = Vector3.one * b.currentScale;

                b.mpb.SetFloat(HoverAmountId, b.currentHover);
                b.mpb.SetFloat(ActiveAmountId, b.currentActive);
                b.glassRenderer.SetPropertyBlock(b.mpb);
            }
        }

        private bool CheckNearDockBar(Ray ray)
        {
            Vector3 a = _bubbles[0].root.position;
            Vector3 b = _bubbles[BubbleCount - 1].root.position;
            Vector3 ab = b - a;
            float lenSq = Mathf.Max(ab.sqrMagnitude, 1e-5f);

            // Closest approach between ray and bar center-plane
            Vector3 mid = (a + b) * 0.5f;
            Plane plane = new Plane(-transform.forward, mid);
            if (!plane.Raycast(ray, out float enter) || enter <= 0.05f || enter > 10f) return false;
            Vector3 p = ray.GetPoint(enter);
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            Vector3 closest = a + ab * t;
            return (p - closest).sqrMagnitude <= WakeDistanceFromBar * WakeDistanceFromBar;
        }

        private static bool IntersectRaySphere(Ray ray, Vector3 center, float radius, out float tHit)
        {
            Vector3 oc = ray.origin - center;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f)
            {
                tHit = 0f;
                return false;
            }
            float sqrtD = Mathf.Sqrt(disc);
            float t = -b - sqrtD;
            if (t < 0.05f) t = -b + sqrtD;
            if (t < 0.05f || t > 10f)
            {
                tHit = 0f;
                return false;
            }
            tHit = t;
            return true;
        }

        private static float SdSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(Vector2.Dot(ba, ba), 1e-5f));
            return (pa - ba * h).magnitude;
        }

        private static Texture2D BuildIconTexture(BubbleAction action)
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = $"BubbleIcon_{action}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            const float stroke = 0.055f;
            const float aa = 0.022f;

            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float pxn = ((x + 0.5f) / size - 0.5f) * 2f;
                    var p = new Vector2(pxn, py);
                    float d = 1f;

                    switch (action)
                    {
                        case BubbleAction.Resize: // Vertical double arrow
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.52f), new Vector2(0f, 0.52f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, 0.54f), new Vector2(-0.26f, 0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, 0.54f), new Vector2(0.26f, 0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.54f), new Vector2(-0.26f, -0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.54f), new Vector2(0.26f, -0.26f)));
                            break;

                        case BubbleAction.Rotate: // Curved horizontal orbit arc + arrow head
                        {
                            float r = (p - new Vector2(0f, 0.12f)).magnitude;
                            float ang = Mathf.Atan2(p.y - 0.12f, p.x);
                            if (ang < -0.20f && ang > -Mathf.PI + 0.20f)
                                d = Mathf.Min(d, Mathf.Abs(r - 0.48f));
                            else
                            {
                                var lEnd = new Vector2(-0.47f, 0.02f);
                                var rEnd = new Vector2(0.47f, 0.02f);
                                d = Mathf.Min(d, Mathf.Min((p - lEnd).magnitude, (p - rEnd).magnitude));
                            }
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.46f, 0.03f), new Vector2(0.24f, 0.22f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.46f, 0.03f), new Vector2(0.56f, 0.30f)));
                            break;
                        }

                        case BubbleAction.Distance: // Horizontal double arrow with vertical depth ticks
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.54f, 0f), new Vector2(0.54f, 0f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.56f, 0f), new Vector2(-0.26f, 0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.56f, 0f), new Vector2(-0.26f, -0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.56f, 0f), new Vector2(0.26f, 0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.56f, 0f), new Vector2(0.26f, -0.26f)));
                            break;

                        case BubbleAction.Move: // 4-way cross arrows
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.50f, 0f), new Vector2(0.50f, 0f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.50f), new Vector2(0f, 0.50f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.52f, 0f), new Vector2(0.32f, 0.19f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.52f, 0f), new Vector2(0.32f, -0.19f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.52f, 0f), new Vector2(-0.32f, 0.19f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.52f, 0f), new Vector2(-0.32f, -0.19f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, 0.52f), new Vector2(-0.19f, 0.32f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, 0.52f), new Vector2(0.19f, 0.32f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.52f), new Vector2(-0.19f, -0.32f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0f, -0.52f), new Vector2(0.19f, -0.32f)));
                            break;

                        case BubbleAction.SnapWall: // Vertical wall line + screen snapping arrow
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.42f, -0.50f), new Vector2(0.42f, 0.50f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.42f, 0.50f), new Vector2(0.58f, 0.34f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.42f, 0.0f), new Vector2(0.58f, -0.16f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.42f, -0.50f), new Vector2(0.58f, -0.66f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.54f, 0f), new Vector2(0.20f, 0f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.22f, 0f), new Vector2(-0.04f, 0.26f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(0.22f, 0f), new Vector2(-0.04f, -0.26f)));
                            break;

                        case BubbleAction.Menu: // 3 clean horizontal bars
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.46f, 0.34f), new Vector2(0.46f, 0.34f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.46f, 0.0f), new Vector2(0.46f, 0.0f)));
                            d = Mathf.Min(d, SdSegment(p, new Vector2(-0.46f, -0.34f), new Vector2(0.46f, -0.34f)));
                            break;
                    }

                    float alpha = Mathf.Clamp01(1f - (d - stroke) / aa);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
