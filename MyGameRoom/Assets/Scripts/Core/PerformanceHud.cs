using System.Text;
using CineHDMI.Ambilight;
using CineHDMI.Frames;
using CineHDMI.Occlusion;
using CineHDMI.Screen;
using CineHDMI.UI;
using CineHDMI.Video;
using UnityEngine;
using UnityEngine.UI;

namespace CineHDMI.Core
{
    /// <summary>
    /// Computes rolling app FPS / frame-time ms and drives the sleek, compact floating
    /// glass capsule HUD anchored beneath the OLED cinema screen.
    /// </summary>
    public sealed class PerformanceHud : MonoBehaviour
    {
        private static readonly Color ColCapsuleBg = new Color(0.95f, 0.96f, 0.99f, 0.28f);
        private static readonly Color ColLiveDot = new Color(0.42f, 0.88f, 0.56f, 1.0f);
        private static readonly Color ColStandbyDot = new Color(0.98f, 0.72f, 0.42f, 1.0f);
        private static readonly Color ColAimDot = new Color(0.70f, 0.54f, 0.98f, 1.0f);

        [SerializeField] private Canvas hudCanvas;
        [SerializeField] private Image capsuleBackground;
        [SerializeField] private Image statusDot;
        [SerializeField] private Text hudTitleText;
        [SerializeField] private Text hudText;
        [SerializeField] private Font regularFont;
        [SerializeField] private Font boldFont;
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private OcclusionController occlusionController;
        [SerializeField] private RelightingController relightingController;
        [SerializeField] private RoomLightManager roomLightManager;
        [SerializeField] private PictureFrameManager pictureFrameManager;
        [SerializeField] private UvcVideoBridge uvcBridge;

        private readonly StringBuilder _sb = new StringBuilder(224);
        private float _accumTime;
        private int _accumFrames;
        private float _refreshTimer;
        private float _nextUiUpdate;

        public float Fps { get; private set; }
        public float FrameTimeMs { get; private set; }

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (occlusionController == null) occlusionController = FindFirstObjectByType<OcclusionController>();
            if (relightingController == null) relightingController = FindFirstObjectByType<RelightingController>();
            if (roomLightManager == null) roomLightManager = FindFirstObjectByType<RoomLightManager>();
            if (pictureFrameManager == null) pictureFrameManager = FindFirstObjectByType<PictureFrameManager>();
            if (uvcBridge == null) uvcBridge = FindFirstObjectByType<UvcVideoBridge>();

            Font fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (regularFont == null) regularFont = fallback;
            if (boldFont == null) boldFont = regularFont;

            if (capsuleBackground != null)
            {
                capsuleBackground.sprite = UiSkinGenerator.CardSprite;
                capsuleBackground.type = Image.Type.Sliced;
                capsuleBackground.color = ColCapsuleBg;
            }
            if (statusDot != null)
            {
                statusDot.sprite = UiSkinGenerator.CircleKnobSprite;
            }
            if (hudTitleText != null)
            {
                hudTitleText.font = boldFont;
                var s1 = hudTitleText.GetComponent<Shadow>() ?? hudTitleText.gameObject.AddComponent<Shadow>();
                s1.effectColor = new Color(0.03f, 0.05f, 0.10f, 0.72f);
                s1.effectDistance = new Vector2(0f, -1.5f);
            }
            if (hudText != null)
            {
                hudText.font = regularFont;
                var s2 = hudText.GetComponent<Shadow>() ?? hudText.gameObject.AddComponent<Shadow>();
                s2.effectColor = new Color(0.03f, 0.05f, 0.10f, 0.72f);
                s2.effectDistance = new Vector2(0f, -1.5f);
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.0001f)
            {
                _accumTime += dt;
                _accumFrames++;
                _refreshTimer += dt;
                if (_refreshTimer >= 0.4f && _accumFrames > 0)
                {
                    float avgDt = _accumTime / _accumFrames;
                    Fps = 1f / avgDt;
                    FrameTimeMs = avgDt * 1000f;
                    _accumTime = 0f;
                    _accumFrames = 0;
                    _refreshTimer = 0f;
                }
            }

            if (Time.unscaledTime < _nextUiUpdate) return;
            _nextUiUpdate = Time.unscaledTime + 0.25f;

            UpdateHudBar();
        }

