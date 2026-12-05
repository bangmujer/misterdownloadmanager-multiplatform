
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
