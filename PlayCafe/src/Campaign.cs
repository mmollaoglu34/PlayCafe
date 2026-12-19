// Süre kampanyaları: "2 saat oyna 30 dk bizden", "1 saat oyna 15 dk kazan" gibi.
// Oturum başlarken o an geçerli kampanyalar oturuma kopyalanır (sonradan yapılan ayar değişikliği açık oturumu etkilemez).
// Hesapta bedava dakikalar ücretlendirilen süreden düşülür; birden fazla kampanya uyuyorsa müşteriye en avantajlısı uygulanır.
// Süreli oturumda bedava süre limite eklenir: 2 saat seçilince 2 saat 30 dk açılır, ücreti 2 saat olur.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PlayCafe
{
    public class Campaign
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool Active { get; set; }
        // Bu kadar dakika oynayana FreeMinutes dakika bedava.
        public int PlayMinutes { get; set; }
        public int FreeMinutes { get; set; }
        // Bedava süre oturum başına bir kez verilir (kullanıcı isteği). Alan, eski kayıtlarla uyum için duruyor; her zaman false kaydedilir.
        public bool Repeat { get; set; }
        // Geçerli bölümler (StationType.Key). Boşsa tüm bölümler.
        public List<string> Types { get; set; }
        // Geçerli günler (0 = Pazar … 6 = Cumartesi). Boşsa her gün.
        public List<int> Days { get; set; }
        // Geçerli saat aralığı (oturumun başladığı saat). İkisi de 0 ise tüm gün. 22-02 gibi gece yarısını geçebilir.
        public int FromHour { get; set; }
        public int ToHour { get; set; }
        // İsteğe bağlı tarih aralığı (yyyy-MM-dd, iki uç dahil).
        public string DateFrom { get; set; }
        public string DateTo { get; set; }
        public Campaign() { Active = true; Repeat = false; Types = new List<string>(); Days = new List<int>(); }
    }

    // Oturuma kopyalanan kampanya bilgisi.
    public class SessionCampaign
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int PlayMinutes { get; set; }
        public int FreeMinutes { get; set; }
        public bool Repeat { get; set; }
    }

    public static partial class App
    {
        static string CampaignLabel(int play, int free)
        {
            return DurText(play) + " oyna " + DurText(free) + " bizden";
        }

        static string DurText(int m)
        {
            if (m >= 60 && m % 60 == 0) return (m / 60) + " saat";
            if (m > 60) return (m / 60) + " saat " + (m % 60) + " dk";
            return m + " dk";
        }

        // Bu istasyonda şu an başlayan oturuma uyan kampanyalar.
        static List<SessionCampaign> CampaignsFor(Station st, long now)
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds(now).ToLocalTime().DateTime;
            string today = local.ToString("yyyy-MM-dd");
            return (Db.Campaigns ?? new List<Campaign>()).Where(c =>
            {
                if (!c.Active || c.PlayMinutes <= 0 || c.FreeMinutes <= 0) return false;
                if (c.Types != null && c.Types.Count > 0 && !c.Types.Contains(st.Type)) return false;
                if (c.Days != null && c.Days.Count > 0 && !c.Days.Contains((int)local.DayOfWeek)) return false;
                if (!string.IsNullOrEmpty(c.DateFrom) && string.CompareOrdinal(today, c.DateFrom) < 0) return false;
                if (!string.IsNullOrEmpty(c.DateTo) && string.CompareOrdinal(today, c.DateTo) > 0) return false;
                if (c.FromHour != c.ToHour)
                {
                    int h = local.Hour;
                    bool inside = c.FromHour < c.ToHour ? h >= c.FromHour && h < c.ToHour : h >= c.FromHour || h < c.ToHour;
                    if (!inside) return false;
                }
                return true;
            }).Select(c => new SessionCampaign
            {
                Id = c.Id, Name = string.IsNullOrWhiteSpace(c.Name) ? CampaignLabel(c.PlayMinutes, c.FreeMinutes) : c.Name.Trim(),
                PlayMinutes = c.PlayMinutes, FreeMinutes = c.FreeMinutes, Repeat = c.Repeat,
            }).ToList();
        }

        // Oynanan süreden bedava düşülecek dakika. Her (oyna + bedava) döngüsünün son kısmı bedavadır:
        // 2 saat + 30 dk kampanyasında 2 sa 10 dk oynayan 2 saat, 2 sa 40 dk oynayan 2 sa 10 dk öder.
        static int FreeOf(SessionCampaign c, int played)
        {
            if (c.PlayMinutes <= 0 || c.FreeMinutes <= 0 || played <= c.PlayMinutes) return 0;
            if (!c.Repeat) return Math.Min(c.FreeMinutes, played - c.PlayMinutes);
            int cycle = c.PlayMinutes + c.FreeMinutes;
            int full = played / cycle;
            int rest = played - full * cycle;
            return full * c.FreeMinutes + Math.Max(0, rest - c.PlayMinutes);
        }

        static int BestFree(List<SessionCampaign> list, int played, out SessionCampaign best)
        {
            best = null;
            int max = 0;
            if (list == null) return 0;
            foreach (var c in list)
            {
                int f = FreeOf(c, played);
                if (f > max) { max = f; best = c; }
            }
            return max;
        }

        // Ödenen dakikaya karşılık açılacak toplam süre (süreli oturum): 120 dk ödeyen 150 dk oynar.
        static int TotalForPaid(List<SessionCampaign> list, int paid)
        {
            int total = paid;
            if (list == null || paid <= 0) return total;
            foreach (var c in list)
            {
                if (c.PlayMinutes <= 0 || c.FreeMinutes <= 0) continue;
                int bonus = c.Repeat ? (paid / c.PlayMinutes) * c.FreeMinutes : (paid >= c.PlayMinutes ? c.FreeMinutes : 0);
                total = Math.Max(total, paid + bonus);
            }
            return total;
        }

        // Toplam süreden ücretli kısmı.
        static int PaidOfTotal(List<SessionCampaign> list, int total)
        {
            SessionCampaign best;
            return total - BestFree(list, total, out best);
        }

        static object CampaignApi(string route, Dictionary<string, object> b)
        {
            switch (route)
            {
                case "campaigns":
                    {
                        // Kullanım: son 30 günde kapanan hesaplarda kaç kez uygulandı, kaç dakika bedava verildi.
                        long since = Now() - 30L * 24 * 3600 * 1000;
                        var used = Db.Sales.Where(x => x.At >= since && x.CampaignMinutes > 0 && x.CampaignId != null)
                            .GroupBy(x => x.CampaignId)
                            .ToDictionary(g => g.Key, g => (object)new Dictionary<string, object> { { "count", g.Count() }, { "minutes", g.Sum(x => x.CampaignMinutes) } });
                        return new Dictionary<string, object>
                        {
                            { "list", Db.Campaigns }, { "usage", used },
                            { "types", Db.Settings.StationTypes.Select(t => new Dictionary<string, object> { { "key", t.Key }, { "name", t.Name } }).ToList() },
                        };
                    }

                case "campaigns/save":
                    {
                        string id = S(b, "id");
                        Campaign c;
                        if (string.IsNullOrEmpty(id))
                        {
                            c = new Campaign { Id = NewId() };
                            Db.Campaigns.Add(c);
                        }
                        else
                        {
                            c = Db.Campaigns.FirstOrDefault(x => x.Id == id);
                            if (c == null) throw new UserError("Kampanya bulunamadı.");
                        }
                        int play = I(b, "playMinutes", 0), free = I(b, "freeMinutes", 0);
                        if (play <= 0) throw new UserError("Kaç dakika oynayana verileceğini yazın.");
                        if (free <= 0) throw new UserError("Bedava süreyi yazın.");
                        int from = Math.Max(0, Math.Min(23, I(b, "fromHour", 0))), to = Math.Max(0, Math.Min(24, I(b, "toHour", 0)));
                        if (to == 24) to = 0;
                        string dFrom = CheckDate(S(b, "dateFrom")), dTo = CheckDate(S(b, "dateTo"));
                        if (dFrom != null && dTo != null && string.CompareOrdinal(dFrom, dTo) > 0) throw new UserError("Bitiş tarihi başlangıçtan önce olamaz.");
                        c.Name = (S(b, "name") ?? "").Trim();
                        c.PlayMinutes = play;
                        c.FreeMinutes = free;
                        c.Repeat = false;
                        c.Active = S(b, "active") != "False";
                        c.Types = List(b, "types").Select(x => Convert.ToString(x)).Where(x => Db.Settings.StationTypes.Any(t => t.Key == x)).Distinct().ToList();
                        c.Days = List(b, "days").Select(x => Convert.ToInt32(x, CultureInfo.InvariantCulture)).Where(x => x >= 0 && x <= 6).Distinct().OrderBy(x => x).ToList();
                        if (c.Days.Count == 7) c.Days.Clear();
                        c.FromHour = from;
                        c.ToHour = to;
                        c.DateFrom = dFrom;
                        c.DateTo = dTo;
                        Log(string.Format("Kampanya kaydedildi: {0} ({1})", c.Name == "" ? CampaignLabel(play, free) : c.Name, c.Active ? "açık" : "kapalı"));
                        return c;
                    }

                case "campaigns/delete":
                    {
                        var c = Db.Campaigns.FirstOrDefault(x => x.Id == S(b, "id"));
                        if (c == null) throw new UserError("Kampanya bulunamadı.");
                        Db.Campaigns.Remove(c);
                        Log("Kampanya silindi: " + (string.IsNullOrEmpty(c.Name) ? CampaignLabel(c.PlayMinutes, c.FreeMinutes) : c.Name));
                        return null;
                    }
            }
            throw new UserError("Bilinmeyen istek: " + route);
        }

        static string CheckDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            DateTime d;
            if (!DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                throw new UserError("Tarih geçersiz: " + s);
            return d.ToString("yyyy-MM-dd");
        }
    }
}