        private void UpdateHudBar()
        {
            if (hudCanvas == null || screenPlacement == null) return;

            bool showFull = settingsStore == null || settingsStore.Current.showPerformanceHud;
            bool live = screenPlacement.IsShowingLiveHdmi;
            bool aiming = screenPlacement.IsWallSnapModeActive;
            bool lampMove = roomLightManager != null && roomLightManager.IsMovingLamp;
            bool lampLink = roomLightManager != null && roomLightManager.IsPickingScreenPoint;
            bool framePlace = pictureFrameManager != null && pictureFrameManager.IsPlacingFrame;
            string notice = screenPlacement.ActiveNotice;
            bool needsAttention = !live || aiming || lampMove || lampLink || framePlace || !string.IsNullOrEmpty(notice);

            // Float cleanly beneath the hand-tracked Liquid Glass control bubbles
            float yPos = -(screenPlacement.ScreenHeightMeters * 0.5f) - 0.185f;
            hudCanvas.transform.localPosition = new Vector3(0f, yPos, -0.006f);

            bool shouldShowCanvas = showFull || needsAttention;
            hudCanvas.gameObject.SetActive(shouldShowCanvas);
            if (!shouldShowCanvas) return;

            if (statusDot != null)
            {
                statusDot.color = (aiming || lampMove || lampLink || framePlace) ? ColAimDot : (live ? ColLiveDot : ColStandbyDot);
            }

            if (hudTitleText != null)
            {
                if (framePlace)
                    hudTitleText.text = "PLACE FRAME";
                else if (lampLink)
                    hudTitleText.text = "LINK SCREEN";
                else if (lampMove)
                    hudTitleText.text = "PLACE LAMP";
                else if (aiming)
                    hudTitleText.text = "WALL SNAP";
                else if (live)
                    hudTitleText.text = "LIVE HDMI";
                else if (screenPlacement.ForceTestPattern)
                    hudTitleText.text = "TEST PATTERN";
                else
                    hudTitleText.text = "NO SIGNAL";
            }

            if (hudText == null) return;

            if (!showFull)
            {
                if (framePlace)
                    hudText.text = "Aim at a scanned wall & Pinch to hang (or [B] Cancel)";
                else if (lampLink)
                    hudText.text = "Point at the TV screen & Pinch to link color (or [B] Cancel)";
                else if (lampMove)
                    hudText.text = "Aim at any wall/surface & Pinch to place (or [B] Cancel)";
                else if (aiming)
                    hudText.text = "Aim at a scanned wall & Pinch (or [A] Confirm · [B] Cancel)";
                else if (!string.IsNullOrEmpty(notice))
                    hudText.text = notice;
                else if (uvcBridge != null)
                    hudText.text = uvcBridge.StatusMessage;
                else
                    hudText.text = "";
                return;
            }

            AppSettings s = settingsStore != null ? settingsStore.Current : null;
            int capFps = uvcBridge != null ? uvcBridge.MeasuredCaptureFps : 0;
            string vidLabel = live && uvcBridge != null ? $"{uvcBridge.VideoFormatLabel} · Cap {capFps}" : "Standby";
            string audioState = uvcBridge != null ? (uvcBridge.IsAudioMuted ? "Audio MUTED" : "Audio ON") : "Audio OFF";
            string renderMode = screenPlacement.IsUsingHardwareOverlay
                ? "Overlay Quad"
                : (s != null && s.curvedScreen ? "Curved 3D" : "Flat 3D");
            string snapState = (s != null && s.snappedToWall) ? "Snapped" : "Floating";
            string lockState = (s != null && s.lockScreen) ? " · Locked" : "";

            string occLabel = occlusionController != null ? occlusionController.ModeLabel : "Off";
            int orbs = roomLightManager != null ? roomLightManager.ActiveCustomLightCount : 0;
            string ambLabel = (s != null && s.ambilightEnabled) ? (orbs > 0 ? $"ON (10+{orbs})" : "ON") : "Off";

            _sb.Clear();
            _sb.AppendLine($"{vidLabel}  ·  {audioState}  ·  Occ: {occLabel}  ·  Amb: {ambLabel}  ·  {Fps:F0}/{screenPlacement.ActiveRefreshRate:F0} Hz ({FrameTimeMs:F1} ms)");
            if (!string.IsNullOrEmpty(notice))
            {
                _sb.Append($"{notice}  ·  {renderMode}  ·  {screenPlacement.ScreenWidthMeters:F2}m {snapState}{lockState}");
            }
            else
            {
                _sb.Append($"{renderMode}  ·  {screenPlacement.ScreenWidthMeters:F2}m {snapState}{lockState}  ·  {screenPlacement.MrukStatus}");
            }
            hudText.text = _sb.ToString();
        }
    }
}
