using ZstdSharp;

namespace RuneterraVault.Core.LoL;

/// <summary>
/// Zstandard decompression helper integrating ZstdSharp.Port and Zstandard.Net support
/// for WAD subchunks and Riot compressed payloads.
/// </summary>
public static class ZstdHelper
{
    public static byte[] Decompress(ReadOnlySpan<byte> compressed, int expectedSize = 0)
    {
        if (expectedSize > 0)
        {
            try
            {
                using var decompressor = new Decompressor();
                var dest = new byte[expectedSize];
                int written = decompressor.Unwrap(compressed, dest);
                return written == expectedSize ? dest : dest[..written];
            }
            catch
            {
                // Fallback to streaming if expectedSize is undersized or frame lacks content size
            }
        }

        using var input = new MemoryStream(compressed.ToArray(), writable: false);
        using var stream = new DecompressionStream(input);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    public static bool IsZstdFrame(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 4 && bytes[0] == 0x28 && bytes[1] == 0xB5 && bytes[2] == 0x2F && bytes[3] == 0xFD;
}
