#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using CineHDMI.Ambilight;
using CineHDMI.Core;
using CineHDMI.Frames;
using CineHDMI.Occlusion;
using CineHDMI.Screen;
using CineHDMI.UI;
using CineHDMI.Video;
using CineHDMI.Widgets;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Management;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR;

namespace CineHDMI.Editor
{
    public static class CineHdmiSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/MyGameRoomMain.unity";
        private const string UrpAssetPath = "Assets/Settings/CineHDMI_URP.asset";
        private const string ScreenMatPath = "Assets/Materials/AmbilightScreenMat.mat";
        private const string BezelMatPath = "Assets/Materials/ScreenBezelMat.mat";
        private const string ReticleMatPath = "Assets/Materials/WallSnapReticleMat.mat";
        private const string GlassPanelMatPath = "Assets/Materials/SpatialGlassPanelMat.mat";
        private const string HandPunchMatPath = "Assets/Materials/HandDepthPunchMat.mat";
        private const string RelightingMatPath = "Assets/Materials/AmbilightRelightingMat.mat";
        private const string RoomLightOrbMatPath = "Assets/Materials/RoomLightOrbMat.mat";
        private const string PictureFrameMatPath = "Assets/Materials/PictureFrameMat.mat";
        private const string Yuy2BlitMatPath = "Assets/Materials/Yuy2ToRgbaBlitMat.mat";
        private const string RegularFontPath = "Assets/Fonts/Inter-Regular.ttf";
        private const string BoldFontPath = "Assets/Fonts/Roboto-Bold.ttf";
        private const string ApkOutputPath = "Builds/MyCave-v3.0.2.apk";

