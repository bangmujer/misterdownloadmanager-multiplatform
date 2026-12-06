using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mdm.Core;

/// <summary>API Tester (port iOS ApiTester.swift): model + store + pengirim.</summary>
public enum ApiMethod { Get, Post, Put, Patch, Delete, Head, Options }

public enum ApiAuthKind { None, Basic, Bearer, ApiKey }

public enum ApiBodyKind { Json, Text, Form }

public sealed record ApiKeyValue(string Id, bool Enabled, string Key, string Value);

public sealed class ApiAuth
{
    public ApiAuthKind Kind { get; set; } = ApiAuthKind.None;
    public string Username { get; set; } = "";
    /// <summary>Password Basic — HANYA di memori + SecretStore, tidak pernah di JSON.</summary>
    public string Password { get; set; } = "";
    /// <summary>Token Bearer — HANYA di memori + SecretStore, tidak pernah di JSON.</summary>
    public string Token { get; set; } = "";
    public string HeaderName { get; set; } = "X-API-Key";
    /// <summary>Kunci API Key — HANYA di memori + SecretStore, tidak pernah di JSON.</summary>
    public string Key { get; set; } = "";

    public string Label => Kind switch
    {
        ApiAuthKind.Basic => "Basic",
        ApiAuthKind.Bearer => "Bearer",
        ApiAuthKind.ApiKey => "API Key",
        _ => "None",
    };
}

public sealed class ApiLastResponse
{
    public int? Status { get; set; }
    public long DurationMs { get; set; }
    public long Size { get; set; }
    public Dictionary<string, string> Headers { get; set; } = new();
    public string Body { get; set; } = "";
    public string? Error { get; set; }
    public DateTime RanAt { get; set; } = DateTime.Now;

    public string StatusText => Status.HasValue
        ? Status.Value + " " + ReasonPhrase(Status.Value)
        : (Error ?? "Tidak ada respons");

    public static string ReasonPhrase(int code) => code switch
    {
        200 => "OK", 201 => "Created", 204 => "No Content",
        301 => "Moved Permanently", 302 => "Found", 304 => "Not Modified",
        400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden",
        404 => "Not Found", 405 => "Method Not Allowed", 409 => "Conflict",
        422 => "Unprocessable Entity", 429 => "Too Many Requests",
        500 => "Internal Server Error", 502 => "Bad Gateway",
        503 => "Service Unavailable",
        _ => "",
    };
}

public sealed class ApiRequest
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public ApiMethod Method { get; set; } = ApiMethod.Get;
    public string Url { get; set; } = "";
    public List<ApiKeyValue> Query { get; set; } = new();
    public List<ApiKeyValue> Headers { get; set; } = new();
    public ApiAuth Auth { get; set; } = new();
    public ApiBodyKind BodyKind { get; set; } = ApiBodyKind.Json;
    public string Body { get; set; } = "";
    public bool CookiesEnabled { get; set; } = true;
    public ApiLastResponse? LastResponse { get; set; }

    public bool AllowsBody => Method is ApiMethod.Post or ApiMethod.Put or ApiMethod.Patch;

    public static ApiRequest Fresh(int number) => new()
    {
        Name = "New Request " + number,
        Method = ApiMethod.Get,
        Url = "",
    };
}

public sealed class ApiResponse
{
    public int? Status { get; set; }
    public long DurationMs { get; set; }
    public long Size { get; set; }
    public List<(string Key, string Value)> Headers { get; set; } = new();
    public string BodyText { get; set; } = "";
    public string? Error { get; set; }

    public string StatusText => Status.HasValue
        ? Status.Value + " " + ApiLastResponse.ReasonPhrase(Status.Value)
        : (Error ?? "Tidak ada respons");
}

/// <summary>
/// Store request API (file mdm-api-requests.json di AppDataFolder).
/// Password/token/kunci API TIDAK PERNAH ditulis ke JSON — disimpan di
/// SecretStore (DPAPI/AES-256-GCM) dengan kunci per request id.
/// </summary>
public sealed class ApiTesterStore
{
    public string FilePath { get; }

