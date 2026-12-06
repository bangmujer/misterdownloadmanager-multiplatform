(function () {
  if (window.__mdmPinchZoomInstalled) return;
  window.__mdmPinchZoomInstalled = true;
  function fixViewport() {
    var metas = document.querySelectorAll('meta[name="viewport"]');
    for (var i = 0; i < metas.length; i++) {
      var content = metas[i].getAttribute('content') || '';
      var parts = content.split(',');
      var kept = [];
      for (var j = 0; j < parts.length; j++) {
        var p = parts[j].trim().toLowerCase();
        if (p.indexOf('user-scalable') === 0) continue;
        if (p.indexOf('maximum-scale') === 0) continue;
        if (p.indexOf('minimum-scale') === 0) continue;
        kept.push(parts[j].trim());
      }
      kept.push('maximum-scale=10');
      kept.push('user-scalable=yes');
      var next = kept.join(', ');
      if (next !== content) metas[i].setAttribute('content', next);
    }
  }
  fixViewport();
  function watch() {
    if (document.head) {
      var observer = new MutationObserver(function () { fixViewport(); });
      observer.observe(document.head, { childList: true, subtree: true, attributes: true, attributeFilter: ['content'] });
    } else {
      setTimeout(watch, 50);
    }
  }
  watch();
})();
