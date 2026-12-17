// Otomatik güncelleme penceresi. Üst çubuktaki "Sürüm ..." yazısına tıklayınca açılır.
// Anahtar yalnızca kasa bilgisayarının kendisinden girilebilir (sunucu başka cihazdan gelen isteği reddeder).
(function () {
  const ver = document.getElementById('appVer');
  if (!ver) return;
  ver.style.cursor = 'pointer';
  ver.title = 'Otomatik güncelleme';

  async function call(route, body) {
    const res = await fetch('/api/guncelleme/' + route, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body || {}),
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok) throw new Error(data.error || 'Sunucu hatası');
    return data;
  }

  function esc(s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  let overlay = null;
  let message = '';

  function close() { if (overlay) { overlay.remove(); overlay = null; } }

  function render(d) {
    if (!overlay) return;
    const row = (k, v) => `<tr><td style="padding:4px 12px 4px 0;opacity:.7">${k}</td><td>${v}</td></tr>`;
    overlay.firstChild.innerHTML = `
      <div class="modal-head"><h2>Otomatik güncelleme</h2><button class="close" data-x>Kapat</button></div>
      <table style="margin-bottom:12px">
        ${row('Çalışan sürüm', esc(d.ver))}
        ${row('GitHub\'daki son sürüm', esc(d.latest || '-'))}
        ${row('Durum', esc(d.state) + (d.busy ? ' …' : ''))}
        ${row('Son kontrol', esc(d.lastCheck || '-'))}
        ${d.error ? row('Hata', `<span style="color:var(--red)">${esc(d.error)}</span>`) : ''}
      </table>
      <p style="opacity:.8;margin:0 0 12px">PlayCafe ${esc(d.intervalMinutes)} dakikada bir yeni sürüm var mı diye bakar. Varsa kendini birkaç saniyeliğine kapatıp
        yeni sürümü kurar; sonra sayfayı yenilemeniz yeterli. Veriler (data klasörü) hiç değişmez, her güncellemeden önce data\\yedek altına yedeklenir.</p>
      <p style="margin:0 0 6px"><b>GitHub erişim anahtarı:</b> ${d.hasKey ? 'kayıtlı ✓' : '<span style="color:var(--orange)">girilmedi</span>'}</p>
      <div style="display:flex;gap:8px;flex-wrap:wrap;margin-bottom:12px">
        <input type="password" data-token placeholder="github_pat_..." autocomplete="off" style="flex:1;min-width:240px">
        <button class="primary" data-save>${d.hasKey ? 'Anahtarı değiştir' : 'Anahtarı kaydet'}</button>
        ${d.hasKey ? '<button class="danger" data-del>Anahtarı sil</button>' : ''}
      </div>
      <div style="display:flex;gap:8px;align-items:center">
        <button data-check ${d.busy ? 'disabled' : ''}>Şimdi kontrol et</button>
        <span>${esc(message)}</span>
      </div>`;
    const box = overlay.firstChild;
    box.querySelector('[data-x]').onclick = close;
    box.querySelector('[data-save]').onclick = () => run('anahtar', { token: box.querySelector('[data-token]').value }, 'Anahtar kaydedildi, kontrol ediliyor.');
    const del = box.querySelector('[data-del]');
    if (del) del.onclick = () => { if (confirm('Güncelleme anahtarı silinsin mi? Otomatik güncelleme durur.')) run('anahtar-sil', {}, 'Anahtar silindi.'); };
    box.querySelector('[data-check]').onclick = () => run('kontrol', {}, '');
  }

  async function run(route, body, okText) {
    message = 'Bekleyin…';
    try {
      const d = await call(route, body);
      message = okText;
      render(d);
    } catch (e) {
      message = e.message;
      load();
    }
  }

  async function load() {
    try { render(await call('durum')); }
    catch (e) {
      if (overlay) overlay.firstChild.innerHTML = `<div class="modal-head"><h2>Otomatik güncelleme</h2><button class="close" data-x>Kapat</button></div><p>${esc(e.message)}</p>`;
      const x = overlay && overlay.querySelector('[data-x]');
      if (x) x.onclick = close;
    }
  }

  ver.addEventListener('click', () => {
    close();
    message = '';
    overlay = document.createElement('div');
    overlay.className = 'modal';
    overlay.innerHTML = '<div class="modal-box"><p>Yükleniyor…</p></div>';
    overlay.addEventListener('click', (e) => { if (e.target === overlay) close(); });
    document.body.append(overlay);
    load();
  });
})();
