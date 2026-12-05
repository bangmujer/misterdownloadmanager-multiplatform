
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
