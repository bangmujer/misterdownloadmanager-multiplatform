
(() => {
  const urls = new Set();
  const add = (u) => { if (typeof u === 'string' && u) urls.add(u); };
  document.querySelectorAll('script[src], link[href], img[src], img[srcset], source[src], source[srcset], video[poster]').forEach((el) => {
    add(el.getAttribute('src') || el.getAttribute('href') || el.getAttribute('poster'));
    const ss = el.getAttribute('srcset');
    if (ss) ss.split(',').forEach((p) => add(p.trim().split(/\s+/)[0]));
  });
  try {
    performance.getEntriesByType('resource').forEach((e) => add(e.name));
  } catch (_) {}
  return JSON.stringify({html: document.documentElement.outerHTML, resources: Array.from(urls)});
})()
