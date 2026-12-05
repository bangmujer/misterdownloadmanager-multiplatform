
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
