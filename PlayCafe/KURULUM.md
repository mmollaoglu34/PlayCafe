# PlayCafe – Kurulum ve Kullanım

PlayStation, VIP PlayStation odası, okey masası, VIP okey odası, VR ve simülatör için kasa yazılımı.

- **Bölüm bölüm fiyatlandırma:** PlayStation (2/3/4 kişilik), VIP PlayStation Odası, Okey Masası, VIP Okey Odası, VR Gözlük ve Simülatör ayrı fiyatlandırılır. Fiyatları siz girersiniz.
- **Tek ekrandan oturum:** Tüm istasyonlarda oturum buradan başlatılır.
  - Simülatör bilgisayarları iCafe'ye bağlıdır. Oturum açılınca iCafe ekranı açılır, süre bitince kilitlenir, hesap alınınca iCafe oturumu kapanır.
  - PlayStation, okey ve VR'de süre bu uygulamada tutulur; cihazlara komut gitmez.
  - Müşteri yiyip içtikçe ürün oturuma eklenir. Çıkışta **süre ücreti ve ürünler toplanıp tek hesap** olarak alınır.
- **Stok:** Satılan ürünler stoktan düşer. Mal girişi ve sayım yapılır, alış fiyatından kâr hesaplanır, azalan ürünler için uyarı verilir.
- **PlayStation süre uyarısı:** Her PlayStation'ın yanına konan tablet ya da telefonda kalan süre görünür. Son dakikalarda turuncu uyarı, süre dolunca kırmızı yanıp sönen "SÜRENİZ DOLDU" ekranı ve sesli uyarı çıkar. Kasada da kırmızı alarm şeridi ve sesli uyarı olur.
- **Ödeal POS:** Hesap alınınca tutar ekrana büyük gelir. Ödeal entegrasyon anahtarları gelince tutar doğrudan cihaza gönderilecek.
- **Adisyon, hızlı satış ve günlük rapor:** Raporda nakit/kart, süre geliri, ürün geliri ve ürün kârı görünür.

## 1. Kurulum: bir bilgisayarda çalışır

Yazılım **tek bir bilgisayarda** çalışır ve verileri o bilgisayarda tutar. Dükkândaki diğer cihazlar (tabletler, telefonlar, uyarı ekranları) aynı ağ üzerinden tarayıcıyla bu bilgisayara bağlanır. İnternette bir sunucu yoktur. İnternet yalnızca iCafeCloud'a bağlanmak için kullanılır.

Gün boyu açık kalan bir bilgisayar seçin: kasa bilgisayarı ya da sürekli açık duran CCBoot sunucusu. **O bilgisayar kapanırsa sistem de durur.**

Ek program kurmanız gerekmez. Yazılım tek bir program dosyasıdır (`PlayCafe.exe`) ve Windows 10/11'deki .NET Framework ile çalışır.

> **Kendi diski olan bir bilgisayara kurun.** CCBoot'tan disksiz açılan bir PC yeniden başlayınca diski sıfırlanır; satışlar, stok ve ayarlar silinir.

1. Zip dosyasına sağ tıklayın > **Özellikler** > alttaki **Engellemeyi kaldır** kutusunu işaretleyip Tamam'a basın. Sonra zipi açın ve `PlayCafe` klasörünü o bilgisayara kopyalayın (ör. `C:\PlayCafe`).
2. Antivirüs programınızda `C:\PlayCafe` klasörünü **istisnalara (dışlamalara)** ekleyin. Aşağıdaki "Antivirüs" bölümüne bakın.
3. **`Otomatik-Baslatmayi-Kur.bat`** dosyasına çift tıklayın (bir kez yeterli). Bu dosya:
   - Görev Zamanlayıcı'ya "PlayCafe Sunucu" adlı bir **bekçi** görevi ekler. Bilgisayar açılıp oturum açılınca PlayCafe hemen başlar (VR gözlük takibi ve diğer her şey PlayCafe ile birlikte çalışır). Bekçi ayrıca dakikada bir kontrol eder: biri sunucuyu kapatsa ya da çökse en geç 1 dakikada yeniden açar. Görevi PlayCafe.exe her açılışta denetler, silinirse kendisi yeniden kurar.
   - Sunucuyu başlatır ve kasa ekranını açar.
4. Kasa ekranını açmak için **`PlayCafe.exe`**'ye çift tıklayın ya da tarayıcıda `http://localhost:8080` adresini açın. Masaüstüne `PlayCafe.exe`'nin kısayolunu koyabilirsiniz.

Sunucu **penceresiz** çalışır; ekranda kapatılabilecek bir pencere yoktur. Görev Yöneticisi'nde "PlayCafe.exe" olarak görünür.

| Dosya | Ne zaman kullanılır |
|---|---|
| `Otomatik-Baslatmayi-Kur.bat` | İlk kurulumda bir kez |
| `PlayCafe.exe` | Kasa ekranını açmak için. Sunucu çalışmıyorsa onu da başlatır. |
| `Durdur.bat` | Güncelleme ya da bakım için sunucuyu durdurmak gerektiğinde. Bekçi 15 dakika bekler (dosyaları kopyalamaya yeter); `PlayCafe.exe`.ye çift tıklayınca ya da bilgisayar yeniden başlayınca hemen açılır. |
| `Otomatik-Baslatmayi-Kaldir.bat` | Yazılımı bu bilgisayardan tamamen kaldırırken |

Sunucu mesajlarını `data\sunucu.log` dosyasına yazar. Kasa ekranı açılmazsa bu dosyanın son satırlarına bakın.

> Neden Windows servisi değil? Servisler Windows'un görünmez bir oturumunda çalışır. Bu durumda Bilgisayarlar ekranındaki **Uzaktan bağlan** düğmesinin açtığı VNC programı ekranda görünmez. Penceresiz program + bekçi görevi servisle aynı işi görür (açılışta başlar, kapanırsa yeniden açılır) ve uzaktan bağlantı da çalışır. Bilgisayarı oturum açmadan bırakmayın: Windows otomatik oturum açacak şekilde ayarlıysa yeniden başlatmadan sonra kimse dokunmadan açılır.

### Antivirüs

`PlayCafe.exe` kafeye özel yazılmış, dijital imzası olmayan yeni bir programdır. Bazı antivirüsler tanımadıkları programları, özellikle penceresiz çalışıp dakikada bir yeniden başlatılanları, şüpheli bulabilir.

- Kurulumdan önce antivirüste `C:\PlayCafe` klasörünü **istisnalara** ekleyin. Windows Güvenliği için yolu: **Virüs ve tehdit koruması > Ayarları yönet > Dışlamalar > Dışlama ekle veya kaldır > Klasör**.
- Daha önce bir dosya silindiyse antivirüsün **Karantina / Koruma geçmişi** bölümünden geri yükleyin ya da zipi yeniden açın.
- İlk açılışta "Windows bilgisayarınızı korudu" (SmartScreen) uyarısı çıkarsa **Ek bilgi > Yine de çalıştır**'a basın. Zipin engellemesini 1. adımdaki gibi kaldırdıysanız bu uyarı çıkmaz.

