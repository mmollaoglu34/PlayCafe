# PlayCafe

AlpStation oyun kafesinin kasa yazılımı. Sunucu: C# (.NET Framework, csc v4, C# 5: `$""` ve `?.` yok). Arayüz: düz JavaScript. Kullanıcıyla Türkçe konuşulur.

## Yapı
- `PlayCafe/src`: sunucu. `PlayCafe.cs` (ana), `Vr.cs` (gözlükler), `Reports.cs`, `Campaign.cs` (süre kampanyaları), `Vault.cs`, `ProductText.cs`, `Program.cs` (giriş, bekçi görevi).
- `PlayCafe/public`: arayüz. `app.js`, `style.css`, `index.html`, `ekran.html`, `vnc.html`.
- `PlayCafe/data`: çalışırken oluşur, gerçek veriyi ve şifreli anahtarları içerir. **Asla git'e eklenmez.**
- Kurulum ve kullanım: `PlayCafe/KURULUM.md`.

## Derleme ve sürüm
- Windows'ta `PlayCafe/src` içinde `derle.bat`; çıktı `PlayCafe/PlayCafe.exe` (git'te yok, derlenir).
- Her sürümde `APP_VER` (`public/app.js`) ile `AppVersion` (`src/PlayCafe.cs`) birlikte artırılır.
- Kullanıcıya `PlayCafe-Kurulum.zip` verilir (git'te yok). Güncellemede `data` klasörüne dokunulmaz.
- Otomatik güncelleme (`src/Updater.cs`, `public/guncelleme.js`): `main`e gelen yeni sürüm numarasıyla GitHub Actions (`.github/workflows/surum-yayinla.yml`) Release yayınlar; kasa PC 10 dk'da bir kontrol edip kendini günceller. Zip'te `data/` asla olmaz, güncelleyici de yazmaz. Anahtar DPAPI ile `data/github.key`.
- Test: `PlayCafe.exe /arkaplan /bagimsiz`. Gerçek kurulum ayrı kasa bilgisayarındadır. `/bagimsiz` başlatma, bekçi görevini o bilgisayara da kurar; testten sonra "PlayCafe Sunucu" görevini silin.

## iCafeCloud entegrasyonu (denenerek bulundu)
- Süre başlatınca PC'nin kilidi ancak `pcSessions/sendWssCommand` ile `push_clientstatus` gönderilince açılır.
- Uzaktan bağlantı yalnızca panel girişi (`POST /api/v2/auth/login`) ve panel WebSocket'indeki `novnc_start` ile çalışır; API anahtarı noVNC `sid` değerini alamaz.
- Admin modu panel WebSocket'inden: `enable_super_client` {pc_id, device_ids:[1103]}, `disable_super_client` {pc_id, update_image:1, devices:[{device_id, is_recovery:1, recovery_description}]}.
- PC açık/kapalı: CCBoot `bootPcs` `status` ile `onlinePcList` birlikte değerlendirilir. `onlinePcList` boşsa tüm PC'ler kapalıdır.
- API anahtarı IP'ye bağlıdır. IP değişip 401 gelirse panel girişinin JWT'si kullanılır; okuma gerçek panelde doğrulandı, yazma komutları doğrulanmadı.
- Panel isteklerinin içeriği **tahmin edilmez**; kullanıcıdan panelin gerçek giden isteği istenir (`sid` ve token silinmiş olarak).

## VR gözlükler
- Wi-Fi ADB ile (`ip:5555`). Canlı izleme: `/vr-live` WebSocket, H.264, WebCodecs; olmazsa saniyelik JPEG.
- Ayrı VR sekmesi ve ayrı pencere istenmiyor. Düğmeler istasyon kartında, izleme VR kartlarının altında, yönetim Ayarlar'da.

## Otomatik başlatma
- Windows servisi değil, Görev Zamanlayıcı görevi ("PlayCafe Sunucu"). Servis olursa VNC penceresi görünmez ve DPAPI ile saklanan parolalar okunamaz.

## Güvenlik
- Parola, API anahtarı ve token sohbete, koda ya da günlüğe yazılmaz; yalnızca PlayCafe ayarlarından girilir.

## Bekleyenler
- Ödeal POS: cihaz kodu bekleniyor.
- Gerçek gözlüklerde doğrulanmadı: görüntü kırpması, hesap kapanınca oyunun kapanması, USB'den kablosuza geçiş.
