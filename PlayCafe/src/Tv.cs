// Samsung TV ekranı (Tizen uygulaması) ve TV'nin IP kumandası.
//
// Akış: Oyun sırasında TV PlayStation'ın HDMI girişini gösterir. Süre dolunca ya da hesap alınınca PlayCafe,
// TV'nin "IP Kumandası" üzerinden AlpStation TV uygulamasını açar; uygulama kasadaki /tv.html sayfasını gösterir
// (süre doldu + cihaza özel Level Up Club QR'ı, boştayken misafir Wi-Fi QR'ı). Süre eklenince ya da yeni
// oturum açılınca sayfa uygulamayı kapatır, TV yeniden PlayStation'a döner.
//
// TV tarafı: Ayarlar > Genel > Harici Cihaz Yöneticisi > Uzman Ayarları: "IP Kumandası" ve "Mobil ile Güç Açma" açık.
// İlk komutta TV ekranında bir kez "İzin ver" sorulur; verilen anahtar data/db.json içinde TvTokens'ta saklanır.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PlayCafe
{
    public class TvSettings
    {
        // Misafir Wi-Fi QR'ı: şifre boşsa QR gösterilmez.
        public string WifiSsid { get; set; }
        public string WifiPassword { get; set; }
        // WPA (WPA/WPA2/WPA3 kişisel) | nopass
        public string WifiSecurity { get; set; }
        // Level Up Club adresi (ör. https://alpstation.tr/club). Boşsa kulüp QR'ı gösterilmez.
        public string ClubUrl { get; set; }
        // Ziyaret linkini imzalayan gizli anahtar; aynısı kulüp sitesine girilir. Boşsa ilk kayıtta üretilir.
        public string ClubSecret { get; set; }
        // Hesap alındıktan sonra puan QR'ı bu kadar dakika ekranda kalır, sonra Wi-Fi ekranına döner.
        public int AfterMinutes { get; set; }
        // Bekleme ekranında yazan web sitesi ve bilgi satırları (her satır ayrı madde).
        public string Website { get; set; }
        public string InfoText { get; set; }
        public TvSettings()
        {
            WifiSsid = "AlpStation_Misafir"; WifiSecurity = "WPA"; ClubUrl = "https://alpstation.tr/club"; AfterMinutes = 3;
            Website = "alpstation.tr";
            InfoText = "Bir şey istersen çağrı butonuna bas, hemen geliyoruz.\nLevel Up Club'a katıl: her ziyaretinde puan topla, rozet kazan.\nHer ay Ayın Yıldızları'nı seçiyoruz. Burada herkes kazanabilir!";
        }
    }

    public static partial class App
    {
        // Tizen uygulamasının kimliği (tv-uygulamasi/config.xml ile aynı olmalı).
        const string TvAppId = "ALPSTATION.TvEkran";
        const string TvClientName = "AlpStation PlayCafe";

        // Hesabı alınan son oturum: istasyon kimliği -> (oturum kodu, bitiş anı). Puan QR'ı bunun için kısa süre gösterilir.
        static readonly Dictionary<string, KeyValuePair<string, long>> LastEnded = new Dictionary<string, KeyValuePair<string, long>>();
        static readonly object TvLock = new object();

        static TvSettings TvConf
        {
            get
            {
                if (Db.Settings.Tv == null) Db.Settings.Tv = new TvSettings();
                return Db.Settings.Tv;
            }
        }

        static string SessionCode(Session s)
        {
            return s == null ? "" : ToBase36(s.StartedAt);
        }

        static string ToBase36(long v)
        {
            const string digits = "0123456789abcdefghijklmnopqrstuvwxyz";
            if (v <= 0) return "0";
            var sb = new StringBuilder();
            while (v > 0) { sb.Insert(0, digits[(int)(v % 36)]); v /= 36; }
            return sb.ToString();
        }

        // Hesap alındı (Sync kilidi içinde, oturum silinmeden önce çağrılır).
        static void TvMarkEnded(Station st, Session s)
        {
            if (st == null || s == null || s.Free) return;
            lock (TvLock) LastEnded[st.Id] = new KeyValuePair<string, long>(SessionCode(s), NowMs());
        }

        static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        // Wi-Fi QR metni: WIFI:T:WPA;S:<ad>;P:<şifre>;; (\ ; , : " kaçışlı).
        static string WifiQr(TvSettings tv)
        {
            if (string.IsNullOrWhiteSpace(tv.WifiSsid)) return null;
            bool open = tv.WifiSecurity == "nopass";
            if (!open && string.IsNullOrEmpty(tv.WifiPassword)) return null;
            Func<string, string> esc = delegate(string x)
            {
                var sb = new StringBuilder();
                foreach (char c in x) { if ("\\;,:\"".IndexOf(c) >= 0) sb.Append('\\'); sb.Append(c); }
                return sb.ToString();
            };
            return open
                ? "WIFI:T:nopass;S:" + esc(tv.WifiSsid.Trim()) + ";;"
                : "WIFI:T:WPA;S:" + esc(tv.WifiSsid.Trim()) + ";P:" + esc(tv.WifiPassword) + ";;";
        }

        // İmzalı ziyaret linki. imza = HMAC-SHA256(gizli anahtar, "cihaz|oturum|zaman"), küçük harf hex.
        static string ClubVisitUrl(TvSettings tv, string device, string session, long unixSeconds)
        {
            if (string.IsNullOrWhiteSpace(tv.ClubUrl) || string.IsNullOrEmpty(tv.ClubSecret)) return null;
            string payload = device + "|" + session + "|" + unixSeconds;
            string sig;
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(tv.ClubSecret)))
                sig = string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(payload)).Select(x => x.ToString("x2")));
            return tv.ClubUrl.Trim().TrimEnd('/') + "/ziyaret?cihaz=" + Uri.EscapeDataString(device)
                + "&oturum=" + Uri.EscapeDataString(session) + "&zaman=" + unixSeconds + "&imza=" + sig;
        }

        static string NewClubSecret()
        {
            var bytes = new byte[24];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return string.Concat(bytes.Select(x => x.ToString("x2")));
        }

        // /api/tv?ad=PS-01: TV sayfasının tek isteği (Sync kilidi içinde).
        static object TvView(string key, long now)
        {
            var station = Db.Stations.FirstOrDefault(x => x.Id == key)
                ?? Db.Stations.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            if (station == null) throw new UserError("İstasyon bulunamadı: " + key);
            var tv = TvConf;
            // Link dakikada bir yenilenir (QR her saniye değişmesin); site 5 dakikadan eski linki reddeder.
            long unix = now / 1000;
            unix -= unix % 60;

            // Puan QR'ı: süre dolduysa o oturum için, hesap yeni alındıysa biten oturum için.
            Dictionary<string, object> points = null;
            var s = station.Session;
            if (s != null && s.Expired && !s.Free)
                points = new Dictionary<string, object> { { "url", ClubVisitUrl(tv, station.Name, SessionCode(s), unix) }, { "reason", "expired" } };
            else if (s == null)
            {
                KeyValuePair<string, long> ended;
                bool has;
                lock (TvLock) has = LastEnded.TryGetValue(station.Id, out ended);
                long until = has ? ended.Value + Math.Max(1, tv.AfterMinutes) * 60000L : 0;
                if (has && now < until)
                    points = new Dictionary<string, object> { { "url", ClubVisitUrl(tv, station.Name, ended.Key, unix) }, { "reason", "ended" }, { "until", until }, { "endedAt", ended.Value } };
            }
            if (points != null && points["url"] == null) points = null;

            return new Dictionary<string, object>
            {
                { "now", now }, { "ver", AppVersion }, { "cafeName", Db.Settings.CafeName }, { "logo", LogoVersion() },
                { "warnMinutes", Db.Settings.WarnMinutes },
                { "station", StationView(station, now) },
                { "wifi", WifiQr(tv) == null ? null : new Dictionary<string, object> { { "ssid", tv.WifiSsid.Trim() }, { "qr", WifiQr(tv) } } },
                { "clubHome", string.IsNullOrWhiteSpace(tv.ClubUrl) ? null : tv.ClubUrl.Trim() },
                { "website", (tv.Website ?? "").Trim() },
                { "info", (tv.InfoText ?? "").Split('\n').Select(x => x.Trim()).Where(x => x != "").ToList() },
                { "points", points },
            };
        }

        // ---------- Samsung IP kumandası ----------

        // SetPlug'dan çağrılır. on: oyun başladı/devam ediyor (TV açık, PlayStation görünür).
        // off: süre doldu / hesap alındı (TV açık kalır, AlpStation uygulaması öne gelir).
        static void SamsungTv(Station st, bool on)
        {
            var p = st.Plug;
            string host = (p.Host ?? "").Trim();
            if (host == "") { Log(st.Name + ": Samsung TV IP adresi girilmemiş"); return; }
            try
            {
                SamsungEnsureOn(st, host);
                if (on)
                {
                    string hdmi = (p.Hdmi ?? "").Trim().ToUpperInvariant();
                    if (hdmi != "") { SamsungSend(host, SamsungKey("KEY_" + hdmi)); Log(st.Name + ": TV " + hdmi + " girişine alındı"); }
                    lock (Sync) st.DeviceStatus = "TV: oyun ekranı";
                }
                else
                {
                    SamsungLaunch(host);
                    lock (Sync) st.DeviceStatus = "TV: AlpStation ekranı";
                    Log(st.Name + ": TV'de AlpStation ekranı açıldı");
                }
            }
            catch (Exception e)
            {
                string msg = Inner(e).Message;
                lock (Sync) st.DeviceStatus = "TV hatası: " + msg;
                Log(string.Format("{0}: Samsung TV komutu başarısız ({1})", st.Name, msg));
            }
        }

        static Exception Inner(Exception e)
        {
            while ((e is AggregateException || e is IOException || e is System.Security.Authentication.AuthenticationException) && e.InnerException != null) e = e.InnerException;
            return e;
        }

        static string SamsungKey(string key)
        {
            return Json.Serialize(new Dictionary<string, object>
            {
                { "method", "ms.remote.control" },
                { "params", new Dictionary<string, object> { { "Cmd", "Click" }, { "DataOfCmd", key }, { "Option", "false" }, { "TypeOfRemote", "SendRemoteKey" } } },
            });
        }

        static void SamsungLaunch(string host)
        {
            try
            {
                SamsungSend(host, Json.Serialize(new Dictionary<string, object>
                {
                    { "method", "ms.channel.emit" },
                    { "params", new Dictionary<string, object> {
                        { "event", "ed.apps.launch" }, { "to", "host" },
                        { "data", new Dictionary<string, object> { { "appId", TvAppId }, { "action_type", "DEEP_LINK" } } } } },
                }));
            }
            catch (Exception first)
            {
                // Bazı modeller uygulama açmayı yalnızca REST ucundan kabul ediyor.
                try { Http("POST", "http://" + host + ":8001/api/v2/applications/" + TvAppId, "", null, 4000); }
                catch { throw first; }
            }
        }

        // TV bekleme modundaysa "Mobil ile Güç Açma" sayesinde Wake-on-LAN ile açılır.
        static void SamsungEnsureOn(Station st, string host)
        {
            Dictionary<string, object> device = null;
            try
            {
                var info = Json.DeserializeObject(Http("GET", "http://" + host + ":8001/api/v2/", null, null, 2500)) as Dictionary<string, object>;
                device = info == null ? null : info["device"] as Dictionary<string, object>;
            }
            catch { }
            string power = device == null ? null : Pick(device, "PowerState");
            if (device != null && string.IsNullOrEmpty(st.Plug.Mac))
            {
                // Kablosuz bağlı TV'de MAC'i TV'nin kendisinden öğren (kabloluysa MAC elle girilir).
                string mac = Pick(device, "wifiMac");
                if (!string.IsNullOrEmpty(mac) && string.Equals(Pick(device, "networkType"), "wireless", StringComparison.OrdinalIgnoreCase))
                    lock (Sync) { st.Plug.Mac = mac; Save(); }
            }
            if (device != null && (power == null || power == "on")) return;
            if (string.IsNullOrEmpty(st.Plug.Mac))
            {
                if (device == null) throw new Exception("TV'ye ulaşılamadı (" + host + "). TV kapalıysa açmak için MAC adresi gerekli.");
                return;
            }
            WakeOnLan(st.Plug.Mac, host);
            Log(st.Name + ": TV açılıyor (Wake-on-LAN)");
            for (int i = 0; i < 20; i++)
            {
                Thread.Sleep(1000);
                try
                {
                    var info = Json.DeserializeObject(Http("GET", "http://" + host + ":8001/api/v2/", null, null, 1500)) as Dictionary<string, object>;
                    var d = info == null ? null : info["device"] as Dictionary<string, object>;
                    string ps = d == null ? null : Pick(d, "PowerState");
                    if (d != null && (ps == null || ps == "on")) { Thread.Sleep(3000); return; }
                }
                catch { }
            }
            throw new Exception("TV açılmadı (Mobil ile Güç Açma kapalı olabilir)");
        }

        static void WakeOnLan(string mac, string host)
        {
            string hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
            if (hex.Length != 12) throw new Exception("MAC adresi geçersiz: " + mac);
            var packet = new byte[102];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int r = 1; r <= 16; r++)
                for (int i = 0; i < 6; i++) packet[r * 6 + i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            var targets = new List<IPAddress> { IPAddress.Broadcast };
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip) && ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes(); b[3] = 255; targets.Add(new IPAddress(b));
            }
            using (var udp = new UdpClient())
            {
                udp.EnableBroadcast = true;
                for (int k = 0; k < 3; k++)
                    foreach (var t in targets) { udp.Send(packet, packet.Length, new IPEndPoint(t, 9)); }
            }
        }

        // Tek komutluk bağlantı: bağlan, izin/anahtar al, komutu gönder, kapat.
        // Kendi küçük WebSocket istemcimiz: TV'nin kendi imzalı sertifikası yalnızca bu bağlantıda kabul edilir
        // (genel sertifika kontrolü değişmez).
        static void SamsungSend(string host, string message)
        {
            string token;
            lock (Sync) { if (Db.TvTokens == null) Db.TvTokens = new Dictionary<string, string>(); Db.TvTokens.TryGetValue(host, out token); }
            string name = Convert.ToBase64String(Encoding.UTF8.GetBytes(TvClientName));
            string path = "/api/v2/channels/samsung.remote.control?name=" + Uri.EscapeDataString(name)
                + (string.IsNullOrEmpty(token) ? "" : "&token=" + Uri.EscapeDataString(token));
            // İlk bağlantıda TV ekranındaki "İzin ver" için 30 sn beklenir.
            int timeout = string.IsNullOrEmpty(token) ? 35000 : 10000;
            using (var tcp = new TcpClient())
            {
                var conn = tcp.BeginConnect(host, 8002, null, null);
                if (!conn.AsyncWaitHandle.WaitOne(4000)) throw new Exception("TV'ye ulaşılamadı (" + host + ")");
                tcp.EndConnect(conn);
                tcp.ReceiveTimeout = timeout;
                tcp.SendTimeout = 5000;
                using (var ssl = new SslStream(tcp.GetStream(), false, delegate { return true; }))
                {
                    ssl.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls11 | System.Security.Authentication.SslProtocols.Tls, false);
                    WsHandshake(ssl, host, path);
                    while (true)
                    {
                        var msg = Json.DeserializeObject(WsReadText(ssl)) as Dictionary<string, object>;
                        string ev = msg == null ? null : Pick(msg, "event");
                        if (ev == "ms.channel.unauthorized") throw new Exception("TV izin vermedi. TV'de Bağlı Cihazlar listesinden AlpStation PlayCafe'ye izin verin.");
                        if (ev == "ms.channel.timeOut") throw new Exception("TV'deki izin sorusu zaman aşımına uğradı");
                        if (ev != "ms.channel.connect") continue;
                        var data = msg.ContainsKey("data") ? msg["data"] as Dictionary<string, object> : null;
                        string newToken = data == null ? null : Pick(data, "token");
                        if (!string.IsNullOrEmpty(newToken) && newToken != token)
                            lock (Sync) { Db.TvTokens[host] = newToken; Save(); }
                        break;
                    }
                    WsWriteFrame(ssl, 0x1, Encoding.UTF8.GetBytes(message));
                    Thread.Sleep(400);
                    try { WsWriteFrame(ssl, 0x8, new byte[] { 0x03, 0xE8 }); } catch { }
                }
            }
        }

        static void WsHandshake(Stream s, string host, string path)
        {
            var key = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(key);
            string req = "GET " + path + " HTTP/1.1\r\nHost: " + host + ":8002\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                + "Sec-WebSocket-Key: " + Convert.ToBase64String(key) + "\r\nSec-WebSocket-Version: 13\r\n\r\n";
            var bytes = Encoding.ASCII.GetBytes(req);
            s.Write(bytes, 0, bytes.Length);
            var head = new StringBuilder();
            while (!head.ToString().EndsWith("\r\n\r\n"))
            {
                int b = s.ReadByte();
                if (b < 0) throw new Exception("TV bağlantıyı kapattı");
                head.Append((char)b);
                if (head.Length > 8192) throw new Exception("TV'den beklenmeyen yanıt");
            }
            string first = head.ToString().Split('\n')[0].Trim();
            if (!first.Contains(" 101")) throw new Exception("TV kumanda bağlantısını kabul etmedi (" + first + ")");
        }

        static void WsWriteFrame(Stream s, int opcode, byte[] payload)
        {
            var frame = new List<byte> { (byte)(0x80 | opcode) };
            int n = payload.Length;
            if (n < 126) frame.Add((byte)(0x80 | n));
            else if (n < 65536) { frame.Add(0x80 | 126); frame.Add((byte)(n >> 8)); frame.Add((byte)n); }
            else { frame.Add(0x80 | 127); for (int i = 7; i >= 0; i--) frame.Add((byte)(i >= 4 ? 0 : (n >> (8 * i)))); }
            var mask = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(mask);
            frame.AddRange(mask);
            for (int i = 0; i < n; i++) frame.Add((byte)(payload[i] ^ mask[i % 4]));
            var arr = frame.ToArray();
            s.Write(arr, 0, arr.Length);
            s.Flush();
        }

        static byte[] ReadExact(Stream s, long n)
        {
            var buf = new byte[n];
            int off = 0;
            while (off < n)
            {
                int r = s.Read(buf, off, (int)(n - off));
                if (r <= 0) throw new Exception("TV bağlantıyı kapattı");
                off += r;
            }
            return buf;
        }

        // Bir metin mesajı okur (ping'e pong verir, parçalı mesajları birleştirir).
        static string WsReadText(Stream s)
        {
            using (var ms = new MemoryStream())
            {
                while (true)
                {
                    var h = ReadExact(s, 2);
                    bool fin = (h[0] & 0x80) != 0;
                    int op = h[0] & 0x0F;
                    bool masked = (h[1] & 0x80) != 0;
                    long len = h[1] & 0x7F;
                    if (len == 126) { var e = ReadExact(s, 2); len = (e[0] << 8) | e[1]; }
                    else if (len == 127) { var e = ReadExact(s, 8); len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | e[i]; }
                    if (len > 1 << 20) throw new Exception("TV'den çok büyük mesaj");
                    var mask = masked ? ReadExact(s, 4) : null;
                    var data = ReadExact(s, len);
                    if (mask != null) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i % 4];
                    if (op == 0x8) throw new Exception("TV bağlantıyı kapattı");
                    if (op == 0x9) { WsWriteFrame(s, 0xA, data); continue; }
                    if (op == 0xA) continue;
                    ms.Write(data, 0, data.Length);
                    if (fin) return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }
    }
}
