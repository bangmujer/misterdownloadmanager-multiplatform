using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Terjemah halaman in-place (Batch F v0.7.0, port iOS v1.2.0
/// Sources/Native/NativeTranslate.swift — menggantikan pendekatan proxy
/// TranslateHelper.BuildUrl yang membuka translate.google.com di tab baru).
/// Baca teks halaman lewat JS, terjemahkan via endpoint web Google Translate
/// (tanpa API key — endpoint publik tidak resmi, bisa diganti), tulis balik
/// lewat JS. Teks asli disimpan di sisi JS (window.__mjrOriginals) sehingga
/// "Tampilkan asli" tidak perlu muat ulang. Bahasa sumber auto-detect.
/// </summary>
public static class PageTranslate
{
    public sealed record Language(string Code, string Name);

    /// <summary>20 bahasa, urutan sama dengan iOS (default target "id").</summary>
    public static readonly Language[] Languages =
    {
        new("id", "Indonesia"), new("en", "Inggris"), new("zh-CN", "Mandarin"),
        new("ja", "Jepang"), new("ko", "Korea"), new("ar", "Arab"),
        new("de", "Jerman"), new("fr", "Prancis"), new("es", "Spanyol"),
        new("pt", "Portugis"), new("nl", "Belanda"), new("ru", "Rusia"),
        new("hi", "Hindi"), new("th", "Thailand"), new("vi", "Vietnam"),
        new("ms", "Melayu"), new("tl", "Filipina"), new("it", "Italia"),
        new("tr", "Turki"), new("uk", "Ukraina"),
    };

    public const int MaxTexts = 400;
    public const int ChunkSize = 20;

    /// <summary>JS: kumpulkan node teks yang terlihat (bukan script/style/dll),
    /// simpan node + aslinya di window.__mjrNodes/__mjrOriginals, kembalikan aslinya.</summary>
    public const string CollectScript = """
        (() => {
          window.__mjrNodes = [];
          window.__mjrOriginals = [];
          function walk(node) {
            for (var c = node.firstChild; c; c = c.nextSibling) {
              if (c.nodeType === 3) {
                var t = c.nodeValue;
                if (t && t.trim().length > 1) { window.__mjrNodes.push(c); window.__mjrOriginals.push(t); }
              } else if (c.nodeType === 1) {
                var tag = c.tagName;
                if (tag !== 'SCRIPT' && tag !== 'STYLE' && tag !== 'NOSCRIPT' && tag !== 'TEXTAREA' && tag !== 'SELECT' && tag !== 'INPUT' && tag !== 'IFRAME') { walk(c); }
              }
            }
          }
          if (!document.body) return [];
          walk(document.body);
          return window.__mjrOriginals;
        })()
        """;

    /// <summary>JS: kembalikan node ke teks aslinya (tanpa reload). True bila ada yang dipulihkan.</summary>
    public const string RestoreScript = """
        (() => {
          if (!window.__mjrNodes) return false;
          var n = 0;
          for (var i = 0; i < window.__mjrOriginals.length && i < window.__mjrNodes.length; i++) {
            var node = window.__mjrNodes[i];
            if (node.isConnected) { node.nodeValue = window.__mjrOriginals[i]; n++; }
          }
          return n > 0;
        })()
        """;

    /// <summary>JS: tulis terjemahan balik ke node (JSON-encode dulu supaya kutip aman).</summary>
    public static string ApplyScript(IReadOnlyList<string> translated)
    {
        // UnsafeRelaxedJsonEscaping: kutip jadi \" (bukan \u0022) — JS tetap valid, lebih mudah dibaca.
        var json = JsonSerializer.Serialize(translated,
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return """
            (() => {
              var t =
            """ + json + """
            ;
              var n = 0;
              for (var i = 0; i < t.length && i < window.__mjrNodes.length; i++) {
                var node = window.__mjrNodes[i];
                if (node.isConnected) { node.nodeValue = t[i]; n++; }
              }
              return n;
            })()
            """;
    }

    public sealed class TranslateException(string message) : Exception(message)
    {
        public static TranslateException NoText() => new("Tidak ada teks yang bisa diterjemahkan di halaman ini.");
        public static TranslateException BadResponse() => new("Layanan terjemah mengembalikan jawaban yang tidak dikenal.");
        public static TranslateException PageChanged() => new("Halaman berubah saat menerjemahkan, coba lagi.");
    }

    /// <summary>
    /// Terjemahkan sekumpulan teks lewat endpoint web Google Translate (tanpa key).
    /// Respons: elemen pertama berisi satu entri per teks yang dikirim; tiap entri
    /// berupa pasangan ["terjemahan", "asli", ...] atau grup pasangan (satu teks
    /// pecah jadi beberapa kalimat — digabung). Kedua bentuk ditangani.
    /// </summary>
    public static async Task<List<string>> TranslateTextsAsync(
        IReadOnlyList<string> texts, string target, HttpClient? client = null,
        string? baseUrl = null)
    {
        var own = client == null;
        client ??= new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        try
        {
            var endpoint = baseUrl ?? "https://translate.googleapis.com/translate_a/single";
            var sb = new StringBuilder(endpoint).Append("?client=gtx&sl=auto&tl=")
                .Append(Uri.EscapeDataString(target)).Append("&dt=t");
            foreach (var t in texts) sb.Append("&q=").Append(Uri.EscapeDataString(t));
            using var resp = await client.GetAsync(sb.ToString());
            resp.EnsureSuccessStatusCode();
            var body = await resp.Content.ReadAsStringAsync();
            return ParseResponse(body, texts.Count);
        }
        finally { if (own) client.Dispose(); }
    }

    /// <summary>Parse respons endpoint; lempar BadResponse bila bentuk/jumlah tidak cocok.</summary>
    public static List<string> ParseResponse(string body, int expected)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                throw TranslateException.BadResponse();
            var first = root[0];
            if (first.ValueKind != JsonValueKind.Array || first.GetArrayLength() == 0)
                throw TranslateException.BadResponse();
            var outList = new List<string>();
            foreach (var element in first.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > 0)
                {
                    var head = element[0];
                    if (head.ValueKind == JsonValueKind.String)
                    {
                        outList.Add(head.GetString() ?? "");
                    }
                    else if (head.ValueKind == JsonValueKind.Array)
                    {
                        // Grup pasangan: gabung semua teks terjemahan di dalamnya.
                        var pieces = new StringBuilder();
                        foreach (var pair in element.EnumerateArray())
                            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() > 0
                                && pair[0].ValueKind == JsonValueKind.String)
                                pieces.Append(pair[0].GetString());
                        outList.Add(pieces.ToString());
                    }
                    else throw TranslateException.BadResponse();
                }
                else throw TranslateException.BadResponse();
            }
            if (outList.Count != expected) throw TranslateException.BadResponse();
            return outList;
        }
        catch (TranslateException) { throw; }
        catch (Exception) { throw TranslateException.BadResponse(); }
    }

    /// <summary>
    /// Alur lengkap dari hasil eval CollectScript (JSON array string) sampai
    /// daftar terjemahan yang aman ditulis balik (kosong → teks asli).
    /// </summary>
    public static async Task<List<string>> TranslateCollectedAsync(
        string collectJson, string target, HttpClient? client = null)
    {
        var originals = JsonSerializer.Deserialize<List<string>>(collectJson)
            ?? throw TranslateException.NoText();
        if (originals.Count == 0) throw TranslateException.NoText();
        var capped = originals.Take(MaxTexts).ToList();
        var translated = new List<string>();
        for (var i = 0; i < capped.Count; i += ChunkSize)
            translated.AddRange(await TranslateTextsAsync(
                capped.Skip(i).Take(ChunkSize).ToList(), target, client));
        return capped.Select((orig, idx) =>
            string.IsNullOrEmpty(translated[idx]) ? orig : translated[idx]).ToList();
    }
}
