using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CineHDMI.Core
{
    [Serializable]
    public sealed class ScreenEdgeLight
    {
        public string id = string.Empty;
        public string label = "Top-Left";
        public bool enabled = true;
        public bool useCustom = false;
        // Perimeter position normalized clockwise around screen edge:
        // 0..1 = top (left->right), 1..2 = right (top->bottom),
        // 2..3 = bottom (right->left), 3..4 = left (bottom->top).
        // Corners: TL=0.08, TR=0.92, BR=2.08, BL=2.92
        public float edgeT = 0.08f;
        public float throwRange = 4.2f;
        public float glowIntensity = 1.25f;
        public float smoothing = 0.22f;

        public void Clamp()
        {
            edgeT = Mathf.Repeat(edgeT, 4.0f);
            throwRange = Mathf.Clamp(throwRange, 0.0f, 8.0f);
            glowIntensity = Mathf.Clamp(glowIntensity, 0.0f, 3.0f);
            smoothing = Mathf.Clamp(smoothing, 0.04f, 0.95f);
        }

        public Vector2 GetSampleUV()
        {
            float t = Mathf.Repeat(edgeT, 4.0f);
            if (t < 1f) return new Vector2(Mathf.Lerp(0.06f, 0.94f, t), 0.92f);          // Top edge
            if (t < 2f) return new Vector2(0.92f, Mathf.Lerp(0.92f, 0.08f, t - 1f));     // Right edge
            if (t < 3f) return new Vector2(Mathf.Lerp(0.94f, 0.06f, t - 2f), 0.08f);     // Bottom edge
            return new Vector2(0.08f, Mathf.Lerp(0.08f, 0.92f, t - 3f));                 // Left edge
        }

        public string EdgeSideName()
        {
            float t = Mathf.Repeat(edgeT, 4.0f);
            if (t < 1f) return "Top";
            if (t < 2f) return "Right";
            if (t < 3f) return "Bottom";
            return "Left";
        }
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
        public bool showSeconds = false;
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

            // F-016: Default 4 corner-biased screen-edge Ambilight points (TL, TR, BR, BL)
            if (screenEdgeLights == null) screenEdgeLights = new List<ScreenEdgeLight>();
            if (screenEdgeLights.Count == 0)
            {
                screenEdgeLights.Add(new ScreenEdgeLight { id = "edge_tl", label = "Top-Left", edgeT = 0.08f, throwRange = ambilightRange, glowIntensity = ambilightIntensity, smoothing = ambilightSmoothing });
                screenEdgeLights.Add(new ScreenEdgeLight { id = "edge_tr", label = "Top-Right", edgeT = 0.92f, throwRange = ambilightRange, glowIntensity = ambilightIntensity, smoothing = ambilightSmoothing });
                screenEdgeLights.Add(new ScreenEdgeLight { id = "edge_br", label = "Bottom-Right", edgeT = 2.08f, throwRange = ambilightRange, glowIntensity = ambilightIntensity, smoothing = ambilightSmoothing });
                screenEdgeLights.Add(new ScreenEdgeLight { id = "edge_bl", label = "Bottom-Left", edgeT = 2.92f, throwRange = ambilightRange, glowIntensity = ambilightIntensity, smoothing = ambilightSmoothing });
            }
            if (screenEdgeLights.Count > 24) screenEdgeLights.RemoveRange(24, screenEdgeLights.Count - 24);

            if (customLights == null) customLights = new List<CustomRoomLight>();
            if (customLights.Count > 20) customLights.RemoveRange(20, customLights.Count - 20);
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
