// VR Gözlük: Meta Quest gözlüklerini Wi-Fi ADB üzerinden yönetir (VR Sınıf Paneli'nin kafe için gereken kısmı).
// Gözlük durumu (açık/kapalı, pil, açık oyun) arka planda 4 sn'de bir okunur; komutlar adb.exe ile gönderilir.
// Komutlar sabit listelerden üretilir; IP ve paket adı doğrulanır, kullanıcı girdisi kabuğa verilmez.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PlayCafe
{
    public class VrDevice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Ip { get; set; }
        // USB'den kablosuza alınırken okunan seri numarası (IP değişse de aynı gözlük bulunur).
        public string Serial { get; set; }
        // Bağlı VR istasyonu: oturum kapanınca bu gözlükteki oyun kapatılır.
        public string StationId { get; set; }
    }

    public class VrApp
    {
        public string Name { get; set; }
        public string Package { get; set; }
    }

    public class VrConfig
    {
        // adb.exe ve scrcpy.exe'nin bulunduğu klasör (boşsa PlayCafe\scrcpy, PlayCafe\vr ve PATH aranır).
        public string ToolsDir { get; set; }
        public List<VrDevice> Devices { get; set; }
        public List<VrApp> Apps { get; set; }
        public bool HomeOnClose { get; set; }
        public bool OneEye { get; set; }
        public Dictionary<string, string> Crop { get; set; }
        // Gözlüklerde yüklü oyunlar (gözlük kimliği -> paket adları); arka planda kendiliğinden okunur.
        public Dictionary<string, List<string>> Installed { get; set; }
        // Oyun listesinde gösterilmeyen paketler (araç uygulamaları vb.).
        public List<string> Hidden { get; set; }
        public VrConfig()
        {
            ToolsDir = "";
            Devices = new List<VrDevice>();
            Apps = new List<VrApp>();
            HomeOnClose = true;
            OneEye = true;
            Crop = new Dictionary<string, string> { { "Quest 3", "1776:993:150:608" }, { "Quest 3S", "1600:900:68:495" } };
            Installed = new Dictionary<string, List<string>>();
            Hidden = new List<string>();
        }
    }

    public static partial class App
    {
        static string AppRoot;
        static readonly object VrLock = new object();
        static readonly Dictionary<string, VrStatus> VrCache = new Dictionary<string, VrStatus>();
        static readonly Regex RxIp = new Regex(@"^\d{1,3}(\.\d{1,3}){3}(:\d{1,5})?$");
        static readonly Regex RxPkg = new Regex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$");
        static readonly Regex RxSerial = new Regex(@"^[A-Za-z0-9._:-]{1,64}$");
        static readonly Dictionary<string, string> VrKeys = new Dictionary<string, string>
        {
            { "home", "3" }, { "back", "4" }, { "vol_up", "24" }, { "vol_down", "25" }, { "wakeup", "224" },
        };
        // Bu paketler kapatılmaz (Meta menüsü, ayarlar, sistem).
        static readonly string[] VrProtected = { "com.oculus.", "com.meta.", "com.facebook.", "com.android.", "android" };

        class VrStatus
        {
            public bool Online;
            public int Battery = -1;
            public bool Charging;
            public string App;
            public string Model;
        }

        static void VrInit(string root)
        {
            AppRoot = root;
            lock (Sync)
            {
                if (Db.Vr == null) Db.Vr = new VrConfig();
                if (Db.Vr.Devices == null) Db.Vr.Devices = new List<VrDevice>();
                if (Db.Vr.Apps == null) Db.Vr.Apps = new List<VrApp>();
                if (Db.Vr.Crop == null) Db.Vr.Crop = new VrConfig().Crop;
                if (Db.Vr.Installed == null) Db.Vr.Installed = new Dictionary<string, List<string>>();
                if (Db.Vr.Hidden == null) Db.Vr.Hidden = new List<string>();
            }
            var t = new Thread(VrLoop) { IsBackground = true, Name = "vr" };
            t.Start();
        }

        // ---------- Araçlar ----------

        static string VrTool(string exe)
        {
            var dirs = new List<string>();
            string custom;
            lock (Sync) custom = Db.Vr.ToolsDir;
            if (!string.IsNullOrWhiteSpace(custom)) dirs.Add(custom.Trim().Trim('"'));
            dirs.Add(Path.Combine(AppRoot, "scrcpy"));
            dirs.Add(Path.Combine(AppRoot, "vr"));
            dirs.Add(Path.Combine(AppRoot, "platform-tools"));
            dirs.Add(AppRoot);
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(d => d.Trim() != ""));
            foreach (var d in dirs)
            {
                try
                {
                    string full = Path.Combine(d.Trim(), exe);
                    if (File.Exists(full)) return full;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        static string Quote(string a)
        {
            if (a.IndexOf('"') >= 0) throw new UserError("Geçersiz komut.");
            return a.Length == 0 || a.IndexOfAny(new[] { ' ', '\t', '|', '\'' }) >= 0 ? "\"" + a + "\"" : a;
        }

        static byte[] RunTool(string exe, IEnumerable<string> args, int timeoutMs, out int code, out string err)
        {
            var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            };
            using (var p = Process.Start(psi))
            {
                var ms = new MemoryStream();
                var outTask = p.StandardOutput.BaseStream.CopyToAsync(ms);
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    code = 124;
                    err = "zaman aşımı";
                    return new byte[0];
                }
                // adb sunucusu ilk kez başlarken çıkış akışını açık tutabilir; en fazla 2 sn beklenir.
                try { outTask.Wait(2000); } catch { }
                err = errTask.Wait(1000) ? errTask.Result : "";
                code = p.ExitCode;
                return ms.ToArray();
            }
        }

        static string AdbExe()
        {
            string adb = VrTool("adb.exe");
            if (adb == null) throw new UserError("adb.exe bulunamadı. VR Gözlük projesindeki 'scrcpy' klasörünü PlayCafe klasörüne kopyalayın ya da Ayarlar > VR gözlükler'den 'VR panelinden al'a basın.");
            return adb;
        }

        static string Adb(string serial, int timeoutMs, params string[] args)
        {
            int code;
            return Adb(serial, timeoutMs, out code, args);
        }

        static string Adb(string serial, int timeoutMs, out int code, params string[] args)
        {
            var all = new List<string>();
            if (serial != null) { all.Add("-s"); all.Add(serial); }
            all.AddRange(args);
            string err;
            byte[] o = RunTool(AdbExe(), all, timeoutMs, out code, out err);
            return (Encoding.UTF8.GetString(o) + err).Trim();
        }

        static string SerialOf(VrDevice d) { return d.Ip.Contains(":") ? d.Ip : d.Ip + ":5555"; }

        // adb'nin gördüğü cihazlar: seri -> durum (device / unauthorized / offline).
        static Dictionary<string, string> AdbDevices()
        {
            var res = new Dictionary<string, string>();
            int code;
            string o = Adb(null, 10000, out code, "devices");
            if (code != 0) return res;
            foreach (var line in o.Split('\n').Skip(1))
            {
                var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2) res[parts[0]] = parts[1];
            }
            return res;
        }

        static string Foreground(string serial)
        {
            string o = Adb(serial, 6000, "shell", "dumpsys activity activities | grep -E 'mResumedActivity|topResumedActivity'");
            var m = Regex.Match(o, @"\s([A-Za-z0-9_.]+)/");
            return m.Success ? m.Groups[1].Value : null;
        }

        static bool IsProtected(string pkg)
        {
            return pkg == null || VrProtected.Any(p => pkg == p || (p.EndsWith(".") && pkg.StartsWith(p)));
        }

        // ---------- Arka plan durum okuma ----------

        static void VrLoop()
        {
            int tick = 0;
            while (true)
            {
                Thread.Sleep(4000);
                tick++;
                try { VrPoll(tick % 5 == 1); }
                catch (Exception e) { Console.WriteLine("VR durum okunamadı: " + e.Message); }
            }
        }

        static void VrPoll(bool reconnect)
        {
            List<VrDevice> devs;
            lock (Sync) devs = Db.Vr.Devices.ToList();
            if (devs.Count == 0 || VrTool("adb.exe") == null) return;
            var online = AdbDevices();
            // Çevrimdışı gözlüklere 20 sn'de bir yeniden bağlanılır (uykudan uyanınca kendiliğinden yeşile döner).
            if (reconnect)
            {
                var offline = devs.Where(d => { string s; return !online.TryGetValue(SerialOf(d), out s) || s != "device"; }).ToList();
                if (offline.Count > 0)
                {
                    Task.WaitAll(offline.Select(d => Task.Run(() => { try { Adb(null, 5000, "connect", SerialOf(d)); } catch { } })).ToArray(), 8000);
                    online = AdbDevices();
                }
            }
            Task.WaitAll(devs.Select(d => Task.Run(() => VrReadOne(d, online))).ToArray(), 15000);
        }

        static void VrReadOne(VrDevice d, Dictionary<string, string> online)
        {
            string s = SerialOf(d), state;
            var st = new VrStatus { Online = online.TryGetValue(s, out state) && state == "device" };
            VrStatus old;
            lock (VrLock) VrCache.TryGetValue(d.Id, out old);
            if (st.Online)
            {
                try
                {
                    string bat = Adb(s, 6000, "shell", "dumpsys", "battery");
                    var m = Regex.Match(bat, @"level:\s*(\d+)");
                    if (m.Success) st.Battery = int.Parse(m.Groups[1].Value);
                    st.Charging = Regex.IsMatch(bat, @"(AC|USB|Wireless) powered:\s*true");
                    st.App = Foreground(s);
                    st.Model = old != null && old.Model != null ? old.Model : Adb(s, 6000, "shell", "getprop", "ro.product.model").Trim();
                    long last;
                    bool have;
                    lock (VrLock) VrGamesAt.TryGetValue(d.Id, out last);
                    lock (Sync) have = Db.Vr.Installed.ContainsKey(d.Id);
                    if (!have || Now() - last > 10 * 60000) VrFetchGames(d);
                }
                catch (Exception e) { Console.WriteLine("VR " + d.Name + ": " + e.Message); }
            }
            else if (old != null) st.Model = old.Model;
            lock (VrLock) VrCache[d.Id] = st;
        }

        // Kasa durumuna (her saniye) eklenen hafif özet; adb çağrısı yapmaz.
        static object VrSummary()
        {
            var apps = Db.Vr.Apps;
            lock (VrLock)
            {
                return Db.Vr.Devices.Select(d =>
                {
                    VrStatus s;
                    VrCache.TryGetValue(d.Id, out s);
                    string app = s != null ? s.App : null;
                    return new Dictionary<string, object>
                    {
                        { "id", d.Id }, { "name", d.Name }, { "ip", d.Ip }, { "stationId", d.StationId ?? "" },
                        { "known", s != null }, { "online", s != null && s.Online },
                        { "battery", s != null ? s.Battery : -1 }, { "charging", s != null && s.Charging },
                        { "app", app ?? "" }, { "appName", IsProtected(app) ? "" : VrGameName(app) },
                        { "model", s != null ? s.Model ?? "" : "" },
                    };
                }).ToList();
            }
        }

        // ---------- Komutlar ----------

        static List<VrDevice> VrPick(Dictionary<string, object> b)
        {
            var ids = new HashSet<string>(List(b, "ids").Select(x => Convert.ToString(x)));
            string one = S(b, "id");
            if (!string.IsNullOrEmpty(one)) ids.Add(one);
            List<VrDevice> devs;
            lock (Sync) devs = Db.Vr.Devices.Where(d => ids.Contains(d.Id)).ToList();
            if (devs.Count == 0) throw new UserError("Gözlük seçin.");
            return devs;
        }

        static string Pkg(Dictionary<string, object> b)
        {
            string pkg = (S(b, "package") ?? "").Trim();
            if (!RxPkg.IsMatch(pkg)) throw new UserError("Geçersiz uygulama paketi.");
            return pkg;
        }

        // Her gözlükte paralel çalıştırır; sonuç: [{name, ok, msg}].
        static object VrRun(List<VrDevice> devs, Func<string, string> fn)
        {
            AdbExe();
            var tasks = devs.Select(d => Task.Run(() =>
            {
                try
                {
                    string msg = fn(SerialOf(d)) ?? "";
                    bool ok = !Regex.IsMatch(msg, @"(?i)error|failed|not found|unable|offline|zaman aşımı|bağlanılamadı|yüklü değil|cannot");
                    return new Dictionary<string, object> { { "name", d.Name }, { "ok", ok }, { "msg", msg.Length > 200 ? msg.Substring(msg.Length - 200) : msg } };
                }
                catch (Exception e)
                {
                    return new Dictionary<string, object> { { "name", d.Name }, { "ok", false }, { "msg", e.Message } };
                }
            })).ToArray();
            Task.WaitAll(tasks, 120000);
            return new Dictionary<string, object> { { "results", tasks.Where(t => t.IsCompleted).Select(t => t.Result).ToList() } };
        }

        static string VrLaunch(string serial, string pkg)
        {
            string o = Adb(serial, 15000, "shell", "monkey", "-p", pkg, "-c", "android.intent.category.LAUNCHER", "1");
            return o.Contains("No activities found") ? "Uygulama gözlükte yüklü değil." : "";
        }

        // Açık oyunu kapatıp ana ekrana alır (Meta/sistem uygulamalarına dokunmaz).
        static string VrStopCurrent(string serial)
        {
            string fg = Foreground(serial);
            if (!IsProtected(fg)) Adb(serial, 10000, "shell", "am", "force-stop", fg);
            return Adb(serial, 8000, "shell", "input", "keyevent", "3");
        }

        // İstasyon oturumu kapandı: bağlı gözlükte oyun kapatılır (ayar açıksa).
        static void VrSessionEnd(Station st)
        {
            List<VrDevice> devs;
            lock (Sync)
            {
                if (Db.Vr == null || !Db.Vr.HomeOnClose) return;
                devs = Db.Vr.Devices.Where(d => d.StationId == st.Id).ToList();
            }
            if (devs.Count == 0 || VrTool("adb.exe") == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                foreach (var d in devs)
                {
                    try
                    {
                        VrStatus s;
                        lock (VrLock) VrCache.TryGetValue(d.Id, out s);
                        if (s != null && !s.Online) throw new Exception("gözlük çevrimdışı");
                        string o = VrStopCurrent(SerialOf(d));
                        if (Regex.IsMatch(o, @"(?i)error|not found|offline|zaman aşımı")) throw new Exception(o.Length > 80 ? o.Substring(0, 80) : o);
                        Log(string.Format("{0}: {1} gözlüğünde oyun kapatıldı", st.Name, d.Name));
                    }
                    catch (Exception e) { Log(string.Format("{0}: {1} gözlüğünde oyun kapatılamadı ({2})", st.Name, d.Name, e.Message)); }
                }
            });
        }

        // USB ile takılı gözlüğü kablosuza alır ve listeye ekler (zaten varsa IP'sini günceller).
        static object VrUsb(string name)
        {
            var devices = AdbDevices();
            var usb = devices.Where(x => !x.Key.Contains(":") && !x.Key.StartsWith("emulator") && !x.Key.Contains("._adb-tls")).ToList();
            if (usb.Any(x => x.Value == "unauthorized") && !usb.Any(x => x.Value == "device"))
                throw new UserError("Gözlük izin bekliyor: gözlüğü takıp ekrandaki 'USB hata ayıklamaya izin ver' penceresinde 'Her zaman izin ver'i onaylayın, sonra tekrar basın.");
            var ready = usb.Where(x => x.Value == "device").Select(x => x.Key).ToList();
            if (ready.Count == 0) throw new UserError("USB ile bağlı gözlük bulunamadı. Kabloyu takın; gözlükte Geliştirici Modu açık olmalı.");
            if (ready.Count > 1) throw new UserError("Aynı anda birden fazla gözlük takılı. Tek tek takıp basın.");
            string usbSerial = ready[0];
            if (!RxSerial.IsMatch(usbSerial)) throw new UserError("Gözlük seri numarası okunamadı.");
            string addr = Adb(usbSerial, 8000, "shell", "ip", "-f", "inet", "addr", "show", "wlan0");
            var m = Regex.Match(addr, @"inet (\d{1,3}(\.\d{1,3}){3})");
            if (!m.Success) throw new UserError("Gözlük Wi-Fi'ye bağlı değil. Gözlükte Wi-Fi'yi açıp kasa ile aynı ağa bağlayın.");
            string ip = m.Groups[1].Value;
            string serialNo = Adb(usbSerial, 6000, "shell", "getprop", "ro.serialno").Trim();
            Adb(usbSerial, 10000, "tcpip", "5555");
            Thread.Sleep(2500);
            string result = "";
            for (int i = 0; i < 3; i++)
            {
                result = Adb(null, 8000, "connect", ip + ":5555");
                if (result.Contains("connected") && !result.ToLowerInvariant().Contains("fail")) break;
                Thread.Sleep(1500);
            }
            VrDevice dev;
            bool added = false;
            lock (Sync)
            {
                dev = Db.Vr.Devices.FirstOrDefault(d => !string.IsNullOrEmpty(serialNo) && d.Serial == serialNo)
                    ?? Db.Vr.Devices.FirstOrDefault(d => d.Ip == ip || d.Ip == ip + ":5555");
                if (dev == null)
                {
                    added = true;
                    string n = (name ?? "").Trim();
                    if (n == "") { int k = Db.Vr.Devices.Count + 1; while (Db.Vr.Devices.Any(d => d.Name == "VR-" + k.ToString("00"))) k++; n = "VR-" + k.ToString("00"); }
                    dev = new VrDevice { Id = NewId(), Name = n.Length > 40 ? n.Substring(0, 40) : n };
                    Db.Vr.Devices.Add(dev);
                }
                dev.Ip = ip;
                if (!string.IsNullOrEmpty(serialNo) && RxSerial.IsMatch(serialNo)) dev.Serial = serialNo;
                VrAutoLink();
                Save();
            }
            Log(string.Format("VR: {0} kablosuza alındı ({1})", dev.Name, ip));
            bool ok = result.Contains("connected");
            return new Dictionary<string, object>
            {
                { "message", string.Format("{0} {1}: {2}. {3}", dev.Name, added ? "eklendi" : "güncellendi", ip,
                    ok ? "Kabloyu çıkarabilirsiniz." : "Kablosuz bağlantı henüz kurulamadı, birkaç saniye sonra 'Bağlan'a basın.") },
            };
        }

        // ---------- Oyun listesi (gözlüklerden kendiliğinden) ----------

        static readonly Dictionary<string, long> VrGamesAt = new Dictionary<string, long>();

        // Bilinen oyunların okunur adları; listede olmayanların adı paket adından üretilir (kasada değiştirilebilir).
        static readonly Dictionary<string, string> VrKnownGames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "com.beatgames.beatsaber", "Beat Saber" }, { "com.cloudheadgames.pistolwhip", "Pistol Whip" },
            { "com.AnotherAxiom.GorillaTag", "Gorilla Tag" }, { "com.AgainstGravity.RecRoom", "Rec Room" },
            { "com.vrchat.oculus.quest", "VRChat" }, { "com.owlchemylabs.jobsimulator", "Job Simulator" },
            { "com.owlchemylabs.vacationsimulator", "Vacation Simulator" }, { "com.SuperhotTeam.SuperhotVR", "SUPERHOT VR" },
            { "com.FitXR.FitXR", "FitXR" }, { "com.ThreeLeaf.Supernatural", "Supernatural" },
            { "com.oculus.vrshell", "Ana ekran" },
        };

        // Oyun olmayan yardımcı uygulamalar listede gösterilmez.
        static readonly Regex VrNotGame = new Regex(@"(?i)scrcpy|adb.?auto|autoenable|auto_enable|sidequest|webview|\.tts\b|keyboard|launcher|^com\.android\.|^com\.google\.android\.|^com\.oculus\.|^com\.meta\.|^com\.facebook\.|^android");

        static string VrPretty(string pkg)
        {
            var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "com", "net", "org", "io", "tv", "app", "apps", "game", "games", "quest", "quest2", "quest3", "oculus", "android", "vr", "main", "release", "prod", "client", "mobile", "unity", "standalone", "meta" };
            var parts = pkg.Split('.');
            string seg = parts.Reverse().FirstOrDefault(p => !generic.Contains(p) && p.Length > 1) ?? parts.Last();
            seg = Regex.Replace(Regex.Replace(seg, @"([a-z])([A-Z])", "$1 $2"), @"([A-Za-z])(\d)", "$1 $2").Replace('_', ' ').Replace('-', ' ');
            seg = Regex.Replace(seg, @"(?i)\s*vr$", " VR").Trim();
            return string.Join(" ", seg.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Length > 1 && w.ToUpperInvariant() == w ? w : char.ToUpperInvariant(w[0]) + w.Substring(1)));
        }

        // Kasada verilen ad > bilinen ad > paket adından üretilen ad. Sync kilidi içinde çağrılır.
        static string VrGameName(string pkg)
        {
            var custom = Db.Vr.Apps.FirstOrDefault(a => a.Package == pkg);
            if (custom != null) return custom.Name;
            string known;
            return VrKnownGames.TryGetValue(pkg, out known) ? known : VrPretty(pkg);
        }

        static void VrFetchGames(VrDevice d)
        {
            int code;
            string o = Adb(SerialOf(d), 20000, out code, "shell", "pm", "list", "packages", "-3");
            lock (VrLock) VrGamesAt[d.Id] = Now();
            if (code != 0 || !o.Contains("package:")) return;
            var pk = o.Split('\n').Where(l => l.StartsWith("package:")).Select(l => l.Substring(8).Trim()).Where(p => RxPkg.IsMatch(p)).OrderBy(p => p).ToList();
            lock (Sync)
            {
                List<string> old;
                if (Db.Vr.Installed.TryGetValue(d.Id, out old) && old.SequenceEqual(pk)) return;
                Db.Vr.Installed[d.Id] = pk;
                Save();
            }
        }

        // Tüm gözlüklerdeki oyunlar: [{package, name, devices:[id], hidden}]. Sync kilidi içinde çağrılır.
        static List<Dictionary<string, object>> VrGames()
        {
            var ids = new HashSet<string>(Db.Vr.Devices.Select(d => d.Id));
            var map = new Dictionary<string, List<string>>();
            foreach (var kv in Db.Vr.Installed.Where(k => ids.Contains(k.Key)))
                foreach (var p in kv.Value.Where(p => !VrNotGame.IsMatch(p)))
                {
                    List<string> list;
                    if (!map.TryGetValue(p, out list)) map[p] = list = new List<string>();
                    list.Add(kv.Key);
                }
            return map.Select(kv => new Dictionary<string, object>
                {
                    { "package", kv.Key }, { "name", VrGameName(kv.Key) }, { "devices", kv.Value },
                    { "hidden", Db.Vr.Hidden.Contains(kv.Key) }, { "renamed", Db.Vr.Apps.Any(a => a.Package == kv.Key) },
                })
                .OrderBy(g => (string)g["name"], StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true)).ToList();
        }

        // İstasyonu olmayan gözlükleri VR istasyonlarına numarasına göre bağlar (VR-01 → VR-1); tek gözlük ve tek boş
        // VR istasyonu kaldıysa onları eşler. Sync kilidi içinde çağrılır. Bağlanan gözlük sayısını döndürür.
        static int VrAutoLink()
        {
            Func<string, int> num = delegate(string s) { var m = Regex.Match(s ?? "", @"(\d+)\D*$"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; };
            var vrTypes = Db.Settings.StationTypes.Where(t => Regex.IsMatch((t.Key ?? "") + " " + (t.Name ?? "") + " " + (t.Category ?? ""), "(?i)vr")).Select(t => t.Key).ToList();
            Func<List<Station>> freeStations = () => Db.Stations.Where(s => vrTypes.Contains(s.Type) && !Db.Vr.Devices.Any(d => d.StationId == s.Id)).ToList();
            int linked = 0;
            foreach (var d in Db.Vr.Devices.Where(x => string.IsNullOrEmpty(x.StationId)).ToList())
            {
                int n = num(d.Name);
                var match = n < 0 ? null : freeStations().Where(s => num(s.Name) == n).ToList();
                if (match != null && match.Count == 1) { d.StationId = match[0].Id; linked++; }
            }
            var restDevs = Db.Vr.Devices.Where(x => string.IsNullOrEmpty(x.StationId)).ToList();
            var restSts = freeStations();
            if (restDevs.Count == 1 && restSts.Count == 1) { restDevs[0].StationId = restSts[0].Id; linked++; }
            return linked;
        }

        // VR Sınıf Paneli'nin config.json'undaki gözlükleri ve favori oyunları alır (erişim anahtarı okunmaz).
        // Klasör verilmezse bilinen yerler aranır; aynı IP'deki gözlük yeniden eklenmez, adı güncellenmez.
        static object VrImport(string folder)
        {
            var candidates = new List<string>();
            folder = (folder ?? "").Trim().Trim('"');
            if (folder != "")
            {
                if (folder.EndsWith("config.json", StringComparison.OrdinalIgnoreCase)) folder = Path.GetDirectoryName(folder);
                candidates.Add(folder);
            }
            else
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string custom;
                lock (Sync) custom = Db.Vr.ToolsDir;
                if (!string.IsNullOrWhiteSpace(custom)) { try { candidates.Add(Path.GetDirectoryName(custom.Trim().TrimEnd('\\', '/'))); } catch { } }
                foreach (var baseDir in new[] { Path.Combine(home, "OneDrive", "Documents"), Path.Combine(home, "OneDrive", "Belgeler"), docs, home, Path.Combine(home, "Desktop"), Path.Combine(home, "OneDrive", "Desktop"), Path.GetDirectoryName(AppRoot), "C:\\" })
                {
                    if (string.IsNullOrEmpty(baseDir)) continue;
                    foreach (var sub in new[] { "projeler\\Vr-Gozluk", "Vr-Gozluk", "VR-Gozluk", "VR Gözlük", "VR", "VRPanel" })
                        candidates.Add(Path.Combine(baseDir, sub));
                }
            }
            string file = candidates.Where(c => !string.IsNullOrEmpty(c)).Select(c => Path.Combine(c, "config.json"))
                .FirstOrDefault(f => File.Exists(f) && File.Exists(Path.Combine(Path.GetDirectoryName(f), "panel.py")) || File.Exists(f) && File.Exists(Path.Combine(Path.GetDirectoryName(f), "VRPanel.exe")));
            if (file == null)
                throw new UserError(folder != "" ? "Bu klasörde VR panelinin config.json dosyası yok: " + folder
                    : "VR paneli klasörü bulunamadı. VR paneli klasörünün yolunu yazın (ör. C:\\Users\\...\\Vr-Gozluk).");
            Dictionary<string, object> cfg;
            try { cfg = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8)); }
            catch (Exception) { throw new UserError("config.json okunamadı: " + file); }
            int added = 0, apps = 0, skipped = 0;
            string dir = Path.GetDirectoryName(file);
            lock (Sync)
            {
                foreach (var o in List(cfg, "devices").OfType<Dictionary<string, object>>())
                {
                    string name = (S(o, "name") ?? "").Trim(), ip = (S(o, "ip") ?? "").Trim();
                    if (name == "" || name.Length > 40 || !RxIp.IsMatch(ip)) { skipped++; continue; }
                    string bare = ip.EndsWith(":5555") ? ip.Substring(0, ip.Length - 5) : ip;
                    if (Db.Vr.Devices.Any(d => d.Ip == ip || d.Ip == bare || d.Ip == bare + ":5555")) { skipped++; continue; }
                    Db.Vr.Devices.Add(new VrDevice { Id = NewId(), Name = name, Ip = bare });
                    added++;
                }
                foreach (var o in List(cfg, "favorites").OfType<Dictionary<string, object>>())
                {
                    string name = (S(o, "name") ?? "").Trim(), pkg = (S(o, "package") ?? "").Trim();
                    if (name == "" || name.Length > 40 || !RxPkg.IsMatch(pkg) || Db.Vr.Apps.Any(a => a.Package == pkg)) continue;
                    Db.Vr.Apps.Add(new VrApp { Name = name, Package = pkg });
                    apps++;
                }
                int linked = VrAutoLink();
                // adb henüz bulunamıyorsa panelin scrcpy klasörü kullanılır.
                string tools = Path.Combine(dir, "scrcpy");
                bool toolsSet = false;
                if (VrTool("adb.exe") == null && File.Exists(Path.Combine(tools, "adb.exe"))) { Db.Vr.ToolsDir = tools; toolsSet = true; }
                Save();
                Log(string.Format("VR panelinden alındı: {0} gözlük, {1} oyun ({2})", added, apps, dir));
                return new Dictionary<string, object>
                {
                    { "message", string.Format("{0} gözlük, {1} oyun eklendi{2}{3}.", added, apps,
                        skipped > 0 ? string.Format(", {0} gözlük zaten listede", skipped) : "",
                        (toolsSet ? "; adb klasörü olarak panelin scrcpy klasörü seçildi" : "") + (linked > 0 ? string.Format("; {0} gözlük istasyonuna bağlandı", linked) : "")) },
                };
            }
        }

        // /vr-screen?id=...&w=640 : gözlüğün ekran görüntüsü. w verilirse küçültülüp JPEG gönderilir (izleme ekranı için hızlı).
        static void ServeVrScreen(HttpListenerContext ctx)
        {
            var resp = ctx.Response;
            VrDevice d;
            string id = ctx.Request.QueryString["id"] ?? "";
            int w;
            int.TryParse(ctx.Request.QueryString["w"] ?? "0", out w);
            lock (Sync) d = Db.Vr.Devices.FirstOrDefault(x => x.Id == id);
            byte[] png = null;
            if (d != null && VrTool("adb.exe") != null)
            {
                int code;
                string err;
                png = RunTool(AdbExe(), new[] { "-s", SerialOf(d), "exec-out", "screencap", "-p" }, 10000, out code, out err);
            }
            if (png == null || png.Length < 8 || png[0] != 0x89 || png[1] != 0x50)
            {
                resp.StatusCode = 502;
                resp.Close();
                return;
            }
            byte[] body = png;
            string type = "image/png";
            if (w >= 160 && w <= 1920)
            {
                try
                {
                    using (var src = new System.Drawing.Bitmap(new MemoryStream(png)))
                    {
                        int h = Math.Max(1, src.Height * w / src.Width);
                        using (var dst = new System.Drawing.Bitmap(w, h))
                        {
                            using (var g = System.Drawing.Graphics.FromImage(dst))
                            {
                                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                                g.DrawImage(src, 0, 0, w, h);
                            }
                            var ms = new MemoryStream();
                            dst.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                            body = ms.ToArray();
                            type = "image/jpeg";
                        }
                    }
                }
                catch (Exception) { body = png; type = "image/png"; }
            }
            resp.ContentType = type;
            resp.Headers["Cache-Control"] = "no-store";
            resp.ContentLength64 = body.Length;
            resp.OutputStream.Write(body, 0, body.Length);
            resp.OutputStream.Close();
        }

        // /vr-live?id=... (WebSocket): gözlüğün kaydedicisinden (screenrecord) H.264 görüntü akışı; tarayıcı WebCodecs ile çözer.
        // screenrecord en fazla 3 dk sürer; bağlantı açık kaldıkça yeniden başlatılır. Önce küçük boyut, olmazsa varsayılan denenir.
        static void VrLive(HttpListenerContext ctx)
        {
            if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 400; ctx.Response.Close(); return; }
            VrDevice d;
            string id = ctx.Request.QueryString["id"] ?? "";
            lock (Sync) d = Db.Vr.Devices.FirstOrDefault(x => x.Id == id);
            string adb = VrTool("adb.exe");
            var ws = ctx.AcceptWebSocketAsync(null).Result.WebSocket;
            if (d == null || adb == null)
            {
                try { ws.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.EndpointUnavailable, d == null ? "gozluk yok" : "adb yok", CancellationToken.None).Wait(2000); } catch { }
                return;
            }
            string serial = SerialOf(d);
            var closed = new ManualResetEvent(false);
            Task.Run(async () =>
            {
                var buf = new byte[1024];
                try
                {
                    while (ws.State == System.Net.WebSockets.WebSocketState.Open)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                        if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) break;
                    }
                }
                catch { }
                closed.Set();
            });
            var sizes = new[] { "1376x720", "" };
            int sizeIx = 0, fails = 0;
            var sendLock = new object();
            while (!closed.WaitOne(0) && ws.State == System.Net.WebSockets.WebSocketState.Open && fails < 4)
            {
                var args = new List<string> { "-s", serial, "exec-out", "screenrecord", "--output-format=h264", "--bit-rate", "3000000" };
                if (sizes[sizeIx] != "") { args.Add("--size"); args.Add(sizes[sizeIx]); }
                args.Add("-");
                var psi = new ProcessStartInfo(adb, string.Join(" ", args.Select(Quote)))
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                };
                long sent = 0;
                Process p = null;
                try
                {
                    p = Process.Start(psi);
                    p.StandardError.ReadToEndAsync();
                    var stream = p.StandardOutput.BaseStream;
                    var buffer = new byte[65536];
                    var proc = p;
                    // Bağlantı kapanınca okuma beklemede kalmasın diye süreç kapatılır.
                    ThreadPool.RegisterWaitForSingleObject(closed, delegate { try { if (!proc.HasExited) proc.Kill(); } catch { } }, null, -1, true);
                    int n;
                    while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        lock (sendLock) ws.SendAsync(new ArraySegment<byte>(buffer, 0, n), System.Net.WebSockets.WebSocketMessageType.Binary, true, CancellationToken.None).Wait();
                        sent += n;
                    }
                }
                catch (Exception) { }
                finally { try { if (p != null && !p.HasExited) p.Kill(); } catch { } }
                if (sent == 0)
                {
                    fails++;
                    if (sizeIx < sizes.Length - 1) sizeIx++;
                    Thread.Sleep(1000);
                }
                else fails = 0;
            }
            try { ws.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, fails >= 4 ? "goruntu alinamadi" : "", CancellationToken.None).Wait(2000); } catch { }
        }

        static object VrApi(string route, Dictionary<string, object> b)
        {
            switch (route)
            {
                case "vr/state":
                    lock (Sync)
                        return new Dictionary<string, object>
                        {
                            { "devices", VrSummary() }, { "apps", Db.Vr.Apps }, { "games", VrGames() }, { "toolsDir", Db.Vr.ToolsDir ?? "" },
                            { "homeOnClose", Db.Vr.HomeOnClose }, { "oneEye", Db.Vr.OneEye },
                            { "adb", VrTool("adb.exe") ?? "" }, { "scrcpy", VrTool("scrcpy.exe") ?? "" },
                        };
                case "vr/settings":
                    {
                        string dir = (S(b, "toolsDir") ?? "").Trim().Trim('"');
                        if (dir != "" && !File.Exists(Path.Combine(dir, "adb.exe"))) throw new UserError("Bu klasörde adb.exe yok: " + dir);
                        lock (Sync)
                        {
                            Db.Vr.ToolsDir = dir;
                            Db.Vr.HomeOnClose = S(b, "homeOnClose") == "True";
                            Db.Vr.OneEye = S(b, "oneEye") == "True";
                            Save();
                        }
                        Log("VR ayarları kaydedildi");
                        return null;
                    }
                case "vr/device/save":
                    {
                        string name = (S(b, "name") ?? "").Trim(), ip = (S(b, "ip") ?? "").Trim(), id = S(b, "id"), stationId = S(b, "stationId") ?? "";
                        if (name == "" || name.Length > 40) throw new UserError("Gözlük adı girin.");
                        if (!RxIp.IsMatch(ip)) throw new UserError("Geçerli bir IP girin (ör. 192.168.1.125).");
                        lock (Sync)
                        {
                            if (stationId != "" && !Db.Stations.Any(s => s.Id == stationId)) throw new UserError("İstasyon bulunamadı.");
                            var d = string.IsNullOrEmpty(id) ? null : Db.Vr.Devices.FirstOrDefault(x => x.Id == id);
                            if (d == null) { d = new VrDevice { Id = NewId() }; Db.Vr.Devices.Add(d); }
                            d.Name = name; d.Ip = ip; d.StationId = stationId;
                            Save();
                        }
                        return null;
                    }
                case "vr/device/remove":
                    lock (Sync) { Db.Vr.Devices.RemoveAll(d => d.Id == S(b, "id")); Save(); }
                    return null;
                case "vr/app/save":
                    {
                        string name = (S(b, "name") ?? "").Trim(), pkg = Pkg(b);
                        if (name == "" || name.Length > 40) throw new UserError("Oyun adı girin.");
                        lock (Sync)
                        {
                            var a = Db.Vr.Apps.FirstOrDefault(x => x.Package == pkg);
                            if (a == null) Db.Vr.Apps.Add(new VrApp { Name = name, Package = pkg }); else a.Name = name;
                            Save();
                        }
                        return null;
                    }
                case "vr/app/remove":
                    lock (Sync) { Db.Vr.Apps.RemoveAll(a => a.Package == S(b, "package")); Save(); }
                    return null;
                case "vr/apps":
                    {
                        var d = VrPick(b)[0];
                        string o = Adb(SerialOf(d), 20000, "shell", "pm", "list", "packages", "-3");
                        var pk = o.Split('\n').Where(l => l.StartsWith("package:")).Select(l => l.Substring(8).Trim()).Where(p => RxPkg.IsMatch(p)).OrderBy(p => p).ToList();
                        if (pk.Count == 0 && o.Contains("error")) throw new UserError(d.Name + " çevrimdışı.");
                        return new Dictionary<string, object> { { "packages", pk } };
                    }
                case "vr/launch":
                    {
                        string pkg = Pkg(b);
                        return VrRun(VrPick(b), s => VrLaunch(s, pkg));
                    }
                case "vr/stop":
                    return VrRun(VrPick(b), VrStopCurrent);
                case "vr/key":
                    {
                        string key;
                        if (!VrKeys.TryGetValue(S(b, "key") ?? "", out key)) throw new UserError("Geçersiz tuş.");
                        return VrRun(VrPick(b), s => Adb(s, 8000, "shell", "input", "keyevent", key));
                    }
                case "vr/awake":
                    {
                        string action = S(b, "on") == "True" ? "prox_close" : "automation_disable";
                        return VrRun(VrPick(b), s => { Adb(s, 8000, "shell", "am", "broadcast", "-a", "com.oculus.vrpowermanager." + action); return ""; });
                    }
                case "vr/reboot":
                    return VrRun(VrPick(b), s => { Adb(s, 8000, "reboot"); return ""; });
                case "vr/connect":
                    return VrRun(VrPick(b), s =>
                    {
                        int code;
                        string o = Adb(null, 8000, out code, "connect", s);
                        if (code == 124) return "bağlanılamadı (gözlük kapalı, uykuda ya da aynı ağda değil)";
                        return o.Contains("connected") && !o.ToLowerInvariant().Contains("fail") ? "" : o;
                    });
                case "vr/tap":
                    {
                        var d = VrPick(b)[0];
                        int x = I(b, "x", -1), y = I(b, "y", -1);
                        if (x < 0 || y < 0 || x > 10000 || y > 10000) throw new UserError("Geçersiz nokta.");
                        Adb(SerialOf(d), 8000, "shell", "input", "tap", x.ToString(), y.ToString());
                        return null;
                    }
                case "vr/usb":
                    return VrUsb(S(b, "name"));
                case "vr/games/refresh":
                    {
                        List<VrDevice> devs;
                        lock (Sync) devs = Db.Vr.Devices.ToList();
                        var want = new HashSet<string>(List(b, "ids").Select(x => Convert.ToString(x)));
                        if (want.Count > 0) devs = devs.Where(d => want.Contains(d.Id)).ToList();
                        AdbExe();
                        var online = AdbDevices();
                        devs = devs.Where(d => { string s; return online.TryGetValue(SerialOf(d), out s) && s == "device"; }).ToList();
                        if (devs.Count == 0) throw new UserError("Çevrimiçi gözlük yok; gözlüğü açıp tekrar deneyin.");
                        Task.WaitAll(devs.Select(d => Task.Run(() => VrFetchGames(d))).ToArray(), 30000);
                        lock (Sync) return new Dictionary<string, object> { { "games", VrGames() } };
                    }
                case "vr/game/hide":
                    {
                        string pkg = Pkg(b);
                        lock (Sync)
                        {
                            Db.Vr.Hidden.Remove(pkg);
                            if (S(b, "hidden") == "True") Db.Vr.Hidden.Add(pkg);
                            Save();
                        }
                        return null;
                    }
                case "vr/import":
                    return VrImport(S(b, "folder"));
            }
            throw new UserError("Bilinmeyen VR komutu.");
        }
    }
}
