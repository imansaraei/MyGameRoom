using CineHDMI.Core;
using CineHDMI.Screen;
using CineHDMI.Video;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace CineHDMI.Ambilight
{
    /// <summary>
    /// Samples screen colors asynchronously at ~25 Hz using a tiny 32x18 downsampled
    /// RenderTexture blit + AsyncGPUReadback (strictly zero synchronous Texture2D.ReadPixels).
    /// Produces 10 edge zone colors (TL1..BR2) AND supports arbitrary SampleColorAtUV(u, v)
    /// queries for custom screen-linked lamps and orbs.
    /// </summary>
    public sealed class AmbilightSampler : MonoBehaviour
    {
        public const int ZoneCount = 10;
        private const int SampleWidth = 16;
        private const int SampleHeight = 9;
        private const float SampleInterval = 0.04f; // 25 Hz
        private const float StaleReadbackTimeout = 0.40f;
        private const float SaturationBoost = 1.28f;

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private UvcVideoBridge uvcBridge;
        [SerializeField] private Material yuy2BlitMaterial;

        private RenderTexture _downsampleRt;
        private readonly Color[] _targetColors = new Color[ZoneCount];
        private readonly Color[] _pixelGrid = new Color[SampleWidth * SampleHeight];
        private bool _readbackPending;
        private float _readbackRequestedAt;
        private bool _alive = true;
        private bool _loggedFirstSample;
        private float _nextSampleTime;
        private int _samplesThisWindow;
        private float _fpsWindowStart;

        public bool HasSample { get; private set; }
        public float SampleHz { get; private set; }

        public Color GetTargetColor(int zoneIndex)
        {
            if (zoneIndex < 0 || zoneIndex >= ZoneCount) return Color.black;
            return _targetColors[zoneIndex];
        }

        /// <summary>Samples a smooth bilinear-filtered color at normalized screen coordinates (u,v in [0..1], bottom-left origin).</summary>
        public Color SampleColorAtUV(float u, float v)
        {
            if (!HasSample) return Color.black;
            float fx = Mathf.Clamp01(u) * (SampleWidth - 1);
            float fy = Mathf.Clamp01(v) * (SampleHeight - 1);
            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(SampleWidth - 1, x0 + 1);
            int y1 = Mathf.Min(SampleHeight - 1, y0 + 1);
            float tx = fx - x0;
            float ty = fy - y0;

            Color c00 = _pixelGrid[y0 * SampleWidth + x0];
            Color c10 = _pixelGrid[y0 * SampleWidth + x1];
            Color c01 = _pixelGrid[y1 * SampleWidth + x0];
            Color c11 = _pixelGrid[y1 * SampleWidth + x1];
            Color avg = Color.Lerp(Color.Lerp(c00, c10, tx), Color.Lerp(c01, c11, tx), ty);
            return BoostAndFade(avg);
        }

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (uvcBridge == null) uvcBridge = FindFirstObjectByType<UvcVideoBridge>();
            if (yuy2BlitMaterial == null)
            {
                Shader sh = Shader.Find("MyCave/Yuy2ToRgbaBlit");
                if (sh != null) yuy2BlitMaterial = new Material(sh);
            }

            _downsampleRt = new RenderTexture(SampleWidth, SampleHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "AmbilightDownsample_16x9",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            _downsampleRt.Create();
            _fpsWindowStart = Time.unscaledTime;
        }

        private void OnDestroy()
        {
            _alive = false;
            if (_downsampleRt != null)
            {
                _downsampleRt.Release();
                Destroy(_downsampleRt);
                _downsampleRt = null;
            }
        }

        private void Update()
        {
            if (settingsStore == null || !settingsStore.Current.ambilightEnabled)
            {
                SampleHz = 0f;
                return;
            }

            if (_readbackPending && Time.unscaledTime - _readbackRequestedAt > StaleReadbackTimeout)
            {
                _readbackPending = false;
            }

            if (_readbackPending || Time.unscaledTime < _nextSampleTime || _downsampleRt == null)
            {
                return;
            }

            Texture src = screenPlacement != null ? screenPlacement.ActiveVideoTexture : null;
            if (src == null)
            {
                return;
            }

            _nextSampleTime = Time.unscaledTime + SampleInterval;
            bool isPackedYuy2 = screenPlacement != null && screenPlacement.IsShowingLiveHdmi &&
                                uvcBridge != null && uvcBridge.IsPackedYuy2 &&
                                src == uvcBridge.RawStagingTexture && yuy2BlitMaterial != null;
            if (isPackedYuy2)
            {
                yuy2BlitMaterial.SetFloat("_UvcYuy2SwapUV", uvcBridge.PackedPixelFormat == 2 ? 1f : 0f);
                yuy2BlitMaterial.SetFloat("_FlipY", 0f);
                Graphics.Blit(src, _downsampleRt, yuy2BlitMaterial);
            }
            else
            {
                Graphics.Blit(src, _downsampleRt);
            }
            _readbackPending = true;
            _readbackRequestedAt = Time.unscaledTime;
            AsyncGPUReadback.Request(_downsampleRt, 0, TextureFormat.RGBA32, OnReadbackComplete);
        }

        private void OnReadbackComplete(AsyncGPUReadbackRequest req)
        {
            _readbackPending = false;
            if (!_alive)
            {
                return;
            }
            if (req.hasError)
            {
                Debug.LogWarning("[AmbilightSampler] AsyncGPUReadback returned an error.");
                return;
            }

            NativeArray<Color32> pixels = req.GetData<Color32>();
            if (pixels.Length < SampleWidth * SampleHeight)
            {
                return;
            }

            bool flipY = settingsStore != null && settingsStore.Current.userFlipY;
            const float inv = 1f / 255f;

            // Normalize into bottom-left visible orientation (y=0 bottom, y=17 top)
            for (int y = 0; y < SampleHeight; y++)
            {
                int sy = flipY ? (SampleHeight - 1 - y) : y;
                int srcRow = sy * SampleWidth;
                int dstRow = y * SampleWidth;
                for (int x = 0; x < SampleWidth; x++)
                {
                    Color32 c = pixels[srcRow + x];
                    _pixelGrid[dstRow + x] = new Color(c.r * inv, c.g * inv, c.b * inv, 1f);
                }
            }

            // 10 screen border zones matching CineHDMI v1.0.4 16x9 layout
            _targetColors[0] = AverageGridRegion(0, 3, 7, 8);    // TL1
            _targetColors[1] = AverageGridRegion(4, 7, 7, 8);    // TL2
            _targetColors[2] = AverageGridRegion(8, 11, 7, 8);   // TR1
            _targetColors[3] = AverageGridRegion(12, 15, 7, 8);  // TR2
            _targetColors[4] = AverageGridRegion(0, 2, 2, 6);    // L
            _targetColors[5] = AverageGridRegion(13, 15, 2, 6);  // R
            _targetColors[6] = AverageGridRegion(0, 3, 0, 1);    // BL1
            _targetColors[7] = AverageGridRegion(4, 7, 0, 1);    // BL2
            _targetColors[8] = AverageGridRegion(8, 11, 0, 1);   // BR1
            _targetColors[9] = AverageGridRegion(12, 15, 0, 1);  // BR2

            HasSample = true;
            if (!_loggedFirstSample)
            {
                _loggedFirstSample = true;
                Debug.Log($"[AmbilightSampler] First AsyncGPUReadback succeeded (16x9, 10 zones + bilinear UV, TL1={_targetColors[0]}, TR2={_targetColors[3]})");
            }

            _samplesThisWindow++;
            float elapsed = Time.unscaledTime - _fpsWindowStart;
            if (elapsed >= 1.0f)
            {
                SampleHz = _samplesThisWindow / elapsed;
                _samplesThisWindow = 0;
                _fpsWindowStart = Time.unscaledTime;
            }
        }

        private Color AverageGridRegion(int x0, int x1, int y0, int y1)
        {
            float r = 0f, g = 0f, b = 0f;
            int count = 0;

            for (int y = y0; y <= y1; y++)
            {
                int rowOffset = y * SampleWidth;
                for (int x = x0; x <= x1; x++)
                {
                    Color c = _pixelGrid[rowOffset + x];
                    r += c.r;
                    g += c.g;
                    b += c.b;
                    count++;
                }
            }

            if (count == 0) return Color.black;
            return BoostAndFade(new Color(r / count, g / count, b / count, 1f));
        }

        private static Color BoostAndFade(Color avg)
        {
            Color.RGBToHSV(avg, out float h, out float s, out float v);
            if (v < 0.04f)
            {
                return Color.black;
            }
            float blackFade = Mathf.InverseLerp(0.04f, 0.14f, v);
            s = Mathf.Clamp01(s * SaturationBoost);
            v = Mathf.Clamp01(v * blackFade);
            return Color.HSVToRGB(h, s, v);
        }
    }
}
