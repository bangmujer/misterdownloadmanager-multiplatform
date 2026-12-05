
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
