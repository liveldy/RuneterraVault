using System.IO.Hashing;
using System.Text;
using LeagueToolkit.IO.WadFile;
using RuneterraVault.Core.LoL;
using RuneterraVault.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RuneterraVault.Tests;

public class AhriProbeTests
{
    private readonly ITestOutputHelper _out;
    private const string TestBase = @"D:\RuneterraVault_TestCache\lol-testdata";
    private const string TestDataFinal = TestBase + @"\Game\DATA\FINAL";

    public AhriProbeTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Probe_Ahri_Wad_And_Bin()
    {
        var ahriWadPath = Path.Combine(TestDataFinal, "Champions", "Ahri.wad.client");
        Assert.True(File.Exists(ahriWadPath), $"Missing isolated test file: {ahriWadPath}");

        using var wad = Wad.Mount(ahriWadPath, false);
        _out.WriteLine($"Ahri.wad.client entries: {wad.Entries.Count}");
        Assert.True(wad.Entries.Count > 100);

        ulong skin0Hash = XxHash64.HashToUInt64(Encoding.UTF8.GetBytes("data/characters/ahri/skins/skin0.bin"));
        Assert.True(wad.Entries.TryGetValue(skin0Hash, out var skin0Entry), "skin0.bin hash missing");
        using var s = skin0Entry.GetDataHandle().GetDecompressedStream();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var raw = ms.ToArray();
        var doc = PropertyBinDocument.Parse(raw);
        var meta = doc.ExtractSkinMetadata();
        _out.WriteLine($"Skin0 BankUnits: {meta.BankUnits.Count}");
        foreach (var u in meta.BankUnits)
        {
            _out.WriteLine($"  Cat={u.Category} VO={u.VoiceOver} Events={u.Events.Count} Paths={string.Join(" | ", u.BankPaths)}");
        }
        var names = new HashTableService(new AppSettingsStore(), new VaultApiClient(new AppSettingsStore())).LoadBestAvailable();
        using var zhWad = ReadOnlyWadArchive.Open(Path.Combine(TestDataFinal, "Champions", "Ahri.zh_CN.wad.client"));
        _out.WriteLine($"Ahri.zh_CN.wad.client entries: {zhWad.EntryCount}");
        foreach (var e in zhWad.ReadEntries(names).Take(20))
            _out.WriteLine($"  zh entry: {e.Path ?? PathHashing.ToHex(e.Hash)} ({e.UncompressedSize} B)");
    }

    [Fact]
    public void Probe_Models_Materials_Animations_And_Plugins()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();

