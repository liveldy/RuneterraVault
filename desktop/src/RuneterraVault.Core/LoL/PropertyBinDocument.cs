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
    public bool BlendEnable { get; init; }
    public bool CullEnable { get; init; } = true;
    public bool IsAdditive { get; init; }
    public List<(string SamplerName, string? TexPath, ulong TexHash)> Samplers { get; init; } = new();

    public static bool IsSharedPlaceholderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Replace('\\', '/').ToLowerInvariant();
        return p.Contains("assets/shared/materials/black.", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/white.", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/blank.", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/gray.", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/grey.", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/stepsmask", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/bc_testtexture", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/default_gradient", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/matcap", StringComparison.Ordinal) ||
               p.Contains("assets/shared/materials/gradient", StringComparison.Ordinal);
    }

    public static bool IsUtilityOrMaskPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (IsSharedPlaceholderPath(path)) return true;
        var file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return file.Contains("scroll", StringComparison.Ordinal) ||
               file.Contains("_mask", StringComparison.Ordinal) ||
               file.Contains("mask_", StringComparison.Ordinal) ||
               file.EndsWith("mask", StringComparison.Ordinal) ||
               file.Contains("matcap", StringComparison.Ordinal) ||
               file.Contains("gradient", StringComparison.Ordinal) ||
               file.Contains("_lut", StringComparison.Ordinal) ||
               file.Contains("lut_", StringComparison.Ordinal) ||
               file.Contains("fresnel", StringComparison.Ordinal) ||
               file.Contains("distortion", StringComparison.Ordinal) ||
               file.Contains("flowmap", StringComparison.Ordinal) ||
               file.Contains("erode", StringComparison.Ordinal) ||
               file.Contains("noise", StringComparison.Ordinal) ||
               file.Contains("iridescen", StringComparison.Ordinal) ||
               file.Contains("color-bellcurve", StringComparison.Ordinal) ||
               file.Contains("screenspace", StringComparison.Ordinal);
    }

    public static bool IsFacialSubmeshName(string? submeshName)
    {
        if (string.IsNullOrWhiteSpace(submeshName)) return false;
        var sm = submeshName.ToLowerInvariant();
        if (sm.Contains("eyeglass", StringComparison.Ordinal) ||
            sm.Contains("eyewear", StringComparison.Ordinal) ||
            sm.Contains("goggle", StringComparison.Ordinal) ||
            sm.Contains("glasses", StringComparison.Ordinal) ||
            sm.Contains("visor", StringComparison.Ordinal))
        {
            return false;
        }

        return sm.StartsWith("eye", StringComparison.Ordinal) ||
               sm.Contains("_eye", StringComparison.Ordinal) ||
               sm.Contains("mouth", StringComparison.Ordinal) ||
               sm.StartsWith("lip", StringComparison.Ordinal) ||
               sm.Contains("_lip", StringComparison.Ordinal) ||
               sm.Contains("eyeshadow", StringComparison.Ordinal) ||
               sm.Contains("tattoo", StringComparison.Ordinal) ||
               sm.StartsWith("face_", StringComparison.Ordinal) ||
               sm is "face" or "basic" ||
               sm.Contains("lash", StringComparison.Ordinal) ||
               sm.Contains("brow", StringComparison.Ordinal) ||
               sm.Contains("blush", StringComparison.Ordinal);
    }

    public static bool IsFaceDecalTexture(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return file.Contains("_face", StringComparison.Ordinal) ||
               file.EndsWith("face", StringComparison.Ordinal) ||
               file.Contains("faceshape", StringComparison.Ordinal) ||
               file.Contains("_eyes", StringComparison.Ordinal) ||
               file.Contains("_mouth", StringComparison.Ordinal) ||
               file.Contains("eyelash", StringComparison.Ordinal);
    }

    public static bool IsWeakDefaultTexture(string? path) =>
        string.IsNullOrWhiteSpace(path) ||
        PropertyBinDocument.IsUiPortraitTexture(path) ||
        IsUtilityOrMaskPath(path) ||
        IsFaceDecalTexture(path);

    public (string? Path, ulong Hash, int BestScore) PickDiffuseTexture(NameTable? names = null)
    {
        static int Score(string samplerName, string? path, bool isRawHash)
        {
            var n = samplerName.Trim().ToLowerInvariant();
            if (IsSharedPlaceholderPath(path))
                return path!.Contains("blank.", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

            bool isUtilPath = IsUtilityOrMaskPath(path);
            if (isUtilPath)
            {
                // Repurposed Diffuse_Texture mask/scroll paths must never outrank real Main_Texture/Diffuse_Color
                if (n is "diffuse_texture" or "diffuse" or "diffusetexture" or "alt_diffuse_texture")
                    return 8;
                return 4;
            }

            if (isRawHash)
            {
                if (n is "main_texture" or "maintexture" or "diffuse_color" or "diffusecolor") return 118;
                if (n is "diffuse_texture" or "diffuse" or "diffusetexture" or "basecolor" or "base_color" or "albedo") return 108;
                if (n is "_layertex01" or "_layertex02" or "_layertex03" or "layertex01" or "layertex02" or "layertex03") return 92;
                if (n == "flipbook") return 85;
                if (n.Contains("mask", StringComparison.Ordinal) || n.Contains("scroll", StringComparison.Ordinal) ||
                    n.Contains("matcap", StringComparison.Ordinal) || n.Contains("lut", StringComparison.Ordinal) ||
                    n.Contains("fresnel", StringComparison.Ordinal) || n.Contains("distortion", StringComparison.Ordinal) ||
                    n.Contains("gradient", StringComparison.Ordinal) || n.Contains("noise", StringComparison.Ordinal) ||
                    n.Contains("flow", StringComparison.Ordinal) || n.Contains("outline", StringComparison.Ordinal) ||
                    n.Contains("bloom", StringComparison.Ordinal) || n.Contains("cubemap", StringComparison.Ordinal) ||
                    n.Contains("rma", StringComparison.Ordinal) || n.Contains("screenspace", StringComparison.Ordinal))
                    return 6;
                return 55;
            }

            if (n is "main_texture" or "maintexture") return 130;
            if (n is "diffuse_color" or "diffusecolor") return 125;
            if (n is "basecolor" or "base_color" or "albedo" or "color") return 120;
            if (n is "diffuse_texture" or "diffuse" or "diffusetexture") return 115;
            if (n == "alt_diffuse_texture") return 102;
            if (n is "_layertex01" or "_layertex02" or "_layertex03" or "layertex01" or "layertex02" or "layertex03") return 98;
            if (n == "flipbook") return 92;
            if (n.Contains("diffuse", StringComparison.Ordinal) && !n.Contains("_2", StringComparison.Ordinal) && !n.Contains("emissive", StringComparison.Ordinal)) return 95;
            if (n.Contains("mask", StringComparison.Ordinal) || n.Contains("scroll", StringComparison.Ordinal) ||
                n.Contains("noise", StringComparison.Ordinal) || n.Contains("gradient", StringComparison.Ordinal) ||
                n.Contains("ramp", StringComparison.Ordinal) || n.Contains("cubemap", StringComparison.Ordinal) ||
                n.Contains("matcap", StringComparison.Ordinal) || n.Contains("lut", StringComparison.Ordinal) ||
                n.Contains("fresnel", StringComparison.Ordinal) || n.Contains("distortion", StringComparison.Ordinal) ||
                n.Contains("flow", StringComparison.Ordinal) || n.Contains("outline", StringComparison.Ordinal) ||
                n.Contains("bloom", StringComparison.Ordinal) || n.Contains("rma", StringComparison.Ordinal) ||
                n.Contains("screenspace", StringComparison.Ordinal) || n.Contains("emission", StringComparison.Ordinal) ||
                n.Contains("pattern", StringComparison.Ordinal) || n.Contains("holographic", StringComparison.Ordinal) ||
                n.Contains("bottom_texture", StringComparison.Ordinal) || n.Contains("top_texture", StringComparison.Ordinal))
                return 6;
            if (path is not null && path.Contains("_tx_cm", StringComparison.OrdinalIgnoreCase)) return 88;
            return 45;
        }

        (string? Path, ulong Hash, int BestScore) best = (null, 0, -1);
        foreach (var (sName, sPath, sHash) in Samplers)
        {
            if (string.IsNullOrWhiteSpace(sPath) && sHash == 0) continue;
            var named = !string.IsNullOrWhiteSpace(sPath) ? sPath : names?.GetWadPath(sHash);
            bool isRawHash = string.IsNullOrWhiteSpace(named) && sHash != 0;
            var resolved = named ?? $"wadhash://{sHash:x16}";
            if (PropertyBinDocument.IsUiPortraitTexture(resolved)) continue;

            int sc = Score(sName, resolved, isRawHash);
            if (sc > best.BestScore)
                best = (resolved, sHash, sc);
        }
        return best;
    }
}

