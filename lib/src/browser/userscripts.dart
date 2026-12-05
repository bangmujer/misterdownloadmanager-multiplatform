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

/// Lewati timer — port pertama perilaku timer bypass MDM iOS.
///
/// Yang dilakukan (konservatif, supaya tidak salah klik):
/// - sembunyikan overlay hitung mundur yang menutupi halaman (guarded);
/// - klik sekali tombol "Skip"/"Lewati"/"Skip Ad" saat muncul;
/// - klik sekali tombol "Continue"/"Lanjutkan"/"Get Link" HANYA setelah
///   tidak ada lagi teks hitung mundur di halaman.
///
/// Catatan: skrip timer bypass iOS yang asli lebih spesifik per
/// penyedia short-link; versi ini akan disempurnakan setelah
/// diverifikasi melawan source iOS (lihat TODO di bawah).
// TODO(v0.2.1): samakan dengan skrip timer bypass iOS per penyedia
// (ouo.io, linkvertise, dkk.) — baca source iOS lalu perketat matcher.
const String timerBypassScript =
    _hideGuard +
    r'''
(function(){
if (window.__mdmTimerBypass) return;
window.__mdmTimerBypass = true;
var CLICKED = 'data-mdm-timer-clicked';
function isCountdownText(t){
  return /\b\d+\s*(detik|seconds?|sec)\b/i.test(t || '');
}
function sweep(){
  document.querySelectorAll('div, section, aside').forEach(function(el){
    try {
      if(!el || el.children.length > 3) return;
      var cs = window.getComputedStyle(el);
      if(cs.position !== 'fixed') return;
      var r = el.getBoundingClientRect();
      if(r.width < window.innerWidth * 0.8 || r.height < window.innerHeight * 0.5) return;
      if(isCountdownText(el.innerText)) __mdmHideEl(el);
    } catch(e){}
  });
  var bodyText = '';
  try { bodyText = document.body ? document.body.innerText || '' : ''; } catch(e){}
  var countdownGone = !isCountdownText(bodyText);
  document.querySelectorAll('button, a, input[type="button"]').forEach(function(el){
    try {
      if(el.hasAttribute(CLICKED)) return;
      if(el.disabled) return;
      var label = (el.innerText || el.value || '').trim();
      if(/^\s*(skip|lewati|skip ad)\s*$/i.test(label)){
        el.setAttribute(CLICKED, '1');
        el.click();
      } else if(countdownGone &&
        /^\s*(continue|lanjutkan|get link|lanjut)\s*$/i.test(label)){
        el.setAttribute(CLICKED, '1');
        el.click();
      }
    } catch(e){}
  });
}
var observer = new MutationObserver(function(){ sweep(); });
observer.observe(document.documentElement, {childList:true, subtree:true});
setInterval(sweep, 1000);
sweep();
})();
''';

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
      source: (_) => timerBypassScript,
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
  ];
}
