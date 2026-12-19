// PlayCafe yönetim kilidi: Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar yalnızca yönetim şifresiyle açılır.
// Şifre data\yonetim.key içinde PBKDF2-SHA256 özeti olarak durur (şifrenin kendisi saklanmaz).
// Açılan oturum 5 dakika işlem yapılmazsa sunucuda da kapanır. Şifre unutulursa data\yonetim.key silinir,
// ilk "Yönetim" tıklamasında yeni şifre belirlenir.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PlayCafe
{
    public static partial class App
    {
        static class AdminLock
        {
            public const int IdleMinutes = 5;
            const int Iterations = 100000;
            const int MinPassword = 4;
            static readonly object Sync = new object();
            // Birden fazla cihazdan (kasa, telefon) açılabilir: her açılışın kendi anahtarı ve son kullanım zamanı.
            static readonly Dictionary<string, DateTime> tokens = new Dictionary<string, DateTime>();
            static int failures;
            static DateTime blockedUntil;

            // Bu uçlar yalnızca yönetim açıkken çalışır.
            static readonly HashSet<string> Protected = new HashSet<string>
            {
                "stats", "sales", "sales/method", "expenses", "expenses/save", "expenses/delete", "expenses/copy-recurring", "pnl",
                "settings", "settings/save", "stations/save", "logo/save", "logo/delete",
                "icafe/test", "icafe/import-products", "icafe/import-pcs",
                "campaigns", "campaigns/save", "campaigns/delete",
            };

            static string FilePath { get { return Path.Combine(Path.GetDirectoryName(DataFile), "yonetim.key"); } }

            public static bool IsProtected(string route) { return Protected.Contains(route); }

            public static bool HasPassword { get { return File.Exists(FilePath); } }

            // Şifre hiç belirlenmediyse ekranlar eskisi gibi açık kalır; ilk "Yönetim" tıklamasında şifre belirlenir.
            public static bool Allowed(string clientToken)
            {
                lock (Sync) return !HasPassword || Valid(clientToken);
            }

            public static object Api(string route, Dictionary<string, object> b, string clientToken)
            {
                lock (Sync)
                {
                    switch (route)
                    {
                        case "status":
                            return new Dictionary<string, object>
                            {
                                { "exists", HasPassword }, { "unlocked", HasPassword && Valid(clientToken) }, { "idleMinutes", IdleMinutes },
                            };
                        case "setup":
                            {
                                if (HasPassword) throw new UserError("Yönetim şifresi zaten belirlenmiş.");
                                string pw = S(b, "password");
                                CheckPassword(pw);
                                Write(pw);
                                Log("Yönetim şifresi belirlendi");
                                return new Dictionary<string, object> { { "token", NewToken() } };
                            }
                        case "unlock":
                            {
                                if (!HasPassword) throw new UserError("Yönetim şifresi henüz belirlenmedi.");
                                CheckAttempt(S(b, "password"));
                                Log("Yönetim açıldı");
                                return new Dictionary<string, object> { { "token", NewToken() } };
                            }
                        case "lock":
                            if (!string.IsNullOrEmpty(clientToken)) tokens.Remove(clientToken);
                            return null;
                        case "change":
                            {
                                if (!Valid(clientToken)) throw new UserError("Yönetim kilitli.");
                                CheckAttempt(S(b, "old"));
                                string pw = S(b, "new");
                                CheckPassword(pw);
                                Write(pw);
                                // Diğer cihazlardaki açık yönetim oturumları kapanır.
                                tokens.Clear();
                                Log("Yönetim şifresi değiştirildi");
                                return new Dictionary<string, object> { { "token", NewToken() } };
                            }
                    }
                    throw new UserError("Bilinmeyen işlem.");
                }
            }

            static void CheckPassword(string pw)
            {
                if (string.IsNullOrEmpty(pw) || pw.Length < MinPassword)
                    throw new UserError(string.Format("Şifre en az {0} karakter olmalı.", MinPassword));
            }

            static void CheckAttempt(string pw)
            {
                if (DateTime.UtcNow < blockedUntil)
                    throw new UserError(string.Format("Çok fazla hatalı deneme. {0} saniye sonra tekrar deneyin.", (int)Math.Ceiling((blockedUntil - DateTime.UtcNow).TotalSeconds)));
                var lines = File.ReadAllText(FilePath, Encoding.UTF8).Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                int iter = int.Parse(lines[0]);
                byte[] salt = Convert.FromBase64String(lines[1]);
                byte[] hash = Convert.FromBase64String(lines[2]);
                if (!SameBytes(Hash(pw ?? "", salt, iter), hash))
                {
                    failures++;
                    if (failures >= 5) blockedUntil = DateTime.UtcNow.AddSeconds(30 * (failures - 4));
                    Log("Yönetim: hatalı şifre denemesi");
                    throw new UserError("Şifre yanlış.");
                }
                failures = 0;
            }

            static void Write(string pw)
            {
                var salt = new byte[16];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
                string text = Iterations + "\n" + Convert.ToBase64String(salt) + "\n" + Convert.ToBase64String(Hash(pw, salt, Iterations)) + "\n";
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }

            static byte[] Hash(string pw, byte[] salt, int iter)
            {
                using (var kdf = new Rfc2898DeriveBytes(pw, salt, iter, HashAlgorithmName.SHA256)) return kdf.GetBytes(32);
            }

            static bool Valid(string clientToken)
            {
                var now = DateTime.UtcNow;
                foreach (var k in tokens.Where(x => now - x.Value > TimeSpan.FromMinutes(IdleMinutes)).Select(x => x.Key).ToList()) tokens.Remove(k);
                if (string.IsNullOrEmpty(clientToken) || !tokens.ContainsKey(clientToken)) return false;
                tokens[clientToken] = now;
                return true;
            }

            static string NewToken()
            {
                var bytes = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                string t = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
                tokens[t] = DateTime.UtcNow;
                return t;
            }

            static bool SameBytes(byte[] a, byte[] b)
            {
                if (a == null || b == null || a.Length != b.Length) return false;
                int diff = 0;
                for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
                return diff == 0;
            }
        }
    }
}
