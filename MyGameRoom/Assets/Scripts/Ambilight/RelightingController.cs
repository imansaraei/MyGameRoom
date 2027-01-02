using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using CineHDMI.Core;
using CineHDMI.Screen;
using UnityEngine;
using UnityEngine.Rendering;

namespace CineHDMI.Ambilight
{
    /// <summary>
    /// F-016: Drives MRUK EffectMesh relighting with dynamic screen-edge Ambilight points
    /// (default 4: TL, TR, BR, BL; user can add/slide/remove up to 24 total with custom lamps).
    /// Compiled into 4 static unrolled shader tiers (4 / 8 / 14 / 24) for smooth Quest 3 FPS.
    /// </summary>
    public sealed class RelightingController : MonoBehaviour
    {
        private static readonly int DepthBiasId = Shader.PropertyToID("_EnvironmentDepthBias");
        private static readonly int PosRangeArrayId = Shader.PropertyToID("_AmbilightPosRange");
        private static readonly int ColorArrayId = Shader.PropertyToID("_AmbilightColor");

        private const string KeywordTier8 = "LIGHT_TIER_8";
        private const string KeywordTier14 = "LIGHT_TIER_14";
        private const string KeywordTier24 = "LIGHT_TIER_24";

        [SerializeField] private EffectMesh effectMesh;
        [SerializeField] private Material relightingMaterial;
        [SerializeField] private Transform screenRoot;
        [SerializeField] private AmbilightSampler sampler;
        [SerializeField] private RoomLightManager roomLightManager;
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;

        private readonly List<Color> _edgeCurrentColors = new List<Color>(24);
        private readonly List<GameObject> _edgeMarkers = new List<GameObject>(24);
        private readonly List<MaterialPropertyBlock> _markerMpbs = new List<MaterialPropertyBlock>(24);
        private readonly Vector4[] _posRangeBuf = new Vector4[RoomLightManager.MaxTotalLights];
        private readonly Vector4[] _colorBuf = new Vector4[RoomLightManager.MaxTotalLights];

        private Mesh _markerMesh;
        private Material _markerMat;
        private bool _loggedMeshSpawn;
        private int _activeLightTier = -1; // 0=4, 1=8, 2=14, 3=24

        public int ActiveScreenLightCount { get; private set; }
        public int ActiveTotalLightCount { get; private set; }
        public int ActiveTierCap => _activeLightTier == 3 ? 24 : (_activeLightTier == 2 ? 14 : (_activeLightTier == 1 ? 8 : 4));

        public string StatusLabel
        {
            get
            {
                if (settingsStore == null || !settingsStore.Current.ambilightEnabled)
                    return "Off (GPU Saved)";
                if (screenPlacement != null && !screenPlacement.IsRoomLoaded)
                    return "No Room Scan";
                if (effectMesh != null && effectMesh.EffectMeshObjects.Count == 0)
                    return "Waiting for Room Mesh...";
                int orbs = roomLightManager != null ? roomLightManager.ActiveCustomLightCount : 0;
                return orbs > 0
                    ? $"Active · {ActiveScreenLightCount} Edge + {orbs} Fixtures"
                    : $"Active · {ActiveScreenLightCount} Edge Points ({ActiveTierCap}-slot tier)";
            }
        }

        public Color GetCurrentLightColor(int index)
        {
            if (index < 0 || index >= _edgeCurrentColors.Count) return Color.black;
            return _edgeCurrentColors[index];
        }

