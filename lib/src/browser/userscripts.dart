/// Manajer userscript tab Browser — port registry userscript MDM iOS
/// ("Gallery Unlock (Pick File)" + AdBlock + timer bypass).
///
/// Aturan keamanan yang diwarisi dari v1.1.10 (dan yang membuat
/// Terabox/Reddit sempat blank di iOS): TIDAK ADA logika sembunyi yang
/// boleh mengosongkan halaman. Semua jalur sembunyi di sini memakai
/// guard yang sama dengan `hideEl` di lift_script.dart — tolak wadah
/// root SPA (id app/root/__next/__nuxt/main, tag MAIN/BODY/HTML, role
/// main/banner/navigation) dan tolak wadah berisi teks > 500 karakter
/// atau postingan asli. TIDAK ADA walk-up ke ancestor.
library;

import 'browser_settings.dart';
import 'lift_script.dart';

/// Guard sembunyi bersama (diselaraskan dengan `hideEl` di
/// lift_script.dart — ubah keduanya bila guard berubah). Tiap
/// userscript jalan sebagai IIFE terpisah jadi membawa guard sendiri.
/// Daftar guard v1.1.12: isi dialog, HEADER/NAV/MAIN/BODY/HTML, role
/// banner/navigation/main, id root SPA, id `mdm-*` (elemen injeksi
/// MDM), anak langsung wadah root, wadah video/player (tag/class/id,
/// tautan surl=, teks berekstensi video), teks > 500, postingan asli.
const String _hideGuard = r'''
function __mdmTextOf(el){
  try { return el.innerText || el.textContent || ''; }
  catch(e){ return ''; }
}
function __mdmHasVideoExt(t){
  return /\.(mp4|webm|mov|mkv|m3u8|mp3|m4a)($|\?)/i.test(t || '');
}
function __mdmInDialog(el){
  var n = el;
  while(n){
    if(!n.tagName) return false;
    if(n.tagName.toUpperCase() === 'DIALOG') return true;
    if(n.getAttribute && (n.getAttribute('role') || '') === 'dialog') return true;
    n = n.parentElement;
  }
  return false;
}
function __mdmHideEl(el){
  if(!(el instanceof HTMLElement)) return false;
  if(el.style.display === 'none') return false;
  if(__mdmInDialog(el)) return false;
  var tag = (el.tagName || '').toUpperCase();
  if(tag==='HEADER'||tag==='NAV'||tag==='MAIN'||tag==='BODY'||tag==='HTML') return false;
  var role = (el.getAttribute && el.getAttribute('role')) || '';
  if(role==='banner'||role==='navigation'||role==='main') return false;
  var eid = (el.id || '').toLowerCase();
  if(eid==='app'||eid==='root'||eid==='__next'||eid==='__nuxt'||eid==='main') return false;
  if((el.id || '').indexOf('mdm-') === 0) return false;
  try {
    var par = el.parentElement;
    if(par){
      var pid2 = (par.id || '').toLowerCase();
      if(pid2==='app'||pid2==='root'||pid2==='__next'||pid2==='__nuxt'||pid2==='main') return false;
    }
  } catch(eP){}
  try {
    if(el.querySelector && el.querySelector('video')) return false;
    if(el.querySelector && el.querySelector('[class*="video"], [class*="player"], [id*="video"], [id*="player"]')) return false;
    var ecn = (typeof el.className === 'string' ? el.className : '').toLowerCase();
    var eid2 = (el.id || '').toLowerCase();
    if(ecn.indexOf('video')>=0||ecn.indexOf('player')>=0||eid2.indexOf('video')>=0||eid2.indexOf('player')>=0) return false;
    if(el.querySelector && el.querySelector('a[href*="surl="]')) return false;
    if(__mdmHasVideoExt(__mdmTextOf(el))) return false;
  } catch(eV){}
  // Pengaman daftar (v1.1.13): sama seperti hideEl di lift_script.
  try {
    if(el.querySelector && el.querySelector('input, form, select, textarea')) return false;
    if(el.querySelectorAll && el.querySelectorAll('*').length > 40) return false;
  } catch(eL){}
  if(__mdmTextOf(el).trim().length > 500) return false;
  try {
    if(el.querySelector('shreddit-post, [data-testid="post-container"], article')) return false;
  } catch(e){}
  el.style.display = 'none';
  return true;
}
''';

/// AdBlock mode WebView (dicatat jujur): webview_flutter tidak punya
/// pemblokir jaringan ala Ghostery — yang di-port adalah penyembunyi
/// elemen iklan berdasarkan selektor, dengan guard di atas. Elemen
/// yang cocok disembunyikan apa adanya (tanpa walk-up ke ancestor).
const String adBlockScript =
    _hideGuard +
    r'''
(function(){
if (window.__mdmAdBlock) return;
window.__mdmAdBlock = true;
var SELECTORS = [
  '[id^="ad-"]', '[id*="-ad-"]', '[id$="-ad"]',
  '[class^="ad-"]', '[class*=" ad-"]',
  '[class*="ads-"]', '[class*="-ads-"]',
  '[id*="adsense"]', '[id*="google_ads"]',
  '[class*="advertisement"]', '[id*="advertisement"]',
  '[class*="sponsored"]', '[id*="sponsored"]',
  'iframe[src*="doubleclick"]', 'iframe[src*="googlesyndication"]'
];
function sweep(){
  SELECTORS.forEach(function(sel){
    try {
      document.querySelectorAll(sel).forEach(function(el){
        __mdmHideEl(el);
      });
    } catch(e){}
  });
}
var observer = new MutationObserver(function(){ sweep(); });
observer.observe(document.documentElement, {childList:true, subtree:true});
sweep();
})();
''';

