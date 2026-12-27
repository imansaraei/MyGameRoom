using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CineHDMI.Frames
{
    public sealed class PhotoEntry
    {
        public string fileName;
        public string fullPath;
        public bool isWritable;
    }

    /// <summary>
    /// Scans local Quest photo folders (persistent Frames/ + optional /sdcard/Pictures/MyGameRoom),
    /// caches GPU-friendly downscaled mipmapped Texture2Ds (max 1024 px), and saves/deletes
    /// uploads from the built-in LAN Wi-Fi Phone Uploader.
    /// </summary>
    public sealed class PhotoLibraryStore : MonoBehaviour
    {
        private const int MaxTextureEdge = 1024;
        private const string WritableFolderName = "Frames";
        private const string PublicPicturesFolder = "/sdcard/Pictures/MyGameRoom";

        private sealed class CachedPhoto
        {
            public Texture2D tex;
            public float aspect;
            public long fileTicks;
        }

        private readonly List<PhotoEntry> _photos = new List<PhotoEntry>(32);
        private readonly Dictionary<string, CachedPhoto> _cache = new Dictionary<string, CachedPhoto>(StringComparer.OrdinalIgnoreCase);

        public string WritableFolderPath { get; private set; }
        public IReadOnlyList<PhotoEntry> Photos => _photos;
        public event Action OnLibraryChanged;

        private void Awake()
        {
            WritableFolderPath = Path.Combine(Application.persistentDataPath, WritableFolderName);
            try { Directory.CreateDirectory(WritableFolderPath); } catch (Exception e) { Debug.LogWarning($"[PhotoLibraryStore] mkdir failed: {e.Message}"); }
            RefreshLibrary();
        }

        private void OnDestroy()
        {
            foreach (var kvp in _cache)
            {
                if (kvp.Value != null && kvp.Value.tex != null) Destroy(kvp.Value.tex);
            }
            _cache.Clear();
        }

        public void RefreshLibrary()
        {
            _photos.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ScanFolder(WritableFolderPath, isWritable: true, seen);
            ScanFolder(PublicPicturesFolder, isWritable: false, seen);

            _photos.Sort((a, b) => string.Compare(a.fileName, b.fileName, StringComparison.OrdinalIgnoreCase));
            OnLibraryChanged?.Invoke();
        }

        private void ScanFolder(string folder, bool isWritable, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(folder)) return;
            try
            {
                if (!Directory.Exists(folder)) return;
                string[] files = Directory.GetFiles(folder);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") continue;
                    string name = Path.GetFileName(f);
                    if (seen.Add(name))
                    {
                        _photos.Add(new PhotoEntry
                        {
                            fileName = name,
                            fullPath = f,
                            isWritable = isWritable
                        });
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PhotoLibraryStore] Skipping folder {folder}: {e.Message}");
            }
        }

        public string SaveUploadedPhoto(string originalName, byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            if (string.IsNullOrEmpty(WritableFolderPath))
                WritableFolderPath = Path.Combine(Application.persistentDataPath, WritableFolderName);
            Directory.CreateDirectory(WritableFolderPath);

            string safe = SanitizeFileName(originalName);
            string stem = Path.GetFileNameWithoutExtension(safe);
            string ext = Path.GetExtension(safe).ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") ext = ".jpg";

            string finalName = stem + ext;
            string destPath = Path.Combine(WritableFolderPath, finalName);
            int counter = 1;
            while (File.Exists(destPath) && counter < 999)
            {
                finalName = $"{stem}_{counter}{ext}";
                destPath = Path.Combine(WritableFolderPath, finalName);
                counter++;
            }

            File.WriteAllBytes(destPath, data);
            EvictCache(finalName);
            RefreshLibrary();
            Debug.Log($"[PhotoLibraryStore] Saved uploaded photo: {finalName} ({data.Length} bytes)");
            return finalName;
        }

        public bool DeletePhoto(string fileName)
        {
            string safe = Path.GetFileName(fileName ?? string.Empty);
            if (string.IsNullOrEmpty(safe)) return false;

            string path = Path.Combine(WritableFolderPath, safe);
            try
            {
                if (!File.Exists(path)) return false;
                File.Delete(path);
                EvictCache(safe);
                RefreshLibrary();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PhotoLibraryStore] Delete failed for {safe}: {e.Message}");
                return false;
            }
        }

        public Texture2D GetOrLoadTexture(string fileName, out float aspectRatio)
        {
            aspectRatio = 1.333f;
            if (string.IsNullOrEmpty(fileName)) return null;

            PhotoEntry entry = null;
            for (int i = 0; i < _photos.Count; i++)
            {
                if (string.Equals(_photos[i].fileName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    entry = _photos[i];
                    break;
                }
            }
            if (entry == null || !File.Exists(entry.fullPath)) return null;

            long ticks = File.GetLastWriteTimeUtc(entry.fullPath).Ticks;
            if (_cache.TryGetValue(entry.fileName, out CachedPhoto cached) && cached.tex != null && cached.fileTicks == ticks)
            {
                aspectRatio = cached.aspect;
                return cached.tex;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(entry.fullPath);
                var raw = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!raw.LoadImage(bytes, false))
                {
                    Destroy(raw);
                    return null;
                }

                int w = raw.width;
                int h = raw.height;
                float aspect = h > 0 ? (float)w / h : 1.333f;
                Texture2D finalTex = BuildOptimizedTexture(raw, w, h);
                Destroy(raw);

                EvictCache(entry.fileName);
                _cache[entry.fileName] = new CachedPhoto { tex = finalTex, aspect = aspect, fileTicks = ticks };
                aspectRatio = aspect;
                return finalTex;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PhotoLibraryStore] Load failed for {entry.fileName}: {e.Message}");
                return null;
            }
        }

        private static Texture2D BuildOptimizedTexture(Texture2D src, int w, int h)
        {
            int longest = Mathf.Max(w, h);
            float scale = longest > MaxTextureEdge ? (float)MaxTextureEdge / longest : 1f;
            int tw = Mathf.Max(2, Mathf.RoundToInt(w * scale));
            int th = Mathf.Max(2, Mathf.RoundToInt(h * scale));

            var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;

            var tex = new Texture2D(tw, th, TextureFormat.RGBA32, true)
            {
                name = $"FramePhoto_{tw}x{th}",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4
            };
            tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0, false);
            tex.Apply(true, false);

            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        private void EvictCache(string fileName)
        {
            if (_cache.TryGetValue(fileName, out CachedPhoto old))
            {
                if (old != null && old.tex != null) Destroy(old.tex);
                _cache.Remove(fileName);
            }
        }

        private static string SanitizeFileName(string raw)
        {
            string baseName = Path.GetFileName(string.IsNullOrWhiteSpace(raw) ? "photo.jpg" : raw);
            var sb = new StringBuilder(baseName.Length);
            for (int i = 0; i < baseName.Length; i++)
            {
                char c = baseName[i];
                if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') sb.Append(c);
                else if (c == ' ') sb.Append('_');
            }
            string cleaned = sb.ToString();
            return string.IsNullOrEmpty(cleaned) || cleaned.StartsWith(".") ? $"photo_{DateTime.UtcNow.Ticks}.jpg" : cleaned;
        }
    }
}
