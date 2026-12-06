using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>Galat backup/restore (pesan id-ID untuk UI).</summary>
public sealed class BackupException : Exception
{
    public BackupException(string message) : base(message) { }
}

/// <summary>Satu login di vault (hanya id + kata sandi; situs/username ada di mdm-logins.json).</summary>
public sealed class VaultLogin
{
    public string Id { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>Secret API Tester satu request (kunci SecretStore api-request-{id}-*).</summary>
public sealed class VaultApiSecret
{
    public string RequestId { get; set; } = "";
    public string? Password { get; set; }
    public string? Token { get; set; }
    public string? Key { get; set; }
}

/// <summary>
/// Isi vault (port iOS VaultPayload). Beda dari iOS: TIDAK ada remoteToken
/// (token server FileSharing multiplatform dibuat baru tiap server jalan,
/// bukan nilai persisten) — sebagai gantinya ada teraboxNdus + aiKey,
/// yang di multiplatform tersimpan di luar Keychain (settings/SecretStore).
/// </summary>
public sealed class VaultPayload
{
    public List<VaultLogin> Passwords { get; set; } = new();
    public Dictionary<string, string> Debrid { get; set; } = new();
    public string? TeraboxNdus { get; set; }
    public string? AiKey { get; set; }
    public List<VaultApiSecret> ApiSecrets { get; set; } = new();

    public bool IsEmpty => Passwords.Count == 0 && Debrid.Count == 0
        && string.IsNullOrEmpty(TeraboxNdus) && string.IsNullOrEmpty(AiKey)
        && ApiSecrets.Count == 0;

    public int SecretCount => Debrid.Count + ApiSecrets.Count
        + (string.IsNullOrEmpty(TeraboxNdus) ? 0 : 1)
        + (string.IsNullOrEmpty(AiKey) ? 0 : 1);
}

/// <summary>Manifest di dalam tar (port iOS BackupManifest).</summary>
public sealed class BackupManifest
{
    public int FormatVersion { get; set; } = 1;
    public string AppVersion { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public bool IncludesFiles { get; set; }
    public bool HasVault { get; set; }
    public List<string> Files { get; set; } = new();
}

/// <summary>
/// Kripto vault + envelope (port iOS BackupCrypto + BackupEnvelope).
/// Format vault.json: {version:1, kdf:"PBKDF2-HMAC-SHA256",
/// iterations:100000, salt:base64, blob:base64} — blob = combined AES-GCM
/// (nonce 12B + ciphertext + tag 16B), kunci 32B dari PBKDF2-HMAC-SHA256.
/// Format file terenkripsi: "MDM1" + salt(16) + [u32be len + combined]*,
/// chunk plaintext 1 MiB. File tanpa magic = .tgz polos lama, tetap bisa
/// di-restore. Layout ini SAMA dengan iOS, jadi formatnya kompatibel.
/// </summary>
public static class BackupCrypto
{
    public const int Iterations = 100_000;
    public const int SaltLength = 16;
    public const int KeyLength = 32;

    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, KeyLength);

    /// <summary>Seal AES-GCM: combined = nonce(12) + ciphertext + tag(16).</summary>
    public static byte[] SealAesGcm(byte[] plain, byte[] key)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }
        var combined = new byte[12 + cipher.Length + 16];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(cipher, 0, combined, 12, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, 12 + cipher.Length, 16);
        return combined;
    }

    public static byte[] OpenAesGcm(byte[] combined, byte[] key)
    {
        if (combined.Length < 12 + 16) throw new BackupException("Vault rusak.");
        var nonce = combined.AsSpan(0, 12).ToArray();
        var tag = combined.AsSpan(combined.Length - 16, 16).ToArray();
        var cipher = combined.AsSpan(12, combined.Length - 28).ToArray();
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
        }
        catch (CryptographicException)
        {
            throw new BackupException("Passphrase salah — vault tidak bisa dibuka.");
        }
        return plain;
    }

    public static string SealVault(VaultPayload payload, string passphrase)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var key = DeriveKey(passphrase, salt);
        var plain = JsonSerializer.SerializeToUtf8Bytes(payload, _camel);
        var blob = SealAesGcm(plain, key);
        var vault = new Dictionary<string, object>
        {
            ["version"] = 1,
            ["kdf"] = "PBKDF2-HMAC-SHA256",
            ["iterations"] = Iterations,
            ["salt"] = Convert.ToBase64String(salt),
            ["blob"] = Convert.ToBase64String(blob),
        };
        return JsonSerializer.Serialize(vault, _camel);
    }

    public static VaultPayload OpenVault(string vaultJson, string passphrase)
    {
        try
        {
            using var doc = JsonDocument.Parse(vaultJson);
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != 1)
                throw new BackupException("Format vault tidak didukung.");
            var salt = Convert.FromBase64String(root.GetProperty("salt").GetString() ?? "");
            var blob = Convert.FromBase64String(root.GetProperty("blob").GetString() ?? "");
            var key = DeriveKey(passphrase, salt);
            var plain = OpenAesGcm(blob, key);
            return JsonSerializer.Deserialize<VaultPayload>(plain, _camel)
                ?? throw new BackupException("Isi vault tidak bisa dibaca.");
        }
        catch (BackupException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            throw new BackupException("Vault rusak: " + ex.Message);
        }
    }
}

