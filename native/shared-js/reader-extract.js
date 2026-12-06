// reader-extract.js — ekstraksi artikel untuk mode baca (port iOS: reader mode).
// Heuristik ringan ala readability: utamakan <article>/<main>/[role=main],
// kalau tidak ada ambil kontainer dengan teks <p> terbanyak, lalu buang
// script/style/nav/header/footer/aside/form/iframe. Kembalikan JSON string
// { title, text } — platform mem-parse-nya (Mdm.Core ReaderMode.ParseResult).
(function () {
    function cleanText(el) {
        var t = (el.innerText || el.textContent || "").replace(/[ \t]+/g, " ").replace(/\n{3,}/g, "\n\n");
        return t.trim();
    }
    function kill(root, sel) {
        var nodes = root.querySelectorAll(sel);
        for (var i = 0; i < nodes.length; i++) nodes[i].remove();
    }
    var doc = document;
    var root = doc.querySelector("article") || doc.querySelector("main")
        || doc.querySelector('[role="main"]') || null;
    if (!root) {
        // Kontainer dengan jumlah <p> terbanyak (dan teks cukup panjang).
        var best = null, bestScore = 0;
        var all = doc.querySelectorAll("div, section");
        for (var i = 0; i < all.length; i++) {
            var ps = all[i].querySelectorAll("p");
            if (ps.length < 2) continue;
            var len = 0;
            for (var j = 0; j < ps.length; j++) len += (ps[j].innerText || "").length;
            var score = ps.length * 100 + Math.min(len, 10000);
            if (score > bestScore) { bestScore = score; best = all[i]; }
        }
        root = best || doc.body;
    }
    var clone = root.cloneNode(true);
    kill(clone, "script, style, nav, header, footer, aside, form, iframe, noscript, svg, button, input, select, textarea");
    var title = (doc.querySelector("h1") || {}).innerText || doc.title || "";
    return JSON.stringify({ title: title.trim(), text: cleanText(clone) });
})();