    public ApiTesterStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(DownloadPaths.AppDataFolder, "mdm-api-requests.json");
    }

    public List<ApiRequest> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<ApiRequest>();
            var text = File.ReadAllText(FilePath);
            var arr = JsonNode.Parse(text)?.AsArray();
            if (arr == null) return new List<ApiRequest>();
            var list = new List<ApiRequest>();
            foreach (var node in arr)
            {
                var req = ParseRequest(node);
                if (req != null) list.Add(req);
            }
            return list;
        }
        catch
        {
            return new List<ApiRequest>();
        }
    }

    public void Save(List<ApiRequest> requests)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var arr = new JsonArray();
            foreach (var r in requests) arr.Add(SerializeRequest(r));
            File.WriteAllText(FilePath, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void Upsert(ApiRequest request)
    {
        var list = Load();
        var idx = list.FindIndex(r => r.Id == request.Id);
        if (idx >= 0) list[idx] = request; else list.Add(request);
        SaveSecrets(request);
        Save(list);
    }

    public void Remove(string id)
    {
        var list = Load();
        list.RemoveAll(r => r.Id == id);
        DeleteSecrets(id);
        Save(list);
    }

    /// <summary>Nomor berikutnya untuk "New Request N" (port iOS nextNumber).</summary>
    public int NextNumber()
    {
        var max = 0;
        foreach (var r in Load())
        {
            if (r.Name.StartsWith("New Request ", StringComparison.Ordinal)
                && int.TryParse(r.Name["New Request ".Length..], out var n) && n > max) max = n;
        }
        return max + 1;
    }

    private void SaveSecrets(ApiRequest r)
    {
        if (r.Auth.Password.Length > 0) SecretStore.Set("api-request-" + r.Id + "-password", r.Auth.Password);
        else SecretStore.Delete("api-request-" + r.Id + "-password");
        if (r.Auth.Token.Length > 0) SecretStore.Set("api-request-" + r.Id + "-token", r.Auth.Token);
        else SecretStore.Delete("api-request-" + r.Id + "-token");
        if (r.Auth.Key.Length > 0) SecretStore.Set("api-request-" + r.Id + "-key", r.Auth.Key);
        else SecretStore.Delete("api-request-" + r.Id + "-key");
    }

    private void DeleteSecrets(string id)
    {
        SecretStore.Delete("api-request-" + id + "-password");
        SecretStore.Delete("api-request-" + id + "-token");
        SecretStore.Delete("api-request-" + id + "-key");
    }

    private ApiRequest? ParseRequest(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var req = new ApiRequest
        {
            Id = o["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString(),
            Name = o["name"]?.GetValue<string>() ?? "",
            Url = o["url"]?.GetValue<string>() ?? "",
            BodyKind = Enum.TryParse<ApiBodyKind>(o["bodyKind"]?.GetValue<string>(), true, out var bk) ? bk : ApiBodyKind.Json,
            Body = o["body"]?.GetValue<string>() ?? "",
            CookiesEnabled = o["cookiesEnabled"]?.GetValue<bool>() ?? true,
        };
        if (Enum.TryParse<ApiMethod>(o["method"]?.GetValue<string>(), true, out var m)) req.Method = m;
        foreach (var kv in o["query"]?.AsArray() ?? new JsonArray())
            if (ParseKeyValue(kv) is { } pair) req.Query.Add(pair);
        foreach (var kv in o["headers"]?.AsArray() ?? new JsonArray())
            if (ParseKeyValue(kv) is { } pair) req.Headers.Add(pair);
        if (o["auth"] is JsonObject a)
        {
            req.Auth = new ApiAuth
            {
                Kind = Enum.TryParse<ApiAuthKind>(a["kind"]?.GetValue<string>(), true, out var k) ? k : ApiAuthKind.None,
                Username = a["username"]?.GetValue<string>() ?? "",
                HeaderName = a["headerName"]?.GetValue<string>() ?? "X-API-Key",
                Password = SecretStore.Get("api-request-" + req.Id + "-password") ?? "",
                Token = SecretStore.Get("api-request-" + req.Id + "-token") ?? "",
                Key = SecretStore.Get("api-request-" + req.Id + "-key") ?? "",
            };
        }
        if (o["lastResponse"] is JsonObject lr)
        {
            req.LastResponse = new ApiLastResponse
            {
                Status = lr["status"]?.GetValue<int>(),
                DurationMs = lr["durationMs"]?.GetValue<long>() ?? 0,
                Size = lr["size"]?.GetValue<long>() ?? 0,
                Body = lr["body"]?.GetValue<string>() ?? "",
                Error = lr["error"]?.GetValue<string>(),
                RanAt = DateTime.TryParse(lr["ranAt"]?.GetValue<string>(), out var dt) ? dt : DateTime.Now,
                Headers = (lr["headers"] as JsonObject)?.ToDictionary(kv => kv.Key, kv => kv.Value?.GetValue<string>() ?? "")
                    ?? new Dictionary<string, string>(),
            };
        }
        return req;
    }

    private static ApiKeyValue? ParseKeyValue(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        return new ApiKeyValue(
            o["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString(),
            o["enabled"]?.GetValue<bool>() ?? true,
            o["key"]?.GetValue<string>() ?? "",
            o["value"]?.GetValue<string>() ?? "");
    }

    private static JsonObject SerializeRequest(ApiRequest r)
    {
        var o = new JsonObject
        {
            ["id"] = r.Id,
            ["name"] = r.Name,
            ["method"] = r.Method.ToString(),
            ["url"] = r.Url,
            ["bodyKind"] = r.BodyKind.ToString(),
            ["body"] = r.Body,
            ["cookiesEnabled"] = r.CookiesEnabled,
        };
        var query = new JsonArray();
        foreach (var kv in r.Query) query.Add(new JsonObject
            { ["id"] = kv.Id, ["enabled"] = kv.Enabled, ["key"] = kv.Key, ["value"] = kv.Value });
        o["query"] = query;
        var headers = new JsonArray();
        foreach (var kv in r.Headers) headers.Add(new JsonObject
            { ["id"] = kv.Id, ["enabled"] = kv.Enabled, ["key"] = kv.Key, ["value"] = kv.Value });
        o["headers"] = headers;
        // Auth: password/token/key TIDAK diserialisasi (di SecretStore).
        o["auth"] = new JsonObject
        {
            ["kind"] = r.Auth.Kind.ToString(),
            ["username"] = r.Auth.Username,
            ["headerName"] = r.Auth.HeaderName,
        };
        if (r.LastResponse is { } lr)
        {
            var lrObj = new JsonObject
            {
                ["status"] = lr.Status.HasValue ? JsonValue.Create(lr.Status.Value) : null,
                ["durationMs"] = lr.DurationMs,
                ["size"] = lr.Size,
                ["body"] = lr.Body,
                ["ranAt"] = lr.RanAt.ToString("o"),
            };
            if (lr.Error != null) lrObj["error"] = lr.Error;
            var hdrs = new JsonObject();
            foreach (var kv in lr.Headers) hdrs[kv.Key] = kv.Value;
            lrObj["headers"] = hdrs;
            o["lastResponse"] = lrObj;
        }
        return o;
    }
}

/// <summary>Pengirim request API (port iOS ApiTesterStore.send).</summary>
public static class ApiTesterSender
{
    private static readonly HttpClient SharedClient = new(new HttpClientHandler
    {
        UseCookies = true,
        CookieContainer = new CookieContainer(),
        AutomaticDecompression = DecompressionMethods.All,
    })
    { Timeout = TimeSpan.FromSeconds(30) };

    public static string ContentTypeFor(ApiBodyKind kind) => kind switch
    {
        ApiBodyKind.Json => "application/json",
        ApiBodyKind.Text => "text/plain",
        ApiBodyKind.Form => "application/x-www-form-urlencoded",
        _ => "application/json",
    };

    /// <summary>Kirim request; simpan respons terakhir ke store bila diminta.</summary>
    public static async Task<ApiResponse> SendAsync(ApiRequest request, ApiTesterStore? store = null)
    {
        var started = DateTime.Now;
        var url = request.Url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        try
        {
            var uriBuilder = new UriBuilder(url);
            var queryParts = new List<string>();
            if (!string.IsNullOrEmpty(uriBuilder.Query))
                queryParts.Add(uriBuilder.Query.TrimStart('?'));
            foreach (var kv in request.Query)
                if (kv.Enabled && kv.Key.Length > 0)
                    queryParts.Add(Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value));
            uriBuilder.Query = string.Join("&", queryParts);
            var uri = uriBuilder.Uri;

            using var msg = new HttpRequestMessage(new HttpMethod(request.Method.ToString().ToUpperInvariant()), uri);
            // Auth dulu, lalu header user menang bila duplikat.
            ApplyAuth(msg, request.Auth);
            var hasContentType = false;
            foreach (var kv in request.Headers)
            {
                if (!kv.Enabled || kv.Key.Length == 0) continue;
                if (kv.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) hasContentType = true;
                msg.Headers.Remove(kv.Key);
                msg.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
            if (request.AllowsBody && request.Body.Length > 0)
            {
                var content = new StringContent(request.Body, Encoding.UTF8);
                if (!hasContentType)
                    content.Headers.ContentType = new MediaTypeHeaderValue(ContentTypeFor(request.BodyKind));
                msg.Content = content;
            }

            HttpClient client;
            if (request.CookiesEnabled)
            {
                client = SharedClient;
            }
            else
            {
                client = new HttpClient(new HttpClientHandler
                {
                    UseCookies = false,
                    AutomaticDecompression = DecompressionMethods.All,
                })
                { Timeout = TimeSpan.FromSeconds(30) };
            }

            using var resp = await client.SendAsync(msg);
            var durationMs = (long)(DateTime.Now - started).TotalMilliseconds;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            var headers = new List<(string, string)>();
            foreach (var h in resp.Headers) headers.Add((h.Key, string.Join(", ", h.Value)));
            foreach (var h in resp.Content.Headers) headers.Add((h.Key, string.Join(", ", h.Value)));
            headers.Sort((a, b) => string.Compare(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase));
            var bodyText = PrettyBody(bytes);
            var result = new ApiResponse
            {
                Status = (int)resp.StatusCode,
                DurationMs = durationMs,
                Size = bytes.Length,
                Headers = headers,
                BodyText = bodyText,
            };
            if (store != null)
            {
                request.LastResponse = new ApiLastResponse
                {
                    Status = result.Status,
                    DurationMs = durationMs,
                    Size = bytes.Length,
                    Headers = headers.ToDictionary(h => h.Item1, h => h.Item2),
                    Body = bodyText.Length > 8000 ? bodyText[..8000] : bodyText,
                    RanAt = DateTime.Now,
                };
                store.Upsert(request);
            }
            return result;
        }
        catch (Exception ex)
        {
            var durationMs = (long)(DateTime.Now - started).TotalMilliseconds;
            var result = new ApiResponse
            {
                DurationMs = durationMs,
                Error = ex.Message,
            };
            if (store != null)
            {
                request.LastResponse = new ApiLastResponse
                {
                    DurationMs = durationMs,
                    Error = ex.Message,
                    RanAt = DateTime.Now,
                };
                store.Upsert(request);
            }
            return result;
        }
    }

    private static void ApplyAuth(HttpRequestMessage msg, ApiAuth auth)
    {
        switch (auth.Kind)
        {
            case ApiAuthKind.Basic:
                if (auth.Username.Length > 0)
                    msg.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                        Convert.ToBase64String(Encoding.UTF8.GetBytes(auth.Username + ":" + auth.Password)));
                break;
            case ApiAuthKind.Bearer:
                if (auth.Token.Length > 0)
                    msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
                break;
            case ApiAuthKind.ApiKey:
                if (auth.Key.Length > 0 && auth.HeaderName.Length > 0)
                    msg.Headers.TryAddWithoutValidation(auth.HeaderName, auth.Key);
                break;
        }
    }

    /// <summary>
    /// Body respons dibatasi 200 KB; JSON dirapikan dengan kunci terurut,
    /// selain itu teks UTF-8, selain itu catatan biner (port iOS prettyBody).
    /// </summary>
    public static string PrettyBody(byte[] bytes)
    {
        if (bytes.Length > 200 * 1024)
        {
            var capped = bytes[..(200 * 1024)];
            return PrettyBody(capped) + $"\n…(dipotong, total {bytes.Length} byte)";
        }
        var text = Encoding.UTF8.GetString(bytes);
        try
        {
            using var doc = JsonDocument.Parse(text);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                WriteSorted(doc.RootElement, writer);
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch
        {
            if (text.Any(c => c == '\0')) return $"(respons biner, {bytes.Length} byte)";
            return text;
        }
    }

    private static void WriteSorted(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteSorted(prop.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteSorted(item, writer);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>Nilai header sensitif disembunyikan (port iOS AgentToolRunner).</summary>
    public static bool IsSensitiveHeader(string key)
    {
        var lower = key.ToLowerInvariant();
        return lower.Contains("authorization") || lower.Contains("api-key")
            || lower.Contains("token") || lower == "cookie";
    }
}

/// <summary>
/// Adapter alat agen untuk API Tester (port iOS list/read/send_api_request):
/// hanya request tersimpan yang bisa dibaca/dikirim.
/// </summary>
public sealed class ApiTesterToolAdapter(ApiTesterStore store) : IApiTester
{
    public string ListRequests()
    {
        var list = store.Load();
        if (list.Count == 0) return "Belum ada request API tersimpan. Buka tab API untuk membuatnya.";
        return string.Join("\n", list.Select((r, i) =>
            $"{i + 1}. {r.Method.ToString().ToUpperInvariant()} {r.Name} — {r.Url}" +
            (r.LastResponse is { } lr ? $" (terakhir: {lr.StatusText})" : " (belum pernah dikirim)")));
    }

    public string ReadRequest(string query)
    {
        var req = Find(query);
        if (req == null) return "Request API tidak ditemukan: " + query + ". Lihat dulu list_api_requests.";
        var lines = new List<string>
        {
            $"{req.Method.ToString().ToUpperInvariant()} {req.Name}",
            "URL: " + req.Url,
        };
        var enabledQuery = req.Query.Where(kv => kv.Enabled && kv.Key.Length > 0).ToList();
        if (enabledQuery.Count > 0)
        {
            lines.Add("Query:");
            lines.AddRange(enabledQuery.Select(kv => $"  {kv.Key} = {kv.Value}"));
        }
        var enabledHeaders = req.Headers.Where(kv => kv.Enabled && kv.Key.Length > 0).ToList();
        if (enabledHeaders.Count > 0)
        {
            lines.Add("Header:");
            lines.AddRange(enabledHeaders.Select(kv =>
                $"  {kv.Key}: {(ApiTesterSender.IsSensitiveHeader(kv.Key) ? "(disembunyikan)" : kv.Value)}"));
        }
        lines.Add("Auth: " + req.Auth.Label + AuthDetail(req.Auth));
        if (req.AllowsBody && req.Body.Length > 0)
            lines.Add("Body (" + req.BodyKind + "):\n" + (req.Body.Length > 4000 ? req.Body[..4000] + "\n…(dipotong)" : req.Body));
        if (req.LastResponse is { } lr)
        {
            lines.Add("Respons terakhir: " + lr.StatusText + $" • {lr.DurationMs} ms • {AiToolFiles.FormatBytes(lr.Size)}");
            if (lr.Headers.Count > 0)
                lines.AddRange(lr.Headers.OrderBy(kv => kv.Key).Select(kv => $"  {kv.Key}: {kv.Value}"));
            if (lr.Body.Length > 0)
                lines.Add("Body:\n" + (lr.Body.Length > 8000 ? lr.Body[..8000] + "\n…(dipotong)" : lr.Body));
            else if (lr.Error != null)
                lines.Add("Error: " + lr.Error);
        }
        else
        {
            lines.Add("Belum pernah dikirim.");
        }
        return string.Join("\n", lines);
    }

    public async Task<string> SendRequestAsync(string query)
    {
        var req = Find(query);
        if (req == null) return "Request API tidak ditemukan: " + query + ". Lihat dulu list_api_requests.";
        var resp = await ApiTesterSender.SendAsync(req, store);
        var lines = new List<string> { "Terkirim: " + req.Method.ToString().ToUpperInvariant() + " " + req.Name };
        lines.Add("Respons: " + resp.StatusText + $" • {resp.DurationMs} ms • {AiToolFiles.FormatBytes(resp.Size)}");
        if (resp.Headers.Count > 0)
            lines.AddRange(resp.Headers.Select(h => $"  {h.Key}: {h.Value}"));
        if (resp.BodyText.Length > 0)
            lines.Add("Body:\n" + (resp.BodyText.Length > 8000 ? resp.BodyText[..8000] + "\n…(dipotong)" : resp.BodyText));
        else if (resp.Error != null)
            lines.Add("Error: " + resp.Error);
        return string.Join("\n", lines);
    }

    private ApiRequest? Find(string query)
    {
        var list = store.Load();
        return AiToolsFactory.FindByQuery(list, query, r => r.Id, r => r.Name);
    }

    private static string AuthDetail(ApiAuth auth) => auth.Kind switch
    {
        ApiAuthKind.Basic => " (username: " + auth.Username + ")",
        ApiAuthKind.Bearer => " (token disembunyikan)",
        ApiAuthKind.ApiKey => " (" + auth.HeaderName + ": disembunyikan)",
        _ => "",
    };
}
