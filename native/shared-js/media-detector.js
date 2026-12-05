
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
