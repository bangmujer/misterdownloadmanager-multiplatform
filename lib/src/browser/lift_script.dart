/// Port skrip lift + guard MDM iOS (bottomBarLiftScript) ke WebView Flutter.
///
/// Sumber: `Sources/Browser/Browser.swift` (main, head 393788d — v1.1.11),
/// diverifikasi langsung dari source 2026-12-05; `collapseEmptyGaps`
/// diverifikasi dari tag v1.1.14 (Browser.swift 11.203 baris).
///
/// Yang di-port persis (logika sama, nama fungsi sama):
/// - `isDockedSheet` (v1.1.11) — dialog yang nempel di bawah viewport
///   (DIALOG / role dialog/alertdialog / aria-modal=true, terlihat,
///   tinggi >= 80px & < 0.9*vh, lebar >= 40, bottom >= vh-8) TIDAK
///   pernah diangkat; isinya dibantu `padDrawer` (padding-bottom =
///   tinggi chrome + 24), bukan dengan menggeser panel.
/// - `isBottomBar` / `isBottomSheet` / `isOccludedDialog` — ketiganya
///   mengecualikan docked sheet (v1.1.11).
/// - `isBottomBar` menolak bar kosong (tanpa konten terlihat) — guard
///   MediaFire v1.1.10: slot iklan kosong jangan diangkat.
/// - `hideEl` guard umum (v1.1.10 + v1.1.12): JANGAN sembunyikan isi
///   dialog, HEADER/NAV/MAIN/BODY/HTML, role banner/navigation/main,
///   wadah root SPA (id app/root/__next/__nuxt/main), elemen injeksi
///   MDM sendiri (id `mdm-*`), anak langsung wadah root, wadah video/
///   player (tag/class/id berisi video/player, tautan surl=, teks
///   berekstensi video), wadah berisi teks > 500 karakter atau
///   postingan asli (guard Terabox + Reddit).
/// - `collapseEmptyGaps` (v1.1.14) — wadah tinggi yang benar-benar
///   kosong (tanpa teks terlihat, tanpa media/kontrol/tautan) dilipat
///   setelah terlihat kosong 2 sweep berturut-turut (interval 1 detik),
///   supaya footer naik (mis. COMPANY di MediaFire); root aplikasi,
///   wadah video/player, dan elemen berisi konten tidak pernah dilipat.
/// - `padDrawer` (px + 24) + `restoreDrawerPad`.
///
/// Yang disederhanakan (perbedaan platform, dicatat jujur):
/// - iOS memakai hit-test dari tepi bawah + pelacakan z-index; port ini
///   memakai pemindaian DOM (throttle via MutationObserver + rAF).
///   Aturannya sama, cara menemukannya beda.
/// - `cssRect` iOS menyesuaikan zoom halaman; port ini memakai
///   getBoundingClientRect mentah.
/// - Tinggi chrome bukan 120px (iOS) melainkan tinggi chrome Flutter
///   (64 penuh / 44 pil) — diteruskan lewat `__mdmLift(px)`.
library;

