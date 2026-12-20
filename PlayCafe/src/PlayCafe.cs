// PlayCafe - PlayStation ve simülatör kafe kasa sunucusu.
// .NET Framework 4.x üzerinde ek kurulum gerektirmeden çalışır (C# 5 sözdizimi).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Net.WebSockets;
using System.Threading.Tasks;

namespace PlayCafe
{
    // ---------- Veri modeli ----------

    public class RateOption
    {
        public string Name { get; set; }
        public decimal Hourly { get; set; }
        // Kademeli fiyat (ör. 30 dk 200 TL, 60 dk 250 TL). Doluysa saatlik ücret yerine kullanılır;
        // süre son kademeyi aşınca tablo tekrar eder (90 dk = 250 + 200).
        public List<PriceStep> Steps { get; set; }
        public RateOption() { Steps = new List<PriceStep>(); }
    }

    public class PriceStep
    {
        public int UpTo { get; set; }
        public decimal Price { get; set; }
    }

    public class StationType
    {
        public string Key { get; set; }
        public string Name { get; set; }
        // İstasyonlar ekranındaki sekme. Aynı kategorideki bölümler tek sekmede görünür (ör. PlayStation + VIP PlayStation).
        public string Category { get; set; }
        // 0 ise genel ayardaki minimum süre kullanılır.
        public int MinimumMinutes { get; set; }
        public List<RateOption> Rates { get; set; }
        public StationType() { Rates = new List<RateOption>(); }
    }

    public class IcafeSettings
    {
        public bool Enabled { get; set; }
        public string CafeId { get; set; }
        public string ApiKey { get; set; }
        public bool SendOrders { get; set; }
        // iCafe PC'lerinin oturumunu (ekran açma/kilitleme, kapatma) bu uygulama yönetir.
        public bool ControlPcs { get; set; }
        // iCafe'de açılan sonradan ödemeli oturumun üst sınırı; asıl süreyi bu uygulama takip eder.
        public int SessionHours { get; set; }
        // Uzaktan bağlantı programı; {ip} ve {name} yerine PC'nin IP'si ve adı yazılır.
        // Örnek: "C:\Program Files\TightVNC\tvnviewer.exe" {ip}
        public string RemoteCommand { get; set; }
        // Yalnızca test için değiştirilir.
        public string ApiBase { get; set; }
        // PC'lerdeki VNC sunucusunun portu (TightVNC Server varsayılanı 5900).
        public int VncPort { get; set; }
        // Uzaktan bağlantı için iCafe panel girişi. Parola burada değil, data\panel.key içinde şifreli durur.
        public string PanelLicense { get; set; }
        public string PanelUser { get; set; }
        public IcafeSettings() { ControlPcs = true; SessionHours = 12; ApiBase = "https://api.icafecloud.com"; VncPort = 5900; }
    }

    public class OdealSettings
    {
        // "manual": tutar ekranda gösterilir, kasiyer POS'tan çekip onaylar.
        // "api":    sepet Ödeal'e gönderilir (Ödeal entegrasyon anahtarları gerekir).
        public string Mode { get; set; }
        public string Environment { get; set; }
        public string MerchantKey { get; set; }
        public string SecretKey { get; set; }
        public string ExternalDeviceKey { get; set; }
        public OdealSettings() { Mode = "manual"; Environment = "stage"; }
    }

    public class Settings
    {
        public string CafeName { get; set; }
        public int Port { get; set; }
        public int RoundMinutes { get; set; }
        public int MinimumMinutes { get; set; }
        public int WarnMinutes { get; set; }
        // İş günü bu saatte başlar: gece 00:00 ile bu saat arasındaki satışlar önceki günün hesabına yazılır.
        public int DayStartHour { get; set; }
        public decimal PriceRounding { get; set; }
        // Kademeli fiyatta sınırı bu kadar dakika aşan oturum bir alt kademeden ücretlendirilir.
        public int StepTolerance { get; set; }
        public int SeedVersion { get; set; }
        // Sabit giderlerin en son otomatik eklendiği ay (yyyy-MM). Her ay bir kez çalışır; silinen gider geri gelmez.
        public string RecurringAutoMonth { get; set; }
        // Hızlı satış ekranındaki ürün kategorilerinin sırası (listede olmayanlar alfabetik olarak sona eklenir).
        public List<string> ProductCategoryOrder { get; set; }
        // Alt kategorilerin sırası (kategori içinde; listede olmayanlar alfabetik olarak sona).
        public List<string> ProductSubcategoryOrder { get; set; }
        public List<StationType> StationTypes { get; set; }
        public IcafeSettings Icafe { get; set; }
        public OdealSettings Odeal { get; set; }
        // Samsung TV ekranı: misafir Wi-Fi ve Level Up Club QR'ları (Tv.cs).
        public TvSettings Tv { get; set; }

        public Settings()
        {
            CafeName = "PlayCafe";
            Port = 8080;
            RoundMinutes = 1;
            MinimumMinutes = 15;
            WarnMinutes = 5;
            DayStartHour = 6;
            ProductCategoryOrder = new List<string> { "Yiyecek", "İçecek", "Oyuncak" };
            PriceRounding = 1;
            StepTolerance = 5;
            StationTypes = new List<StationType>();
            Icafe = new IcafeSettings();
            Odeal = new OdealSettings();
            Tv = new TvSettings();
        }
    }

    public class Plug
    {
        // none | shelly | shelly2 | tasmota | url | samsung (Samsung TV IP kumandası, Tv.cs)
        public string Type { get; set; }
        public string Host { get; set; }
        // samsung: oyun başlayınca seçilecek giriş (HDMI1..HDMI4; boşsa giriş değiştirilmez) ve Wake-on-LAN için MAC.
        public string Hdmi { get; set; }
        public string Mac { get; set; }
        public string OnUrl { get; set; }
        public string OffUrl { get; set; }
        public Plug() { Type = "none"; }
    }

    public class Segment
    {
        public string Station { get; set; }
        public string RateName { get; set; }
        public decimal Hourly { get; set; }
        public List<PriceStep> Steps { get; set; }
        public long Start { get; set; }
        public long End { get; set; }
    }

    public class LineItem
    {
        public string ProductId { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
        public decimal Cost { get; set; }
        public int Qty { get; set; }
        public string IcafeProductId { get; set; }
        // Serbest tutar satırı (ör. önceki günden kalan eksik ödeme); ürüne bağlı değildir, stoktan düşmez.
        public bool Custom { get; set; }
    }

    public class Session
    {
        public string Id { get; set; }
        public long StartedAt { get; set; }
        public string Mode { get; set; }
        public int LimitMinutes { get; set; }
        public string RateName { get; set; }
        public decimal Hourly { get; set; }
        public List<PriceStep> Steps { get; set; }
        public List<Segment> Segments { get; set; }
        public List<LineItem> Items { get; set; }
        public bool Expired { get; set; }
        // Bölümün minimum ücretlendirme süresi (0 = genel ayar).
        public int MinimumMinutes { get; set; }
        public bool Closing { get; set; }
        // Müşterinin hesap kapatmadan geçtiği istasyonlar (ör. SİM-1, PS-2).
        public List<string> Path { get; set; }
        // Ücretsiz oturum (PC hazırlama/test): süre ücreti alınmaz, iCafe'de boş zaman (free) oturumu açılır.
        public bool Free { get; set; }
        public string Note { get; set; }
        // Peşin alınan ödemeler: alındığı anda satış olarak kaydedilir, hesapta toplamdan düşülür.
        public List<Prepayment> Prepaid { get; set; }
        // Bu oturuma birleştirilen başka istasyon hesapları (ör. iki simülatör müşterisi tek PlayStation'a geçti).
        public List<CarriedPart> Carried { get; set; }
        // Oturum başlarken geçerli olan süre kampanyaları (Campaign.cs).
        public List<SessionCampaign> Campaigns { get; set; }
        public Session() { Segments = new List<Segment>(); Items = new List<LineItem>(); Path = new List<string>(); Mode = "open"; }
    }

    public class Station
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public Plug Plug { get; set; }
        public string IcafePcName { get; set; }
        public string DeviceStatus { get; set; }
        public Session Session { get; set; }
        public Station() { Plug = new Plug(); }
    }

