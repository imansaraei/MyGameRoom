using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using UnityEngine;
using UnityEngine.Networking;

namespace CineHDMI.Video
{
    [Serializable]
    public sealed class DlnaServerInfo
    {
        public string friendlyName;
        public string locationUrl;
        public string controlUrl;
    }

    [Serializable]
    public sealed class DlnaMediaItem
    {
        public string id;
        public string title;
        public string url;
        public bool isContainer;
        public string duration;
    }

    /// <summary>
    /// F-001: Lightweight pure-C# UPnP/DLNA client (SSDP discovery + SOAP Browse DIDL-Lite parser).
    /// Acquires Android MulticastLock briefly during discovery via QuestMediaHelper.
    /// </summary>
    public sealed class DlnaClient : MonoBehaviour
    {
        private const string SsdpAddress = "239.255.255.250";
        private const int SsdpPort = 1900;

        public List<DlnaServerInfo> Servers { get; } = new List<DlnaServerInfo>();
        public List<DlnaMediaItem> CurrentItems { get; } = new List<DlnaMediaItem>();
        public bool IsBusy { get; private set; }
        public string StatusMessage { get; private set; } = "Tap Scan LAN to find DLNA servers";
        public DlnaServerInfo ActiveServer { get; private set; }

        public event Action OnUpdated;

        public async void DiscoverServersAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            Servers.Clear();
            StatusMessage = "Scanning local network for DLNA servers...";
            OnUpdated?.Invoke();

            var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SetMulticastLock(true);
            try
            {
                await Task.Run(() =>
                {
                    using (var udp = new UdpClient())
                    {
                        udp.Client.ReceiveTimeout = 900;
                        udp.EnableBroadcast = true;
                        var ep = new IPEndPoint(IPAddress.Parse(SsdpAddress), SsdpPort);
                        string req =
                            "M-SEARCH * HTTP/1.1\r\n" +
                            "HOST: 239.255.255.250:1900\r\n" +
                            "MAN: \"ssdp:discover\"\r\n" +
                            "MX: 2\r\n" +
                            "ST: urn:schemas-upnp-org:device:MediaServer:1\r\n\r\n";
                        byte[] bytes = Encoding.ASCII.GetBytes(req);
                        udp.Send(bytes, bytes.Length, ep);
                        udp.Send(bytes, bytes.Length, ep);

                        DateTime end = DateTime.UtcNow.AddSeconds(2.2);
                        while (DateTime.UtcNow < end)
                        {
                            try
                            {
                                var remote = new IPEndPoint(IPAddress.Any, 0);
                                byte[] resp = udp.Receive(ref remote);
                                string text = Encoding.UTF8.GetString(resp);
                                string loc = ExtractHeader(text, "LOCATION");
                                if (!string.IsNullOrEmpty(loc))
                                {
                                    locations.Add(loc.Trim());
                                }
                            }
                            catch (SocketException)
                            {
                                // Timeout tick
                            }
                        }
                    }
                });

                foreach (string loc in locations)
                {
                    DlnaServerInfo info = await FetchServerDescriptionAsync(loc);
                    if (info != null && !string.IsNullOrEmpty(info.controlUrl))
                    {
                        Servers.Add(info);
                    }
                }

                StatusMessage = Servers.Count > 0
                    ? $"Found {Servers.Count} DLNA server{(Servers.Count == 1 ? "" : "s")}"
                    : "No DLNA servers found on LAN";
            }
            catch (Exception ex)
            {
                StatusMessage = $"DLNA scan error: {ex.Message}";
            }
            finally
            {
                SetMulticastLock(false);
                IsBusy = false;
                OnUpdated?.Invoke();
            }
        }

        public async void BrowseServerAsync(DlnaServerInfo server, string objectId = "0")
        {
            if (server == null || string.IsNullOrEmpty(server.controlUrl) || IsBusy) return;
            IsBusy = true;
            ActiveServer = server;
            CurrentItems.Clear();
            StatusMessage = $"Browsing {server.friendlyName}...";
            OnUpdated?.Invoke();

            try
            {
                string soapBody =
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                    "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                    "<s:Body>" +
                    "<u:Browse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\">" +
                    $"<ObjectID>{SecurityEscape(objectId)}</ObjectID>" +
                    "<BrowseFlag>BrowseDirectChildren</BrowseFlag>" +
                    "<Filter>*</Filter>" +
                    "<StartingIndex>0</StartingIndex>" +
                    "<RequestedCount>80</RequestedCount>" +
                    "<SortCriteria></SortCriteria>" +
                    "</u:Browse>" +
                    "</s:Body></s:Envelope>";

                using (var req = new UnityWebRequest(server.controlUrl, "POST"))
                {
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(soapBody);
                    req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                    req.downloadHandler = new DownloadHandlerBuffer();
                    req.SetRequestHeader("Content-Type", "text/xml; charset=\"utf-8\"");
                    req.SetRequestHeader("SOAPACTION", "\"urn:schemas-upnp-org:service:ContentDirectory:1#Browse\"");
                    req.timeout = 8;

                    var op = req.SendWebRequest();
                    while (!op.isDone) await Task.Yield();

                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        ParseDidlResponse(req.downloadHandler.text, CurrentItems);
                        StatusMessage = CurrentItems.Count > 0
                            ? $"{server.friendlyName}: {CurrentItems.Count} items"
                            : $"{server.friendlyName}: folder empty";
                    }
                    else
                    {
                        StatusMessage = $"Browse failed: {req.error}";
                    }
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Browse error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
                OnUpdated?.Invoke();
            }
        }

