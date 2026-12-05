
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
