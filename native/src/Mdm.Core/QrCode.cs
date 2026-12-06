using System.IO.Compression;
using QRCoder;
using ZXing;
using ZXing.Common;

namespace Mdm.Core;

/// <summary>
/// Kode QR (port lib/src/tools/qr_scanner.dart).
/// Encode: QRCoder, level koreksi L, modul 8px + zona tenang 4 modul
/// (sama seperti Dart). Decode: ZXing.Net di atas decoder PNG minimal
/// tulisan tangan (tanpa pustaka gambar berat — hanya PNG non-interlaced
/// bit-depth 8/16, tipe warna 0/2/4/6; JPEG tidak didukung di desktop,
/// pindai dari gambar JPEG hanya ada di Android).
/// </summary>
public static class QrCode
{
    /// Render [content] jadi kode QR (PNG).
    public static byte[] PngBytes(string content)
    {
        using var gen = new QRCodeGenerator();
        var data = gen.CreateQrCode(content, QRCodeGenerator.ECCLevel.L);
        var png = new PngByteQRCode(data);
        return png.GetGraphic(8);
    }

    /// Decode kode QR dari byte gambar PNG. Null bila tidak ada QR
    /// yang terbaca atau formatnya tidak didukung.
    public static string? DecodeFromPngBytes(byte[] bytes)
    {
        var rgb = PngDecoder.DecodeToRgb(bytes);
        if (rgb == null) return null;
        try
        {
            var source = new RGBLuminanceSource(rgb.Pixels, rgb.Width, rgb.Height);
            var reader = new BarcodeReaderGeneric();
            reader.AutoRotate = true;
            reader.Options.TryInverted = true;
            var result = reader.Decode(source);
            return result?.Text;
        }
        catch
        {
            return null;
        }
    }
}

/// Decoder PNG minimal: kembalikan piksel RGB (3 byte/piksel).
/// Mendukung IHDR bit-depth 8/16, color type 0 (gray), 2 (RGB),
/// 4 (gray+alpha), 6 (RGBA), non-interlaced. Adam7 dan bit-depth
/// 1/2/4 tidak didukung (kembalikan null).
internal static class PngDecoder
{
    public sealed record RgbImage(int Width, int Height, byte[] Pixels);

