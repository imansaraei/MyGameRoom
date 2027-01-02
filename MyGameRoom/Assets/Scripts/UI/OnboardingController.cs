using CineHDMI.Core;
using CineHDMI.Screen;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    /// <summary>
    /// F-009: Interactive 4-step learn-by-doing onboarding card floating beside the user.
    /// Skippable anytime, replayable from Footer "Guide Tour", persists hasCompletedOnboarding.
    /// Plays a subtle procedural chime on step completion.
    /// </summary>
    public sealed class OnboardingController : MonoBehaviour
    {
        private static readonly string[] StepTitles =
        {
            "1 / 4 · Place & Size Your Screen",
            "2 / 4 · Room Ambilight Setup",
            "3 / 4 · Hands & Controller Shortcuts",
            "4 / 4 · Widgets, Sticks & Frames"
        };

        private static readonly string[] StepBodies =
        {
            "Look underneath the big glass screen: those permanent orbs let you Resize, Rotate, Pull Closer, Move, or Snap to a Wall. Try moving or resizing the screen now!",
            "My Cave starts with 4 efficient Ambilight edge points (TL, TR, BR, BL) and GPU YUY2 color decode. Open Menu → Ambilight to add edge points or modular 60 cm Light Sticks!",
            "Open Menu anytime with B / Y on controller or Left-Hand Middle-Finger Pinch (hold 0.25s). Toggle the hand ray with Right-Hand Middle-Finger Pinch (hold 0.55s).",
            "Hang borderless or 1.0 cm Glass Picture Frames, Clock & Battery widgets from Menu → Widgets. Click any widget in the room to show its orbs — only the main screen keeps orbs visible."
        };

        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private Font font;

        private Canvas _canvas;
        private RectTransform _cardRect;
        private Button _skipBtn;
        private Button _nextBtn;
        private Button _hoveredBtn;
        private Color _hoveredBaseColor;
        private Text _titleText;
        private Text _bodyText;
        private Text _nextBtnText;
        private AudioSource _chimeSource;
        private AudioClip _chimeClip;
        private int _step;
        private bool _active;

        public bool IsActive => _active;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            BuildUi();
            BuildChime();
            if (screenPlacement != null) screenPlacement.OnScreenTransformed += HandleScreenTransformed;
        }

        private void Start()
        {
            if (settingsStore != null && !settingsStore.Current.hasCompletedOnboarding)
            {
                Invoke(nameof(StartOnboarding), 1.2f);
            }
        }

        private void OnDestroy()
        {
            if (screenPlacement != null) screenPlacement.OnScreenTransformed -= HandleScreenTransformed;
            if (_chimeClip != null) Destroy(_chimeClip);
        }

        public void StartOnboarding()
        {
            _step = 0;
            _active = true;
            PositionCard();
            UpdateStepVisuals();
            if (_canvas != null) _canvas.gameObject.SetActive(true);
        }

        public void AdvanceStep()
        {
            PlayChime();
            _step++;
            if (_step >= StepTitles.Length)
            {
                FinishOnboarding();
            }
            else
            {
                UpdateStepVisuals();
            }
        }

        public void SkipOnboarding()
        {
            FinishOnboarding();
        }

        private void FinishOnboarding()
        {
            _active = false;
            if (_canvas != null) _canvas.gameObject.SetActive(false);
            if (settingsStore != null)
            {
                settingsStore.Current.hasCompletedOnboarding = true;
                settingsStore.NotifyChanged(immediateSave: true);
            }
        }

        private void HandleScreenTransformed()
        {
            if (_active && _step == 0)
            {
                PlayChime();
                _step = 1;
                UpdateStepVisuals();
            }
        }

        private void UpdateStepVisuals()
        {
            if (_titleText != null) _titleText.text = StepTitles[_step];
            if (_bodyText != null) _bodyText.text = StepBodies[_step];
            if (_nextBtnText != null) _nextBtnText.text = _step == StepTitles.Length - 1 ? "Done" : "Next Step";
        }

        private void PositionCard()
        {
            Camera cam = Camera.main;
            if (cam == null || _canvas == null) return;
            Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            _canvas.transform.position = cam.transform.position + fwd * 0.92f + right * 0.24f - Vector3.up * 0.08f;
            _canvas.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        }

        private void BuildUi()
        {
            var go = new GameObject("OnboardingCard");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * 0.00055f;
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _cardRect = go.GetComponent<RectTransform>();
            _cardRect.sizeDelta = new Vector2(760f, 390f);

            var bg = go.AddComponent<Image>();
            bg.sprite = UiSkinGenerator.CardSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.08f, 0.11f, 0.18f, 0.88f);

            _titleText = MakeLabel(go.transform, "Title", 32f, -26f, 696f, 48f, StepTitles[0], 30, FontStyle.Bold, new Color(0.74f, 0.62f, 1f, 1f));
            _bodyText = MakeLabel(go.transform, "Body", 32f, -92f, 696f, 180f, StepBodies[0], 24, FontStyle.Normal, Color.white);

            _skipBtn = MakeBtn(go.transform, "SkipBtn", 32f, -296f, 200f, 64f, "Skip Tour", new Color(0.96f, 0.97f, 1f, 0.24f), SkipOnboarding, out _);
            _nextBtn = MakeBtn(go.transform, "NextBtn", 498f, -296f, 230f, 64f, "Next Step", new Color(0.70f, 0.54f, 0.98f, 0.92f), AdvanceStep, out _nextBtnText);

            go.SetActive(false);
        }

        public void ProcessPointer(Ray ray, bool hasRay, bool selectDown, out bool hitCard, out Vector3 hitPoint)
        {
            hitCard = false;
            hitPoint = Vector3.zero;
            if (!_active || _canvas == null || !_canvas.gameObject.activeInHierarchy || _cardRect == null || !hasRay)
            {
                ClearHover();
                return;
            }

            Plane plane = new Plane(-_cardRect.forward, _cardRect.position);
            if (!plane.Raycast(ray, out float enter) || enter <= 0.05f || enter > 10f)
            {
                ClearHover();
                return;
            }

            Vector3 wp = ray.GetPoint(enter);
            Vector3 lp = _cardRect.InverseTransformPoint(wp);
            if (!_cardRect.rect.Contains(new Vector2(lp.x, lp.y)))
            {
                ClearHover();
                return;
            }

            hitCard = true;
            hitPoint = wp;

            Button best = null;
            if (IsInsideButton(_skipBtn, wp)) best = _skipBtn;
            else if (IsInsideButton(_nextBtn, wp)) best = _nextBtn;

            if (best != _hoveredBtn)
            {
                ClearHover();
                _hoveredBtn = best;
                if (_hoveredBtn != null && _hoveredBtn.targetGraphic != null)
                {
                    _hoveredBaseColor = _hoveredBtn.targetGraphic.color;
                    _hoveredBtn.targetGraphic.color = Color.Lerp(_hoveredBaseColor, Color.white, 0.25f);
                }
            }

            if (_hoveredBtn != null && selectDown)
            {
                _hoveredBtn.onClick.Invoke();
            }
        }

        private static bool IsInsideButton(Button btn, Vector3 worldHit)
        {
            if (btn == null || !btn.gameObject.activeInHierarchy) return false;
            var rt = btn.transform as RectTransform;
            if (rt == null) return false;
            Vector3 lp = rt.InverseTransformPoint(worldHit);
            return rt.rect.Contains(new Vector2(lp.x, lp.y));
        }

        private void ClearHover()
        {
            if (_hoveredBtn != null && _hoveredBtn.targetGraphic != null)
            {
                _hoveredBtn.targetGraphic.color = _hoveredBaseColor;
            }
            _hoveredBtn = null;
        }

        private Text MakeLabel(Transform parent, string name, float x, float y, float w, float h, string text, int size, FontStyle style, Color col)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            var rt = g.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var t = g.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = col;
            t.alignment = TextAnchor.UpperLeft;
            t.text = text;
            t.raycastTarget = false;
            return t;
        }

        private Button MakeBtn(Transform parent, string name, float x, float y, float w, float h, string label, Color bgCol, UnityEngine.Events.UnityAction onClick, out Text labelText)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            var rt = g.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            var img = g.AddComponent<Image>();
            img.sprite = UiSkinGenerator.CapsuleSprite;
            img.type = Image.Type.Sliced;
            img.color = bgCol;
            var btn = g.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);
            labelText = MakeLabel(g.transform, "Lbl", 0f, 0f, w, h, label, 23, FontStyle.Bold, Color.white);
            labelText.alignment = TextAnchor.MiddleCenter;
            return btn;
        }

        private void BuildChime()
        {
            _chimeSource = gameObject.AddComponent<AudioSource>();
            _chimeSource.playOnAwake = false;
            _chimeSource.volume = 0.22f;
            const int sr = 44100;
            const int samples = sr / 4;
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Exp(-t * 14f);
                data[i] = (Mathf.Sin(2f * Mathf.PI * 587.33f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.4f) * env;
            }
            _chimeClip = AudioClip.Create("OnboardingChime", samples, 1, sr, false);
            _chimeClip.SetData(data, 0);
        }

        private void PlayChime()
        {
            if (_chimeSource != null && _chimeClip != null) _chimeSource.PlayOneShot(_chimeClip);
        }
    }
}