### Ağ erişimi (tablet, telefon ve uyarı ekranları için gerekli)

O bilgisayarda **yönetici olarak** bir komut istemi açın ve şunları bir kez çalıştırın:

```bash
netsh http add urlacl url=http://+:8080/ sddl=D:(A;;GX;;;WD)
```

```bash
netsh advfirewall firewall add rule name="PlayCafe" dir=in action=allow protocol=TCP localport=8080
```

Sonra `Durdur.bat` ve ardından `PlayCafe.exe` ile sunucuyu yeniden başlatın. Tabletlerden `http://<bu bilgisayarın IP'si>:8080` adresiyle bağlanılır; IP adresi `data\sunucu.log` dosyasında "Tablet/telefondan" satırında yazar. Bilgisayara modemden **sabit IP** verin ki adres değişmesin.

**Portu 80 yapmak (adreste `:8080` yazmamak için):** Yukarıdaki iki komutta `8080` yerine `80` yazarak yönetici komut isteminde çalıştırın, sonra Ayarlar > Genel > Port'u 80 yapıp kaydedin ve `Durdur.bat` + `PlayCafe.exe` ile yeniden başlatın. Adres `http://localhost/` ve tabletlerden `http://<IP>/` olur. Bu izin verilmeden port 80 açılamaz; o durumda PlayCafe kendiliğinden 8080 ile açılır ve Ayarlar ekranının üstünde uyarı gösterir. Bilgisayarda IIS veya port 80'i kullanan başka bir program varsa 80 yerine 8080'de kalın.

> Yazılımda giriş şifresi yoktur. Yalnızca kafenin iç ağında kullanın, modemden dışarı port açmayın.

## 2. İlk ayarlar (Ayarlar sekmesi)

1. **Genel:** Kafe adı, minimum ücretlendirme süresi (varsayılan 15 dk), bitiş uyarısı (varsayılan son 5 dk), fiyat yuvarlama.
2. **Bölümler ve tarifeler:** Her bölümün saatlik ücretlerini girin (aşağıdaki "Fiyatları girme" bölümüne bakın).
3. **iCafeCloud bağlantısı:** Aşağıdaki 3. bölüm.
4. **İstasyonlar:** Dükkândaki her PlayStation, oda, masa ve VR gözlük için bir satır olmalı. Satırın adını (ör. "PS-1", "VIP Oda", "Masa 3") ve bölümünü seçin. Simülatör bilgisayarlarını iCafe'ye bağlamak için 3. bölüme bakın.
   - Başlangıçta şu istasyonlar hazır gelir: PS-1…PS-4, VIP PS-1, SİM-1…SİM-2, VR-1, OKEY-1…OKEY-2, VIP OKEY-1. Sayıları ve adları kendi dükkânınıza göre değiştirin, fazlasını silin.
5. **Ürün ve Stok sekmesi:** **+ Yeni ürün** ile her ürünü satış fiyatı, alış fiyatı, minimum stok ve mevcut (açılış) stoğuyla tek seferde girin. iCafe'deki ürünleri **iCafe'den ürünleri aktar** düğmesiyle de çekebilirsiniz; aktarılan ürünlerin stoğunu **+ Mal girişi** ile girin.

### Fiyatları girme (Ayarlar > Bölümler ve tarifeler)

Başlangıçta şu bölümler gelir. **Fiyatların hepsi boştur**; ücreti girilmemiş tarifeyle oturum başlatılamaz.

| Bölüm | Tarifeler |
|---|---|
| PlayStation | 2 Kişilik, 3 Kişilik, 4 Kişilik |
| VIP PlayStation Odası | 2 Kişilik, 3 Kişilik, 4 Kişilik |
| Simülatör | Standart |
| VR Gözlük | Standart |
| Okey Masası | Masa |
| VIP Okey Odası | Oda |

- Her tarifenin **fiyat türü** seçilir:
  - **Saatlik:** Oturum dakika bazında hesaplanır. Örneğin saatlik 120 TL olan tarifede 30 dakika 60 TL, 1,5 saat 180 TL tutar.
  - **Kademeli:** "… dakikaya kadar … TL" satırları girilir. Süre son satırı aşınca tablo kendini tekrarlar.
- **PlayStation örneği** (30 dk 200 TL, 1 saat 250 TL): Tarifenin fiyat türünü **Kademeli** yapın ve iki satır girin: `30` dk'ya kadar `200` TL, `60` dk'ya kadar `250` TL. Sonuç:

  | Süre | Ücret |
  |---|---|
  | 30 dk'ya kadar | 200 TL |
  | 31 – 60 dk | 250 TL |
  | 61 – 90 dk | 250 + 200 = 450 TL |
  | 91 – 120 dk | 250 + 250 = 500 TL |
  | 2,5 saat | 700 TL |

  Satırların altında "Örnek: …" diye bir önizleme çıkar; girdiğiniz fiyatları oradan kontrol edin. 2, 3 ve 4 kişilik tarifelere ayrı ayrı fiyat girebilirsiniz.
