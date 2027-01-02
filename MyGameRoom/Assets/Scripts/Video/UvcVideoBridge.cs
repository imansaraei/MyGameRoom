using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace CineHDMI.Video
{
    public enum UvcSessionState
    {
        NoDevice = 0,
        NeedsCameraPermission = 1,
        RequestingUsbPermission = 2,
        PermissionDenied = 3,
        Connecting = 4,
        Streaming = 5,
        Error = 6
    }

    /// <summary>
    /// Bridges Unity 6 (Vulkan) to the native quest-uvc-bridge.aar plugin.
    /// Uses triple-buffered Vulkan staging -> vkCmdCopyBufferToImage on Unity's render thread
    /// with an automatic CPU-copy fallback if Vulkan interop is unavailable.
    /// </summary>
    public sealed class UvcVideoBridge : MonoBehaviour, IVideoSource
    {
        private const int EventUploadFrame = 1;

#if UNITY_ANDROID && !UNITY_EDITOR
        private const string NativeLib = "questuvc";

        [DllImport(NativeLib)] private static extern IntPtr QuestUvc_GetRenderEventFunc();
        [DllImport(NativeLib)] private static extern void QuestUvc_SetTargetTexture(IntPtr nativeTexturePtr, int width, int height);
        [DllImport(NativeLib)] private static extern int QuestUvc_IsVulkanReady();
        [DllImport(NativeLib)] private static extern int QuestUvc_IsVulkanUploadActive();
        [DllImport(NativeLib)] private static extern ulong QuestUvc_GetUploadedFrameCount();
        [DllImport(NativeLib)] private static extern ulong QuestUvc_GetCapturedFrameSequence();
        [DllImport(NativeLib)] private static extern int QuestUvc_GetVideoWidth();
        [DllImport(NativeLib)] private static extern int QuestUvc_GetVideoHeight();
        [DllImport(NativeLib)] private static extern int QuestUvc_GetPackedPixelFormat();
        [DllImport(NativeLib)] private static extern int QuestUvc_CopyLatestFrame(IntPtr dstPtr, int dstBytes, out int outWidth, out int outHeight, out ulong outSeq);

        private AndroidJavaObject _session;
        private IntPtr _renderEventFunc = IntPtr.Zero;
#endif

        [SerializeField] private Material yuy2BlitMaterial;

        private Texture2D _videoTexture;
        private RenderTexture _rgbaBlitRt;
        private int _texWidth;
        private int _texHeight;
        private int _stagingWidth;
        private int _packedPixelFormat; // 0=RGBA, 1=YUYV, 2=UYVY
#if UNITY_ANDROID && !UNITY_EDITOR
        private ulong _lastCpuSeq;
        private ulong _lastBlittedCapSeq;
        private bool _initialized;
#endif
        private float _nextPollTime;

        private void Awake()
        {
            if (yuy2BlitMaterial == null)
            {
                Shader sh = Shader.Find("MyCave/Yuy2ToRgbaBlit");
                if (sh != null) yuy2BlitMaterial = new Material(sh);
            }
        }

        public UvcSessionState State { get; private set; } = UvcSessionState.NoDevice;
        public string StatusMessage { get; private set; } = "Initializing UVC bridge...";
        public string DeviceName { get; private set; } = "None";
        public string UsbSpeedLabel { get; private set; } = "Unknown";
        public string VideoFormatLabel { get; private set; } = "None";
        public string AudioFormatLabel { get; private set; } = "None";
        public int MeasuredCaptureFps { get; private set; }
        public ulong UploadedFrameCount { get; private set; }
        public bool IsVulkanReady { get; private set; }
        public bool IsVulkanUploadActive { get; private set; }
        public bool IsAudioMuted { get; private set; }
        public int PackedPixelFormat => _packedPixelFormat;
        public bool IsPackedYuy2 => _packedPixelFormat == 1 || _packedPixelFormat == 2;

        public Texture RawStagingTexture => _videoTexture;
        public Texture CurrentTexture => (IsPackedYuy2 && _rgbaBlitRt != null) ? (Texture)_rgbaBlitRt : _videoTexture;
        public bool IsLiveSignal => State == UvcSessionState.Streaming && _videoTexture != null;
        public bool FlipY => true;
        public int Width => _texWidth;
        public int Height => _texHeight;
        public string SourceLabel => IsLiveSignal ? $"HDMI {VideoFormatLabel}" : StatusMessage;

        /// <summary>
        /// Converts the packed half-width YUY2/UYVY GPU texture into a full-resolution sRGB Bilinear
        /// RenderTexture (aniso=8) so OVROverlay, Catmull-Rom, 4-tap supersampling, and CAS sharpening
        /// all match v2.0.2 sharpness with zero CPU libyuv conversion.
        /// </summary>
        public Texture GetRgbaTextureForOverlayOrSampling(Material yuy2BlitMat, bool flipY = false)
        {
            if (_videoTexture == null) return null;
            if (!IsPackedYuy2 || yuy2BlitMat == null) return _videoTexture;

            EnsureBlitRenderTexture(_texWidth, _texHeight);
            yuy2BlitMat.SetFloat("_UvcYuy2SwapUV", _packedPixelFormat == 2 ? 1f : 0f);
            yuy2BlitMat.SetFloat("_FlipY", flipY ? 1f : 0f);
            Graphics.Blit(_videoTexture, _rgbaBlitRt, yuy2BlitMat);
            return _rgbaBlitRt;
        }

        private void EnsureBlitRenderTexture(int width, int height)
        {
            int w = Mathf.Max(2, width);
            int h = Mathf.Max(2, height);
            if (_rgbaBlitRt != null && _rgbaBlitRt.width == w && _rgbaBlitRt.height == h)
            {
                return;
            }
            if (_rgbaBlitRt != null)
            {
                _rgbaBlitRt.Release();
                Destroy(_rgbaBlitRt);
            }
            _rgbaBlitRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = $"UvcRgbaBlit_{w}x{h}",
                filterMode = FilterMode.Bilinear,
                anisoLevel = 8,
                wrapMode = TextureWrapMode.Clamp
            };
            _rgbaBlitRt.Create();
        }

        public void InitializeSession()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_initialized)
            {
                OnPermissionsUpdated();
                return;
            }
            try
            {
                // Touch native plugin first so Unity invokes UnityPluginLoad(IUnityInterfaces*)
                _renderEventFunc = QuestUvc_GetRenderEventFunc();
                IsVulkanReady = QuestUvc_IsVulkanReady() != 0;

                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var sessionClass = new AndroidJavaClass("com.cinehdmi.uvc.QuestUvcSession"))
                {
                    _session = sessionClass.CallStatic<AndroidJavaObject>("getInstance");
                    _session.Call("initialize", activity);
                }
                _initialized = true;
                StatusMessage = "Waiting for USB HDMI capture card";
                Debug.Log($"[UvcVideoBridge] Initialized (vulkanReady={IsVulkanReady}, renderEvent={_renderEventFunc != IntPtr.Zero})");
            }
            catch (Exception ex)
            {
                State = UvcSessionState.Error;
                StatusMessage = $"UVC init error: {ex.Message}";
                Debug.LogError($"[UvcVideoBridge] InitializeSession failed: {ex}");
            }
