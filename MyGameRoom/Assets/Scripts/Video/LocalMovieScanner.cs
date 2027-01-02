using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CineHDMI.Video
{
    [Serializable]
    public sealed class LocalVideoEntry
    {
        public string title;
        public string path;
        public long durationMs;
        public long sizeBytes;
    }

    [Serializable]
    internal sealed class LocalVideoEntryListWrapper
    {
        public List<LocalVideoEntry> items = new List<LocalVideoEntry>();
    }

    /// <summary>
    /// F-001: Discovers local headset movies using QuestMediaHelper (MediaStore.Video + /Movies + /Download).
    /// </summary>
    public sealed class LocalMovieScanner : MonoBehaviour
    {
        public List<LocalVideoEntry> Videos { get; } = new List<LocalVideoEntry>();
        public string StatusMessage { get; private set; } = "Tap Refresh to scan headset movies";

        public event Action OnScanned;

        public void Scan()
        {
            Videos.Clear();
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var helper = new AndroidJavaClass("com.cinehdmi.uvc.QuestMediaHelper"))
                {
                    string jsonArr = helper.CallStatic<string>("scanLocalVideos", activity);
                    if (!string.IsNullOrEmpty(jsonArr))
                    {
                        string wrapped = "{\"items\":" + jsonArr + "}";
                        var parsed = JsonUtility.FromJson<LocalVideoEntryListWrapper>(wrapped);
                        if (parsed != null && parsed.items != null)
                        {
                            Videos.AddRange(parsed.items);
                        }
                    }
                }
                StatusMessage = Videos.Count > 0
                    ? $"Found {Videos.Count} local video{(Videos.Count == 1 ? "" : "s")}"
                    : "No videos in /Movies or /Download";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Scan error: {ex.Message}";
            }
#else
            // Editor preview scan of My Documents\Videos if present
            string docsVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (!string.IsNullOrEmpty(docsVideos) && Directory.Exists(docsVideos))
            {
                string[] files = Directory.GetFiles(docsVideos, "*.mp4", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < Mathf.Min(files.Length, 12); i++)
                {
                    Videos.Add(new LocalVideoEntry
                    {
                        title = Path.GetFileName(files[i]),
                        path = files[i],
                        sizeBytes = new FileInfo(files[i]).Length
                    });
                }
            }
            StatusMessage = Videos.Count > 0
                ? $"Editor: {Videos.Count} video(s)"
                : "Editor: no local MP4s in Videos folder";
#endif
            OnScanned?.Invoke();
        }
    }
}