- **Tolerans:** Ayarlar > Genel > **Kademe toleransı** (varsayılan 5 dk). Sınırı bu kadar aşan oturum alt kademeden ücretlendirilir. 5 dakikada örneğin 34 dakika 200 TL, 64 dakika 250 TL tutar; 36 dakika ise 250 TL olur.
- Bir bölüme yeni tarife eklemek için **+ Tarife**'ye basın. Örneğin okey masasına "Hafta sonu", VR'ye "Yarışma oyunu" eklenebilir.
- İleride dükkâna yeni bir bölüm eklenirse **+ Yeni bölüm**'e basın, sonra İstasyonlar bölümünden o bölüme istasyon ekleyin. Kullanmadığınız bir bölümü **Bölümü sil** ile kaldırabilirsiniz (önce içindeki istasyonları silin).
- Her bölüme ayrı **minimum süre** verilebilir. Örneğin VR için 10 dakika, okey odası için 60 dakika. Boş bırakılırsa Genel'deki minimum süre (varsayılan 15 dk) geçerli olur.
- İçinde istasyon olan bir bölüm silinemez. Önce istasyonları silin ya da başka bölüme alın.
- Oturum başlatırken tarife seçilir (ör. PS-3'te "4 Kişilik"). Oturum ortasında kişi sayısı değişirse kartta **Diğer > Tarife değiştir**'e basın. Değişiklik o andan itibaren geçerli olur, önceki süre eski tarifeyle hesaplanır.
- Fiyatı değiştirmek açık oturumları etkilemez. Yeni fiyat, bundan sonra başlatılan oturumlarda geçerli olur.

## 3. iCafeCloud bağlantısı ve simülatör bilgisayarları

Simülatör bilgisayarları iCafe'de kayıtlı PC'lerdir. Bu uygulama onları iCafe'den tanır ve oturumlarını iCafe üzerinden açıp kapatır.

1. iCafeCloud yönetim paneli > **Settings > API settings** bölümünde bir API anahtarı oluşturun. Anahtar 1 yıl geçerlidir.
2. PlayCafe > Ayarlar > **iCafeCloud bağlantısı** bölümüne Kafe ID'yi ve API anahtarını girin. **Bulut sunucu** alanına iCafe API ayarlarındaki "Bulut Sunucu" adresini yazın (ör. `https://eu21.icafecloud.com`). Panel komutları bu sunucu üzerinden PC'lere ulaştırır; boş bırakılırsa genel adres (api.icafecloud.com) kullanılır ve oturum açılsa da PC kilit ekranında kalabilir.
3. **Bağlantı açık** ve **iCafe PC oturumlarını bu uygulamadan yönet** kutularını işaretleyip kaydedin.
4. **Bağlantıyı test et** düğmesine basın. "Bağlantı başarılı, N PC bulundu" mesajı gelmelidir.
5. Simülatör bilgisayarlarını bağlayın. İki yoldan birini seçin:
   - **iCafe'den getir:** Ayarlar > İstasyonlar > **iCafe'den PC ekle (simülatör)** düğmesine basın. iCafe'deki PC'lerin listesi açılır. Simülatör bilgisayarlarını işaretleyin, bölüm olarak "Simülatör" seçili kalsın, **Seçilenleri ekle**'ye basın. PC'ler iCafe'deki adlarıyla eklenir. Hazır gelen SİM-1 ve SİM-2 satırlarını silebilirsiniz.
   - **Var olan satırı bağla:** SİM-1, SİM-2 satırlarında "iCafe PC adı" alanına tıklayın ve iCafe'deki PC'yi listeden seçin. Sonra **Kaydet**'e basın.
6. İçinde iCafe PC adı yazan istasyon kartında küçük bir **iCafe** etiketi görünür. Bu kartlarda oturum başlatınca o PC'nin iCafe ekranı açılır.

> iCafe'de simülatör dışındaki PC'ler (ör. normal oyun bilgisayarları) varsa onları listede işaretlemeyin. Onlar iCafe'den eskisi gibi yönetilmeye devam eder.

### Bölüm sekmeleri

İstasyonlar ekranının üstünde sekmeler vardır. Başlangıçta: **Tümü, PlayStation, Simülatör, VR Gözlük, Okey Masası, VIP Okey Odası**. Sekmedeki sayı dolu/toplam istasyon sayısıdır (ör. "PlayStation 3/5"). Süresi dolan istasyon varsa sayı kırmızı olur.

**Sekmeleri siz belirlersiniz:** Ayarlar > Bölümler ve tarifeler'de her bölümün **Sekme** alanı vardır. Aynı sekme adını yazdığınız bölümler tek sekmede toplanır; yeni bir ad yazarsanız yeni sekme açılır.
- Başlangıçta **VIP PlayStation Odası**, PlayStation sekmesindedir. Fiyatları ayrı kalır; kartında turuncu "VIP PlayStation Odası" etiketi görünür.
- Örneğin VIP Okey Odası'nın Sekme alanına "Okey Masası" yazarsanız iki okey bölümü tek sekmede birleşir.
- Sekme yalnızca görünümü belirler; fiyatlar bölüme göre hesaplanmaya devam eder.

Seçilen sekme o cihazda hatırlanır. Örneğin simülatör tarafındaki tablette Simülatör, okey tarafındaki tablette Okey sekmesini açık bırakabilirsiniz. Süre doldu uyarıları hangi sekmede olursanız olun üstteki kırmızı şeritte görünür.

### Bir müşteri geldiğinde

1. **İstasyonlar** ekranında simülatörün (ya da PlayStation'ın, okey masasının…) kartında **Başlat**'a basın. Tarifeyi ve süreyi (süresiz veya süreli) seçin.
   - iCafe PC'sinde ekran iCafe'den açılmış gibi açılır. iCafe'de "sonradan ödemeli" (postpaid) oturum başlar.
2. Müşteri bir şey isterse kartta **Ürün** düğmesine basıp ekleyin.
3. Süreli oturumda süre bitince:
   - iCafe PC'si kilitlenir ve iCafe'de ücret işlemez.
   - Kasada kırmızı alarm şeridi çıkar.
   - **+ Süre** ile süre eklenince oturum kaldığı yerden devam eder.
4. Müşteri kalkarken **Hesap al**'a basın. Süre ücreti ve ürünler tek toplamda gelir.
5. Ödeme alınınca:
   - iCafe oturumu kapanır.
   - Ürünler stoktan düşer.
   - Satış rapora geçer.

### Süresi dolan müşteri "biraz daha ekle" derse

Süresi dolan istasyonun kartında yeşil **+15 dk / +30 dk / +1 saat** düğmeleri çıkar. **Başka…** ile istediğiniz dakikayı da girebilirsiniz. Ayrıca üstteki kırmızı şeritte **+ Süre** düğmesi vardır.

Süre eklenince oturum kaldığı yerden devam eder:
- iCafe PC'sinin kilidi açılır, TV prizi açılır, uyarı ekranı yeniden kalan süreyi gösterir.
- Ücret, eklenen süre dahil tüm oynanan süre üzerinden hesaplanır.
- Süre dolmadan önce de kartın **+ Süre** düğmesiyle süre eklenebilir.

### Hesabı kapatmadan başka istasyona geçen müşteri (ör. simülatörden PlayStation'a)

1. Müşterinin kalktığı istasyonun kartında **⇄ Başka istasyona geç (hesap birlikte)** düğmesine basın. Bu düğme süresi dolmuş kartta ve kırmızı şeritte "İstasyon değiştir" olarak da var.
2. Geçeceği istasyonu, o istasyonun tarifesini (ör. 4 Kol) ve süreyi seçin:
   - **Süresiz:** Çıkışta hesap alınır.
   - **Süreli:** Yeni istasyonda kaç dakika oynayacağını girersiniz.
   - **Kalan süreyle devam:** Önceki istasyonda kalan süreyi yeni istasyonda kullanır.
3. **Geç ve başlat**'a basın:
   - Eski istasyon boşalır. iCafe PC'si ise oturumu kapatılır, TV prizi kapanır.
   - Yeni istasyonda saat yeni tarifeyle işlemeye başlar.
   - Eski istasyonun süre ücreti ve eklenen ürünler hesapta kalır.
4. Kartta "Hesap birlikte: SİM-1 → PS-2" yazar. Müşteri birden fazla kez geçebilir.
5. En sonda **Hesap al** dediğinizde her istasyonun süresi kendi tarifesiyle hesaplanır (ör. "SİM-1 Standart 45 dk + PS-2 4 Kol 30 dk"). Ürünlerle birlikte tek toplam çıkar. Raporda satış "SİM-1 → PS-2" olarak görünür.

> Geçişte iCafe PC'sinin oturumu iCafe tarafında nakit olarak kapatılır, çünkü ödeme henüz alınmamıştır. Asıl ödeme ve ödeme şekli (nakit/kart) bu uygulamanın raporunda doğru görünür.

Kartın altındaki küçük yazı iCafe'ye giden son komutun sonucunu gösterir (ör. "iCafe: ekran açıldı"). Kırmızı "iCafe hatası" yazarsa o işlemi iCafe panelinden elle yapın ve **Ayarlar > Kayıtlar** bölümündeki hata mesajını not edin.

> **Önemli – ilk gün deneyin:** iCafe'nin oturum komutları (başlat, kilitle, kapat) iCafeCloud'un yayınladığı API belgesine göre yazıldı, ancak sizin hesabınızla denenemedi. İlk kullanımda boş bir PC'de sırasıyla şunları deneyin: başlat, ürün ekle, duraklat, devam, hesap al. Bir adım hata verirse Kayıtlar'daki mesajı iletin, düzeltilir.

> **Ücret kimde?** Müşteriden alınan süre ücretini bu uygulama, kendi tarifesiyle hesaplar. iCafe de oturumu kapatırken kendi fiyatıyla bir kayıt tutar. Raporlar tutsun diye iCafe'deki simülatör PC fiyatıyla buradaki "Simülatör" tarifesini aynı yapın.

### iCafe'den açılmış PC'ye ürün satmak

Oturum iCafe'nin kendisinden açıldıysa (ör. üye kendi hesabıyla girdiyse) **Adisyonlar** > **+ Yeni adisyon** ile PC'yi seçip ürünleri orada tutun. Adisyonun hesabını ayrıca alın.

### Bilgisayarlar ekranı (iCafe paneline girmeden)

Üst menüdeki **Bilgisayarlar** ekranının iki sekmesi var. Bilgiler iCafe'den gelir ve 20 saniyede bir yenilenir.

**PC'ler sekmesi:** iCafe'deki bütün PC'ler listelenir. Her PC için şunlar görünür:
- durum (boş / kullanımda / kapalı / hizmet dışı)
- üye, oynanan ve kalan süre
- IP adresi
- bağlı olduğu kasa istasyonu

Birkaç PC'yi işaretleyip üstteki düğmelerle toplu olarak **yeniden başlatabilir, kapatabilir, uzaktan açabilir** ya da **girişlerini kilitleyebilirsiniz**.

Her PC satırındaki **Menü ▾** düğmesi, iCafe'deki sağ tık menüsünün karşılığıdır:

| iCafe menüsü | Bizdeki karşılığı |
|---|---|
| Power > Wake on lan / Shutdown / Reboot | **Güç:** Uzaktan aç, Kapat, Yeniden başlat (CCBoot üzerinden) |
| Session > Start prepaid session | **Ön ödemeli oturum:** Tutar ve nakit/kart seçilir |
| Session > Start postpaid session | **Sonradan ödemeli oturum:** İsteğe bağlı süre girilir; çıkışta iCafe hesaplar |
| Session > Start offer session | **Paket oturumu:** iCafe'deki paketler listelenir, seçip ödeme şekli girilir |
| Session > Start member session | **Üye oturumu:** Üye hesabı yazılır, süre üyenin bakiyesinden düşer |
| Session > Start free time session | **Ücretsiz süre:** Saat/dakika girilir |
| (oturum kapatma) | **Oturumu kapat (hesap):** iCafe'nin hesapladığı ücret nakit/kart olarak kaydedilir |
| Manage > Enter maintenance | **Bakıma al / Bakımdan çıkar** |
| Manage > Remote control | **Uzaktan bağlan** (aşağıya bakın) |
| Manage > Admin mode | **Admin modu** (aşağıdaki "İmaj güncelleme" bölümü) |
| Lock | **Girişi kilitle / Giriş kilidini aç** |
| Session history / Billing logs | **Oturum geçmişi ve fatura kayıtları** |
| (mesaj) | **Mesaj gönder:** Kullanımdaki PC'nin ekranına mesaj |

**Eklenmeyenler:** Power > Logoff, Manage > Edit, Create QR code, Delete, Task manager ve Checklist. Bunlar iCafeCloud'un yayınladığı API'de yok ya da yalnızca kurulumda gerekiyor (PC ekleme, silme, ad değiştirme). Bunlar için iCafe paneli kullanılmaya devam eder.

> **Simülatörlerde oturumu İstasyonlar ekranından açın.** Kasada bir istasyona bağlı PC'de Menü'den oturum açmaya çalışırsanız uyarı çıkar. İstasyonlar ekranından açılan oturumda ürünler ve süre tek hesapta toplanır. Menü'den açılan oturumun ücretini ise iCafe tutar ve kasada görünmez. Menü'deki oturum seçenekleri, kasaya bağlı olmayan PC'ler ve üye oturumları içindir.

**Uzaktan bağlan:** iCafe'deki "Remote control" gibi, bağlantı **tarayıcıda yeni bir sekmede** açılır. Hiçbir cihaza program kurmak gerekmez; kasadan da tabletten de çalışır.

PlayCafe önce iCafe paneline girip o PC için geçici bir bağlantı ister. Bu yol, kasa PC simülatörlerle aynı ağda olmasa da çalışır. Ayarlar > iCafeCloud'da **Bulut sunucu** ve **Panel girişi** (lisans adı, personel kullanıcı adı, parola) alanları dolu olmalı. Bunun için ayrı bir personel hesabı açın. Parola `data\panel.key` dosyasında bu Windows kullanıcısına bağlı şifreli saklanır; PlayCafe başka bir Windows kullanıcısıyla çalıştırılırsa parolayı yeniden girin. Bulut bağlantısı alınamazsa sebebi ekranda ve Kayıtlar'da görünür ve aşağıdaki yerel ağ bağlantısı denenir:
- PlayCafe, PC'deki **TightVNC Server**'a (port 5900) bağlanır ve görüntüyü tarayıcıya aktarır. PC'lerdeki TightVNC Server şifresizse doğrudan bağlanır; şifre varsa tarayıcı şifreyi sorar.
- Sekmenin üstündeki düğmeler: **Yalnızca izle** (fare/klavye gönderilmez), **Ekrana sığdır**, **Ctrl+Alt+Del**, **Yeniden bağlan**, **Tam ekran**.
- PlayCafe'nin kurulu olduğu bilgisayar PC'lere 5900 portundan ulaşabilmelidir (aynı yerel ağda olması yeterli).
- Tarayıcıdaki VNC istemcisi (açık kaynak noVNC) internetten yüklenir; bağlantının kendisi yerel ağda kalır.
- IP adresi olmayan cihazlarda (ör. PlayStation konsolları) düğme pasiftir.
- Bağlanamazsanız PC'nin **Menü ▾ > Bağlantı testi**'ne basın. Test, PC'ye ulaşılıp ulaşılmadığını ve VNC portunun açık olup olmadığını gösterir.
- İsterseniz Menü'deki **VNC programıyla aç (kasa PC'de)** seçeneği de duruyor. Bu seçenek PlayCafe'nin kurulu olduğu bilgisayarda TightVNC Viewer'ı açar (Ayarlar > iCafeCloud > Uzaktan bağlantı programı; boşsa kendiliğinden bulunur).

**Steam hesapları (lisans havuzu) sekmesi:** iCafe'deki **Games > License pool** listesinin aynısıdır.
- Kilitli hesaplar kırmızı görünür. Satırdaki **Kilidi aç** düğmesi o hesabın kilidini açar.
- PC'ler yeniden başladıktan sonra hesaplar kilitli kalırsa üstteki **Kilitli olanların hepsini aç** düğmesiyle hepsi tek seferde açılır.
- Kısa yol: İstasyonlar ekranında oturumu açık simülatör kartındaki **Steam hesap kilidini aç** düğmesi, yalnızca o PC'ye bağlı görünen hesapların kilidini açar. Diğer PC'lerdeki oyunculara dokunmaz. O PC'de kayıtlı hesap yoksa havuzda kaç kilitli hesap olduğunu söyler.
- Hesap durumu yanlış görünürse "iCafe'den gelen ham bilgiyi göster" kutusunu işaretleyip ekran görüntüsünü iletin; alan adları ona göre düzeltilir.

### İmaj güncelleme (admin modu / süper istemci)

PC'lere oyun güncellemesi, program ya da ayar değişikliği yapmak için kullanılır. Bir PC admin modunda açılır ve orada yapılan değişiklikler master imaja kaydedilir. Diğer PC'ler yeniden başlayınca aynı değişiklikleri alır. Bu, CCBoot'taki **süper istemci** özelliğidir.

Bilgisayarlar ekranının üstündeki **İmaj güncelleme** kutusundan adım adım yapılır:

1. Boştaki bir PC'yi seçip **Admin modunu aç**'a basın. Uyarıyı onaylayınca yazılım PC'yi yeniden başlatmayı önerir; PC admin modunda açılır.
2. Kutu turuncuya döner ve "… admin modunda" yazar. O PC'de değişiklikleri yapın: başına geçerek ya da **Uzaktan bağlan** ile.
3. İşiniz bitince **PC'yi kapat**'a basın.
4. PC kapandıktan sonra **Admin modunu kapat ve kaydet**'e basın. Değişiklikler imaja kaydedilir.
5. Yazılım, boştaki PC'lerin yeniden başlatılmasını önerir. Kullanımdaki PC'ler atlanır; müşteri kalkınca **Boştaki PC'leri yeniden başlat** düğmesiyle onları da yeniden başlatın.

Güvenlik için:
- Aynı anda yalnızca bir PC admin modunda olabilir. İkinci bir PC'yi açmaya çalışırsanız uyarı verilir.
- Admin modu açıkken PC'de müşteri oturmamalı. Müşterinin yaptığı her şey de imaja yazılır.
- Admin modunu PC açıkken kapatmayın. Önce PC'yi kapatın.

> **İlk seferde küçük bir değişiklikle deneyin.** Örneğin admin modundaki PC'nin masaüstüne bir klasör açın, kaydedin, başka bir PC'yi yeniden başlatıp klasörün orada olup olmadığına bakın. Bu komutlar iCafeCloud'un API belgesindeki süper istemci uçlarıyla yazıldı. Ancak belgede bu uçların tam olarak ne yaptığı ("Init" adımı) açıklanmıyor. Yazılım her adımdan sonra CCBoot'tan PC'nin durumunu okuyup doğruluyor; durum değişmezse kırmızı uyarı çıkar. O durumda işlemi iCafe panelinden tamamlayın ve bana haber verin.

> **Henüz olmayanlar:** iCafe'nin sağ tık menüsündeki, API belgesinde bulunmayan bazı işlemler eklenmedi. Gerekirse iCafe panelinden komutları öğrenilerek eklenebilir.

> Bu ekrandaki komutlar iCafeCloud'un API belgesine ve wiki'sine göre yazıldı. Test ortamında doğru istekleri gönderdikleri doğrulandı, ama gerçek iCafe hesabınızla henüz denenmedi. İlk gün boş bir PC'de deneyin.

## 4. Ürünler ve stok

- **Ürün ve Stok sekmesi:** Ürünler de stok da bu tek sekmeden yönetilir:
  - **+ Yeni ürün:** Ad, kategori, satış ve alış fiyatı, min. stok ve **açılış stoğu** tek pencerede girilir. Açılış stoğu, hareketlere "Açılış stoğu" olarak geçer.
  - **Düzenle:** Fiyat, kategori, min. stok, stok takibi ve satışta olup olmadığı değiştirilir. Ürün buradan silinir; geçmiş satışlar ve hareketler korunur. Satıştan kaldırmak için silmek yerine "Satışta" kutusunu kaldırabilirsiniz.
  - **iCafe'den ürünleri aktar:** iCafe'deki ürünleri çeker.
  - **+ Mal girişi:** Gelen ürün adedi ve birim alış fiyatı. Alış fiyatı boş bırakılırsa değişmez.
  - **Sayım:** Rafta saydığınız adedi girin. Fark (fire, kayıp) hareketlere geçer.
  - Altta tüm stok hareketleri (satış, giriş, sayım) listelenir.
- Ödeme onaylandığı anda satılan ürünler stoktan düşer.
- Stok minimum seviyeye inince ürün turuncu, biterse kırmızı görünür. Üst menüdeki **Ürün ve Stok** düğmesinde azalan ürün sayısı yazar.
- Ürün listesinde stok sıfır olsa da satış yapılabilir; stok eksiye düşer. Bu, sayımın unutulduğu durumlarda satışın aksamaması içindir.
- Günlük raporda **ürün maliyeti** ve **ürün kârı** (satış − alış) görünür.
- iCafe'deki stok da düşsün istiyorsanız Ayarlar'da "Satılan ürünleri iCafeCloud'a da sipariş olarak işle" kutusunu işaretleyin. Bunun için ürünlerin "iCafe ürün ID" alanı dolu olmalı.

## 5. PlayStation süre uyarısı

PlayStation'ın görüntüsünün üstüne yazı bindirmek ek donanım olmadan mümkün değil. Bu yüzden uyarı ayrı bir ekranda gösterilir:

1. Her PlayStation'ın yanına ucuz bir tablet, eski bir telefon ya da küçük bir ekran koyun ve kafenin Wi-Fi ağına bağlayın.
2. Tarayıcıda `http://<kasa-bilgisayarı-IP>:8080/ekran.html?ad=PS-1` adresini açın (`PS-1` yerine istasyonun adını yazın). Bu linkler Ayarlar > İstasyonlar tablosunda **Uyarı ekranı > Aç** olarak da var.
3. Ekrana bir kez dokunun. Bu dokunuş sesi açar ve tam ekrana geçer.
4. Cihazın ekranının kapanmamasını sağlayın:
   - Android'de Ayarlar > Ekran > Ekran zaman aşımı en uzun değere alınır.
   - Ya da "Geliştirici seçenekleri > Şarj olurken uyanık kal" açılır.

Ekranın gösterdikleri:

| Durum | Görünüm |
|---|---|
| Oynuyor | Kalan süre (yeşil) |
| Son 5 dakika | Turuncu ekran, "Sürenizin bitmesine X dakika kaldı", kısa sesli uyarı |
| Süre doldu | Kırmızı yanıp sönen ekran, "SÜRENİZ DOLDU", 30 saniyede bir sesli uyarı |
| Hesap alınıyor | "Hesabınız hazırlanıyor" |

Kasada da süre dolunca sesli uyarı çalar ve ekranın üstünde kırmızı alarm şeridi çıkar. Şeritte **+ Süre** ve **Hesap al** düğmeleri vardır.

### İsteğe bağlı: TV'nin kendisinde uyarı

- **Akıllı priz:** TV'nin fişi Shelly veya Tasmota akıllı prize takılırsa süre bitince TV kapanır, süre eklenince açılır. Ayarlar > İstasyonlar'da prizin tipini ve IP adresini girin. **PlayStation'ın fişini prize takmayın**, elektriği aniden kesilen konsolda veri bozulabilir.
- **TV'de uyarı ekranı:** TV'nin boş bir HDMI girişine küçük bir bilgisayar (ör. Raspberry Pi) takılırsa, süre bitince TV o girişe geçirilip uyarı ekranı gösterilebilir. Bu, HDMI-CEC ile yapılır ve "Özel URL" priz tipiyle bağlanır. Ek donanım ve kurulum gerektirir.

## 5a. Samsung TV ekranı (AlpStation TV uygulaması)

PlayStation TV'leri Samsung ise TV'yi prizden kesmeye gerek yoktur. TV'ye AlpStation uygulaması kurulur ve PlayCafe TV'yi ağ üzerinden yönetir:

- **Oturum açılınca:** TV kapalıysa açılır (Wake-on-LAN), seçilen HDMI girişine (PlayStation) geçer. Uygulama açıksa kendini kapatır.
- **Süre dolunca:** TV'de AlpStation ekranı açılır: "SÜRENİZ DOLDU" ve cihaza özel Level Up Club puan QR'ı. Süre eklenirse TV yeniden PlayStation'a döner.
- **Hesap alınınca:** Birkaç dakika "Teşekkürler, puanını almayı unutma" ve puan QR'ı, sonra bekleme ekranı.
- **Bekleme ekranı:** İstasyon adı, bilgi satırları (çağrı butonu, kulüp, Ayın Yıldızları), web sitesi, misafir Wi-Fi QR'ı (şifresiz bağlanma) ve Level Up Club QR'ı.

### TV ayarları (her TV'de bir kez)

1. Ayarlar > Genel > Harici Cihaz Yöneticisi > **Uzman Ayarları**: **IP Kumandası** ve **Mobil ile Güç Açma** açık.
2. Ayarlar > Genel > Ağ > Ağ Durumu'ndan TV'nin **IP adresini** not edin. Modemden bu TV'ye **sabit IP** verin (DHCP rezervasyonu); IP değişirse PlayCafe TV'ye ulaşamaz.
3. TV kablolu bağlıysa aynı ekrandan MAC adresini de not edin (kablosuzda PlayCafe kendisi öğrenir).

### PlayCafe ayarları

1. Ayarlar > **TV ekranı (Samsung)**: misafir Wi-Fi şifresini girin, web sitesini ve bilgi satırlarını düzenleyin, Kaydet. Kulüp gizli anahtarı ilk kayıtta üretilir; bu anahtar Level Up Club sitesine girilir (`tv-uygulamasi/KULUP-LINKI.md`).
2. Ayarlar > İstasyonlar: PlayStation satırında **Priz / TV** = "Samsung TV (IP kumandası)", **IP** = TV'nin IP'si, **HDMI** = PlayStation'ın takılı olduğu giriş. Kaydet.
3. Aynı satırda **Kapat**'a basın: TV'de "AlpStation PlayCafe bağlanmak istiyor" sorusu çıkar, kumandayla **İzin ver**. Bir kez yapılır. **Aç** düğmesi TV'yi HDMI girişine geri alır.
4. **TV** linki ekranın tarayıcıdaki önizlemesidir.

### Uygulamayı TV'ye kurma (her TV'de bir kez)

Uygulama Samsung mağazasında değildir; geliştirici moduyla kurulur. Kaynak: depodaki `tv-uygulamasi` klasörü.

1. Bilgisayara **Tizen Studio** kurun (developer.tizen.org). Package Manager > Extension SDK'dan **Samsung TV Extensions** ve **Samsung Certificate Extension**'ı kurun.
2. TV'de **Uygulamalar** ekranını açın, kumandayla **1 2 3 4 5** tuşlayın. Developer mode = **On**, Host PC IP = Tizen Studio'nun kurulu olduğu bilgisayarın IP'si. TV'yi kapatıp açın.
3. Tizen Studio > Tools > **Device Manager** > Remote Device Manager > **+** ile TV'nin IP'sini ekleyin, bağlanın.
4. Tools > **Certificate Manager** > **+** > **Samsung** > TV > yeni sertifika profili. Samsung hesabıyla giriş yapın; bağlı TV'nin DUID'i otomatik eklenir. (Sonra başka TV ekleyince sertifikaya o TV'nin DUID'ini de ekleyin.)
5. File > Import > Tizen > **Tizen Project** ile `tv-uygulamasi` klasörünü açın (ya da yeni bir "Basic Project" TV web projesi açıp bu klasördeki dosyaları içine kopyalayın). Projeye sağ tıklayıp **Run As > Tizen Web Application**.
6. Uygulama TV'de açılır. Kasa adresini (ör. `192.168.1.10:8080`) ve bu TV'nin istasyon adını PlayCafe'deki gibi yazın (ör. `PlayStation 01`), **Kaydet ve başlat**.
7. Kurulum ekranına sonra kumandadaki **kırmızı (A)** tuşuyla dönülür.

Uygulama ekranı kasadaki PlayCafe'den yükler; tasarım ve yazılar PlayCafe güncellenince TV'ye yeniden kurmadan değişir.

## 6. Ödeal POS

**Şu anki durum (Manuel mod):** Hesap alındığında tutar ekranda büyük gösterilir. Kasiyer tutarı Ödeal cihazından çeker, onay fişi çıkınca **Ödeme alındı** düğmesine basar. İsterse fiş numarasını da yazar. Bekleyen ödemeler üstte mavi şeritte durur, unutulmaz.

**Otomatik (tutarın cihaza kendiliğinden gitmesi) için Ödeal'den şunları isteyin:**

- Fiziki POS'a sepet gönderme (yazılım entegrasyonu) **teknik dokümanı**
- **Merchant key** ve **secret key** (önce test ortamı için, sonra canlı ortam için)
- Cihazın Ödeal'deki adı (Ödeal panelindeki **Cihazlarım** menüsünde görünür)
- Ödeme sonucunun nasıl bildirildiği (callback / durum sorgulama)

Ödeal ile görüşürken "kafe otomasyon yazılımımızdan sepeti fiziki POS cihazına göndermek istiyoruz" demeniz yeterli. Doküman ve anahtarlar gelince `src/PlayCafe.cs` içindeki `OdealClient.SendBasket` bölümü doldurulacak.

## 7. Ücret hesabı

- **Saatlik tarifede** ücret, oynanan süre × saatlik ücrettir. Oturum en az **minimum ücretlendirme** süresi kadar ücretlendirilir; süre **süre yuvarlama** değerine göre yukarı yuvarlanır.
- **Kademeli tarifede** ücret, toplam süreye karşılık gelen kademeden alınır (tolerans düşüldükten sonra). Minimum süre ve süre yuvarlama kademeli tarifede kullanılmaz; ilk kademe zaten en düşük ücrettir.
- Tarife oturum ortasında değişirse (ör. 2 kişiden 4 kişiye) ya da müşteri başka istasyona geçerse, her tarifenin toplam süreye göre ücreti, o tarifede geçen süre oranında alınır.
- Duraklatılan sürede ve süre dolup beklenen sürede ücret işlemez.
- Hesap alındığı anda saat durur. Ödeme iptal edilirse oturum duraklatılmış olarak açık kalır, **Devam** ile sürdürülür.

## 8. Yedekleme

Tüm veriler `data\db.json` dosyasındadır. Her kayıtta bir önceki hali `data\db.json.bak` olarak saklanır. Bu klasörü düzenli olarak bir USB belleğe veya buluta kopyalayın.

Şifre kasası `data\vault.dat` dosyasındadır (önceki hali `vault.dat.bak`). Dosya ana parolayla şifrelidir; yedeği ana parola olmadan açılamaz. Ana parola unutulursa kayıtlar kurtarılamaz.

## 8a. Otomatik güncelleme

PlayCafe yeni sürümleri GitHub'dan kendisi alır. Kasa bilgisayarında bir şey kopyalamanız gerekmez.

**Bir kez yapılacak ayar (kasa bilgisayarında):**
1. GitHub'da **Settings > Developer settings > Personal access tokens > Fine-grained tokens > Generate new token** açın.
2. Ad: `PlayCafe kasa`. Süre: en uzun seçenek. **Repository access:** *Only select repositories* > `PlayCafe`.
3. **Permissions > Repository permissions > Contents: Read-only** seçin (başka izin vermeyin) ve anahtarı oluşturun.
4. Kasa bilgisayarında PlayCafe'yi açın, üst çubuğun sağındaki **Sürüm ...** yazısına tıklayın, anahtarı yapıştırıp **Anahtarı kaydet**'e basın.

Anahtar Windows'un kendi şifrelemesiyle `data\github.key` dosyasında saklanır; ekranda ve `db.json`'da görünmez. Yalnızca kasa bilgisayarının kendisinden girilebilir.

**Nasıl çalışır:**
- PlayCafe 10 dakikada bir yeni sürüm var mı diye bakar. Varsa indirir, `data\db.json`'un tarihli bir kopyasını `data\yedek\` klasörüne alır (son 30 tanesi tutulur), birkaç saniyeliğine kapanıp yeni `PlayCafe.exe` ve `public` dosyalarını yerine koyar ve yeniden açılır.
- Açık olan kasa ekranlarında "Yeni sürüm yüklendi" uyarısı çıkar; **Şimdi yenile**'ye (ya da F5'e) basmak yeterli. PlayStation yanındaki süre ekranları kendiliğinden yenilenir.
- `data` klasörüne (satışlar, ayarlar, şifreler) güncelleme hiçbir şekilde dokunmaz.
- Yeni sürüm açılamazsa eski sürüm `onceki-surum` klasöründen geri yüklenir ve o sürüm bir daha kendiliğinden denenmez.
- Otomatik güncellemeyi geçici olarak durdurmak için `data` klasörüne `guncelleme-kapali.txt` adında boş bir dosya koyun.

