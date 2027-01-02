using System;
using System.Collections.Generic;
using CineHDMI.Core;
using CineHDMI.Screen;
using CineHDMI.UI;
using CineHDMI.Widgets;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace CineHDMI.Ambilight
{
    /// <summary>
    /// F-008, F-012, F-014, F-015: Manages placeable Orbs, Light Sticks (60 cm x 2.0 cm,
    /// horizontal or vertical, end-to-end magnetic tip snapping, Bulbs removed!), and Wall Pucks.
    /// Implements ISpatialSelectable for selection-only floating orbs & contextual controls.
    /// </summary>
    public sealed class RoomLightManager : MonoBehaviour, ISpatialSelectable
    {
        public const int MaxCustomLights = 14;
        public const int MaxTotalLights = 24;
        public const string ScreenLightPrefix = "edge_";
        public const float LightStickLength = 0.60f;
        public const float LightStickThickness = 0.020f;
        private const float MagneticSnapDistance = 0.18f;
        private const float LampHitRadius = 0.09f;
        private const float ModeArmDelay = 0.25f;
        private const int TetherSegments = 16;

        private static readonly int LightColorId = Shader.PropertyToID("_LightColor");
        private static readonly int GlowStrengthId = Shader.PropertyToID("_GlowStrength");
        private static readonly int HoverAmountId = Shader.PropertyToID("_HoverAmount");
        private static readonly int SelectedAmountId = Shader.PropertyToID("_SelectedAmount");
        private static readonly int DepthBiasId = Shader.PropertyToID("_EnvironmentDepthBias");

        private sealed class LampRuntime
        {
            public string id;
            public int lastStyle = -1;
            public Transform root;
            public MeshRenderer glowRenderer;
            public MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            public Color currentColor = Color.black;
            public float hoverAnim;
            public float currentScale = 1f;
        }

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private AmbilightSampler sampler;
        [SerializeField] private RoomAnchorRecalibrator recalibrator;
        [SerializeField] private Material orbMaterial;
        [SerializeField] private MRUK mruk;

        private readonly Dictionary<string, LampRuntime> _runtimes = new Dictionary<string, LampRuntime>();
        private readonly List<string> _staleIds = new List<string>(20);

        private Mesh _sphereMesh;
        private Mesh _cylinderMesh;
        private Mesh _lightStickMesh;
        private Material _reticleMat;
        private LineRenderer _tetherLine;
        private Transform _screenReticle;
        private MeshRenderer _screenReticleRenderer;

        private string _selectedLightId = string.Empty;
        private string _hoveredLampId;
        private string _movingLampId;
        private string _pickingLampId;
        private bool _panelOpen;
        private float _modeArmTime;
        private bool _hasReticleHit;
        private Vector3 _reticleHitPos;
        private float _lastSurfaceDist = 1.6f;

        // ISpatialSelectable
        public SpatialSelectableKind SelectableKind => SpatialSelectableKind.RoomLight;
        public string SelectedItemId => _selectedLightId;
        public string SelectedDisplayName => GetSelectedCustomLight()?.label ?? "Light";

        public string SelectedLightId => _selectedLightId;
        public bool IsMovingLamp => !string.IsNullOrEmpty(_movingLampId);
        public bool IsPickingScreenPoint => !string.IsNullOrEmpty(_pickingLampId);
        public bool IsInteracting => IsMovingLamp || IsPickingScreenPoint;
        public int CustomLightCount => settingsStore != null ? settingsStore.Current.customLights.Count : 0;
        public int ActiveCustomLightCount { get; private set; }

        public event Action<string> OnSelectionChanged;
        public event Action OnLightsListChanged;
        public event Action<ISpatialSelectable> OnSpatialSelected;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (sampler == null) sampler = FindFirstObjectByType<AmbilightSampler>();
            if (recalibrator == null) recalibrator = FindFirstObjectByType<RoomAnchorRecalibrator>();
            if (mruk == null) mruk = FindFirstObjectByType<MRUK>();

            CreateSharedAssets();
            SyncVisualsFromSettings();
        }

        private void OnEnable()
        {
            if (recalibrator != null) recalibrator.OnRoomRecalibrated += RecalibrateAllLights;
        }

        private void OnDisable()
        {
            if (recalibrator != null) recalibrator.OnRoomRecalibrated -= RecalibrateAllLights;
        }

        private void OnDestroy()
        {
            if (_sphereMesh != null) Destroy(_sphereMesh);
            if (_cylinderMesh != null) Destroy(_cylinderMesh);
            if (_lightStickMesh != null) Destroy(_lightStickMesh);
            if (_reticleMat != null) Destroy(_reticleMat);
        }

        private void CreateSharedAssets()
        {
            var tmpSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphereMesh = Instantiate(tmpSphere.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tmpSphere);

            var tmpCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _cylinderMesh = Instantiate(tmpCyl.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tmpCyl);

            // F-014: Sleek 60 cm x 2.0 cm rounded Light Stick
            _lightStickMesh = CurvedScreenMesh.BuildLightStickMesh(LightStickLength, LightStickThickness);

            if (orbMaterial == null)
            {
                Shader sh = Shader.Find("MyGameRoom/RoomLightOrb") ?? Shader.Find("Universal Render Pipeline/Unlit");
                orbMaterial = new Material(sh);
            }

            Shader spriteSh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            _reticleMat = new Material(spriteSh) { mainTexture = UiSkinGenerator.RingCursorSprite.texture, color = Color.white };

            var tetherGo = new GameObject("LampScreenTether");
            tetherGo.transform.SetParent(transform, false);
            _tetherLine = tetherGo.AddComponent<LineRenderer>();
            _tetherLine.positionCount = TetherSegments + 1;
            _tetherLine.startWidth = 0.0045f;
            _tetherLine.endWidth = 0.0025f;
            _tetherLine.useWorldSpace = true;
            _tetherLine.material = new Material(spriteSh);
            _tetherLine.shadowCastingMode = ShadowCastingMode.Off;
            _tetherLine.receiveShadows = false;
            _tetherLine.enabled = false;

            var retGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            retGo.name = "ScreenPointPickerReticle";
            var col = retGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            retGo.transform.SetParent(transform, false);
            retGo.transform.localScale = Vector3.one * 0.12f;
            _screenReticleRenderer = retGo.GetComponent<MeshRenderer>();
            _screenReticleRenderer.sharedMaterial = _reticleMat;
            _screenReticleRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _screenReticleRenderer.receiveShadows = false;
            _screenReticle = retGo.transform;
            retGo.SetActive(false);
        }

        public void SelectLight(string id, bool raiseSpatialEvent = false)
        {
            _selectedLightId = id ?? string.Empty;
            OnSelectionChanged?.Invoke(_selectedLightId);
            if (raiseSpatialEvent && FindCustomLight(_selectedLightId) != null)
            {
                OnSpatialSelected?.Invoke(this);
            }
        }

        public void Deselect()
        {
            CancelInteractionMode();
            _selectedLightId = string.Empty;
            OnSelectionChanged?.Invoke(_selectedLightId);
        }

        public Vector3 GetSelectionAnchorPosition()
        {
            CustomRoomLight lamp = GetSelectedCustomLight();
            return lamp != null ? lamp.Position : transform.position;
        }

        public Vector3 GetSelectionFacingNormal()
        {
            CustomRoomLight lamp = GetSelectedCustomLight();
            if (lamp != null && lamp.style == 2) return lamp.SurfaceNormal;
            Camera cam = Camera.main;
            if (cam != null && lamp != null) return (cam.transform.position - lamp.Position).normalized;
            return Vector3.back;
        }

        public void StartMoveSelected()
        {
            if (!string.IsNullOrEmpty(_selectedLightId)) StartMoveLamp(_selectedLightId);
        }

        public void StartSnapToWallSelected()
        {
            if (!string.IsNullOrEmpty(_selectedLightId)) StartMoveLamp(_selectedLightId);
        }

        public void DeleteSelected()
        {
            if (!string.IsNullOrEmpty(_selectedLightId)) DeleteLamp(_selectedLightId);
        }

        public void ToggleStickOrientation(string id)
        {
            CustomRoomLight lamp = FindCustomLight(id);
            if (lamp == null || lamp.style != 1) return;
            lamp.orientation = lamp.orientation == 0 ? 1 : 0;
            settingsStore?.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
        }

        public bool IsScreenLightSelected(out int zoneIndex)
        {
            zoneIndex = -1;
            if (string.IsNullOrEmpty(_selectedLightId)) return false;
            int maxEdges = (settingsStore != null && settingsStore.Current.screenEdgeLights != null)
                ? settingsStore.Current.screenEdgeLights.Count
                : AmbilightSampler.ZoneCount;
            if (_selectedLightId.StartsWith(ScreenLightPrefix))
            {
                return int.TryParse(_selectedLightId.Substring(ScreenLightPrefix.Length), out zoneIndex)
                       && zoneIndex >= 0 && zoneIndex < maxEdges;
            }
            if (_selectedLightId.StartsWith("screen_"))
            {
                return int.TryParse(_selectedLightId.Substring("screen_".Length), out zoneIndex)
                       && zoneIndex >= 0 && zoneIndex < maxEdges;
            }
            return false;
        }

        public CustomRoomLight GetSelectedCustomLight() => FindCustomLight(_selectedLightId);

        public CustomRoomLight FindCustomLight(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return null;
            List<CustomRoomLight> list = settingsStore.Current.customLights;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].id == id) return list[i];
            }
            return null;
        }

        public Color GetCurrentCustomLightColor(string id)
        {
            if (!string.IsNullOrEmpty(id) && _runtimes.TryGetValue(id, out LampRuntime rt))
                return rt.currentColor;
            return Color.black;
        }

        public CustomRoomLight AddLamp(int style, int stickOrientation = 0)
        {
            if (settingsStore == null) return null;
            List<CustomRoomLight> list = settingsStore.Current.customLights;
            if (list.Count >= MaxCustomLights)
            {
                screenPlacement?.ShowDockNotice($"Max {MaxCustomLights} custom lights reached");
                return null;
            }

            string prefix = style == 1 ? "Stick" : (style == 2 ? "Puck" : "Orb");
            int nextNum = list.Count + 1;
            Vector3 spawnPos = new Vector3(0f, 1.35f, 1.6f);
            Vector3 spawnNorm = Vector3.up;
            float yaw = 0f;
            Camera cam = Camera.main;
            if (cam != null)
            {
                spawnPos = cam.transform.position + cam.transform.forward * 1.35f;
                Vector3 flat = Vector3.ProjectOnPlane(-cam.transform.forward, Vector3.up);
                if (flat.sqrMagnitude > 0.001f)
                {
                    spawnNorm = flat.normalized;
                    yaw = Quaternion.LookRotation(spawnNorm, Vector3.up).eulerAngles.y;
                }
            }

            var lamp = new CustomRoomLight
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 10),
                label = $"{prefix} {nextNum}",
                style = Mathf.Clamp(style, 0, 2),
                orientation = Mathf.Clamp(stickOrientation, 0, 1),
                enabled = true,
                linkToScreen = true,
                sampleU = 0.5f,
                sampleV = 0.5f,
                throwRange = 3.2f,
                glowIntensity = 1.35f,
                smoothing = 0.22f,
                rotYawDeg = yaw,
                orbScale = 1.0f
            };
            lamp.Position = spawnPos;
            lamp.SurfaceNormal = spawnNorm;
            lamp.Clamp();

            list.Add(lamp);
            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();

            SelectLight(lamp.id, raiseSpatialEvent: true);
            OnLightsListChanged?.Invoke();
            StartMoveLamp(lamp.id);
            return lamp;
        }

        public void DeleteLamp(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return;
            if (_movingLampId == id || _pickingLampId == id) CancelInteractionMode();

            List<CustomRoomLight> list = settingsStore.Current.customLights;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] != null && list[i].id == id) { list.RemoveAt(i); break; }
            }

            if (_selectedLightId == id) _selectedLightId = string.Empty;

            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
            OnSelectionChanged?.Invoke(_selectedLightId);
            OnLightsListChanged?.Invoke();
        }

        public void StartMoveLamp(string id)
        {
            if (FindCustomLight(id) == null) return;
            _pickingLampId = null;
            _movingLampId = id;
            _modeArmTime = Time.unscaledTime + ModeArmDelay;
            SelectLight(id, raiseSpatialEvent: true);
            screenPlacement?.ShowDockNotice("Aim at any wall/floor & Pinch (sticks snap end-to-end!)");
        }

        public void StartPickScreenPoint(string id)
        {
            CustomRoomLight lamp = FindCustomLight(id);
            if (lamp == null) return;
            lamp.linkToScreen = true;
            _movingLampId = null;
            _pickingLampId = id;
            _modeArmTime = Time.unscaledTime + ModeArmDelay;
            SelectLight(id, raiseSpatialEvent: true);
            settingsStore?.NotifyChanged(immediateSave: true);
            screenPlacement?.ShowDockNotice("Point at the TV screen & Pinch to link (or [B] Cancel)");
        }

        public void CancelInteractionMode()
        {
            _movingLampId = null;
            _pickingLampId = null;
            _hasReticleHit = false;
            if (_screenReticle != null) _screenReticle.gameObject.SetActive(false);
        }

        public void RecalibrateAllLights()
        {
            if (settingsStore == null || recalibrator == null) return;
            List<CustomRoomLight> list = settingsStore.Current.customLights;
            bool changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight lamp = list[i];
                if (lamp == null || !lamp.hasWallBinding) continue;
                float standOff = lamp.style == 2 ? 0.015f : (lamp.style == 1 ? 0.020f : 0.058f);
                if (recalibrator.ResolveWallPose(lamp.wallAnchorUuid, lamp.localWallX, lamp.localWallY, standOff,
                        lamp.Position, lamp.SurfaceNormal, out Vector3 rPos, out Vector3 rNorm))
                {
                    lamp.Position = rPos;
                    lamp.SurfaceNormal = rNorm;
                    changed = true;
                }
            }
            if (changed)
            {
                SyncVisualsFromSettings();
                settingsStore.NotifyChanged(immediateSave: false);
            }
        }

        public void SyncVisualsFromSettings()
        {
            if (settingsStore == null) return;
            List<CustomRoomLight> list = settingsStore.Current.customLights;

            _staleIds.Clear();
            foreach (var kvp in _runtimes)
            {
                bool exists = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].id == kvp.Key) { exists = true; break; }
                }
                if (!exists) _staleIds.Add(kvp.Key);
            }
            for (int i = 0; i < _staleIds.Count; i++)
            {
                if (_runtimes.TryGetValue(_staleIds[i], out LampRuntime rt) && rt.root != null)
                    Destroy(rt.root.gameObject);
                _runtimes.Remove(_staleIds[i]);
            }

            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight lamp = list[i];
                if (lamp == null || string.IsNullOrEmpty(lamp.id)) continue;

                // Cleanly migrate any legacy Bulb (style==1) saved in v2.0.2 to the sleek Light Stick!
                if (!_runtimes.TryGetValue(lamp.id, out LampRuntime rt))
                {
                    rt = CreateLampRuntime(lamp);
                    _runtimes[lamp.id] = rt;
                }
                else if (rt.lastStyle != lamp.style)
                {
                    Destroy(rt.root.gameObject);
                    rt = CreateLampRuntime(lamp);
                    _runtimes[lamp.id] = rt;
                }

                ApplyLampTransform(rt, lamp);
            }
        }

        private LampRuntime CreateLampRuntime(CustomRoomLight lamp)
        {
            var rootGo = new GameObject($"RoomLamp_{lamp.label}_{lamp.id}");
            rootGo.transform.SetParent(transform, false);

            var glowGo = new GameObject("GlowBody");
            glowGo.transform.SetParent(rootGo.transform, false);
            var mf = glowGo.AddComponent<MeshFilter>();
            var mr = glowGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = orbMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            if (lamp.style == 1) // F-014: Modular 60 cm x 2.0 cm Light Stick
            {
                mf.sharedMesh = _lightStickMesh;
                glowGo.transform.localScale = Vector3.one;
                glowGo.transform.localPosition = Vector3.zero;
            }
            else if (lamp.style == 2) // Wall Puck
            {
                mf.sharedMesh = _cylinderMesh;
                glowGo.transform.localScale = new Vector3(0.11f, 0.014f, 0.11f);
                glowGo.transform.localPosition = Vector3.zero;
            }
            else // Floating glowing Orb
            {
                mf.sharedMesh = _sphereMesh;
                glowGo.transform.localScale = Vector3.one * 0.095f;
                glowGo.transform.localPosition = Vector3.zero;
            }

            return new LampRuntime
            {
                id = lamp.id,
                lastStyle = lamp.style,
                root = rootGo.transform,
                glowRenderer = mr
            };
        }

        private static Quaternion GetStickRotation(CustomRoomLight lamp)
        {
            Quaternion baseYaw = Quaternion.Euler(0f, lamp.rotYawDeg, 0f);
            // Local mesh axis is +X; vertical rotates +90 around Z so axis becomes +Y.
            return lamp.orientation == 1 ? baseYaw * Quaternion.Euler(0f, 0f, 90f) : baseYaw;
        }

        private static void ApplyLampTransform(LampRuntime rt, CustomRoomLight lamp)
        {
            if (rt == null || rt.root == null) return;
            rt.root.position = lamp.Position;
            if (lamp.style == 2)
                rt.root.rotation = Quaternion.FromToRotation(Vector3.up, lamp.SurfaceNormal);
            else if (lamp.style == 1)
                rt.root.rotation = GetStickRotation(lamp);
            else
                rt.root.rotation = Quaternion.identity;
        }

        private void TryMagneticSnapStick(CustomRoomLight movingStick, ref Vector3 targetPos)
        {
            if (movingStick == null || movingStick.style != 1 || settingsStore == null) return;
            Quaternion myRot = GetStickRotation(movingStick);
            Vector3 myAxis = myRot * Vector3.right;
            float halfLen = LightStickLength * 0.5f;

            float bestDist = MagneticSnapDistance;
            Vector3 snappedPos = targetPos;
            bool snapped = false;

            List<CustomRoomLight> list = settingsStore.Current.customLights;
            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight other = list[i];
                if (other == null || other.id == movingStick.id || other.style != 1) continue;
                if (other.orientation != movingStick.orientation) continue;

                Quaternion oRot = GetStickRotation(other);
                Vector3 oAxis = oRot * Vector3.right;
                Vector3 oTipA = other.Position - oAxis * halfLen;
                Vector3 oTipB = other.Position + oAxis * halfLen;

                // Test matching either end of the moving stick to either end of the other stick
                Vector3[] oTips = { oTipA, oTipB };
                Vector3[] mSigns = { -myAxis * halfLen, myAxis * halfLen };
                for (int ot = 0; ot < 2; ot++)
                {
                    for (int ms = 0; ms < 2; ms++)
                    {
                        Vector3 mTip = targetPos + mSigns[ms];
                        float d = Vector3.Distance(mTip, oTips[ot]);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            // Flush end-to-end join along other stick's axis
                            Vector3 dir = ot == 0 ? -oAxis : oAxis;
                            snappedPos = oTips[ot] + dir * halfLen;
                            movingStick.rotYawDeg = other.rotYawDeg;
                            snapped = true;
                        }
                    }
                }
            }

            if (snapped) targetPos = snappedPos;
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            bool selectDown,
            bool blockedByUi,
            bool panelOpen,
            out bool isHoveringOrInteracting,
            out Vector3 hitPoint)
        {
            _panelOpen = panelOpen;
            isHoveringOrInteracting = false;
            hitPoint = Vector3.zero;
            _hoveredLampId = null;

            bool cancelPressed = OVRInput.GetDown(OVRInput.RawButton.B);
            if (IsInteracting && cancelPressed)
            {
                CancelInteractionMode();
                return;
            }

            // 1. Active Screen-Point Linking Mode
            if (IsPickingScreenPoint)
            {
                CustomRoomLight lamp = FindCustomLight(_pickingLampId);
                if (lamp == null) { CancelInteractionMode(); return; }

                isHoveringOrInteracting = true;
                if (hasRay && TryRaycastScreenUV(ray, out Vector2 uv, out Vector3 worldHit))
                {
                    _hasReticleHit = true;
                    _reticleHitPos = worldHit;
                    hitPoint = worldHit;

                    Color preview = sampler != null && sampler.HasSample ? sampler.SampleColorAtUV(uv.x, uv.y) : Color.white;
                    if (_screenReticle != null)
                    {
                        _screenReticle.gameObject.SetActive(true);
                        _screenReticle.position = worldHit - GetScreenForwardAtUV(uv.x) * 0.008f;
                        _screenReticle.rotation = screenPlacement != null && screenPlacement.ScreenRoot != null
                            ? screenPlacement.ScreenRoot.rotation
                            : Quaternion.identity;
                        _reticleMat.color = new Color(
                            Mathf.Clamp01(preview.r + 0.25f),
                            Mathf.Clamp01(preview.g + 0.25f),
                            Mathf.Clamp01(preview.b + 0.25f),
                            0.95f);
                    }

                    lamp.sampleU = uv.x;
                    lamp.sampleV = uv.y;

                    if (selectDown && Time.unscaledTime >= _modeArmTime)
                    {
                        _pickingLampId = null;
                        _hasReticleHit = false;
                        if (_screenReticle != null) _screenReticle.gameObject.SetActive(false);
                        settingsStore?.NotifyChanged(immediateSave: true);
                        screenPlacement?.ShowDockNotice($"{lamp.label} linked to screen!");
                    }
                }
                else
                {
                    _hasReticleHit = false;
                    if (_screenReticle != null) _screenReticle.gameObject.SetActive(false);
                }

                UpdateTether(lamp, panelOpen);
                return;
            }

            if (_screenReticle != null && _screenReticle.gameObject.activeSelf)
                _screenReticle.gameObject.SetActive(false);

            // 2. Active Lamp Placement / Move Mode
            if (IsMovingLamp)
            {
                CustomRoomLight lamp = FindCustomLight(_movingLampId);
                if (lamp == null) { CancelInteractionMode(); return; }

                isHoveringOrInteracting = true;
                if (hasRay)
                {
                    Vector3 targetPos;
                    Vector3 targetNorm = -ray.direction;
                    MRUKRoom room = mruk != null ? mruk.GetCurrentRoom() : null;
                    var filter = new LabelFilter(
                        MRUKAnchor.SceneLabels.WALL_FACE |
                        MRUKAnchor.SceneLabels.INNER_WALL_FACE |
                        MRUKAnchor.SceneLabels.CEILING |
                        MRUKAnchor.SceneLabels.FLOOR |
                        MRUKAnchor.SceneLabels.TABLE |
                        MRUKAnchor.SceneLabels.COUCH |
                        MRUKAnchor.SceneLabels.OTHER);

                    bool hitWall = false;
                    if (room != null && room.Raycast(ray, 10f, filter, out RaycastHit hit, out _))
                    {
                        float standOff = lamp.style == 2 ? 0.015f : (lamp.style == 1 ? 0.020f : 0.058f);
                        targetPos = hit.point + hit.normal * standOff;
                        targetNorm = hit.normal;
                        // For vertical sticks on the floor, raise center by half stick length so it stands cleanly on the floor!
                        if (lamp.style == 1 && lamp.orientation == 1 && hit.normal.y > 0.7f)
                        {
                            targetPos.y = hit.point.y + LightStickLength * 0.5f;
                        }
                        if (lamp.style == 1)
                        {
                            Vector3 flatN = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                            if (flatN.sqrMagnitude > 0.01f)
                                lamp.rotYawDeg = Quaternion.LookRotation(flatN.normalized, Vector3.up).eulerAngles.y;
                            else
                            {
                                Vector3 lookFlat = Vector3.ProjectOnPlane(ray.direction, Vector3.up);
                                if (lookFlat.sqrMagnitude > 0.01f)
                                    lamp.rotYawDeg = Quaternion.LookRotation(-lookFlat.normalized, Vector3.up).eulerAngles.y;
                            }
                        }
                        hitWall = Mathf.Abs(hit.normal.y) < 0.35f;
                        _lastSurfaceDist = Mathf.Clamp(hit.distance, 0.5f, 6f);
                    }
                    else
                    {
                        targetPos = ray.GetPoint(Mathf.Clamp(_lastSurfaceDist, 0.8f, 3.2f));
                    }

                    TryMagneticSnapStick(lamp, ref targetPos);
                    lamp.Position = targetPos;
                    lamp.SurfaceNormal = targetNorm;
                    hitPoint = targetPos;

                    if (_runtimes.TryGetValue(lamp.id, out LampRuntime rt))
                        ApplyLampTransform(rt, lamp);

                    if (selectDown && Time.unscaledTime >= _modeArmTime)
                    {
                        if (hitWall && recalibrator != null && recalibrator.BindToWall(targetPos, targetNorm, out string uuid, out float lx, out float ly))
                        {
                            lamp.wallAnchorUuid = uuid;
                            lamp.localWallX = lx;
                            lamp.localWallY = ly;
                            lamp.hasWallBinding = true;
                        }
                        else
                        {
                            lamp.hasWallBinding = false;
                        }
                        _movingLampId = null;
                        settingsStore?.NotifyChanged(immediateSave: true);
                        screenPlacement?.ShowDockNotice($"{lamp.label} placed!");
                    }
                }

                UpdateTether(lamp, panelOpen);
                return;
            }

            // 3. Idle hover / click-to-select placed lamps (supports both spheres and 60 cm sticks)
            if (hasRay && !blockedByUi && settingsStore != null)
            {
                float bestT = float.MaxValue;
                string bestId = null;
                Vector3 bestHit = Vector3.zero;
                List<CustomRoomLight> list = settingsStore.Current.customLights;
                for (int i = 0; i < list.Count; i++)
                {
                    CustomRoomLight lamp = list[i];
                    if (lamp == null) continue;
                    bool hit = false;
                    float t = 0f;
                    if (lamp.style == 1)
                    {
                        Vector3 axis = GetStickRotation(lamp) * Vector3.right;
                        hit = IntersectRaySegment(ray, lamp.Position - axis * (LightStickLength * 0.5f),
                            lamp.Position + axis * (LightStickLength * 0.5f), 0.055f, out t);
                    }
                    else
                    {
                        hit = IntersectRaySphere(ray, lamp.Position, LampHitRadius * lamp.orbScale, out t);
                    }
                    if (hit && t < bestT)
                    {
                        bestT = t;
                        bestId = lamp.id;
                        bestHit = ray.GetPoint(t);
                    }
                }

                if (bestId != null)
                {
                    _hoveredLampId = bestId;
                    isHoveringOrInteracting = true;
                    hitPoint = bestHit;
                    if (selectDown)
                    {
                        SelectLight(bestId, raiseSpatialEvent: true);
                    }
                }
            }

            CustomRoomLight sel = GetSelectedCustomLight();
            UpdateTether(sel, !string.IsNullOrEmpty(_selectedLightId) || panelOpen);
        }

        private void UpdateTether(CustomRoomLight lamp, bool showWhenSelected)
        {
            if (_tetherLine == null) return;
            bool show = lamp != null && lamp.linkToScreen && (IsPickingScreenPoint || IsMovingLamp || showWhenSelected);
            _tetherLine.enabled = show;
            if (!show) return;

            Vector3 start = lamp.Position;
            Vector3 end = IsPickingScreenPoint && _hasReticleHit
                ? _reticleHitPos
                : GetWorldPointOnScreen(lamp.sampleU, lamp.sampleV);
            Vector3 mid = (start + end) * 0.5f + Vector3.up * Mathf.Clamp(Vector3.Distance(start, end) * 0.14f, 0.05f, 0.35f);

            for (int i = 0; i <= TetherSegments; i++)
            {
                float t = (float)i / TetherSegments;
                float u = 1f - t;
                _tetherLine.SetPosition(i, u * u * start + 2f * u * t * mid + t * t * end);
            }

            Color c = GetCurrentCustomLightColor(lamp.id);
            if (c.maxColorComponent < 0.12f) c = new Color(0.65f, 0.55f, 1.0f, 1f);
            _tetherLine.startColor = new Color(c.r, c.g, c.b, 0.90f);
            _tetherLine.endColor = new Color(1f, 1f, 1f, 0.95f);
        }

        public int PackCustomLights(Vector4[] posRangeBuf, Vector4[] colorBuf, int startIndex, int maxTotal)
        {
            ActiveCustomLightCount = 0;
            if (settingsStore == null) return startIndex;
            AppSettings s = settingsStore.Current;
            List<CustomRoomLight> list = s.customLights;
            float dt = Time.unscaledDeltaTime;
            float animK = 1f - Mathf.Exp(-14f * dt);
            int writeIdx = startIndex;

            if (orbMaterial != null && orbMaterial.HasProperty(DepthBiasId))
                orbMaterial.SetFloat(DepthBiasId, s.depthBias);

            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight lamp = list[i];
                if (lamp == null) continue;
                if (!_runtimes.TryGetValue(lamp.id, out LampRuntime rt)) continue;

                Color target = lamp.linkToScreen
                    ? (sampler != null && sampler.HasSample ? sampler.SampleColorAtUV(lamp.sampleU, lamp.sampleV) : Color.black)
                    : lamp.FixedColor;

                if (!s.ambilightEnabled || !lamp.enabled) target = Color.black;

                float rate = Mathf.Lerp(22f, 2.5f, lamp.smoothing);
                rt.currentColor = Color.Lerp(rt.currentColor, target, 1f - Mathf.Exp(-rate * dt));

                bool isHovered = _hoveredLampId == lamp.id;
                bool isSelected = _selectedLightId == lamp.id || _movingLampId == lamp.id || _pickingLampId == lamp.id;
                rt.hoverAnim = Mathf.Lerp(rt.hoverAnim, isHovered ? 1f : 0f, animK);
                float baseScale = lamp.style == 1 ? 1.0f : lamp.orbScale;
                float targetScale = baseScale * (isHovered ? 1.08f : (isSelected ? 1.04f : 1.0f));
                rt.currentScale = Mathf.Lerp(rt.currentScale, targetScale, animK);
                rt.root.localScale = lamp.style == 1 ? Vector3.one : Vector3.one * rt.currentScale;

                if (rt.glowRenderer != null)
                {
                    rt.mpb.SetColor(LightColorId, lamp.enabled && s.ambilightEnabled ? rt.currentColor : new Color(0.16f, 0.17f, 0.20f, 1f));
                    rt.mpb.SetFloat(GlowStrengthId, lamp.enabled && s.ambilightEnabled ? lamp.glowIntensity : 0f);
                    rt.mpb.SetFloat(HoverAmountId, rt.hoverAnim);
                    rt.mpb.SetFloat(SelectedAmountId, isSelected ? 1f : 0f);
                    rt.glowRenderer.SetPropertyBlock(rt.mpb);
                }

                if (s.ambilightEnabled && lamp.enabled && lamp.throwRange >= 0.05f && writeIdx < maxTotal)
                {
                    Vector3 lp = lamp.Position;
                    if (lamp.style == 2) lp += lamp.SurfaceNormal * 0.14f;
                    posRangeBuf[writeIdx] = new Vector4(lp.x, lp.y, lp.z, lamp.throwRange);
                    Color lin = rt.currentColor.linear;
                    float intensity = lamp.glowIntensity * 1.45f;
                    colorBuf[writeIdx] = new Vector4(lin.r * intensity, lin.g * intensity, lin.b * intensity, 1f);
                    writeIdx++;
                    ActiveCustomLightCount++;
                }
            }

            return writeIdx;
        }

        private Vector3 GetScreenForwardAtUV(float u)
        {
            if (screenPlacement == null || screenPlacement.ScreenRoot == null) return Vector3.forward;
            Transform sr = screenPlacement.ScreenRoot;
            if (settingsStore != null && settingsStore.Current.curvedScreen)
            {
                float w = screenPlacement.ScreenWidthMeters;
                float r = Mathf.Max(settingsStore.Current.curveRadiusMeters, w * 0.75f);
                float theta = (Mathf.Clamp01(u) - 0.5f) * (w / r);
                return sr.TransformDirection(new Vector3(Mathf.Sin(theta), 0f, Mathf.Cos(theta))).normalized;
            }
            return sr.forward;
        }

        public Vector3 GetWorldPointOnScreen(float u, float v)
        {
            if (screenPlacement == null || screenPlacement.ScreenRoot == null) return Vector3.forward * 2f;
            Transform sr = screenPlacement.ScreenRoot;
            float w = screenPlacement.ScreenWidthMeters;
            float h = screenPlacement.ScreenHeightMeters;
            float cu = Mathf.Clamp01(u);
            float cv = Mathf.Clamp01(v);
            float ly = (cv - 0.5f) * h;

            if (settingsStore != null && settingsStore.Current.curvedScreen)
            {
                float r = Mathf.Max(settingsStore.Current.curveRadiusMeters, w * 0.75f);
                float theta = (cu - 0.5f) * (w / r);
                return sr.TransformPoint(new Vector3(r * Mathf.Sin(theta), ly, -r * (1f - Mathf.Cos(theta))));
            }
            return sr.TransformPoint(new Vector3((cu - 0.5f) * w, ly, 0f));
        }

        public bool TryRaycastScreenUV(Ray ray, out Vector2 uv, out Vector3 worldHit)
        {
            uv = new Vector2(0.5f, 0.5f);
            worldHit = Vector3.zero;
            if (screenPlacement == null || screenPlacement.ScreenRoot == null) return false;

            Transform sr = screenPlacement.ScreenRoot;
            float w = screenPlacement.ScreenWidthMeters;
            float h = screenPlacement.ScreenHeightMeters;
            bool curved = settingsStore != null && settingsStore.Current.curvedScreen;

            if (!curved)
            {
                var plane = new Plane(-sr.forward, sr.position);
                if (!plane.Raycast(ray, out float enter) || enter <= 0.05f || enter > 12f) return false;
                Vector3 hit = ray.GetPoint(enter);
                Vector3 local = sr.InverseTransformPoint(hit);
                float u = local.x / w + 0.5f;
                float v = local.y / h + 0.5f;
                if (u < 0f || u > 1f || v < 0f || v > 1f) return false;
                uv = new Vector2(u, v);
                worldHit = hit;
                return true;
            }

            float r = Mathf.Max(settingsStore.Current.curveRadiusMeters, w * 0.75f);
            float halfArc = (w / r) * 0.5f;
            Vector3 lo = sr.InverseTransformPoint(ray.origin);
            Vector3 ld = sr.InverseTransformDirection(ray.direction);
            Vector2 oc = new Vector2(lo.x, lo.z + r);
            Vector2 d = new Vector2(ld.x, ld.z);
            float a = d.x * d.x + d.y * d.y;
            if (a < 1e-6f) return false;
            float b = 2f * (oc.x * d.x + oc.y * d.y);
            float c = oc.x * oc.x + oc.y * oc.y - r * r;
            float disc = b * b - 4f * a * c;
            if (disc < 0f) return false;

            float sqrtD = Mathf.Sqrt(disc);
            float[] candidates = { (-b + sqrtD) / (2f * a), (-b - sqrtD) / (2f * a) };
            float bestT = float.MaxValue;
            Vector2 bestUv = Vector2.zero;
            Vector3 bestLocal = Vector3.zero;
            bool found = false;

            for (int i = 0; i < 2; i++)
            {
                float t = candidates[i];
                if (t <= 0.05f || t > 12f || t >= bestT) continue;
                Vector3 lp = lo + ld * t;
                float v = lp.y / h + 0.5f;
                if (v < 0f || v > 1f) continue;
                float theta = Mathf.Atan2(lp.x, lp.z + r);
                if (Mathf.Abs(theta) > halfArc) continue;
                bestT = t;
                bestUv = new Vector2((theta / (2f * halfArc)) + 0.5f, v);
                bestLocal = lp;
                found = true;
            }

            if (!found) return false;
            uv = bestUv;
            worldHit = sr.TransformPoint(bestLocal);
            return true;
        }

        private static bool IntersectRaySphere(Ray ray, Vector3 center, float radius, out float tHit)
        {
            Vector3 oc = ray.origin - center;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f) { tHit = 0f; return false; }
            float sqrtD = Mathf.Sqrt(disc);
            float t = -b - sqrtD;
            if (t < 0.05f) t = -b + sqrtD;
            if (t < 0.05f || t > 10f) { tHit = 0f; return false; }
            tHit = t;
            return true;
        }

        private static bool IntersectRaySegment(Ray ray, Vector3 a, Vector3 b, float radius, out float tHit)
        {
            // Sample 5 points along the 60 cm stick for fast, reliable XR ray-picking
            tHit = float.MaxValue;
            bool hitAny = false;
            for (int i = 0; i <= 4; i++)
            {
                Vector3 pt = Vector3.Lerp(a, b, i * 0.25f);
                if (IntersectRaySphere(ray, pt, radius, out float t) && t < tHit)
                {
                    tHit = t;
                    hitAny = true;
                }
            }
            return hitAny;
        }
    }
}
