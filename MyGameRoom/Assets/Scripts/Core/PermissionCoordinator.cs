using System;
using System.Collections.Generic;
using CineHDMI.Video;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace CineHDMI.Core
{
    /// <summary>
    /// Sequentially requests Android runtime permissions needed for UVC/UAC HDMI capture
    /// and MRUK/Scene phases, then notifies UvcVideoBridge and listeners to proceed cleanly.
    /// </summary>
    public sealed class PermissionCoordinator : MonoBehaviour
    {
        private const string PermUsbCamera = "horizonos.permission.USB_CAMERA";
        private const string PermCamera = "android.permission.CAMERA";
        private const string PermRecordAudio = "android.permission.RECORD_AUDIO";
        private const string PermUseScene = "com.oculus.permission.USE_SCENE";

        [SerializeField] private UvcVideoBridge uvcBridge;

        private readonly Queue<string> _pending = new Queue<string>();
        private bool _waitingForDialog;

        public string PermissionSummary { get; private set; } = "Checking permissions...";
        public bool HasScenePermission { get; private set; }
        public event Action OnPermissionsReady;

        private void Start()
        {
            if (uvcBridge == null)
            {
                uvcBridge = FindFirstObjectByType<UvcVideoBridge>();
            }

            // Initialize session early so USB attach broadcasts are caught immediately
            uvcBridge?.InitializeSession();

#if UNITY_ANDROID && !UNITY_EDITOR
            EnqueueIfMissing(PermUsbCamera);
            EnqueueIfMissing(PermCamera);
            EnqueueIfMissing(PermRecordAudio);
            EnqueueIfMissing(PermUseScene);
            ProcessNext();
#else
            HasScenePermission = true;
            PermissionSummary = "Editor (permissions skipped)";
            OnPermissionsReady?.Invoke();
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void EnqueueIfMissing(string perm)
        {
            if (!Permission.HasUserAuthorizedPermission(perm))
            {
                _pending.Enqueue(perm);
            }
        }

        private void ProcessNext()
        {
            if (_waitingForDialog)
            {
                return;
            }
            if (_pending.Count == 0)
            {
                UpdateSummary();
                uvcBridge?.OnPermissionsUpdated();
                OnPermissionsReady?.Invoke();
                return;
            }

            string nextPerm = _pending.Dequeue();
            _waitingForDialog = true;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ =>
            {
                _waitingForDialog = false;
                UpdateSummary();
                uvcBridge?.OnPermissionsUpdated();
                ProcessNext();
            };
            callbacks.PermissionDenied += _ =>
            {
                _waitingForDialog = false;
                UpdateSummary();
                uvcBridge?.OnPermissionsUpdated();
                ProcessNext();
            };
            callbacks.PermissionDeniedAndDontAskAgain += _ =>
            {
                _waitingForDialog = false;
                UpdateSummary();
                uvcBridge?.OnPermissionsUpdated();
                ProcessNext();
            };

            Permission.RequestUserPermission(nextPerm, callbacks);
        }

        public void RequestMissingPermissions()
        {
            if (_waitingForDialog) return;
            EnqueueIfMissing(PermUsbCamera);
            EnqueueIfMissing(PermCamera);
            EnqueueIfMissing(PermRecordAudio);
            EnqueueIfMissing(PermUseScene);
            ProcessNext();
        }

        private void UpdateSummary()
        {
            bool usbCam = Permission.HasUserAuthorizedPermission(PermUsbCamera);
            bool cam = Permission.HasUserAuthorizedPermission(PermCamera);
            bool mic = Permission.HasUserAuthorizedPermission(PermRecordAudio);
            bool scene = Permission.HasUserAuthorizedPermission(PermUseScene);
            HasScenePermission = scene;
            PermissionSummary = $"USBCAM:{(usbCam ? "OK" : "NO")} CAM:{(cam ? "OK" : "NO")} MIC:{(mic ? "OK" : "NO")} SCENE:{(scene ? "OK" : "NO")}";
        }
#else
        public void RequestMissingPermissions() { }
#endif

        public void RequestMediaStoragePermission(Action<bool> onComplete)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Android 13+ (Quest 3 Horizon OS) uses READ_MEDIA_VIDEO; older falls back to READ_EXTERNAL_STORAGE.
            string perm = "android.permission.READ_MEDIA_VIDEO";
            if (Permission.HasUserAuthorizedPermission(perm))
            {
                onComplete?.Invoke(true);
                return;
            }
            var cb = new PermissionCallbacks();
            cb.PermissionGranted += _ => onComplete?.Invoke(true);
            cb.PermissionDenied += _ => onComplete?.Invoke(false);
            cb.PermissionDeniedAndDontAskAgain += _ => onComplete?.Invoke(false);
            Permission.RequestUserPermission(perm, cb);
#else
            onComplete?.Invoke(true);
#endif
        }
    }
}