**Yeni sürüm yayınlamak (geliştirici için):** `src/PlayCafe.cs` içindeki `AppVersion` ile `public/app.js` içindeki `APP_VER` birlikte artırılıp `main` dalına gönderilir. GitHub Actions ("Sürüm yayınla") programı derler ve `PlayCafe-guncelleme.zip` ile yeni bir sürüm yayınlar. Sürüm numarası değişmezse yeni sürüm çıkmaz.

## 9. Şifre kasası (Şifreler sekmesi)

Önemli platform ve hesap bilgilerini (iCafe paneli, Ödeal portalı, Steam hesapları vb.) saklamak içindir.

- İlk açılışta bir **ana parola** belirlenir (en az 8 karakter). Ana parola hiçbir yerde saklanmaz; güvenli bir yere not edin.
- Kayıtlar AES-256 ile şifrelenir. Anahtar ana paroladan üretilir (PBKDF2-SHA256, 210.000 tur), dosya HMAC ile korunur.
- Kasa yalnızca **kasa bilgisayarının kendisinden** açılır; ağdaki tablet ve telefonlar erişemez.
- 5 dakika işlem yapılmazsa, sayfa yenilenince ya da **Kilitle** ile kasa kilitlenir. 5 hatalı denemeden sonra bekleme süresi başlar.
- Şifreler listede gizlidir; **Göster** veya **⧉ (kopyala)** ile tek tek açılır. Kopyalanan şifre 30 saniye sonra panodan silinir.
- **Üret** düğmesi 16 karakterlik rastgele şifre oluşturur.

