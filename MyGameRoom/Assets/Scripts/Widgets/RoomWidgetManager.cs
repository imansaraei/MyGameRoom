using System;
using System.Collections.Generic;
using CineHDMI.Core;
using CineHDMI.Screen;
using CineHDMI.UI;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CineHDMI.Widgets
{
    /// <summary>
    /// F-010, F-012, F-015: Spatial Room Widgets system (Clock & Battery widgets) rendered as
    /// sleek 1.0 cm Apple frosted-glass slabs hangable on walls or floating anywhere in the room.
    /// Implements ISpatialSelectable so orbs appear ONLY while selected.
    /// </summary>
    public sealed class RoomWidgetManager : MonoBehaviour, ISpatialSelectable
    {
        public const int MaxWidgets = 8;
        private const float BaseWidth = 0.44f;
        private const float BaseHeight = 0.19f;
        private const float GlassThickness = 0.010f;
        private const float GlassBevel = 0.0015f;

        private sealed class WidgetRuntime
        {
            public string id;
            public int type;
            public Transform root;
            public MeshFilter glassFilter;
            public Mesh glassMesh;
            public Text titleText;
            public Text primaryText;
            public Text secondaryText;
        }

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private PowerTelemetryReader powerTelemetry;
        [SerializeField] private RoomAnchorRecalibrator recalibrator;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private Material glassMaterial;
        [SerializeField] private MRUK mruk;
        [SerializeField] private Font font;

        private readonly Dictionary<string, WidgetRuntime> _runtimes = new Dictionary<string, WidgetRuntime>();
        private readonly List<string> _staleIds = new List<string>(8);

        private string _selectedWidgetId = string.Empty;
        private string _placingWidgetId = string.Empty;
        private float _modeArmTime;
        private float _nextTextRefresh;

        // ISpatialSelectable
        public SpatialSelectableKind SelectableKind
        {
            get
            {
                RoomWidgetData w = GetSelectedWidget();
                if (w == null) return SpatialSelectableKind.None;
                return w.widgetType == 1 ? SpatialSelectableKind.BatteryWidget : SpatialSelectableKind.ClockWidget;
            }
        }
        public string SelectedItemId => _selectedWidgetId;
        public string SelectedDisplayName => GetSelectedWidget()?.label ?? "Widget";
        public bool IsPlacingWidget => !string.IsNullOrEmpty(_placingWidgetId);
        public int WidgetCount => settingsStore != null ? settingsStore.Current.roomWidgets.Count : 0;

        public event Action<string> OnSelectionChanged;
        public event Action OnWidgetsListChanged;
        public event Action<ISpatialSelectable> OnSpatialSelected;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (powerTelemetry == null) powerTelemetry = FindFirstObjectByType<PowerTelemetryReader>();
            if (recalibrator == null) recalibrator = FindFirstObjectByType<RoomAnchorRecalibrator>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (mruk == null) mruk = FindFirstObjectByType<MRUK>();
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (glassMaterial == null)
            {
                Shader sh = Shader.Find("CineHDMI/SpatialGlassPanel") ?? Shader.Find("Universal Render Pipeline/Unlit");
                glassMaterial = new Material(sh);
            }
            SyncVisualsFromSettings();
        }

        private void OnEnable()
        {
            if (recalibrator != null) recalibrator.OnRoomRecalibrated += RecalibrateAllWidgets;
        }

        private void OnDisable()
        {
            if (recalibrator != null) recalibrator.OnRoomRecalibrated -= RecalibrateAllWidgets;
        }

        private void OnDestroy()
        {
            foreach (var rt in _runtimes.Values)
            {
                if (rt?.glassMesh != null) Destroy(rt.glassMesh);
            }
        }

        public RoomWidgetData GetSelectedWidget() => FindWidget(_selectedWidgetId);

        public RoomWidgetData FindWidget(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return null;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].id == id) return list[i];
            }
            return null;
        }

        public RoomWidgetData AddWidget(int widgetType)
        {
            if (settingsStore == null) return null;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            if (list.Count >= MaxWidgets)
            {
                screenPlacement?.ShowDockNotice($"Max {MaxWidgets} widgets reached");
                return null;
            }

            Vector3 spawnPos = new Vector3(0f, 1.7f, 2.0f);
            Vector3 spawnNorm = Vector3.back;
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd.Normalize();
                spawnPos = cam.transform.position + fwd * 1.65f + Vector3.up * 0.15f;
                spawnNorm = -fwd;
            }

            var w = new RoomWidgetData
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 10),
                widgetType = Mathf.Clamp(widgetType, 0, 1),
                label = widgetType == 1 ? $"Battery {list.Count + 1}" : $"Clock {list.Count + 1}",
                enabled = true,
                use24Hour = true,
                scale = 1.0f,
                wallOffsetMeters = 0.015f
            };
            w.Position = spawnPos;
            w.WallNormal = spawnNorm;
            list.Add(w);
            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
            SelectWidget(w.id, raiseSpatialEvent: true);
            OnWidgetsListChanged?.Invoke();
            StartPlaceWidget(w.id);
            return w;
        }

        public void DeleteWidget(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return;
            if (_placingWidgetId == id) _placingWidgetId = string.Empty;
            settingsStore.Current.roomWidgets.RemoveAll(w => w != null && w.id == id);
            if (_selectedWidgetId == id) _selectedWidgetId = string.Empty;
            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
            OnSelectionChanged?.Invoke(_selectedWidgetId);
            OnWidgetsListChanged?.Invoke();
        }

        public void SelectWidget(string id, bool raiseSpatialEvent = false)
        {
            _selectedWidgetId = id ?? string.Empty;
            OnSelectionChanged?.Invoke(_selectedWidgetId);
            if (raiseSpatialEvent && FindWidget(_selectedWidgetId) != null)
            {
                OnSpatialSelected?.Invoke(this);
            }
        }

        public void Deselect()
        {
            _placingWidgetId = string.Empty;
            _selectedWidgetId = string.Empty;
            OnSelectionChanged?.Invoke(_selectedWidgetId);
        }

        public Vector3 GetSelectionAnchorPosition()
        {
            RoomWidgetData w = GetSelectedWidget();
            if (w == null || !_runtimes.TryGetValue(w.id, out WidgetRuntime rt) || rt.root == null) return transform.position;
            return rt.root.position - Vector3.up * (BaseHeight * w.scale * 0.5f + 0.075f) + w.WallNormal * 0.025f;
        }

        public Vector3 GetSelectionFacingNormal()
        {
            RoomWidgetData w = GetSelectedWidget();
            return w != null ? w.WallNormal : Vector3.back;
        }

        public void StartMoveSelected()
        {
            if (!string.IsNullOrEmpty(_selectedWidgetId)) StartPlaceWidget(_selectedWidgetId);
        }

        public void StartSnapToWallSelected()
        {
            if (!string.IsNullOrEmpty(_selectedWidgetId)) StartPlaceWidget(_selectedWidgetId);
        }

        public void DeleteSelected()
        {
            if (!string.IsNullOrEmpty(_selectedWidgetId)) DeleteWidget(_selectedWidgetId);
        }

        public void StartPlaceWidget(string id)
        {
            if (FindWidget(id) == null) return;
            _placingWidgetId = id;
            _modeArmTime = Time.unscaledTime + 0.25f;
            SelectWidget(id, raiseSpatialEvent: true);
            screenPlacement?.ShowDockNotice("Aim at a wall or space & Pinch to place widget");
        }

        public void RecalibrateAllWidgets()
        {
            if (settingsStore == null || recalibrator == null) return;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            bool changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                RoomWidgetData w = list[i];
                if (w == null || !w.hasWallBinding) continue;
                if (recalibrator.ResolveWallPose(w.wallAnchorUuid, w.localWallX, w.localWallY, w.wallOffsetMeters,
                        w.Position, w.WallNormal, out Vector3 rPos, out Vector3 rNorm))
                {
                    w.Position = rPos;
                    w.WallNormal = rNorm;
                    changed = true;
                }
            }
            if (changed) SyncVisualsFromSettings();
        }

        public void SyncVisualsFromSettings()
        {
            if (settingsStore == null) return;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            _staleIds.Clear();
            foreach (var kvp in _runtimes)
            {
                bool exists = list.Exists(w => w != null && w.id == kvp.Key);
                if (!exists) _staleIds.Add(kvp.Key);
            }
            for (int i = 0; i < _staleIds.Count; i++)
            {
                if (_runtimes.TryGetValue(_staleIds[i], out WidgetRuntime rt))
                {
                    if (rt.glassMesh != null) Destroy(rt.glassMesh);
                    if (rt.root != null) Destroy(rt.root.gameObject);
                }
                _runtimes.Remove(_staleIds[i]);
            }

            for (int i = 0; i < list.Count; i++)
            {
                RoomWidgetData w = list[i];
                if (w == null || string.IsNullOrEmpty(w.id)) continue;
                if (!_runtimes.TryGetValue(w.id, out WidgetRuntime rt))
                {
                    rt = CreateRuntime(w);
                    _runtimes[w.id] = rt;
                }
                ApplyTransform(rt, w);
            }
            RefreshTexts();
        }

        private WidgetRuntime CreateRuntime(RoomWidgetData w)
        {
            var rootGo = new GameObject($"RoomWidget_{w.label}_{w.id}");
            rootGo.transform.SetParent(transform, false);

            var glassGo = new GameObject("GlassSlab");
            glassGo.transform.SetParent(rootGo.transform, false);
            var mesh = new Mesh { name = $"WidgetGlass_{w.id}" };
            CurvedScreenMesh.BuildFlatGlassSlabMesh(mesh, BaseWidth, BaseHeight, 0.022f, 0f, GlassThickness, GlassBevel, includeFrontFace: true);
            var gf = glassGo.AddComponent<MeshFilter>();
            gf.sharedMesh = mesh;
            var gm = glassGo.AddComponent<MeshRenderer>();
            gm.sharedMaterial = glassMaterial;
            gm.shadowCastingMode = ShadowCastingMode.Off;
            gm.receiveShadows = false;

            var canvasGo = new GameObject("WidgetCanvas");
            canvasGo.transform.SetParent(rootGo.transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            canvasGo.transform.localScale = Vector3.one * 0.0007f;
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var crt = canvas.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(580f, 240f);

            Text MakeTxt(string name, float y, int size, Color col, FontStyle style)
            {
                var go = new GameObject(name);
                go.transform.SetParent(canvasGo.transform, false);
                var tr = go.AddComponent<RectTransform>();
                tr.anchorMin = new Vector2(0.06f, 0.5f);
                tr.anchorMax = new Vector2(0.94f, 0.5f);
                tr.sizeDelta = new Vector2(0f, size + 24f);
                tr.anchoredPosition = new Vector2(0f, y);
                var t = go.AddComponent<Text>();
                t.font = font;
                t.fontSize = size;
                t.fontStyle = style;
                t.color = col;
                t.alignment = TextAnchor.MiddleCenter;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.raycastTarget = false;
                return t;
            }

            return new WidgetRuntime
            {
                id = w.id,
                type = w.widgetType,
                root = rootGo.transform,
                glassFilter = gf,
                glassMesh = mesh,
                titleText = MakeTxt("Title", 66f, 22, new Color(0.76f, 0.84f, 0.96f, 0.90f), FontStyle.Bold),
                primaryText = MakeTxt("Primary", 2f, 68, Color.white, FontStyle.Bold),
                secondaryText = MakeTxt("Secondary", -68f, 22, new Color(0.82f, 0.88f, 0.96f, 0.86f), FontStyle.Normal)
            };
        }

        private static void ApplyTransform(WidgetRuntime rt, RoomWidgetData w)
        {
            rt.root.gameObject.SetActive(w.enabled);
            Vector3 flatN = Vector3.ProjectOnPlane(w.WallNormal, Vector3.up);
            if (flatN.sqrMagnitude < 0.001f) flatN = w.WallNormal;
            flatN.Normalize();
            rt.root.position = w.Position + flatN * w.wallOffsetMeters;
            rt.root.rotation = Quaternion.LookRotation(-flatN, Vector3.up);
            rt.root.localScale = Vector3.one * w.scale;
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextTextRefresh) return;
            _nextTextRefresh = Time.unscaledTime + 0.5f;
            RefreshTexts();
        }

        private void RefreshTexts()
        {
            if (settingsStore == null) return;
            DateTime now = DateTime.Now;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            for (int i = 0; i < list.Count; i++)
            {
                RoomWidgetData w = list[i];
                if (w == null || !_runtimes.TryGetValue(w.id, out WidgetRuntime rt)) continue;

                if (w.widgetType == 0) // Clock
                {
                    rt.titleText.text = "LOCAL TIME";
                    string fmt = w.use24Hour
                        ? (w.showSeconds ? "HH:mm:ss" : "HH:mm")
                        : (w.showSeconds ? "h:mm:ss tt" : "h:mm tt");
                    rt.primaryText.text = now.ToString(fmt);
                    rt.secondaryText.text = now.ToString("ddd, MMM d");
                }
                else // Battery
                {
                    rt.titleText.text = "QUEST 3 POWER";
                    if (powerTelemetry != null && powerTelemetry.BatteryPercent >= 0)
                    {
                        rt.primaryText.text = $"{powerTelemetry.BatteryPercent}%";
                        string lBat = powerTelemetry.LeftControllerBatteryPct >= 0 ? $"L {powerTelemetry.LeftControllerBatteryPct}%" : "L --";
                        string rBat = powerTelemetry.RightControllerBatteryPct >= 0 ? $"R {powerTelemetry.RightControllerBatteryPct}%" : "R --";
                        rt.secondaryText.text = $"{powerTelemetry.StatusText}  ·  {lBat}  {rBat}";
                    }
                    else
                    {
                        rt.primaryText.text = "--%";
                        rt.secondaryText.text = "Reading battery...";
                    }
                }
            }
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            bool selectDown,
            bool blockedByUi,
            out bool hitWidget,
            out Vector3 hitPoint)
        {
            hitWidget = false;
            hitPoint = Vector3.zero;

            if (IsPlacingWidget)
            {
                if (OVRInput.GetDown(OVRInput.RawButton.B)) { _placingWidgetId = string.Empty; return; }
                RoomWidgetData w = FindWidget(_placingWidgetId);
                if (w == null) { _placingWidgetId = string.Empty; return; }

                hitWidget = true;
                if (hasRay)
                {
                    bool hitWall = false;
                    MRUKRoom room = mruk != null ? mruk.GetCurrentRoom() : null;
                    var filter = new LabelFilter(MRUKAnchor.SceneLabels.WALL_FACE | MRUKAnchor.SceneLabels.INNER_WALL_FACE);
                    if (room != null && room.Raycast(ray, 10f, filter, out RaycastHit hit, out _))
                    {
                        Vector3 n = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                        if (n.sqrMagnitude < 0.001f) n = hit.normal;
                        n.Normalize();
                        w.Position = hit.point + n * w.wallOffsetMeters;
                        w.WallNormal = n;
                        hitWall = true;
                    }
                    else
                    {
                        w.Position = ray.GetPoint(1.65f);
                        Vector3 n = Vector3.ProjectOnPlane(-ray.direction, Vector3.up);
                        w.WallNormal = n.sqrMagnitude > 0.001f ? n.normalized : Vector3.back;
                    }
                    hitPoint = w.Position;
                    if (_runtimes.TryGetValue(w.id, out WidgetRuntime rt)) ApplyTransform(rt, w);

                    if ((selectDown || OVRInput.GetDown(OVRInput.RawButton.A)) && Time.unscaledTime >= _modeArmTime)
                    {
                        if (hitWall && recalibrator != null && recalibrator.BindToWall(w.Position, w.WallNormal, out string uuid, out float lx, out float ly))
                        {
                            w.wallAnchorUuid = uuid;
                            w.localWallX = lx;
                            w.localWallY = ly;
                            w.hasWallBinding = true;
                        }
                        else w.hasWallBinding = false;
                        _placingWidgetId = string.Empty;
                        settingsStore?.NotifyChanged(immediateSave: true);
                        screenPlacement?.ShowDockNotice($"{w.label} placed!");
                    }
                }
                return;
            }

            if (!hasRay || blockedByUi || settingsStore == null) return;

            float bestT = float.MaxValue;
            string bestId = null;
            Vector3 bestHit = Vector3.zero;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            for (int i = 0; i < list.Count; i++)
            {
                RoomWidgetData w = list[i];
                if (w == null || !w.enabled || !_runtimes.TryGetValue(w.id, out WidgetRuntime rt) || rt.root == null) continue;
                var plane = new Plane(w.WallNormal, rt.root.position);
                if (!plane.Raycast(ray, out float enter) || enter <= 0.05f || enter > 10f || enter >= bestT) continue;
                Vector3 wp = ray.GetPoint(enter);
                Vector3 lp = rt.root.InverseTransformPoint(wp);
                if (Mathf.Abs(lp.x) <= BaseWidth * 0.54f && Mathf.Abs(lp.y) <= BaseHeight * 0.58f)
                {
                    bestT = enter;
                    bestId = w.id;
                    bestHit = wp;
                }
            }
            if (bestId != null)
            {
                hitWidget = true;
                hitPoint = bestHit;
                if (selectDown) SelectWidget(bestId, raiseSpatialEvent: true);
            }
        }
    }
}
