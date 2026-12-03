using System.Buffers.Binary;
using System.Text;

namespace RuneterraVault.Core.LoL;

public sealed class WwiseHircBank
{
    public uint BankVersion { get; set; }
    public Dictionary<uint, uint[]> Events { get; } = new();              // EventId -> ActionIds
    public Dictionary<uint, uint> ActionTargets { get; } = new();         // ActionId -> TargetId (idExt)
    public Dictionary<uint, uint> Sounds { get; } = new();                // SoundObjectId -> SourceWemId
    public Dictionary<uint, uint[]> Containers { get; } = new();          // RanSeq / Switch / Layer / MusicSegment / MusicPlaylist / MusicSwitch -> ChildIds
    public Dictionary<uint, uint[]> MusicTracks { get; } = new();         // MusicTrackId -> WemFileIds
}

/// <summary>
/// Native C# Wwise HIRC parser modeled on Virace/league-tools NativeHIRC for mapping
/// event hashes to underlying WEM source IDs without requiring external XML tools.
/// </summary>
public static class WwiseHircParser
{
    public static WwiseHircBank ParseBnk(byte[] bytes)
    {
        var bank = new WwiseHircBank();
        if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual("BKHD"u8))
            return bank;

        int pos = 0;
        while (pos + 8 <= bytes.Length)
        {
            var tag = Encoding.ASCII.GetString(bytes, pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
            int body = pos + 8;
            if (size < 0 || body + size > bytes.Length) break;

            if (tag == "BKHD" && size >= 4)
            {
                bank.BankVersion = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(body, 4));
            }
            else if (tag == "HIRC")
            {
                ParseHircSection(bytes.AsSpan(body, size), bank);
            }

            pos = body + size;
        }
        return bank;
    }

    private static void ParseHircSection(ReadOnlySpan<byte> section, WwiseHircBank bank)
    {
        if (section.Length < 4) return;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(section);
        int pos = 4;
        uint version = bank.BankVersion > 0 ? bank.BankVersion : 145;

        for (uint i = 0; i < count && pos + 5 <= section.Length; i++)
        {
            byte hircType = section[pos];
            uint objSize = BinaryPrimitives.ReadUInt32LittleEndian(section.Slice(pos + 1, 4));
            pos += 5;
            if (objSize > int.MaxValue || pos + (int)objSize > section.Length) break;

            var objSpan = section.Slice(pos, (int)objSize);
            pos += (int)objSize;

            try
            {
                ParseHircObject(hircType, objSpan, bank, (int)version);
            }
            catch
            {
                // Skip malformed or newer HIRC object variants safely; objSpan keeps boundary intact
            }
        }
    }

    private static void ParseHircObject(byte hircType, ReadOnlySpan<byte> data, WwiseHircBank bank, int version)
    {
        int p = 0;
        if (data.Length < 4) return;
        uint objectId = ReadU32(data, ref p);

        switch (hircType)
        {
            case 2: // Sound
                p += 4; // pluginId
                p += 1; // streamType
                if (p + 4 <= data.Length)
                {
                    uint sourceId = ReadU32(data, ref p);
                    if (sourceId != 0) bank.Sounds[objectId] = sourceId;
                }
                break;

            case 3: // Action
            {
                if (p + 2 > data.Length) return;
                byte scope = ReadU8(data, ref p);
                byte typeCode = ReadU8(data, ref p);
                ushort actionType = (ushort)(scope | (typeCode << 8));
                if (actionType is 0x1901 or 0x1204)
                    return; // SetSwitch / SetState do not target sound hierarchy directly
                if (p + 4 <= data.Length)
                {
                    uint targetId = ReadU32(data, ref p);
                    if (targetId != 0) bank.ActionTargets[objectId] = targetId;
                }
                break;
            }

            case 4: // Event
            {
                if (p >= data.Length) return;
                byte actionCount = ReadU8(data, ref p);
                var ids = new List<uint>(actionCount);
                for (int i = 0; i < actionCount && p + 4 <= data.Length; i++)
                    ids.Add(ReadU32(data, ref p));
                bank.Events[objectId] = ids.ToArray();
                break;
            }

            case 5: // Random / Sequence Container
                SkipBaseParams(data, ref p, version);
                p += 24;
                bank.Containers[objectId] = ReadU32List(data, ref p);
                break;

            case 6: // Switch Container
                SkipBaseParams(data, ref p, version);
                p += 1;
                if (version <= 0x59) p += 3;
                p += 4 + 5;
                bank.Containers[objectId] = ReadU32List(data, ref p);
                break;

            case 9: // Layer Container
                SkipBaseParams(data, ref p, version);
                bank.Containers[objectId] = ReadU32List(data, ref p);
                break;

            case 10: // Music Segment
            case 12: // Music Switch
            case 13: // Music Random Playlist
                p += 1;
                SkipBaseParams(data, ref p, version);
                bank.Containers[objectId] = ReadU32List(data, ref p);
                break;

            case 11: // Music Track
            {
                p += 1;
                if (p + 4 > data.Length) return;
                uint playlistItems = ReadU32(data, ref p);
                p += (int)playlistItems * 14;
                if (p + 4 > data.Length) return;
                uint sourceCount = ReadU32(data, ref p);
                var fileIds = new List<uint>((int)Math.Min(sourceCount, 128));
                for (uint i = 0; i < sourceCount && p + 44 <= data.Length; i++)
                {
                    p += 4;
                    uint fid = ReadU32(data, ref p);
                    if (fid != 0) fileIds.Add(fid);
                    p += 36;
                }
                bank.MusicTracks[objectId] = fileIds.ToArray();
                break;
            }
        }
    }

    private static void SkipBaseParams(ReadOnlySpan<byte> data, ref int p, int version)
    {
        // Fx
        p += 1;
        byte fxCount = ReadU8(data, ref p);
        if (fxCount > 0)
            p += 1 + fxCount * (version <= 145 ? 7 : 6);
        if (version > 136)
        {
            p += 1;
            byte extraFx = ReadU8(data, ref p);
            if (extraFx > 0) p += 6 * extraFx;
        }
        if (version is > 89 and <= 145) p += 1;

        // busId + parentId + flags
        p += 8;
        p += version <= 89 ? 2 : 1;

        // InitParams
        byte cA = ReadU8(data, ref p);
        p += 5 * cA;
        byte cB = ReadU8(data, ref p);
        p += 9 * cB;

        // PosParams
        byte posBits = ReadU8(data, ref p);
        bool hasPos = (posBits & 0x01) != 0;
        bool has3d = (posBits & 0x02) != 0;
        bool hasAuto = ((posBits >> 5) & 0x03) != 0;
        if (hasPos && has3d) p += 1;
        if (hasAuto)
        {
            p += 5;
            uint pA = ReadU32(data, ref p);
            p += (int)pA * 16;
            uint pB = ReadU32(data, ref p);
            p += (int)pB * (version <= 0x59 ? 16 : 20);
        }

        // Aux
        byte auxFlags = ReadU8(data, ref p);
        if (((auxFlags >> 3) & 1) != 0) p += 16;
        if (version > 135) p += 4;

        // StateGroups
        p += 6;
        byte stA = ReadU8(data, ref p);
        p += 3 * stA;
        byte stB = ReadU8(data, ref p);
        for (int i = 0; i < stB; i++)
        {
            p += 5;
            byte inner = ReadU8(data, ref p);
            p += 8 * inner;
        }

        // RTPC
        ushort rtpcCount = ReadU16(data, ref p);
        int hdrSkip = version <= 89 ? 13 : 12;
        for (int i = 0; i < rtpcCount; i++)
        {
            p += hdrSkip;
            ushort pts = ReadU16(data, ref p);
            p += 12 * pts;
        }
    }

    private static byte ReadU8(ReadOnlySpan<byte> d, ref int p) => d[p++];

    private static ushort ReadU16(ReadOnlySpan<byte> d, ref int p)
    {
        var v = BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(p, 2));
        p += 2;
        return v;
    }

    private static uint ReadU32(ReadOnlySpan<byte> d, ref int p)
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(d.Slice(p, 4));
        p += 4;
        return v;
    }

    private static uint[] ReadU32List(ReadOnlySpan<byte> d, ref int p)
    {
        if (p + 4 > d.Length) return Array.Empty<uint>();
        uint count = ReadU32(d, ref p);
        if (count == 0 || count > 50000 || p + (int)count * 4 > d.Length) return Array.Empty<uint>();
        var list = new uint[count];
        for (uint i = 0; i < count; i++)
            list[i] = ReadU32(d, ref p);
        return list;
    }
}