/// Lewati timer — port penuh skrip timer bypass MDM iOS v1.0.75
/// (`Sources/Userscripts/TimerBypassScript.swift`, 474 baris;
/// diverifikasi dari source 2026-12-05).
///
/// Tiga mode (dipilih di Pengaturan browser):
/// - `virtualClock` — jam virtual 50x: `Date`/`performance.now` +
///   `setTimeout`/`setInterval` dipercepat 50x, hanya saat episode
///   countdown aktif. Paling aman.
/// - `resolver` — pemetaan agresif ala "Universal JS:Void & Timer
///   Link Resolver v1.1.0": interval 400–5000 ms jadi 25 ms, timeout
///   800–20000 ms jadi 20 ms.
/// - `both` — keduanya; paling cepat, paling berisiko.
///
/// Mekanisme: wrapper setTimeout/setInterval + PatchedDate, healWraps
/// (pulihkan wrapper kalau halaman restore native), episode countdown
/// (arm saat tombol download di-tap atau tombol terkunci + teks
/// countdown terlihat; episodeDone butuh 3x scan kosong; stand-down
/// 10 detik kalau server-enforced), auto-klik tombol Get Link
/// (default OFF, sekali per episode, jeda 1,5 detik setelah selesai,
/// jendela 60 detik, tidak auto-klik selama teks countdown masih ada).
/// TIDAK ada matcher domain per-provider — generik semua situs
/// (diverifikasi: tidak ada daftar ouo.io/linkvertise di source iOS).
/// Tidak ada panel/log/clipboard; GM_setClipboard sengaja no-op.
const String _timerBypassTemplate = r'''
(function () {
  'use strict';
  if (window.__mdmTimerBypass) return;
  window.__mdmTimerBypass = true;
  var MDN_TIMER_MODE = '__TIMER_MODE__'; // 'virtualClock' | 'resolver' | 'both'
  // Default OFF (Ruslim klik Get Link sendiri di halaman web).
  var MDN_AUTO_GET_LINK = __AUTO_GET_LINK__; // true = auto-klik tombol Get Link (default false)
  var RESOLVER_ON = MDN_TIMER_MODE === 'resolver' || MDN_TIMER_MODE === 'both';
  var VIRTUAL_ON = MDN_TIMER_MODE === 'virtualClock' || MDN_TIMER_MODE === 'both';
  var SPEED = 50;
  var ARM_WINDOW = 30000;
  var SERVER_WAIT_CAP = 15000;
  var GET_LINK_WINDOW = 60000;
  var nativeSetTimeout = window.setTimeout.bind(window);
  var nativeSetInterval = window.setInterval.bind(window);
  var nativeDateNow = Date.now;
  var NativeDate = window.Date;
  var nativePerfNow = null;
  try { nativePerfNow = performance.now.bind(performance); } catch (e) {}
  var timeOriginMs = 0;
  try { timeOriginMs = nativeDateNow() - nativePerfNow(); } catch (e) {}
  var clockActive = false;
  var clockBase = 0;
  var virtualBase = 0;
  function virtualNow() {
    if (!clockActive) return nativeDateNow();
    return virtualBase + (nativeDateNow() - clockBase) * SPEED;
  }
  function activateClock() {
    if (!VIRTUAL_ON || clockActive) return;
    clockBase = nativeDateNow();
    virtualBase = clockBase;
    clockActive = true;
  }
  function deactivateClock() { clockActive = false; }
  try {
    var PatchedDate = function () {
      var args = Array.prototype.slice.call(arguments);
      if (!(this instanceof PatchedDate)) return new NativeDate(virtualNow()).toString();
      if (args.length === 0) return new NativeDate(virtualNow());
      var Bound = Function.prototype.bind.apply(NativeDate, [null].concat(args));
      return new Bound();
    };
    PatchedDate.prototype = NativeDate.prototype;
    PatchedDate.now = function () { return virtualNow(); };
    PatchedDate.parse = NativeDate.parse;
    PatchedDate.UTC = NativeDate.UTC;
    window.Date = PatchedDate;
  } catch (e) {}
  try {
    performance.now = function () {
      if (!clockActive || !nativePerfNow) return nativePerfNow();
      return virtualNow() - timeOriginMs;
    };
  } catch (e) {}
  var armedUntil = 0;
  function isArmed() { return !stoodDown && nativeDateNow() < armedUntil; }
  var episodeStart = 0;
  var stoodDown = false;
  var stoodDownAt = 0; // v1.0.71: kapan stand-down terjadi (untuk cooldown)
  var emptyScans = 0; // v1.0.71: scan kosong beruntun (episodeDone butuh 3x)
  // --- State episode + auto-klik Get Link (revisi 2026-12-02) ---
  // episodeActive: user sudah tap tombol download / countdown gated
  // terlihat di halaman ini. episodeDone: timer sudah selesai dilewati
  // (tidak ada lagi tombol download yang terkunci + countdown terlihat).
  // getLinkClicked: guard sekali-klik per episode. getLinkDeadline:
  // batas 60 detik setelah episode selesai untuk menemukan tombol Get Link.
  var initialTrigger = null;
  var initialTriggerText = ''; // v1.0.74: teks trigger saat di-tap
  var gatedEls = []; // v1.0.75: tombol yang sempat terkunci saat episode
  var triggerWasGated = false; // v1.0.75: trigger sempat terkunci saat episode
  var episodeActive = false;
  var episodeDone = false;
  var getLinkClicked = false;
  var getLinkDeadline = 0;
  var clickGraceUntil = 0; // v1.0.72: auto-klik baru boleh setelah waktu ini
  var autoClicking = false; // v1.0.74: klik programmatic auto-klik tidak re-arm
  function armEpisode(triggerEl) {
    armedUntil = nativeDateNow() + ARM_WINDOW;
    episodeStart = 0;
    stoodDown = false;
    stoodDownAt = 0;
    emptyScans = 0;
    episodeActive = true;
    episodeDone = false;
    getLinkClicked = false;
    getLinkDeadline = 0;
    clickGraceUntil = 0;
    initialTrigger = triggerEl || null;
    initialTriggerText = triggerEl ? String(triggerEl.innerText || triggerEl.value || '').trim() : '';
    gatedEls = [];
    triggerWasGated = false;
    activateClock();
  }
  function markEpisodeDone(now) {
    if (!episodeActive || episodeDone) return;
    episodeDone = true;
    getLinkDeadline = now + GET_LINK_WINDOW;
    clickGraceUntil = now + 1500; // v1.0.72: jeda sebelum auto-klik boleh
    deactivateClock();
  }
  function scaleDelay(d) {
    d = Number(d) || 0;
    if (d <= 0) return d;
    return Math.max(0, Math.floor(d / SPEED));
  }
  function resolverScale(d, isInterval) {
    d = Number(d) || 0;
    if (isInterval) return (d >= 400 && d <= 5000) ? 25 : d;
    return (d >= 800 && d <= 20000) ? 20 : d;
  }
  function wrap(native, isInterval) {
    return function (fn, delay) {
      if (window.__mdmTimerFrozen) return 0;
      var args = Array.prototype.slice.call(arguments, 2);
      var d = Number(delay) || 0;
      if (!isArmed()) { /* native */ }
      else if (RESOLVER_ON && !VIRTUAL_ON) { d = resolverScale(d, isInterval); }
      else { d = scaleDelay(d); }
      return native.apply(window, [fn, d].concat(args));
    };
  }
  var wrappedSetTimeout = null;
  var wrappedSetInterval = null;
  function installWraps() {
    wrappedSetTimeout = wrap(nativeSetTimeout, false);
    wrappedSetInterval = wrap(nativeSetInterval, true);
    window.setTimeout = wrappedSetTimeout;
    window.setInterval = wrappedSetInterval;
  }
  installWraps();
  // v1.0.71 — heal: kalau halaman mengembalikan timer/Date asli
  // (inject telat, navigasi lunak, atau situs restore native),
  // pasang lagi wrapper-nya. Dipanggil tiap scan (500 ms) — tanpa
  // reload halaman. Guard identitas mencegah double-wrap.
  function healWraps() {
    try {
      if (window.setTimeout !== wrappedSetTimeout || window.setInterval !== wrappedSetInterval) {
        if (window.setTimeout !== wrappedSetTimeout) nativeSetTimeout = window.setTimeout.bind(window);
        if (window.setInterval !== wrappedSetInterval) nativeSetInterval = window.setInterval.bind(window);
        installWraps();
      }
      if (typeof PatchedDate === 'function' && window.Date !== PatchedDate) window.Date = PatchedDate;
    } catch (e) {}
  }
  // GM_setClipboard sengaja NO-OP: tidak ada bridge clipboard (keputusan
  // Ruslim 2026-12-02 — tidak ada panel, tidak ada salin link). Shim ini
  // hanya supaya userscript/halaman lain yang memanggilnya tidak crash.
  if (typeof window.GM_setClipboard !== 'function') {
    window.GM_setClipboard = function () {};
  }
  var DOWNLOAD_RE = /(download|unduh|get\s*link|continue|lanjutkan|free\s*download|go\s*to\s*link|go\s*to\s*download)/i;
  var COUNT_RE = /(\d+)\s*(seconds?|secs?|detik)/i;
  var WAIT_RE = /please\s*wait|mohon\s*tunggu|waiting|preparing/i;
  // Teks tombol Get Link (dan sejenisnya). DOWNLOAD_NOW tidak masuk ke
  // sini dengan sengaja: tombol awal "Download Now" bukan target klik.
  // v1.0.73: + "Go to Link" (freesupportfiles) dan varian lain.
  var GET_LINK_RE = /get\s*link|get\s*download|download\s*link|generate\s*link|create\s*link|ambil\s*link|dapatkan\s*link|tampilkan\s*link|go\s*to\s*link|go\s*to\s*download|visit\s*link|open\s*link|continue\s*to|get\s*file|download\s*file|buka\s*link/i;
  function isHidden(el) {
    var s = window.getComputedStyle(el);
    return s.display === 'none' || s.visibility === 'hidden';
  }
  function isClickableVisible(el) {
    if (!el || el.disabled) return false;
    if (el.getAttribute('aria-disabled') === 'true') return false;
    if (el.classList.contains('disabled')) return false;
    if (isHidden(el)) return false;
    try {
      if (parseFloat(window.getComputedStyle(el).opacity) === 0) return false;
      var r = el.getBoundingClientRect();
      if (!r || r.width <= 0 || r.height <= 0) return false;
    } catch (e) { return false; }
    // Bukan di dalam iframe iklan / slot iklan.
    try {
      if (el.closest('iframe')) return false;
      if (el.closest('[class*="adsbygoogle" i], [id*="adsbygoogle" i]')) return false;
    } catch (e) {}
    return true;
  }
  function findGetLinkButton() {
    var best = null;
    var bestScore = 0;
    var els = document.querySelectorAll('a, button, input[type="button"], input[type="submit"], [role="button"]');
    for (var i = 0; i < els.length; i++) {
      var el = els[i];
      var text = (el.innerText || el.value || el.getAttribute('aria-label') || '').trim();
      if (!GET_LINK_RE.test(text)) continue;
      // v1.0.74: initialTrigger hanya dilewati kalau teksnya MASIH
      // SAMA seperti saat di-tap. Kalau teksnya sudah berubah (satu
      // elemen yang sama berubah wujud jadi tombol Get Link, seperti
      // di freesupportfiles), dia target yang sah.
      // v1.0.75: juga boleh kalau trigger sempat terkunci saat episode
      // (tombol sama, teks tetap "Download", tapi sempat disabled).
      if (el === initialTrigger && text === initialTriggerText && !triggerWasGated) continue;
      if (!isClickableVisible(el)) continue;
      var score = 1;
      var idCls = ((el.id || '') + ' ' + (el.className && el.className.baseVal !== undefined ? el.className.baseVal : (el.className || ''))).toLowerCase();
      if (idCls.indexOf('golink') !== -1 || idCls.indexOf('get-link') !== -1 || idCls.indexOf('getlink') !== -1 || idCls.indexOf('gotolink') !== -1 || idCls.indexOf('go-to-link') !== -1) score += 3;
      if (/^\s*[✓✔]?\s*(get\s*link|go\s*to\s*link)\s*$/i.test(text)) score += 1;
      var href = '';
      try { href = el.getAttribute('href') || ''; } catch (e) {}
      if (href && href.indexOf('javascript:') !== 0 && href !== '#') score += 1;
      if (score > bestScore) { bestScore = score; best = el; }
    }
    if (best) return best;
    // v1.0.75 — fallback semua-situs: tombol download biasa yang sempat
    // terkunci saat episode lalu sudah terbuka (mis. tombol "Download"
    // yang tadinya disabled + countdown terpisah, atau "Continue").
    // Hanya kandidat yang tercatat di gatedEls, dan hanya kalau tidak
    // ada tombol Get Link.
    for (var j = 0; j < els.length; j++) {
      var el2 = els[j];
      if (gatedEls.indexOf(el2) === -1) continue;
      try { if (!document.documentElement.contains(el2)) continue; } catch (e) {}
      var text2 = (el2.innerText || el2.value || el2.getAttribute('aria-label') || '').trim();
      if (!DOWNLOAD_RE.test(text2)) continue;
      if (!isClickableVisible(el2)) continue;
      var score2 = 1;
      var idCls2 = ((el2.id || '') + ' ' + (el2.className && el2.className.baseVal !== undefined ? el2.className.baseVal : (el2.className || ''))).toLowerCase();
      if (idCls2.indexOf('download') !== -1) score2 += 1;
      if (score2 > bestScore) { bestScore = score2; best = el2; }
    }
    return best;
  }
  // Klik otomatis tombol Get Link — HANYA kalau toggle auto-klik
  // dihidupkan (default OFF: Ruslim mengetuknya sendiri). Sekali saja
  // per episode, hanya setelah episode timer selesai, dan hanya dalam
  // jendela 60 detik. Berhenti diam-diam kalau tombol tidak muncul.
  // (el.click()), tanpa preventDefault: handler halaman + no-redirect
  // MDM tetap jalan seperti kalau user mengetuknya sendiri.
  // v1.0.72: jangan auto-klik selama teks countdown masih terlihat di
  // halaman — klik prematur saat timer masih jalan bisa me-restart /
  // memindah alur halaman, dan countdown setelahnya jalan normal
  // karena jam virtual sudah dimatikan. Gagal aman: user ketuk manual.
  function hasCountdownText() {
    try {
      if (!document.body) return false;
      var t = document.body.innerText || '';
      return COUNT_RE.test(t) || WAIT_RE.test(t);
    } catch (e) { return false; }
  }
  function tryClickGetLink(now) {
    if (!MDN_AUTO_GET_LINK) return false;
    if (!episodeDone || getLinkClicked) return false;
    if (now > getLinkDeadline) { episodeActive = false; return false; }
    // v1.0.72: jeda 1,5 detik setelah episodeDone + pastikan tidak ada
    // teks countdown yang tersisa — cegah klik prematur saat timer
    // sebenarnya masih jalan (kasus auto-klik ON di v1.0.70).
    if (now < clickGraceUntil) return false;
    var btn = findGetLinkButton();
    if (!btn) return false;
    if (hasCountdownText()) return false;
    try {
      autoClicking = true; // v1.0.74: klik ini tidak boleh re-arm episode
      btn.click();
      autoClicking = false;
      getLinkClicked = true;
      episodeActive = false;
      return true;
    } catch (e) { autoClicking = false; return false; }
  }
  function enable(el) {
    try {
      el.removeAttribute('disabled');
      el.removeAttribute('aria-disabled');
      el.classList.remove('disabled');
      el.style.pointerEvents = 'auto';
      el.style.opacity = '';
      if (isHidden(el)) el.style.setProperty('display', 'inline-block', 'important');
    } catch (e) {}
  }
  function nearbyText(el) {
    var text = '';
    var node = el;
    for (var level = 0; level < 2 && node; level++) {
      node = node.parentElement;
      if (!node) break;
      text += ' ' + (node.innerText || '');
    }
    return text;
  }
  document.addEventListener('click', function (ev) {
    if (window.__mdmTimerFrozen) return;
    if (autoClicking) return; // v1.0.74: klik auto-klik bukan tap user
    var t = ev.target;
    var el = t && t.closest ? t.closest('a[href], button, [role="button"]') : null;
    if (!el) return;
    var text = el.innerText || el.value || '';
    var href = '';
    try { href = el.getAttribute('href') || ''; } catch (e) {}
    // Pasif: tidak preventDefault / stopPropagation — handler halaman
    // (termasuk no-redirect) tetap jalan. Pelajaran v1.0.64: href
    // javascript: tidak pernah diambil alih.
    if (DOWNLOAD_RE.test(text) || href.trim().indexOf('javascript:') === 0) {
      armEpisode(el);
    }
  }, true);
  function unlockHiddenUI() {
    if (!RESOLVER_ON || !isArmed()) return;
    var selectors = ['[id*="timer" i]', '[class*="timer" i]', '[id*="countdown" i]', '[class*="countdown" i]', '[id*="golink" i]', '[class*="golink" i]', '[id*="go-link" i]', '[class*="go-link" i]', '[id*="download" i]', '[class*="download" i]', '#sfTimerWidget', '#fsTimerWidget', '#golink', '#unduh'];
    document.querySelectorAll(selectors.join(',')).forEach(function (el) {
      var cs = window.getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden' || parseFloat(cs.opacity) === 0) {
        el.style.setProperty('display', el.tagName === 'A' || el.tagName === 'BUTTON' ? 'inline-flex' : 'block', 'important');
        el.style.setProperty('visibility', 'visible', 'important');
        el.style.setProperty('opacity', '1', 'important');
      }
      if (el instanceof HTMLAnchorElement || el instanceof HTMLButtonElement) {
        el.removeAttribute('disabled');
        el.classList.remove('disabled', 'hidden', 'd-none');
      }
      if (el.children.length === 0 && el.textContent && /^\d{1,3}\s*(s|sec|seconds?|detik)?$/i.test(el.textContent.trim())) el.textContent = '0';
    });
  }
  // Poll berkala: buka UI yang terkunci + coba klik Get Link kalau
  // episodenya sudah selesai. Memakai native interval (tidak ikut ter-scale).
  function pollGetLink() {
    if (!RESOLVER_ON && !episodeDone) return;
    unlockHiddenUI();
    if (episodeDone) tryClickGetLink(nativeDateNow());
  }
  function scan() {
    if (window.__mdmTimerFrozen) { deactivateClock(); return; }
    try {
      if (!document.body) return;
      healWraps(); // v1.0.71: pulihkan wrapper kalau halaman restore native
      var now = nativeDateNow();
      // v1.0.71: stand-down tidak mengunci selamanya. Setelah cooldown
      // 10 detik, scan boleh re-arm — timer tahap kedua / situs yang
      // sempat dikira server-enforced bisa jalan lagi tanpa reload.
      if (stoodDown && now - stoodDownAt > 10000) {
        stoodDown = false;
        stoodDownAt = 0;
        episodeStart = 0;
      }
      var gatedSeen = false;
      // v1.0.75: teks countdown di mana pun di halaman sudah cukup —
      // countdown tidak harus menempel di tombol (pola situs lain).
      var pageCountdown = hasCountdownText();
      // v1.0.75: catat kalau trigger sempat terkunci saat episode
      // (tombol yang sama berubah wujud tapi teksnya tetap "Download").
      if (initialTrigger) {
        try {
          if (initialTrigger.disabled || initialTrigger.getAttribute('aria-disabled') === 'true' || initialTrigger.classList.contains('disabled') || isHidden(initialTrigger)) triggerWasGated = true;
        } catch (e) {}
      }
      var els = document.querySelectorAll('a, button, input[type="button"], input[type="submit"]');
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        var text = (el.innerText || el.value || el.getAttribute('aria-label') || '');
        if (!DOWNLOAD_RE.test(text)) continue;
        var gated = el.disabled || el.getAttribute('aria-disabled') === 'true' || el.classList.contains('disabled') || isHidden(el);
        if (!gated) continue;
        var near = nearbyText(el);
        if (!(COUNT_RE.test(text) || COUNT_RE.test(near) || WAIT_RE.test(near) || pageCountdown)) continue;
        gatedSeen = true;
        if (stoodDown) continue;
        if (!episodeStart) episodeStart = now;
        if (!episodeActive) {
          episodeActive = true;
          episodeDone = false;
          getLinkClicked = false;
          initialTrigger = null;
          gatedEls = [];
          triggerWasGated = false;
        }
        // v1.0.75: catat tombol yang sempat terkunci (untuk fallback
        // auto-klik kalau tombol itu terbuka setelah countdown).
        if (gatedEls.indexOf(el) === -1) gatedEls.push(el);
        armedUntil = now + ARM_WINDOW;
        activateClock();
        // v1.0.72: selama tombol gated masih terlihat, geser terus
        // jeda auto-klik — klik hanya boleh 1,5 detik setelah tombol
        // gated terakhir terlihat.
        if (episodeDone) clickGraceUntil = now + 1500;
        if (now - episodeStart > SERVER_WAIT_CAP) {
          stoodDown = true;
          stoodDownAt = now; // v1.0.71: catat waktu stand-down (cooldown)
          episodeStart = 0;
          deactivateClock();
          // Server-enforced: timer tidak akan habis sendiri, tapi kalau
          // tombol Get Link muncul juga, Ruslim mengetuknya sendiri
          // (atau auto-klik kalau toggle dihidupkan).
          markEpisodeDone(now);
          continue;
        }
        enable(el);
      }
      if (!gatedSeen) {
        episodeStart = 0;
        emptyScans++;
        if (clockActive && now >= armedUntil) deactivateClock();
        // v1.0.71: episodeDone baru setelah 3x scan kosong beruntun
        // (~1,5 detik) — re-render DOM sesaat antar tahap countdown
        // tidak lagi mematikan jam virtual.
        if (episodeActive && !episodeDone && emptyScans >= 3) markEpisodeDone(now);
      } else {
        emptyScans = 0;
      }
      if (episodeDone) tryClickGetLink(now);
    } catch (e) {}
  }
  nativeSetInterval(scan, 500);
  nativeSetInterval(pollGetLink, 900);
  var observer = new MutationObserver(function () {
    unlockHiddenUI();
    if (episodeDone) tryClickGetLink(nativeDateNow());
  });
  var startObserver = function () {
    pollGetLink();
    observer.observe(document.documentElement, {
      childList: true, subtree: true, attributes: true,
      attributeFilter: ['href', 'onclick', 'style', 'class', 'disabled', 'data-url', 'data-href', 'data-link', 'data-download']
    });
  };
  if (document.body) startObserver();
  else document.addEventListener('DOMContentLoaded', startObserver);
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scan);
  else scan();
})();
''';

