// Ürün adı standardı: her kelimenin ilk harfi büyük, diğerleri küçük ("ÇİKOLATALI GOFRET" -> "Çikolatalı Gofret").
// Parantez içindeki ürün kodları büyük harf kalır ("(ctoy-8615)" -> "(CTOY-8615)"); rakam içeren kelimelere (PS5, 3D) dokunulmaz.
// Türkçe I/İ: kelimede Türkçe harf (ç ğ ı ö ş ü İ) varsa büyük I küçülünce "ı" olur ("KIRMIZI ŞEKER" gibi),
// yoksa yabancı kelime sayılır ve "i" olur ("SPRITE" -> "Sprite", "BRICK PIXEL" -> "Brick Pixel").
// Türkçe harfsiz Türkçe bir kelime (ör. "MISIR") büyük harfle yazılırsa "Misir" olur; ürün adını "Mısır" diye
// küçük harfle yazmak yeterlidir, var olan küçük harfler korunur.
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayCafe
{
    public static class ProductText
    {
        static readonly CultureInfo Tr = new CultureInfo("tr-TR");
        const string TurkishLetters = "çğıöşüÇĞİÖŞÜ";

        public static string Title(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return (s ?? "").Trim();
            s = Regex.Replace(s.Trim(), @"\s+", " ");
            var sb = new StringBuilder();
            int depth = 0;
            // Adın başka bir kelimesinde Türkçe harf varsa ("SICAK ÇİKOLATA"), Türkçe harfsiz kelimeler de Türkçe sayılır.
            bool phraseTr = Regex.Matches(s, @"\p{L}+").Cast<Match>().Any(m => IsTurkish(m.Value));
            foreach (Match m in Regex.Matches(s, @"[\p{L}\p{N}]+|[^\p{L}\p{N}]+"))
            {
                string t = m.Value;
                if (!char.IsLetterOrDigit(t[0]))
                {
                    foreach (char ch in t) { if (ch == '(' || ch == '[') depth++; else if ((ch == ')' || ch == ']') && depth > 0) depth--; }
                    sb.Append(t);
                    continue;
                }
                if (depth > 0) sb.Append(Upper(t));
                else if (t.Any(char.IsDigit)) sb.Append(t);
                else sb.Append(Word(t, phraseTr));
            }
            return sb.ToString();
        }

        // Türkçede olmayan harf ve harf grupları: bunları içeren ve tek "Türkçe" harfi ı olan kelime yabancıdır
        // (eski kayıtlardaki "Brıck Pıxel" gibi hatalı dönüşümler "Brick Pixel" olarak düzelir).
        static readonly Regex Foreign = new Regex("[qwx]|ck|th|ph|sh|ee|oo|ea|ou", RegexOptions.IgnoreCase);

        static bool IsTurkish(string w)
        {
            if (!w.Any(c => TurkishLetters.IndexOf(c) >= 0)) return false;
            bool onlyDotless = w.All(c => TurkishLetters.IndexOf(c) < 0 || c == 'ı' || c == 'I');
            return !(onlyDotless && Foreign.IsMatch(w.Replace('ı', 'i')));
        }

        static string Word(string w, bool phraseTr)
        {
            bool tr = IsTurkish(w) || (phraseTr && !Foreign.IsMatch(w) && !w.Any(c => c == 'ı'));
            var chars = w.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char c = chars[i];
                if (i == 0)
                {
                    if (c == 'i') chars[i] = tr ? 'İ' : 'I';
                    else if (c == 'ı') chars[i] = 'I';
                    else chars[i] = char.ToUpper(c, Tr);
                }
                else
                {
                    if (c == 'I') chars[i] = tr ? 'ı' : 'i';
                    else if (c == 'İ') chars[i] = 'i';
                    else if (c == 'ı' && !tr) chars[i] = 'i';
                    else chars[i] = char.ToLower(c, CultureInfo.InvariantCulture);
                }
            }
            return new string(chars);
        }

        // ---------- Alt kategori önerisi ----------
        // Ürün adındaki kelimelere göre alt kategori; yalnızca ana kategorisi tanınan ürünler (Yiyecek, İçecek, Oyuncak).
        // Kurallar sırayla denenir, ilk eşleşen kazanır ("Çikolatalı Gofret" önce Gofret'e, "Soğuk Kahve" önce Soğuk Kahve'ye düşer).
        // "=su" gibi eşittir işaretli anahtar yalnızca tam kelime eşleşir; diğerleri kelime başında eşleşir ("cips" -> "Cipsi").
        static readonly string[][] Rules =
        {
            // kategori, alt kategori, anahtar kelimeler
            new[] { "yiyecek", "Gofret", "gofret", "wafer", "dido", "tadelle", "halley" },
            new[] { "yiyecek", "Sürpriz Yumurta", "surpriz", "kinder joy", "=joy", "yumurta" },
            new[] { "yiyecek", "Kek", "kek", "browni", "brownie", "topkek", "hosbes", "muffin", "kruvasan", "croissant", "7days", "pasta", "rulo" },
            new[] { "yiyecek", "Bisküvi", "biskuvi", "biskrem", "burcak", "petibor", "kraker", "probis", "hanimeller", "oreo", "rondo", "saklikoy", "cokokrem" },
            new[] { "yiyecek", "Cips", "cips", "lays", "doritos", "ruffles", "pringles", "cheetos", "patos", "cizi", "cerezza", "patlamis", "popcorn", "misir cips" },
            new[] { "yiyecek", "Çikolata", "cikolata", "metro", "snickers", "=mars", "twix", "kitkat", "kit kat", "crunch", "albeni", "milka", "nutella", "toblerone", "bounty", "kinder", "coko", "laviva", "biscolata" },
            new[] { "yiyecek", "Şekerleme", "seker", "sakiz", "haribo", "jelibon", "lolipop", "lokum", "mentos", "vivident", "chupa" },
            new[] { "yiyecek", "Kuruyemiş", "kuruyemis", "fistik", "findik", "cekirdek", "badem", "leblebi" },
            new[] { "yiyecek", "Dondurma", "dondurma", "magnum", "cornetto", "algida", "maras" },
            new[] { "yiyecek", "Tost ve Sandviç", "tost", "sandvic", "hamburger", "pizza", "borek", "simit", "pogaca", "hot dog", "sosis", "wrap" },
            new[] { "icecek", "Soğuk Kahve", "soguk kahve", "ice coffee", "iced", "starbucks", "cold brew" },
            new[] { "icecek", "Sıcak İçecek", "=cay", "kahve", "nescafe", "salep", "latte", "americano", "espresso", "cappuccino", "sicak", "bitki", "ihlamur", "oralet" },
            new[] { "icecek", "Soğuk Çay", "ice tea", "icetea", "lipton", "fuse", "soguk cay" },
            new[] { "icecek", "Enerji İçeceği", "enerji", "red bull", "redbull", "monster", "=burn", "=xl", "power up" },
            new[] { "icecek", "Soda", "soda", "maden", "sirma", "kizilay", "beypazari" },
            new[] { "icecek", "Gazlı İçecek", "kola", "cola", "fanta", "sprite", "gazoz", "pepsi", "7up", "uludag", "schweppes", "yedigun", "tonik" },
            new[] { "icecek", "Meyve Suyu", "meyve suyu", "cappy", "dimes", "nektar", "juice", "limonata", "smoothie" },
            new[] { "icecek", "Su", "=su", "erikli", "hayat su", "pinar su" },
            new[] { "icecek", "Süt ve Ayran", "ayran", "sut", "milkshake", "kefir" },
            new[] { "oyuncak", "Slime ve Squishy", "slime", "squishy", "squeezy", "dumpling", "stres", "pop it" },
            new[] { "oyuncak", "Yapı ve Blok", "blok", "lego", "brick", "minecraft", "yapi" },
            new[] { "oyuncak", "Araba", "araba", "car", "racing", "truck", "kamyon", "otobus", "motor" },
            new[] { "oyuncak", "Figür", "figur", "figure", "ejderha", "dinozor", "robot", "bebek", "animal", "hayvan" },
            new[] { "oyuncak", "Zeka Oyunu", "puzzle", "tetris", "rubik", "zeka", "yapboz", "kup" },
            new[] { "oyuncak", "Top", "=top", "ball" },
        };

        public static List<string> DefaultSubcategoryOrder()
        {
            // Ekrandaki varsayılan sıra (eşleştirme sırasından bağımsız); listede olmayanlar Rules sırasıyla sona.
            var order = new List<string> {
                "Tost ve Sandviç", "Kek", "Bisküvi", "Gofret", "Çikolata", "Cips", "Kuruyemiş", "Şekerleme", "Sürpriz Yumurta", "Dondurma",
                "Sıcak İçecek", "Gazlı İçecek", "Soğuk Çay", "Soğuk Kahve", "Meyve Suyu", "Enerji İçeceği", "Süt ve Ayran", "Soda", "Su",
                "Slime ve Squishy", "Araba", "Yapı ve Blok", "Figür", "Zeka Oyunu", "Top" };
            order.AddRange(Rules.Select(r => r[1]).Where(x => !order.Contains(x)).Distinct());
            return order;
        }

        static string Key(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c0 in s.ToLower(Tr))
            {
                char c = c0;
                switch (c) { case 'ç': c = 'c'; break; case 'ğ': c = 'g'; break; case 'ı': c = 'i'; break; case 'ö': c = 'o'; break; case 'ş': c = 's'; break; case 'ü': c = 'u'; break; }
                sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
            }
            return " " + Regex.Replace(sb.ToString(), @"\s+", " ").Trim() + " ";
        }

        public static string SuggestSubcategory(string name, string category)
        {
            string cat = Key(category).Trim(), n = Key(name);
            foreach (var r in Rules)
            {
                if (r[0] != cat) continue;
                for (int i = 2; i < r.Length; i++)
                {
                    string k = r[i];
                    bool hit = k.StartsWith("=") ? n.Contains(" " + k.Substring(1) + " ") : n.Contains(" " + k);
                    if (hit) return r[1];
                }
            }
            return "";
        }

        // Kodlar: Türkçe i -> İ değil, düz I (CTOY, GIO).
        static string Upper(string w)
        {
            var chars = w.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                chars[i] = chars[i] == 'i' || chars[i] == 'ı' ? 'I' : char.ToUpper(chars[i], CultureInfo.InvariantCulture);
            return new string(chars);
        }
    }
}