public sealed class SkinMetadataSummary
{
    public int? ChampionSkinId { get; set; }
    public string? ChampionSkinName { get; set; }
    public string? IconCirclePath { get; set; }
    public string? LoadscreenPath { get; set; }
    public string? SkeletonPath { get; set; }
    public string? SimpleSkinPath { get; set; }
    public string? DefaultTexturePath { get; set; }
    public string? FaceTexturePath { get; set; }
    public ulong DefaultTextureHash { get; set; }
    public uint? DefaultMaterialHash { get; set; }
    public uint? AnimationGraphObjectHash { get; set; }
    public List<string> TexturePaths { get; } = new();
    public List<ulong> TextureHashes { get; } = new();
    public List<string> AnimationPaths { get; } = new();
    public HashSet<string> InitialHiddenSubmeshes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> VfxAutoHideSubmeshes { get; } = new(StringComparer.OrdinalIgnoreCase);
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

        static string? ResolvePathOrHash(string? path, ulong hash, NameTable? n) =>
            !string.IsNullOrWhiteSpace(path)
                ? path
                : (hash != 0 ? (n?.GetWadPath(hash) ?? $"wadhash://{hash:x16}") : null);

        static bool LooksLikeVfxOverlaySubmesh(string sub)
        {
            var s = sub.ToLowerInvariant();
            return s.EndsWith("_vfx", StringComparison.Ordinal) ||
                   s.EndsWith("vfx", StringComparison.Ordinal) ||
                   s.EndsWith("fx", StringComparison.Ordinal) ||
                   s.Contains("smear", StringComparison.Ordinal) ||
                   s.Contains("bodymask", StringComparison.Ordinal) ||
                   s.EndsWith("color", StringComparison.Ordinal) ||
                   s.Contains("screensheath", StringComparison.Ordinal);
        }

