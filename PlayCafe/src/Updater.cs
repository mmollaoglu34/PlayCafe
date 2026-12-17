// Otomatik güncelleme.
// Sunucu 10 dakikada bir GitHub'daki gizli repodan son sürümü (Releases) sorar. Yeni sürüm varsa
// "PlayCafe-guncelleme.zip" dosyasını indirir, db.json'un tarihli yedeğini alır ve küçük bir yardımcı
// betikle kendini birkaç saniyeliğine kapatıp yeni PlayCafe.exe ve public dosyalarını yerine koyar.
// Yeni sürüm açılmazsa eski sürüm geri yüklenir. "data" klasörüne hiçbir adımda dokunulmaz (yalnızca yedek eklenir).
//
// Erişim anahtarı (GitHub, yalnızca okuma yetkili) Windows DPAPI ile data\github.key dosyasında saklanır;
// db.json'a, ekrana ve günlüğe yazılmaz. Anahtar yalnızca kasa bilgisayarının kendisinden girilir.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PlayCafe
{
    public static partial class App
    {
        const string UpdateRepo = "mmollaoglu34/PlayCafe";
        const string UpdateAsset = "PlayCafe-guncelleme.zip";
        const int UpdateIntervalMinutes = 10;

        static string UpdateRoot;
        static string UpdateKeyFile;
        static System.Threading.Timer UpdateTicker;
        static int UpdateBusy;
        static string UpdLastCheck = "";
        static string UpdLatest = "";
        static string UpdState = "Henüz kontrol edilmedi";
        static string UpdError = "";

        static void UpdaterInit(string root)
        {
            UpdateRoot = Path.GetFullPath(root).TrimEnd('\\');
            UpdateKeyFile = Path.Combine(UpdateRoot, "data", "github.key");
            // Yarım kalmış bir güncellemenin geçici klasörü (yardımcı betik çalışmıyorsa) temizlenir.
            try
            {
                string stage = Path.Combine(UpdateRoot, "guncelleme-gecici");
                if (Directory.Exists(stage) && (DateTime.Now - Directory.GetLastWriteTime(stage)).TotalMinutes > 10)
                    Directory.Delete(stage, true);
            }
            catch { }
            // İlk kontrol açılıştan 1 dakika sonra (sunucu yerleşsin), sonra 10 dakikada bir.
            UpdateTicker = new System.Threading.Timer(delegate { CheckUpdate(false); }, null, 60000, UpdateIntervalMinutes * 60000);
        }

        // /api/guncelleme/... (yalnızca kasa bilgisayarından, POST)
        static object UpdateApi(string route, Dictionary<string, object> b)
        {
            switch (route)
            {
                case "durum":
                    return UpdateStatus();
                case "anahtar":
                    {
                        string token = (S(b, "token") ?? "").Trim();
                        if (token.Length < 20) throw new UserError("Anahtar eksik görünüyor. GitHub'da oluşturduğunuz anahtarın tamamını yapıştırın.");
                        // Kaydetmeden önce anahtarın repoyu okuyabildiği denenir.
                        try { GitHubGet("https://api.github.com/repos/" + UpdateRepo, token); }
                        catch (Exception e) { throw new UserError("Anahtar denenemedi: " + e.Message); }
                        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser);
                        File.WriteAllBytes(UpdateKeyFile, bytes);
                        Log("Güncelleme anahtarı kaydedildi");
                        ThreadPool.QueueUserWorkItem(delegate { CheckUpdate(true); });
                        return UpdateStatus();
                    }
                case "anahtar-sil":
                    if (File.Exists(UpdateKeyFile)) File.Delete(UpdateKeyFile);
                    Log("Güncelleme anahtarı silindi");
                    UpdState = "Anahtar girilmedi";
                    return UpdateStatus();
                case "kontrol":
                    CheckUpdate(true);
                    return UpdateStatus();
                default:
                    throw new UserError("Bilinmeyen istek: " + route);
            }
        }

        static Dictionary<string, object> UpdateStatus()
        {
            return new Dictionary<string, object>
            {
                { "ver", AppVersion }, { "repo", UpdateRepo }, { "hasKey", File.Exists(UpdateKeyFile) },
                { "lastCheck", UpdLastCheck }, { "latest", UpdLatest }, { "state", UpdState }, { "error", UpdError },
                { "busy", UpdateBusy != 0 }, { "intervalMinutes", UpdateIntervalMinutes },
            };
        }

        static string ReadUpdateToken()
        {
            if (!File.Exists(UpdateKeyFile)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(UpdateKeyFile), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { throw new UserError("Kayıtlı güncelleme anahtarı okunamadı. Anahtarı yeniden girin."); }
        }

        // "2026.12.10-1" gibi sürümleri sayı sayı karşılaştırır.
        static int CompareVersions(string a, string b)
        {
            var x = Regex.Matches(a ?? "", @"\d+").Cast<Match>().Select(m => long.Parse(m.Value)).ToList();
            var y = Regex.Matches(b ?? "", @"\d+").Cast<Match>().Select(m => long.Parse(m.Value)).ToList();
            for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                long p = i < x.Count ? x[i] : 0, q = i < y.Count ? y[i] : 0;
                if (p != q) return p < q ? -1 : 1;
            }
            return 0;
        }

        static void CheckUpdate(bool manual)
        {
            if (Interlocked.CompareExchange(ref UpdateBusy, 1, 0) != 0) return;
            try
            {
                UpdError = "";
                if (File.Exists(Path.Combine(UpdateRoot, "data", "guncelleme-kapali.txt")))
                {
                    UpdState = "Otomatik güncelleme kapalı (data\\guncelleme-kapali.txt)";
                    if (!manual) return;
                }
                string token = ReadUpdateToken();
                if (token == null) { UpdState = "Anahtar girilmedi"; return; }

                string text = GitHubGet("https://api.github.com/repos/" + UpdateRepo + "/releases/latest", token);
                var rel = Json.Deserialize<Dictionary<string, object>>(text);
                string version = (S(rel, "tag_name") ?? "").Trim().TrimStart('v', 'V');
                if (version == "") throw new Exception("Son sürümün adı okunamadı.");
                UpdLatest = version;
                if (CompareVersions(version, AppVersion) <= 0) { UpdState = "Güncel"; return; }

                // Daha önce açılamayıp geri alınan sürüm kendiliğinden tekrar denenmez (elle "Şimdi kontrol et" dener).
                string failedFile = Path.Combine(UpdateRoot, "data", "guncelleme-basarisiz.txt");
                if (!manual && File.Exists(failedFile) && File.ReadAllText(failedFile).Trim() == version)
                {
                    UpdState = version + " sürümü önceki denemede açılamadı ve geri alındı";
                    return;
                }

                string url = null, digest = null;
                var assets = rel.ContainsKey("assets") ? rel["assets"] as IEnumerable : null;
                if (assets != null)
                    foreach (var o in assets)
                    {
                        var a = o as Dictionary<string, object>;
                        if (a != null && S(a, "name") == UpdateAsset) { url = S(a, "url"); digest = S(a, "digest"); break; }
                    }
                if (url == null) throw new Exception(version + " sürümünde " + UpdateAsset + " dosyası yok.");

                UpdState = version + " indiriliyor";
                byte[] zip = GitHubDownload(url, token);
                if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:"))
                {
                    string actual;
                    using (var sha = SHA256.Create())
                        actual = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
                    if (actual != digest.Substring(7).ToLowerInvariant()) throw new Exception("İndirilen dosya bozuk (özet tutmuyor).");
                }
                ApplyUpdate(zip, version);
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                int code = r == null ? 0 : (int)r.StatusCode;
                UpdError = code == 401 ? "Anahtar geçersiz ya da süresi dolmuş. Yeni anahtar girin."
                    : code == 404 ? "Henüz yayınlanmış sürüm yok ya da anahtarın bu repoya erişimi yok."
                    : code == 403 ? "GitHub isteği reddetti (anahtar yetkisi ya da istek sınırı)."
                    : "GitHub'a ulaşılamadı: " + e.Message;
                UpdState = "Hata";
                Console.WriteLine("Guncelleme kontrolu: " + UpdError);
            }
            catch (Exception e)
            {
                UpdError = e.Message;
                UpdState = "Hata";
                Console.WriteLine("Guncelleme kontrolu: " + e);
            }
            finally
            {
                UpdLastCheck = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
                Interlocked.Exchange(ref UpdateBusy, 0);
            }
        }

        static HttpWebRequest GitHubRequest(string url, string token, string accept)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "PlayCafe-Guncelleyici";
            req.Accept = accept;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 120000;
            if (token != null) req.Headers["Authorization"] = "Bearer " + token;
            req.Headers["X-GitHub-Api-Version"] = "2022-11-28";
            return req;
        }

        static string GitHubGet(string url, string token)
        {
            using (var resp = (HttpWebResponse)GitHubRequest(url, token, "application/vnd.github+json").GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return reader.ReadToEnd();
        }

        static byte[] ReadAll(HttpWebResponse resp)
        {
            using (var ms = new MemoryStream())
            {
                resp.GetResponseStream().CopyTo(ms);
                return ms.ToArray();
            }
        }

        // Gizli repodaki dosya, anahtarla istenince geçici bir indirme adresine yönlendirilir.
        // O adrese anahtar gönderilmez (hem gereksiz hem de karşı sunucu reddeder).
        static byte[] GitHubDownload(string assetApiUrl, string token)
        {
            var req = GitHubRequest(assetApiUrl, token, "application/octet-stream");
            req.AllowAutoRedirect = false;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int code = (int)resp.StatusCode;
                if (code >= 300 && code < 400)
                {
                    string location = resp.Headers["Location"];
                    if (string.IsNullOrEmpty(location)) throw new Exception("İndirme adresi alınamadı.");
                    var next = (HttpWebRequest)WebRequest.Create(location);
                    next.UserAgent = "PlayCafe-Guncelleyici";
                    next.Timeout = 30000;
                    next.ReadWriteTimeout = 120000;
                    using (var r2 = (HttpWebResponse)next.GetResponse()) return ReadAll(r2);
                }
                return ReadAll(resp);
            }
        }

        // Zip içinde yalnızca bunlar kabul edilir; "data" klasörü ve dışarı çıkan yollar asla yazılmaz.
        static bool AllowedUpdatePath(string rel)
        {
            if (rel.Contains("..") || rel.StartsWith("/") || rel.Contains(":")) return false;
            string first = rel.Split('/')[0];
            if (first.Equals("data", StringComparison.OrdinalIgnoreCase)) return false;
            if (first.Equals("public", StringComparison.OrdinalIgnoreCase)) return rel.Length > 7;
            if (rel.Contains("/")) return false;
            string ext = Path.GetExtension(rel).ToLowerInvariant();
            return rel.Equals("PlayCafe.exe", StringComparison.OrdinalIgnoreCase) || ext == ".bat" || ext == ".md";
        }

        static void ApplyUpdate(byte[] zipBytes, string version)
        {
            string stage = Path.Combine(UpdateRoot, "guncelleme-gecici");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            string stageFull = Path.GetFullPath(stage) + "\\";
            using (var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    string rel = entry.FullName.Replace('\\', '/');
                    if (rel.EndsWith("/")) continue;
                    if (!AllowedUpdatePath(rel)) { Console.WriteLine("Guncelleme: atlandi " + rel); continue; }
                    string target = Path.GetFullPath(Path.Combine(stage, rel.Replace('/', '\\')));
                    if (!target.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
            foreach (var need in new[] { "PlayCafe.exe", "public\\index.html", "public\\app.js" })
                if (!File.Exists(Path.Combine(stage, need))) throw new Exception("Güncelleme paketi eksik: " + need);

            // db.json'un tarihli yedeği (son 30 tanesi tutulur).
            string backupDir = Path.Combine(UpdateRoot, "data", "yedek");
            Directory.CreateDirectory(backupDir);
            lock (Sync) Save();
            if (File.Exists(DataFile))
                File.Copy(DataFile, Path.Combine(backupDir, "db-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + AppVersion + ".json"), true);
            foreach (var old in new DirectoryInfo(backupDir).GetFiles("db-*.json").OrderByDescending(f => f.Name).Skip(30))
                try { old.Delete(); } catch { }

            string bat = Path.Combine(Path.GetTempPath(), "playcafe-guncelle.bat");
            File.WriteAllText(bat, UpdateScript.Replace("\r\n", "\n").Replace("\n", "\r\n"), Encoding.ASCII);

            UpdState = version + " kuruluyor";
            Log(string.Format("Otomatik güncelleme: {0} -> {1} kuruluyor (PlayCafe birkaç saniye kapanıp açılacak)", AppVersion, version));
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"\"" + bat + "\" \"" + UpdateRoot + "\" \"" + version + "\"\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            });
            // Kayıt yarıda kesilmesin diye kilit alınıp son kez kaydedilir, sonra kapanılır.
            lock (Sync)
            {
                Save();
                Environment.Exit(0);
            }
        }

        // %1 = PlayCafe klasörü, %2 = yeni sürüm. Yollar komut satırından gelir (Türkçe karakterli kullanıcı adları için).
        const string UpdateScript = @"@echo off
setlocal
set ""ROOT=%~1""
set ""VER=%~2""
set ""YENI=%ROOT%\guncelleme-gecici""
set ""ESKI=%ROOT%\onceki-surum""
rem Bekci gorevi bu sirada PlayCafe'yi yeniden acmasin.
echo guncelleniyor> ""%ROOT%\data\durduruldu.txt""
set /a N=0
:bekle
tasklist /fi ""imagename eq PlayCafe.exe"" 2>nul | find /i ""PlayCafe.exe"" >nul || goto kapandi
set /a N+=1
if %N% geq 20 taskkill /im PlayCafe.exe /f >nul 2>&1
if %N% geq 40 goto geri_yok
timeout /t 1 /nobreak >nul
goto bekle
:kapandi
if exist ""%ESKI%"" rmdir /s /q ""%ESKI%""
mkdir ""%ESKI%""
copy /y ""%ROOT%\PlayCafe.exe"" ""%ESKI%\"" >nul
xcopy ""%ROOT%\public"" ""%ESKI%\public\"" /e /i /y /q >nul
xcopy ""%YENI%"" ""%ROOT%"" /e /i /y /q >nul
if errorlevel 1 goto geri
del /f /q ""%ROOT%\data\durduruldu.txt"" >nul 2>&1
start """" ""%ROOT%\PlayCafe.exe"" /arkaplan
timeout /t 20 /nobreak >nul
tasklist /fi ""imagename eq PlayCafe.exe"" 2>nul | find /i ""PlayCafe.exe"" >nul || goto geri
del /f /q ""%ROOT%\data\guncelleme-basarisiz.txt"" >nul 2>&1
rmdir /s /q ""%YENI%""
exit /b 0
:geri
taskkill /im PlayCafe.exe /f >nul 2>&1
timeout /t 2 /nobreak >nul
xcopy ""%ESKI%"" ""%ROOT%"" /e /i /y /q >nul
echo %VER%> ""%ROOT%\data\guncelleme-basarisiz.txt""
:geri_yok
rmdir /s /q ""%YENI%"" >nul 2>&1
del /f /q ""%ROOT%\data\durduruldu.txt"" >nul 2>&1
start """" ""%ROOT%\PlayCafe.exe"" /arkaplan
exit /b 1
";
    }
}
