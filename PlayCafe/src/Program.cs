// PlayCafe.exe giriş noktası. Pencere açmayan bir Windows programıdır (winexe).
//   PlayCafe.exe            Sunucu çalışmıyorsa başlatır, kasa ekranını tarayıcıda açar.
//   PlayCafe.exe /arkaplan  Yalnızca sunucuyu başlatır (bekçi görevi bunu dakikada bir çalıştırır; zaten çalışıyorsa çıkar).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("PlayCafe Kasa Sunucusu")]
[assembly: AssemblyDescription("PlayStation, simülatör, okey ve VR kafe kasa yazılımı")]
[assembly: AssemblyProduct("PlayCafe")]
[assembly: AssemblyCompany("PlayCafe")]
[assembly: AssemblyCopyright("PlayCafe")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PlayCafe
{
    static class Program
    {
        const string Url = "http://localhost:8080/";

        [STAThread]
        static int Main(string[] args)
        {
            bool background = args.Any(a => a.Equals("/arkaplan", StringComparison.OrdinalIgnoreCase));
            string root = AppDomain.CurrentDomain.BaseDirectory;

            // Durdur.bat sunucuyu 15 dk duraklatır (güncelleme dosyaları kopyalanırken bekçi yeniden açmasın).
            // Süre dolunca ya da bilgisayar yeniden başlayınca bekçi kendiliğinden açar; elle açılınca duraklatma kalkar.
            string pauseFile = Path.Combine(root, "data", "durduruldu.txt");
            if (!background) { try { File.Delete(pauseFile); } catch { } }
            else if (File.Exists(pauseFile) && (DateTime.Now - File.GetLastWriteTime(pauseFile)).TotalMinutes < 15
                && (uint)Environment.TickCount > 15 * 60000u)
                return 0;

            // Bekçi görevi elle açılışta ve sunucu başlarken denetlenir: yoksa ya da eski ayarlıysa kendiliğinden kurulur.
            if (!background) EnsureWatchdog(root);

            bool owned;
            var mutex = new Mutex(false, @"Local\PlayCafeSunucu");
            try { owned = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owned = true; }

            if (!owned)
            {
                // Sunucu zaten çalışıyor: elle açıldıysa yalnızca kasa ekranını göster.
                if (!background) OpenBrowser();
                return 0;
            }

            // Görev Zamanlayıcı'nın başlattığı işlem bir süre sonra (varsayılan 3 gün) durdurulur.
            // Bu yüzden bekçi sunucuyu bağımsız bir işlem olarak başlatıp hemen çıkar.
            if (background && !args.Any(a => a.Equals("/bagimsiz", StringComparison.OrdinalIgnoreCase)))
            {
                mutex.ReleaseMutex();
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/arkaplan /bagimsiz") { UseShellExecute = false });
                return 0;
            }

            string dataDir = Path.Combine(root, "data");
            Directory.CreateDirectory(dataDir);
            string logFile = Path.Combine(dataDir, "sunucu.log");
            if (File.Exists(logFile) && new FileInfo(logFile).Length > 5 * 1024 * 1024)
                File.Copy(logFile, logFile + ".eski", true);
            var writer = new StreamWriter(logFile, new FileInfo(logFile).Exists && new FileInfo(logFile).Length <= 5 * 1024 * 1024, new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(writer);
            Console.SetError(writer);
            Console.WriteLine("---- {0:dd.MM.yyyy HH:mm:ss} sunucu basliyor ----", DateTime.Now);
            if (background) EnsureWatchdog(root);

            Exception failure = null;
            var server = new Thread(delegate()
            {
                try { App.Run(root); }
                catch (Exception e) { failure = e; Console.WriteLine("Sunucu durdu: " + e); }
            });
            server.IsBackground = true;
            server.Start();

            // Dinleyici açılana kadar kısa bekleyip kasa ekranını aç.
            Thread.Sleep(1500);
            if (failure != null)
            {
                if (!background)
                    MessageBox.Show("PlayCafe başlatılamadı:\n\n" + failure.Message + "\n\nAyrıntı: data\\sunucu.log", "PlayCafe",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            if (!background) OpenBrowser();
            server.Join();
            GC.KeepAlive(mutex);
            return failure == null ? 0 : 1;
        }

        const string TaskName = "PlayCafe Sunucu";
        // Görev biçimi değişince artırılır; eski kurulumlardaki görev kendiliğinden yenilenir.
        const string TaskMark = "PlayCafe bekci v2";

        static int Schtasks(string args, out string output)
        {
            output = "";
            try
            {
                var info = new ProcessStartInfo("schtasks.exe", args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.Unicode,
                };
                using (var p = Process.Start(info))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode;
                }
            }
            catch (Exception e) { output = e.Message; return -1; }
        }

        // Windows açılıp kullanıcı oturum açınca ve sonra dakikada bir PlayCafe'yi denetleyen görev.
        // Servis yerine görev: sunucu kullanıcı oturumunda çalışır (uzaktan bağlantı penceresi görünür,
        // DPAPI ile saklanan panel parolası okunur). Pilde de çalışır, süre sınırı yoktur, kapanırsa en geç 1 dk'da açılır.
        // Otomatik-Baslatmayi-Kaldir.bat "data\otomatik-kapali.txt" bırakır; o varken görev kurulmaz.
        static void EnsureWatchdog(string root)
        {
            try
            {
                if (File.Exists(Path.Combine(root, "data", "otomatik-kapali.txt"))) return;
                string exe = Application.ExecutablePath;
                string current;
                if (Schtasks("/query /tn \"" + TaskName + "\" /xml", out current) == 0
                    && current.Contains(TaskMark) && current.IndexOf(SecurityElement(exe), StringComparison.OrdinalIgnoreCase) >= 0
                    && !Regex.IsMatch(current, @"<Settings>(?:(?!</Settings>)[\s\S])*<Enabled>\s*false\s*</Enabled>"))
                    return;

                string user = Environment.UserDomainName + "\\" + Environment.UserName;
                string start = DateTime.Now.AddMinutes(-1).ToString("yyyy-MM-dd'T'HH:mm:ss");
                string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>" + TaskMark + ": PlayCafe kasa sunucusunu açılışta başlatır ve kapanırsa yeniden açar.</Description></RegistrationInfo>\r\n" +
"  <Triggers>\r\n" +
"    <LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement(user) + "</UserId></LogonTrigger>\r\n" +
"    <TimeTrigger><Repetition><Interval>PT1M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition><StartBoundary>" + start + "</StartBoundary><Enabled>true</Enabled></TimeTrigger>\r\n" +
"  </Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>" + SecurityElement(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n" +
"  <Settings>\r\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
"    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
"    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
"    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n" +
"    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
"    <Enabled>true</Enabled>\r\n" +
"    <Hidden>false</Hidden>\r\n" +
"    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
"    <WakeToRun>false</WakeToRun>\r\n" +
"    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
"    <Priority>7</Priority>\r\n" +
"  </Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>\"" + SecurityElement(exe) + "\"</Command><Arguments>/arkaplan</Arguments><WorkingDirectory>" + SecurityElement(root.TrimEnd('\\')) + "</WorkingDirectory></Exec></Actions>\r\n" +
"</Task>\r\n";
                string file = Path.Combine(Path.GetTempPath(), "playcafe-gorev.xml");
                File.WriteAllText(file, xml, Encoding.Unicode);
                string output;
                int code = Schtasks("/create /tn \"" + TaskName + "\" /xml \"" + file + "\" /f", out output);
                try { File.Delete(file); } catch { }
                Console.WriteLine(code == 0 ? "Bekci gorevi kuruldu/guncellendi." : "Bekci gorevi kurulamadi: " + output.Trim());
            }
            catch (Exception e) { Console.WriteLine("Bekci gorevi denetlenemedi: " + e.Message); }
        }

        static string SecurityElement(string s) { return System.Security.SecurityElement.Escape(s); }

        // Sunucunun gerçekten açtığı port data\port.txt'ye yazılır (ayardaki port açılamazsa 8080 olabilir).
        static void OpenBrowser()
        {
            string url = Url;
            try
            {
                int port;
                string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "port.txt");
                if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out port) && port > 0)
                    url = port == 80 ? "http://localhost/" : "http://localhost:" + port + "/";
            }
            catch { }
            try { Process.Start(url); }
            catch { }
        }
    }
}
