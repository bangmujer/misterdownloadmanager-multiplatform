using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Kripto MEGA (port Dart mega_client.dart):
/// kunci file tersimpan "merged" (16 byte pertama = AES key XOR 16 byte
/// kedua/MAC); unmerge = XOR. File diunduh terenkripsi AES-128-CTR
/// (IV = nonce 8 byte + 8 byte nol) lalu didekripsi streaming.
/// Atribut ("MEGA" + JSON {"n": nama}) dienkripsi AES-128-CBC tanpa
/// padding, IV nol. Kunci folder dibuka dengan AES-128-ECB.
/// .NET 8 tidak punya mode CTR di Aes — CTR diimplementasikan manual:
/// enkripsi blok counter dengan ECB lalu XOR (itu definisi CTR).
/// </summary>
public static class MegaCrypto
{
    public static byte[] Base64UrlDecode(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        while (t.Length % 4 != 0) t += '=';
        return Convert.FromBase64String(t);
    }

    public static byte[] Base64DecodePadded(string s)
    {
        var t = s;
        while (t.Length % 4 != 0) t += '=';
        return Convert.FromBase64String(t);
    }

    /// <summary>Unmerge kunci 32 byte: 16 byte pertama XOR 16 byte kedua. XOR inversnya sendiri (merge = unmerge).</summary>
    public static byte[] UnmergeKey(byte[] merged)
    {
        if (merged.Length < 32) return merged.ToArray();
        var outp = merged.ToArray();
        for (var i = 0; i < 16; i++) outp[i] ^= outp[16 + i];
        return outp;
    }

    public static byte[] MergeKey(byte[] unmerged) => UnmergeKey(unmerged);

    public static byte[] EcbDecrypt(byte[] key16, byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = key16;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        using var dec = aes.CreateDecryptor();
        return dec.TransformFinalBlock(data, 0, data.Length);
    }

    public static byte[] CbcDecryptNoPadding(byte[] key16, byte[] data)
    {
        using var aes = Aes.Create();
        aes.Key = key16;
        aes.IV = new byte[16];
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        using var dec = aes.CreateDecryptor();
        return dec.TransformFinalBlock(data, 0, data.Length);
    }

    /// <summary>Dekripsi atribut MEGA ("MEGA" + JSON + NUL padding) → nama file, atau null.</summary>
    public static string? DecryptAttrs(string atB64, byte[] aesKey)
    {
        try
        {
            var enc = Base64DecodePadded(atB64);
            if (enc.Length == 0 || enc.Length % 16 != 0) return null;
            var plain = CbcDecryptNoPadding(aesKey, enc);
            if (plain.Length < 4 || plain[0] != 0x4D || plain[1] != 0x45 || plain[2] != 0x47 || plain[3] != 0x41)
                return null;
            var end = 4;
            while (end < plain.Length && plain[end] != 0) end++;
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(plain, 4, end - 4));
            var n = doc.RootElement.TryGetProperty("n", out var nEl) ? nEl.GetString() : null;
            return string.IsNullOrEmpty(n) ? null : n;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Dekripsi file terenkripsi (AES-128-CTR) streaming, chunk 4 MB.
    /// [key32] = kunci merged 32 byte (di-unmerge di dalam).
    /// </summary>
    public static async Task DecryptFileAsync(
        string encryptedPath,
        string outputPath,
        byte[] key32,
        IProgress<long>? progress = null,
        CancellationToken token = default)
    {
        var unmerged = UnmergeKey(key32);
        var keyBytes = unmerged[..16];
        var nonce = unmerged[16..24];
        var iv = new byte[16];
        Array.Copy(nonce, 0, iv, 0, 8);

        using var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        using var enc = aes.CreateEncryptor();

        var counter = (byte[])iv.Clone();
        var keystream = new byte[16];
        var ksPos = 16; // habis → buat blok keystream baru
        long done = 0;

        await using var input = new FileStream(encryptedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        await using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
        var buf = new byte[4 * 1024 * 1024];
        var outBuf = new byte[buf.Length];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = await input.ReadAsync(buf, token);
            if (read == 0) break;
            var outLen = 0;
            for (var i = 0; i < read; i++)
            {
                if (ksPos == 16)
                {
                    enc.TransformBlock(counter, 0, 16, keystream, 0);
                    IncrementCounter(counter);
                    ksPos = 0;
                }
                outBuf[outLen++] = (byte)(buf[i] ^ keystream[ksPos++]);
            }
            await output.WriteAsync(outBuf.AsMemory(0, outLen), token);
            done += read;
            progress?.Report(done);
        }
    }

    /// <summary>Counter 128-bit big-endian (byte terakhir = LSB).</summary>
    private static void IncrementCounter(byte[] counter)
    {
        for (var i = 15; i >= 0; i--)
        {
            if (++counter[i] != 0) break;
        }
    }
}
