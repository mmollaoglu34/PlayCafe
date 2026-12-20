// Ekran (public) sürümü; sunucunun bildirdiği sürümle karşılaştırılır.
const APP_VER = '2026.12.20-2';
'use strict';

// ---------- Yardımcılar ----------

const $ = (sel, root = document) => root.querySelector(sel);
const money = new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' });
const fmt = (n) => money.format(Number(n) || 0);
// Kartlarda yer kazanmak için: tam sayı tutarda kuruş yazılmaz (₺200).
const money0 = new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY', maximumFractionDigits: 0 });
const fmtShort = (n) => { n = Number(n) || 0; return Number.isInteger(n) ? money0.format(n) : fmt(n); };
// Ödeme şekli seçenekleri; karışıkta nakit tutarı girilir, kalanı kartla alınır.
const METHOD_OPTIONS = [{ value: 'card', label: 'Kredi kartı' }, { value: 'cash', label: 'Nakit' }, { value: 'mixed', label: 'Nakit + Kart' }];
const methodText = (s) => s.Method === 'mixed' ? `Nakit ${fmtShort(s.CashAmount)} + Kart ${fmtShort(s.Total - s.CashAmount)}` : s.Method === 'card' ? 'Kart' : 'Nakit';
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

function dur(ms) {
  const neg = ms < 0;
  let t = Math.floor(Math.abs(ms) / 1000);
  const h = Math.floor(t / 3600); t %= 3600;
  const m = Math.floor(t / 60); const s = t % 60;
  const pad = (x) => String(x).padStart(2, '0');
  return (neg ? '-' : '') + (h ? `${h}:${pad(m)}:${pad(s)}` : `${pad(m)}:${pad(s)}`);
}

function timeOf(ms) {
  return new Date(ms).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' });
}

// Yönetim kilidi durumu (ayrıntı: "Yönetim kilidi" bölümü).
const ADMIN_VIEWS = ['dash', 'report', 'finance', 'campaigns', 'settings'];
const admin = { token: null, exists: true, idleMs: 5 * 60000, lastActivity: Date.now(), lastPing: 0 };

async function api(route, body) {
  const opts = body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) };
  // Şifre kasası anahtarı yalnızca bellekte tutulur (sayfa yenilenince kasa yeniden kilitlenir).
  if (route.startsWith('vault/') && vaultState.token) opts.headers['X-Vault-Token'] = vaultState.token;
  // Yönetim anahtarı da yalnızca bellekte: sayfa yenilenince yönetim kapanır.
  if (admin.token) { opts.headers = opts.headers || {}; opts.headers['X-Admin-Token'] = admin.token; }
  const res = await fetch('/api/' + route, opts);
  const data = await res.json().catch(() => ({}));
  if (res.status === 401 && data.adminLocked) lockAdmin(admin.token ? 'Yönetim süresi doldu, yeniden şifre girin.' : '');
  if (!res.ok) throw new Error(data.error || 'Sunucu hatası');
  return data;
}

async function act(route, body, okMessage) {
  try {
    const result = await api(route, body);
    if (okMessage) toast(okMessage);
    await refresh();
    return result;
  } catch (e) {
    toast(e.message, true);
    throw e;
  }
}

let toastTimer;
function toast(text, isError) {
  const el = $('#toast');
  el.textContent = text;
  el.className = 'toast' + (isError ? ' error' : '');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.classList.add('hidden'), isError ? 6000 : 2500);
}

function beep() {
  try {
    const ctx = new (window.AudioContext || window.webkitAudioContext)();
    [0, 0.35, 0.7].forEach((t) => {
      const o = ctx.createOscillator(); const g = ctx.createGain();
      o.frequency.value = 880; o.connect(g); g.connect(ctx.destination);
      g.gain.setValueAtTime(0.2, ctx.currentTime + t);
      o.start(ctx.currentTime + t); o.stop(ctx.currentTime + t + 0.2);
    });
  } catch (e) { /* ses çalınamazsa sessiz geç */ }
}

// ---------- Durum ----------

let state = null;
let view = 'stations';
let modal = null; // { render: () => html, bind: (box) => void, wide }
const quickCart = {};
// Hızlı satıştaki ek tutar satırları: { id, name, price }.
const quickExtras = [];
const knownExpired = new Set();

// Üst çubuktaki logo ve sekme simgesi. Logo yoksa varsayılan ▶ işareti görünür.
let shownLogo = null;
function applyLogo(version) {
  if (version === shownLogo) return;
  shownLogo = version;
  const url = version ? `/logo?v=${encodeURIComponent(version)}` : '';
  $('#logoImg').hidden = !version;
  if (version) $('#logoImg').src = url;
  $('#logoMark').hidden = !!version;
  $('#favicon').href = url || '/favicon.png';
}

async function refresh() {
  try {
    state = await api('state');
  } catch (e) {
    $('#pending').innerHTML = '<span class="muted">Sunucuya bağlanılamıyor…</span>';
    return;
  }
  $('#cafeName').textContent = state.cafeName;
  document.title = state.cafeName;
  applyLogo(state.logo);
  $('#tabCount').textContent = state.tabs.length || '';
  $('#lowCount').textContent = state.products.filter((p) => p.TrackStock && p.Stock <= p.MinStock).length || '';
  checkAlarms();
  checkVersion();
  renderPending();
  if (view === 'stations' || view === 'tabs' || view === 'quick') renderView();
  vrDockTick();
  if (modal && modal.live) renderModal();
  const ob = view === 'dash' && $('#view .open-bills');
  if (ob) {
    // Bir hesap kapandıysa ciro da değişti: dashboard yeniden yüklenir; yoksa yalnızca kutu güncellenir.
    const o = openBills();
    if (ob.dataset.sig !== `${o.sessions}|${o.tabs}|${o.pays}`) loadDash();
    else ob.outerHTML = openBillsTile(Number(ob.dataset.revenue) || 0);
  }
}

const knownWarned = new Set();

function checkAlarms() {
  const expiredList = [];
  for (const st of state.stations) {
    const s = st.session;
    const expired = s && s.expired && !s.closing;
    if (expired) expiredList.push(st);
    if (expired && !knownExpired.has(st.id)) { knownExpired.add(st.id); beep(); toast(`${st.name}: süre doldu`, true); }
    if (!expired) knownExpired.delete(st.id);

    const warn = s && s.running && s.mode === 'fixed' && s.remainingMs <= state.warnMinutes * 60000;
    if (warn && !knownWarned.has(st.id)) { knownWarned.add(st.id); toast(`${st.name}: son ${state.warnMinutes} dakika`); }
    if (!warn && !(s && s.expired)) knownWarned.delete(st.id);
  }
  // Süresi dolan istasyonlar ilgilenilene kadar üstte kırmızı şeritte kalır.
  $('#alarm').innerHTML = expiredList.map((st) =>
    `<span>⏰ ${esc(st.name)} süresi doldu</span><button data-alarm-add="${st.id}">+ Süre</button><button data-alarm-switch="${st.id}">İstasyon değiştir</button><button data-alarm-pay="${st.id}">Hesap al</button>`).join('<span class="spacer"></span>');
}

$('#alarm').addEventListener('click', (e) => {
  const add = e.target.closest('[data-alarm-add]');
  const sw = e.target.closest('[data-alarm-switch]');
  const pay = e.target.closest('[data-alarm-pay]');
  if (add) openAddTime(add.dataset.alarmAdd);
  if (sw) openSwitch(sw.dataset.alarmSwitch);
  if (pay) openCheckout({ target: 'station', id: pay.dataset.alarmPay });
});

function renderPending() {
  $('#pending').innerHTML = state.payments.map((p) =>
    `<button data-pay="${p.Id}">Ödeme bekliyor: ${esc(p.Sale.Label)} · ${fmt(p.Sale.Total)}</button>`).join('');
}

$('#pending').addEventListener('click', (e) => {
  const b = e.target.closest('[data-pay]');
  if (b) openPayment(b.dataset.pay);
});

// ---------- Yönetim kilidi ----------
// Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar "Yönetim" düğmesinin altındadır ve şifreyle açılır.
// "Kapat" ile ya da 5 dakika fare/klavye kullanılmazsa kendiliğinden kapanır (sunucu da aynı sürede anahtarı geçersiz sayar).

function renderAdminNav() {
  const open = !!admin.token;
  $('#adminGroup').hidden = !open;
  $('#adminBtn').hidden = open;
}

function lockAdmin(message) {
  const had = !!admin.token;
  if (had) fetch('/api/admin/lock', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Admin-Token': admin.token }, body: '{}' }).catch(() => {});
  admin.token = null;
  renderAdminNav();
  if (ADMIN_VIEWS.includes(view)) {
    if (modal) closeModal();
    view = 'stations';
    document.querySelectorAll('#nav button[data-view]').forEach((x) => x.classList.toggle('active', x.dataset.view === 'stations'));
    renderView();
  }
  if (had && message) toast(message);
}

async function adminCall(route, body = {}) {
  const res = await fetch('/api/admin/' + route, {
    method: 'POST', headers: Object.assign({ 'Content-Type': 'application/json' }, admin.token ? { 'X-Admin-Token': admin.token } : {}), body: JSON.stringify(body),
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error || 'Sunucu hatası');
  return data;
}

function openAdminUnlock(goTo) {
  adminCall('status').then((st) => {
    admin.exists = st.exists;
    admin.idleMs = (st.idleMinutes || 5) * 60000;
    if (st.unlocked) { renderAdminNav(); if (goTo) showView(goTo); return; }
    const setup = !st.exists;
    openModal({
      title: setup ? 'Yönetim şifresi belirle' : '🔒 Yönetim',
      render: () => `
        <form id="adminForm" autocomplete="off">
          ${setup ? `<p class="muted">Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar bu şifreyle açılacak. En az 4 karakter.</p>`
            : `<p class="muted">Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar için şifreyi girin. ${st.idleMinutes || 5} dakika işlem yapılmazsa kendiliğinden kapanır.</p>`}
          <div class="field"><span>Şifre</span><input type="password" name="ap1" autocomplete="${setup ? 'new-password' : 'current-password'}"></div>
          ${setup ? '<div class="field"><span>Şifre (tekrar)</span><input type="password" name="ap2" autocomplete="new-password"></div>' : ''}
          <div class="footer"><button type="button" data-close>Vazgeç</button><button class="primary" type="submit">${setup ? 'Şifreyi kaydet ve aç' : 'Aç'}</button></div>
        </form>`,
      bind: (box) => {
        const f = box.querySelector('#adminForm');
        setTimeout(() => f.ap1.focus(), 0);
        f.onsubmit = async (e) => {
          e.preventDefault();
          if (setup && f.ap1.value !== f.ap2.value) { toast('Şifreler aynı değil', true); return; }
          try {
            const r = await adminCall(setup ? 'setup' : 'unlock', { password: f.ap1.value });
            admin.token = r.token;
            admin.lastActivity = admin.lastPing = Date.now();
            closeModal();
            renderAdminNav();
            showView(goTo || 'dash');
          } catch (err) { toast(err.message, true); f.ap1.select(); }
        };
      },
    });
  }).catch((e) => toast(e.message, true));
}

function openAdminChange() {
  openModal({
    title: 'Yönetim şifresini değiştir',
    render: () => `
      <form id="ac" autocomplete="off">
        <div class="field"><span>Mevcut şifre</span><input type="password" name="old" autocomplete="current-password"></div>
        <div class="field"><span>Yeni şifre (en az 4 karakter)</span><input type="password" name="p1" autocomplete="new-password"></div>
        <div class="field"><span>Yeni şifre (tekrar)</span><input type="password" name="p2" autocomplete="new-password"></div>
        <div class="footer"><button type="button" data-close>Vazgeç</button><button class="primary" type="submit">Değiştir</button></div>
      </form>`,
    bind: (box) => {
      const f = box.querySelector('#ac');
      f.onsubmit = async (e) => {
        e.preventDefault();
        if (f.p1.value !== f.p2.value) { toast('Yeni şifreler aynı değil', true); return; }
        try { const r = await adminCall('change', { old: f.old.value, new: f.p1.value }); admin.token = r.token; closeModal(); toast('Yönetim şifresi değiştirildi'); }
        catch (err) { toast(err.message, true); }
      };
    },
  });
}

$('#adminBtn').addEventListener('click', () => openAdminUnlock());
$('#adminLockBtn').addEventListener('click', () => lockAdmin('Yönetim kapatıldı'));

// Fare, klavye veya dokunma: yönetim açık kalır; sunucuya en çok dakikada bir "hâlâ buradayım" denir.
['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart'].forEach((ev) => document.addEventListener(ev, () => {
  admin.lastActivity = Date.now();
  if (admin.token && Date.now() - admin.lastPing > 60000) {
    admin.lastPing = Date.now();
    adminCall('status').then((st) => { if (!st.unlocked) lockAdmin('Yönetim süresi doldu, yeniden şifre girin.'); }).catch(() => {});
  }
}, { passive: true, capture: true }));

setInterval(() => {
  if (!admin.token) return;
  const left = admin.idleMs - (Date.now() - admin.lastActivity);
  if (left <= 0) { lockAdmin(`Yönetim ${Math.round(admin.idleMs / 60000)} dakika işlem yapılmadığı için kapandı.`); return; }
  const sec = Math.ceil(left / 1000);
  $('#adminLeft').textContent = sec <= 60 ? `${sec} sn` : '';
}, 1000);

function showView(v) {
  if (view === 'vault' && v !== 'vault') vaultState.shown = {};
  view = v;
  document.querySelectorAll('#nav button[data-view]').forEach((x) => x.classList.toggle('active', x.dataset.view === v));
  renderView();
}

$('#nav').addEventListener('click', (e) => {
  const b = e.target.closest('button[data-view]');
  if (!b) return;
  if (ADMIN_VIEWS.includes(b.dataset.view) && !admin.token) { openAdminUnlock(b.dataset.view); return; }
  // Şifreler ekranından çıkınca açıkta gösterilen şifreler gizlenir.
  showView(b.dataset.view);
});

function renderView() {
  // Kendi verisini yükleyen ekranlar, kasa durumu henüz gelmemiş olsa da açılabilir.
  if (!state && !['report', 'dash', 'finance', 'stock', 'pcs', 'settings', 'vault'].includes(view)) return;
  const el = $('#view');
  if (view === 'vault') { loadVault(); return; }
  if (view === 'stations') el.innerHTML = stationsView();
  else if (view === 'tabs') el.innerHTML = tabsView();
  else if (view === 'quick') {
    // Ekran her saniye yenilenir: arama ve ek tutar kutularındaki yazı, imleç ve odak korunur.
    const keep = ['#quickSearch', '[name=extraName]', '[name=extraPrice]'];
    const vals = keep.map((sel) => { const i = el.querySelector(sel); return i ? i.value : null; });
    const a = document.activeElement;
    const focused = keep.find((sel) => a && a.matches && a.matches(sel) && el.contains(a));
    let pos = null;
    try { pos = focused ? a.selectionStart : null; } catch (e) { pos = null; }
    el.innerHTML = quickView();
    keep.forEach((sel, k) => { const i = el.querySelector(sel); if (i && vals[k] != null && sel !== '#quickSearch') i.value = vals[k]; });
    if (focused) { const i = el.querySelector(focused); if (i) { i.focus(); try { if (pos != null) i.setSelectionRange(pos, pos); } catch (e) { /* sayı kutusu */ } } }
  }
  else if (view === 'report') loadReport();
  else if (view === 'dash') loadDash();
  else if (view === 'finance') loadFinance();
  else if (view === 'campaigns') loadCampaigns();
  else if (view === 'stock') loadStock();
  else if (view === 'pcs') loadPcs();
  else if (view === 'settings') loadSettings();
}

// ---------- İstasyonlar ----------

function stationClass(s) {
  if (!s) return ['idle', 'Boş'];
  if (s.closing) return ['closing', 'Ödeme bekleniyor'];
  if (s.expired) return ['expired', 'Süre doldu'];
  if (!s.running) return ['paused', 'Duraklatıldı'];
  if (s.mode === 'fixed' && s.remainingMs < state.warnMinutes * 60000) return ['warn', 'Bitiyor'];
  return ['running', 'Oynuyor'];
}

function deviceLine(st) {
  if (!st.deviceStatus) return '';
  return `<div class="device ${st.deviceStatus.startsWith('iCafe hatası') ? 'error' : ''}">${esc(st.deviceStatus)}</div>`;
}

function stationCard(st, typeLabel) {
  const s = st.session;
  const [cls, label] = stationClass(s);
  const badge = (typeLabel ? `<span class="badge type-badge">${esc(typeLabel)}</span>` : '') + (st.icafePc ? '<span class="badge">iCafe</span>' : '');
  if (!s) {
    // iCafe'de çevrimiçi görünmeyen PC kapalıdır: kart kırmızı, açık PC'lerle karışmasın.
    const off = st.pcOnline === false && SIM_RE.test(categoryOf(typeOfStation(st)) + ' ' + ((typeOfStation(st) || {}).Name || ''));
    return `<div class="card idle ${off ? 'off' : ''}">
      <div class="card-head"><span class="card-name">${esc(st.name)}</span>${badge}<span class="status">${off ? 'Kapalı' : label}</span></div>
      <div class="idle-line ${(st.deviceStatus || '').startsWith('iCafe hatası') ? 'error' : ''}" title="${esc(st.deviceStatus || '')}">${esc(st.deviceStatus || (st.hasPlug ? 'Ekran prize bağlı' : ''))}</div>
      ${vrLine(st)}
      <button class="${off ? 'danger' : 'green'} start-btn" data-act="start" data-id="${st.id}" ${off ? 'title="PC kapalı"' : ''}>${off ? 'Başlat · PC kapalı' : 'Başlat'}</button>
    </div>`;
  }
  const timer = s.mode === 'fixed'
    ? `${dur(Math.max(0, s.remainingMs))}<small>kalan · ${dur(s.elapsedMs)} oynandı · ${timeOf(s.startedAt)}'de başladı</small>`
    : `${dur(s.elapsedMs)}<small>süresiz · ${timeOf(s.startedAt)}'de başladı</small>`;
  const lines = s.items.map((i) => `${i.Qty}× ${esc(i.Name)}`).join(', ');
  const busy = s.closing;
  if (s.free) {
    // Ücretsiz (hazırlık/test) oturum: ücret yok, Hesap al yerine Bitir.
    return `<div class="card free">
    <div class="card-head"><span class="card-name">${esc(st.name)}</span>${badge}<span class="status">Ücretsiz</span></div>
    <div class="timer">${dur(s.elapsedMs)}<small>hazırlık / test</small></div>
    ${deviceLine(st)}${vrLine(st)}
    <div class="muted">${s.note ? esc(s.note) + ' · ' : ''}${timeOf(s.startedAt)}'de başladı</div>
    ${lines ? `<div class="lines">${lines} <span class="muted">(personel tüketimi olarak düşer)</span></div>` : ''}
    <div class="actions">
      <button data-act="items" data-id="${st.id}">Ürün</button>
      ${s.running
        ? `<button data-act="pause" data-id="${st.id}">Duraklat</button>`
        : `<button data-act="resume" data-id="${st.id}">Devam</button>`}
      <button data-act="more" data-id="${st.id}">Diğer</button>
    </div>
    <div class="actions sub"><button data-act="switch" data-id="${st.id}">⇄ Hesap taşı</button><button data-act="to-paid" data-id="${st.id}" title="Yanlışlıkla ücretsiz açıldıysa">₺ Ücretli yap</button></div>
    <button class="big free-end" data-act="free-end" data-id="${st.id}">Bitir (ücretsiz)</button>
  </div>`;
  }
  return `<div class="card ${cls}">
    <div class="card-head"><span class="card-name">${esc(st.name)}</span>${badge}<span class="status">${label}</span></div>
    ${deviceLine(st)}${vrLine(st)}
    <div class="split">
      <div class="split-left">
        <div class="timer">${s.mode === 'fixed' ? dur(Math.max(0, s.remainingMs)) : dur(s.elapsedMs)}</div>
        ${s.mode === 'fixed'
          ? `<div class="sub-line">kalan süre</div><div class="sub-line">${dur(s.elapsedMs)} oynandı</div>`
          : '<div class="sub-line">süresiz</div>'}
        <div class="sub-line" title="${esc(rateLabel({ Name: s.rateName, Hourly: s.hourly, Steps: s.steps }))}">${esc(s.rateName)} · ${timeOf(s.startedAt)}</div>
        ${campaignLine(s)}
        ${s.path.length > 1 ? `<div class="path" title="Hesap birlikte">${s.path.map((p, i) => `<div>${i ? '→' : '⇄'} ${esc(p)}</div>`).join('')}</div>` : ''}
        ${(s.carried || []).length ? `<div class="path" title="Bu hesaba eklenen istasyonlar">${s.carried.map((c) => `<div title="${esc(c.label)} · ${c.minutes} dk · ${fmt(c.timeCost)}">+ ${esc(c.label)} · ${fmtShort(c.timeCost)}</div>`).join('')}</div>` : ''}
      </div>
      <div class="money">
        <span>Süre</span><b>${fmtShort(s.timeCost)}</b>
        <span>Ürün</span><b>${fmtShort(s.itemsTotal)}</b>
        ${s.prepaid ? `<span>Peşin</span><b>−${fmtShort(s.prepaid)}</b>` : ''}
        <span class="total">${s.prepaid ? 'Kalan' : 'Toplam'}</span><b class="total">${fmtShort(s.prepaid ? s.due : s.total)}</b>
      </div>
    </div>
    ${lines ? `<div class="lines">${lines}</div>` : ''}
    ${s.expired && !busy ? `
    <div class="actions quick-time">
      <button class="green" data-act="quick-time" data-min="15" data-id="${st.id}">+15 dk</button>
      <button class="green" data-act="quick-time" data-min="30" data-id="${st.id}">+30 dk</button>
      <button class="green" data-act="quick-time" data-min="60" data-id="${st.id}">+1 saat</button>
      <button data-act="addtime" data-id="${st.id}">Başka…</button>
    </div>` : ''}
    <div class="actions">
      <button data-act="items" data-id="${st.id}" ${busy ? 'disabled' : ''}>Ürün</button>
      ${s.running
        ? `<button data-act="pause" data-id="${st.id}" ${busy ? 'disabled' : ''}>Duraklat</button>`
        : `<button data-act="resume" data-id="${st.id}" ${busy || s.expired ? 'disabled' : ''}>Devam</button>`}
      <button data-act="addtime" data-id="${st.id}" ${busy ? 'disabled' : ''}>+ Süre</button>
      <button data-act="more" data-id="${st.id}" ${busy ? 'disabled' : ''}>Diğer</button>
    </div>
    <div class="actions sub">
      <button data-act="switch" data-id="${st.id}" ${busy ? 'disabled' : ''} title="Hesap kapatmadan başka istasyona geç">⇄ Hesap taşı</button>
      ${s.mode === 'fixed' && !s.free && !busy && !(s.prepaid && s.due <= 0) ? `<button data-act="mark-paid" data-id="${st.id}" title="Süreli oturumun ücreti alındı; oturum açık kalır">₺ Ücret alındı</button>` : ''}
      ${st.icafePc && st.icafePcName ? `<button data-act="steam-unlock" data-id="${st.id}" title="Steam hesap kilidini aç">Steam kilidi</button>` : ''}
      <button class="danger" data-act="cancel" data-id="${st.id}" ${busy ? 'disabled' : ''} title="Ücret almadan oturumu kapat">İptal</button>
    </div>
    ${busy
      ? `<button class="primary pay-btn" data-act="pay-open" data-kind="station" data-id="${st.id}">Ödemeyi tamamla / iptal et</button>`
      : `<button class="primary pay-btn" data-act="checkout" data-id="${st.id}">Hesap al · ${fmt(s.due != null ? s.due : s.total)}</button>`}
  </div>`;
}

// Seçili bölüm sekmesi her cihazda ayrı hatırlanır (ör. simülatör tabletinde yalnızca Simülatör).
let stationTab = (() => { try { return localStorage.getItem('playcafe.stationTab') || 'all'; } catch (e) { return 'all'; } })();

const categoryOf = (type) => (type && (type.Category || type.Name)) || '';
const typeOfStation = (st) => state.stationTypes.find((t) => t.Key === st.type);

// Sekme sırası: Simülatör, PlayStation, Okey, VIP Okey; diğerleri ayarlardaki sırayla sonda.
function categoryRank(c) {
  const n = (c || '').toLocaleLowerCase('tr');
  if (/s[iı]m[uü]la|simulat/.test(n)) return 0;
  if (/play\s*station|^ps\b/.test(n)) return 1;
  if (/okey/.test(n)) return /vip/.test(n) ? 3 : 2;
  return 4;
}

// Sekmeler kategoriye göre: aynı kategorideki bölümler (ör. PlayStation + VIP PlayStation) tek sekmede.
function stationsView() {
  const used = state.stationTypes.filter((t) => state.stations.some((s) => s.type === t.Key));
  if (!used.length) return '<div class="empty">Ayarlar > İstasyonlar bölümünden istasyon ekleyin.</div>';
  const categories = [...new Set(used.map(categoryOf))]
    .map((c, i) => [c, i]).sort((a, b) => vrLast(a[0]) - vrLast(b[0]) || categoryRank(a[0]) - categoryRank(b[0]) || a[1] - b[1]).map((x) => x[0]);
  if (stationTab !== 'all' && !categories.includes(stationTab)) stationTab = 'all';
  const inCategory = (cat) => state.stations.filter((s) => cat === 'all' || categoryOf(typeOfStation(s)) === cat);
  const count = (cat) => {
    const list = inCategory(cat);
    const busy = list.filter((s) => s.session).length;
    const alarm = list.some((s) => s.session && s.session.expired && !s.session.closing);
    return `<span class="tab-count ${alarm ? 'alarm' : busy ? 'busy' : ''}">${busy}/${list.length}</span>`;
  };
  const tabs = `<div class="station-tabs">${['all', ...categories].map((c) =>
    `<button data-act="station-tab" data-id="${esc(c)}" class="${stationTab === c ? 'on' : ''}">${c === 'all' ? 'Tümü' : esc(c)} ${count(c)}</button>`).join('')}
    <span class="spacer"></span><button data-act="bulk-start" class="bulk-btn" title="Birden fazla makineyi seçip aynı anda başlat">☰ Toplu başlat</button></div>`;
  const groups = categories.filter((c) => stationTab === 'all' || c === stationTab).map((c) => {
    // Kategoride birden fazla bölüm varsa kartta bölüm adı etiketi gösterilir (ör. "VIP PlayStation Odası").
    const mixed = used.filter((t) => categoryOf(t) === c).length > 1;
    const cards = inCategory(c).map((s) => {
      const typeName = (typeOfStation(s) || {}).Name;
      return stationCard(s, mixed && typeName !== c ? typeName : null);
    }).join('');
    return `${stationTab === 'all' ? `<h2>${esc(c)}</h2>` : ''}<div class="grid">${cards}</div>`;
  }).join('');
  return tabs + groups;
}

$('#view').addEventListener('click', (e) => {
  const b = e.target.closest('[data-act]');
  if (!b) return;
  const id = b.dataset.id;
  const handlers = {
    ...vrHandlers(b, id),
    start: () => openStart(id),
    'bulk-start': () => openBulkStart(),
    pause: () => act('station/pause', { id }),
    resume: () => act('station/resume', { id }),
    addtime: () => openAddTime(id),
    'free-end': async () => {
      const st = station(id);
      const items = st.session.items.length ? '\n\nAlınan ürünler personel tüketimi olarak stoktan düşecek.' : '';
      if (await ask(`${st.name} ücretsiz oturumu bitirilsin mi? (${dur(st.session.elapsedMs)})${items}`))
        act('station/free-end', { id }, `${st.name}: ücretsiz oturum bitti`);
    },
    'quick-time': () => act('station/addtime', { id, minutes: Number(b.dataset.min) }, `${station(id).name}: +${b.dataset.min} dk eklendi`),
    switch: () => openSwitch(id),
    more: () => openMore(id),
    'steam-unlock': async () => {
      const name = station(id).icafePcName;
      b.disabled = true;
      // Yalnızca bu PC'nin Steam hesabı açılır.
      try { const r = await api('licenses/unlock-pc', { name }); toast(r.message); }
      catch (err) { toast(err.message, true); }
      finally { b.disabled = false; }
    },
    items: () => openItems('station', id),
    checkout: () => openCheckout({ target: 'station', id }),
    cancel: () => quickCancel(id),
    'pay-open': async () => {
      // Bekleyen ödeme varsa ödeme penceresi açılır; kaybolmuşsa kart kilidi çözülür.
      const kind = b.dataset.kind;
      const p = state.payments.find((x) => x.Sale && x.Sale.Kind === kind && x.Sale.SourceId === id);
      if (p) openPayment(p.Id);
      else if (await ask('Bu kart için bekleyen ödeme bulunamadı. Kilit kaldırılıp oturum açık hâle getirilsin mi?'))
        act('payment/release', { id, kind }, 'Kart kilidi kaldırıldı');
    },
    'tab-new': () => openNewTab(),
    'tab-items': () => openItems('tab', id),
    'tab-checkout': () => openCheckout({ target: 'tab', id }),
    'tab-delete': async () => { if (await ask('Adisyon silinsin mi? (Ücret alınmaz)')) act('tab/delete', { id }); },
    'quick-add': () => { quickCart[id] = (quickCart[id] || 0) + 1; renderView(); },
    'quick-dec': () => {
      const x = quickExtras.findIndex((e) => e.id === id);
      if (x >= 0) quickExtras.splice(x, 1);
      else { quickCart[id] = (quickCart[id] || 0) - 1; if (quickCart[id] <= 0) delete quickCart[id]; }
      renderView();
    },
    'quick-extra': () => {
      const x = readExtra($('#view'));
      if (!x) return;
      quickExtras.push({ id: 'ek:' + Date.now(), name: x.name, price: x.price });
      $('#view [name=extraName]').value = ''; $('#view [name=extraPrice]').value = '';
      renderView();
    },
    'cat-order': () => openCategoryOrder(),
    'to-paid': () => openToPaid(id),
    'mark-paid': () => openMarkPaid(id),
    'quick-clear': () => { Object.keys(quickCart).forEach((k) => delete quickCart[k]); quickExtras.length = 0; renderView(); },
    'quick-staff': () => openStaff(),
    'quick-checkout': () => openCheckout({ target: 'quick', items: Object.entries(quickCart).map(([productId, qty]) => ({ productId, qty })).concat(quickExtras.map((e) => ({ name: e.name, price: e.price, qty: 1 }))) }),
    'station-tab': () => {
      stationTab = id;
      try { localStorage.setItem('playcafe.stationTab', id); } catch (e) { /* tarayıcı kaydetmiyorsa her açılışta Tümü */ }
      renderView();
    },
  };
  if (handlers[b.dataset.act]) handlers[b.dataset.act]();
});

const station = (id) => state.stations.find((s) => s.id === id);
const rateOptions = (st) => (state.stationTypes.find((t) => t.Key === st.type) || { Rates: [] }).Rates;
// Sunucudaki kademeli fiyat hesabının aynısı (önizleme için, toleranssız).
function stepPrice(steps, minutes) {
  const sorted = steps.filter((x) => x.UpTo > 0).sort((a, b) => a.UpTo - b.UpTo);
  if (!sorted.length) return 0;
  const last = sorted[sorted.length - 1];
  const m = Math.ceil(minutes);
  if (m <= 0) return sorted[0].Price;
  const full = Math.floor((m - 1) / last.UpTo);
  const rest = m - full * last.UpTo;
  return full * last.Price + sorted.find((x) => x.UpTo >= rest).Price;
}

function stepPreview(steps) {
  if (!steps.some((x) => x.UpTo > 0 && x.Price > 0)) return '';
  const label = (m) => (m % 60 === 0 ? `${m / 60} saat` : m > 60 ? `${Math.floor(m / 60)} sa ${m % 60} dk` : `${m} dk`);
  return 'Örnek: ' + [30, 45, 60, 90, 120, 150, 180].map((m) => `${label(m)} = ${fmt(stepPrice(steps, m))}`).join(' · ');
}

const rateLabel = (r) => {
  const steps = (r.Steps || r.steps || []).filter((x) => x.UpTo > 0);
  if (steps.length) return `${esc(r.Name)} · ${steps.map((x) => `${x.UpTo} dk ${fmt(x.Price)}`).join(' / ')}`;
  return `${esc(r.Name)} · ${r.Hourly > 0 ? fmt(r.Hourly) + '/saat' : '<span class="stock-low">ücret girilmemiş</span>'}`;
};

// ---------- Modal altyapısı ----------

// Onay penceresi: tarayıcının üstte çıkan confirm() kutusu yerine ekranın ortasında açılır.
// Açık bir pencerenin (ör. Diğer) üstünde de çalışır. Enter = onay, Esc = vazgeç.
function ask(message, opts = {}) {
  return new Promise((resolve) => {
    const wrap = document.createElement('div');
    wrap.className = 'ask-overlay';
    wrap.innerHTML = `<div class="ask-box" role="dialog" aria-modal="true">
      <div class="ask-text">${esc(message).replace(/\n/g, '<br>')}</div>
      <div class="ask-buttons">
        <button data-ask="no">${esc(opts.cancel || 'Vazgeç')}</button>
        <button class="${opts.danger === false ? 'primary' : 'danger-fill'}" data-ask="yes">${esc(opts.ok || 'Evet')}</button>
      </div></div>`;
    const done = (v) => { document.removeEventListener('keydown', key, true); wrap.remove(); resolve(v); };
    const key = (e) => {
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); done(false); }
      else if (e.key === 'Enter') { e.preventDefault(); e.stopPropagation(); done(true); }
    };
    wrap.addEventListener('click', (e) => {
      const b = e.target.closest('[data-ask]');
      if (b) done(b.dataset.ask === 'yes');
      else if (e.target === wrap) done(false);
    });
    document.addEventListener('keydown', key, true);
    document.body.appendChild(wrap);
    wrap.querySelector('[data-ask=yes]').focus();
  });
}

function openModal(m) {
  if (modal && modal.onClose) modal.onClose();
  modal = m;
  renderModal();
  $('#modal').classList.remove('hidden');
}

function closeModal() {
  if (modal && modal.onClose) modal.onClose();
  modal = null;
  $('#modal').classList.add('hidden');
  $('#modalBox').innerHTML = '';
}

function renderModal() {
  const box = $('#modalBox');
  const html = modal.render();
  if (html === null) { closeModal(); return; }
  // Canlı modallarda odaktaki alanın içeriğini koru.
  const active = document.activeElement && box.contains(document.activeElement) ? document.activeElement : null;
  const focused = active ? active.name : null;
  let caret = null;
  try { caret = active && typeof active.selectionStart === 'number' ? active.selectionStart : null; } catch (e) { caret = null; }
  // Kaydırma konumu korunur (ürün listesi her saniye yenilenirken başa dönmesin).
  const scrolls = [...box.querySelectorAll('.items-scroll')].map((x) => x.scrollTop);
  const boxScroll = box.scrollTop;
  const values = {};
  box.querySelectorAll('input[name]').forEach((i) => { values[i.name] = i.value; });
  box.className = 'modal-box' + (modal.wide ? ' wide' : '');
  box.innerHTML = `<div class="modal-head"><h2>${modal.title}</h2><button class="close" data-close>Kapat</button></div>${html}`;
  box.querySelectorAll('input[name]').forEach((i) => { if (values[i.name] !== undefined) i.value = values[i.name]; });
  box.querySelectorAll('.items-scroll').forEach((x, k) => { if (scrolls[k] != null) x.scrollTop = scrolls[k]; });
  box.scrollTop = boxScroll;
  if (focused) {
    const f = box.querySelector(`[name="${focused}"]`);
    if (f) { f.focus(); try { if (caret != null) f.setSelectionRange(caret, caret); } catch (e) { /* sayı alanında imleç ayarlanamaz */ } }
  }
  if (modal.bind) modal.bind(box);
}

$('#modal').addEventListener('click', (e) => {
  if (e.target.id === 'modal' || e.target.closest('[data-close]')) closeModal();
});
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && modal) closeModal(); });

function chips(name, options, selected) {
  return `<div class="chips" data-chips="${name}">${options.map((o) =>
    `<button type="button" data-value="${esc(o.value)}" class="${String(o.value) === String(selected) ? 'on' : ''}">${o.label}</button>`).join('')}</div>`;
}

function bindChips(box, name, onChange) {
  const el = box.querySelector(`[data-chips="${name}"]`);
  if (!el) return;
  el.addEventListener('click', (e) => {
    const b = e.target.closest('button[data-value]');
    if (!b) return;
    el.querySelectorAll('button').forEach((x) => x.classList.toggle('on', x === b));
    onChange(b.dataset.value);
  });
}

// ---------- İstasyon işlemleri ----------

function openStart(id) {
  const st = station(id);
  const rates = rateOptions(st);
  const f = { rateName: rates[0] && rates[0].Name, mode: 'open', minutes: 60 };
  openModal({
    title: `${esc(st.name)} · Başlat`,
    render: () => `
      <div class="field"><span>Oturum</span>${chips('kind', [{ value: 'paid', label: 'Müşteri (ücretli)' }, { value: 'free', label: 'Ücretsiz · hazırlık / test' }], 'paid')}</div>
      <div id="paidFields">
        <div class="field"><span>Tarife</span>${chips('rate', rates.map((r) => ({ value: r.Name, label: rateLabel(r) })), f.rateName)}</div>
        <div class="field"><span>Süre</span>${chips('mode', [{ value: 'open', label: 'Süresiz (çıkışta hesap)' }, { value: 'fixed', label: 'Süreli' }], f.mode)}</div>
        <div class="field" id="minutesField" ${f.mode === 'fixed' ? '' : 'hidden'}>
          <span>Dakika</span>
          ${chips('min', [30, 60, 90, 120, 180].map((m) => ({ value: m, label: m >= 60 && m % 60 === 0 ? `${m / 60} saat` : `${m} dk` })), f.minutes)}
          <input name="minutes" type="number" min="1" value="${f.minutes}" style="max-width:140px">
        </div>
        <div class="field" id="campRow" hidden><span>Kampanya</span>${chips('camp', [{ value: 'on', label: 'Uygula' }, { value: 'off', label: 'Kampanyasız' }], 'on')}
          <div class="campaign-note" id="campHint"></div></div>
        <div class="field" id="preRow" ${f.mode === 'fixed' ? '' : 'hidden'}><span>Peşin ödeme</span>${chips('pre', [{ value: '', label: 'Yok (çıkışta hesap)' }, { value: 'cash', label: 'Peşin · Nakit' }, { value: 'card', label: 'Peşin · Kart' }], '')}</div>
        <div class="field" id="preField" hidden><span>Peşin alınan tutar (TL)</span>
          <input name="prepayAmount" type="number" min="0" step="1" style="max-width:160px">
          <span class="muted small" id="preHint"></span></div>
      </div>
      <div id="freeFields" hidden>
        <p class="muted">Ücret alınmaz, ciroya yazılmaz. iCafe'de boş zaman (ücretsiz) oturumu açılır. Bitince kartındaki <b>Bitir</b> ile kapatın.</p>
        <div class="field"><span>Not (kim / neden, isteğe bağlı)</span><input name="note" maxlength="100" placeholder="ör. Ahmet · oyun güncelleme" style="max-width:320px"></div>
      </div>
      <div class="footer"><button data-close>Vazgeç</button><button class="green big" id="go">Başlat</button></div>`,
    bind: (box) => {
      bindChips(box, 'kind', (v) => {
        f.free = v === 'free';
        box.querySelector('#paidFields').hidden = f.free;
        box.querySelector('#freeFields').hidden = !f.free;
        box.querySelector('#go').textContent = f.free ? 'Ücretsiz başlat' : 'Başlat';
      });
      // Peşin seçilince süreli oturumun tam ücreti önerilir (tutar elle değiştirilebilir).
      const amountEl = box.querySelector('[name=prepayAmount]');
      const minutesEl = box.querySelector('[name=minutes]');
      let typed = false;
      amountEl.oninput = () => { typed = true; };
      // Kampanya varsa (bu bölüm, gün ve saate uyan) otomatik uygulanır; süreli oturumda bedava süre üstüne eklenir.
      const quote = async () => {
        const hint = box.querySelector('#preHint');
        try {
          const r = await api('station/quote', { id, rateName: f.rateName, minutes: Number(minutesEl.value) || 60, noCampaign: f.noCampaign === true });
          const camps = r.campaigns || [];
          const row = box.querySelector('#campRow');
          if (camps.length || f.noCampaign) {
            row.hidden = false;
            box.querySelector('#campHint').textContent = f.noCampaign ? 'Bu oturuma kampanya uygulanmayacak.'
              : f.mode === 'fixed'
                ? (r.bonus ? `🎁 ${r.campaign}: ${minutesEl.value} dk ücretine ${r.total} dk oynar (+${r.bonus} dk bizden).` : `🎁 ${camps.join(' / ')}: bu sürede bedava süre yok.`)
                : `🎁 ${camps.join(' / ')} · hesapta otomatik düşülür.`;
          } else row.hidden = true;
          if (!f.pre) return;
          hint.textContent = `${minutesEl.value} dk ücreti: ${fmt(r.amount)}${r.bonus ? ` (${r.total} dk oynar)` : ''}`;
          if (!typed) amountEl.value = r.amount;
        } catch (e) { if (f.pre) hint.textContent = e.message; }
      };
      bindChips(box, 'camp', (v) => { f.noCampaign = v === 'off'; quote(); });
      quote();
      bindChips(box, 'pre', (v) => { f.pre = v; box.querySelector('#preField').hidden = !v; quote(); });
      bindChips(box, 'rate', (v) => { f.rateName = v; quote(); });
      // Peşin ödeme yalnızca süreli oturumda: süresiz seçilince peşin kapanır.
      bindChips(box, 'mode', (v) => {
        f.mode = v;
        const fixed = v === 'fixed';
        box.querySelector('#minutesField').hidden = !fixed;
        box.querySelector('#preRow').hidden = !fixed;
        if (!fixed) {
          f.pre = '';
          box.querySelector('#preField').hidden = true;
          box.querySelectorAll('[data-chips=pre] button').forEach((x) => x.classList.toggle('on', x.dataset.value === ''));
        }
        quote();
      });
      bindChips(box, 'min', (v) => { minutesEl.value = v; quote(); });
      minutesEl.onchange = quote;
      box.querySelector('#go').onclick = async () => {
        await act('station/start', {
          id, rateName: f.rateName, mode: f.mode, minutes: Number(minutesEl.value),
          free: !!f.free, note: box.querySelector('[name=note]').value, noCampaign: f.noCampaign === true,
          prepay: f.free ? '' : (f.pre || ''), prepayAmount: Number(amountEl.value) || 0,
        });
        closeModal();
      };
    },
  });
}

// Toplu başlatma: boştaki makineler seçilir, hepsi aynı tarife ve süreyle (ya da ücretsiz) başlatılır.
// Seçilen tarife bir makinenin bölümünde yoksa o makine kendi bölümünün ilk tarifesiyle başlar.
function openBulkStart() {
  const idle = state.stations.filter((s) => !s.session && (stationTab === 'all' || categoryOf(typeOfStation(s)) === stationTab));
  if (!idle.length) { toast('Boşta makine yok', true); return; }
  const isOff = (s) => s.pcOnline === false && SIM_RE.test(categoryOf(typeOfStation(s)) + ' ' + ((typeOfStation(s) || {}).Name || ''));
  const f = { sel: new Set(), free: false, mode: 'open', minutes: 60, rateName: '', pre: '' };
  // Peşin ödeme (yalnızca süreli): her makinenin kendi tarifesine göre süre ücreti alınır.
  const rateFor = (s) => { const rates = rateOptions(s).map((r) => r.Name); return rates.includes(f.rateName) ? f.rateName : rates[0]; };
  let quotes = {}, quoteKey = '';
  const loadQuotes = async (box) => {
    const chosen = idle.filter((s) => f.sel.has(s.id));
    const key = JSON.stringify([f.pre, f.mode, f.minutes, f.rateName, chosen.map((s) => s.id)]);
    const el = box.querySelector('#preInfo');
    if (!el || !f.pre || f.mode !== 'fixed' || !chosen.length) return;
    if (key !== quoteKey) {
      quoteKey = key; quotes = {};
      for (const s of chosen) {
        try { quotes[s.id] = (await api('station/quote', { id: s.id, rateName: rateFor(s), minutes: f.minutes })).amount; }
        catch (e) { quotes[s.id] = null; }
      }
    }
    if (key !== quoteKey) return;
    const total = chosen.reduce((a, s) => a + (quotes[s.id] || 0), 0);
    el.innerHTML = `${chosen.map((s) => `${esc(s.name)} ${quotes[s.id] == null ? '?' : fmt(quotes[s.id])}`).join(' · ')}<br><b>Toplam peşin: ${fmt(total)}</b> (${f.pre === 'card' ? 'kart' : 'nakit'})`;
  };
  const rateNames = () => {
    const chosen = idle.filter((s) => f.sel.has(s.id));
    return [...new Set((chosen.length ? chosen : idle).flatMap((s) => rateOptions(s).map((r) => r.Name)))];
  };
  openModal({
    title: `Toplu başlat${stationTab === 'all' ? '' : ' · ' + esc(stationTab)}`,
    wide: true,
    render: () => {
      const names = rateNames();
      if (!names.includes(f.rateName)) f.rateName = names[0] || '';
      return `
      <div class="row"><b>Makineler</b><span class="muted">${f.sel.size} seçili</span><span class="spacer"></span>
        <button type="button" id="selAll">Hepsini seç</button><button type="button" id="selOn">Açık PC'leri seç</button><button type="button" id="selNone">Temizle</button></div>
      <div class="pick-grid">${idle.map((s) => `<button type="button" data-pick="${s.id}" class="pick ${f.sel.has(s.id) ? 'on' : ''} ${isOff(s) ? 'off' : ''}">
        <b>${esc(s.name)}</b><span class="muted small">${isOff(s) ? 'PC kapalı' : esc((typeOfStation(s) || {}).Name || '')}</span></button>`).join('')}</div>
      <div class="field"><span>Oturum</span>${chips('kind', [{ value: 'paid', label: 'Müşteri (ücretli)' }, { value: 'free', label: 'Ücretsiz · hazırlık / test' }], f.free ? 'free' : 'paid')}</div>
      ${f.free ? `<div class="field"><span>Not (isteğe bağlı)</span><input name="note" maxlength="100" placeholder="ör. turnuva hazırlığı" style="max-width:320px"></div>` : `
      <div class="field"><span>Tarife</span>${chips('rate', names.map((n) => ({ value: n, label: esc(n) })), f.rateName)}</div>
      <div class="field"><span>Süre</span>${chips('mode', [{ value: 'open', label: 'Süresiz (çıkışta hesap)' }, { value: 'fixed', label: 'Süreli' }], f.mode)}</div>
      ${f.mode === 'fixed' ? `<div class="field"><span>Dakika</span>
        ${chips('min', [30, 60, 90, 120, 180].map((m) => ({ value: m, label: m % 60 === 0 ? `${m / 60} saat` : `${m} dk` })), f.minutes)}
        <input name="minutes" type="number" min="1" value="${f.minutes}" style="max-width:140px"></div>
      <div class="field"><span>Peşin ödeme</span>${chips('pre', [{ value: '', label: 'Yok (çıkışta hesap)' }, { value: 'cash', label: 'Peşin · Nakit' }, { value: 'card', label: 'Peşin · Kart' }], f.pre)}</div>
      ${f.pre ? `<div class="notice small" id="preInfo">${f.sel.size ? 'Tutarlar hesaplanıyor…' : 'Makine seçin.'}</div>` : ''}` : ''}`}
      <div class="footer"><button data-close>Vazgeç</button><button class="green big" id="go" ${f.sel.size ? '' : 'disabled'}>${f.sel.size ? `${f.sel.size} makineyi başlat` : 'Makine seçin'}</button></div>`;
    },
    bind: (box) => {
      box.querySelectorAll('[data-pick]').forEach((b) => {
        b.onclick = () => { const id = b.dataset.pick; if (f.sel.has(id)) f.sel.delete(id); else f.sel.add(id); renderModal(); };
      });
      box.querySelector('#selAll').onclick = () => { idle.forEach((s) => f.sel.add(s.id)); renderModal(); };
      box.querySelector('#selOn').onclick = () => { f.sel.clear(); idle.filter((s) => !isOff(s)).forEach((s) => f.sel.add(s.id)); renderModal(); };
      box.querySelector('#selNone').onclick = () => { f.sel.clear(); renderModal(); };
      bindChips(box, 'kind', (v) => { f.free = v === 'free'; renderModal(); });
      bindChips(box, 'rate', (v) => { f.rateName = v; loadQuotes(box); });
      bindChips(box, 'mode', (v) => { f.mode = v; if (v !== 'fixed') f.pre = ''; renderModal(); });
      bindChips(box, 'min', (v) => { f.minutes = Number(v); box.querySelector('[name=minutes]').value = v; loadQuotes(box); });
      bindChips(box, 'pre', (v) => { f.pre = v; renderModal(); });
      const m = box.querySelector('[name=minutes]');
      if (m) m.onchange = () => { f.minutes = Math.max(1, Number(m.value) || 60); loadQuotes(box); };
      loadQuotes(box);
      box.querySelector('#go').onclick = async (e) => {
        const btn = e.currentTarget;
        const chosen = idle.filter((s) => f.sel.has(s.id));
        const off = chosen.filter(isOff);
        if (off.length && !await ask(`${off.map((s) => s.name).join(', ')} kapalı görünüyor. Yine de başlatılsın mı?`, { ok: 'Başlat', danger: false })) return;
        const note = (box.querySelector('[name=note]') || {}).value || '';
        // Peşin: her makine için kendi süre ücreti sunucuda hesaplanıp ayrı peşin kaydı olarak alınır.
        const prepay = !f.free && f.mode === 'fixed' ? f.pre : '';
        btn.disabled = true;
        const ok = [], failed = [];
        for (const s of chosen) {
          try {
            await api('station/start', { id: s.id, rateName: rateFor(s), mode: f.free ? 'open' : f.mode, minutes: f.minutes, free: f.free, note, prepay, prepayAmount: 0 });
            ok.push(s.name);
          } catch (err) { failed.push(`${s.name}: ${err.message}`); }
        }
        await refresh();
        closeModal();
        if (ok.length) toast(`${ok.length} makine başlatıldı${f.free ? ' (ücretsiz)' : prepay ? ` (peşin ${prepay === 'card' ? 'kart' : 'nakit'})` : ''}: ${ok.join(', ')}`);
        if (failed.length) toast(`Başlatılamayan: ${failed.join(' · ')}`, true);
      };
    },
  });
}

function openAddTime(id) {
  const st = station(id);
  openModal({
    title: `${esc(st.name)} · Süre ekle`,
    render: () => `
      <p class="muted">${st.session.mode === 'fixed' ? `Şu an ${st.session.limitMinutes} dakikalık oturum${st.session.campaignBonus ? ` (${st.session.campaignBonus} dk kampanya hediyesi dahil)` : ''}.` : 'Süresiz oturum. Süre eklenince süreli hale gelir.'}</p>
      ${(st.session.campaigns || []).length ? `<div class="campaign-note">🎁 ${esc(st.session.campaigns.join(' / '))}: eklenen süre ödenen süreye eklenir, bedava süre kendiliğinden yeniden hesaplanır.</div>` : ''}
      ${chips('add', [15, 30, 60, 90, 120].map((m) => ({ value: m, label: `+${m} dk` })), 0)}
      <div class="field"><span>veya dakika (eksi değer süreyi azaltır)</span><input name="minutes" type="number" style="max-width:160px"></div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Ekle</button></div>`,
    bind: (box) => {
      const send = async (m) => { await act('station/addtime', { id, minutes: Number(m) }, `${st.name}: ${m} dk eklendi`); closeModal(); };
      bindChips(box, 'add', send);
      box.querySelector('#go').onclick = () => send(box.querySelector('[name=minutes]').value);
    },
  });
}

// Yanlışlıkla ücretsiz açılan oturumu ücretliye çevirme.
function openToPaid(id) {
  const st = station(id);
  const s = st.session;
  const rates = rateOptions(st).filter((r) => r.Hourly > 0 || (r.Steps || []).length);
  const f = { rateName: rates[0] ? rates[0].Name : '', from: 'start' };
  openModal({
    title: `${esc(st.name)} · Ücretli oturuma çevir`,
    render: () => `
      <div class="notice">Bu oturum <b>${dur(s.elapsedMs)}</b> önce ücretsiz (hazırlık / test) olarak açıldı.
        ${s.items.length ? `Eklenen ürünler (${s.items.map((i) => `${i.Qty}× ${esc(i.Name)}`).join(', ')}) normal satış olarak hesaba yazılır.` : ''}</div>
      ${rates.length ? `<div class="field"><span>Tarife</span>${chips('rate', rates.map((r) => ({ value: r.Name, label: rateLabel(r) })), f.rateName)}</div>`
        : '<p class="notice error">Bu bölümün ücretli tarifesi yok. Ayarlar > Bölümler ve tarifeler\'den ücret girin.</p>'}
      <div class="field"><span>Ücret ne zamandan başlasın?</span>${chips('from', [
        { value: 'start', label: `Baştan itibaren (${timeOf(s.startedAt)}'den, ${dur(s.elapsedMs)})` },
        { value: 'now', label: 'Şu andan itibaren' }], f.from)}</div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary big" id="go" ${rates.length ? '' : 'disabled'}>Ücretliye çevir</button></div>`,
    bind: (box) => {
      bindChips(box, 'rate', (v) => { f.rateName = v; });
      bindChips(box, 'from', (v) => { f.from = v; });
      box.querySelector('#go').onclick = async () => {
        await act('station/to-paid', { id, rateName: f.rateName, from: f.from }, `${st.name}: ücretli oturuma çevrildi`);
        closeModal();
      };
    },
  });
}

function openMore(id) {
  const st = station(id);
  const s = st.session;
  const free = state.stations.filter((x) => !x.session && x.id !== id);
  openModal({
    title: `${esc(st.name)} · Diğer işlemler`,
    render: () => `
      ${s.free ? '<h3>Ücretsiz oturum</h3><button class="primary" id="toPaid">₺ Ücretli oturuma çevir (yanlışlıkla ücretsiz açıldıysa)</button>' : ''}
      <h3>Tarife değiştir</h3>
      ${chips('rate', rateOptions(st).map((r) => ({ value: r.Name, label: rateLabel(r) })), s.rateName)}
      <p class="muted">Yeni tarife şu andan itibaren geçerli olur, önceki süre eski tarifeden hesaplanır.</p>
      ${s.free ? '' : `<h3>Başlangıç saati <span class="muted">(şu an ${timeOf(s.startedAt)})</span></h3>
      <div class="row" style="gap:8px;flex-wrap:wrap">
        <span class="muted">Cihaz geç açıldıysa:</span>
        ${[5, 10, 15, 30].map((m) => `<button data-back="${m}">${m} dk önce başlat</button>`).join('')}
        <input name="backTime" type="time" value="${timeOf(s.startedAt)}" style="max-width:120px" title="Müşterinin geldiği saat"><button id="backSet">Bu saate çek</button>
      </div>
      <p class="muted">Ücret, müşterinin geldiği saatten tarifeyle yeniden hesaplanır${s.mode === 'fixed' ? '; kalan süre de o kadar azalır' : ''}.</p>`}
      <h3>Başka istasyona geç</h3>
      <button id="switch" ${free.length ? '' : 'disabled'}>⇄ Hesap kapatmadan başka istasyona geç</button>
      ${s.mode === 'fixed' && !s.prepaid ? '<h3>Süre</h3><button id="open">Süresiz yap (çıkışta hesap)</button>' : ''}
      ${s.free || s.mode !== 'fixed' ? '' : `<h3>Peşin ödeme${s.prepaid ? ` <span class="muted">(şu ana kadar ${fmt(s.prepaid)})</span>` : ''}</h3>
      <div class="row" style="gap:8px;flex-wrap:wrap">
        <input name="preAmount" type="number" min="1" step="1" placeholder="Tutar (TL)" style="max-width:140px">
        <button id="preCash">Nakit alındı</button><button id="preCard">Kart alındı</button>
      </div>
      <p class="muted">Alınan tutar hesaptan düşülür; çıkışta yalnızca kalan alınır.</p>`}
      <h3>İptal</h3>
      <button class="danger" id="cancel">Oturumu iptal et (yanlış açıldı / ödeme alınmadı)</button>`,
    bind: (box) => {
      bindChips(box, 'rate', async (v) => { await act('station/rate', { id, rateName: v }, 'Tarife değişti'); closeModal(); });
      const toPaid = box.querySelector('#toPaid');
      if (toPaid) toPaid.onclick = () => openToPaid(id);
      box.querySelector('#switch').onclick = () => openSwitch(id);
      const backdate = async (minutes) => {
        if (!minutes) return;
        await act('station/backdate', { id, minutes }, `${st.name}: başlangıç ${Math.abs(minutes)} dk ${minutes > 0 ? 'geriye' : 'ileri'} alındı`); closeModal();
      };
      box.querySelectorAll('[data-back]').forEach((b) => { b.onclick = () => backdate(Number(b.dataset.back)); });
      const backSet = box.querySelector('#backSet');
      if (backSet) backSet.onclick = () => {
        const v = box.querySelector('[name=backTime]').value;
        if (!v) return;
        const [h, m] = v.split(':').map(Number);
        const cur = new Date(s.startedAt);
        const t = new Date(s.startedAt); t.setHours(h, m, cur.getSeconds(), cur.getMilliseconds());
        // Gece yarısını geçen oturum: girilen saat başlangıçtan çok sonraysa önceki güne aittir.
        if (t.getTime() - s.startedAt > 12 * 3600000) t.setDate(t.getDate() - 1);
        backdate(Math.round((s.startedAt - t.getTime()) / 60000));
      };
      const open = box.querySelector('#open');
      if (open) open.onclick = async () => { await act('station/open', { id }); closeModal(); };
      const prepay = async (method) => {
        const amount = Number(box.querySelector('[name=preAmount]').value) || 0;
        await act('station/prepay', { id, amount, method }, `${st.name}: ${fmt(amount)} peşin alındı`); closeModal();
      };
      if (box.querySelector('#preCash')) {
        box.querySelector('#preCash').onclick = () => prepay('cash');
        box.querySelector('#preCard').onclick = () => prepay('card');
      }
      box.querySelector('#cancel').onclick = async () => { if (await quickCancel(id)) closeModal(); };
    },
  });
}

// Sonra ödemeli süreli oturumda ücret hesap kapatılmadan alınır: peşin ödeme olarak kaydedilir,
// oturum sürer; çıkışta yalnızca kalan (sonradan eklenen ürün / süre) alınır.
async function openMarkPaid(id) {
  const st = station(id);
  const s = st.session;
  if (!s) return;
  let quote = 0;
  try { quote = (await api('station/quote', { id, rateName: s.rateName, minutes: s.limitMinutes, session: true })).amount || 0; }
  catch (e) { quote = s.timeCost || 0; }
  const suggested = Math.max(0, Math.round((quote + (s.itemsTotal || 0) - (s.prepaid || 0)) * 100) / 100);
  openModal({
    title: `${esc(st.name)} · Ücret alındı`,
    render: () => `
      <div class="breakdown notice">
        <span>Süre ücreti (${s.limitMinutes} dk${s.campaignBonus ? `, ${s.campaignBonus} dk bedava` : ''}, ${esc(s.rateName)})</span><b>${fmtShort(quote)}</b>
        ${s.itemsTotal ? `<span>Ürünler</span><b>${fmtShort(s.itemsTotal)}</b>` : ''}
        ${s.prepaid ? `<span>Daha önce alınan</span><b>−${fmtShort(s.prepaid)}</b>` : ''}
      </div>
      <div class="field"><span>Alınan tutar (TL)</span><input name="paidAmount" type="number" min="1" step="1" value="${suggested || ''}" style="max-width:160px"></div>
      <p class="muted">Oturum açık kalır, süre işlemeye devam eder. Tutar bugünün cirosuna yazılır; çıkışta Hesap al'da yalnızca kalan (sonradan eklenen süre veya ürün) alınır.</p>
      <div class="footer"><button data-close>Vazgeç</button><button class="green big" id="paidCash">Nakit alındı</button><button class="green big" id="paidCard">Kart alındı</button></div>`,
    bind: (box) => {
      const go = async (method) => {
        const amount = Number(box.querySelector('[name=paidAmount]').value) || 0;
        if (amount <= 0) { toast('Alınan tutarı yazın.', true); return; }
        await act('station/prepay', { id, amount, method }, `${st.name}: ${fmt(amount)} ücret alındı`);
        closeModal();
      };
      box.querySelector('#paidCash').onclick = () => go('cash');
      box.querySelector('#paidCard').onclick = () => go('card');
    },
  });
}

// Oturum iptali: tek onayla, ücret alınmaz, ürünler stoktan düşmez; günlük raporda "İptal edilen oturumlar"da görünür.
async function quickCancel(id) {
  const st = station(id);
  const s = st.session;
  if (!s) return false;
  const items = s.items.length ? `\nEklenen ürünler (${s.items.map((i) => `${i.Qty}× ${i.Name}`).join(', ')}) satılmış sayılmaz.` : '';
  if (!await ask(`${st.name} oturumu iptal edilsin mi?\n${dur(s.elapsedMs)} oynandı, ücret alınmayacak.${items}`)) return false;
  const refund = s.prepaid ? await ask(`${fmt(s.prepaid)} peşin ödeme müşteriye iade edildi mi?`, { ok: 'İade edildi', cancel: 'Kasada kalsın' }) : false;
  await act('station/cancel', { id, refund }, `${st.name}: oturum iptal edildi`);
  return true;
}

// Müşteri hesabı kapatmadan başka istasyona geçer (ör. simülatörden PlayStation'a).
function openSwitch(id) {
  const from = station(id);
  const s = from.session;
  const typeName = (key) => (state.stationTypes.find((t) => t.Key === key) || { Name: key }).Name;
  const f = { to: '', rateName: '', mode: s.mode === 'fixed' && !s.expired ? 'keep' : (s.prepaid ? 'fixed' : 'open'), minutes: 60 };
  openModal({
    title: `${esc(from.name)} · Başka istasyona geç`,
    render: () => {
      const free = state.stations.filter((x) => !x.session && x.id !== id);
      // Dolu (ücretli, ödeme beklemeyen) istasyonlar: hesap oraya eklenir (birleştirme).
      const busy = s.free ? [] : state.stations.filter((x) => x.session && x.id !== id && !x.session.free && !x.session.closing);
      const target = state.stations.find((x) => x.id === f.to);
      const merge = !!(target && target.session);
      const to = merge ? null : free.find((x) => x.id === f.to);
      const rates = to ? rateOptions(to) : [];
      if (to && !rates.some((r) => r.Name === f.rateName)) f.rateName = rates[0] ? rates[0].Name : '';
      const modes = s.prepaid ? [{ value: 'fixed', label: 'Süreli' }] : [{ value: 'open', label: 'Süresiz (çıkışta hesap)' }, { value: 'fixed', label: 'Süreli' }];
      if (s.mode === 'fixed' && !s.expired) modes.unshift({ value: 'keep', label: `Kalan süreyle devam (${dur(s.remainingMs)})` });
      return `
        <div class="notice">Şu ana kadarki hesap: <b>${fmt(s.total)}</b> (süre ${fmt(s.timeCost)} + ürünler ${fmt(s.itemsTotal)}).<br>
        Bu tutar ve ürünler seçilen istasyona taşınır; ${esc(from.name)} boşalır. Müşteri en sonda tek hesap öder.</div>
        <div class="field"><span>Boş istasyona geç</span>
          ${free.length ? chips('to', free.map((x) => ({ value: x.id, label: `${esc(x.name)} <span class="muted">· ${esc(typeName(x.type))}</span>` })), f.to) : '<p class="muted">Boş istasyon yok.</p>'}</div>
        ${busy.length ? `<div class="field"><span>Ya da dolu istasyonun hesabına ekle (birleştir)</span>
          ${chips('to', busy.map((x) => ({ value: x.id, label: `${esc(x.name)} <span class="muted">· ${fmtShort(x.session.total)}</span>` })), f.to)}</div>` : ''}
        ${merge ? `<div class="notice">${esc(from.name)}'in süresi şu an kapanır ve <b>${fmt(s.timeCost)}</b> olarak ${esc(target.name)} hesabına eklenir${s.itemsTotal ? `; ürünleri (${fmt(s.itemsTotal)}) de taşınır` : ''}.
          ${esc(target.name)} kendi tarifesiyle devam eder; hesap alınca hepsi tek seferde ödenir.</div>` : ''}
        ${to ? `
        <div class="field"><span>${esc(to.name)} tarifesi</span>${chips('rate', rates.map((r) => ({ value: r.Name, label: rateLabel(r) })), f.rateName)}</div>
        <div class="field"><span>Süre</span>${chips('mode', modes, f.mode)}</div>
        <div class="field" ${f.mode === 'fixed' ? '' : 'hidden'}><span>Yeni istasyonda oynayacağı süre (dk)</span>
          ${chips('min', [30, 60, 90, 120].map((m) => ({ value: m, label: m % 60 === 0 ? `${m / 60} saat` : `${m} dk` })), f.minutes)}
          <input name="minutes" type="number" min="1" value="${f.minutes}" style="max-width:140px"></div>` : ''}
        <div class="footer"><button data-close>Vazgeç</button><button class="primary big" id="go" ${to || merge ? '' : 'disabled'}>${merge ? `${esc(target.name)} hesabına ekle` : 'Geç ve başlat'}</button></div>`;
    },
    bind: (box) => {
      // Aynı ad (to) iki ayrı seçim grubunda: birinde seçilince diğerindeki işaret kalkar.
      box.querySelectorAll('[data-chips="to"]').forEach((grp) => grp.addEventListener('click', (e) => {
        const btn = e.target.closest('button[data-value]');
        if (!btn) return;
        f.to = btn.dataset.value; renderModal();
      }));
      bindChips(box, 'rate', (v) => { f.rateName = v; });
      bindChips(box, 'mode', (v) => { f.mode = v; renderModal(); });
      bindChips(box, 'min', (v) => { f.minutes = Number(v); box.querySelector('[name=minutes]').value = v; });
      const go = box.querySelector('#go');
      go.onclick = async () => {
        const target = station(f.to);
        if (target && target.session) {
          await act('station/merge', { id, to: f.to }, `${from.name} hesabı ${target.name} hesabına eklendi`);
          closeModal();
          return;
        }
        const m = box.querySelector('[name=minutes]');
        const body = { id, to: f.to, rateName: f.rateName, minutes: m ? Number(m.value) : 0 };
        if (f.mode !== 'keep') body.mode = f.mode;
        const toName = station(f.to).name;
        await act('station/move', body, `${from.name} → ${toName} geçti, hesap birlikte`);
        closeModal();
      };
    },
  });
}

// ---------- Ürün ekleme ----------

function stockLabel(p) {
  if (!p.TrackStock) return '';
  const cls = p.Stock <= 0 ? 'stock-out' : p.Stock <= p.MinStock ? 'stock-low' : '';
  return `<span class="${cls}">Stok: ${p.Stock}</span>`;
}

function productGrid(filter) {
  const cats = orderedCategories(state.products);
  const list = state.products.filter((p) => !filter || (p.Category || 'Diğer') === filter);
  return {
    cats,
    html: `<div class="products">${list.map((p) =>
      `<button class="product" data-product="${p.Id}"><b>${esc(p.Name)}</b><span>${fmt(p.Price)}</span>${stockLabel(p)}</button>`).join('')
      || '<div class="muted">Ürün yok. Ürünler ve stok sekmesinden ekleyin.</div>'}</div>`,
  };
}

function cartLines(items, attr) {
  if (!items.length) return '<div class="muted">Henüz ürün yok.</div>';
  return items.map((i) => i.custom
    ? `<div class="cart-line extra-line">
      <span title="Ek tutar">✎ ${esc(i.name)}</span>
      <button ${attr}="${i.id}" data-delta="-1" title="Ek tutarı sil">✕</button><b></b><span></span>
      <span class="num">${fmt(i.price * i.qty)}</span></div>`
    : `<div class="cart-line">
      <span>${esc(i.name)}</span>
      <button ${attr}="${i.id}" data-delta="-1">−</button><b>${i.qty}</b><button ${attr}="${i.id}" data-delta="1">+</button>
      <span class="num">${fmt(i.price * i.qty)}</span></div>`).join('');
}

// Ek tutar: ürün olmayan, açıklamalı tutar (ör. önceki günden kalan eksik ödeme).
function extraForm(act) {
  return `<div class="extra-form"><span class="muted small">＋ Ek tutar (ürün dışı, açıklamalı)</span>
    <input name="extraName" placeholder="Açıklama (ör. Dünkü eksik ödeme - Ahmet)" maxlength="80" autocomplete="off">
    <div class="row"><input name="extraPrice" type="number" min="1" step="1" placeholder="Tutar (TL)">
    <button ${act}>Ekle</button></div></div>`;
}

function readExtra(root) {
  const name = root.querySelector('[name=extraName]').value.trim();
  const price = Number(root.querySelector('[name=extraPrice]').value) || 0;
  if (!name) { toast('Ek tutar için açıklama yazın.', true); return null; }
  if (price <= 0) { toast('Tutarı yazın.', true); return null; }
  return { name, price };
}

// Masaya / istasyona / adisyona ürün ekleme: hızlı satıştaki gibi arama ve kategori kutuları.
// back verilirse (Hesap al ekranından gelindiyse) Tamam, güncel tutarla hesaba geri döner.
function openItems(target, id, back) {
  let search = '';
  const title = target === 'station' ? station(id).name : (state.tabs.find((t) => t.id === id) || {}).label;
  const add = (productId, qty) => act('items/add', { target, id, productId, qty });
  openModal({
    title: `${esc(title)} · Ürün ekle`,
    wide: true,
    live: true,
    render: () => {
      const owner = target === 'station' ? station(id) && station(id).session : state.tabs.find((t) => t.id === id);
      if (!owner) return null;
      const items = owner.items.map((i) => ({ id: i.ProductId, name: i.Name, price: i.Price, qty: i.Qty, custom: i.Custom }));
      const button = (p) => `<button class="product" data-product="${p.Id}"><b>${esc(p.Name)}</b><span>${fmt(p.Price)}</span>${stockLabel(p)}</button>`;
      return `<div class="shop">
        <div>
          <input name="psearch" class="product-search" type="search" placeholder="Ürün ara… (Enter: ilk ürünü ekler)" autocomplete="off">
          <div class="items-scroll">${productSections(searchProducts(search), button, search)}</div>
        </div>
        <div class="cart"><b>Eklenenler</b>${cartLines(items, 'data-line')}
          <div class="cart-total"><span>Toplam</span><span>${fmt(items.reduce((a, i) => a + i.price * i.qty, 0))}</span></div>
          ${extraForm('id="extraAdd"')}
          ${back ? '<button class="primary" id="itemsBack">Tamam · Hesaba dön</button>' : '<button class="primary" data-close>Tamam</button>'}</div>
      </div>`;
    },
    bind: (box) => {
      const input = box.querySelector('[name=psearch]');
      input.value = search;
      input.oninput = () => { search = input.value; renderModal(); };
      input.onkeydown = (e) => {
        if (e.key === 'Escape' && search) { e.stopPropagation(); search = ''; input.value = ''; renderModal(); }
        if (e.key === 'Enter') {
          const first = productsInOrder(searchProducts(search))[0];
          if (first) { add(first.Id, 1); toast(`${first.Name} eklendi`); search = ''; input.value = ''; renderModal(); }
        }
      };
      box.querySelectorAll('[data-product]').forEach((b) => { b.onclick = () => add(b.dataset.product, 1); });
      const backBtn = box.querySelector('#itemsBack');
      if (backBtn) backBtn.onclick = back;
      box.querySelectorAll('[data-line]').forEach((b) => { b.onclick = () => add(b.dataset.line, Number(b.dataset.delta)); });
      box.querySelector('#extraAdd').onclick = async () => {
        const x = readExtra(box);
        if (!x) return;
        await act('items/add', { target, id, name: x.name, price: x.price }, `Ek tutar eklendi: ${x.name}`);
        const b2 = $('#modalBox');
        b2.querySelector('[name=extraName]').value = ''; b2.querySelector('[name=extraPrice]').value = '';
      };
    },
  });
}

// ---------- Hesap ve ödeme ----------

function checkoutPreview(req) {
  if (req.target === 'station') {
    const s = station(req.id).session;
    const parts = s.parts.length > 1
      ? s.parts.map((p) => `${esc(p.station || '')} ${esc(p.rateName)} ${Math.ceil(p.ms / 60000)} dk`).join(' + ')
      : `${dur(s.elapsedMs)} oynandı (${esc(s.rateName)})`;
    return { label: s.path.length > 1 ? s.path.join(' → ') : station(req.id).name, time: s.timeCost, items: s.itemsTotal, note: parts, prepaid: s.prepaid || 0,
      campaign: s.campaignFree ? `🎁 ${(s.campaigns || []).join(' / ')}: ${s.campaignFree} dk bedava (ücrete dahil edilmedi)` : '' };
  }
  if (req.target === 'tab') {
    const t = state.tabs.find((x) => x.id === req.id);
    return { label: t.label, time: 0, items: t.total, note: t.items.map((i) => `${i.Qty}× ${esc(i.Name)}`).join(', ') };
  }
  const total = req.items.reduce((a, l) => { if (l.name) return a + l.price; const p = state.products.find((x) => x.Id === l.productId); return a + (p ? p.Price * l.qty : 0); }, 0);
  return { label: 'Tezgah satışı', time: 0, items: total, note: '' };
}

// Nakit + kart: nakit tutarı girilir, kart kısmı kalan olarak hesaplanır.
function splitFields(cash, total) {
  const card = cash > 0 && cash < total ? total - cash : null;
  return `<div class="split-pay" data-total="${total}">
    <label class="field"><span>Nakit alınan (TL)</span><input name="splitCash" type="number" min="0" step="1" value="${cash || ''}" placeholder="0"></label>
    <div class="field"><span>Kartla çekilecek</span><b class="split-card">${card == null ? '—' : fmt(card)}</b></div>
  </div>`;
}

function bindSplit(box, onChange) {
  const wrap = box.querySelector('.split-pay');
  if (!wrap) return;
  const input = wrap.querySelector('[name=splitCash]');
  const total = Number(wrap.dataset.total) || 0;
  input.oninput = () => {
    const v = Math.max(0, Number(input.value) || 0);
    wrap.querySelector('.split-card').textContent = v > 0 && v < total ? fmt(total - v) : '—';
    onChange(v);
  };
}

function openCheckout(req) {
  // Tutar ekran açıldığı anda sabitlenir (süre o an durur); indirim girilip silinse de toplam zıplamaz.
  const f = { method: 'card', discount: 0, cash: 0, extra: 0, extraNote: '' };
  const p = checkoutPreview(req);
  const at = state.now || 0;
  const money2 = (n) => Math.round(n * 100) / 100;
  const totalOf = () => money2(Math.max(0, money2(Math.max(0, p.time + p.items + f.extra - f.discount)) - (p.prepaid || 0)));
  // İstasyon ve adisyonda hesap ekranından ürün eklenebilir; dönünce tutar yeniden hesaplanır.
  const canAdd = req.target === 'station' || req.target === 'tab';
  openModal({
    title: 'Hesap al',
    render: () => {
      const gross = money2(Math.max(0, p.time + p.items + f.extra - f.discount));
      const prepaid = p.prepaid || 0;
      const total = totalOf();
      return `
        <div class="muted">${esc(p.label)} · ${p.note}</div>
        ${p.campaign ? `<div class="campaign-note">${esc(p.campaign)}</div>` : ''}
        <div class="breakdown notice">
          ${p.time ? `<span>Süre ücreti</span><b>${fmtShort(p.time)}</b>` : ''}
          <span>Ürünler${canAdd ? ' <button id="addItems" title="Hesabı kapatmadan önce ürün ekle">+ Ürün ekle</button>' : ''}</span><b>${fmtShort(p.items)}</b>
          ${f.extra ? `<span>${esc(f.extraNote || 'Fazla ödeme (üstü kalsın)')}</span><b>+${fmtShort(f.extra)}</b>` : ''}
          ${f.discount ? `<span>İndirim</span><b>−${fmtShort(f.discount)}</b>` : ''}
          ${prepaid ? `<span>Peşin ödendi</span><b>−${fmtShort(prepaid)}</b>` : ''}
        </div>
        <div class="pay-amount">${fmtShort(total)}</div>
        ${prepaid && total === 0 ? `<div class="notice">Peşin ödeme hesabı karşılıyor, ek ödeme alınmayacak.${prepaid > gross ? ` Peşin ödeme ${fmt(prepaid - gross)} fazla.` : ''}</div>` : ''}
        <div class="field"><span>Ödeme şekli</span>${chips('method', total > 0 ? METHOD_OPTIONS : METHOD_OPTIONS.slice(0, 2), f.method)}</div>
        ${f.method === 'mixed' ? splitFields(f.cash, total) : ''}
        <div class="row" style="gap:12px;flex-wrap:wrap;align-items:flex-end">
          <div class="field"><span>İndirim (TL)</span><input name="discount" type="number" min="0" step="1" value="${f.discount || ''}" style="max-width:140px"></div>
          <div class="field" title="Müşteri fazla verdi ve üstünü istemedi, ya da hesaba elle tutar eklenecek. Ciroya 'Ek tutar' olarak girer."><span>Fazla ödeme / ek tutar (TL)</span><input name="extra" type="number" min="0" step="1" value="${f.extra || ''}" style="max-width:140px"></div>
          ${f.extra ? `<div class="field"><span>Açıklama</span><input name="extraNote" maxlength="80" value="${esc(f.extraNote)}" placeholder="Fazla ödeme (üstü kalsın)" style="max-width:220px"></div>` : ''}
        </div>
        <div class="footer"><button data-close>Vazgeç</button><button class="primary big" id="go">Ödemeye geç</button></div>`;
    },
    bind: (box) => {
      bindChips(box, 'method', (v) => { f.method = v; renderModal(); });
      bindSplit(box, (v) => { f.cash = v; });
      const addBtn = box.querySelector('#addItems');
      if (addBtn) addBtn.onclick = () => openItems(req.target, req.id, () => openCheckout(req));
      const d = box.querySelector('[name=discount]');
      d.onchange = () => { f.discount = money2(Math.max(0, Number(d.value) || 0)); renderModal(); };
      const ex = box.querySelector('[name=extra]');
      ex.onchange = () => { f.extra = money2(Math.max(0, Number(ex.value) || 0)); renderModal(); };
      const exNote = box.querySelector('[name=extraNote]');
      if (exNote) exNote.oninput = () => { f.extraNote = exNote.value; };
      box.querySelector('#go').onclick = async () => {
        f.discount = money2(Math.max(0, Number(d.value) || 0));
        f.extra = money2(Math.max(0, Number(ex.value) || 0));
        if (f.method === 'mixed') {
          const total = totalOf();
          if (!(f.cash > 0 && f.cash < total)) { toast(`Nakit tutarını girin (0 ile ${fmtShort(total)} arasında; kalanı kartla alınır).`, true); return; }
        }
        const payment = await act('checkout', { ...req, method: f.method, cash: f.cash || 0, discount: f.discount, extra: f.extra, extraNote: f.extraNote.trim(), at });
        if (req.target === 'quick') { Object.keys(quickCart).forEach((k) => delete quickCart[k]); quickExtras.length = 0; }
        if (payment.Status === 'done') { closeModal(); toast('Hesap kapandı (peşin ödemeyle)'); return; }
        openPayment(payment.Id);
      };
    },
  });
}

function openPayment(paymentId) {
  const pm = { mixed: false, cash: null };
  openModal({
    title: 'Ödeme',
    live: true,
    render: () => {
      const p = state.payments.find((x) => x.Id === paymentId);
      if (!p) return null;
      const sale = p.Sale;
      const method = sale.Method === 'card' ? 'Kredi kartı' : methodText(sale);
      const mixed = pm.mixed || sale.Method === 'mixed';
      let info;
      if (p.Status === 'sent') info = sale.Method === 'mixed' ? `<div class="notice">Kart kısmı (${fmt(sale.Total - sale.CashAmount)}) Ödeal POS cihazına gönderildi. <b>${fmt(sale.CashAmount)} nakit alın</b>; kart onayı gelince ödeme tamamlanır.</div>` : `<div class="notice">Tutar Ödeal POS cihazına gönderildi. Müşteri ödemeyi cihazda tamamlayınca onay gelecek.</div>`;
      else if (p.Status === 'error') info = `<div class="notice error">${esc(p.Message)}</div>`;
      else if (pm.mixed && sale.Method !== 'mixed') info = `<div class="notice">Nakit alınan tutarı girip <b>Kaydet</b>'e basın; kalanı kartla çekilir.</div>`;
      else if (sale.Method === 'mixed') info = `<div class="notice"><b>${fmt(sale.CashAmount)} nakit alın</b> ve <b>${fmt(sale.Total - sale.CashAmount)}</b> tutarını Ödeal POS'ta çekin. İkisi de tamamlanınca <b>Ödeme alındı</b>'ya basın.</div>`;
      else if (sale.Method !== 'card') info = `<div class="notice"><b>Nakit alın.</b> Parayı aldıktan sonra <b>Ödeme alındı</b>'ya basın. POS cihazı kullanılmaz.</div>`;
      else info = `<div class="notice"><b>Ödeal POS'ta bu tutarı çekin.</b> Cihazdan onay fişi çıktıktan sonra <b>Ödeme alındı</b>'ya basın.</div>`;
      return `
        <div class="muted" style="text-align:center">${esc(sale.Label)} · ${method}</div>
        <div class="pay-amount">${fmt(sale.Total)}</div>
        ${p.Status === 'sent' ? '' : `<div class="field" style="text-align:center"><span>Ödeme şekli (yanlış seçildiyse değiştirin)</span>
          ${chips('paymethod', METHOD_OPTIONS, mixed ? 'mixed' : sale.Method)}</div>
          ${mixed ? `${splitFields(pm.cash != null ? pm.cash : sale.CashAmount, sale.Total)}<div class="row" style="justify-content:center"><button id="saveSplit">Kaydet</button></div>` : ''}`}
        ${info}
        ${sale.Method !== 'cash' ? `<div class="field"><span>POS onay / fiş no (isteğe bağlı)</span><input name="posRef" style="max-width:240px"></div>` : ''}
        <div class="footer">
          <button class="danger" id="cancel">Ödemeyi iptal et</button>
          <span class="spacer"></span>
          <button data-close>Sonra</button>
          <button class="green big" id="ok">Ödeme alındı</button>
        </div>`;
    },
    bind: (box) => {
      bindChips(box, 'paymethod', (v) => {
        if (v === 'mixed') { pm.mixed = true; renderModal(); return; }
        pm.mixed = false; pm.cash = null;
        act('payment/method', { id: paymentId, method: v }, v === 'card' ? 'Ödeme şekli: Kredi kartı' : 'Ödeme şekli: Nakit');
      });
      bindSplit(box, (v) => { pm.cash = v; });
      const save = box.querySelector('#saveSplit');
      if (save) save.onclick = async () => {
        const sale = state.payments.find((x) => x.Id === paymentId).Sale;
        const cash = pm.cash != null ? pm.cash : sale.CashAmount;
        await act('payment/method', { id: paymentId, method: 'mixed', cash }, 'Ödeme şekli: Nakit + Kart');
        pm.mixed = false; pm.cash = null; renderModal();
      };
      box.querySelector('#ok').onclick = async () => {
        const p = state.payments.find((x) => x.Id === paymentId);
        if (pm.mixed && p && p.Sale.Method !== 'mixed') { toast('Önce nakit tutarını girip Kaydet\'e basın.', true); return; }
        await act('payment/confirm', { id: paymentId, posRef: (box.querySelector('[name=posRef]') || {}).value || '' }, 'Ödeme kaydedildi');
        closeModal();
      };
      box.querySelector('#cancel').onclick = async () => {
        if (!await ask('Ödeme iptal edilsin mi? Oturum/adisyon açık kalır.')) return;
        await act('payment/cancel', { id: paymentId }, 'Ödeme iptal edildi');
        closeModal();
      };
    },
  });
}

// ---------- Adisyonlar (iCafe misafirleri) ----------

function tabsView() {
  const cards = state.tabs.map((t) => `<div class="card ${t.closing ? 'closing' : 'running'}">
      <div class="card-head"><span class="card-name">${esc(t.label)}</span><span class="status">${t.closing ? 'Ödeme bekleniyor' : timeOf(t.createdAt) + "'den beri"}</span></div>
      ${t.pcName && t.pcName !== t.label ? `<div class="muted">iCafe PC: ${esc(t.pcName)}</div>` : ''}
      <div class="lines">${t.items.map((i) => `${i.Qty}× ${esc(i.Name)} <span class="muted">(${fmt(i.Price * i.Qty)})</span>`).join('<br>') || 'Boş adisyon'}</div>
      <div class="money"><span class="total">Toplam</span><b class="total">${fmt(t.total)}</b></div>
      <div class="actions" style="grid-template-columns: 1fr 1fr">
        <button data-act="tab-items" data-id="${t.id}" ${t.closing ? 'disabled' : ''}>Ürün ekle</button>
        <button class="danger" data-act="tab-delete" data-id="${t.id}" ${t.closing ? 'disabled' : ''}>Sil</button>
      </div>
      ${t.closing
        ? `<button class="primary big" data-act="pay-open" data-kind="tab" data-id="${t.id}">Ödemeyi tamamla / iptal et</button>`
        : `<button class="primary big" data-act="tab-checkout" data-id="${t.id}" ${!t.items.length ? 'disabled' : ''}>Hesap al · ${fmt(t.total)}</button>`}
    </div>`).join('');
  return `<div class="row"><h2>Adisyonlar</h2><span class="spacer"></span><button class="primary" data-act="tab-new">+ Yeni adisyon</button></div>
    <p class="muted">İstasyona bağlı olmayan müşteriler için (masa, bekleyen arkadaş, iCafe'den açılmış PC'ler). Bu uygulamadan başlatılan PC ve PlayStation oturumlarında ürünü doğrudan istasyon kartındaki "Ürün" düğmesinden ekleyin.</p>
    ${cards ? `<div class="grid">${cards}</div>` : '<div class="empty">Açık adisyon yok.</div>'}`;
}

function openNewTab() {
  const f = { pcName: '', pcs: null, error: '' };
  if (state.icafeEnabled) {
    api('icafe/pcs').then((pcs) => { f.pcs = pcs; if (modal) renderModal(); })
      .catch((e) => { f.error = e.message; if (modal) renderModal(); });
  }
  openModal({
    title: 'Yeni adisyon',
    render: () => {
      let pcs = '';
      if (state.icafeEnabled) {
        if (f.error) pcs = `<div class="notice error">${esc(f.error)}</div>`;
        else if (!f.pcs) pcs = '<p class="muted">iCafe PC listesi yükleniyor…</p>';
        else pcs = chips('pc', f.pcs.map((p) => ({ value: p.name, label: `${esc(p.name)}${p.inUse ? ' ● ' + esc(p.member || 'dolu') : ''}` })), f.pcName);
      }
      return `
        ${state.icafeEnabled ? `<div class="field"><span>iCafe PC (● kullanımda)</span>${pcs}</div>` : '<p class="muted">iCafeCloud bağlantısı açılınca PC listesi burada görünür.</p>'}
        <div class="field"><span>Ad / not (ör. PC-12 misafir, Ahmet)</span><input name="label" placeholder="${esc(f.pcName)}"></div>
        <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Aç ve ürün ekle</button></div>`;
    },
    bind: (box) => {
      bindChips(box, 'pc', (v) => { f.pcName = v; box.querySelector('[name=label]').placeholder = v; });
      box.querySelector('#go').onclick = async () => {
        const tab = await act('tab/create', { label: box.querySelector('[name=label]').value, pcName: f.pcName });
        openItems('tab', tab.Id);
      };
    },
  });
}

// ---------- Hızlı satış ----------

// ---------- Ürün kategorileri: sıra ve arama ----------

const productCat = (p) => p.Category || 'Diğer';
// Ayarlardaki sıra (Yiyecek, İçecek, Oyuncak…); listede olmayan kategoriler alfabetik olarak sona.
function orderedCategories(products) {
  const order = (state && state.categoryOrder) || [];
  const key = (c) => c.toLocaleLowerCase('tr');
  const rank = (c) => { const i = order.findIndex((o) => key(o) === key(c)); return i < 0 ? 999 : i; };
  return [...new Set(products.map(productCat))].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b, 'tr'));
}
// Aramada Türkçe harf ve büyük/küçük harf farkı önemsenmez ("cikolata" → "Çikolatalı Gofret").
const searchKey = (s) => (s || '').toLocaleLowerCase('tr').replace(/[çğıöşü]/g, (c) => ({ ç: 'c', ğ: 'g', ı: 'i', ö: 'o', ş: 's', ü: 'u' }[c]));
let quickSearch = '';

function quickProducts() { return searchProducts(quickSearch); }

// Kategori içindeki alt kategoriler: ayarlardaki sırayla, listede olmayanlar alfabetik; alt kategorisizler en üstte ('').
function orderedSubcategories(products) {
  const order = (state && state.subcategoryOrder) || [];
  const key = (c) => c.toLocaleLowerCase('tr');
  const rank = (c) => { if (!c) return -1; const i = order.findIndex((o) => key(o) === key(c)); return i < 0 ? 999 : i; };
  return [...new Set(products.map((p) => p.Subcategory || ''))].sort((a, b) => rank(a) - rank(b) || a.localeCompare(b, 'tr'));
}

const productButton = (p) => `<button class="product" data-act="quick-add" data-id="${p.Id}"><b>${esc(p.Name)}</b><span>${fmt(p.Price)}</span>${stockLabel(p)}</button>`;

// Arama: ad, kategori ve alt kategoride; Türkçe harf / büyük-küçük farkı önemsiz.
function searchProducts(text) {
  const q = searchKey((text || '').trim());
  return state.products.filter((p) => !q || searchKey(p.Name).includes(q) || searchKey(productCat(p)).includes(q) || searchKey(p.Subcategory).includes(q));
}

// Ekranda görünen sırayla ürünler (kategori → alt kategori → ad): Enter ile eklenecek ilk ürün için.
function productsInOrder(list) {
  return orderedCategories(state.products).flatMap((c) => {
    const ps = list.filter((p) => productCat(p) === c);
    return orderedSubcategories(ps).flatMap((sc) => ps.filter((p) => (p.Subcategory || '') === sc).sort((a, b) => a.Name.localeCompare(b.Name, 'tr')));
  });
}

// Kategori kutuları + alt başlıklar (hızlı satış ve masaya/adisyona ürün ekleme ortak).
function productSections(list, button, search) {
  const colors = productCatColors();
  return orderedCategories(state.products).map((c) => {
    const ps = list.filter((p) => productCat(p) === c);
    if (!ps.length) return '';
    const body = orderedSubcategories(ps).map((sc) => {
      const items = ps.filter((p) => (p.Subcategory || '') === sc).sort((a, b) => a.Name.localeCompare(b.Name, 'tr'));
      // Küçük alt gruplar yan yana dizilir (ekran uzamasın).
      return `<div class="sub-group">${sc ? `<div class="sub-head">${esc(sc)} <span class="muted">${items.length}</span></div>` : '<div class="sub-head muted">Diğer</div>'}
        <div class="sub-products">${items.map(button).join('')}</div></div>`;
    }).join('');
    return `<section class="cat-box" style="--cat:${colors(c)}">
      <h3><span class="swatch" style="background:${colors(c)}"></span>${esc(c)} <span class="muted">${ps.length}</span></h3>
      <div class="sub-groups">${body}</div>
    </section>`;
  }).join('') || `<div class="empty">${search ? `"${esc(search)}" ile eşleşen ürün yok.` : 'Ürün yok. Ürün ve Stok ekranından ekleyin.'}</div>`;
}

function quickView() {
  const sections = productSections(quickProducts(), productButton, quickSearch);
  const products = Object.entries(quickCart).map(([id, qty]) => {
    const p = state.products.find((x) => x.Id === id);
    return p ? { id, name: p.Name, price: p.Price, qty } : null;
  }).filter(Boolean);
  const items = products.concat(quickExtras.map((x) => ({ ...x, qty: 1, custom: true })));
  const total = items.reduce((a, i) => a + i.price * i.qty, 0);
  return `<div class="row quick-head"><h2>Hızlı satış</h2>
      <input id="quickSearch" type="search" placeholder="Ürün ara… (Enter: ilk ürünü ekler, Esc: temizler)" value="${esc(quickSearch)}" autocomplete="off">
      <span class="spacer"></span><button data-act="cat-order" title="Kategorilerin ekrandaki sırasını değiştir">⇅ Kategori sırası</button></div>
    <div class="shop">
      <div>${sections}</div>
      <div class="cart"><b>Sepet</b>${cartLines(items, 'data-qline').replace(/data-qline="([^"]+)" data-delta="-1"/g, 'data-act="quick-dec" data-id="$1"').replace(/data-qline="([^"]+)" data-delta="1"/g, 'data-act="quick-add" data-id="$1"')}
        <div class="cart-total"><span>Toplam</span><span>${fmt(total)}</span></div>
        <div class="row"><button data-act="quick-clear" ${items.length ? '' : 'disabled'}>Temizle</button><span class="spacer"></span>
        <button class="primary big" data-act="quick-checkout" ${items.length ? '' : 'disabled'}>Hesap al</button></div>
        <button data-act="quick-staff" ${products.length ? '' : 'disabled'} title="Ücret alınmaz, yalnızca stoktan düşer">Personel tüketimi (ücretsiz)</button>
        ${extraForm('data-act="quick-extra"')}
      </div>
    </div>`;
}
// Hızlı satış araması.
$('#view').addEventListener('input', (e) => {
  if (view !== 'quick' || e.target.id !== 'quickSearch') return;
  quickSearch = e.target.value;
  renderView();
});
$('#view').addEventListener('keydown', (e) => {
  if (view !== 'quick' || e.target.id !== 'quickSearch') return;
  if (e.key === 'Escape') { quickSearch = ''; renderView(); }
  if (e.key === 'Enter') {
    // Listede ilk görünen ürün sepete eklenir (kategori sırasıyla).
    const first = productsInOrder(quickProducts())[0];
    if (first) { quickCart[first.Id] = (quickCart[first.Id] || 0) + 1; quickSearch = ''; renderView(); toast(`${first.Name} sepete eklendi`); }
  }
});

// Kategori sırası: yukarı/aşağı ile düzenlenir, hızlı satış ve ürün ekleme ekranlarında bu sırayla görünür.
function openCategoryOrder() {
  const cats = orderedCategories(state.products);
  // Her kategorinin alt kategorileri kendi içinde sıralanır.
  const subs = {};
  cats.forEach((c) => { subs[c] = orderedSubcategories(state.products.filter((p) => productCat(p) === c)).filter(Boolean); });
  const arrows = (attr, i, n) => `<button class="mini" ${attr} data-i="${i}" data-dir="-1" ${i === 0 ? 'disabled' : ''} title="Yukarı">▲</button>
    <button class="mini" ${attr} data-i="${i}" data-dir="1" ${i === n - 1 ? 'disabled' : ''} title="Aşağı">▼</button>`;
  const swap = (arr, i, j) => { [arr[i], arr[j]] = [arr[j], arr[i]]; };
  openModal({
    title: 'Kategori ve alt kategori sırası',
    render: () => `
      <p class="muted">Hızlı satış ekranında kategoriler ve içlerindeki alt başlıklar bu sırayla görünür.</p>
      <div class="order-list">${cats.map((c, i) => `
        <div class="order-row"><span class="bar-rank">${i + 1}</span><b>${esc(c)}</b><span class="spacer"></span>${arrows('data-cat', i, cats.length)}</div>
        ${subs[c].map((sc, k) => `<div class="order-row sub"><span class="muted">↳</span>${esc(sc)}<span class="spacer"></span>${arrows(`data-sub="${esc(c)}"`, k, subs[c].length)}</div>`).join('')}`).join('')}</div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Kaydet</button></div>`,
    bind: (box) => {
      box.querySelectorAll('[data-cat]').forEach((b) => {
        b.onclick = () => { const i = Number(b.dataset.i); swap(cats, i, i + Number(b.dataset.dir)); renderModal(); };
      });
      box.querySelectorAll('[data-sub]').forEach((b) => {
        b.onclick = () => { const arr = subs[b.dataset.sub], i = Number(b.dataset.i); swap(arr, i, i + Number(b.dataset.dir)); renderModal(); };
      });
      box.querySelector('#go').onclick = async () => {
        // Ekrandaki alt kategoriler önce, şu an ürünü olmayan eski kayıtlar sonda (sıraları kaybolmasın).
        const shown = cats.flatMap((c) => subs[c]);
        const subOrder = [...shown, ...((state.subcategoryOrder || []).filter((s) => !shown.includes(s)))];
        await act('products/category-order', { order: cats, subOrder }, 'Sıra kaydedildi');
        closeModal();
      };
    },
  });
}

// Personel tüketimi: sepetteki ürünler ücretsiz olarak stoktan düşer. Son kullanılan adlar bu cihazda hatırlanır.
function openStaff() {
  const items = Object.entries(quickCart).map(([productId, qty]) => ({ productId, qty }));
  const names = (() => { try { return JSON.parse(localStorage.getItem('playcafe.staffNames') || '[]'); } catch (e) { return []; } })();
  const summary = items.map((i) => `${i.qty}× ${esc((state.products.find((p) => p.Id === i.productId) || {}).Name || '')}`).join(', ');
  openModal({
    title: 'Personel tüketimi',
    render: () => `
      <p class="muted">${summary}<br>Ücret alınmaz, ciroya yazılmaz; yalnızca stoktan düşer ve raporda personel tüketimi olarak görünür.</p>
      ${names.length ? chips('staffName', names.map((n) => ({ value: n, label: esc(n) })), null) : ''}
      <div class="field"><span>Personel adı</span><input name="staff" value="${esc(names[0] || '')}" style="max-width:260px"></div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Stoktan düş</button></div>`,
    bind: (box) => {
      const input = box.querySelector('[name=staff]');
      bindChips(box, 'staffName', (n) => { input.value = n; });
      box.querySelector('#go').onclick = async () => {
        const staff = input.value.trim();
        if (!staff) { input.focus(); return; }
        await act('stock/staff', { staff, items }, `Personel tüketimi kaydedildi: ${staff}`);
        try { localStorage.setItem('playcafe.staffNames', JSON.stringify([staff, ...names.filter((n) => n !== staff)].slice(0, 8))); } catch (e) { }
        Object.keys(quickCart).forEach((k) => delete quickCart[k]);
        closeModal();
        renderView();
      };
    },
  });
}

// ---------- Şifre kasası ----------

const vaultState = { token: null, entries: [], filter: '', shown: {}, exists: false };

async function vaultCall(route, body = {}) {
  try { return await api('vault/' + route, body); } catch (e) {
    if (/kilitli/i.test(e.message)) { vaultState.token = null; vaultState.shown = {}; if (view === 'vault') renderVault(); }
    throw e;
  }
}

async function loadVault() {
  const el = $('#view');
  try {
    const st = await vaultCall('status');
    vaultState.exists = st.exists;
    if (!st.unlocked) vaultState.token = null;
    if (vaultState.token) vaultState.entries = await vaultCall('list');
  } catch (e) { el.innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  if (view === 'vault') renderVault();
}

function renderVault() {
  const el = $('#view');
  if (!vaultState.token) {
    const setup = !vaultState.exists;
    el.innerHTML = `
      <div class="vault-lock">
        <h2>🔒 Şifre kasası</h2>
        ${setup ? `<p class="muted">Önemli platform ve hesap bilgilerini burada şifreli saklayın. Önce bir <b>ana parola</b> belirleyin (en az 8 karakter).</p>
          <div class="notice error">Ana parola hiçbir yerde saklanmaz. <b>Unutulursa kayıtlar kurtarılamaz.</b> Güvenli bir yere not edin.</div>` :
          `<p class="muted">Kayıtları görmek için ana parolayı girin. Kasa 5 dakika işlem yapılmazsa kendiliğinden kilitlenir.</p>`}
        <form id="vaultForm" autocomplete="off">
          <div class="field"><span>Ana parola</span><input type="password" name="p1" autocomplete="${setup ? 'new-password' : 'current-password'}" autofocus></div>
          ${setup ? '<div class="field"><span>Ana parola (tekrar)</span><input type="password" name="p2" autocomplete="new-password"></div>' : ''}
          <div class="footer"><button class="primary big" type="submit">${setup ? 'Kasayı oluştur' : 'Kilidi aç'}</button></div>
        </form>
      </div>`;
    $('#vaultForm').onsubmit = async (e) => {
      e.preventDefault();
      const f = e.target;
      if (setup && f.p1.value !== f.p2.value) { toast('Parolalar aynı değil', true); return; }
      try {
        const r = await vaultCall(setup ? 'setup' : 'unlock', { password: f.p1.value });
        f.p1.value = ''; if (f.p2) f.p2.value = '';
        vaultState.token = r.token;
        loadVault();
      } catch (err) { toast(err.message, true); f.p1.select(); }
    };
    setTimeout(() => { const i = el.querySelector('[name=p1]'); if (i) i.focus(); }, 0);
    return;
  }
  const q = vaultState.filter.toLocaleLowerCase('tr');
  const list = vaultState.entries.filter((x) => !q || [x.title, x.category, x.username, x.url, x.note].some((v) => (v || '').toLocaleLowerCase('tr').includes(q)));
  const link = (u) => (/^https?:\/\//i.test(u || '') ? `<a href="${esc(u)}" target="_blank" rel="noopener noreferrer">${esc(u.replace(/^https?:\/\//i, ''))}</a>` : esc(u || ''));
  el.innerHTML = `
    <div class="row"><h2>🔓 Şifre kasası</h2><span class="spacer"></span>
      <input id="vaultSearch" placeholder="Ara…" value="${esc(vaultState.filter)}" style="max-width:220px">
      <button data-vault="change">Ana parolayı değiştir</button>
      <button data-vault="lock">Kilitle</button>
      <button data-vault="import">Toplu ekle</button>
      <button class="primary" data-vault="new">+ Yeni kayıt</button></div>
    <div class="section table-wrap"><table>
      <thead><tr><th>Platform / hesap</th><th>Kategori</th><th>Kullanıcı adı</th><th>Şifre</th><th>Not</th><th></th></tr></thead>
      <tbody>${list.map((x) => `<tr>
        <td><b>${esc(x.title)}</b>${x.url ? `<div class="muted small">${link(x.url)}</div>` : ''}</td>
        <td class="muted">${esc(x.category || '')}</td>
        <td>${x.username ? `<span class="mono">${esc(x.username)}</span> <button class="mini" data-vault="copy-user" data-id="${esc(x.id)}" title="Kopyala">⧉</button>` : ''}</td>
        <td style="white-space:nowrap">${x.hasPassword ? `<span class="mono">${vaultState.shown[x.id] !== undefined ? esc(vaultState.shown[x.id]) : '••••••••'}</span>
          <button class="mini" data-vault="show" data-id="${esc(x.id)}">${vaultState.shown[x.id] !== undefined ? 'Gizle' : 'Göster'}</button>
          <button class="mini" data-vault="copy-pass" data-id="${esc(x.id)}" title="Kopyala">⧉</button>` : '<span class="muted">—</span>'}</td>
        <td class="muted" style="max-width:260px;white-space:pre-wrap">${esc(x.note || '')}</td>
        <td style="white-space:nowrap"><button data-vault="edit" data-id="${esc(x.id)}">Düzenle</button> <button class="danger" data-vault="delete" data-id="${esc(x.id)}">Sil</button></td>
      </tr>`).join('') || `<tr><td colspan="6" class="muted">${vaultState.entries.length ? 'Aramaya uyan kayıt yok.' : 'Henüz kayıt yok. "+ Yeni kayıt" ile ekleyin.'}</td></tr>`}</tbody></table></div>
    <p class="muted small">Kopyalanan şifre 30 saniye sonra panodan silinir. Kayıtlar data\\vault.dat içinde şifreli durur; yedek alırken bu dosyayı da alın.</p>`;
  const search = $('#vaultSearch');
  search.oninput = () => { vaultState.filter = search.value; const pos = search.selectionStart; renderVault(); const s2 = $('#vaultSearch'); s2.focus(); s2.setSelectionRange(pos, pos); };
}

async function copyText(text) {
  try { await navigator.clipboard.writeText(text); } catch (e) {
    const t = document.createElement('textarea'); t.value = text; document.body.appendChild(t); t.select();
    document.execCommand('copy'); t.remove();
  }
}

let clipTimer;
$('#view').addEventListener('click', async (e) => {
  if (view !== 'vault') return;
  const b = e.target.closest('[data-vault]');
  if (!b) return;
  const id = b.dataset.id;
  const entry = vaultState.entries.find((x) => x.id === id);
  try {
    switch (b.dataset.vault) {
      case 'lock': await vaultCall('lock'); vaultState.token = null; vaultState.shown = {}; renderVault(); break;
      case 'new': openVaultEntry(null); break;
      case 'edit': openVaultEntry(entry); break;
      case 'delete':
        if (!await ask(`"${entry.title}" kaydı silinsin mi? Bu işlem geri alınamaz.`)) return;
        await vaultCall('delete', { id }); toast('Kayıt silindi'); loadVault(); break;
      case 'copy-user': await copyText(entry.username); toast('Kullanıcı adı kopyalandı'); break;
      case 'show':
        if (vaultState.shown[id] !== undefined) delete vaultState.shown[id];
        else vaultState.shown[id] = (await vaultCall('reveal', { id })).password;
        renderVault(); break;
      case 'copy-pass': {
        const p = (await vaultCall('reveal', { id })).password;
        await copyText(p);
        toast('Şifre kopyalandı (30 sn sonra panodan silinecek)');
        clearTimeout(clipTimer);
        clipTimer = setTimeout(() => copyText(' '), 30000);
        break;
      }
      case 'change': openVaultChange(); break;
      case 'import': openVaultImport(); break;
    }
  } catch (err) { toast(err.message, true); }
});

function randomPassword(n = 16) {
  const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*?-_';
  const a = new Uint32Array(n); crypto.getRandomValues(a);
  return Array.from(a, (x) => chars[x % chars.length]).join('');
}

function openVaultEntry(entry) {
  const cats = [...new Set(vaultState.entries.map((x) => x.category).filter(Boolean))];
  openModal({
    title: entry ? `${esc(entry.title)} · Düzenle` : 'Yeni kayıt',
    render: () => `
      <form id="ve" autocomplete="off">
        <div class="field"><span>Platform / hesap adı *</span><input name="title" value="${esc(entry ? entry.title : '')}" placeholder="ör. iCafeCloud paneli"></div>
        <div class="field"><span>Kategori</span><input name="category" list="vaultCats" value="${esc(entry ? entry.category : '')}" placeholder="ör. Oyun, Banka, Sosyal medya">
          <datalist id="vaultCats">${cats.map((c) => `<option value="${esc(c)}">`).join('')}</datalist></div>
        <div class="field"><span>Adres (URL)</span><input name="url" value="${esc(entry ? entry.url : '')}" placeholder="https://"></div>
        <div class="field"><span>Kullanıcı adı / e-posta</span><input name="username" autocomplete="off" value="${esc(entry ? entry.username : '')}"></div>
        <div class="field"><span>Şifre${entry && entry.hasPassword ? ' (değiştirmek için yazın, boş bırakılırsa aynı kalır)' : ''}</span>
          <div class="row"><input name="password" type="password" autocomplete="new-password" style="flex:1">
          <button type="button" id="pwShow">Göster</button><button type="button" id="pwGen">Üret</button></div></div>
        <div class="field"><span>Not</span><textarea name="note" rows="3">${esc(entry ? entry.note : '')}</textarea></div>
        <div class="footer"><button type="button" data-close>Vazgeç</button><button class="primary" type="submit">Kaydet</button></div>
      </form>`,
    bind: (box) => {
      const f = box.querySelector('#ve');
      box.querySelector('#pwShow').onclick = () => { f.password.type = f.password.type === 'password' ? 'text' : 'password'; };
      box.querySelector('#pwGen').onclick = () => { f.password.value = randomPassword(); f.password.type = 'text'; };
      f.onsubmit = async (e) => {
        e.preventDefault();
        try {
          await vaultCall('save', {
            id: entry ? entry.id : '', title: f.title.value, category: f.category.value, url: f.url.value,
            username: f.username.value, password: f.password.value, note: f.note.value,
          });
          if (entry) delete vaultState.shown[entry.id];
          closeModal(); toast('Kaydedildi'); loadVault();
        } catch (err) { toast(err.message, true); }
      };
    },
  });
}

// ---------- Şifre kasası: toplu içe aktarma ----------
// Desteklenen biçimler (satır başına bir kayıt):
//   Ad;Kullanıcı;Şifre;Kategori;Adres;Not   (ayraç: sekme, ; | veya , olabilir; Excel'den kopyalanan satırlar sekmelidir)
// İlk satır başlık olabilir (ör. "Ad;Şifre;Kullanıcı"), o zaman sütun sırası başlıktan okunur.
// Ya da boş satırla ayrılmış bloklar:
//   Steam
//   Kullanıcı: abc
//   Şifre: 123
const VAULT_FIELDS = [
  ['title', /^(ad|adı|isim|platform|hesap|başlık|baslik|title|name|site adı)$/],
  ['username', /^(kullanıcı|kullanici|kullanıcı ?adı|kullanici ?adi|kullanıcı adı \/ e-posta|user|username|login|e-?posta|eposta|e-?mail|mail|hesap adı|id)$/],
  ['password', /^(şifre|sifre|parola|password|pass|pwd|pw)$/],
  ['category', /^(kategori|category|grup|tür|tur)$/],
  ['url', /^(adres|url|site|link|web|web sitesi|website)$/],
  ['note', /^(not|notlar|note|notes|açıklama|aciklama)$/],
];
const VAULT_ORDER = ['title', 'username', 'password', 'category', 'url', 'note'];

function vaultFieldOf(label) {
  const l = label.trim().toLocaleLowerCase('tr').replace(/\s+/g, ' ');
  const f = VAULT_FIELDS.find(([, re]) => re.test(l));
  return f ? f[0] : null;
}

function parseVaultText(text) {
  const lines = text.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n').split('\n');
  const labelRe = /^\s*([^:=\t;|,]{1,25}?)\s*[:=]\s*(.*)$/;
  const labeled = lines.filter((l) => { const m = l.match(labelRe); return m && vaultFieldOf(m[1]); }).length;
  const rows = [];
  if (labeled >= 2 && labeled * 3 >= lines.filter((l) => l.trim()).length) {
    // Blok biçimi: boş satırla ayrılmış "Etiket: değer" grupları.
    let cur = null;
    const flush = () => { if (cur) rows.push(cur); cur = null; };
    for (const raw of lines) {
      const l = raw.trim();
      if (!l) { flush(); continue; }
      const m = l.match(labelRe);
      const field = m && vaultFieldOf(m[1]);
      if (!cur) cur = { title: '', username: '', password: '', category: '', url: '', note: '' };
      if (field) {
        // Aynı alan ikinci kez gelirse yeni kayıt başlamış sayılır (boş satır konmamışsa).
        if (cur[field] && field !== 'note') { flush(); cur = { title: '', username: '', password: '', category: '', url: '', note: '' }; }
        cur[field] = field === 'note' && cur.note ? cur.note + '\n' + m[2].trim() : m[2].trim();
      } else if (!cur.title) cur.title = l.replace(/[:\-–]+$/, '').trim();
      else if (/^(https?:\/\/|www\.)/i.test(l) && !cur.url) cur.url = l;
      else { flush(); cur = { title: l.replace(/[:\-–]+$/, '').trim(), username: '', password: '', category: '', url: '', note: '' }; }
    }
    flush();
    return rows;
  }
  // Satır biçimi: en çok satırda geçen ayraç seçilir.
  const data = lines.filter((l) => l.trim() && !/^\s*(#|\/\/)/.test(l));
  if (!data.length) return rows;
  const delim = ['\t', ';', '|', ','].map((d) => [d, data.filter((l) => l.includes(d)).length])
    .sort((a, b) => b[1] - a[1])[0];
  const sep = delim[1] ? delim[0] : null;
  const split = (l) => (sep ? l.split(sep) : [l]).map((c) => c.trim().replace(/^"(.*)"$/, '$1'));
  let order = VAULT_ORDER;
  const head = split(data[0]).map(vaultFieldOf);
  if (head.filter(Boolean).length >= 2) { order = head; data.shift(); }
  for (const l of data) {
    const cells = split(l);
    const r = { title: '', username: '', password: '', category: '', url: '', note: '' };
    cells.forEach((c, i) => {
      const f = order[i];
      if (f) r[f] = c;
      else if (c) r.note = r.note ? r.note + ' ' + c : c; // fazla sütunlar nota eklenir
    });
    // Başlıkta ad yoksa adres ya da kullanıcı adı ad olarak kullanılır.
    if (!r.title) r.title = (r.url || '').replace(/^https?:\/\//i, '').replace(/\/.*$/, '');
    rows.push(r);
  }
  return rows;
}

function readTextFile(file) {
  const read = (enc) => new Promise((res, rej) => {
    const fr = new FileReader();
    fr.onload = () => res(fr.result); fr.onerror = () => rej(fr.error);
    fr.readAsText(file, enc);
  });
  // Not Defteri'nin eski "ANSI" kayıtları Türkçe karakterlerde bozulmasın.
  return read('utf-8').then((t) => (t.includes('\uFFFD') ? read('windows-1254') : t));
}

function openVaultImport() {
  const st = { rows: null, keep: [], category: '', show: false };
  const key = (r) => `${(r.title || '').trim().toLocaleLowerCase('tr')}\n${(r.username || '').trim().toLocaleLowerCase('tr')}`;
  const existing = new Set(vaultState.entries.map(key));
  const problem = (r, i) => {
    if (!r.title.trim()) return 'Ad yok';
    if (existing.has(key(r))) return 'Zaten kayıtlı';
    if (st.rows.slice(0, i).some((x) => key(x) === key(r))) return 'Listede tekrar';
    if (!r.password) return 'Şifre yok';
    return '';
  };
  const blocking = (p) => p && p !== 'Şifre yok';
  openModal({
    title: 'Toplu kayıt ekle',
    wide: true,
    render: () => {
      if (!st.rows) return `
        <p class="muted small" style="margin-top:0">Kayıtları aşağıya yapıştırın ya da bir .txt dosyası seçin. Her satır bir kayıt:
          <span class="mono">Ad;Kullanıcı adı;Şifre;Kategori;Adres;Not</span> (sadece ilk üçü de yeter).
          Ayraç olarak noktalı virgül, sekme (Excel'den kopyalama), | ya da virgül olabilir. İlk satır başlıksa (ör. <span class="mono">Ad;Şifre;Kullanıcı</span>) sütun sırası ondan okunur.
          Ayrıca boş satırla ayrılmış <span class="mono">Kullanıcı: …</span> / <span class="mono">Şifre: …</span> blokları da olur.</p>
        <div class="field"><textarea id="viText" rows="12" class="mono" spellcheck="false" placeholder="Steam;oyuncu01;Sifre123;Oyun&#10;Instagram;alpstation;Gizli456;Sosyal medya&#10;&#10;ya da:&#10;&#10;Netflix&#10;Kullanıcı: kafe@ornek.com&#10;Şifre: abc123"></textarea></div>
        <div class="row" style="gap:8px;align-items:center">
          <input type="file" id="viFile" accept=".txt,.csv,text/plain" hidden><button type="button" id="viPick">.txt dosyası seç…</button>
          <span class="muted small" id="viFileName"></span></div>
        <div class="footer"><button type="button" data-close>Vazgeç</button><button class="primary" type="button" id="viParse">Önizle</button></div>`;
      const probs = st.rows.map(problem);
      const chosen = st.keep.filter((k, i) => k && !blocking(probs[i])).length;
      return `
        <p class="muted small" style="margin-top:0">${st.rows.length} satır okundu. İşareti kaldırdığınız satırlar eklenmez; "Zaten kayıtlı" ve "Ad yok" olanlar atlanır.</p>
        <div class="field"><span>Kategorisi boş olanlara</span><input id="viCat" list="vaultCats" value="${esc(st.category)}" placeholder="ör. Oyun (isteğe bağlı)" style="max-width:260px">
          <label class="small" style="margin-left:12px"><input type="checkbox" id="viShow" ${st.show ? 'checked' : ''}> Şifreleri göster (doğru bölündü mü kontrol için)</label>
          <datalist id="vaultCats">${[...new Set(vaultState.entries.map((x) => x.category).filter(Boolean))].map((c) => `<option value="${esc(c)}">`).join('')}</datalist></div>
        <div class="items-scroll" style="max-height:50vh;overflow:auto"><table><thead><tr><th></th><th>Ad</th><th>Kullanıcı adı</th><th>Şifre</th><th>Kategori</th><th>Adres</th><th>Not</th><th></th></tr></thead><tbody>
        ${st.rows.map((r, i) => `<tr${blocking(probs[i]) ? ' class="muted"' : ''}>
          <td><input type="checkbox" data-vi="${i}" ${st.keep[i] && !blocking(probs[i]) ? 'checked' : ''} ${blocking(probs[i]) ? 'disabled' : ''}></td>
          <td>${esc(r.title)}</td><td class="mono">${esc(r.username)}</td>
          <td class="mono">${r.password ? (st.show ? esc(r.password) : '•'.repeat(Math.min(r.password.length, 10))) : '<span class="muted">—</span>'}</td>
          <td>${esc(r.category || st.category)}</td><td class="small">${esc(r.url)}</td><td class="small">${esc(r.note)}</td>
          <td class="small" style="white-space:nowrap">${probs[i] ? `<span style="color:${blocking(probs[i]) ? 'var(--red)' : 'var(--yellow)'}">${probs[i]}</span>` : ''}</td></tr>`).join('')}
        </tbody></table></div>
        <div class="footer"><button type="button" id="viBack">Geri</button><button type="button" data-close>Vazgeç</button>
          <button class="primary" type="button" id="viGo" ${chosen ? '' : 'disabled'}>${chosen} kaydı ekle</button></div>`;
    },
    bind: (box) => {
      if (!st.rows) {
        const ta = box.querySelector('#viText');
        if (st.text) ta.value = st.text;
        box.querySelector('#viPick').onclick = () => box.querySelector('#viFile').click();
        box.querySelector('#viFile').onchange = async (e) => {
          const file = e.target.files[0];
          if (!file) return;
          try {
            ta.value = await readTextFile(file);
            box.querySelector('#viFileName').textContent = file.name;
          } catch (err) { toast('Dosya okunamadı', true); }
        };
        box.querySelector('#viParse').onclick = () => {
          st.text = ta.value;
          const rows = parseVaultText(ta.value);
          if (!rows.length) { toast('Okunacak kayıt bulunamadı', true); return; }
          st.rows = rows; st.keep = rows.map(() => true);
          renderModal();
        };
        return;
      }
      box.querySelector('#viCat').oninput = (e) => {
        st.category = e.target.value;
        box.querySelectorAll('tbody tr').forEach((tr, i) => { if (!st.rows[i].category) tr.children[4].textContent = st.category; });
      };
      box.querySelectorAll('[data-vi]').forEach((c) => {
        c.onchange = () => { st.keep[+c.dataset.vi] = c.checked; renderModal(); };
      });
      box.querySelector('#viShow').onchange = (e) => { st.show = e.target.checked; renderModal(); };
      box.querySelector('#viBack').onclick = () => { st.rows = null; renderModal(); };
      box.querySelector('#viGo').onclick = async (e) => {
        const probs = st.rows.map(problem);
        const items = st.rows.filter((r, i) => st.keep[i] && !blocking(probs[i]))
          .map((r) => ({ ...r, category: r.category || st.category.trim() }));
        e.target.disabled = true;
        try {
          const r = await vaultCall('import', { items });
          closeModal();
          toast(`${r.added} kayıt eklendi${r.skipped ? `, ${r.skipped} atlandı` : ''}`);
          loadVault();
        } catch (err) { e.target.disabled = false; toast(err.message, true); }
      };
    },
  });
}

function openVaultChange() {
  openModal({
    title: 'Ana parolayı değiştir',
    render: () => `
      <form id="vc" autocomplete="off">
        <div class="field"><span>Mevcut ana parola</span><input type="password" name="old" autocomplete="current-password"></div>
        <div class="field"><span>Yeni ana parola (en az 8 karakter)</span><input type="password" name="p1" autocomplete="new-password"></div>
        <div class="field"><span>Yeni ana parola (tekrar)</span><input type="password" name="p2" autocomplete="new-password"></div>
        <div class="footer"><button type="button" data-close>Vazgeç</button><button class="primary" type="submit">Değiştir</button></div>
      </form>`,
    bind: (box) => {
      const f = box.querySelector('#vc');
      f.onsubmit = async (e) => {
        e.preventDefault();
        if (f.p1.value !== f.p2.value) { toast('Yeni parolalar aynı değil', true); return; }
        try {
          const r = await vaultCall('change', { old: f.old.value, new: f.p1.value });
          vaultState.token = r.token;
          closeModal(); toast('Ana parola değiştirildi');
        } catch (err) { toast(err.message, true); }
      };
    },
  });
}

// ---------- Rapor ----------

// ---------- Tarih aralığı (Raporlar ve Dashboard ortak) ----------

const isoDay = (d) => d.toLocaleDateString('sv-SE');
const addDays = (d, n) => { const x = new Date(d); x.setDate(x.getDate() + n); return x; };
// İş günü: gece 00:00 ile gün başlangıç saati (Ayarlar > Genel, varsayılan 06:00) arası önceki güne sayılır.
// Ör. 15 Kasım 02:30'da "Bugün" = 14 Kasım.
const bizNow = () => new Date(Date.now() - ((state && state.dayStartHour) || 0) * 3600000);
const RANGE_PRESETS = [
  { id: 'today', label: 'Bugün', get: () => { const t = bizNow(); return [t, t]; } },
  { id: 'yesterday', label: 'Dün', get: () => { const y = addDays(bizNow(), -1); return [y, y]; } },
  { id: '7', label: 'Son 7 gün', get: () => [addDays(bizNow(), -6), bizNow()] },
  { id: '10', label: 'Son 10 gün', get: () => [addDays(bizNow(), -9), bizNow()] },
  { id: '30', label: 'Son 30 gün', get: () => [addDays(bizNow(), -29), bizNow()] },
  { id: 'month', label: 'Bu ay', get: () => { const t = bizNow(); return [new Date(t.getFullYear(), t.getMonth(), 1), t]; } },
  { id: 'lastmonth', label: 'Geçen ay', get: () => { const t = bizNow(); return [new Date(t.getFullYear(), t.getMonth() - 1, 1), new Date(t.getFullYear(), t.getMonth(), 0)]; } },
];
const range = { preset: 'today', from: isoDay(new Date()), to: isoDay(new Date()) };
// Hazır seçimler (Bugün, Son 7 gün…) her açılışta yeniden hesaplanır: gün dönünce eski tarih kalmasın.
function refreshRange() {
  const p = RANGE_PRESETS.find((x) => x.id === range.preset);
  if (!p) return;
  const [a, z] = p.get();
  range.from = isoDay(a); range.to = isoDay(z);
}

function rangeBar() {
  return `<div class="range-bar">
    <div class="chips range-presets">${RANGE_PRESETS.map((p) => `<button type="button" data-range="${p.id}" class="${range.preset === p.id ? 'on' : ''}">${p.label}</button>`).join('')}</div>
    <div class="range-dates"><input type="date" id="rangeFrom" value="${range.from}"><span class="muted">–</span><input type="date" id="rangeTo" value="${range.to}"></div>
    <span class="muted small" title="Ayarlar > Genel > Gün başlangıç saati">Gün ${String((state && state.dayStartHour) || 0).padStart(2, '0')}:00'da döner</span>
  </div>`;
}

// Aralık değişince ekran (rapor/dashboard) yeniden yüklenir.
function bindRangeBar(reload) {
  document.querySelectorAll('[data-range]').forEach((b) => {
    b.onclick = () => {
      const p = RANGE_PRESETS.find((x) => x.id === b.dataset.range);
      const [a, z] = p.get();
      Object.assign(range, { preset: p.id, from: isoDay(a), to: isoDay(z) });
      reload();
    };
  });
  const f = $('#rangeFrom'), t = $('#rangeTo');
  const set = () => {
    if (!f.value || !t.value) return;
    const lo = f.value <= t.value ? f.value : t.value, hi = f.value <= t.value ? t.value : f.value;
    Object.assign(range, { preset: 'custom', from: lo, to: hi });
    reload();
  };
  f.onchange = set; t.onchange = set;
}

const rangeTitle = () => {
  const f = (s) => new Date(s + 'T00:00').toLocaleDateString('tr-TR', { day: 'numeric', month: 'long', year: 'numeric' });
  return range.from === range.to ? f(range.from) : `${f(range.from)} – ${f(range.to)}`;
};
const rangeQuery = () => `from=${range.from}&to=${range.to}`;
const minText = (m) => { m = Math.round(m || 0); const h = Math.floor(m / 60); return h ? `${h} sa ${m % 60} dk` : `${m} dk`; };
const dtText = (at) => new Date(at).toLocaleString('tr-TR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
const subTabs = (name, tabs, current) => `<div class="station-tabs">${tabs.map(([id, label]) =>
  `<button data-${name}="${id}" class="${current === id ? 'on' : ''}">${label}</button>`).join('')}</div>`;

// ---------- Raporlar ----------

let reportTab = 'summary';

// Raporlar > Satışlar: tamamlanmış satışın ödeme şekli düzeltilir (kart, nakit veya nakit + kart).
function openSaleMethod(sale) {
  const f = { method: sale.Method || 'cash', cash: sale.Method === 'mixed' ? sale.CashAmount : 0 };
  openModal({
    title: 'Ödeme şeklini düzelt',
    render: () => `
      <div class="muted">${esc(sale.Label)} · ${dtText(sale.At)}</div>
      <div class="pay-amount">${fmt(sale.Total)}</div>
      <div class="muted" style="text-align:center">Şu an: ${methodText(sale)}</div>
      <div class="field"><span>Doğru ödeme şekli</span>${chips('smethod', METHOD_OPTIONS, f.method)}</div>
      ${f.method === 'mixed' ? splitFields(f.cash, sale.Total) : ''}
      <div class="notice">Kart/nakit toplamları buna göre değişir; değişiklik satışın notuna yazılır. iCafe'deki kayıt değişmez.</div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="save">Kaydet</button></div>`,
    bind: (box) => {
      bindChips(box, 'smethod', (v) => { f.method = v; renderModal(); });
      bindSplit(box, (v) => { f.cash = v; });
      box.querySelector('#save').onclick = async () => {
        if (f.method === 'mixed' && !(f.cash > 0 && f.cash < sale.Total)) { toast(`Nakit tutarını girin (0 ile ${fmtShort(sale.Total)} arasında).`, true); return; }
        try { await api('sales/method', { id: sale.Id, method: f.method, cash: f.cash || 0 }); toast('Ödeme şekli düzeltildi'); closeModal(); loadReport(); }
        catch (e) { toast(e.message, true); }
      };
    },
  });
}

async function loadReport() {
  const el = $('#view');
  let r;
  refreshRange();
  try { r = await api('sales?' + rangeQuery()); } catch (e) { el.innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  if (view !== 'report') return;
  const kind = { station: 'İstasyon', tab: 'Adisyon', quick: 'Tezgah', prepay: 'Peşin', refund: 'İade' };
  const cancelled = r.cancelled || [];
  const free = r.freeSessions || [];
  const staff = r.staff || [];
  const multiDay = range.from !== range.to;
  const when = (at) => (multiDay ? dtText(at) : timeOf(at));
  const timeHead = multiDay ? 'Tarih' : 'Saat';
  const tabs = [['summary', 'Özet'], ['sales', `Satışlar (${r.count})`], ['cancel', `İptal ve peşin (${cancelled.length})`], ['free', 'Ücretsiz ve personel']];
  let body = '';
  if (reportTab === 'summary') {
    body = `
    <div class="tiles">
      <div class="tile"><span>Toplam ciro</span><b>${fmt(r.total)}</b></div>
      <div class="tile"><span>Kredi kartı</span><b>${fmt(r.card)}</b></div>
      <div class="tile"><span>Nakit</span><b>${fmt(r.cash)}</b></div>
      ${revenueTiles(r)}
      <div class="tile"><span>Ürün maliyeti</span><b>${fmt(r.itemsCost)}</b></div>
      <div class="tile"><span>İndirim</span><b>${fmt(r.discountApplied)}</b></div>
      ${r.campaignCount ? `<div class="tile" title="Kampanyayla bedava verilen süre (ciroya girmez)"><span>Kampanya hediyesi</span><b>${durText(r.campaignMinutes)}</b><small class="muted">${r.campaignCount} hesap</small></div>` : ''}
      <div class="tile"><span>İşlem sayısı</span><b>${r.count}</b></div>
      <div class="tile"><span>Peşin alınan</span><b>${fmt(r.prepaid || 0)}</b></div>
      <div class="tile"><span>Peşin iade</span><b>${fmt(r.refunds || 0)}</b></div>
      <div class="tile"><span>İptal edilen oturum</span><b>${cancelled.length}</b></div>
      <div class="tile"><span>Ücretsiz oturum</span><b>${free.length}</b></div>
      <div class="tile"><span>Personel tüketimi (alış)</span><b>${fmt(r.staffCost || 0)}</b></div>
    </div>
    ${sumCheck(r, r.total)}`;
  } else if (reportTab === 'sales') {
    const rows = r.sales.map((s) => `<tr>
        <td>${when(s.At)}</td><td>${kind[s.Kind] || s.Kind}</td><td>${esc(s.Label)}</td>
        <td class="num">${s.Minutes || ''}</td><td class="num">${s.TimeCost ? fmt(s.TimeCost) : ''}</td>
        <td>${s.Items.map((i) => `${i.Qty}× ${esc(i.Name)}`).join(', ')}</td>
        <td class="num">${s.Discount ? fmt(s.Discount) : ''}</td>
        <td class="num"><b>${fmt(s.Total)}</b>${s.Prepaid ? `<br><span class="muted small">peşin ${fmt(s.Prepaid)} düşüldü</span>` : ''}${s.Note ? `<br><span class="muted small">${esc(s.Note)}</span>` : ''}</td>
        <td style="white-space:nowrap">${methodText(s)}${s.PosRef ? ' · ' + esc(s.PosRef) : ''}
          ${s.Total > 0 ? `<button class="mini" data-flip="${s.Id}" title="Ödeme şekli yanlış girildiyse düzelt">⇄ Değiştir</button>` : ''}</td>
        <td class="muted">${esc(s.IcafeSync || '')}</td></tr>`).join('');
    body = `
    <div class="section table-wrap"><table>
      <thead><tr><th>${timeHead}</th><th>Tür</th><th>Kaynak</th><th class="num">Dakika</th><th class="num">Süre</th><th>Ürünler</th><th class="num">İndirim</th><th class="num">Toplam</th><th>Ödeme</th><th>iCafe</th></tr></thead>
      <tbody>${rows || '<tr><td colspan="10" class="muted">Bu aralıkta satış yok.</td></tr>'}</tbody></table></div>`;
  } else if (reportTab === 'cancel') {
    const pre = r.sales.filter((s) => s.Kind === 'refund' || s.Kind === 'prepay');
    const crow = cancelled.map((c) => `<tr><td>${when(c.StartedAt)}</td><td>${when(c.At)}</td><td>${esc(c.Station)}</td>
        <td class="num">${c.Minutes}</td><td class="num">${fmt(c.Due)}</td>
        <td class="num">${c.Prepaid ? fmt(c.Prepaid) + (c.Refunded ? ' · iade' : ' · kasada') : ''}</td>
        <td>${esc(c.Reason || '')}</td><td class="muted">${esc(c.Items || '')}</td></tr>`).join('');
    const prow = pre.map((s) => `<tr><td>${when(s.At)}</td><td>${kind[s.Kind]}</td><td>${esc(s.Label)}</td><td class="num">${fmt(s.Total)}</td><td>${methodText(s)}</td></tr>`).join('');
    body = `<h2>İptal edilen oturumlar</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>Başladı</th><th>İptal</th><th>İstasyon</th><th class="num">Dakika</th><th class="num">Hesap (alınmadı)</th><th class="num">Peşin</th><th>Neden</th><th>Ürünler</th></tr></thead>
      <tbody>${crow || '<tr><td colspan="8" class="muted">İptal edilen oturum yok.</td></tr>'}</tbody></table></div>
    <h2>Peşin ödemeler ve iadeler</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>${timeHead}</th><th>Tür</th><th>Kaynak</th><th class="num">Tutar</th><th>Ödeme</th></tr></thead>
      <tbody>${prow || '<tr><td colspan="5" class="muted">Peşin ödeme yok.</td></tr>'}</tbody></table></div>`;
  } else {
    const frow = free.map((f) => `<tr><td>${when(f.StartedAt)}</td><td>${when(f.At)}</td><td>${esc(f.Station)}</td>
        <td class="num">${f.Minutes}</td><td class="muted">${esc(f.Note || '')}</td></tr>`).join('');
    const srow = staff.map((m) => `<tr><td>${when(m.At)}</td><td>${esc(m.Note || '')}</td><td>${esc(m.Name)}</td>
        <td class="num">${-m.Qty}</td><td class="num">${fmt(-m.Qty * m.UnitCost)}</td></tr>`).join('');
    body = `<h2>Ücretsiz oturumlar (hazırlık / test) · ${minText(free.reduce((a, f) => a + f.Minutes, 0))}</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>Başladı</th><th>Bitti</th><th>İstasyon</th><th class="num">Dakika</th><th>Not</th></tr></thead>
      <tbody>${frow || '<tr><td colspan="5" class="muted">Ücretsiz oturum yok.</td></tr>'}</tbody></table></div>
    <h2>Personel tüketimi · ${fmt(r.staffCost || 0)}</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>${timeHead}</th><th>Personel</th><th>Ürün</th><th class="num">Adet</th><th class="num">Alış tutarı</th></tr></thead>
      <tbody>${srow || '<tr><td colspan="5" class="muted">Personel tüketimi yok.</td></tr>'}</tbody></table></div>`;
  }
  el.innerHTML = `
    <div class="row"><h2>Raporlar</h2><span class="muted">${rangeTitle()}</span></div>
    ${rangeBar()}
    ${subTabs('rtab', tabs, reportTab)}
    ${body}`;
  bindRangeBar(loadReport);
  el.querySelectorAll('[data-rtab]').forEach((b) => { b.onclick = () => { reportTab = b.dataset.rtab; loadReport(); }; });
  el.querySelectorAll('[data-flip]').forEach((b) => {
    b.onclick = () => openSaleMethod(r.sales.find((x) => x.Id === b.dataset.flip));
  });
}

// ---------- Dashboard ----------

let dashTab = 'overview';

// ---------- Grafik renkleri ----------
// Koyu tema için doğrulanmış 8 renklik palet (renk körlüğünde de ayrışır). Renkler sırayla ve sabit atanır:
// aynı bölüm/kategori her grafikte, her tarih aralığında aynı renktedir. Fazlası "Diğer" (gri) olur.
const PALETTE = ['#3987e5', '#d95926', '#199e70', '#c98500', '#d55181', '#008300', '#9085e9', '#e66767'];
const OTHER_COLOR = '#6b7280';
// Sıralı veriler (ör. oturum süresi: kısa → uzun) için tek tonlu mavi basamaklar.
const SEQ_BLUE = ['#9ec5f4', '#6da7ec', '#3987e5', '#256abf', '#184f95'];

function colorScale(names) {
  const map = new Map();
  names.forEach((n, i) => map.set(n, i < PALETTE.length ? PALETTE[i] : OTHER_COLOR));
  return (n) => map.get(n) || OTHER_COLOR;
}
// İstasyon bölümleri: İstasyonlar ekranındaki sekme sırasıyla (Simülatör, PlayStation, Okey…).
function stationCatColors() {
  const cats = state ? [...new Set(state.stationTypes.map(categoryOf))].sort((a, b) => categoryRank(a) - categoryRank(b) || a.localeCompare(b, 'tr')) : [];
  return colorScale(cats);
}
// Ürün kategorileri: alfabetik (İçecek, Oyuncak, Yiyecek…).
function productCatColors() {
  const cats = [...new Set(((state && state.products) || []).map((p) => p.Category || 'Diğer'))].sort((a, b) => a.localeCompare(b, 'tr'));
  return colorScale(cats);
}

const groupSum = (rows, key, val) => {
  const m = new Map();
  rows.forEach((r) => m.set(key(r), (m.get(key(r)) || 0) + val(r)));
  return [...m].map(([name, value]) => ({ name, value }));
};

// Halka (pasta) grafik: bir bütünün parçaları. En fazla 6 dilim; fazlası "Diğer"de toplanır.
// Dilimler arasında 2px boşluk; renk tek başına değil, açıklamada ad, tutar ve yüzde de yazar.
function donut(items, o = {}) {
  // keepOrder: sıralı veride (kısa → uzun) dilimler büyüklüğe göre dizilmez.
  let list = items.filter((x) => x.value > 0);
  if (!o.keepOrder) list.sort((a, b) => b.value - a.value);
  const total = list.reduce((a, x) => a + x.value, 0);
  if (!total) return `<div class="muted">${o.empty || 'Bu aralıkta veri yok.'}</div>`;
  if (list.length > 6) {
    const rest = list.slice(5);
    list = [...list.slice(0, 5), { label: 'Diğer', value: rest.reduce((a, x) => a + x.value, 0), color: OTHER_COLOR, detail: rest.map((x) => x.label).join(', ') }];
  }
  const fv = o.fmtValue || fmtShort;
  const R = 70, r0 = 46, C = 80;
  const pt = (rad, a) => [C + rad * Math.sin(a), C - rad * Math.cos(a)];
  let a0 = 0;
  const slices = list.map((x) => {
    const a1 = a0 + (x.value / total) * Math.PI * 2;
    const end = list.length === 1 ? a0 + Math.PI * 2 - 0.0001 : a1;
    const large = end - a0 > Math.PI ? 1 : 0;
    const [x1, y1] = pt(R, a0), [x2, y2] = pt(R, end), [x3, y3] = pt(r0, end), [x4, y4] = pt(r0, a0);
    const pct = Math.round((x.value / total) * 100);
    const d = `M${x1},${y1} A${R},${R} 0 ${large} 1 ${x2},${y2} L${x3},${y3} A${r0},${r0} 0 ${large} 0 ${x4},${y4} Z`;
    a0 = a1;
    return `<path d="${d}" fill="${x.color}"><title>${esc(x.label)}: ${esc(fv(x.value))} (%${pct})${x.detail ? ' · ' + esc(x.detail) : ''}</title></path>`;
  }).join('');
  const legend = list.map((x) => `<div class="legend-row" title="${esc(x.detail || '')}">
      <span class="swatch" style="background:${x.color}"></span><span class="legend-label">${esc(x.label)}</span>
      <span class="legend-value">${esc(fv(x.value))}</span><span class="legend-pct">%${Math.round((x.value / total) * 100)}</span></div>`).join('');
  return `<div class="donut">
    <svg viewBox="0 0 160 160" class="donut-svg" role="img" aria-label="${esc(o.title || '')}">${slices}
      <text x="80" y="78" text-anchor="middle" class="donut-total">${esc(o.center != null ? o.center : fv(total))}</text>
      <text x="80" y="96" text-anchor="middle" class="donut-sub">${esc(o.centerLabel || 'toplam')}</text></svg>
    <div class="legend">${legend}</div></div>`;
}

// Yatay çubuk listesi: değer metin rengiyle yazılır, üzerine gelince ayrıntı.
// o.color verilirse çubuk o satırın bölüm/kategori rengini alır (o.legend ile açıklaması gösterilir).
function barList(rows, o) {
  const limit = o.limit || 10;
  const list = rows.filter((r) => o.value(r) > 0).slice(0, limit);
  if (!list.length) return `<div class="muted">${o.empty || 'Bu aralıkta veri yok.'}</div>`;
  const max = Math.max(...list.map(o.value));
  const legendNames = o.color && o.legend ? [...new Set(list.map(o.legend))] : [];
  return `${legendNames.length > 1 ? `<div class="legend inline">${legendNames.map((n) => `<span class="legend-row"><span class="swatch" style="background:${o.color(list.find((r) => o.legend(r) === n))}"></span>${esc(n)}</span>`).join('')}</div>` : ''}
    <div class="bar-list">${list.map((r, i) => `
    <div class="bar-row" title="${esc(o.detail ? o.detail(r) : o.label(r) + ': ' + o.fmtValue(o.value(r)))}">
      <span class="bar-label"><span class="bar-rank">${i + 1}</span>${esc(o.label(r))}</span>
      <span class="bar-track"><span class="bar-fill" style="width:${Math.max(2, (o.value(r) / max) * 100)}%${o.color ? `;background:${o.color(r)}` : ''}"></span></span>
      <span class="bar-value">${o.fmtValue(o.value(r))}</span>
    </div>`).join('')}</div>`;
}

// Dikey sütun grafiği (günlük ciro, saatler): üzerine gelince değer kutusu.
function columnChart(rows, o) {
  const max = Math.max(1, ...rows.map(o.value));
  const cols = rows.map((r) => {
    const v = o.value(r);
    const h = v ? Math.max(2, (v / max) * 100) : 0;
    return `<div class="col" data-tip="${esc(o.detail ? o.detail(r) : o.label(r) + ' · ' + o.fmtValue(v))}"><span class="col-fill" style="height:${h}%"></span></div>`;
  }).join('');
  const ticks = rows.map((r, i) => `<span>${o.tick ? o.tick(r, i) : ''}</span>`).join('');
  return `<div class="col-chart"><div class="col-plot">${cols}</div><div class="col-axis">${ticks}</div>
    <div class="muted small">En yüksek: ${o.fmtValue(max)} · ayrıntı için çubuğun üzerine gelin</div></div>`;
}

const hh = (h) => String(h).padStart(2, '0');


// Açık hesaplar: henüz ödemesi alınmamış oturumlar, adisyonlar ve bekleyen ödemeler (ciroya girmez).
// Ödemeye alınmış (closing) oturum/adisyon iki kez sayılmasın diye bekleyen ödemeden sayılır.
function openBills() {
  if (!state) return null;
  const sessions = state.stations.map((st) => st.session).filter((s) => s && !s.free && !s.closing);
  const tabs = state.tabs.filter((t) => !t.closing && t.total > 0);
  const pays = state.payments || [];
  const total = sessions.reduce((a, s) => a + (s.due || 0), 0) + tabs.reduce((a, t) => a + t.total, 0) + pays.reduce((a, p) => a + (p.Sale ? p.Sale.Total : 0), 0);
  return { total, sessions: sessions.length, tabs: tabs.length, pays: pays.length };
}

function openBillsTile(revenue) {
  const o = openBills();
  if (!o) return '';
  const parts = [o.sessions && `${o.sessions} açık oturum`, o.tabs && `${o.tabs} adisyon`, o.pays && `${o.pays} ödeme bekliyor`].filter(Boolean);
  return `<div class="tile open-bills" data-revenue="${revenue}" data-sig="${o.sessions}|${o.tabs}|${o.pays}" title="Ciroya henüz girmedi; ödeme alınınca ciroya eklenir">
    <span>Açık hesaplar (şu an)</span><b>${fmt(o.total)}</b>
    <small class="muted">${parts.length ? parts.join(' · ') : 'açık hesap yok'}<br>ciro + açık: ${fmt(revenue + o.total)}</small></div>`;
}
// Giderlere göre günlük ciro hedefi (başa baş) ile yapılan cironun karşılaştırması: fark + / − yazılır.
const plusMinus = (n) => (n >= 0 ? '+' : '−') + fmt(Math.abs(n)).replace('-', '');
const diffColor = (n) => `color:var(--${n >= 0 ? 'green' : 'red'})`;
// Cironun parçaları (sunucudaki Breakdown): süre + ürün + ek tutar (indirim düşülmüş) + peşin/iade farkı = ciro.
const PREPAY_DIFF_HELP = 'Hesabı henüz kapanmamış ya da iptal edilip kasada kalan peşin ödemeler (+), başka gün alınıp bu aralıkta kapanan hesaptan düşülen peşinler (−) ve iadeler (−)';
function revenueTiles(s) {
  const disc = s.discountApplied > 0;
  return `
      <div class="tile"><span>Süre geliri</span><b>${fmt(s.timeNet)}</b>${disc && s.timeGross !== s.timeNet ? `<small class="muted">indirimsiz ${fmt(s.timeGross)}</small>` : ''}</div>
      <div class="tile"><span>Ürün geliri</span><b>${fmt(s.itemsNet)}</b><small class="muted">kâr ${fmt(s.itemsNet - s.itemsCost)}${disc && s.itemsGross !== s.itemsNet ? ` · indirimsiz ${fmt(s.itemsGross)}` : ''}</small></div>
      ${s.extraNet ? `<div class="tile"><span>Ek tutar</span><b>${fmt(s.extraNet)}</b><small class="muted">elle eklenen tutarlar</small></div>` : ''}
      ${s.prepayDiff ? `<div class="tile" title="${PREPAY_DIFF_HELP}"><span>Peşin / iade farkı</span><b style="${diffColor(s.prepayDiff)}">${plusMinus(s.prepayDiff)}</b><small class="muted">açık/iptal hesap peşini, iade</small></div>` : ''}`;
}
// Sağlama satırı: parçaların toplamı ciroya eşit (kuruş farkı olmaz, peşin/iade farkı kalanı tamamlar).
function sumCheck(s, total) {
  const parts = [`süre ${fmt(s.timeNet)}`, `ürün ${fmt(s.itemsNet)}`];
  if (s.extraNet) parts.push(`ek tutar ${fmt(s.extraNet)}`);
  let line = parts.join(' + ');
  if (s.prepayDiff) line += ` ${s.prepayDiff >= 0 ? '+' : '−'} peşin/iade farkı ${fmt(Math.abs(s.prepayDiff))}`;
  return `<div class="sum-check muted small">Sağlama: ${line} = <b>${fmt(total)}</b> toplam ciro${s.discountApplied ? ` · indirim ${fmt(s.discountApplied)} süre ve ürüne orantılı düşüldü` : ''}</div>`;
}
function targetSection(r) {
  const s = r.summary;
  if (!s.targetDays) {
    return `<div class="section"><h3>Günlük hedef</h3><div class="muted">Bu tarihler için gider girilmedi. Gelir-Gider sekmesine kira, fatura, maaş gibi giderleri girince burada günlük ne kadar ciro yapılması gerektiği ve yapılan ciro + / − olarak görünür.</div></div>`;
  }
  const days = r.daily.filter((x) => x.target != null);
  const today = days.find((x) => x.day === s.today);
  const one = days.length === 1 ? days[0] : null;
  const head = one || today;
  const headTitle = one ? (one.day === s.today ? 'Bugün' : new Date(one.day + 'T00:00').toLocaleDateString('tr-TR', { day: 'numeric', month: 'long', weekday: 'long' })) : 'Bugün';
  const headLine = head ? `<div class="tiles">
      <div class="tile"><span>${headTitle} yapılması gereken</span><b>${fmt(head.target)}</b><small class="muted">giderleri karşılamak için</small></div>
      <div class="tile"><span>${headTitle} yapılan</span><b>${fmt(head.total)}</b></div>
      <div class="tile"><span>Fark</span><b style="${diffColor(head.total - head.target)}">${plusMinus(head.total - head.target)}</b>
        <small class="muted">${head.total >= head.target ? 'hedefin üstünde' : 'hedefin altında'}</small></div>
    </div>` : '';
  if (one) return `<div class="section"><h3>Günlük hedef (giderlere göre)</h3>${headLine}</div>`;
  const diff = s.targetRevenue - s.target;
  const rows = [...days].reverse().map((x) => `<tr><td>${new Date(x.day + 'T00:00').toLocaleDateString('tr-TR', { day: '2-digit', month: '2-digit', weekday: 'short' })}</td>
      <td class="num">${fmt(x.target)}</td><td class="num">${fmt(x.total)}</td><td class="num"><b style="${diffColor(x.total - x.target)}">${plusMinus(x.total - x.target)}</b></td></tr>`).join('');
  return `<div class="section"><h3>Günlük hedef (giderlere göre)</h3>
    ${headLine}
    <div class="tiles">
      <div class="tile"><span>${s.targetDays} günde yapılması gereken</span><b>${fmt(s.target)}</b></div>
      <div class="tile"><span>${s.targetDays} günde yapılan</span><b>${fmt(s.targetRevenue)}</b></div>
      <div class="tile"><span>Toplam fark</span><b style="${diffColor(diff)}">${plusMinus(diff)}</b><small class="muted">${days.filter((x) => x.total >= x.target).length} gün hedefin üstünde</small></div>
    </div>
    <details><summary class="muted">Gün gün hedef ve fark</summary><div class="table-wrap"><table>
      <thead><tr><th>Gün</th><th class="num">Gereken</th><th class="num">Yapılan</th><th class="num">Fark</th></tr></thead>
      <tbody>${rows}</tbody></table></div></details></div>`;
}

async function loadDash() {
  const el = $('#view');
  let r;
  refreshRange();
  try { r = await api('stats?' + rangeQuery()); } catch (e) { el.innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  if (view !== 'dash') return;
  const s = r.summary;
  const tabs = [['overview', 'Genel bakış'], ['products', 'Ürünler'], ['devices', 'Cihazlar'], ['sessions', 'Oturumlar'], ['hours', 'Saatler ve günler']];
  const topProduct = r.products[0];
  const topStation = r.stations.find((x) => x.minutes > 0);
  const longest = r.longest[0];
  const busiest = [...r.hours].sort((a, b) => b.sessions - a.sessions)[0];
  const n = r.daily.length;
  const dayTick = (row, i) => {
    const step = n <= 10 ? 1 : n <= 31 ? 5 : 10;
    return i % step === 0 || i === n - 1 ? new Date(row.day + 'T00:00').toLocaleDateString('tr-TR', { day: 'numeric', month: 'numeric' }) : '';
  };
  const catColor = stationCatColors();
  const prodColor = productCatColors();
  const kindColor = (name) => (name.startsWith('Peşin') ? PALETTE[4] : { 'İstasyon': PALETTE[0], 'Adisyon': PALETTE[3], 'Tezgah': PALETTE[1] }[name] || OTHER_COLOR);
  const hero = (title, ok, main, sub, none) => `<div class="section"><h3>${title}</h3>${ok ? `<div class="hero-line"><b>${main}</b><span class="muted">${sub}</span></div>` : `<div class="muted">${none}</div>`}</div>`;
  let body = '';
  if (dashTab === 'overview') {
    body = `
    ${targetSection(r)}
    <div class="tiles">
      <div class="tile"><span>Toplam ciro</span><b>${fmt(s.total)}</b><small class="muted">Kart ${fmt(s.card)} · Nakit ${fmt(s.cash)}</small></div>
      ${revenueTiles(s)}
      <div class="tile"><span>Oturum</span><b>${s.sessions}</b><small class="muted">ortalama ${minText(s.avgMinutes)}</small></div>
      <div class="tile"><span>Toplam oynanan</span><b>${minText(s.playMinutes)}</b></div>
      <div class="tile"><span>Ortalama hesap</span><b>${fmt(s.avgTicket)}</b></div>
      ${openBillsTile(s.total)}
    </div>
    ${sumCheck(s, s.total)}
    <div class="dash-grid">
      ${hero('En çok satılan ürün', topProduct, topProduct && esc(topProduct.name), topProduct && `${topProduct.qty} adet · ${fmt(topProduct.revenue)}`, 'Ürün satışı yok.')}
      ${hero('En çok kullanılan cihaz', topStation, topStation && esc(topStation.name), topStation && `${minText(topStation.minutes)} · ${topStation.sessions} oturum`, 'Oturum yok.')}
      ${hero('En uzun oturum', longest, longest && minText(longest.minutes), longest && `${esc(longest.label)} · ${dtText(longest.at)}`, 'Oturum yok.')}
      ${hero('En yoğun saat', busiest && busiest.sessions, busiest && `${hh(busiest.hour)}:00 – ${hh(busiest.hour + 1)}:00`, busiest && `${busiest.sessions} oturum başladı`, 'Oturum yok.')}
    </div>
    ${n > 1 ? `<div class="section"><h3>Günlük ciro</h3>${columnChart(r.daily, {
      label: (x) => x.day, value: (x) => x.total, fmtValue: fmtShort, tick: dayTick,
      detail: (x) => `${new Date(x.day + 'T00:00').toLocaleDateString('tr-TR', { weekday: 'long', day: 'numeric', month: 'long' })} · ${fmt(x.total)} · ${x.sessions} oturum${x.target != null ? ` · hedef ${fmt(x.target)} (${plusMinus(x.total - x.target)})` : ''}`,
    })}</div>` : ''}
    <div class="dash-grid donuts">
      <div class="section"><h3>Ödeme yöntemi</h3>${donut([
        { label: 'Kredi kartı', value: s.card, color: PALETTE[0] },
        { label: 'Nakit', value: s.cash, color: PALETTE[2] }], { title: 'Ödeme yöntemi' })}</div>
      <div class="section"><h3>Gelir dağılımı</h3>${donut([
        { label: 'Süre', value: s.timeNet, color: PALETTE[6] },
        { label: 'Ürün', value: s.itemsNet, color: PALETTE[1] },
        { label: 'Ek tutar', value: s.extraNet, color: PALETTE[3] },
        { label: 'Peşin / iade farkı', value: s.prepayDiff, color: PALETTE[4], detail: PREPAY_DIFF_HELP }], { title: 'Gelir dağılımı', center: fmtShort(s.total), keepOrder: true })}
        ${s.prepayDiff < 0 ? `<div class="muted small">Toplam ciroda ${fmt(-s.prepayDiff)} peşin/iade farkı düşüldü (başka gün alınan peşin veya iade).</div>` : ''}</div>
      <div class="section"><h3>Bölümlere göre süre geliri</h3>${donut(r.categories.map((c) => ({
        label: c.name, value: c.revenue, color: catColor(c.name), detail: `${c.sessions} oturum · ${minText(c.minutes)}` })), { title: 'Bölümlere göre süre geliri' })}</div>
      <div class="section"><h3>İşlem türleri</h3>${donut(r.kinds.filter((k) => k.total > 0).map((k) => ({
        label: k.name, value: k.total, color: kindColor(k.name), detail: `${k.count} işlem` })), { title: 'İşlem türleri' })}</div>
    </div>
    <div class="tiles">
      <div class="tile"><span>Peşin alınan</span><b>${fmt(s.prepaid)}</b></div>
      <div class="tile"><span>Peşin iade</span><b>${fmt(s.refunds)}</b></div>
      <div class="tile"><span>İptal edilen oturum</span><b>${s.cancelled}</b><small class="muted">alınmayan ${fmt(s.cancelledDue)}</small></div>
      <div class="tile"><span>Ücretsiz oturum</span><b>${s.freeSessions}</b><small class="muted">${minText(s.freeMinutes)}</small></div>
      <div class="tile"><span>İndirim</span><b>${fmt(s.discountApplied)}</b></div>
      <div class="tile"><span>Personel tüketimi</span><b>${fmt(s.staffCost)}</b></div>
    </div>`;
  } else if (dashTab === 'products') {
    const rows = r.products.map((p) => `<tr><td>${esc(p.name)}</td><td class="num">${p.qty}</td><td class="num">${fmt(p.revenue)}</td><td class="num">${fmt(p.cost)}</td><td class="num">${fmt(p.profit)}</td></tr>`).join('');
    body = `
    <div class="tiles">
      <div class="tile"><span>Satılan ürün</span><b>${s.itemsSold} adet</b></div>
      <div class="tile"><span>Ürün geliri</span><b>${fmt(s.itemsNet)}</b>${s.itemsGross !== s.itemsNet ? `<small class="muted">liste fiyatıyla ${fmt(s.itemsGross)} · indirim payı ${fmt(s.itemsGross - s.itemsNet)}</small>` : ''}</div>
      <div class="tile"><span>Ürün kârı</span><b>${fmt(s.itemsNet - s.itemsCost)}</b></div>
    </div>
    <div class="dash-grid donuts">
      <div class="section"><h3>Kategorilere göre ürün cirosu</h3>${donut(groupSum(r.products, (p) => p.category, (p) => p.revenue).map((g) => ({ label: g.name, value: g.value, color: prodColor(g.name) })), { title: 'Kategorilere göre ürün cirosu' })}</div>
      <div class="section"><h3>Kategorilere göre satılan adet</h3>${donut(groupSum(r.products, (p) => p.category, (p) => p.qty).map((g) => ({ label: g.name, value: g.value, color: prodColor(g.name) })), { title: 'Kategorilere göre satılan adet', fmtValue: (v) => `${v} adet`, center: String(s.itemsSold), centerLabel: 'adet' })}</div>
    </div>
    <div class="dash-grid">
      <div class="section"><h3>En çok satılanlar (adet)</h3>${barList(r.products, { label: (x) => x.name, value: (x) => x.qty, fmtValue: (v) => `${v} adet`, color: (x) => prodColor(x.category), legend: (x) => x.category, detail: (x) => `${x.name} (${x.category}): ${x.qty} adet · ${fmt(x.revenue)}` })}</div>
      <div class="section"><h3>En çok kâr bırakanlar</h3>${barList([...r.products].sort((a, b) => b.profit - a.profit), { label: (x) => x.name, value: (x) => x.profit, fmtValue: fmtShort, color: (x) => prodColor(x.category), legend: (x) => x.category, detail: (x) => `${x.name}: kâr ${fmt(x.profit)} (ciro ${fmt(x.revenue)}, maliyet ${fmt(x.cost)})` })}</div>
    </div>
    <div class="section table-wrap"><table>
      <thead><tr><th>Ürün</th><th class="num">Adet</th><th class="num">Ciro</th><th class="num">Maliyet</th><th class="num">Kâr</th></tr></thead>
      <tbody>${rows || '<tr><td colspan="5" class="muted">Bu aralıkta ürün satışı yok.</td></tr>'}</tbody></table></div>`;
  } else if (dashTab === 'devices') {
    const rows = r.stations.map((x) => `<tr class="${x.minutes ? '' : 'muted'}"><td>${esc(x.name)}</td><td>${esc(x.category)}</td><td class="num">${x.sessions}</td><td class="num">${minText(x.minutes)}</td>
        <td class="num">${x.sessions ? minText(x.minutes / x.sessions) : '–'}</td><td class="num">${fmt(x.revenue)}</td><td class="num">${x.freeMinutes ? minText(x.freeMinutes) : ''}</td></tr>`).join('');
    const crow = r.categories.map((c) => `<tr><td>${esc(c.name)}</td><td class="num">${c.sessions}</td><td class="num">${minText(c.minutes)}</td><td class="num">${fmt(c.revenue)}</td></tr>`).join('');
    body = `
    <div class="dash-grid donuts">
      <div class="section"><h3>Bölümlere göre oynanan süre</h3>${donut(r.categories.map((c) => ({ label: c.name, value: c.minutes, color: catColor(c.name), detail: `${c.sessions} oturum` })), { title: 'Bölümlere göre oynanan süre', fmtValue: minText, center: minText(s.playMinutes), centerLabel: 'oynandı' })}</div>
      <div class="section"><h3>Bölümlere göre oturum sayısı</h3>${donut(r.categories.map((c) => ({ label: c.name, value: c.sessions, color: catColor(c.name) })), { title: 'Bölümlere göre oturum sayısı', fmtValue: (v) => `${v} oturum`, center: String(s.sessions), centerLabel: 'oturum' })}</div>
    </div>
    <div class="dash-grid">
      <div class="section"><h3>En çok kullanılan cihazlar (süre)</h3>${barList(r.stations, { label: (x) => x.name, value: (x) => x.minutes, fmtValue: minText, limit: 15, color: (x) => catColor(x.category), legend: (x) => x.category, detail: (x) => `${x.name} (${x.category}): ${minText(x.minutes)} · ${x.sessions} oturum · ${fmt(x.revenue)}` })}</div>
      <div class="section"><h3>En çok kazandıran cihazlar</h3>${barList([...r.stations].sort((a, b) => b.revenue - a.revenue), { label: (x) => x.name, value: (x) => x.revenue, fmtValue: fmtShort, limit: 15, color: (x) => catColor(x.category), legend: (x) => x.category })}</div>
    </div>
    <div class="section table-wrap"><table>
      <thead><tr><th>Cihaz</th><th>Bölüm</th><th class="num">Oturum</th><th class="num">Oynanan</th><th class="num">Ort. oturum</th><th class="num">Süre geliri</th><th class="num">Ücretsiz (hazırlık)</th></tr></thead>
      <tbody>${rows}</tbody></table></div>
    <h2>Bölümler</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>Bölüm</th><th class="num">Oturum</th><th class="num">Oynanan</th><th class="num">Süre geliri</th></tr></thead>
      <tbody>${crow}</tbody></table></div>`;
  } else if (dashTab === 'sessions') {
    const rows = r.longest.map((x, i) => `<tr><td>${i + 1}</td><td>${dtText(x.at)}</td><td>${esc(x.label)}</td><td>${esc(x.rate || '')}</td>
        <td class="num"><b>${minText(x.minutes)}</b></td><td class="num">${x.items ? fmt(x.items) : ''}</td><td class="num">${fmt(x.total)}</td></tr>`).join('');
    body = `
    <div class="tiles">
      <div class="tile"><span>Oturum</span><b>${s.sessions}</b></div>
      <div class="tile"><span>Ortalama süre</span><b>${minText(s.avgMinutes)}</b></div>
      <div class="tile"><span>Toplam oynanan</span><b>${minText(s.playMinutes)}</b></div>
      <div class="tile"><span>Ortalama hesap</span><b>${fmt(s.avgTicket)}</b></div>
      ${openBillsTile(s.total)}
      <div class="tile"><span>İptal</span><b>${s.cancelled}</b></div>
      <div class="tile"><span>Ücretsiz</span><b>${s.freeSessions}</b></div>
    </div>
    <div class="dash-grid donuts">
      <div class="section"><h3>Oturum süresi dağılımı</h3>${donut((r.durations || []).map((d, i) => ({ label: d.name, value: d.sessions, color: SEQ_BLUE[i] })), { title: 'Oturum süresi dağılımı', fmtValue: (v) => `${v} oturum`, center: String(s.sessions), centerLabel: 'oturum', keepOrder: true })}</div>
      <div class="section"><h3>Oturum türleri</h3>${donut([
        { label: 'Ücretli', value: s.sessions, color: PALETTE[0] },
        { label: 'Ücretsiz (hazırlık / test)', value: s.freeSessions, color: PALETTE[6] },
        { label: 'İptal edilen', value: s.cancelled, color: PALETTE[7] }], { title: 'Oturum türleri', fmtValue: (v) => `${v}`, center: String(s.sessions + s.freeSessions + s.cancelled), centerLabel: 'oturum' })}</div>
    </div>
    <h2>En uzun oturumlar</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>#</th><th>Kapanış</th><th>İstasyon</th><th>Tarife</th><th class="num">Süre</th><th class="num">Ürün</th><th class="num">Hesap</th></tr></thead>
      <tbody>${rows || '<tr><td colspan="7" class="muted">Bu aralıkta oturum yok.</td></tr>'}</tbody></table></div>`;
  } else {
    body = `
    <div class="section"><h3>Oturumların başladığı saat</h3>${columnChart(r.hours, {
      label: (x) => `${hh(x.hour)}:00`, value: (x) => x.sessions, fmtValue: (v) => `${v} oturum`,
      tick: (x) => (x.hour % 3 === 0 ? hh(x.hour) : ''),
      detail: (x) => `${hh(x.hour)}:00 – ${hh(x.hour + 1)}:00 · ${x.sessions} oturum · ${fmt(x.revenue)}`,
    })}</div>
    <div class="dash-grid">
      <div class="section"><h3>Haftanın günlerine göre ciro</h3>${barList(r.weekdays, { label: (x) => x.name, value: (x) => x.revenue, fmtValue: fmtShort, limit: 7, detail: (x) => `${x.name}: ${fmt(x.revenue)} · ${x.sessions} oturum` })}</div>
      <div class="section"><h3>Haftanın günlerine göre oturum</h3>${barList(r.weekdays, { label: (x) => x.name, value: (x) => x.sessions, fmtValue: (v) => `${v} oturum`, limit: 7 })}</div>
    </div>`;
  }
  el.innerHTML = `
    <div class="row"><h2>Dashboard</h2><span class="muted">${rangeTitle()}</span></div>
    ${rangeBar()}
    ${subTabs('dtab', tabs, dashTab)}
    ${body}`;
  bindRangeBar(loadDash);
  el.querySelectorAll('[data-dtab]').forEach((b) => { b.onclick = () => { dashTab = b.dataset.dtab; loadDash(); }; });
}

// ---------- Gelir-Gider (kâr-zarar) ----------
// Giderler aya göre girilir; kâr-zarar = ciro − satılan ürün maliyeti − ikram/personel tüketimi − işletme giderleri.
// "Mal alımı" kâra gider olarak yazılmaz (ürün maliyeti satışta düşülüyor), yalnızca kasadan çıkan para olarak görünür.

const finState = { tab: 'pnl', month: '', list: null, pnl: null };
const EXPENSE_METHODS = [{ value: 'transfer', label: 'Havale / EFT' }, { value: 'cash', label: 'Nakit' }, { value: 'card', label: 'Kredi kartı' }];
const expMethodText = (m) => (EXPENSE_METHODS.find((x) => x.value === m) || EXPENSE_METHODS[0]).label;
const monthName = (m) => new Date(m + '-01T00:00').toLocaleDateString('tr-TR', { month: 'long', year: 'numeric' });
const shiftMonth = (m, n) => { const d = new Date(m + '-01T00:00'); d.setMonth(d.getMonth() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`; };
const signed = (n) => `<span style="color:var(--${n >= 0 ? 'green' : 'red'})">${fmt(n)}</span>`;

async function loadFinance() {
  const el = $('#view');
  try {
    const q = finState.month ? `?month=${finState.month}` : '';
    const [list, pnl] = await Promise.all([api('expenses' + q), api('pnl' + q)]);
    finState.list = list; finState.pnl = pnl; finState.month = pnl.month;
  } catch (e) { el.innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  if (view === 'finance') renderFinance();
}

function renderFinance() {
  const el = $('#view');
  const { list, pnl } = finState;
  const m = pnl.month;
  const body = finState.tab === 'pnl' ? pnlView(pnl) : expensesView(list);
  el.innerHTML = `
    <div class="row"><h2>Gelir-Gider</h2><span class="muted">${monthName(m)}</span></div>
    <div class="row">
      <button data-fmonth="-1">‹ Önceki ay</button>
      <input type="month" id="finMonth" value="${m}" style="width:auto">
      <button data-fmonth="1">Sonraki ay ›</button>
      <span style="flex:1"></span>
      <button class="primary" id="addExpense">+ Gider ekle</button>
    </div>
    ${subTabs('ftab', [['pnl', 'Kâr-Zarar'], ['expenses', `Giderler (${list.expenses.length})`]], finState.tab)}
    ${body}`;
  el.querySelectorAll('[data-ftab]').forEach((b) => { b.onclick = () => { finState.tab = b.dataset.ftab; renderFinance(); }; });
  el.querySelectorAll('[data-fmonth]').forEach((b) => { b.onclick = () => { finState.month = shiftMonth(m, Number(b.dataset.fmonth)); loadFinance(); }; });
  $('#finMonth').onchange = (e) => { if (e.target.value) { finState.month = e.target.value; loadFinance(); } };
  $('#addExpense').onclick = () => openExpense(null);
  el.querySelectorAll('[data-exp-edit]').forEach((b) => { b.onclick = () => openExpense(list.expenses.find((x) => x.Id === b.dataset.expEdit)); });
  el.querySelectorAll('[data-exp-del]').forEach((b) => {
    b.onclick = async () => {
      const x = list.expenses.find((e) => e.Id === b.dataset.expDel);
      if (!x || !(await ask(`${x.Category} (${fmt(x.Amount)}) gideri silinsin mi?`, { ok: 'Sil' }))) return;
      try { await api('expenses/delete', { id: x.Id }); toast('Gider silindi'); loadFinance(); } catch (e) { toast(e.message, true); }
    };
  });
  const copy = $('#copyRecurring');
  if (copy) copy.onclick = async () => {
    try { const r = await api('expenses/copy-recurring', { month: m }); toast(`${r.added} sabit gider eklendi`); loadFinance(); } catch (e) { toast(e.message, true); }
  };
}

function pnlView(p) {
  const c = p.current;
  const verdict = c.costs === 0 && c.revenue === 0 ? '<div class="muted">Bu ay için satış ya da gider yok.</div>'
    : `<div class="hero-line"><b style="color:var(--${c.net >= 0 ? 'green' : 'red'})">${c.net >= 0 ? 'Kâr' : 'Zarar'}: ${fmt(Math.abs(c.net))}</b>
       <span class="muted">${c.coverage != null ? `Ciro, giderlerin %${String(c.coverage).replace('.', ',')}'${c.coverage >= 100 ? 'ini karşılıyor' : 'ini karşılıyor, kalan kısım açık veriyor'}` : 'Bu ay gider girilmedi'}</span></div>`;
  const rows = [
    ['Ciro', c.revenue, `Süre ${fmt(c.timeNet)} · Ürün ${fmt(c.itemsNet)}${c.extraNet ? ` · Ek tutar ${fmt(c.extraNet)}` : ''}${c.prepayDiff ? ` · Peşin/iade farkı ${plusMinus(c.prepayDiff)}` : ''} · Kart ${fmt(c.card)} · Nakit ${fmt(c.cash)}`],
    ['Satılan ürünlerin maliyeti', -c.itemsCost, 'Ürün kartlarındaki maliyet fiyatından'],
    ...(c.staffCost ? [['Personel tüketimi (maliyet)', -c.staffCost, '']] : []),
    ...(c.freeCost ? [['Ücretsiz oturumlarda verilen ürün (maliyet)', -c.freeCost, '']] : []),
    ...c.byCategory.filter((x) => !x.goods).map((x) => [x.name, -x.total, `${x.count} ödeme`]),
  ];
  const table = `<div class="section table-wrap"><table>
    <thead><tr><th>Kalem</th><th class="num">Tutar</th><th>Açıklama</th></tr></thead>
    <tbody>${rows.map(([n, v, d]) => `<tr><td>${esc(n)}</td><td class="num">${signed(v)}</td><td class="muted">${esc(d)}</td></tr>`).join('')}
      <tr><td><b>${c.net >= 0 ? 'Net kâr' : 'Net zarar'}</b></td><td class="num"><b>${signed(c.net)}</b></td><td></td></tr></tbody></table>
    ${c.goods ? `<p class="muted small">${esc(p.goodsCategory)} (${fmt(c.goods)}) kâr hesabına ayrıca yazılmadı: satılan ürünün maliyeti zaten yukarıda düşülüyor. Kasadan çıkan parayı "Nakit akışı"nda görebilirsiniz.</p>` : ''}</div>`;
  const f = p.forecast;
  const fore = f ? `<div class="section"><h3>Ay sonu tahmini</h3>
      <div class="hero-line"><b style="color:var(--${f.net >= 0 ? 'green' : 'red'})">${f.net >= 0 ? 'Tahmini kâr' : 'Tahmini zarar'}: ${fmt(Math.abs(f.net))}</b>
      <span class="muted">${p.elapsedDays}/${p.daysInMonth} gün geçti · günlük ortalama ciro ${fmt(f.dailyAvg)} · tahmini ay cirosu ${fmt(f.revenue)}</span></div>
      <p class="muted small">Bugüne kadarki günlük ortalama ile hesaplanır. Henüz girilmemiş faturalar (kira, elektrik…) tahmine dahil değildir.</p></div>` : '';
  const be = p.breakevenDaily != null ? `<div class="tile"><span>Başa baş için günlük ciro</span><b>${fmt(p.breakevenDaily)}</b>
      <small class="muted">${f ? `şu an günlük ${fmt(f.dailyAvg)}` : `bu ay günlük ${fmt(c.revenue / p.daysInMonth)}`}</small></div>` : '';
  const n = p.daily.length;
  const maxM = Math.max(1, ...p.months.flatMap((x) => [x.revenue, x.costs]));
  const monthsChart = `<div class="fin-months">${p.months.map((x) => `
      <div class="fin-month" title="${esc(monthName(x.month))}: ciro ${fmt(x.revenue)} · gider ${fmt(x.costs)} · ${x.net >= 0 ? 'kâr' : 'zarar'} ${fmt(Math.abs(x.net))}">
        <div class="fin-bars"><span class="fin-rev" style="height:${(x.revenue / maxM) * 100}%"></span><span class="fin-cost" style="height:${(x.costs / maxM) * 100}%"></span></div>
        <div class="fin-net" style="color:var(--${x.net >= 0 ? 'green' : 'red'})">${x.revenue || x.costs ? fmtShort(x.net) : ''}</div>
        <div class="muted small">${new Date(x.month + '-01T00:00').toLocaleDateString('tr-TR', { month: 'short' })}</div></div>`).join('')}</div>
    <div class="legend inline"><span class="legend-row"><span class="swatch" style="background:${PALETTE[0]}"></span>Ciro</span><span class="legend-row"><span class="swatch" style="background:${PALETTE[1]}"></span>Gider (ürün maliyeti dahil)</span></div>`;
  return `
    <div class="section"><h3>${esc(monthName(p.month))} sonucu</h3>${verdict}</div>
    <div class="tiles">
      <div class="tile"><span>Ciro</span><b>${fmt(c.revenue)}</b><small class="muted">${c.salesDays} satış günü</small></div>
      <div class="tile"><span>Toplam gider</span><b>${fmt(c.costs)}</b><small class="muted">işletme ${fmt(c.operating)} · ürün maliyeti ${fmt(c.itemsCost + c.staffCost + c.freeCost)}</small></div>
      <div class="tile"><span>${c.net >= 0 ? 'Net kâr' : 'Net zarar'}</span><b style="color:var(--${c.net >= 0 ? 'green' : 'red'})">${fmt(Math.abs(c.net))}</b><small class="muted">${c.revenue ? `ciroya oranı %${Math.round((Math.abs(c.net) / c.revenue) * 100)}` : ''}</small></div>
      <div class="tile"><span>Nakit akışı</span><b style="color:var(--${c.cashFlow >= 0 ? 'green' : 'red'})">${fmt(c.cashFlow)}</b><small class="muted">ciro − bu ay yapılan tüm ödemeler</small></div>
      ${be}
    </div>
    ${fore}
    ${table}
    <div class="dash-grid donuts">
      <div class="section"><h3>Giderlerin dağılımı</h3>${donut([
        ...c.byCategory.filter((x) => !x.goods).map((x, i) => ({ label: x.name, value: x.total, color: PALETTE[(i + 2) % PALETTE.length] })),
        { label: 'Ürün maliyeti', value: c.itemsCost + c.staffCost + c.freeCost, color: PALETTE[1] }], { title: 'Giderlerin dağılımı', empty: 'Bu ay gider yok.' })}</div>
      <div class="section"><h3>Ciro ve gider</h3>${donut([
        { label: c.net >= 0 ? 'Gider' : 'Ciroyla karşılanan gider', value: Math.min(c.costs, c.revenue), color: PALETTE[1] },
        { label: c.net >= 0 ? 'Kâr' : 'Karşılanmayan gider (zarar)', value: Math.abs(c.net), color: c.net >= 0 ? PALETTE[2] : PALETTE[7] }],
        { title: 'Ciro ve gider', center: c.coverage != null ? `%${Math.round(c.coverage)}` : '–', centerLabel: 'karşılama' })}</div>
    </div>
    <div class="section"><h3>Günlük ciro</h3>${columnChart(p.daily, {
      label: (x) => x.day, value: (x) => x.total, fmtValue: fmtShort,
      tick: (x, i) => (i % 5 === 0 || i === n - 1 ? String(i + 1) : ''),
      detail: (x) => `${new Date(x.day + 'T00:00').toLocaleDateString('tr-TR', { weekday: 'long', day: 'numeric', month: 'long' })} · ciro ${fmt(x.total)}${x.expenses ? ` · ödeme ${fmt(x.expenses)}` : ''}`,
    })}</div>
    <div class="section"><h3>Son 12 ay</h3>${monthsChart}</div>`;
}

function expensesView(l) {
  const rows = l.expenses.map((x) => `<tr>
      <td>${new Date(x.Day + 'T00:00').toLocaleDateString('tr-TR', { day: '2-digit', month: '2-digit' })}</td>
      <td>${esc(x.Category)}${x.Recurring ? ' <span class="pill" title="Her ay tekrarlanan sabit gider">sabit</span>' : ''}</td>
      <td>${esc(x.Note || '')}</td><td>${expMethodText(x.Method)}</td><td class="num">${fmt(x.Amount)}</td>
      <td class="num"><button data-exp-edit="${x.Id}">Düzelt</button> <button class="danger" data-exp-del="${x.Id}">Sil</button></td></tr>`).join('');
  const groups = groupSum(l.expenses, (x) => x.Category, (x) => x.Amount).sort((a, b) => b.value - a.value);
  return `
    ${l.recurringMissing ? `<div class="notice row"><span>Geçen ayın ${l.recurringMissing} sabit gideri (kira, internet…) bu aya henüz eklenmedi.</span><button class="primary" id="copyRecurring">Sabit giderleri bu aya ekle</button></div>` : ''}
    <div class="tiles">
      <div class="tile"><span>Bu ay ödenen</span><b>${fmt(l.total)}</b><small class="muted">${l.expenses.length} ödeme</small></div>
      ${groups.slice(0, 5).map((g) => `<div class="tile"><span>${esc(g.name)}</span><b>${fmt(g.value)}</b></div>`).join('')}
    </div>
    <div class="section table-wrap"><table>
      <thead><tr><th>Tarih</th><th>Gider türü</th><th>Açıklama</th><th>Ödeme</th><th class="num">Tutar</th><th></th></tr></thead>
      <tbody>${rows || '<tr><td colspan="6" class="muted">Bu ay gider girilmedi. Sağ üstteki "+ Gider ekle" ile kira, fatura, maaş gibi ödemeleri girin.</td></tr>'}</tbody></table></div>`;
}

function openExpense(x) {
  const cats = finState.list.categories;
  const today = new Date();
  const todayStr = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
  // Başka bir ay açıksa yeni gider o ayın ilk gününe (bu aysa bugüne) yazılır.
  const defDay = todayStr.startsWith(finState.month) ? todayStr : finState.month + '-01';
  const f = x ? { id: x.Id, day: x.Day, category: x.Category, note: x.Note || '', amount: x.Amount, method: x.Method || 'transfer', recurring: x.Recurring }
    : { id: '', day: defDay, category: '', note: '', amount: '', method: 'transfer', recurring: false };
  openModal({
    title: x ? 'Gideri düzelt' : 'Gider ekle',
    render: () => `
      <div class="field"><span>Gider türü</span>${chips('ecat', cats.map((c) => ({ value: c, label: esc(c) })), f.category)}
        <input name="ecategory" value="${esc(f.category)}" placeholder="Listede yoksa yazın" style="max-width:260px;margin-top:6px"></div>
      ${f.category.toLowerCase() === finState.list.goodsCategory.toLowerCase() ? `<div class="notice">Mal alımı kâr hesabında gider sayılmaz; satılan ürünün maliyeti satışta zaten düşülüyor. Yalnızca nakit akışında görünür.</div>` : ''}
      <div class="form-grid">
        <div class="field"><span>Tutar (TL)</span><input name="eamount" type="number" min="0" step="0.01" inputmode="decimal" value="${esc(f.amount)}"></div>
        <div class="field"><span>Ödeme tarihi</span><input name="eday" type="date" value="${esc(f.day)}"></div>
      </div>
      <div class="field"><span>Açıklama (isteğe bağlı)</span><input name="enote" value="${esc(f.note)}" placeholder="ör. Aralık kirası, Ahmet maaş"></div>
      <div class="field"><span>Ödeme şekli</span>${chips('emethod', EXPENSE_METHODS, f.method)}</div>
      <label class="row"><input type="checkbox" name="erecurring" ${f.recurring ? 'checked' : ''}> Her aya otomatik ekle (kira, internet, maaş… sabit gider)</label>
      <div class="muted small">İşaretlenince bu aydan sonraki aylara kendiliğinden eklenir; ay başında yeni aya da eklenir. Durdurmak için son aydakinin işaretini kaldırın.</div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Kaydet</button></div>`,
    bind: (box) => {
      const read = () => {
        f.category = box.querySelector('[name=ecategory]').value.trim();
        f.amount = box.querySelector('[name=eamount]').value;
        f.day = box.querySelector('[name=eday]').value;
        f.note = box.querySelector('[name=enote]').value;
        f.recurring = box.querySelector('[name=erecurring]').checked;
      };
      bindChips(box, 'ecat', (v) => { read(); f.category = v; box.querySelector('[name=ecategory]').value = v; renderModal(); });
      bindChips(box, 'emethod', (v) => { f.method = v; });
      box.querySelector('[name=ecategory]').oninput = (e) => box.querySelectorAll('[data-chips=ecat] button').forEach((b) => b.classList.toggle('on', b.dataset.value === e.target.value.trim()));
      if (!x) setTimeout(() => { const a = box.querySelector(f.category ? '[name=eamount]' : '[name=ecategory]'); if (a) a.focus(); }, 0);
      box.querySelector('#go').onclick = async () => {
        read();
        try {
          await api('expenses/save', { id: f.id, day: f.day, category: f.category, note: f.note, amount: f.amount, method: f.method, recurring: f.recurring });
          toast(x ? 'Gider düzeltildi' : 'Gider eklendi');
          closeModal();
          if (f.day && !f.day.startsWith(finState.month)) finState.month = f.day.slice(0, 7);
          loadFinance();
        } catch (e) { toast(e.message, true); }
      };
    },
  });
}

// Sütun grafiğinde üzerine gelince değer kutusu.
document.addEventListener('mouseover', (e) => {
  const col = e.target.closest && e.target.closest('.col[data-tip]');
  let tip = document.getElementById('colTip');
  if (!col) { if (tip) tip.hidden = true; return; }
  if (!tip) { tip = document.createElement('div'); tip.id = 'colTip'; tip.className = 'col-tip'; document.body.appendChild(tip); }
  tip.textContent = col.dataset.tip;
  tip.hidden = false;
  const b = col.getBoundingClientRect();
  tip.style.left = Math.min(window.innerWidth - tip.offsetWidth - 8, Math.max(8, b.left + b.width / 2 - tip.offsetWidth / 2)) + 'px';
  tip.style.top = Math.max(8, b.top - tip.offsetHeight - 8) + 'px';
});

// ---------- Bilgisayarlar (iCafe paneli yerine) ----------

const pcState = { tab: 'pcs', pcs: null, licenses: null, error: '', bootError: '', selected: new Set(), filter: '', raw: false };

// Bu ekranda yalnızca simülatör PC'leri görünür. Önce PlayCafe'deki Simülatör bölümü istasyonlarına
// bağlı iCafe PC'leri alınır; hiç bağlı yoksa iCafe alan adına bakılır (PC adındaki "ALPSTATION" sayılmaz).
const SIM_RE = /s[iıİI]m[uüUÜ]lasyon|s[iıİI]m[uüUÜ]lat[oöOÖ]r|simulat|^s[iıİI]m\b/i;
function simulatorPcs(pcs) {
  const linked = new Set(state.stations
    .filter((st) => st.icafePcName && SIM_RE.test(categoryOf(typeOfStation(st)) + ' ' + ((typeOfStation(st) || {}).Name || '')))
    .map((st) => st.icafePcName.toLowerCase()));
  if (linked.size) return pcs.filter((p) => linked.has((p.name || '').toLowerCase()));
  const sims = pcs.filter((p) => SIM_RE.test(p.area || ''));
  return sims.length ? sims : pcs.filter((p) => !/play\s*station|^ps\s*\d?$/i.test(p.area || ''));
}

async function loadPcs() {
  pcState.error = '';
  renderPcs();
  try {
    if (pcState.tab === 'pcs') {
      const r = await api('pcs/list');
      pcState.pcs = simulatorPcs(r.pcs);
      pcState.bootError = r.bootError || '';
    } else {
      pcState.licenses = await api('licenses');
    }
  } catch (e) { pcState.error = e.message; }
  if (view === 'pcs') renderPcs();
}

function pcStatus(p) {
  if (!p.enabled) return ['stock-out', 'Hizmet dışı'];
  if (p.inUse) return ['', `Kullanımda${p.member ? ' · ' + esc(p.member) : ''}`];
  if (p.online === false) return ['muted', 'Kapalı'];
  return ['', 'Boş'];
}

function renderPcs() {
  if (view !== 'pcs') return;
  const tabs = `<div class="row"><h2>Bilgisayarlar</h2><span class="spacer"></span>
    ${chips('pcTab', [{ value: 'pcs', label: "PC'ler" }, { value: 'licenses', label: 'Steam hesapları (lisans havuzu)' }], pcState.tab)}
    <button id="pcReload">Yenile</button></div>`;
  let body;
  if (pcState.error) body = `<div class="notice error">${esc(pcState.error)}</div>`;
  else if (pcState.tab === 'pcs') body = pcsTable();
  else body = licensesTable();
  $('#view').innerHTML = tabs + body;
}

function pcsTable() {
  if (!pcState.pcs) return '<p class="muted">iCafe\'den PC listesi alınıyor…</p>';
  const q = pcState.filter.toLowerCase();
  const list = pcState.pcs.filter((p) => !q || p.name.toLowerCase().includes(q) || (p.area || '').toLowerCase().includes(q));
  const sel = pcState.selected;
  const n = sel.size;
  return `
    ${pcState.bootError ? `<div class="notice">CCBoot PC listesi alınamadı, açma/kapatma komutları çalışmayabilir: ${esc(pcState.bootError)}</div>` : imagePanel()}
    <div class="section">
      <div class="row">
        <input id="pcFilter" placeholder="PC veya bölüm ara" value="${esc(pcState.filter)}" style="max-width:220px">
        <span class="muted">${n ? `${n} PC seçili` : 'İşlem için PC seçin'}</span>
        <span class="spacer"></span>
        <button data-pc-act="reboot" ${n ? '' : 'disabled'}>Yeniden başlat</button>
        <button data-pc-act="shutdown" ${n ? '' : 'disabled'}>Kapat</button>
        <button data-pc-act="poweron" ${n ? '' : 'disabled'}>Aç (uzaktan)</button>
        <button data-pc-act="lock" ${n ? '' : 'disabled'}>Girişi kilitle</button>
        <button data-pc-act="unlock" ${n ? '' : 'disabled'}>Giriş kilidini aç</button>
      </div>
    </div>
    <div class="section table-wrap"><table>
      <thead><tr><th style="width:36px"><input type="checkbox" id="pcAll" ${list.length && list.every((p) => sel.has(p.name)) ? 'checked' : ''}></th>
        <th>PC</th><th>Bölüm</th><th>Durum</th><th>Süre</th><th>IP</th><th>Kasa istasyonu</th><th></th></tr></thead>
      <tbody>${list.map((p) => {
        const [cls, label] = pcStatus(p);
        return `<tr>
          <td><input type="checkbox" data-pc-sel="${esc(p.name)}" ${sel.has(p.name) ? 'checked' : ''}></td>
          <td><b>${esc(p.name)}</b>${p.superClient ? ' <span class="badge">Süper istemci</span>' : ''}</td>
          <td class="muted">${esc(p.area || '')}</td>
          <td class="${cls}">${label}</td>
          <td class="muted">${p.inUse ? `${esc(p.duration || '')}${p.left ? ' · kalan ' + esc(p.left) : ''}` : ''}</td>
          <td class="muted">${esc(p.ip || '')}</td>
          <td>${p.station ? esc(p.station) : ''}</td>
          <td style="white-space:nowrap">
            <button data-pc-remote="${esc(p.name)}" ${p.ip ? "" : "disabled title=\"IP adresi yok (konsol ya da kapalı PC)\""}>Uzaktan bağlan</button>
            <button class="primary" data-pc-menu="${esc(p.name)}">Menü ▾</button>
          </td></tr>`;
      }).join('') || '<tr><td colspan="8" class="muted">PC bulunamadı.</td></tr>'}</tbody></table></div>
    <p class="muted">Oturum açma/kapatma, süre ve ürün işlemleri İstasyonlar ekranındadır.</p>`;
}

// Admin modu (CCBoot süper istemci): bir PC'de yapılan değişiklikler master imaja kaydedilir,
// diğer PC'ler yeniden başlayınca aynı değişiklikleri alır.
function imagePanel() {
  const sup = pcState.pcs.filter((p) => p.superClient);
  if (sup.length) {
    const p = sup[0];
    return `<div class="section image-panel active">
      <h2>🔧 İmaj güncelleme · <span class="stock-low">${esc(p.name)} admin modunda</span></h2>
      ${sup.length > 1 ? `<div class="notice error">Birden fazla PC admin modunda: ${sup.map((x) => esc(x.name)).join(', ')}. iCafe panelinden kontrol edin.</div>` : ''}
      <ol class="steps">
        <li class="done">Admin modu açıldı.</li>
        <li>${esc(p.name)} admin modunda açılmadıysa yeniden başlatın. Sonra o PC'de değişiklikleri yapın (oyun güncelleme, program kurma, ayar).
          <div class="row"><button data-img-reboot="${esc(p.name)}">PC'yi yeniden başlat</button><button data-pc-remote="${esc(p.name)}">Uzaktan bağlan</button></div></li>
        <li>Değişiklikler bitince PC'yi kapatın.
          <div class="row"><button data-img-shutdown="${esc(p.name)}">PC'yi kapat</button></div></li>
        <li>Admin modunu kapatın; değişiklikler imaja kaydedilir.
          <div class="row"><button class="primary" data-img-off="${esc(p.name)}">Admin modunu kapat ve kaydet</button></div></li>
      </ol></div>`;
  }
  const candidates = pcState.pcs.filter((p) => p.bootId && !p.inUse && p.enabled);
  const idleOthers = pcState.pcs.filter((p) => p.bootId && !p.inUse && p.online !== false);
  return `<div class="section image-panel">
    <h2>🔧 İmaj güncelleme (admin modu)</h2>
    <p class="muted">Bir PC'yi admin modunda açın, değişiklikleri yapın, kapatın ve admin modunu kapatın. Diğer PC'ler yeniden başlayınca aynı değişiklikleri alır.</p>
    <div class="row">
      <select id="imgPc" style="max-width:220px">${candidates.map((p) => `<option value="${esc(p.name)}">${esc(p.name)}${p.area ? ' · ' + esc(p.area) : ''}</option>`).join('') || '<option value="">Uygun PC yok</option>'}</select>
      <button class="primary" id="imgOn" ${candidates.length ? '' : 'disabled'}>Admin modunu aç</button>
      <span class="spacer"></span>
      <button id="imgRebootOthers" ${idleOthers.length ? '' : 'disabled'}>Boştaki PC'leri yeniden başlat (${idleOthers.length})</button>
    </div></div>`;
}

async function rebootIdlePcs() {
  const idle = pcState.pcs.filter((p) => p.bootId && !p.inUse && p.online !== false && !p.superClient).map((p) => p.name);
  const busy = pcState.pcs.filter((p) => p.inUse).map((p) => p.name);
  if (!idle.length) { toast('Yeniden başlatılacak boş PC yok'); return; }
  if (!await ask(`Boştaki ${idle.length} PC yeniden başlatılsın mı? Yeni imajı açılışta alırlar.\n${idle.join(', ')}${busy.length ? `\n\nKullanımdaki PC'ler atlanacak (müşteri çıkınca yeniden başlatın): ${busy.join(', ')}` : ''}`)) return;
  await pcCommand('pcs/power', { names: idle, type: 'reboot' }, `${idle.length} PC yeniden başlatılıyor`);
  setTimeout(loadPcs, 5000);
}

// iCafe panelindeki gibi: önce PC'nin diskleri listelenir, seçilen disklerle admin modu açılır/kapatılır.
function pickDisks(name, enable, disks) {
  return new Promise((resolve) => {
    let done = false;
    const finish = (v) => { if (!done) { done = true; resolve(v); } };
    // Varsayılan: imaj dosyaları (.vhd) seçili, ham diskler (\\.\O:) değil (panel de yalnızca imaj diskini gönderiyor).
    const pre = (d) => !/^\\\\\.\\/.test(d.path || d.name || '');
    const me = {
      title: `${esc(name)} · Admin modunu ${enable ? 'aç' : 'kapat'}`,
      render: () => `
        <p class="muted">${enable ? 'Admin modunda yazılacak diskleri seçin.' : 'Değişiklikler seçilen disklerin imajına yazılır ve açıklamalı bir geri yükleme noktası oluşturulur.'}</p>
        <div class="section table-wrap"><table>
          <thead><tr><th></th><th>Disk adı</th><th>Dizin</th></tr></thead>
          <tbody>${disks.map((d) => `<tr><td><input type="checkbox" data-disk="${esc(d.id)}" ${pre(d) ? 'checked' : ''}></td>
            <td>${esc(d.name)}</td><td class="muted">${esc(d.path)}</td></tr>`).join('')}</tbody></table></div>
        ${enable ? '' : `<div class="field"><span>Açıklama (imaj sürüm notu, ör. "Steam güncellendi")</span><input name="desc" maxlength="200"></div>`}
        <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Tamam</button></div>`,
      bind: (box) => {
        box.querySelector('[data-close]').addEventListener('click', () => finish(null));
        box.querySelector('#go').onclick = () => {
          const ids = [...box.querySelectorAll('[data-disk]:checked')].map((x) => Number(x.dataset.disk));
          if (!ids.length) { toast('En az bir disk seçin', true); return; }
          const desc = box.querySelector('[name=desc]');
          if (desc && !desc.value.trim()) { toast('Açıklama yazın', true); desc.focus(); return; }
          finish({ ids, description: desc ? desc.value.trim() : '' });
          closeModal();
        };
      },
    };
    openModal(me);
    // Pencere başka yoldan (Esc, dışına tıklama) kapanırsa iptal say.
    const watch = setInterval(() => { if (modal !== me) { clearInterval(watch); finish(null); } }, 300);
  });
}

async function setSuperClient(name, enable) {
  try {
    const list = await api('pcs/super', { name, enable });
    const pick = await pickDisks(name, enable, list.disks || []);
    if (!pick) return false;
    toast(`${name}: admin modu ${enable ? 'açılıyor' : 'kapatılıyor'}…`);
    const r = await api('pcs/super', { name, enable, deviceIds: pick.ids, description: pick.description });
    if (r.inSuper === enable) toast(enable ? `${name} admin moduna alındı` : `${name} admin modundan çıktı, değişiklikler kaydedildi`);
    else toast(`Komut iCafe'ye gönderildi ama CCBoot durumu ${r.inSuper === null ? 'okunamadı' : 'değişmedi'}. iCafe panelinden kontrol edin.`, true);
    await loadPcs();
    return r.inSuper === enable;
  } catch (e) { toast(e.message, true); return false; }
}

// Uzaktan bağlantı tarayıcıda yeni sekmede açılır (PlayCafe, PC'deki VNC sunucusuna köprü kurar).
// Önce iCafe bulutundan geçici link istenir (ağlar ayrı olsa da çalışır); alınamazsa yerel ağdaki VNC köprüsü açılır.
async function openRemote(name) {
  const win = window.open('about:blank', `vnc-${name}`);
  try {
    const r = await api('pcs/remote-link', { name });
    win.location = r.url;
  } catch (e) {
    toast(`${e.message}. Yerel ağ bağlantısı deneniyor.`, true);
    win.location = `/vnc.html?pc=${encodeURIComponent(name)}`;
  }
}

// iCafe'deki sağ tık menüsünün karşılığı: Güç, Oturum, Yönet, Kilit, Geçmiş.
function openPcMenu(name) {
  const p = () => (pcState.pcs || []).find((x) => x.name === name) || { name };
  const f = { form: '', method: 'cash', offers: null, offerError: '', offerId: '', history: null };
  const power = (type, label) => async () => {
    if (!await ask(`${name} ${label}?`)) return;
    await pcCommand('pcs/power', { names: [name], type }, 'Komut gönderildi');
    setTimeout(loadPcs, 3000);
  };
  const session = async (body, okText) => {
    try {
      await api('pcs/session', { name, ...body });
    } catch (e) {
      if (!e.message.startsWith('STATION:')) { toast(e.message, true); return; }
      const msg = e.message.slice(8);
      if (!await ask(`${msg}\n\nOturumu normalde İstasyonlar ekranından açın; böylece ürünler ve hesap bir arada olur.\nBuradan açılan oturumun ücretini iCafe tutar ve kasada görünmez. Yine de devam edilsin mi?`)) return;
      try { await api('pcs/session', { name, ...body, force: true }); } catch (e2) { toast(e2.message, true); return; }
    }
    toast(okText);
    closeModal();
    setTimeout(loadPcs, 1500);
  };
  const methodChips = () => chips('pm', [{ value: 'cash', label: 'Nakit' }, { value: 'card', label: 'Kart' }], f.method);
  const forms = {
    prepaid: () => `<div class="form-grid">${field('Süre (dakika)', '<input name="minutes" type="number" min="1" value="60">')}${field('Tutar (TL)', '<input name="amount" type="number" min="1">')}</div><div class="field"><span>Ödeme</span>${methodChips()}</div>
      <button class="primary" data-go="prepaid">Ön ödemeli oturumu başlat</button>`,
    postpaid: () => `<p class="muted">Süre boş bırakılırsa süresiz açılır (iCafe panelindeki gibi); çıkışta iCafe hesaplar.</p>
      <div class="row">${field('Saat', '<input name="hours" type="number" min="0" style="width:90px">')}${field('Dakika', '<input name="minutes" type="number" min="0" style="width:90px">')}</div>
      <button class="primary" data-go="postpaid">Sonradan ödemeli oturumu başlat</button>`,
    free: () => `<div class="row">${field('Saat', '<input name="hours" type="number" min="0" style="width:90px">')}${field('Dakika', '<input name="minutes" type="number" min="0" style="width:90px">')}</div>
      <button class="primary" data-go="free">Ücretsiz süre başlat</button>`,
    member: () => `${field('Üye hesabı (iCafe kullanıcı adı)', '<input name="member">')}
      <p class="muted">Süre üyenin iCafe bakiyesinden düşer.</p><button class="primary" data-go="member">Üye oturumu başlat</button>`,
    offer: () => {
      if (f.offerError) return `<div class="notice error">${esc(f.offerError)}</div>`;
      if (!f.offers) return '<p class="muted">Paketler yükleniyor…</p>';
      if (!f.offers.length) return '<p class="muted">Bu PC için paket yok.</p>';
      return `<div class="field"><span>Paket</span>${chips('offer', f.offers.map((o) => ({ value: o.id, label: `${esc(o.name || o.id)}${o.price ? ' · ' + fmt(o.price) : ''}` })), f.offerId)}</div>
        <div class="field"><span>Ödeme</span>${methodChips()}</div><button class="primary" data-go="offer">Paket oturumunu başlat</button>`;
    },
    checkout: () => `<p class="muted">iCafe'deki oturumu kapatır, iCafe'nin hesapladığı ücret seçilen ödeme şekliyle kaydedilir.</p>
      <div class="field"><span>Ödeme</span>${methodChips()}</div><button class="primary" data-go="checkout">Oturumu kapat</button>`,
    message: () => `${field('Mesaj', '<input name="message">')}<button class="primary" data-go="message">Gönder</button>`,
    history: () => historyView(f.history),
    check: () => {
      if (!f.check) return '<p class="muted">Bağlantı kontrol ediliyor… (birkaç saniye sürebilir)</p>';
      if (f.check.error) return `<div class="notice error">${esc(f.check.error)}</div>`;
      const icon = (ok) => (ok === true ? '✅' : ok === false ? '❌' : 'ℹ️');
      return `<h3>Uzaktan bağlantı testi</h3><table><tbody>${f.check.map((c) =>
        `<tr><td style="width:28px">${icon(c.ok)}</td><td><b>${esc(c.label)}</b><br><span class="muted">${esc(c.detail || '')}</span></td></tr>`).join('')}</tbody></table>
        <p class="muted">Bu sonuçların ekran görüntüsünü iletirseniz bağlantı sorunu buna göre çözülür.</p>`;
    },
  };
  openModal({
    title: `${esc(name)}`,
    wide: true,
    render: () => {
      const pc = p();
      return `<div class="pc-menu">
        <div class="pc-menu-col">
          <h3>Güç</h3>
          <button data-m="poweron">Uzaktan aç (Wake on LAN)</button>
          <button data-m="shutdown">Kapat</button>
          <button data-m="reboot">Yeniden başlat</button>
          <h3>Oturum</h3>
          <button data-m="prepaid" class="${f.form === 'prepaid' ? 'on' : ''}">Ön ödemeli oturum</button>
          <button data-m="postpaid" class="${f.form === 'postpaid' ? 'on' : ''}">Sonradan ödemeli oturum</button>
          <button data-m="offer" class="${f.form === 'offer' ? 'on' : ''}">Paket (offer) oturumu</button>
          <button data-m="member" class="${f.form === 'member' ? 'on' : ''}">Üye oturumu</button>
          <button data-m="free" class="${f.form === 'free' ? 'on' : ''}">Ücretsiz süre</button>
          <button data-m="checkout" class="${f.form === 'checkout' ? 'on' : ''}" ${pc.inUse ? '' : 'disabled'}>Oturumu kapat (hesap)</button>
          <button data-m="message" class="${f.form === 'message' ? 'on' : ''}" ${pc.inUse ? '' : 'disabled'}>Mesaj gönder</button>
        </div>
        <div class="pc-menu-col">
          <h3>Yönet</h3>
          <button data-m="remote" ${pc.ip ? "" : "disabled"}>Uzaktan bağlan (tarayıcıda)${pc.ip ? "" : " (IP yok)"}</button>
          <button data-m="remoteApp" ${pc.ip ? "" : "disabled"}>VNC programıyla aç (kasa PC'de)</button>
          <button data-m="check" class="${f.form === 'check' ? 'on' : ''}">Bağlantı testi</button>
          <button data-m="maintenance">${pc.enabled === false ? 'Bakımdan çıkar (hizmete al)' : 'Bakıma al (hizmet dışı)'}</button>
          <button data-m="admin">${pc.superClient ? 'Admin modunu kapat ve kaydet' : 'Admin modunu aç (süper istemci)'}</button>
          <h3>Kilit</h3>
          <button data-m="lock">Girişi kilitle</button>
          <button data-m="unlock">Giriş kilidini aç</button>
          <h3>Kayıtlar</h3>
          <button data-m="history" class="${f.form === 'history' ? 'on' : ''}">Oturum geçmişi ve fatura kayıtları</button>
        </div>
        <div class="pc-menu-form">${f.form ? forms[f.form]() : `<p class="muted">${pc.inUse ? `Kullanımda${pc.member ? ' · ' + esc(pc.member) : ''}${pc.duration ? ' · ' + esc(pc.duration) : ''}` : 'Boş'}${pc.station ? `<br>Kasada <b>${esc(pc.station)}</b> istasyonuna bağlı; oturumu İstasyonlar ekranından açmanız önerilir.` : ''}</p>`}</div>
      </div>`;
    },
    bind: (box) => {
      bindChips(box, 'pm', (v) => { f.method = v; });
      bindChips(box, 'offer', (v) => { f.offerId = v; });
      const pc = p();
      const handlers = {
        poweron: power('poweron', 'uzaktan açılsın mı'),
        shutdown: power('shutdown', 'kapatılsın mı'),
        reboot: power('reboot', 'yeniden başlatılsın mı'),
        remote: () => openRemote(name),
        remoteApp: () => pcCommand('pcs/remote', { name }, "VNC programı PlayCafe'nin kurulu olduğu bilgisayarda açılıyor"),
        maintenance: async () => {
          if (pc.enabled !== false && !await ask(`${name} bakıma alınsın mı? (Müşteri giriş yapamaz)`)) return;
          await pcCommand('pcs/outoforder', { names: [name], enabled: pc.enabled !== false }, 'Güncellendi');
          closeModal(); loadPcs();
        },
        admin: () => { closeModal(); toast('Admin modu için Bilgisayarlar ekranının üstündeki "İmaj güncelleme" kutusunu kullanın'); },
        lock: async () => { await pcCommand('pcs/lock', { names: [name], locked: true }, 'Giriş kilitlendi'); },
        unlock: async () => { await pcCommand('pcs/lock', { names: [name], locked: false }, 'Giriş kilidi açıldı'); },
      };
      box.querySelectorAll('[data-m]').forEach((b) => {
        b.onclick = async () => {
          const m = b.dataset.m;
          if (handlers[m]) { handlers[m](); return; }
          f.form = m;
          if (m === 'offer' && !f.offers) {
            api('pcs/offers', { name }).then((o) => { f.offers = o; }).catch((e) => { f.offerError = e.message; }).then(() => { if (modal) renderModal(); });
          }
          if (m === 'check') {
            f.check = null;
            api('pcs/remote-check', { name }).then((c) => { f.check = c; }).catch((e) => { f.check = { error: e.message }; }).then(() => { if (modal) renderModal(); });
          }
          if (m === 'history' && !f.history) {
            api('pcs/history', { name }).then((h) => { f.history = h; }).catch((e) => { f.history = { error: e.message }; }).then(() => { if (modal) renderModal(); });
          }
          renderModal();
        };
      });
      const v = (n) => (box.querySelector(`[name=${n}]`) || {}).value;
      box.querySelectorAll('[data-go]').forEach((b) => {
        b.onclick = async () => {
          const go = b.dataset.go;
          if (go === 'prepaid') await session({ kind: 'prepaid', amount: Number(v('amount')), minutes: Number(v('minutes')) || 0, method: f.method }, 'Ön ödemeli oturum başladı');
          if (go === 'postpaid') await session({ kind: 'postpaid', hours: Number(v('hours')) || 0, minutes: Number(v('minutes')) || 0 }, 'Oturum başladı');
          if (go === 'free') await session({ kind: 'free', hours: Number(v('hours')) || 0, minutes: Number(v('minutes')) || 0 }, 'Ücretsiz süre başladı');
          if (go === 'member') await session({ kind: 'member', member: v('member') }, 'Üye oturumu başladı');
          if (go === 'offer') {
            const o = (f.offers || []).find((x) => String(x.id) === String(f.offerId));
            if (!o) { toast('Paket seçin', true); return; }
            await session({ kind: 'offer', offerId: o.id, offerName: o.name, method: f.method }, 'Paket oturumu başladı');
          }
          if (go === 'checkout') {
            if (!await ask(`${name} oturumu kapatılsın mı?`)) return;
            await session({ kind: 'checkout', method: f.method }, 'Oturum kapatıldı');
          }
          if (go === 'message') {
            if (!v('message')) return;
            await pcCommand('pcs/message', { name, member: pc.member || '', message: v('message') }, 'Mesaj gönderildi');
          }
        };
      });
    },
  });
}

// iCafe'den gelen geçmiş kayıtları alan adları bilinmeden tablo olarak gösterilir.
function historyView(h) {
  if (!h) return '<p class="muted">Kayıtlar yükleniyor…</p>';
  if (h.error) return `<div class="notice error">${esc(h.error)}</div>`;
  const table = (title, rows) => {
    if (typeof rows === 'string') return `<h3>${title}</h3><div class="notice error">${esc(rows)}</div>`;
    if (!rows.length) return `<h3>${title}</h3><p class="muted">Kayıt yok.</p>`;
    const cols = [...new Set(rows.slice(0, 5).flatMap((r) => Object.keys(r)))]
      .filter((c) => rows.some((r) => r[c] !== null && r[c] !== '' && typeof r[c] !== 'object')).slice(0, 8);
    const label = (c) => c.replace(/^(log|pc|member|session|status)_/, '').replace(/_/g, ' ');
    return `<h3>${title}</h3><div class="table-wrap"><table><thead><tr>${cols.map((c) => `<th>${esc(label(c))}</th>`).join('')}</tr></thead>
      <tbody>${rows.slice(0, 50).map((r) => `<tr>${cols.map((c) => `<td>${esc(r[c] ?? '')}</td>`).join('')}</tr>`).join('')}</tbody></table></div>`;
  };
  return table('Oturum geçmişi', h.sessions) + table('Kullanım geçmişi', h.usage) + table('Fatura kayıtları', h.billing);
}

function licensesTable() {
  if (!pcState.licenses) return '<p class="muted">Lisans havuzu alınıyor…</p>';
  const locked = pcState.licenses.filter((l) => l.locked);
  return `
    <div class="section"><div class="row">
      <span>${pcState.licenses.length} hesap · <b class="${locked.length ? 'stock-out' : ''}">${locked.length} kilitli</b></span>
      <span class="spacer"></span>
      <label class="check"><input type="checkbox" id="licRaw" ${pcState.raw ? 'checked' : ''}> iCafe'den gelen ham bilgiyi göster</label>
      <button class="primary" id="licUnlockAll" ${locked.length ? '' : 'disabled'}>Kilitli olanların hepsini aç</button>
    </div></div>
    <div class="section table-wrap"><table>
      <thead><tr><th>Oyun / havuz</th><th>Hesap</th><th>Durum</th><th>PC</th><th>Üye</th><th></th></tr></thead>
      <tbody>${pcState.licenses.map((l, i) => `<tr>
        <td>${esc(l.pool || l.poolId || '')}</td><td><b>${esc(l.account || '')}</b></td>
        <td class="${l.locked ? 'stock-out' : ''}">${l.locked ? 'Kilitli' : 'Açık'}${l.status ? ` <span class="muted">(${esc(l.status)})</span>` : ''}</td>
        <td class="muted">${esc(l.pc || '')}</td><td class="muted">${esc(l.member || '')}</td>
        <td><button data-lic-unlock="${i}" ${l.account && l.poolId ? '' : 'disabled'}>Kilidi aç</button></td></tr>
        ${pcState.raw ? `<tr><td colspan="6" class="log">${esc(JSON.stringify(l.raw))}</td></tr>` : ''}`).join('')
        || '<tr><td colspan="6" class="muted">Lisans havuzunda hesap yok.</td></tr>'}</tbody></table></div>`;
}

async function pcCommand(route, body, ok) {
  try {
    const r = await api(route, body);
    toast(ok);
    return r;
  } catch (e) { toast(e.message, true); return null; }
}

$('#view').addEventListener('click', async (e) => {
  if (view !== 'pcs') return;
  const t = e.target;
  const names = [...pcState.selected];
  if (t.closest('[data-chips="pcTab"]') && t.dataset.value) { pcState.tab = t.dataset.value; loadPcs(); return; }
  if (t.id === 'pcReload') { loadPcs(); return; }
  if (t.dataset.pcMenu) { openPcMenu(t.dataset.pcMenu); return; }
  if (t.id === 'imgOn') {
    const name = $('#imgPc').value;
    if (!name || !await ask(`${name} admin modunda açılacak.\n\nBu modda o PC'de yapılan her değişiklik master imaja yazılır ve tüm PC'lere geçer. PC'de müşteri olmamalı.\n\nDevam edilsin mi?`)) return;
    if (await setSuperClient(name, true) && await ask(`${name} şimdi yeniden başlatılsın mı? (Admin modunda açılması için)`))
      await pcCommand('pcs/power', { names: [name], type: 'reboot' }, `${name} yeniden başlatılıyor`);
    return;
  }
  if (t.dataset.imgReboot) { if (await ask(`${t.dataset.imgReboot} yeniden başlatılsın mı?`)) await pcCommand('pcs/power', { names: [t.dataset.imgReboot], type: 'reboot' }, 'Yeniden başlatılıyor'); return; }
  if (t.dataset.imgShutdown) { if (await ask(`${t.dataset.imgShutdown} kapatılsın mı?`)) await pcCommand('pcs/power', { names: [t.dataset.imgShutdown], type: 'shutdown' }, 'Kapatılıyor'); setTimeout(loadPcs, 5000); return; }
  if (t.dataset.imgOff) {
    const name = t.dataset.imgOff;
    if (!await ask(`${name} kapatıldı mı?\n\nAdmin modu kapatılınca yapılan değişiklikler master imaja kaydedilir. PC açıkken kapatmayın.`)) return;
    if (await setSuperClient(name, false) && await ask('Değişiklikler kaydedildi. Boştaki PC\'ler yeni imajı alması için şimdi yeniden başlatılsın mı?')) await rebootIdlePcs();
    return;
  }
  if (t.id === 'imgRebootOthers') { await rebootIdlePcs(); return; }
  if (t.dataset.pcAct) {
    const act = t.dataset.pcAct;
    const label = { reboot: 'yeniden başlatılsın', shutdown: 'kapatılsın', poweron: 'uzaktan açılsın', lock: 'girişi kilitlensin', unlock: 'giriş kilidi açılsın' }[act];
    if (act !== 'unlock' && !await ask(`${names.length} PC ${label} mı?\n${names.join(', ')}`)) return;
    if (act === 'lock' || act === 'unlock') await pcCommand('pcs/lock', { names, locked: act === 'lock' }, 'Komut gönderildi');
    else {
      const r = await pcCommand('pcs/power', { names, type: act }, 'Komut gönderildi');
      if (r && r.missing.length) toast(`CCBoot'ta bulunamayan PC'ler: ${r.missing.join(', ')}`, true);
    }
    setTimeout(loadPcs, 3000);
    return;
  }
  if (t.dataset.pcRemote) { openRemote(t.dataset.pcRemote); return; }
  if (t.dataset.pcOoo) {
    const enabled = t.dataset.enabled === 'true';
    if (enabled && !await ask(`${t.dataset.pcOoo} hizmet dışı yapılsın mı? (Müşteri giriş yapamaz)`)) return;
    await pcCommand('pcs/outoforder', { names: [t.dataset.pcOoo], enabled }, 'Güncellendi');
    loadPcs();
    return;
  }
  if (t.dataset.pcMsg) {
    const message = prompt(`${t.dataset.pcMsg} ekranına gönderilecek mesaj:`);
    if (message) await pcCommand('pcs/message', { name: t.dataset.pcMsg, member: t.dataset.member, message }, 'Mesaj gönderildi');
    return;
  }
  if (t.dataset.licUnlock !== undefined) {
    const l = pcState.licenses[Number(t.dataset.licUnlock)];
    if (await pcCommand('licenses/unlock', { poolId: l.poolId, account: l.account }, `${l.account} kilidi açıldı`) !== null) loadPcs();
    return;
  }
  if (t.id === 'licUnlockAll') {
    const locked = pcState.licenses.filter((l) => l.locked && l.account && l.poolId);
    let ok = 0;
    for (const l of locked) { try { await api('licenses/unlock', { poolId: l.poolId, account: l.account }); ok++; } catch (err) { toast(`${l.account}: ${err.message}`, true); } }
    toast(`${ok}/${locked.length} hesabın kilidi açıldı`);
    loadPcs();
  }
});

$('#view').addEventListener('change', (e) => {
  if (view !== 'pcs') return;
  const t = e.target;
  if (t.dataset.pcSel) { if (t.checked) pcState.selected.add(t.dataset.pcSel); else pcState.selected.delete(t.dataset.pcSel); renderPcs(); }
  if (t.id === 'pcAll') {
    const q = pcState.filter.toLowerCase();
    pcState.pcs.filter((p) => !q || p.name.toLowerCase().includes(q) || (p.area || '').toLowerCase().includes(q))
      .forEach((p) => (t.checked ? pcState.selected.add(p.name) : pcState.selected.delete(p.name)));
    renderPcs();
  }
  if (t.id === 'licRaw') { pcState.raw = t.checked; renderPcs(); }
});

$('#view').addEventListener('input', (e) => {
  if (view !== 'pcs' || e.target.id !== 'pcFilter') return;
  pcState.filter = e.target.value;
  renderPcs();
  const f = $('#pcFilter'); f.focus(); f.setSelectionRange(f.value.length, f.value.length);
});

// PC durumları açıkken 20 sn'de bir yenilenir.
setInterval(() => { if (view === 'pcs' && pcState.tab === 'pcs' && !modal) loadPcs(); }, 5000);

// ---------- Stok ----------

// Seçilen kategori ve sıralama bu tarayıcıda hatırlanır.
const stockPrefs = (() => {
  const def = { cat: 'all', sort: 'category', dir: 1 };
  try { return { ...def, ...JSON.parse(localStorage.getItem('playcafe.stockPrefs') || '{}') }; } catch (e) { return def; }
})();
const saveStockPrefs = () => { try { localStorage.setItem('playcafe.stockPrefs', JSON.stringify(stockPrefs)); } catch (e) { /* kaydedilemezse her açılışta varsayılan */ } };
let stockData = null;
const NO_CAT = 'Kategorisiz';
const stockSorts = {
  name: (p) => p.Name, category: (p) => p.Category || NO_CAT, stock: (p) => (p.TrackStock ? p.Stock : -Infinity),
  min: (p) => (p.TrackStock ? p.MinStock : -Infinity), cost: (p) => p.Cost, price: (p) => p.Price,
  profit: (p) => (p.Cost ? p.Price - p.Cost : -Infinity),
  sub: (p) => (p.Subcategory || '~'),
};
// Stok ekranında toplu işlem için seçilen ürünler.
const stockSel = new Set();

async function loadStock() {
  let data;
  try { data = await api('stock'); } catch (e) { toast(e.message, true); return; }
  stockData = data;
  stockProducts = data.products;
  if (view === 'stock') renderStock();
}

function renderStock() {
  const data = stockData;
  const catOf = (p) => p.Category || NO_CAT;
  const cats = [...new Set(data.products.map(catOf))].sort((a, b) => a.localeCompare(b, 'tr'));
  if (stockPrefs.cat !== 'all' && !cats.includes(stockPrefs.cat)) stockPrefs.cat = 'all';
  const shown = data.products.filter((p) => stockPrefs.cat === 'all' || catOf(p) === stockPrefs.cat);
  const tracked = shown.filter((p) => p.TrackStock);
  const low = tracked.filter((p) => p.Stock <= p.MinStock);
  const value = tracked.reduce((a, p) => a + Math.max(0, p.Stock) * p.Cost, 0);
  const kind = { sale: 'Satış', in: 'Giriş', count: 'Sayım', staff: 'Personel' };
  const key = stockSorts[stockPrefs.sort] || stockSorts.category;
  const cmp = (x, y) => (typeof x === 'string' ? x.localeCompare(y, 'tr') : (x === y ? 0 : x < y ? -1 : 1));
  // Satışta olmayanlar her zaman en sonda; eşitlikte ada göre.
  const products = shown.slice().sort((a, b) => (b.Active - a.Active)
    || stockPrefs.dir * cmp(key(a), key(b)) || a.Name.localeCompare(b.Name, 'tr'));
  const th = (k, label, cls = '') => `<th class="${cls}" data-sort="${k}" style="cursor:pointer;user-select:none" title="Sıralamak için tıklayın">${label}${stockPrefs.sort === k ? (stockPrefs.dir > 0 ? ' ▲' : ' ▼') : ''}</th>`;
  const tabs = [{ value: 'all', label: `Tümü (${data.products.length})` },
    ...cats.map((c) => ({ value: c, label: `${esc(c)} (${data.products.filter((p) => catOf(p) === c).length})` }))];
  const names = new Set(shown.map((p) => p.Name));
  const moves = stockPrefs.cat === 'all' ? data.moves : data.moves.filter((m) => names.has(m.Name));
  $('#view').innerHTML = `
    <div class="row"><h2>Ürünler ve stok</h2><span class="spacer"></span>
      <button id="orderList" class="${data.products.some(needsOrder) ? 'warn-btn' : ''}">Sipariş listesi (${data.products.filter(needsOrder).length})</button>
      <button id="suggestSubs" title="Alt kategorisi boş ürünlere adından alt kategori ata (Kek, Cips, Gazlı İçecek…)">Alt kategori öner</button>
      <button id="importProducts">iCafe'den ürünleri aktar</button>
      <button class="primary" data-product-new>+ Yeni ürün</button></div>
    ${chips('stockCat', tabs, stockPrefs.cat)}
    ${stockSel.size ? `<div class="notice row bulk-bar"><b>${stockSel.size} ürün seçili</b><span class="spacer"></span>
      <button class="primary" id="bulkSub">Alt kategori ver…</button><button id="bulkClear">Seçimi temizle</button></div>` : ''}
    <div class="tiles">
      <div class="tile"><span>Ürün</span><b>${shown.length}</b></div>
      <div class="tile"><span>Azalan / biten</span><b class="${low.length ? 'stock-low' : ''}">${low.length}</b></div>
      <div class="tile"><span>Stok değeri (alış)</span><b>${fmt(value)}</b></div>
    </div>
    <div class="section table-wrap"><table>
      <thead><tr><th style="width:28px"><input type="checkbox" id="selAllStock" title="Görünenlerin hepsini seç" ${products.length && products.every((p) => stockSel.has(p.Id)) ? 'checked' : ''}></th>${th('name', 'Ürün')}${th('category', 'Kategori')}${th('sub', 'Alt kategori')}${th('stock', 'Stok', 'num')}${th('min', 'Min.', 'num')}${th('cost', 'Alış', 'num')}${th('price', 'Satış', 'num')}${th('profit', 'Kâr/adet', 'num')}<th></th></tr></thead>
      <tbody>${products.map((p) => `<tr class="${p.Active ? '' : 'muted'} ${stockSel.has(p.Id) ? 'sel' : ''}">
        <td><input type="checkbox" data-sel="${p.Id}" ${stockSel.has(p.Id) ? 'checked' : ''}></td>
        <td><b>${esc(p.Name)}</b>${p.Active ? '' : ' <span class="badge">Satışta değil</span>'}</td><td class="muted">${esc(p.Category)}</td>
        <td class="muted">${esc(p.Subcategory || '–')}</td>
        <td class="num">${p.TrackStock ? `<b class="${p.Stock <= 0 ? 'stock-out' : p.Stock <= p.MinStock ? 'stock-low' : ''}">${p.Stock}</b>` : '<span class="muted">takipsiz</span>'}</td>
        <td class="num">${p.TrackStock ? p.MinStock : ''}</td><td class="num">${fmt(p.Cost)}</td><td class="num">${fmt(p.Price)}</td>
        <td class="num">${p.Cost ? fmt(p.Price - p.Cost) : ''}</td>
        <td style="white-space:nowrap"><button class="primary" data-stock-in="${p.Id}">+ Mal girişi</button> <button data-stock-count="${p.Id}">Sayım</button> <button data-product-edit="${p.Id}">Düzenle</button></td>
      </tr>`).join('') || '<tr><td colspan="10" class="muted">Henüz ürün yok. "+ Yeni ürün" ile ekleyin ya da iCafe\'den aktarın.</td></tr>'}</tbody></table></div>
    <h2>Son stok hareketleri</h2>
    <div class="section table-wrap"><table>
      <thead><tr><th>Zaman</th><th>Ürün</th><th>İşlem</th><th class="num">Miktar</th><th class="num">Kalan</th><th>Not</th></tr></thead>
      <tbody>${moves.slice(0, 100).map((m) => `<tr>
        <td>${new Date(m.At).toLocaleString('tr-TR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}</td>
        <td>${esc(m.Name)}</td><td>${kind[m.Kind] || m.Kind}</td>
        <td class="num">${m.Qty > 0 ? '+' : ''}${m.Qty}</td><td class="num">${m.Balance}</td><td class="muted">${esc(m.Note || '')}</td>
      </tr>`).join('') || '<tr><td colspan="6" class="muted">Henüz hareket yok.</td></tr>'}</tbody></table></div>`;
}

let stockProducts = [];

function openStockForm(productId, mode) {
  const p = stockProducts.find((x) => x.Id === productId);
  const t = new Date();
  const todayStr = `${t.getFullYear()}-${String(t.getMonth() + 1).padStart(2, '0')}-${String(t.getDate()).padStart(2, '0')}`;
  const ex = { method: 'transfer' };
  openModal({
    title: `${esc(p.Name)} · ${mode === 'in' ? 'Mal girişi' : 'Sayım'}`,
    render: () => mode === 'in' ? `
      <p class="muted">Şu anki stok: <b>${p.Stock}</b></p>
      <div class="form-grid">
        ${field('Gelen adet', '<input name="qty" type="number" min="1">')}
        ${field('Birim alış fiyatı (TL, boş = değişmez)', `<input name="unitCost" type="number" step="0.01" placeholder="${p.Cost}">`)}
      </div>
      ${field('Not (tedarikçi, fatura no…)', '<input name="note">')}
      <label class="row"><input type="checkbox" name="asExpense"> Gider olarak da yaz (Gelir-Gider'e "Mal alımı")</label>
      <div id="expFields" hidden>
        <div class="form-grid">
          ${field('Ödeme tarihi', `<input name="expDay" type="date" value="${todayStr}">`)}
          <div class="field"><span>Tutar</span><b id="expTotal">—</b></div>
        </div>
        <div class="field"><span>Ödeme şekli</span>${chips('expMethod', EXPENSE_METHODS, ex.method)}</div>
        <p class="muted small">Tutar = gelen adet × birim alış fiyatı. Mal alımı kârdan düşülmez (maliyet satışta düşülür), nakit akışında görünür.</p>
      </div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Stoğa ekle</button></div>` : `
      <p class="muted">Sistemdeki stok: <b>${p.Stock}</b>. Rafta saydığınız adedi girin, fark kayıtlara geçer.</p>
      ${field('Sayılan adet', `<input name="qty" type="number" min="0" value="${Math.max(0, p.Stock)}">`)}
      ${field('Not', '<input name="note" placeholder="ör. haftalık sayım, fire">')}
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Kaydet</button></div>`,
    bind: (box) => {
      const v = (n) => (box.querySelector(`[name=${n}]`) || {}).value;
      const asExp = box.querySelector('[name=asExpense]');
      if (asExp) {
        const total = () => { const q = Number(v('qty')) || 0; const c = Number(v('unitCost')) || p.Cost || 0; box.querySelector('#expTotal').textContent = q && c ? fmt(q * c) : '—'; };
        asExp.onchange = () => { box.querySelector('#expFields').hidden = !asExp.checked; total(); };
        box.querySelector('[name=qty]').oninput = total;
        box.querySelector('[name=unitCost]').oninput = total;
        bindChips(box, 'expMethod', (m) => { ex.method = m; });
      }
      box.querySelector('#go').onclick = async () => {
        const expense = !!(asExp && asExp.checked);
        await act(mode === 'in' ? 'stock/in' : 'stock/count', { productId, qty: Number(v('qty')), unitCost: Number(v('unitCost')) || 0, note: v('note'),
          expense, expenseDay: v('expDay') || '', expenseMethod: ex.method }, expense ? 'Stok güncellendi, gider yazıldı' : 'Stok güncellendi');
        closeModal();
        loadStock();
      };
    },
  });
}

// ---------- Sipariş listesi ----------
// Satışta olan, stoğu takip edilen ve minimum stoğa inmiş/altına düşmüş ürünler.
// Önerilen sipariş: stoğu minimumun iki katına tamamlayan adet (elle değiştirilebilir).
const needsOrder = (p) => p.Active && p.TrackStock && p.Stock <= p.MinStock;
const suggestedQty = (p) => Math.max(1, Math.max(p.MinStock * 2, p.MinStock + 1) - Math.max(0, p.Stock));

// Son açılan sipariş kategorisi hatırlanır.
let orderCat = null;

function openOrderList() {
  // Her kategori (İçecek, Yiyecek, Oyuncak…) ayrı sipariş listesi: genelde tedarikçileri farklıdır.
  const ocat = (p) => p.Category || "Diğer";
  const all = stockProducts.filter(needsOrder)
    .sort((a, b) => (a.Category || '').localeCompare(b.Category || '', 'tr') || a.Name.localeCompare(b.Name, 'tr'));
  const qty = {};
  all.forEach((p) => { qty[p.Id] = suggestedQty(p); });
  const cats = [...new Set(all.map(ocat))];
  let cat = cats.includes(orderCat) ? orderCat : cats[0];
  const list = () => all.filter((p) => ocat(p) === cat);
  const lines = () => list().filter((p) => qty[p.Id] > 0);
  const text = () => `${state ? state.cafeName : 'PlayCafe'} · ${cat} sipariş listesi · ${new Date().toLocaleDateString('tr-TR')}\n\n`
    + lines().map((p) => `- ${p.Name}: ${qty[p.Id]} adet`).join('\n');
  openModal({
    title: 'Sipariş listesi',
    wide: true,
    render: () => {
      if (!all.length) return `<div class="notice">Minimum stoğun altına düşen ürün yok.</div><div class="footer"><button data-close>Kapat</button></div>`;
      const cur = list();
      const total = lines().reduce((a, p) => a + qty[p.Id] * p.Cost, 0);
      return `
      <div class="station-tabs">${cats.map((c) => `<button data-order-cat="${esc(c)}" class="${c === cat ? 'on' : ''}">${esc(c)} <span class="pill warn-pill">${all.filter((p) => ocat(p) === c).length}</span></button>`).join('')}</div>
      <p class="muted"><b>${esc(cat)}</b>: minimum stoğa inen veya altına düşen ${cur.length} ürün. Önerilen adet stoğu minimumun iki katına tamamlar; değiştirebilirsiniz (0 = siparişe ekleme).</p>
      <div class="table-wrap"><table>
        <thead><tr><th>Ürün</th><th class="num">Stok</th><th class="num">Min.</th><th class="num">Sipariş (adet)</th><th class="num">Birim alış</th><th class="num">Tutar</th></tr></thead>
        <tbody>${cur.map((p) => `<tr>
          <td><b>${esc(p.Name)}</b></td>
          <td class="num"><b class="${p.Stock <= 0 ? 'stock-out' : 'stock-low'}">${p.Stock}</b></td><td class="num">${p.MinStock}</td>
          <td class="num"><input type="number" min="0" step="1" data-order-qty="${p.Id}" value="${qty[p.Id]}" style="width:80px;text-align:right"></td>
          <td class="num">${p.Cost ? fmt(p.Cost) : '<span class="muted">–</span>'}</td>
          <td class="num" data-order-sum="${p.Id}">${p.Cost ? fmt(qty[p.Id] * p.Cost) : ''}</td></tr>`).join('')}</tbody>
        <tfoot><tr><td colspan="5" class="num"><b>Tahmini toplam (alış)</b></td><td class="num"><b id="orderTotal">${fmt(total)}</b></td></tr></tfoot>
      </table></div>
      <div class="footer">
        <button data-close>Kapat</button><span class="spacer"></span>
        <button id="orderCopy">${esc(cat)} listesini kopyala</button>
        <button id="orderPrint">Yazdır</button>
        <button class="primary" id="orderReceive" title="Sipariş geldiğinde: bu listedeki adetler mal girişi olarak stoğa eklenir">${esc(cat)} geldi · stoğa ekle</button>
      </div>`;
    },
    bind: (box) => {
      box.querySelectorAll('[data-order-cat]').forEach((b) => {
        b.onclick = () => { cat = b.dataset.orderCat; orderCat = cat; renderModal(); };
      });
      box.querySelectorAll('[data-order-qty]').forEach((i) => {
        i.oninput = () => {
          const p = all.find((x) => x.Id === i.dataset.orderQty);
          qty[p.Id] = Math.max(0, Math.floor(Number(i.value) || 0));
          const cell = box.querySelector(`[data-order-sum="${p.Id}"]`);
          if (cell && p.Cost) cell.textContent = fmt(qty[p.Id] * p.Cost);
          box.querySelector('#orderTotal').textContent = fmt(lines().reduce((a, x) => a + qty[x.Id] * x.Cost, 0));
        };
      });
      const copy = box.querySelector('#orderCopy');
      if (!copy) return;
      copy.onclick = async () => {
        try { await navigator.clipboard.writeText(text()); toast('Sipariş listesi kopyalandı (WhatsApp / e-postaya yapıştırabilirsiniz)'); }
        catch (e) { toast('Kopyalanamadı: ' + e.message, true); }
      };
      box.querySelector('#orderPrint').onclick = () => {
        const w = window.open('', '_blank', 'width=700,height=800');
        if (!w) { toast('Yazdırma penceresi açılamadı (açılır pencere engelli olabilir)', true); return; }
        w.document.write(`<!doctype html><meta charset="utf-8"><title>${esc(cat)} sipariş listesi</title>
          <style>body{font:14px system-ui,sans-serif;margin:24px}table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid #ccc;padding:6px;text-align:left}.n{text-align:right}</style>
          <h2>${esc(state ? state.cafeName : 'PlayCafe')} · ${esc(cat)} sipariş listesi</h2><p>${new Date().toLocaleDateString('tr-TR')}</p>
          <table><tr><th>Ürün</th><th class="n">Adet</th></tr>
          ${lines().map((p) => `<tr><td>${esc(p.Name)}</td><td class="n">${qty[p.Id]}</td></tr>`).join('')}</table>`);
        w.document.close(); w.focus(); w.print();
      };
      box.querySelector('#orderReceive').onclick = async () => {
        const items = lines();
        if (!items.length) { toast('Listede adet yok', true); return; }
        if (!await ask(`${items.length} ürün için listedeki adetler stoğa eklensin mi?\n(Mal girişi olarak kaydedilir; gelmeyen ürünün adedini önce 0 yapın.)`, { ok: 'Stoğa ekle', danger: false })) return;
        try {
          for (const p of items) await api('stock/in', { productId: p.Id, qty: qty[p.Id], unitCost: 0, note: 'Sipariş listesinden' });
          toast(`${cat}: ${items.length} ürün stoğa eklendi`);
        } catch (e) { toast(e.message, true); }
        closeModal();
        loadStock();
      };
    },
  });
}

// Seçilen ürünlere toplu alt kategori.
function openBulkSubcategory() {
  const chosen = stockProducts.filter((p) => stockSel.has(p.Id));
  const cats = [...new Set(chosen.map((p) => p.Category).filter(Boolean))];
  const known = [...new Set(stockProducts.filter((p) => !cats.length || cats.includes(p.Category)).map((p) => p.Subcategory).filter(Boolean))]
    .sort((a, b) => a.localeCompare(b, 'tr'));
  openModal({
    title: `${chosen.length} ürüne alt kategori`,
    render: () => `
      <p class="muted">${chosen.slice(0, 12).map((p) => esc(p.Name)).join(', ')}${chosen.length > 12 ? ` ve ${chosen.length - 12} ürün daha` : ''}</p>
      ${known.length ? `<div class="field"><span>Var olanlardan seç</span>${chips('sub', known.map((s) => ({ value: s, label: esc(s) })), null)}</div>` : ''}
      <div class="field"><span>ya da yeni alt kategori yazın</span><input name="sub" placeholder="ör. Bisküvi" style="max-width:260px"></div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Uygula</button></div>`,
    bind: (box) => {
      const input = box.querySelector('[name=sub]');
      bindChips(box, 'sub', (v) => { input.value = v; });
      box.querySelector('#go').onclick = async () => {
        const subcategory = input.value.trim();
        if (!subcategory) { input.focus(); toast('Alt kategori seçin ya da yazın', true); return; }
        const r = await act('products/subcategory', { ids: chosen.map((p) => p.Id), subcategory }, null);
        toast(`${r.count} ürün: ${subcategory}`);
        stockSel.clear();
        closeModal();
        loadStock();
      };
    },
  });
}

// Ürün tanımı: yeni üründe açılış stoğu da girilir; mevcut üründe stok yalnızca mal girişi / sayımla değişir.
function openProductForm(productId) {
  const p = productId ? stockProducts.find((x) => x.Id === productId)
    : { Id: '', Name: '', Category: '', Subcategory: '', Price: 0, Cost: 0, TrackStock: true, MinStock: 5, Stock: 0, Active: true, IcafeProductId: '' };
  const categories = [...new Set(stockProducts.map((x) => x.Category).filter(Boolean))];
  openModal({
    title: p.Id ? `${esc(p.Name)} · Düzenle` : 'Yeni ürün',
    render: () => `
      <div class="form-grid">
        ${field('Ürün adı', `<input name="name" value="${esc(p.Name)}">`)}
        ${field('Kategori (zorunlu)', `<input name="cat" value="${esc(p.Category || '')}" list="prodCats" required placeholder="Yiyecek, İçecek, Oyuncak…">`)}
        ${field('Alt kategori (isteğe bağlı, ör. Kek, Cips, Gazlı İçecek)', `<input name="sub" value="${esc(p.Subcategory || '')}" list="prodSubs" placeholder="Ad yazılınca tahmin edilir; tanınmazsa boş kalır">`)}
        ${field('Satış fiyatı (TL)', `<input name="price" type="number" min="0" step="0.5" value="${p.Price || ''}">`)}
        ${field('Alış fiyatı (TL, kâr hesabı için)', `<input name="cost" type="number" min="0" step="0.01" value="${p.Cost || ''}">`)}
        ${p.Id ? field('Stok', `<input value="${p.Stock}" disabled>`) : field('Açılış stoğu (adet)', '<input name="initial" type="number" min="0" value="0">')}
        ${field('Min. stok (altına inince uyarı)', `<input name="min" type="number" min="0" value="${p.MinStock}">`)}
        ${field('iCafe ürün ID (isteğe bağlı)', `<input name="ic" value="${esc(p.IcafeProductId || '')}">`)}
      </div>
      <datalist id="prodCats">${categories.map((c) => `<option value="${esc(c)}">`).join('')}</datalist>
      <datalist id="prodSubs">${[...new Set(stockProducts.filter((x) => !p.Category || x.Category === p.Category).map((x) => x.Subcategory).filter(Boolean))]
        .sort((a, b) => a.localeCompare(b, 'tr')).map((c) => `<option value="${esc(c)}">`).join('')}</datalist>
      ${checkbox('track', 'Stok takibi (satışta stoktan düşsün)', p.TrackStock)}
      ${checkbox('active', 'Satışta (kasadaki ürün listesinde görünsün)', p.Active)}
      ${p.Id ? '<p class="muted">Stok miktarını değiştirmek için Mal girişi veya Sayım kullanın; böylece her değişiklik hareketlerde kayıtlı kalır.</p>' : ''}
      <div class="footer">
        ${p.Id ? '<button class="danger" id="del">Ürünü sil</button><span class="spacer"></span>' : ''}
        <button data-close>Vazgeç</button><button class="primary" id="go">Kaydet</button></div>`,
    bind: (box) => {
      const v = (n) => (box.querySelector(`[name=${n}]`) || {}).value;
      // Ad veya kategori yazılırken alt kategori tahmin edilip kutuya yazılır; tahmin yoksa boş kalır.
      // Alt kategoriyi elle yazdıysanız (ya da ürünün zaten bir alt kategorisi varsa) üzerine yazılmaz.
      const subEl = box.querySelector('[name=sub]');
      let auto = subEl.value === '' ? '' : null; // null: elle girilmiş, dokunma
      let timer = null, seq = 0;
      subEl.addEventListener('input', () => { auto = subEl.value === '' ? '' : null; subEl.classList.remove('guessed'); });
      const guess = () => {
        clearTimeout(timer);
        timer = setTimeout(async () => {
          if (auto === null) return;
          const my = ++seq;
          try {
            const r = await api('products/suggest-sub', { name: v('name'), category: v('cat') });
            if (my !== seq || auto === null || subEl.value !== auto) return;
            subEl.value = auto = r.subcategory || '';
            subEl.classList.toggle('guessed', !!auto);
            subEl.title = auto ? 'Adından tahmin edildi; değiştirebilirsiniz' : '';
          } catch (e) { /* tahmin yapılamadı: kutu olduğu gibi kalır */ }
        }, 250);
      };
      box.querySelector('[name=name]').addEventListener('input', guess);
      box.querySelector('[name=cat]').addEventListener('input', guess);
      box.querySelector('[name=cat]').addEventListener('change', guess);
      box.querySelector('#go').onclick = async () => {
        const product = {
          Id: p.Id, Name: v('name'), Category: (v('cat') || '').trim(), Subcategory: v('sub'), Price: Number(v('price')) || 0, Cost: Number(v('cost')) || 0,
          MinStock: Number(v('min')) || 0, IcafeProductId: v('ic'),
          TrackStock: box.querySelector('#track').checked, Active: box.querySelector('#active').checked,
        };
        if (!product.Category) { toast('Kategori seçin (Yiyecek, İçecek, Oyuncak…)', true); box.querySelector('[name=cat]').focus(); return; }
        if (await act('products/upsert', { product, initialStock: Number(v('initial')) || 0 }, p.Id ? 'Ürün güncellendi' : 'Ürün eklendi')) {
          closeModal();
          loadStock();
        }
      };
      const del = box.querySelector('#del');
      if (del) del.onclick = async () => {
        if (!await ask(`"${p.Name}" silinsin mi? Geçmiş satışlar ve stok hareketleri korunur.`)) return;
        await act('products/delete', { id: p.Id }, 'Ürün silindi');
        closeModal();
        loadStock();
      };
    },
  });
}

$('#view').addEventListener('click', async (e) => {
  if (view !== 'stock') return;
  const catBtn = e.target.closest('[data-chips="stockCat"] [data-value]');
  if (catBtn && stockData) { stockPrefs.cat = catBtn.dataset.value; saveStockPrefs(); renderStock(); return; }
  const sortTh = e.target.closest('th[data-sort]');
  if (sortTh && stockData) {
    const k = sortTh.dataset.sort;
    stockPrefs.dir = stockPrefs.sort === k ? -stockPrefs.dir : 1;
    stockPrefs.sort = k;
    saveStockPrefs(); renderStock(); return;
  }
  const add = e.target.closest('[data-stock-in]');
  const count = e.target.closest('[data-stock-count]');
  const edit = e.target.closest('[data-product-edit]');
  if (add) openStockForm(add.dataset.stockIn, 'in');
  if (count) openStockForm(count.dataset.stockCount, 'count');
  if (edit) openProductForm(edit.dataset.productEdit);
  if (e.target.closest('[data-product-new]')) openProductForm(null);
  if (e.target.closest('#orderList')) openOrderList();
  // Toplu seçim ve alt kategori.
  const selBox = e.target.closest('[data-sel]');
  if (selBox) { if (selBox.checked) stockSel.add(selBox.dataset.sel); else stockSel.delete(selBox.dataset.sel); renderStock(); return; }
  if (e.target.id === 'selAllStock') {
    const ids = [...document.querySelectorAll('[data-sel]')].map((x) => x.dataset.sel);
    if (e.target.checked) ids.forEach((id) => stockSel.add(id)); else ids.forEach((id) => stockSel.delete(id));
    renderStock(); return;
  }
  if (e.target.id === 'bulkClear') { stockSel.clear(); renderStock(); return; }
  if (e.target.id === 'bulkSub') { openBulkSubcategory(); return; }
  if (e.target.id === 'suggestSubs') {
    try {
      const r = await api('products/suggest-subcategories', {});
      toast(r.count ? `${r.count} ürüne alt kategori atandı` : 'Adından tanınan, alt kategorisi boş ürün yok');
      loadStock();
    } catch (err) { toast(err.message, true); }
    return;
  }
  if (e.target.id === 'importProducts') {
    try {
      const r = await api('icafe/import-products', {});
      toast(`${r.added} yeni ürün, ${r.updated} güncellendi`);
      if (!r.added && !r.updated && r.fields.length) toast('Ürün alanları tanınmadı: ' + r.fields.join(', '), true);
      loadStock();
    } catch (err) { toast(err.message, true); }
  }
});

// ---------- Kampanyalar ----------
// "2 saat oyna 30 dk bizden" gibi süre kampanyaları. Oturum başlarken uyan kampanya otomatik eklenir;
// hesapta bedava dakikalar süre ücretinden düşülür, süreli oturumda bedava süre limite eklenir.

const campState = { data: null };
const DAY_NAMES = ['Paz', 'Pzt', 'Sal', 'Çar', 'Per', 'Cum', 'Cmt'];
const DAY_ORDER = [1, 2, 3, 4, 5, 6, 0];
const durText = (m) => (m >= 60 && m % 60 === 0 ? `${m / 60} saat` : m > 60 ? `${Math.floor(m / 60)} saat ${m % 60} dk` : `${m} dk`);
const campaignTitle = (c) => c.Name || `${durText(c.PlayMinutes)} oyna ${durText(c.FreeMinutes)} bizden`;

function campaignLine(s) {
  if (s.free || !(s.campaigns || []).length) return '';
  const info = s.campaignFree ? `${s.campaignFree} dk bedava` : s.campaignBonus ? `+${s.campaignBonus} dk hediye` : 'kampanya';
  return `<div class="sub-line campaign-tag" title="${esc(s.campaigns.join(' / '))}">🎁 ${esc(info)}</div>`;
}

function campaignWhen(c, types) {
  const parts = [];
  parts.push(c.Types && c.Types.length ? c.Types.map((k) => (types.find((t) => t.key === k) || { name: '?' }).name).join(', ') : 'Tüm bölümler');
  parts.push(c.Days && c.Days.length ? DAY_ORDER.filter((d) => c.Days.includes(d)).map((d) => DAY_NAMES[d]).join(' ') : 'Her gün');
  if (c.FromHour !== c.ToHour) parts.push(`${String(c.FromHour).padStart(2, '0')}:00–${String(c.ToHour).padStart(2, '0')}:00 arası başlayan`);
  if (c.DateFrom || c.DateTo) parts.push(`${c.DateFrom ? fmtDay(c.DateFrom) : '…'} – ${c.DateTo ? fmtDay(c.DateTo) : '…'}`);
  parts.push(c.Repeat ? 'her turda tekrar' : 'oturum başına bir kez');
  return parts.join(' · ');
}
const fmtDay = (d) => new Date(d + 'T00:00').toLocaleDateString('tr-TR', { day: 'numeric', month: 'short', year: 'numeric' });

async function loadCampaigns() {
  try { campState.data = await api('campaigns'); } catch (e) { $('#view').innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  if (view === 'campaigns') renderCampaigns();
}

function renderCampaigns() {
  const el = $('#view');
  const { list, usage, types } = campState.data;
  el.innerHTML = `
    <div class="row"><h2>Kampanyalar</h2><span class="spacer" style="flex:1"></span><button class="primary" id="addCampaign">+ Kampanya ekle</button></div>
    <p class="muted">Oturum başlatılırken bölüme, güne ve saate uyan kampanya otomatik eklenir. Hesapta bedava dakikalar süre ücretinden düşülür; birden fazla kampanya uyarsa müşteriye en avantajlısı uygulanır. Süreli oturumda bedava süre limite eklenir (2 saat seçilince 2 saat 30 dk açılır, ücreti 2 saat). Kasiyer başlatırken "Kampanyasız" seçebilir.</p>
    ${list.length ? `<div class="campaign-list">${list.map((c) => {
      const u = usage[c.Id];
      return `<div class="section campaign-card ${c.Active ? '' : 'off'}">
        <div class="row"><b class="campaign-name">🎁 ${esc(campaignTitle(c))}</b><span class="badge">${c.Active ? 'Açık' : 'Kapalı'}</span></div>
        <div>${durText(c.PlayMinutes)} oynayana <b>${durText(c.FreeMinutes)} bedava</b></div>
        <div class="muted small">${esc(campaignWhen(c, types))}</div>
        <div class="muted small">Son 30 gün: ${u ? `${u.count} hesapta uygulandı, toplam ${durText(u.minutes)} bedava verildi` : 'henüz uygulanmadı'}</div>
        <div class="row"><button data-camp-toggle="${c.Id}">${c.Active ? 'Durdur' : 'Başlat'}</button>
          <button data-camp-edit="${c.Id}">Düzenle</button><span style="flex:1"></span>
          <button class="danger" data-camp-del="${c.Id}">Sil</button></div>
      </div>`;
    }).join('')}</div>` : '<div class="empty">Henüz kampanya yok. <b>+ Kampanya ekle</b> ile başlayın (ör. 2 saat oyna 30 dk bizden).</div>'}`;
  $('#addCampaign').onclick = () => openCampaign(null);
  el.querySelectorAll('[data-camp-edit]').forEach((b) => { b.onclick = () => openCampaign(list.find((c) => c.Id === b.dataset.campEdit)); });
  el.querySelectorAll('[data-camp-toggle]').forEach((b) => {
    b.onclick = async () => {
      const c = list.find((x) => x.Id === b.dataset.campToggle);
      try { await api('campaigns/save', { ...campBody(c), active: !c.Active }); toast(c.Active ? 'Kampanya durduruldu' : 'Kampanya başladı'); loadCampaigns(); } catch (e) { toast(e.message, true); }
    };
  });
  el.querySelectorAll('[data-camp-del]').forEach((b) => {
    b.onclick = async () => {
      const c = list.find((x) => x.Id === b.dataset.campDel);
      if (!c || !(await ask(`"${campaignTitle(c)}" kampanyası silinsin mi? Açık oturumlardaki kampanya hesap kapanana kadar geçerli kalır.`, { ok: 'Sil' }))) return;
      try { await api('campaigns/delete', { id: c.Id }); toast('Kampanya silindi'); loadCampaigns(); } catch (e) { toast(e.message, true); }
    };
  });
}

const campBody = (c) => ({
  id: c.Id || '', name: c.Name || '', playMinutes: c.PlayMinutes, freeMinutes: c.FreeMinutes, repeat: !!c.Repeat, active: c.Active !== false,
  types: c.Types || [], days: c.Days || [], fromHour: c.FromHour || 0, toHour: c.ToHour || 0, dateFrom: c.DateFrom || '', dateTo: c.DateTo || '',
});

function openCampaign(c) {
  const types = campState.data.types;
  const f = c ? { ...c, Types: [...(c.Types || [])], Days: [...(c.Days || [])] }
    : { Name: '', PlayMinutes: 120, FreeMinutes: 30, Repeat: true, Active: true, Types: [], Days: [], FromHour: 0, ToHour: 0, DateFrom: '', DateTo: '' };
  const presets = [[60, 15], [120, 30], [180, 60]];
  const hourOpts = (sel) => Array.from({ length: 25 }, (_, h) => `<option value="${h}" ${h === sel ? 'selected' : ''}>${String(h).padStart(2, '0')}:00</option>`).join('');
  openModal({
    title: c ? 'Kampanyayı düzenle' : 'Kampanya ekle',
    render: () => `
      <div class="field"><span>Hazır</span><div class="chips">${presets.map(([p, fr]) => `<button type="button" data-preset="${p}:${fr}">${durText(p)} oyna ${durText(fr)} bizden</button>`).join('')}</div></div>
      <div class="row" style="gap:12px;flex-wrap:wrap;align-items:flex-end">
        <label class="field"><span>Oynanan süre (dk)</span><input name="play" type="number" min="1" value="${f.PlayMinutes}" style="max-width:120px"></label>
        <label class="field"><span>Bedava süre (dk)</span><input name="free" type="number" min="1" value="${f.FreeMinutes}" style="max-width:120px"></label>
        <label class="field" style="flex:1;min-width:200px"><span>Ad (boş bırakılırsa otomatik)</span><input name="cname" maxlength="60" value="${esc(f.Name || '')}" placeholder="ör. Hafta içi happy hour"></label>
      </div>
      <div class="campaign-note" id="campPreview"></div>
      <label class="check"><input type="checkbox" id="cRepeat" ${f.Repeat ? 'checked' : ''}> Her turda tekrar etsin (ör. 4 saat oynayana 2 × bedava süre)</label>
      <div class="field"><span>Geçerli bölümler (hiçbiri seçilmezse tümü)</span><div class="check-row">${types.map((t) => `<label class="check"><input type="checkbox" data-ctype="${esc(t.key)}" ${f.Types.includes(t.key) ? 'checked' : ''}> ${esc(t.name)}</label>`).join('')}</div></div>
      <div class="field"><span>Günler (hiçbiri seçilmezse her gün)</span><div class="check-row">${DAY_ORDER.map((d) => `<label class="check"><input type="checkbox" data-cday="${d}" ${f.Days.includes(d) ? 'checked' : ''}> ${DAY_NAMES[d]}</label>`).join('')}</div></div>
      <div class="row" style="gap:12px;flex-wrap:wrap;align-items:flex-end">
        <label class="field"><span>Başlangıç saati</span><select id="cFrom" style="max-width:110px">${hourOpts(f.FromHour || 0)}</select></label>
        <label class="field"><span>Bitiş saati</span><select id="cTo" style="max-width:110px">${hourOpts(f.ToHour || 0)}</select></label>
        <label class="field"><span>İlk gün (isteğe bağlı)</span><input name="dfrom" type="date" value="${f.DateFrom || ''}" style="max-width:170px"></label>
        <label class="field"><span>Son gün (isteğe bağlı)</span><input name="dto" type="date" value="${f.DateTo || ''}" style="max-width:170px"></label>
      </div>
      <p class="muted small">Saat aralığı oturumun başladığı saate bakar; ikisi aynıysa tüm gün geçerlidir. 22:00–02:00 gibi gece yarısını geçebilir.</p>
      <label class="check"><input type="checkbox" id="cActive" ${f.Active ? 'checked' : ''}> Kampanya açık</label>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary big" id="go">Kaydet</button></div>`,
    bind: (box) => {
      const play = box.querySelector('[name=play]'), free = box.querySelector('[name=free]');
      const preview = () => {
        const p = Number(play.value) || 0, fr = Number(free.value) || 0;
        const rep = box.querySelector('#cRepeat').checked;
        box.querySelector('#campPreview').textContent = p > 0 && fr > 0
          ? `Örnek: ${durText(p)} süreli açılan oturum ${durText(p + fr)} oynar, ücreti ${durText(p)}. Süresiz oturumda ${durText(p + fr)} oynayan ${durText(p)} öder${rep ? `; ${durText(2 * (p + fr))} oynayan ${durText(2 * p)} öder` : ''}.`
          : '';
      };
      box.querySelectorAll('[data-preset]').forEach((b) => { b.onclick = () => { const [p, fr] = b.dataset.preset.split(':'); play.value = p; free.value = fr; preview(); }; });
      play.oninput = preview; free.oninput = preview; box.querySelector('#cRepeat').onchange = preview;
      preview();
      box.querySelector('#go').onclick = async () => {
        const body = {
          id: f.Id || '', name: box.querySelector('[name=cname]').value.trim(),
          playMinutes: Number(play.value) || 0, freeMinutes: Number(free.value) || 0,
          repeat: box.querySelector('#cRepeat').checked, active: box.querySelector('#cActive').checked,
          types: [...box.querySelectorAll('[data-ctype]:checked')].map((x) => x.dataset.ctype),
          days: [...box.querySelectorAll('[data-cday]:checked')].map((x) => Number(x.dataset.cday)),
          fromHour: Number(box.querySelector('#cFrom').value), toHour: Number(box.querySelector('#cTo').value),
          dateFrom: box.querySelector('[name=dfrom]').value, dateTo: box.querySelector('[name=dto]').value,
        };
        try { await api('campaigns/save', body); toast('Kampanya kaydedildi'); closeModal(); loadCampaigns(); } catch (e) { toast(e.message, true); }
      };
    },
  });
}

// ---------- Ayarlar ----------

let cfg = null;

let icafePcs = [];

async function loadSettings() {
  try { cfg = await api('settings'); } catch (e) { toast(e.message, true); return; }
  if (view === 'settings') renderSettings();
  // iCafe PC adları, istasyonlardaki "iCafe PC adı" alanında seçenek olarak çıkar.
  if (cfg.settings.Icafe.Enabled) {
    try {
      icafePcs = await api('icafe/pcs');
      $('#icafePcList').innerHTML = icafePcs.map((p) => `<option value="${esc(p.name)}">${esc(p.area || '')}</option>`).join('');
    } catch (e) { /* bağlantı yoksa elle yazılır */ }
  }
}

function openImportPcs() {
  const f = { pcs: null, error: '', type: cfg.settings.StationTypes.some((t) => t.Key === 'sim') ? 'sim' : cfg.settings.StationTypes[0].Key, picked: new Set() };
  const linkedTo = (name) => cfg.stations.find((st) => (st.IcafePcName || '').toLowerCase() === name.toLowerCase());
  api('icafe/pcs').then((pcs) => {
    f.pcs = pcs;
    pcs.forEach((p) => { if (!linkedTo(p.name)) f.picked.add(p.name); });
    if (modal) renderModal();
  }).catch((e) => { f.error = e.message; if (modal) renderModal(); });
  openModal({
    title: "iCafe'den PC ekle",
    render: () => {
      if (f.error) return `<div class="notice error">${esc(f.error)}</div>`;
      if (!f.pcs) return '<p class="muted">iCafe PC listesi yükleniyor…</p>';
      return `
        <p class="muted">Eklemek istediğiniz PC'leri işaretleyin. Her PC, iCafe'deki adıyla istasyon olarak eklenir; oturum başlatınca o PC'nin iCafe ekranı açılır.</p>
        <div class="field"><span>Hangi bölüme eklensin?</span>
          <select id="importType" style="max-width:280px">${cfg.settings.StationTypes.map((t) => `<option value="${esc(t.Key)}" ${t.Key === f.type ? 'selected' : ''}>${esc(t.Name)}</option>`).join('')}</select></div>
        <div class="table-wrap"><table><tbody>${f.pcs.map((p) => {
          const linked = linkedTo(p.name);
          return `<tr><td style="width:40px"><input type="checkbox" data-pc="${esc(p.name)}" ${linked ? 'disabled' : ''} ${f.picked.has(p.name) ? 'checked' : ''}></td>
            <td><b>${esc(p.name)}</b></td><td class="muted">${esc(p.area || '')}</td>
            <td class="muted">${linked ? `Zaten bağlı: ${esc(linked.Name)}` : ''}</td></tr>`;
        }).join('') || '<tr><td class="muted">iCafe\'de PC bulunamadı.</td></tr>'}</tbody></table></div>
        <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="go">Seçilenleri ekle</button></div>`;
    },
    bind: (box) => {
      const type = box.querySelector('#importType');
      if (type) type.onchange = () => { f.type = type.value; };
      box.querySelectorAll('[data-pc]').forEach((c) => {
        c.onchange = () => { if (c.checked) f.picked.add(c.dataset.pc); else f.picked.delete(c.dataset.pc); };
      });
      const go = box.querySelector('#go');
      if (go) go.onclick = async () => {
        const r = await act('icafe/import-pcs', { names: [...f.picked], type: f.type });
        toast(`${r.added} PC eklendi. Tarifesini Bölümler ve tarifeler'den kontrol edin.`);
        closeModal();
        loadSettings();
      };
    },
  });
}

const val = (id) => $('#' + id).value;
const num = (id) => Number(String(val(id)).replace(',', '.')) || 0;
const checked = (id) => $('#' + id).checked;
const input = (id, value, type = 'text', extra = '') => `<input id="${id}" type="${type}" value="${esc(value ?? '')}" ${extra}>`;
const field = (label, html) => `<label class="field"><span>${label}</span>${html}</label>`;
const checkbox = (id, label, on) => `<label class="check"><input type="checkbox" id="${id}" ${on ? 'checked' : ''}> ${label}</label>`;

function renderSettings() {
  // VR bölümü kendi verisini yükler (ayarlar çizildikten hemen sonra).
  setTimeout(() => { renderVrSettings(); loadVr(); });
  const s = cfg.settings;
  if (!s.Tv) s.Tv = {};
  const typeOpts = (sel) => s.StationTypes.map((t) => `<option value="${esc(t.Key)}" ${t.Key === sel ? 'selected' : ''}>${esc(t.Name)}</option>`).join('');
  const plugOpts = (sel) => [['none', 'Yok'], ['shelly', 'Shelly (Gen1)'], ['shelly2', 'Shelly Plus/Gen2+'], ['tasmota', 'Tasmota'], ['url', 'Özel URL (CEC, Home Assistant…)'], ['samsung', 'Samsung TV (IP kumandası)']]
    .map(([v, l]) => `<option value="${v}" ${v === sel ? 'selected' : ''}>${l}</option>`).join('');

  $('#view').innerHTML = `
    <div class="section"><h2>Yönetim şifresi</h2>
      <div class="row"><button id="adminChange">Yönetim şifresini değiştir</button>
        <span class="muted">Dashboard, Raporlar, Gelir-Gider, Kampanyalar ve Ayarlar bu şifreyle açılır; 5 dakika işlem yapılmazsa kapanır. Şifre unutulursa kasa bilgisayarında data\\yonetim.key dosyası silinir, sonraki açılışta yeni şifre belirlenir.</span></div>
    </div>
    <div class="section"><h2>Logo</h2>
      <div class="row">
        ${cfg.logo ? `<img class="logo-preview" src="/logo?v=${encodeURIComponent(cfg.logo)}" alt="Logo">` : '<span class="muted">Logo yok, varsayılan işaret kullanılıyor.</span>'}
        <input type="file" id="logoFile" accept="image/png,image/jpeg,image/gif,image/webp,image/x-icon" hidden>
        <button class="primary" id="logoPick">${cfg.logo ? 'Logoyu değiştir' : 'Logo yükle'}</button>
        ${cfg.logo ? '<button class="danger" id="logoDel">Logoyu kaldır</button>' : ''}
      </div>
      <p class="muted">PNG, JPG, GIF, WEBP veya ICO; en fazla 1 MB. Kasa ekranının üstünde, tarayıcı sekmesinde ve istasyon ekranlarında (boşken) görünür. Arka planı şeffaf PNG en iyi sonucu verir.</p>
    </div>

    ${cfg.portWarning ? `<div class="notice error">${esc(cfg.portWarning)}</div>` : ''}
    <div class="section"><h2>Genel</h2><div class="form-grid">
      ${field('Kafe adı', input('g_name', s.CafeName))}
      ${field('Minimum ücretlendirme (dk)', input('g_min', s.MinimumMinutes, 'number'))}
      ${field('Süre yuvarlama (dk)', input('g_round', s.RoundMinutes, 'number'))}
      ${field('Bitiş uyarısı (dk önce)', input('g_warn', s.WarnMinutes, 'number'))}
      ${field('Gün başlangıç saati (00:00 ile bu saat arası önceki güne yazılır)', `<select id="g_daystart">${Array.from({ length: 13 }, (_, h) => `<option value="${h}" ${(s.DayStartHour ?? 6) === h ? 'selected' : ''}>${String(h).padStart(2, '0')}:00${h === 0 ? ' (gece yarısı)' : ''}</option>`).join('')}</select>`)}
      ${field('Fiyat yuvarlama (TL, 0 = kuruş)', input('g_price', s.PriceRounding, 'number', 'step="0.5"'))}
      ${field('Kademe toleransı (dk)', input('g_tol', s.StepTolerance, 'number', 'min="0"'))}
      ${field(`Port (yeniden başlatınca geçerli; şu an ${cfg.listenPort}. 80 için önce yönetici izni gerekir, KURULUM.md)`, input('g_port', s.Port, 'number'))}
    </div><button class="primary" data-save="settings">Kaydet</button></div>

    <div class="section"><h2>VR gözlükler</h2><div id="vrSettings"></div></div>

    <div class="section"><h2>Bölümler ve tarifeler</h2>
      <p class="muted">Her bölüm (PlayStation, VIP oda, okey, VR…) ve her tarife ayrı fiyatlandırılır. İki fiyat türü var:<br>
      <b>Saatlik:</b> Oturum dakika bazında hesaplanır (ör. saatlik 120 TL ise 30 dk = 60 TL). "Min. süre" boşsa Genel'deki minimum süre kullanılır.<br>
      <b>Kademeli:</b> "… dakikaya kadar … TL" satırları girilir (ör. 30 dk → 200 TL, 60 dk → 250 TL). Süre son satırı aşınca tablo tekrar eder:
      90 dk = 250 + 200 = 450 TL. Sınırı Genel'deki tolerans kadar aşan oturum alt kademeden ücretlendirilir.<br>
      Ücreti girilmemiş tarifeyle oturum başlatılamaz.<br>
      <b>Sekme:</b> İstasyonlar ekranında bölümün hangi sekmede görüneceği. Aynı sekme adını yazdığınız bölümler tek sekmede toplanır
      (ör. PlayStation ve VIP PlayStation Odası → "PlayStation"). Yeni bir ad yazarak yeni sekme açabilirsiniz.</p>
      <datalist id="categoryList">${[...new Set(s.StationTypes.map((t) => t.Category || t.Name))].map((c) => `<option value="${esc(c)}">`).join('')}</datalist>
      ${s.StationTypes.map((t, ti) => `<div class="type-block">
        <div class="row">
          <input id="t_${ti}_name" value="${esc(t.Name)}" class="type-name">
          <label class="row muted">Sekme <input id="t_${ti}_cat" value="${esc(t.Category || t.Name)}" list="categoryList" style="width:170px"></label>
          <label class="row muted">Min. süre (dk) <input id="t_${ti}_min" type="number" min="0" value="${t.MinimumMinutes || ''}" style="width:80px"></label>
          <span class="spacer"></span>
          <span class="muted">${cfg.stations.filter((x) => x.Type === t.Key).length} istasyon</span>
          <button class="danger" data-type-del="${ti}">Bölümü sil</button>
        </div>
        <table><thead><tr><th>Tarife adı</th><th>Fiyat türü</th><th>Ücret</th><th></th></tr></thead><tbody>${t.Rates.map((r, ri) => {
          const stepped = r.Steps && r.Steps.length > 0;
          const steps = stepped ? r.Steps : [];
          return `<tr>
          <td style="width:200px;vertical-align:top">${input(`r_${ti}_${ri}_n`, r.Name)}</td>
          <td style="width:140px;vertical-align:top"><select id="r_${ti}_${ri}_mode" data-rate-mode="${ti}:${ri}">
            <option value="hourly" ${stepped ? '' : 'selected'}>Saatlik</option><option value="steps" ${stepped ? 'selected' : ''}>Kademeli</option></select></td>
          <td>${stepped ? `
            <div class="steps-edit">${steps.map((x, si) => `<div class="row">
              ${input(`s_${ti}_${ri}_${si}_m`, x.UpTo || '', 'number', 'min="1" style="width:80px"')} <span class="muted">dk'ya kadar</span>
              ${input(`s_${ti}_${ri}_${si}_p`, x.Price || '', 'number', `min="0" step="0.5" style="width:110px" class="${x.Price > 0 ? '' : 'missing'}"`)} <span class="muted">TL</span>
              <button class="danger" data-step-del="${ti}:${ri}:${si}">Sil</button></div>`).join('')}
              <button data-step-add="${ti}:${ri}">+ Kademe</button>
              <div class="muted step-preview">${stepPreview(steps)}</div>
            </div>`
            : `${input(`r_${ti}_${ri}_h`, r.Hourly || '', 'number', `min="0" step="0.5" placeholder="Saatlik ücret (TL)" style="max-width:180px" class="${r.Hourly > 0 ? '' : 'missing'}"`)}`}</td>
          <td style="width:60px;vertical-align:top"><button class="danger" data-rate-del="${ti}:${ri}">Sil</button></td></tr>`;
        }).join('')}</tbody></table>
        <button data-rate-add="${ti}">+ Tarife</button>
      </div>`).join('')}
      <div class="footer"><button data-type-add>+ Yeni bölüm</button><button class="primary" data-save="settings">Kaydet</button></div></div>

    <div class="section"><h2>İstasyonlar</h2>
      <p class="muted"><b>iCafe PC adı</b> girilen istasyonlarda (bilgisayar, simülatör) oturum başlatınca iCafe ekranı açılır, süre bitince kilitlenir, hesap alınınca iCafe oturumu kapanır.
      <b>Uyarı ekranı</b> linkini PlayStation yanındaki tablet/telefonda açın: kalan süre, son dakikalar ve "Süre doldu" uyarısı orada görünür.
      İsterseniz TV'yi akıllı prize (Shelly/Tasmota) bağlayıp süre bitince kapattırabilirsiniz.
      <b>Samsung TV (IP kumandası)</b> seçilirse TV prizden kesilmez: oturum açılınca TV açılır ve PlayStation girişine geçer, süre dolunca ya da hesap alınınca TV'de AlpStation ekranı (puan QR'ı, sonra bekleme ekranı) açılır.
      IP sütununa TV'nin IP adresini yazın. <b>Kapat</b> düğmesi AlpStation ekranını açar; ilk seferde TV'de çıkan "İzin ver" sorusunu kumandayla onaylayın.</p>
      <div class="table-wrap"><table><thead><tr><th>Ad</th><th>Bölüm</th><th>iCafe PC adı</th><th>Priz / TV</th><th>IP</th><th>Açma URL / HDMI</th><th>Kapatma URL / TV MAC</th><th>Ekran</th><th></th></tr></thead>
      <tbody>${cfg.stations.map((st, i) => `<tr>
        <td>${input(`s_${i}_name`, st.Name)}</td>
        <td><select id="s_${i}_type">${typeOpts(st.Type)}</select></td>
        <td>${input(`s_${i}_pc`, st.IcafePcName, 'text', `list="icafePcList" placeholder="${st.Type === 'sim' ? 'iCafe\'deki PC adı' : 'iCafe PC değilse boş'}"`)}</td>
        <td><select id="s_${i}_plug">${plugOpts(st.Plug.Type)}</select></td>
        <td>${input(`s_${i}_host`, st.Plug.Host, 'text', 'placeholder="192.168.1.50"')}</td>
        ${st.Plug.Type === 'samsung'
          ? `<td><select id="s_${i}_hdmi">${[['', 'Değiştirme'], ['HDMI1', 'HDMI 1'], ['HDMI2', 'HDMI 2'], ['HDMI3', 'HDMI 3'], ['HDMI4', 'HDMI 4']].map(([v, l]) => `<option value="${v}" ${v === (st.Plug.Hdmi || '') ? 'selected' : ''}>${l}</option>`).join('')}</select></td>
             <td>${input(`s_${i}_mac`, st.Plug.Mac, 'text', 'placeholder="Kablosuzsa otomatik"')}</td>`
          : `<td>${input(`s_${i}_on`, st.Plug.OnUrl)}</td><td>${input(`s_${i}_off`, st.Plug.OffUrl)}</td>`}
        <td style="white-space:nowrap">${st.Id ? `<a href="/ekran.html?ad=${encodeURIComponent(st.Name)}" target="_blank" style="color:var(--accent)">Uyarı</a> · <a href="/tv.html?ad=${encodeURIComponent(st.Name)}" target="_blank" style="color:var(--accent)">TV</a>` : ''}</td>
        <td style="white-space:nowrap"><button data-plug="${st.Id}:True">Aç</button> <button data-plug="${st.Id}:False">Kapat</button> <button class="danger" data-st-del="${i}">Sil</button></td>
      </tr>`).join('')}</tbody></table></div>
      <datalist id="icafePcList">${icafePcs.map((p) => `<option value="${esc(p.name)}">${esc(p.area || '')}</option>`).join('')}</datalist>
      <div class="footer"><button id="importPcs" ${s.Icafe.Enabled ? '' : 'disabled'}>iCafe'den PC ekle (simülatör)</button><button data-st-add>+ İstasyon</button><button class="primary" data-save="stations">Kaydet</button></div></div>

    <div class="section"><h2>Ürünler</h2><p class="muted">Ürün ekleme, fiyat ve stok artık tek yerde: <b>Ürünler ve stok</b> sekmesi.</p></div>


    <div class="section"><h2>TV ekranı (Samsung)</h2>
      <p class="muted">İstasyonlar tablosunda "Samsung TV" seçilen TV'lerde gösterilir. Bekleme ekranında istasyon adı, bilgi satırları, web sitesi, misafir Wi-Fi QR'ı ve Level Up Club QR'ı yer alır.
      Süre dolunca ve hesap alındıktan sonra cihaza özel puan QR'ı çıkar. Puan QR'ının linki aşağıdaki gizli anahtarla imzalanır; aynı anahtar kulüp sitesine de girilir.</p>
      <div class="form-grid">
        ${field('Misafir Wi-Fi adı', input('tv_ssid', s.Tv.WifiSsid))}
        ${field('Wi-Fi şifresi', input('tv_wpass', s.Tv.WifiPassword, 'text', 'autocomplete="off" placeholder="Boşsa Wi-Fi QR gösterilmez"'))}
        ${field('Güvenlik', `<select id="tv_wsec"><option value="WPA" ${s.Tv.WifiSecurity !== 'nopass' ? 'selected' : ''}>WPA/WPA2</option><option value="nopass" ${s.Tv.WifiSecurity === 'nopass' ? 'selected' : ''}>Şifresiz</option></select>`)}
        ${field('Web sitesi', input('tv_site', s.Tv.Website))}
        ${field('Level Up Club adresi', input('tv_club', s.Tv.ClubUrl, 'text', 'placeholder="https://alpstation.tr/club"'))}
        ${field('Puan QR\'ı süresi (hesaptan sonra, dk)', input('tv_after', s.Tv.AfterMinutes, 'number', 'min="1" max="30"'))}
        ${field('Kulüp gizli anahtarı', input('tv_secret', s.Tv.ClubSecret, 'text', 'autocomplete="off" class="mono" placeholder="Boşsa kaydedince üretilir"'))}
      </div>
      <div class="field"><span>Bekleme ekranı bilgi satırları (her satır ayrı madde)</span><textarea id="tv_info" rows="4">${esc(s.Tv.InfoText || '')}</textarea></div>
      <div class="footer"><button class="primary" data-save="settings">Kaydet</button></div></div>

    <div class="section"><h2>iCafeCloud bağlantısı</h2>
      <p class="muted">iCafeCloud yönetim paneli > Ayarlar > API ayarları bölümünden API anahtarı oluşturun. Kafe ID panel adresinde ve API sayfasında yazar.</p>
      ${checkbox('i_on', 'Bağlantı açık', s.Icafe.Enabled)}
      <div class="form-grid">
        ${field('Kafe ID', input('i_cafe', s.Icafe.CafeId))}
        ${field('API anahtarı (isteğe bağlı: boşsa ya da IP değişip reddedilirse panel girişi kullanılır)', input('i_key', s.Icafe.ApiKey, 'password'))}
        ${field('Bulut sunucu (iCafe API ayarlarındaki "Bulut Sunucu")', input('i_base', s.Icafe.ApiBase, 'text', 'placeholder="https://eu21.icafecloud.com"'))}
      </div>
      ${checkbox('i_ctrl', 'iCafe PC oturumlarını bu uygulamadan yönet (ekran aç / kilitle / oturumu kapat)', s.Icafe.ControlPcs)}
      ${checkbox('i_orders', 'Satılan ürünleri iCafeCloud\'a da sipariş olarak işle (iCafe stoğu da düşsün istiyorsanız)', s.Icafe.SendOrders)}
      ${field('Uzaktan bağlantı programı (boş bırakılırsa kurulu VNC programı kendiliğinden bulunur)', input('i_remote', s.Icafe.RemoteCommand, 'text', 'placeholder=\'Boş = otomatik. Örnek: "C:\\Program Files\\TightVNC\\tvnviewer.exe" {ip}\''))}
      <p class="muted">Bilgisayarlar ekranındaki "VNC programıyla aç" seçeneği bu programı <b>bu sunucunun çalıştığı bilgisayarda</b> açar.</p>
      <h3>Panel girişi (uzaktan bağlantı için)</h3>
      <p class="muted">"Uzaktan bağlan" düğmesi iCafe paneline bu hesapla girip PC'den bağlantı ister; kasa PC başka ağda olsa da çalışır. Bu iş için ayrı bir personel hesabı kullanın. Parola bu bilgisayarda şifreli saklanır, ekrana geri gelmez. Kullanıcı adını silip kaydederseniz parola da silinir.</p>
      <div class="form-grid">
        ${field('Lisans adı (panele girerken yazılan)', input('i_plic', s.Icafe.PanelLicense, 'text', 'autocomplete="off"'))}
        ${field('Personel kullanıcı adı', input('i_puser', s.Icafe.PanelUser, 'text', 'autocomplete="off"'))}
        ${field('Parola', input('i_ppass', '', 'password', `autocomplete="new-password" placeholder="${cfg.panelPasswordSet ? 'Kayıtlı. Değiştirmek için yazın' : 'Parolayı yazın'}"`))}
      </div>
      <div class="footer"><button id="icafeTest">Bağlantıyı test et</button><button class="primary" data-save="settings">Kaydet</button></div></div>

    <div class="section"><h2>Ödeal POS</h2>
      <p class="muted"><b>Manuel:</b> Hesap alınınca tutar ekranda büyük gösterilir, kasiyer Ödeal cihazından çeker ve "Ödeme alındı"ya basar.<br>
      <b>Otomatik (API):</b> Tutar doğrudan Ödeal cihazına gider. Bunun için Ödeal'den entegrasyon anahtarları (merchant key, secret key) ve cihaz adı gerekir; anahtarlar gelince bu bağlantı tamamlanacak.</p>
      <div class="form-grid">
        ${field('Mod', `<select id="o_mode"><option value="manual" ${s.Odeal.Mode === 'manual' ? 'selected' : ''}>Manuel</option><option value="api" ${s.Odeal.Mode === 'api' ? 'selected' : ''}>Otomatik (API)</option></select>`)}
        ${field('Ortam', `<select id="o_env"><option value="stage" ${s.Odeal.Environment === 'stage' ? 'selected' : ''}>Test (Stage)</option><option value="production" ${s.Odeal.Environment === 'production' ? 'selected' : ''}>Canlı</option></select>`)}
        ${field('API Key (Ödeal portal > Entegrasyon bilgileri > API KEY)', input('o_mk', s.Odeal.MerchantKey))}
        ${field('Secret Key (Ödeal portal > Entegrasyon bilgileri > SECRET KEY)', input('o_sk', s.Odeal.SecretKey, 'password'))}
        ${field('Cihaz kodu (POS cihazında Ödeal uygulaması > Cihazlarım menüsünde sizin tanımladığınız kod)',input('o_dev', s.Odeal.ExternalDeviceKey))}
      </div>
      <div class="footer"><button class="primary" data-save="settings">Kaydet</button></div></div>

    <div class="section"><h2>Kayıtlar</h2><div class="log">${cfg.log.slice().reverse().slice(0, 150).map(esc).join('\n')}</div></div>`;
}

function collectSettings() {
  const s = cfg.settings;
  s.CafeName = val('g_name'); s.MinimumMinutes = num('g_min'); s.RoundMinutes = num('g_round');
  s.WarnMinutes = num('g_warn'); s.PriceRounding = num('g_price'); s.Port = num('g_port') || 8080;
  s.DayStartHour = Number($('#g_daystart').value);
  s.StepTolerance = num('g_tol');
  s.Tv = {
    WifiSsid: val('tv_ssid').trim(), WifiPassword: val('tv_wpass'), WifiSecurity: val('tv_wsec'),
    Website: val('tv_site').trim(), ClubUrl: val('tv_club').trim(), AfterMinutes: num('tv_after') || 3,
    ClubSecret: val('tv_secret').trim(), InfoText: $('#tv_info').value,
  };
  s.StationTypes.forEach((t, ti) => {
    t.Name = val(`t_${ti}_name`);
    t.Category = val(`t_${ti}_cat`).trim() || t.Name;
    t.MinimumMinutes = num(`t_${ti}_min`);
    t.Rates.forEach((r, ri) => {
      r.Name = val(`r_${ti}_${ri}_n`);
      if (r.Steps && r.Steps.length) {
        r.Steps = r.Steps.map((x, si) => ({ UpTo: num(`s_${ti}_${ri}_${si}_m`), Price: num(`s_${ti}_${ri}_${si}_p`) }));
      } else {
        r.Hourly = num(`r_${ti}_${ri}_h`);
        r.Steps = [];
      }
    });
  });
  s.Icafe = {
    ...s.Icafe,
    Enabled: checked('i_on'), CafeId: val('i_cafe').trim(), ApiKey: val('i_key').trim(),
    ControlPcs: checked('i_ctrl'), SendOrders: checked('i_orders'),
    RemoteCommand: val('i_remote').trim(), ApiBase: val('i_base').trim(),
    PanelLicense: val('i_plic').trim(), PanelUser: val('i_puser').trim(),
  };
  s.Odeal = { Mode: val('o_mode'), Environment: val('o_env'), MerchantKey: val('o_mk').trim(), SecretKey: val('o_sk').trim(), ExternalDeviceKey: val('o_dev').trim() };
  return s;
}

function collectStations() {
  return cfg.stations.map((st, i) => ({
    Id: st.Id, Name: val(`s_${i}_name`), Type: val(`s_${i}_type`), IcafePcName: val(`s_${i}_pc`).trim(),
    Plug: $(`#s_${i}_hdmi`)
      ? { Type: val(`s_${i}_plug`), Host: val(`s_${i}_host`).trim(), OnUrl: st.Plug.OnUrl || '', OffUrl: st.Plug.OffUrl || '', Hdmi: val(`s_${i}_hdmi`), Mac: val(`s_${i}_mac`).trim() }
      : { Type: val(`s_${i}_plug`), Host: val(`s_${i}_host`).trim(), OnUrl: val(`s_${i}_on`).trim(), OffUrl: val(`s_${i}_off`).trim(), Hdmi: st.Plug.Hdmi || '', Mac: st.Plug.Mac || '' },
  }));
}


// Logo: dosya seçilince doğrudan yüklenir; ayarlardaki diğer alanlar etkilenmez.
$('#view').addEventListener('click', async (e) => {
  if (view !== 'settings' || !cfg) return;
  if (e.target.id === 'logoPick') $('#logoFile').click();
  if (e.target.id === 'adminChange') openAdminChange();
  if (e.target.id === 'logoDel' && await ask('Logo kaldırılsın mı?')) {
    try { await api('logo/delete', {}); toast('Logo kaldırıldı'); applyLogo(''); keepFormAndReload(); } catch (err) { toast(err.message, true); }
  }
});

$('#view').addEventListener('change', (e) => {
  if (view !== 'settings' || e.target.id !== 'logoFile' || !e.target.files.length) return;
  const file = e.target.files[0];
  if (file.size > 1024 * 1024) { toast('Logo en fazla 1 MB olabilir', true); return; }
  const reader = new FileReader();
  reader.onload = async () => {
    try { const r = await api('logo/save', { data: reader.result }); toast('Logo kaydedildi'); applyLogo(r.logo); keepFormAndReload(); }
    catch (err) { toast(err.message, true); }
  };
  reader.readAsDataURL(file);
});

// Kaydedilmemiş ayar değişiklikleri kaybolmasın diye form korunarak yalnızca logo bilgisi yenilenir.
async function keepFormAndReload() {
  collectSettings(); cfg.stations = collectStations();
  try { cfg.logo = (await api('settings')).logo; } catch (e) { /* bir sonraki açılışta düzelir */ }
  if (view === 'settings') renderSettings();
}

// Priz türü Samsung TV'ye geçince/çıkınca satırın alanları değişir.
$('#view').addEventListener('change', (e) => {
  if (view !== 'settings' || !cfg || !/^s_\d+_plug$/.test(e.target.id)) return;
  collectSettings(); cfg.stations = collectStations();
  renderSettings();
});

// Tarife fiyat türü (Saatlik / Kademeli) değişince satırı yeniden çiz.
$('#view').addEventListener('change', (e) => {
  if (view !== 'settings' || !cfg || !e.target.dataset.rateMode) return;
  const [ti, ri] = e.target.dataset.rateMode.split(':');
  collectSettings(); cfg.stations = collectStations();
  const r = cfg.settings.StationTypes[ti].Rates[ri];
  r.Steps = e.target.value === 'steps' ? [{ UpTo: 30, Price: 0 }, { UpTo: 60, Price: 0 }] : [];
  renderSettings();
});

$('#view').addEventListener('click', async (e) => {
  if (view !== 'settings' || !cfg) return;
  const t = e.target;
  // Yapı değiştiren düğmelerden önce formdaki değerleri koru.
  const keep = () => { collectSettings(); cfg.stations = collectStations(); };
  try {
    if (t.dataset.save === 'settings') { await act('settings/save', { settings: collectSettings(), panelPassword: val('i_ppass') }, 'Ayarlar kaydedildi'); loadSettings(); }
    else if (t.dataset.save === 'stations') { await act('stations/save', { stations: collectStations() }, 'İstasyonlar kaydedildi'); loadSettings(); }
    else if (t.dataset.stepAdd !== undefined) {
      keep();
      const [ti, ri] = t.dataset.stepAdd.split(':');
      const steps = cfg.settings.StationTypes[ti].Rates[ri].Steps;
      const last = steps[steps.length - 1];
      steps.push({ UpTo: last ? last.UpTo + 30 : 30, Price: 0 });
      renderSettings();
    }
    else if (t.dataset.stepDel !== undefined) {
      keep();
      const [ti, ri, si] = t.dataset.stepDel.split(':');
      const r = cfg.settings.StationTypes[ti].Rates[ri];
      r.Steps.splice(Number(si), 1);
      if (!r.Steps.length) r.Hourly = r.Hourly || 0;
      renderSettings();
    }
    else if (t.dataset.rateAdd !== undefined) { keep(); cfg.settings.StationTypes[t.dataset.rateAdd].Rates.push({ Name: 'Yeni tarife', Hourly: 0 }); renderSettings(); }
    else if (t.dataset.typeAdd !== undefined) {
      keep();
      cfg.settings.StationTypes.push({ Key: 't' + Date.now().toString(36), Name: 'Yeni bölüm', Category: 'Yeni bölüm', MinimumMinutes: 0, Rates: [{ Name: 'Standart', Hourly: 0 }] });
      renderSettings();
    }
    else if (t.dataset.typeDel !== undefined) {
      keep();
      const type = cfg.settings.StationTypes[t.dataset.typeDel];
      const used = cfg.stations.filter((x) => x.Type === type.Key).map((x) => x.Name);
      if (used.length) { toast(`Önce bu bölümdeki istasyonları silin: ${used.join(', ')}`, true); return; }
      if (!await ask(`"${type.Name}" bölümü silinsin mi? (Kaydet'e basınca geçerli olur)`)) return;
      cfg.settings.StationTypes.splice(Number(t.dataset.typeDel), 1);
      renderSettings();
    }
    else if (t.dataset.rateDel !== undefined) { keep(); const [ti, ri] = t.dataset.rateDel.split(':'); cfg.settings.StationTypes[ti].Rates.splice(ri, 1); renderSettings(); }
    else if (t.dataset.stAdd !== undefined) { keep(); cfg.stations.push({ Id: '', Name: 'Yeni', Type: cfg.settings.StationTypes[0].Key, IcafePcName: '', Plug: { Type: 'none' } }); renderSettings(); }
    else if (t.dataset.stDel !== undefined) { keep(); cfg.stations.splice(Number(t.dataset.stDel), 1); renderSettings(); }
    else if (t.id === 'importPcs') { keep(); openImportPcs(); }
    else if (t.dataset.plug) { const [id, on] = t.dataset.plug.split(':'); await act('plug/test', { id, on }, 'Komut gönderildi (sonuç Kayıtlar\'da)'); }
    else if (t.id === 'icafeTest') { await act('settings/save', { settings: collectSettings(), panelPassword: val('i_ppass') }); const r = await api('icafe/test', {}); toast(r.message); }
  } catch (err) {
    if (t.id === 'icafeTest' || t.id === 'importPcs') toast(err.message, true);
  }
});

// ---------- Başlangıç ----------

setInterval(() => { $('#clock').textContent = new Date().toLocaleString('tr-TR', { weekday: 'short', hour: '2-digit', minute: '2-digit', second: '2-digit' }); }, 1000);
refresh();
setInterval(refresh, 1000);

// "2026.12.10-1" gibi sürümleri sayı sayı karşılaştırır.
function compareVer(a, b) {
  const x = String(a).match(/\d+/g) || []; const y = String(b).match(/\d+/g) || [];
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    const p = Number(x[i] || 0); const q = Number(y[i] || 0);
    if (p !== q) return p < q ? -1 : 1;
  }
  return 0;
}

// Sürüm kontrolü: güncellemede PlayCafe.exe ile public klasöründen biri eski kalırsa uyarır.
function checkVersion() {
  $('#appVer').textContent = 'Sürüm ' + APP_VER;
  const w = $('#verWarn');
  if (!state || state.ver === APP_VER) { w.hidden = true; return; }
  w.hidden = false;
  if (state.ver && compareVer(state.ver, APP_VER) > 0) {
    // Otomatik güncelleme yeni sürümü kurdu; bu sayfa hâlâ eski dosyalarla açık. Yenileyince yeni sürüm gelir.
    if (w.dataset.newVer === state.ver) return;
    w.dataset.newVer = state.ver;
    w.textContent = `Yeni sürüm yüklendi (${state.ver}). Görmek için sayfayı yenileyin. `;
    const b = document.createElement('button');
    b.textContent = 'Şimdi yenile';
    b.onclick = () => location.reload();
    w.append(b);
    return;
  }
  delete w.dataset.newVer;
  w.textContent = `Güncelleme eksik: ekran dosyaları ${APP_VER} sürümünde ama çalışan PlayCafe.exe ${state.ver ? state.ver + ' sürümünde' : 'eski sürümde'}. ` +
    'Durdur.bat çalıştırın, yeni PlayCafe.exe dosyasını public klasörünün yanındaki eskisinin üzerine kopyalayın, PlayCafe.exe ile yeniden açın.';
}
// Üst çubuğun yüksekliği; hızlı satıştaki yapışkan arama satırı bunun hemen altında durur.
new ResizeObserver(() => document.documentElement.style.setProperty('--topH', $('.topbar').offsetHeight + 'px')).observe($('.topbar'));


// ---------- VR Gözlük ----------
// Gözlükler Wi-Fi ADB ile yönetilir. Canlı durum her saniye kasa durumuyla gelir (state.vr).
// Gözlük bir VR istasyonuna bağlanır; düğmeler ve izleme istasyon kartından açılır. Yönetim Ayarlar > VR gözlükler'de.
const vrState = { info: null, error: '' };

const vrDevices = () => (state && state.vr) || [];
const vrDev = (id) => vrDevices().find((d) => d.id === id);
const vrBattery = (d) => (d.battery >= 0 ? `${d.battery < 20 ? '🪫' : '🔋'}%${d.battery}${d.charging ? '⚡' : ''}` : '');
const vrAppText = (d) => (!d.online ? '' : d.appName ? `▶ ${esc(d.appName)}` : 'Ana ekranda');
const vrApps = () => (vrState.info && vrState.info.apps) || [];
// Gözlüklerden kendiliğinden okunan oyunlar (gizlenenler hariç); ids verilirse yalnızca o gözlüklerde yüklü olanlar.
const vrGamesFor = (ids) => ((vrState.info && vrState.info.games) || []).filter((g) => !g.hidden && (!ids || ids.some((x) => g.devices.includes(x))));

async function loadVr() {
  try { vrState.info = await api('vr/state'); vrState.error = ''; } catch (e) { vrState.error = e.message; }
  renderVrSettings();
}

function vrResult(r, okText) {
  const bad = ((r && r.results) || []).filter((x) => !x.ok);
  if (bad.length) toast(bad.map((x) => `${x.name}: ${x.msg || 'başarısız'}`).join(' · '), true);
  else if (okText) toast(okText);
}

async function vrCmd(route, body, okText) {
  try { const r = await api(route, body); vrResult(r, okText); if (r && r.message) toast(r.message); return r; }
  catch (e) { toast(e.message, true); return null; }
}

// İstasyon kartındaki gözlük satırı; hesap açıkken oyun/kapat/izle/diğer düğmeleri de çıkar.
// VR bölümündeki istasyon mu (gözlük bağlı değilse kartta "Gözlük bağla" çıkar).
const isVrStation = (st) => { const t = typeOfStation(st); return /vr/i.test(`${st.type} ${t ? t.Name + ' ' + (t.Category || '') : ''}`); };

function vrLine(st) {
  const list = vrDevices().filter((d) => d.stationId === st.id);
  if (!list.length) {
    if (!isVrStation(st)) return '';
    return `<div class="vr-box off"><div class="vr-line"><span>🥽 Gözlük bağlı değil</span><span></span>
      <button data-act="vr-link" data-id="${st.id}" title="Bu istasyona VR gözlüğü bağla">Gözlük bağla</button></div></div>`;
  }
  const active = !!st.session;
  return list.map((d) => `<div class="vr-box ${d.online ? '' : 'off'}">
    <div class="vr-line"><span title="${esc(d.ip)}">🥽 ${esc(d.name)}</span>
      <span>${d.online ? `${vrBattery(d)} · ${vrAppText(d)}` : (d.known ? 'gözlük kapalı / bağlı değil' : '…')}</span></div>
    ${active ? `<div class="actions vr-actions">
      <button data-act="vr-launch" data-ids="${d.id}" ${d.online ? '' : 'disabled'}>🎮 Oyun</button>
      <button data-act="vr-stop" data-ids="${d.id}" ${d.online ? '' : 'disabled'} title="Açık oyunu kapat, ana ekrana al">■ Kapat</button>
      <button data-act="vr-watch" data-id="${d.id}" ${d.online ? '' : 'disabled'} title="Gözlüğün görüntüsü sayfanın altında açılır">👁 İzle</button>
      <button data-act="vr-more" data-id="${d.id}">⋯</button>
    </div>` : ''}
  </div>`).join('');
}

// İstasyon kartından gözlük bağlama: listede gözlük yoksa VR panelinden alma / USB seçenekleri.
function openVrLink(stationId) {
  const st = station(stationId);
  if (!st) return;
  const save = async (d) => {
    try {
      await api('vr/device/save', { id: d.id, name: d.name, ip: d.ip, stationId });
      closeModal(); toast(`${d.name} → ${st.name} bağlandı`); await refresh(); loadVr();
    } catch (e) { toast(e.message, true); }
  };
  openModal({
    title: `${esc(st.name)} · gözlük bağla`,
    live: true,
    render: () => {
      const devs = vrDevices();
      const stName = (id) => { const s = station(id); return s ? s.name : ''; };
      return `${devs.length ? `<div class="vr-apps">${devs.map((d) => `<button class="big" data-dev="${d.id}">🥽 ${esc(d.name)}<br><small class="muted">${d.online ? 'çevrimiçi ' + vrBattery(d) : 'çevrimdışı'}${d.stationId ? ' · şu an ' + esc(stName(d.stationId)) : ''}</small></button>`).join('')}</div>`
        : '<div class="notice">Kayıtlı gözlük yok. VR panelindeki gözlükleri alın ya da gözlüğü USB ile takıp kablosuza alın.</div>'}
        <div class="row"><button id="lnkImport">📥 VR panelinden al</button><button id="lnkUsb">🔌 USB'den kablosuza al</button><button id="lnkNew">+ IP ile ekle</button></div>
        <div class="footer"><button data-close>Kapat</button></div>`;
    },
    bind: (box) => {
      box.querySelectorAll('[data-dev]').forEach((x) => { x.onclick = () => save(vrDev(x.dataset.dev)); });
      box.querySelector('#lnkImport').onclick = async (e) => {
        e.target.disabled = true;
        try { const r = await api('vr/import', {}); toast(r.message); await refresh(); loadVr(); if (modal) renderModal(); }
        catch (err) { toast(err.message, true); e.target.disabled = false; openVrImport(); }
      };
      box.querySelector('#lnkUsb').onclick = async (e) => {
        e.target.disabled = true; e.target.textContent = 'Bağlanıyor…';
        try { const r = await api('vr/usb', {}); toast(r.message); await refresh(); if (modal) renderModal(); }
        catch (err) { toast(err.message, true); e.target.disabled = false; e.target.textContent = "🔌 USB'den kablosuza al"; }
      };
      box.querySelector('#lnkNew').onclick = () => openVrDevice(null, stationId);
    },
  });
}

function vrHandlers(b, id) {
  const ids = () => (b.dataset.ids || '').split(',').filter(Boolean);
  return {
    'vr-launch': () => openVrLaunch(ids()),
    'vr-stop': async () => { b.disabled = true; await vrCmd('vr/stop', { ids: ids() }, 'Oyun kapatıldı'); b.disabled = false; },
    'vr-watch': () => openVrWatch(id),
    'vr-link': () => openVrLink(id),
    'vr-more': () => openVrMore(id),
    'vr-device': () => openVrDevice(id || null),
    'vr-apps': () => openVrApps(),
    'vr-settings': () => openVrSettings(),
    'vr-import': () => openVrImport(),
    'vr-connect': async () => { b.disabled = true; await vrCmd('vr/connect', { ids: ids() }, 'Bağlandı'); b.disabled = false; },
    'vr-usb': async () => {
      b.disabled = true;
      const old = b.textContent;
      b.textContent = 'Bağlanıyor…';
      try { const r = await api('vr/usb', {}); toast(r.message); await refresh(); await loadVr(); }
      catch (e) { toast(e.message, true); }
      finally { b.disabled = false; b.textContent = old; }
    },
  };
}

// ---------- Canlı izleme (sayfa içinde) ----------
// Gözlüğün kaydedicisinden gelen H.264 akışı WebCodecs ile çözülür. Tarayıcı desteklemiyorsa
// (ör. tabletten http ile girilince) ya da akış gelmezse 1 sn'de bir ekran görüntüsüne geçilir.
class VrPlayer {
  constructor(id, canvas, status) {
    this.id = id; this.canvas = canvas; this.status = status; this.stopped = false; this.frames = 0;
    if ('VideoDecoder' in window) this.startLive(); else this.startShots('Tarayıcı canlı görüntüyü desteklemiyor, 1 sn\'de bir görüntü alınıyor.');
  }
  setStatus(t) { if (this.status) this.status.textContent = t || ''; }
  // Quest görüntüsü iki göz yan yana ve mercek kenarları karanlık gelir: sol gözün ortası dikdörtgen (16:9) kırpılır.
  // Oranlar VR panelindeki scrcpy kırpma değerlerinden (3664x1920 tam kareye göre); model bilinmiyorsa Quest 3 değeri.
  draw(src, w, h) {
    const c = this.canvas;
    let sx = 0, sy = 0, sw = w, sh = h;
    if (w / h > 1.4) {
      const model = ((vrDev(this.id) || {}).model || '');
      const r = /3S/i.test(model) ? [68, 495, 1600, 900] : [150, 608, 1776, 993];
      sx = Math.round(w * r[0] / 3664); sy = Math.round(h * r[1] / 1920);
      sw = Math.round(w * r[2] / 3664); sh = Math.round(h * r[3] / 1920);
    }
    if (c.width !== sw || c.height !== sh) { c.width = sw; c.height = sh; }
    c.getContext('2d').drawImage(src, sx, sy, sw, sh, 0, 0, sw, sh);
  }
  startLive() {
    this.setStatus('Bağlanıyor…');
    this.buf = new Uint8Array(0); this.au = []; this.auKey = false; this.auVcl = false; this.ts = 0; this.codec = null; this.gotKey = false;
    this.dec = new VideoDecoder({
      output: (f) => { this.frames++; if (this.frames === 1) this.setStatus(''); this.draw(f, f.displayWidth, f.displayHeight); f.close(); },
      error: () => { if (!this.stopped) this.fallback(); },
    });
    const ws = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/vr-live?id=${encodeURIComponent(this.id)}`);
    ws.binaryType = 'arraybuffer';
    ws.onmessage = (e) => this.feed(new Uint8Array(e.data));
    ws.onclose = () => { if (!this.stopped) this.fallback(); };
    this.ws = ws;
    this.liveTimer = setTimeout(() => { if (!this.frames && !this.stopped) this.fallback(); }, 9000);
  }
  fallback() {
    if (this.shots) return;
    try { this.ws && this.ws.close(); } catch (e) { /* kapalı */ }
    try { this.dec && this.dec.state !== 'closed' && this.dec.close(); } catch (e) { /* kapalı */ }
    this.startShots('Canlı akış alınamadı, 1 sn\'de bir görüntü alınıyor.');
  }
  // Annex-B akışını NAL birimlerine ayırır, kareleri (access unit) toplayıp çözücüye verir.
  feed(chunk) {
    const b = new Uint8Array(this.buf.length + chunk.length);
    b.set(this.buf); b.set(chunk, this.buf.length);
    const starts = [];
    for (let i = 0; i + 3 <= b.length; i++) {
      if (b[i] === 0 && b[i + 1] === 0 && b[i + 2] === 1) { starts.push(i + 3); i += 2; }
    }
    if (starts.length < 2) { this.buf = b; return; }
    for (let k = 0; k < starts.length - 1; k++) {
      let end = starts[k + 1] - 3;
      if (end > starts[k] && b[end - 1] === 0) end--;
      this.nal(b.subarray(starts[k], end));
    }
    this.buf = b.slice(starts[starts.length - 1] - 3);
  }
  nal(n) {
    if (!n.length) return;
    const type = n[0] & 0x1f;
    const vcl = type === 1 || type === 5;
    const newAu = vcl ? (n.length > 1 && (n[1] & 0x80) !== 0) : [6, 7, 8, 9].includes(type);
    if (newAu && this.auVcl) this.flush();
    if (type === 7 && n.length > 3) {
      const codec = 'avc1.' + [n[1], n[2], n[3]].map((x) => x.toString(16).padStart(2, '0')).join('');
      if (codec !== this.codec) {
        this.codec = codec;
        try { this.dec.configure({ codec, optimizeForLatency: true }); this.gotKey = false; } catch (e) { this.fallback(); return; }
      }
    }
    this.au.push(n);
    if (type === 5) this.auKey = true;
    if (vcl) this.auVcl = true;
  }
  flush() {
    const parts = this.au, key = this.auKey;
    this.au = []; this.auKey = false; this.auVcl = false;
    if (!this.codec || this.dec.state !== 'configured') return;
    if (!key && !this.gotKey) return;
    if (key) this.gotKey = true;
    // Çözücü çok geride kalırsa (yavaş bilgisayar) bir sonraki anahtar kareye kadar beklenir; ara kare atlamak görüntüyü bozar.
    if (!key && this.dec.decodeQueueSize > 30) { this.gotKey = false; return; }
    const len = parts.reduce((a, p) => a + p.length + 4, 0);
    const data = new Uint8Array(len);
    let o = 0;
    for (const p of parts) { data.set([0, 0, 0, 1], o); data.set(p, o + 4); o += p.length + 4; }
    this.ts += 33333;
    try { this.dec.decode(new EncodedVideoChunk({ type: key ? 'key' : 'delta', timestamp: this.ts, data })); } catch (e) { this.fallback(); }
  }
  startShots(msg) {
    this.shots = true;
    this.setStatus(msg);
    let busy = false;
    const tick = () => {
      if (this.stopped || busy || document.hidden) return;
      busy = true;
      const img = new Image();
      img.onload = () => { busy = false; if (!this.stopped) { this.draw(img, img.naturalWidth, img.naturalHeight); if (this.frames++ === 0) this.setStatus(''); } };
      img.onerror = () => { busy = false; if (!this.stopped) this.setStatus('Görüntü alınamadı (gözlük uykuda ya da bağlı değil).'); };
      img.src = `/vr-screen?id=${encodeURIComponent(this.id)}&w=960&t=${Date.now()}`;
    };
    tick();
    this.shotTimer = setInterval(tick, 1000);
  }
  stop() {
    this.stopped = true;
    clearTimeout(this.liveTimer); clearInterval(this.shotTimer);
    try { this.ws && this.ws.close(); } catch (e) { /* kapalı */ }
    try { this.dec && this.dec.state !== 'closed' && this.dec.close(); } catch (e) { /* kapalı */ }
  }
}

// ---------- İzleme paneli (sayfanın altında) ----------
// Her gözlüğün sabit bir yeri var: 1 numara solda, 2 numara sağda (ada göre sıralı). Hangisi açılırsa
// kendi yerinde görünür, ikisi birlikte sığar. Kartlar her saniye yenilense de görüntü kesilmez (panel #view dışında).
const vrDock = { open: [], players: {} };

const vrSlots = () => [...vrDevices()].sort((a, b) => a.name.localeCompare(b.name, 'tr', { numeric: true }));

async function openVrWatch(id) {
  if (!id) return;
  // Sayfa aşağı kayar, görüntü VR kartlarının hemen altında açılır.
  const show = () => { const t = $(`#vrDock [data-tile="${id}"]`) || $('#vrDock'); if (t) t.scrollIntoView({ behavior: 'smooth', block: 'nearest' }); };
  if (vrDock.open.includes(id)) { show(); return; }
  vrDock.open.push(id);
  if (view === 'stations') renderView();
  renderVrDock();
  setTimeout(show, 50);
  await loadVr();
  vrDockTick();
}

function closeVrWatch(id) {
  const p = vrDock.players[id];
  if (p) p.stop();
  delete vrDock.players[id];
  vrDock.open = vrDock.open.filter((x) => x !== id);
  const t = $(`#vrDock [data-tile="${id}"]`);
  if (t) t.remove();
  renderVrDock();
  if (!vrDock.open.length && view === 'stations') renderView();
}

function vrTileInfo(d) {
  const st = d.stationId ? state.stations.find((x) => x.id === d.stationId) : null;
  const s = st && st.session;
  const time = !s ? '' : s.mode === 'fixed' ? `${dur(Math.max(0, s.remainingMs))} kalan` : dur(s.elapsedMs);
  return [st ? esc(st.name) : '', time, d.online ? vrBattery(d) : 'çevrimdışı', d.online ? vrAppText(d) : ''].filter(Boolean).join(' · ');
}

function vrGameOptions(id) {
  return vrGamesFor([id]).map((g) => `<option value="${esc(g.package)}">${esc(g.name)}</option>`).join('');
}

function vrTileEl(d) {
  const el = document.createElement('div');
  el.className = 'vr-tile';
  el.dataset.tile = d.id;
  el.innerHTML = `<div class="vr-tile-video"><canvas></canvas><div class="vr-tile-msg"></div></div>
    <div class="vr-tile-side">
      <div class="vr-tile-head"><b>${esc(d.name)}</b><span class="spacer"></span><button class="vr-x" data-w="close" title="İzlemeyi kapat">✕</button></div>
      <div class="muted vr-tile-info" data-info>${vrTileInfo(d)}</div>
      <select data-game>${vrGameOptions(d.id)}</select>
      <button class="primary" data-w="launch">▶ Oyunu başlat</button>
      <button data-w="stop" title="Oyunu kapat, ana ekrana al">■ Oyunu kapat</button>
      <div class="vr-tile-keys"><button data-w="home" title="Ana ekran">🏠</button><button data-w="vol_down" title="Ses kıs">🔉</button><button data-w="vol_up" title="Ses aç">🔊</button></div>
    </div>`;
  el.onclick = async (e) => {
    const btn = e.target.closest('[data-w]');
    if (!btn) return;
    const w = btn.dataset.w;
    if (w === 'close') { closeVrWatch(d.id); return; }
    btn.disabled = true;
    if (w === 'launch') {
      const sel = el.querySelector('[data-game]');
      if (sel.value) await vrCmd('vr/launch', { ids: [d.id], package: sel.value }, `${sel.selectedOptions[0].textContent} başlatıldı`);
      else toast('Bu gözlükte oyun bulunamadı.', true);
    } else if (w === 'stop') await vrCmd('vr/stop', { ids: [d.id] }, 'Oyun kapatıldı');
    else await vrCmd('vr/key', { ids: [d.id], key: w });
    btn.disabled = false;
  };
  return el;
}

// VR izleme açıkken VR bölümü sayfanın en altına alınır; görüntü kartların hemen altında durur.
const vrCategories = () => new Set(state.stations.filter((s) => isVrStation(s)).map((s) => categoryOf(typeOfStation(s))));
const vrLast = (c) => (vrDock.open.length && vrCategories().has(c) ? 1 : 0);
// İzleme yalnızca İstasyonlar sayfasında, VR bölümü görünürken gösterilir.
const vrDockVisible = () => view === 'stations' && (stationTab === 'all' || vrCategories().has(stationTab));

function renderVrDock() {
  let dock = $('#vrDock');
  if (!dock) {
    dock = document.createElement('div');
    dock.id = 'vrDock';
    // Görüntü sayfanın içinde, istasyon kartlarının hemen altında açılır (ayrı pencere yok).
    dock.innerHTML = '<div class="vr-dock-head"><b>👁 VR izleme</b><span class="muted">Görüntü gözlüğün sol gözünden</span><span class="spacer"></span><button data-dock="close">Hepsini kapat</button></div><div class="vr-dock-grid"></div>';
    dock.querySelector('[data-dock=close]').onclick = () => [...vrDock.open].forEach(closeVrWatch);
    $('#view').after(dock);
  }
  vrDock.open = vrDock.open.filter((id) => vrDev(id));
  const on = vrDock.open.length > 0;
  dock.hidden = !on || !vrDockVisible();
  if (!on) return;
  const slots = vrSlots().slice(0, 4);
  const grid = dock.querySelector('.vr-dock-grid');
  grid.style.setProperty('--n', Math.max(2, slots.length));
  // Var olan görüntüler yerinde taşınır (yeniden bağlanmaz); boş yerlere "İzle" kısayolu konur.
  const kids = slots.map((d) => {
    if (!vrDock.open.includes(d.id)) {
      const ph = grid.querySelector(`[data-slot="${d.id}"]`) || Object.assign(document.createElement('div'), { className: 'vr-slot-empty' });
      ph.dataset.slot = d.id;
      ph.innerHTML = `<span>${esc(d.name)}</span><button ${d.online ? '' : 'disabled'}>👁 İzle</button>`;
      ph.querySelector('button').onclick = () => openVrWatch(d.id);
      return ph;
    }
    let t = grid.querySelector(`[data-tile="${d.id}"]`);
    if (!t) {
      t = vrTileEl(d);
      vrDock.players[d.id] = new VrPlayer(d.id, t.querySelector('canvas'), t.querySelector('.vr-tile-msg'));
    }
    return t;
  });
  kids.forEach((k) => grid.appendChild(k));
  [...grid.children].forEach((c) => { if (!kids.includes(c)) c.remove(); });
}

// Her saniye (kasa durumu gelince): süre, pil, açık oyun ve boş yerlerin durumu güncellenir.
function vrDockTick() {
  const dock = $('#vrDock');
  if (!dock || !vrDock.open.length) return;
  dock.hidden = !vrDockVisible();
  if (dock.hidden) return;
  if (vrDock.open.some((id) => !vrDev(id))) { renderVrDock(); return; }
  vrDock.open.forEach((id) => {
    const d = vrDev(id);
    const t = dock.querySelector(`[data-tile="${id}"]`);
    if (!d || !t) return;
    t.querySelector('[data-info]').innerHTML = vrTileInfo(d);
    const sel = t.querySelector('[data-game]');
    const opts = vrGameOptions(id);
    if (sel.dataset.opts !== opts) { const v = sel.value; sel.innerHTML = opts; sel.dataset.opts = opts; if (v) sel.value = v; }
  });
  dock.querySelectorAll('.vr-slot-empty').forEach((ph) => { const d = vrDev(ph.dataset.slot); const b = ph.querySelector('button'); if (d && b) b.disabled = !d.online; });
}

// Oyun başlat: seçilen gözlüklerde yüklü oyunlar kendiliğinden listelenir.
async function openVrLaunch(ids) {
  if (!ids.length) return;
  await loadVr();
  const names = ids.map((x) => (vrDev(x) || {}).name).filter(Boolean).join(', ');
  const f = { busy: false, filter: '' };
  const fetchGames = async () => {
    f.busy = true; if (modal) renderModal();
    try { await api('vr/games/refresh', { ids }); await loadVr(); } catch (e) { toast(e.message, true); }
    f.busy = false; if (modal) renderModal();
  };
  openModal({
    title: 'Oyun başlat',
    render: () => {
      const q = f.filter.toLocaleLowerCase('tr');
      const games = vrGamesFor(ids).filter((g) => !q || g.name.toLocaleLowerCase('tr').includes(q));
      const total = vrGamesFor(ids).length;
      return `<div class="row"><span class="muted">${esc(names)}</span><span class="spacer"></span>
          ${total > 8 ? '<input name="launchFilter" placeholder="Oyun ara…" style="max-width:200px">' : ''}</div>
        ${f.busy ? '<div class="muted">Gözlükteki oyunlar okunuyor…</div>' : ''}
        ${games.length ? `<div class="vr-apps">${games.map((g) => `<button class="big" data-pkg="${esc(g.package)}">${esc(g.name)}</button>`).join('')}</div>`
          : f.busy ? '' : '<div class="notice">Gözlükte oyun bulunamadı. Gözlük açık ve bağlıysa "🔄 Yenile"ye basın.</div>'}
        <div class="footer"><button id="lgRefresh" ${f.busy ? 'disabled' : ''}>🔄 Yenile</button><button id="lgNames">Ad değiştir / gizle</button><span class="spacer"></span><button data-close>Kapat</button></div>`;
    },
    bind: (box) => {
      const fi = box.querySelector('[name=launchFilter]');
      if (fi) { fi.value = f.filter; fi.oninput = () => { f.filter = fi.value; renderModal(); }; }
      box.querySelector('#lgRefresh').onclick = fetchGames;
      box.querySelector('#lgNames').onclick = () => openVrApps();
      box.querySelectorAll('[data-pkg]').forEach((x) => {
        x.onclick = async () => {
          x.disabled = true;
          const r = await vrCmd('vr/launch', { ids, package: x.dataset.pkg }, `${x.textContent} başlatıldı`);
          if (r) closeModal(); else x.disabled = false;
        };
      });
    },
  });
  // Bu gözlüğün oyunları hiç okunmadıysa hemen okunur.
  if (!vrGamesFor(ids).length) fetchGames();
}

function openVrMore(id) {
  const d = vrDev(id);
  if (!d) return;
  openModal({
    title: esc(d.name),
    render: () => `<div class="muted">${esc(d.ip)}${d.model ? ' · ' + esc(d.model) : ''} · ${d.online ? 'çevrimiçi' : 'çevrimdışı'}</div>
      <div class="vr-apps">
        <button data-k="home">🏠 Ana ekran</button>
        <button data-k="back">↩ Geri</button>
        <button data-k="vol_down">🔉 Ses kıs</button>
        <button data-k="vol_up">🔊 Ses aç</button>
        <button id="vrAwakeOn" title="Masadayken ekranın kararmasını engeller (yakınlık sensörü kapanır)">Uyanık tut</button>
        <button id="vrAwakeOff">Uyanık tutmayı kapat</button>
        <button data-k="wakeup">Ekranı uyandır</button>
        <button id="vrConnect">Yeniden bağlan</button>
        <button id="vrEdit">⚙ Ad / IP / istasyon</button>
        <button id="vrReboot" class="danger">Yeniden başlat</button>
      </div>
      <div class="footer"><button data-close>Kapat</button></div>`,
    bind: (box) => {
      box.querySelectorAll('[data-k]').forEach((x) => { x.onclick = () => vrCmd('vr/key', { ids: [id], key: x.dataset.k }); });
      box.querySelector('#vrEdit').onclick = () => openVrDevice(id);
      box.querySelector('#vrConnect').onclick = () => vrCmd('vr/connect', { ids: [id] }, 'Bağlandı');
      box.querySelector('#vrAwakeOn').onclick = () => vrCmd('vr/awake', { ids: [id], on: true }, 'Uyanık tutuluyor');
      box.querySelector('#vrAwakeOff').onclick = () => vrCmd('vr/awake', { ids: [id], on: false }, 'Normale döndü');
      box.querySelector('#vrReboot').onclick = async () => {
        if (await ask(`${d.name} yeniden başlatılsın mı? Kablosuz bağlantı kapanabilir; gerekirse USB ile takıp "USB'den kablosuza al"a basın.`)) { await vrCmd('vr/reboot', { ids: [id] }, 'Yeniden başlatılıyor'); closeModal(); }
      };
    },
  });
}

function openVrDevice(id, presetStation) {
  const d = id ? vrDev(id) : null;
  const vrTypes = state.stationTypes.filter((t) => /vr/i.test(t.Key + ' ' + t.Name + ' ' + (t.Category || ''))).map((t) => t.Key);
  const sts = [...state.stations].sort((a, b) => (vrTypes.includes(b.type) - vrTypes.includes(a.type)) || a.name.localeCompare(b.name, 'tr'));
  openModal({
    title: d ? 'Gözlüğü düzenle' : 'Gözlük ekle',
    render: () => `
      <label class="field"><span>Ad</span><input name="vrName" maxlength="40" value="${esc(d ? d.name : '')}" placeholder="VR-01"></label>
      <label class="field"><span>IP adresi</span><input name="vrIp" value="${esc(d ? d.ip : '')}" placeholder="192.168.1.125"></label>
      <label class="field"><span>Bağlı istasyon</span><select name="vrStation"><option value="">— Bağlı değil —</option>
        ${sts.map((s) => `<option value="${s.id}" ${(d ? d.stationId : presetStation) === s.id ? 'selected' : ''}>${esc(s.name)}</option>`).join('')}</select></label>
      <div class="muted">Gözlük bağlı olduğu istasyonun kartında görünür; hesap açıkken Oyun / Kapat / İzle düğmeleri çıkar. Oturum kapanınca (ayar açıksa) oyun kendiliğinden kapatılır.</div>
      <div class="footer">${d ? '<button class="danger" id="vrDel">Sil</button><span class="spacer"></span>' : ''}<button data-close>Vazgeç</button><button class="primary" id="vrSave">Kaydet</button></div>`,
    bind: (box) => {
      box.querySelector('#vrSave').onclick = async () => {
        try {
          await api('vr/device/save', { id: d ? d.id : '', name: box.querySelector('[name=vrName]').value, ip: box.querySelector('[name=vrIp]').value, stationId: box.querySelector('[name=vrStation]').value });
          closeModal(); toast('Kaydedildi'); await refresh(); loadVr();
        } catch (e) { toast(e.message, true); }
      };
      const del = box.querySelector('#vrDel');
      if (del) del.onclick = async () => {
        if (!(await ask(`${d.name} listeden silinsin mi? (Gözlüğe bir şey yapılmaz)`))) return;
        try { await api('vr/device/remove', { id: d.id }); closeModal(); await refresh(); loadVr(); } catch (e) { toast(e.message, true); }
      };
    },
  });
}

// Gözlükteki oyunlar kendiliğinden listelenir; ad değiştirmek ve gizlemek isteğe bağlı.
function openVrApps() {
  const f = { busy: false, filter: '' };
  const refreshGames = async () => {
    f.busy = true; renderModal();
    try { await api('vr/games/refresh', {}); await loadVr(); toast('Oyun listesi gözlüklerden yenilendi'); }
    catch (e) { toast(e.message, true); }
    f.busy = false; if (modal) renderModal();
  };
  openModal({
    title: 'Oyunlar',
    wide: true,
    render: () => {
      const all = (vrState.info && vrState.info.games) || [];
      const q = f.filter.toLocaleLowerCase('tr');
      const list = all.filter((g) => !q || g.name.toLocaleLowerCase('tr').includes(q) || g.package.includes(q));
      const devName = (id) => (vrDev(id) || {}).name || '';
      const row = (g) => `<tr class="${g.hidden ? 'muted' : ''}">
        <td><input data-name="${esc(g.package)}" value="${esc(g.name)}" maxlength="40"></td>
        <td class="muted">${esc(g.package)}</td>
        <td>${g.devices.map((x) => esc(devName(x))).join(', ')}</td>
        <td class="num">${g.renamed ? `<button data-reset="${esc(g.package)}" title="Kendi adına döndür">↺</button>` : ''}
          <button data-hide="${esc(g.package)}" data-on="${g.hidden ? '' : '1'}">${g.hidden ? 'Göster' : 'Gizle'}</button></td></tr>`;
      return `<div class="muted">Gözlüklerde yüklü oyunlar kendiliğinden listelenir (gözlük açılınca ve 10 dakikada bir okunur). İstasyon kartındaki 🎮 Oyun düğmesi bu listeden o gözlükte yüklü olanları gösterir. Adı beğenmezseniz yazıp Enter'a basın; listede istemediğinizi gizleyin.</div>
        <div class="row"><input name="gameFilter" placeholder="Ara…" style="max-width:220px"><span class="spacer"></span>
          <button id="gamesRefresh" ${f.busy ? 'disabled' : ''}>${f.busy ? 'Okunuyor…' : '🔄 Gözlüklerden yenile'}</button></div>
        ${all.length ? `<div class="items-scroll vr-pkgs"><table class="table"><thead><tr><th>Ad</th><th>Paket</th><th>Yüklü olduğu gözlük</th><th></th></tr></thead>
          <tbody>${list.filter((g) => !g.hidden).map(row).join('')}${list.filter((g) => g.hidden).map(row).join('')}</tbody></table></div>`
        : '<div class="notice">Henüz okunmuş oyun yok. Gözlükler açıkken "🔄 Gözlüklerden yenile"ye basın.</div>'}
        <div class="footer"><button data-close>Kapat</button></div>`;
    },
    bind: (box) => {
      const fi = box.querySelector('[name=gameFilter]');
      fi.value = f.filter;
      fi.oninput = () => { f.filter = fi.value; renderModal(); };
      box.querySelector('#gamesRefresh').onclick = refreshGames;
      box.querySelectorAll('[data-name]').forEach((x) => {
        const save = async () => {
          const g = ((vrState.info && vrState.info.games) || []).find((y) => y.package === x.dataset.name);
          const name = x.value.trim();
          if (!g || !name || name === g.name) return;
          try { await api('vr/app/save', { name, package: g.package }); await loadVr(); toast('Ad kaydedildi'); } catch (e) { toast(e.message, true); }
        };
        x.onkeydown = (e) => { if (e.key === 'Enter') { e.preventDefault(); save().then(() => modal && renderModal()); } };
        x.onchange = save;
      });
      box.querySelectorAll('[data-reset]').forEach((x) => { x.onclick = async () => {
        try { await api('vr/app/remove', { package: x.dataset.reset }); await loadVr(); renderModal(); } catch (e) { toast(e.message, true); }
      }; });
      box.querySelectorAll('[data-hide]').forEach((x) => { x.onclick = async () => {
        try { await api('vr/game/hide', { package: x.dataset.hide, hidden: !!x.dataset.on }); await loadVr(); renderModal(); } catch (e) { toast(e.message, true); }
      }; });
    },
  });
}

async function openVrSettings() {
  await loadVr();
  const i = vrState.info || {};
  openModal({
    title: 'VR ayarları',
    render: () => `
      <label class="field"><span>adb klasörü (boş = otomatik bul)</span><input name="vrTools" value="${esc(i.toolsDir || '')}" placeholder="C:\\VR\\scrcpy"></label>
      <div class="muted">adb: ${i.adb ? esc(i.adb) : '<b>bulunamadı</b>'}</div>
      <label class="check"><input type="checkbox" id="vrHomeOnClose" ${i.homeOnClose ? 'checked' : ''}> Oturum kapanınca bağlı gözlükte oyunu kapat, ana ekrana al</label>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="vrSaveSet">Kaydet</button></div>`,
    bind: (box) => {
      box.querySelector('#vrSaveSet').onclick = async () => {
        try {
          await api('vr/settings', { toolsDir: box.querySelector('[name=vrTools]').value, homeOnClose: box.querySelector('#vrHomeOnClose').checked, oneEye: !!i.oneEye });
          closeModal(); toast('Kaydedildi'); loadVr();
        } catch (e) { toast(e.message, true); }
      };
    },
  });
}

function openVrImport() {
  const run = async (box) => {
    const btn = box.querySelector('#vrImp');
    btn.disabled = true;
    try {
      const r = await api('vr/import', { folder: box.querySelector('[name=vrFolder]').value });
      closeModal(); toast(r.message); await refresh(); loadVr();
    } catch (e) { toast(e.message, true); btn.disabled = false; }
  };
  openModal({
    title: 'VR panelinden al',
    render: () => `<div class="muted">VR Sınıf Paneli'ndeki (config.json) gözlükler ve favori oyunlar eklenir. Listede aynı IP'li gözlük varsa atlanır; VR paneline dokunulmaz.</div>
      <label class="field"><span>VR paneli klasörü (boş = otomatik ara)</span><input name="vrFolder" placeholder="C:\\Users\\...\\Documents\\projeler\\Vr-Gozluk"></label>
      <div class="muted">İçinde <b>config.json</b> ve <b>VRPanel.exe</b> (ya da panel.py) olan klasör. Adres çubuğundan kopyalayıp yapıştırabilirsiniz.</div>
      <div class="footer"><button data-close>Vazgeç</button><button class="primary" id="vrImp">Bul ve al</button></div>`,
    bind: (box) => { box.querySelector('#vrImp').onclick = () => run(box); },
  });
}

// Ayarlar > VR gözlükler bölümü.
function renderVrSettings() {
  const el = view === 'settings' && $('#vrSettings');
  if (!el) return;
  const i = vrState.info;
  const devs = (i && i.devices) || [];
  const stName = (id) => { const s = state && state.stations.find((x) => x.id === id); return s ? s.name : ''; };
  el.innerHTML = `
    ${vrState.error ? `<div class="notice error">${esc(vrState.error)}</div>` : ''}
    ${i && !i.adb ? `<div class="notice error">adb.exe bulunamadı. <b>📥 VR panelinden al</b> panelin scrcpy klasörünü kendisi seçer; ya da VR projesindeki <b>scrcpy</b> klasörünü PlayCafe klasörüne kopyalayın.</div>` : ''}
    <div class="row">
      <button data-act="vr-import">📥 VR panelinden al</button>
      <button data-act="vr-usb" title="USB ile takılı gözlüğü kablosuza alır ve listeye ekler">🔌 USB'den kablosuza al</button>
      <button data-act="vr-device">+ Gözlük ekle</button>
      <button data-act="vr-apps">🎮 Oyunlar (${vrGamesFor(null).length})</button>
      <button data-act="vr-settings">VR ayarları</button>
    </div>
    ${devs.length ? `<table class="table"><thead><tr><th>Gözlük</th><th>IP</th><th>Durum</th><th>Bağlı istasyon</th><th></th></tr></thead><tbody>
      ${devs.map((d) => `<tr><td><b>${esc(d.name)}</b></td><td class="muted">${esc(d.ip)}</td>
        <td>${d.online ? `Çevrimiçi ${vrBattery(d)}` : '<span class="muted">Çevrimdışı</span>'}</td>
        <td>${d.stationId ? esc(stName(d.stationId)) : '<span class="muted">— bağlı değil —</span>'}</td>
        <td class="num"><button data-act="vr-device" data-id="${d.id}">Düzenle</button></td></tr>`).join('')}</tbody></table>`
      : '<p class="muted">Henüz gözlük yok.</p>'}
    <p class="muted">Gözlüğü bir VR istasyonuna bağlayın: hesap açıkken istasyon kartında 🎮 Oyun, ■ Kapat, 👁 İzle düğmeleri çıkar. İzleme, açık hesaplardaki gözlükleri aynı ekranda yan yana gösterir.</p>`;
}
