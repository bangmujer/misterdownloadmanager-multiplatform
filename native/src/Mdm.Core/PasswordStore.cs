using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Manajer kata sandi (port lib/src/passwords/password_manager.dart).
/// Entri disimpan sebagai JSON di SecretStore (kunci 'mdm_passwords_v1')
/// — terenkripsi di perangkat ini saja, sama seperti Flutter.
/// </summary>
public sealed class PasswordEntry
{
    public string Id { get; set; } = "";
    public string Site { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}

public static class PasswordStore
{
    private const string Key = "mdm_passwords_v1";

    public static List<PasswordEntry> Load()
    {
        try
        {
            var raw = SecretStore.Get(Key);
            if (string.IsNullOrEmpty(raw)) return new List<PasswordEntry>();
            return JsonSerializer.Deserialize<List<PasswordEntry>>(raw) ?? new List<PasswordEntry>();
        }
        catch
        {
            return new List<PasswordEntry>();
        }
    }

    public static void Save(List<PasswordEntry> entries) =>
        SecretStore.Set(Key, JsonSerializer.Serialize(entries));

    public static List<PasswordEntry> ForHost(string host)
    {
        var h = host.ToLowerInvariant();
        return Load().Where(e => e.Site.ToLowerInvariant() == h).ToList();
    }
}

/// Buat kata sandi acak 16 karakter (huruf + angka + simbol).
/// Tiap kelas dijamin muncul minimal sekali, posisi diacak — sama
/// seperti sumber Dart (tes "mixed chars" di CI pernah gagal sesekali
/// sebelum jaminan ini ditambahkan di run #66).
public static class PasswordGenerator
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Digits = "0123456789";
    private const string Symbols = "!@#$%^&*";

    public static string Generate(int length = 16)
    {
        var all = Lower + Upper + Digits + Symbols;
        var chars = new List<char>
        {
            Lower[RandomNumberGenerator.GetInt32(Lower.Length)],
            Upper[RandomNumberGenerator.GetInt32(Upper.Length)],
            Digits[RandomNumberGenerator.GetInt32(Digits.Length)],
            Symbols[RandomNumberGenerator.GetInt32(Symbols.Length)],
        };
        var n = Math.Max(length, chars.Count);
        for (var i = chars.Count; i < n; i++)
        {
            chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        }
        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }
}

/// Script isi-otomatis untuk halaman web: isi kolom kata sandi +
/// kolom nama pengguna di depannya dengan kredensial tersimpan.
/// Nilai disisipkan sebagai string JSON (aman dari kutip) — skrip
/// yang sama persis dengan sumber Dart.
public static class AutofillScript
{
    public static string Build(PasswordEntry entry)
    {
        var user = JsonSerializer.Serialize(entry.Username);
        var pass = JsonSerializer.Serialize(entry.Password);
        var sb = new StringBuilder();
        sb.Append("(function() {");
        sb.Append(" var pw = document.querySelector('input[type=\"password\"]');");
        sb.Append(" if (!pw) return 'no-password-field';");
        sb.Append(" var form = pw.form || pw.closest('form') || document;");
        sb.Append(" var user = form.querySelector('input[type=\"email\"], input[type=\"text\"], input[name*=\"user\" i], input[name*=\"email\" i]');");
        sb.Append(" if (user) {");
        sb.Append("  user.focus();");
        sb.Append("  user.value = ").Append(user).Append(";");
        sb.Append("  user.dispatchEvent(new Event('input', {bubbles: true}));");
        sb.Append("  user.dispatchEvent(new Event('change', {bubbles: true}));");
        sb.Append(" }");
        sb.Append(" pw.focus();");
        sb.Append(" pw.value = ").Append(pass).Append(";");
        sb.Append(" pw.dispatchEvent(new Event('input', {bubbles: true}));");
        sb.Append(" pw.dispatchEvent(new Event('change', {bubbles: true}));");
        sb.Append(" return 'filled';");
        sb.Append("})();");
        return sb.ToString();
    }
}
