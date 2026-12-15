// PlayCafe analiz (dashboard) hesapları: seçilen tarih aralığında ciro, ürün, istasyon, oturum ve saat dağılımları.
using System;
using System.Collections.Generic;
using System.Linq;

namespace PlayCafe
{
    public static partial class App
    {
        // İş günü: gece 00:00 ile gün başlangıç saati (Ayarlar, varsayılan 06:00) arasındaki işlemler önceki güne yazılır.
        static int DayStart { get { return Math.Max(0, Math.Min(12, Db.Settings.DayStartHour)); } }

        static string DayOf(long at)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().AddHours(-DayStart).ToString("yyyy-MM-dd");
        }

        static string BusinessToday()
        {
            return DateTime.Now.AddHours(-DayStart).ToString("yyyy-MM-dd");
        }

        static DateTime LocalOf(long at)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().DateTime;
        }

        // Satışın istasyon dilimleri. Eski kayıtlarda dilim yoksa tüm süre hesabın kapandığı istasyona yazılır.
        static List<SalePart> PartsOf(Sale s)
        {
            if (s.Parts != null && s.Parts.Count > 0) return s.Parts;
            var st = Db.Stations.FirstOrDefault(x => x.Id == s.SourceId);
            string name = st != null ? st.Name : (s.Label ?? "").Split(new[] { " → " }, StringSplitOptions.None).Last();
            return new List<SalePart> { new SalePart { Station = name, Minutes = s.Minutes } };
        }

        static string ProductCategory(LineItem item)
        {
            var p = Db.Products.FirstOrDefault(x => x.Id == item.ProductId);
            return p == null || string.IsNullOrWhiteSpace(p.Category) ? "Diğer" : p.Category;
        }

        static string CategoryOfStation(string stationName)
        {
            var st = Db.Stations.FirstOrDefault(x => string.Equals(x.Name, stationName, StringComparison.OrdinalIgnoreCase));
            var type = st == null ? null : TypeOf(st);
            if (type == null) return "Diğer";
            return string.IsNullOrWhiteSpace(type.Category) ? type.Name : type.Category;
        }

        static object Stats(string from, string to)
        {
            string today = BusinessToday();
            if (string.IsNullOrEmpty(from)) from = today;
            if (string.IsNullOrEmpty(to)) to = from;
            if (string.CompareOrdinal(from, to) > 0) { var t0 = from; from = to; to = t0; }
            Func<long, bool> inRange = at => { string d = DayOf(at); return string.CompareOrdinal(d, from) >= 0 && string.CompareOrdinal(d, to) <= 0; };

            var sales = Db.Sales.Where(s => inRange(s.At)).ToList();
            var sessions = sales.Where(s => s.Kind == "station").ToList();
            var free = Db.FreeSessions.Where(f => inRange(f.At)).ToList();
            var cancelled = Db.CancelledSessions.Where(c => inRange(c.At)).ToList();
            var staff = Db.StockMoves.Where(m => m.Kind == "staff" && inRange(m.At)).ToList();

            // Günlük seri: aralıktaki her gün (satış olmayan günler 0).
            var daily = new List<Dictionary<string, object>>();
            DateTime d0, d1;
            if (DateTime.TryParse(from, out d0) && DateTime.TryParse(to, out d1) && (d1 - d0).TotalDays <= 400)
            {
                var byDay = sales.GroupBy(s => DayOf(s.At)).ToDictionary(g => g.Key, g => g.ToList());
                for (var d = d0; d <= d1; d = d.AddDays(1))
                {
                    string key = d.ToString("yyyy-MM-dd");
                    List<Sale> l;
                    byDay.TryGetValue(key, out l);
                    l = l ?? new List<Sale>();
                    daily.Add(new Dictionary<string, object>
                    {
                        { "day", key }, { "total", l.Sum(s => s.Total) },
                        { "time", l.Sum(s => s.TimeCost) }, { "items", l.Sum(s => s.ItemsTotal) },
                        { "sessions", l.Count(s => s.Kind == "station") },
                    });
                }
            }

            // Ürünler: satılan adet, ciro, maliyet, kâr.
            var products = sales.SelectMany(s => s.Items ?? new List<LineItem>()).Where(i => !i.Custom)
                .GroupBy(i => i.ProductId ?? i.Name)
                .Select(g => new Dictionary<string, object>
                {
                    { "name", g.First().Name }, { "qty", g.Sum(i => i.Qty) },
                    { "category", ProductCategory(g.First()) },
                    { "revenue", g.Sum(i => i.Price * i.Qty) }, { "cost", g.Sum(i => i.Cost * i.Qty) },
                    { "profit", g.Sum(i => (i.Price - i.Cost) * i.Qty) },
                })
                .OrderByDescending(x => (int)x["qty"]).ToList();

            // İstasyonlar: oturum sayısı, oynanan dakika, süre geliri (istasyonlar arası geçişte dakikaya göre paylaştırılır).
            var stationRows = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            Action<string, int, decimal, bool> addStation = (name, minutes, revenue, counted) =>
            {
                Dictionary<string, object> r;
                if (!stationRows.TryGetValue(name, out r))
                {
                    r = new Dictionary<string, object> { { "name", name }, { "category", CategoryOfStation(name) }, { "sessions", 0 }, { "minutes", 0 }, { "revenue", 0m }, { "freeMinutes", 0 } };
                    stationRows[name] = r;
                }
                if (counted) r["sessions"] = (int)r["sessions"] + 1;
                r["minutes"] = (int)r["minutes"] + minutes;
                r["revenue"] = (decimal)r["revenue"] + revenue;
            };
            foreach (var s in sessions)
            {
                var parts = PartsOf(s);
                int total = Math.Max(1, parts.Sum(p => p.Minutes));
                foreach (var p in parts) addStation(p.Station, p.Minutes, s.TimeCost * p.Minutes / total, true);
            }
            foreach (var f in free)
            {
                addStation(f.Station, 0, 0, false);
                stationRows[f.Station]["freeMinutes"] = (int)stationRows[f.Station]["freeMinutes"] + f.Minutes;
            }
            // Hiç kullanılmayan istasyonlar da listede (0 dakika) görünsün.
            foreach (var st in Db.Stations) if (!stationRows.ContainsKey(st.Name)) addStation(st.Name, 0, 0, false);
            var stations = stationRows.Values.OrderByDescending(x => (int)x["minutes"]).ToList();

            var categories = stations.GroupBy(x => (string)x["category"])
                .Select(g => new Dictionary<string, object>
                {
                    { "name", g.Key }, { "sessions", g.Sum(x => (int)x["sessions"]) },
                    { "minutes", g.Sum(x => (int)x["minutes"]) }, { "revenue", g.Sum(x => (decimal)x["revenue"]) },
                })
                .OrderByDescending(x => (decimal)x["revenue"]).ToList();

            // En uzun oturumlar.
            var longest = sessions.OrderByDescending(s => s.Minutes).Take(15)
                .Select(s => new Dictionary<string, object>
                {
                    { "at", s.At }, { "startedAt", s.StartedAt }, { "label", s.Label }, { "minutes", s.Minutes },
                    { "rate", s.RateName }, { "total", s.TimeCost + s.ItemsTotal - s.Discount }, { "items", s.ItemsTotal },
                }).ToList();

            // Saat ve gün dağılımı: oturumların başladığı saat (eski kayıtlarda kapanış saati).
            var hours = new int[24];
            var hourRevenue = new decimal[24];
            foreach (var s in sessions)
            {
                int h = LocalOf(s.StartedAt > 0 ? s.StartedAt : s.At).Hour;
                hours[h]++;
                hourRevenue[h] += s.TimeCost + s.ItemsTotal;
            }
            string[] dayNames = { "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma", "Cumartesi", "Pazar" };
            var weekRevenue = new decimal[7];
            var weekSessions = new int[7];
            foreach (var s in sales)
            {
                int w = ((int)DateTime.ParseExact(DayOf(s.At), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).DayOfWeek + 6) % 7;
                weekRevenue[w] += s.Total;
                if (s.Kind == "station") weekSessions[w]++;
            }

            // Oturum süresi dağılımı.
            var bucketDefs = new[] { Tuple.Create("30 dk'ya kadar", 0, 30), Tuple.Create("30–60 dk", 31, 60), Tuple.Create("1–2 saat", 61, 120), Tuple.Create("2–3 saat", 121, 180), Tuple.Create("3 saatten uzun", 181, int.MaxValue) };
            var durations = bucketDefs.Select(d => new Dictionary<string, object>
            {
                { "name", d.Item1 }, { "sessions", sessions.Count(s => s.Minutes >= d.Item2 && s.Minutes <= d.Item3) },
            }).ToList();

            int playMinutes = sessions.Sum(s => s.Minutes);
            var stationTotals = sessions.Select(s => s.TimeCost + s.ItemsTotal - s.Discount).ToList();
            var kinds = new Dictionary<string, string> { { "station", "İstasyon" }, { "tab", "Adisyon" }, { "quick", "Tezgah" }, { "prepay", "Peşin" }, { "refund", "İade" } };

            return new Dictionary<string, object>
            {
                { "from", from }, { "to", to },
                { "summary", new Dictionary<string, object>
                    {
                        { "total", sales.Sum(s => s.Total) },
                        { "cash", sales.Sum(s => CashOf(s)) },
                        { "card", sales.Sum(s => CardOf(s)) },
                        { "timeTotal", sales.Sum(s => s.TimeCost) },
                        { "itemsTotal", sales.Sum(s => s.ItemsTotal) },
                        { "itemsCost", sales.Sum(s => s.ItemsCost) },
                        { "discount", sales.Sum(s => s.Discount) },
                        { "sessions", sessions.Count },
                        { "playMinutes", playMinutes },
                        { "avgMinutes", sessions.Count == 0 ? 0 : (int)Math.Round((double)playMinutes / sessions.Count) },
                        { "avgTicket", stationTotals.Count == 0 ? 0 : Math.Round(stationTotals.Average(), 2) },
                        { "itemsSold", sales.Sum(s => (s.Items ?? new List<LineItem>()).Where(i => !i.Custom).Sum(i => i.Qty)) },
                        { "prepaid", sales.Where(s => s.Kind == "prepay").Sum(s => s.Total) },
                        { "refunds", -sales.Where(s => s.Kind == "refund").Sum(s => s.Total) },
                        { "cancelled", cancelled.Count },
                        { "cancelledDue", cancelled.Sum(c => c.Due) },
                        { "freeSessions", free.Count },
                        { "freeMinutes", free.Sum(f => f.Minutes) },
                        { "staffCost", staff.Sum(m => -m.Qty * m.UnitCost) },
                        { "days", daily.Count },
                    } },
                { "kinds", sales.GroupBy(s => s.Kind ?? "")
                    .Select(g => new Dictionary<string, object> { { "name", kinds.ContainsKey(g.Key) ? kinds[g.Key] : g.Key }, { "count", g.Count() }, { "total", g.Sum(s => s.Total) } })
                    .OrderByDescending(x => (decimal)x["total"]).ToList() },
                { "daily", daily },
                { "durations", durations },
                { "products", products },
                { "stations", stations },
                { "categories", categories },
                { "longest", longest },
                { "hours", Enumerable.Range(0, 24).Select(h => new Dictionary<string, object> { { "hour", h }, { "sessions", hours[h] }, { "revenue", hourRevenue[h] } }).ToList() },
                { "weekdays", Enumerable.Range(0, 7).Select(w => new Dictionary<string, object> { { "name", dayNames[w] }, { "revenue", weekRevenue[w] }, { "sessions", weekSessions[w] } }).ToList() },
            };
        }
    }
}