/// Bangun skrip timer bypass untuk [mode] + [autoClickGetLink].
String buildTimerBypassScript({
  required String mode,
  required bool autoClickGetLink,
}) {
  return _timerBypassTemplate
      .replaceFirst('__TIMER_MODE__', mode)
      .replaceFirst('__AUTO_GET_LINK__', autoClickGetLink ? 'true' : 'false');
}

/// Bersihkan iklan/promo Terabox — port sweepNags/sweepClean MDM iOS
/// (v1.1.12). HANYA jalan di host Terabox (terabox/1024tera/mirrobox/
/// dubox): selector substring TB_AD_SELECTORS (`ading-`, `ader-`,
/// `recommend`, `btns-box`) TIDAK aman di web lain (cocok dengan
/// `header-*`, `leading-*` Tailwind, section Recommended yang sah).
/// Walk-up banner (<=2 level, teks induk <120) berhenti di wadah
/// video/form/input/root — port persis aturan iOS.
const String teraboxCleanupScript =
    _hideGuard +
    r'''
(function(){
if (window.__mdmTeraboxCleanup) return;
var host = location.hostname || '';
if(host.indexOf('terabox')<0 && host.indexOf('1024tera')<0 && host.indexOf('mirrobox')<0 && host.indexOf('dubox')<0) return;
window.__mdmTeraboxCleanup = true;
var AD_SELECTORS = '.ad-container, .ad-box, .ad-mask, .ad-more, .ad-crumbs, .ad-eggplant, .ad-direct, .ad-btn, .adS, .top-tooltip-upload-mask, .adsbygoogle, ins.adsbygoogle, [id^="google_ads"], [id*="google_ads"], [class*="advertisement"], [id*="advertisement"], [class*="sponsored"], [id*="sponsored"], [aria-label*="Advertisement"], [aria-label*="Iklan"], [class^="ad-"], [class*=" ad-"], [class^="ads-"], [class*=" ads-"], [id^="ad-"], [id*="taboola"], [class*="taboola"], [id*="outbrain"], [class*="outbrain"], iframe[src*="doubleclick"], iframe[src*="googlesyndication"], iframe[src*="taboola"], iframe[src*="outbrain"]';
var TB_AD_SELECTORS = '[class*="ading-"], [class*="ader-"], [class*="recommend"], [class*="btns-box"]';
var PROMO_PHRASES = ['Bagikan dan dapatkan banyak uang', 'Premium Exclusive 50% OFF', 'Premium 50% OFF', 'Analisis Cerdas AI', 'Harap simpan terlebih dahulu, lalu putar video lengkapnya.', 'Pindai kode QR dengan ponsel Anda untuk melihat', 'Klien PC', 'Rekomendasi', 'Recommended', 'Recommended for you', 'You may also like', 'You might also like', 'Yang mungkin Anda suka', 'Video terkait', 'Related videos', 'Related articles', 'Artikel terkait', 'Lihat juga'];
function hasAppNag(el){
  var t = __mdmTextOf(el);
  for(var i=0; i<PROMO_PHRASES.length; i++){
    if(t.indexOf(PROMO_PHRASES[i]) >= 0) return true;
  }
  return false;
}
function sweep(){
  try {
    document.querySelectorAll(AD_SELECTORS).forEach(function(el){ __mdmHideEl(el); });
    document.querySelectorAll(TB_AD_SELECTORS).forEach(function(el){ __mdmHideEl(el); });
  } catch(e){}
  document.querySelectorAll('div, section, button, a').forEach(function(el){
    try {
      if(!el || !el.isConnected) return;
      if(el.style.display === 'none') return;
      if(!hasAppNag(el)) return;
      if(__mdmTextOf(el).trim().length > 120) return;
      var childNag = false;
      var kids = el.querySelectorAll('div, section, button, a');
      for(var k=0; k<kids.length; k++){
        if(kids[k] !== el && kids[k].style.display !== 'none' && hasAppNag(kids[k])){ childNag = true; break; }
      }
      if(childNag) return;
      var bar = el;
      for(var up=0; up<2; up++){
        var p = bar.parentElement;
        if(!p || p === document.body || p === document.documentElement) break;
        if(__mdmTextOf(p).trim().length > 120) break;
        if(p.querySelector('video, form, input')) break;
        if(p.querySelector('[class*="video"], [class*="player"]')) break;
        var pid = (p.id || '').toLowerCase();
        if(pid === 'app' || pid === 'root' || pid === '__next' || pid === '__nuxt' || pid === 'main') break;
        if(__mdmHasVideoExt(__mdmTextOf(p))) break;
        var pcn = (typeof p.className === 'string' ? p.className : '').toLowerCase();
        if(pcn.indexOf('video') >= 0 || pcn.indexOf('player') >= 0) break;
        bar = p;
      }
      if(__mdmInDialog(bar)) return;
      __mdmHideEl(bar);
    } catch(e){}
  });
}
var observer = new MutationObserver(function(){ sweep(); });
observer.observe(document.documentElement, {childList:true, subtree:true});
sweep();
})();
''';