/// <summary>Envelope luar: seluruh file backup terenkripsi (port iOS BackupEnvelope).</summary>
public static class BackupEnvelope
{
    public static readonly byte[] Magic = Encoding.ASCII.GetBytes("MDM1");
    public const int ChunkPlainSize = 1024 * 1024;

    public static bool IsEncrypted(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read);
            var head = new byte[4];
            return fs.Read(head, 0, 4) == 4 && head.SequenceEqual(Magic);
        }
        catch
        {
            return false;
        }
    }

    public static void Seal(string inputPath, string outputPath, string passphrase)
    {
        var salt = RandomNumberGenerator.GetBytes(BackupCrypto.SaltLength);
        var key = BackupCrypto.DeriveKey(passphrase, salt);
        using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read);
        using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        output.Write(Magic, 0, Magic.Length);
        output.Write(salt, 0, salt.Length);
        var buf = new byte[ChunkPlainSize];
        while (true)
        {
            var n = 0;
            while (n < buf.Length)
            {
                var r = input.Read(buf, n, buf.Length - n);
                if (r == 0) break;
                n += r;
            }
            if (n == 0) break;
            var combined = BackupCrypto.SealAesGcm(buf.AsSpan(0, n).ToArray(), key);
            var len = BitConverter.GetBytes((uint)combined.Length);
            if (BitConverter.IsLittleEndian) Array.Reverse(len);
            output.Write(len, 0, 4);
            output.Write(combined, 0, combined.Length);
        }
    }

    public static void Open(string inputPath, string outputPath, string passphrase)
    {
        using var input = new FileStream(inputPath, FileMode.Open, FileAccess.Read);
        using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        var head = new byte[4];
        if (input.Read(head, 0, 4) != 4 || !head.SequenceEqual(Magic))
            throw new BackupException("Bukan backup terenkripsi.");
        var salt = new byte[BackupCrypto.SaltLength];
        if (input.Read(salt, 0, salt.Length) != salt.Length)
            throw new BackupException("Salt backup hilang.");
        var key = BackupCrypto.DeriveKey(passphrase, salt);
        var chunkIndex = 0;
        while (true)
        {
            var lenBytes = new byte[4];
            var read = 0;
            while (read < 4)
            {
                var r = input.Read(lenBytes, read, 4 - read);
                if (r == 0) break;
                read += r;
            }
            if (read == 0) break;
            if (read != 4) throw new BackupException("Backup terpotong.");
            if (BitConverter.IsLittleEndian) Array.Reverse(lenBytes);
            var sealedLen = BitConverter.ToUInt32(lenBytes, 0);
            if (sealedLen == 0 || sealedLen > ChunkPlainSize + 64)
                throw new BackupException("Blok backup rusak.");
            var sealedData = new byte[sealedLen];
            var got = 0;
            while (got < (int)sealedLen)
            {
                var r = input.Read(sealedData, got, (int)sealedLen - got);
                if (r == 0) break;
                got += r;
            }
            if (got != (int)sealedLen) throw new BackupException("Backup terpotong.");
            byte[] plain;
            try
            {
                plain = BackupCrypto.OpenAesGcm(sealedData, key);
            }
            catch (BackupException)
            {
                // Gagal di chunk pertama = passphrase salah; chunk
                // berikutnya sudah membuktikan passphrase benar, jadi
                // gagal di sana = korupsi, bukan passphrase salah.
                if (chunkIndex == 0) throw;
                throw new BackupException("Blok backup rusak.");
            }
            output.Write(plain, 0, plain.Length);
            chunkIndex++;
        }
    }
}

/// <summary>Input pembuatan backup (dibangun UI/kolektor per platform).</summary>
public sealed class BackupInput
{
    public string AppVersion { get; set; } = "";
    public string Platform { get; set; } = "";
    public bool IncludeFiles { get; set; } = true;
    public string Passphrase { get; set; } = "";
    /// <summary>Nama di dalam tar → isi byte. Nama yang dipakai: manifest.json, mdm-state.json, mdm-browser-settings.json, mdm-browser-history.json, mdm-reading-list.json, mdm-logins.json, mdm-browser-tabs.json, mdm-ai-chats.json, mdm-api-requests.json, mdm-intercept-rules.json.</summary>
    public Dictionary<string, byte[]> JsonFiles { get; set; } = new();
    /// <summary>File unduhan: path relatif di bawah Downloads/ + path penuh di disk.</summary>
    public List<(string Relative, string FullPath)> Downloads { get; set; } = new();
    public VaultPayload? Vault { get; set; }
}

