# Level Up Club ziyaret linki (puan QR'ı)

Bu belge, Level Up Club sitesini yapan kişi ya da yapay zekâ için yazıldı. PlayCafe yalnızca QR'ı üretir; puanı, rozetleri ve profilleri site tutar.

## Link biçimi

```
<Kulüp adresi>/ziyaret?cihaz=PlayStation%2001&oturum=mxv2w4kq&zaman=1797724800&imza=67d3...4507
```

- **Kulüp adresi:** PlayCafe > Ayarlar > TV ekranı > "Level Up Club adresi" (varsayılan `https://alpstation.tr/club`).
- **cihaz:** İstasyon adı, PlayCafe'de nasıl yazıldıysa (ör. `PlayStation 01`). URL kodlu gelir.
- **oturum:** Oyun oturumunun kısa kodu (oturumun başlangıç anının base36 hali). Aynı oturumdan gelen iki okutma aynı koda sahiptir.
- **zaman:** Linkin üretildiği an, Unix saniye. Dakikanın başına yuvarlanır (QR dakikada bir değişir).
- **imza:** `HMAC-SHA256(gizli_anahtar, cihaz + "|" + oturum + "|" + zaman)`, küçük harf hex (64 karakter). `cihaz` burada URL kodsuz haliyle kullanılır (`PlayStation 01`).

Gizli anahtar PlayCafe > Ayarlar > TV ekranı > "Kulüp gizli anahtarı" alanındadır. Aynı değer sitenin gizli ayarlarına (ör. Cloudflare Worker secret) girilir. Anahtar kimseyle paylaşılmaz, koda yazılmaz.

## Site ne kontrol etmeli

1. `imza` doğru mu? (sabit zamanlı karşılaştırma)
2. `zaman` en fazla 5 dakika önce mi? (ileri tarihli ise de reddet, 1 dk tolerans yeter)
3. Bu oyuncu bugün zaten ziyaret puanı aldı mı? (iş günü 06:00'da başlar, Türkiye saati)
4. Aynı `cihaz` + `oturum` için en fazla kaç oyuncu puan alabilir? (ör. 4 kişilik PS oturumunda 4 arkadaş okutabilir; sınırı site belirler)

Geçerliyse oyuncunun giriş yapmasını (takma ad + PIN) ya da profil oluşturmasını ister, sonra ziyareti kaydeder. `cihaz` adından rozet de verilebilir (ör. adı "PlayStation" ile başlıyorsa Konsolcu).

## Cloudflare Worker örneği (doğrulama)

```js
async function verify(url, secret) {
  const p = url.searchParams;
  const cihaz = p.get('cihaz'), oturum = p.get('oturum'), zaman = Number(p.get('zaman')), imza = p.get('imza') || '';
  if (!cihaz || !oturum || !zaman) return false;
  const now = Math.floor(Date.now() / 1000);
  if (now - zaman > 300 || zaman - now > 60) return false;
  const key = await crypto.subtle.importKey('raw', new TextEncoder().encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  const sig = await crypto.subtle.sign('HMAC', key, new TextEncoder().encode(`${cihaz}|${oturum}|${zaman}`));
  const hex = [...new Uint8Array(sig)].map((b) => b.toString(16).padStart(2, '0')).join('');
  if (hex.length !== imza.length) return false;
  let diff = 0;
  for (let i = 0; i < hex.length; i++) diff |= hex.charCodeAt(i) ^ imza.charCodeAt(i);
  return diff === 0;
}
```

## Ne zaman QR çıkar

- Süre dolunca ("SÜRENİZ DOLDU" ekranı), o oturumun kodu ile.
- Hesap alındıktan sonra birkaç dakika (Ayarlar'daki süre), biten oturumun kodu ile.
- Ücretsiz (personel/test) oturumlarda QR çıkmaz.

Bekleme ekranındaki ikinci QR imzasızdır; yalnızca kulüp adresini açar (profil oluşturma, rozetlere bakma). Bu link puan vermemelidir.
