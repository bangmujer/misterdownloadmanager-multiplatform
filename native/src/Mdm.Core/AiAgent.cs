using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mdm.Core;

/// <summary>Satu alat yang bisa dipanggil AI (port iOS: agent mode, 26 tools — di sini subset yang aman di sandbox).</summary>
public sealed record AiTool(
    string Name,
    string Description,
    Func<Dictionary<string, string>, Task<string>> Execute);

/// <summary>Satu panggilan alat yang diminta model (untuk ditampilkan ke user sebelum dijalankan).</summary>
public sealed record AiToolCall(string Name, Dictionary<string, string> Args);

/// <summary>
/// Mode agen AI (port iOS: agent mode — alat dipanggil model, tiap alat
/// minta persetujuan user dulu, maks 5 putaran). Model membalas JSON
/// {"tool": "nama", "args": {...}} bila butuh alat, atau teks biasa bila
/// sudah bisa menjawab. Semua aksi alat hanya baca + antre/jeda/lanjut
/// unduhan — tidak ada hapus file / kirim data keluar tanpa konfirmasi.
/// </summary>
public sealed class AiAgent
{
    private readonly AiClient _client;
    private readonly IReadOnlyList<AiTool> _tools;
    private readonly Func<AiToolCall, Task<bool>> _confirm;

    /// <summary>Batas putaran alat (port iOS: 5).</summary>
    public int MaxRounds { get; set; } = 5;

    public AiAgent(AiClient client, IReadOnlyList<AiTool> tools, Func<AiToolCall, Task<bool>> confirm)
    {
        _client = client;
        _tools = tools;
        _confirm = confirm;
    }

    public string SystemPrompt
    {
        get
        {
            var lines = _tools.Select(t => $"- {t.Name}: {t.Description} (argumen JSON: string)");
            return "Kamu asisten di dalam app Mister Download Manager. " +
                "Kamu boleh memakai alat berikut bila perlu. " +
                "Untuk memakai alat, balas HANYA dengan satu objek JSON: " +
                "{\"tool\": \"nama_alat\", \"args\": {\"kunci\": \"nilai\"}}. " +
                "Jangan tulis teks lain di luar JSON itu. Kalau tidak butuh alat, jawab langsung dengan teks biasa.\n" +
                "Alat yang tersedia:\n" + string.Join("\n", lines);
        }
    }

    /// <summary>Jalankan satu prompt lewat loop alat; kembalikan jawaban akhir model.</summary>
    public async Task<string> RunAsync(
        string prompt, List<AiMessage> history, CancellationToken token = default)
    {
        var convo = history.ToList();
        convo.Add(new AiMessage { Role = "user", Content = prompt });
        for (var round = 0; round < MaxRounds; round++)
        {
            var result = await _client.ChatAsync(convo, SystemPrompt, token: token);
            var call = TryParseToolCall(result.Text);
            if (call == null) return result.Text;
            convo.Add(new AiMessage { Role = "assistant", Content = result.Text });
            var tool = _tools.FirstOrDefault(t => t.Name == call.Name);
            if (tool == null)
            {
                convo.Add(new AiMessage
                {
                    Role = "user",
                    Content = $"Alat '{call.Name}' tidak ada. Alat yang tersedia: {string.Join(", ", _tools.Select(t => t.Name))}.",
                });
                continue;
            }
            if (!await _confirm(call))
            {
                convo.Add(new AiMessage
                {
                    Role = "user",
                    Content = $"Pengguna menolak menjalankan alat '{call.Name}'. Lanjutkan tanpa alat itu, atau jawab dari yang sudah kamu ketahui.",
                });
                continue;
            }
            string output;
            try { output = await tool.Execute(call.Args); }
            catch (Exception ex) { output = "Alat gagal: " + ex.Message; }
            convo.Add(new AiMessage { Role = "user", Content = $"Hasil alat '{call.Name}':\n{output}" });
        }
        return "Mode agen mencapai batas 5 putaran — coba pertanyaan yang lebih spesifik.";
    }

    /// <summary>Parse balasan model sebagai panggilan alat (JSON {"tool": ..., "args": {...}}).</summary>
    public static AiToolCall? TryParseToolCall(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            if (!root.TryGetProperty("tool", out var toolEl)) return null;
            var name = toolEl.GetString();
            if (string.IsNullOrWhiteSpace(name)) return null;
            var args = new Dictionary<string, string>();
            if (root.TryGetProperty("args", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in argsEl.EnumerateObject())
                    args[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? ""
                        : prop.Value.GetRawText();
            }
            return new AiToolCall(name, args);
        }
        catch
        {
            return null;
        }
    }
}
