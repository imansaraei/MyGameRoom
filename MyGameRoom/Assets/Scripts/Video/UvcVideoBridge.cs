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
        [DllImport(NativeLib)] private static extern int QuestUvc_CopyLatestFrame(IntPtr dstPtr, int dstBytes, out int outWidth, out int outHeight, out ulong outSeq);

        private AndroidJavaObject _session;
        private IntPtr _renderEventFunc = IntPtr.Zero;
#endif

        private Texture2D _videoTexture;
        private int _texWidth;
        private int _texHeight;
#if UNITY_ANDROID && !UNITY_EDITOR
        private ulong _lastCpuSeq;
        private bool _initialized;
#endif
        private float _nextPollTime;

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

        public Texture CurrentTexture => _videoTexture;
        public bool IsLiveSignal => State == UvcSessionState.Streaming && _videoTexture != null;
        public bool FlipY => true;
        public int Width => _texWidth;
        public int Height => _texHeight;
        public string SourceLabel => IsLiveSignal ? $"HDMI {VideoFormatLabel}" : StatusMessage;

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
                EnsureTexture(_texWidth, _texHeight);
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
                if (w > 0 && h > 0 && (w != _texWidth || h != _texHeight))
                {
                    _texWidth = w;
                    _texHeight = h;
                    EnsureTexture(w, h);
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

        private void EnsureTexture(int width, int height)
        {
            if (_videoTexture != null && _videoTexture.width == width && _videoTexture.height == height)
            {
                return;
            }
            if (_videoTexture != null)
            {
                Destroy(_videoTexture);
            }
            _videoTexture = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
            {
                name = $"LiveUvcTexture_{width}x{height}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 8
            };
            _videoTexture.Apply(false, false);
            _texWidth = width;
            _texHeight = height;
#if UNITY_ANDROID && !UNITY_EDITOR
            _lastCpuSeq = 0;
            QuestUvc_SetTargetTexture(_videoTexture.GetNativeTexturePtr(), width, height);
            Debug.Log($"[UvcVideoBridge] Created target texture {width}x{height} ptr={_videoTexture.GetNativeTexturePtr()}");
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
            if (_videoTexture != null)
            {
                Destroy(_videoTexture);
                _videoTexture = null;
            }
        }
    }
}
