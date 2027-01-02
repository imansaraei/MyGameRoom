using System;
using UnityEngine;
using UnityEngine.Video;

namespace CineHDMI.Video
{
    /// <summary>
    /// F-001: Plays local headset movies (file://) and DLNA HTTP streams (http://) onto a
    /// reusable RenderTexture with full transport controls (play/pause, seek, volume, mute, loop, track cycle).
    /// </summary>
    [RequireComponent(typeof(VideoPlayer))]
    [RequireComponent(typeof(AudioSource))]
    public sealed class MoviePlayerSource : MonoBehaviour, IVideoSource
    {
        private VideoPlayer _player;
        private AudioSource _audioSource;
        private RenderTexture _renderTexture;
        private int _currentAudioTrack;
        private string _currentTitle = "No movie loaded";

        public Texture CurrentTexture => _renderTexture;
        public bool IsLiveSignal => _player != null && (_player.isPlaying || _player.isPrepared);
        public bool FlipY => false;
        public int Width => _renderTexture != null ? _renderTexture.width : 1920;
        public int Height => _renderTexture != null ? _renderTexture.height : 1080;
        public string SourceLabel => _currentTitle;

        public bool IsPlaying => _player != null && _player.isPlaying;
        public bool IsPrepared => _player != null && _player.isPrepared;
        public bool IsMuted { get; private set; }
        public bool IsLooping
        {
            get => _player != null && _player.isLooping;
            set { if (_player != null) _player.isLooping = value; }
        }
        public float Volume
        {
            get => _audioSource != null ? _audioSource.volume : 1f;
            set { if (_audioSource != null) _audioSource.volume = Mathf.Clamp01(value); }
        }
        public double PositionSeconds => _player != null ? _player.time : 0d;
        public double DurationSeconds => _player != null ? _player.length : 0d;
        public string StatusMessage { get; private set; } = "Select a local movie or DLNA stream";

        public event Action OnStateChanged;

        private void Awake()
        {
            _player = GetComponent<VideoPlayer>();
            _audioSource = GetComponent<AudioSource>();

            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 0f;

            _player.playOnAwake = false;
            _player.renderMode = VideoRenderMode.RenderTexture;
            _player.audioOutputMode = VideoAudioOutputMode.AudioSource;
            _player.SetTargetAudioSource(0, _audioSource);
            _player.skipOnDrop = true;
            _player.errorReceived += OnError;
            _player.prepareCompleted += OnPrepared;
            _player.loopPointReached += _ => OnStateChanged?.Invoke();

            EnsureRenderTexture(1920, 1080);
        }

        private void EnsureRenderTexture(int w, int h)
        {
            int rw = Mathf.Clamp(w, 640, 1920);
            int rh = Mathf.Clamp(h, 360, 1080);
            if (_renderTexture != null && _renderTexture.width == rw && _renderTexture.height == rh) return;
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
            }
            _renderTexture = new RenderTexture(rw, rh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = $"MoviePlayerRT_{rw}x{rh}",
                filterMode = FilterMode.Bilinear
            };
            _renderTexture.Create();
            if (_player != null) _player.targetTexture = _renderTexture;
        }

        public void Tick() { }

        public void PlayUri(string uriOrPath, string displayTitle)
        {
            if (string.IsNullOrEmpty(uriOrPath)) return;
            string url = uriOrPath;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                url = "file://" + url;
            }

            _currentTitle = string.IsNullOrEmpty(displayTitle) ? "Movie" : displayTitle;
            _currentAudioTrack = 0;
            StatusMessage = $"Loading {_currentTitle}...";
            _player.Stop();
            _player.source = VideoSource.Url;
            _player.url = url;
            _player.Prepare();
            OnStateChanged?.Invoke();
        }

        public void TogglePlayPause()
        {
            if (_player == null) return;
            if (_player.isPlaying) { _player.Pause(); StatusMessage = $"Paused · {_currentTitle}"; }
            else if (_player.isPrepared) { _player.Play(); StatusMessage = $"Playing · {_currentTitle}"; }
            OnStateChanged?.Invoke();
        }

        public void Pause()
        {
            if (_player != null && _player.isPlaying)
            {
                _player.Pause();
                StatusMessage = $"Paused · {_currentTitle}";
                OnStateChanged?.Invoke();
            }
        }

        public void StopPlayback()
        {
            if (_player != null) _player.Stop();
            StatusMessage = "Stopped";
            OnStateChanged?.Invoke();
        }

        public void SeekRelative(double deltaSeconds)
        {
            if (_player == null || !_player.isPrepared) return;
            double next = Math.Max(0d, Math.Min(_player.length, _player.time + deltaSeconds));
            _player.time = next;
        }

        public void SeekNormalized(float t)
        {
            if (_player == null || !_player.isPrepared || _player.length <= 0.1d) return;
            _player.time = Mathf.Clamp01(t) * _player.length;
        }

        public void ToggleMute()
        {
            IsMuted = !IsMuted;
            if (_audioSource != null) _audioSource.mute = IsMuted;
            OnStateChanged?.Invoke();
        }

        public void CycleAudioTrack()
        {
            if (_player == null || _player.audioTrackCount <= 1) return;
            _currentAudioTrack = (_currentAudioTrack + 1) % _player.audioTrackCount;
            for (ushort i = 0; i < _player.audioTrackCount; i++)
            {
                _player.EnableAudioTrack(i, i == _currentAudioTrack);
            }
            StatusMessage = $"Audio track {_currentAudioTrack + 1}/{_player.audioTrackCount}";
            OnStateChanged?.Invoke();
        }

        private void OnPrepared(VideoPlayer vp)
        {
            if (vp.width > 0 && vp.height > 0)
            {
                EnsureRenderTexture((int)vp.width, (int)vp.height);
            }
            vp.Play();
            StatusMessage = $"Playing · {_currentTitle}";
            OnStateChanged?.Invoke();
        }

        private void OnError(VideoPlayer vp, string message)
        {
            StatusMessage = $"Video error: {message}";
            Debug.LogWarning($"[MoviePlayerSource] {message}");
            OnStateChanged?.Invoke();
        }

        public static string FormatTime(double sec)
        {
            if (double.IsNaN(sec) || sec < 0d) sec = 0d;
            int total = (int)sec;
            int h = total / 3600;
            int m = (total % 3600) / 60;
            int s = total % 60;
            return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
        }

        private void OnDestroy()
        {
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
                _renderTexture = null;
            }
        }
    }
}
