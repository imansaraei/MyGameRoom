using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace CineHDMI.Frames
{
    /// <summary>
    /// Built-in LAN HTTP photo uploader for Meta Quest 3 (port 8765).
    /// Scan the generated QR code on any phone on home Wi-Fi to upload JPG/PNG/WebP/HEIC
    /// photos directly into the headset's Frames library with zero cloud OAuth.
    /// </summary>
    public sealed class LocalPhotoServer : MonoBehaviour
    {
        public const int Port = 8765;
        private const int MaxUploadBytes = 12 * 1024 * 1024;

        [SerializeField] private PhotoLibraryStore photoLibrary;

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();
        private volatile string _cachedListJson = "[]";

        public bool IsRunning => _running;
        public string ServerUrl { get; private set; } = string.Empty;
        public Texture2D QrTexture { get; private set; }
        public string LastEventMessage { get; private set; } = "Uploader stopped";

        public event Action OnServerStateChanged;

        private void Awake()
        {
            if (photoLibrary == null) photoLibrary = FindFirstObjectByType<PhotoLibraryStore>();
        }

        private void OnEnable()
        {
            if (photoLibrary != null) photoLibrary.OnLibraryChanged += RebuildListCache;
            RebuildListCache();
        }

        private void OnDisable()
        {
            if (photoLibrary != null) photoLibrary.OnLibraryChanged -= RebuildListCache;
        }

        private void Update()
        {
            while (_mainThreadQueue.TryDequeue(out Action act))
            {
                try { act?.Invoke(); }
                catch (Exception e) { Debug.LogWarning($"[LocalPhotoServer] Dispatch error: {e.Message}"); }
            }
        }

        private void OnApplicationQuit() => StopServer();
        private void OnDestroy()
        {
            StopServer();
            if (QrTexture != null) Destroy(QrTexture);
        }

        private void RebuildListCache()
        {
            if (photoLibrary == null) { _cachedListJson = "[]"; return; }
            var sb = new StringBuilder("[");
            var list = photoLibrary.Photos;
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(EscapeJson(list[i].fileName)).Append('"');
            }
            sb.Append(']');
            _cachedListJson = sb.ToString();
        }

        public void ToggleServer()
        {
            if (_running) StopServer();
            else StartServer();
        }

        public void StartServer()
        {
            if (_running) return;
            try
            {
                string ip = GetLocalLanIPv4();
                ServerUrl = $"http://{ip}:{Port}";
                if (QrTexture != null) Destroy(QrTexture);
                QrTexture = QrCodeGenerator.GenerateTexture(ServerUrl, 10);

                _listener = new TcpListener(IPAddress.Any, Port);
                _listener.Start();
                _running = true;
                LastEventMessage = "Ready — scan QR with your phone";

                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "MyGameRoomPhotoServer" };
                _acceptThread.Start();
                Debug.Log($"[LocalPhotoServer] Started on {ServerUrl}");
                OnServerStateChanged?.Invoke();
            }
            catch (Exception e)
            {
                _running = false;
                LastEventMessage = $"Start failed: {e.Message}";
                Debug.LogWarning($"[LocalPhotoServer] Start failed: {e.Message}");
                OnServerStateChanged?.Invoke();
            }
        }

        public void StopServer()
        {
            if (!_running && _listener == null) return;
            _running = false;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            LastEventMessage = "Uploader stopped";
            OnServerStateChanged?.Invoke();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    client = _listener.AcceptTcpClient();
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 10000;
                    ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                }
                catch
                {
                    try { client?.Close(); } catch { }
                    if (!_running) break;
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            {
                try
                {
                    string headerBlock = ReadHeaders(stream);
                    if (string.IsNullOrEmpty(headerBlock)) return;

                    string[] lines = headerBlock.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    string[] reqLine = lines[0].Split(' ');
                    if (reqLine.Length < 2) return;

                    string method = reqLine[0].ToUpperInvariant();
                    string rawTarget = reqLine[1];
                    SplitPathAndQuery(rawTarget, out string path, out string query);

                    int contentLength = 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        {
                            int.TryParse(lines[i].Substring(15).Trim(), out contentLength);
                        }
                    }

                    if (method == "GET" && (path == "/" || path == "/index.html"))
                    {
                        WriteResponse(stream, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(BuildUploadPageHtml()));
                    }
                    else if (method == "GET" && path == "/api/list")
                    {
                        WriteResponse(stream, "200 OK", "application/json", Encoding.UTF8.GetBytes(_cachedListJson));
                    }
                    else if (method == "POST" && path == "/upload")
                    {
                        if (contentLength <= 0 || contentLength > MaxUploadBytes)
                        {
                            WriteResponse(stream, "400 Bad Request", "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"Invalid file size\"}"));
                            return;
                        }
                        byte[] body = ReadExactBytes(stream, contentLength);
                        string fileName = Uri.UnescapeDataString(GetQueryParam(query, "name") ?? "photo.jpg");

                        _mainThreadQueue.Enqueue(() =>
                        {
                            if (photoLibrary == null) return;
                            string saved = photoLibrary.SaveUploadedPhoto(fileName, body);
                            LastEventMessage = saved != null ? $"Uploaded: {saved}" : "Upload failed";
                            OnServerStateChanged?.Invoke();
                        });

                        WriteResponse(stream, "200 OK", "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else if (method == "POST" && path == "/api/delete")
                    {
                        string fileName = Uri.UnescapeDataString(GetQueryParam(query, "name") ?? string.Empty);
                        _mainThreadQueue.Enqueue(() =>
                        {
                            if (photoLibrary == null) return;
                            bool ok = photoLibrary.DeletePhoto(fileName);
                            if (ok) LastEventMessage = $"Deleted: {Path.GetFileName(fileName)}";
                            OnServerStateChanged?.Invoke();
                        });
                        WriteResponse(stream, "200 OK", "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    }
                    else
                    {
                        WriteResponse(stream, "404 Not Found", "text/plain", Encoding.UTF8.GetBytes("Not found"));
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[LocalPhotoServer] Client error: {e.Message}");
                }
            }
        }

        private static string ReadHeaders(NetworkStream stream)
        {
            var ms = new MemoryStream(1024);
            int state = 0;
            while (ms.Length < 16384)
            {
                int b = stream.ReadByte();
                if (b < 0) return null;
                ms.WriteByte((byte)b);
                if ((state == 0 || state == 2) && b == '\r') state++;
                else if (state == 1 && b == '\n') state = 2;
                else if (state == 3 && b == '\n') break;
                else state = 0;
            }
            return Encoding.ASCII.GetString(ms.ToArray());
        }

        private static byte[] ReadExactBytes(NetworkStream stream, int length)
        {
            byte[] buf = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int read = stream.Read(buf, offset, length - offset);
                if (read <= 0) throw new EndOfStreamException("Client disconnected mid-upload");
                offset += read;
            }
            return buf;
        }

        private static void WriteResponse(NetworkStream stream, string status, string contentType, byte[] body)
        {
            string head =
                $"HTTP/1.1 {status}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Connection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(head);
            stream.Write(hb, 0, hb.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private static void SplitPathAndQuery(string target, out string path, out string query)
        {
            int q = target.IndexOf('?');
            if (q < 0) { path = target; query = string.Empty; }
            else { path = target.Substring(0, q); query = target.Substring(q + 1); }
        }

        private static string GetQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return null;
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq > 0 && string.Equals(pairs[i].Substring(0, eq), key, StringComparison.OrdinalIgnoreCase))
                {
                    return pairs[i].Substring(eq + 1);
                }
            }
            return null;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string GetLocalLanIPv4()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    foreach (UnicastIPAddressInformation addr in props.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172."))
                            return ip;
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private static string BuildUploadPageHtml()
        {
            return @"<!doctype html>
<html lang=""en"">
<head>
<meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1"">
<title>My Game Room — Photo Uploader</title>
<style>
  body{margin:0;padding:20px;background:#0e1118;color:#f3f6ff;font:15px/1.45 -apple-system,BlinkMacSystemFont,Segoe UI,Roboto,sans-serif}
  .card{max-width:480px;margin:0 auto;background:#171c28;border:1px solid #2b3348;border-radius:16px;padding:20px}
  h1{font-size:20px;margin:0 0 6px}
  p{color:#9aa7c7;margin:0 0 16px;font-size:13px}
  .btn{display:block;width:100%;box-sizing:border-box;text-align:center;background:#8b5cf6;color:#fff;font-weight:600;padding:13px 16px;border-radius:12px;border:0;cursor:pointer;font-size:15px}
  input[type=file]{display:none}
  #status{margin-top:12px;font-size:13px;color:#7dd3fc;min-height:18px}
  ul{list-style:none;padding:0;margin:16px 0 0}
  li{display:flex;align-items:center;justify-content:space-between;padding:8px 10px;border-top:1px solid #252c3f;font-size:13px;gap:8px}
  li span{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
  .del{background:#ef4444;color:#fff;border:0;border-radius:8px;padding:4px 10px;font-size:12px;cursor:pointer}
</style>
</head>
<body>
<div class=""card"">
  <h1>My Game Room</h1>
  <p>Pick photos from your phone to hang on your Quest 3 walls. Images resize automatically to crisp JPEG (works with JPG, PNG, WebP &amp; iPhone HEIC).</p>
  <label class=""btn"">Select Photos to Upload<input id=""picker"" type=""file"" accept=""image/*"" multiple></label>
  <div id=""status""></div>
  <ul id=""list""></ul>
</div>
<script>
const statusEl = document.getElementById('status');
const listEl = document.getElementById('list');
async function refresh(){
  const res = await fetch('/api/list');
  const files = await res.json();
  listEl.innerHTML = '';
  if(!files.length){ listEl.innerHTML = '<li style=""color:#7a86a4"">No photos uploaded yet.</li>'; return; }
  files.forEach(name=>{
    const li=document.createElement('li');
    const sp=document.createElement('span'); sp.textContent=name;
    const btn=document.createElement('button'); btn.className='del'; btn.textContent='Delete';
    btn.onclick=async()=>{ await fetch('/api/delete?name='+encodeURIComponent(name),{method:'POST'}); setTimeout(refresh,300); };
    li.append(sp,btn); listEl.appendChild(li);
  });
}
function toJpegBlob(file){
  return new Promise((resolve,reject)=>{
    const url=URL.createObjectURL(file);
    const img=new Image();
    img.onload=()=>{
      const max=1440;
      const scale=Math.min(1, max/Math.max(img.width,img.height));
      const c=document.createElement('canvas');
      c.width=Math.max(1,Math.round(img.width*scale));
      c.height=Math.max(1,Math.round(img.height*scale));
      c.getContext('2d').drawImage(img,0,0,c.width,c.height);
      URL.revokeObjectURL(url);
      c.toBlob(b=>b?resolve(b):reject(new Error('Encode failed')),'image/jpeg',0.88);
    };
    img.onerror=()=>{ URL.revokeObjectURL(url); resolve(file); };
    img.src=url;
  });
}
document.getElementById('picker').onchange=async e=>{
  const files=[...e.target.files];
  if(!files.length) return;
  for(let i=0;i<files.length;i++){
    const f=files[i];
    statusEl.textContent='Uploading '+(i+1)+'/'+files.length+': '+f.name+'...';
    const blob=await toJpegBlob(f);
    const safeName=f.name.replace(/\.[^.]+$/,'')+'.jpg';
    await fetch('/upload?name='+encodeURIComponent(safeName),{method:'POST',body:blob});
  }
  statusEl.textContent='Sent '+files.length+' photo(s) to Quest 3!';
  e.target.value='';
  setTimeout(refresh,500);
};
refresh();
</script>
</body>
</html>";
        }
    }
}