public sealed class BackupSummary
{
    public string FileName { get; set; } = "";
    public long TotalBytes { get; set; }
    public int JsonFileCount { get; set; }
    public int DownloadsFileCount { get; set; }
    public long DownloadsBytes { get; set; }
    public int LoginCount { get; set; }
    public int SecretCount { get; set; }
}

/// <summary>Hasil restore (staging dir dihapus saat Dispose).</summary>
public sealed class RestoreData : IDisposable
{
    public BackupManifest Manifest { get; set; } = new();
    /// <summary>Nama di dalam tar → isi byte (hanya file JSON; Downloads dibaca dari StagingDir).</summary>
    public Dictionary<string, byte[]> JsonFiles { get; set; } = new();
    /// <summary>Path relatif file unduhan di bawah Downloads/ (ada di StagingDir/extracted/Downloads/).</summary>
    public List<string> DownloadNames { get; set; } = new();
    public VaultPayload? Vault { get; set; }
    public string StagingDir { get; set; } = "";

    public void Dispose()
    {
        try
        {
            if (StagingDir.Length > 0 && Directory.Exists(StagingDir))
                Directory.Delete(StagingDir, recursive: true);
        }
        catch { }
    }
}

/// <summary>Engine backup & restore (port iOS BackupEngine).</summary>
public static class BackupEngine
{
    public const int FormatVersion = 1;
    public const string ManifestName = "manifest.json";
    public const string VaultName = "vault.json";
    public const string DownloadsPrefix = "Downloads/";

    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static BackupSummary CreateBackup(BackupInput input, string outputPath)
    {
        if (string.IsNullOrEmpty(input.Passphrase))
            throw new BackupException("Backup ini terenkripsi — passphrase wajib diisi.");
        var hasVault = input.Vault != null && !input.Vault.IsEmpty;
        var includedJson = input.JsonFiles.Keys.OrderBy(k => k).ToList();
        if (includedJson.Count == 0 && input.Downloads.Count == 0 && !hasVault)
            throw new BackupException("Tidak ada data untuk di-backup.");

        var workDir = Path.Combine(Path.GetTempPath(), "mdm-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        try
        {
            var manifest = new BackupManifest
            {
                FormatVersion = FormatVersion,
                AppVersion = input.AppVersion,
                CreatedAt = DateTimeOffset.UtcNow.ToString("o"),
                IncludesFiles = input.IncludeFiles,
                HasVault = hasVault,
                Files = includedJson,
            };
            var tarPath = Path.Combine(workDir, "backup.tar");
            long downloadsBytes = 0;
            var downloadsCount = 0;
            using (var tarStream = new FileStream(tarPath, FileMode.Create, FileAccess.Write))
            using (var writer = new TarWriter(tarStream, TarEntryFormat.Gnu, leaveOpen: true))
            {
                WriteEntry(writer, ManifestName, JsonSerializer.SerializeToUtf8Bytes(manifest, _camel));
                foreach (var name in includedJson)
                    WriteEntry(writer, name, input.JsonFiles[name]);
                if (hasVault)
                    WriteEntry(writer, VaultName, Encoding.UTF8.GetBytes(BackupCrypto.SealVault(input.Vault!, input.Passphrase)));
                if (input.IncludeFiles)
                {
                    foreach (var (relative, fullPath) in input.Downloads)
                    {
                        var info = new FileInfo(fullPath);
                        if (!info.Exists) continue;
                        if (string.Equals(info.Extension, ".part", StringComparison.OrdinalIgnoreCase)) continue;
                        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read);
                        var entry = new GnuTarEntry(TarEntryType.RegularFile, DownloadsPrefix + relative.Replace('\\', '/'));
                        entry.DataStream = fs;
                        writer.WriteEntry(entry);
                        downloadsBytes += info.Length;
                        downloadsCount++;
                    }
                }
            }
            // Writer + stream SUDAH di-dispose (end-of-archive + flush)
            // SEBELUM gzip membaca file tar — kalau tidak, blok terakhir
            // masih di buffer dan tar hasil gzip terpotong.
            var summary = new BackupSummary
            {
                JsonFileCount = includedJson.Count,
                DownloadsFileCount = downloadsCount,
                DownloadsBytes = downloadsBytes,
                LoginCount = input.Vault?.Passwords.Count ?? 0,
                SecretCount = input.Vault?.SecretCount ?? 0,
            };
            var gzPath = Path.Combine(workDir, "backup.tgz");
            using (var tarIn = new FileStream(tarPath, FileMode.Open, FileAccess.Read))
            using (var gzOut = new FileStream(gzPath, FileMode.Create, FileAccess.Write))
            using (var gz = new GZipStream(gzOut, CompressionLevel.Optimal))
            {
                tarIn.CopyTo(gz, 64 * 1024);
            }
            BackupEnvelope.Seal(gzPath, outputPath, input.Passphrase);
            summary.TotalBytes = new FileInfo(outputPath).Length;
            summary.FileName = Path.GetFileName(outputPath);
            return summary;
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    private static void WriteEntry(TarWriter writer, string name, byte[] data)
    {
        using var ms = new MemoryStream(data);
        var entry = new GnuTarEntry(TarEntryType.RegularFile, name);
        entry.DataStream = ms;
        writer.WriteEntry(entry);
    }

    public static RestoreData RestoreBackup(string inputPath, string? passphrase)
    {
        var staging = Path.Combine(Path.GetTempPath(), "mdm-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var result = new RestoreData { StagingDir = staging };
        try
        {
            var inputCopy = Path.Combine(staging, "input.bin");
            File.Copy(inputPath, inputCopy);
            string plainTgz;
            if (BackupEnvelope.IsEncrypted(inputCopy))
            {
                if (string.IsNullOrEmpty(passphrase))
                    throw new BackupException("Backup ini terenkripsi — masukkan passphrase untuk membukanya.");
                var decrypted = Path.Combine(staging, "decrypted.tgz");
                BackupEnvelope.Open(inputCopy, decrypted, passphrase);
                plainTgz = decrypted;
            }
            else
            {
                plainTgz = inputCopy;
            }
            var tarPath = Path.Combine(staging, "backup.tar");
            using (var gzIn = new FileStream(plainTgz, FileMode.Open, FileAccess.Read))
            using (var gz = new GZipStream(gzIn, CompressionMode.Decompress))
            using (var tarOut = new FileStream(tarPath, FileMode.Create, FileAccess.Write))
            {
                gz.CopyTo(tarOut, 64 * 1024);
            }
            var extractedDir = Path.Combine(staging, "extracted");
            Directory.CreateDirectory(extractedDir);
            using (var tarIn = new FileStream(tarPath, FileMode.Open, FileAccess.Read))
            using (var reader = new TarReader(tarIn, leaveOpen: true))
            {
                TarEntry? entry;
                while ((entry = reader.GetNextEntry()) != null)
                {
                    if (entry.EntryType != TarEntryType.RegularFile) continue;
                    var name = entry.Name.Replace('\\', '/');
                    if (name.Length == 0 || Path.IsPathRooted(name) || name.Split('/').Contains("..")) continue;
                    var dest = Path.Combine(extractedDir, name.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    using var outFs = new FileStream(dest, FileMode.Create, FileAccess.Write);
                    entry.DataStream?.CopyTo(outFs, 64 * 1024);
                    if (name.StartsWith(DownloadsPrefix, StringComparison.Ordinal))
                        result.DownloadNames.Add(name[DownloadsPrefix.Length..]);
                }
            }
            var manifestPath = Path.Combine(extractedDir, ManifestName);
            if (!File.Exists(manifestPath))
                throw new BackupException("File backup rusak atau bukan backup MJR Browser: manifest.json hilang/rusak");
            BackupManifest manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath), _camel)
                    ?? throw new BackupException("File backup rusak atau bukan backup MJR Browser: manifest.json hilang/rusak");
            }
            catch (JsonException)
            {
                throw new BackupException("File backup rusak atau bukan backup MJR Browser: manifest.json hilang/rusak");
            }
            if (manifest.FormatVersion != FormatVersion)
                throw new BackupException($"Format backup versi {manifest.FormatVersion} tidak didukung app ini.");
            result.Manifest = manifest;
            if (manifest.HasVault)
            {
                var vaultPath = Path.Combine(extractedDir, VaultName);
                if (!File.Exists(vaultPath))
                    throw new BackupException("File backup rusak atau bukan backup MJR Browser: vault.json hilang/rusak");
                if (string.IsNullOrEmpty(passphrase))
                    throw new BackupException("Backup ini terenkripsi — masukkan passphrase untuk membukanya.");
                result.Vault = BackupCrypto.OpenVault(File.ReadAllText(vaultPath), passphrase);
            }
            foreach (var name in manifest.Files)
            {
                var src = Path.Combine(extractedDir, name.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src)) continue;
                result.JsonFiles[name] = File.ReadAllBytes(src);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
