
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
    btn.textContent = 'Unduh di MJR Browser';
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