        void TryAssignMaterial(string submesh, StaticMaterialInfo mat)
        {
            var (p, _, score) = mat.PickDiffuseTexture(names);
            if (string.IsNullOrWhiteSpace(p) || PropertyBinDocument.IsUiPortraitTexture(p))
                return;

            // If a StaticMaterialDef ONLY references black/white/blank/mask/scroll placeholders:
            if (score <= 10)
            {
                if (p.Contains("blank.", StringComparison.OrdinalIgnoreCase) ||
                    LooksLikeVfxOverlaySubmesh(submesh) ||
                    mat.IsAdditive)
                {
                    VfxAutoHideSubmeshes.Add(submesh);
                    map[submesh] = p;
                }
                // Otherwise let non-VFX geometry (e.g., Banner / cape with only cape_mask) fall back to DefaultTexturePath!
                return;
            }

            map[submesh] = p;
        }

        // Preserve any initial face decal sheet before DefaultMaterialHash / body promotion overwrites DefaultTexturePath
        if (string.IsNullOrWhiteSpace(DefaultTexturePath) && DefaultTextureHash != 0)
            DefaultTexturePath = ResolvePathOrHash(null, DefaultTextureHash, names);

        if (StaticMaterialInfo.IsFaceDecalTexture(DefaultTexturePath))
            FaceTexturePath = DefaultTexturePath;