## 8a. Geç başlatılan cihaz ve fazla ödeme

- **Cihaz geç açıldıysa:** istasyon kartında **Diğer > Başlangıç saati** bölümünden "5/10/15/30 dk önce başlat" ya da müşterinin geldiği saati girip **Bu saate çek**. Ücret o saatten tarifeyle yeniden hesaplanır; süreli oturumda kalan süre de o kadar azalır. İşlem Kayıtlar'a yazılır.
- **Müşteri fazla verdiyse (üstü kalsın) ya da hesaba tutar eklenecekse:** **Hesap al** ekranında **Fazla ödeme / ek tutar** alanına girin (isteğe bağlı açıklama). Tutar toplama eklenir, ciroda "Ek tutar" olarak görünür.

## 9a. Yönetim (şifreli menü)

**Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar** üst menüde **🔒 Yönetim** düğmesinin altındadır.

- İlk tıklamada yönetim şifresi belirlenir (en az 4 karakter). Sonraki tıklamalarda şifre sorulur; doğru girilince bu ekranlar menüde açılır.
- **🔒 Kapat** ile kapatılır. 5 dakika fare/klavye kullanılmazsa ya da sayfa yenilenince kendiliğinden kapanır (son 60 saniye düğmede sayılır).
- Kilit sunucuda da uygulanır: şifre girilmeden bu ekranların verisi ağdaki başka bir cihazdan da okunamaz. 5 hatalı denemeden sonra bekleme süresi başlar.
- Şifre **Ayarlar > Yönetim şifresi**nden değiştirilir. Unutulursa kasa bilgisayarında `data\yonetim.key` dosyası silinir; sonraki tıklamada yeni şifre belirlenir.