        public Color SampleRoomLightAt(Vector3 worldPos, Vector3 normal)
        {
            if (ActiveTotalLightCount <= 0 || settingsStore == null || !settingsStore.Current.ambilightEnabled)
                return Color.black;

            Vector3 n = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.back;
            float r = 0f, g = 0f, b = 0f;
            int count = Mathf.Min(ActiveTotalLightCount, _posRangeBuf.Length);

            for (int i = 0; i < count; i++)
            {
                Vector4 pr = _posRangeBuf[i];
                float range = Mathf.Max(pr.w, 0.1f);
                Vector3 toLight = new Vector3(pr.x - worldPos.x, pr.y - worldPos.y, pr.z - worldPos.z);
                float distSq = toLight.sqrMagnitude;
                float invRange = 1f / range;
                float ratio = distSq * (invRange * invRange);
                float win = Mathf.Clamp01(1f - ratio * ratio);
                if (win <= 0.001f) continue;

                float atten = (win * win) / (distSq + 0.28f);
                float invDist = 1f / Mathf.Sqrt(Mathf.Max(distSq, 1e-4f));
                float ndotl = Mathf.Clamp01(Vector3.Dot(n, toLight * invDist));
                float w = atten * ndotl;
                Vector4 lc = _colorBuf[i];
                r += lc.x * w;
                g += lc.y * w;
                b += lc.z * w;
            }

            float scale = 0.95f * 0.36f;
            r *= scale; g *= scale; b *= scale;
            float maxC = Mathf.Max(r, Mathf.Max(g, b));
            if (maxC < 0.004f) return Color.black;
            float tm = maxC / (1f + maxC * 1.15f);
            float gain = tm / maxC;
            return new Color(Mathf.Clamp01(r * gain), Mathf.Clamp01(g * gain), Mathf.Clamp01(b * gain), 1f);
        }

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (sampler == null) sampler = FindFirstObjectByType<AmbilightSampler>();
            if (roomLightManager == null) roomLightManager = FindFirstObjectByType<RoomLightManager>();
            if (effectMesh == null) effectMesh = FindFirstObjectByType<EffectMesh>(FindObjectsInactive.Include);

            if (effectMesh != null)
            {
                effectMesh.CastShadow = false;
                effectMesh.Labels =
                    MRUKAnchor.SceneLabels.WALL_FACE |
                    MRUKAnchor.SceneLabels.INNER_WALL_FACE |
                    MRUKAnchor.SceneLabels.CEILING |
                    MRUKAnchor.SceneLabels.FLOOR;
                effectMesh.CutHoles =
                    MRUKAnchor.SceneLabels.DOOR_FRAME |
                    MRUKAnchor.SceneLabels.WINDOW_FRAME;
            }

            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _markerMesh = Instantiate(tmp.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tmp);
            Shader sh = Shader.Find("MyGameRoom/RoomLightOrb") ?? Shader.Find("Universal Render Pipeline/Unlit");
            _markerMat = new Material(sh);
        }

        private void OnDestroy()
        {
            if (_markerMesh != null) Destroy(_markerMesh);
            if (_markerMat != null) Destroy(_markerMat);
        }

        private void Start()
        {
            ApplyEnabledState(settingsStore == null || settingsStore.Current.ambilightEnabled);
        }

        public Vector3 GetEdgeLightWorldPosition(ScreenEdgeLight edge, float pad = 0.05f, float zForward = -0.18f)
        {
            Transform sr = screenRoot != null ? screenRoot : (screenPlacement != null ? screenPlacement.ScreenRoot : transform);
            float w = screenPlacement != null ? screenPlacement.ScreenWidthMeters : 2.2f;
            float h = screenPlacement != null ? screenPlacement.ScreenHeightMeters : 1.2375f;
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;

            Vector2 np = ScreenEdgeLight.GetSlotNormalizedPos(edge.slotIndex);
            float lx = np.x * (halfW + pad);
            float ly = np.y * (halfH + pad);

            if (settingsStore != null && settingsStore.Current.curvedScreen)
            {
                float r = Mathf.Max(settingsStore.Current.curveRadiusMeters, w * 0.75f);
                float theta = Mathf.Clamp(lx, -(halfW + pad), halfW + pad) / r;
                float cx = r * Mathf.Sin(theta);
                float cz = -r * (1f - Mathf.Cos(theta)) + zForward;
                return sr.TransformPoint(new Vector3(cx, ly, cz));
            }
            return sr.TransformPoint(new Vector3(lx, ly, zForward));
        }

