using System;
using System.Collections.Generic;
using CineHDMI.Ambilight;
using CineHDMI.Core;
using CineHDMI.Screen;
using CineHDMI.Widgets;
using Meta.XR.MRUtilityKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace CineHDMI.Frames
{
    /// <summary>
    /// F-003, F-004, F-011, F-012, F-013, F-015: Manages up to 12 hangable wall picture frames
    /// (Borderless, 1.0 cm Rounded Optical Glass, Matte Black, Warm Oak, Gallery White),
    /// per-photo slideshow transforms, Painting filter, room Ambilight spill tinting,
    /// automatic wall-anchor recalibration, and selection-only contextual orbs.
    /// </summary>
    public sealed class PictureFrameManager : MonoBehaviour, ISpatialSelectable
    {
        public const int MaxFrames = 12;
        private const float ModeArmDelay = 0.25f;
        private const float FrameThickness = 0.022f;
        private const float GlassFrontZ = 0.0006f;
        private const float GlassThickness = 0.010f;     // F-013: Slimmer 1.0 cm glass matching cinema screen
        private const float GlassBevel = 0.0015f;        // 1.5 mm polished micro-bevel
        private const float GlassPhotoOffsetZ = -0.007f; // Back of 1.0 cm slab ends at +0.0036 m

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int CropSTId = Shader.PropertyToID("_CropST");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int AmbientSpillId = Shader.PropertyToID("_AmbientSpillColor");
        private static readonly int AmbilightGlowId = Shader.PropertyToID("_AmbilightGlow");
        private static readonly int HighlightId = Shader.PropertyToID("_HighlightAmount");
        private static readonly int FilterModeId = Shader.PropertyToID("_FilterMode");
        private static readonly int MaterialModeId = Shader.PropertyToID("_MaterialMode");
        private static readonly int CornerRadiusId = Shader.PropertyToID("_CornerRadius");
        private static readonly int FrameAspectId = Shader.PropertyToID("_FrameAspect");
        private static readonly int DepthBiasId = Shader.PropertyToID("_EnvironmentDepthBias");

        private sealed class FrameRuntime
        {
            public string id;
            public int lastStyle = -1;
            public Transform root;
            public MeshRenderer photoRenderer;
            public MeshFilter glassSlabFilter;
            public MeshRenderer glassSlabRenderer;
            public Mesh glassSlabMesh;
            public float lastSlabW = -1f;
            public float lastSlabH = -1f;
            public float nextSlideTime;
            public MeshRenderer borderTop, borderBottom, borderLeft, borderRight, matBack;
            public MaterialPropertyBlock photoMpb = new MaterialPropertyBlock();
            public MaterialPropertyBlock borderMpb = new MaterialPropertyBlock();
            public float hoverAnim;
        }

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private PhotoLibraryStore photoLibrary;
        [SerializeField] private RelightingController relightingController;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private RoomAnchorRecalibrator recalibrator;
        [SerializeField] private MRUK mruk;
        [SerializeField] private Material frameMaterial;
        [SerializeField] private Material glassSlabMaterial;

        private readonly Dictionary<string, FrameRuntime> _runtimes = new Dictionary<string, FrameRuntime>();
        private readonly List<string> _staleIds = new List<string>(16);
        private readonly List<string> _slidePlaylistBuf = new List<string>(32);

        private Mesh _quadMesh;
        private Mesh _cubeMesh;
        private Texture2D _whiteTex;
        private Texture2D _placeholderArtTex;

        private string _selectedFrameId = string.Empty;
        private string _hoveredFrameId;
        private string _placingFrameId;
        private bool _panelOpen;
        private float _modeArmTime;
        private float _nextSpillUpdate;

        // ISpatialSelectable
        public SpatialSelectableKind SelectableKind => SpatialSelectableKind.PictureFrame;
        public string SelectedItemId => _selectedFrameId;
        public string SelectedDisplayName => GetSelectedFrame()?.label ?? "Frame";

        public string SelectedFrameId => _selectedFrameId;
        public bool IsPlacingFrame => !string.IsNullOrEmpty(_placingFrameId);
        public int FrameCount => settingsStore != null ? settingsStore.Current.pictureFrames.Count : 0;

        public event Action<string> OnSelectionChanged;
        public event Action OnFramesListChanged;
        public event Action<ISpatialSelectable> OnSpatialSelected;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (photoLibrary == null) photoLibrary = FindFirstObjectByType<PhotoLibraryStore>();
            if (relightingController == null) relightingController = FindFirstObjectByType<RelightingController>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (recalibrator == null) recalibrator = FindFirstObjectByType<RoomAnchorRecalibrator>();
            if (mruk == null) mruk = FindFirstObjectByType<MRUK>();

            CreateSharedAssets();
            SyncVisualsFromSettings();
        }

        private void OnEnable()
        {
            if (photoLibrary != null) photoLibrary.OnLibraryChanged += SyncVisualsFromSettings;
            if (recalibrator != null) recalibrator.OnRoomRecalibrated += RecalibrateAllFrames;
        }

        private void OnDisable()
        {
            if (photoLibrary != null) photoLibrary.OnLibraryChanged -= SyncVisualsFromSettings;
            if (recalibrator != null) recalibrator.OnRoomRecalibrated -= RecalibrateAllFrames;
        }

        public void Deselect()
        {
            CancelPlacement();
            _selectedFrameId = string.Empty;
            OnSelectionChanged?.Invoke(_selectedFrameId);
        }

        public Vector3 GetSelectionAnchorPosition()
        {
            WallPictureFrame f = GetSelectedFrame();
            if (f == null || !_runtimes.TryGetValue(f.id, out FrameRuntime rt) || rt.root == null) return transform.position;
            ComputeFrameGeometryAndCrop(f, out float dispAspect, out _);
            float h = f.widthMeters / Mathf.Max(0.35f, dispAspect);
            return rt.root.position - Vector3.up * (h * 0.5f + 0.085f) + f.WallNormal * 0.025f;
        }

        public Vector3 GetSelectionFacingNormal()
        {
            WallPictureFrame f = GetSelectedFrame();
            return f != null ? f.WallNormal : Vector3.back;
        }

        public void StartMoveSelected()
        {
            if (!string.IsNullOrEmpty(_selectedFrameId)) StartPlaceFrame(_selectedFrameId);
        }

        public void StartSnapToWallSelected()
        {
            if (!string.IsNullOrEmpty(_selectedFrameId)) StartPlaceFrame(_selectedFrameId);
        }

        public void DeleteSelected()
        {
            if (!string.IsNullOrEmpty(_selectedFrameId)) DeleteFrame(_selectedFrameId);
        }

        /// <summary>F-012: Automatically recalibrates bound frames & migrates legacy v2.0.2 world-space frames.</summary>
        public void RecalibrateAllFrames()
        {
            if (settingsStore == null || recalibrator == null) return;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            bool changed = false;
            for (int i = 0; i < list.Count; i++)
            {
                WallPictureFrame frame = list[i];
                if (frame == null) continue;
                if (frame.hasWallBinding)
                {
                    if (recalibrator.ResolveWallPose(
                        frame.wallAnchorUuid, frame.localWallX, frame.localWallY, 0.012f,
                        frame.Position, frame.WallNormal, out Vector3 rPos, out Vector3 rNorm))
                    {
                        frame.Position = rPos;
                        frame.WallNormal = rNorm;
                        changed = true;
                    }
                }
                else
                {
                    // Legacy v2.0.2 migration: bind existing world-space frame to nearest wall anchor
                    if (recalibrator.BindToWall(frame.Position, frame.WallNormal, out string uuid, out float lx, out float ly))
                    {
                        frame.wallAnchorUuid = uuid;
                        frame.localWallX = lx;
                        frame.localWallY = ly;
                        frame.hasWallBinding = true;
                        changed = true;
                    }
                }
            }
            if (changed)
            {
                SyncVisualsFromSettings();
                settingsStore.NotifyChanged(immediateSave: false);
            }
        }

        private void OnDestroy()
        {
            foreach (var rt in _runtimes.Values)
            {
                if (rt != null && rt.glassSlabMesh != null) Destroy(rt.glassSlabMesh);
            }
            if (_quadMesh != null) Destroy(_quadMesh);
            if (_cubeMesh != null) Destroy(_cubeMesh);
            if (_whiteTex != null) Destroy(_whiteTex);
            if (_placeholderArtTex != null) Destroy(_placeholderArtTex);
        }

        private void CreateSharedAssets()
        {
            var tmpQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quadMesh = Instantiate(tmpQuad.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tmpQuad);

            var tmpCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cubeMesh = Instantiate(tmpCube.GetComponent<MeshFilter>().sharedMesh);
            Destroy(tmpCube);

            _whiteTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            _whiteTex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            _whiteTex.Apply();

            _placeholderArtTex = BuildPlaceholderArtTexture();

            if (frameMaterial == null)
            {
                Shader sh = Shader.Find("MyGameRoom/PictureFrame") ?? Shader.Find("Universal Render Pipeline/Unlit");
                frameMaterial = new Material(sh);
            }
            if (glassSlabMaterial == null)
            {
                Shader sh = Shader.Find("CineHDMI/CinemaBezel") ?? Shader.Find("Universal Render Pipeline/Unlit");
                glassSlabMaterial = new Material(sh);
            }
        }

        private static Texture2D BuildPlaceholderArtTexture()
        {
            const int w = 256, h = 192;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "PlaceholderFrameArt",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[w * h];
            Color top = new Color(0.11f, 0.14f, 0.25f);
            Color mid = new Color(0.45f, 0.30f, 0.65f);
            Color bot = new Color(0.95f, 0.56f, 0.36f);
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                Color row = v < 0.45f ? Color.Lerp(bot, mid, v / 0.45f) : Color.Lerp(mid, top, (v - 0.45f) / 0.55f);
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / (w - 1);
                    float sun = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.44f));
                    Color c = Color.Lerp(row, new Color(1f, 0.92f, 0.72f), Mathf.Clamp01(1f - sun * 4.2f) * 0.85f);
                    // Minimal horizon ridge silhouette
                    float ridge = 0.24f + Mathf.Sin(u * 9.5f) * 0.045f + Mathf.Cos(u * 21f) * 0.018f;
                    if (v < ridge) c = new Color(0.08f, 0.09f, 0.14f);
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        public void SelectFrame(string id, bool raiseSpatialEvent = false)
        {
            _selectedFrameId = id ?? string.Empty;
            OnSelectionChanged?.Invoke(_selectedFrameId);
            if (raiseSpatialEvent && FindFrame(_selectedFrameId) != null)
            {
                OnSpatialSelected?.Invoke(this);
            }
        }

        public WallPictureFrame GetSelectedFrame()
        {
            return FindFrame(_selectedFrameId);
        }

        public WallPictureFrame FindFrame(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return null;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].id == id) return list[i];
            }
            return null;
        }

        /// <summary>
        /// Computes cover-fit display aspect ratio and UV crop transform (scale.xy, offset.zw)
        /// so cropping or switching aspect ratios never stretches the photo.
        /// </summary>
        public static void ComputeFrameGeometryAndCrop(WallPictureFrame frame, out float displayAspect, out Vector4 cropST)
        {
            float fallbackPhotoAspect = frame != null ? frame.aspectRatio : 1.333f;
            ComputeFrameGeometryAndCrop(frame, fallbackPhotoAspect, out displayAspect, out cropST);
        }

        /// <summary>
        /// Keeps the frame's physical displayAspect locked to frame.aspectRatio (or aspectMode preset)
        /// while cover-fitting the incoming photo's actual aspect ratio without stretching.
        /// </summary>
        public static void ComputeFrameGeometryAndCrop(WallPictureFrame frame, float photoAspectOverride, out float displayAspect, out Vector4 cropST)
        {
            float frameAspect = frame != null ? Mathf.Clamp(frame.aspectRatio, 0.35f, 3.0f) : 1.333f;
            float photoAspect = Mathf.Clamp(photoAspectOverride, 0.35f, 3.0f);
            int mode = frame != null ? frame.aspectMode : 0;
            switch (mode)
            {
                case 1: displayAspect = 1.0f; break;         // 1:1
                case 2: displayAspect = 4f / 3f; break;      // 4:3
                case 3: displayAspect = 16f / 9f; break;     // 16:9
                case 4: displayAspect = 3f / 4f; break;      // 3:4
                case 5: displayAspect = 9f / 16f; break;     // 9:16
                default: displayAspect = frameAspect; break; // Auto (locked to frame aspect during slideshow)
            }

            float baseScaleX, baseScaleY;
            if (photoAspect > displayAspect)
            {
                baseScaleX = displayAspect / photoAspect;
                baseScaleY = 1f;
            }
            else
            {
                baseScaleX = 1f;
                baseScaleY = photoAspect / displayAspect;
            }

            float zoom = frame != null ? Mathf.Clamp(frame.cropZoom, 1.0f, 4.0f) : 1.0f;
            float panX = frame != null ? Mathf.Clamp(frame.cropPanX, -1f, 1f) : 0f;
            float panY = frame != null ? Mathf.Clamp(frame.cropPanY, -1f, 1f) : 0f;
            // F-003: Per-photo transform overrides inside this frame
            if (frame != null && !string.IsNullOrEmpty(frame.imageFileName) && frame.photoTransforms != null)
            {
                for (int i = 0; i < frame.photoTransforms.Count; i++)
                {
                    var pt = frame.photoTransforms[i];
                    if (pt != null && string.Equals(pt.fileName, frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        zoom = Mathf.Clamp(pt.cropZoom, 1.0f, 4.0f);
                        panX = Mathf.Clamp(pt.cropPanX, -1f, 1f);
                        panY = Mathf.Clamp(pt.cropPanY, -1f, 1f);
                        break;
                    }
                }
            }
            float scaleX = baseScaleX / zoom;
            float scaleY = baseScaleY / zoom;
            float maxOffX = (1f - scaleX) * 0.5f;
            float maxOffY = (1f - scaleY) * 0.5f;
            float offX = maxOffX + panX * maxOffX;
            float offY = maxOffY + panY * maxOffY;
            cropST = new Vector4(scaleX, scaleY, offX, offY);
        }

        public WallPictureFrame AddFrame(int style = 0)
        {
            if (settingsStore == null) return null;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            if (list.Count >= MaxFrames)
            {
                screenPlacement?.ShowDockNotice($"Max {MaxFrames} frames reached");
                return null;
            }

            string initialPhoto = string.Empty;
            float aspect = 1.333f;
            if (photoLibrary != null && photoLibrary.Photos.Count > 0)
            {
                initialPhoto = photoLibrary.Photos[list.Count % photoLibrary.Photos.Count].fileName;
                photoLibrary.GetOrLoadTexture(initialPhoto, out aspect);
            }

            Vector3 spawnPos = new Vector3(0f, 1.55f, 2.0f);
            Vector3 spawnNorm = Vector3.back;
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd.Normalize();
                spawnPos = cam.transform.position + fwd * 1.85f;
                spawnNorm = -fwd;
            }

            var frame = new WallPictureFrame
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 10),
                label = $"Frame {list.Count + 1}",
                imageFileName = initialPhoto,
                frameStyle = Mathf.Clamp(style, 0, 4),
                widthMeters = 0.65f,
                aspectRatio = aspect,
                ambilightGlow = 0.55f,
                enabled = true
            };
            frame.Position = spawnPos;
            frame.WallNormal = spawnNorm;
            frame.Clamp();

            list.Add(frame);
            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();

            _selectedFrameId = frame.id;
            OnSelectionChanged?.Invoke(_selectedFrameId);
            OnFramesListChanged?.Invoke();

            StartPlaceFrame(frame.id);
            return frame;
        }

        public void DeleteFrame(string id)
        {
            if (settingsStore == null || string.IsNullOrEmpty(id)) return;
            if (_placingFrameId == id) CancelPlacement();

            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] != null && list[i].id == id)
                {
                    list.RemoveAt(i);
                    break;
                }
            }

            if (_selectedFrameId == id)
                _selectedFrameId = list.Count > 0 ? list[0].id : string.Empty;

            settingsStore.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
            OnSelectionChanged?.Invoke(_selectedFrameId);
            OnFramesListChanged?.Invoke();
        }

        public void CyclePhotoForSelected(int delta)
        {
            WallPictureFrame frame = GetSelectedFrame();
            if (frame == null || photoLibrary == null || photoLibrary.Photos.Count == 0) return;

            if (frame.slideshowEnabled)
            {
                BuildActiveSlideshowPlaylist(frame, _slidePlaylistBuf);
                if (_slidePlaylistBuf.Count > 1)
                {
                    int pidx = -1;
                    for (int i = 0; i < _slidePlaylistBuf.Count; i++)
                    {
                        if (string.Equals(_slidePlaylistBuf[i], frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            pidx = i;
                            break;
                        }
                    }
                    int pnext = (pidx + delta + _slidePlaylistBuf.Count) % _slidePlaylistBuf.Count;
                    frame.imageFileName = _slidePlaylistBuf[pnext];
                    ResetSlideshowTimer(frame.id);
                    settingsStore?.NotifyChanged(immediateSave: true);
                    SyncVisualsFromSettings();
                    OnSelectionChanged?.Invoke(frame.id);
                    return;
                }
            }

            var photos = photoLibrary.Photos;
            int idx = -1;
            for (int i = 0; i < photos.Count; i++)
            {
                if (string.Equals(photos[i].fileName, frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }

            int next = (idx + delta + photos.Count) % photos.Count;
            frame.imageFileName = photos[next].fileName;
            if (!frame.slideshowEnabled)
            {
                photoLibrary.GetOrLoadTexture(frame.imageFileName, out float aspect);
                frame.aspectRatio = Mathf.Clamp(aspect, 0.4f, 2.8f);
            }
            ResetSlideshowTimer(frame.id);
            settingsStore?.NotifyChanged(immediateSave: true);
            SyncVisualsFromSettings();
            OnSelectionChanged?.Invoke(frame.id);
        }

        public void BuildActiveSlideshowPlaylist(WallPictureFrame frame, List<string> outList)
        {
            outList.Clear();
            if (frame == null || photoLibrary == null || photoLibrary.Photos.Count == 0) return;

            var photos = photoLibrary.Photos;
            if (!frame.slideshowUseCustomPhotos)
            {
                for (int i = 0; i < photos.Count; i++)
                {
                    if (!string.IsNullOrEmpty(photos[i].fileName))
                        outList.Add(photos[i].fileName);
                }
                return;
            }

            if (frame.slideshowPhotos == null || frame.slideshowPhotos.Count == 0) return;
            for (int i = 0; i < frame.slideshowPhotos.Count; i++)
            {
                string pick = frame.slideshowPhotos[i];
                if (string.IsNullOrEmpty(pick)) continue;

                bool exists = false;
                for (int j = 0; j < photos.Count; j++)
                {
                    if (string.Equals(photos[j].fileName, pick, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        pick = photos[j].fileName;
                        break;
                    }
                }
                if (!exists) continue;

                bool dup = false;
                for (int k = 0; k < outList.Count; k++)
                {
                    if (string.Equals(outList[k], pick, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                }
                if (!dup) outList.Add(pick);
            }
        }

        public bool IsPhotoInSlideshow(WallPictureFrame frame, string fileName)
        {
            if (frame == null || string.IsNullOrEmpty(fileName)) return false;
            if (!frame.slideshowUseCustomPhotos) return true;
            if (frame.slideshowPhotos == null) return false;
            for (int i = 0; i < frame.slideshowPhotos.Count; i++)
            {
                if (string.Equals(frame.slideshowPhotos[i], fileName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public void TogglePhotoInSlideshow(string frameId, string fileName)
        {
            WallPictureFrame frame = FindFrame(frameId);
            if (frame == null || photoLibrary == null || string.IsNullOrEmpty(fileName)) return;
            if (frame.slideshowPhotos == null) frame.slideshowPhotos = new List<string>();

            if (!frame.slideshowUseCustomPhotos)
            {
                frame.slideshowPhotos.Clear();
                var photos = photoLibrary.Photos;
                for (int i = 0; i < photos.Count; i++)
                {
                    string name = photos[i].fileName;
                    if (!string.IsNullOrEmpty(name) && !string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                        frame.slideshowPhotos.Add(name);
                }
                frame.slideshowUseCustomPhotos = true;
            }
            else
            {
                int removed = frame.slideshowPhotos.RemoveAll(p => string.Equals(p, fileName, StringComparison.OrdinalIgnoreCase));
                if (removed == 0)
                    frame.slideshowPhotos.Add(fileName);
            }

            OnSlideshowConfigChanged(frame.id);
            settingsStore?.NotifyChanged(immediateSave: true);
        }

        public void SetSlideshowUseAll(string frameId)
        {
            WallPictureFrame frame = FindFrame(frameId);
            if (frame == null) return;
            frame.slideshowUseCustomPhotos = false;
            if (frame.slideshowPhotos != null) frame.slideshowPhotos.Clear();
            OnSlideshowConfigChanged(frame.id);
            settingsStore?.NotifyChanged(immediateSave: true);
        }

        public void ClearSlideshowSelection(string frameId)
        {
            WallPictureFrame frame = FindFrame(frameId);
            if (frame == null) return;
            frame.slideshowUseCustomPhotos = true;
            if (frame.slideshowPhotos == null) frame.slideshowPhotos = new List<string>();
            else frame.slideshowPhotos.Clear();
            OnSlideshowConfigChanged(frame.id);
            settingsStore?.NotifyChanged(immediateSave: true);
        }

        public void OnSlideshowConfigChanged(string frameId)
        {
            if (string.IsNullOrEmpty(frameId)) return;
            WallPictureFrame frame = FindFrame(frameId);
            if (frame != null && frame.slideshowEnabled && _runtimes.TryGetValue(frameId, out FrameRuntime rt))
            {
                BuildActiveSlideshowPlaylist(frame, _slidePlaylistBuf);
                if (_slidePlaylistBuf.Count >= 1)
                {
                    bool inList = false;
                    for (int i = 0; i < _slidePlaylistBuf.Count; i++)
                    {
                        if (string.Equals(_slidePlaylistBuf[i], frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            inList = true;
                            break;
                        }
                    }
                    if (!inList)
                    {
                        frame.imageFileName = _slidePlaylistBuf[0];
                        ApplyFrameVisuals(rt, frame);
                        OnSelectionChanged?.Invoke(frame.id);
                    }
                }
            }
            ResetSlideshowTimer(frameId);
        }

        public void ResetSlideshowTimer(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!_runtimes.TryGetValue(id, out FrameRuntime rt) || rt == null) return;
            WallPictureFrame frame = FindFrame(id);
            rt.nextSlideTime = (frame != null && frame.slideshowEnabled)
                ? Time.unscaledTime + Mathf.Max(3f, frame.slideshowIntervalSeconds)
                : 0f;
        }

        private void AdvanceFrameSlide(FrameRuntime rt, WallPictureFrame frame, List<string> playlist)
        {
            if (playlist == null || playlist.Count < 2) return;
            int idx = -1;
            for (int i = 0; i < playlist.Count; i++)
            {
                if (string.Equals(playlist[i], frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            int next = (idx + 1) % playlist.Count;
            frame.imageFileName = playlist[next];
            ApplyFrameVisuals(rt, frame);
            if (_panelOpen && frame.id == _selectedFrameId)
                OnSelectionChanged?.Invoke(frame.id);
        }

        public void StartPlaceFrame(string id)
        {
            if (FindFrame(id) == null) return;
            _placingFrameId = id;
            _modeArmTime = Time.unscaledTime + ModeArmDelay;
            _selectedFrameId = id;
            OnSelectionChanged?.Invoke(_selectedFrameId);
            screenPlacement?.ShowDockNotice("Aim at a scanned wall & Pinch to hang (or [B] Cancel)");
        }

        public void CancelPlacement()
        {
            _placingFrameId = null;
        }

        public void SyncVisualsFromSettings()
        {
            if (settingsStore == null) return;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;

            if (string.IsNullOrEmpty(_selectedFrameId) && list.Count > 0)
                _selectedFrameId = list[0].id;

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
                if (_runtimes.TryGetValue(_staleIds[i], out FrameRuntime rt))
                {
                    if (rt.glassSlabMesh != null) Destroy(rt.glassSlabMesh);
                    if (rt.root != null) Destroy(rt.root.gameObject);
                }
                _runtimes.Remove(_staleIds[i]);
            }

            for (int i = 0; i < list.Count; i++)
            {
                WallPictureFrame frame = list[i];
                if (frame == null || string.IsNullOrEmpty(frame.id)) continue;

                if (!_runtimes.TryGetValue(frame.id, out FrameRuntime rt))
                {
                    rt = CreateFrameRuntime(frame);
                    _runtimes[frame.id] = rt;
                }

                ApplyFrameVisuals(rt, frame);
            }
        }

        private FrameRuntime CreateFrameRuntime(WallPictureFrame frame)
        {
            var rootGo = new GameObject($"WallFrame_{frame.label}_{frame.id}");
            rootGo.transform.SetParent(transform, false);

            MeshRenderer MakePart(string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(rootGo.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = frameMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                return mr;
            }

            var glassGo = new GameObject("GlassSlab");
            glassGo.transform.SetParent(rootGo.transform, false);
            var glassMesh = new Mesh { name = $"FrameGlassSlab_{frame.id}" };
            var glassFilter = glassGo.AddComponent<MeshFilter>();
            glassFilter.sharedMesh = glassMesh;
            var glassMr = glassGo.AddComponent<MeshRenderer>();
            glassMr.sharedMaterial = glassSlabMaterial;
            glassMr.shadowCastingMode = ShadowCastingMode.Off;
            glassMr.receiveShadows = false;
            glassGo.SetActive(false);

            return new FrameRuntime
            {
                id = frame.id,
                lastStyle = frame.frameStyle,
                root = rootGo.transform,
                photoRenderer = MakePart("Photo", _quadMesh),
                glassSlabFilter = glassFilter,
                glassSlabRenderer = glassMr,
                glassSlabMesh = glassMesh,
                matBack = MakePart("MatBack", _cubeMesh),
                borderTop = MakePart("BorderTop", _cubeMesh),
                borderBottom = MakePart("BorderBottom", _cubeMesh),
                borderLeft = MakePart("BorderLeft", _cubeMesh),
                borderRight = MakePart("BorderRight", _cubeMesh)
            };
        }

        private void ApplyFrameVisuals(FrameRuntime rt, WallPictureFrame frame)
        {
            if (rt == null || rt.root == null) return;
            rt.lastStyle = frame.frameStyle;
            rt.root.gameObject.SetActive(frame.enabled);

            // Front faces -Z (into room) matching CinemaScreen convention
            Vector3 flatNormal = Vector3.ProjectOnPlane(frame.WallNormal, Vector3.up);
            if (flatNormal.sqrMagnitude < 0.001f) flatNormal = frame.WallNormal;
            Vector3 wallN = flatNormal.normalized;
            rt.root.position = frame.Position + wallN * frame.wallOffsetMeters;
            rt.root.rotation = Quaternion.LookRotation(-wallN, Vector3.up);

            Texture2D photoTex = _placeholderArtTex;
            float photoAspect = frame.aspectRatio;
            if (!string.IsNullOrEmpty(frame.imageFileName) && photoLibrary != null)
            {
                Texture2D loaded = photoLibrary.GetOrLoadTexture(frame.imageFileName, out float loadedAspect);
                if (loaded != null)
                {
                    photoTex = loaded;
                    photoAspect = Mathf.Clamp(loadedAspect, 0.4f, 2.8f);
                    // Keep the frame's physical aspect ratio locked during slideshows
                    if (!frame.slideshowEnabled)
                        frame.aspectRatio = photoAspect;
                }
            }

            ComputeFrameGeometryAndCrop(frame, photoAspect, out float displayAspect, out Vector4 cropST);
            float w = frame.widthMeters;
            float h = w / Mathf.Max(0.35f, displayAspect);
            bool borderless = frame.frameStyle == 0;
            bool glass = frame.frameStyle == 1;
            float cornerRadiusMeters = Mathf.Clamp(h * CurvedScreenMesh.CornerRadiusRatio, 0.006f, Mathf.Min(w, h) * 0.20f);
            float cornerRadiusNorm = glass ? (cornerRadiusMeters / Mathf.Max(h, 0.01f)) : 0f;

            int activeFilter = frame.filterMode;
            if (!string.IsNullOrEmpty(frame.imageFileName) && frame.photoTransforms != null)
            {
                for (int i = 0; i < frame.photoTransforms.Count; i++)
                {
                    var pt = frame.photoTransforms[i];
                    if (pt != null && string.Equals(pt.fileName, frame.imageFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        activeFilter = Mathf.Clamp(pt.filterMode, 0, 8);
                        break;
                    }
                }
            }
            rt.photoMpb.SetTexture(MainTexId, photoTex);
            rt.photoMpb.SetVector(CropSTId, cropST);
            rt.photoMpb.SetColor(BaseColorId, Color.white);
            rt.photoMpb.SetFloat(AmbilightGlowId, frame.ambilightGlow);
            rt.photoMpb.SetFloat(FilterModeId, activeFilter);
            rt.photoMpb.SetFloat(MaterialModeId, 0f);
            rt.photoMpb.SetFloat(CornerRadiusId, cornerRadiusNorm);
            rt.photoMpb.SetFloat(FrameAspectId, displayAspect);
            rt.photoRenderer.SetPropertyBlock(rt.photoMpb);

            if (borderless)
            {
                // Flush zero-bezel print mounted directly against the wall
                rt.photoRenderer.transform.localPosition = new Vector3(0f, 0f, -0.002f);
                rt.photoRenderer.transform.localScale = new Vector3(w, h, 1f);
                if (rt.glassSlabRenderer != null) rt.glassSlabRenderer.gameObject.SetActive(false);
                rt.matBack.gameObject.SetActive(false);
                rt.borderTop.gameObject.SetActive(false);
                rt.borderBottom.gameObject.SetActive(false);
                rt.borderLeft.gameObject.SetActive(false);
                rt.borderRight.gameObject.SetActive(false);
                return;
            }

            if (glass)
            {
                // 2.0 cm rounded optical glass slab matching the Cinema Screen exactly
                rt.matBack.gameObject.SetActive(false);
                rt.borderTop.gameObject.SetActive(false);
                rt.borderBottom.gameObject.SetActive(false);
                rt.borderLeft.gameObject.SetActive(false);
                rt.borderRight.gameObject.SetActive(false);

                rt.photoRenderer.transform.localPosition = new Vector3(0f, 0f, GlassPhotoOffsetZ);
                rt.photoRenderer.transform.localScale = new Vector3(w, h, 1f);

                if (rt.glassSlabRenderer != null && rt.glassSlabMesh != null)
                {
                    rt.glassSlabRenderer.transform.localPosition = new Vector3(0f, 0f, GlassPhotoOffsetZ);
                    rt.glassSlabRenderer.transform.localScale = Vector3.one;
                    if (rt.glassSlabMesh.vertexCount == 0 ||
                        Mathf.Abs(w - rt.lastSlabW) > 0.0005f ||
                        Mathf.Abs(h - rt.lastSlabH) > 0.0005f)
                    {
                        CurvedScreenMesh.BuildFlatGlassSlabMesh(
                            rt.glassSlabMesh, w, h, cornerRadiusMeters,
                            GlassFrontZ, GlassThickness, GlassBevel, includeFrontFace: false);
                        rt.lastSlabW = w;
                        rt.lastSlabH = h;
                    }
                    rt.glassSlabRenderer.gameObject.SetActive(true);
                }
                return;
            }

            if (rt.glassSlabRenderer != null) rt.glassSlabRenderer.gameObject.SetActive(false);
            rt.matBack.gameObject.SetActive(true);
            rt.borderTop.gameObject.SetActive(true);
            rt.borderBottom.gameObject.SetActive(true);
            rt.borderLeft.gameObject.SetActive(true);
            rt.borderRight.gameObject.SetActive(true);

            float matPad = frame.frameStyle == 4 ? Mathf.Clamp(w * 0.08f, 0.03f, 0.08f) : 0f; // Gallery White inner mat
            float molding = Mathf.Clamp(w * 0.042f, 0.018f, 0.045f);
            float depth = FrameThickness;

            float outerW = w + matPad * 2f;
            float outerH = h + matPad * 2f;

            // Photo sits slightly in front (-Z) of the backing plate
            rt.photoRenderer.transform.localPosition = new Vector3(0f, 0f, -depth - 0.0015f);
            rt.photoRenderer.transform.localScale = new Vector3(w, h, 1f);

            // Backing plate (also acts as the white gallery mat when frameStyle == 4)
            rt.matBack.transform.localPosition = new Vector3(0f, 0f, -depth * 0.5f);
            rt.matBack.transform.localScale = new Vector3(outerW, outerH, depth);

            Color borderCol;
            switch (frame.frameStyle)
            {
                case 2: borderCol = new Color(0.10f, 0.11f, 0.13f, 1f); break; // Matte Black
                case 3: borderCol = new Color(0.56f, 0.39f, 0.24f, 1f); break; // Warm Oak
                default: borderCol = new Color(0.92f, 0.91f, 0.89f, 1f); break; // Gallery White
            }

            float borderMatMode = frame.frameStyle == 3 ? 1f : 0f; // Procedural wood grain ONLY on Oak
            rt.borderMpb.SetTexture(MainTexId, _whiteTex);
            rt.borderMpb.SetVector(CropSTId, new Vector4(1f, 1f, 0f, 0f));
            rt.borderMpb.SetColor(BaseColorId, frame.frameStyle == 4 ? new Color(0.95f, 0.94f, 0.91f, 1f) : borderCol);
            rt.borderMpb.SetFloat(AmbilightGlowId, frame.ambilightGlow);
            rt.borderMpb.SetFloat(FilterModeId, 0f);
            rt.borderMpb.SetFloat(MaterialModeId, frame.frameStyle == 4 ? 0f : borderMatMode);
            rt.borderMpb.SetFloat(CornerRadiusId, 0f);
            rt.matBack.SetPropertyBlock(rt.borderMpb);

            rt.borderMpb.SetColor(BaseColorId, borderCol);
            rt.borderMpb.SetFloat(MaterialModeId, borderMatMode);
            float bz = -depth * 0.55f;
            float bd = depth + 0.008f;
            rt.borderTop.transform.localPosition = new Vector3(0f, outerH * 0.5f + molding * 0.5f, bz);
            rt.borderTop.transform.localScale = new Vector3(outerW + molding * 2f, molding, bd);
            rt.borderTop.SetPropertyBlock(rt.borderMpb);

            rt.borderBottom.transform.localPosition = new Vector3(0f, -(outerH * 0.5f + molding * 0.5f), bz);
            rt.borderBottom.transform.localScale = new Vector3(outerW + molding * 2f, molding, bd);
            rt.borderBottom.SetPropertyBlock(rt.borderMpb);

            rt.borderLeft.transform.localPosition = new Vector3(-(outerW * 0.5f + molding * 0.5f), 0f, bz);
            rt.borderLeft.transform.localScale = new Vector3(molding, outerH, bd);
            rt.borderLeft.SetPropertyBlock(rt.borderMpb);

            rt.borderRight.transform.localPosition = new Vector3(outerW * 0.5f + molding * 0.5f, 0f, bz);
            rt.borderRight.transform.localScale = new Vector3(molding, outerH, bd);
            rt.borderRight.SetPropertyBlock(rt.borderMpb);
        }

        private void Update()
        {
            if (settingsStore == null || Time.unscaledTime < _nextSpillUpdate) return;
            _nextSpillUpdate = Time.unscaledTime + 0.05f; // ~20 Hz room-spill tinting

            if (frameMaterial != null && frameMaterial.HasProperty(DepthBiasId))
                frameMaterial.SetFloat(DepthBiasId, settingsStore.Current.depthBias);
            if (glassSlabMaterial != null && glassSlabMaterial.HasProperty(DepthBiasId))
                glassSlabMaterial.SetFloat(DepthBiasId, settingsStore.Current.depthBias);

            float now = Time.unscaledTime;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            for (int i = 0; i < list.Count; i++)
            {
                WallPictureFrame frame = list[i];
                if (frame == null || !frame.enabled) continue;
                if (!_runtimes.TryGetValue(frame.id, out FrameRuntime rt)) continue;

                if (frame.slideshowEnabled)
                {
                    BuildActiveSlideshowPlaylist(frame, _slidePlaylistBuf);
                    if (_slidePlaylistBuf.Count > 1)
                    {
                        float interval = Mathf.Max(3f, frame.slideshowIntervalSeconds);
                        if (rt.nextSlideTime <= 0f)
                            rt.nextSlideTime = now + interval;
                        else if (now >= rt.nextSlideTime)
                        {
                            rt.nextSlideTime = now + interval;
                            AdvanceFrameSlide(rt, frame, _slidePlaylistBuf);
                        }
                    }
                    else
                    {
                        rt.nextSlideTime = 0f;
                    }
                }
                else
                {
                    rt.nextSlideTime = 0f;
                }

                Color spill = relightingController != null
                    ? relightingController.SampleRoomLightAt(frame.Position, frame.WallNormal)
                    : Color.black;

                bool placing = _placingFrameId == frame.id;
                bool selInMenu = _panelOpen && _selectedFrameId == frame.id;
                bool hov = _hoveredFrameId == frame.id;
                // Keep photo colors 100% pure once the menu closes (and while selected for color-accurate editing)
                float photoHl = placing ? 0.35f : (hov ? 0.45f : 0f);
                float borderHl = placing ? 0.65f : (hov ? 0.60f : (selInMenu ? 0.50f : 0f));

                rt.photoMpb.SetColor(AmbientSpillId, spill);
                rt.photoMpb.SetFloat(AmbilightGlowId, frame.ambilightGlow);
                rt.photoMpb.SetFloat(HighlightId, photoHl);
                rt.photoRenderer.SetPropertyBlock(rt.photoMpb);

                if (frame.frameStyle > 1)
                {
                    rt.borderMpb.SetColor(AmbientSpillId, spill);
                    rt.borderMpb.SetFloat(AmbilightGlowId, frame.ambilightGlow);
                    rt.borderMpb.SetFloat(HighlightId, borderHl);
                    rt.borderTop.SetPropertyBlock(rt.borderMpb);
                    rt.borderBottom.SetPropertyBlock(rt.borderMpb);
                    rt.borderLeft.SetPropertyBlock(rt.borderMpb);
                    rt.borderRight.SetPropertyBlock(rt.borderMpb);
                }
            }
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            bool selectDown,
            bool blockedByUi,
            bool panelOpen,
            out bool hitFrame,
            out Vector3 hitPoint)
        {
            _panelOpen = panelOpen;
            hitFrame = false;
            hitPoint = Vector3.zero;
            _hoveredFrameId = null;

            if (IsPlacingFrame)
            {
                if (OVRInput.GetDown(OVRInput.RawButton.B))
                {
                    CancelPlacement();
                    return;
                }

                WallPictureFrame frame = FindFrame(_placingFrameId);
                if (frame == null) { CancelPlacement(); return; }

                hitFrame = true;
                if (hasRay)
                {
                    MRUKRoom room = mruk != null ? mruk.GetCurrentRoom() : null;
                    var filter = new LabelFilter(MRUKAnchor.SceneLabels.WALL_FACE | MRUKAnchor.SceneLabels.INNER_WALL_FACE);
                    if (room != null && room.Raycast(ray, 10f, filter, out RaycastHit hit, out _))
                    {
                        Vector3 n = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
                        if (n.sqrMagnitude < 0.001f) n = hit.normal;
                        n.Normalize();
                        frame.Position = hit.point + n * 0.012f;
                        frame.WallNormal = n;
                        hitPoint = frame.Position;
                    }
                    else
                    {
                        frame.Position = ray.GetPoint(2.0f);
                        Vector3 n = Vector3.ProjectOnPlane(-ray.direction, Vector3.up);
                        frame.WallNormal = n.sqrMagnitude > 0.001f ? n.normalized : Vector3.back;
                        hitPoint = frame.Position;
                    }

                    if (_runtimes.TryGetValue(frame.id, out FrameRuntime rt))
                        ApplyFrameVisuals(rt, frame);

                    bool confirmKey = OVRInput.GetDown(OVRInput.RawButton.A);
                    if ((selectDown || confirmKey) && Time.unscaledTime >= _modeArmTime)
                    {
                        if (recalibrator != null && recalibrator.BindToWall(frame.Position, frame.WallNormal, out string uuid, out float lx, out float ly))
                        {
                            frame.wallAnchorUuid = uuid;
                            frame.localWallX = lx;
                            frame.localWallY = ly;
                            frame.hasWallBinding = true;
                        }
                        _placingFrameId = null;
                        settingsStore?.NotifyChanged(immediateSave: true);
                        screenPlacement?.ShowDockNotice($"{frame.label} hung!");
                    }
                }
                return;
            }

            if (!hasRay || blockedByUi || settingsStore == null) return;

            float bestT = float.MaxValue;
            string bestId = null;
            Vector3 bestHit = Vector3.zero;
            List<WallPictureFrame> list = settingsStore.Current.pictureFrames;
            for (int i = 0; i < list.Count; i++)
            {
                WallPictureFrame frame = list[i];
                if (frame == null || !frame.enabled) continue;
                if (!_runtimes.TryGetValue(frame.id, out FrameRuntime rt) || rt.root == null) continue;

                var plane = new Plane(frame.WallNormal, rt.root.position);
                if (!plane.Raycast(ray, out float enter) || enter <= 0.05f || enter > 10f || enter >= bestT) continue;
                Vector3 wp = ray.GetPoint(enter);
                Vector3 lp = rt.root.InverseTransformPoint(wp);
                ComputeFrameGeometryAndCrop(frame, out float dispAspect, out _);
                float hw = frame.widthMeters * 0.54f;
                float hh = (frame.widthMeters / Mathf.Max(0.35f, dispAspect)) * 0.54f;
                if (Mathf.Abs(lp.x) <= hw && Mathf.Abs(lp.y) <= hh)
                {
                    bestT = enter;
                    bestId = frame.id;
                    bestHit = wp;
                }
            }

            if (bestId != null)
            {
                _hoveredFrameId = bestId;
                hitFrame = true;
                hitPoint = bestHit;
                if (selectDown) SelectFrame(bestId, raiseSpatialEvent: true);
            }
        }
    }
}