/// Skrip lift + guard. `__CHROME_HEIGHT__` diganti tinggi chrome (px)
/// oleh [buildLiftScript]. Dijalankan sekali per halaman; `scan()`
/// jalan ulang tiap mutasi DOM (throttle rAF).
const String _liftTemplate = r'''
(function(){
if (window.__mdmLift) return;
var CHROME = __CHROME_HEIGHT__;
var DRAWER_PAD = 'data-mdm-drawer-pad';
var DRAWER_PAD_TARGET = 'data-mdm-pad-target';
var ORIG_PAD_BOTTOM = 'data-mdm-orig-pad-bottom';
var LIFTED = 'data-mdm-lifted';

function cssRect(el){
  try {
    var r = el.getBoundingClientRect();
    return {top:r.top, bottom:r.bottom, left:r.left, right:r.right,
            width:r.width, height:r.height};
  } catch(e){
    return {top:0, bottom:0, left:0, right:0, width:0, height:0};
  }
}
function isVisible(el){
  var cs = window.getComputedStyle(el);
  return cs.display !== 'none' && cs.visibility !== 'hidden';
}
function textLen(el){
  try { return (el.innerText || el.textContent || '').length; }
  catch(e){ return 0; }
}
function hasRealPost(el){
  try {
    return !!el.querySelector(
      'shreddit-post, [data-testid="post-container"], article');
  } catch(e){ return false; }
}
function textOf(el){
  try { return el.innerText || el.textContent || ''; }
  catch(e){ return ''; }
}
function hasVideoExt(t){
  return /\.(mp4|webm|mov|mkv|m3u8|mp3|m4a)($|\?)/i.test(t || '');
}
function inDialog(el){
  var n = el;
  while(n){
    if(!n.tagName) return false;
    if(n.tagName.toUpperCase() === 'DIALOG') return true;
    if(n.getAttribute && (n.getAttribute('role') || '') === 'dialog') return true;
    n = n.parentElement;
  }
  return false;
}
function hideEl(el){
  if(!(el instanceof HTMLElement)) return false;
  if(el.style.display === 'none') return false;
  if(inDialog(el)) return false;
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
    if(hasVideoExt(textOf(el))) return false;
  } catch(eV){}
  // Pengaman daftar (v1.1.13): wadah berisi konten interaktif
  // tidak boleh disembunyikan. Di halaman daftar Terabox, mode
  // pilih me-render ulang daftar; sweep bisa menangkap wadahnya
  // selagi teksnya masih sedikit dan halaman jadi kosong. Daftar
  // selalu berisi input (checkbox) dan puluhan turunan —
  // kartu promo/iklan tidak.
  try {
    if(el.querySelector && el.querySelector('input, form, select, textarea')) return false;
    if(el.querySelectorAll && el.querySelectorAll('*').length > 40) return false;
  } catch(eL){}
  if(textLen(el) > 500) return false;
  if(hasRealPost(el)) return false;
  el.style.display = 'none';
  return true;
}
function visibleContentBottom(el){
  var best = -Infinity;
  var walker = document.createTreeWalker(el, NodeFilter.SHOW_ELEMENT, null);
  var node;
  while (node = walker.nextNode()) {
    if(!isVisible(node)) continue;
    var tag = (node.tagName || '').toUpperCase();
    var hasText = node.childNodes.length===1 &&
      node.childNodes[0].nodeType===3 &&
      (node.textContent || '').trim().length > 0;
    if(tag==='IMG' || tag==='VIDEO' || tag==='SVG' || hasText){
      var r = cssRect(node);
      if(r.height>0 && r.width>0 && r.bottom>best) best = r.bottom;
    }
  }
  return best;
}
function isDialogOrNotice(el){
  var role = (el.getAttribute('role') || '').toLowerCase();
  return role==='dialog' || role==='alertdialog' || role==='alert' ||
    role==='status' || el.getAttribute('aria-modal')==='true' ||
    (el.tagName || '').toUpperCase()==='DIALOG';
}
function isDockedSheet(el){
  if(!(el instanceof HTMLElement)) return false;
  var cs = window.getComputedStyle(el);
  if(cs.display==='none' || cs.visibility==='hidden') return false;
  var tag = (el.tagName || '').toUpperCase();
  var role = (el.getAttribute && (el.getAttribute('role') || '').toLowerCase()) || '';
  var isDialog = tag==='DIALOG' || role==='dialog' || role==='alertdialog' ||
    (el.getAttribute && el.getAttribute('aria-modal')==='true');
  if(!isDialog) return false;
  var vh = window.innerHeight;
  var r = cssRect(el);
  if(r.height < 80 || r.height >= vh * 0.9 || r.width < 40) return false;
  if(r.bottom < vh - 8) return false;
  return true;
}
function rectIsBar(r, vh, px, slack){
  return r.height > 0 && r.height <= px + slack &&
    r.bottom >= vh - px - slack && r.bottom <= vh + 70;
}
function isShellBar(el){
  var pos = window.getComputedStyle(el).position;
  return pos==='fixed' || pos==='sticky';
}
function isBottomBar(el, px, slack){
  if(!(el instanceof HTMLElement)) return false;
  if(!isVisible(el)) return false;
  if(!rectIsBar(cssRect(el), window.innerHeight, px, slack)) return false;
  if(isDialogOrNotice(el)) return false;
  if(isDockedSheet(el)) return false;
  var pos = window.getComputedStyle(el).position;
  if(pos==='fixed' || pos==='sticky' || pos==='absolute'){
    if(visibleContentBottom(el) === -Infinity) return false;
    return true;
  }
  return isShellBar(el);
}
function isBottomSheet(el, px){
  if(!(el instanceof HTMLElement)) return false;
  if(!isVisible(el)) return false;
  var pos = window.getComputedStyle(el).position;
  if(pos!=='fixed' && pos!=='sticky' && pos!=='absolute') return false;
  if(isDockedSheet(el)) return false;
  var r = cssRect(el);
  var vh = window.innerHeight;
  if(r.height <= vh * 0.45 || r.height > vh * 0.92) return false;
  if(r.width < 40) return false;
  if(Math.abs(r.bottom - vh) <= 70) return true;
  return false;
}
function isOccludedDialog(el, px){
  if(!(el instanceof HTMLElement)) return false;
  if(!isVisible(el)) return false;
  if(el.querySelector('input[type="password"]')) return false;
  var vh = window.innerHeight;
  var vw = window.innerWidth;
  var r = cssRect(el);
  if(r.height <= 0 || r.width < 40) return false;
  if(r.height >= vh * 0.95 && r.width >= vw * 0.95) return false;
  if(r.top <= 8 && r.height >= vh * 0.9) return false;
  if(isDockedSheet(el)) return false;
  if(r.top >= vh || r.bottom <= 0) return false;
  var occludeLine = vh - px - 8;
  if(r.bottom <= occludeLine || r.bottom > vh + 70) return false;
  var role = (el.getAttribute('role') || '').toLowerCase();
  var modalRole = role==='dialog' || role==='alertdialog' || role==='alert' ||
    el.getAttribute('aria-modal')==='true';
  var pos = window.getComputedStyle(el).position;
  var selfAnchored = pos==='fixed' || pos==='sticky' || pos==='absolute';
  var overlayAncestor = false;
  var node = el.parentElement;
  var depth = 0;
  while(node && depth < 5){
    if(window.getComputedStyle(node).position==='fixed'){
      overlayAncestor = true;
      break;
    }
    node = node.parentElement;
    depth++;
  }
  if(!modalRole && !selfAnchored && !overlayAncestor) return false;
  return true;
}
function drawerScrollTarget(el){
  var cands = [el].concat(Array.prototype.slice.call(el.querySelectorAll('*')));
  for(var i=0; i<cands.length; i++){
    var n = cands[i];
    if(n.scrollHeight > n.clientHeight + 8) return n;
  }
  return el;
}
function padDrawer(el, px){
  var target = drawerScrollTarget(el);
  if(!target) return 0;
  var pad = Math.max(0, px + 24);
  if(!target.hasAttribute(ORIG_PAD_BOTTOM)){
    target.setAttribute(ORIG_PAD_BOTTOM, target.style.paddingBottom || '');
  }
  target.style.paddingBottom = pad + 'px';
  target.setAttribute(DRAWER_PAD_TARGET, '1');
  el.setAttribute(DRAWER_PAD, String(pad));
  return pad;
}
function restoreDrawerPad(el){
  var t = null;
  if(el.hasAttribute(DRAWER_PAD_TARGET)) t = el;
  else {
    try { t = el.querySelector('[' + DRAWER_PAD_TARGET + ']'); }
    catch(e){ t = null; }
  }
  if(t){
    t.style.paddingBottom = t.getAttribute(ORIG_PAD_BOTTOM) || '';
    t.removeAttribute(ORIG_PAD_BOTTOM);
    t.removeAttribute(DRAWER_PAD_TARGET);
  }
  el.removeAttribute(DRAWER_PAD);
}
function liftEl(el, px){
  el.style.bottom = px + 'px';
  el.setAttribute(LIFTED, String(px));
}
function releaseEl(el){
  el.style.bottom = '';
  el.removeAttribute(LIFTED);
  restoreDrawerPad(el);
}
function scan(){
  var px = CHROME;
  var all = document.querySelectorAll('body *');
  for(var i=0; i<all.length; i++){
    var el = all[i];
    if(isDockedSheet(el)){
      if(el.getAttribute(DRAWER_PAD) !== String(px + 24)) padDrawer(el, px);
      continue;
    }
    if(isBottomBar(el, px, 8) || isBottomSheet(el, px) ||
       isOccludedDialog(el, px)){
      if(el.getAttribute(LIFTED) !== String(px)) liftEl(el, px);
    } else if(el.hasAttribute(LIFTED)){
      releaseEl(el);
    }
  }
}
var scheduled = false;
function scheduleScan(){
  if(scheduled) return;
  scheduled = true;
  requestAnimationFrame(function(){ scheduled = false; scan(); });
}
// Lipat ruang kosong (v1.1.14, semua web): wadah tinggi yang
// benar-benar kosong (tanpa teks terlihat, tanpa media/kontrol/
// tautan) menahan tinggi halaman - biasanya slot iklan yang
// gagal muat - sehingga footer (mis. COMPANY di MediaFire)
// terdorong jauh ke bawah. Dilipat hanya setelah terlihat
// kosong 2 sweep berturut-turut (konten telat ~1 detik aman).
function collapseEmptyGaps(){
  try {
    var els = document.querySelectorAll('div, section, article, aside');
    for(var i=0; i<els.length; i++){
      var el = els[i];
      if(!el.isConnected || el.style.display === 'none') continue;
      var tag = (el.tagName || '').toUpperCase();
      if(tag === 'MAIN' || tag === 'HEADER' || tag === 'NAV' || tag === 'FOOTER') continue;
      var eid = (el.id || '').toLowerCase();
      if(eid === 'app' || eid === 'root' || eid === '__next' || eid === '__nuxt' || eid === 'main') continue;
      if((el.id || '').indexOf('mdm-') === 0) continue;
      try {
        var par = el.parentElement;
        if(par){ var pid = (par.id || '').toLowerCase(); if(pid === 'app' || pid === 'root' || pid === '__next' || pid === '__nuxt' || pid === 'main') continue; }
      } catch(eP){}
      var r = el.getBoundingClientRect();
      if(r.height < 200 || r.width < 200) continue;
      var t = textOf(el).trim();
      if(t.length > 0) continue;
      if(el.querySelector('img, video, iframe, input, button, select, textarea, a[href], canvas')) continue;
      var ecn = (typeof el.className === 'string' ? el.className : '').toLowerCase();
      if(ecn.indexOf('video') >= 0 || ecn.indexOf('player') >= 0) continue;
      var svgs = el.querySelectorAll('svg');
      var bigSvg = false;
      for(var s=0; s<svgs.length; s++){ try { if(svgs[s].getBoundingClientRect().height > 50){ bigSvg = true; break; } } catch(eS){} }
      if(bigSvg) continue;
      if(el.getAttribute('data-mdm-empty') === '1'){
        el.style.display = 'none';
        el.removeAttribute('data-mdm-empty');
      } else {
        el.setAttribute('data-mdm-empty', '1');
      }
    }
  } catch(e){}
}
var observer = new MutationObserver(function(){ scheduleScan(); });
observer.observe(document.documentElement, {
  childList:true, subtree:true,
  attributes:true, attributeFilter:['style','class']
});
window.__mdmLift = function(px){ CHROME = px; scan(); };
window.__mdmLiftHide = function(sel){
  try {
    var el = document.querySelector(sel);
    return el ? hideEl(el) : false;
  } catch(e){ return false; }
};
scan();
collapseEmptyGaps();
setInterval(collapseEmptyGaps, 1000);
})();
''';

