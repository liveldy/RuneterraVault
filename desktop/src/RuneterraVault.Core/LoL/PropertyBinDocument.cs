using System.Numerics;
using System.Text;

namespace RuneterraVault.Core.LoL;

public enum BinPropKind : byte
{
    None = 0,
    Bool = 1,
    I8 = 2,
    U8 = 3,
    I16 = 4,
    U16 = 5,
    I32 = 6,
    U32 = 7,
    I64 = 8,
    U64 = 9,
    F32 = 10,
    Vec2 = 11,
    Vec3 = 12,
    Vec4 = 13,
    Mat44 = 14,
    Color = 15,
    String = 16,
    Hash = 17,
    WadChunkLink = 18,

    Container = 128 | 0,
    UnorderedContainer = 128 | 1,
    Struct = 128 | 2,
    Embedded = 128 | 3,
    ObjectLink = 128 | 4,
    Optional = 128 | 5,
    Map = 128 | 6,
    BitBool = 128 | 7
}

public sealed class BinPropertyNode
{
    public uint NameHash { get; init; }
    public BinPropKind Kind { get; init; }
    public object? Value { get; init; }
    public uint ClassHash { get; init; }
    public List<BinPropertyNode> Children { get; init; } = new();
    public List<(BinPropertyNode Key, BinPropertyNode Value)> MapItems { get; init; } = new();
}

public sealed class BinObjectNode
{
    public uint ClassHash { get; init; }
    public uint PathHash { get; init; }
    public List<BinPropertyNode> Properties { get; init; } = new();
}

public sealed class SkinBankUnitInfo
{
    public string Category { get; init; } = "";
    public List<string> BankPaths { get; init; } = new();
    public List<string> Events { get; init; } = new();
    public string? VoiceOver { get; init; }
}

public sealed class StaticMaterialInfo
{
    public uint ObjectHash { get; init; }
    public List<(string SamplerName, string? TexPath, ulong TexHash)> Samplers { get; init; } = new();

    public (string? Path, ulong Hash) PickDiffuseTexture(NameTable? names = null)
    {
        // Priority order matching Riot League shader sampler conventions
        static int Score(string name, string? path)
        {
            var n = name.ToLowerInvariant();
            if (n == "diffuse_texture" || n == "diffuse" || n == "diffusetexture" || n == "basecolor" || n == "base_color" || n == "albedo") return 100;
            if (n.Contains("diffuse") && !n.Contains("_2") && !n.Contains("emissive")) return 90;
            if (n.Contains("basecolor") || n.Contains("albedo") || n == "color") return 80;
            if (path is not null && path.Contains("_tx_cm", StringComparison.OrdinalIgnoreCase)) return 75;
            if (n.Contains("mask") || n.Contains("scroll") || n.Contains("noise") || n.Contains("gradient") || n.Contains("ramp") || n.Contains("cubemap")) return 5;
            if (path is not null && (path.Contains("black.tex", StringComparison.OrdinalIgnoreCase) || path.Contains("white.tex", StringComparison.OrdinalIgnoreCase))) return 2;
            return 40;
        }

        (string? Path, ulong Hash, int BestScore) best = (null, 0, -1);
        foreach (var (sName, sPath, sHash) in Samplers)
        {
            var resolved = !string.IsNullOrWhiteSpace(sPath) ? sPath : (sHash != 0 ? names?.GetWadPath(sHash) : null);
            int sc = Score(sName, resolved);
            if (resolved is null && sHash == 0) continue;
            if (sc > best.BestScore)
                best = (resolved, sHash, sc);
        }
        return (best.Path, best.Hash);
    }
}

public sealed class SkinMetadataSummary
{
    public string? ChampionName { get; set; }
    public string? SkeletonPath { get; set; }
    public string? SimpleSkinPath { get; set; }
    public string? DefaultTexturePath { get; set; }
    public ulong DefaultTextureHash { get; set; }
    public uint? DefaultMaterialHash { get; set; }
    public uint? AnimationGraphObjectHash { get; set; }
    public List<string> TexturePaths { get; } = new();
    public List<ulong> TextureHashes { get; } = new();
    public List<string> AnimationPaths { get; } = new();
    public HashSet<string> InitialHiddenSubmeshes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SubmeshTextureOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ulong> SubmeshTextureHashOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, uint> SubmeshMaterialHashes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, StaticMaterialInfo> InlineSubmeshMaterials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<uint, StaticMaterialInfo> StaticMaterials { get; } = new();
    public List<SkinBankUnitInfo> BankUnits { get; } = new();