    public static RgbImage? DecodeToRgb(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 8) return null;
            byte[] sig = { 137, 80, 78, 71, 13, 10, 26, 10 };
            for (var i = 0; i < 8; i++) if (bytes[i] != sig[i]) return null;
            var pos = 8;
            var width = 0;
            var height = 0;
            var bitDepth = 0;
            var colorType = 0;
            var interlace = 0;
            var idat = new MemoryStream();
            while (pos + 8 <= bytes.Length)
            {
                var len = ReadBe32(bytes, pos);
                var type = EncodingAscii(bytes, pos + 4, 4);
                var dataStart = pos + 8;
                if (dataStart + len + 4 > bytes.Length) return null;
                if (type == "IHDR")
                {
                    width = ReadBe32(bytes, dataStart);
                    height = ReadBe32(bytes, dataStart + 4);
                    bitDepth = bytes[dataStart + 8];
                    colorType = bytes[dataStart + 9];
                    interlace = bytes[dataStart + 12];
                }
                else if (type == "IDAT")
                {
                    idat.Write(bytes, dataStart, len);
                }
                else if (type == "IEND")
                {
                    break;
                }
                pos = dataStart + len + 4;
            }
            if (width <= 0 || height <= 0 || interlace != 0) return null;
            if (bitDepth != 1 && bitDepth != 2 && bitDepth != 4 && bitDepth != 8 && bitDepth != 16) return null;
            var channels = colorType switch
            {
                0 => 1,
                2 => 3,
                4 => 2,
                6 => 4,
                _ => 0,
            };
            if (channels == 0) return null;
            // Tipe warna 2/4/6 hanya masuk akal di bit-depth 8/16.
            if (colorType != 0 && bitDepth < 8) return null;
            // bpp untuk filter PNG: 1 byte untuk bit-depth < 8.
            var bytesPerPixel = bitDepth >= 8 ? channels * (bitDepth / 8) : 1;
            var stride = (width * channels * bitDepth + 7) / 8;
            idat.Position = 0;
            using var zs = new ZLibStream(idat, CompressionMode.Decompress);
            var raw = new byte[(stride + 1) * height];
            var read = 0;
            while (read < raw.Length)
            {
                var n = zs.Read(raw, read, raw.Length - read);
                if (n <= 0) break;
                read += n;
            }
            if (read < raw.Length) return null;
            var pixels = new byte[width * height * 3];
            var prev = new byte[stride];
            for (var y = 0; y < height; y++)
            {
                var filter = raw[y * (stride + 1)];
                var line = new byte[stride];
                Array.Copy(raw, y * (stride + 1) + 1, line, 0, stride);
                Unfilter(filter, line, prev, bytesPerPixel);
                for (var x = 0; x < width; x++)
                {
                    var dst = (y * width + x) * 3;
                    if (colorType == 0 && bitDepth < 8)
                    {
                        // Grayscale sub-byte: piksel dipak MSB-first.
                        var bitPos = x * bitDepth;
                        var byteIdx = bitPos / 8;
                        var shift = 8 - bitDepth - (bitPos % 8);
                        var max = (1 << bitDepth) - 1;
                        var v = (line[byteIdx] >> shift) & max;
                        var gray = (byte)(v * 255 / max);
                        pixels[dst] = pixels[dst + 1] = pixels[dst + 2] = gray;
                        continue;
                    }
                    var src = x * bytesPerPixel;
                    switch (colorType)
                    {
                        case 0:
                            pixels[dst] = pixels[dst + 1] = pixels[dst + 2] = line[src];
                            break;
                        case 2:
                            pixels[dst] = line[src];
                            pixels[dst + 1] = line[src + 1];
                            pixels[dst + 2] = line[src + 2];
                            break;
                        case 4:
                            pixels[dst] = pixels[dst + 1] = pixels[dst + 2] = line[src];
                            break;
                        case 6:
                            pixels[dst] = line[src];
                            pixels[dst + 1] = line[src + 1];
                            pixels[dst + 2] = line[src + 2];
                            break;
                    }
                }
                Array.Copy(line, prev, stride);
            }
            return new RgbImage(width, height, pixels);
        }
        catch
        {
            return null;
        }
    }

    private static void Unfilter(int filter, byte[] line, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0:
                break;
            case 1:
                for (var i = bpp; i < line.Length; i++)
                    line[i] = (byte)(line[i] + line[i - bpp]);
                break;
            case 2:
                for (var i = 0; i < line.Length; i++)
                    line[i] = (byte)(line[i] + prev[i]);
                break;
            case 3:
                for (var i = 0; i < line.Length; i++)
                {
                    var left = i >= bpp ? line[i - bpp] : 0;
                    line[i] = (byte)(line[i] + (left + prev[i]) / 2);
                }
                break;
            case 4:
                for (var i = 0; i < line.Length; i++)
                {
                    var a = i >= bpp ? line[i - bpp] : 0;
                    var b = prev[i];
                    var c = i >= bpp ? prev[i - bpp] : 0;
                    line[i] = (byte)(line[i] + Paeth(a, b, c));
                }
                break;
            default:
                throw new InvalidDataException("Filter PNG tidak dikenal: " + filter);
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static int ReadBe32(byte[] b, int off) =>
        (b[off] << 24) | (b[off + 1] << 16) | (b[off + 2] << 8) | b[off + 3];

    private static string EncodingAscii(byte[] b, int off, int len) =>
        System.Text.Encoding.ASCII.GetString(b, off, len);
}
