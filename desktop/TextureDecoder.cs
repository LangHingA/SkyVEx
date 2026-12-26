// SkyVEx KTX texture pipeline and C# adaptation: LANGHINGA (MIT).
// BC block decoding: Nominom's BCnEncoder.NET (MIT or Unlicense; see NOTICE).
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using SkiaSharp;

namespace SkyVEx.Desktop;

internal static class TextureDecoder
{
    internal static void Decode(string input, string output, CancellationToken cancellation = default)
    {
        using var stream = File.OpenRead(input);
        using var reader = new BinaryReader(stream);
        ReadOnlySpan<byte> identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x31, 0x31, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!reader.ReadBytes(12).AsSpan().SequenceEqual(identifier) || reader.ReadUInt32() != 0x04030201)
            throw new InvalidDataException(UiLanguage.Pick("需要小端 KTX 1 贴图", "Expected little-endian KTX 1"));
        stream.Position = 28;
        var format = reader.ReadUInt32() switch
        {
            0x83F0 => CompressionFormat.Bc1,
            0x83F1 => CompressionFormat.Bc1WithAlpha,
            0x83F3 => CompressionFormat.Bc3,
            0x8DBB => CompressionFormat.Bc4,
            0x8DBD => CompressionFormat.Bc5,
            0x8E8E => CompressionFormat.Bc6S,
            0x8E8F => CompressionFormat.Bc6U,
            0x8E8C or 0x8E8D => CompressionFormat.Bc7,
            _ => throw new NotSupportedException(UiLanguage.Pick("不支持该 KTX 压缩格式", "Unsupported KTX compression"))
        };
        reader.ReadUInt32();
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4)
            throw new InvalidDataException(UiLanguage.Pick("KTX 贴图尺寸无效", "Invalid KTX dimensions"));
        stream.Position = 60;
        long metadata = reader.ReadUInt32();
        stream.Position += (metadata + 3) & ~3L;
        long imageSize = reader.ReadUInt32();
        int blockSize = format is CompressionFormat.Bc1 or CompressionFormat.Bc1WithAlpha or CompressionFormat.Bc4 ? 8 : 16;
        int length = checked((int)(((width + 3L) / 4) * ((height + 3L) / 4) * blockSize));
        if (imageSize < length || length > stream.Length - stream.Position)
            throw new InvalidDataException(UiLanguage.Pick("KTX 贴图数据不完整", "Incomplete KTX data"));
        byte[] compressed = reader.ReadBytes(length);
        cancellation.ThrowIfCancellationRequested();
        var decoder = new BcDecoder();
        var pixels = new byte[checked(width * height * 4)];
        if (format is CompressionFormat.Bc6S or CompressionFormat.Bc6U)
        {
            var decoded = decoder.DecodeRawHdr(compressed, width, height, format);
            for (int i = 0; i < decoded.Length; i++)
            {
                int offset = i * 4;
                pixels[offset] = ToByte(decoded[i].r);
                pixels[offset + 1] = ToByte(decoded[i].g);
                pixels[offset + 2] = ToByte(decoded[i].b);
                pixels[offset + 3] = 255;
            }
        }
        else
        {
            var decoded = decoder.DecodeRaw(compressed, width, height, format);
            for (int i = 0; i < decoded.Length; i++)
            {
                int offset = i * 4;
                pixels[offset] = decoded[i].r;
                pixels[offset + 1] = decoded[i].g;
                pixels[offset + 2] = decoded[i].b;
                pixels[offset + 3] = decoded[i].a;
            }
        }
        cancellation.ThrowIfCancellationRequested();
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        IntPtr targetPixels = bitmap.GetPixels();
        if (targetPixels == IntPtr.Zero) throw new IOException(UiLanguage.Pick("无法分配贴图像素缓冲区", "Cannot allocate texture buffer"));
        Marshal.Copy(pixels, 0, targetPixels, pixels.Length);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException(UiLanguage.Pick("无法生成 PNG", "Cannot encode PNG"));
        using var target = File.Create(output);
        png.SaveTo(target);
    }

    private static byte ToByte(float value) => float.IsNaN(value)
        ? (byte)0 : (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 255, MidpointRounding.AwayFromZero);

    internal static ExportResult Export(ResourceAsset asset, string work, CancellationToken cancellation)
    {
        Directory.CreateDirectory(work);
        string name = string.Concat(asset.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_')).Trim('.');
        string filename = (name.Length == 0 ? "asset" : name) + ".png";
        Decode(asset.Path, Path.Combine(work, filename), cancellation);
        return new ExportResult([filename]);
    }
}
