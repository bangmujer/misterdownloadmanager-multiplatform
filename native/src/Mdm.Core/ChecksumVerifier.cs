using System.Security.Cryptography;

namespace Mdm.Core;

/// <summary>
/// Verifikasi checksum file unduhan (port iOS: MD5 / SHA-1 / SHA-256).
/// Checksum yang diharapkan diisi user (mis. dari dialog Tempel Link) atau
/// dari sumber yang menyediakannya; file yang hash-nya tidak cocok ditandai
/// Gagal dengan pesan yang jelas, bukan diam-diam dianggap selesai.
/// </summary>
public static class ChecksumVerifier
{
    public static string Compute(string path, string algorithm)
    {
        using var stream = File.OpenRead(path);
        using HashAlgorithm hash = algorithm.ToUpperInvariant() switch
        {
            "MD5" => MD5.Create(),
            "SHA1" or "SHA-1" => SHA1.Create(),
            "SHA256" or "SHA-256" => SHA256.Create(),
            _ => throw new ArgumentException($"Algoritma checksum tidak dikenal: {algorithm}", nameof(algorithm)),
        };
        var bytes = hash.ComputeHash(stream);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>Bandingkan hash file dengan yang diharapkan (tanpa spasi, huruf bebas).</summary>
    public static bool Verify(string path, string algorithm, string expected)
    {
        var clean = expected.Trim().ToLowerInvariant();
        if (clean.Length == 0) return true;
        return Compute(path, algorithm) == clean;
    }
}
