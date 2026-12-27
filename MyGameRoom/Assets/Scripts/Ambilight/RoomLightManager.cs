using System;
using System.Collections.Generic;
using CineHDMI.Core;
using CineHDMI.Screen;
using CineHDMI.UI;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace CineHDMI.Ambilight
{
    /// <summary>
    /// Manages up to 14 placeable glowing Orbs, Bulbs, and Wall Pucks around the room.
    /// Each lamp can either link to any arbitrary point on the live HDMI screen (with a
    /// live Bezier tether preview) or emit a fixed mood color, and has its own throw,
    /// glow intensity, and color smoothing settings.
    /// </summary>
    public sealed class RoomLightManager : MonoBehaviour
    {
        public const int MaxCustomLights = 14;
        public const int MaxTotalLights = 24;
        public const string ScreenLightPrefix = "screen_";

        private const float LampHitRadius = 0.085f;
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
            public GameObject socketObj;
            public MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            public Color currentColor = Color.black;
            public float hoverAnim;
            public float currentScale = 1f;
        }

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private AmbilightSampler sampler;
        [SerializeField] private Material orbMaterial;
        [SerializeField] private MRUK mruk;

        private readonly Dictionary<string, LampRuntime> _runtimes = new Dictionary<string, LampRuntime>();
        private readonly List<string> _staleIds = new List<string>(16);

        private Mesh _sphereMesh;
        private Mesh _cylinderMesh;
        private Material _socketMat;
        private Material _reticleMat;
        private LineRenderer _tetherLine;
        private Transform _screenReticle;
        private MeshRenderer _screenReticleRenderer;

        private string _selectedLightId = "screen_0";
        private string _hoveredLampId;
        private string _movingLampId;
        private string _pickingLampId;
        private bool _panelOpen;
        private float _modeArmTime;
        private bool _hasReticleHit;
        private Vector3 _reticleHitPos;
        private Vector2 _reticleHitUv;
        private float _lastSurfaceDist = 1.6f;

        public string SelectedLightId => _selectedLightId;
        public bool IsMovingLamp => !string.IsNullOrEmpty(_movingLampId);
        public bool IsPickingScreenPoint => !string.IsNullOrEmpty(_pickingLampId);
        public bool IsInteracting => IsMovingLamp || IsPickingScreenPoint;
        public int CustomLightCount => settingsStore != null ? settingsStore.Current.customLights.Count : 0;
        public int ActiveCustomLightCount { get; private set; }

        public event Action<string> OnSelectionChanged;
        public event Action OnLightsListChanged;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (sampler == null) sampler = FindFirstObjectByType<AmbilightSampler>();
            if (mruk == null) mruk = FindFirstObjectByType<MRUK>();

            CreateSharedAssets();
            SyncVisualsFromSettings();
        }

        private void OnDestroy()
        {
            if (_sphereMesh != null) Destroy(_sphereMesh);
            if (_cylinderMesh != null) Destroy(_cylinderMesh);
            if (_socketMat != null) Destroy(_socketMat);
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

            if (orbMaterial == null)
            {
                Shader sh = Shader.Find("MyGameRoom/RoomLightOrb") ?? Shader.Find("Universal Render Pipeline/Unlit");
                orbMaterial = new Material(sh);
            }

            Shader unlitSh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _socketMat = new Material(unlitSh) { color = new Color(0.11f, 0.12f, 0.15f, 1f) };

            Shader spriteSh = Shader.Find("Sprites/Default") ?? unlitSh;
            _reticleMat = new Material(spriteSh) { mainTexture = UiSkinGenerator.RingCursorSprite.texture, color = Color.white };

            // Luminous Bezier tether connecting a screen-linked orb to its sampled point on the screen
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

            // Ring reticle that floats on the screen surface while picking a sample point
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

        public void SelectLight(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (_selectedLightId == id) return;
            _selectedLightId = id;
            OnSelectionChanged?.Invoke(_selectedLightId);
        }

        public bool IsScreenLightSelected(out int zoneIndex)
        {
            zoneIndex = -1;
            if (string.IsNullOrEmpty(_selectedLightId) || !_selectedLightId.StartsWith(ScreenLightPrefix))
                return false;
            return int.TryParse(_selectedLightId.Substring(ScreenLightPrefix.Length), out zoneIndex)
                   && zoneIndex >= 0 && zoneIndex < AmbilightSampler.ZoneCount;
        }

        public CustomRoomLight GetSelectedCustomLight()
        {
            return FindCustomLight(_selectedLightId);
        }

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

        public CustomRoomLight AddLamp(int style)
        {
            if (settingsStore == null) return null;
            List<CustomRoomLight> list = settingsStore.Current.customLights;
            if (list.Count >= MaxCustomLights)
            {
                screenPlacement?.ShowDockNotice($"Max {MaxCustomLights} custom lamps reached");
                return null;
            }

            string prefix = style == 1 ? "Bulb" : (style == 2 ? "Puck" : "Orb");
            int nextNum = list.Count + 1;
            Vector3 spawnPos = new Vector3(0f, 1.35f, 1.6f);
            Vector3 spawnNorm = Vector3.up;
            Camera cam = Camera.main;
            if (cam != null)
            {
                spawnPos = cam.transform.position + cam.transform.forward * 1.35f;
                spawnNorm = -cam.transform.forward;
            }

            var lamp = new CustomRoomLight
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 10),
                label = $"{prefix} {nextNum}",
                style = Mathf.Clamp(style, 0, 2),
                enabled = true,
                linkToScreen = true,
                sampleU = 0.5f,
                sampleV = 0.5f,
                throwRange = 3.2f,
                glowIntensity = 1.35f,
                smoothing = 0.22f
            };
            lamp.Position = spawnPos;
            lamp.SurfaceNormal = spawnNorm;
            lamp.Clamp();

            list.Add(lamp);
            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();

            _selectedLightId = lamp.id;
            OnSelectionChanged?.Invoke(_selectedLightId);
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
                if (list[i] != null && list[i].id == id)
                {
                    list.RemoveAt(i);
                    break;
                }
            }

            if (_selectedLightId == id)
            {
                _selectedLightId = list.Count > 0 ? list[0].id : "screen_0";
            }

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
            _selectedLightId = id;
            OnSelectionChanged?.Invoke(_selectedLightId);
            screenPlacement?.ShowDockNotice("Aim at any wall/surface & Pinch (or [B] Cancel)");
        }

        public void StartPickScreenPoint(string id)
        {
            CustomRoomLight lamp = FindCustomLight(id);
            if (lamp == null) return;
            lamp.linkToScreen = true;
            _movingLampId = null;
            _pickingLampId = id;
            _modeArmTime = Time.unscaledTime + ModeArmDelay;
            _selectedLightId = id;
            settingsStore?.NotifyChanged(immediateSave: true);
            OnSelectionChanged?.Invoke(_selectedLightId);
            screenPlacement?.ShowDockNotice("Point at the TV screen & Pinch to link (or [B] Cancel)");
        }

        public void CancelInteractionMode()
        {
            _movingLampId = null;
            _pickingLampId = null;
            _hasReticleHit = false;
            if (_screenReticle != null) _screenReticle.gameObject.SetActive(false);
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
                {
                    Destroy(rt.root.gameObject);
                }
                _runtimes.Remove(_staleIds[i]);
            }

            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight lamp = list[i];
                if (lamp == null || string.IsNullOrEmpty(lamp.id)) continue;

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

            GameObject socketGo = null;
            if (lamp.style == 1) // Bulb with dark metallic socket base
            {
                mf.sharedMesh = _sphereMesh;
                glowGo.transform.localScale = Vector3.one * 0.088f;
                glowGo.transform.localPosition = new Vector3(0f, 0.022f, 0f);

                socketGo = new GameObject("Socket");
                socketGo.transform.SetParent(rootGo.transform, false);
                socketGo.transform.localPosition = new Vector3(0f, -0.026f, 0f);
                socketGo.transform.localScale = new Vector3(0.036f, 0.022f, 0.036f);
                var smf = socketGo.AddComponent<MeshFilter>();
                smf.sharedMesh = _cylinderMesh;
                var smr = socketGo.AddComponent<MeshRenderer>();
                smr.sharedMaterial = _socketMat;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false;
            }
            else if (lamp.style == 2) // Wall Puck (flattened luminous disc)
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
                glowRenderer = mr,
                socketObj = socketGo
            };
        }

        private static void ApplyLampTransform(LampRuntime rt, CustomRoomLight lamp)
        {
            if (rt == null || rt.root == null) return;
            rt.root.position = lamp.Position;
            if (lamp.style == 2) // Align puck flat against surface normal
            {
                Vector3 n = lamp.SurfaceNormal;
                rt.root.rotation = Quaternion.FromToRotation(Vector3.up, n);
            }
            else
            {
                rt.root.rotation = Quaternion.identity;
            }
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
                    _reticleHitUv = uv;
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
            {
                _screenReticle.gameObject.SetActive(false);
            }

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

                    if (room != null && room.Raycast(ray, 10f, filter, out RaycastHit hit, out _))
                    {
                        float standOff = lamp.style == 2 ? 0.015f : 0.058f;
                        targetPos = hit.point + hit.normal * standOff;
                        targetNorm = hit.normal;
                        _lastSurfaceDist = Mathf.Clamp(hit.distance, 0.5f, 6f);
                    }
                    else
                    {
                        targetPos = ray.GetPoint(Mathf.Clamp(_lastSurfaceDist, 0.8f, 3.2f));
                    }

                    lamp.Position = targetPos;
                    lamp.SurfaceNormal = targetNorm;
                    hitPoint = targetPos;

                    if (_runtimes.TryGetValue(lamp.id, out LampRuntime rt))
                    {
                        ApplyLampTransform(rt, lamp);
                    }

                    if (selectDown && Time.unscaledTime >= _modeArmTime)
                    {
                        _movingLampId = null;
                        settingsStore?.NotifyChanged(immediateSave: true);
                        screenPlacement?.ShowDockNotice($"{lamp.label} placed!");
                    }
                }

                UpdateTether(lamp, panelOpen);
                return;
            }

            // 3. Idle hover / click-to-select placed lamps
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
                    if (IntersectRaySphere(ray, lamp.Position, LampHitRadius * lamp.orbScale, out float t) && t < bestT)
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
                        SelectLight(bestId);
                    }
                }
            }

            // Show subtle tether for selected screen-linked lamp whenever the Settings Menu is open
            CustomRoomLight sel = GetSelectedCustomLight();
            UpdateTether(sel, panelOpen);
        }

        private void UpdateTether(CustomRoomLight lamp, bool panelOpen)
        {
            if (_tetherLine == null) return;
            bool show = lamp != null && lamp.linkToScreen && (IsPickingScreenPoint || IsMovingLamp || panelOpen);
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
                Vector3 p = u * u * start + 2f * u * t * mid + t * t * end;
                _tetherLine.SetPosition(i, p);
            }

            Color c = GetCurrentCustomLightColor(lamp.id);
            if (c.maxColorComponent < 0.12f) c = new Color(0.65f, 0.55f, 1.0f, 1f);
            _tetherLine.startColor = new Color(c.r, c.g, c.b, 0.90f);
            _tetherLine.endColor = new Color(1f, 1f, 1f, 0.95f);
        }

        /// <summary>Updates all custom lamp visuals and packs active lights into the unified 24-slot shader buffer.</summary>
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
            {
                orbMaterial.SetFloat(DepthBiasId, s.depthBias);
            }

            for (int i = 0; i < list.Count; i++)
            {
                CustomRoomLight lamp = list[i];
                if (lamp == null) continue;
                if (!_runtimes.TryGetValue(lamp.id, out LampRuntime rt)) continue;

                Color target = lamp.linkToScreen
                    ? (sampler != null && sampler.HasSample ? sampler.SampleColorAtUV(lamp.sampleU, lamp.sampleV) : Color.black)
                    : lamp.FixedColor;

                if (!s.ambilightEnabled || !lamp.enabled)
                {
                    target = Color.black;
                }

                float rate = Mathf.Lerp(22f, 2.5f, lamp.smoothing);
                float blend = 1f - Mathf.Exp(-rate * dt);
                rt.currentColor = Color.Lerp(rt.currentColor, target, blend);

                bool isHovered = _hoveredLampId == lamp.id;
                bool isSelected = (_panelOpen && _selectedLightId == lamp.id) || _movingLampId == lamp.id || _pickingLampId == lamp.id;
                rt.hoverAnim = Mathf.Lerp(rt.hoverAnim, isHovered ? 1f : 0f, animK);
                float targetScale = lamp.orbScale * (isHovered ? 1.18f : (isSelected ? 1.08f : 1.0f));
                rt.currentScale = Mathf.Lerp(rt.currentScale, targetScale, animK);
                rt.root.localScale = Vector3.one * rt.currentScale;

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
                    // For wall pucks push emitter slightly off wall so dot(N, L) stays positive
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
                Vector3 localFwd = new Vector3(Mathf.Sin(theta), 0f, Mathf.Cos(theta));
                return sr.TransformDirection(localFwd).normalized;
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
                float lx = r * Mathf.Sin(theta);
                float lz = -r * (1f - Mathf.Cos(theta));
                return sr.TransformPoint(new Vector3(lx, ly, lz));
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

            // Curved cylindrical screen intersection in screen-local space (axis at (0, *, -r))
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
    }
}
