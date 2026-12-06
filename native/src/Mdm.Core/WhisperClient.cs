using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mdm.Core;

/// <summary>
/// Transkripsi suara via endpoint OpenAI-compatible /audio/transcriptions
/// (Whisper). Dipakai input suara desktop (v0.6.0, port iOS: voice input)
/// dan transkrip 90 detik pertama lampiran video. Tidak semua provider
/// OpenAI-compatible menyediakan endpoint ini — bila 404, kembalikan
/// pesan yang jelas, bukan crash.
/// </summary>
public sealed class WhisperClient
{
    private readonly AiSettings _settings;
    private readonly HttpClient _http;

    public WhisperClient(AiSettings settings, HttpClient? http = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    }

    public bool Configured => _settings.Configured;

    /// <summary>Transkrip file WAV/MP3; kembalikan teksnya (atau null bila endpoint tidak tersedia).</summary>
    public async Task<(string? Text, string? Error)> TranscribeAsync(
        string audioPath, string model = "whisper-1", CancellationToken token = default)
    {
        if (!Configured) return (null, "Kunci API belum diisi.");
        if (!File.Exists(audioPath)) return (null, "File audio tidak ada.");
        try
        {
            using var form = new MultipartFormDataContent();
            var bytes = await File.ReadAllBytesAsync(audioPath, token);
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(fileContent, "file", Path.GetFileName(audioPath));
            form.Add(new StringContent(model), "model");
            using var req = new HttpRequestMessage(HttpMethod.Post,
                _settings.BaseUrl.TrimEnd('/') + "/audio/transcriptions")
            {
                Content = form,
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
            using var res = await _http.SendAsync(req, token);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (null, "Provider AI ini tidak menyediakan transkripsi suara (/audio/transcriptions).");
            res.EnsureSuccessStatusCode();
            var doc = await res.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: token);
            var text = doc?["text"]?.GetValue<string>();
            return string.IsNullOrWhiteSpace(text) ? (null, "Transkripsi kosong.") : (text.Trim(), null);
        }
        catch (Exception ex)
        {
            return (null, "Transkripsi gagal: " + ex.Message);
        }
    }
}