/// Skrip lift + guard untuk halaman ini. [chromeHeightPx] = tinggi chrome
/// bawah Flutter saat ini (64 penuh / 44 pil).
String buildLiftScript({required double chromeHeightPx}) {
  return _liftTemplate.replaceFirst(
    '__CHROME_HEIGHT__',
    chromeHeightPx.toStringAsFixed(0),
  );
}

/// Userscript Gallery Unlock (port `galleryUnlockSource` MDM iOS v5).
///
/// iOS: mencegat `.click()` pada `input[type=file]` supaya galeri foto
/// terbuka, bukan kamera; toggle "Buka galeri saat pilih foto" +
/// "Kompres foto sebelum dikirim" (JPEG ±1600px, EXIF/lokasi dibuang).
///
/// Port Flutter (dicatat jujur): pemilih file WebView ditangani OS,
/// bukan Dart — skrip ini memaksa `accept="image/*"` pada semua input
/// file supaya pemilih galeri yang ditawarkan, dan mencegat klik
/// programatik agar lewat klik asli. Kompresi diterapkan di jalur
/// MDM sendiri yang memegang file (pemilih lampiran AI), bukan di
/// pemilih WebView.
const String _galleryUnlockTemplate = r'''
(function(){
if (window.__mdmGalleryUnlock) return;
window.__mdmGalleryUnlock = true;
var COMPRESS = __COMPRESS__;
function forceImageAccept(input){
  try {
    if(!input.getAttribute('accept')) input.setAttribute('accept', 'image/*');
  } catch(e){}
}
document.querySelectorAll('input[type="file"]').forEach(forceImageAccept);
var observer = new MutationObserver(function(muts){
  muts.forEach(function(m){
    m.addedNodes.forEach(function(n){
      if(n instanceof HTMLInputElement && n.type === 'file') forceImageAccept(n);
      else if(n instanceof HTMLElement){
        n.querySelectorAll('input[type="file"]').forEach(forceImageAccept);
      }
    });
  });
});
observer.observe(document.documentElement, {childList:true, subtree:true});
var origClick = HTMLInputElement.prototype.click;
HTMLInputElement.prototype.click = function(){
  if(this.type === 'file'){
    forceImageAccept(this);
    window.__mdmGalleryUnlockCompress = COMPRESS;
  }
  return origClick.call(this);
};
})();
''';

