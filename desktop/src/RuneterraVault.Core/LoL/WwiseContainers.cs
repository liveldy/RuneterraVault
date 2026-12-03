using System.Buffers.Binary;
using System.Text;

namespace RuneterraVault.Core.LoL;

public sealed record WwiseStreamEntry(
    int Index,
    uint WemId,
    int Offset,
    int Length,
    int FormatTag,
    string? OriginalName = null)
{
    public string FileName => string.IsNullOrEmpty(OriginalName) ? $"{WemId}.wem" : OriginalName;

    public string CodecName => FormatTag switch
    {
        0x0001 => "PCM",
        0x0002 => "ADPCM",
        0x0003 => "IEEE Float",
        0x0061 => "XMA",
        0x0069 => "Vorbis",
        0xFFFE => "Extensible",
        0xFFFF => "Vorbis (Wwise)",
        0x3039 or 0x3040 or 0x3041 => "Opus (Wwise)",
        _ => FormatTag == 0 ? "Unknown" : $"0x{FormatTag:X4}"
    };
}

/// <summary>
/// Parses Wwise SoundBank (.bnk) and Riot Voice Package (.wpk) audio containers.
/// </summary>
public sealed class WwiseContainer
{
    private readonly byte[] _buffer;
    private readonly bool _isWpk;

    private WwiseContainer(byte[] buffer, bool isWpk, uint bankVersion, uint bankId, uint languageId, IReadOnlyList<WwiseStreamEntry> streams)
    {
        _buffer = buffer;
        _isWpk = isWpk;
        BankVersion = bankVersion;
        BankId = bankId;
        LanguageId = languageId;
        Streams = streams;
    }

    public uint BankVersion { get; }
    public uint BankId { get; }
    public uint LanguageId { get; }
    public string ContainerFormat => _isWpk ? "wpk" : "bnk";
    public IReadOnlyList<WwiseStreamEntry> Streams { get; }

    public byte[] ExtractStreamBytes(WwiseStreamEntry stream)
    {
        if (stream.Offset < 0 || stream.Length <= 0 || stream.Offset + stream.Length > _buffer.Length)
            throw new ArgumentOutOfRangeException(nameof(stream));
        return _buffer.AsSpan(stream.Offset, stream.Length).ToArray();
    }

    public static WwiseContainer Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("r3d2"u8))
            return ParseWpk(bytes);
        if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("BKHD"u8))
            return ParseBnk(bytes);
        throw new InvalidDataException("不是有效的 Wwise BNK 或 WPK 音频容器");
    }

    private static WwiseContainer ParseBnk(byte[] bytes)
    {
        uint version = 0, bankId = 0, languageId = 0;
        var index = new List<(uint Id, int Offset, int Length)>();
        int dataStart = 0;
        int dataLength = 0;

        int pos = 0;
        while (pos + 8 <= bytes.Length)
        {
            var tag = Encoding.ASCII.GetString(bytes, pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
            int body = pos + 8;
            if (size < 0 || body + size > bytes.Length) break;

            switch (tag)
            {
                case "BKHD":
                    if (size >= 4) version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body, 4));
                    if (size >= 12)
                    {
                        bankId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body + 4, 4));
                        languageId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body + 8, 4));
                    }
                    break;
                case "DIDX":
                    for (int off = 0; off + 12 <= size; off += 12)
                    {
                        uint id = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body + off, 4));
                        int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(body + off + 4, 4));
                        int len = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(body + off + 8, 4));
                        index.Add((id, offset, len));
                    }
                    break;
                case "DATA":
                    dataStart = body;
                    dataLength = size;
                    break;
            }

            pos = body + size;
            if ((size & 1) == 1 && pos < bytes.Length && bytes[pos] == 0)
            {
                // Some older banks pad odd sections; advance only when next bytes aren't a valid 4-char tag
                if (pos + 4 <= bytes.Length && !IsAsciiTag(bytes.AsSpan(pos, 4)))
                    pos++;
            }
        }

        var streams = new List<WwiseStreamEntry>(index.Count);
        for (int i = 0; i < index.Count; i++)
        {
            var (id, relOff, len) = index[i];
            int absOff = dataStart + relOff;
            if (relOff < 0 || len <= 0 || absOff + len > dataStart + dataLength) continue;
            streams.Add(new WwiseStreamEntry(i, id, absOff, len, ReadFormatTag(bytes, absOff, len)));
        }

        return new WwiseContainer(bytes, false, version, bankId, languageId, streams);
    }

    private static WwiseContainer ParseWpk(byte[] bytes)
    {
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4));
        if (count < 0 || 12L + count * 4L > bytes.Length)
            throw new InvalidDataException("WPK 索引区损坏");

        var streams = new List<WwiseStreamEntry>(count);
        for (int i = 0; i < count; i++)
        {
            int record = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12 + i * 4, 4));
            if (record < 0 || record + 12 > bytes.Length) continue;

            int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(record, 4));
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(record + 4, 4));
            int nameChars = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(record + 8, 4));

            string? name = null;
            if (nameChars > 0 && record + 12 + (long)nameChars * 2 <= bytes.Length)
                name = Encoding.Unicode.GetString(bytes, record + 12, nameChars * 2).TrimEnd('\0');

            if (offset < 0 || length <= 0 || offset + length > bytes.Length) continue;
            uint wemId = ParseWemId(name, (uint)i);
            streams.Add(new WwiseStreamEntry(i, wemId, offset, length, ReadFormatTag(bytes, offset, length), name));
        }

        return new WwiseContainer(bytes, true, version, 0, 0, streams);
    }

    private static uint ParseWemId(string? name, uint fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var stem = Path.GetFileNameWithoutExtension(name);
        return uint.TryParse(stem, out var id) ? id : fallback;
    }

    private static int ReadFormatTag(byte[] buf, int offset, int length)
    {
        if (length < 24 || !buf.AsSpan(offset, 4).SequenceEqual("RIFF"u8)) return 0;
        int end = offset + Math.Min(length, 256);
        int pos = offset + 12;
        while (pos + 8 <= end)
        {
            int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(pos + 4, 4));
            if (buf.AsSpan(pos, 4).SequenceEqual("fmt "u8) && pos + 10 <= end)
                return BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(pos + 8, 2));
            if (chunkSize < 0) break;
            pos += 8 + chunkSize + (chunkSize & 1);
        }
        return 0;
    }

    private static bool IsAsciiTag(ReadOnlySpan<byte> span)
    {
        foreach (var b in span)
            if (b is < 0x20 or > 0x7E) return false;
        return true;
    }
}