        [MenuItem("MyGameRoom/Setup Project & Build Scene")]
        public static void SetupAndBuildScene()
        {
            EnsureDirectories();
            ConfigurePlayerAndGraphicsSettings();
            ConfigureOpenXRForQuest();
            UniversalRenderPipelineAsset urpAsset = CreateOrLoadUrpAsset();
            GraphicsSettings.defaultRenderPipeline = urpAsset;
            QualitySettings.SetQualityLevel(QualitySettings.names.Length - 1, true);
            QualitySettings.renderPipeline = urpAsset;

            BuildMainScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CineHdmiSceneBuilder] Setup & Phase 4 scene build complete.");
        }

        [MenuItem("MyGameRoom/Build Quest 3 APK")]
        public static void BuildCineHdmiApk()
        {
            SetupAndBuildScene();
            BuildOnlyCineHdmiApk();
        }

        public static void BuildOnlyCineHdmiApk()
        {
            PlayerSettings.allowUnsafeCode = true;
            Directory.CreateDirectory("Builds");
            var buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ApkOutputPath,
                target = BuildTarget.Android,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[CineHdmiSceneBuilder] APK Build SUCCEEDED: {ApkOutputPath} ({(new FileInfo(ApkOutputPath).Length / (1024f * 1024f)):F1} MB)");
            }
            else
            {
                Debug.LogError($"[CineHdmiSceneBuilder] APK Build FAILED: {summary.result} ({summary.totalErrors} errors)");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        private static void EnsureDirectories()
        {
            Directory.CreateDirectory("Assets/Settings");
            Directory.CreateDirectory("Assets/Materials");
            Directory.CreateDirectory("Assets/Scenes");
        }

        private static void ConfigurePlayerAndGraphicsSettings()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            }

            PlayerSettings.companyName = "Iman Saraei";
            PlayerSettings.productName = "My Cave";
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.mygameroom.app");
            PlayerSettings.bundleVersion = "3.0.2";
            PlayerSettings.Android.bundleVersionCode = 10;

            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });

            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel35;

            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
            PlayerSettings.stereoRenderingPath = StereoRenderingPath.Instancing;
            PlayerSettings.allowUnsafeCode = true;

            var playerSettingsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (playerSettingsAssets != null && playerSettingsAssets.Length > 0)
            {
                var so = new SerializedObject(playerSettingsAssets[0]);
                var prop = so.FindProperty("activeInputHandler");
                if (prop != null)
                {
                    prop.intValue = 2; // Both
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // Configure Meta XR Project Config for Hands + Scene/MRUK + Anchors + Passthrough
            OVRProjectConfig ovrCfg = OVRProjectConfig.CachedProjectConfig;
            if (ovrCfg != null)
            {
                ovrCfg.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
                ovrCfg.sceneSupport = OVRProjectConfig.FeatureSupport.Required;
                ovrCfg.anchorSupport = OVRProjectConfig.AnchorSupport.Enabled;
                ovrCfg.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
                OVRProjectConfig.CommitProjectConfig(ovrCfg);
                Debug.Log("[CineHdmiSceneBuilder] OVRProjectConfig updated (Hands, Scene=Required, Anchors, Passthrough).");
            }
        }

        private static void ConfigureOpenXRForQuest()
        {
            Directory.CreateDirectory("Assets/XR/Settings");

            XRGeneralSettingsPerBuildTarget perTargetAsset = null;
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out perTargetAsset);
            if (perTargetAsset == null)
            {
                perTargetAsset = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>("Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            }
            if (perTargetAsset == null)
            {
                perTargetAsset = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTargetAsset, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                AssetDatabase.SaveAssets();
            }
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTargetAsset, true);

            if (!perTargetAsset.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            {
                perTargetAsset.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            }

            var androidSettings = perTargetAsset.SettingsForBuildTarget(BuildTargetGroup.Android);
            if (androidSettings != null)
            {
                androidSettings.InitManagerOnStart = true;
                if (androidSettings.Manager == null)
                {
                    var mgr = ScriptableObject.CreateInstance<XRManagerSettings>();
                    AssetDatabase.CreateAsset(mgr, "Assets/XR/AndroidXRManager.asset");
                    androidSettings.Manager = mgr;
                }

                bool assigned = XRPackageMetadataStore.AssignLoader(
                    androidSettings.Manager,
                    "UnityEngine.XR.OpenXR.OpenXRLoader",
                    BuildTargetGroup.Android);
                Debug.Log($"[CineHdmiSceneBuilder] OpenXR Loader assigned for Android: {assigned}");
                EditorUtility.SetDirty(androidSettings);
                EditorUtility.SetDirty(androidSettings.Manager);
            }
            EditorUtility.SetDirty(perTargetAsset);

            var openXrPkgType = typeof(FeatureHelpers).Assembly.GetType("UnityEditor.XR.OpenXR.OpenXRPackageSettings");
            var openXrPkg = openXrPkgType?.GetMethod("GetOrCreateInstance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null);
            OpenXRSettings openXrSettings = null;
            if (openXrPkg != null)
            {
                openXrSettings = openXrPkgType.GetMethod("GetSettingsForBuildTargetGroup", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    ?.Invoke(openXrPkg, new object[] { BuildTargetGroup.Android }) as OpenXRSettings;
                EditorUtility.SetDirty((UnityEngine.Object)openXrPkg);
            }
            if (openXrSettings == null)
            {
                openXrSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            }
            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
            if (openXrSettings != null)
            {
                var renderModeProp = openXrSettings.GetType().GetProperty("renderMode");
                renderModeProp?.SetValue(openXrSettings, 1); // SinglePassInstanced = 1

                openXrSettings.foveatedRenderingApi = OpenXRSettings.BackendFovationApi.SRPFoveation;
                openXrSettings.optimizeBufferDiscards = true;
                openXrSettings.symmetricProjection = true;
                openXrSettings.depthSubmissionMode = OpenXRSettings.DepthSubmissionMode.None;
                Debug.Log("[CineHdmiSceneBuilder] Configured OpenXR SRP Foveation, optimizeBufferDiscards=true, symmetricProjection=true, depthSubmissionMode=None.");

                foreach (var feat in openXrSettings.GetFeatures())
                {
                    if (feat == null) continue;
                    string tName = feat.GetType().Name;
                    if (tName == "FoveatedRenderingFeature")
                    {
                        feat.enabled = true;
                        var featSo = new SerializedObject(feat);
                        var subProp = featSo.FindProperty("enableSubsampledLayout");
                        if (subProp != null)
                        {
                            subProp.boolValue = true;
                            featSo.ApplyModifiedPropertiesWithoutUndo();
                        }
                        EditorUtility.SetDirty(feat);
                        Debug.Log("[CineHdmiSceneBuilder] Enabled OpenXR feature: FoveatedRenderingFeature (Vulkan Subsampled Layout=true)");
                    }
                    else if (tName.Contains("MetaXRFeature") ||
                             tName.Contains("AROcclusionFeature") ||
                             tName.Contains("ARSessionFeature") ||
                             tName.Contains("OpenXRCompositionLayersFeature") ||
                             tName.Contains("MetaHandTrackingDataSourceFeature") ||
                             tName.Contains("MetaXRSpatialEntityFeature") ||
                             tName.Contains("OculusTouchControllerProfile") ||
                             tName.Contains("MetaQuestTouchPlusControllerProfile"))
                    {
                        feat.enabled = true;
                        EditorUtility.SetDirty(feat);
                        Debug.Log($"[CineHdmiSceneBuilder] Enabled OpenXR feature: {tName}");
                    }
                    else if (tName.Contains("MetaQuestFeature") ||
                             tName.Contains("MetaXRFoveationFeature") ||
                             tName.Contains("MetaXREyeTrackedFoveationFeature"))
                    {
                        feat.enabled = false;
                        EditorUtility.SetDirty(feat);
                        Debug.Log($"[CineHdmiSceneBuilder] Disabled conflicting OpenXR feature: {tName}");
                    }
                }
                EditorUtility.SetDirty(openXrSettings);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static UniversalRenderPipelineAsset CreateOrLoadUrpAsset()
        {
            var existing = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpAssetPath);
            if (existing != null)
            {
                existing.renderScale = 1.55f;
                existing.msaaSampleCount = 2;
                EditorUtility.SetDirty(existing);
                return existing;
            }

            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rendererData, "Assets/Settings/CineHDMI_Renderer.asset");

            var urpAsset = UniversalRenderPipelineAsset.Create(rendererData);
            urpAsset.supportsHDR = false;
            urpAsset.msaaSampleCount = 2;
            urpAsset.renderScale = 1.55f;
            urpAsset.shadowDistance = 0f;

            var so = new SerializedObject(urpAsset);
            var addLightMode = so.FindProperty("m_AdditionalLightsRenderingMode");
            if (addLightMode != null) addLightMode.intValue = (int)LightRenderingMode.PerPixel;
            var addLightCount = so.FindProperty("m_AdditionalLightsPerObjectLimit");
            if (addLightCount != null) addLightCount.intValue = 6;
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(urpAsset, UrpAssetPath);
            return urpAsset;
        }

        private static void BuildMainScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. OVRCameraRig with Passthrough underlay + OVRHand L/R
            GameObject rig = null;
            var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab");
            if (rigPrefab != null)
            {
                rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab);
                rig.name = "OVRCameraRig";
            }
            else
            {
                Debug.LogWarning("[CineHdmiSceneBuilder] OVRCameraRig prefab not found; creating fallback rig.");
                rig = new GameObject("OVRCameraRig");
                var camObj = new GameObject("CenterEyeAnchor");
                camObj.tag = "MainCamera";
                camObj.transform.SetParent(rig.transform, false);
                camObj.AddComponent<Camera>();
            }

            foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 50f;
            }

            var ovrManager = rig.GetComponent<OVRManager>() ?? rig.AddComponent<OVRManager>();
            ovrManager.isInsightPassthroughEnabled = true;
            ovrManager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            ovrManager.sharpenType = OVRPlugin.LayerSharpenType.Quality;

            var passthrough = rig.GetComponent<OVRPassthroughLayer>() ?? rig.AddComponent<OVRPassthroughLayer>();
            passthrough.hidden = false;
            passthrough.textureOpacity = 1f;

            var handPunchShader = Shader.Find("CineHDMI/HandDepthPunch");
            var handPunchMat = new Material(handPunchShader != null ? handPunchShader : Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(handPunchMat, HandPunchMatPath);

            Transform trackingSpace = FindDeepChild(rig.transform, "TrackingSpace") ?? rig.GetComponent<OVRCameraRig>()?.trackingSpace;
            Transform leftHandAnchor = FindDeepChild(rig.transform, "LeftHandAnchor");
            Transform rightHandAnchor = FindDeepChild(rig.transform, "RightHandAnchor");
            AttachHandRig(leftHandAnchor, OVRHand.Hand.HandLeft, trackingSpace, handPunchMat, out OVRHand leftHand, out Renderer leftHandOccRenderer);
            AttachHandRig(rightHandAnchor, OVRHand.Hand.HandRight, trackingSpace, handPunchMat, out OVRHand rightHand, out Renderer rightHandOccRenderer);

            // Environment Depth Manager (starts disabled so default Off mode saves full GPU headroom)
            var depthManager = rig.GetComponent<EnvironmentDepthManager>() ?? rig.AddComponent<EnvironmentDepthManager>();
            depthManager.OcclusionShadersMode = OcclusionShadersMode.None;
            depthManager.enabled = false;

            // 2. MRUK Room Manager + Ambilight EffectMesh (manual load after USE_SCENE permission)
            var mrukGo = new GameObject("MRUK");
            var mruk = mrukGo.AddComponent<MRUK>();
            mruk.EnableWorldLock = true;
            mruk.SceneSettings = new MRUK.MRUKSettings
            {
                DataSource = MRUK.SceneDataSource.Device,
                LoadSceneOnStartup = false
            };

            Shader relightShader = Shader.Find("CineHDMI/AmbilightRoomRelight") ?? Shader.Find("Meta/MRUK/Scene/HighlightsAndShadows");
            if (relightShader == null)
            {
                Debug.LogWarning("[CineHdmiSceneBuilder] AmbilightRoomRelight shader not found; falling back to URP Lit.");
                relightShader = Shader.Find("Universal Render Pipeline/Lit");
            }
            var relightingMat = new Material(relightShader);
            if (relightingMat.HasProperty("_ShadowIntensity")) relightingMat.SetFloat("_ShadowIntensity", 0.0f);
            if (relightingMat.HasProperty("_HighLightAttenuation")) relightingMat.SetFloat("_HighLightAttenuation", 0.95f);
            if (relightingMat.HasProperty("_HighlightAttenuation")) relightingMat.SetFloat("_HighlightAttenuation", 0.95f);
            if (relightingMat.HasProperty("_HighlightOpacity")) relightingMat.SetFloat("_HighlightOpacity", 0.22f);
            if (relightingMat.HasProperty("_EnvironmentDepthBias")) relightingMat.SetFloat("_EnvironmentDepthBias", 0.06f);
            AssetDatabase.CreateAsset(relightingMat, RelightingMatPath);

            var effectMeshGo = new GameObject("AmbilightEffectMesh");
            var effectMesh = effectMeshGo.AddComponent<EffectMesh>();
            effectMesh.SpawnOnStart = MRUK.RoomFilter.CurrentRoomOnly;
            effectMesh.MeshMaterial = relightingMat;
            effectMesh.Colliders = false;
            effectMesh.CastShadow = false;
            effectMesh.HideMesh = false;
            effectMesh.Labels =
                MRUKAnchor.SceneLabels.WALL_FACE |
                MRUKAnchor.SceneLabels.INNER_WALL_FACE |
                MRUKAnchor.SceneLabels.CEILING |
                MRUKAnchor.SceneLabels.FLOOR;
            effectMesh.CutHoles =
                MRUKAnchor.SceneLabels.DOOR_FRAME |
                MRUKAnchor.SceneLabels.WINDOW_FRAME;
            var emSo = new SerializedObject(effectMesh);
            var castProp = emSo.FindProperty("castShadows");
            if (castProp != null) castProp.boolValue = false;
            emSo.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log($"[CineHdmiSceneBuilder] EffectMesh created using shader: {(relightShader != null ? relightShader.name : "null")}");

            // 3. Cinema Screen + Procedural Flat/Curved Mesh + Bezel + Wall Mask + Collider + OVROverlay
            var screenShader = Shader.Find("CineHDMI/AmbilightScreenOccluded") ?? Shader.Find("CineHDMI/AmbilightScreenBase");
            var screenMat = new Material(screenShader != null ? screenShader : Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(screenMat, ScreenMatPath);

            var bezelShader = Shader.Find("CineHDMI/CinemaBezel");
            var bezelMat = new Material(bezelShader != null ? bezelShader : Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(bezelMat, BezelMatPath);

            var screenRoot = new GameObject("CinemaScreenRoot");
            screenRoot.transform.position = new Vector3(0f, 1.55f, 2.4f);

            var screenGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            screenGo.name = "CinemaScreen";
            screenGo.transform.SetParent(screenRoot.transform, false);
            screenGo.transform.localScale = new Vector3(2.2f, 2.2f / CurvedScreenMesh.Aspect16x9, 1f);
            DestroyCollider(screenGo);
            var screenCol = screenGo.AddComponent<BoxCollider>();
            screenCol.size = new Vector3(1f, 1f, 0.04f);

            var screenFilter = screenGo.GetComponent<MeshFilter>();
            var screenRenderer = screenGo.GetComponent<MeshRenderer>();
            screenRenderer.sharedMaterial = screenMat;
            screenRenderer.shadowCastingMode = ShadowCastingMode.Off;
            screenRenderer.receiveShadows = false;

            var screenOverlay = screenGo.AddComponent<OVROverlay>();
            screenOverlay.currentOverlayType = OVROverlay.OverlayType.Overlay;
            screenOverlay.currentOverlayShape = OVROverlay.OverlayShape.Quad;
            screenOverlay.isDynamic = true;
            screenOverlay.useBicubicFiltering = true;
            screenOverlay.useExpensiveSharpen = true;
            screenOverlay.noDepthBufferTesting = true;

            var bezelGo = new GameObject("ScreenBezel");
            bezelGo.transform.SetParent(screenRoot.transform, false);
            var bezelFilter = bezelGo.AddComponent<MeshFilter>();
            var bezelRenderer = bezelGo.AddComponent<MeshRenderer>();
            bezelRenderer.sharedMaterial = bezelMat;
            bezelRenderer.shadowCastingMode = ShadowCastingMode.Off;
            bezelRenderer.receiveShadows = false;

            var wallMaskGo = new GameObject("WallMaskQuad");
            wallMaskGo.transform.SetParent(screenRoot.transform, false);
            var wallMaskFilter = wallMaskGo.AddComponent<MeshFilter>();

            var curvedMesh = screenGo.AddComponent<CurvedScreenMesh>();
            WireSerialized(curvedMesh, "screenMeshFilter", screenFilter);
            WireSerialized(curvedMesh, "bezelMeshFilter", bezelFilter);
            WireSerialized(curvedMesh, "wallMaskMeshFilter", wallMaskFilter);
            WireSerialized(curvedMesh, "screenCollider", screenCol);

            // 4. Wall Snap Reticle (SDF glowing corner brackets + ring, starts hidden)
            var reticleShader = Shader.Find("CineHDMI/WallReticle");
            var reticleMat = new Material(reticleShader != null ? reticleShader : Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(reticleMat, ReticleMatPath);

            var reticleGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            reticleGo.name = "WallSnapReticle";
            reticleGo.transform.localScale = new Vector3(0.48f, 0.48f, 1f);
            DestroyCollider(reticleGo);
            var retMr = reticleGo.GetComponent<MeshRenderer>();
            retMr.sharedMaterial = reticleMat;
            retMr.shadowCastingMode = ShadowCastingMode.Off;
            retMr.receiveShadows = false;
            reticleGo.SetActive(false);

            // Fonts for crisp 2x DPI Spatial Glass typography
            Font fallbackFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Font regularFont = AssetDatabase.LoadAssetAtPath<Font>(RegularFontPath) ?? fallbackFont;
            Font boldFont = AssetDatabase.LoadAssetAtPath<Font>(BoldFontPath) ?? regularFont;

            // 5. Sleek Compact Capsule Performance HUD Canvas (child of CinemaScreenRoot)
            var hudRefs = CreateHudCanvas(screenRoot.transform, regularFont, boldFont);

            // 6. Hideable Floating Tabbed Spatial Glass Control Panel (2x DPI) + 3D Frosted Glass Backplate
            var glassShader = Shader.Find("CineHDMI/SpatialGlassPanel");
            var glassMat = new Material(glassShader != null ? glassShader : Shader.Find("Universal Render Pipeline/Unlit"));
            glassMat.SetFloat("_Aspect", (1480f + 24f) / (1140f + 24f));
            AssetDatabase.CreateAsset(glassMat, GlassPanelMatPath);

            var panelCanvasGo = new GameObject("SettingsCanvas");
            var panelCanvas = panelCanvasGo.AddComponent<Canvas>();
            panelCanvas.renderMode = RenderMode.WorldSpace;
            var panelRect = panelCanvas.GetComponent<RectTransform>();
            panelRect.sizeDelta = new Vector2(1480f, 1140f);
            panelCanvasGo.transform.localScale = Vector3.one * 0.00042f;

            var glassBackplateGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glassBackplateGo.name = "GlassBackplate";
            glassBackplateGo.transform.SetParent(panelCanvasGo.transform, false);
            glassBackplateGo.transform.localPosition = Vector3.zero;
            glassBackplateGo.transform.localScale = Vector3.one;
            DestroyCollider(glassBackplateGo);
            var glassMr = glassBackplateGo.GetComponent<MeshRenderer>();
            glassMr.sharedMaterial = glassMat;
            glassMr.shadowCastingMode = ShadowCastingMode.Off;
            glassMr.receiveShadows = false;

            panelCanvasGo.SetActive(false);

            // 6b. Hand-first Liquid Glass Control Bubbles below the screen
            var bubbleDockGo = new GameObject("ScreenBubbleDock");
            bubbleDockGo.transform.SetParent(screenRoot.transform, false);
            var bubbleDock = bubbleDockGo.AddComponent<ScreenBubbleDock>();

            // 7. App Systems
            var systems = new GameObject("AppSystems");
            var settingsStore = systems.AddComponent<SettingsStore>();
            var mockSource = systems.AddComponent<MockVideoSource>();
            var uvcBridge = systems.AddComponent<UvcVideoBridge>();
            var permCoord = systems.AddComponent<PermissionCoordinator>();
            var uiPointer = systems.AddComponent<XrUiPointer>();
            var screenPlacement = systems.AddComponent<ScreenPlacement>();
            var occlusionCtrl = systems.AddComponent<OcclusionController>();
            var orbShader = Shader.Find("MyGameRoom/RoomLightOrb") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var orbMat = new Material(orbShader);
            AssetDatabase.CreateAsset(orbMat, RoomLightOrbMatPath);

            var frameShader = Shader.Find("MyGameRoom/PictureFrame") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var frameMat = new Material(frameShader);
            AssetDatabase.CreateAsset(frameMat, PictureFrameMatPath);

            var yuy2BlitShader = Shader.Find("MyCave/Yuy2ToRgbaBlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var yuy2BlitMat = new Material(yuy2BlitShader);
            AssetDatabase.CreateAsset(yuy2BlitMat, Yuy2BlitMatPath);

            var powerTelemetry = systems.AddComponent<PowerTelemetryReader>();
            var recalibrator = systems.AddComponent<RoomAnchorRecalibrator>();
            var dlnaClient = systems.AddComponent<DlnaClient>();
            var localScanner = systems.AddComponent<LocalMovieScanner>();
            var movieSrcGo = new GameObject("MoviePlayerSource");
            movieSrcGo.transform.SetParent(systems.transform, false);
            movieSrcGo.AddComponent<AudioSource>();
            movieSrcGo.AddComponent<UnityEngine.Video.VideoPlayer>();
            var movieSource = movieSrcGo.AddComponent<MoviePlayerSource>();
            var browserSource = systems.AddComponent<WebBrowserSource>();
            var mediaSourceMgr = systems.AddComponent<MediaSourceManager>();
            var widgetMgr = systems.AddComponent<RoomWidgetManager>();
            var ctxOverlay = systems.AddComponent<ContextualWidgetOverlay>();
            var onboardingCtrl = systems.AddComponent<OnboardingController>();

            var ambSampler = systems.AddComponent<AmbilightSampler>();
            var roomLightMgr = systems.AddComponent<RoomLightManager>();
            var relightCtrl = systems.AddComponent<RelightingController>();
            var photoLib = systems.AddComponent<PhotoLibraryStore>();
            var photoSrv = systems.AddComponent<LocalPhotoServer>();
            var frameMgr = systems.AddComponent<PictureFrameManager>();
            var panelCtrl = systems.AddComponent<SettingsPanelController>();
            var perfHud = systems.AddComponent<PerformanceHud>();

            WireSerialized(mediaSourceMgr, "settingsStore", settingsStore);
            WireSerialized(mediaSourceMgr, "uvcBridge", uvcBridge);
            WireSerialized(mediaSourceMgr, "movieSource", movieSource);
            WireSerialized(mediaSourceMgr, "browserSource", browserSource);
            WireSerialized(mediaSourceMgr, "dlnaClient", dlnaClient);
            WireSerialized(mediaSourceMgr, "localScanner", localScanner);

            WireSerialized(widgetMgr, "settingsStore", settingsStore);
            WireSerialized(widgetMgr, "powerTelemetry", powerTelemetry);
            WireSerialized(widgetMgr, "recalibrator", recalibrator);
            WireSerialized(widgetMgr, "screenPlacement", screenPlacement);
            WireSerialized(widgetMgr, "glassMaterial", glassMat);
            WireSerialized(widgetMgr, "mruk", mruk);
            WireSerialized(widgetMgr, "font", boldFont);

            Shader bubbleSh = Shader.Find("CineHDMI/LiquidGlassBubble");
            WireSerialized(ctxOverlay, "settingsStore", settingsStore);
            WireSerialized(ctxOverlay, "frameManager", frameMgr);
            WireSerialized(ctxOverlay, "lightManager", roomLightMgr);
            WireSerialized(ctxOverlay, "widgetManager", widgetMgr);
            WireSerialized(ctxOverlay, "settingsPanelController", panelCtrl);
            WireSerialized(ctxOverlay, "powerTelemetry", powerTelemetry);
            WireSerialized(ctxOverlay, "bubbleShader", bubbleSh);

            WireSerialized(onboardingCtrl, "settingsStore", settingsStore);
            WireSerialized(onboardingCtrl, "screenPlacement", screenPlacement);
            WireSerialized(onboardingCtrl, "font", boldFont);

            WireSerialized(permCoord, "uvcBridge", uvcBridge);
            WireSerialized(mockSource, "testPatternShader", Shader.Find("CineHDMI/TestPatternVideo"));

            WireSerialized(uiPointer, "trackingSpace", trackingSpace);
            WireSerialized(uiPointer, "rightControllerAnchor", rightHandAnchor);
            WireSerialized(uiPointer, "leftControllerAnchor", leftHandAnchor);
            WireSerialized(uiPointer, "rightHand", rightHand);
            WireSerialized(uiPointer, "leftHand", leftHand);
            WireSerialized(uiPointer, "targetCanvas", panelCanvas);
            WireSerialized(uiPointer, "panelRect", panelRect);
            WireSerialized(uiPointer, "screenPlacement", screenPlacement);
            WireSerialized(uiPointer, "bubbleDock", bubbleDock);
            WireSerialized(uiPointer, "roomLightManager", roomLightMgr);
            WireSerialized(uiPointer, "pictureFrameManager", frameMgr);
            WireSerialized(uiPointer, "roomWidgetManager", widgetMgr);
            WireSerialized(uiPointer, "contextualOverlay", ctxOverlay);
            WireSerialized(uiPointer, "mediaSourceManager", mediaSourceMgr);
            WireSerialized(uiPointer, "onboardingController", onboardingCtrl);

            WireSerialized(screenPlacement, "screenRoot", screenRoot.transform);
            WireSerialized(screenPlacement, "screenRenderer", screenRenderer);
            WireSerialized(screenPlacement, "bezelRenderer", bezelRenderer);
            WireSerialized(screenPlacement, "curvedScreenMesh", curvedMesh);
            WireSerialized(screenPlacement, "screenCollider", screenCol);
            WireSerialized(screenPlacement, "screenOverlay", screenOverlay);
            WireSerialized(screenPlacement, "passthroughLayer", passthrough);
            WireSerialized(screenPlacement, "wallSnapReticle", reticleGo);
            WireSerialized(screenPlacement, "settingsStore", settingsStore);
            WireSerialized(screenPlacement, "uvcBridge", uvcBridge);
            WireSerialized(screenPlacement, "mockSource", mockSource);
            WireSerialized(screenPlacement, "permissionCoordinator", permCoord);
            WireSerialized(screenPlacement, "xrUiPointer", uiPointer);
            WireSerialized(screenPlacement, "mruk", mruk);
            WireSerialized(screenPlacement, "recalibrator", recalibrator);
            WireSerialized(screenPlacement, "mediaSourceManager", mediaSourceMgr);

            WireSerialized(occlusionCtrl, "depthManager", depthManager);
            WireSerialized(occlusionCtrl, "settingsStore", settingsStore);
            WireSerialized(occlusionCtrl, "screenPlacement", screenPlacement);
            WireSerialized(occlusionCtrl, "curvedScreenMesh", curvedMesh);
            WireSerialized(occlusionCtrl, "screenRenderer", screenRenderer);
            WireSerialized(occlusionCtrl, "bezelRenderer", bezelRenderer);
            WireSerialized(occlusionCtrl, "panelGlassRenderer", glassMr);
            WireSerialized(occlusionCtrl, "leftHandOcclusionRenderer", leftHandOccRenderer);
            WireSerialized(occlusionCtrl, "rightHandOcclusionRenderer", rightHandOccRenderer);
            WireSerialized(occlusionCtrl, "leftHand", leftHand);
            WireSerialized(occlusionCtrl, "rightHand", rightHand);

            WireSerialized(ambSampler, "settingsStore", settingsStore);
            WireSerialized(ambSampler, "screenPlacement", screenPlacement);
            WireSerialized(ambSampler, "uvcBridge", uvcBridge);
            WireSerialized(ambSampler, "yuy2BlitMaterial", yuy2BlitMat);
            WireSerialized(uvcBridge, "yuy2BlitMaterial", yuy2BlitMat);

            WireSerialized(roomLightMgr, "settingsStore", settingsStore);
            WireSerialized(roomLightMgr, "screenPlacement", screenPlacement);
            WireSerialized(roomLightMgr, "sampler", ambSampler);
            WireSerialized(roomLightMgr, "recalibrator", recalibrator);
            WireSerialized(roomLightMgr, "orbMaterial", orbMat);
            WireSerialized(roomLightMgr, "mruk", mruk);

            WireSerialized(relightCtrl, "effectMesh", effectMesh);
            WireSerialized(relightCtrl, "relightingMaterial", relightingMat);
            WireSerialized(relightCtrl, "screenRoot", screenRoot.transform);
            WireSerialized(relightCtrl, "sampler", ambSampler);
            WireSerialized(relightCtrl, "roomLightManager", roomLightMgr);
            WireSerialized(relightCtrl, "settingsStore", settingsStore);
            WireSerialized(relightCtrl, "screenPlacement", screenPlacement);

            WireSerialized(photoSrv, "photoLibrary", photoLib);

            WireSerialized(frameMgr, "settingsStore", settingsStore);
            WireSerialized(frameMgr, "photoLibrary", photoLib);
            WireSerialized(frameMgr, "relightingController", relightCtrl);
            WireSerialized(frameMgr, "screenPlacement", screenPlacement);
            WireSerialized(frameMgr, "recalibrator", recalibrator);
            WireSerialized(frameMgr, "mruk", mruk);
            WireSerialized(frameMgr, "frameMaterial", frameMat);
            WireSerialized(frameMgr, "glassSlabMaterial", bezelMat);

            WireSerialized(panelCtrl, "panelCanvas", panelCanvas);
            WireSerialized(panelCtrl, "panelRect", panelRect);
            WireSerialized(panelCtrl, "glassBackplateRenderer", glassMr);
            WireSerialized(panelCtrl, "regularFont", regularFont);
            WireSerialized(panelCtrl, "boldFont", boldFont);
            WireSerialized(panelCtrl, "settingsStore", settingsStore);
            WireSerialized(panelCtrl, "screenPlacement", screenPlacement);
            WireSerialized(panelCtrl, "occlusionController", occlusionCtrl);
            WireSerialized(panelCtrl, "relightingController", relightCtrl);
            WireSerialized(panelCtrl, "roomLightManager", roomLightMgr);
            WireSerialized(panelCtrl, "photoLibrary", photoLib);
            WireSerialized(panelCtrl, "photoServer", photoSrv);
            WireSerialized(panelCtrl, "pictureFrameManager", frameMgr);
            WireSerialized(panelCtrl, "uvcBridge", uvcBridge);
            WireSerialized(panelCtrl, "permissionCoordinator", permCoord);
            WireSerialized(panelCtrl, "xrUiPointer", uiPointer);
            WireSerialized(panelCtrl, "mediaSourceManager", mediaSourceMgr);
            WireSerialized(panelCtrl, "powerTelemetry", powerTelemetry);
            WireSerialized(panelCtrl, "roomRecalibrator", recalibrator);
            WireSerialized(panelCtrl, "roomWidgetManager", widgetMgr);
            WireSerialized(panelCtrl, "onboardingController", onboardingCtrl);
            WireSerialized(panelCtrl, "bubbleShader", bubbleSh);

            WireSerialized(bubbleDock, "screenPlacement", screenPlacement);
            WireSerialized(bubbleDock, "settingsPanelController", panelCtrl);
            WireSerialized(bubbleDock, "settingsStore", settingsStore);
            WireSerialized(bubbleDock, "bubbleShader", Shader.Find("CineHDMI/LiquidGlassBubble"));
            WireSerialized(bubbleDock, "boldFont", boldFont);

            WireSerialized(perfHud, "hudCanvas", hudRefs.canvas);
            WireSerialized(perfHud, "capsuleBackground", hudRefs.capsuleBg);
            WireSerialized(perfHud, "statusDot", hudRefs.statusDot);
            WireSerialized(perfHud, "hudTitleText", hudRefs.titleText);
            WireSerialized(perfHud, "hudText", hudRefs.bodyText);
            WireSerialized(perfHud, "regularFont", regularFont);
            WireSerialized(perfHud, "boldFont", boldFont);
            WireSerialized(perfHud, "settingsStore", settingsStore);
            WireSerialized(perfHud, "screenPlacement", screenPlacement);
            WireSerialized(perfHud, "occlusionController", occlusionCtrl);
            WireSerialized(perfHud, "relightingController", relightCtrl);
            WireSerialized(perfHud, "roomLightManager", roomLightMgr);
            WireSerialized(perfHud, "pictureFrameManager", frameMgr);
            WireSerialized(perfHud, "uvcBridge", uvcBridge);

            // 8. Save scene & add to Build Settings
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        private struct HudCanvasRefs
        {
            public Canvas canvas;
            public Image capsuleBg;
            public Image statusDot;
            public Text titleText;
            public Text bodyText;
        }

        private static HudCanvasRefs CreateHudCanvas(Transform parent, Font regularFont, Font boldFont)
        {
            var canvasGo = new GameObject("HudCanvas");
            canvasGo.transform.SetParent(parent, false);
            canvasGo.transform.localPosition = new Vector3(0f, -0.73f, -0.006f);
            canvasGo.transform.localScale = Vector3.one * 0.00062f; // ~1.04 m x 0.084 m sleek capsule

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = canvas.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(1680f, 136f);

            var capsuleImg = canvasGo.AddComponent<Image>();
            capsuleImg.color = new Color(0.05f, 0.07f, 0.12f, 0.84f);

            var dotGo = new GameObject("StatusDot");
            dotGo.transform.SetParent(canvasGo.transform, false);
            var dotRect = dotGo.AddComponent<RectTransform>();
            dotRect.anchorMin = new Vector2(0f, 0.5f);
            dotRect.anchorMax = new Vector2(0f, 0.5f);
            dotRect.pivot = new Vector2(0f, 0.5f);
            dotRect.anchoredPosition = new Vector2(36f, 0f);
            dotRect.sizeDelta = new Vector2(28f, 28f);
            var dotImg = dotGo.AddComponent<Image>();
            dotImg.color = new Color(0.98f, 0.62f, 0.12f, 1f);

            var titleGo = new GameObject("HudTitle");
            titleGo.transform.SetParent(canvasGo.transform, false);
            var tRect = titleGo.AddComponent<RectTransform>();
            tRect.anchorMin = new Vector2(0f, 0.5f);
            tRect.anchorMax = new Vector2(0f, 0.5f);
            tRect.pivot = new Vector2(0f, 0.5f);
            tRect.anchoredPosition = new Vector2(78f, 0f);
            tRect.sizeDelta = new Vector2(215f, 70f);
            var titleText = titleGo.AddComponent<Text>();
            titleText.font = boldFont;
            titleText.fontSize = 27;
            titleText.alignment = TextAnchor.MiddleLeft;
            titleText.color = Color.white;
            titleText.text = "INITIALIZING";

            var divGo = new GameObject("Divider");
            divGo.transform.SetParent(canvasGo.transform, false);
            var divRect = divGo.AddComponent<RectTransform>();
            divRect.anchorMin = new Vector2(0f, 0.5f);
            divRect.anchorMax = new Vector2(0f, 0.5f);
            divRect.pivot = new Vector2(0f, 0.5f);
            divRect.anchoredPosition = new Vector2(304f, 0f);
            divRect.sizeDelta = new Vector2(2f, 68f);
            var divImg = divGo.AddComponent<Image>();
            divImg.color = new Color(1f, 1f, 1f, 0.18f);

            var bodyGo = new GameObject("HudText");
            bodyGo.transform.SetParent(canvasGo.transform, false);
            var bodyRect = bodyGo.AddComponent<RectTransform>();
            bodyRect.anchorMin = Vector2.zero;
            bodyRect.anchorMax = Vector2.one;
            bodyRect.offsetMin = new Vector2(332f, 14f);
            bodyRect.offsetMax = new Vector2(-34f, -14f);
            var bodyText = bodyGo.AddComponent<Text>();
            bodyText.font = regularFont;
            bodyText.fontSize = 25;
            bodyText.lineSpacing = 1.28f;
            bodyText.alignment = TextAnchor.MiddleLeft;
            bodyText.color = new Color(0.90f, 0.94f, 0.99f, 1f);
            bodyText.text = "Initializing QuestAmbilightHDMI...";

            return new HudCanvasRefs
            {
                canvas = canvas,
                capsuleBg = capsuleImg,
                statusDot = dotImg,
                titleText = titleText,
                bodyText = bodyText
            };
        }

        private static void AttachHandRig(Transform anchor, OVRHand.Hand handSide, Transform pointerPoseRoot, Material depthPunchMat, out OVRHand handOut, out Renderer occRendererOut)
        {
            handOut = null;
            occRendererOut = null;
            if (anchor == null) return;

            var handPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRHandPrefab.prefab");
            GameObject handGo;
            if (handPrefab != null)
            {
                handGo = (GameObject)PrefabUtility.InstantiatePrefab(handPrefab, anchor);
                handGo.name = handSide == OVRHand.Hand.HandLeft ? "LeftHandOcclusionRig" : "RightHandOcclusionRig";
            }
            else
            {
                handGo = new GameObject(handSide == OVRHand.Hand.HandLeft ? "LeftHandOcclusionRig" : "RightHandOcclusionRig");
                handGo.transform.SetParent(anchor, false);
                handGo.AddComponent<OVRHand>();
            }

            handOut = handGo.GetComponent<OVRHand>();
            if (handOut != null)
            {
                var handSo = new SerializedObject(handOut);
                var prop = handSo.FindProperty("HandType");
                if (prop != null) prop.intValue = (int)handSide;
                var ptrProp = handSo.FindProperty("_pointerPoseRoot");
                if (ptrProp != null) ptrProp.objectReferenceValue = pointerPoseRoot;
                handSo.ApplyModifiedPropertiesWithoutUndo();
            }

            var skel = handGo.GetComponent<OVRSkeleton>();
            if (skel != null)
            {
                var skelSo = new SerializedObject(skel);
                var prop = skelSo.FindProperty("_skeletonType");
                if (prop != null) prop.intValue = (int)(handSide == OVRHand.Hand.HandLeft ? OVRSkeleton.SkeletonType.HandLeft : OVRSkeleton.SkeletonType.HandRight);
                skelSo.ApplyModifiedPropertiesWithoutUndo();
            }

            var ovrMesh = handGo.GetComponent<OVRMesh>();
            if (ovrMesh != null)
            {
                var meshSo = new SerializedObject(ovrMesh);
                var prop = meshSo.FindProperty("_meshType");
                if (prop != null) prop.intValue = (int)(handSide == OVRHand.Hand.HandLeft ? OVRMesh.MeshType.HandLeft : OVRMesh.MeshType.HandRight);
                meshSo.ApplyModifiedPropertiesWithoutUndo();
            }

            // Let OcclusionController toggle the depth-punch SkinnedMeshRenderer explicitly
            var meshRendererComp = handGo.GetComponent<OVRMeshRenderer>();
            if (meshRendererComp != null)
            {
                meshRendererComp.enabled = false;
                EditorUtility.SetDirty(meshRendererComp);
            }

            var smr = handGo.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr != null)
            {
                smr.sharedMaterial = depthPunchMat;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false;
                smr.enabled = false;
                occRendererOut = smr;
                EditorUtility.SetDirty(smr);
            }
        }

        private static Transform FindDeepChild(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeepChild(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void WireSerialized(UnityEngine.Object target, string fieldName, UnityEngine.Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(fieldName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void DestroyCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                UnityEngine.Object.DestroyImmediate(col);
            }
        }
    }
}
#endif