#else
            State = UvcSessionState.NoDevice;
            StatusMessage = "Editor mode — using Test Pattern";
#endif
        }

        public void OnPermissionsUpdated()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _session?.Call("onPermissionsUpdated");
#endif
        }

        public void RetryConnection()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _session?.Call("retry");
#endif
        }

        public void ToggleMute()
        {
            SetAudioMuted(!IsAudioMuted);
        }

        public void SetAudioMuted(bool muted)
        {
            IsAudioMuted = muted;
#if UNITY_ANDROID && !UNITY_EDITOR
            _session?.Call("setAudioMuted", muted);
#endif
        }

        public void Tick()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_initialized || _session == null)
            {
                return;
            }

            if (Time.unscaledTime >= _nextPollTime)
            {
                _nextPollTime = Time.unscaledTime + 0.25f;
                PollSessionStatus();
            }

            if (State == UvcSessionState.Streaming && _texWidth > 0 && _texHeight > 0)
            {
                int targetStagingW = IsPackedYuy2 ? (_texWidth / 2) : _texWidth;
                EnsureTexture(targetStagingW, _texHeight, _texWidth, _packedPixelFormat);
                if (IsVulkanReady && _renderEventFunc != IntPtr.Zero)
                {
                    GL.IssuePluginEvent(_renderEventFunc, EventUploadFrame);
                    IsVulkanUploadActive = QuestUvc_IsVulkanUploadActive() != 0;
                    UploadedFrameCount = QuestUvc_GetUploadedFrameCount();
                }
                else
                {
                    TryCpuFallbackUpload();
                }

                // Decode half-width packed YUY2/UYVY -> full 1920x1080 sRGB Bilinear aniso=8 RenderTexture
                // strictly once per new 60 Hz HDMI frame (zero redundant blits on 90/120 Hz eye frames).
                if (IsPackedYuy2 && _videoTexture != null && yuy2BlitMaterial != null)
                {
                    ulong capSeq = QuestUvc_GetCapturedFrameSequence();
                    if (_rgbaBlitRt == null || _rgbaBlitRt.width != _texWidth || _rgbaBlitRt.height != _texHeight || capSeq != _lastBlittedCapSeq)
                    {
                        EnsureBlitRenderTexture(_texWidth, _texHeight);
                        yuy2BlitMaterial.SetFloat("_UvcYuy2SwapUV", _packedPixelFormat == 2 ? 1f : 0f);
                        yuy2BlitMaterial.SetFloat("_FlipY", 0f);
                        Graphics.Blit(_videoTexture, _rgbaBlitRt, yuy2BlitMaterial);
                        _lastBlittedCapSeq = capSeq;
                    }
                }
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void PollSessionStatus()
        {
            try
            {
                State = (UvcSessionState)_session.Call<int>("getState");
                StatusMessage = _session.Call<string>("getStatusMessage") ?? "";
                DeviceName = _session.Call<string>("getDeviceName") ?? "None";
                UsbSpeedLabel = _session.Call<string>("getUsbSpeedLabel") ?? "Unknown";
                VideoFormatLabel = _session.Call<string>("getVideoFormatLabel") ?? "None";
                AudioFormatLabel = _session.Call<string>("getAudioFormatLabel") ?? "None";
                MeasuredCaptureFps = _session.Call<int>("getMeasuredVideoFps");
                IsVulkanReady = QuestUvc_IsVulkanReady() != 0;
                IsAudioMuted = _session.Call<bool>("isAudioMuted");

                int w = _session.Call<int>("getConfiguredWidth");
                int h = _session.Call<int>("getConfiguredHeight");
                int packed = QuestUvc_GetPackedPixelFormat();
                int stW = (packed == 1 || packed == 2) && (w % 2 == 0) ? (w / 2) : w;
                if (w > 0 && h > 0 && (w != _texWidth || h != _texHeight || stW != _stagingWidth || packed != _packedPixelFormat))
                {
                    _texWidth = w;
                    _texHeight = h;
                    _packedPixelFormat = packed;
                    EnsureTexture(stW, h, w, packed);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UvcVideoBridge] PollSessionStatus error: {ex.Message}");
            }
        }

        private unsafe void TryCpuFallbackUpload()
        {
            if (_videoTexture == null) return;
            NativeArray<byte> raw = _videoTexture.GetRawTextureData<byte>();
            void* ptr = NativeArrayUnsafeUtility.GetUnsafePtr(raw);
            if (QuestUvc_CopyLatestFrame((IntPtr)ptr, raw.Length, out int w, out int h, out ulong seq) != 0 && seq != _lastCpuSeq)
            {
                _lastCpuSeq = seq;
                _videoTexture.Apply(false, false);
                UploadedFrameCount++;
            }
        }
#endif

        private void EnsureTexture(int stagingWidth, int height, int logicalWidth, int packedFormat)
        {
            bool isPacked = packedFormat == 1 || packedFormat == 2;
            if (_videoTexture != null && _videoTexture.width == stagingWidth && _videoTexture.height == height && _packedPixelFormat == packedFormat)
            {
                return;
            }
            if (_videoTexture != null)
            {
                Destroy(_videoTexture);
            }
            // Linear=true + Point filtering for packed YUY2/UYVY so GPU unpacks exact Y/U/V macropixel bytes.
            _videoTexture = new Texture2D(stagingWidth, height, TextureFormat.RGBA32, false, isPacked)
            {
                name = isPacked ? $"LiveUvcYuy2_{logicalWidth}x{height}" : $"LiveUvcTexture_{logicalWidth}x{height}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = isPacked ? FilterMode.Point : FilterMode.Bilinear,
                anisoLevel = isPacked ? 1 : 8
            };
            _videoTexture.Apply(false, false);
            _stagingWidth = stagingWidth;
            _texWidth = logicalWidth;
            _texHeight = height;
            _packedPixelFormat = packedFormat;
#if UNITY_ANDROID && !UNITY_EDITOR
            _lastCpuSeq = 0;
            QuestUvc_SetTargetTexture(_videoTexture.GetNativeTexturePtr(), stagingWidth, height);
            Debug.Log($"[UvcVideoBridge] Created target texture staging={stagingWidth}x{height} logical={logicalWidth}x{height} packed={packedFormat}");
#endif
        }

        private void OnDestroy()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            QuestUvc_SetTargetTexture(IntPtr.Zero, 0, 0);
            _session?.Call("release");
            _session?.Dispose();
            _session = null;
#endif
            if (_rgbaBlitRt != null)
            {
                _rgbaBlitRt.Release();
                Destroy(_rgbaBlitRt);
                _rgbaBlitRt = null;
            }
            if (_videoTexture != null)
            {
                Destroy(_videoTexture);
                _videoTexture = null;
            }
        }
    }
}