/// Tombol "Unduh di MDM" di halaman share Terabox — port v1.1.12
/// (`ensureShareButton` + handler `mdmTeraboxShare`). Muncul di
/// halaman share (URL bersurl atau /s/), kanan-atas di bawah pil
/// alamat (bukan bawah, supaya skrip lift tidak mengangkatnya).
/// Ketuk → URL halaman dikirim lewat channel `MdmShare` → downloader
/// (untuk sekarang: resolver tab Unduh; prefill TeraboxView menyusul
/// saat tampilan Terabox dibangun).
const String teraboxShareButtonScript = r'''
(function(){
if (window.__mdmTeraboxShareBtn) return;
window.__mdmTeraboxShareBtn = true;
function isTerabox(){
  var h = location.hostname || '';
  return h.indexOf('terabox')>=0 || h.indexOf('1024tera')>=0 ||
    h.indexOf('mirrobox')>=0 || h.indexOf('dubox')>=0;
}
function isSharePage(){
  if(!isTerabox()) return false;
  var u = location.href || '';
  return u.indexOf('surl=') >= 0 || u.indexOf('/s/') >= 0;
}
function ensureShareButton(){
  try {
    var btn = document.getElementById('mdm-tb-share');
    if(!isSharePage()){
      if(btn && btn.parentNode) btn.parentNode.removeChild(btn);
      return;
    }
    if(btn) return;
    btn = document.createElement('button');
    btn.id = 'mdm-tb-share';
    btn.type = 'button';
    btn.textContent = 'Unduh di MDM';
    btn.style.cssText = 'position:fixed;top:76px;right:12px;z-index:2147483647;padding:10px 14px;border-radius:20px;border:1px solid rgba(255,255,255,0.6);background:rgba(255,255,255,0.85);color:#0b5cff;font-size:14px;font-weight:700;box-shadow:0 4px 16px rgba(0,0,0,0.25);backdrop-filter:blur(12px);-webkit-backdrop-filter:blur(12px);cursor:pointer;';
    btn.addEventListener('click', function(){
      try {
        MdmShare.postMessage(JSON.stringify({url: location.href}));
      } catch(e){}
    });
    (document.body || document.documentElement).appendChild(btn);
  } catch(e){}
}
setInterval(ensureShareButton, 1000);
ensureShareButton();
})();
''';