## 9b. Kampanyalar (süre hediyesi)

**Yönetim > Kampanyalar** ekranında "2 saat oyna 30 dk bizden", "1 saat oyna 15 dk kazan" gibi süre kampanyaları tanımlanır.

- **+ Kampanya ekle:** oynanan süre ve bedava süre (dk) girilir; hazır düğmelerle tek tıkla doldurulabilir. İsteğe bağlı: ad, geçerli bölümler (ör. yalnızca Simülatör), günler (ör. hafta içi), saat aralığı (oturumun başladığı saat, ör. 10:00–16:00) ve tarih aralığı.
- **Her turda tekrar:** işaretliyse 4 saat oynayana 2 × 30 dk verilir; değilse oturum başına bir kez.
- **Otomatik uygulanır:** oturum başlatılırken o bölüme, güne ve saate uyan kampanya oturuma eklenir; kartta 🎁 ile görünür. Kasiyer Başlat penceresinde **Kampanyasız** seçerse uygulanmaz. Birden fazla kampanya uyarsa müşteriye en avantajlısı uygulanır.
- **Süresiz oturum:** her (oyna + bedava) turunun son kısmı bedavadır. 2 saat + 30 dk kampanyasında 2 sa 10 dk oynayan 2 saat, 2 sa 30 dk oynayan 2 saat, 2 sa 40 dk oynayan 2 sa 10 dk öder.
- **Süreli oturum:** seçilen süre ödenen süredir, bedava süre üstüne eklenir: 2 saat seçilince 2 sa 30 dk açılır, ücreti (ve peşin tutarı) 2 saat olur. **+ Süre** ile eklenen süre de ödenen süreye eklenir, bedava süre yeniden hesaplanır.
- Kampanya oturum başlarken kopyalanır: sonradan kampanyayı değiştirmek, durdurmak ya da silmek açık oturumları etkilemez.
- Hesap al ekranında kaç dakikanın bedava verildiği yazar. **Raporlar > Özet**te "Kampanya hediyesi" (toplam bedava süre), Kampanyalar ekranında her kampanyanın son 30 günde kaç hesapta uygulandığı görünür.