        foreach (var champAlias in new[] { "Ahri", "Yasuo", "Jinx", "Lux", "Thresh", "Viego" })
        {
            var wadPath = Path.Combine(TestDataFinal, "Champions", $"{champAlias}.wad.client");
            if (!File.Exists(wadPath)) continue;
            using var wad = ReadOnlyWadArchive.Open(wadPath);
            var entries = wad.ReadEntries(names).ToList();
            var skns = entries.Where(e => e.Extension == "skn").ToList();
            var skls = entries.Where(e => e.Extension == "skl").ToList();
            var anms = entries.Where(e => e.Extension == "anm").ToList();
            var texs = entries.Where(e => e.Extension == "tex" || e.Extension == "dds").ToList();
            _out.WriteLine($"=== {champAlias}: entries={entries.Count}, skn={skns.Count}, skl={skls.Count}, anm={anms.Count}, tex={texs.Count} ===");

            int sknOk = 0, sknFail = 0, texOk = 0, texFail = 0;
            foreach (var skn in skns.Take(10))
            {
                try
                {
                    var raw = wad.ReadBytes(skn.Hash);
                    using var ms = new MemoryStream(raw);
                    using var br = new BinaryReader(ms);
                    uint magic = br.ReadUInt32();
                    ushort maj = br.ReadUInt16(), min = br.ReadUInt16();
                    uint ranges = maj == 0 ? 1u : br.ReadUInt32();
                    var m = ModelService.Decode(raw, "skn");
                    sknOk++;
                    if (sknOk <= 2)
                        _out.WriteLine($"  SKN OK: {skn.Path} v{maj}.{min} ranges={ranges} parts={string.Join(",", m.Parts.Select(p => $"{p.Name}({p.VertexCount}v)"))}");
                }
                catch (Exception ex)
                {
                    sknFail++;
                    _out.WriteLine($"  SKN FAIL: {skn.Path ?? skn.DisplayName}: {ex.Message}");
                }
            }

            foreach (var skl in skls.Take(5))
            {
                var raw = wad.ReadBytes(skl.Hash);
                var sig = BitConverter.ToUInt32(raw, 4);
                var ascii = Encoding.ASCII.GetString(raw, 0, Math.Min(8, raw.Length));
                _out.WriteLine($"  SKL: {skl.Path ?? skl.DisplayName} len={raw.Length} sig=0x{sig:x8} ascii='{ascii}'");
            }

            var anmKinds = new Dictionary<string, int>();
            foreach (var anm in anms.Take(40))
            {
                var raw = wad.ReadBytes(anm.Hash);
                var hdr = raw.Length >= 12 ? $"{Encoding.ASCII.GetString(raw, 0, 8)} v{BitConverter.ToUInt32(raw, 8)}" : "short";
                anmKinds[hdr] = anmKinds.GetValueOrDefault(hdr) + 1;
            }
            _out.WriteLine($"  ANM headers (sample {Math.Min(40, anms.Count)}): {string.Join(", ", anmKinds.Select(kv => $"{kv.Key}={kv.Value}"))}");

            foreach (var tex in texs.Take(15))
            {
                try
                {
                    var raw = wad.ReadBytes(tex.Hash);
                    var d = TextureService.Decode(raw, tex.Extension);
                    texOk++;
                }
                catch (Exception ex)
                {
                    texFail++;
                    _out.WriteLine($"  TEX FAIL: {tex.Path ?? tex.DisplayName}: {ex.Message}");
                }
            }
            _out.WriteLine($"  SKN summary (10 sample): ok={sknOk} fail={sknFail} | TEX summary (15 sample): ok={texOk} fail={texFail}");

            // Dump first 2 skin bins as ritobin snippets focused on SkinMeshDataProperties / StaticMaterialDef
            foreach (var skinName in new[] { "skin0.bin", "skin4.bin" })
            {
                var binPath = $"data/characters/{champAlias.ToLowerInvariant()}/skins/{skinName}";
                if (wad.TryGetBytesByPath(binPath, out var binRaw))
                {
                    var doc = PropertyBinDocument.Parse(binRaw);
                    var rito = doc.ToRitobinText(names);
                    _out.WriteLine($"  BIN {binPath} deps=[{string.Join(", ", doc.Dependencies)}] len={rito.Length}");
                    foreach (var line in rito.Split('\n').Where(l =>
                        l.Contains("SkinMeshDataProperties") ||
                        l.Contains("StaticMaterialDef") ||
                        l.Contains("materialOverride") ||
                        l.Contains("initialSubmeshToHide") ||
                        l.Contains("submesh") ||
                        l.Contains("material:") ||
                        l.Contains("samplerValues") ||
                        l.Contains("textureName") ||
                        l.Contains("texturePath") ||
                        l.Contains("submeshShadows") ||
                        l.Contains(".tex") ||
                        l.Contains(".dds") ||
                        l.Contains("animationGraphData")).Take(40))
                    {
                        _out.WriteLine("    " + line.TrimEnd());
                    }
                }
            }
        }

