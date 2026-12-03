using System.Globalization;
using System.IO.Hashing;
using System.Text;

namespace RuneterraVault.Core.LoL;

public static class PathHashing
{
    public static ulong HashWadPath(string path)
    {
        var normalized = path.Replace('\\', '/').Trim().ToLowerInvariant();
        return XxHash64.HashToUInt64(Encoding.UTF8.GetBytes(normalized));
    }

    /// <summary>Riot .bin FNV-1a 32-bit lowercase hash (XOR then multiply).</summary>
    public static uint HashBinFnv1a(string text)
    {
        const uint offsetBasis = 0x811C9DC5u;
        const uint prime = 0x01000193u;
        uint hash = offsetBasis;
        foreach (byte b in Encoding.UTF8.GetBytes(text.ToLowerInvariant()))
        {
            hash ^= b;
            hash *= prime;
        }
        return hash;
    }

    /// <summary>Wwise event FNV-1 32-bit lowercase hash (multiply then XOR, matching Virace/league-tools).</summary>
    public static uint HashWwiseEvent(string eventName)
    {
        const uint offsetBasis = 0x811C9DC5u;
        const uint prime = 0x01000193u;
        uint hash = offsetBasis;
        foreach (byte b in Encoding.UTF8.GetBytes(eventName.ToLowerInvariant()))
        {
            hash *= prime;
            hash ^= b;
        }
        return hash;
    }

    public static uint HashElf(string name) =>
        LeagueToolkit.Helpers.Cryptography.Cryptography.ElfHash(name);

    public static string ToHex(ulong hash) => $"{hash:x16}";

    public static bool TryParseHex(string text, out ulong hash)
    {
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            span = span[2..];
        return ulong.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hash);
    }
}
