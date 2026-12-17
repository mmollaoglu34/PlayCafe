// PlayCafe şifre kasası: önemli platform ve hesap bilgileri.
// Kayıtlar data\vault.dat içinde AES-256 ile şifreli durur; anahtar ana parolayla (PBKDF2-SHA256) üretilir,
// dosya HMAC-SHA256 ile korunur. Ana parola hiçbir yerde saklanmaz; unutulursa kayıtlar kurtarılamaz.
// Kasa yalnızca kasa bilgisayarının kendisinden açılır ve 5 dakika işlem yapılmazsa kilitlenir.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PlayCafe
{
    public class VaultEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string Url { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string Note { get; set; }
        public long Updated { get; set; }
    }

    public static partial class App
    {
        static class Vault
        {
            const int Iterations = 210000;
            const int IdleMinutes = 5;
            const int MinPassword = 8;
            static readonly object VaultSync = new object();

            static byte[] salt, encKey, macKey;
            static int iterations;
            static List<VaultEntry> entries;
            static string token;
            static DateTime lastUse;
            static int failures;
            static DateTime blockedUntil;

            static string FilePath { get { return Path.Combine(Path.GetDirectoryName(DataFile), "vault.dat"); } }

            public static object Api(string route, Dictionary<string, object> b, string clientToken)
            {
                lock (VaultSync)
                {
                    switch (route)
                    {
                        case "status":
                            return new Dictionary<string, object>
                            {
                                { "exists", File.Exists(FilePath) }, { "unlocked", Valid(clientToken) }, { "idleMinutes", IdleMinutes },
                            };
                        case "setup": return Setup(S(b, "password"));
                        case "unlock": return Unlock(S(b, "password"));
                        case "lock": Lock(); return null;
                    }

                    if (!Valid(clientToken)) throw new UserError("Şifre kasası kilitli.");
                    switch (route)
                    {
                        case "list":
                            return entries
                                .OrderBy(e => e.Category ?? "", StringComparer.CurrentCultureIgnoreCase)
                                .ThenBy(e => e.Title ?? "", StringComparer.CurrentCultureIgnoreCase)
                                .Select(e => new Dictionary<string, object>
                                {
                                    { "id", e.Id }, { "title", e.Title }, { "category", e.Category }, { "url", e.Url },
                                    { "username", e.Username }, { "note", e.Note }, { "updated", e.Updated },
                                    { "hasPassword", !string.IsNullOrEmpty(e.Password) },
                                }).ToList();
                        case "reveal":
                            return new Dictionary<string, object> { { "password", Find(S(b, "id")).Password ?? "" } };
                        case "save":
                            return SaveEntry(b);
                        case "import":
                            return Import(b);
                        case "delete":
                            {
                                var e = Find(S(b, "id"));
                                entries.Remove(e);
                                Save();
                                Log("Şifre kasası: kayıt silindi (" + e.Title + ")");
                                return null;
                            }
                        case "change":
                            return ChangePassword(S(b, "old"), S(b, "new"));
                    }
                    throw new UserError("Bilinmeyen işlem.");
                }
            }

            static VaultEntry Find(string id)
            {
                var e = entries.FirstOrDefault(x => x.Id == id);
                if (e == null) throw new UserError("Kayıt bulunamadı.");
                return e;
            }

            static object SaveEntry(Dictionary<string, object> b)
            {
                string title = (S(b, "title") ?? "").Trim();
                if (title == "") throw new UserError("Platform / hesap adını yazın.");
                string id = S(b, "id");
                VaultEntry e;
                if (string.IsNullOrEmpty(id))
                {
                    e = new VaultEntry { Id = NewId() };
                    entries.Add(e);
                }
                else e = Find(id);
                e.Title = title;
                e.Category = Trim(S(b, "category"));
                e.Url = Trim(S(b, "url"));
                e.Username = Trim(S(b, "username"));
                e.Note = S(b, "note") ?? "";
                // Parola alanı boş gönderilirse mevcut parola korunur.
                string password = S(b, "password");
                if (!string.IsNullOrEmpty(password)) e.Password = password;
                e.Updated = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Save();
                Log("Şifre kasası: kayıt " + (string.IsNullOrEmpty(id) ? "eklendi" : "güncellendi") + " (" + e.Title + ")");
                return new Dictionary<string, object> { { "id", e.Id } };
            }

            // Toplu içe aktarma: tek seferde birden çok kayıt eklenir, dosya bir kez yazılır.
            // Aynı ad + kullanıcı adına sahip kayıt zaten varsa (büyük/küçük harf fark etmez) atlanır.
            static object Import(Dictionary<string, object> b)
            {
                const int MaxItems = 2000;
                var items = List(b, "items");
                if (items.Count == 0) throw new UserError("Aktarılacak kayıt yok.");
                if (items.Count > MaxItems) throw new UserError("Tek seferde en fazla " + MaxItems + " kayıt aktarılabilir.");
                var seen = new HashSet<string>(entries.Select(e => Key(e.Title, e.Username)));
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                int added = 0, skipped = 0;
                foreach (var o in items)
                {
                    var d = o as Dictionary<string, object>;
                    string title = d == null ? "" : Trim(S(d, "title"));
                    if (title == "") { skipped++; continue; }
                    string username = Trim(S(d, "username"));
                    if (!seen.Add(Key(title, username))) { skipped++; continue; }
                    entries.Add(new VaultEntry
                    {
                        Id = NewId(), Title = title, Category = Trim(S(d, "category")), Url = Trim(S(d, "url")),
                        Username = username, Password = S(d, "password") ?? "", Note = S(d, "note") ?? "", Updated = now,
                    });
                    added++;
                }
                if (added > 0)
                {
                    Save();
                    Log("Şifre kasası: toplu içe aktarma, " + added + " kayıt eklendi" + (skipped > 0 ? ", " + skipped + " atlandı" : ""));
                }
                return new Dictionary<string, object> { { "added", added }, { "skipped", skipped } };
            }

            static string Key(string title, string username)
            {
                return Trim(title).ToLowerInvariant() + "\n" + Trim(username).ToLowerInvariant();
            }

            static string Trim(string s) { return (s ?? "").Trim(); }

            // ---------- Kilit ----------

            static bool Valid(string clientToken)
            {
                if (token == null || encKey == null || string.IsNullOrEmpty(clientToken)) return false;
                if (DateTime.UtcNow - lastUse > TimeSpan.FromMinutes(IdleMinutes)) { Lock(); return false; }
                if (!SameBytes(Encoding.ASCII.GetBytes(clientToken), Encoding.ASCII.GetBytes(token))) return false;
                lastUse = DateTime.UtcNow;
                return true;
            }

            static string NewToken()
            {
                var bytes = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                token = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
                lastUse = DateTime.UtcNow;
                return token;
            }

            static void Lock()
            {
                if (encKey != null) Array.Clear(encKey, 0, encKey.Length);
                if (macKey != null) Array.Clear(macKey, 0, macKey.Length);
                encKey = macKey = null;
                entries = null;
                token = null;
            }

            static void CheckPassword(string password)
            {
                if (string.IsNullOrEmpty(password) || password.Length < MinPassword)
                    throw new UserError("Ana parola en az " + MinPassword + " karakter olmalı.");
            }

            static object Setup(string password)
            {
                if (File.Exists(FilePath)) throw new UserError("Şifre kasası zaten oluşturulmuş.");
                CheckPassword(password);
                salt = Random(16);
                iterations = Iterations;
                Derive(password, salt, iterations, out encKey, out macKey);
                entries = new List<VaultEntry>();
                Save();
                Log("Şifre kasası oluşturuldu");
                return new Dictionary<string, object> { { "token", NewToken() } };
            }

            static object Unlock(string password)
            {
                if (DateTime.UtcNow < blockedUntil)
                    throw new UserError(string.Format("Çok fazla hatalı deneme. {0} saniye sonra tekrar deneyin.", (int)Math.Ceiling((blockedUntil - DateTime.UtcNow).TotalSeconds)));
                if (!File.Exists(FilePath)) throw new UserError("Şifre kasası henüz oluşturulmamış.");
                var file = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath, Encoding.UTF8));
                byte[] fileSalt = Convert.FromBase64String((string)file["salt"]);
                byte[] iv = Convert.FromBase64String((string)file["iv"]);
                byte[] data = Convert.FromBase64String((string)file["data"]);
                byte[] mac = Convert.FromBase64String((string)file["mac"]);
                int iter = Convert.ToInt32(file["iter"]);

                byte[] ek, mk;
                Derive(password ?? "", fileSalt, iter, out ek, out mk);
                if (!SameBytes(Mac(mk, fileSalt, iv, data), mac))
                {
                    Array.Clear(ek, 0, ek.Length);
                    Array.Clear(mk, 0, mk.Length);
                    failures++;
                    if (failures >= 5) blockedUntil = DateTime.UtcNow.AddSeconds(30 * (failures - 4));
                    Log("Şifre kasası: hatalı ana parola denemesi");
                    throw new UserError("Ana parola yanlış.");
                }
                failures = 0;
                salt = fileSalt;
                iterations = iter;
                encKey = ek;
                macKey = mk;
                string json = Encoding.UTF8.GetString(Crypt(false, encKey, iv, data));
                entries = Json.Deserialize<List<VaultEntry>>(json) ?? new List<VaultEntry>();
                Log("Şifre kasası açıldı");
                return new Dictionary<string, object> { { "token", NewToken() } };
            }

            static object ChangePassword(string oldPassword, string newPassword)
            {
                byte[] ek, mk;
                Derive(oldPassword ?? "", salt, iterations, out ek, out mk);
                bool ok = SameBytes(mk, macKey);
                Array.Clear(ek, 0, ek.Length);
                Array.Clear(mk, 0, mk.Length);
                if (!ok) throw new UserError("Mevcut ana parola yanlış.");
                CheckPassword(newPassword);
                salt = Random(16);
                iterations = Iterations;
                Lock2Keys();
                Derive(newPassword, salt, iterations, out encKey, out macKey);
                Save();
                Log("Şifre kasası: ana parola değiştirildi");
                return new Dictionary<string, object> { { "token", NewToken() } };
            }

            static void Lock2Keys()
            {
                if (encKey != null) Array.Clear(encKey, 0, encKey.Length);
                if (macKey != null) Array.Clear(macKey, 0, macKey.Length);
            }

            // ---------- Dosya ve şifreleme ----------

            static void Save()
            {
                byte[] iv = Random(16);
                byte[] data = Crypt(true, encKey, iv, Encoding.UTF8.GetBytes(Json.Serialize(entries)));
                var file = new Dictionary<string, object>
                {
                    { "v", 1 }, { "iter", iterations }, { "salt", Convert.ToBase64String(salt) },
                    { "iv", Convert.ToBase64String(iv) }, { "data", Convert.ToBase64String(data) },
                    { "mac", Convert.ToBase64String(Mac(macKey, salt, iv, data)) },
                };
                string path = FilePath, tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(file), new UTF8Encoding(false));
                // Önceki sürüm vault.dat.bak olarak kalır.
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
                else File.Move(tmp, path);
            }

            static void Derive(string password, byte[] s, int iter, out byte[] ek, out byte[] mk)
            {
                using (var kdf = new Rfc2898DeriveBytes(password, s, iter, HashAlgorithmName.SHA256))
                {
                    var k = kdf.GetBytes(64);
                    ek = k.Take(32).ToArray();
                    mk = k.Skip(32).ToArray();
                    Array.Clear(k, 0, k.Length);
                }
            }

            static byte[] Crypt(bool encrypt, byte[] key, byte[] iv, byte[] input)
            {
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = key;
                    aes.IV = iv;
                    using (var t = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor())
                        return t.TransformFinalBlock(input, 0, input.Length);
                }
            }

            static byte[] Mac(byte[] key, byte[] s, byte[] iv, byte[] data)
            {
                using (var h = new HMACSHA256(key))
                {
                    var all = Encoding.ASCII.GetBytes("playcafe-vault-v1").Concat(s).Concat(iv).Concat(data).ToArray();
                    return h.ComputeHash(all);
                }
            }

            static byte[] Random(int n)
            {
                var bytes = new byte[n];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                return bytes;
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