/// Skrip Gallery Unlock. [compress] = foto dikompres sebelum dikirim
/// (diterapkan di jalur MDM yang memegang file; lihat catatan di atas).
String buildGalleryUnlockScript({required bool compress}) {
  return _galleryUnlockTemplate.replaceFirst(
    '__COMPRESS__',
    compress ? 'true' : 'false',
  );
}

/// Detektor media halaman (port media detector MDM iOS, disederhanakan):
/// kumpulkan `<video>` / `<audio>` + tautan file media, kirim lewat
/// channel `MdmMedia` sebagai JSON `{type, url}`.
const String mediaDetectorScript = r'''
(function(){
if (window.__mdmMediaDetector) return;
window.__mdmMediaDetector = true;
function post(type, url){
  if(!url) return;
  try {
    MdmMedia.postMessage(JSON.stringify({type:type, url:url}));
  } catch(e){}
}
function scan(){
  document.querySelectorAll('video[src], audio[src]').forEach(function(n){
    post(n.tagName.toLowerCase(), n.currentSrc || n.src);
  });
  document.querySelectorAll('video source[src], audio source[src]').forEach(function(n){
    post('source', n.src);
  });
  document.querySelectorAll('a[href]').forEach(function(a){
    var h = a.href || '';
    if(/\.(mp4|webm|mov|mkv|mp3|m4a|wav|flac)($|\?)/i.test(h)) post('link', h);
  });
}
var observer = new MutationObserver(function(){ scan(); });
observer.observe(document.documentElement, {childList:true, subtree:true});
scan();
})();
''';