        if (DefaultMaterialHash is uint dmHash)
        {
            if (StaticMaterials.TryGetValue(dmHash, out var dm) ||
                (extraMaterials is not null && extraMaterials.TryGetValue(dmHash, out dm)))
            {
                var (dmPath, _, dmScore) = dm.PickDiffuseTexture(names);
                if (!string.IsNullOrWhiteSpace(dmPath) && dmScore >= 40 && !PropertyBinDocument.IsUiPortraitTexture(dmPath))
                    DefaultTexturePath = dmPath;
            }
        }

        // Resolve Material / MaterialOverride references before explicit texture links if MaterialOverride defined BOTH (e.g. legacy link + modern Material),
        // EXCEPT when Material resolves only to black/blank utility while explicit texture link gave the real diffuse (e.g. Yasuo Skin97 Sword).
        foreach (var (sub, matHash) in SubmeshMaterialHashes)
        {
            StaticMaterialInfo? mat = null;
            if (!StaticMaterials.TryGetValue(matHash, out mat))
                extraMaterials?.TryGetValue(matHash, out mat);
            if (mat is not null)
                TryAssignMaterial(sub, mat);
        }

        foreach (var (sub, inlineMat) in InlineSubmeshMaterials)
        {
            if (!map.ContainsKey(sub) || VfxAutoHideSubmeshes.Contains(sub))
                TryAssignMaterial(sub, inlineMat);
        }

        foreach (var (sub, tex) in SubmeshTextureOverrides)
        {
            if (string.IsNullOrWhiteSpace(tex) || PropertyBinDocument.IsUiPortraitTexture(tex))
                continue;

            if (StaticMaterialInfo.IsUtilityOrMaskPath(tex))
            {
                if (tex.Contains("blank.", StringComparison.OrdinalIgnoreCase) || LooksLikeVfxOverlaySubmesh(sub))
                {
                    VfxAutoHideSubmeshes.Add(sub);
                    map.TryAdd(sub, tex);
                }
                // Ignore wind_noise / mask / lookup overrides on real body/weapon geometry so DefaultTexturePath applies cleanly
                continue;
            }

            if (!map.ContainsKey(sub) || VfxAutoHideSubmeshes.Remove(sub) || StaticMaterialInfo.IsUtilityOrMaskPath(map[sub]))
            {
                map[sub] = tex;
            }
        }

        foreach (var (sub, h) in SubmeshTextureHashOverrides)
        {
            if (map.ContainsKey(sub)) continue;
            var r = ResolvePathOrHash(null, h, names);
            if (string.IsNullOrWhiteSpace(r) || PropertyBinDocument.IsUiPortraitTexture(r))
                continue;

            if (StaticMaterialInfo.IsUtilityOrMaskPath(r))
            {
                if (r.Contains("blank.", StringComparison.OrdinalIgnoreCase) || LooksLikeVfxOverlaySubmesh(sub))
                {
                    VfxAutoHideSubmeshes.Add(sub);
                    map.TryAdd(sub, r);
                }
                continue;
            }
            map[sub] = r;
        }

        bool hadWeakDefault = StaticMaterialInfo.IsWeakDefaultTexture(DefaultTexturePath);
        if (hadWeakDefault)
        {
            if (StaticMaterialInfo.IsFaceDecalTexture(DefaultTexturePath) && string.IsNullOrWhiteSpace(FaceTexturePath))
                FaceTexturePath = DefaultTexturePath;

            string? promoted = null;
            foreach (var key in new[] { "Body", "Main", "Mesh", "Torso", "Coat", "Outfit", "Skin", "Base" })
            {
                if (map.TryGetValue(key, out var kTex) && !StaticMaterialInfo.IsWeakDefaultTexture(kTex))
                {
                    promoted = kTex;
                    break;
                }
            }

            if (promoted is null)
            {
                static int ScoreBodyFallback(string p)
                {
                    var lower = p.ToLowerInvariant();
                    int s = 10;
                    if (lower.Contains("_body", StringComparison.Ordinal)) s += 50;
                    if (lower.Contains("_base", StringComparison.Ordinal)) s += 20;
                    if (lower.Contains("_tx_cm", StringComparison.Ordinal)) s += 30;
                    if (!lower.Contains("/particles/", StringComparison.Ordinal)) s += 15;
                    else s -= 40;
                    if (lower.StartsWith("wadhash://", StringComparison.Ordinal)) s -= 15;
                    return s;
                }

                promoted = map.Values
                    .Concat(TexturePaths)
                    .Where(t => !StaticMaterialInfo.IsWeakDefaultTexture(t))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(ScoreBodyFallback)
                    .FirstOrDefault();
            }

            if (!string.IsNullOrWhiteSpace(promoted))
                DefaultTexturePath = promoted;
        }

