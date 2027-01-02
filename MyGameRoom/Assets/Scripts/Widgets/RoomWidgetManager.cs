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
    /// F-010, F-012, F-015: Spatial Room Widgets system:
    /// - widgetType 0: Analog Clock on a circular 1.0 cm Apple frosted-glass disc
    ///   with crisp ticks, numerals (12/3/6/9), date pill, and sweeping Hour/Minute/Second hands.
    /// - widgetType 1: Android-style colored Battery card (Green/Yellow/Orange/Red fill bar,
    ///   percentage centered INSIDE the battery, Charging / Losing Power status underneath).
    /// Implements ISpatialSelectable so orbs appear ONLY while selected.
    /// </summary>
    public sealed class RoomWidgetManager : MonoBehaviour, ISpatialSelectable
    {
        public const int MaxWidgets = 8;

        private const float ClockDiameter = 0.30f;
        private const float ClockCornerRadius = 0.149f;
        private const float BatteryWidth = 0.42f;
        private const float BatteryHeight = 0.22f;
        private const float GlassThickness = 0.010f;
        private const float GlassBevel = 0.0015f;

        private static readonly Color ColGreen = new Color(0.18f, 0.85f, 0.40f, 0.96f);
        private static readonly Color ColYellow = new Color(0.96f, 0.82f, 0.18f, 0.96f);
        private static readonly Color ColOrange = new Color(0.97f, 0.54f, 0.15f, 0.96f);
        private static readonly Color ColRed = new Color(0.94f, 0.22f, 0.26f, 0.96f);

        private sealed class WidgetRuntime
        {
            public string id;
            public int type;
            public Transform root;
            public MeshFilter glassFilter;
            public Mesh glassMesh;

            // Analog clock refs
            public RectTransform hourHand;
            public RectTransform minuteHand;
            public RectTransform secondHand;
            public Text clockDateText;

            // Android battery refs
            public RectTransform batFillRect;
            public Image batFillImage;
            public Text batPctText;
            public Text batStatusText;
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
        private Texture2D _clockFaceTex;

        private string _selectedWidgetId = string.Empty;
        private string _placingWidgetId = string.Empty;
        private float _modeArmTime;
        private float _nextRefresh;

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
            _clockFaceTex = BuildClockFaceTexture();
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
            if (_clockFaceTex != null) Destroy(_clockFaceTex);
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
                showSeconds = true,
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
            float halfH = (w.widgetType == 0 ? ClockDiameter : BatteryHeight) * w.scale * 0.5f;
            return rt.root.position - Vector3.up * (halfH + 0.085f) + w.WallNormal * 0.03f;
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
                    rt = w.widgetType == 0 ? CreateAnalogClockRuntime(w) : CreateBatteryRuntime(w);
                    _runtimes[w.id] = rt;
                }
                ApplyTransform(rt, w);
            }
            RefreshVisuals();
        }

        private WidgetRuntime CreateAnalogClockRuntime(RoomWidgetData w)
        {
            var rootGo = new GameObject($"RoomWidget_Clock_{w.id}");
            rootGo.transform.SetParent(transform, false);

            var glassGo = new GameObject("GlassDisc");
            glassGo.transform.SetParent(rootGo.transform, false);
            var mesh = new Mesh { name = $"ClockGlass_{w.id}" };
            CurvedScreenMesh.BuildFlatGlassSlabMesh(mesh, ClockDiameter, ClockDiameter, ClockCornerRadius, 0f, GlassThickness, GlassBevel, includeFrontFace: true);
            var gf = glassGo.AddComponent<MeshFilter>();
            gf.sharedMesh = mesh;
            var gm = glassGo.AddComponent<MeshRenderer>();
            gm.sharedMaterial = glassMaterial;
            gm.shadowCastingMode = ShadowCastingMode.Off;
            gm.receiveShadows = false;

            var canvasGo = new GameObject("ClockCanvas");
            canvasGo.transform.SetParent(rootGo.transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            canvasGo.transform.localScale = Vector3.one * 0.00056f; // 500 px = 0.28 m
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(500f, 500f);

            // Procedural dial face (dark translucent glass circle + 60 ticks + 12 bold hour ticks)
            var dialGo = new GameObject("DialFace");
            dialGo.transform.SetParent(canvasGo.transform, false);
            var dialRt = dialGo.AddComponent<RectTransform>();
            dialRt.sizeDelta = new Vector2(490f, 490f);
            var dialImg = dialGo.AddComponent<RawImage>();
            dialImg.texture = _clockFaceTex;
            dialImg.raycastTarget = false;

            // Bold 12, 3, 6, 9 numerals
            void AddNum(string n, Vector2 pos)
            {
                var ng = new GameObject($"Num_{n}");
                ng.transform.SetParent(canvasGo.transform, false);
                var nrt = ng.AddComponent<RectTransform>();
                nrt.sizeDelta = new Vector2(90f, 64f);
                nrt.anchoredPosition = pos;
                var nt = ng.AddComponent<Text>();
                nt.font = font;
                nt.fontSize = 44;
                nt.fontStyle = FontStyle.Bold;
                nt.color = new Color(0.95f, 0.97f, 1f, 0.95f);
                nt.alignment = TextAnchor.MiddleCenter;
                nt.text = n;
                nt.raycastTarget = false;
            }
            AddNum("12", new Vector2(0f, 168f));
            AddNum("3", new Vector2(168f, 0f));
            AddNum("6", new Vector2(0f, -168f));
            AddNum("9", new Vector2(-168f, 0f));

            // Compact date label in lower dial half
            var dateGo = new GameObject("Date");
            dateGo.transform.SetParent(canvasGo.transform, false);
            var drt = dateGo.AddComponent<RectTransform>();
            drt.sizeDelta = new Vector2(180f, 42f);
            drt.anchoredPosition = new Vector2(0f, -84f);
            var dateText = dateGo.AddComponent<Text>();
            dateText.font = font;
            dateText.fontSize = 26;
            dateText.fontStyle = FontStyle.Bold;
            dateText.color = new Color(0.76f, 0.84f, 0.98f, 0.88f);
            dateText.alignment = TextAnchor.MiddleCenter;
            dateText.raycastTarget = false;

            RectTransform MakeHand(string name, float width, float length, Color col)
            {
                var hg = new GameObject(name);
                hg.transform.SetParent(canvasGo.transform, false);
                var hrt = hg.AddComponent<RectTransform>();
                hrt.anchorMin = new Vector2(0.5f, 0.5f);
                hrt.anchorMax = new Vector2(0.5f, 0.5f);
                hrt.pivot = new Vector2(0.5f, 0.12f);
                hrt.anchoredPosition = Vector2.zero;
                hrt.sizeDelta = new Vector2(width, length);
                var img = hg.AddComponent<Image>();
                img.sprite = UiSkinGenerator.CapsuleSprite;
                img.type = Image.Type.Sliced;
                img.color = col;
                img.raycastTarget = false;
                return hrt;
            }

            RectTransform hourH = MakeHand("HourHand", 18f, 148f, new Color(0.97f, 0.98f, 1f, 0.98f));
            RectTransform minH = MakeHand("MinuteHand", 12f, 206f, new Color(0.92f, 0.96f, 1f, 0.96f));
            RectTransform secH = MakeHand("SecondHand", 5f, 224f, new Color(1.0f, 0.42f, 0.28f, 0.98f));

            // Center pivot cap
            var capGo = new GameObject("CenterCap");
            capGo.transform.SetParent(canvasGo.transform, false);
            var capRt = capGo.AddComponent<RectTransform>();
            capRt.sizeDelta = new Vector2(28f, 28f);
            var capImg = capGo.AddComponent<Image>();
            capImg.sprite = UiSkinGenerator.CircleKnobSprite;
            capImg.color = new Color(1.0f, 0.45f, 0.30f, 1f);
            capImg.raycastTarget = false;

            return new WidgetRuntime
            {
                id = w.id,
                type = 0,
                root = rootGo.transform,
                glassFilter = gf,
                glassMesh = mesh,
                hourHand = hourH,
                minuteHand = minH,
                secondHand = secH,
                clockDateText = dateText
            };
        }

        private WidgetRuntime CreateBatteryRuntime(RoomWidgetData w)
        {
            var rootGo = new GameObject($"RoomWidget_Battery_{w.id}");
            rootGo.transform.SetParent(transform, false);

            var glassGo = new GameObject("GlassSlab");
            glassGo.transform.SetParent(rootGo.transform, false);
            var mesh = new Mesh { name = $"BatteryGlass_{w.id}" };
            CurvedScreenMesh.BuildFlatGlassSlabMesh(mesh, BatteryWidth, BatteryHeight, 0.026f, 0f, GlassThickness, GlassBevel, includeFrontFace: true);
            var gf = glassGo.AddComponent<MeshFilter>();
            gf.sharedMesh = mesh;
            var gm = glassGo.AddComponent<MeshRenderer>();
            gm.sharedMaterial = glassMaterial;
            gm.shadowCastingMode = ShadowCastingMode.Off;
            gm.receiveShadows = false;

            var canvasGo = new GameObject("BatteryCanvas");
            canvasGo.transform.SetParent(rootGo.transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            canvasGo.transform.localScale = Vector3.one * 0.00074f; // ~0.38 x 0.19 m usable area
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.GetComponent<RectTransform>().sizeDelta = new Vector2(520f, 260f);

            // Android-style horizontal battery shell (rounded white border + inner dark cavity)
            var shellGo = new GameObject("BatteryShell");
            shellGo.transform.SetParent(canvasGo.transform, false);
            var shellRt = shellGo.AddComponent<RectTransform>();
            shellRt.sizeDelta = new Vector2(380f, 126f);
            shellRt.anchoredPosition = new Vector2(-10f, 26f);
            var shellImg = shellGo.AddComponent<Image>();
            shellImg.sprite = UiSkinGenerator.CardSprite;
            shellImg.type = Image.Type.Sliced;
            shellImg.color = new Color(0.96f, 0.98f, 1f, 0.88f);
            shellImg.raycastTarget = false;

            // Positive battery nub on right
            var nubGo = new GameObject("BatteryNub");
            nubGo.transform.SetParent(canvasGo.transform, false);
            var nubRt = nubGo.AddComponent<RectTransform>();
            nubRt.sizeDelta = new Vector2(20f, 54f);
            nubRt.anchoredPosition = new Vector2(191f, 26f);
            var nubImg = nubGo.AddComponent<Image>();
            nubImg.sprite = UiSkinGenerator.CapsuleSprite;
            nubImg.type = Image.Type.Sliced;
            nubImg.color = new Color(0.96f, 0.98f, 1f, 0.88f);
            nubImg.raycastTarget = false;

            // Dark inner track
            var trackGo = new GameObject("BatteryTrack");
            trackGo.transform.SetParent(shellGo.transform, false);
            var trackRt = trackGo.AddComponent<RectTransform>();
            trackRt.anchorMin = Vector2.zero;
            trackRt.anchorMax = Vector2.one;
            trackRt.offsetMin = new Vector2(10f, 10f);
            trackRt.offsetMax = new Vector2(-10f, -10f);
            var trackImg = trackGo.AddComponent<Image>();
            trackImg.sprite = UiSkinGenerator.CardSprite;
            trackImg.type = Image.Type.Sliced;
            trackImg.color = new Color(0.08f, 0.10f, 0.14f, 0.92f);
            trackImg.raycastTarget = false;

            // Colored charge bar anchored left->right
            var fillGo = new GameObject("BatteryFill");
            fillGo.transform.SetParent(trackGo.transform, false);
            var fillRt = fillGo.AddComponent<RectTransform>();
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(0.75f, 1f);
            fillRt.offsetMin = new Vector2(3f, 3f);
            fillRt.offsetMax = new Vector2(-3f, -3f);
            var fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = UiSkinGenerator.CardSprite;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = ColGreen;
            fillImg.raycastTarget = false;

            // Bold percentage centered INSIDE the colored battery body
            var pctGo = new GameObject("PctText");
            pctGo.transform.SetParent(shellGo.transform, false);
            var pctRt = pctGo.AddComponent<RectTransform>();
            pctRt.anchorMin = Vector2.zero;
            pctRt.anchorMax = Vector2.one;
            pctRt.offsetMin = Vector2.zero;
            pctRt.offsetMax = Vector2.zero;
            var pctTxt = pctGo.AddComponent<Text>();
            pctTxt.font = font;
            pctTxt.fontSize = 62;
            pctTxt.fontStyle = FontStyle.Bold;
            pctTxt.color = Color.white;
            pctTxt.alignment = TextAnchor.MiddleCenter;
            pctTxt.raycastTarget = false;
            var pctOutline = pctGo.AddComponent<Outline>();
            pctOutline.effectColor = new Color(0f, 0f, 0f, 0.72f);
            pctOutline.effectDistance = new Vector2(2f, -2f);
            var pctShadow = pctGo.AddComponent<Shadow>();
            pctShadow.effectColor = new Color(0f, 0f, 0f, 0.80f);
            pctShadow.effectDistance = new Vector2(0f, -3f);

            // Clear status line underneath ("Charging +X.X W" / "Losing Power -X.X W")
            var stGo = new GameObject("StatusText");
            stGo.transform.SetParent(canvasGo.transform, false);
            var stRt = stGo.AddComponent<RectTransform>();
            stRt.sizeDelta = new Vector2(490f, 64f);
            stRt.anchoredPosition = new Vector2(0f, -80f);
            var stTxt = stGo.AddComponent<Text>();
            stTxt.font = font;
            stTxt.fontSize = 28;
            stTxt.fontStyle = FontStyle.Bold;
            stTxt.color = Color.white;
            stTxt.alignment = TextAnchor.MiddleCenter;
            stTxt.resizeTextForBestFit = true;
            stTxt.resizeTextMinSize = 18;
            stTxt.resizeTextMaxSize = 30;
            stTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
            stTxt.raycastTarget = false;
            var stShadow = stGo.AddComponent<Shadow>();
            stShadow.effectColor = new Color(0f, 0f, 0f, 0.78f);
            stShadow.effectDistance = new Vector2(0f, -2f);

            return new WidgetRuntime
            {
                id = w.id,
                type = 1,
                root = rootGo.transform,
                glassFilter = gf,
                glassMesh = mesh,
                batFillRect = fillRt,
                batFillImage = fillImg,
                batPctText = pctTxt,
                batStatusText = stTxt
            };
        }

        private static Texture2D BuildClockFaceTexture()
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "AnalogClockFace",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            float half = size * 0.5f;
            float rOuter = half - 6f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > rOuter + 1.5f)
                    {
                        px[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    // Translucent slate dial body with crisp white outer ring
                    float edgeAa = Mathf.Clamp01(rOuter + 1.0f - dist);
                    Color col = new Color(0.07f, 0.09f, 0.14f, 0.78f * edgeAa);
                    if (dist > rOuter - 7f)
                    {
                        float ring = Mathf.Clamp01((dist - (rOuter - 7f)) * 0.5f);
                        col = Color.Lerp(col, new Color(0.95f, 0.97f, 1f, 0.88f * edgeAa), ring);
                    }

                    // 60 tick marks around perimeter (bold hour ticks, extra-bold cardinal ticks)
                    if (dist >= rOuter - 46f && dist <= rOuter - 14f)
                    {
                        float ang = Mathf.Atan2(dy, dx);
                        if (ang < 0f) ang += Mathf.PI * 2f;
                        float tickStep = (Mathf.PI * 2f) / 60f;
                        float nearestTick = Mathf.Round(ang / tickStep);
                        int tickIdx = Mathf.RoundToInt(nearestTick) % 60;
                        float angDiff = Mathf.Abs(ang - nearestTick * tickStep) * dist;

                        bool isHour = (tickIdx % 5) == 0;
                        bool isCardinal = (tickIdx % 15) == 0;
                        float innerR = isCardinal ? rOuter - 44f : (isHour ? rOuter - 36f : rOuter - 26f);
                        float halfW = isCardinal ? 4.2f : (isHour ? 3.0f : 1.3f);

                        if (dist >= innerR && angDiff <= halfW)
                        {
                            float tickAlpha = isHour ? 0.95f : 0.45f;
                            col = Color.Lerp(col, new Color(1f, 1f, 1f, tickAlpha), tickAlpha);
                        }
                    }

                    px[y * size + x] = col;
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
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
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.25f;
            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            if (settingsStore == null) return;
            DateTime now = DateTime.Now;
            List<RoomWidgetData> list = settingsStore.Current.roomWidgets;
            for (int i = 0; i < list.Count; i++)
            {
                RoomWidgetData w = list[i];
                if (w == null || !_runtimes.TryGetValue(w.id, out WidgetRuntime rt)) continue;

                if (w.widgetType == 0) // Analog Clock
                {
                    float sec = now.Second + now.Millisecond * 0.001f;
                    float min = now.Minute + sec / 60f;
                    float hr = (now.Hour % 12) + min / 60f;
                    if (rt.hourHand != null) rt.hourHand.localRotation = Quaternion.Euler(0f, 0f, -hr * 30f);
                    if (rt.minuteHand != null) rt.minuteHand.localRotation = Quaternion.Euler(0f, 0f, -min * 6f);
                    if (rt.secondHand != null)
                    {
                        rt.secondHand.gameObject.SetActive(w.showSeconds);
                        rt.secondHand.localRotation = Quaternion.Euler(0f, 0f, -now.Second * 6f);
                    }
                    if (rt.clockDateText != null) rt.clockDateText.text = now.ToString("ddd d").ToUpperInvariant();
                }
                else // Android-style Colored Battery
                {
                    int pct = powerTelemetry != null ? Mathf.Clamp(powerTelemetry.BatteryPercent, 0, 100) : 74;
                    bool hasReading = powerTelemetry != null && powerTelemetry.BatteryPercent >= 0;
                    float frac = hasReading ? Mathf.Clamp01(pct / 100f) : 0.74f;

                    Color barCol = pct >= 60 ? ColGreen : (pct >= 35 ? ColYellow : (pct >= 16 ? ColOrange : ColRed));
                    if (rt.batFillImage != null) rt.batFillImage.color = barCol;
                    if (rt.batFillRect != null) rt.batFillRect.anchorMax = new Vector2(Mathf.Max(0.05f, frac), 1f);
                    if (rt.batPctText != null) rt.batPctText.text = hasReading ? $"{pct}%" : "--%";

                    if (rt.batStatusText != null)
                    {
                        if (powerTelemetry == null || !hasReading)
                        {
                            rt.batStatusText.text = "Reading battery...";
                            rt.batStatusText.color = Color.white;
                        }
                        else if (powerTelemetry.NetWatts > 0.25f)
                        {
                            rt.batStatusText.text = $"Charging  +{powerTelemetry.NetWatts:0.0} W";
                            rt.batStatusText.color = ColGreen;
                        }
                        else if (Mathf.Abs(powerTelemetry.NetWatts) <= 0.25f)
                        {
                            rt.batStatusText.text = "Holding Charge  0.0 W";
                            rt.batStatusText.color = new Color(0.55f, 0.90f, 1f, 1f);
                        }
                        else
                        {
                            string plugged = powerTelemetry.IsPluggedIn ? " (plugged)" : "";
                            string left = PowerTelemetryReader.FormatDuration(powerTelemetry.EstimatedHoursRemaining);
                            rt.batStatusText.text = $"Losing Power  -{Mathf.Abs(powerTelemetry.NetWatts):0.0} W · ~{left}{plugged}";
                            rt.batStatusText.color = pct <= 20 ? ColRed : ColOrange;
                        }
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
                bool inside = w.widgetType == 0
                    ? (lp.x * lp.x + lp.y * lp.y) <= (ClockDiameter * 0.56f) * (ClockDiameter * 0.56f)
                    : (Mathf.Abs(lp.x) <= BatteryWidth * 0.54f && Mathf.Abs(lp.y) <= BatteryHeight * 0.58f);
                if (inside)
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
