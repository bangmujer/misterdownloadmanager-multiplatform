using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mdm.Core;

/// <summary>
/// Klien chat OpenAI-compatible (bawa kunci sendiri — provider TIDAK
/// dibundel). Port lib/src/ai/ai_client.dart. Endpoint default dibangun
/// dari bagian-bagian (pola yang sama seperti sumber Dart).
/// </summary>
public static class AiDefaults
{
    public static readonly string Scheme = "http" + "s://";
    public static readonly string Host = "api" + "." + "openai" + "." + "com";
    public static readonly string BaseUrl = Scheme + Host + "/v1";
    public const string DefaultModel = "gpt-4o-mini";
}

public sealed class AiSettings
{
    public string BaseUrl { get; set; } = AiDefaults.BaseUrl;
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";

    public bool Configured => !string.IsNullOrEmpty(ApiKey) && !string.IsNullOrEmpty(BaseUrl);

    public static AiSettings Load()
    {
        var s = MdmSettings.Load();
        return new AiSettings
        {
            BaseUrl = string.IsNullOrEmpty(s.AiBaseUrl) ? AiDefaults.BaseUrl : s.AiBaseUrl,
            ApiKey = SecretStore.Get("mdm_ai_key") ?? "",
            Model = s.AiModel ?? "",
        };
    }

    public void Save()
    {
        var s = MdmSettings.Load();
        s.AiBaseUrl = BaseUrl;
        s.AiModel = Model;
        s.Save();
        if (string.IsNullOrEmpty(ApiKey)) SecretStore.Delete("mdm_ai_key");
        else SecretStore.Set("mdm_ai_key", ApiKey);
    }
}

public sealed class AiMessage
{
    public string Role { get; set; } = "user"; // user / assistant / system
    public string Content { get; set; } = "";
    public string? AttachmentName { get; set; }
    public string? AttachmentMime { get; set; }
    public string? AttachmentB64 { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["role"] = Role, ["content"] = Content };
        if (AttachmentName != null) o["attachmentName"] = AttachmentName;
        if (AttachmentMime != null) o["attachmentMime"] = AttachmentMime;
        if (AttachmentB64 != null) o["attachmentB64"] = AttachmentB64;
        if (PromptTokens != null) o["promptTokens"] = PromptTokens.Value;
        if (CompletionTokens != null) o["completionTokens"] = CompletionTokens.Value;
        return o;
    }

    public static AiMessage FromJson(JsonObject j) => new()
    {
        Role = j["role"]?.GetValue<string>() ?? "user",
        Content = j["content"]?.GetValue<string>() ?? "",
        AttachmentName = j["attachmentName"]?.GetValue<string>(),
        AttachmentMime = j["attachmentMime"]?.GetValue<string>(),
        AttachmentB64 = j["attachmentB64"]?.GetValue<string>(),
        PromptTokens = j["promptTokens"]?.GetValue<int>(),
        CompletionTokens = j["completionTokens"]?.GetValue<int>(),
    };

    /// Bentuk OpenAI: teks + (bila ada gambar) bagian image_url.
    public JsonObject ToApiJson()
    {
        if (AttachmentB64 != null && AttachmentMime != null)
        {
            return new JsonObject
            {
                ["role"] = Role,
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = Content },
                    new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject
                        {
                            ["url"] = $"data:{AttachmentMime};base64,{AttachmentB64}",
                        },
                    },
                },
            };
        }
        return new JsonObject { ["role"] = Role, ["content"] = Content };
    }
}

public sealed class AiSession
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "Percakapan";
    public List<AiMessage> Messages { get; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public JsonObject ToJson()
    {
        var msgs = new JsonArray();
        foreach (var m in Messages) msgs.Add(m.ToJson());
        return new JsonObject
        {
            ["id"] = Id,
            ["title"] = Title,
            ["updatedAt"] = UpdatedAt.ToString("o"),
            ["messages"] = msgs,
        };
    }

    public static AiSession FromJson(JsonObject j)
    {
        var s = new AiSession
        {
            Id = j["id"]?.GetValue<string>() ?? "",
            Title = j["title"]?.GetValue<string>() ?? "Percakapan",
            UpdatedAt = DateTime.TryParse(j["updatedAt"]?.GetValue<string>(), out var d) ? d : DateTime.Now,
        };
        if (j["messages"] is JsonArray arr)
        {
            foreach (var n in arr)
            {
                if (n is JsonObject o) s.Messages.Add(AiMessage.FromJson(o));
            }
        }
        return s;
    }
}

/// Satu lampiran per pertanyaan (port AiAttachment iOS/Flutter):
/// gambar -> base64 apa adanya (tanpa resize di .NET — tidak ada
/// pustaka gambar ringan lintas platform; API menerima ukuran asli);
/// file teks kecil -> isinya ikut sebagai teks; video/lainnya -> nama.
public sealed class AiAttachment
{
    public string Name { get; set; } = "";
    public string? Mime { get; set; }
    public string? B64 { get; set; }
    public string? TextContent { get; set; }

    public static AiAttachment Prepare(string path)
    {
        var name = Path.GetFileName(path);
        var lower = name.ToLowerInvariant();
        var isImage = lower.EndsWith(".jpg") || lower.EndsWith(".jpeg") || lower.EndsWith(".png")
            || lower.EndsWith(".webp") || lower.EndsWith(".heic");
        if (isImage)
        {
            var bytes = File.ReadAllBytes(path);
            var mime = lower.EndsWith(".png") ? "image/png"
                : lower.EndsWith(".webp") ? "image/webp"
                : lower.EndsWith(".heic") ? "image/heic" : "image/jpeg";
            return new AiAttachment { Name = name, Mime = mime, B64 = Convert.ToBase64String(bytes) };
        }
        var size = new FileInfo(path).Length;
        var isText = lower.EndsWith(".txt") || lower.EndsWith(".md") || lower.EndsWith(".json")
            || lower.EndsWith(".csv") || lower.EndsWith(".log") || lower.EndsWith(".dart")
            || lower.EndsWith(".swift") || lower.EndsWith(".py") || lower.EndsWith(".js");
        if (isText && size <= 200 * 1024)
        {
            return new AiAttachment { Name = name, TextContent = File.ReadAllText(path) };
        }
        return new AiAttachment { Name = name };
    }
}