## 10. Gelir-Gider (kâr-zarar)

**Gelir-Gider** sekmesinde işletmenin tüm ödemeleri girilir ve ayın kâr-zarar durumu görülür.

- **+ Gider ekle:** gider türü (Kira, Elektrik, Personel maaşı, Mal alımı… ya da yazdığınız başka bir tür), tutar, ödeme tarihi, açıklama ve ödeme şekli girilir. Yanlış girilen gider **Giderler** sekmesinde düzeltilir ya da silinir.
- **Sabit giderler:** "Her ay tekrarlanan sabit gider" işaretlenen ödemeler (kira, internet, maaş) yeni ayda **Sabit giderleri bu aya ekle** düğmesiyle tek seferde eklenir; sonra tutar değiştiyse düzeltilir.
- **Kâr-Zarar sekmesi:** ayın cirosu, satılan ürünlerin maliyeti ve girilen giderler karşılaştırılır. Net kâr/zarar, cironun giderleri yüzde kaç karşıladığı, başa baş için gereken günlük ciro ve son 12 ayın ciro-gider grafiği gösterilir. Ay devam ediyorsa bugüne kadarki günlük ortalamayla ay sonu tahmini de çıkar (henüz girilmemiş faturalar tahmine dahil değildir).
- **Mal alımı:** ürün kartlarına maliyet girildiği için satılan ürünün maliyeti kârdan zaten düşülür. Bu yüzden "Mal alımı" türündeki ödemeler kâr hesabına ikinci kez yazılmaz; yalnızca **Nakit akışı** kutusunda (ciro − bu ay yapılan tüm ödemeler) görünür.
- Ciro iş gününe göre (gün başlangıç saati), giderler ödeme tarihine göre aya yazılır.
- Ciro = kasaya giren para. Parçaları her zaman ciroya eşit toplanır: **süre + ürün + ek tutar** (indirim bu kalemlere tutarlarıyla orantılı düşülür) **± peşin/iade farkı**. Peşin/iade farkı; hesabı henüz kapanmamış ya da iptal edilip kasada kalan peşinler (+), başka gün alınıp o gün kapanan hesaptan düşülen peşinler (−) ve iadelerdir (−). Dashboard ve Raporlar'da altta "Sağlama" satırı bu toplamı gösterir.
- **Dashboard > Genel bakış**ın en üstünde "Günlük hedef" kutusu: girilen giderlere göre o gün yapılması gereken ciro (başa baş), yapılan ciro ve fark **+ / −** olarak görünür. Birden fazla gün seçilirse toplamı ve gün gün tablosu da çıkar. O ay gider girilmemişse hedef hesaplanmaz.