        // Probe LeagueClient zh_CN-assets.wad & default-assets.wad
        foreach (var pluginWad in new[]
        {
            Path.Combine(TestBase, "LeagueClient", "Plugins", "rcp-be-lol-game-data", "zh_CN-assets.wad"),
            Path.Combine(TestBase, "LeagueClient", "Plugins", "rcp-be-lol-game-data", "default-assets.wad")
        })
        {
            if (!File.Exists(pluginWad)) continue;
            using var wad = ReadOnlyWadArchive.Open(pluginWad);
            var entries = wad.ReadEntries(names).ToList();
            var named = entries.Where(e => e.IsNamed).ToList();
            _out.WriteLine($"PLUGIN {Path.GetFileName(pluginWad)}: entries={entries.Count}, named={named.Count}");
            foreach (var g in named.GroupBy(e => string.Join('/', e.Path!.Split('/').Take(4))).OrderByDescending(g => g.Count()).Take(30))
            {
                _out.WriteLine($"  {g.Key} ({g.Count()}) sample: {g.First().Path}");
            }
        }
    }

    [Fact]
    public void Probe_Detailed_Skin_And_Plugin_Schema()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();

        // Check known FNV1a hashes against our observed hex hashes
        foreach (var candidate in new[]
        {
            "SkinCharacterDataProperties", "SkinMeshDataProperties", "SkinMeshDataProperties_MaterialOverride",
            "StaticMaterialDef", "StaticMaterialShaderSamplerDef", "StaticMaterialShaderParamDef",
            "skinMeshProperties", "skeleton", "simpleSkin", "texture", "material", "materialOverride",
            "submesh", "initialSubmeshToHide", "submeshesToHide", "submeshShadows",
            "samplerValues", "textureName", "TextureName", "texturePath", "texcoord",
            "selfIllumination", "fresnelColor", "reflectionOpacityDirect",
            "loadscreen", "championBanner", "iconCircle", "iconSquare", "iconCircle2",
            "animationGraphData", "mClipDataMap", "AtomicClipData", "mAnimationResourceData", "mAnimationFilePath",
            "mRig", "mTrackDataName"
        })
        {
            _out.WriteLine($"HASH 0x{PathHashing.HashBinFnv1a(candidate):x8} = {candidate}");
        }

        // Fast structural check: Animations/Skin0.bin + SKN winding/normals + complex skin material refs + LCU JSON schemas
        using (var ahriWad = ReadOnlyWadArchive.Open(Path.Combine(TestDataFinal, "Champions", "Ahri.wad.client")))
        {
            if (ahriWad.TryGetBytesByPath("data/characters/ahri/animations/skin0.bin", out var aRaw))
            {
                var doc = PropertyBinDocument.Parse(aRaw);
                _out.WriteLine($"ANIM objects={doc.Objects.Count}");
                var txt = doc.ToRitobinText(names, 200000);
                foreach (var l in txt.Split('\n').Where(x => x.Contains("anm", StringComparison.OrdinalIgnoreCase)).Take(25))
                    _out.WriteLine("ANM LINE: " + l.TrimEnd());
            }
            if (ahriWad.TryGetBytesByPath("assets/characters/ahri/skins/base/ahri_base.skn", out var sknRaw))
            {
                var m = ModelService.Decode(sknRaw, "skn");
                foreach (var p in m.Parts)
                {
                    int posDot = 0, negDot = 0;
                    for (int i = 0; i + 2 < p.Indices.Length; i += 3)
                    {
                        int i0 = p.Indices[i], i1 = p.Indices[i + 1], i2 = p.Indices[i + 2];
                        var v0 = new System.Numerics.Vector3(p.Positions[i0 * 3], p.Positions[i0 * 3 + 1], p.Positions[i0 * 3 + 2]);
                        var v1 = new System.Numerics.Vector3(p.Positions[i1 * 3], p.Positions[i1 * 3 + 1], p.Positions[i1 * 3 + 2]);
                        var v2 = new System.Numerics.Vector3(p.Positions[i2 * 3], p.Positions[i2 * 3 + 1], p.Positions[i2 * 3 + 2]);
                        var faceN = System.Numerics.Vector3.Cross(v1 - v0, v2 - v0);
                        var avgN = new System.Numerics.Vector3(p.Normals[i0 * 3], p.Normals[i0 * 3 + 1], p.Normals[i0 * 3 + 2]);
                        if (System.Numerics.Vector3.Dot(faceN, avgN) >= 0) posDot++; else negDot++;
                    }
                    _out.WriteLine($"WINDING {p.Name}: CCW(same-as-normal)={posDot}, CW(flipped)={negDot}");
                }
            }
        }

        // Sample LCU zh_CN JSON snippets
        var zhPluginWad = Path.Combine(TestBase, "LeagueClient", "Plugins", "rcp-be-lol-game-data", "zh_CN-assets.wad");
        if (File.Exists(zhPluginWad))
        {
            using var wad = ReadOnlyWadArchive.Open(zhPluginWad);
            foreach (var jp in new[]
            {
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/champion-summary.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/items.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/perks.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/summoner-spells.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/ward-skins.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/maps.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/companions.json",
                "plugins/rcp-be-lol-game-data/global/zh_cn/v1/champions/103.json"
            })
            {
                if (wad.TryGetBytesByPath(jp, out var raw))
                {
                    var s = Encoding.UTF8.GetString(raw);
                    _out.WriteLine($"=== {Path.GetFileName(jp)} ===");
                    _out.WriteLine(s.Substring(0, Math.Min(650, s.Length)));
                }
            }
        }
        var defPluginWad = Path.Combine(TestBase, "LeagueClient", "Plugins", "rcp-be-lol-game-data", "default-assets.wad");
        var defPluginWad2 = Path.Combine(TestBase, "LeagueClient", "Plugins", "rcp-be-lol-game-data", "default-assets2.wad");
        foreach (var wPath in new[] { defPluginWad, defPluginWad2 }.Where(File.Exists))
        {
            using var dw = ReadOnlyWadArchive.Open(wPath);
            foreach (var testAsset in new[]
            {
                "plugins/rcp-be-lol-game-data/global/default/v1/champion-icons/103.png",
                "plugins/rcp-be-lol-game-data/global/default/assets/items/icons2d/1001_class_t1_bootsofspeed.png",
                "plugins/rcp-be-lol-game-data/global/default/data/spells/icons2d/summoner_boost.png",
                "plugins/rcp-be-lol-game-data/global/default/content/src/leagueclient/wardskinimages/wardhero_0.png"
            })
            {
                _out.WriteLine($"{Path.GetFileName(wPath)} CHECK {testAsset} => {dw.TryGetBytesByPath(testAsset, out var b)} ({b.Length} B)");
            }
        }
    }
}
