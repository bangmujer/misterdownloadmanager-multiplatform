
(function () {
  if (window.__mdmForensic) return;
  window.__mdmForensic = true;
  function post(ev) {
    try {
      MdmLog.postMessage(JSON.stringify(
        Object.assign({mdmForensic: true, t: Date.now()}, ev)));
    } catch (_) {}
  }
  function sniffJwt(s) {
    if (typeof s !== 'string') return null;
    var m = s.match(/[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+/);
    if (!m) return null;
    try {
      var parts = m[0].split('.');
      var b64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      while (b64.length % 4) b64 += '=';
      var payload = JSON.parse(atob(b64));
      return {token: m[0].slice(0, 24) + '…', payload: payload};
    } catch (_) { return null; }
  }
  // Nama cookie (bukan nilai) untuk diff forensik — best-effort: hanya
  // header Cookie eksplisit yang diset halaman; cookie otomatis browser
  // (HttpOnly) tidak terlihat dari JS.
  function cookieNamesOf(headers) {
    try {
      var c = '';
      if (headers) {
        if (typeof headers.forEach === 'function') {
          headers.forEach(function (v, k) { if (String(k).toLowerCase() === 'cookie') c = v; });
        } else if (headers instanceof Array) {
          headers.forEach(function (p) { if (String(p[0]).toLowerCase() === 'cookie') c = p[1]; });
        } else {
          c = headers['Cookie'] || headers['cookie'] || '';
        }
      }
      if (!c) return [];
      return String(c).split(';').map(function (p) { return p.split('=')[0].trim(); }).filter(function (n) { return n.length > 0; });
    } catch (_) { return []; }
  }
  function setCookieNamesOf(value) {
    try {
      if (!value) return [];
      var first = String(value).split(',')[0];
      var name = first.split('=')[0].trim();
      return name ? [name] : [];
    } catch (_) { return []; }
  }
  // ---- fetch ----
  var _fetch = window.fetch;
  if (_fetch) {
    window.fetch = function (input, init) {
      var url = typeof input === 'string' ? input : (input && input.url) || '';
      var method = (init && init.method) || (input && input.method) || 'GET';
      var start = performance.now();
      var auth = '';
      var cNames = [];
      try {
        if (init && init.headers) {
          if (init.headers.forEach) {
            init.headers.forEach(function (v, k) {
              if (String(k).toLowerCase() === 'authorization') auth = v;
            });
          } else {
            auth = init.headers['Authorization'] || init.headers['authorization'] || '';
          }
        }
        cNames = cookieNamesOf((init && init.headers) || (input && input.headers));
      } catch (_) {}
      var jwt = sniffJwt(auth || url);
      return _fetch.apply(this, arguments).then(function (res) {
        var scNames = [];
        try { scNames = setCookieNamesOf(res.headers.get('set-cookie')); } catch (_) {}
        post({kind: 'net', method: method, url: url, status: res.status,
          ms: Math.round(performance.now() - start),
          cookieNames: cNames, setCookieNames: scNames});
        if (jwt) post({kind: 'jwt', url: url, token: jwt.token, payload: jwt.payload});
        try {
          var ct = res.headers.get('content-type') || '';
          if (ct.indexOf('mpegurl') >= 0 || url.indexOf('.m3u8') >= 0) {
            res.clone().text().then(function (t) {
              var keys = (t.match(/#EXT-X-KEY[^\n]*/g) || []).slice(0, 5);
              var segs = (t.match(/\.ts(\?|"|$)/g) || []).length;
              post({kind: 'm3u8', url: url, keys: keys, segments: segs});
            }).catch(function () {});
          }
        } catch (_) {}
        return res;
      }).catch(function (e) {
        post({kind: 'net', method: method, url: url, status: 0,
          ms: Math.round(performance.now() - start),
          error: String((e && e.message) || e),
          cookieNames: cNames, setCookieNames: []});
        throw e;
      });
    };
  }
  // ---- XMLHttpRequest ----
  try {
    var _open = XMLHttpRequest.prototype.open;
    var _send = XMLHttpRequest.prototype.send;
    XMLHttpRequest.prototype.open = function (method, url) {
      this.__mdm = {method: method, url: url, start: 0};
      return _open.apply(this, arguments);
    };
    XMLHttpRequest.prototype.send = function (body) {
      var x = this;
      var meta = x.__mdm || {};
      meta.start = performance.now();
      var done = function () {
        var cn = [];
        try { cn = cookieNamesOf(x.__mdmFReqHeaders); } catch (_) {}
        var scn = [];
        try { scn = setCookieNamesOf(x.getResponseHeader('Set-Cookie')); } catch (_) {}
        post({kind: 'net', method: meta.method || '?', url: meta.url || '',
          status: x.status, ms: Math.round(performance.now() - meta.start),
          cookieNames: cn, setCookieNames: scn});
      };
      x.addEventListener('load', done);
      x.addEventListener('error', done);
      return _send.apply(this, arguments);
    };
  } catch (_) {}
  // ---- WebSocket (konstruktor diganti, prototipe dipertahankan supaya
  // instanceof + konstanta tetap benar) ----
  try {
    var _WS = window.WebSocket;
    if (_WS) {
      var Wrapped = function (url, protocols) {
        var ws = protocols ? new _WS(url, protocols) : new _WS(url);
        post({kind: 'ws', url: String(url), event: 'created'});
        ws.addEventListener('open', function () {
          post({kind: 'ws', url: String(url), event: 'open'});
        });
        ws.addEventListener('message', function (e) {
          var d = typeof e.data === 'string' ? e.data
            : '[' + ((e.data && e.data.constructor)
              ? e.data.constructor.name : typeof e.data) + ']';
          post({kind: 'ws', url: String(url), event: 'message',
            data: d.slice(0, 300)});
        });
        ws.addEventListener('close', function () {
          post({kind: 'ws', url: String(url), event: 'close'});
        });
        var _s = ws.send.bind(ws);
        ws.send = function (data) {
          post({kind: 'ws', url: String(url), event: 'send',
            data: String(data).slice(0, 300)});
          return _s(data);
        };
        return ws;
      };
      Wrapped.prototype = _WS.prototype;
      Wrapped.CONNECTING = _WS.CONNECTING;
      Wrapped.OPEN = _WS.OPEN;
      Wrapped.CLOSING = _WS.CLOSING;
      Wrapped.CLOSED = _WS.CLOSED;
      window.WebSocket = Wrapped;
    }
  } catch (_) {}
  // ---- crypto.subtle (hanya nama operasi + algoritma) ----
  try {
    var subtle = window.crypto && window.crypto.subtle;
    if (subtle) {
      ['digest', 'encrypt', 'decrypt', 'importKey', 'generateKey',
       'sign', 'verify'].forEach(function (name) {
        var orig = subtle[name];
        if (!orig) return;
        subtle[name] = function () {
          var alg = arguments[0];
          post({kind: 'crypto', op: name,
            alg: (alg && alg.name) || String(alg)});
          return orig.apply(this, arguments);
        };
      });
    }
  } catch (_) {}
  // ---- EME (DRM) ----
  try {
    document.addEventListener('encrypted', function (e) {
      post({kind: 'eme', event: 'encrypted',
        initDataType: e.initDataType || ''});
    }, true);
    if (navigator.requestMediaKeySystemAccess) {
      var _rms = navigator.requestMediaKeySystemAccess.bind(navigator);
      navigator.requestMediaKeySystemAccess = function (ks, cfg) {
        post({kind: 'eme', event: 'requestMediaKeySystemAccess',
          keySystem: ks});
        return _rms(ks, cfg);
      };
    }
  } catch (_) {}
})();