/// Putar video Terabox di dalam halaman (stream tanpa login) — port
/// skrip Terabox MDM iOS v1.1.16 (`teraboxAppBypassScript`, bagian
/// tryInject). HANYA jalan di host Terabox (terabox/1024tera/mirrobox/
/// dubox); di host lain no-op.
///
/// Alur (sama persis dengan iOS): cari kotak pratinjau (wadah dengan
/// teks durasi, tanpa video, >= 240x100) → `resolveInfo` (API
/// `/api/shorturlinfo` dulu; bila errno != 0 / tanpa list / fetch
/// gagal → fallback `stateInfo`, baca `window.__INITIAL_STATE__`
/// — share anonim ditolak API (errno 2, "need verify") tapi halaman
/// pratinjau sendiri me-render dari state itu) → `pickFile` (video
/// yang nama depannya muncul di body, kalau tidak ada video pertama;
/// folder dilewati) → `tryQualities` (M3U8_AUTO_480 → 360 → 720 →
/// 1080, clienttype '0' lalu '5') → `streamUrl` (HMAC-SHA1 via
/// WebCrypto, URL `/share/streaming.m3u8?...`) → `probe` (harus
/// diawali `#EXTM3U`) → inject `<video data-mdm-tb="1">` di kotak
/// pratinjau. Gagal 3x → berhenti mencoba untuk surl itu.
///
/// Catatan jujur: shareid/uk dibaca dari state halaman saat itu juga
/// (bukan hardcode); streaming HLS anonim terbukti jalan di iOS.
/// Video injeksi dilindungi guard hideEl yang sama (wadah berisi
/// video tidak pernah disembunyikan skrip cleanup).
const String teraboxStreamScript = r'''
(function(){
if (window.__mdmTeraboxStream) return;
var host = (location.hostname || '').toLowerCase();
if(host.indexOf('terabox')<0 && host.indexOf('1024tera')<0 && host.indexOf('mirrobox')<0 && host.indexOf('dubox')<0) return;
window.__mdmTeraboxStream = true;
var HMAC_KEY = 'iuuPc64E4Fhn0rTXEzrnbLph0o5qyEEa';
var QUALITIES = ['M3U8_AUTO_480', 'M3U8_AUTO_360', 'M3U8_AUTO_720', 'M3U8_AUTO_1080'];
var busy = false;
var info = null;
var infoSurl = '';
var infoFails = 0;
var current = null;
function textOf(el){ return el.textContent || ''; }
function cookieVal(name){
  var parts = (document.cookie || '').split(';');
  for(var i=0; i<parts.length; i++){
    var p = parts[i].trim();
    if(p.indexOf(name + '=') === 0) return p.substring(name.length + 1);
  }
  return '';
}
function getSurl(){
  try {
    var q = new URLSearchParams(location.search).get('surl');
    if(q) return q;
  } catch(e){}
  var links = document.querySelectorAll('a[href*="surl="]');
  for(var i=0; i<links.length; i++){
    var h = links[i].getAttribute('href') || '';
    var k = h.indexOf('surl=');
    if(k >= 0){
      var v = h.substring(k + 5).split('&')[0].split('#')[0];
      if(v){ try { return decodeURIComponent(v); } catch(e2){ return v; } }
    }
  }
  return '';
}
function isNumStr(s){
  if(!s || s.length === 0 || s.length > 2) return false;
  for(var i=0; i<s.length; i++){ var c = s.charCodeAt(i); if(c < 48 || c > 57) return false; }
  return true;
}
function hasDuration(t){
  var segs = (t || '').split('|');
  for(var i=0; i<segs.length; i++){
    var p = segs[i].trim().split(':');
    if(p.length === 3 && isNumStr(p[0]) && isNumStr(p[1]) && isNumStr(p[2])) return true;
  }
  return false;
}
function findPreviewBox(){
  var els = document.querySelectorAll('div, section');
  var best = null;
  for(var i=0; i<els.length; i++){
    var el = els[i];
    if(el.querySelector('video[data-mdm-tb="1"]')) return el;
    if(!hasDuration(textOf(el))) continue;
    if(el.querySelector('video')) continue;
    var w = el.offsetWidth || 0, h = el.offsetHeight || 0;
    if(w < 240 || h < 100) continue;
    if(!best || (w * h) < (best.offsetWidth * best.offsetHeight)) best = el;
  }
  return best;
}
function hmacHex(key, msg){
  if(!window.crypto || !crypto.subtle || !window.TextEncoder) return Promise.reject(new Error('no subtle crypto'));
  var enc = new TextEncoder();
  return crypto.subtle.importKey('raw', enc.encode(key), {name: 'HMAC', hash: 'SHA-1'}, false, ['sign']).then(function(k){
    return crypto.subtle.sign('HMAC', k, enc.encode(msg));
  }).then(function(sig){
    var bytes = new Uint8Array(sig), hex = '';
    for(var i=0; i<bytes.length; i++){ var h = bytes[i].toString(16); hex += (h.length === 1 ? '0' : '') + h; }
    return hex;
  });
}
// Data file dari state halaman (v1.1.16): shorturlinfo menolak
// share anonim (errno 2, need verify), tapi halaman pratinjau
// me-render dari window.__INITIAL_STATE__ yang berisi daftar
// file + shareid + uk pemilik share. Dipakai sebagai fallback
// bila API gagal — jalur tryQualities/streamUrl sesudahnya sama.
function stateInfo(){
  try {
    var st = window.__INITIAL_STATE__;
    if(!st || !st.share) return null;
    var fl = st.share.fileList;
    if(!fl || !fl.length) return null;
    var s = JSON.stringify(st);
    var sid = null; var ukv = null;
    var m = s.match(/\"shareid\": ?([0-9]+)/);
    if(m) sid = m[1];
    var re = /\"uk\": ?([0-9]+)/g;
    var um;
    while((um = re.exec(s)) !== null){ if(um[1] !== '0'){ ukv = um[1]; break; } }
    if(!sid || !ukv) return null;
    return {errno: 0, list: fl, shareid: sid, uk: ukv};
  } catch(e){ return null; }
}
function resolveInfo(s){
  if(info) return Promise.resolve(info);
  var jsT = window.jsToken || '';
  var url = '/api/shorturlinfo?app_id=250528&web=1&channel=dubox&clienttype=0&shorturl=' + encodeURIComponent(s) + '&root=1&scene=' + (jsT ? '&jsToken=' + encodeURIComponent(jsT) : '');
  return fetch(url, {credentials: 'same-origin'}).then(function(r){ return r.json(); }).then(function(j){
    if(j && j.errno === 0 && j.list){ info = j; return j; }
    var st = stateInfo();
    if(st){ info = st; return st; }
    return null;
  }).catch(function(){
    var st = stateInfo();
    if(st){ info = st; return st; }
    return null;
  });
}
function pickFile(list){
  var bodyText = (document.body && document.body.textContent) || '';
  var videos = [];
  for(var i=0; i<list.length; i++){
    var f = list[i];
    if(String(f.isdir) === '1') continue;
    var nm = String(f.server_filename || '').toLowerCase();
    if(nm.indexOf('.mp4') >= 0 || nm.indexOf('.mov') >= 0 || nm.indexOf('.mkv') >= 0 || nm.indexOf('.avi') >= 0 || nm.indexOf('.m4v') >= 0 || nm.indexOf('.webm') >= 0) videos.push(f);
  }
  for(var j=0; j<videos.length; j++){
    var head = String(videos[j].server_filename || '').substring(0, 24);
    if(head && bodyText.indexOf(head) >= 0) return videos[j];
  }
  return videos.length ? videos[0] : null;
}
function streamUrl(file, shareid, uk, quality, ct){
  var ts = String(Math.floor(Date.now() / 1000));
  var bid = cookieVal('browserid');
  if(!bid) return Promise.reject(new Error('no browserid'));
  var jsT = window.jsToken || '';
  return hmacHex(HMAC_KEY, ct + 'dubox' + bid + ts).then(function(sign){
    return location.protocol + '//' + location.host + '/share/streaming.m3u8?uk=' + uk + '&shareid=' + shareid + '&type=' + quality + '&fid=' + file.fs_id + '&sign=' + sign + '&timestamp=' + ts + '&esl=1&isplayer=1&ehps=1&clienttype=' + ct + '&app_id=250528&web=1&channel=dubox&jsToken=' + encodeURIComponent(jsT);
  });
}
function probe(url){
  return fetch(url, {credentials: 'same-origin'}).then(function(r){ return r.text(); }).then(function(t){
    return t.indexOf('#EXTM3U') === 0;
  }).catch(function(){ return false; });
}
function tryQualities(j, file, box, qi, ct){
  if(qi >= QUALITIES.length){
    if(ct === '0') return tryQualities(j, file, box, 0, '5');
    return Promise.reject(new Error('no quality'));
  }
  return streamUrl(file, j.shareid, j.uk, QUALITIES[qi], ct).then(function(url){
    return probe(url).then(function(ok){
      if(ok){ injectVideo(box, url, j, file, qi, ct); return; }
      return tryQualities(j, file, box, qi + 1, ct);
    });
  }).catch(function(e){
    if(e && e.message && (e.message.indexOf('browserid') >= 0 || e.message.indexOf('subtle') >= 0)) throw e;
    return tryQualities(j, file, box, qi + 1, ct);
  });
}
function injectVideo(box, url, j, file, qi, ct){
  var v = document.createElement('video');
  v.setAttribute('data-mdm-tb', '1');
  v.src = url;
  v.controls = true;
  v.playsInline = true;
  v.preload = 'metadata';
  v.style.cssText = 'position:absolute;top:0;left:0;width:100%;height:100%;object-fit:contain;background:#000;display:block;z-index:5;';
  if(box.style.position === '' || box.style.position === 'static') box.style.position = 'relative';
  box.appendChild(v);
  current = {box: box, j: j, file: file, qi: qi, ct: ct};
  v.addEventListener('error', function(){
    if(!v.isConnected) return;
    var next = current;
    if(!next) return;
    current = null;
    if(v.parentNode) v.parentNode.removeChild(v);
    busy = true;
    tryQualities(next.j, next.file, next.box, next.qi + 1, next.ct).catch(function(){}).then(function(){ busy = false; });
  });
}
function tryInject(){
  if(busy) return;
  if(document.readyState !== 'complete') return;
  if(document.querySelector('video[data-mdm-tb="1"]')) return;
  var box = findPreviewBox();
  if(!box) return;
  var s = getSurl();
  if(!s) return;
  if(s !== infoSurl){ infoSurl = s; infoFails = 0; info = null; }
  if(infoFails >= 3) return;
  busy = true;
  resolveInfo(s).then(function(j){
    if(!j){ infoFails++; busy = false; return; }
    var file = pickFile(j.list || []);
    if(!file){ busy = false; return; }
    return tryQualities(j, file, box, 0, '0').then(function(){ busy = false; }).catch(function(){ busy = false; });
  }).catch(function(){ infoFails++; busy = false; });
}
setInterval(tryInject, 1000);
tryInject();
})();
''';

