using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CineHDMI.UI
{
    public enum OrbIconKind
    {
        Resize = 0,
        Move = 1,
        SnapWall = 2,
        Distance = 3,
        CloseX = 4,
        Prev = 5,
        Next = 6,
        Toggle = 7
    }

    public sealed class FloatingOrbDef
    {
        public string id;
        public OrbIconKind icon;
        public string tooltip;
        public bool isDestructiveRedHover;
        public bool isContinuousDrag;
        public Action onClick;
        public Action<Vector3> onDragStart;
        public Func<Vector3, bool, string> onDragUpdate; // (deltaWorld, commit) => tooltip
    }

    /// <summary>
    /// F-004, F-006, F-015: Reusable Liquid Glass orb row component with per-orb red-hover X support,
    /// tactile scale springs, SDF vector icons, and drag/click callbacks.
    /// </summary>
    public sealed class FloatingOrbBar : MonoBehaviour
    {
        private const float VisualRadius = 0.025f;
        private const float FlattenZ = 0.78f;
        private const float HitRadius = 0.042f;
        private const float Spacing = 0.074f;

        private static readonly int HoverColorId = Shader.PropertyToID("_HoverColor");
        private static readonly int HoverAmountId = Shader.PropertyToID("_HoverAmount");
        private static readonly int ActiveAmountId = Shader.PropertyToID("_ActiveAmount");

        private static readonly Color DefaultHoverCol = new Color(0.72f, 0.56f, 0.98f, 1f);
        private static readonly Color DestructiveRedHover = new Color(0.98f, 0.24f, 0.28f, 1f);

        private sealed class OrbRuntime
        {
            public FloatingOrbDef def;
            public Transform root;
            public MeshRenderer glassRenderer;
            public MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            public float scale = 1f;
            public float hover;
            public float active;
        }

        private readonly List<OrbRuntime> _orbs = new List<OrbRuntime>();
        private Material _sharedGlassMat;
        private Mesh _sphereMesh;
        private Mesh _quadMesh;
        private readonly Dictionary<OrbIconKind, Material> _iconMats = new Dictionary<OrbIconKind, Material>();
        private readonly List<Texture2D> _iconTexs = new List<Texture2D>();
        private Canvas _tooltipCanvas;
        private Text _tooltipText;
        private Font _font;

        private int _hoveredIdx = -1;
        private int _draggingIdx = -1;
        private Vector3 _dragStartOrigin;
        private Shader _explicitBubbleShader;

        public void SetBubbleShader(Shader shader)
        {
            if (shader == null) return;
            _explicitBubbleShader = shader;
            if (_sharedGlassMat != null)
            {
                Destroy(_sharedGlassMat);
                _sharedGlassMat = new Material(shader) { enableInstancing = true };
                for (int i = 0; i < _orbs.Count; i++)
                {
                    if (_orbs[i].glassRenderer != null) _orbs[i].glassRenderer.sharedMaterial = _sharedGlassMat;
                }
            }
        }

        private void Awake()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Shader glassSh = _explicitBubbleShader != null
                ? _explicitBubbleShader
                : (Shader.Find("CineHDMI/LiquidGlassBubble") ?? Shader.Find("Universal Render Pipeline/Unlit"));
            _sharedGlassMat = new Material(glassSh) { enableInstancing = true };

            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _sphereMesh = Instantiate(s.GetComponent<MeshFilter>().sharedMesh);
            Destroy(s);
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quadMesh = Instantiate(q.GetComponent<MeshFilter>().sharedMesh);
            Destroy(q);

            BuildTooltip();
        }

        private void OnDestroy()
        {
            if (_sharedGlassMat != null) Destroy(_sharedGlassMat);
            if (_sphereMesh != null) Destroy(_sphereMesh);
            if (_quadMesh != null) Destroy(_quadMesh);
            foreach (var m in _iconMats.Values) if (m != null) Destroy(m);
            foreach (var t in _iconTexs) if (t != null) Destroy(t);
        }

        public void SetOrbs(IReadOnlyList<FloatingOrbDef> defs)
        {
            for (int i = 0; i < _orbs.Count; i++)
            {
                if (_orbs[i].root != null) Destroy(_orbs[i].root.gameObject);
            }
            _orbs.Clear();
            _hoveredIdx = -1;
            _draggingIdx = -1;
            if (defs == null || defs.Count == 0) return;

            float totalW = (defs.Count - 1) * Spacing;
            for (int i = 0; i < defs.Count; i++)
            {
                FloatingOrbDef def = defs[i];
                var bGo = new GameObject($"Orb_{def.id}");
                bGo.transform.SetParent(transform, false);
                bGo.transform.localPosition = new Vector3(-totalW * 0.5f + i * Spacing, 0f, 0f);

                var glassGo = new GameObject("Glass");
                glassGo.transform.SetParent(bGo.transform, false);
                glassGo.transform.localScale = new Vector3(VisualRadius * 2f, VisualRadius * 2f, VisualRadius * 2f * FlattenZ);
                glassGo.AddComponent<MeshFilter>().sharedMesh = _sphereMesh;
                var mr = glassGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _sharedGlassMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                var iconGo = new GameObject("Icon");
                iconGo.transform.SetParent(bGo.transform, false);
                iconGo.transform.localPosition = new Vector3(0f, 0f, -VisualRadius * FlattenZ - 0.0022f);
                iconGo.transform.localScale = new Vector3(0.032f, 0.032f, 1f);
                iconGo.AddComponent<MeshFilter>().sharedMesh = _quadMesh;
                var imr = iconGo.AddComponent<MeshRenderer>();
                imr.sharedMaterial = GetOrCreateIconMat(def.icon);
                imr.shadowCastingMode = ShadowCastingMode.Off;
                imr.receiveShadows = false;

                var rt = new OrbRuntime { def = def, root = bGo.transform, glassRenderer = mr };
                rt.mpb.SetColor(HoverColorId, def.isDestructiveRedHover ? DestructiveRedHover : DefaultHoverCol);
                mr.SetPropertyBlock(rt.mpb);
                _orbs.Add(rt);
            }
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            Vector3 pointerOrigin,
            bool selectDown,
            bool selectHeld,
            bool blocked,
            out bool hitOrb,
            out Vector3 hitPoint)
        {
            hitOrb = false;
            hitPoint = Vector3.zero;
            if (!gameObject.activeInHierarchy || _orbs.Count == 0) return;

            if (_draggingIdx >= 0 && _draggingIdx < _orbs.Count)
            {
                var orb = _orbs[_draggingIdx];
                if (!selectHeld || !hasRay)
                {
                    orb.def.onDragUpdate?.Invoke(pointerOrigin - _dragStartOrigin, true);
                    _draggingIdx = -1;
                    if (_tooltipCanvas != null) _tooltipCanvas.gameObject.SetActive(false);
                }
                else
                {
                    hitOrb = true;
                    hitPoint = orb.root.position;
                    string live = orb.def.onDragUpdate?.Invoke(pointerOrigin - _dragStartOrigin, false);
                    ShowTooltip(_draggingIdx, string.IsNullOrEmpty(live) ? orb.def.tooltip : live);
                }
            }
            else if (hasRay && !blocked)
            {
                int best = -1;
                float bestT = float.MaxValue;
                Vector3 bestPt = Vector3.zero;
                for (int i = 0; i < _orbs.Count; i++)
                {
                    float scale = transform.lossyScale.x;
                    if (IntersectSphere(ray, _orbs[i].root.position, HitRadius * Mathf.Max(0.75f, scale), out float t) && t < bestT)
                    {
                        bestT = t;
                        best = i;
                        bestPt = ray.GetPoint(t);
                    }
                }
                _hoveredIdx = best;
                if (best >= 0)
                {
                    hitOrb = true;
                    hitPoint = bestPt;
                    var def = _orbs[best].def;
                    ShowTooltip(best, def.tooltip);
                    if (selectDown)
                    {
                        if (def.isContinuousDrag)
                        {
                            _draggingIdx = best;
                            _dragStartOrigin = pointerOrigin;
                            def.onDragStart?.Invoke(pointerOrigin);
                        }
                        else
                        {
                            def.onClick?.Invoke();
                        }
                    }
                }
                else if (_tooltipCanvas != null) _tooltipCanvas.gameObject.SetActive(false);
            }
            else
            {
                _hoveredIdx = -1;
                if (_tooltipCanvas != null) _tooltipCanvas.gameObject.SetActive(false);
            }

            float k = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
            for (int i = 0; i < _orbs.Count; i++)
            {
                var orb = _orbs[i];
                bool hov = _hoveredIdx == i && _draggingIdx < 0;
                bool act = _draggingIdx == i;
                orb.scale = Mathf.Lerp(orb.scale, act ? 1.34f : (hov ? 1.26f : 1f), k);
                orb.hover = Mathf.Lerp(orb.hover, hov ? 1f : 0f, k);
                orb.active = Mathf.Lerp(orb.active, act ? 1f : 0f, k);
                orb.root.localScale = Vector3.one * orb.scale;
                orb.mpb.SetColor(HoverColorId, orb.def.isDestructiveRedHover ? DestructiveRedHover : DefaultHoverCol);
                orb.mpb.SetFloat(HoverAmountId, orb.hover);
                orb.mpb.SetFloat(ActiveAmountId, orb.active);
                orb.glassRenderer.SetPropertyBlock(orb.mpb);
            }
        }

        private void BuildTooltip()
        {
            var go = new GameObject("OrbTooltip");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, -0.064f, -0.015f);
            go.transform.localScale = Vector3.one * 0.00072f;
            _tooltipCanvas = go.AddComponent<Canvas>();
            _tooltipCanvas.renderMode = RenderMode.WorldSpace;
            _tooltipCanvas.GetComponent<RectTransform>().sizeDelta = new Vector2(500f, 86f);

            var bg = go.AddComponent<Image>();
            bg.sprite = UiSkinGenerator.CapsuleSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.06f, 0.08f, 0.14f, 0.92f);
            bg.raycastTarget = false;

            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            var tr = txtGo.AddComponent<RectTransform>();
            tr.anchorMin = Vector2.zero;
            tr.anchorMax = Vector2.one;
            tr.offsetMin = new Vector2(18f, 0f);
            tr.offsetMax = new Vector2(-18f, 0f);
            _tooltipText = txtGo.AddComponent<Text>();
            _tooltipText.font = _font;
            _tooltipText.fontSize = 36;
            _tooltipText.fontStyle = FontStyle.Bold;
            _tooltipText.color = Color.white;
            _tooltipText.alignment = TextAnchor.MiddleCenter;
            _tooltipText.resizeTextForBestFit = true;
            _tooltipText.resizeTextMinSize = 22;
            _tooltipText.resizeTextMaxSize = 36;
            _tooltipText.raycastTarget = false;
            var sh = txtGo.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.72f);
            sh.effectDistance = new Vector2(0f, -2f);
            go.SetActive(false);
        }

        private void ShowTooltip(int idx, string msg)
        {
            if (_tooltipCanvas == null || _tooltipText == null || idx < 0 || idx >= _orbs.Count) return;
            _tooltipCanvas.gameObject.SetActive(true);
            _tooltipText.text = msg;
            _tooltipCanvas.transform.localPosition = new Vector3(_orbs[idx].root.localPosition.x, -0.064f, -0.015f);
        }

        private Material GetOrCreateIconMat(OrbIconKind kind)
        {
            if (_iconMats.TryGetValue(kind, out Material existing)) return existing;
            Texture2D tex = BuildIcon(kind);
            _iconTexs.Add(tex);
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var mat = new Material(sh) { mainTexture = tex, color = new Color(0.97f, 0.98f, 1f, 0.96f) };
            _iconMats[kind] = mat;
            return mat;
        }

        private static bool IntersectSphere(Ray ray, Vector3 center, float radius, out float tHit)
        {
            Vector3 oc = ray.origin - center;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f) { tHit = 0f; return false; }
            float t = -b - Mathf.Sqrt(disc);
            if (t < 0.05f) t = -b + Mathf.Sqrt(disc);
            if (t < 0.05f || t > 10f) { tHit = 0f; return false; }
            tHit = t;
            return true;
        }

        private static float SdSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(Vector2.Dot(ba, ba), 1e-5f));
            return (pa - ba * h).magnitude;
        }

        private static Texture2D BuildIcon(OrbIconKind kind)
        {
            const int size = 96;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float py = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float pxn = ((x + 0.5f) / size - 0.5f) * 2f;
                    var p = new Vector2(pxn, py);
                    float d = 1f;
                    switch (kind)
                    {
                        case OrbIconKind.CloseX:
                            d = Mathf.Min(SdSeg(p, new Vector2(-0.38f, -0.38f), new Vector2(0.38f, 0.38f)),
                                          SdSeg(p, new Vector2(-0.38f, 0.38f), new Vector2(0.38f, -0.38f)));
                            break;
                        case OrbIconKind.Resize:
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, -0.50f), new Vector2(0f, 0.50f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, 0.52f), new Vector2(-0.26f, 0.25f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, 0.52f), new Vector2(0.26f, 0.25f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, -0.52f), new Vector2(-0.26f, -0.25f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, -0.52f), new Vector2(0.26f, -0.25f)));
                            break;
                        case OrbIconKind.Move:
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.48f, 0f), new Vector2(0.48f, 0f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0f, -0.48f), new Vector2(0f, 0.48f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.50f, 0f), new Vector2(0.30f, 0.20f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.50f, 0f), new Vector2(0.30f, -0.20f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.50f, 0f), new Vector2(-0.30f, 0.20f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.50f, 0f), new Vector2(-0.30f, -0.20f)));
                            break;
                        case OrbIconKind.SnapWall:
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.40f, -0.50f), new Vector2(0.40f, 0.50f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.48f, 0f), new Vector2(0.22f, 0f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.24f, 0f), new Vector2(-0.02f, 0.25f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.24f, 0f), new Vector2(-0.02f, -0.25f)));
                            break;
                        case OrbIconKind.Distance:
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.50f, 0f), new Vector2(0.50f, 0f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.52f, 0f), new Vector2(-0.24f, 0.24f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(-0.52f, 0f), new Vector2(-0.24f, -0.24f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.52f, 0f), new Vector2(0.24f, 0.24f)));
                            d = Mathf.Min(d, SdSeg(p, new Vector2(0.52f, 0f), new Vector2(0.24f, -0.24f)));
                            break;
                        case OrbIconKind.Prev:
                            d = Mathf.Min(SdSeg(p, new Vector2(0.22f, 0.42f), new Vector2(-0.26f, 0f)),
                                          SdSeg(p, new Vector2(-0.26f, 0f), new Vector2(0.22f, -0.42f)));
                            break;
                        case OrbIconKind.Next:
                            d = Mathf.Min(SdSeg(p, new Vector2(-0.22f, 0.42f), new Vector2(0.26f, 0f)),
                                          SdSeg(p, new Vector2(0.26f, 0f), new Vector2(-0.22f, -0.42f)));
                            break;
                        case OrbIconKind.Toggle:
                            d = Mathf.Abs(p.magnitude - 0.36f);
                            break;
                    }
                    float a = Mathf.Clamp01(1f - (d - 0.088f) / 0.032f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
