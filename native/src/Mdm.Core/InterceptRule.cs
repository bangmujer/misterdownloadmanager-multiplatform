using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mdm.Core;

/// <summary>Mode aturan intercept (port iOS InterceptMode).</summary>
public enum InterceptMode
{
    Intercept,
    Breakpoint,
}

/// <summary>Aksi aturan intercept (port iOS InterceptAction).</summary>
public enum InterceptAction
{
    Block,
    ReplaceUrl,
    SetHeader,
    ReplaceBody,
    ReplaceResponse,
}

/// <summary>Satu aturan intercept / breakpoint (port iOS InterceptRule, v1.0.98): `match` = substring URL.</summary>
public sealed class InterceptRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Match { get; set; } = "";
    public InterceptMode Mode { get; set; } = InterceptMode.Intercept;
    public InterceptAction Action { get; set; } = InterceptAction.Block;
    public string Value { get; set; } = "";
    public string Header { get; set; } = "";
    public bool Enabled { get; set; } = true;

    public string ModeLabel => Mode == InterceptMode.Intercept ? "Intercept" : "Breakpoint";

    public string ActionLabel => Action switch
    {
        InterceptAction.Block => "Blokir request",
        InterceptAction.ReplaceUrl => "Ganti URL",
        InterceptAction.SetHeader => "Set header",
        InterceptAction.ReplaceBody => "Ganti body",
        InterceptAction.ReplaceResponse => "Ganti respons",
        _ => Action.ToString(),
    };

    public override string ToString() =>
        Name + " — " + ModeLabel + " / " + ActionLabel + " — " + Match + (Enabled ? "" : " (nonaktif)");

    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>JSON untuk intercept.js: mode/action sebagai string lowercase ala iOS.</summary>
    public Dictionary<string, object> ToJsDict() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["match"] = Match,
        ["mode"] = Mode == InterceptMode.Intercept ? "intercept" : "breakpoint",
        ["action"] = Action switch
        {
            InterceptAction.Block => "block",
            InterceptAction.ReplaceUrl => "replaceURL",
            InterceptAction.SetHeader => "setHeader",
            InterceptAction.ReplaceBody => "replaceBody",
            InterceptAction.ReplaceResponse => "replaceResponse",
            _ => "block",
        },
        ["value"] = Value,
        ["header"] = Header,
        ["enabled"] = Enabled,
    };

    public static InterceptRule? FromJsDict(JsonElement el)
    {
        try
        {
            var rule = new InterceptRule();
            if (el.TryGetProperty("id", out var id)) rule.Id = id.GetString() ?? rule.Id;
            if (el.TryGetProperty("name", out var n)) rule.Name = n.GetString() ?? "";
            if (el.TryGetProperty("match", out var m)) rule.Match = m.GetString() ?? "";
            if (el.TryGetProperty("mode", out var mo)) rule.Mode = mo.GetString() == "breakpoint" ? InterceptMode.Breakpoint : InterceptMode.Intercept;
            if (el.TryGetProperty("action", out var a)) rule.Action = a.GetString() switch
            {
                "replaceURL" => InterceptAction.ReplaceUrl,
                "setHeader" => InterceptAction.SetHeader,
                "replaceBody" => InterceptAction.ReplaceBody,
                "replaceResponse" => InterceptAction.ReplaceResponse,
                _ => InterceptAction.Block,
            };
            if (el.TryGetProperty("value", out var v)) rule.Value = v.GetString() ?? "";
            if (el.TryGetProperty("header", out var h)) rule.Header = h.GetString() ?? "";
            if (el.TryGetProperty("enabled", out var e)) rule.Enabled = e.GetBoolean();
            return rule;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Store aturan intercept (port iOS loadInterceptRules/saveInterceptRules):
/// file mdm-intercept-rules.json di folder AppData. Aturan di-push ke
/// halaman aktif lewat BuildPushScript() setelah tiap navigasi.
/// </summary>
public sealed class InterceptRuleStore
{
    public static string DefaultPath =>
        Path.Combine(DownloadPaths.AppDataFolder, "mdm-intercept-rules.json");

    public List<InterceptRule> Rules { get; private set; } = new();
    public bool Enabled { get; set; } = true;

    public static InterceptRuleStore Load(string? path = null)
    {
        var store = new InterceptRuleStore();
        try
        {
            var file = path ?? DefaultPath;
            if (!File.Exists(file)) return store;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return store;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (InterceptRule.FromJsDict(el) is { } rule) store.Rules.Add(rule);
            }
        }
        catch { }
        return store;
    }

    public void Save(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var arr = Rules.Select(r => r.ToJsDict()).ToList();
            File.WriteAllText(file, JsonSerializer.Serialize(arr));
        }
        catch { }
    }

    /// <summary>Skrip push aturan ke halaman (port iOS applyInterceptRules).</summary>
    public string BuildPushScript()
    {
        var arr = Rules.Select(r => r.ToJsDict()).ToList();
        return "window.__mdmInterceptRules = "
            + JsonSerializer.Serialize(arr)
            + "; window.__mdmInterceptOn = " + (Enabled ? "true" : "false") + ";";
    }

    /// <summary>Skrip resolve breakpoint (port iOS resolveBreakpoint): action "continue" | "cancel".</summary>
    public static string BuildResolveScript(string bpId, string action,
        string? newUrl, Dictionary<string, string>? newHeaders, string? newBody)
    {
        var args = new List<object?>
        {
            bpId,
            action,
            newUrl,
            newHeaders,
            newBody,
        };
        return "if (window.__mdmBreakpointResolve) window.__mdmBreakpointResolve.apply(null, "
            + JsonSerializer.Serialize(args) + ");";
    }
}