        private static async Task<DlnaServerInfo> FetchServerDescriptionAsync(string locationUrl)
        {
            using (var req = UnityWebRequest.Get(locationUrl))
            {
                req.timeout = 4;
                var op = req.SendWebRequest();
                while (!op.isDone) await Task.Yield();
                if (req.result != UnityWebRequest.Result.Success) return null;

                try
                {
                    var doc = new XmlDocument();
                    doc.LoadXml(req.downloadHandler.text);
                    string name = doc.SelectSingleNode("//*[local-name()='friendlyName']")?.InnerText ?? "DLNA Server";
                    XmlNodeList services = doc.SelectNodes("//*[local-name()='service']");
                    if (services == null) return null;
                    foreach (XmlNode svc in services)
                    {
                        string st = svc.SelectSingleNode("./*[local-name()='serviceType']")?.InnerText ?? "";
                        if (!st.Contains("ContentDirectory")) continue;
                        string ctrl = svc.SelectSingleNode("./*[local-name()='controlURL']")?.InnerText;
                        if (string.IsNullOrEmpty(ctrl)) continue;
                        var baseUri = new Uri(locationUrl);
                        string absCtrl = new Uri(baseUri, ctrl).ToString();
                        return new DlnaServerInfo
                        {
                            friendlyName = name,
                            locationUrl = locationUrl,
                            controlUrl = absCtrl
                        };
                    }
                }
                catch { }
                return null;
            }
        }

        private static void ParseDidlResponse(string soapXml, List<DlnaMediaItem> outItems)
        {
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(soapXml);
                string resultXml = doc.SelectSingleNode("//*[local-name()='Result']")?.InnerText;
                if (string.IsNullOrEmpty(resultXml)) return;

                var didl = new XmlDocument();
                didl.LoadXml(resultXml);

                XmlNodeList containers = didl.SelectNodes("//*[local-name()='container']");
                if (containers != null)
                {
                    foreach (XmlNode c in containers)
                    {
                        outItems.Add(new DlnaMediaItem
                        {
                            id = c.Attributes?["id"]?.Value ?? "",
                            title = c.SelectSingleNode("./*[local-name()='title']")?.InnerText ?? "Folder",
                            isContainer = true
                        });
                    }
                }

                XmlNodeList items = didl.SelectNodes("//*[local-name()='item']");
                if (items != null)
                {
                    foreach (XmlNode it in items)
                    {
                        XmlNode resNode = it.SelectSingleNode("./*[local-name()='res']");
                        string url = resNode?.InnerText;
                        if (string.IsNullOrEmpty(url)) continue;
                        string proto = resNode?.Attributes?["protocolInfo"]?.Value ?? "";
                        if (!string.IsNullOrEmpty(proto) && proto.Contains("image/") && !proto.Contains("video/"))
                            continue;
                        outItems.Add(new DlnaMediaItem
                        {
                            id = it.Attributes?["id"]?.Value ?? "",
                            title = it.SelectSingleNode("./*[local-name()='title']")?.InnerText ?? "Video",
                            url = url,
                            isContainer = false,
                            duration = resNode?.Attributes?["duration"]?.Value ?? ""
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DlnaClient] DIDL parse error: {ex.Message}");
            }
        }

        private static string ExtractHeader(string response, string headerName)
        {
            string[] lines = response.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = lines[i].Substring(0, colon).Trim();
                if (string.Equals(key, headerName, StringComparison.OrdinalIgnoreCase))
                    return lines[i].Substring(colon + 1).Trim();
            }
            return null;
        }

        private static string SecurityEscape(string s)
        {
            return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static void SetMulticastLock(bool acquire)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var helper = new AndroidJavaClass("com.cinehdmi.uvc.QuestMediaHelper"))
                {
                    if (acquire) helper.CallStatic("acquireMulticastLock", activity);
                    else helper.CallStatic("releaseMulticastLock");
                }
            }
            catch { }
#endif
        }
    }
}