/// Deteksi stream generik di SEMUA situs (port v1.0.93, fungsi
/// `tryInjectGeneric`/`collectStreamUrls` dari skrip Terabox iOS).
/// Bila halaman menampilkan pratinjau video mati tapi sudah
/// mengekspos URL stream yang bisa diputar (`og:video`,
/// `twitter:player:stream`, atau URL `.m3u8`/`.mp4` di inline
/// script), injeksikan pemutar video native di atas pratinjau
/// (gagal → coba URL berikutnya). TIDAK jalan di host Terabox
/// (ditangani `teraboxStreamScript`); di host lain no-op bila tidak
/// ada pratinjau atau tidak ada URL stream.
const String genericStreamScript = r'''
(function(){
if (window.__mdmGenericStream) return;
var host = (location.hostname || '').toLowerCase();
if(host.indexOf('terabox')>=0 || host.indexOf('1024tera')>=0 || host.indexOf('mirrobox')>=0 || host.indexOf('dubox')>=0) return;
window.__mdmGenericStream = true;
var AD_URL_PARTS = ['doubleclick', 'googlesyndication', 'taboola', 'outbrain', 'adnxs', 'criteo', 'adsrvr', 'moatads', 'scorecardresearch', 'amazon-adsystem'];
var PROMO_PHRASES = ['Bagikan dan dapatkan banyak uang', 'Premium Exclusive 50% OFF', 'Premium 50% OFF', 'Analisis Cerdas AI', 'Harap simpan terlebih dahulu, lalu putar video lengkapnya.', 'Pindai kode QR dengan ponsel Anda untuk melihat', 'Klien PC', 'Rekomendasi', 'Recommended', 'Recommended for you', 'You may also like', 'You might also like', 'Yang mungkin Anda suka', 'Video terkait', 'Related videos', 'Related articles', 'Artikel terkait', 'Lihat juga'];
var genericDone = null;
function textOf(el){ return el.textContent || ''; }
function hasAppNag(el){
  var t = textOf(el);
  for(var i=0; i<PROMO_PHRASES.length; i++){
    if(t.indexOf(PROMO_PHRASES[i]) >= 0) return true;
  }
  return false;
}
function isDigits(s){
  if(!s || s.length === 0 || s.length > 3) return false;
  for(var i=0; i<s.length; i++){ var c = s.charCodeAt(i); if(c < 48 || c > 57) return false; }
  return true;
}
function isDurationToken(tok){
  var p = tok.split(':');
  if(p.length !== 2 && p.length !== 3) return false;
  for(var i=0; i<p.length; i++){ if(!isDigits(p[i])) return false; }
  return parseInt(p[p.length - 1], 10) < 60;
}
function hasDurationToken(t){
  var toks = (t || '').split(' ');
  for(var i=0; i<toks.length; i++){
    var tok = toks[i].split('|').join('').split(',').join('').trim();
    if(isDurationToken(tok)) return true;
  }
  return false;
}
function isBadUrl(u){
  var l = (u || '').toLowerCase();
  for(var i=0; i<AD_URL_PARTS.length; i++){ if(l.indexOf(AD_URL_PARTS[i]) >= 0) return true; }
  return false;
}
function normUrl(u){
  u = (u || '').trim();
  if(u.indexOf('//') === 0) u = location.protocol + u;
  return u;
}
function isVideoUrl(u){
  if(!u || u.indexOf('http') !== 0) return false;
  if(isBadUrl(u)) return false;
  if(u.indexOf('.m3u8') >= 0) return true;
  var base = u.split('?')[0].split('#')[0].toLowerCase();
  return base.indexOf('.mp4') === base.length - 4 || base.indexOf('.mov') === base.length - 4 || base.indexOf('.m4v') === base.length - 4;
}
function scanChunk(p, m3u8s, mp4s){
  p = normUrl(p);
  if(p.indexOf('http') !== 0) return;
  if(!isVideoUrl(p)) return;
  if(p.indexOf('.m3u8') >= 0){ if(m3u8s.indexOf(p) < 0) m3u8s.push(p); }
  else if(mp4s.indexOf(p) < 0) mp4s.push(p);
}
function collectStreamUrls(){
  var out = [];
  function add(u){ u = normUrl(u); if(!isVideoUrl(u)) return; if(out.indexOf(u) >= 0) return; out.push(u); }
  var metas = document.querySelectorAll('meta[property="og:video"], meta[property="og:video:url"], meta[property="og:video:secure_url"], meta[name="twitter:player:stream"]');
  for(var j=0; j<metas.length; j++) add(metas[j].getAttribute('content') || '');
  var m3u8s = [], mp4s = [];
  var scripts = document.querySelectorAll('script');
  for(var k=0; k<scripts.length; k++){
    var txt = scripts[k].textContent || '';
    if(!txt) continue;
    var c1 = txt.split('"');
    for(var a=0; a<c1.length; a++) scanChunk(c1[a], m3u8s, mp4s);
    var c2 = txt.split("'");
    for(var b=0; b<c2.length; b++) scanChunk(c2[b], m3u8s, mp4s);
  }
  for(var m=0; m<m3u8s.length; m++) add(m3u8s[m]);
  for(var n=0; n<mp4s.length; n++) add(mp4s[n]);
  return out;
}
function findGenericPreviewBox(){
  var els = document.querySelectorAll('div, section');
  var best = null;
  for(var i=0; i<els.length; i++){
    var el = els[i];
    if(el.querySelector('video')) continue;
    if(!hasDurationToken(textOf(el))) continue;
    var w = el.offsetWidth || 0, h = el.offsetHeight || 0;
    if(w < 240 || h < 100) continue;
    var t = textOf(el);
    var hasPoster = !!el.querySelector('img');
    var hasNag = hasAppNag(el);
    var hasPlay = t.indexOf('Play') >= 0 || t.indexOf('Putar') >= 0 || t.indexOf('▶') >= 0;
    if(!hasPoster && !hasNag && !hasPlay) continue;
    if(!best || (w * h) < (best.offsetWidth * best.offsetHeight)) best = el;
  }
  return best;
}
function injectGenericVideo(box, urls, idx){
  if(idx >= urls.length) return;
  var v = document.createElement('video');
  v.setAttribute('data-mdm-tb', '1');
  v.src = urls[idx];
  v.controls = true;
  v.playsInline = true;
  v.preload = 'metadata';
  v.style.cssText = 'position:absolute;top:0;left:0;width:100%;height:100%;object-fit:contain;background:#000;display:block;z-index:5;';
  if(box.style.position === '' || box.style.position === 'static') box.style.position = 'relative';
  box.appendChild(v);
  v.addEventListener('error', function(){
    if(!v.isConnected) return;
    if(v.parentNode) v.parentNode.removeChild(v);
    injectGenericVideo(box, urls, idx + 1);
  });
}
function tryInjectGeneric(){
  if(document.readyState !== 'complete') return;
  if(document.querySelector('video[data-mdm-tb="1"]')) return;
  var box = findGenericPreviewBox();
  if(!box){ genericDone = null; return; }
  if(genericDone === box) return;
  var urls = collectStreamUrls();
  if(!urls.length) return;
  genericDone = box;
  injectGenericVideo(box, urls, 0);
}
setInterval(tryInjectGeneric, 1000);
tryInjectGeneric();
})();
''';