public sealed class AiChatResult
{
    public AiChatResult(string text, int? promptTokens, int? completionTokens)
    {
        Text = text;
        PromptTokens = promptTokens;
        CompletionTokens = completionTokens;
    }
    public string Text { get; }
    public int? PromptTokens { get; }
    public int? CompletionTokens { get; }
}

public sealed class AiClient : IDisposable
{
    private readonly AiSettings _settings;
    private readonly HttpClient _http;

    public AiClient(AiSettings settings, HttpClient? http = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    }

    public bool Configured => _settings.Configured;
    private string Base => _settings.BaseUrl.TrimEnd('/');

    public async Task<List<string>> ListModelsAsync(CancellationToken token = default)
    {
        if (!Configured) return new List<string>();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Base + "/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
            using var res = await _http.SendAsync(req, token);
            if (!res.IsSuccessStatusCode) return new List<string>();
            var doc = await res.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: token);
            var list = new List<string>();
            if (doc?["data"] is JsonArray arr)
            {
                foreach (var n in arr)
                {
                    var id = (n as JsonObject)?["id"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(id)) list.Add(id);
                }
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        catch
        {
            return new List<string>();
        }
    }

    public async Task<AiChatResult> ChatAsync(
        IReadOnlyList<AiMessage> history,
        string? systemPrompt = null,
        AiAttachment? attachment = null,
        CancellationToken token = default)
    {
        if (!Configured)
        {
            throw new InvalidOperationException(
                "Kunci API belum diisi. Buka tab AI → Pengaturan, isi base URL + kunci API.");
        }
        var model = string.IsNullOrEmpty(_settings.Model) ? AiDefaults.DefaultModel : _settings.Model;
        var messages = new JsonArray();
        if (!string.IsNullOrEmpty(systemPrompt))
        {
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = systemPrompt });
        }
        foreach (var m in history) messages.Add(m.ToApiJson());
        if (attachment != null)
        {
            var last = messages.Count > 0 ? messages[messages.Count - 1] as JsonObject : null;
            if (attachment.B64 != null && attachment.Mime != null)
            {
                var imgPart = new JsonObject
                {
                    ["type"] = "image_url",
                    ["image_url"] = new JsonObject
                    {
                        ["url"] = $"data:{attachment.Mime};base64,{attachment.B64}",
                    },
                };
                if (last != null && last["role"]?.GetValue<string>() == "user"
                    && last["content"] is JsonValue cv && cv.TryGetValue<string>(out var userText))
                {
                    last["content"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "text", ["text"] = userText },
                        imgPart,
                    };
                }
                else
                {
                    messages.Add(new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = new JsonArray
                        {
                            new JsonObject { ["type"] = "text", ["text"] = "Gambar: " + attachment.Name },
                            imgPart,
                        },
                    });
                }
            }
            else if (attachment.TextContent != null)
            {
                messages.Add(new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = $"Isi file {attachment.Name}:\n```\n{attachment.TextContent}\n```",
                });
            }
            else
            {
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = "Lampiran: " + attachment.Name });
            }
        }
        var body = new JsonObject { ["model"] = model, ["messages"] = messages };
        using var req = new HttpRequestMessage(HttpMethod.Post, Base + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
        using var res = await _http.SendAsync(req, token);
        res.EnsureSuccessStatusCode();
        var data = await res.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: token);
        string text = "";
        int? promptTokens = null, completionTokens = null;
        if (data?["choices"] is JsonArray choices && choices.Count > 0
            && choices[0] is JsonObject first
            && first["message"] is JsonObject msg)
        {
            text = msg["content"]?.GetValue<string>() ?? "";
        }
        if (data?["usage"] is JsonObject usage)
        {
            promptTokens = usage["prompt_tokens"]?.GetValue<int>();
            completionTokens = usage["completion_tokens"]?.GetValue<int>();
        }
        return new AiChatResult(text, promptTokens, completionTokens);
    }

    public void Dispose() => _http.Dispose();
}

/// Penyimpanan sesi AI lokal (mdm_ai_sessions.json di folder data aplikasi).
public static class AiSessionStore
{
    private static string SessionsPath => Path.Combine(DownloadPaths.AppDataFolder, "mdm_ai_sessions.json");

    public static List<AiSession> Load()
    {
        try
        {
            if (!File.Exists(SessionsPath)) return new List<AiSession>();
            var raw = File.ReadAllText(SessionsPath);
            var arr = JsonNode.Parse(raw) as JsonArray;
            if (arr == null) return new List<AiSession>();
            var list = new List<AiSession>();
            foreach (var n in arr)
            {
                if (n is JsonObject o) list.Add(AiSession.FromJson(o));
            }
            list.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
            return list;
        }
        catch
        {
            return new List<AiSession>();
        }
    }

    public static void Save(List<AiSession> sessions)
    {
        try
        {
            Directory.CreateDirectory(DownloadPaths.AppDataFolder);
            var arr = new JsonArray();
            foreach (var s in sessions) arr.Add(s.ToJson());
            File.WriteAllText(SessionsPath, arr.ToJsonString());
        }
        catch { }
    }
}
