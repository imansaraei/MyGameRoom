using System;
using CineHDMI.Core;
using UnityEngine;

namespace CineHDMI.Video
{
    public enum MediaSourceKind
    {
        Hdmi = 0,
        Movies = 1,
        Browser = 2
    }

    /// <summary>
    /// F-001 & F-002: Unified media source switcher ensuring only one source runs audio/rendering
    /// at a time (HDMI Capture, Local/DLNA Movies, or Free Native Android WebView Browser).
    /// </summary>
    public sealed class MediaSourceManager : MonoBehaviour
    {
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private UvcVideoBridge uvcBridge;
        [SerializeField] private MoviePlayerSource movieSource;
        [SerializeField] private WebBrowserSource browserSource;
        [SerializeField] private DlnaClient dlnaClient;
        [SerializeField] private LocalMovieScanner localScanner;

        public MediaSourceKind ActiveKind { get; private set; } = MediaSourceKind.Hdmi;
        public MoviePlayerSource MovieSource => movieSource;
        public WebBrowserSource BrowserSource => browserSource;
        public DlnaClient DlnaClient => dlnaClient;
        public LocalMovieScanner LocalScanner => localScanner;

        public Texture ActiveTexture
        {
            get
            {
                switch (ActiveKind)
                {
                    case MediaSourceKind.Movies: return movieSource != null ? movieSource.CurrentTexture : null;
                    case MediaSourceKind.Browser: return browserSource != null ? browserSource.CurrentTexture : null;
                    default: return uvcBridge != null ? uvcBridge.CurrentTexture : null;
                }
            }
        }

        public event Action<MediaSourceKind> OnSourceChanged;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (uvcBridge == null) uvcBridge = FindFirstObjectByType<UvcVideoBridge>();
            if (movieSource == null) movieSource = FindFirstObjectByType<MoviePlayerSource>();
            if (browserSource == null) browserSource = FindFirstObjectByType<WebBrowserSource>();
            if (dlnaClient == null) dlnaClient = FindFirstObjectByType<DlnaClient>();
            if (localScanner == null) localScanner = FindFirstObjectByType<LocalMovieScanner>();
        }

        private void Start()
        {
            int initial = settingsStore != null ? settingsStore.Current.activeMediaSource : 0;
            SwitchTo((MediaSourceKind)Mathf.Clamp(initial, 0, 2), save: false);
        }

        private void Update()
        {
            if (ActiveKind == MediaSourceKind.Browser && browserSource != null)
            {
                browserSource.Tick();
            }
        }

        public void SwitchTo(MediaSourceKind kind, bool save = true)
        {
            ActiveKind = kind;

            // Pause inactive sources so zero audio or CPU leaks across modes
            if (kind == MediaSourceKind.Hdmi)
            {
                movieSource?.Pause();
                browserSource?.SetBrowserActive(false);
                uvcBridge?.SetAudioMuted(false);
            }
            else if (kind == MediaSourceKind.Movies)
            {
                uvcBridge?.SetAudioMuted(true);
                browserSource?.SetBrowserActive(false);
            }
            else if (kind == MediaSourceKind.Browser)
            {
                uvcBridge?.SetAudioMuted(true);
                movieSource?.Pause();
                string url = settingsStore != null ? settingsStore.Current.lastBrowserUrl : "https://duckduckgo.com";
                browserSource?.SetBrowserActive(true, url);
            }

            if (save && settingsStore != null)
            {
                settingsStore.Current.activeMediaSource = (int)kind;
                settingsStore.NotifyChanged(immediateSave: true);
            }

            OnSourceChanged?.Invoke(kind);
            Debug.Log($"[MediaSourceManager] Switched source -> {kind}");
        }
    }
}
