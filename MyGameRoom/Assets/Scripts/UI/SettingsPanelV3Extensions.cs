using System.Collections.Generic;
using CineHDMI.Core;
using CineHDMI.Video;
using CineHDMI.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    /// <summary>
    /// My Cave v3.0.0 extensions for SettingsPanelController (partial class):
    /// - Sources Tab (F-001 HDMI / Local Movies / DLNA + F-002 Web Browser)
    /// - Power Tab (F-017 real-time BatteryManager telemetry + 4 individual Tier 1 toggles, no presets)
    /// - Menu FloatingOrbBar (F-006 Resize | Move | red-hover Close X)
    /// - Dynamic Screen-Edge Ambilight controls (F-016) & Room Widgets quick spawn (F-010)
    /// </summary>
    public sealed partial class SettingsPanelController
    {
        [SerializeField] private MediaSourceManager mediaSourceManager;
        [SerializeField] private PowerTelemetryReader powerTelemetry;
        [SerializeField] private RoomAnchorRecalibrator roomRecalibrator;
        [SerializeField] private RoomWidgetManager roomWidgetManager;
        [SerializeField] private OnboardingController onboardingController;

        private FloatingOrbBar _menuOrbBar;
        private Vector3 _menuDragStartOrigin;
        private Vector3 _menuDragStartPos;
        private float _menuDragStartScale = 1f;

        // Sources tab refs
        private Button _btnSrcHdmi, _btnSrcMovies, _btnSrcBrowser;
        private GameObject _srcHdmiPane, _srcMoviesPane, _srcBrowserPane;
        private Text _moviesStatusText, _moviesTimeText, _browserUrlText, _browserStatusText;
        private readonly Button[] _mediaListBtns = new Button[8];
        private readonly Text[] _mediaListTexts = new Text[8];
        private readonly string[] _mediaListUris = new string[8];
        private readonly string[] _mediaListTitles = new string[8];
        private readonly bool[] _mediaListIsLocal = new bool[8];

        // Power tab refs (F-017)
        private Text _powerReadoutText;
        private Text _powerDeltaText;
        private Text _powerCtrlBatText;
        private Button _btnHz72, _btnHz90, _btnHz120;
        private Button _btnAutoGpu, _btnHighFov, _btnLightShader;
        private Text _txtAutoGpu, _txtHighFov, _txtLightShader;
        private Image _dotAutoGpu, _dotHighFov, _dotLightShader;

        // Widgets / Edge points helper refs
        private Text _edgeSummaryText;
        private Button _btnEdgeMarkers;
        private Text _txtEdgeMarkers;
        private Image _dotEdgeMarkers;

        private void EnsureV3Refs()
        {
            if (mediaSourceManager == null) mediaSourceManager = FindFirstObjectByType<MediaSourceManager>();
            if (powerTelemetry == null) powerTelemetry = FindFirstObjectByType<PowerTelemetryReader>();
            if (roomRecalibrator == null) roomRecalibrator = FindFirstObjectByType<RoomAnchorRecalibrator>();
            if (roomWidgetManager == null) roomWidgetManager = FindFirstObjectByType<RoomWidgetManager>();
            if (onboardingController == null) onboardingController = FindFirstObjectByType<OnboardingController>();
        }

        private void BuildMenuOrbBar()
        {
            EnsureV3Refs();
            if (_menuOrbBar != null || panelCanvas == null) return;
            var go = new GameObject("MenuFloatingOrbBar");
            go.transform.SetParent(panelCanvas.transform, false);
            // Positioned centered cleanly below the 1.0 cm frosted glass slab
            go.transform.localPosition = new Vector3(0f, -PanelHeightPx * 0.5f - 108f, -18f);
            go.transform.localScale = Vector3.one / PanelTargetScale; // back to meters!
            _menuOrbBar = go.AddComponent<FloatingOrbBar>();
            _menuOrbBar.SetOrbs(new List<FloatingOrbDef>
            {
                new FloatingOrbDef
                {
                    id = "menu_resize",
                    icon = OrbIconKind.Resize,
                    tooltip = "Resize Menu (Up/Down)",
                    isContinuousDrag = true,
                    onDragStart = _ => _menuDragStartScale = settingsStore != null ? settingsStore.Current.menuScale : 1f,
                    onDragUpdate = (delta, commit) =>
                    {
                        float ns = Mathf.Clamp(_menuDragStartScale + delta.y * 2.2f, 0.65f, 1.55f);
                        if (settingsStore != null)
                        {
                            settingsStore.Current.menuScale = ns;
                            if (commit) settingsStore.NotifyChanged(immediateSave: true);
                        }
                        panelCanvas.transform.localScale = Vector3.one * (PanelTargetScale * ns);
                        if (_menuOrbBar != null) _menuOrbBar.transform.localScale = Vector3.one / (PanelTargetScale * ns);
                        return $"Menu: {ns:0.00}x";
                    }
                },
                new FloatingOrbDef
                {
                    id = "menu_move",
                    icon = OrbIconKind.Move,
                    tooltip = "Move Menu",
                    isContinuousDrag = true,
                    onDragStart = origin =>
                    {
                        _menuDragStartOrigin = origin;
                        _menuDragStartPos = panelCanvas.transform.position;
                    },
                    onDragUpdate = (delta, commit) =>
                    {
                        Vector3 np = _menuDragStartPos + delta * 1.6f;
                        panelCanvas.transform.position = np;
                        Camera cam = Camera.main;
                        if (cam != null)
                        {
                            Vector3 away = Vector3.ProjectOnPlane(np - cam.transform.position, Vector3.up);
                            if (away.sqrMagnitude > 0.001f)
                                panelCanvas.transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
                        }
                        return "Moving Menu";
                    }
                },
                new FloatingOrbDef
                {
                    id = "menu_close",
                    icon = OrbIconKind.CloseX,
                    tooltip = "Close Menu",
                    isDestructiveRedHover = true,
                    onClick = () => SetOpen(false)
                }
            });
            xrUiPointer?.SetMenuOrbBar(_menuOrbBar);
        }

        private GameObject BuildSourcesTab()
        {
            EnsureV3Refs();
            RectTransform card = MakeSlicedBox(panelRect, "SourcesTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "SrcTitle", 36f, -22f, 520f, 40f, "MEDIA SOURCES & WEB", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);

            _btnSrcHdmi = MakePillButton(card, "SrcHdmiBtn", 36f, -72f, 420f, 62f, "HDMI Capture (PS5)", ColAccent, () => SwitchMediaSource(MediaSourceKind.Hdmi), out _);
            _btnSrcMovies = MakePillButton(card, "SrcMoviesBtn", 476f, -72f, 420f, 62f, "Movies & DLNA", ColBtn, () => SwitchMediaSource(MediaSourceKind.Movies), out _);
            _btnSrcBrowser = MakePillButton(card, "SrcBrowserBtn", 916f, -72f, 448f, 62f, "Web Browser (Free)", ColBtn, () => SwitchMediaSource(MediaSourceKind.Browser), out _);

            // HDMI Pane
            var hdmiGo = new GameObject("SrcHdmiPane"); hdmiGo.transform.SetParent(card, false);
            var hrt = hdmiGo.AddComponent<RectTransform>(); hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one; hrt.offsetMin = Vector2.zero; hrt.offsetMax = Vector2.zero;
            MakeText(hrt, "HdmiInfo", 40f, -180f, 1320f, 80f, "Low-latency USB 3.0 HDMI capture with GPU YUY2 → RGB decoding (half bandwidth, zero CPU conversion).", 24, regularFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakePillButton(hrt, "HdmiRetryBtn", 40f, -280f, 340f, 72f, "Reconnect Capture Card", ColBtn, () => uvcBridge?.RetryConnection(), out _);
            MakePillButton(hrt, "HdmiMuteBtn", 400f, -280f, 260f, 72f, "Mute / Unmute", ColBtn, () => uvcBridge?.ToggleMute(), out _);
            _srcHdmiPane = hdmiGo;

            // Movies & DLNA Pane
            var movGo = new GameObject("SrcMoviesPane"); movGo.transform.SetParent(card, false);
            var mrt = movGo.AddComponent<RectTransform>(); mrt.anchorMin = Vector2.zero; mrt.anchorMax = Vector2.one; mrt.offsetMin = Vector2.zero; mrt.offsetMax = Vector2.zero;
            _moviesStatusText = MakeText(mrt, "MovStatus", 40f, -148f, 760f, 34f, "Scan headset movies or discover LAN DLNA servers", 20, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            MakePillButton(mrt, "ScanLocalBtn", 820f, -144f, 260f, 48f, "Scan Headset", ColAccent, () =>
            {
                permissionCoordinator?.RequestMediaStoragePermission(granted =>
                {
                    if (granted) mediaSourceManager?.LocalScanner?.Scan();
                    else if (_moviesStatusText != null) _moviesStatusText.text = "Storage permission denied";
                    RefreshMediaList();
                });
            }, out _);
            MakePillButton(mrt, "ScanDlnaBtn", 1094f, -144f, 270f, 48f, "Scan DLNA LAN", ColAccent, () =>
            {
                mediaSourceManager?.DlnaClient?.DiscoverServersAsync();
                if (_moviesStatusText != null) _moviesStatusText.text = "Scanning LAN for DLNA...";
            }, out _);

            for (int i = 0; i < 8; i++)
            {
                int row = i;
                _mediaListBtns[i] = MakePillButton(mrt, $"MediaItem_{i}", 40f, -206f - i * 48f, 1320f, 42f, "—", ColBtn, () => OnMediaListClick(row), out _mediaListTexts[i]);
                _mediaListTexts[i].fontSize = 19;
                _mediaListTexts[i].alignment = TextAnchor.MiddleLeft;
                _mediaListBtns[i].gameObject.SetActive(false);
            }

            // Transport bar
            MakePillButton(mrt, "SeekBackBtn", 40f, -616f, 140f, 64f, "-10s", ColBtn, () => mediaSourceManager?.MovieSource?.SeekRelative(-10d), out _);
            MakePillButton(mrt, "PlayPauseBtn", 194f, -616f, 180f, 64f, "Play / Pause", ColGreen, () => mediaSourceManager?.MovieSource?.TogglePlayPause(), out _);
            MakePillButton(mrt, "SeekFwdBtn", 388f, -616f, 140f, 64f, "+10s", ColBtn, () => mediaSourceManager?.MovieSource?.SeekRelative(10d), out _);
            MakePillButton(mrt, "MovMuteBtn", 542f, -616f, 160f, 64f, "Mute", ColBtn, () => mediaSourceManager?.MovieSource?.ToggleMute(), out _);
            MakePillButton(mrt, "TrackBtn", 716f, -616f, 180f, 64f, "Audio Track", ColBtn, () => mediaSourceManager?.MovieSource?.CycleAudioTrack(), out _);
            _moviesTimeText = MakeText(mrt, "MovTime", 916f, -616f, 444f, 64f, "0:00 / 0:00", 22, boldFont, ColTextPrimary, TextAnchor.MiddleRight);
            _srcMoviesPane = movGo;

            // Web Browser Pane
            var webGo = new GameObject("SrcBrowserPane"); webGo.transform.SetParent(card, false);
            var wrt = webGo.AddComponent<RectTransform>(); wrt.anchorMin = Vector2.zero; wrt.anchorMax = Vector2.one; wrt.offsetMin = Vector2.zero; wrt.offsetMax = Vector2.zero;
            MakePillButton(wrt, "WebBackBtn", 40f, -162f, 130f, 60f, "Back", ColBtn, () => mediaSourceManager?.BrowserSource?.GoBack(), out _);
            MakePillButton(wrt, "WebFwdBtn", 182f, -162f, 130f, 60f, "Fwd", ColBtn, () => mediaSourceManager?.BrowserSource?.GoForward(), out _);
            MakePillButton(wrt, "WebRelBtn", 324f, -162f, 140f, 60f, "Reload", ColBtn, () => mediaSourceManager?.BrowserSource?.Reload(), out _);
            MakePillButton(wrt, "WebUrlBtn", 476f, -162f, 520f, 60f, "Enter URL or Search...", ColAccent, () => mediaSourceManager?.BrowserSource?.OpenUrlKeyboard(), out _);
            MakePillButton(wrt, "WebScrlUp", 1010f, -162f, 170f, 60f, "Scroll Up", ColBtn, () => mediaSourceManager?.BrowserSource?.ScrollPage(-360), out _);
            MakePillButton(wrt, "WebScrlDn", 1192f, -162f, 170f, 60f, "Scroll Down", ColBtn, () => mediaSourceManager?.BrowserSource?.ScrollPage(360), out _);

            _browserUrlText = MakeText(wrt, "WebUrlTxt", 40f, -242f, 1320f, 40f, "https://duckduckgo.com", 21, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _browserStatusText = MakeText(wrt, "WebHintTxt", 40f, -288f, 1320f, 36f, "Point directly at the big screen & trigger/pinch to click links. Right thumbstick scrolls.", 19, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            MakeText(wrt, "BmLbl", 40f, -354f, 400f, 28f, "QUICK BOOKMARKS", 18, boldFont, ColTextMuted, TextAnchor.MiddleLeft);
            for (int b = 0; b < WebBrowserSource.Bookmarks.Length; b++)
            {
                var bm = WebBrowserSource.Bookmarks[b];
                MakePillButton(wrt, $"Bm_{b}", 40f + b * 268f, -394f, 254f, 66f, bm.label, ColBtn, () => mediaSourceManager?.BrowserSource?.Navigate(bm.url), out _);
            }
            _srcBrowserPane = webGo;

            if (mediaSourceManager != null && mediaSourceManager.DlnaClient != null)
            {
                mediaSourceManager.DlnaClient.OnUpdated += RefreshMediaList;
            }
            if (mediaSourceManager != null && mediaSourceManager.LocalScanner != null)
            {
                mediaSourceManager.LocalScanner.OnScanned += RefreshMediaList;
            }
            SwitchMediaSource((MediaSourceKind)(settingsStore != null ? settingsStore.Current.activeMediaSource : 0), applyToManager: false);
            return card.gameObject;
        }

        private void SwitchMediaSource(MediaSourceKind kind, bool applyToManager = true)
        {
            if (applyToManager) mediaSourceManager?.SwitchTo(kind);
            if (_srcHdmiPane != null) _srcHdmiPane.SetActive(kind == MediaSourceKind.Hdmi);
            if (_srcMoviesPane != null) _srcMoviesPane.SetActive(kind == MediaSourceKind.Movies);
            if (_srcBrowserPane != null) _srcBrowserPane.SetActive(kind == MediaSourceKind.Browser);
            if (_btnSrcHdmi != null && _btnSrcHdmi.targetGraphic != null) _btnSrcHdmi.targetGraphic.color = kind == MediaSourceKind.Hdmi ? ColAccent : ColBtn;
            if (_btnSrcMovies != null && _btnSrcMovies.targetGraphic != null) _btnSrcMovies.targetGraphic.color = kind == MediaSourceKind.Movies ? ColAccent : ColBtn;
            if (_btnSrcBrowser != null && _btnSrcBrowser.targetGraphic != null) _btnSrcBrowser.targetGraphic.color = kind == MediaSourceKind.Browser ? ColAccent : ColBtn;
            xrUiPointer?.RefreshInteractables();
        }

        private void RefreshMediaList()
        {
            if (mediaSourceManager == null) return;
            int idx = 0;

            var local = mediaSourceManager.LocalScanner;
            if (local != null)
            {
                for (int i = 0; i < local.Videos.Count && idx < 8; i++, idx++)
                {
                    _mediaListUris[idx] = local.Videos[i].path;
                    _mediaListTitles[idx] = local.Videos[i].title;
                    _mediaListIsLocal[idx] = true;
                    _mediaListTexts[idx].text = $"  [Local]  {local.Videos[i].title}";
                    _mediaListBtns[idx].gameObject.SetActive(true);
                }
            }

            var dlna = mediaSourceManager.DlnaClient;
            if (dlna != null)
            {
                if (dlna.CurrentItems.Count > 0)
                {
                    for (int i = 0; i < dlna.CurrentItems.Count && idx < 8; i++, idx++)
                    {
                        var it = dlna.CurrentItems[i];
                        _mediaListUris[idx] = it.isContainer ? $"DLNA_DIR:{it.id}" : it.url;
                        _mediaListTitles[idx] = it.title;
                        _mediaListIsLocal[idx] = false;
                        _mediaListTexts[idx].text = it.isContainer ? $"  [Folder] {it.title}" : $"  [DLNA]   {it.title}";
                        _mediaListBtns[idx].gameObject.SetActive(true);
                    }
                }
                else
                {
                    for (int i = 0; i < dlna.Servers.Count && idx < 8; i++, idx++)
                    {
                        _mediaListUris[idx] = $"DLNA_SRV:{i}";
                        _mediaListTitles[idx] = dlna.Servers[i].friendlyName;
                        _mediaListIsLocal[idx] = false;
                        _mediaListTexts[idx].text = $"  [Server] {dlna.Servers[i].friendlyName}";
                        _mediaListBtns[idx].gameObject.SetActive(true);
                    }
                }
                if (_moviesStatusText != null && dlna.IsBusy) _moviesStatusText.text = dlna.StatusMessage;
            }

            for (int i = idx; i < 8; i++) _mediaListBtns[i].gameObject.SetActive(false);
            xrUiPointer?.RefreshInteractables();
        }

        private void OnMediaListClick(int row)
        {
            string uri = _mediaListUris[row];
            if (string.IsNullOrEmpty(uri) || mediaSourceManager == null) return;
            if (uri.StartsWith("DLNA_SRV:"))
            {
                if (int.TryParse(uri.Substring(9), out int sIdx) && sIdx < mediaSourceManager.DlnaClient.Servers.Count)
                    mediaSourceManager.DlnaClient.BrowseServerAsync(mediaSourceManager.DlnaClient.Servers[sIdx], "0");
            }
            else if (uri.StartsWith("DLNA_DIR:"))
            {
                mediaSourceManager.DlnaClient.BrowseServerAsync(mediaSourceManager.DlnaClient.ActiveServer, uri.Substring(9));
            }
            else
            {
                mediaSourceManager.MovieSource?.PlayUri(uri, _mediaListTitles[row]);
            }
        }

        private GameObject BuildPowerTab()
        {
            EnsureV3Refs();
            RectTransform card = MakeSlicedBox(panelRect, "PowerTabCard", 40f, -252f, 1400f, 724f, UiSkinGenerator.CardSprite, ColCard);
            MakeText(card, "PwrTitle", 36f, -22f, 760f, 44f, "POWER & TIER 1 OPTIMIZATIONS", 24, boldFont, ColAccent, TextAnchor.MiddleLeft);

            // Live telemetry hero bar
            RectTransform hero = MakeSlicedBox(card, "PwrHero", 36f, -76f, 1328f, 112f, UiSkinGenerator.CardSprite, new Color(0.10f, 0.14f, 0.22f, 0.56f));
            _powerReadoutText = MakeText(hero, "PwrReadout", 28f, -12f, 920f, 52f, "Battery --% · Sampling wattage...", 32, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            _powerDeltaText = MakeText(hero, "PwrDelta", 28f, -66f, 920f, 34f, "Toggle any adjustment below to see live playtime impact.", 20, regularFont, ColGreen, TextAnchor.MiddleLeft);
            _powerCtrlBatText = MakeText(hero, "CtrlBat", 960f, -16f, 340f, 80f, "L: --%   R: --%", 22, boldFont, ColTextMuted, TextAnchor.MiddleRight);

            // Toggle 1: Display Refresh Rate (72 / 90 / 120 Hz)
            MakeText(card, "HzLbl", 36f, -214f, 560f, 36f, "Display Refresh Rate", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakeText(card, "HzDesc", 36f, -248f, 760f, 28f, "Lowering refresh rate reduces GPU render frames per second while keeping HDMI smooth.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            _btnHz72 = MakePillButton(card, "Hz72", 820f, -214f, 170f, 64f, "72 Hz", ColBtn, () => SetPowerHz(72), out _);
            _btnHz90 = MakePillButton(card, "Hz90", 1004f, -214f, 170f, 64f, "90 Hz", ColAccent, () => SetPowerHz(90), out _);
            _btnHz120 = MakePillButton(card, "Hz120", 1188f, -214f, 176f, 64f, "120 Hz", ColBtn, () => SetPowerHz(120), out _);

            // Toggle 2: Auto GPU Clocks
            MakeText(card, "GpuLbl", 36f, -314f, 760f, 36f, "Auto GPU Clocks", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakeText(card, "GpuDesc", 36f, -348f, 760f, 28f, "Lets Quest 3 lower GPU clock speed automatically during light scenes to cut heat and drain.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            _btnAutoGpu = MakeDotToggleButton(card, "AutoGpuBtn", 960f, -314f, 404f, 66f, "Auto GPU Clocks: ON", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.powerAutoGpuClocks = !settingsStore.Current.powerAutoGpuClocks;
                powerTelemetry?.NotifyTogglePowerDelta(settingsStore.Current.powerAutoGpuClocks ? 1.1f : -1.1f, "Auto GPU Clocks");
                settingsStore.NotifyChanged(immediateSave: true);
                RefreshV3DynamicLabels();
            }, out _txtAutoGpu, out _dotAutoGpu);

            // Toggle 3: Higher Peripheral Foveation
            MakeText(card, "FovLbl", 36f, -414f, 760f, 36f, "Higher Peripheral Foveation", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakeText(card, "FovDesc", 36f, -448f, 760f, 28f, "Renders far outer lens edges slightly softer while keeping the main screen razor sharp.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            _btnHighFov = MakeDotToggleButton(card, "HighFovBtn", 960f, -414f, 404f, 66f, "High Foveation: ON", ColGreen, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.powerHighFoveation = !settingsStore.Current.powerHighFoveation;
                powerTelemetry?.NotifyTogglePowerDelta(settingsStore.Current.powerHighFoveation ? 0.9f : -0.9f, "Peripheral Foveation");
                settingsStore.NotifyChanged(immediateSave: true);
                RefreshV3DynamicLabels();
            }, out _txtHighFov, out _dotHighFov);

            // Toggle 4: Lightweight Screen Shader
            MakeText(card, "LshLbl", 36f, -514f, 760f, 36f, "Lightweight Screen Shader", 24, boldFont, ColTextPrimary, TextAnchor.MiddleLeft);
            MakeText(card, "LshDesc", 36f, -548f, 760f, 28f, "Skips multi-tap sharpening passes on the TV quad to trim fragment shader power draw.", 18, regularFont, ColTextMuted, TextAnchor.MiddleLeft);
            _btnLightShader = MakeDotToggleButton(card, "LightShBtn", 960f, -514f, 404f, 66f, "Lightweight Shader: OFF", ColBtn, () =>
            {
                if (settingsStore == null) return;
                settingsStore.Current.powerLightweightShader = !settingsStore.Current.powerLightweightShader;
                powerTelemetry?.NotifyTogglePowerDelta(settingsStore.Current.powerLightweightShader ? 0.6f : -0.6f, "Lightweight Shader");
                settingsStore.NotifyChanged(immediateSave: true);
                RefreshV3DynamicLabels();
            }, out _txtLightShader, out _dotLightShader);

            MakeText(card, "GpuYuy2Note", 36f, -636f, 1328f, 44f,
                "GPU YUY2 → RGB upload is always enabled (half memory bandwidth, zero CPU color conversion). No Tier 2 features are removed.",
                19, regularFont, ColTextMuted, TextAnchor.MiddleLeft);

            return card.gameObject;
        }

        private void SetPowerHz(int hz)
        {
            if (settingsStore == null) return;
            int prev = settingsStore.Current.powerRefreshRateHz;
            if (prev == hz) return;
            float delta = (prev - hz) * 0.032f; // ~0.9 W saved stepping 120->90, ~0.6 W stepping 90->72
            settingsStore.Current.powerRefreshRateHz = hz;
            powerTelemetry?.NotifyTogglePowerDelta(delta, $"Refresh Rate → {hz} Hz");
            settingsStore.NotifyChanged(immediateSave: true);
            RefreshV3DynamicLabels();
        }

        private void InjectV3Controls()
        {
            // Add F-016 Edge Points + F-010 Room Widget quick buttons cleanly inside Ambilight & Frames tabs
            if (_tabContainers[3] != null)
            {
                var rt = _tabContainers[3].GetComponent<RectTransform>();
                MakePillButton(rt, "AddEdgeBtn", 36f, -630f, 210f, 52f, "+ Edge Point", ColAccent, () =>
                {
                    if (settingsStore == null) return;
                    var edges = settingsStore.Current.screenEdgeLights;
                    if (edges.Count >= 20) return;
                    edges.Add(new ScreenEdgeLight
                    {
                        id = System.Guid.NewGuid().ToString("N").Substring(0, 8),
                        label = $"Edge {edges.Count + 1}",
                        edgeT = (edges.Count * 0.43f) % 4f,
                        throwRange = settingsStore.Current.ambilightRange,
                        glowIntensity = settingsStore.Current.ambilightIntensity,
                        smoothing = settingsStore.Current.ambilightSmoothing
                    });
                    settingsStore.NotifyChanged(immediateSave: true);
                    RefreshV3DynamicLabels();
                }, out _);
                MakePillButton(rt, "RemEdgeBtn", 256f, -630f, 190f, 52f, "- Edge Point", ColBtn, () =>
                {
                    if (settingsStore == null) return;
                    var edges = settingsStore.Current.screenEdgeLights;
                    if (edges.Count > 1)
                    {
                        edges.RemoveAt(edges.Count - 1);
                        settingsStore.NotifyChanged(immediateSave: true);
                        RefreshV3DynamicLabels();
                    }
                }, out _);
                _btnEdgeMarkers = MakeDotToggleButton(rt, "EdgeMarkBtn", 456f, -630f, 250f, 52f, "Edge Dots: OFF", ColBtn, () =>
                {
                    if (settingsStore == null) return;
                    settingsStore.Current.showEdgePointMarkers = !settingsStore.Current.showEdgePointMarkers;
                    settingsStore.NotifyChanged(immediateSave: true);
                    RefreshV3DynamicLabels();
                }, out _txtEdgeMarkers, out _dotEdgeMarkers);
                _edgeSummaryText = MakeText(rt, "EdgeSummary", 720f, -630f, 640f, 52f, "4 Screen Edge Points", 20, boldFont, ColTextMuted, TextAnchor.MiddleRight);
            }

            if (_tabContainers[4] != null)
            {
                var rt = _tabContainers[4].GetComponent<RectTransform>();
                MakePillButton(rt, "AddClockWidgetBtn", 1044f, -20f, 158f, 46f, "+ Clock", ColAccent, () =>
                {
                    roomWidgetManager?.AddWidget(0);
                }, out _);
                MakePillButton(rt, "AddBatteryWidgetBtn", 1212f, -20f, 162f, 46f, "+ Battery", ColAccent, () =>
                {
                    roomWidgetManager?.AddWidget(1);
                }, out _);
            }
        }

        private void RefreshV3DynamicLabels()
        {
            if (settingsStore == null) return;
            AppSettings s = settingsStore.Current;

            if (_powerReadoutText != null && powerTelemetry != null)
            {
                string pct = powerTelemetry.BatteryPercent >= 0 ? $"{powerTelemetry.BatteryPercent}%" : "--%";
                _powerReadoutText.text = $"Battery {pct}  ·  {powerTelemetry.StatusText}";
            }
            if (_powerDeltaText != null && powerTelemetry != null && !string.IsNullOrEmpty(powerTelemetry.LastDeltaFeedback))
            {
                _powerDeltaText.text = powerTelemetry.LastDeltaFeedback;
            }
            if (_powerCtrlBatText != null && powerTelemetry != null)
            {
                string l = powerTelemetry.LeftControllerBatteryPct >= 0 ? $"{powerTelemetry.LeftControllerBatteryPct}%" : "--%";
                string r = powerTelemetry.RightControllerBatteryPct >= 0 ? $"{powerTelemetry.RightControllerBatteryPct}%" : "--%";
                _powerCtrlBatText.text = $"Left {l}\nRight {r}";
            }

            if (_btnHz72 != null && _btnHz72.targetGraphic != null) _btnHz72.targetGraphic.color = s.powerRefreshRateHz == 72 ? ColAccent : ColBtn;
            if (_btnHz90 != null && _btnHz90.targetGraphic != null) _btnHz90.targetGraphic.color = s.powerRefreshRateHz == 90 ? ColAccent : ColBtn;
            if (_btnHz120 != null && _btnHz120.targetGraphic != null) _btnHz120.targetGraphic.color = s.powerRefreshRateHz == 120 ? ColAccent : ColBtn;

            SetToggleVisual(_btnAutoGpu, _txtAutoGpu, _dotAutoGpu, s.powerAutoGpuClocks ? "Auto GPU Clocks: ON" : "Auto GPU Clocks: OFF", s.powerAutoGpuClocks ? ColGreen : ColBtn, s.powerAutoGpuClocks);
            SetToggleVisual(_btnHighFov, _txtHighFov, _dotHighFov, s.powerHighFoveation ? "High Foveation: ON" : "High Foveation: OFF", s.powerHighFoveation ? ColGreen : ColBtn, s.powerHighFoveation);
            SetToggleVisual(_btnLightShader, _txtLightShader, _dotLightShader, s.powerLightweightShader ? "Lightweight Shader: ON" : "Lightweight Shader: OFF", s.powerLightweightShader ? ColGreen : ColBtn, s.powerLightweightShader);

            if (_edgeSummaryText != null) _edgeSummaryText.text = $"{s.screenEdgeLights.Count} Screen Edge Points (default 4)";
            SetToggleVisual(_btnEdgeMarkers, _txtEdgeMarkers, _dotEdgeMarkers, s.showEdgePointMarkers ? "Edge Dots: ON" : "Edge Dots: OFF", s.showEdgePointMarkers ? ColGreen : ColBtn, s.showEdgePointMarkers);

            if (mediaSourceManager != null)
            {
                if (_moviesTimeText != null && mediaSourceManager.MovieSource != null)
                {
                    var mv = mediaSourceManager.MovieSource;
                    _moviesTimeText.text = $"{MoviePlayerSource.FormatTime(mv.PositionSeconds)} / {MoviePlayerSource.FormatTime(mv.DurationSeconds)}";
                }
                if (_browserUrlText != null && mediaSourceManager.BrowserSource != null)
                {
                    _browserUrlText.text = mediaSourceManager.BrowserSource.CurrentUrl;
                }
            }
        }
    }
}
