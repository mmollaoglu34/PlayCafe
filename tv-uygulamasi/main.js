// AlpStation TV kabuğu: kasadaki PlayCafe'nin /tv.html sayfasını tam ekran gösterir.
// Sayfa "exit" mesajı gönderince (oyun başladı) uygulama kapanır ve TV PlayStation'ın HDMI girişine döner.
// Süre dolunca ya da hesap alınınca PlayCafe uygulamayı TV'nin IP kumandasıyla yeniden açar.
(function () {
  'use strict';
  var $ = function (id) { return document.getElementById(id); };
  var server = localStorage.getItem('alp.server') || '';
  var station = localStorage.getItem('alp.station') || '';
  var lastAlive = 0;

  function origin() { return 'http://' + server; }

  function start() {
    $('setup').className = '';
    lastAlive = Date.now();
    $('screen').src = origin() + '/tv.html?ad=' + encodeURIComponent(station) + '&t=' + Date.now();
  }

  function openSetup() {
    $('server').value = server;
    $('station').value = station;
    $('setup').className = 'open';
    $('server').focus();
  }

  function exitApp() {
    try { tizen.application.getCurrentApplication().exit(); } catch (e) { /* tarayıcıda önizleme */ }
  }

  window.addEventListener('message', function (e) {
    if (e.origin !== origin() || !e.data) return;
    if (e.data.alpstation === 'alive') lastAlive = Date.now();
    if (e.data.alpstation === 'exit') exitApp();
  });

  // Kasa yeniden başlarsa ya da ağ koparsa sayfayı yeniden yükle.
  setInterval(function () {
    if (server && station && $('setup').className !== 'open' && Date.now() - lastAlive > 20000) start();
  }, 5000);

  try { tizen.tvinputdevice.registerKey('ColorF0Red'); } catch (e) { /* tarayıcı */ }

  document.addEventListener('keydown', function (e) {
    if (e.keyCode === 403) { e.preventDefault(); openSetup(); return; } // Kırmızı (A) tuşu: kurulum
    if (e.keyCode === 10009) { // Geri tuşu
      e.preventDefault();
      if ($('setup').className === 'open' && server && station) start();
      return;
    }
    if ($('setup').className === 'open' && e.keyCode === 13 && document.activeElement && document.activeElement.tagName === 'INPUT') {
      e.preventDefault();
      if (document.activeElement.id === 'server') $('station').focus(); else $('save').focus();
      return;
    }
    if ($('setup').className === 'open' && (e.keyCode === 38 || e.keyCode === 40)) {
      var order = ['server', 'station', 'save'];
      var i = order.indexOf(document.activeElement && document.activeElement.id);
      i = Math.max(0, Math.min(order.length - 1, i + (e.keyCode === 40 ? 1 : -1)));
      $(order[i]).focus();
      e.preventDefault();
    }
  });

  $('save').addEventListener('click', function () {
    var s = $('server').value.trim().replace(/^https?:\/\//, '').replace(/\/+$/, '');
    var n = $('station').value.trim();
    if (!s || !n) return;
    if (s.indexOf(':') < 0) s += ':8080';
    server = s; station = n;
    localStorage.setItem('alp.server', server);
    localStorage.setItem('alp.station', station);
    start();
  });

  if (server && station) start(); else openSetup();
})();
