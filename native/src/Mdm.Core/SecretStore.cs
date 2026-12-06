using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Penyimpanan rahasia lokal (kunci API AI, kata sandi, cookie).
/// Port flutter_secure_storage: Windows memakai DPAPI (ProtectedData,
/// lingkup pengguna saat ini); Linux memakai AES-256-GCM dengan kunci
/// acak 32 byte di file `mdm_secret_key` (mode 0600) — itu obfuskasi
/// tingkat berkas, bukan brankas sistem (Linux tidak punya brankas
/// universal); jujur dicatat, bukan diklaim setara Keychain/Keystore.
/// Nilai disimpan sebagai JSON { kunci: base64(iv+ciphertext) } di
/// `mdm_secrets.json` di folder data aplikasi.
/// </summary>
public static class SecretStore
{
    private static readonly object Lock = new();
    private static readonly string SecretsPath = Path.Combine(DownloadPaths.AppDataFolder, "mdm_secrets.json");
    private static readonly string KeyPath = Path.Combine(DownloadPaths.AppDataFolder, "mdm_secret_key");
    private static Dictionary<string, string>? _cache;

    public static string? Get(string key)
    {
        lock (Lock)
        {
            var dict = LoadLocked();
            if (!dict.TryGetValue(key, out var cipherB64)) return null;
            try
            {
                var cipher = Convert.FromBase64String(cipherB64);
                return Decrypt(cipher);
            }
            catch
            {
                return null;
            }
        }
    }

    public static void Set(string key, string value)
    {
        lock (Lock)
        {
            var dict = LoadLocked();
            dict[key] = Convert.ToBase64String(Encrypt(value));
            SaveLocked(dict);
        }
    }

    public static void Delete(string key)
    {
        lock (Lock)
        {
            var dict = LoadLocked();
            if (dict.Remove(key)) SaveLocked(dict);
        }
    }

    private static Dictionary<string, string> LoadLocked()
    {
        if (_cache != null) return _cache;
        try
        {
            if (File.Exists(SecretsPath))
            {
                var json = File.ReadAllText(SecretsPath);
                _cache = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                    ?? new Dictionary<string, string>();
                return _cache;
            }
        }
        catch { /* berkas rusak -> mulai kosong */ }
        _cache = new Dictionary<string, string>();
        return _cache;
    }

    private static void SaveLocked(Dictionary<string, string> dict)
    {
        try
        {
            Directory.CreateDirectory(DownloadPaths.AppDataFolder);
            var tmp = SecretsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(dict));
            File.Move(tmp, SecretsPath, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                try { File.SetUnixFileMode(SecretsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
            }
        }
        catch { /* penyimpanan gagal -> nilai hanya di memori */ }
    }

    private static byte[] Encrypt(string plain)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        if (OperatingSystem.IsWindows())
        {
            return ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
        }
        var key = GetOrCreateKey();
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using (var gcm = new AesGcm(key, AesGcm.TagByteSizes.MaxSize))
        {
            gcm.Encrypt(nonce, plainBytes, cipher, tag);
        }
        var out_ = new byte[nonce.Length + tag.Length + cipher.Length];
        nonce.CopyTo(out_, 0);
        tag.CopyTo(out_, nonce.Length);
        cipher.CopyTo(out_, nonce.Length + tag.Length);
        return out_;
    }

    private static string Decrypt(byte[] cipher)
    {
        if (OperatingSystem.IsWindows())
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(cipher, null, DataProtectionScope.CurrentUser));
        }
        var key = GetOrCreateKey();
        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        var nonce = cipher.AsSpan(0, nonceSize).ToArray();
        var tag = cipher.AsSpan(nonceSize, tagSize).ToArray();
        var body = cipher.AsSpan(nonceSize + tagSize).ToArray();
        var plain = new byte[body.Length];
        using (var gcm = new AesGcm(key, tagSize))
        {
            gcm.Decrypt(nonce, body, tag, plain);
        }
        return Encoding.UTF8.GetString(plain);
    }

    private static byte[] GetOrCreateKey()
    {
        try
        {
            if (File.Exists(KeyPath)) return Convert.FromBase64String(File.ReadAllText(KeyPath).Trim());
        }
        catch { }
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Directory.CreateDirectory(DownloadPaths.AppDataFolder);
            File.WriteAllText(KeyPath, Convert.ToBase64String(key));
            if (!OperatingSystem.IsWindows())
            {
                try { File.SetUnixFileMode(KeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
            }
        }
        catch { }
        return key;
    }
}
