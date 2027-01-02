using System;
using UnityEngine;

namespace CineHDMI.Video
{
    /// <summary>
    /// F-002: Free native Android WebView browser projected onto My Cave's main glass screen.
    /// Completely pauses rendering & JS timers when inactive so HDMI/gaming stays zero-overhead.
    /// </summary>
    public sealed class WebBrowserSource : MonoBehaviour, IVideoSource
    {
        public const int BrowserWidth = 1280;
        public const int BrowserHeight = 720;

        public static readonly (string label, string url)[] Bookmarks =
        {
            ("Search", "https://duckduckgo.com"),
            ("YouTube", "https://www.youtube.com"),
            ("Wikipedia", "https://en.wikipedia.org"),
            ("Reddit", "https://www.reddit.com"),
            ("GitHub", "https://github.com/imansaraei/MyGameRoom")
        };

        private Texture2D _browserTexture;
        private bool _active;
        private int _lastSeq = -1;
        private float _nextPollTime;
        private TouchScreenKeyboard _keyboard;
        private string _pendingKeyboardText = string.Empty;

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaClass _bridge;
        private bool _initialized;
#endif

        public Texture CurrentTexture => _browserTexture;
        public bool IsLiveSignal => _active && _browserTexture != null;
        public bool FlipY => true;
        public int Width => BrowserWidth;
        public int Height => BrowserHeight;
        public string SourceLabel => $"Web: {CurrentTitle}";

        public string CurrentUrl { get; private set; } = "https://duckduckgo.com";
        public string CurrentTitle { get; private set; } = "Browser";
        public int LoadProgress { get; private set; }
        public bool IsActive => _active;

        private void Awake()
        {
            _browserTexture = new Texture2D(BrowserWidth, BrowserHeight, TextureFormat.RGBA32, false, false)
            {
                name = "WebBrowserSurface",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] blank = new Color32[BrowserWidth * BrowserHeight];
            var bg = new Color32(24, 28, 36, 255);
            for (int i = 0; i < blank.Length; i++) blank[i] = bg;
            _browserTexture.SetPixels32(blank);
            _browserTexture.Apply(false, false);
        }

        public void SetBrowserActive(bool active, string initialUrl = null)
        {
            _active = active;
            if (!string.IsNullOrEmpty(initialUrl)) CurrentUrl = initialUrl;

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (_bridge == null) _bridge = new AndroidJavaClass("com.cinehdmi.uvc.QuestWebViewBridge");
                if (active && !_initialized)
                {
                    using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                    {
                        _bridge.CallStatic("initialize", activity, BrowserWidth, BrowserHeight, CurrentUrl);
                    }
                    _initialized = true;
                }
                if (_initialized)
                {
                    _bridge.CallStatic("setActive", active);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WebBrowserSource] SetActive error: {ex.Message}");
            }
#endif
        }

        public void Tick()
        {
            if (_keyboard != null && _keyboard.status != TouchScreenKeyboard.Status.Visible)
            {
                if (_keyboard.status == TouchScreenKeyboard.Status.Done && !string.IsNullOrWhiteSpace(_keyboard.text))
                {
                    Navigate(_keyboard.text);
                }
                _keyboard = null;
            }

            if (!_active || Time.unscaledTime < _nextPollTime) return;
            _nextPollTime = Time.unscaledTime + 0.055f; // ~18 Hz

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_initialized || _bridge == null) return;
            try
            {
                CurrentUrl = _bridge.CallStatic<string>("getCurrentUrl") ?? CurrentUrl;
                CurrentTitle = _bridge.CallStatic<string>("getCurrentTitle") ?? CurrentTitle;
                LoadProgress = _bridge.CallStatic<int>("getLoadProgress");

                int seq = _bridge.CallStatic<int>("getFrameSequence");
                if (seq != _lastSeq)
                {
                    byte[] jpeg = _bridge.CallStatic<byte[]>("getLatestFrameJpeg");
                    if (jpeg != null && jpeg.Length > 100)
                    {
                        _browserTexture.LoadImage(jpeg, markNonReadable: false);
                        _lastSeq = seq;
                    }
                }
            }
            catch { }
#endif
        }

        public void OpenUrlKeyboard()
        {
            _pendingKeyboardText = CurrentUrl;
            _keyboard = TouchScreenKeyboard.Open(_pendingKeyboardText, TouchScreenKeyboardType.URL, false, false, false, false, "Enter URL or search...");
        }

        public void Navigate(string urlOrQuery)
        {
            if (string.IsNullOrWhiteSpace(urlOrQuery)) return;
            CurrentUrl = urlOrQuery.Trim();
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("loadUrl", CurrentUrl);
#endif
        }

        public void GoBack()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("goBack");
#endif
        }

        public void GoForward()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("goForward");
#endif
        }

        public void Reload()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("reload");
#endif
        }

        public void HandleScreenClick(Vector2 screenUv)
        {
            if (!_active) return;
            // Convert bottom-left Unity UV to top-left Android WebView coordinate
            float nx = Mathf.Clamp01(screenUv.x);
            float ny = Mathf.Clamp01(1f - screenUv.y);
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("sendTouchClick", nx, ny);
#endif
        }

        public void ScrollPage(int deltaY)
        {
            if (!_active) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            _bridge?.CallStatic("scrollBy", 0, deltaY);
#endif
        }

        private void OnDestroy()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_initialized && _bridge != null)
            {
                try { _bridge.CallStatic("destroy"); } catch { }
            }
            _bridge?.Dispose();
            _bridge = null;
#endif
            if (_browserTexture != null)
            {
                Destroy(_browserTexture);
                _browserTexture = null;
            }
        }
    }
}