        if (string.IsNullOrWhiteSpace(FaceTexturePath))
        {
            FaceTexturePath = map.Values
                .Concat(TexturePaths)
                .Where(t => StaticMaterialInfo.IsFaceDecalTexture(t) &&
                            !StaticMaterialInfo.IsUtilityOrMaskPath(t) &&
                            !t.Contains("finisher", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(t =>
                {
                    var l = t.ToLowerInvariant();
                    int s = 0;
                    if (l.EndsWith("_face_tx_cm.tex", StringComparison.Ordinal) || l.EndsWith("_face_tx_cm.dds", StringComparison.Ordinal)) s += 60;
                    if (l.Contains("faceshape", StringComparison.Ordinal)) s += 20;
                    if (l.Contains("face1", StringComparison.Ordinal)) s -= 20;
                    return s;
                })
                .FirstOrDefault();
        }

        return map;
    }
}

/// <summary>
/// Modern 2026-compatible Riot .bin parser supporting both PROP/PTCH containers and
/// Patch 16.21+ 8-byte XXH3 hashes inside StaticMaterialDef.name (0xff9d3409 / 0x8d39bde6)
/// with automatic length-bounded recovery.
/// </summary>
public sealed class PropertyBinDocument
{
    // Known hash constants from Riot .bin schemas & Virace/league-tools
    public const uint HashSkinCharacterDataProperties = 0x9B67E9F6u;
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
    public const uint HashTechniques = 0x844F384Eu;
    public const uint HashPasses = 0x623CD25Cu;
    public const uint HashShader = 0x355D5568u;
    public const uint HashBlendEnable = 0x23B75597u;
    public const uint HashCullEnable = 0x4B0F55CEu;
    public const uint HashDstColorBlendFactor = 0xBE0ABBF5u;
    public const uint HashChampionSkinId = 0xA977F4AEu;
    public const uint HashChampionSkinName = 0x2D78C328u;
    public const uint HashIconCircle = 0xE67284F4u;
    public const uint HashLoadscreen = 0x97F7188Du;
    public const uint HashImage = 0xB35135FAu;
    public const uint HashAnimationGraphData = 0xF5FB07C7u;
    public const uint HashMAnimationFilePath = 0x0329F1D7u;
    public const uint HashThemeMusic = 0x53AD3C01u;
    public const uint HashTagEventList = 0xD65BAC4Du;