    public class Product
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
        public decimal Cost { get; set; }
        public string Category { get; set; }
        // Alt kategori (ör. Yiyecek > Kek, İçecek > Gazlı İçecek); hızlı satışta kategori kutusunda alt başlık olur.
        public string Subcategory { get; set; }
        public string IcafeProductId { get; set; }
        public bool Active { get; set; }
        public bool TrackStock { get; set; }
        public int Stock { get; set; }
        public int MinStock { get; set; }
        public Product() { Active = true; TrackStock = true; MinStock = 5; }
    }

    public class StockMove
    {
        public long At { get; set; }
        public string ProductId { get; set; }
        public string Name { get; set; }
        // sale | in | count
        public string Kind { get; set; }
        public int Qty { get; set; }
        public int Balance { get; set; }
        public decimal UnitCost { get; set; }
        public string Note { get; set; }
    }

    public class Tab
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string PcName { get; set; }
        public long CreatedAt { get; set; }
        public bool Closing { get; set; }
        public List<LineItem> Items { get; set; }
        public Tab() { Items = new List<LineItem>(); }
    }

    public class Sale
    {
        public string Id { get; set; }
        public long At { get; set; }
        public string Kind { get; set; }
        public string SourceId { get; set; }
        public string Label { get; set; }
        public int Minutes { get; set; }
        public decimal TimeCost { get; set; }
        public List<LineItem> Items { get; set; }
        public decimal ItemsTotal { get; set; }
        public decimal ItemsCost { get; set; }
        public decimal Discount { get; set; }
        public decimal Total { get; set; }
        // cash | card | mixed (nakit + kart birlikte; nakit kısmı CashAmount, kalanı kart).
        public string Method { get; set; }
        public decimal CashAmount { get; set; }
        public string PosMode { get; set; }
        public string PosStatus { get; set; }
        public string PosRef { get; set; }
        public string IcafeSync { get; set; }
        public long StartedAt { get; set; }
        public string RateName { get; set; }
        public List<SalePart> Parts { get; set; }
        // İstasyon hesabında toplamdan düşülen peşin ödeme.
        public decimal Prepaid { get; set; }
        public string Note { get; set; }
        // Uygulanan süre kampanyası ve bedava verilen dakika.
        public string CampaignId { get; set; }
        public string CampaignName { get; set; }
        public int CampaignMinutes { get; set; }
        public Sale() { Items = new List<LineItem>(); }
    }

    public class Payment
    {
        public string Id { get; set; }
        public long CreatedAt { get; set; }
        // waiting | sent | error
        public string Status { get; set; }
        public string Message { get; set; }
        public Sale Sale { get; set; }
    }

    // Birleştirilen hesap: kaynak istasyondaki süre o anda kendi tarifesiyle hesaplanıp dondurulur.
    public class CarriedPart
    {
        public string Label { get; set; }
        public string RateName { get; set; }
        public long StartedAt { get; set; }
        public int Minutes { get; set; }
        public decimal TimeCost { get; set; }
        public List<SalePart> Parts { get; set; }
    }

    public class SalePart
    {
        public string Station { get; set; }
        public int Minutes { get; set; }
    }

    public class Prepayment
    {
        public long At { get; set; }
        public decimal Amount { get; set; }
        public string Method { get; set; }
        public string SaleId { get; set; }
    }

    // Ücret alınmadan iptal edilen oturum (yanlış açılan, müşterinin vazgeçtiği). Günlük raporda listelenir.
    public class CancelledSession
    {
        public long At { get; set; }
        public long StartedAt { get; set; }
        public string Station { get; set; }
        public int Minutes { get; set; }
        public decimal Due { get; set; }
        public decimal Prepaid { get; set; }
        public decimal Refunded { get; set; }
        public string Reason { get; set; }
        public string Items { get; set; }
    }

    // Kapanan ücretsiz oturumun kaydı (günlük raporda ayrı listelenir, ciroya girmez).
    public class FreeSession
    {
        public long At { get; set; }
        public long StartedAt { get; set; }
        public string Station { get; set; }
        public int Minutes { get; set; }
        public string Note { get; set; }
        public decimal ItemsCost { get; set; }
    }

    // İşletme gideri (kira, fatura, maaş, mal alımı…). Day ödemenin yapıldığı gündür (yyyy-MM-dd).
    public class Expense
    {
        public string Id { get; set; }
        public long CreatedAt { get; set; }
        public string Day { get; set; }
        public string Category { get; set; }
        public string Note { get; set; }
        public decimal Amount { get; set; }
        // cash | card | transfer
        public string Method { get; set; }
        // Her ay tekrarlanan sabit gider (kira, internet…): "Sabit giderleri bu aya ekle" ile sonraki aya kopyalanır.
        public bool Recurring { get; set; }
    }

    public class Db
    {
        public Settings Settings { get; set; }
        public List<Station> Stations { get; set; }
        public List<Product> Products { get; set; }
        public List<Tab> Tabs { get; set; }
        public List<Sale> Sales { get; set; }
        public List<Payment> Payments { get; set; }
        public List<StockMove> StockMoves { get; set; }
        public List<FreeSession> FreeSessions { get; set; }
        public List<CancelledSession> CancelledSessions { get; set; }
        public List<Expense> Expenses { get; set; }
        public List<Campaign> Campaigns { get; set; }
        public List<string> Log { get; set; }
        public VrConfig Vr { get; set; }
        // Samsung TV IP kumandası anahtarları (TV IP -> token). TV'de "İzin ver" denince alınır.
        public Dictionary<string, string> TvTokens { get; set; }

        public Db()
        {
            TvTokens = new Dictionary<string, string>();
            FreeSessions = new List<FreeSession>();
            CancelledSessions = new List<CancelledSession>();
            Expenses = new List<Expense>();
            Campaigns = new List<Campaign>();
            Settings = new Settings();
            Stations = new List<Station>();
            Products = new List<Product>();
            Tabs = new List<Tab>();
            Sales = new List<Sale>();
            Payments = new List<Payment>();
            StockMoves = new List<StockMove>();
            Log = new List<string>();
        }
    }

    public class UserError : Exception
    {
        public UserError(string message) : base(message) { }
    }

    // ---------- Uygulama ----------

    public static partial class App
    {
        static readonly object Sync = new object();
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static Db Db;
        static string DataFile;
        static string PublicDir;
        // public/app.js içindeki APP_VER ile aynı olmalı; her güncellemede ikisi birlikte artırılır.
        const string AppVersion = "2026.12.20-2";
        static Timer Ticker;

        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 10); }

        // Kafe logosu. Yalnızca resim biçimleri kabul edilir (SVG içinde betik olabileceği için alınmaz).
        static string LogoFile;

        static string LogoType(byte[] b)
        {
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
            if (b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return "image/gif";
            if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
            if (b.Length > 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0) return "image/x-icon";
            return null;
        }

        // Logo değişince sayfaların yeni resmi çekmesi için sürüm; logo yoksa boş.
        static string LogoVersion() { return File.Exists(LogoFile) ? File.GetLastWriteTimeUtc(LogoFile).Ticks.ToString() : ""; }

        static object SaveLogo(string dataUrl)
        {
            if (string.IsNullOrEmpty(dataUrl)) throw new UserError("Resim seçilmedi.");
            int comma = dataUrl.IndexOf(',');
            byte[] bytes;
            try { bytes = Convert.FromBase64String(comma >= 0 ? dataUrl.Substring(comma + 1) : dataUrl); }
            catch (FormatException) { throw new UserError("Resim okunamadı."); }
            if (bytes.Length > 1024 * 1024) throw new UserError("Logo en fazla 1 MB olabilir.");
            if (LogoType(bytes) == null) throw new UserError("Logo PNG, JPG, GIF, WEBP veya ICO olmalı.");
            File.WriteAllBytes(LogoFile, bytes);
            Log("Logo değiştirildi");
            return new Dictionary<string, object> { { "logo", LogoVersion() } };
        }

        static void ServeLogo(HttpListenerResponse resp)
        {
            byte[] bytes = File.Exists(LogoFile) ? File.ReadAllBytes(LogoFile) : null;
            string type = bytes == null ? null : LogoType(bytes);
            if (type == null) { resp.StatusCode = 404; resp.Close(); return; }
            resp.ContentType = type;
            resp.Headers["Cache-Control"] = "no-cache";
            resp.Headers["X-Content-Type-Options"] = "nosniff";
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        }

        // Panel parolası Windows DPAPI ile bu Windows kullanıcısına bağlı şifrelenir; db.json'a ve ekrana gelmez.
        static string PanelKeyFile;

        static void SavePanelPassword(string password)
        {
            var bytes = System.Security.Cryptography.ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            File.WriteAllBytes(PanelKeyFile, bytes);
        }

        static string ReadPanelPassword()
        {
            if (!File.Exists(PanelKeyFile)) return null;
            try
            {
                return Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(PanelKeyFile), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                throw new UserError("Kayıtlı panel parolası okunamadı. Ayarlar > iCafeCloud > Panel parolasını yeniden girin.");
            }
        }

        public static void Run(string root)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            PublicDir = Path.GetFullPath(Path.Combine(root, "public"));
            string dataDir = Path.Combine(root, "data");
            Directory.CreateDirectory(dataDir);
            DataFile = Path.Combine(dataDir, "db.json");
            PanelKeyFile = Path.Combine(dataDir, "panel.key");
            LogoFile = Path.Combine(dataDir, "logo.img");
            Load();
            VrInit(root);
            UpdaterInit(root);

            int wanted = Db.Settings.Port > 0 ? Db.Settings.Port : 8080;
            HttpListener listener;
            try { listener = StartListener(wanted); }
            catch (HttpListenerException e)
            {
                // Seçilen port açılamazsa (ör. 80 yönetici izni ister) kasa yine açılsın diye 8080 kullanılır.
                if (wanted == 8080) throw;
                listener = StartListener(8080);
                PortWarning = string.Format("Port {0} açılamadı ({1}); 8080 kullanılıyor. Port {0} için KURULUM.md 'Ağ erişimi' bölümündeki komutu port {0} ile çalıştırın.", wanted, e.Message);
                Log(PortWarning);
            }
            // Program.exe kasa ekranını açarken bu portu kullanır.
            try { File.WriteAllText(Path.Combine(dataDir, "port.txt"), ListenPort.ToString()); } catch { }
            Ticker = new Timer(delegate { Tick(); }, null, 1000, 1000);
            OnlineTicker = new Timer(delegate { RefreshOnlinePcs(); }, null, 2000, 5000);

            while (true)
            {
                HttpListenerContext ctx = listener.GetContext();
                ThreadPool.QueueUserWorkItem(delegate { Handle(ctx); });
            }
        }

        public static int ListenPort = 8080;
        static string PortWarning;

        static HttpListener StartListener(int port)
        {
            ListenPort = port;
            var listener = new HttpListener();
            listener.Prefixes.Add(string.Format("http://+:{0}/", port));
            try
            {
                listener.Start();
                Console.WriteLine("PlayCafe calisiyor:");
                Console.WriteLine("  Bu bilgisayardan : http://localhost:{0}/", port);
                foreach (var ip in LocalIps())
                    Console.WriteLine("  Tablet/telefondan: http://{0}:{1}/", ip, port);
                return listener;
            }
            catch (HttpListenerException)
            {
                // Ağ erişimi için yönetici izni (urlacl) gerekir; yoksa yalnızca bu bilgisayardan açılır.
                listener = new HttpListener();
                listener.Prefixes.Add(string.Format("http://localhost:{0}/", port));
                listener.Start();
                Console.WriteLine("PlayCafe calisiyor: http://localhost:{0}/", port);
                Console.WriteLine("  (Tablet/telefondan erisim icin KURULUM.md 'Ag erisimi' bolumune bakin.)");
                return listener;
            }
        }

        static IEnumerable<string> LocalIps()
        {
            try
            {
                return Dns.GetHostAddresses(Dns.GetHostName())
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    .Select(a => a.ToString()).ToList();
            }
            catch { return new List<string>(); }
        }

        // ---------- Kalıcılık ----------

        static void Load()
        {
            if (File.Exists(DataFile))
            {
                Db = Json.Deserialize<Db>(File.ReadAllText(DataFile, Encoding.UTF8));
                if (Db.Settings == null) Db.Settings = new Settings();
                if (Db.Settings.Icafe == null) Db.Settings.Icafe = new IcafeSettings();
                if (Db.Settings.Odeal == null) Db.Settings.Odeal = new OdealSettings();
                if (Db.StockMoves == null) Db.StockMoves = new List<StockMove>();
                if (Db.FreeSessions == null) Db.FreeSessions = new List<FreeSession>();
                if (Db.Payments == null) Db.Payments = new List<Payment>();
                if (Db.CancelledSessions == null) Db.CancelledSessions = new List<CancelledSession>();
                if (Db.Expenses == null) Db.Expenses = new List<Expense>();
                if (Db.Campaigns == null) Db.Campaigns = new List<Campaign>();
                // Bekleyen ödemesi kalmamış "Ödeme bekleniyor" durumları (yarım kalmış hesap) açılışta çözülür.
                foreach (var st in Db.Stations)
                    if (st.Session != null && st.Session.Closing && !Db.Payments.Any(x => x.Sale != null && x.Sale.Kind == "station" && x.Sale.SourceId == st.Id))
                        st.Session.Closing = false;
                foreach (var t in Db.Tabs)
                    if (t.Closing && !Db.Payments.Any(x => x.Sale != null && x.Sale.Kind == "tab" && x.Sale.SourceId == t.Id))
                        t.Closing = false;
                if (Db.Settings.SeedVersion < 2)
                {
                    // Eski kurulumlara yeni bölümleri (VIP odalar, okey, VR) ekle; mevcut tarifelere dokunma.
                    foreach (var t in DefaultTypes())
                        if (!Db.Settings.StationTypes.Any(x => x.Key == t.Key)) Db.Settings.StationTypes.Add(t);
                    Db.Settings.SeedVersion = 2;
                    Save();
                }
                if (Db.Settings.SeedVersion < 3)
                {
                    // iCafe PC'leri simülatör bilgisayarları; ayrı "Bilgisayar (iCafe)" bölümü boşsa kaldırılır.
                    if (!Db.Stations.Any(s => s.Type == "pc")) Db.Settings.StationTypes.RemoveAll(t => t.Key == "pc");
                    Db.Settings.SeedVersion = 3;
                    Save();
                }
                if (Db.Settings.SeedVersion < 4)
                {
                    // Kategoriler (sekmeler) eklendi: VIP PlayStation, PlayStation sekmesinde; diğerleri kendi adıyla.
                    var ps = Db.Settings.StationTypes.FirstOrDefault(t => t.Key == "ps");
                    foreach (var t in Db.Settings.StationTypes)
                        if (string.IsNullOrWhiteSpace(t.Category))
                            t.Category = t.Key == "vip-ps" && ps != null ? ps.Name : t.Name;
                    Db.Settings.SeedVersion = 4;
                    Save();
                }
                if (Db.Settings.SeedVersion < 5)
                {
                    // Ürün adları ve kategorileri tek standarda getirilir ("COCA COLA" -> "Coca Cola", kod parantezleri büyük harf).
                    foreach (var p in Db.Products) { p.Name = ProductText.Title(p.Name); p.Category = ProductText.Title(p.Category); }
                    Db.Settings.SeedVersion = 5;
                    Save();
                }
                if (Db.Settings.SeedVersion < 6)
                {
                    // Alt kategoriler: bilinen ürünlere adından alt kategori atanır (Kek, Cips, Gazlı İçecek…); bilinmeyenler boş kalır.
                    int n = 0;
                    foreach (var p in Db.Products.Where(x => string.IsNullOrWhiteSpace(x.Subcategory)))
                    {
                        p.Subcategory = ProductText.SuggestSubcategory(p.Name, p.Category);
                        if (p.Subcategory != "") n++;
                    }
                    if (Db.Settings.ProductSubcategoryOrder == null || Db.Settings.ProductSubcategoryOrder.Count == 0)
                        Db.Settings.ProductSubcategoryOrder = ProductText.DefaultSubcategoryOrder();
                    Db.Settings.SeedVersion = 6;
                    if (n > 0) Db.Log.Add(DateTime.Now.ToString("dd.MM HH:mm:ss") + "  " + n + " ürüne alt kategori atandı (adından tanınanlar)");
                    Save();
                }
            }
            else
            {
                Db = Seed();
                Save();
            }
        }

        static void Save()
        {
            string tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(Db), new UTF8Encoding(false));
            if (File.Exists(DataFile))
            {
                File.Copy(DataFile, DataFile + ".bak", true);
                File.Delete(DataFile);
            }
            File.Move(tmp, DataFile);
        }

        // Varsayılan bölümler. Ücretler 0 gelir; işletme kendi fiyatlarını Ayarlar > Tarifeler'den girer.
        static List<StationType> DefaultTypes()
        {
            Func<string, string, string, string[], StationType> type = delegate(string key, string name, string category, string[] rates)
            {
                var t = new StationType { Key = key, Name = name, Category = category };
                foreach (var r in rates) t.Rates.Add(new RateOption { Name = r, Hourly = 0 });
                return t;
            };
            string[] people = { "2 Kişilik", "3 Kişilik", "4 Kişilik" };
            return new List<StationType>
            {
                type("ps", "PlayStation", "PlayStation", people),
                type("vip-ps", "VIP PlayStation Odası", "PlayStation", people),
                type("sim", "Simülatör", "Simülatör", new[] { "Standart" }),
                type("vr", "VR Gözlük", "VR Gözlük", new[] { "Standart" }),
                type("okey", "Okey Masası", "Okey Masası", new[] { "Masa" }),
                type("vip-okey", "VIP Okey Odası", "VIP Okey Odası", new[] { "Oda" }),
            };
        }

        static Db Seed()
        {
            var db = new Db();
            db.Settings.StationTypes = DefaultTypes();
            db.Settings.SeedVersion = 4;
            Action<string, string, int> add = delegate(string prefix, string type, int count)
            {
                for (int i = 1; i <= count; i++)
                    db.Stations.Add(new Station { Id = NewId(), Name = prefix + i, Type = type });
            };
            add("PS-", "ps", 4);
            add("VIP PS-", "vip-ps", 1);
            add("SİM-", "sim", 2);
            add("VR-", "vr", 1);
            add("OKEY-", "okey", 2);
            add("VIP OKEY-", "vip-okey", 1);
            string[][] products =
            {
                new[] { "Çay", "İçecek", "15" }, new[] { "Kola", "İçecek", "40" }, new[] { "Su", "İçecek", "10" },
                new[] { "Enerji İçeceği", "İçecek", "60" }, new[] { "Tost", "Yiyecek", "80" }, new[] { "Cips", "Yiyecek", "35" },
            };
            foreach (var p in products)
                db.Products.Add(new Product { Id = NewId(), Name = p[0], Category = p[1], Price = decimal.Parse(p[2]) });
            return db;
        }

        static IcafeSettings Icafe { get { return Db.Settings.Icafe; } }

        static bool IsIcafePc(Station st)
        {
            return Icafe.Enabled && Icafe.ControlPcs && !string.IsNullOrEmpty(st.IcafePcName);
        }

        static void Log(string message)
        {
            string line = DateTime.Now.ToString("dd.MM HH:mm:ss") + "  " + message;
            Console.WriteLine(line);
            lock (Sync)
            {
                Db.Log.Add(line);
                if (Db.Log.Count > 300) Db.Log.RemoveRange(0, Db.Log.Count - 300);
            }
        }

        // ---------- Süre ve ücret ----------

        static bool Running(Session s)
        {
            return s.Segments.Count > 0 && s.Segments[s.Segments.Count - 1].End == 0;
        }

        static long ElapsedMs(Session s, long now)
        {
            long total = 0;
            foreach (var g in s.Segments) total += (g.End > 0 ? g.End : now) - g.Start;
            return total;
        }

        static void StopClock(Session s, long at)
        {
            if (Running(s)) s.Segments[s.Segments.Count - 1].End = at;
        }

        static void StartClock(Session s, long at)
        {
            string station = s.Path != null && s.Path.Count > 0 ? s.Path[s.Path.Count - 1] : null;
            s.Segments.Add(new Segment { Station = station, RateName = s.RateName, Hourly = s.Hourly, Steps = s.Steps, Start = at });
        }

        static void ApplyRate(Session s, RateOption rate)
        {
            s.RateName = rate.Name;
            s.Hourly = rate.Hourly;
            s.Steps = rate.Steps == null ? new List<PriceStep>() : rate.Steps.Select(x => new PriceStep { UpTo = x.UpTo, Price = x.Price }).ToList();
        }

        static bool HasSteps(List<PriceStep> steps)
        {
            return steps != null && steps.Count > 0;
        }

        // Kademeli ücret: son kademe bir "döngü"dür (ör. 60 dk 250 TL); tam döngüler + kalan süreye uyan kademe.
        // 90 dk → 1 × 250 + (30 dk'ya kadar) 200 = 450.
        static decimal StepPrice(List<PriceStep> steps, decimal minutes)
        {
            var sorted = steps.OrderBy(x => x.UpTo).ToList();
            var last = sorted[sorted.Count - 1];
            int m = Math.Max(0, (int)Math.Ceiling(minutes) - Math.Max(0, Db.Settings.StepTolerance));
            if (m <= 0) return sorted[0].Price;
            int full = (m - 1) / last.UpTo;
            int rest = m - full * last.UpTo;
            return full * last.Price + sorted.First(x => x.UpTo >= rest).Price;
        }

        // Oturumun istasyon başına dakikası (analiz için).
        static List<SalePart> SegmentParts(Session s, string fallbackStation, long now)
        {
            return s.Segments.GroupBy(g => g.Station ?? fallbackStation)
                .Select(g => new SalePart { Station = g.Key, Minutes = (int)Math.Round(g.Sum(x => ((x.End > 0 ? x.End : now) - x.Start) / 60000m)) }).ToList();
        }

        // Oturumun süre ücreti: kendi dilimleri + birleştirilen hesapların donmuş süre ücreti.
        static decimal TimeCost(Session s, long now, out int billMinutes)
        {
            decimal own = TimeCostOwn(s, now, out billMinutes);
            if (s.Carried == null || s.Carried.Count == 0) return own;
            billMinutes += s.Carried.Sum(c => c.Minutes);
            return own + s.Carried.Sum(c => c.TimeCost);
        }

        static decimal TimeCostOwn(Session s, long now, out int billMinutes)
        {
            var st = Db.Settings;
            long ms = ElapsedMs(s, now);
            decimal minutes = ms / 60000m;
            if (s.Free) { billMinutes = (int)Math.Ceiling(minutes); return 0; }
            // Kampanya: bedava dakikalar ücretlendirilen süreden düşülür (tüm tarifelere aynı oranda).
            SessionCampaign camp;
            int freeMin = BestFree(s.Campaigns, (int)Math.Ceiling(minutes - 0.0001m), out camp);
            if (freeMin > 0) minutes = Math.Max(0, minutes - freeMin);
            int round = Math.Max(1, st.RoundMinutes);
            int minimum = s.MinimumMinutes > 0 ? s.MinimumMinutes : st.MinimumMinutes;
            int hourlyMinutes = Math.Max(minimum, (int)Math.Ceiling(minutes / round) * round);
            billMinutes = Math.Max(1, (int)Math.Ceiling(minutes));

            // Oturum boyunca tarife ya da istasyon değiştiyse her tarifenin toplam süreye göre fiyatı,
            // o tarifede geçen süre oranında alınır. Tek tarifede bu, doğrudan o tarifenin fiyatıdır.
            Func<List<PriceStep>, decimal, decimal> price = delegate(List<PriceStep> steps, decimal hourly)
            {
                return HasSteps(steps) ? StepPrice(steps, minutes) : hourly * hourlyMinutes / 60m;
            };
            if (ms <= 0 || s.Segments.Count == 0)
            {
                if (!HasSteps(s.Steps)) billMinutes = hourlyMinutes;
                return RoundPrice(price(s.Steps, s.Hourly));
            }
            decimal cost = 0;
            foreach (var g in s.Segments)
            {
                long part = (g.End > 0 ? g.End : now) - g.Start;
                cost += price(g.Steps, g.Hourly) * part / ms;
            }
            if (!s.Segments.Any(g => HasSteps(g.Steps))) billMinutes = hourlyMinutes;
            return RoundPrice(cost);
        }

        static decimal PrepaidTotal(Session s)
        {
            return s.Prepaid == null ? 0 : s.Prepaid.Sum(p => p.Amount);
        }

        // Süreli oturumun tam süre ücreti (peşin tutar önerisi).
        static decimal QuoteFixed(Station st, RateOption rate, int minutes, long now, List<SessionCampaign> campaigns = null)
        {
            var q = new Session { MinimumMinutes = TypeOf(st).MinimumMinutes, Campaigns = campaigns };
            ApplyRate(q, rate);
            q.Path.Add(st.Name);
            StartClock(q, now - minutes * 60000L);
            StopClock(q, now);
            int m;
            return TimeCost(q, now, out m);
        }

        // Peşin ödeme alındığı anda satış (Tür: Peşin) olarak kaydedilir; ciro ve nakit/kart dökümüne o gün girer.
        static void AddPrepay(Station st, Session s, decimal amount, string method, long now)
        {
            if (amount <= 0) throw new UserError("Peşin tutarı girin.");
            method = method == "card" ? "card" : "cash";
            var sale = new Sale
            {
                Id = NewId(), At = now, Kind = "prepay", SourceId = st.Id, Label = st.Name + " · peşin",
                Total = amount, Method = method, PosMode = "manual", PosStatus = "approved",
            };
            Db.Sales.Add(sale);
            if (s.Prepaid == null) s.Prepaid = new List<Prepayment>();
            s.Prepaid.Add(new Prepayment { At = now, Amount = amount, Method = method, SaleId = sale.Id });
            Log(string.Format("{0}: peşin ödeme {1:0.00} TL ({2})", st.Name, amount, method == "card" ? "kart" : "nakit"));
        }

        static decimal RoundPrice(decimal value)
        {
            value = Math.Round(value, 4);
            decimal r = Db.Settings.PriceRounding;
            return r > 0 ? Math.Ceiling(value / r) * r : Math.Round(value, 2);
        }

        static decimal ItemsTotal(List<LineItem> items)
        {
            return items.Sum(i => i.Price * i.Qty);
        }

        static StationType TypeOf(Station station)
        {
            return Db.Settings.StationTypes.FirstOrDefault(t => t.Key == station.Type);
        }

        // free: ücretsiz oturumda tarife yalnızca kayıt içindir, ücreti girilmemiş olabilir.
        static RateOption FindRate(Station station, string rateName, bool free = false)
        {
            var type = TypeOf(station);
            if (free && (type == null || type.Rates.Count == 0)) return new RateOption { Name = "Ücretsiz", Steps = new List<PriceStep>() };
            if (type == null || type.Rates.Count == 0) throw new UserError(station.Name + " için tarife tanımlı değil (Ayarlar > Bölümler ve tarifeler).");
            var rate = type.Rates.FirstOrDefault(r => r.Name == rateName) ?? type.Rates[0];
            if (!free && rate.Hourly <= 0 && !(HasSteps(rate.Steps) && rate.Steps.Any(x => x.Price > 0)))
                throw new UserError(string.Format("{0} / {1} tarifesinin ücreti girilmemiş. Ayarlar > Bölümler ve tarifeler'den ücreti girin.", type.Name, rate.Name));
            return rate;
        }

        // ---------- Zamanlayıcı ----------

        static void Tick()
        {
            var actions = new List<Action>();
            try
            {
                lock (Sync)
                {
                    long now = Now();
                    bool changed = false;
                    foreach (var station in Db.Stations)
                    {
                        var s = station.Session;
                        if (s == null || s.Mode != "fixed" || s.Expired || !Running(s)) continue;
                        if (ElapsedMs(s, now) < s.LimitMinutes * 60000L) continue;
                        // Süre doldu: saati tam limitte durdur, TV'yi kapat, simülatörü kilitle.
                        var last = s.Segments[s.Segments.Count - 1];
                        last.End = now - (ElapsedMs(s, now) - s.LimitMinutes * 60000L);
                        s.Expired = true;
                        changed = true;
                        var st = station;
                        actions.Add(delegate { Log(st.Name + ": süre doldu"); DeviceHold(st, true); });
                    }
                    if (changed) Save();
                    AutoRecurring();
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Tick hatasi: " + e.Message);
            }
            RunAll(actions);
        }

        static void RunAll(List<Action> actions)
        {
            foreach (var a in actions)
            {
                var action = a;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { action(); }
                    catch (Exception e) { Log("Hata: " + e.Message); }
                });
            }
        }

        // ---------- Cihaz kontrolü ----------

        // Oturum açıldı: TV prizi açılır, iCafe PC'sinde sonradan ödemeli oturum başlar (ekran açılır).
        static void DeviceStart(Station st, bool free = false)
        {
            SetPlug(st, true);
            IcafeSession(st, free ? "startfree" : "start", null);
        }

        // Süre doldu / hesap alınıyor: TV prizi kapanır, iCafe PC'si duraklatılır (ekran kilitlenir, ücret işlemez).
        static void DeviceHold(Station st, bool plugOff)
        {
            if (plugOff) SetPlug(st, false);
            IcafeSession(st, "pause", null);
        }

        static void DeviceResume(Station st)
        {
            SetPlug(st, true);
            IcafeSession(st, "resume", null);
        }

        // Oturum kapandı: TV prizi kapanır, iCafe oturumu kapatılır. method null ise ücretsiz kapatma.
        static void DeviceClose(Station st, string method)
        {
            SetPlug(st, false);
            IcafeSession(st, "checkout", method);
            VrSessionEnd(st);
        }

        static void SetPlug(Station st, bool on)
        {
            var p = st.Plug;
            if (p == null || string.IsNullOrEmpty(p.Type) || p.Type == "none") return;
            if (p.Type == "samsung") { SamsungTv(st, on); return; }
            string url = null;
            switch (p.Type)
            {
                case "shelly": url = string.Format("http://{0}/relay/0?turn={1}", p.Host, on ? "on" : "off"); break;
                case "shelly2": url = string.Format("http://{0}/rpc/Switch.Set?id=0&on={1}", p.Host, on ? "true" : "false"); break;
                case "tasmota": url = string.Format("http://{0}/cm?cmnd=Power%20{1}", p.Host, on ? "On" : "Off"); break;
                case "url": url = on ? p.OnUrl : p.OffUrl; break;
            }
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                Http("GET", url, null, null, 4000);
                Log(string.Format("{0}: ekran {1}", st.Name, on ? "açıldı" : "kapatıldı"));
            }
            catch (Exception e)
            {
                Log(string.Format("{0}: priz komutu başarısız ({1})", st.Name, e.Message));
            }
        }

        static void IcafeSession(Station st, string action, string method)
        {
            if (!IsIcafePc(st)) return;
            string pc = st.IcafePcName;
            string done;
            try
            {
                switch (action)
                {
                    case "start":
                        // iCafe paneli süresiz oturumu 0 saat 0 dk ile açar; süre verilirse oturum kaydolur ama PC kilit ekranında kalır.
                        IcafePcCall("pcSessions/postpaidSession", pc, delegate(object id)
                        {
                            return new Dictionary<string, object>
                            {
                                { "pcs", new[] { id } }, { "duration_hours", 0 }, { "duration_mins", 0 },
                            };
                        });
                        done = "ekran açıldı";
                        break;
                    case "startfree":
                        // iCafe "boş zaman" (free) oturumu süre ister; asıl süreyi bu uygulama tutar, üst sınır ayardaki saat kadardır.
                        IcafePcCall("pcSessions/freeSession", pc, delegate(object id)
                        {
                            return new Dictionary<string, object>
                            {
                                { "pcs", new[] { id } }, { "duration_hours", Math.Max(1, Icafe.SessionHours) }, { "duration_mins", 0 },
                            };
                        });
                        done = "ücretsiz oturum açıldı";
                        break;
                    case "pause":
                        IcafeCall("POST", "pcSessions/pause", new Dictionary<string, object> { { "pc_name", pc }, { "reason", "PlayCafe" } });
                        done = "ekran kilitlendi";
                        break;
                    case "resume":
                        IcafeCall("DELETE", "pcSessions/pause", new Dictionary<string, object> { { "pc_name", pc } });
                        done = "ekran açıldı";
                        break;
                    default:
                        IcafeCheckout(pc, method);
                        done = "oturum kapatıldı";
                        break;
                }
                IcafePushClient(pc);
                lock (Sync) st.DeviceStatus = "iCafe: " + done;
                Log(string.Format("{0}: iCafe {1}", st.Name, done));
            }
            catch (Exception e)
            {
                // Oturum zaten istenen durumdaysa (ör. duraklatılmamış oturuma "devam") iCafe 400 döner; bu hata sayılmaz.
                string msg = e.Message.ToLowerInvariant();
                bool alreadyThere = (action == "resume" && msg.Contains("not paused"))
                    || (action == "pause" && (msg.Contains("already paused") || msg.Contains("is paused")));
                if (alreadyThere)
                {
                    lock (Sync) st.DeviceStatus = action == "resume" ? "iCafe: ekran açık" : "iCafe: ekran kilitli";
                    return;
                }
                string hint = action == "checkout" ? " — oturumu iCafe panelinden elle kapatın" : "";
                lock (Sync) st.DeviceStatus = "iCafe hatası: " + e.Message + hint;
                Log(string.Format("{0}: iCafe komutu başarısız ({1}: {2})", st.Name, action, e.Message));
            }
        }

        // Panel oturum değişince canlı bağlantıdan bu mesajı yollar; PC'nin yeni durumu alıp kilidi açması bununla olur.
        // Sonuç Kayıtlar'a yazılır, başarısız olması oturumu bozmaz.
        static void IcafePushClient(string pc)
        {
            var command = new Dictionary<string, object>
            {
                { "action", "push_clientstatus" }, { "target", "wss-server" }, { "type", "request" }, { "from", "web" }, { "version", 2 },
                { "data", new Dictionary<string, object> { { "pc_name", pc } } },
            };
            var body = new Dictionary<string, object>(command) { { "command", Json.Serialize(command) } };
            try
            {
                object answer = IcafeCall("POST", "pcSessions/sendWssCommand", body);
                Log(string.Format("{0}: PC'ye durum bildirimi gönderildi (yanıt: {1})", pc, answer == null ? "boş" : Json.Serialize(answer)));
            }
            catch (Exception e)
            {
                Log(string.Format("{0}: PC'ye durum bildirimi gönderilemedi ({1})", pc, e.Message));
            }
        }

        // iCafe bazı uçlarda PC adını, bazılarında PC ID'sini istiyor: önce adla dener, olmazsa ID ile tekrarlar.
        static object IcafePcCall(string path, string pcName, Func<object, object> body)
        {
            try
            {
                return IcafeCall("POST", path, body(pcName));
            }
            catch (Exception first)
            {
                string id = null;
                try
                {
                    id = AsRows(IcafeCall("GET", "pcs", null))
                        .Where(r => Pick(r, "pc_name") == pcName).Select(r => Pick(r, "pc_icafe_id")).FirstOrDefault();
                }
                catch { }
                long numeric;
                if (id == null || !long.TryParse(id, out numeric)) throw first;
                return IcafeCall("POST", path, body(numeric));
            }
        }

        // Yanıtın içinde (ne kadar iç içe olursa olsun) ödeme imzası taşıyan ilk kaydı bulur.
        static Dictionary<string, object> FindPaymentRow(object node, string pc)
        {
            var dict = node as Dictionary<string, object>;
            if (dict != null)
            {
                bool hasSign = dict.Keys.Any(k => k.IndexOf("sign", StringComparison.OrdinalIgnoreCase) >= 0);
                string name = Pick(dict, "pc_name", "name");
                if (hasSign && (name == null || string.Equals(name, pc, StringComparison.OrdinalIgnoreCase))) return dict;
                foreach (var v in dict.Values)
                {
                    var found = FindPaymentRow(v, pc);
                    if (found != null) return found;
                }
                return null;
            }
            var list = node as System.Collections.IEnumerable;
            if (list != null && !(node is string))
                foreach (var v in list)
                {
                    var found = FindPaymentRow(v, pc);
                    if (found != null) return found;
                }
            return null;
        }

        static void IcafeCheckout(string pc, string method)
        {
            Func<object, object> body = delegate(object id) { return new Dictionary<string, object> { { "pcs", new[] { id } } }; };
            object info = IcafePcCall("pcSessions/paymentInfo", pc, body);
            var row = FindPaymentRow(info, pc);
            if (row == null)
            {
                // Adla sonuç çıkmadıysa iCafe PC kimliğiyle bir kez daha dene.
                try
                {
                    string id = AsRows(IcafeCall("GET", "pcs", null))
                        .Where(r => string.Equals(Pick(r, "pc_name"), pc, StringComparison.OrdinalIgnoreCase)).Select(r => Pick(r, "pc_icafe_id")).FirstOrDefault();
                    long numeric;
                    if (id != null && long.TryParse(id, out numeric))
                    {
                        object byId = IcafeCall("POST", "pcSessions/paymentInfo", body(numeric));
                        row = FindPaymentRow(byId, pc);
                        if (row == null) info = byId;
                    }
                }
                catch { }
            }
            if (row == null)
            {
                string raw = info == null ? "(boş)" : Json.Serialize(info);
                Log("iCafe ödeme bilgisi yanıtı (" + pc + "): " + (raw.Length > 1500 ? raw.Substring(0, 1500) + "…" : raw));
                throw new Exception("iCafe ödeme bilgisi okunamadı (yanıt Kayıtlar'a yazıldı)");
            }

            Func<string[], object[]> one = delegate(string[] keys)
            {
                foreach (var key in keys)
                {
                    object v;
                    if (row.TryGetValue(key, out v) && v != null) return new[] { v };
                }
                return new object[] { null };
            };
            decimal cost;
            decimal.TryParse(Pick(row, "pc_cost", "cost", "total_cost") ?? "0", NumberStyles.Any, CultureInfo.InvariantCulture, out cost);
            if (method == null) cost = 0;
            bool card = method == "card";
            IcafeCall("POST", "pcSessions/checkout", new Dictionary<string, object>
            {
                { "pc_name", new[] { pc } },
                { "pc_group_id", one(new[] { "pc_group_id", "group_id" }) },
                { "member_id", one(new[] { "member_id" }) },
                { "member_account", one(new[] { "member_account" }) },
                { "member_group_id", one(new[] { "member_group_id" }) },
                { "pc_cost", one(new[] { "pc_cost", "cost", "total_cost" }) },
                { "pc_data_time", one(new[] { "pc_data_time", "data_time" }) },
                { "pc_data_sign", one(new[] { "pc_data_sign", "data_sign", "sign" }) },
                { "payment_method", card ? "2" : "0" },
                { "pay_cash", card ? 0 : cost },
                { "pay_credit_card", card ? cost : 0 },
                { "auto", "0" },
            });
        }

        // ---------- HTTP istemcisi ----------

        static string Http(string method, string url, string body, Dictionary<string, string> headers, int timeoutMs, string contentType = "application/json")
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Accept = "application/json";
            if (headers != null)
                foreach (var h in headers) req.Headers[h.Key] = h.Value;
            if (body != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                req.ContentType = contentType;
                req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            }
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (WebException e)
            {
                if (e.Response == null) throw;
                using (var reader = new StreamReader(e.Response.GetResponseStream(), Encoding.UTF8))
                {
                    string text = reader.ReadToEnd();
                    throw new Exception(string.Format("HTTP {0}: {1}", (int)((HttpWebResponse)e.Response).StatusCode,
                        text.Length > 300 ? text.Substring(0, 300) : text));
                }
            }
        }

        // ---------- iCafeCloud ----------

        // iCafe panelinin form verisi (pcs[]=...) olarak gönderdiği oturum uçları; JSON ile oturum kaydolur ama PC kilidi açılmaz.
        static readonly HashSet<string> FormPaths = new HashSet<string> { "pcSessions/postpaidSession", "pcSessions/freeSession", "pcSessions/addTimeMoney" };

        static string FormEncode(object body)
        {
            var parts = new List<string>();
            foreach (var kv in (Dictionary<string, object>)body)
            {
                var list = kv.Value as System.Collections.IEnumerable;
                if (list != null && !(kv.Value is string))
                    foreach (var v in list) parts.Add(Uri.EscapeDataString(kv.Key + "[]") + "=" + Uri.EscapeDataString(Convert.ToString(v, CultureInfo.InvariantCulture)));
                else
                    parts.Add(Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(Convert.ToString(kv.Value, CultureInfo.InvariantCulture)));
            }
            return string.Join("&", parts);
        }

        // iCafeCloud'a iki yoldan erişilir:
        //  1) API anahtarı (yalnızca panelde izin verilen IP'lerden çalışır; kafenin IP'si değişince 401 verir),
        //  2) panel girişi (Ayarlar > iCafeCloud > Panel girişi): panelin kendisinin kullandığı oturum anahtarı, IP'ye bağlı değil.
        // API anahtarı yoksa ya da reddedilirse panel girişiyle devam edilir; reddedilen anahtar 10 dakika denenmez.
        class IcafeAuthError : Exception { public IcafeAuthError(string m) : base(m) { } }
        static readonly object PanelAuthLock = new object();
        static string panelJwt, panelJwtCloud, knownCloud;
        static DateTime panelJwtAt, apiKeyBlockedUntil;

        static bool PanelLoginReady(IcafeSettings ic)
        {
            return !string.IsNullOrWhiteSpace(ic.PanelLicense) && !string.IsNullOrWhiteSpace(ic.PanelUser) && !string.IsNullOrEmpty(ReadPanelPassword());
        }

        static object IcafeCall(string method, string path, object body)
        {
            var ic = Db.Settings.Icafe;
            bool hasKey = !string.IsNullOrWhiteSpace(ic.ApiKey), hasPanel = PanelLoginReady(ic);
            if (!ic.Enabled || string.IsNullOrEmpty(ic.CafeId) || (!hasKey && !hasPanel))
                throw new UserError("iCafeCloud bağlantısı ayarlanmamış (Ayarlar > iCafeCloud).");
            if (hasKey && (!hasPanel || DateTime.Now >= apiKeyBlockedUntil))
            {
                string apiBase = string.IsNullOrWhiteSpace(ic.ApiBase) ? "https://api.icafecloud.com" : ic.ApiBase.Trim().TrimEnd('/');
                try { return IcafeRequest(method, path, body, apiBase, ic.ApiKey.Trim()); }
                catch (IcafeAuthError e)
                {
                    if (!hasPanel) throw new Exception(e.Message + " Ya da Ayarlar > iCafeCloud > Panel girişi'ni doldurun; PlayCafe API anahtarı yerine panel girişini kullanır.");
                    // Panel girişiyle sorunsuz devam edildiği için kayda uyarı yazılmaz;
                    // panel girişi de başarısız olursa hata zaten işlemin kendisinde görünür.
                    apiKeyBlockedUntil = DateTime.Now.AddMinutes(10);
                }
            }
            return PanelCall(ic, method, path, body);
        }

        static object PanelCall(IcafeSettings ic, string method, string path, object body)
        {
            string cloud = PanelCloud(ic);
            for (int attempt = 0; ; attempt++)
            {
                string token = PanelToken(ic, cloud, attempt > 0);
                try { return IcafeRequest(method, path, body, cloud, token); }
                catch (IcafeAuthError) { if (attempt > 0) throw new Exception("iCafe paneli oturumu reddetti; Ayarlar > iCafeCloud > Panel girişi bilgilerini kontrol edin."); }
            }
        }

        // Panelin bulut sunucusu (ör. https://eu21.icafecloud.com). Ayarlardaki "Bulut sunucu" ya da daha önce öğrenilen adres.
        static string PanelCloud(IcafeSettings ic)
        {
            string apiBase = string.IsNullOrWhiteSpace(ic.ApiBase) ? "" : ic.ApiBase.Trim().TrimEnd('/');
            if (apiBase != "" && apiBase.IndexOf("api.icafecloud.com", StringComparison.OrdinalIgnoreCase) < 0) return apiBase;
            if (!string.IsNullOrEmpty(knownCloud)) return knownCloud;
            throw new UserError("iCafe API anahtarı çalışmıyor ve bulut sunucu bilinmiyor. Ayarlar > iCafeCloud > Bulut sunucu alanına https://eu21.icafecloud.com yazın.");
        }

        // Panel oturum anahtarı 30 dakika saklanır (her istekte yeniden giriş yapılmaz).
        static string PanelToken(IcafeSettings ic, string cloud, bool force)
        {
            lock (PanelAuthLock)
            {
                if (!force && panelJwt != null && panelJwtCloud == cloud && (DateTime.Now - panelJwtAt).TotalMinutes < 30) return panelJwt;
                var login = PcAdmin.PanelLogin(cloud, ic.PanelLicense.Trim(), ic.PanelUser.Trim(), ReadPanelPassword());
                string token = Pick(login, "token");
                if (string.IsNullOrEmpty(token)) throw new Exception("panel girişi oturum anahtarı döndürmedi");
                panelJwt = token; panelJwtCloud = cloud; panelJwtAt = DateTime.Now;
                return token;
            }
        }

        static object IcafeRequest(string method, string path, object body, string baseUrl, string token)
        {
            var ic = Db.Settings.Icafe;
            string url = baseUrl + "/api/v2/cafe/" + Uri.EscapeDataString(ic.CafeId.Trim()) + "/" + path;
            var headers = new Dictionary<string, string> { { "Authorization", "Bearer " + token } };
            string text;
            try
            {
                if (body != null && FormPaths.Contains(path))
                    text = Http(method, url, FormEncode(body), headers, 15000, "application/x-www-form-urlencoded");
                else
                    text = Http(method, url, body == null ? null : Json.Serialize(body), headers, 15000);
            }
            catch (Exception e)
            {
                if (e.Message.StartsWith("HTTP 401")) throw new IcafeAuthError("iCafeCloud yetki hatası: " + e.Message);
                throw;
            }
            var result = Json.DeserializeObject(text) as Dictionary<string, object>;
            if (result == null) throw new Exception("iCafeCloud beklenmeyen yanıt: " + text);
            object code;
            if (result.TryGetValue("code", out code) && Convert.ToInt32(code) != 200)
            {
                object msg;
                result.TryGetValue("message", out msg);
                if (Convert.ToInt32(code) == 401)
                {
                    // "Unauthorization from <IP>": API anahtarı bu IP'ye izin vermiyor (kafenin internet IP'si değişmiş olabilir).
                    var ip = System.Text.RegularExpressions.Regex.Match(Convert.ToString(msg) ?? "", @"from\s+([0-9a-fA-F\.:]+)");
                    throw new IcafeAuthError(ip.Success
                        ? string.Format("iCafeCloud API anahtarı bu IP'den yetkisiz ({0}); kafenin internet IP'si değişmiş olabilir.", ip.Groups[1].Value)
                        : "iCafeCloud yetki hatası: " + msg);
                }
                throw new Exception(string.Format("iCafeCloud {0}: {1}", code, msg));
            }
            object data;
            result.TryGetValue("data", out data);
            return data;
        }

        static IEnumerable<Dictionary<string, object>> AsRows(object data)
        {
            var dict = data as Dictionary<string, object>;
            if (dict != null)
            {
                foreach (var key in new[] { "data", "products", "list", "items", "pcs" })
                    if (dict.ContainsKey(key)) return AsRows(dict[key]);
                if (dict.ContainsKey("pc_name") || dict.ContainsKey("product_id")) return new[] { dict };
                // { "PC01": {...}, "PC02": {...} } biçimindeki yanıtlar
                if (dict.Count > 0 && dict.Values.All(v => v is Dictionary<string, object>))
                    return dict.Values.Cast<Dictionary<string, object>>().ToList();
                return new List<Dictionary<string, object>>();
            }
            var arr = data as object[];
            if (arr == null) return new List<Dictionary<string, object>>();
            return arr.OfType<Dictionary<string, object>>();
        }

        static string Pick(Dictionary<string, object> row, params string[] keys)
        {
            foreach (var k in keys)
            {
                object v;
                if (row.TryGetValue(k, out v) && v != null && Convert.ToString(v, CultureInfo.InvariantCulture) != "")
                    return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return null;
        }

        static object IcafePcs()
        {
            var rows = AsRows(IcafeCall("GET", "pcs", null));
            return rows.Select(r => new Dictionary<string, object>
            {
                { "name", Pick(r, "pc_name") },
                { "area", Pick(r, "pc_area_name") },
                { "inUse", Pick(r, "pc_in_using") == "1" },
                { "member", Pick(r, "status_member_account") },
            }).Where(r => r["name"] != null).ToList();
        }

        static object IcafeImportProducts()
        {
            var imported = new List<Dictionary<string, object>>();
            var seen = new HashSet<string>();
            List<string> sampleKeys = null;
            for (int page = 1; page <= 50; page++)
            {
                var rows = AsRows(IcafeCall("GET", "products?page=" + page, null)).ToList();
                if (rows.Count == 0) break;
                if (sampleKeys == null) sampleKeys = rows[0].Keys.ToList();
                int fresh = 0;
                foreach (var r in rows)
                {
                    string id = Pick(r, "product_id", "id");
                    if (id == null || !seen.Add(id)) continue;
                    fresh++;
                    imported.Add(r);
                }
                if (fresh == 0) break;
            }

            int added = 0, updated = 0;
            lock (Sync)
            {
                foreach (var r in imported)
                {
                    string id = Pick(r, "product_id", "id");
                    string name = Pick(r, "product_name", "name", "title");
                    string priceText = Pick(r, "product_price", "price", "product_sale_price");
                    string group = Pick(r, "product_group_name", "group_name");
                    if (name == null) continue;
                    decimal price;
                    decimal.TryParse(priceText ?? "0", NumberStyles.Any, CultureInfo.InvariantCulture, out price);
                    var existing = Db.Products.FirstOrDefault(p => p.IcafeProductId == id);
                    if (existing == null)
                    {
                        var np = new Product { Id = NewId(), Name = ProductText.Title(name), Price = price, Category = ProductText.Title(group ?? "iCafe"), IcafeProductId = id };
                        np.Subcategory = ProductText.SuggestSubcategory(np.Name, np.Category);
                        Db.Products.Add(np);
                        added++;
                    }
                    else
                    {
                        existing.Name = ProductText.Title(name);
                        existing.Price = price;
                        updated++;
                    }
                }
                Save();
            }
            Log(string.Format("iCafe ürün aktarımı: {0} yeni, {1} güncellendi", added, updated));
            return new Dictionary<string, object>
            {
                { "added", added }, { "updated", updated },
                { "fields", sampleKeys ?? new List<string>() },
            };
        }

        // Seçilen iCafe PC'lerini (ör. simülatör bilgisayarları) seçilen bölüme istasyon olarak ekler.
        static object IcafeImportPcs(Dictionary<string, object> b)
        {
            var names = List(b, "names")
                .Select(n => Convert.ToString(n).Trim()).Where(n => n != "").Distinct().ToList();
            if (names.Count == 0) throw new UserError("Eklenecek PC seçin.");
            string typeKey = S(b, "type") ?? "sim";
            int added = 0;
            lock (Sync)
            {
                var type = Db.Settings.StationTypes.FirstOrDefault(t => t.Key == typeKey);
                if (type == null) throw new UserError("Bölüm bulunamadı.");
                foreach (var name in names)
                {
                    if (Db.Stations.Any(s => string.Equals(s.IcafePcName, name, StringComparison.OrdinalIgnoreCase))) continue;
                    Db.Stations.Add(new Station { Id = NewId(), Name = name, Type = type.Key, IcafePcName = name });
                    added++;
                }
                Save();
                Log(string.Format("iCafe'den {0} PC {1} bölümüne eklendi", added, type.Name));
            }
            return new Dictionary<string, object> { { "added", added } };
        }

        // Satış onaylanınca ürünleri iCafeCloud'a misafir siparişi olarak işler;
        // böylece stok ve iCafe raporları da güncel kalır.
        static void IcafeSyncSale(Sale sale)
        {
            var ic = Db.Settings.Icafe;
            var items = sale.Items.Where(i => !string.IsNullOrEmpty(i.IcafeProductId)).ToList();
            if (!ic.Enabled || !ic.SendOrders || items.Count == 0) return;
            int ok = 0;
            var errors = new List<string>();
            foreach (var item in items)
            {
                try
                {
                    IcafeCall("POST", "orders", new Dictionary<string, object>
                    {
                        { "product_id", item.IcafeProductId },
                        { "order_item_qty", item.Qty },
                        { "order_payment_method", MainMethod(sale) == "card" ? 2 : 0 },
                        { "order_status", 2 },
                    });
                    ok++;
                }
                catch (Exception e) { errors.Add(item.Name + ": " + e.Message); }
            }
            lock (Sync)
            {
                sale.IcafeSync = errors.Count == 0 ? string.Format("{0} ürün iCafe'ye işlendi", ok)
                    : string.Format("{0}/{1} işlendi. {2}", ok, items.Count, string.Join("; ", errors));
                Save();
            }
            if (errors.Count > 0) Log("iCafe sipariş hatası: " + string.Join("; ", errors));
        }

        // ---------- İstek işleme ----------

        static void Handle(HttpListenerContext ctx)
        {
            try
            {
                string path = ctx.Request.Url.AbsolutePath;
                if (path == "/vnc-ws")
                {
                    VncBridge(ctx);
                    return;
                }
                if (path == "/vr-live")
                {
                    VrLive(ctx);
                    return;
                }
                if (path == "/vr-screen")
                {
                    ServeVrScreen(ctx);
                    return;
                }
                if (path == "/logo")
                {
                    ServeLogo(ctx.Response);
                    return;
                }
                if (path.StartsWith("/api/vault/"))
                {
                    // Şifre kasası yalnızca kasa bilgisayarının kendisinden ve bu uygulamanın sayfasından kullanılır.
                    string origin = ctx.Request.Headers["Origin"];
                    bool sameOrigin = string.IsNullOrEmpty(origin)
                        || string.Equals(origin.TrimEnd('/'), ctx.Request.Url.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
                    if (!ctx.Request.IsLocal || !sameOrigin || ctx.Request.HttpMethod != "POST")
                    {
                        WriteJson(ctx.Response, 403, new Dictionary<string, object> { { "error", "Şifre kasası yalnızca kasa bilgisayarından açılabilir." } });
                        return;
                    }
                    var vbody = ReadBody(ctx.Request);
                    object vresult = Vault.Api(path.Substring(11), vbody, ctx.Request.Headers["X-Vault-Token"]);
                    WriteJson(ctx.Response, 200, vresult ?? new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path.StartsWith("/api/guncelleme/"))
                {
                    // Güncelleme anahtarı ve durumu yalnızca kasa bilgisayarının kendisinden, bu uygulamanın sayfasından.
                    string uorigin = ctx.Request.Headers["Origin"];
                    bool usame = string.IsNullOrEmpty(uorigin)
                        || string.Equals(uorigin.TrimEnd('/'), ctx.Request.Url.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
                    if (!ctx.Request.IsLocal || !usame || ctx.Request.HttpMethod != "POST")
                    {
                        WriteJson(ctx.Response, 403, new Dictionary<string, object> { { "error", "Güncelleme ayarları yalnızca kasa bilgisayarından açılabilir." } });
                        return;
                    }
                    WriteJson(ctx.Response, 200, UpdateApi(path.Substring(16), ReadBody(ctx.Request)));
                    return;
                }
                if (path.StartsWith("/api/admin/"))
                {
                    // Yönetim kilidi (Dashboard, Raporlar, Gelir-Gider, Ayarlar): yalnızca bu uygulamanın sayfasından, POST ile.
                    string aorigin = ctx.Request.Headers["Origin"];
                    bool asame = string.IsNullOrEmpty(aorigin)
                        || string.Equals(aorigin.TrimEnd('/'), ctx.Request.Url.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
                    if (!asame || ctx.Request.HttpMethod != "POST")
                    {
                        WriteJson(ctx.Response, 403, new Dictionary<string, object> { { "error", "İzin verilmedi." } });
                        return;
                    }
                    object aresult = AdminLock.Api(path.Substring(11), ReadBody(ctx.Request), ctx.Request.Headers["X-Admin-Token"]);
                    WriteJson(ctx.Response, 200, aresult ?? new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path.StartsWith("/api/") && AdminLock.IsProtected(path.Substring(5)) && !AdminLock.Allowed(ctx.Request.Headers["X-Admin-Token"]))
                {
                    WriteJson(ctx.Response, 401, new Dictionary<string, object> { { "error", "Yönetim kilitli. Yönetim düğmesinden şifreyi girin." }, { "adminLocked", true } });
                    return;
                }
                if (path.StartsWith("/api/"))
                {
                    var body = ReadBody(ctx.Request);
                    object result = Api(ctx.Request.HttpMethod, path.Substring(5), body, ctx.Request.QueryString);
                    WriteJson(ctx.Response, 200, result ?? new Dictionary<string, object> { { "ok", true } });
                }
                else ServeStatic(ctx, path);
            }
            catch (UserError e)
            {
                WriteJson(ctx.Response, 400, new Dictionary<string, object> { { "error", e.Message } });
            }
            catch (Exception e)
            {
                Console.WriteLine("Istek hatasi: " + e);
                try { WriteJson(ctx.Response, 500, new Dictionary<string, object> { { "error", e.Message } }); }
                catch { }
            }
        }

        // Tarayıcıdaki uzaktan bağlantı (noVNC) ile PC'deki VNC sunucusu arasında köprü: WebSocket ↔ TCP 5900.
        // iCafe panelindeki "Remote control" gibi tarayıcıdan bağlanmayı sağlar; cihazlara program kurmak gerekmez.
        static void VncBridge(HttpListenerContext ctx)
        {
            string name = ctx.Request.QueryString["pc"] ?? "";
            if (!ctx.Request.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                ctx.Response.Close();
                return;
            }
            string ip;
            var tcp = new TcpClient();
            try
            {
                ip = PcAdmin.ResolveIp(name);
                var connect = tcp.BeginConnect(ip, Icafe.VncPort > 0 ? Icafe.VncPort : 5900, null, null);
                if (!connect.AsyncWaitHandle.WaitOne(4000) || !tcp.Connected)
                    throw new UserError(string.Format("{0} ({1}) VNC portuna bağlanılamadı.", name, ip));
                tcp.EndConnect(connect);
            }
            catch (Exception e)
            {
                tcp.Close();
                Log("Uzaktan bağlantı kurulamadı: " + e.Message);
                // Hata, tarayıcıya WebSocket kapanış sebebi olarak iletilir.
                try
                {
                    var failed = ctx.AcceptWebSocketAsync(null).Result.WebSocket;
                    string reason = e.Message.Length > 120 ? e.Message.Substring(0, 120) : e.Message;
                    failed.CloseAsync(WebSocketCloseStatus.EndpointUnavailable, reason, CancellationToken.None).Wait(2000);
                }
                catch { }
                return;
            }

            string protocol = null;
            string requested = ctx.Request.Headers["Sec-WebSocket-Protocol"];
            if (requested != null && requested.Split(',').Select(p => p.Trim()).Contains("binary")) protocol = "binary";
            WebSocket ws = ctx.AcceptWebSocketAsync(protocol).Result.WebSocket;
            Log(string.Format("Uzaktan bağlantı açıldı (tarayıcı): {0} ({1})", name, ip));
            var stream = tcp.GetStream();

            var toPc = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await stream.WriteAsync(buffer, 0, r.Count);
                }
            });
            var toBrowser = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                int n;
                while ((n = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    await ws.SendAsync(new ArraySegment<byte>(buffer, 0, n), WebSocketMessageType.Binary, true, CancellationToken.None);
            });
            try { Task.WaitAny(toPc, toBrowser); }
            catch { }
            try { ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); }
            catch { }
            tcp.Close();
            Log(string.Format("Uzaktan bağlantı kapandı: {0}", name));
        }

        static Dictionary<string, object> ReadBody(HttpListenerRequest req)
        {
            if (!req.HasEntityBody) return new Dictionary<string, object>();
            using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
            {
                string text = reader.ReadToEnd();
                if (string.IsNullOrWhiteSpace(text)) return new Dictionary<string, object>();
                return Json.Deserialize<Dictionary<string, object>>(text);
            }
        }

        static void WriteJson(HttpListenerResponse resp, int status, object value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(value));
            resp.StatusCode = status;
            resp.ContentType = "application/json; charset=utf-8";
            resp.Headers["Cache-Control"] = "no-store";
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        }

        static readonly Dictionary<string, string> Mime = new Dictionary<string, string>
        {
            { ".html", "text/html; charset=utf-8" }, { ".js", "text/javascript; charset=utf-8" },
            { ".css", "text/css; charset=utf-8" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" },
            { ".ico", "image/x-icon" }, { ".json", "application/json" },
        };

        static void ServeStatic(HttpListenerContext ctx, string path)
        {
            string rel = path == "/" ? "index.html" : Uri.UnescapeDataString(path.TrimStart('/'));
            string full = Path.GetFullPath(Path.Combine(PublicDir, rel));
            var resp = ctx.Response;
            if (!full.StartsWith(PublicDir, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                resp.StatusCode = 404;
                resp.Close();
                return;
            }
            string type;
            byte[] bytes = File.ReadAllBytes(full);
            resp.ContentType = Mime.TryGetValue(Path.GetExtension(full).ToLowerInvariant(), out type) ? type : "application/octet-stream";
            resp.Headers["Cache-Control"] = "no-cache";
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        }

        static string S(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        static decimal D(Dictionary<string, object> d, string key, decimal def)
        {
            string s = S(d, key);
            decimal r;
            return s != null && decimal.TryParse(s.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out r) ? r : def;
        }

        static int I(Dictionary<string, object> d, string key, int def)
        {
            return (int)D(d, key, def);
        }

        static List<string> Names(Dictionary<string, object> b)
        {
            var names = List(b, "names").Select(n => Convert.ToString(n).Trim()).Where(n => n != "").Distinct().ToList();
            if (names.Count == 0) throw new UserError("PC seçin.");
            return names;
        }

        // İstek gövdesindeki diziler ArrayList veya object[] olarak gelebilir.
        static List<object> List(Dictionary<string, object> d, string key)
        {
            object v;
            var items = d.TryGetValue(key, out v) ? v as System.Collections.IEnumerable : null;
            return items == null || v is string ? new List<object>() : items.Cast<object>().ToList();
        }

        static object Api(string method, string route, Dictionary<string, object> b, System.Collections.Specialized.NameValueCollection q)
        {
            // Ağ çağrısı yapan uçlar kilit dışında çalışır.
            if (route.StartsWith("vr/")) return VrApi(route, b);
            switch (route)
            {
                case "logo/save": return SaveLogo(S(b, "data"));
                case "logo/delete":
                    if (File.Exists(LogoFile)) { File.Delete(LogoFile); Log("Logo kaldırıldı"); }
                    return new Dictionary<string, object> { { "logo", "" } };
                case "icafe/pcs": return IcafePcs();
                case "icafe/import-products": return IcafeImportProducts();
                case "icafe/import-pcs": return IcafeImportPcs(b);
                case "pcs/list": return PcAdmin.List();
                case "pcs/debug": return PcAdmin.Debug(q["name"]);
                case "pcs/power": return PcAdmin.Power(Names(b), S(b, "type"));
                case "pcs/lock": return PcAdmin.LoginLock(Names(b), S(b, "locked") == "True");
                case "pcs/outoforder": return PcAdmin.OutOfOrder(Names(b), S(b, "enabled") == "True");
                case "pcs/message": return PcAdmin.Message(S(b, "name"), S(b, "member"), S(b, "message"));
                case "pcs/remote": return PcAdmin.Remote(S(b, "name"));
                case "pcs/remote-check": return PcAdmin.RemoteCheck(S(b, "name"));
                case "pcs/remote-link": return PcAdmin.RemoteLink(S(b, "name"));
                case "pcs/super":
                    {
                        var ids = new List<long>();
                        foreach (var x in List(b, "deviceIds")) { long v; if (x != null && long.TryParse(x.ToString(), out v)) ids.Add(v); }
                        return PcAdmin.SuperClient(S(b, "name"), S(b, "enable") == "True", ids, S(b, "description"));
                    }
                case "pcs/session": return PcAdmin.Session(b);
                case "pcs/offers": return PcAdmin.Offers(S(b, "name"));
                case "pcs/history": return PcAdmin.History(S(b, "name"));
                case "licenses": return PcAdmin.Licenses();
                case "licenses/unlock": return PcAdmin.Unlock(S(b, "poolId"), S(b, "account"));
                case "licenses/unlock-pc": return PcAdmin.UnlockPc(S(b, "name"));
                case "icafe/test":
                    {
                        int count = AsRows(IcafeCall("GET", "pcs", null)).Count();
                        return new Dictionary<string, object> { { "message", string.Format("Bağlantı başarılı, {0} PC bulundu.", count) } };
                    }
                case "plug/test":
                    {
                        Station st;
                        lock (Sync) st = FindStation(S(b, "id"));
                        SetPlug(st, S(b, "on") == "True");
                        return null;
                    }
            }

            var actions = new List<Action>();
            object result;
            lock (Sync)
            {
                result = ApiLocked(route, b, q, actions);
            }
            RunAll(actions);
            return result;
        }

        static Station FindStation(string id)
        {
            var st = Db.Stations.FirstOrDefault(s => s.Id == id);
            if (st == null) throw new UserError("İstasyon bulunamadı.");
            return st;
        }

        static Session ActiveSession(Station st)
        {
            if (st.Session == null) throw new UserError(st.Name + " şu an boş.");
            if (st.Session.Closing) throw new UserError(st.Name + " için ödeme bekleniyor.");
            return st.Session;
        }

        static Tab FindTab(string id)
        {
            var tab = Db.Tabs.FirstOrDefault(t => t.Id == id);
            if (tab == null) throw new UserError("Adisyon bulunamadı.");
            return tab;
        }

        static object ApiLocked(string route, Dictionary<string, object> b, System.Collections.Specialized.NameValueCollection q, List<Action> actions)
        {
            long now = Now();
            object result = null;
            switch (route)
            {
                case "state":
                    return State(now);

                case "station/start":
                    {
                        var st = FindStation(S(b, "id"));
                        if (st.Session != null) throw new UserError(st.Name + " zaten açık.");
                        var rate = FindRate(st, S(b, "rateName"), S(b, "free") == "True");
                        var s = new Session
                        {
                            Id = NewId(), StartedAt = now,
                            MinimumMinutes = TypeOf(st).MinimumMinutes,
                            Mode = S(b, "mode") == "fixed" ? "fixed" : "open",
                            LimitMinutes = Math.Max(0, I(b, "minutes", 0)),
                            Free = S(b, "free") == "True",
                        };
                        if (s.Free) { s.Mode = "open"; s.Note = (S(b, "note") ?? "").Trim(); }
                        if (s.Mode == "fixed" && s.LimitMinutes <= 0) throw new UserError("Süre girin.");
                        // Kampanya otomatik uygulanır; kasiyer "Kampanyasız" seçerse uygulanmaz.
                        if (!s.Free && S(b, "noCampaign") != "True")
                        {
                            var camps = CampaignsFor(st, now);
                            if (camps.Count > 0) s.Campaigns = camps;
                        }
                        // Süreli oturumda seçilen süre ödenen süredir; bedava süre limite eklenir.
                        if (s.Mode == "fixed") s.LimitMinutes = TotalForPaid(s.Campaigns, s.LimitMinutes);
                        string pre = S(b, "prepay");
                        decimal preAmount = 0;
                        if (!s.Free && (pre == "cash" || pre == "card"))
                        {
                            if (s.Mode != "fixed") throw new UserError("Peşin ödeme yalnızca süreli oturumda alınır.");
                            preAmount = D(b, "prepayAmount", 0);
                            if (preAmount <= 0 && s.Mode == "fixed") preAmount = QuoteFixed(st, rate, s.LimitMinutes, now, s.Campaigns);
                            if (preAmount <= 0) throw new UserError("Peşin tutarı girin.");
                        }
                        ApplyRate(s, rate);
                        s.Path.Add(st.Name);
                        StartClock(s, now);
                        st.Session = s;
                        st.DeviceStatus = null;
                        bool free = s.Free;
                        actions.Add(delegate { DeviceStart(st, free); });
                        if (free) Log(string.Format("{0}: ücretsiz oturum başladı{1}", st.Name, s.Note == "" ? "" : " (" + s.Note + ")"));
                        else Log(string.Format("{0}: başladı ({1}{2}{3})", st.Name, rate.Name, s.Mode == "fixed" ? ", " + s.LimitMinutes + " dk" : "",
                            s.Campaigns != null ? ", kampanya: " + string.Join(" / ", s.Campaigns.Select(c => c.Name)) : ""));
                        if (preAmount > 0) AddPrepay(st, s, preAmount, pre, now);
                        break;
                    }

                case "station/quote":
                    {
                        var st = FindStation(S(b, "id"));
                        var rate = FindRate(st, S(b, "rateName"));
                        int minutes = Math.Max(1, I(b, "minutes", 60));
                        // session=True: açık oturumun kendi kampanyasıyla, verilen süre toplam süredir (Ücret alındı).
                        // Aksi halde: şimdi başlayacak oturum; verilen süre ödenen süredir, bedava süre üstüne eklenir.
                        List<SessionCampaign> camps;
                        int total;
                        if (S(b, "session") == "True" && st.Session != null) { camps = st.Session.Campaigns; total = minutes; }
                        else { camps = S(b, "noCampaign") == "True" ? null : CampaignsFor(st, now); total = TotalForPaid(camps, minutes); }
                        SessionCampaign best;
                        int bonus = BestFree(camps, total, out best);
                        result = new Dictionary<string, object>
                        {
                            { "amount", QuoteFixed(st, rate, total, now, camps) }, { "total", total }, { "bonus", bonus },
                            { "campaign", best != null ? best.Name : null },
                            { "campaigns", (camps ?? new List<SessionCampaign>()).Select(c => c.Name).ToList() },
                        };
                        break;
                    }

                case "station/prepay":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (s.Free) throw new UserError("Ücretsiz oturumda peşin ödeme alınmaz.");
                        if (s.Mode != "fixed") throw new UserError("Süresiz oturuma peşin ödeme alınmaz; önce süre ekleyin.");
                        AddPrepay(st, s, D(b, "amount", 0), S(b, "method"), now);
                        break;
                    }

                case "station/pause":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (!Running(s)) break;
                        StopClock(s, now);
                        actions.Add(delegate { DeviceHold(st, false); });
                        Log(st.Name + ": duraklatıldı");
                        break;
                    }

                case "station/resume":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (Running(s)) break;
                        if (s.Mode == "fixed" && ElapsedMs(s, now) >= s.LimitMinutes * 60000L)
                            throw new UserError("Süre doldu, önce süre ekleyin.");
                        StartClock(s, now);
                        s.Expired = false;
                        actions.Add(delegate { DeviceResume(st); });
                        Log(st.Name + ": devam ediyor");
                        break;
                    }

                case "station/rate":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        var rate = FindRate(st, S(b, "rateName"));
                        ApplyRate(s, rate);
                        if (Running(s)) { StopClock(s, now); StartClock(s, now); }
                        Log(string.Format("{0}: tarife {1}", st.Name, rate.Name));
                        break;
                    }

                // Yanlışlıkla ücretsiz (hazırlık/test) açılan oturumu ücretliye çevirir.
                // from=start: baştan itibaren seçilen tarifeyle ücretlendirilir; from=now: ücret şu andan başlar.
                // Ücretsiz dönemde eklenen ürünler normal satış olarak hesapta kalır. iCafe'deki oturuma dokunulmaz.
                case "station/to-paid":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (!s.Free) throw new UserError(st.Name + " oturumu zaten ücretli.");
                        var rate = FindRate(st, S(b, "rateName"));
                        bool fromStart = S(b, "from") != "now";
                        s.Free = false;
                        s.Note = null;
                        if (S(b, "noCampaign") != "True") { var camps = CampaignsFor(st, s.StartedAt); if (camps.Count > 0) s.Campaigns = camps; }
                        ApplyRate(s, rate);
                        if (fromStart)
                        {
                            foreach (var g in s.Segments)
                            {
                                g.RateName = rate.Name; g.Hourly = rate.Hourly;
                                g.Steps = s.Steps.Select(x => new PriceStep { UpTo = x.UpTo, Price = x.Price }).ToList();
                            }
                        }
                        else
                        {
                            bool wasRunning = Running(s);
                            s.Segments.Clear();
                            s.StartedAt = now;
                            if (wasRunning) StartClock(s, now);
                        }
                        Log(string.Format("{0}: ücretsiz oturum ücretliye çevrildi ({1}, {2})", st.Name, rate.Name, fromStart ? "baştan itibaren" : "şu andan itibaren"));
                        break;
                    }

                case "station/addtime":
                    {
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        int minutes = I(b, "minutes", 0);
                        if (minutes == 0) throw new UserError("Dakika girin.");
                        if (s.Mode != "fixed")
                        {
                            // Açık oturuma süre eklemek, oturumu süreli hale getirir.
                            s.Mode = "fixed";
                            s.LimitMinutes = (int)Math.Ceiling(ElapsedMs(s, now) / 60000m);
                        }
                        if (s.Campaigns != null && s.Campaigns.Count > 0)
                        {
                            // Kampanyalı oturumda eklenen süre ödenen süreye eklenir; bedava süre yeniden hesaplanır.
                            int paid = Math.Max(1, PaidOfTotal(s.Campaigns, s.LimitMinutes) + minutes);
                            s.LimitMinutes = TotalForPaid(s.Campaigns, paid);
                        }
                        else s.LimitMinutes = Math.Max(1, s.LimitMinutes + minutes);
                        if (s.Expired && ElapsedMs(s, now) < s.LimitMinutes * 60000L)
                        {
                            s.Expired = false;
                            StartClock(s, now);
                            actions.Add(delegate { DeviceResume(st); });
                        }
                        Log(string.Format("{0}: {1:+0;-0} dk süre", st.Name, minutes));
                        break;
                    }

                case "station/open":
                    {
                        // Süreli oturumu açık (süresiz) hale getirir.
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (PrepaidTotal(s) > 0) throw new UserError("Peşin ödenen oturum süresiz yapılamaz; süre ekleyin.");
                        s.Mode = "open";
                        if (s.Expired) { s.Expired = false; StartClock(s, now); actions.Add(delegate { DeviceResume(st); }); }
                        break;
                    }

                case "station/backdate":
                    {
                        // Cihaz geç başlatıldıysa başlangıç, müşterinin geldiği saate çekilir (eksi dakika: ileri alınır).
                        // Ücret tarifeyle yeniden hesaplanır; süreli oturumda kalan süre de buna göre azalır.
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (s.Free) throw new UserError("Ücretsiz oturumda başlangıç değiştirilmez; önce ücretliye çevirin.");
                        int minutes = I(b, "minutes", 0);
                        if (minutes == 0) throw new UserError("Kaç dakika önce başladığını girin.");
                        if (minutes > 600) throw new UserError("En fazla 10 saat geriye alınabilir.");
                        if (s.Segments.Count == 0) throw new UserError("Oturumun süresi yok.");
                        var first = s.Segments[0];
                        long newStart = first.Start - minutes * 60000L;
                        long firstEnd = first.End > 0 ? first.End : now;
                        if (newStart >= firstEnd - 60000L) throw new UserError("Başlangıç bu kadar ileri alınamaz.");
                        first.Start = newStart;
                        s.StartedAt -= minutes * 60000L;
                        Log(string.Format("{0}: başlangıç {1} dk {2} alındı ({3})", st.Name, Math.Abs(minutes), minutes > 0 ? "geriye" : "ileri",
                            DateTimeOffset.FromUnixTimeMilliseconds(s.StartedAt).ToLocalTime().ToString("HH:mm")));
                        break;
                    }

                case "station/free-end":
                    {
                        // Ücretsiz oturumu bitir: ciroya yazılmaz; ürün aldıysa personel tüketimi olarak stoktan düşer.
                        var st = FindStation(S(b, "id"));
                        var s = ActiveSession(st);
                        if (!s.Free) throw new UserError("Bu oturum ücretli; Hesap al ile kapatın.");
                        int minutes = (int)Math.Ceiling(ElapsedMs(s, now) / 60000m);
                        string who = "Hazırlık: " + st.Name + (string.IsNullOrEmpty(s.Note) ? "" : " · " + s.Note);
                        decimal itemsCost = 0;
                        foreach (var item in s.Items)
                        {
                            var product = Db.Products.FirstOrDefault(x => x.Id == item.ProductId);
                            if (product == null) continue;
                            if (product.TrackStock) product.Stock -= item.Qty;
                            itemsCost += item.Qty * product.Cost;
                            AddStockMove(new StockMove
                            {
                                At = now, ProductId = product.Id, Name = product.Name, Kind = "staff",
                                Qty = -item.Qty, Balance = product.Stock, UnitCost = product.Cost, Note = who,
                            });
                        }
                        Db.FreeSessions.Add(new FreeSession { At = now, StartedAt = s.StartedAt, Station = st.Name, Minutes = minutes, Note = s.Note, ItemsCost = itemsCost });
                        if (Db.FreeSessions.Count > 2000) Db.FreeSessions.RemoveRange(0, Db.FreeSessions.Count - 2000);
                        Log(string.Format("{0}: ücretsiz oturum bitti ({1} dk{2})", st.Name, minutes, s.Items.Count > 0 ? ", ürünler personel tüketimi" : ""));
                        st.Session = null;
                        actions.Add(delegate { DeviceClose(st, null); });
                        break;
                    }

                case "station/cancel":
                    {
                        var st = FindStation(S(b, "id"));
                        if (st.Session == null) break;
                        if (st.Session.Closing) throw new UserError("Önce bekleyen ödemeyi iptal edin.");
                        var s = st.Session;
                        // İptal: ücret alınmaz, ürünler stoktan düşmez. Peşin alındıysa istenirse iade kaydı (eksi satış) yazılır.
                        decimal prepaid = PrepaidTotal(s), refunded = 0;
                        if (prepaid > 0 && S(b, "refund") == "True")
                        {
                            foreach (var p in s.Prepaid)
                            {
                                Db.Sales.Add(new Sale
                                {
                                    Id = NewId(), At = now, Kind = "refund", SourceId = st.Id, Label = st.Name + " · peşin iade",
                                    Total = -p.Amount, Method = p.Method, PosMode = "manual", PosStatus = "approved",
                                });
                                refunded += p.Amount;
                            }
                        }
                        int cmin;
                        decimal due = s.Free ? 0 : TimeCost(s, now, out cmin) + ItemsTotal(s.Items);
                        string reason = (S(b, "reason") ?? "").Trim();
                        Db.CancelledSessions.Add(new CancelledSession
                        {
                            At = now, StartedAt = s.StartedAt, Station = st.Name,
                            Minutes = (int)Math.Ceiling(ElapsedMs(s, now) / 60000m), Due = due,
                            Prepaid = prepaid, Refunded = refunded, Reason = reason == "" ? null : reason,
                            Items = s.Items.Count == 0 ? null : string.Join(", ", s.Items.Select(i => i.Qty + "× " + i.Name)),
                        });
                        if (Db.CancelledSessions.Count > 2000) Db.CancelledSessions.RemoveRange(0, Db.CancelledSessions.Count - 2000);
                        Log(string.Format("{0}: oturum iptal edildi ({1} dk{2}{3})", st.Name, ElapsedMs(s, now) / 60000,
                            reason == "" ? "" : ", " + reason, refunded > 0 ? string.Format(", {0:0.00} TL peşin iade", refunded) : ""));
                        st.Session = null;
                        actions.Add(delegate { DeviceClose(st, null); });
                        break;
                    }

                case "station/move":
                    {
                        var from = FindStation(S(b, "id"));
                        var to = FindStation(S(b, "to"));
                        var s = ActiveSession(from);
                        if (to.Session != null) throw new UserError(to.Name + " dolu.");
                        if (to.Id == from.Id) throw new UserError("Farklı bir istasyon seçin.");

                        // Hesap kapanmadan geçiş: önceki süre kendi tarifesiyle hesapta kalır,
                        // ürünler taşınır, yeni istasyonda yeni tarifeyle saat işlemeye başlar.
                        StopClock(s, now);
                        var rate = FindRate(to, S(b, "rateName") ?? s.RateName, s.Free);
                        ApplyRate(s, rate);
                        string mode = S(b, "mode");
                        int playedMinutes = (int)Math.Ceiling(ElapsedMs(s, now) / 60000m);
                        if (mode == "fixed")
                        {
                            int minutes = I(b, "minutes", 0);
                            if (minutes <= 0) throw new UserError("Yeni istasyon için süre girin.");
                            s.Mode = "fixed";
                            s.LimitMinutes = s.Campaigns != null && s.Campaigns.Count > 0
                                ? TotalForPaid(s.Campaigns, PaidOfTotal(s.Campaigns, playedMinutes) + minutes)
                                : playedMinutes + minutes;
                        }
                        else if (mode == "open") { if (PrepaidTotal(s) > 0) throw new UserError("Peşin ödenen oturum süresiz yapılamaz; süreli devam edin."); s.Mode = "open"; }
                        if (s.Mode == "fixed" && ElapsedMs(s, now) >= s.LimitMinutes * 60000L)
                            throw new UserError("Süre dolmuş. Yeni istasyon için süre seçin veya süresiz yapın.");
                        s.Expired = false;
                        s.MinimumMinutes = Math.Max(s.MinimumMinutes, TypeOf(to).MinimumMinutes);
                        if (s.Path.Count == 0) s.Path.Add(from.Name);
                        s.Path.Add(to.Name);
                        StartClock(s, now);
                        to.Session = s;
                        to.DeviceStatus = null;
                        from.Session = null;
                        // Eski istasyon boşalır (iCafe PC'si ise iCafe oturumu kapatılır), yenisi açılır.
                        bool movedFree = s.Free;
                        actions.Add(delegate { DeviceClose(from, movedFree ? null : "cash"); DeviceStart(to, movedFree); });
                        Log(string.Format("{0} -> {1} geçti ({2}, hesap birlikte)", from.Name, to.Name, rate.Name));
                        break;
                    }

                case "station/merge":
                    {
                        // Dolu bir istasyona hesap birleştirme (ör. iki simülatör müşterisi aynı PlayStation'a geçti):
                        // kaynaktaki süre o ana kadar kendi tarifesiyle hesaplanıp hedefin hesabına eklenir,
                        // ürünler ve peşin ödemeler de taşınır; kaynak istasyon boşalır.
                        var from = FindStation(S(b, "id"));
                        var to = FindStation(S(b, "to"));
                        if (to.Id == from.Id) throw new UserError("Farklı bir istasyon seçin.");
                        var s = ActiveSession(from);
                        if (to.Session == null) throw new UserError(to.Name + " boş; hesap taşımak için normal geçişi kullanın.");
                        var t = ActiveSession(to);
                        if (s.Free || t.Free) throw new UserError("Ücretsiz (hazırlık) oturumu birleştirilemez.");
                        StopClock(s, now);
                        int m;
                        decimal cost = TimeCostOwn(s, now, out m);
                        if (t.Carried == null) t.Carried = new List<CarriedPart>();
                        t.Carried.Add(new CarriedPart
                        {
                            Label = s.Path.Count > 1 ? string.Join(" → ", s.Path) : from.Name,
                            RateName = s.RateName, StartedAt = s.StartedAt, Minutes = m, TimeCost = cost,
                            Parts = SegmentParts(s, from.Name, now),
                        });
                        if (s.Carried != null) t.Carried.AddRange(s.Carried);
                        foreach (var item in s.Items)
                        {
                            var same = t.Items.FirstOrDefault(x => x.ProductId == item.ProductId && x.Price == item.Price);
                            if (same != null) same.Qty += item.Qty; else t.Items.Add(item);
                        }
                        if (s.Prepaid != null && s.Prepaid.Count > 0)
                        {
                            if (t.Prepaid == null) t.Prepaid = new List<Prepayment>();
                            t.Prepaid.AddRange(s.Prepaid);
                        }
                        from.Session = null;
                        from.DeviceStatus = null;
                        actions.Add(delegate { DeviceClose(from, "cash"); });
                        Log(string.Format("{0} hesabı {1} hesabına eklendi ({2} dk, {3:0.00} TL süre)", from.Name, to.Name, m, cost));
                        break;
                    }

                case "items/add":
                    {
                        List<LineItem> items;
                        if (S(b, "target") == "station") items = ActiveSession(FindStation(S(b, "id"))).Items;
                        else
                        {
                            var tab = FindTab(S(b, "id"));
                            if (tab.Closing) throw new UserError("Bu adisyon için ödeme bekleniyor.");
                            items = tab.Items;
                        }
                        // Ek tutar: açıklama + tutar (ör. "Dünkü eksik ödeme"). Ürün değildir, stoktan düşmez.
                        if (string.IsNullOrEmpty(S(b, "productId")))
                        {
                            items.Add(CustomLine(S(b, "name"), D(b, "price", 0)));
                            break;
                        }
                        int qty = I(b, "qty", 1);
                        var product = Db.Products.FirstOrDefault(p => p.Id == S(b, "productId"));
                        if (product == null)
                        {
                            // Ek tutar satırı yalnızca silinebilir (adet artırılamaz).
                            var custom = items.FirstOrDefault(i => i.Custom && i.ProductId == S(b, "productId"));
                            if (custom == null) throw new UserError("Ürün bulunamadı.");
                            if (qty < 0) items.Remove(custom);
                            break;
                        }
                        var line = items.FirstOrDefault(i => i.ProductId == product.Id);
                        if (line == null)
                        {
                            if (qty <= 0) break;
                            line = new LineItem { ProductId = product.Id, Name = product.Name, Price = product.Price, Cost = product.Cost, IcafeProductId = product.IcafeProductId };
                            items.Add(line);
                        }
                        line.Qty += qty;
                        if (line.Qty <= 0) items.Remove(line);
                        break;
                    }

                case "tab/create":
                    {
                        string label = (S(b, "label") ?? "").Trim();
                        string pc = (S(b, "pcName") ?? "").Trim();
                        if (label == "" && pc == "") throw new UserError("Adisyon adı veya PC seçin.");
                        var tab = new Tab { Id = NewId(), Label = label == "" ? pc : label, PcName = pc, CreatedAt = now };
                        Db.Tabs.Add(tab);
                        result = tab;
                        break;
                    }

                case "tab/delete":
                    {
                        var tab = FindTab(S(b, "id"));
                        if (tab.Closing) throw new UserError("Önce bekleyen ödemeyi iptal edin.");
                        Db.Tabs.Remove(tab);
                        Log(string.Format("Adisyon silindi: {0} ({1} ürün)", tab.Label, tab.Items.Sum(i => i.Qty)));
                        break;
                    }

                case "checkout":
                    result = Checkout(b, now, actions);
                    break;

                case "payment/confirm":
                    {
                        var p = Db.Payments.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (p == null) throw new UserError("Ödeme bulunamadı.");
                        FinishPayment(p, S(b, "posRef"), now, actions);
                        result = p.Sale;
                        break;
                    }

                // Bekleyen ödemenin şekli (kart/nakit) değiştirilir.
                case "payment/method":
                    {
                        var p = Db.Payments.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (p == null) throw new UserError("Ödeme bulunamadı.");
                        if (p.Status == "sent") throw new UserError("Tutar POS cihazına gönderildi; önce ödemeyi iptal edin.");
                        string m = S(b, "method");
                        SetMethod(p.Sale, m, D(b, "cash", 0));
                        if (p.Sale.Method == "cash") p.Sale.PosMode = "manual";
                        break;
                    }

                // Tamamlanmış satışın ödeme şekli düzeltilir (yanlış seçilen kart/nakit). Değişiklik satışın notuna ve kayda yazılır.
                // iCafe'ye gönderilmiş kayıt değişmez.
                case "sales/method":
                    {
                        var sale = Db.Sales.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (sale == null) throw new UserError("Satış bulunamadı.");
                        string before = MethodText(sale), oldM = sale.Method; decimal oldCash = sale.CashAmount;
                        SetMethod(sale, S(b, "method"), D(b, "cash", 0));
                        if (sale.Method == oldM && sale.CashAmount == oldCash) break;
                        string from = before, to = MethodText(sale);
                        string note = string.Format("Ödeme şekli düzeltildi: {0} → {1} ({2:dd.MM HH:mm})", from, to, DateTime.Now);
                        sale.Note = string.IsNullOrEmpty(sale.Note) ? note : sale.Note + " · " + note;
                        Log(string.Format("{0} {1:0.00} TL: ödeme şekli {2} → {3}", sale.Label, sale.Total, from, to));
                        break;
                    }

                case "payment/cancel":
                    {
                        var p = Db.Payments.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (p == null) break;
                        Db.Payments.Remove(p);
                        ReleaseSource(p.Sale);
                        Log(string.Format("Ödeme iptal: {0} {1:0.00} TL", p.Sale.Label, p.Sale.Total));
                        break;
                    }

                case "payment/release":
                    {
                        // Kartta takılı kalan "Ödeme bekleniyor": bekleyen ödeme varsa iptal edilir, yoksa durum temizlenir.
                        string sid = S(b, "id"), kind = S(b, "kind") == "tab" ? "tab" : "station";
                        foreach (var p in Db.Payments.Where(x => x.Sale != null && x.Sale.Kind == kind && x.Sale.SourceId == sid).ToList())
                        {
                            Db.Payments.Remove(p);
                            Log(string.Format("Ödeme iptal: {0} {1:0.00} TL", p.Sale.Label, p.Sale.Total));
                        }
                        ReleaseSource(new Sale { Kind = kind, SourceId = sid });
                        break;
                    }

                case "sales":
                    return Sales(q["day"], q["from"], q["to"]);

                case "stats":
                    return Stats(q["from"], q["to"]);

                case "expenses":
                    return ExpenseList(q["month"]);

                case "expenses/save":
                    SaveExpense(b);
                    break;

                case "expenses/delete":
                    {
                        var e = Db.Expenses.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (e == null) throw new UserError("Gider bulunamadı.");
                        Db.Expenses.Remove(e);
                        Log(string.Format("Gider silindi: {0} {1} {2:0.00} TL", e.Day, e.Category, e.Amount));
                        break;
                    }

                case "expenses/copy-recurring":
                    return CopyRecurring(S(b, "month"));

                case "pnl":
                    return ProfitLoss(q["month"]);

                case "settings":
                    return new Dictionary<string, object>
                    {
                        { "settings", Db.Settings }, { "stations", Db.Stations }, { "products", Db.Products }, { "log", Db.Log },
                        { "panelPasswordSet", File.Exists(PanelKeyFile) }, { "logo", LogoVersion() },
                        { "listenPort", ListenPort }, { "portWarning", PortWarning },
                    };

                case "settings/save":
                    {
                        var st = Json.ConvertToType<Settings>(b["settings"]);
                        if (st.Icafe == null) st.Icafe = new IcafeSettings();
                        if (st.Odeal == null) st.Odeal = new OdealSettings();
                        if (st.Tv == null) st.Tv = Db.Settings.Tv ?? new TvSettings();
                        if (string.IsNullOrWhiteSpace(st.Tv.ClubSecret))
                            st.Tv.ClubSecret = Db.Settings.Tv != null && !string.IsNullOrWhiteSpace(Db.Settings.Tv.ClubSecret) ? Db.Settings.Tv.ClubSecret : NewClubSecret();
                        st.Tv.ClubSecret = st.Tv.ClubSecret.Trim();
                        st.Tv.AfterMinutes = Math.Max(1, Math.Min(30, st.Tv.AfterMinutes));
                        if (st.StationTypes == null || st.StationTypes.Count == 0) throw new UserError("En az bir bölüm gerekli.");
                        foreach (var t in st.StationTypes)
                        {
                            t.Name = (t.Name ?? "").Trim();
                            t.Category = string.IsNullOrWhiteSpace(t.Category) ? t.Name : t.Category.Trim();
                            if (t.Name == "") throw new UserError("Bölüm adı boş olamaz.");
                            if (string.IsNullOrEmpty(t.Key)) t.Key = NewId();
                            if (t.Rates == null || t.Rates.Count == 0) throw new UserError(t.Name + " için en az bir tarife girin.");
                            foreach (var r in t.Rates)
                            {
                                r.Name = (r.Name ?? "").Trim();
                                if (r.Name == "") throw new UserError(t.Name + " bölümünde adı boş tarife var.");
                                if (r.Hourly < 0) throw new UserError(t.Name + " / " + r.Name + ": ücret eksi olamaz.");
                                if (r.Steps == null) r.Steps = new List<PriceStep>();
                                r.Steps = r.Steps.Where(x => x.UpTo > 0).OrderBy(x => x.UpTo).ToList();
                                if (r.Steps.Select(x => x.UpTo).Distinct().Count() != r.Steps.Count)
                                    throw new UserError(t.Name + " / " + r.Name + ": aynı dakika iki kez yazılmış.");
                                if (r.Steps.Any(x => x.Price < 0)) throw new UserError(t.Name + " / " + r.Name + ": ücret eksi olamaz.");
                            }
                            if (t.Rates.Select(r => r.Name).Distinct().Count() != t.Rates.Count)
                                throw new UserError(t.Name + " bölümünde aynı adlı iki tarife var.");
                        }
                        if (st.StationTypes.Select(t => t.Key).Distinct().Count() != st.StationTypes.Count)
                            throw new UserError("Aynı bölüm iki kez tanımlı.");
                        foreach (var station in Db.Stations)
                            if (!st.StationTypes.Any(t => t.Key == station.Type))
                                throw new UserError(string.Format("Silinen bölümde istasyon var: {0}. Önce istasyonu silin veya başka bölüme alın.", station.Name));
                        Db.Settings = st;
                        // Boş parola kayıtlıyı korur; kullanıcı adı silinirse parola da silinir.
                        string panelPassword = b.ContainsKey("panelPassword") ? b["panelPassword"] as string : null;
                        if (string.IsNullOrWhiteSpace(st.Icafe.PanelUser)) { if (File.Exists(PanelKeyFile)) File.Delete(PanelKeyFile); }
                        else if (!string.IsNullOrEmpty(panelPassword)) SavePanelPassword(panelPassword);
                        Log("Ayarlar kaydedildi");
                        break;
                    }

                case "stations/save":
                    {
                        var list = Json.ConvertToType<List<Station>>(b["stations"]);
                        foreach (var old in Db.Stations.Where(o => o.Session != null))
                            if (!list.Any(n => n.Id == old.Id)) throw new UserError(old.Name + " açıkken silinemez.");
                        foreach (var st in list)
                        {
                            if (string.IsNullOrWhiteSpace(st.Name)) throw new UserError("İstasyon adı boş olamaz.");
                            if (!Db.Settings.StationTypes.Any(t => t.Key == st.Type)) throw new UserError(st.Name + " için bölüm seçin.");
                            if (string.IsNullOrEmpty(st.Id)) st.Id = NewId();
                            if (st.Plug == null) st.Plug = new Plug();
                            var old = Db.Stations.FirstOrDefault(o => o.Id == st.Id);
                            st.Session = old == null ? null : old.Session;
                        }
                        Db.Stations = list;
                        break;
                    }

                // Hızlı satış ekranındaki kategori sırası.
                case "products/category-order":
                    {
                        Db.Settings.ProductCategoryOrder = List(b, "order").Select(x => ProductText.Title(Convert.ToString(x)))
                            .Where(x => x != "").Distinct().ToList();
                        if (b.ContainsKey("subOrder"))
                            Db.Settings.ProductSubcategoryOrder = List(b, "subOrder").Select(x => ProductText.Title(Convert.ToString(x)))
                                .Where(x => x != "").Distinct().ToList();
                        Log("Ürün kategori sırası: " + string.Join(", ", Db.Settings.ProductCategoryOrder));
                        break;
                    }

                // Seçilen ürünlere toplu alt kategori (boş = alt kategoriyi kaldır).
                case "products/subcategory":
                    {
                        var ids = new HashSet<string>(List(b, "ids").Select(x => Convert.ToString(x)));
                        string sub = ProductText.Title(S(b, "subcategory"));
                        int n = 0;
                        foreach (var p in Db.Products.Where(x => ids.Contains(x.Id))) { p.Subcategory = sub; n++; }
                        Log(string.Format("{0} ürünün alt kategorisi: {1}", n, sub == "" ? "(kaldırıldı)" : sub));
                        result = new Dictionary<string, object> { { "count", n } };
                        break;
                    }

                // Ürün formunda ad yazılırken alt kategori tahmini (tanınmazsa boş).
                case "products/suggest-sub":
                    result = new Dictionary<string, object> { { "subcategory", ProductText.SuggestSubcategory(S(b, "name"), S(b, "category")) } };
                    break;

                // Alt kategorisi boş ürünlere adından öneri uygulanır.
                case "products/suggest-subcategories":
                    {
                        int n = 0;
                        foreach (var p in Db.Products.Where(x => string.IsNullOrWhiteSpace(x.Subcategory)))
                        {
                            p.Subcategory = ProductText.SuggestSubcategory(p.Name, p.Category);
                            if (p.Subcategory != "") n++;
                        }
                        if (n > 0) Log(n + " ürüne alt kategori atandı (adından tanınanlar)");
                        result = new Dictionary<string, object> { { "count", n } };
                        break;
                    }

                case "products/save":
                    {
                        var list = Json.ConvertToType<List<Product>>(b["products"]);
                        foreach (var p in list)
                        {
                            if (string.IsNullOrWhiteSpace(p.Name)) throw new UserError("Ürün adı boş olamaz.");
                            p.Name = ProductText.Title(p.Name); p.Category = ProductText.Title(p.Category); p.Subcategory = ProductText.Title(p.Subcategory);
                            if (string.IsNullOrEmpty(p.Id)) p.Id = NewId();
                            // Stok miktarı yalnızca stok girişi, sayım ve satışla değişir.
                            var old = Db.Products.FirstOrDefault(o => o.Id == p.Id);
                            p.Stock = old == null ? 0 : old.Stock;
                        }
                        Db.Products = list;
                        break;
                    }

                // Stok ekranından tek ürün ekleme/düzenleme. Yeni üründe açılış stoğu girilirse giriş hareketi olarak kaydedilir.
                case "products/upsert":
                    {
                        var p = Json.ConvertToType<Product>(b["product"]);
                        p.Name = ProductText.Title(p.Name);
                        p.Category = ProductText.Title(p.Category);
                        p.Subcategory = ProductText.Title(p.Subcategory);
                        // Yeni üründe alt kategori boş bırakıldıysa adından tahmin edilir.
                        if (string.IsNullOrEmpty(p.Id) && p.Subcategory == "") p.Subcategory = ProductText.SuggestSubcategory(p.Name, p.Category);
                        p.IcafeProductId = (p.IcafeProductId ?? "").Trim();
                        if (p.Name == "") throw new UserError("Ürün adı boş olamaz.");
                        // Kategori zorunlu (hızlı satışta ürün bir kategori kutusunda görünür); alt kategori isteğe bağlı.
                        if (p.Category == "") throw new UserError("Kategori seçin (ör. Yiyecek, İçecek, Oyuncak).");
                        if (p.Price < 0 || p.Cost < 0) throw new UserError("Fiyat negatif olamaz.");
                        var old = string.IsNullOrEmpty(p.Id) ? null : Db.Products.FirstOrDefault(o => o.Id == p.Id);
                        if (old != null)
                        {
                            p.Stock = old.Stock;
                            Db.Products[Db.Products.IndexOf(old)] = p;
                            Log("Ürün güncellendi: " + p.Name);
                            result = new Dictionary<string, object> { { "id", p.Id } };
                            break;
                        }
                        p.Id = NewId();
                        p.Stock = 0;
                        Db.Products.Add(p);
                        int initial = I(b, "initialStock", 0);
                        if (initial < 0) throw new UserError("Açılış stoğu negatif olamaz.");
                        if (initial > 0)
                        {
                            p.Stock = initial;
                            AddStockMove(new StockMove { At = now, ProductId = p.Id, Name = p.Name, Kind = "in", Qty = initial, UnitCost = p.Cost, Balance = p.Stock, Note = "Açılış stoğu" });
                        }
                        Log(string.Format("Ürün eklendi: {0}{1}", p.Name, initial > 0 ? " (stok " + initial + ")" : ""));
                        result = new Dictionary<string, object> { { "id", p.Id } };
                        break;
                    }

                case "products/delete":
                    {
                        var p = Db.Products.FirstOrDefault(o => o.Id == S(b, "id"));
                        if (p == null) throw new UserError("Ürün bulunamadı.");
                        Db.Products.Remove(p);
                        Log("Ürün silindi: " + p.Name);
                        break;
                    }

                case "stock":
                    return new Dictionary<string, object>
                    {
                        { "products", Db.Products },
                        { "moves", Enumerable.Reverse(Db.StockMoves).Take(300).ToList() },
                    };

                case "stock/in":
                case "stock/count":
                    {
                        var product = Db.Products.FirstOrDefault(p => p.Id == S(b, "productId"));
                        if (product == null) throw new UserError("Ürün bulunamadı.");
                        int qty = I(b, "qty", 0);
                        var move = new StockMove { At = now, ProductId = product.Id, Name = product.Name, Note = S(b, "note") };
                        if (route == "stock/in")
                        {
                            if (qty <= 0) throw new UserError("Giriş miktarı girin.");
                            decimal unitCost = D(b, "unitCost", 0);
                            // İstenirse mal alımı Gelir-Gider'e de yazılır (adet × birim alış). Hata olursa stok değişmeden durur.
                            Expense goods = null;
                            if (S(b, "expense") == "True")
                            {
                                decimal cost = unitCost > 0 ? unitCost : product.Cost;
                                if (cost <= 0) throw new UserError("Gider yazmak için birim alış fiyatını girin.");
                                DateTime ed;
                                if (!DateTime.TryParseExact(S(b, "expenseDay") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out ed))
                                    throw new UserError("Ödeme tarihini girin.");
                                string em = S(b, "expenseMethod");
                                if (em != "cash" && em != "card" && em != "transfer") em = "transfer";
                                string extra = (S(b, "note") ?? "").Trim();
                                goods = new Expense
                                {
                                    Id = NewId(), CreatedAt = now, Day = ed.ToString("yyyy-MM-dd"), Category = GoodsCategory,
                                    Note = string.Format("{0}× {1}{2}", qty, product.Name, extra == "" ? "" : " · " + extra),
                                    Amount = Math.Round(qty * cost, 2), Method = em,
                                };
                            }
                            if (unitCost > 0) product.Cost = unitCost;
                            if (goods != null)
                            {
                                Db.Expenses.Add(goods);
                                Log(string.Format("Gider eklendi (mal girişi): {0} {1} {2:0.00} TL", goods.Day, goods.Note, goods.Amount));
                            }
                            move.Kind = "in";
                            move.Qty = qty;
                            move.UnitCost = product.Cost;
                            product.Stock += qty;
                        }
                        else
                        {
                            if (qty < 0) throw new UserError("Sayım miktarı 0 veya daha büyük olmalı.");
                            move.Kind = "count";
                            move.Qty = qty - product.Stock;
                            product.Stock = qty;
                        }
                        product.TrackStock = true;
                        move.Balance = product.Stock;
                        AddStockMove(move);
                        Log(string.Format("Stok {0}: {1} {2:+0;-0} (kalan {3})", move.Kind == "in" ? "girişi" : "sayımı", product.Name, move.Qty, product.Stock));
                        break;
                    }

                case "stock/staff":
                    {
                        // Personel tüketimi: stoktan düşer, ciroya girmez; maliyeti rapora "personel" olarak yazılır.
                        string staff = (S(b, "staff") ?? "").Trim();
                        if (staff == "") throw new UserError("Personel adını yazın.");
                        int added = 0;
                        foreach (var l in List(b, "items").OfType<Dictionary<string, object>>())
                        {
                            var product = Db.Products.FirstOrDefault(p => p.Id == S(l, "productId"));
                            int qty = I(l, "qty", 1);
                            if (product == null || qty <= 0) continue;
                            if (product.TrackStock) product.Stock -= qty;
                            AddStockMove(new StockMove
                            {
                                At = now, ProductId = product.Id, Name = product.Name, Kind = "staff",
                                Qty = -qty, Balance = product.Stock, UnitCost = product.Cost, Note = staff,
                            });
                            added++;
                            Log(string.Format("Personel tüketimi: {0} {1}× {2}", staff, qty, product.Name));
                        }
                        if (added == 0) throw new UserError("Sepet boş.");
                        break;
                    }

                case "display":
                    {
                        string key = q["id"] ?? q["ad"] ?? "";
                        var station = Db.Stations.FirstOrDefault(s => s.Id == key)
                            ?? Db.Stations.FirstOrDefault(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase));
                        if (station == null) throw new UserError("İstasyon bulunamadı: " + key);
                        return new Dictionary<string, object>
                        {
                            { "now", now },
                { "ver", AppVersion }, { "cafeName", Db.Settings.CafeName }, { "logo", LogoVersion() }, { "warnMinutes", Db.Settings.WarnMinutes },
                            { "station", StationView(station, now) },
                        };
                    }

                case "tv":
                    return TvView(q["id"] ?? q["ad"] ?? "", now);

                case "campaigns":
                    return CampaignApi(route, b);

                case "campaigns/save":
                case "campaigns/delete":
                    result = CampaignApi(route, b);
                    break;

                default:
                    throw new UserError("Bilinmeyen istek: " + route);
            }
            Save();
            return result;
        }

        static void AddStockMove(StockMove move)
        {
            Db.StockMoves.Add(move);
            if (Db.StockMoves.Count > 5000) Db.StockMoves.RemoveRange(0, Db.StockMoves.Count - 5000);
        }

        // Serbest tutar satırı: açıklama zorunlu, tutar 0'dan büyük.
        static LineItem CustomLine(string name, decimal price)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) throw new UserError("Ek tutar için açıklama yazın (ör. Dünkü eksik ödeme - Ahmet).");
            if (name.Length > 80) name = name.Substring(0, 80);
            price = Math.Round(price, 2);
            if (price <= 0) throw new UserError("Ek tutar 0'dan büyük olmalı.");
            return new LineItem { ProductId = "ek:" + NewId(), Name = name, Price = price, Qty = 1, Custom = true };
        }

        // ---------- Ödeme şekli (nakit / kart / karışık) ----------

        internal static decimal CashOf(Sale s)
        {
            if (s.Method == "mixed") return s.CashAmount;
            return s.Method == "card" ? 0 : s.Total;
        }

        internal static decimal CardOf(Sale s) { return s.Total - CashOf(s); }

        // iCafe gibi tek ödeme şekli bekleyen yerlere gönderilecek şekil: karışıkta büyük olan kısım.
        static string MainMethod(Sale s)
        {
            if (s.Method == "mixed") return CardOf(s) >= CashOf(s) ? "card" : "cash";
            return s.Method == "card" ? "card" : "cash";
        }

        static string MethodText(Sale s)
        {
            if (s.Method == "mixed") return string.Format("Nakit {0:0.##} + Kart {1:0.##}", CashOf(s), CardOf(s));
            return s.Method == "card" ? "Kart" : "Nakit";
        }

        // Satışın ödeme şeklini ayarlar; karışıkta nakit tutarı 0 ile toplam arasında olmalıdır.
        static void SetMethod(Sale sale, string method, decimal cash)
        {
            if (method == "mixed")
            {
                cash = Math.Round(cash, 2);
                if (cash <= 0 || cash >= sale.Total)
                    throw new UserError(string.Format("Nakit tutarı 0 ile {0:0.##} TL arasında olmalı (kalanı kartla alınır).", sale.Total));
                sale.Method = "mixed";
                sale.CashAmount = cash;
            }
            else
            {
                sale.Method = method == "card" ? "card" : "cash";
                sale.CashAmount = 0;
            }
        }

        static Payment Checkout(Dictionary<string, object> b, long now, List<Action> actions)
        {
            string target = S(b, "target");
            string method = S(b, "method") == "card" ? "card" : S(b, "method") == "mixed" ? "mixed" : "cash";
            var sale = new Sale { Id = NewId(), Kind = target, Discount = Math.Round(Math.Max(0, D(b, "discount", 0)), 2) };

            if (target == "station")
            {
                var st = FindStation(S(b, "id"));
                var s = ActiveSession(st);
                if (s.Free) throw new UserError("Bu ücretsiz (hazırlık) oturumu; kartındaki Bitir düğmesiyle kapatın.");
                // Hesap alınırken iCafe PC'si kilitlenir; ödeme iptal edilirse "Devam" ile açılır.
                if (Running(s)) actions.Add(delegate { DeviceHold(st, false); });
                // Süre, "Hesap al" ekranının açıldığı anda durur: ekranda görülen tutar (indirim girilip
                // silinse de) tahsil edilen tutarla aynı kalır. Eski/bozuk zaman damgası yok sayılır.
                long at = (long)D(b, "at", 0), billAt = now;
                if (Running(s) && at > 0 && at < now && now - at < 30 * 60000L)
                    billAt = Math.Max(at, s.Segments[s.Segments.Count - 1].Start);
                StopClock(s, billAt);
                int minutes;
                sale.TimeCost = TimeCost(s, billAt, out minutes);
                SessionCampaign camp;
                sale.CampaignMinutes = BestFree(s.Campaigns, (int)Math.Ceiling(ElapsedMs(s, billAt) / 60000m - 0.0001m), out camp);
                if (camp != null) { sale.CampaignId = camp.Id; sale.CampaignName = camp.Name; }
                else sale.CampaignMinutes = 0;
                sale.Minutes = minutes;
                sale.Items = s.Items.ToList();
                sale.SourceId = st.Id;
                sale.Label = s.Path.Count > 1 ? string.Join(" → ", s.Path) : st.Name;
                if (s.Carried != null && s.Carried.Count > 0) sale.Label += " + " + string.Join(" + ", s.Carried.Select(c => c.Label));
                sale.Prepaid = PrepaidTotal(s);
                // Analiz için: oturumun başlangıcı, tarifesi ve istasyon başına dakikası (birleştirilen hesaplar dahil).
                sale.StartedAt = s.StartedAt;
                sale.RateName = s.RateName;
                sale.Parts = SegmentParts(s, st.Name, billAt);
                if (s.Carried != null) foreach (var c in s.Carried) if (c.Parts != null) sale.Parts.AddRange(c.Parts);
                s.Closing = true;
            }
            else if (target == "tab")
            {
                var tab = FindTab(S(b, "id"));
                if (tab.Closing) throw new UserError("Bu adisyon için ödeme zaten bekleniyor.");
                if (tab.Items.Count == 0) throw new UserError("Adisyon boş.");
                sale.Items = tab.Items.ToList();
                sale.SourceId = tab.Id;
                sale.Label = tab.PcName != null && tab.PcName != "" && tab.PcName != tab.Label ? tab.Label + " (" + tab.PcName + ")" : tab.Label;
                tab.Closing = true;
            }
            else
            {
                // Hızlı satış: istasyona bağlı olmayan tezgah satışı.
                var lines = List(b, "items");
                foreach (var l in lines.OfType<Dictionary<string, object>>())
                {
                    if (string.IsNullOrEmpty(S(l, "productId")) && !string.IsNullOrEmpty(S(l, "name"))) { sale.Items.Add(CustomLine(S(l, "name"), D(l, "price", 0))); continue; }
                    var product = Db.Products.FirstOrDefault(p => p.Id == S(l, "productId"));
                    int qty = I(l, "qty", 1);
                    if (product == null || qty <= 0) continue;
                    sale.Items.Add(new LineItem { ProductId = product.Id, Name = product.Name, Price = product.Price, Cost = product.Cost, Qty = qty, IcafeProductId = product.IcafeProductId });
                }
                if (sale.Items.Count == 0) throw new UserError("Sepet boş.");
                sale.Kind = "quick";
                sale.Label = "Tezgah satışı";
            }

            // Müşteri hesaptan fazla verdiyse (üstü kalsın) ya da elle eklenen tutar: "Ek tutar" satırı olarak ciroya girer.
            decimal extra = Math.Round(D(b, "extra", 0), 2);
            if (extra < 0) throw new UserError("Ek tutar eksi olamaz; indirim alanını kullanın.");
            if (extra > 0)
            {
                string extraNote = (S(b, "extraNote") ?? "").Trim();
                sale.Items = sale.Items.ToList();
                sale.Items.Add(CustomLine(extraNote == "" ? "Fazla ödeme (üstü kalsın)" : extraNote, extra));
            }
            sale.ItemsTotal = ItemsTotal(sale.Items);
            sale.ItemsCost = sale.Items.Sum(i => i.Cost * i.Qty);
            decimal gross = Math.Max(0, sale.TimeCost + sale.ItemsTotal - sale.Discount);
            sale.Total = Math.Max(0, gross - sale.Prepaid);
            if (sale.Prepaid > gross) sale.Note = string.Format("Peşin ödeme hesaptan {0:0.00} TL fazla", sale.Prepaid - gross);
            // Karışık ödemede (nakit + kart) yalnızca kart kısmı (CardOf) POS cihazına gider; nakit kasada alınır.
            // Burada hata verilmez (oturum ödemeye alındı): nakit tutarı toplamı karşılıyorsa nakit, hiç yoksa kart sayılır.
            decimal cashPart = Math.Round(D(b, "cash", 0), 2);
            if (method == "mixed" && cashPart >= sale.Total) method = "cash";
            if (method == "mixed" && cashPart <= 0) method = "card";
            if (sale.Total > 0) SetMethod(sale, method, cashPart); else sale.Method = "cash";
            sale.PosMode = sale.Method != "cash" ? Db.Settings.Odeal.Mode : "manual";

            var payment = new Payment { Id = sale.Id, CreatedAt = now, Status = "waiting", Sale = sale };
            if (sale.Prepaid > 0 && sale.Total == 0)
            {
                // Peşin ödeme hesabı karşılıyor: POS'a gerek yok, hesap hemen kapanır.
                sale.PosMode = "manual";
                FinishPayment(payment, null, now, actions);
                payment.Status = "done";
                return payment;
            }
            // Yalnızca kart ödemesi POS cihazına gönderilir; nakit ödeme kasada elle onaylanır.
            if (Db.Settings.Odeal.Mode == "api" && sale.Method != "cash")
            {
                try
                {
                    OdealClient.SendBasket(payment, Db.Settings.Odeal);
                    payment.Status = "sent";
                }
                catch (Exception e)
                {
                    payment.Status = "error";
                    payment.Message = e.Message;
                }
            }
            Db.Payments.Add(payment);
            Log(string.Format("Ödeme bekleniyor: {0} {1:0.00} TL ({2})", sale.Label, sale.Total, MethodText(sale)));
            return payment;
        }

        static void FinishPayment(Payment p, string posRef, long now, List<Action> actions)
        {
            var sale = p.Sale;
            sale.At = now;
            sale.PosStatus = "approved";
            sale.PosRef = posRef;
            Db.Payments.Remove(p);
            Db.Sales.Add(sale);

            if (sale.Kind == "station")
            {
                var st = Db.Stations.FirstOrDefault(s => s.Id == sale.SourceId);
                if (st != null)
                {
                    TvMarkEnded(st, st.Session);
                    st.Session = null;
                    actions.Add(delegate { DeviceClose(st, MainMethod(sale)); });
                }
            }
            else if (sale.Kind == "tab")
            {
                Db.Tabs.RemoveAll(t => t.Id == sale.SourceId);
            }

            foreach (var item in sale.Items)
            {
                var product = Db.Products.FirstOrDefault(x => x.Id == item.ProductId);
                if (product == null || !product.TrackStock) continue;
                product.Stock -= item.Qty;
                AddStockMove(new StockMove
                {
                    At = now, ProductId = product.Id, Name = product.Name, Kind = "sale",
                    Qty = -item.Qty, Balance = product.Stock, UnitCost = item.Cost, Note = sale.Label,
                });
                if (product.Stock <= product.MinStock)
                    Log(string.Format("Stok azaldı: {0} ({1} adet kaldı)", product.Name, product.Stock));
            }
            actions.Add(delegate { IcafeSyncSale(sale); });
            Log(string.Format("Ödeme alındı: {0} {1:0.00} TL", sale.Label, sale.Total));
        }

        static void ReleaseSource(Sale sale)
        {
            if (sale.Kind == "station")
            {
                var st = Db.Stations.FirstOrDefault(s => s.Id == sale.SourceId);
                if (st != null && st.Session != null) st.Session.Closing = false;
            }
            else if (sale.Kind == "tab")
            {
                var tab = Db.Tabs.FirstOrDefault(t => t.Id == sale.SourceId);
                if (tab != null) tab.Closing = false;
            }
        }

        // ---------- Görünümler ----------

        // Süre dökümü: aynı istasyon ve tarifedeki ardışık dilimler birleştirilir (ör. SİM-1 Standart 45 dk).
        static List<Dictionary<string, object>> TimeParts(Session s, long now)
        {
            var parts = new List<Dictionary<string, object>>();
            foreach (var g in s.Segments)
            {
                long ms = (g.End > 0 ? g.End : now) - g.Start;
                var last = parts.LastOrDefault();
                if (last != null && (string)last["station"] == g.Station && (string)last["rateName"] == g.RateName)
                {
                    last["ms"] = (long)last["ms"] + ms;
                    continue;
                }
                parts.Add(new Dictionary<string, object> { { "station", g.Station }, { "rateName", g.RateName }, { "hourly", g.Hourly }, { "ms", ms } });
            }
            return parts;
        }

        // iCafe'nin çevrimiçi PC listesi 20 saniyede bir okunur; istasyon kartları kapalı PC'yi buna göre gösterir.
        // 5 saniyede bir okunur. Kaynak: CCBoot kaydındaki "status" alanı ("Online"/"Offline"); panel de bunu gösterir.
        // CCBoot kaydı olmayan PC'ler için iCafe çevrimiçi listesine bakılır (liste boşsa hepsi kapalı demektir).
        static Timer OnlineTicker;
        static volatile Dictionary<string, bool> OnlineMap;
        static int onlineBusy;
        static string onlineNote;

        // PC adı -> açık mı. Okunamayan PC listede yer almaz (durum bilinmiyor).
        // CCBoot "Offline" gösterse de iCafe çevrimiçi listesindeki PC açıktır (CCBoot durumu gecikebiliyor).
        // full=false (5 saniyelik arka plan kontrolü): CCBoot durumu varsa yalnızca çevrimiçi liste eklenir, PC listesi istenmez.
        static Dictionary<string, bool> ReadOnlineMap(IEnumerable<Dictionary<string, object>> boot, bool full = true)
        {
            var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in boot)
            {
                string n = Pick(r, "bpc_name"), status = Pick(r, "status");
                if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(status)) continue;
                map[n] = !status.Equals("Offline", StringComparison.OrdinalIgnoreCase);
            }
            try
            {
                var online = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in AsRows(IcafeCall("GET", "onlinePcList", null)))
                {
                    var n = Pick(r, "pc_name", "name");
                    if (!string.IsNullOrEmpty(n)) online.Add(n);
                }
                foreach (var n in online) map[n] = true;
                if (!full && map.Count > 0) return map;
                // CCBoot'ta durumu olmayan iCafe PC'leri: çevrimiçi listede yoksa kapalı.
                foreach (var r in AsRows(IcafeCall("GET", "pcs", null)))
                {
                    var n = Pick(r, "pc_name");
                    if (!string.IsNullOrEmpty(n) && !map.ContainsKey(n) && !string.IsNullOrEmpty(Pick(r, "pc_ip"))) map[n] = false;
                }
            }
            catch { }
            return map;
        }

        static void RefreshOnlinePcs()
        {
            if (Interlocked.Exchange(ref onlineBusy, 1) == 1) return;
            try
            {
                if (!Icafe.Enabled || !Icafe.ControlPcs) { OnlineMap = null; return; }
                var boot = new List<Dictionary<string, object>>();
                try { boot = AsRows(IcafeCall("GET", "bootPcs", null)).ToList(); } catch { }
                var map = ReadOnlineMap(boot, false);
                OnlineMap = map.Count > 0 ? map : null;
                string note = map.Count > 0 ? "ok" : "boş";
                if (note != onlineNote)
                {
                    onlineNote = note;
                    Log(map.Count > 0 ? string.Format("PC durumları okundu ({0} açık, {1} kapalı)", map.Count(x => x.Value), map.Count(x => !x.Value))
                        : "PC durumları okunamadı; kapalı PC'ler kartlarda gösterilemiyor");
                }
            }
            catch (Exception e)
            {
                OnlineMap = null;
                string note = "hata: " + e.Message;
                if (note != onlineNote) { onlineNote = note; Log("PC durumları okunamadı: " + e.Message); }
            }
            finally { Interlocked.Exchange(ref onlineBusy, 0); }
        }

        static object PcOnline(Station station)
        {
            var map = OnlineMap;
            bool on;
            if (map == null || !IsIcafePc(station) || !map.TryGetValue(station.IcafePcName, out on)) return null;
            return on;
        }

        static Dictionary<string, object> StationView(Station station, long now)
        {
            var view = new Dictionary<string, object>
            {
                { "id", station.Id }, { "name", station.Name }, { "type", station.Type },
                { "hasPlug", station.Plug != null && station.Plug.Type != "none" },
                { "icafePcName", station.IcafePcName }, { "icafePc", IsIcafePc(station) }, { "pcOnline", PcOnline(station) },
                { "deviceStatus", station.DeviceStatus },
            };
            var s = station.Session;
            if (s != null)
            {
                int minutes;
                decimal timeCost = TimeCost(s, now, out minutes);
                long elapsed = ElapsedMs(s, now);
                decimal itemsTotal = ItemsTotal(s.Items);
                SessionCampaign camp;
                int campFree = s.Free ? 0 : BestFree(s.Campaigns, (int)Math.Ceiling(elapsed / 60000m - 0.0001m), out camp);
                view["session"] = new Dictionary<string, object>
                {
                    { "campaigns", s.Free || s.Campaigns == null ? new List<string>() : s.Campaigns.Select(c => c.Name).ToList() },
                    { "campaignFree", campFree },
                    { "campaignBonus", s.Mode == "fixed" && !s.Free ? BestFree(s.Campaigns, s.LimitMinutes, out camp) : 0 },
                    { "startedAt", s.StartedAt }, { "mode", s.Mode }, { "limitMinutes", s.LimitMinutes },
                    { "rateName", s.RateName }, { "hourly", s.Hourly }, { "steps", s.Steps ?? new List<PriceStep>() }, { "running", Running(s) },
                    { "expired", s.Expired }, { "closing", s.Closing }, { "elapsedMs", elapsed },
                    { "remainingMs", s.Mode == "fixed" ? s.LimitMinutes * 60000L - elapsed : 0 },
                    { "timeCost", timeCost }, { "items", s.Items }, { "itemsTotal", itemsTotal },
                    { "total", timeCost + itemsTotal },
                    { "path", s.Path }, { "parts", TimeParts(s, now) }, { "free", s.Free }, { "note", s.Note },
                    { "prepaid", PrepaidTotal(s) }, { "due", Math.Max(0, timeCost + itemsTotal - PrepaidTotal(s)) },
                    { "carried", (s.Carried ?? new List<CarriedPart>()).Select(c => new Dictionary<string, object> {
                        { "label", c.Label }, { "minutes", c.Minutes }, { "timeCost", c.TimeCost }, { "rateName", c.RateName } }).ToList() },
                };
            }
            return view;
        }

        static object State(long now)
        {
            var st = Db.Settings;
            var stations = Db.Stations.Select(station => StationView(station, now)).ToList();

            return new Dictionary<string, object>
            {
                { "now", now },
                { "ver", AppVersion },
                { "vr", VrSummary() },
                { "cafeName", st.CafeName },
                { "logo", LogoVersion() },
                { "warnMinutes", st.WarnMinutes },
                { "dayStartHour", Math.Max(0, Math.Min(12, st.DayStartHour)) },
                { "categoryOrder", st.ProductCategoryOrder ?? new List<string>() },
                { "subcategoryOrder", st.ProductSubcategoryOrder ?? new List<string>() },
                { "stationTypes", st.StationTypes },
                { "posMode", st.Odeal.Mode },
                { "icafeEnabled", st.Icafe.Enabled },
                { "stations", stations },
                { "products", Db.Products.Where(p => p.Active).ToList() },
                { "tabs", Db.Tabs.Select(t => new Dictionary<string, object>
                    {
                        { "id", t.Id }, { "label", t.Label }, { "pcName", t.PcName }, { "createdAt", t.CreatedAt },
                        { "closing", t.Closing }, { "items", t.Items }, { "total", ItemsTotal(t.Items) },
                    }).ToList() },
                { "payments", Db.Payments },
            };
        }

        static object Sales(string day, string from = null, string to = null)
        {
            if (string.IsNullOrEmpty(day)) day = BusinessToday();
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) { from = day; to = day; }
            if (string.CompareOrdinal(from, to) > 0) { var t0 = from; from = to; to = t0; }
            Func<long, bool> inRange = at => { string d = DayOf(at); return string.CompareOrdinal(d, from) >= 0 && string.CompareOrdinal(d, to) <= 0; };
            var list = Db.Sales
                .Where(s => inRange(s.At))
                .OrderByDescending(s => s.At).ToList();
            var staff = Db.StockMoves
                .Where(m => m.Kind == "staff" && inRange(m.At))
                .OrderByDescending(m => m.At).ToList();
            var result = new Dictionary<string, object>
            {
                { "day", day }, { "from", from }, { "to", to },
                { "staff", staff },
                { "freeSessions", Db.FreeSessions
                    .Where(f => inRange(f.At))
                    .OrderByDescending(f => f.At).ToList() },
                { "staffCost", staff.Sum(m => -m.Qty * m.UnitCost) },
                { "cancelled", Db.CancelledSessions
                    .Where(c => inRange(c.At))
                    .OrderByDescending(c => c.At).ToList() },
                { "prepaid", list.Where(s => s.Kind == "prepay").Sum(s => s.Total) },
                { "refunds", -list.Where(s => s.Kind == "refund").Sum(s => s.Total) },
                { "sales", list },
                { "count", list.Count },
                { "total", list.Sum(s => s.Total) },
                { "cash", list.Sum(s => CashOf(s)) },
                { "card", list.Sum(s => CardOf(s)) },
                { "timeTotal", list.Sum(s => s.TimeCost) },
                { "itemsTotal", list.Sum(s => s.ItemsTotal) },
                { "itemsCost", list.Sum(s => s.ItemsCost) },
                { "discount", list.Sum(s => s.Discount) },
                { "campaignMinutes", list.Sum(s => s.CampaignMinutes) },
                { "campaignCount", list.Count(s => s.CampaignMinutes > 0) },
            };
            AddAll(result, Breakdown(list));
            return result;
        }

        // ---------- Bilgisayar yönetimi (iCafe paneli yerine) ----------

        static class PcAdmin
        {
            static List<Dictionary<string, object>> Rows(string path)
            {
                return AsRows(IcafeCall("GET", path, null)).ToList();
            }

            public static object List()
            {
                var pcs = Rows("pcs");
                // CCBoot kaydı (güç komutları ve MAC/IP için) ve çevrimiçi listesi isteğe bağlıdır.
                var boot = new List<Dictionary<string, object>>();
                string bootError = null;
                try { boot = Rows("bootPcs"); } catch (Exception e) { bootError = e.Message; }
                var onlineMap = ReadOnlineMap(boot);
                OnlineMap = onlineMap.Count > 0 ? onlineMap : OnlineMap;

                Dictionary<string, string> stationByPc;
                lock (Sync)
                    stationByPc = Db.Stations.Where(s => !string.IsNullOrEmpty(s.IcafePcName))
                        .GroupBy(s => s.IcafePcName, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);

                var list = pcs.Select(r =>
                {
                    string name = Pick(r, "pc_name");
                    var bpc = boot.FirstOrDefault(x => string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                    string station;
                    stationByPc.TryGetValue(name ?? "", out station);
                    return new Dictionary<string, object>
                    {
                        { "name", name },
                        { "area", Pick(r, "pc_area_name") },
                        { "ip", Pick(r, "pc_ip") ?? (bpc == null ? null : Pick(bpc, "bpc_ip")) },
                        { "mac", Pick(r, "pc_mac") ?? (bpc == null ? null : Pick(bpc, "bpc_mac")) },
                        { "enabled", Pick(r, "pc_enabled") != "0" },
                        { "inUse", Pick(r, "pc_in_using") == "1" },
                        { "online", onlineMap.ContainsKey(name ?? "") ? (bool?)onlineMap[name] : null },
                        { "member", Pick(r, "status_member_account") },
                        { "start", Pick(r, "status_connect_time_local") },
                        { "duration", Pick(r, "status_connect_time_duration") },
                        { "left", Pick(r, "status_connect_time_left") },
                        { "bootId", bpc == null ? null : Pick(bpc, "bpc_id") },
                        { "superClient", bpc != null && Pick(bpc, "bpc_device_in_super") == "1" },
                        { "station", station },
                    };
                }).Where(x => x["name"] != null).OrderBy(x => (string)x["name"]).ToList();

                return new Dictionary<string, object> { { "pcs", list }, { "bootError", bootError } };
            }

            // iCafe wiki'deki "Remote reboot CCBoot client via API" biçimi:
            // { action: "power", target: "boot", data: { power_type: reboot|shutdown|poweron, ids: [bpc_id] } }
            // Tanı: bir PC'nin iCafe'deki ham kayıtları (açık/kapalı bilgisinin hangi alanda geldiğini görmek için).
            public static object Debug(string name)
            {
                if (string.IsNullOrEmpty(name)) throw new UserError("Adres sonuna ?name=PC_ADI ekleyin.");
                Func<string, string, object> one = (path, key) =>
                {
                    try
                    {
                        var rows = Rows(path);
                        var row = rows.FirstOrDefault(r => string.Equals(Pick(r, key, "pc_name", "name"), name, StringComparison.OrdinalIgnoreCase));
                        return new Dictionary<string, object> { { "count", rows.Count }, { "row", row } };
                    }
                    catch (Exception e) { return new Dictionary<string, object> { { "error", e.Message } }; }
                };
                return new Dictionary<string, object>
                {
                    { "pcs", one("pcs", "pc_name") },
                    { "onlinePcList", one("onlinePcList", "pc_name") },
                    { "bootPcs", one("bootPcs", "bpc_name") },
                };
            }

            public static object Power(List<string> names, string type)
            {
                if (type != "reboot" && type != "shutdown" && type != "poweron") throw new UserError("Geçersiz komut.");
                var boot = Rows("bootPcs");
                var ids = new List<long>();
                var missing = new List<string>();
                foreach (var name in names)
                {
                    var bpc = boot.FirstOrDefault(x => string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                    long id;
                    if (bpc != null && long.TryParse(Pick(bpc, "bpc_id"), out id)) ids.Add(id); else missing.Add(name);
                }
                if (ids.Count == 0) throw new UserError("Seçilen PC'ler CCBoot kayıtlarında bulunamadı: " + string.Join(", ", missing));
                var command = new Dictionary<string, object>
                {
                    { "action", "power" }, { "target", "boot" },
                    { "data", new Dictionary<string, object> { { "power_type", type }, { "ids", ids } } },
                };
                // Belgede "command" alanı metin olarak, wiki örneğinde ise alanlar doğrudan veriliyor; ikisi birlikte gönderilir.
                var body = new Dictionary<string, object>(command) { { "command", Json.Serialize(command) } };
                IcafeCall("POST", "pcSessions/sendWssCommand", body);
                string label = type == "reboot" ? "yeniden başlat" : type == "shutdown" ? "kapat" : "aç";
                Log(string.Format("PC {0}: {1}", label, string.Join(", ", names.Except(missing))));
                return new Dictionary<string, object> { { "sent", ids.Count }, { "missing", missing } };
            }

            public static object LoginLock(List<string> names, bool locked)
            {
                var pcs = names.Select(n => new Dictionary<string, object> { { "pc_name", n }, { "locked", locked ? 1 : 0 } }).ToList();
                IcafeCall("POST", "pcs/action/setLoginLock", new Dictionary<string, object> { { "pcs", pcs } });
                Log(string.Format("PC giriş {0}: {1}", locked ? "kilitlendi" : "kilidi açıldı", string.Join(", ", names)));
                return null;
            }

            // iCafe bu uçta mevcut durumu alır ve tersine çevirir.
            public static object OutOfOrder(List<string> names, bool currentlyEnabled)
            {
                var pcs = names.Select(n => new Dictionary<string, object> { { "pc_name", n }, { "pc_enabled", currentlyEnabled ? 1 : 0 } }).ToList();
                IcafeCall("POST", "pcs/action/setOutOfOrder", new Dictionary<string, object> { { "pcs", pcs } });
                Log(string.Format("PC {0}: {1}", currentlyEnabled ? "hizmet dışı" : "hizmete alındı", string.Join(", ", names)));
                return null;
            }

            public static object Message(string name, string member, string message)
            {
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(message)) throw new UserError("PC ve mesaj girin.");
                IcafeCall("POST", "pcSessions/adminMessage", new Dictionary<string, object>
                {
                    { "pc_name", name }, { "member_account", member ?? "" }, { "message", message },
                });
                Log(string.Format("Mesaj gönderildi: {0}", name));
                return null;
            }

            // PC'nin IP'si iCafe'deki PC listesinden (yoksa CCBoot listesinden) alınır. Yalnızca iCafe'de kayıtlı
            // PC'lere bağlanılabilsin diye IP dışarıdan alınmaz.
            public static string ResolveIp(string name)
            {
                var row = Rows("pcs").FirstOrDefault(r => string.Equals(Pick(r, "pc_name"), name, StringComparison.OrdinalIgnoreCase));
                string ip = row == null ? null : Pick(row, "pc_ip");
                if (string.IsNullOrEmpty(ip))
                {
                    try
                    {
                        var bpc = Rows("bootPcs").FirstOrDefault(x => string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                        if (bpc != null) ip = Pick(bpc, "bpc_ip");
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(ip)) throw new UserError(name + " için IP adresi bulunamadı.");
                return ip;
            }

            // Uzaktan bağlantı programını bu bilgisayarda (sunucunun çalıştığı kasa PC'sinde) açar.
            public static object Remote(string name)
            {
                string ip = ResolveIp(name);
                string exe, args;
                string template = (Icafe.RemoteCommand ?? "").Trim();
                if (template == "")
                {
                    exe = FindViewer();
                    if (exe == null)
                        throw new UserError(string.Format("{0} IP: {1}. Bu bilgisayarda VNC programı bulunamadı. TightVNC Viewer kurun ya da " +
                            "Ayarlar > iCafeCloud > Uzaktan bağlantı programı alanına programın yolunu yazın.", name, ip));
                    args = "{ip}";
                }
                else ParseCommand(template, out exe, out args);

                if (!args.Contains("{ip}")) args = (args + " {ip}").Trim();
                args = args.Replace("{ip}", ip).Replace("{name}", name);
                if (exe.Contains("\\") && !File.Exists(exe))
                    throw new UserError("Uzaktan bağlantı programı bulunamadı: " + exe + " (Ayarlar > iCafeCloud > Uzaktan bağlantı programı)");

                // Kabuk (ShellExecute) iş parçacığı havuzunda takılabildiği için program doğrudan başlatılır.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false });
                Log(string.Format("Uzaktan bağlantı açıldı: {0} ({1}) - {2}", name, ip, Path.GetFileName(exe)));
                return new Dictionary<string, object> { { "ip", ip } };
            }

            // Uzaktan bağlantının nerede takıldığını bulmak için: program, ağ erişimi, VNC portları ve iCafe VNC kodu.
            public static object RemoteCheck(string name)
            {
                var checks = new List<Dictionary<string, object>>();
                Action<string, bool?, string> add = delegate(string label, bool? ok, string detail)
                {
                    checks.Add(new Dictionary<string, object> { { "label", label }, { "ok", ok }, { "detail", detail } });
                };

                string ip = null;
                try
                {
                    var row = Rows("pcs").FirstOrDefault(r => string.Equals(Pick(r, "pc_name"), name, StringComparison.OrdinalIgnoreCase));
                    if (row != null) ip = Pick(row, "pc_ip");
                    if (string.IsNullOrEmpty(ip))
                    {
                        var bpc = Rows("bootPcs").FirstOrDefault(x => string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                        if (bpc != null) ip = Pick(bpc, "bpc_ip");
                    }
                }
                catch (Exception e) { add("iCafe'den PC bilgisi", false, e.Message); }
                add("PC'nin IP adresi", !string.IsNullOrEmpty(ip), ip ?? "bulunamadı");

                string exe, args;
                string template = (Icafe.RemoteCommand ?? "").Trim();
                if (template == "") { exe = FindViewer(); args = "{ip}"; }
                else ParseCommand(template, out exe, out args);
                if (exe == null) add("VNC programı", false, "Bu bilgisayarda bulunamadı. TightVNC Viewer kurun.");
                else if (exe.Contains("\\")) add("VNC programı", File.Exists(exe), File.Exists(exe) ? exe : "Dosya yok: " + exe);
                else add("VNC programı", null, exe + " (Windows yolundan aranacak)");
                add("Programın açılacağı bilgisayar", null, Environment.MachineName +
                    " (PlayCafe bu bilgisayarda çalışıyor; VNC penceresi bu bilgisayarın ekranında açılır)");

                if (!string.IsNullOrEmpty(ip))
                {
                    try
                    {
                        var reply = new System.Net.NetworkInformation.Ping().Send(ip, 1500);
                        add("Ağdan ulaşılıyor mu (ping)", reply.Status == System.Net.NetworkInformation.IPStatus.Success,
                            reply.Status == System.Net.NetworkInformation.IPStatus.Success ? reply.RoundtripTime + " ms" : reply.Status.ToString());
                    }
                    catch (Exception e) { add("Ağdan ulaşılıyor mu (ping)", false, e.Message); }

                    var open = new List<int>();
                    foreach (int port in new[] { 5900, 5901, 5902, 5800, 5500, 3389 })
                        if (PortOpen(ip, port, 800)) open.Add(port);
                    bool vnc = open.Any(p => p != 3389);
                    add("VNC sunucusu (port 5900 vb.)", vnc, open.Count == 0
                        ? "Açık port yok: PC'de VNC sunucusu çalışmıyor ya da güvenlik duvarı engelliyor"
                        : "Açık portlar: " + string.Join(", ", open) + (open.Contains(3389) ? " (3389 = Windows Uzak Masaüstü)" : ""));
                }

                try
                {
                    object code = IcafeCall("GET", "configs/action/vncServerCode", null);
                    string text = code == null ? "(boş)" : Json.Serialize(code);
                    add("iCafe VNC kodu", null, text.Length > 300 ? text.Substring(0, 300) + "…" : text);
                }
                catch (Exception e) { add("iCafe VNC kodu", null, "alınamadı: " + e.Message); }

                return checks;
            }

            static bool PortOpen(string ip, int port, int timeoutMs)
            {
                try
                {
                    using (var client = new System.Net.Sockets.TcpClient())
                    {
                        var result = client.BeginConnect(ip, port, null, null);
                        bool ok = result.AsyncWaitHandle.WaitOne(timeoutMs) && client.Connected;
                        if (ok) client.EndConnect(result);
                        return ok;
                    }
                }
                catch { return false; }
            }

            // "C:\Program Files\TightVNC\tvnviewer.exe" {ip} gibi bir komutu programa ve parametrelere ayırır.
            // Tırnaksız, tek tırnaklı ya da kapanış tırnağı eksik yazımları da kabul eder.
            static void ParseCommand(string command, out string exe, out string args)
            {
                string text = command.Trim();
                int ext = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (ext >= 0)
                {
                    exe = text.Substring(0, ext + 4);
                    args = text.Substring(ext + 4);
                }
                else
                {
                    int space = text.IndexOf(' ');
                    exe = space < 0 ? text : text.Substring(0, space);
                    args = space < 0 ? "" : text.Substring(space + 1);
                }
                exe = exe.Trim().Trim('"', '\'').Trim();
                args = args.Trim().TrimStart('"', '\'').Trim();
            }

            static string FindViewer()
            {
                var roots = new[]
                {
                    Environment.GetEnvironmentVariable("ProgramFiles"),
                    Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                    Environment.GetEnvironmentVariable("ProgramW6432"),
                }.Where(r => !string.IsNullOrEmpty(r)).Distinct();
                var relative = new[]
                {
                    @"TightVNC\tvnviewer.exe", @"uvnc bvba\UltraVNC\vncviewer.exe", @"UltraVNC\vncviewer.exe",
                    @"RealVNC\VNC Viewer\vncviewer.exe", @"TigerVNC\vncviewer.exe",
                };
                foreach (var root in roots)
                    foreach (var rel in relative)
                    {
                        string path = Path.Combine(root, rel);
                        if (File.Exists(path)) return path;
                    }
                return null;
            }

            // Admin modu = CCBoot süper istemci: PC master imaja yazarak açılır, kapatılınca değişiklikler imaja kaydedilir
            // ve diğer PC'ler yeniden başlayınca alır. iCafe yanıtı belgelenmediği için durum CCBoot listesinden doğrulanır.
            // Panelin yaptığı gibi: önce {enable|disable}SuperClientInit ile diskler listelenir, sonra seçilen diskler
            // canlı bağlantıdan {enable|disable}_super_client { pc_id, device_ids } ile CCBoot'a gönderilir.
            // deviceIds boşsa yalnızca disk listesi döner (arayüz seçtirir).
            public static object SuperClient(string name, bool enable, List<long> deviceIds, string description)
            {
                var boot = Rows("bootPcs");
                var bpc = boot.FirstOrDefault(x => string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                if (bpc == null) throw new UserError(name + " CCBoot kayıtlarında bulunamadı.");
                string id = Pick(bpc, "bpc_id");
                long pcId;
                if (!long.TryParse(id, out pcId)) throw new UserError(name + " için CCBoot numarası okunamadı.");
                if (enable)
                {
                    var other = boot.FirstOrDefault(x => Pick(x, "bpc_device_in_super") == "1"
                        && !string.Equals(Pick(x, "bpc_name"), name, StringComparison.OrdinalIgnoreCase));
                    if (other != null)
                        throw new UserError(string.Format("{0} zaten admin modunda. Önce onu kapatın; aynı anda yalnızca bir PC admin modunda olmalı.", Pick(other, "bpc_name")));
                }
                string action = enable ? "enable" : "disable";
                if (deviceIds == null || deviceIds.Count == 0)
                {
                    var disks = AsRows(IcafeCall("GET", string.Format("bootPcs/{0}/{1}SuperClientInit", Uri.EscapeDataString(id), action), null))
                        .Select(r => new Dictionary<string, object> { { "id", Pick(r, "id") }, { "name", Pick(r, "name") }, { "path", Pick(r, "path") } })
                        .Where(d => d["id"] != null).ToList();
                    if (disks.Count == 0) throw new UserError("iCafe bu PC için disk listesi döndürmedi.");
                    return new Dictionary<string, object> { { "disks", disks } };
                }

                var ic = Icafe;
                string cloud = CloudBase(ic);
                string wsAction = action + "_super_client";
                object data;
                try
                {
                    data = PanelSocket(cloud, ic, (ws, ct) =>
                    {
                        // Açarken: { pc_id, device_ids }. Kapatırken panel değişiklikleri imaja yazar ve her disk için
                        // açıklamalı geri yükleme noktası oluşturur: { pc_id, update_image: 1, devices: [{ device_id, is_recovery: 1, recovery_description }] }.
                        var payload = new Dictionary<string, object> { { "pc_id", pcId } };
                        if (enable) payload["device_ids"] = deviceIds;
                        else
                        {
                            string note = string.IsNullOrWhiteSpace(description) ? "PlayCafe" : description.Trim();
                            payload["update_image"] = 1;
                            payload["devices"] = deviceIds.Select(d => new Dictionary<string, object>
                            {
                                { "device_id", d }, { "is_recovery", 1 }, { "recovery_description", note },
                            }).ToList();
                        }
                        WsSend(ws, new Dictionary<string, object>
                        {
                            { "action", wsAction }, { "target", "boot" }, { "type", "request" }, { "from", "web" }, { "version", 2 },
                            { "data", payload },
                        }, ct);
                        return (object)WsWaitResponse(ws, wsAction, ct);
                    });
                }
                catch (Exception e)
                {
                    string reason = e.GetBaseException().Message;
                    Log(string.Format("{0}: admin modu {1} gönderilemedi ({2})", name, enable ? "açma" : "kapatma", reason));
                    throw new UserError("Admin modu komutu gönderilemedi: " + reason);
                }
                System.Threading.Thread.Sleep(1500);

                bool? inSuper = null;
                try
                {
                    var after = Rows("bootPcs").FirstOrDefault(x => Pick(x, "bpc_id") == id);
                    if (after != null) inSuper = Pick(after, "bpc_device_in_super") == "1";
                }
                catch { }
                Log(string.Format("{0}: admin modu (süper istemci) {1} komutu gönderildi; CCBoot durumu: {2}", name,
                    enable ? "açma" : "kapatma", inSuper == null ? "okunamadı" : inSuper.Value ? "admin modunda" : "normal"));
                return new Dictionary<string, object> { { "inSuper", inSuper }, { "response", data } };
            }

            // iCafe sağ tık > Session menüsü. Kasada istasyona bağlı PC'lerde oturum normalde İstasyonlar ekranından
            // açılır (ücreti bu uygulama alır); burada açılan oturumun ücretini iCafe tutar.
            public static object Session(Dictionary<string, object> b)
            {
                string name = S(b, "name");
                string kind = S(b, "kind");
                if (string.IsNullOrEmpty(name)) throw new UserError("PC seçin.");
                if (S(b, "force") != "True")
                {
                    string station;
                    lock (Sync)
                        station = Db.Stations.Where(s => string.Equals(s.IcafePcName, name, StringComparison.OrdinalIgnoreCase))
                            .Select(s => s.Name).FirstOrDefault();
                    if (station != null)
                        throw new UserError(string.Format("STATION:{0} kasada {1} istasyonuna bağlı.", name, station));
                }
                string method = S(b, "method") == "card" ? "2" : "0";
                int hours = Math.Max(0, I(b, "hours", 0));
                int minutes = Math.Max(0, I(b, "minutes", 0));
                string label;
                switch (kind)
                {
                    case "prepaid":
                        {
                            decimal amount = D(b, "amount", 0);
                            if (amount <= 0) throw new UserError("Tutar girin.");
                            int total = hours * 60 + minutes;
                            if (total <= 0) throw new UserError("Süre girin.");
                            // Panelin gönderdiğiyle aynı: pc_add_time_type 0 = dakika; ödeme türü yazıyla.
                            IcafeCall("POST", "pcSessions/addTimeMoney", new Dictionary<string, object>
                            {
                                { "pc_name", new[] { name } }, { "pc_cost", new[] { amount } },
                                { "pc_add_time_type", new[] { 0 } }, { "pc_add_value", new[] { total } },
                                { "payment_method", S(b, "method") == "card" ? "credit_card" : "cash" },
                            });
                            label = string.Format("ön ödemeli oturum ({0} dk, {1:0.00} TL)", total, amount);
                            break;
                        }
                    case "postpaid":
                    case "free":
                        {
                            if (kind == "free" && hours == 0 && minutes == 0) throw new UserError("Süre girin.");
                            IcafePcCall(kind == "free" ? "pcSessions/freeSession" : "pcSessions/postpaidSession", name, delegate(object id)
                            {
                                return new Dictionary<string, object> { { "pcs", new[] { id } }, { "duration_hours", hours }, { "duration_mins", minutes } };
                            });
                            label = string.Format("{0} oturum ({1} sa {2} dk)", kind == "free" ? "ücretsiz" : "sonradan ödemeli", hours, minutes);
                            break;
                        }
                    case "member":
                        {
                            string account = (S(b, "member") ?? "").Trim();
                            if (account == "") throw new UserError("Üye hesabı girin.");
                            IcafeCall("POST", "pcSessions/memberSession", new Dictionary<string, object> { { "pc_name", name }, { "member_account", account } });
                            label = "üye oturumu (" + account + ")";
                            break;
                        }
                    case "offer":
                        {
                            string offerId = S(b, "offerId");
                            long numeric;
                            if (!long.TryParse(offerId, out numeric)) throw new UserError("Paket seçin.");
                            IcafePcCall("pcSessions/addOffer", name, delegate(object id)
                            {
                                return new Dictionary<string, object> { { "pcs", new[] { id } }, { "offer_id", numeric }, { "offer_payment_method", method } };
                            });
                            label = "paket oturumu (" + (S(b, "offerName") ?? offerId) + ")";
                            break;
                        }
                    case "checkout":
                        IcafeCheckout(name, S(b, "method") == "card" ? "card" : "cash");
                        label = "oturum kapatıldı";
                        break;
                    default:
                        throw new UserError("Geçersiz oturum türü.");
                }
                IcafePushClient(name);
                Log(string.Format("{0}: iCafe {1}", name, label));
                return null;
            }

            // PC'ye uygulanabilecek paketler (iCafe'deki "Start offer session" listesi).
            public static object Offers(string name)
            {
                var data = IcafePcCall("pcSessions/initOffer", name, delegate(object id)
                {
                    return new Dictionary<string, object> { { "pcs", new[] { id } } };
                });
                var dict = data as Dictionary<string, object>;
                object list = data;
                if (dict != null)
                    foreach (var key in new[] { "offers", "offer_list", "products", "data" })
                        if (dict.ContainsKey(key)) { list = dict[key]; break; }
                return AsRows(list).Select(r => new Dictionary<string, object>
                {
                    { "id", Pick(r, "offer_id", "product_id", "id") },
                    { "name", Pick(r, "offer_name", "product_name", "name") },
                    { "price", Pick(r, "offer_price", "product_price", "price") },
                    { "duration", Pick(r, "offer_duration", "product_duration", "duration", "offer_time") },
                    { "raw", r },
                }).Where(o => o["id"] != null).ToList();
            }

            // Oturum geçmişi ve fatura kayıtları (iCafe: Session history / Billing logs). Biçim sürüme göre değiştiği için ham döner.
            public static object History(string name)
            {
                if (string.IsNullOrEmpty(name)) throw new UserError("PC seçin.");
                string q = Uri.EscapeDataString(name);
                Func<string, object> safe = delegate(string path)
                {
                    try { return AsRows(IcafeCall("GET", path, null)).Take(100).ToList(); }
                    catch (Exception e) { return e.Message; }
                };
                return new Dictionary<string, object>
                {
                    { "sessions", safe("billingLogs/action/sessionHistory?page=1&pc=" + q) },
                    { "usage", safe("pcSessions/usageHistory?pc_name=" + q) },
                    { "billing", safe("billingLogs?page=1&pc=" + q) },
                };
            }

            // Lisans havuzu: iCafe'de Games > License pool. Yanıt biçimi sürüme göre değişebildiği için alan adları esnek okunur.
            public static object Licenses()
            {
                var result = new List<Dictionary<string, object>>();
                foreach (var row in Rows("poolLicenses"))
                {
                    object nested = null;
                    foreach (var key in new[] { "licenses", "license_list", "accounts" })
                        if (row.TryGetValue(key, out nested) && nested != null) break;
                    var children = nested == null ? null : AsRows(nested).ToList();
                    if (children != null && children.Count > 0)
                        foreach (var lic in children) result.Add(License(lic, row));
                    else
                        result.Add(License(row, null));
                }
                return result;
            }

            static Dictionary<string, object> License(Dictionary<string, object> lic, Dictionary<string, object> pool)
            {
                string status = Pick(lic, "license_status", "status", "license_state", "state", "locked", "license_locked", "is_locked");
                string s = (status ?? "").ToLowerInvariant();
                bool locked = s == "1" || s == "true" || s.Contains("lock") || s.Contains("kilit") || s.Contains("block");
                if (s.Contains("unlock")) locked = false;
                return new Dictionary<string, object>
                {
                    { "poolId", Pick(lic, "pool_id", "license_pool_id") ?? (pool == null ? null : Pick(pool, "pool_id", "id")) },
                    { "pool", (pool == null ? null : Pick(pool, "pool_name", "name", "game_name")) ?? Pick(lic, "pool_name", "game_name") },
                    { "account", Pick(lic, "license_account", "account", "steam_account", "username") },
                    { "pc", Pick(lic, "license_pc_name", "pc_name", "license_pc", "using_pc") },
                    { "member", Pick(lic, "license_member_account", "member_account") },
                    { "status", status },
                    { "locked", locked },
                    { "raw", lic },
                };
            }

            public static object Unlock(string poolId, string account)
            {
                if (string.IsNullOrEmpty(poolId) || string.IsNullOrEmpty(account)) throw new UserError("Havuz ve hesap bilgisi eksik.");
                IcafeCall("GET", string.Format("pools/{0}/licenses/action/unlock?license_account={1}",
                    Uri.EscapeDataString(poolId), Uri.EscapeDataString(account)), null);
                Log("Steam hesabının kilidi açıldı: " + account);
                return null;
            }

            // iCafe'nin "Remote control"ü: PC'den bulut üzerinden geçici bağlantı anahtarı (sid) alınır, ağlar ayrı olsa da çalışır.
            // Anahtar yalnızca panel girişiyle açılan canlı bağlantıdan (novnc_start) gelir; API anahtarı buna yetmez.
            static string CloudBase(IcafeSettings ic)
            {
                string apiBase = string.IsNullOrWhiteSpace(ic.ApiBase) ? "https://api.icafecloud.com" : ic.ApiBase.Trim().TrimEnd('/');
                if (apiBase.IndexOf("api.icafecloud.com", StringComparison.OrdinalIgnoreCase) < 0) return apiBase;
                var config = IcafeCall("GET", "configs/action/vncServerCode", null) as Dictionary<string, object>;
                string code = config == null ? null : Pick(config, "vnc_server_code");
                if (string.IsNullOrEmpty(code)) throw new UserError("iCafe bulut sunucusu öğrenilemedi. Ayarlar > iCafeCloud > Bulut sunucu alanını doldurun.");
                knownCloud = "https://" + code + ".icafecloud.com";
                return knownCloud;
            }

            public static object RemoteLink(string name)
            {
                if (string.IsNullOrEmpty(name)) throw new UserError("PC adı eksik.");
                var ic = Icafe;
                string cloud = CloudBase(ic);
                string sid;
                try { sid = PanelSocket(cloud, ic, (ws, ct) => NovncSid(ws, name, ct)); }
                catch (Exception e)
                {
                    string reason = e.GetBaseException().Message;
                    Log(string.Format("{0}: bulut uzaktan bağlantı anahtarı alınamadı ({1})", name, reason));
                    throw new UserError("iCafe bulut bağlantısı alınamadı: " + reason);
                }
                if (!System.Text.RegularExpressions.Regex.IsMatch(sid, "^[0-9A-Za-z:_-]+$")) throw new UserError("iCafe beklenmeyen bir anahtar döndürdü.");
                Log(name + ": bulut uzaktan bağlantı açıldı");
                return new Dictionary<string, object>
                {
                    { "url", string.Format("{0}/novnc/vnc_lite.htm?quality=5&compression=5&scale=true&license={1}&sid={2}", cloud, Uri.EscapeDataString(ic.CafeId.Trim()), sid) },
                };
            }

            class WsLoginRejected : Exception { public WsLoginRejected(string m) : base(m) { } }

            // Panel girişi yapıp canlı bağlantıyı (WebSocket) açar, giriş sonrası verilen işi çalıştırır.
            static T PanelSocket<T>(string cloud, IcafeSettings ic, Func<ClientWebSocket, CancellationToken, T> work)
            {
                string license = (ic.PanelLicense ?? "").Trim(), user = (ic.PanelUser ?? "").Trim();
                string password = ReadPanelPassword();
                if (license == "" || user == "" || string.IsNullOrEmpty(password))
                    throw new UserError("Ayarlar > iCafeCloud > Panel girişi alanlarını doldurun");
                var login = PanelLogin(cloud, license, user, password);

                string wss = null;
                var configs = login.ContainsKey("configs") ? login["configs"] as Dictionary<string, object> : null;
                if (configs != null) wss = Pick(configs, "wss_server");
                if (string.IsNullOrEmpty(wss)) wss = System.Text.RegularExpressions.Regex.Replace(cloud, "^http", "ws", System.Text.RegularExpressions.RegexOptions.IgnoreCase) + "/wss";

                // Panelin canlı bağlantı girişinde hangi değeri kullandığı yanıttan kesin anlaşılmıyor; ikisi de sırayla denenir.
                var staff = login.ContainsKey("staff") ? login["staff"] as Dictionary<string, object> : null;
                var tokens = new[] { staff == null ? null : Pick(staff, "staff_last_token"), Pick(login, "token") }.Where(t => !string.IsNullOrEmpty(t)).ToList();
                if (tokens.Count == 0) throw new Exception("panel girişi anahtar döndürmedi");
                WsLoginRejected rejected = null;
                foreach (var token in tokens)
                {
                    try { return OverSocket(wss, user, token, ic, work); }
                    catch (WsLoginRejected e) { rejected = e; }
                }
                throw rejected;
            }

            internal static Dictionary<string, object> PanelLogin(string cloud, string license, string user, string password)
            {
                var offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now);
                string form = FormEncode(new Dictionary<string, object>
                {
                    { "licenseName", license }, { "staffName", user }, { "staffPassword", password }, { "langcode", "en" },
                    { "timezone", (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString(@"hh\:mm") },
                });
                string text;
                try
                {
                    text = Http("POST", cloud + "/api/v2/auth/login", form, new Dictionary<string, string> { { "Origin", "https://cp.icafecloud.com" } }, 15000, "application/x-www-form-urlencoded");
                }
                catch (WebException e) { throw new Exception("panele ulaşılamadı: " + e.Message); }
                catch (Exception e)
                {
                    string m = e.Message.Replace(password, "***");
                    throw new Exception("panel girişi reddedildi: " + (m.Length > 200 ? m.Substring(0, 200) + "…" : m));
                }
                var result = Json.DeserializeObject(text) as Dictionary<string, object>;
                if (result == null) throw new Exception("panel girişi beklenmeyen yanıt verdi");
                if (Pick(result, "code") != "200") throw new Exception("panel girişi reddedildi: " + (Pick(result, "message") ?? Pick(result, "code") ?? "sebep belirtilmedi"));
                var data = result.ContainsKey("data") ? result["data"] as Dictionary<string, object> : null;
                if (data == null) throw new Exception("panel girişi beklenmeyen yanıt verdi");
                return data;
            }

            static T OverSocket<T>(string wss, string user, string token, IcafeSettings ic, Func<ClientWebSocket, CancellationToken, T> work)
            {
                long cafeId;
                long.TryParse(ic.CafeId.Trim(), out cafeId);
                using (var cts = new CancellationTokenSource(20000))
                using (var ws = new ClientWebSocket())
                {
                    ws.Options.SetRequestHeader("Origin", "https://cp.icafecloud.com");
                    ws.ConnectAsync(new Uri(wss), cts.Token).Wait();
                    WsSend(ws, new Dictionary<string, object>
                    {
                        { "action", "login" }, { "version", 2 }, { "type", "request" }, { "from", "web" }, { "target", "wss-server" },
                        { "data", new Dictionary<string, object> { { "icafe_id", cafeId }, { "user_name", user }, { "token", token }, { "type", "web" } } },
                    }, cts.Token);
                    WsWaitResponse(ws, "login", cts.Token);
                    return work(ws, cts.Token);
                }
            }

            static string NovncSid(ClientWebSocket ws, string name, CancellationToken token)
            {
                {
                    WsSend(ws, new Dictionary<string, object>
                    {
                        { "action", "novnc_start" }, { "target", "client" }, { "type", "request" }, { "from", "web" }, { "version", 2 },
                        { "data", new Dictionary<string, object> { { "pc_name", name } } },
                    }, token);
                    while (true)
                    {
                        var data = WsWaitResponse(ws, "novnc_start", token);
                        // Aynı anda panelden başka PC'ye bağlanan biri varsa onun yanıtı da buraya düşebilir.
                        string pc = data == null ? null : Pick(data, "pc_name");
                        if (pc != null && !string.Equals(pc, name, StringComparison.OrdinalIgnoreCase)) continue;
                        string sid = data == null ? null : Pick(data, "sid");
                        if (string.IsNullOrEmpty(sid)) throw new Exception("PC bağlantı anahtarı döndürmedi");
                        return sid;
                    }
                }
            }

            static void WsSend(ClientWebSocket ws, object message, CancellationToken token)
            {
                var bytes = Encoding.UTF8.GetBytes(Json.Serialize(message));
                ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token).Wait();
            }

            // Araya giren durum mesajlarını atlayıp istenen işlemin yanıtını bekler.
            static Dictionary<string, object> WsWaitResponse(ClientWebSocket ws, string action, CancellationToken token)
            {
                var buffer = new byte[65536];
                while (true)
                {
                    using (var ms = new MemoryStream())
                    {
                        WebSocketReceiveResult r;
                        do
                        {
                            r = ws.ReceiveAsync(new ArraySegment<byte>(buffer), token).Result;
                            if (r.MessageType == WebSocketMessageType.Close)
                            {
                                if (action == "login") throw new WsLoginRejected("iCafe canlı bağlantıya girişi kapattı");
                                throw new Exception("iCafe bağlantıyı kapattı (" + action + ")");
                            }
                            ms.Write(buffer, 0, r.Count);
                        } while (!r.EndOfMessage);
                        var msg = Json.DeserializeObject(Encoding.UTF8.GetString(ms.ToArray())) as Dictionary<string, object>;
                        if (msg == null || Pick(msg, "action") != action || Pick(msg, "type") != "response") continue;
                        if (Pick(msg, "status") != "success")
                        {
                            var fail = msg.ContainsKey("data") ? msg["data"] as Dictionary<string, object> : null;
                            string why = string.Format("{0} reddedildi: {1}", action, Pick(msg, "message") ?? (fail == null ? null : Pick(fail, "message")) ?? "sebep belirtilmedi");
                            if (action == "login") throw new WsLoginRejected(why);
                            throw new Exception(why);
                        }
                        return msg.ContainsKey("data") ? msg["data"] as Dictionary<string, object> : null;
                    }
                }
            }

            // İstasyon kartındaki düğme: yalnızca bu PC'ye bağlı görünen hesapların kilidini açar.
            // "ALPSTATION-01", "alpstation 1", "ALPSTATION1" aynı PC sayılır.
            static string NormPc(string s)
            {
                if (string.IsNullOrWhiteSpace(s)) return "";
                var cleaned = new string(s.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
                return System.Text.RegularExpressions.Regex.Replace(cleaned, @"0+(\d)", "$1");
            }

            public static object UnlockPc(string name)
            {
                if (string.IsNullOrEmpty(name)) throw new UserError("PC adı eksik.");
                var all = ((List<Dictionary<string, object>>)Licenses())
                    .Where(l => !string.IsNullOrEmpty(l["account"] as string) && !string.IsNullOrEmpty(l["poolId"] as string)).ToList();
                // PC adı yalnızca "pc" alanında değil, lisans kaydının herhangi bir alanında aranır
                // (kilitli hesaplarda iCafe PC adını farklı alanda tutabiliyor). Büyük/küçük harf, tire ve baştaki sıfırlar önemsenmez.
                string want = NormPc(name);
                Func<Dictionary<string, object>, bool> onThisPc = l =>
                {
                    if (NormPc(l["pc"] as string) == want) return true;
                    var raw = l["raw"] as Dictionary<string, object>;
                    return raw != null && raw.Values.Any(v => v is string && NormPc((string)v) == want);
                };
                var mine = all.Where(onThisPc).ToList();
                // Yalnızca bu PC'nin hesabı açılır; başka PC'lerin hesaplarına dokunulmaz.
                if (mine.Count == 0)
                {
                    // Teşhis için: havuz kayıtlarında görünen PC adları hata mesajında listelenir.
                    var seen = all.Select(l => l["pc"] as string).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
                    Log(string.Format("Steam kilidi: {0} için hesap bulunamadı. Havuzdaki PC adları: {1}", name, seen.Count == 0 ? "(hiçbiri)" : string.Join(", ", seen)));
                    throw new UserError(name + " için kayıtlı Steam hesabı bulunamadı. " + (seen.Count == 0
                        ? "Lisans havuzundaki kayıtlarda hiç PC adı yok; hesabı Bilgisayarlar > Steam hesapları'ndan açın."
                        : "Havuzda görünen PC'ler: " + string.Join(", ", seen) + "."));
                }
                // Kilitli olanlar açılır; kilit durumu okunamıyorsa (hiçbiri kilitli görünmüyorsa) PC'nin tüm hesapları açılır.
                if (mine.Any(l => (bool)l["locked"])) mine = mine.Where(l => (bool)l["locked"]).ToList();
                var opened = new List<string>();
                var errors = new List<string>();
                foreach (var l in mine)
                {
                    string account = (string)l["account"];
                    try { Unlock((string)l["poolId"], account); opened.Add(account); }
                    catch (Exception ex) { errors.Add(account + ": " + ex.Message); }
                }
                if (opened.Count == 0) throw new UserError("Kilit açılamadı — " + string.Join("; ", errors));
                return new Dictionary<string, object>
                {
                    { "message", name + ": " + string.Join(", ", opened) + " kilidi açıldı" + (errors.Count > 0 ? " (açılamayan: " + string.Join("; ", errors) + ")" : "") },
                };
            }
        }
    }

    // ---------- Ödeal ----------

    public static class OdealClient
    {
        // Ödeal fiziki POS'a sepet gönderme (D2D) API'si yalnızca Ödeal'in verdiği entegrasyon
        // dokümanı ve anahtarlarla kullanılabiliyor. Doküman gelince bu metot doldurulacak:
        //  - sepet referansı olarak payment.Id kullanılmalı (aynı ödeme iki kez çekilmesin),
        //  - nakit için CASH, kart için CREDITCARD ödeme seçeneği,
        //  - çekilecek tutar App.CardOf(payment.Sale): karışık ödemede (nakit + kart) yalnızca kart kısmı,
        //    nakit kısmı kasada alınmıştır (Ödeal sepeti destekliyorsa CASH satırı olarak da eklenebilir),
        //  - terminal eşleşmesi settings.ExternalDeviceKey ile (Ödeal'deki cihaz adı).
        // O zamana kadar ödeme "manuel" akışla (tutar ekranda, kasiyer onaylar) tamamlanır.
        public static void SendBasket(Payment payment, OdealSettings settings)
        {
            if (string.IsNullOrEmpty(settings.MerchantKey) || string.IsNullOrEmpty(settings.SecretKey) || string.IsNullOrEmpty(settings.ExternalDeviceKey))
                throw new UserError("Ödeal anahtarları girilmemiş. Tutarı POS'a elle girip onaylayın.");
            throw new UserError("Ödeal API bağlantısı henüz etkin değil (Ödeal entegrasyon dokümanı bekleniyor). Tutarı POS'a elle girip onaylayın.");
        }
    }
}
