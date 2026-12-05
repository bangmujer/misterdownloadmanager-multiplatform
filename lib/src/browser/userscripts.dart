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
  ];
}
