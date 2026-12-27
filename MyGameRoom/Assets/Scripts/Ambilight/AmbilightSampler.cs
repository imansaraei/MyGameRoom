using CineHDMI.Core;
using CineHDMI.Screen;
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
        private const int SampleWidth = 32;
        private const int SampleHeight = 18;
        private const float SampleInterval = 0.04f; // 25 Hz
        private const float SaturationBoost = 1.28f;

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;

        private RenderTexture _downsampleRt;
        private readonly Color[] _targetColors = new Color[ZoneCount];
        private readonly Color[] _pixelGrid = new Color[SampleWidth * SampleHeight];
        private bool _readbackPending;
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

        /// <summary>Samples a 3x3 smoothed color at normalized screen coordinates (u,v in [0..1], bottom-left origin).</summary>
        public Color SampleColorAtUV(float u, float v)
        {
            if (!HasSample) return Color.black;
            int cx = Mathf.RoundToInt(Mathf.Clamp01(u) * (SampleWidth - 1));
            int cy = Mathf.RoundToInt(Mathf.Clamp01(v) * (SampleHeight - 1));
            int x0 = Mathf.Max(0, cx - 1);
            int x1 = Mathf.Min(SampleWidth - 1, cx + 1);
            int y0 = Mathf.Max(0, cy - 1);
            int y1 = Mathf.Min(SampleHeight - 1, cy + 1);
            return AverageGridRegion(x0, x1, y0, y1);
        }

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();

            _downsampleRt = new RenderTexture(SampleWidth, SampleHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "AmbilightDownsample_32x18",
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
            Graphics.Blit(src, _downsampleRt);
            _readbackPending = true;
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

            // 10 screen border zones matching original 16x9 ratios scaled 2x to 32x18
            _targetColors[0] = AverageGridRegion(0, 7, 14, 17);    // TL1
            _targetColors[1] = AverageGridRegion(8, 15, 14, 17);   // TL2
            _targetColors[2] = AverageGridRegion(16, 23, 14, 17);  // TR1
            _targetColors[3] = AverageGridRegion(24, 31, 14, 17);  // TR2
            _targetColors[4] = AverageGridRegion(0, 5, 4, 13);     // L
            _targetColors[5] = AverageGridRegion(26, 31, 4, 13);   // R
            _targetColors[6] = AverageGridRegion(0, 7, 0, 3);      // BL1
            _targetColors[7] = AverageGridRegion(8, 15, 0, 3);     // BL2
            _targetColors[8] = AverageGridRegion(16, 23, 0, 3);    // BR1
            _targetColors[9] = AverageGridRegion(24, 31, 0, 3);    // BR2

            HasSample = true;
            if (!_loggedFirstSample)
            {
                _loggedFirstSample = true;
                Debug.Log($"[AmbilightSampler] First AsyncGPUReadback succeeded (32x18, 10 zones + arbitrary UV, TL1={_targetColors[0]}, TR2={_targetColors[3]})");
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
            var avg = new Color(r / count, g / count, b / count, 1f);

            // Subtle vividness boost + smooth fade to black on very dark scenes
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
