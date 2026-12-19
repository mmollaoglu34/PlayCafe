// PlayCafe analiz (dashboard) hesapları: seçilen tarih aralığında ciro, ürün, istasyon, oturum ve saat dağılımları.
using System;
using System.Collections.Generic;
using System.Globalization;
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

        // İndirim, satışın süre ve ürün kısmına tutarlarıyla orantılı paylaştırılır: indirim sonrası pay = tutar × NetFactor.
        static decimal NetFactor(Sale s)
        {
            decimal gross = s.TimeCost + s.ItemsTotal;
            if (gross <= 0) return 0;
            return (gross - Math.Min(Math.Max(0, s.Discount), gross)) / gross;
        }

        // Cironun parçaları; toplamları her zaman ciroya (kasaya giren paraya) eşittir:
        // süre + ürün + ek tutar (indirim düşülmüş) + peşin/iade farkı = ciro.
        // Peşin/iade farkı: hesabı henüz kapanmamış ya da iptal edilip kasada kalan peşinler (+), başka gün alınıp
        // bugün kapanan hesaptan düşülen peşinler (−) ve iadeler (−).
        static Dictionary<string, object> Breakdown(IEnumerable<Sale> sales)
        {
            decimal time = 0, items = 0, extra = 0, discount = 0, total = 0, timeGross = 0, itemsGross = 0;
            foreach (var s in sales)
            {
                decimal ex = (s.Items ?? new List<LineItem>()).Where(i => i.Custom).Sum(i => i.Price * i.Qty);
                decimal it = s.ItemsTotal - ex;
                decimal f = NetFactor(s);
                time += s.TimeCost * f;
                items += it * f;
                extra += ex * f;
                discount += (s.TimeCost + s.ItemsTotal) * (1 - f);
                total += s.Total;
                timeGross += s.TimeCost;
                itemsGross += it;
            }
            time = Math.Round(time, 2); items = Math.Round(items, 2); extra = Math.Round(extra, 2);
            return new Dictionary<string, object>
            {
                { "timeNet", time }, { "itemsNet", items }, { "extraNet", extra }, { "prepayDiff", total - time - items - extra },
                { "discountApplied", Math.Round(discount, 2) }, { "timeGross", timeGross }, { "itemsGross", itemsGross },
            };
        }

        static void AddAll(Dictionary<string, object> to, Dictionary<string, object> from)
        {
            foreach (var kv in from) to[kv.Key] = kv.Value;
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
            // Giderlere göre günlük ciro hedefi (başa baş); ay başına bir kez hesaplanır.
            var targets = new Dictionary<string, decimal?>();
            Func<string, decimal?> targetOf = day =>
            {
                string m = day.Substring(0, 7);
                decimal? v;
                if (!targets.TryGetValue(m, out v)) { v = BreakevenDaily(m); targets[m] = v; }
                return v;
            };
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
                        { "target", targetOf(key) },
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
                decimal net = s.TimeCost * NetFactor(s);
                foreach (var p in parts) addStation(p.Station, p.Minutes, Math.Round(net * p.Minutes / total, 2), true);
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
                hourRevenue[h] += (s.TimeCost + s.ItemsTotal) * NetFactor(s);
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
            // İadeler peşin ödemeden düşülür: işlem türlerinin toplamı ciroya eşit olsun.
            bool anyRefund = sales.Any(s => s.Kind == "refund");
            var kinds = new Dictionary<string, string> { { "station", "İstasyon" }, { "tab", "Adisyon" }, { "quick", "Tezgah" }, { "prepay", anyRefund ? "Peşin (iade düşülmüş)" : "Peşin" } };

            var summary = new Dictionary<string, object>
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
                        // Hedefi olan günlerin toplam hedefi ve o günlerin cirosu (gider girilmeyen aylar sayılmaz).
                        { "target", daily.Where(x => x["target"] != null).Sum(x => (decimal)x["target"]) },
                        { "targetRevenue", daily.Where(x => x["target"] != null).Sum(x => (decimal)x["total"]) },
                        { "targetDays", daily.Count(x => x["target"] != null) },
                        { "today", today },
                    };
            AddAll(summary, Breakdown(sales));
            return new Dictionary<string, object>
            {
                { "from", from }, { "to", to },
                { "summary", summary },
                { "kinds", sales.GroupBy(s => s.Kind == "refund" ? "prepay" : (s.Kind ?? ""))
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

        // ---------- Gelir-gider (kâr-zarar) ----------

        // "Mal alımı" kategorisi kâr hesabında gider sayılmaz: satılan ürünün maliyeti satışta zaten düşülüyor.
        // Bu kalem yalnızca nakit akışında (kasadan çıkan para) görünür.
        public const string GoodsCategory = "Mal alımı";

        static string MonthOrCurrent(string month)
        {
            DateTime m;
            if (!string.IsNullOrEmpty(month) && DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out m))
                return m.ToString("yyyy-MM");
            return BusinessToday().Substring(0, 7);
        }

        static bool IsGoods(Expense e)
        {
            return string.Equals((e.Category ?? "").Trim(), GoodsCategory, StringComparison.OrdinalIgnoreCase);
        }

        static object ExpenseList(string month)
        {
            month = MonthOrCurrent(month);
            var list = Db.Expenses.Where(e => (e.Day ?? "").StartsWith(month))
                .OrderByDescending(e => e.Day).ThenByDescending(e => e.CreatedAt).ToList();
            var prev = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture).AddMonths(-1).ToString("yyyy-MM");
            // Bu aya henüz eklenmemiş, geçen ayın sabit giderleri ("Sabit giderleri bu aya ekle" düğmesi için).
            int recurringMissing = Db.Expenses.Count(e => e.Recurring && (e.Day ?? "").StartsWith(prev)
                && !list.Any(x => SameExpense(x, e)));
            var categories = DefaultExpenseCategories().Concat(Db.Expenses.Select(e => e.Category))
                .Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new Dictionary<string, object>
            {
                { "month", month }, { "expenses", list }, { "total", list.Sum(e => e.Amount) },
                { "recurringMissing", recurringMissing }, { "categories", categories }, { "goodsCategory", GoodsCategory },
            };
        }

        static List<string> DefaultExpenseCategories()
        {
            return new List<string> { "Kira", "Elektrik", "Su", "Doğalgaz", "İnternet", "Personel maaşı", "SGK ve vergi", "Muhasebe",
                "Lisans ve abonelik", "Bakım ve onarım", "Temizlik", "Reklam", "Demirbaş", GoodsCategory, "Diğer" };
        }

        static bool SameExpense(Expense a, Expense b)
        {
            return string.Equals((a.Category ?? "").Trim(), (b.Category ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals((a.Note ?? "").Trim(), (b.Note ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        static void SaveExpense(Dictionary<string, object> b)
        {
            string day = S(b, "day");
            DateTime d;
            if (day == null || !DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                throw new UserError("Ödeme tarihini girin.");
            string category = (S(b, "category") ?? "").Trim();
            if (category == "") throw new UserError("Gider türünü seçin ya da yazın.");
            decimal amount = Math.Round(D(b, "amount", 0), 2);
            if (amount <= 0) throw new UserError("Tutar 0'dan büyük olmalı.");
            string method = S(b, "method");
            if (method != "cash" && method != "card" && method != "transfer") method = "transfer";
            string id = S(b, "id");
            Expense e;
            if (string.IsNullOrEmpty(id))
            {
                e = new Expense { Id = NewId(), CreatedAt = Now() };
                Db.Expenses.Add(e);
            }
            else
            {
                e = Db.Expenses.FirstOrDefault(x => x.Id == id);
                if (e == null) throw new UserError("Gider bulunamadı.");
            }
            e.Day = d.ToString("yyyy-MM-dd");
            e.Category = category;
            e.Note = (S(b, "note") ?? "").Trim();
            e.Amount = amount;
            e.Method = method;
            bool wasRecurring = e.Recurring && !string.IsNullOrEmpty(id);
            e.Recurring = S(b, "recurring") == "True";
            // Yeni işaretlenen sabit gider, sonraki aylara (bu aya kadar) hemen eklenir; ileriki aylara ay başında kendiliğinden eklenir.
            if (e.Recurring && !wasRecurring) CopyForward(e);
            Log(string.Format("Gider {0}: {1} {2} {3:0.00} TL", string.IsNullOrEmpty(id) ? "eklendi" : "düzeltildi", e.Day, e.Category, e.Amount));
        }

        // Geçen ayın sabit giderleri bu aya, aynı gün numarasıyla (ay kısaysa son gün) kopyalanır. Zaten girilmiş olanlar atlanır.
        static object CopyRecurring(string month)
        {
            month = MonthOrCurrent(month);
            int added = CopyRecurringInto(month);
            if (added > 0) { Log(string.Format("{0} sabit gider {1} ayına eklendi", added, month)); Save(); }
            return new Dictionary<string, object> { { "added", added } };
        }

        // Ay değişince (iş gününe göre) geçen ayın sabit giderleri yeni aya kendiliğinden eklenir. Her ay yalnızca bir kez çalışır.
        static void AutoRecurring()
        {
            string cur = BusinessToday().Substring(0, 7);
            string last = Db.Settings.RecurringAutoMonth;
            if (last == cur) return;
            // İlk çalışmada bu ay elle düzenlenmiş olabilir; çift kayıt olmasın diye yalnızca ay işaretlenir, ertesi aydan başlar.
            if (last == null) { Db.Settings.RecurringAutoMonth = cur; Save(); return; }
            var m = DateTime.ParseExact(cur + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            DateTime lastM;
            if (last != null && DateTime.TryParseExact(last + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out lastM) && lastM < m)
                m = lastM.AddMonths(1);
            int added = 0;
            for (; string.CompareOrdinal(m.ToString("yyyy-MM"), cur) <= 0; m = m.AddMonths(1))
                added += CopyRecurringInto(m.ToString("yyyy-MM"));
            Db.Settings.RecurringAutoMonth = cur;
            if (added > 0) Log(string.Format("{0} sabit gider otomatik eklendi ({1})", added, cur));
            Save();
        }

        // Tek bir sabit gideri, kendi ayından sonraki aylara bu aya kadar ekler (o ayda aynısı varsa atlar).
        static void CopyForward(Expense e)
        {
            string cur = BusinessToday().Substring(0, 7);
            DateTime od = DateTime.ParseExact(e.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            for (var m = new DateTime(od.Year, od.Month, 1).AddMonths(1); string.CompareOrdinal(m.ToString("yyyy-MM"), cur) <= 0; m = m.AddMonths(1))
            {
                string month = m.ToString("yyyy-MM");
                if (Db.Expenses.Any(x => (x.Day ?? "").StartsWith(month) && SameExpense(x, e))) continue;
                Db.Expenses.Add(new Expense
                {
                    Id = NewId(), CreatedAt = Now(), Category = e.Category, Note = e.Note, Amount = e.Amount, Method = e.Method, Recurring = true,
                    Day = m.AddDays(Math.Min(od.Day, DateTime.DaysInMonth(m.Year, m.Month)) - 1).ToString("yyyy-MM-dd"),
                });
            }
        }

        static int CopyRecurringInto(string month)
        {
            var first = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            string prev = first.AddMonths(-1).ToString("yyyy-MM");
            var existing = Db.Expenses.Where(e => (e.Day ?? "").StartsWith(month)).ToList();
            int added = 0;
            foreach (var e in Db.Expenses.Where(x => x.Recurring && (x.Day ?? "").StartsWith(prev)).ToList())
            {
                if (existing.Any(x => SameExpense(x, e))) continue;
                DateTime od;
                int dayNo = DateTime.TryParseExact(e.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out od) ? od.Day : 1;
                var copy = new Expense
                {
                    Id = NewId(), CreatedAt = Now(), Category = e.Category, Note = e.Note, Amount = e.Amount, Method = e.Method, Recurring = true,
                    Day = first.AddDays(Math.Min(dayNo, DateTime.DaysInMonth(first.Year, first.Month)) - 1).ToString("yyyy-MM-dd"),
                };
                Db.Expenses.Add(copy);
                existing.Add(copy);
                added++;
            }
            return added;
        }

        // Bir ayın gelir-gider özeti. Satışlar iş gününe göre (gün başlangıç saati), giderler ödeme gününe göre aya yazılır.
        static Dictionary<string, object> MonthTotals(string month)
        {
            var first = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            string from = month + "-01", to = first.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            Func<long, bool> inRange = at => { string d = DayOf(at); return string.CompareOrdinal(d, from) >= 0 && string.CompareOrdinal(d, to) <= 0; };
            var sales = Db.Sales.Where(s => inRange(s.At)).ToList();
            var expenses = Db.Expenses.Where(e => (e.Day ?? "").StartsWith(month)).ToList();
            decimal revenue = sales.Sum(s => s.Total);
            decimal itemsCost = sales.Sum(s => s.ItemsCost);
            decimal staffCost = Db.StockMoves.Where(m => m.Kind == "staff" && inRange(m.At)).Sum(m => -m.Qty * m.UnitCost);
            decimal freeCost = Db.FreeSessions.Where(f => inRange(f.At)).Sum(f => f.ItemsCost);
            decimal operating = expenses.Where(e => !IsGoods(e)).Sum(e => e.Amount);
            decimal goods = expenses.Where(IsGoods).Sum(e => e.Amount);
            decimal costs = itemsCost + staffCost + freeCost + operating;
            var result = new Dictionary<string, object>
            {
                { "month", month }, { "from", from }, { "to", to },
                { "revenue", revenue }, { "cash", sales.Sum(s => CashOf(s)) }, { "card", sales.Sum(s => CardOf(s)) },
                { "timeTotal", sales.Sum(s => s.TimeCost) }, { "itemsTotal", sales.Sum(s => s.ItemsTotal) },
                { "itemsCost", itemsCost }, { "staffCost", staffCost }, { "freeCost", freeCost },
                { "operating", operating }, { "goods", goods }, { "expensesTotal", operating + goods },
                { "costs", costs }, { "net", revenue - costs }, { "cashFlow", revenue - operating - goods },
                { "coverage", costs > 0 ? Math.Round(revenue / costs * 100, 1) : (decimal?)null },
                { "byCategory", expenses.GroupBy(e => (e.Category ?? "").Trim())
                    .Select(g => new Dictionary<string, object> { { "name", g.Key }, { "total", g.Sum(e => e.Amount) }, { "count", g.Count() }, { "goods", IsGoods(g.First()) } })
                    .OrderByDescending(x => (decimal)x["total"]).ToList() },
                { "salesDays", sales.Select(s => DayOf(s.At)).Distinct().Count() },
                { "expenseCount", expenses.Count },
            };
            AddAll(result, Breakdown(sales));
            return result;
        }

        // Başa baş günlük ciro: ayın işletme giderlerini (mal alımı hariç) karşılamak için günde gereken ciro.
        // Ürün maliyeti oranı o ayın satışlarından alınır (ciro yoksa 0 sayılır). Gider girilmemişse null.
        static decimal? BreakevenDaily(string month)
        {
            var t = MonthTotals(month);
            var first = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            decimal revenue = (decimal)t["revenue"];
            decimal variable = (decimal)t["itemsCost"] + (decimal)t["staffCost"] + (decimal)t["freeCost"];
            decimal operating = (decimal)t["operating"];
            decimal margin = revenue > 0 ? 1 - variable / revenue : 1;
            if (operating <= 0 || margin <= 0) return null;
            return Math.Round(operating / margin / DateTime.DaysInMonth(first.Year, first.Month), 2);
        }

        static object ProfitLoss(string month)
        {
            month = MonthOrCurrent(month);
            var cur = MonthTotals(month);
            var first = DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
            int daysInMonth = DateTime.DaysInMonth(first.Year, first.Month);
            string today = BusinessToday();
            bool isCurrent = today.StartsWith(month);
            int elapsed = isCurrent ? int.Parse(today.Substring(8, 2)) : daysInMonth;

            // Günlük ciro ve gider (grafik için).
            var daily = new List<Dictionary<string, object>>();
            var byDay = Db.Sales.GroupBy(s => DayOf(s.At)).ToDictionary(g => g.Key, g => g.Sum(s => s.Total));
            var expByDay = Db.Expenses.Where(e => (e.Day ?? "").StartsWith(month)).GroupBy(e => e.Day).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
            for (int i = 0; i < daysInMonth; i++)
            {
                string key = first.AddDays(i).ToString("yyyy-MM-dd");
                decimal r, x;
                byDay.TryGetValue(key, out r);
                expByDay.TryGetValue(key, out x);
                daily.Add(new Dictionary<string, object> { { "day", key }, { "total", r }, { "expenses", x } });
            }

            // Ay devam ediyorsa: bugüne kadarki günlük ortalamayla ay sonu tahmini. Girilen sabit giderler ayın tamamı için sayılır.
            Dictionary<string, object> forecast = null;
            decimal revenue = (decimal)cur["revenue"];
            decimal variable = (decimal)cur["itemsCost"] + (decimal)cur["staffCost"] + (decimal)cur["freeCost"];
            decimal operating = (decimal)cur["operating"];
            if (isCurrent && elapsed > 0 && elapsed < daysInMonth)
            {
                decimal factor = (decimal)daysInMonth / elapsed;
                decimal fRevenue = Math.Round(revenue * factor, 2);
                decimal fVariable = Math.Round(variable * factor, 2);
                forecast = new Dictionary<string, object>
                {
                    { "revenue", fRevenue }, { "costs", fVariable + operating }, { "net", fRevenue - fVariable - operating },
                    { "dailyAvg", Math.Round(revenue / elapsed, 2) },
                };
            }
            // Başa baş: girilen işletme giderlerini karşılamak için gereken günlük ciro (ürün maliyeti oranı da hesaba katılır).
            decimal? breakevenDaily = BreakevenDaily(month);

            var months = new List<Dictionary<string, object>>();
            for (int i = 11; i >= 0; i--)
            {
                var t = MonthTotals(first.AddMonths(-i).ToString("yyyy-MM"));
                months.Add(new Dictionary<string, object>
                {
                    { "month", t["month"] }, { "revenue", t["revenue"] }, { "costs", t["costs"] }, { "net", t["net"] }, { "expensesTotal", t["expensesTotal"] },
                });
            }

            return new Dictionary<string, object>
            {
                { "month", month }, { "current", cur }, { "daily", daily }, { "months", months },
                { "isCurrent", isCurrent }, { "elapsedDays", elapsed }, { "daysInMonth", daysInMonth },
                { "forecast", forecast }, { "breakevenDaily", breakevenDaily }, { "goodsCategory", GoodsCategory },
            };
        }
    }
}