        private static float GetEdgeSideRange(AppSettings s, ScreenEdgeLight edge)
        {
            if (!s.perSideAmbilightRange) return s.ambilightRange;
            int slot = edge.slotIndex;
            if (slot <= 3) return s.ambilightRangeTop;
            if (slot <= 6) return s.ambilightRangeRight;
            if (slot <= 10) return s.ambilightRangeBottom;
            return s.ambilightRangeLeft;
        }

        private void EnsureEdgeBuffers(int count)
        {
            while (_edgeCurrentColors.Count < count) _edgeCurrentColors.Add(Color.black);
            while (_edgeMarkers.Count < count)
            {
                var go = new GameObject($"EdgeMarker_{_edgeMarkers.Count}");
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * 0.042f;
                go.AddComponent<MeshFilter>().sharedMesh = _markerMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _markerMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _edgeMarkers.Add(go);
                _markerMpbs.Add(new MaterialPropertyBlock());
            }
            for (int i = count; i < _edgeMarkers.Count; i++)
            {
                if (_edgeMarkers[i] != null && _edgeMarkers[i].activeSelf) _edgeMarkers[i].SetActive(false);
            }
        }

        private void Update()
        {
            if (settingsStore == null) return;
            AppSettings s = settingsStore.Current;
            s.EnsureLightsInitialized();

            if (!_loggedMeshSpawn && effectMesh != null && effectMesh.EffectMeshObjects.Count > 0)
            {
                _loggedMeshSpawn = true;
                effectMesh.CastShadow = false;
                Debug.Log($"[RelightingController] EffectMesh active with {effectMesh.EffectMeshObjects.Count} room surfaces (castShadows=false)");
            }

            ApplyEnabledState(s.ambilightEnabled);
            if (!s.ambilightEnabled)
            {
                ActiveScreenLightCount = 0;
                ActiveTotalLightCount = 0;
                ApplyLightTierKeyword(0);
                EnsureEdgeBuffers(0);
                roomLightManager?.PackCustomLights(_posRangeBuf, _colorBuf, 0, RoomLightManager.MaxTotalLights);
                return;
            }

            if (relightingMaterial != null && relightingMaterial.HasProperty(DepthBiasId))
            {
                relightingMaterial.SetFloat(DepthBiasId, s.depthBias);
            }

            List<ScreenEdgeLight> edges = s.screenEdgeLights;
            EnsureEdgeBuffers(edges.Count);

            float dt = Time.unscaledDeltaTime;
            int writeIdx = 0;
            int activeScreen = 0;
            bool showMarkers = s.showEdgePointMarkers;

            for (int i = 0; i < edges.Count; i++)
            {
                ScreenEdgeLight edge = edges[i];
                if (edge == null || !edge.enabled)
                {
                    _edgeCurrentColors[i] = Color.black;
                    if (_edgeMarkers[i].activeSelf) _edgeMarkers[i].SetActive(false);
                    continue;
                }

                Vector2 uv = edge.GetSampleUV();
                Color target = (sampler != null && sampler.HasSample) ? sampler.SampleColorAtUV(uv.x, uv.y) : Color.black;
                float smoothVal = edge.useCustom ? edge.smoothing : s.ambilightSmoothing;
                float rate = Mathf.Lerp(22f, 2.5f, smoothVal);
                float blend = 1f - Mathf.Exp(-rate * dt);
                Color blended = Color.Lerp(_edgeCurrentColors[i], target, blend);
                _edgeCurrentColors[i] = blended;

                Vector3 lp = GetEdgeLightWorldPosition(edge, pad: 0.05f, zForward: -0.18f);
                float intensity = (edge.useCustom ? edge.glowIntensity : s.ambilightIntensity) * 1.45f;
                float range = edge.useCustom ? edge.throwRange : (s.perSideAmbilightRange ? GetEdgeSideRange(s, edge) : s.ambilightRange);

                if (showMarkers)
                {
                    // Place visual edge dot right on the TV bezel perimeter (zero parallax drift!)
                    Vector3 dotPos = GetEdgeLightWorldPosition(edge, pad: 0.025f, zForward: -0.014f);
                    bool isSelected = roomLightManager != null && roomLightManager.IsScreenLightSelected(out int selSlot) && selSlot == edge.slotIndex;
                    _edgeMarkers[i].SetActive(true);
                    _edgeMarkers[i].transform.position = dotPos;
                    _edgeMarkers[i].transform.localScale = Vector3.one * (isSelected ? 0.056f : 0.042f);
                    var mr = _edgeMarkers[i].GetComponent<MeshRenderer>();
                    var mpb = _markerMpbs[i];
                    mpb.SetColor("_LightColor", blended.maxColorComponent > 0.05f ? blended : new Color(0.55f, 0.72f, 1f, 1f));
                    mpb.SetFloat("_GlowStrength", isSelected ? 1.55f : 1.15f);
                    mpb.SetFloat("_SelectedAmount", isSelected ? 0.85f : 0.30f);
                    mr.SetPropertyBlock(mpb);
                }
                else if (_edgeMarkers[i].activeSelf)
                {
                    _edgeMarkers[i].SetActive(false);
                }

                if (range < 0.05f || intensity < 0.01f || writeIdx >= RoomLightManager.MaxTotalLights)
                    continue;

                _posRangeBuf[writeIdx] = new Vector4(lp.x, lp.y, lp.z, range);
                Color lin = blended.linear;
                _colorBuf[writeIdx] = new Vector4(lin.r * intensity, lin.g * intensity, lin.b * intensity, 1f);
                writeIdx++;
                activeScreen++;
            }

            ActiveScreenLightCount = activeScreen;
            if (roomLightManager != null)
            {
                writeIdx = roomLightManager.PackCustomLights(_posRangeBuf, _colorBuf, writeIdx, RoomLightManager.MaxTotalLights);
            }
            ActiveTotalLightCount = writeIdx;
            int tierCap = ApplyLightTierKeyword(ActiveTotalLightCount);

            for (int i = writeIdx; i < tierCap; i++)
            {
                _posRangeBuf[i] = new Vector4(0f, 0f, 0f, 0.1f);
                _colorBuf[i] = Vector4.zero;
            }

            if (relightingMaterial != null)
            {
                relightingMaterial.SetVectorArray(PosRangeArrayId, _posRangeBuf);
                relightingMaterial.SetVectorArray(ColorArrayId, _colorBuf);
            }
        }

        private int ApplyLightTierKeyword(int totalActiveLights)
        {
            int tier = totalActiveLights > 14 ? 3 : (totalActiveLights > 8 ? 2 : (totalActiveLights > 4 ? 1 : 0));
            if (relightingMaterial != null && tier != _activeLightTier)
            {
                _activeLightTier = tier;
                relightingMaterial.DisableKeyword(KeywordTier8);
                relightingMaterial.DisableKeyword(KeywordTier14);
                relightingMaterial.DisableKeyword(KeywordTier24);
                if (tier == 1) relightingMaterial.EnableKeyword(KeywordTier8);
                else if (tier == 2) relightingMaterial.EnableKeyword(KeywordTier14);
                else if (tier == 3) relightingMaterial.EnableKeyword(KeywordTier24);
            }
            return tier == 3 ? 24 : (tier == 2 ? 14 : (tier == 1 ? 8 : 4));
        }

        private void ApplyEnabledState(bool enabledState)
        {
            if (effectMesh != null && effectMesh.HideMesh == enabledState)
            {
                effectMesh.HideMesh = !enabledState;
            }
        }
    }
}