## Dosyalar

| Dosya | Görev |
|---|---|
| `PlayCafe.exe` | Program. Sunucuyu (çalışmıyorsa) penceresiz başlatır ve kasa ekranını açar |
| `Otomatik-Baslatmayi-Kur.bat` | Açılışta başlamayı ve bekçi görevini kurar |
| `Durdur.bat` | Sunucuyu durdurur, bekçiyi 15 dakika duraklatır |
| `Otomatik-Baslatmayi-Kaldir.bat` | Otomatik başlatmayı ve bekçiyi kaldırır |
| `data/sunucu.log` | Sunucu mesajları |
| `src/PlayCafe.cs`, `src/Program.cs` | Kaynak kod (süre/ücret, stok, iCafeCloud, Ödeal, priz kontrolü) |
| `src/Vault.cs` | Şifre kasası (şifreleme ve kilit) |
| `src/Campaign.cs` | Süre kampanyaları (oyna X dk, Y dk bedava) |
| `data/vault.dat` | Şifre kasası kayıtları (şifreli, ilk kullanımda oluşur) |
| `src/Admin.cs` | Yönetim kilidi (Dashboard, Raporlar, Gelir-Gider, Ayarlar) |
| `data/yonetim.key` | Yönetim şifresinin özeti (şifrenin kendisi saklanmaz) |
| `src/derle.bat` | Kodda değişiklik yapılırsa `PlayCafe.exe`'yi yeniden derler; normal kullanımda gerekmez |
| `public/index.html`, `app.js`, `style.css` | Kasa ekranı |
| `public/ekran.html` | PlayStation yanındaki süre uyarı ekranı |
| `data/db.json` | Veriler (otomatik oluşur) |
| `src/Updater.cs`, `public/guncelleme.js` | Otomatik güncelleme |
| `data/github.key` | Güncelleme anahtarı (Windows şifrelemesiyle, yalnızca bu bilgisayarda açılır) |
| `data/yedek/` | Her güncellemeden önce alınan `db.json` yedekleri |
| `onceki-surum/` | Son güncellemeden önceki program dosyaları (geri alma için) |
