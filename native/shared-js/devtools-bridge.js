/* DevTools bridge (port iOS DevToolsBridge.script, Batch C v0.7.0).
 * Dipasang di setiap halaman (document start): membungkus console +
 * fetch/XHR dan melaporkannya lewat channel MdmDevTools.
 * Pesan: {kind:'console', level, text} / {kind:'network', method, url,
 * status, duration, reqHeaders, reqBody, resHeaders, resBody, mime} /
 * {kind:'inspect', tag, id, classes, text, html, rect, style}.
 * Penjaga window.__mdmDevToolsInstalled mencegah bungkus ganda saat
 * skrip diinjeksikan ulang (navigasi / reload). */
(function () {
  if (window.__mdmDevToolsInstalled) return;
  window.__mdmDevToolsInstalled = true;
  function post(msg) {
    try { window.MdmDevTools.postMessage(JSON.stringify(msg)); } catch (e) {}
  }
  function fmt(a) {
    try {
      if (typeof a === 'string') return a;
      if (a instanceof Error) return a.stack || String(a);
      return JSON.stringify(a);
    } catch (e) { try { return String(a); } catch (e2) { return '[object]'; } }
  }
  ['log', 'info', 'warn', 'error', 'debug'].forEach(function (level) {
    var orig = console[level];
    console[level] = function () {
      var args = Array.prototype.slice.call(arguments).map(fmt);
      post({ kind: 'console', level: level, text: args.join(' ') });
      return orig.apply(console, arguments);
    };
  });
  window.addEventListener('error', function (e) {
    post({ kind: 'console', level: 'error', text: (e.message || 'Script error') + (e.filename ? ' @ ' + e.filename + ':' + e.lineno : '') });
  });
  window.addEventListener('unhandledrejection', function (e) {
    post({ kind: 'console', level: 'error', text: 'Unhandled rejection: ' + fmt(e.reason) });
  });
  var origFetch = window.fetch;
  window.fetch = function () {
    var url = '', method = 'GET', reqHeaders = {}, reqBody = '';
    try {
      var input = arguments[0];
      url = (typeof input === 'string') ? input : (input && input.url) || '';
      var opts = arguments[1] || {};
      method = opts.method || (input && input.method) || 'GET';
      if (opts.headers) {
        if (typeof opts.headers.forEach === 'function') { opts.headers.forEach(function (v, k) { reqHeaders[k] = v; }); }
        else if (opts.headers instanceof Array) { opts.headers.forEach(function (p) { reqHeaders[p[0]] = p[1]; }); }
        else { for (var hk in opts.headers) { reqHeaders[hk] = opts.headers[hk]; } }
      }
      if (input && input.headers && typeof input.headers.forEach === 'function') {
        input.headers.forEach(function (v, k) { if (!(k in reqHeaders)) reqHeaders[k] = v; });
      }
      if (opts.body) { reqBody = String(opts.body).slice(0, 4000); }
      else if (input && input.body) { try { reqBody = String(input.body).slice(0, 4000); } catch (e0) {} }
    } catch (e) {}
    var start = performance.now();
    function send(resStatus, resHeaders, resBody, mime) {
      post({ kind: 'network', method: method, url: String(url), status: resStatus, duration: Math.round(performance.now() - start), reqHeaders: reqHeaders, reqBody: reqBody, resHeaders: resHeaders || {}, resBody: resBody || '', mime: mime || '' });
    }
    return origFetch.apply(this, arguments).then(function (res) {
      var h = {};
      try { res.headers.forEach(function (v, k) { h[k] = v; }); } catch (e2) {}
      var mime = '';
      try { mime = res.headers.get('content-type') || ''; } catch (e3) {}
      var done = false;
      try {
        var p = res.clone().text();
        if (p && p.then) {
          p.then(function (t) { if (!done) { done = true; send(res.status, h, String(t).slice(0, 20000), mime); } })
            .catch(function () { if (!done) { done = true; send(res.status, h, '', mime); } });
        }
      } catch (e4) {}
      if (!done) { setTimeout(function () { if (!done) { done = true; send(res.status, h, '', mime); } }, 1500); }
      return res;
    }).catch(function (err) {
      send(0, {}, '', '');
      throw err;
    });
  };
  var origOpen = XMLHttpRequest.prototype.open;
  var origSend = XMLHttpRequest.prototype.send;
  var origSetHeader = XMLHttpRequest.prototype.setRequestHeader;
  XMLHttpRequest.prototype.setRequestHeader = function (k, v) {
    try { this.__mdmReqHeaders = this.__mdmReqHeaders || {}; this.__mdmReqHeaders[k] = v; } catch (e) {}
    return origSetHeader.apply(this, arguments);
  };
  XMLHttpRequest.prototype.open = function (method, url) {
    this.__mdmMethod = method; this.__mdmURL = url;
    return origOpen.apply(this, arguments);
  };
  XMLHttpRequest.prototype.send = function (body) {
    var xhr = this, start = performance.now();
    try { xhr.__mdmReqBody = (typeof body === 'string') ? body.slice(0, 4000) : (body ? '[binary]' : ''); } catch (e) {}
    function done() {
      var resHeaders = {};
      try {
        var raw = xhr.getAllResponseHeaders() || '';
        raw.split('\r\n').forEach(function (line) {
          var i = line.indexOf(':');
          if (i > 0) resHeaders[line.slice(0, i).trim()] = line.slice(i + 1).trim();
        });
      } catch (e2) {}
      var resBody = '';
      try { resBody = String(xhr.responseText || '').slice(0, 20000); } catch (e3) {}
      var mime = '';
      try { mime = xhr.getResponseHeader('Content-Type') || ''; } catch (e4) {}
      post({ kind: 'network', method: xhr.__mdmMethod || 'GET', url: String(xhr.__mdmURL || ''), status: xhr.status || 0, duration: Math.round(performance.now() - start), reqHeaders: xhr.__mdmReqHeaders || {}, reqBody: xhr.__mdmReqBody || '', resHeaders: resHeaders, resBody: resBody, mime: mime });
    }
    xhr.addEventListener('load', done);
    xhr.addEventListener('error', done);
    return origSend.apply(this, arguments);
  };
})();