    public Dictionary<string, string> ResolveSubmeshTextures(
        IReadOnlyDictionary<uint, StaticMaterialInfo>? extraMaterials = null,
        NameTable? names = null)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void TryAssign(string submesh, string? path, ulong hash)
        {
            var resolved = !string.IsNullOrWhiteSpace(path) ? path : (hash != 0 ? names?.GetWadPath(hash) : null);
            if (!string.IsNullOrWhiteSpace(resolved) && !IsNonModelTexture(resolved))
                map[submesh] = resolved;
        }

        foreach (var (sub, tex) in SubmeshTextureOverrides)
            TryAssign(sub, tex, 0);

        foreach (var (sub, h) in SubmeshTextureHashOverrides)
            if (!map.ContainsKey(sub)) TryAssign(sub, null, h);

        foreach (var (sub, inlineMat) in InlineSubmeshMaterials)
        {
            if (map.ContainsKey(sub)) continue;
            var (p, h) = inlineMat.PickDiffuseTexture(names);
            TryAssign(sub, p, h);
        }

        foreach (var (sub, matHash) in SubmeshMaterialHashes)
        {
            if (map.ContainsKey(sub)) continue;
            StaticMaterialInfo? mat = null;
            if (!StaticMaterials.TryGetValue(matHash, out mat))
                extraMaterials?.TryGetValue(matHash, out mat);
            if (mat is not null)
            {
                var (p, h) = mat.PickDiffuseTexture(names);
                TryAssign(sub, p, h);
            }
        }

        // Also resolve top-level skinMeshProperties default material if DefaultTexturePath wasn't explicit
        if (string.IsNullOrWhiteSpace(DefaultTexturePath) && DefaultTextureHash != 0)
            DefaultTexturePath = names?.GetWadPath(DefaultTextureHash);
        if (string.IsNullOrWhiteSpace(DefaultTexturePath) && DefaultMaterialHash is uint dmHash)
        {
            StaticMaterialInfo? mat = null;
            if (!StaticMaterials.TryGetValue(dmHash, out mat))
                extraMaterials?.TryGetValue(dmHash, out mat);
            if (mat is not null)
            {
                var (p, h) = mat.PickDiffuseTexture(names);
                DefaultTexturePath ??= !string.IsNullOrWhiteSpace(p) ? p : (h != 0 ? names?.GetWadPath(h) : null);
            }
        }

