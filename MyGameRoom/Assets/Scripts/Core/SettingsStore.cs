using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CineHDMI.Core
{
    [Serializable]
    public sealed class ScreenEdgeLight
    {
        public const int SlotCount = 14;

        public string id = string.Empty;
        public string label = "TL";
        public int slotIndex = 0; // 0..13 ordered TV perimeter slot
        public bool enabled = true;
        public bool useCustom = false;
        public float throwRange = 4.2f;
        public float glowIntensity = 1.25f;
        public float smoothing = 0.22f;

        // Exact ordered 14-slot layout:
        // Top (4):    0:TL (-1, 1),   1:TM1 (-0.333, 1),  2:TM2 (0.333, 1),  3:TR (1, 1)
        // Right (3):  4:RT (1, 0.5),  5:RM  (1, 0),       6:RB  (1, -0.5)
        // Bottom (4): 7:BL (-1, -1),  8:BM1 (-0.333, -1), 9:BM2 (0.333, -1), 10:BR (1, -1)
        // Left (3):  11:LT (-1, 0.5), 12:LM (-1, 0),     13:LB  (-1, -0.5)
        private static readonly Vector2[] SlotNormPos =
        {
            new Vector2(-1f,  1f), new Vector2(-0.3333f,  1f), new Vector2( 0.3333f,  1f), new Vector2(1f,  1f),
            new Vector2( 1f,  0.5f), new Vector2(1f,  0f), new Vector2(1f, -0.5f),
            new Vector2(-1f, -1f), new Vector2(-0.3333f, -1f), new Vector2( 0.3333f, -1f), new Vector2(1f, -1f),
            new Vector2(-1f,  0.5f), new Vector2(-1f, 0f), new Vector2(-1f, -0.5f)
        };

        private static readonly string[] SlotShortLabels =
        {
            "TL", "TM1", "TM2", "TR",
            "RT", "RM", "RB",
            "BL", "BM1", "BM2", "BR",
            "LT", "LM", "LB"
        };

        public static Vector2 GetSlotNormalizedPos(int slot)
        {
            return SlotNormPos[Mathf.Clamp(slot, 0, SlotCount - 1)];
        }

        public static Vector2 GetSlotSampleUV(int slot)
        {
            Vector2 np = GetSlotNormalizedPos(slot);
            return new Vector2(
                Mathf.Lerp(0.06f, 0.94f, np.x * 0.5f + 0.5f),
                Mathf.Lerp(0.06f, 0.94f, np.y * 0.5f + 0.5f));
        }

        public static string GetSlotShortLabel(int slot)
        {
            return SlotShortLabels[Mathf.Clamp(slot, 0, SlotCount - 1)];
        }

        public static string GetSlotSideName(int slot)
        {
            int s = Mathf.Clamp(slot, 0, SlotCount - 1);
            if (s <= 3) return "Top";
            if (s <= 6) return "Right";
            if (s <= 10) return "Bottom";
            return "Left";
        }

        public static bool IsDefaultCornerSlot(int slot)
        {
            return slot == 0 || slot == 3 || slot == 7 || slot == 10;
        }

        public void Clamp()
        {
            slotIndex = Mathf.Clamp(slotIndex, 0, SlotCount - 1);
            label = GetSlotShortLabel(slotIndex);
            throwRange = Mathf.Clamp(throwRange, 0.0f, 8.0f);
            glowIntensity = Mathf.Clamp(glowIntensity, 0.0f, 3.0f);
            smoothing = Mathf.Clamp(smoothing, 0.04f, 0.95f);
        }

        public Vector2 GetSampleUV() => GetSlotSampleUV(slotIndex);
        public string EdgeSideName() => GetSlotSideName(slotIndex);
    }

    [Serializable]
    public sealed class PhotoFrameTransform
    {
        public string fileName = string.Empty;
        public float cropZoom = 1.0f;
        public float cropPanX = 0.0f;
        public float cropPanY = 0.0f;
        public int filterMode = 0; // 0-8 (8=Painting)

        public void Clamp()
        {
            cropZoom = Mathf.Clamp(cropZoom, 1.0f, 4.0f);
            cropPanX = Mathf.Clamp(cropPanX, -1.0f, 1.0f);
            cropPanY = Mathf.Clamp(cropPanY, -1.0f, 1.0f);
            filterMode = Mathf.Clamp(filterMode, 0, 8);
        }
    }

    [Serializable]
    public sealed class RoomWidgetData
    {
        public string id = string.Empty;
        public int widgetType = 0; // 0=Clock, 1=Battery
        public string label = "Clock";
        public bool enabled = true;
        public bool use24Hour = true;
        public bool showSeconds = true;
        public float scale = 1.0f;
        public float wallOffsetMeters = 0.015f;
        public float posX;
        public float posY = 1.75f;
        public float posZ = 2.0f;
        public float normX;
        public float normY;
        public float normZ = -1f;
        public string wallAnchorUuid = string.Empty;
        public float localWallX;
        public float localWallY;
        public bool hasWallBinding = false;

        public Vector3 Position
        {
            get => new Vector3(posX, posY, posZ);
            set { posX = value.x; posY = value.y; posZ = value.z; }
        }

        public Vector3 WallNormal
        {
            get
            {
                var n = new Vector3(normX, normY, normZ);
                return n.sqrMagnitude > 0.0001f ? n.normalized : Vector3.back;
            }
            set
            {
                var n = value.sqrMagnitude > 0.0001f ? value.normalized : Vector3.back;
                normX = n.x; normY = n.y; normZ = n.z;
            }
        }

        public void Clamp()
        {
            widgetType = Mathf.Clamp(widgetType, 0, 1);
            scale = Mathf.Clamp(scale, 0.55f, 2.2f);
            wallOffsetMeters = Mathf.Clamp(wallOffsetMeters, 0.0f, 0.25f);
        }
    }

    [Serializable]
    public sealed class ScreenLightOverride
    {
        public bool enabled = true;
        public bool useCustom = false;
        public float throwRange = 4.2f;
        public float glowIntensity = 1.25f;
        public float smoothing = 0.22f;

        public void Clamp()
        {
            throwRange = Mathf.Clamp(throwRange, 0.0f, 8.0f);
            glowIntensity = Mathf.Clamp(glowIntensity, 0.0f, 3.0f);
            smoothing = Mathf.Clamp(smoothing, 0.04f, 0.95f);
        }
    }

    [Serializable]
    public sealed class CustomRoomLight
    {
        public string id = string.Empty;
        public string label = "Orb 1";
        public int style = 0; // 0=Orb, 1=Light Stick (60 cm x 2 cm), 2=Wall Puck (legacy Bulb migrated -> Stick)
        public int orientation = 0; // 0=Horizontal, 1=Vertical (for Light Sticks)
        public bool enabled = true;
        public float posX;
        public float posY = 1.2f;
        public float posZ = 1.8f;
        public float normX;
        public float normY = 1f;
        public float normZ;
        public float rotYawDeg = 0f;
        public float orbScale = 1.0f;
        public bool linkToScreen = true;
        public float sampleU = 0.5f;
        public float sampleV = 0.5f;
        public float fixedR = 1.0f;
        public float fixedG = 0.72f;
        public float fixedB = 0.42f;
        public float throwRange = 3.2f;
        public float glowIntensity = 1.35f;
        public float smoothing = 0.22f;
        public string wallAnchorUuid = string.Empty;
        public float localWallX;
        public float localWallY;
        public bool hasWallBinding = false;

        public Vector3 Position
        {
            get => new Vector3(posX, posY, posZ);
            set { posX = value.x; posY = value.y; posZ = value.z; }
        }

        public Vector3 SurfaceNormal
        {
            get
            {
                var n = new Vector3(normX, normY, normZ);
                return n.sqrMagnitude > 0.0001f ? n.normalized : Vector3.up;
            }
            set
            {
                var n = value.sqrMagnitude > 0.0001f ? value.normalized : Vector3.up;
                normX = n.x; normY = n.y; normZ = n.z;
            }
        }

        public Color FixedColor
        {
            get => new Color(fixedR, fixedG, fixedB, 1f);
            set { fixedR = value.r; fixedG = value.g; fixedB = value.b; }
        }

        public void Clamp()
        {
            style = Mathf.Clamp(style, 0, 2);
            orientation = Mathf.Clamp(orientation, 0, 1);
            // F-014: Light Sticks always have fixed 60 cm length / 2.0 cm thickness (no resize slider).
            orbScale = style == 1 ? 1.0f : Mathf.Clamp(orbScale, 0.5f, 2.0f);
            sampleU = Mathf.Clamp01(sampleU);
            sampleV = Mathf.Clamp01(sampleV);
            fixedR = Mathf.Clamp01(fixedR);
            fixedG = Mathf.Clamp01(fixedG);
            fixedB = Mathf.Clamp01(fixedB);
            throwRange = Mathf.Clamp(throwRange, 0.0f, 8.0f);
            glowIntensity = Mathf.Clamp(glowIntensity, 0.0f, 3.0f);
            smoothing = Mathf.Clamp(smoothing, 0.04f, 0.95f);
        }
    }

    [Serializable]
    public sealed class WallPictureFrame
    {
        public string id = string.Empty;
        public string label = "Frame 1";
        public string imageFileName = string.Empty;
        public int frameStyle = 0; // 0=Borderless, 1=Glass, 2=Black, 3=Oak, 4=Gallery
        public int aspectMode = 0; // 0=Auto, 1=1:1, 2=4:3, 3=16:9, 4=3:4, 5=9:16
        public int filterMode = 0; // 0=Original, 1=Vivid, 2=Warm, 3=Cool, 4=Mono, 5=Sepia, 6=Duotone, 7=Film Fade, 8=Painting
        public float cropZoom = 1.0f;
        public float cropPanX = 0.0f;
        public float cropPanY = 0.0f;
        public float widthMeters = 0.65f;
        public float aspectRatio = 1.333f;
        public float posX;
        public float posY = 1.55f;
        public float posZ = 2.0f;
        public float normX;
        public float normY;
        public float normZ = -1f;
        public float ambilightGlow = 0.55f;
        public float wallOffsetMeters = 0.0f;
        public bool enabled = true;
        public bool slideshowEnabled = false;
        public float slideshowIntervalSeconds = 15f;
        public bool slideshowUseCustomPhotos = false;
        public List<string> slideshowPhotos = new List<string>();
        // F-003: Per-photo transform overrides (zoom/pan/filter) inside this frame
        public List<PhotoFrameTransform> photoTransforms = new List<PhotoFrameTransform>();
        // F-012: Persistent wall anchor binding for reboot/launch recalibration
        public string wallAnchorUuid = string.Empty;
        public float localWallX;
        public float localWallY;
        public bool hasWallBinding = false;

        public Vector3 Position
        {
            get => new Vector3(posX, posY, posZ);
            set { posX = value.x; posY = value.y; posZ = value.z; }
        }

        public Vector3 WallNormal
        {
            get
            {
                var n = new Vector3(normX, normY, normZ);
                return n.sqrMagnitude > 0.0001f ? n.normalized : Vector3.back;
            }
            set
            {
                var n = value.sqrMagnitude > 0.0001f ? value.normalized : Vector3.back;
                normX = n.x; normY = n.y; normZ = n.z;
            }
        }

        public PhotoFrameTransform GetOrCreatePhotoTransform(string fileName)
        {
            if (photoTransforms == null) photoTransforms = new List<PhotoFrameTransform>();
            if (string.IsNullOrEmpty(fileName)) return null;
            for (int i = 0; i < photoTransforms.Count; i++)
            {
                if (photoTransforms[i] != null && string.Equals(photoTransforms[i].fileName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    photoTransforms[i].Clamp();
                    return photoTransforms[i];
                }
            }
            var t = new PhotoFrameTransform
            {
                fileName = fileName,
                cropZoom = cropZoom,
                cropPanX = cropPanX,
                cropPanY = cropPanY,
                filterMode = filterMode
            };
            t.Clamp();
            photoTransforms.Add(t);
            return t;
        }

        public void Clamp()
        {
            frameStyle = Mathf.Clamp(frameStyle, 0, 4);
            aspectMode = Mathf.Clamp(aspectMode, 0, 5);
            filterMode = Mathf.Clamp(filterMode, 0, 8);
            cropZoom = Mathf.Clamp(cropZoom, 1.0f, 4.0f);
            cropPanX = Mathf.Clamp(cropPanX, -1.0f, 1.0f);
            cropPanY = Mathf.Clamp(cropPanY, -1.0f, 1.0f);
            widthMeters = Mathf.Clamp(widthMeters, 0.25f, 2.40f);
            aspectRatio = Mathf.Clamp(aspectRatio, 0.40f, 2.80f);
            ambilightGlow = Mathf.Clamp01(ambilightGlow);
            wallOffsetMeters = Mathf.Clamp(wallOffsetMeters, -0.05f, 0.30f);
            if (slideshowIntervalSeconds < 3f) slideshowIntervalSeconds = 15f;
            slideshowIntervalSeconds = Mathf.Clamp(slideshowIntervalSeconds, 3f, 600f);
            if (slideshowPhotos == null) slideshowPhotos = new List<string>();
            if (photoTransforms == null) photoTransforms = new List<PhotoFrameTransform>();
            for (int i = 0; i < photoTransforms.Count; i++)
            {
                if (photoTransforms[i] != null) photoTransforms[i].Clamp();
            }
        }
    }

    [Serializable]
    public sealed class AppSettings
    {
        // Screen
        public float screenWidthMeters = 2.2f;
        public bool curvedScreen = false;
        public float curveRadiusMeters = 3.2f;
        public bool lockScreen = false;
        public bool useHardwareOverlay = true;
        public float renderScale = 1.55f;
        public float sharpness = 0.62f;
        public float screenBrightness = 1.0f;
        public bool userFlipY = false;

        // Placement
        public bool hasSavedPose = false;
        public bool snappedToWall = false;
        public float savedPosX = 0f;
        public float savedPosY = 1.55f;
        public float savedPosZ = 2.4f;
        public float savedRotX = 0f;
        public float savedRotY = 0f;
        public float savedRotZ = 0f;
        public float savedRotW = 1f;
        public float wallStandOffMeters = 0.025f;

        // Passthrough & HUD
        public float passthroughBrightness = 1.0f;
        public bool showPerformanceHud = true;

        // Phase 3 (Occlusion) schema slots
        public int occlusionMode = 0; // 0=Off, 1=Hard, 2=Soft
        public bool removeHands = false;
        public float depthBias = 0.06f;
        public bool maskWallBehindScreen = true;

        // Ambilight master & dynamic screen-edge points (F-016: 4 defaults TL/TR/BR/BL)
        public bool ambilightEnabled = true;
        public float ambilightIntensity = 1.25f;
        public float ambilightRange = 4.2f;
        public bool perSideAmbilightRange = false;
        public float ambilightRangeTop = 4.2f;
        public float ambilightRangeBottom = 4.2f;
        public float ambilightRangeLeft = 4.2f;
        public float ambilightRangeRight = 4.2f;
        public float ambilightSmoothing = 0.22f;
        public bool showEdgePointMarkers = false;
        public ScreenLightOverride[] screenLights;
        public List<ScreenEdgeLight> screenEdgeLights = new List<ScreenEdgeLight>();
        public List<CustomRoomLight> customLights = new List<CustomRoomLight>();
        public List<WallPictureFrame> pictureFrames = new List<WallPictureFrame>();
        public List<RoomWidgetData> roomWidgets = new List<RoomWidgetData>();

        // F-012: Screen wall anchor binding
        public string screenWallAnchorUuid = string.Empty;
        public float screenLocalWallX;
        public float screenLocalWallY;
        public bool screenHasWallBinding = false;

        // F-017: Tier 1 individual power toggles (no preset profiles, no Tier 2 cuts)
        public int powerRefreshRateHz = 90;       // 72 / 90 / 120
        public bool powerAutoGpuClocks = true;    // Let Horizon OS scale GPU clock dynamically
        public bool powerHighFoveation = true;    // Stronger peripheral foveation (keeps center sharp)
        public bool powerLightweightShader = false; // Skip Catmull-Rom + CAS sharpening

        // F-006 / F-009 / F-001 / F-002
        public float menuScale = 1.0f;
        public bool hasCompletedOnboarding = false;
        public int activeMediaSource = 0; // 0=HDMI, 1=Movies/DLNA, 2=Web Browser
        public string lastBrowserUrl = "https://duckduckgo.com";
        public string customDlnaHost = string.Empty;

        public void EnsureLightsInitialized()
        {
            // Keep legacy screenLights array allocated for backward compatibility
            if (screenLights == null || screenLights.Length != 10)
            {
                var next = new ScreenLightOverride[10];
                for (int i = 0; i < 10; i++)
                {
                    next[i] = (screenLights != null && i < screenLights.Length && screenLights[i] != null)
                        ? screenLights[i]
                        : new ScreenLightOverride();
                }
                screenLights = next;
            }
            else
            {
                for (int i = 0; i < 10; i++)
                {
                    if (screenLights[i] == null) screenLights[i] = new ScreenLightOverride();
                }
            }

            // F-016: Enforce exactly 14 ordered pre-made TV perimeter slots (4 Top, 3 Right, 4 Bottom, 3 Left).
            // Migrate cleanly from legacy scattered lists so ONLY the 4 corners (TL, TR, BL, BR) start enabled.
            if (screenEdgeLights == null) screenEdgeLights = new List<ScreenEdgeLight>();
            bool needsInit = screenEdgeLights.Count != ScreenEdgeLight.SlotCount;
            if (!needsInit)
            {
                for (int i = 0; i < ScreenEdgeLight.SlotCount; i++)
                {
                    if (screenEdgeLights[i] == null || screenEdgeLights[i].id != $"slot_{i}")
                    {
                        needsInit = true;
                        break;
                    }
                }
            }
            if (needsInit)
            {
                screenEdgeLights.Clear();
                for (int i = 0; i < ScreenEdgeLight.SlotCount; i++)
                {
                    screenEdgeLights.Add(new ScreenEdgeLight
                    {
                        id = $"slot_{i}",
                        slotIndex = i,
                        label = ScreenEdgeLight.GetSlotShortLabel(i),
                        enabled = ScreenEdgeLight.IsDefaultCornerSlot(i),
                        useCustom = false,
                        throwRange = ambilightRange,
                        glowIntensity = ambilightIntensity,
                        smoothing = ambilightSmoothing
                    });
                }
            }

            if (customLights == null) customLights = new List<CustomRoomLight>();
            if (customLights.Count > 14) customLights.RemoveRange(14, customLights.Count - 14);
            if (pictureFrames == null) pictureFrames = new List<WallPictureFrame>();
            if (pictureFrames.Count > 12) pictureFrames.RemoveRange(12, pictureFrames.Count - 12);
            if (roomWidgets == null) roomWidgets = new List<RoomWidgetData>();
            if (roomWidgets.Count > 8) roomWidgets.RemoveRange(8, roomWidgets.Count - 8);
        }

        public void Clamp()
        {
            EnsureLightsInitialized();
            screenWidthMeters = Mathf.Clamp(screenWidthMeters, 0.8f, 5.0f);
            curveRadiusMeters = Mathf.Clamp(curveRadiusMeters, 1.8f, 6.0f);
            renderScale = Mathf.Clamp(renderScale, 1.0f, 1.80f);
            sharpness = Mathf.Clamp01(sharpness);
            screenBrightness = Mathf.Clamp(screenBrightness, 0.2f, 1.5f);
            wallStandOffMeters = Mathf.Clamp(wallStandOffMeters, 0.01f, 0.2f);
            passthroughBrightness = Mathf.Clamp(passthroughBrightness, 0.1f, 1.0f);
            occlusionMode = Mathf.Clamp(occlusionMode, 0, 2);
            depthBias = Mathf.Clamp(depthBias, 0f, 0.25f);
            ambilightIntensity = Mathf.Clamp(ambilightIntensity, 0f, 3.0f);
            ambilightRange = Mathf.Clamp(ambilightRange, 0.5f, 8.0f);
            ambilightRangeTop = Mathf.Clamp(ambilightRangeTop, 0.0f, 8.0f);
            ambilightRangeBottom = Mathf.Clamp(ambilightRangeBottom, 0.0f, 8.0f);
            ambilightRangeLeft = Mathf.Clamp(ambilightRangeLeft, 0.0f, 8.0f);
            ambilightRangeRight = Mathf.Clamp(ambilightRangeRight, 0.0f, 8.0f);
            ambilightSmoothing = Mathf.Clamp(ambilightSmoothing, 0.04f, 0.95f);
            if (powerRefreshRateHz != 72 && powerRefreshRateHz != 90 && powerRefreshRateHz != 120)
                powerRefreshRateHz = 90;
            menuScale = Mathf.Clamp(menuScale, 0.65f, 1.55f);
            activeMediaSource = Mathf.Clamp(activeMediaSource, 0, 2);
            if (string.IsNullOrEmpty(lastBrowserUrl)) lastBrowserUrl = "https://duckduckgo.com";

            for (int i = 0; i < screenLights.Length; i++) screenLights[i].Clamp();
            for (int i = 0; i < screenEdgeLights.Count; i++)
            {
                if (screenEdgeLights[i] == null) screenEdgeLights[i] = new ScreenEdgeLight { id = Guid.NewGuid().ToString("N") };
                if (string.IsNullOrEmpty(screenEdgeLights[i].id)) screenEdgeLights[i].id = Guid.NewGuid().ToString("N");
                screenEdgeLights[i].Clamp();
            }
            for (int i = 0; i < customLights.Count; i++)
            {
                if (customLights[i] == null) customLights[i] = new CustomRoomLight { id = Guid.NewGuid().ToString("N") };
                if (string.IsNullOrEmpty(customLights[i].id)) customLights[i].id = Guid.NewGuid().ToString("N");
                customLights[i].Clamp();
            }
            for (int i = 0; i < pictureFrames.Count; i++)
            {
                if (pictureFrames[i] == null) pictureFrames[i] = new WallPictureFrame { id = Guid.NewGuid().ToString("N") };
                if (string.IsNullOrEmpty(pictureFrames[i].id)) pictureFrames[i].id = Guid.NewGuid().ToString("N");
                pictureFrames[i].Clamp();
            }
            for (int i = 0; i < roomWidgets.Count; i++)
            {
                if (roomWidgets[i] == null) roomWidgets[i] = new RoomWidgetData { id = Guid.NewGuid().ToString("N") };
                if (string.IsNullOrEmpty(roomWidgets[i].id)) roomWidgets[i].id = Guid.NewGuid().ToString("N");
                roomWidgets[i].Clamp();
            }
        }

        public Vector3 SavedPosition => new Vector3(savedPosX, savedPosY, savedPosZ);

        public Quaternion SavedRotation
        {
            get
            {
                var q = new Quaternion(savedRotX, savedRotY, savedRotZ, savedRotW);
                float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
                return magSq > 0.0001f ? q.normalized : Quaternion.identity;
            }
        }

        public void SetSavedPose(Vector3 pos, Quaternion rot, bool snapped)
        {
            hasSavedPose = true;
            snappedToWall = snapped;
            savedPosX = pos.x;
            savedPosY = pos.y;
            savedPosZ = pos.z;
            Quaternion n = rot.normalized;
            savedRotX = n.x;
            savedRotY = n.y;
            savedRotZ = n.z;
            savedRotW = n.w;
        }
    }

    /// <summary>
    /// Persists user preferences as JSON on disk (with PlayerPrefs backup) using debounced saves.
    /// </summary>
    public sealed class SettingsStore : MonoBehaviour
    {
        private const string PlayerPrefsKey = "MyGameRoom_SettingsJson";
        private const string FileName = "mygameroom_settings.json";
        private const float SaveDebounceSeconds = 0.5f;

        private AppSettings _current;
        private bool _dirty;
        private float _saveAtTime;
        private string _filePath;

        public AppSettings Current
        {
            get
            {
                if (_current == null)
                {
                    Load();
                }
                return _current;
            }
        }

        public event Action<AppSettings> OnSettingsChanged;

        private void Awake()
        {
            _filePath = Path.Combine(Application.persistentDataPath, FileName);
            Load();
        }

        private void Update()
        {
            if (_dirty && Time.unscaledTime >= _saveAtTime)
            {
                FlushToDisk();
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus && _dirty)
            {
                FlushToDisk();
            }
        }

        private void OnApplicationQuit()
        {
            if (_dirty)
            {
                FlushToDisk();
            }
        }

        public void NotifyChanged(bool immediateSave = false)
        {
            Current.Clamp();
            OnSettingsChanged?.Invoke(Current);

            if (immediateSave)
            {
                FlushToDisk();
            }
            else
            {
                _dirty = true;
                _saveAtTime = Time.unscaledTime + SaveDebounceSeconds;
            }
        }

        public void ResetToDefaults()
        {
            _current = new AppSettings();
            _current.Clamp();
            OnSettingsChanged?.Invoke(_current);
            FlushToDisk();
        }

        private void Load()
        {
            if (string.IsNullOrEmpty(_filePath))
            {
                _filePath = Path.Combine(Application.persistentDataPath, FileName);
            }

            string json = null;
            try
            {
                if (File.Exists(_filePath))
                {
                    json = File.ReadAllText(_filePath);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SettingsStore] Failed reading {_filePath}: {e.Message}");
            }

            if (string.IsNullOrEmpty(json))
            {
                json = PlayerPrefs.GetString(PlayerPrefsKey, string.Empty);
            }

            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    _current = JsonUtility.FromJson<AppSettings>(json) ?? new AppSettings();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[SettingsStore] Corrupt settings JSON, resetting: {e.Message}");
                    _current = new AppSettings();
                }
            }
            else
            {
                _current = new AppSettings();
            }

            _current.Clamp();
        }

        private void FlushToDisk()
        {
            _dirty = false;
            try
            {
                string json = JsonUtility.ToJson(Current, true);
                PlayerPrefs.SetString(PlayerPrefsKey, json);
                PlayerPrefs.Save();

                if (!string.IsNullOrEmpty(_filePath))
                {
                    File.WriteAllText(_filePath, json);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SettingsStore] Failed saving settings: {e.Message}");
            }
        }
    }
}
