using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using BCnEncoder.Shared.ImageFiles;
using LeagueToolkit.IO.TEXFile;
using Pfim;

namespace RuneterraVault.Core.LoL;

public sealed record DecodedTexture(int Width, int Height, byte[] Rgba, string PixelFormat)
{
    public int Stride => Width * 4;
    public string Summary => $"{Width} × {Height} · {PixelFormat}";
}

public static class TextureService
{
    public static byte[] UnwrapTexToDds(byte[] texBytes)
    {
        using var input = new MemoryStream(texBytes, writable: false);
        var tex = new TEX(input);
        using var output = new MemoryStream();
        tex.ToDds(output, true);
        return output.ToArray();
    }

    public static DecodedTexture Decode(byte[] bytes, string? extension = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var ext = extension?.TrimStart('.').ToLowerInvariant() ?? "";

        if (StartsWith(bytes, "TEX\0"u8) || ext == "tex")
            return DecodeDds(UnwrapTexToDds(bytes));
        if (StartsWith(bytes, "DDS "u8) || ext == "dds")
            return DecodeDds(bytes);
        if (ext == "tga")
            return DecodeWithPfim(bytes);

        throw new NotSupportedException($"不支持的贴图格式: {ext}");
    }

    public static DecodedTexture DecodeDds(byte[] ddsBytes)
    {
        using var ms = new MemoryStream(ddsBytes, writable: false);
        var file = DdsFile.Load(ms);
        int width = (int)file.header.dwWidth;
        int height = (int)file.header.dwHeight;
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("DDS 贴图尺寸无效");

        var decoder = new BcDecoder();
        if (decoder.IsSupportedFormat(file))
        {
            var pixels = decoder.Decode(file);
            if (pixels.Length == width * height)
            {
                var rgba = new byte[pixels.Length * 4];
                for (int i = 0; i < pixels.Length; i++)
                {
                    rgba[i * 4] = pixels[i].r;
                    rgba[i * 4 + 1] = pixels[i].g;
                    rgba[i * 4 + 2] = pixels[i].b;
                    rgba[i * 4 + 3] = pixels[i].a;
                }
                return new DecodedTexture(width, height, rgba, decoder.GetFormat(file).ToString());
            }
        }

        return DecodeWithPfim(ddsBytes);
    }

    private static DecodedTexture DecodeWithPfim(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var img = Pfimage.FromStream(ms, new PfimConfig(bufferSize: Math.Clamp(bytes.Length, 32768, 8 << 20)));
        int w = img.Width, h = img.Height;
        var rgba = new byte[w * h * 4];
        var src = img.Data;
        int stride = img.Stride;

        switch (img.Format)
        {
            case ImageFormat.Rgba32:
                for (int y = 0; y < h; y++)
                {
                    int s = y * stride, d = y * w * 4;
                    for (int x = 0; x < w; x++, s += 4, d += 4)
                    {
                        rgba[d] = src[s + 2];
                        rgba[d + 1] = src[s + 1];
                        rgba[d + 2] = src[s];
                        rgba[d + 3] = src[s + 3];
                    }
                }
                return new DecodedTexture(w, h, rgba, "RGBA32");

            case ImageFormat.Rgb24:
                for (int y = 0; y < h; y++)
                {
                    int s = y * stride, d = y * w * 4;
                    for (int x = 0; x < w; x++, s += 3, d += 4)
                    {
                        rgba[d] = src[s + 2];
                        rgba[d + 1] = src[s + 1];
                        rgba[d + 2] = src[s];
                        rgba[d + 3] = 255;
                    }
                }
                return new DecodedTexture(w, h, rgba, "RGB24");

            case ImageFormat.Rgb8:
                for (int y = 0; y < h; y++)
                {
                    int s = y * stride, d = y * w * 4;
                    for (int x = 0; x < w; x++, s++, d += 4)
                    {
                        rgba[d] = rgba[d + 1] = rgba[d + 2] = src[s];
                        rgba[d + 3] = 255;
                    }
                }
                return new DecodedTexture(w, h, rgba, "L8");

            default:
                throw new NotSupportedException($"暂不支持的像素格式: {img.Format}");
        }
    }

    private static bool StartsWith(byte[] data, ReadOnlySpan<byte> magic) =>
        data.Length >= magic.Length && data.AsSpan(0, magic.Length).SequenceEqual(magic);
}