        return map;
    }

    private static bool IsNonModelTexture(string p) =>
        p.Contains("loadscreen", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("circle", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("square", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("/particles/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Modern 2026-compatible Riot .bin parser supporting both PROP/PTCH containers and
/// Patch 16.21+ 8-byte XXH3 hashes inside StaticMaterialDef.name (0xff9d3409 / 0x8d39bde6)
/// with automatic length-bounded recovery.
/// </summary>
public sealed class PropertyBinDocument
{
    // Known hash constants from Riot .bin schemas & Virace/league-tools
    public const uint HashStaticMaterialDef = 0xFF9D3409u;
    public const uint HashSkinMeshDataProperties = 0x6111D8A4u;
    public const uint HashName = 0x8D39BDE6u;
    public const uint HashSkinAudioProperties = 0x8F7B194Fu;
    public const uint HashBankUnits = 0xF8F29F92u;
    public const uint HashBankPath = 0x2A21AD00u;
    public const uint HashEvents = 0x12D8E384u;
    public const uint HashVoiceOver = 0x3B13AA4Bu;
    public const uint HashSkinMeshProperties = 0x45FF5904u;
    public const uint HashSkeleton = 0xB14C976Eu;
    public const uint HashSimpleSkin = 0xD6A00DF6u;
    public const uint HashTexture = 0x3C6468F4u;
    public const uint HashMaterial = 0xD2E4D060u;
    public const uint HashMaterialOverride = 0x24725910u;
    public const uint HashSubmesh = 0xAAD7612Cu;
    public const uint HashInitialSubmeshToHide = 0x80B7F78Fu;
    public const uint HashSubmeshesToHide = 0xFD949819u;
    public const uint HashSamplerValues = 0x0A6F0EB5u;
    public const uint HashTextureName = 0xB311D4EFu;
    public const uint HashTexturePath = 0xF0A363E3u;
    public const uint HashAnimationGraphData = 0xF5FB07C7u;
    public const uint HashMAnimationFilePath = 0x0329F1D7u;
    public const uint HashThemeMusic = 0x53AD3C01u;
    public const uint HashTagEventList = 0xD65BAC4Du;

    public bool IsOverride { get; private set; }
    public uint Version { get; private set; }
    public List<string> Dependencies { get; } = new();
    public List<BinObjectNode> Objects { get; } = new();

    public static PropertyBinDocument Parse(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        var doc = new PropertyBinDocument();
        var magic = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (magic == "PTCH")
        {
            doc.IsOverride = true;
            _ = br.ReadUInt32(); // patch version
            _ = br.ReadUInt32(); // override count
            magic = Encoding.ASCII.GetString(br.ReadBytes(4));
        }
        if (magic != "PROP")
            throw new InvalidDataException($"无效的 BIN 文件签名: {magic}");

        doc.Version = br.ReadUInt32();
        if (doc.Version >= 2)
        {
            uint depCount = br.ReadUInt32();
            for (int i = 0; i < depCount; i++)
            {
                ushort len = br.ReadUInt16();
                doc.Dependencies.Add(Encoding.UTF8.GetString(br.ReadBytes(len)));
            }
        }

        uint objCount = br.ReadUInt32();
        var classHashes = new uint[objCount];
        for (int i = 0; i < objCount; i++)
            classHashes[i] = br.ReadUInt32();

        for (int i = 0; i < objCount; i++)
        {
            if (ms.Position + 10 > ms.Length) break;
            uint size = br.ReadUInt32();
            long endPos = ms.Position + size;
            uint pathHash = br.ReadUInt32();
            ushort propCount = br.ReadUInt16();

            var obj = new BinObjectNode { ClassHash = classHashes[i], PathHash = pathHash };
            try
            {
                ReadPropertyListSafe(br, propCount, classHashes[i], endPos, obj.Properties);
            }
            catch
            {
                // Keep partial parsed properties if a novel field appears
            }
            ms.Position = Math.Min(endPos, ms.Length);
            doc.Objects.Add(obj);
        }

        return doc;
    }

    private static void ReadPropertyListSafe(BinaryReader br, int propCount, uint parentClassHash, long expectedEnd, List<BinPropertyNode> target)
    {
        long startPos = br.BaseStream.Position;
        try
        {
            for (int p = 0; p < propCount; p++)
            {
                if (br.BaseStream.Position >= expectedEnd) break;
                target.Add(ReadNamedProperty(br, parentClassHash, wideHash8: false));
            }
            if (br.BaseStream.Position == expectedEnd) return;
        }
        catch
        {
            // Retry below if needed
        }

        // Fallback: if any Hash(17) property in this object used 8-byte XXH3 instead of 4-byte FNV1a
        if (br.BaseStream.Position != expectedEnd)
        {
            target.Clear();
            br.BaseStream.Position = startPos;
            try
            {
                for (int p = 0; p < propCount; p++)
                {
                    if (br.BaseStream.Position >= expectedEnd) break;
                    target.Add(ReadNamedProperty(br, parentClassHash, wideHash8: true));
                }
            }
            catch
            {
                // Leave whatever parsed cleanly before endPos
            }
        }
    }

    private static BinPropertyNode ReadNamedProperty(BinaryReader br, uint parentClassHash, bool wideHash8)
    {
        uint nameHash = br.ReadUInt32();
        var kind = (BinPropKind)br.ReadByte();
        return ReadPropertyContent(br, nameHash, kind, parentClassHash, wideHash8);
    }

    private static BinPropertyNode ReadPropertyContent(BinaryReader br, uint nameHash, BinPropKind kind, uint parentClassHash, bool wideHash8)
    {
        switch (kind)
        {
            case BinPropKind.None:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind };
            case BinPropKind.Bool:
            case BinPropKind.BitBool:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadByte() != 0 };
            case BinPropKind.I8:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadSByte() };
            case BinPropKind.U8:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadByte() };
            case BinPropKind.I16:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadInt16() };
            case BinPropKind.U16:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt16() };
            case BinPropKind.I32:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadInt32() };
            case BinPropKind.U32:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt32() };
            case BinPropKind.I64:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadInt64() };
            case BinPropKind.U64:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt64() };
            case BinPropKind.F32:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadSingle() };
            case BinPropKind.Vec2:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = new Vector2(br.ReadSingle(), br.ReadSingle()) };
            case BinPropKind.Vec3:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()) };
            case BinPropKind.Vec4:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = new Vector4(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()) };
            case BinPropKind.Mat44:
            {
                var floats = new float[16];
                for (int i = 0; i < 16; i++) floats[i] = br.ReadSingle();
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = floats };
            }
            case BinPropKind.Color:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt32() };
            case BinPropKind.String:
            {
                ushort len = br.ReadUInt16();
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = Encoding.UTF8.GetString(br.ReadBytes(len)) };
            }
            case BinPropKind.Hash:
            {
                bool is8 = (parentClassHash == HashStaticMaterialDef && nameHash == HashName) || wideHash8;
                ulong val = is8 ? br.ReadUInt64() : br.ReadUInt32();
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = val };
            }
            case BinPropKind.WadChunkLink:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt64() };
            case BinPropKind.ObjectLink:
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Value = br.ReadUInt32() };

            case BinPropKind.Container:
            case BinPropKind.UnorderedContainer:
            {
                var elemKind = (BinPropKind)br.ReadByte();
                uint size = br.ReadUInt32();
                long endPos = br.BaseStream.Position + size;
                uint count = br.ReadUInt32();
                var children = new List<BinPropertyNode>((int)Math.Min(count, 10000));
                for (uint i = 0; i < count && br.BaseStream.Position < endPos; i++)
                    children.Add(ReadPropertyContent(br, 0, elemKind, parentClassHash, wideHash8));
                br.BaseStream.Position = Math.Min(endPos, br.BaseStream.Length);
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Children = children };
            }

            case BinPropKind.Struct:
            case BinPropKind.Embedded:
            {
                uint cls = br.ReadUInt32();
                if (cls == 0)
                    return new BinPropertyNode { NameHash = nameHash, Kind = kind, ClassHash = 0 };
                uint size = br.ReadUInt32();
                long endPos = br.BaseStream.Position + size;
                ushort count = br.ReadUInt16();
                var children = new List<BinPropertyNode>(count);
                ReadPropertyListSafe(br, count, cls, endPos, children);
                br.BaseStream.Position = Math.Min(endPos, br.BaseStream.Length);
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, ClassHash = cls, Children = children };
            }

            case BinPropKind.Optional:
            {
                var valKind = (BinPropKind)br.ReadByte();
                bool present = br.ReadByte() != 0;
                var children = new List<BinPropertyNode>(1);
                if (present)
                    children.Add(ReadPropertyContent(br, 0, valKind, parentClassHash, wideHash8));
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, Children = children };
            }

            case BinPropKind.Map:
            {
                var keyKind = (BinPropKind)br.ReadByte();
                var valKind = (BinPropKind)br.ReadByte();
                uint size = br.ReadUInt32();
                long endPos = br.BaseStream.Position + size;
                uint count = br.ReadUInt32();
                var items = new List<(BinPropertyNode, BinPropertyNode)>((int)Math.Min(count, 10000));
                for (uint i = 0; i < count && br.BaseStream.Position < endPos; i++)
                {
                    var k = ReadPropertyContent(br, 0, keyKind, parentClassHash, wideHash8);
                    var v = ReadPropertyContent(br, 0, valKind, parentClassHash, wideHash8);
                    items.Add((k, v));
                }
                br.BaseStream.Position = Math.Min(endPos, br.BaseStream.Length);
                return new BinPropertyNode { NameHash = nameHash, Kind = kind, MapItems = items };
            }

            default:
                throw new InvalidDataException($"不支持的 BIN 属性类型: {(byte)kind}");
        }
    }

    public SkinMetadataSummary ExtractSkinMetadata(NameTable? names = null)
    {
        var summary = new SkinMetadataSummary();
        foreach (var obj in Objects)
        {
            if (obj.ClassHash == HashStaticMaterialDef)
            {
                var mat = ParseStaticMaterial(obj.PathHash, obj.Properties);
                summary.StaticMaterials[obj.PathHash] = mat;
            }
            CollectFromProps(obj.Properties, summary, names);
        }
        return summary;
    }

    private static StaticMaterialInfo ParseStaticMaterial(uint objHash, IEnumerable<BinPropertyNode> props)
    {
        var samplers = new List<(string SamplerName, string? TexPath, ulong TexHash)>();
        foreach (var p in props)
        {
            if (p.NameHash != HashSamplerValues) continue;
            foreach (var samplerNode in p.Children)
            {
                string sName = "";
                string? sPath = null;
                ulong sHash = 0;
                foreach (var sf in samplerNode.Children)
                {
                    if (sf.NameHash == HashTextureName && sf.Value is string tn)
                        sName = tn;
                    else if ((sf.NameHash == HashTexturePath || sf.NameHash == HashTexture) && sf.Value is string tp)
                        sPath = tp;
                    else if ((sf.NameHash == HashTexturePath || sf.NameHash == HashTexture) && sf.Kind == BinPropKind.WadChunkLink && sf.Value is ulong th)
                        sHash = th;
                }
                if (!string.IsNullOrEmpty(sPath) || sHash != 0)
                    samplers.Add((sName, sPath, sHash));
            }
        }
        return new StaticMaterialInfo { ObjectHash = objHash, Samplers = samplers };
    }

    private static void ParseSkinMeshProps(IEnumerable<BinPropertyNode> meshProps, SkinMetadataSummary summary, NameTable? names)
    {
        foreach (var f in meshProps)
        {
            if (f.NameHash == HashSkeleton && f.Value is string skl)
                summary.SkeletonPath ??= skl;
            else if (f.NameHash == HashSimpleSkin && f.Value is string skn)
                summary.SimpleSkinPath ??= skn;
            else if (f.NameHash == HashTexture)
            {
                if (f.Value is string tex && !string.IsNullOrWhiteSpace(tex))
                    summary.DefaultTexturePath ??= tex;
                else if (f.Kind == BinPropKind.WadChunkLink && f.Value is ulong th && th != 0)
                {
                    if (summary.DefaultTextureHash == 0) summary.DefaultTextureHash = th;
                    summary.DefaultTexturePath ??= names?.GetWadPath(th);
                }
            }
            else if (f.NameHash == HashMaterial && f.Kind == BinPropKind.ObjectLink && f.Value is uint matObjHash && matObjHash != 0)
            {
                summary.DefaultMaterialHash ??= matObjHash;
            }
            else if ((f.NameHash == HashInitialSubmeshToHide || f.NameHash == HashSubmeshesToHide) && f.Value is string hiddenRaw)
            {
                foreach (var token in hiddenRaw.Split(new[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    summary.InitialHiddenSubmeshes.Add(token.Trim());
            }
            else if (f.NameHash == HashMaterialOverride)
            {
                foreach (var ov in f.Children)
                {
                    string? submesh = null;
                    string? texPath = null;
                    ulong texHash = 0;
                    uint matHash = 0;
                    StaticMaterialInfo? inlineMat = null;

                    foreach (var ovField in ov.Children)
                    {
                        if (ovField.NameHash == HashSubmesh && ovField.Value is string sm)
                            submesh = sm.Trim();
                        else if (ovField.NameHash == HashTexture && ovField.Value is string tp)
                            texPath = tp;
                        else if (ovField.NameHash == HashTexture && ovField.Kind == BinPropKind.WadChunkLink && ovField.Value is ulong th)
                            texHash = th;
                        else if (ovField.NameHash == HashMaterial)
                        {
                            if (ovField.Kind == BinPropKind.ObjectLink && ovField.Value is uint mh)
                                matHash = mh;
                            else if (ovField.Children.Count > 0)
                                inlineMat = ParseStaticMaterial(0, ovField.Children);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(submesh))
                    {
                        if (!string.IsNullOrWhiteSpace(texPath))
                            summary.SubmeshTextureOverrides[submesh] = texPath;
                        if (texHash != 0)
                            summary.SubmeshTextureHashOverrides[submesh] = texHash;
                        if (matHash != 0)
                            summary.SubmeshMaterialHashes[submesh] = matHash;
                        if (inlineMat is not null)
                            summary.InlineSubmeshMaterials[submesh] = inlineMat;
                    }
                }
            }
        }
    }

    private static void CollectFromProps(IEnumerable<BinPropertyNode> props, SkinMetadataSummary summary, NameTable? names)
    {
        foreach (var p in props)
        {
            if (p.NameHash == HashSkinAudioProperties)
            {
                foreach (var child in p.Children)
                {
                    if (child.NameHash == HashBankUnits)
                    {
                        foreach (var unitNode in child.Children)
                        {
                            var unit = ParseBankUnit(unitNode);
                            if (unit.BankPaths.Count > 0 || unit.Events.Count > 0)
                                summary.BankUnits.Add(unit);
                        }
                    }
                }
            }
            else if (p.NameHash == HashBankUnits)
            {
                foreach (var unitNode in p.Children)
                {
                    var unit = ParseBankUnit(unitNode);
                    if (unit.BankPaths.Count > 0 || unit.Events.Count > 0)
                        summary.BankUnits.Add(unit);
                }
            }
            else if (p.NameHash == HashSkinMeshProperties || p.ClassHash == HashSkinMeshDataProperties)
            {
                ParseSkinMeshProps(p.Children, summary, names);
            }
            else if (p.NameHash == HashAnimationGraphData && p.Kind == BinPropKind.ObjectLink && p.Value is uint animHash && animHash != 0)
            {
                summary.AnimationGraphObjectHash ??= animHash;
            }
            else if (p.NameHash == HashSkeleton && p.Value is string skl)
            {
                summary.SkeletonPath ??= skl;
            }
            else if (p.NameHash == HashSimpleSkin && p.Value is string skn)
            {
                summary.SimpleSkinPath ??= skn;
            }
            else if (p.Kind == BinPropKind.WadChunkLink && p.Value is ulong linkHash && linkHash != 0)
            {
                if (!summary.TextureHashes.Contains(linkHash))
                    summary.TextureHashes.Add(linkHash);
                var resolved = names?.GetWadPath(linkHash);
                if (!string.IsNullOrEmpty(resolved))
                {
                    if ((resolved.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) || resolved.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                        && !summary.TexturePaths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                        summary.TexturePaths.Add(resolved);
                    else if (resolved.EndsWith(".anm", StringComparison.OrdinalIgnoreCase)
                        && !summary.AnimationPaths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                        summary.AnimationPaths.Add(resolved);
                }
            }
            else if (p.NameHash == HashTexture && p.Value is string tex && !summary.TexturePaths.Contains(tex, StringComparer.OrdinalIgnoreCase))
            {
                summary.TexturePaths.Add(tex);
            }
            else if (p.Kind is BinPropKind.String && p.Value is string s)
            {
                if ((s.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                    && !summary.TexturePaths.Contains(s, StringComparer.OrdinalIgnoreCase))
                    summary.TexturePaths.Add(s);
                else if (s.EndsWith(".anm", StringComparison.OrdinalIgnoreCase)
                    && !summary.AnimationPaths.Contains(s, StringComparer.OrdinalIgnoreCase))
                    summary.AnimationPaths.Add(s);
            }

            if (p.Children.Count > 0 && p.NameHash != HashSkinAudioProperties && p.NameHash != HashBankUnits)
                CollectFromProps(p.Children, summary, names);

            if (p.MapItems.Count > 0)
            {
                foreach (var (_, valNode) in p.MapItems)
                {
                    if (valNode.Children.Count > 0)
                        CollectFromProps(valNode.Children, summary, names);
                }
            }
        }
    }

    private static SkinBankUnitInfo ParseBankUnit(BinPropertyNode unitNode)
    {
        string category = "";
        string? voiceOver = null;
        var bankPaths = new List<string>();
        var events = new List<string>();

        foreach (var f in unitNode.Children)
        {
            if (f.NameHash == HashName && f.Value is string cat)
                category = cat;
            else if (f.NameHash == HashVoiceOver && f.Value is string vo)
                voiceOver = vo;
            else if (f.NameHash == HashBankPath)
            {
                foreach (var c in f.Children)
                    if (c.Value is string bp && !string.IsNullOrWhiteSpace(bp))
                        bankPaths.Add(bp);
            }
            else if (f.NameHash == HashEvents)
            {
                foreach (var c in f.Children)
                    if (c.Value is string ev && !string.IsNullOrWhiteSpace(ev))
                        events.Add(ev);
            }
        }

        return new SkinBankUnitInfo
        {
            Category = category,
            BankPaths = bankPaths,
            Events = events,
            VoiceOver = voiceOver
        };
    }

    public string ToRitobinText(NameTable? names = null, int maxLines = 6000)
    {
        names ??= NameTable.Empty;
        var sb = new StringBuilder();
        sb.AppendLine($"#PROP_text (version {Version}, {(IsOverride ? "PTCH" : "PROP")})");
        foreach (var dep in Dependencies)
            sb.AppendLine($"#linked: \"{dep}\"");
        sb.AppendLine();

        int lines = 0;
        foreach (var obj in Objects)
        {
            sb.AppendLine($"\"{names.FormatBinEntry(obj.PathHash)}\" = {names.FormatBinType(obj.ClassHash)} {{");
            foreach (var p in obj.Properties)
            {
                FormatProp(sb, p, names, 1, ref lines, maxLines);
                if (lines >= maxLines) break;
            }
            sb.AppendLine("}");
            if (lines >= maxLines)
            {
                sb.AppendLine($"# ... 输出已截断至 {maxLines} 行");
                break;
            }
        }
        return sb.ToString();
    }

    private static void FormatProp(StringBuilder sb, BinPropertyNode p, NameTable names, int indent, ref int lines, int maxLines)
    {
        if (lines >= maxLines) return;
        lines++;
        var pad = new string(' ', indent * 2);
        var label = p.NameHash != 0 ? $"{names.FormatBinField(p.NameHash)}: " : "";

        switch (p.Kind)
        {
            case BinPropKind.String:
                sb.AppendLine($"{pad}{label}string = \"{p.Value}\"");
                break;
            case BinPropKind.Hash:
                if (p.Value is ulong u64)
                    sb.AppendLine($"{pad}{label}hash = {(u64 <= uint.MaxValue ? names.FormatBinHash((uint)u64) : $"0x{u64:x16}")}");
                break;
            case BinPropKind.WadChunkLink:
                if (p.Value is ulong link)
                    sb.AppendLine($"{pad}{label}link = \"{names.GetWadPath(link) ?? $"0x{link:x16}"}\"");
                break;
            case BinPropKind.ObjectLink:
                if (p.Value is uint objLink)
                    sb.AppendLine($"{pad}{label}pointer = \"{names.FormatBinEntry(objLink)}\"");
                break;
            case BinPropKind.Container:
            case BinPropKind.UnorderedContainer:
                sb.AppendLine($"{pad}{label}list[{p.Children.Count}] = {{");
                foreach (var c in p.Children)
                {
                    FormatProp(sb, c, names, indent + 1, ref lines, maxLines);
                    if (lines >= maxLines) break;
                }
                sb.AppendLine($"{pad}}}");
                break;
            case BinPropKind.Struct:
            case BinPropKind.Embedded:
                sb.AppendLine($"{pad}{label}{names.FormatBinType(p.ClassHash)} {{");
                foreach (var c in p.Children)
                {
                    FormatProp(sb, c, names, indent + 1, ref lines, maxLines);
                    if (lines >= maxLines) break;
                }
                sb.AppendLine($"{pad}}}");
                break;
            case BinPropKind.Map:
                sb.AppendLine($"{pad}{label}map[{p.MapItems.Count}] = {{");
                foreach (var (k, v) in p.MapItems)
                {
                    if (v.Children.Count > 0)
                    {
                        sb.AppendLine($"{pad}  {FormatInline(k, names)} => {names.FormatBinType(v.ClassHash)} {{");
                        foreach (var c in v.Children)
                        {
                            FormatProp(sb, c, names, indent + 2, ref lines, maxLines);
                            if (lines >= maxLines) break;
                        }
                        sb.AppendLine($"{pad}  }}");
                    }
                    else
                    {
                        sb.AppendLine($"{pad}  {FormatInline(k, names)} => {FormatInline(v, names)}");
                    }
                    if (++lines >= maxLines) break;
                }
                sb.AppendLine($"{pad}}}");
                break;
            case BinPropKind.Optional:
                sb.AppendLine($"{pad}{label}option[{p.Children.Count}] = {{");
                foreach (var c in p.Children)
                    FormatProp(sb, c, names, indent + 1, ref lines, maxLines);
                sb.AppendLine($"{pad}}}");
                break;
            default:
                sb.AppendLine($"{pad}{label}{p.Kind.ToString().ToLowerInvariant()} = {p.Value}");
                break;
        }
    }

    private static string FormatInline(BinPropertyNode n, NameTable names) => n.Kind switch
    {
        BinPropKind.String => $"\"{n.Value}\"",
        BinPropKind.Hash when n.Value is ulong u => u <= uint.MaxValue ? names.FormatBinHash((uint)u) : $"0x{u:x16}",
        BinPropKind.ObjectLink when n.Value is uint o => names.FormatBinEntry(o),
        BinPropKind.WadChunkLink when n.Value is ulong w => names.GetWadPath(w) ?? $"0x{w:x16}",
        _ => n.Value?.ToString() ?? "{...}"
    };
}
