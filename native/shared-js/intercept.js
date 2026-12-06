/* Intercept & breakpoint (port iOS WebForensics intercept engine,
 * Batch D v0.7.0). Dipasang SEBELUM forensic-recorder.js supaya perekam
 * membungkus fetch/XHR yang sudah di-intercept dan mencatat request
 * finalnya. Skrip ini TIDAK mencatat event net sendiri — hanya:
 *  - aturan intercept (block / ganti URL / set header / ganti body /
 *    ganti respons fetch) → post {kind:'intercept'} sebagai pemberitahuan
 *  - breakpoint → jeda request sampai native resolve (60 dtk auto-lanjut)
 *    lewat window.__mdmBreakpointResolve(id, action, newUrl, newHeaders,
 *    newBody) → post {kind:'breakpoint', bpId, ...}
 * Rules datang dari native: window.__mdmInterceptRules (array JSON) +
 * window.__mdmInterceptOn (master switch). Hanya fetch/XHR yang bisa
 * di-intercept — navigasi, gambar, skrip, dan WebSocket tidak lewat sini.
 * Request di awal load (sebelum skrip terpasang) tidak kena aturan. */
(function () {
  if (window.__mdmIntercept) return;
  window.__mdmIntercept = true;
  function post(ev) {
    try {
      MdmLog.postMessage(JSON.stringify(
        Object.assign({ mdmForensic: true, t: Date.now() }, ev)));
    } catch (e) {}
  }
  function readHeaders(input, opts) {
    var h = {};
    try {
      if (opts && opts.headers) {
        if (typeof opts.headers.forEach === 'function') { opts.headers.forEach(function (v, k) { h[k] = v; }); }
        else if (opts.headers instanceof Array) { opts.headers.forEach(function (p) { h[p[0]] = p[1]; }); }
        else { for (var hk in opts.headers) { h[hk] = opts.headers[hk]; } }
      }
      if (input && input.headers && typeof input.headers.forEach === 'function') {
        input.headers.forEach(function (v, k) { if (!(k in h)) h[k] = v; });
      }
    } catch (e) {}
    return h;
  }
  function shortStr(b, n) {
    try { return (typeof b === 'string') ? String(b).slice(0, n) : (b ? '[binary]' : ''); } catch (e) { return ''; }
  }
  var bpSeq = 0;
  var bpPending = {};
  var bpPendingXHR = {};
  function findRule(url, method, kind) {
    try {
      if (!window.__mdmInterceptOn || !window.__mdmInterceptRules) return null;
      for (var r = 0; r < window.__mdmInterceptRules.length; r++) {
        var rule = window.__mdmInterceptRules[r];
        if (!rule.enabled || rule.mode !== kind) continue;
        if (String(url).indexOf(rule.match) !== -1) return rule;
      }
    } catch (e) {}
    return null;
  }
  function applyInterceptRule(rule, url, method, headers, body) {
    var out = { url: url, method: method, headers: headers, body: body, blocked: false, changed: [], changedHeader: null };
    try {
      if (rule.action === 'block') { out.blocked = true; return out; }
      if (rule.action === 'replaceURL' && rule.value) { out.url = rule.value; out.changed.push('URL diganti'); }
      if (rule.action === 'setHeader' && rule.header) {
        var nh = {};
        for (var k in headers) { nh[k] = headers[k]; }
        nh[rule.header] = rule.value || '';
        out.headers = nh;
        out.changedHeader = { name: rule.header, value: rule.value || '' };
        out.changed.push('header ' + rule.header + ' diset');
      }
      if (rule.action === 'replaceBody' && rule.value !== undefined && rule.value !== null) { out.body = rule.value; out.changed.push('body diganti'); }
      if (rule.action === 'replaceResponse') { out.changed.push('respons diganti (fetch saja)'); }
    } catch (e) {}
    return out;
  }
  function breakpointFetch(rule, url, method, headers, rawBody, dispBody) {
    var id = 'bp' + (++bpSeq) + '_' + Date.now();
    return new Promise(function (resolve, reject) {
      bpPending[id] = { resolve: resolve, reject: reject, rule: rule, url: url, method: method, headers: headers, body: rawBody };
      post({ kind: 'breakpoint', bpId: id, method: method, url: String(url), reqHeaders: headers, reqBody: dispBody, message: rule.name });
      setTimeout(function () {
        if (bpPending[id]) { delete bpPending[id]; resolve({ url: url, method: method, headers: headers, body: rawBody }); }
      }, 60000);
    });
  }
  function resolveXHRBreakpoint(id, action, newUrl, newHeaders, newBody) {
    var p = bpPendingXHR[id];
    if (!p) return;
    delete bpPendingXHR[id];
    if (action === 'cancel') {
      try { p.xhr.dispatchEvent(new Event('error')); } catch (e) {}
      return;
    }
    try {
      if (newUrl) { origOpen.call(p.xhr, p.xhr.__mdmFMethod || 'GET', newUrl); p.xhr.__mdmFURL = newUrl; }
      if (newHeaders) {
        p.xhr.__mdmFReqHeaders = p.xhr.__mdmFReqHeaders || {};
        for (var hk in newHeaders) { origSetHeader.call(p.xhr, hk, newHeaders[hk]); p.xhr.__mdmFReqHeaders[hk] = newHeaders[hk]; }
      }
      origSend.call(p.xhr, (newBody === undefined || newBody === null) ? p.body : newBody);
    } catch (e) {}
  }
  window.__mdmBreakpointResolve = function (id, action, newUrl, newHeaders, newBody) {
    var p = bpPending[id];
    if (p) {
      delete bpPending[id];
      if (action === 'cancel') { p.reject(new Error('Cancelled by breakpoint')); return; }
      p.resolve({ url: newUrl || p.url, method: p.method, headers: newHeaders || p.headers, body: (newBody === undefined || newBody === null) ? p.body : newBody });
      return;
    }
    resolveXHRBreakpoint(id, action, newUrl, newHeaders, newBody);
  };
  // ---- fetch ----
  var origFetch = window.fetch;
  if (origFetch) {
    window.fetch = function () {
      var url = '', method = 'GET', reqHeaders = {}, origBody = '';
      try {
        var input = arguments[0];
        url = (typeof input === 'string') ? input : (input && input.url) || '';
        var opts = arguments[1] || {};
        method = opts.method || (input && input.method) || 'GET';
        reqHeaders = readHeaders(input, opts);
        origBody = opts.body || (input && input.body) || '';
      } catch (e) {}
      var dispBody = shortStr(origBody, 4000);
      var bpRule = findRule(url, method, 'breakpoint');
      if (bpRule) {
        return breakpointFetch(bpRule, url, method, reqHeaders, origBody, dispBody).then(function (d) {
          var init = { method: method };
          if (d.headers) init.headers = d.headers;
          if (d.body !== undefined && d.body !== null && d.body !== '') init.body = d.body;
          return origFetch.call(window, d.url, init);
        });
      }
      var iRule = findRule(url, method, 'intercept');
      if (iRule) {
        var applied = applyInterceptRule(iRule, url, method, reqHeaders, origBody);
        if (applied.blocked) {
          post({ kind: 'intercept', method: method, url: String(url), status: 403, message: 'Rule ' + iRule.name + ': diblokir' });
          try { return Promise.resolve(new Response('', { status: 403, statusText: 'Blocked by MJR Browser' })); } catch (e8) { return Promise.reject(new Error('Blocked by MJR Browser intercept rule: ' + iRule.name)); }
        }
        if (applied.changed.length) {
          post({ kind: 'intercept', method: method, url: String(applied.url), status: 0, message: 'Rule ' + iRule.name + ': ' + applied.changed.join(', ') });
        }
        if (iRule.action === 'replaceResponse') {
          return origFetch.call(window, applied.url, { method: method, headers: applied.headers, body: applied.body }).then(function (res) {
            try { return new Response(iRule.value, { status: res.status, headers: { 'Content-Type': 'text/plain' } }); } catch (e9) { return res; }
          });
        }
        var init2 = { method: method };
        if (applied.headers) init2.headers = applied.headers;
        if (applied.body !== undefined && applied.body !== null && applied.body !== '') init2.body = applied.body;
        return origFetch.call(window, applied.url, init2);
      }
      return origFetch.apply(window, arguments);
    };
  }
  // ---- XMLHttpRequest ----
  var origOpen = XMLHttpRequest.prototype.open;
  var origSend = XMLHttpRequest.prototype.send;
  var origSetHeader = XMLHttpRequest.prototype.setRequestHeader;
  XMLHttpRequest.prototype.setRequestHeader = function (k, v) {
    try { this.__mdmFReqHeaders = this.__mdmFReqHeaders || {}; this.__mdmFReqHeaders[k] = v; } catch (e) {}
    return origSetHeader.apply(this, arguments);
  };
  XMLHttpRequest.prototype.open = function (method, url) {
    this.__mdmFMethod = method; this.__mdmFURL = url;
    return origOpen.apply(this, arguments);
  };
  XMLHttpRequest.prototype.send = function (body) {
    var xhr = this;
    var reqBody = shortStr(body, 4000);
    var xbpRule = findRule(xhr.__mdmFURL || '', xhr.__mdmFMethod || 'GET', 'breakpoint');
    if (xbpRule) {
      var xbpId = 'bp' + (++bpSeq) + '_' + Date.now();
      bpPendingXHR[xbpId] = { xhr: xhr, body: body };
      post({ kind: 'breakpoint', bpId: xbpId, method: xhr.__mdmFMethod || 'GET', url: String(xhr.__mdmFURL || ''), reqHeaders: xhr.__mdmFReqHeaders || {}, reqBody: reqBody, message: xbpRule.name });
      setTimeout(function () { resolveXHRBreakpoint(xbpId, 'continue', null, null, null); }, 60000);
      return;
    }
    var xiRule = findRule(xhr.__mdmFURL || '', xhr.__mdmFMethod || 'GET', 'intercept');
    if (xiRule) {
      var xapplied = applyInterceptRule(xiRule, xhr.__mdmFURL || '', xhr.__mdmFMethod || 'GET', xhr.__mdmFReqHeaders || {}, body);
      if (xapplied.blocked) {
        post({ kind: 'intercept', method: xhr.__mdmFMethod || 'GET', url: String(xhr.__mdmFURL || ''), status: 403, message: 'Rule ' + xiRule.name + ': diblokir' });
        try { xhr.dispatchEvent(new Event('error')); } catch (e5) {}
        return;
      }
      if (xapplied.changed.length) {
        post({ kind: 'intercept', method: xhr.__mdmFMethod || 'GET', url: String(xapplied.url), status: 0, message: 'Rule ' + xiRule.name + ': ' + xapplied.changed.join(', ') });
      }
      if (xapplied.url !== (xhr.__mdmFURL || '')) {
        try { origOpen.call(xhr, xhr.__mdmFMethod || 'GET', xapplied.url); xhr.__mdmFURL = xapplied.url; } catch (e6) {}
      }
      if (xapplied.changedHeader) {
        try { origSetHeader.call(xhr, xapplied.changedHeader.name, xapplied.changedHeader.value); xhr.__mdmFReqHeaders = xapplied.headers; } catch (e7) {}
      }
      return origSend.call(xhr, xapplied.body);
    }
    return origSend.apply(this, arguments);
  };
})();