    public static bool IsUiPortraitTexture(string p) =>
        p.Contains("loadscreen", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("_circle", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("icon_circle", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("square", StringComparison.OrdinalIgnoreCase) ||
        p.Contains("chromapreview", StringComparison.OrdinalIgnoreCase);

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
        bool hasPrimarySkinObj = Objects.Any(o => o.ClassHash == HashSkinCharacterDataProperties);
        foreach (var obj in Objects)
        {
            if (obj.ClassHash == HashStaticMaterialDef)
            {
                var mat = ParseStaticMaterial(obj.PathHash, obj.Properties);
                summary.StaticMaterials[obj.PathHash] = mat;
            }
            bool allowMeshOverride = !hasPrimarySkinObj || obj.ClassHash == HashSkinCharacterDataProperties;
            CollectFromProps(obj.Properties, summary, names, allowMeshOverride);
        }
        return summary;
    }

    private static StaticMaterialInfo ParseStaticMaterial(uint objHash, IEnumerable<BinPropertyNode> props)
    {
        var samplers = new List<(string SamplerName, string? TexPath, ulong TexHash)>();
        bool blendEnable = false;
        bool cullEnable = true;
        bool isAdditive = false;

        foreach (var p in props)
        {
            if (p.NameHash == HashSamplerValues)
            {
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
            else if (p.NameHash == HashTechniques)
            {
                foreach (var tech in p.Children)
                {
                    foreach (var tf in tech.Children)
                    {
                        if (tf.NameHash != HashPasses) continue;
                        foreach (var pass in tf.Children)
                        {
                            bool? passBlend = null;
                            uint dstFactor = 0;
                            foreach (var pf in pass.Children)
                            {
                                if (pf.NameHash == HashBlendEnable && pf.Value is bool be)
                                    passBlend = be;
                                else if (pf.NameHash == HashCullEnable && pf.Value is bool ce)
                                    cullEnable = ce;
                                else if (pf.NameHash == HashDstColorBlendFactor && pf.Value is uint df)
                                    dstFactor = df;
                            }
                            if (passBlend == true)
                            {
                                blendEnable = true;
                                if (dstFactor == 2) isAdditive = true;
                            }
                        }
                    }
                }
            }
        }
        return new StaticMaterialInfo
        {
            ObjectHash = objHash,
            BlendEnable = blendEnable,
            CullEnable = cullEnable,
            IsAdditive = isAdditive,
            Samplers = samplers
        };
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
                    summary.DefaultTexturePath ??= names?.GetWadPath(th) ?? $"wadhash://{th:x16}";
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

    private static void CollectFromProps(IEnumerable<BinPropertyNode> props, SkinMetadataSummary summary, NameTable? names, bool allowMeshOverride)
    {
        foreach (var p in props)
        {
            if (allowMeshOverride && p.NameHash == HashChampionSkinId)
            {
                if (p.Value is int id32) summary.ChampionSkinId ??= id32;
                else if (p.Value is uint u32) summary.ChampionSkinId ??= unchecked((int)u32);
            }
            else if (allowMeshOverride && p.NameHash == HashChampionSkinName && p.Value is string csn && !string.IsNullOrWhiteSpace(csn))
            {
                summary.ChampionSkinName ??= csn;
            }
            else if (allowMeshOverride && p.NameHash == HashIconCircle)
            {
                summary.IconCirclePath ??= ExtractImageLink(p, names);
            }
            else if (allowMeshOverride && p.NameHash == HashLoadscreen)
            {
                summary.LoadscreenPath ??= ExtractImageLink(p, names);
            }
            else if (p.NameHash == HashSkinAudioProperties)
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
            else if (allowMeshOverride && (p.NameHash == HashSkinMeshProperties || p.ClassHash == HashSkinMeshDataProperties))
            {
                ParseSkinMeshProps(p.Children, summary, names);
            }
            else if (p.NameHash == HashAnimationGraphData && p.Kind == BinPropKind.ObjectLink && p.Value is uint animHash && animHash != 0)
            {
                summary.AnimationGraphObjectHash ??= animHash;
            }
            else if (allowMeshOverride && p.NameHash == HashSkeleton && p.Value is string skl)
            {
                summary.SkeletonPath ??= skl;
            }
            else if (allowMeshOverride && p.NameHash == HashSimpleSkin && p.Value is string skn)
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
                CollectFromProps(p.Children, summary, names, allowMeshOverride);

            if (p.MapItems.Count > 0)
            {
                foreach (var (_, valNode) in p.MapItems)
                {
                    if (valNode.Children.Count > 0)
                        CollectFromProps(valNode.Children, summary, names, allowMeshOverride);
                }
            }
        }
    }

    private static string? ExtractImageLink(BinPropertyNode node, NameTable? names)
    {
        if (node.Kind == BinPropKind.WadChunkLink && node.Value is ulong h && h != 0)
            return names?.GetWadPath(h) ?? $"wadhash://{h:x16}";
        if (node.Value is string s && !string.IsNullOrWhiteSpace(s))
            return s;
        foreach (var ch in node.Children)
        {
            if (ExtractImageLink(ch, names) is { } nested)
                return nested;
        }
        return null;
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
