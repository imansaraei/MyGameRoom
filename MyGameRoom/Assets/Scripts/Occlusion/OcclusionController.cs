using Meta.XR.EnvironmentDepth;
using CineHDMI.Core;
using CineHDMI.Screen;
using UnityEngine;

namespace CineHDMI.Occlusion
{
    /// <summary>
    /// Manages runtime-toggleable Quest 3 Environment Depth occlusion (Off / Hard / Soft),
    /// RemoveHands + tracked hand depth-punch meshes, wall-mask z-fighting mitigation,
    /// and _EnvironmentDepthBias synchronization across screen and OLED bezel shaders.
    /// Automatically yields to OVROverlay in Off mode for maximum GPU headroom.
    /// </summary>
    public sealed class OcclusionController : MonoBehaviour
    {
        private static readonly int DepthBiasId = Shader.PropertyToID("_EnvironmentDepthBias");

        [SerializeField] private EnvironmentDepthManager depthManager;
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private ScreenPlacement screenPlacement;
        [SerializeField] private CurvedScreenMesh curvedScreenMesh;
        [SerializeField] private MeshRenderer screenRenderer;
        [SerializeField] private MeshRenderer bezelRenderer;
        [SerializeField] private MeshRenderer panelGlassRenderer;
        [SerializeField] private Renderer leftHandOcclusionRenderer;
        [SerializeField] private Renderer rightHandOcclusionRenderer;
        [SerializeField] private OVRHand leftHand;
        [SerializeField] private OVRHand rightHand;

        private bool _loggedUnsupported;
        private bool _isOcclusionActive;
        private bool _removeHandsActive;

        public bool IsDepthSupported => EnvironmentDepthManager.IsSupported;
        public bool IsDepthAvailable => depthManager != null && depthManager.enabled && depthManager.IsDepthAvailable;
        public bool IsOcclusionActive => _isOcclusionActive;

        public string ModeLabel
        {
            get
            {
                int mode = settingsStore != null ? settingsStore.Current.occlusionMode : 0;
                return mode == 1 ? "Hard" : (mode == 2 ? "Soft" : "Off");
            }
        }

        public string StatusLabel
        {
            get
            {
                int mode = settingsStore != null ? settingsStore.Current.occlusionMode : 0;
                if (mode == 0) return "Off (GPU Saved)";
                if (!IsDepthSupported) return "Depth API Unsupported";
                if (!IsDepthAvailable) return "Initializing Depth...";
                return mode == 1 ? "Hard Active" : "Soft Active";
            }
        }

        private void Awake()
        {
            if (depthManager == null) depthManager = FindFirstObjectByType<EnvironmentDepthManager>(FindObjectsInactive.Include);
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (screenPlacement == null) screenPlacement = FindFirstObjectByType<ScreenPlacement>();
            if (curvedScreenMesh == null) curvedScreenMesh = FindFirstObjectByType<CurvedScreenMesh>();
        }

        private void OnEnable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged += OnSettingsChanged;
        }

        private void OnDisable()
        {
            if (settingsStore != null) settingsStore.OnSettingsChanged -= OnSettingsChanged;
        }

        private void Start()
        {
            Debug.Log($"[OcclusionController] EnvironmentDepthManager.IsSupported={IsDepthSupported}");
            ApplyOcclusionSettings();
        }

        private void OnSettingsChanged(AppSettings _)
        {
            ApplyOcclusionSettings();
        }

        private void Update()
        {
            // Keep tracked hand depth-punch meshes active only when occlusion + RemoveHands are enabled
            bool showHands = _isOcclusionActive && _removeHandsActive;
            if (leftHandOcclusionRenderer != null)
            {
                bool shouldShowL = showHands && leftHand != null && leftHand.IsTracked;
                if (leftHandOcclusionRenderer.enabled != shouldShowL)
                    leftHandOcclusionRenderer.enabled = shouldShowL;
            }
            if (rightHandOcclusionRenderer != null)
            {
                bool shouldShowR = showHands && rightHand != null && rightHand.IsTracked;
                if (rightHandOcclusionRenderer.enabled != shouldShowR)
                    rightHandOcclusionRenderer.enabled = shouldShowR;
            }
        }

        public void ApplyOcclusionSettings()
        {
            AppSettings s = settingsStore != null ? settingsStore.Current : null;
            int mode = s != null ? s.occlusionMode : 0;
            bool removeHands = s != null && s.removeHands;
            float depthBias = s != null ? s.depthBias : 0.06f;
            bool maskWall = s == null || s.maskWallBehindScreen;

            // Update shader bias on screen, glass slab, & Liquid Glass panel materials
            PushDepthBias(screenRenderer, depthBias);
            PushDepthBias(bezelRenderer, depthBias);
            PushDepthBias(panelGlassRenderer, depthBias);

            if (mode == 0 || depthManager == null)
            {
                _isOcclusionActive = false;
                _removeHandsActive = false;

                if (depthManager != null)
                {
                    depthManager.OcclusionShadersMode = OcclusionShadersMode.None;
                    depthManager.enabled = false;
                }
                if (screenPlacement != null)
                {
                    screenPlacement.ExternalForce3DMesh = false;
                }
                if (leftHandOcclusionRenderer != null) leftHandOcclusionRenderer.enabled = false;
                if (rightHandOcclusionRenderer != null) rightHandOcclusionRenderer.enabled = false;
                return;
            }

            if (!IsDepthSupported)
            {
                _isOcclusionActive = false;
                _removeHandsActive = false;
                if (!_loggedUnsupported)
                {
                    _loggedUnsupported = true;
                    Debug.LogWarning("[OcclusionController] Environment Depth API is not supported on this platform/configuration.");
                }
                depthManager.OcclusionShadersMode = OcclusionShadersMode.None;
                depthManager.enabled = false;
                if (screenPlacement != null) screenPlacement.ExternalForce3DMesh = false;
                return;
            }

            _isOcclusionActive = true;
            _removeHandsActive = removeHands;

            // Hardware OVROverlay bypasses URP depth shaders, so force 3D URP occluded mesh
            if (screenPlacement != null)
            {
                screenPlacement.ExternalForce3DMesh = true;
            }

            // Wall mask behind the TV prevents physical wall z-fighting while preserving hands/people in front
            var maskFilters = depthManager.MaskMeshFilters;
            maskFilters.Clear();
            if (maskWall && curvedScreenMesh != null && curvedScreenMesh.WallMaskMeshFilter != null)
            {
                maskFilters.Add(curvedScreenMesh.WallMaskMeshFilter);
                depthManager.MaskBias = Mathf.Clamp(depthBias + 0.02f, 0.02f, 0.25f);
            }

            depthManager.RemoveHands = removeHands;
            depthManager.OcclusionShadersMode = (mode == 1)
                ? OcclusionShadersMode.HardOcclusion
                : OcclusionShadersMode.SoftOcclusion;
            if (!depthManager.enabled)
            {
                depthManager.enabled = true;
            }
        }

        private static void PushDepthBias(MeshRenderer renderer, float bias)
        {
            if (renderer == null) return;
            Material mat = renderer.material;
            if (mat != null && mat.HasProperty(DepthBiasId))
            {
                mat.SetFloat(DepthBiasId, bias);
            }
        }
    }
}