/// Satu userscript: id stabil, nama tampil, deskripsi, saklar, dan
/// sumber JS-nya (dibangun dari [BrowserSettings] saat ini).
class Userscript {
  const Userscript({
    required this.id,
    required this.name,
    required this.description,
    required this.enabled,
    required this.source,
  });

  final String id;
  final String name;
  final String description;
  final bool enabled;
  final String Function(BrowserSettings settings) source;
}

/// Registry bawaan — urutan jalan: Gallery Unlock, AdBlock, timer bypass.
List<Userscript> defaultUserscripts(BrowserSettings settings) {
  return [
    Userscript(
      id: 'gallery-unlock',
      name: 'Gallery Unlock (Pick File)',
      description:
          'Buka galeri saat pilih foto, bukan kamera. Kompres foto '
          'sebelum dikirim (JPEG ±1600px, EXIF/lokasi dibuang).',
      enabled: settings.galleryUnlock,
      source: (s) =>
          buildGalleryUnlockScript(compress: s.compressPhotos),
    ),
    Userscript(
      id: 'adblock',
      name: 'AdBlock (sembunyikan elemen iklan)',
      description:
          'Sembunyikan elemen iklan di halaman. Mode WebView: sembunyikan '
          'elemen saja, bukan blokir jaringan.',
      enabled: settings.adBlock,
      source: (_) => adBlockScript,
    ),
    Userscript(
      id: 'timer-bypass',
      name: 'Lewati Timer',
      description:
          'Lewati hitung mundur dan tombol lanjut di halaman pemendek link.',
      enabled: settings.timerBypass,
      source: (s) => buildTimerBypassScript(
        mode: s.timerBypassMode.name,
        autoClickGetLink: s.autoClickGetLink,
      ),
    ),
    Userscript(
      id: 'terabox-cleanup',
      name: 'Bersihkan iklan Terabox',
      description:
          'Sembunyikan iklan/promo Terabox (hanya di host Terabox). '
          'Guard v1.1.12: wadah video/player tidak pernah disembunyikan.',
      enabled: settings.adBlock,
      source: (_) => teraboxCleanupScript,
    ),
    Userscript(
      id: 'terabox-share-button',
      name: 'Tombol "Unduh di MDM" (Terabox)',
      description:
          'Tombol melayang di halaman share Terabox — kirim link ke downloader.',
      enabled: true,
      source: (_) => teraboxShareButtonScript,
    ),
    Userscript(
      id: 'terabox-stream',
      name: 'Putar video Terabox di halaman',
      description:
          'Stream HLS video Terabox tanpa login (fallback baca state '
          'halaman bila API menolak share anonim).',
      enabled: true,
      source: (_) => teraboxStreamScript,
    ),
    Userscript(
      id: 'generic-stream',
      name: 'Putar pratinjau video (semua situs)',
      description:
          'Bila halaman menampilkan pratinjau video mati tapi sudah '
          'mengekspos URL stream (og:video atau .m3u8/.mp4 di script), '
          'injeksikan pemutar video di atas pratinjau.',
      enabled: true,
      source: (_) => genericStreamScript,
    ),
  ];
}
