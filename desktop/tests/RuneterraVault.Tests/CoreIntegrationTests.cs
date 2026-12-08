using RuneterraVault.Core.LoL;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RuneterraVault.Tests;

public class CoreIntegrationTests
{
    private readonly ITestOutputHelper _out;
    private const string TestDataRoot = @"D:\RuneterraVault_TestCache\lol-testdata\Game\DATA";

    public CoreIntegrationTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Catalog_And_PropertyBin_Parse_Ahri_And_Yasuo()
    {
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);
        Assert.Contains(champs, c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(champs, c => c.Alias.Equals("Yasuo", StringComparison.OrdinalIgnoreCase));

        var ahri = champs.First(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        var skins = ChampionCatalogService.LoadChampionSkins(ahri);
        _out.WriteLine($"Ahri skins loaded: {skins.Count}");
        Assert.NotEmpty(skins);

        var baseSkin = skins.First(s => s.SkinIndex == 0);
        Assert.False(string.IsNullOrEmpty(baseSkin.SimpleSkinPath));
        Assert.False(string.IsNullOrEmpty(baseSkin.SkeletonPath));
        Assert.True(baseSkin.EventCount > 0, "Expected audio events in skin0.bin");
        _out.WriteLine($"Skin0: model={baseSkin.SimpleSkinPath}, skl={baseSkin.SkeletonPath}, textures={baseSkin.TexturePaths.Count}, events={baseSkin.EventCount}");
    }

    [Fact]
    public void VoiceEventMapper_Maps_Ahri_ZhCn_Events_To_Wems()
    {
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);
        var ahri = champs.First(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        var skins = ChampionCatalogService.LoadChampionSkins(ahri);
        var baseSkin = skins.First(s => s.SkinIndex == 0);

        var report = ChampionCatalogService.MapChampionVoice(ahri, baseSkin, "zh_CN");
        _out.WriteLine($"Ahri zh_CN Voice Report: totalWems={report.TotalWems}, mapped={report.MappedWems} ({report.CoveragePercent:F1}%), events={report.TotalEvents}");
        foreach (var sample in report.Lines.Where(l => l.EventNames.Count > 0).Take(8))
            _out.WriteLine($"  [{sample.SemanticGroup}] {sample.PrimaryEventName} -> {sample.WemId}.wem ({sample.CodecName}, {sample.SizeBytes} B)");

        Assert.True(report.TotalWems > 20, "Expected Ahri zh_CN voice WEMs");
        Assert.True(report.MappedWems > 10, "Expected mapped voice events via HIRC");
    }

    [Fact]
    public void Texture_And_Model_Export_Produces_Valid_Png_Obj_Glb()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);
        var ahri = champs.First(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        var skins = ChampionCatalogService.LoadChampionSkins(ahri, names);
        var baseSkin = skins.First(s => s.SkinIndex == 0);

        using var wad = ReadOnlyWadArchive.Open(ahri.BaseWadPath);
        Assert.True(wad.TryGetBytesByPath(baseSkin.SimpleSkinPath!, out var sknBytes));
        var model = ModelService.Decode(sknBytes, "skn");
        _out.WriteLine($"Model: {model.Summary}, resolved textures: {baseSkin.TexturePaths.Count}");
        Assert.True(model.VertexCount > 100);
        Assert.True(model.TriangleCount > 100);

        byte[]? pngBytes = null;
        if (baseSkin.TexturePaths.Count > 0 && wad.TryGetBytesByPath(baseSkin.TexturePaths[0], out var texBytes))
        {
            var decoded = TextureService.Decode(texBytes, Path.GetExtension(baseSkin.TexturePaths[0]));
            pngBytes = PngWriter.EncodeRgbaToPngBytes(decoded.Width, decoded.Height, decoded.Rgba);
            _out.WriteLine($"Texture: {baseSkin.TexturePaths[0]} -> {decoded.Summary} -> PNG {pngBytes.Length} bytes");
            Assert.True(decoded.Width >= 64 && decoded.Height >= 64);
            Assert.Equal((byte)0x89, pngBytes[0]);
        }
        Assert.NotNull(pngBytes);

        var tmpOut = Path.Combine(Path.GetTempPath(), "rv-model-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var glbPath = Path.Combine(tmpOut, "ahri_base.glb");
            var objPath = Path.Combine(tmpOut, "ahri_base.obj");
            ModelService.ExportGlb(model, glbPath, pngBytes);
            ModelService.ExportObj(model, objPath);
            Assert.True(new FileInfo(glbPath).Length > 1024);
            Assert.True(new FileInfo(objPath).Length > 1024);
        }
        finally
        {
            if (Directory.Exists(tmpOut)) Directory.Delete(tmpOut, true);
        }
    }

    [Fact]
    public async Task Vgmstream_And_FasterWhisper_Transcribe_Ahri_Voice()
    {
        var settings = new AppSettingsStore();
        var vgm = AudioTranscoder.FindVgmstream(settings);
        Assert.False(string.IsNullOrEmpty(vgm), "Expected vgmstream-cli.exe available on machine");

        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);
        var ahri = champs.First(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        var skins = ChampionCatalogService.LoadChampionSkins(ahri);
        var baseSkin = skins.First(s => s.SkinIndex == 0);
        var report = ChampionCatalogService.MapChampionVoice(ahri, baseSkin, "zh_CN");

        // Pick a reasonably sized mapped voice line (20KB - 200KB)
        var line = report.Lines.FirstOrDefault(l => l.EventNames.Count > 0 && l.SizeBytes is > 15000 and < 300000)
                   ?? report.Lines.First();

        using var locWad = ReadOnlyWadArchive.Open(line.SourceWadPath);
        Assert.True(locWad.TryGetBytesByPath(line.ContainerEntryPath, out var containerBytes));
        var container = WwiseContainer.Parse(containerBytes);
        var stream = container.Streams.First(s => s.WemId == line.WemId);
        var wemBytes = container.ExtractStreamBytes(stream);

        var tmpOut = Path.Combine(Path.GetTempPath(), "rv-voice-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var wavPath = Path.Combine(tmpOut, $"{line.WemId}.wav");
            var mp3Path = Path.Combine(tmpOut, $"{line.WemId}.mp3");
            AudioTranscoder.DecodeWemToWav(vgm!, wemBytes, wavPath);
            AudioTranscoder.ConvertWavToMp3(wavPath, mp3Path);
            Assert.True(new FileInfo(wavPath).Length > 4096);
            Assert.True(new FileInfo(mp3Path).Length > 1024);

            await using var whisper = new FasterWhisperService(settings);
            var probe = await whisper.ProbeAsync();
            _out.WriteLine($"Whisper probe: {probe.Available} - {probe.Detail}");
            Assert.True(probe.Available, probe.Detail);

            var result = await whisper.TranscribeAsync(wavPath, "zh", model: "base");
            _out.WriteLine($"Transcribed [{line.PrimaryEventName} -> {line.WemId}.wem]: \"{result.Text}\" (lang={result.Language}, dur={result.Duration}s)");
            Assert.True(result.Ok);
            Assert.False(string.IsNullOrWhiteSpace(result.Text));
        }
        finally
        {
            if (Directory.Exists(tmpOut)) Directory.Delete(tmpOut, true);
        }
    }

    [Fact]
    public void Submesh_Materials_Skeleton_Animation_And_AnimatedGlb_Work()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);

        // Verify Ahri per-submesh textures, hidden submeshes, skeleton, animation & GLB
        var ahri = champs.First(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("九尾妖狐", ahri.ChineseName);
        var skins = ChampionCatalogService.LoadChampionSkins(ahri, names);
        var skin0 = skins.First(s => s.SkinIndex == 0);

        Assert.Contains("Body_Proxy", skin0.InitialHiddenSubmeshes ?? new HashSet<string>());
        Assert.NotNull(skin0.SubmeshTextures);
        Assert.True(skin0.SubmeshTextures!.TryGetValue("Body", out var bodyTex) && bodyTex.Contains("ahri_base_tx_cm", StringComparison.OrdinalIgnoreCase));
        Assert.True(skin0.SubmeshTextures.TryGetValue("Tails", out var tailsTex) && tailsTex.Contains("ahri_base_tails_tx_cm", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(bodyTex, tailsTex);
        Assert.NotEmpty(skin0.AnimationPaths ?? Array.Empty<string>());

        using var wad = ReadOnlyWadArchive.Open(ahri.BaseWadPath);
        Assert.True(wad.TryGetBytesByPath(skin0.SimpleSkinPath!, out var sknBytes));
        Assert.True(wad.TryGetBytesByPath(skin0.SkeletonPath!, out var sklBytes));
        var model = ModelService.Decode(sknBytes, "skn");
        var rig = RigSkeleton.Parse(sklBytes, "Ahri_Base");
        Assert.True(rig.Joints.Count > 20);

        IAnimationEvaluator? idleClip = null;
        foreach (var ap in skin0.AnimationPaths!.Take(10))
        {
            if (wad.TryGetBytesByPath(ap, out var aBytes))
            {
                try
                {
                    idleClip = AnimationLoader.Parse(aBytes, Path.GetFileNameWithoutExtension(ap), ap);
                    if (idleClip.Duration > 0.2f && idleClip.TrackCount > 5) break;
                }
                catch { }
            }
        }
        Assert.NotNull(idleClip);
        var poseBind = ModelService.EvaluateSkinPose(model, rig, null, 0f);
        var poseAnim = ModelService.EvaluateSkinPose(model, rig, idleClip, idleClip!.Duration * 0.4f);
        Assert.Equal(rig.Joints.Count, poseAnim.JointWorldPositions.Length);
        Assert.NotEmpty(poseAnim.BoneSegments);

        // Ensure animated vertices are finite, reasonable bounds, and moved cleanly
        float minYBind = float.MaxValue, maxYBind = float.MinValue;
        float minYAnim = float.MaxValue, maxYAnim = float.MinValue;
        float deltaSum = 0f;
        for (int i = 0; i < poseBind.Parts[0].VertexCount; i++)
        {
            float by = poseBind.Parts[0].Positions[i * 3 + 1];
            float ay = poseAnim.Parts[0].Positions[i * 3 + 1];
            Assert.False(float.IsNaN(ay));
            minYBind = MathF.Min(minYBind, by); maxYBind = MathF.Max(maxYBind, by);
            minYAnim = MathF.Min(minYAnim, ay); maxYAnim = MathF.Max(maxYAnim, ay);
            deltaSum += MathF.Abs(ay - by);
        }
        _out.WriteLine($"Ahri Rig={rig.Joints.Count} joints, Anim={idleClip.Name} ({idleClip.Duration:F2}s @ {idleClip.Fps:F0}fps, {idleClip.TrackCount} tracks), BindY=[{minYBind:F1},{maxYBind:F1}], AnimY=[{minYAnim:F1},{maxYAnim:F1}], avgDeltaY={deltaSum / poseBind.Parts[0].VertexCount:F2}");
        Assert.InRange(maxYAnim - minYAnim, (maxYBind - minYBind) * 0.4f, (maxYBind - minYBind) * 2.2f);
        Assert.True(deltaSum > 0.1f);

        // Verify Viego Skin4 resolves weapon + body + wraith distinct textures + hides Recall/Wraith
        var viego = champs.First(c => c.Alias.Equals("Viego", StringComparison.OrdinalIgnoreCase));
        var vSkin4 = ChampionCatalogService.LoadChampionSkins(viego, names).First(s => s.SkinIndex == 4);
        Assert.Contains("Recall", vSkin4.InitialHiddenSubmeshes ?? new HashSet<string>());
        Assert.True(vSkin4.SubmeshTextures!.TryGetValue("Sword", out var swordTex) && swordTex.Contains("weapon", StringComparison.OrdinalIgnoreCase));

        // Verify rigged animated multi-material GLB output
        var subTexPngs = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sm, tp) in skin0.SubmeshTextures)
        {
            if (wad.TryGetBytesByPath(tp, out var tb))
            {
                var dec = TextureService.Decode(tb, Path.GetExtension(tp));
                subTexPngs[sm] = PngWriter.EncodeRgbaToPngBytes(dec.Width, dec.Height, dec.Rgba);
            }
        }
        var tmpGlb = Path.Combine(Path.GetTempPath(), $"rv-rig-{Guid.NewGuid():N}.glb");
        try
        {
            ModelService.ExportGlb(model, tmpGlb, null, subTexPngs, rig, new[] { (idleClip.Name, idleClip) }, skin0.InitialHiddenSubmeshes);
            var bytes = File.ReadAllBytes(tmpGlb);
            Assert.True(bytes.Length > 50000);
            uint jsonLen = BitConverter.ToUInt32(bytes, 12);
            var json = System.Text.Encoding.UTF8.GetString(bytes, 20, (int)jsonLen);
            Assert.Contains("\"skins\"", json);
            Assert.Contains("\"animations\"", json);
            Assert.Contains("\"materials\"", json);
            _out.WriteLine($"Exported rigged animated GLB: {bytes.Length:N0} bytes");
        }
        finally
        {
            if (File.Exists(tmpGlb)) File.Delete(tmpGlb);
        }
    }

    [Fact]
    public void LeagueClientPlugins_Provide_Localization_And_GameData()
    {
        var (_, pluginsDir) = WadScanner.ResolveInstallDirectories(@"D:\RuneterraVault_TestCache\lol-testdata\LeagueClient\Plugins");
        Assert.False(string.IsNullOrEmpty(pluginsDir));

        using var lcu = new LeagueClientDataService(pluginsDir!);
        Assert.True(lcu.HasData);

        var items = lcu.LoadCategory("items");
        var perks = lcu.LoadCategory("perks");
        var spells = lcu.LoadCategory("spells");
        var wards = lcu.LoadCategory("wards");
        var boots = items.FirstOrDefault(i => i.Id == "1001");
        Assert.NotNull(boots);
        Assert.Equal("鞋子", boots!.Name);
        Assert.NotEmpty(perks);
        Assert.NotEmpty(spells);
        Assert.NotEmpty(wards);

        var iconBytes = lcu.TryReadGameDataAsset(boots.IconAssetPath, out var resolvedPath);
        Assert.NotNull(iconBytes);
        Assert.True(iconBytes!.Length > 500);
        _out.WriteLine($"LCU items={items.Count}, perks={perks.Count}, spells={spells.Count}, wards={wards.Count}, bootsIcon={resolvedPath} ({iconBytes.Length} B)");
    }

    [Fact]
    public void AudioNoteStore_Isolates_Notes_By_Holos_Account()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"rv-notes-{Guid.NewGuid():N}");
        try
        {
            var settings = new AppSettingsStore(tmpDir);
            var api = new VaultApiClient(settings);
            var auth = new HolosAuthService(settings, api);
            var store = new AudioNoteStore(settings, auth, api);

            // Guest account note
            store.UpsertLocal("Ahri", "Skin 0", "zh_CN", "Play_vo_Ahri_Move", 12345u, "访客备注内容", "manual");
            Assert.Single(store.ListOrdered());

            // Simulate signed-in Account A
            settings.Current.HolosAccessToken = "tok-a";
            settings.Current.HolosSub = "user-a-001";
            var recA = store.UpsertLocal("Ahri", "Skin 0", "zh_CN", "Play_vo_Ahri_Move", 12345u, "账号A转文字备注", "whisper");
            Assert.Equal("ahri_zh_cn_12345", recA.Id);
            Assert.Equal("账号A转文字备注", store.LoadAll()["ahri_zh_cn_12345"].Note);

            // Simulate signed-in Account B -> must not leak Account A's notes
            settings.Current.HolosAccessToken = "tok-b";
            settings.Current.HolosSub = "user-b-002";
            Assert.Empty(store.ListOrdered());

            // Switch back to Account A -> note persists
            settings.Current.HolosSub = "user-a-001";
            Assert.Single(store.ListOrdered());
            Assert.Equal("账号A转文字备注", store.ListOrdered()[0].Note);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void Wing_Material_And_TftStub_Fixes_Work_Correctly()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);

        // TFTChampion stub must be ignored
        Assert.DoesNotContain(champs, c => c.Alias.StartsWith("TFT", StringComparison.OrdinalIgnoreCase));

        // Kayle base texture & wing submeshes
        var kayle = champs.First(c => c.Alias.Equals("Kayle", StringComparison.OrdinalIgnoreCase));
        var kayleSkins = ChampionCatalogService.LoadChampionSkins(kayle, names);
        var kayle0 = kayleSkins.First(s => s.SkinIndex == 0);
        Assert.False(string.IsNullOrEmpty(kayle0.SimpleSkinPath));
        Assert.NotEmpty(kayle0.TexturePaths);
        _out.WriteLine($"Kayle Skin0 defaultTex={kayle0.DefaultTexturePath}, submeshes={kayle0.SubmeshTextures?.Count ?? 0}");

        // Gwen Skin 48 must resolve real body diffuse rather than scrolltex/mask
        var gwen = champs.FirstOrDefault(c => c.Alias.Equals("Gwen", StringComparison.OrdinalIgnoreCase));
        if (gwen is not null)
        {
            var gwen48 = ChampionCatalogService.LoadChampionSkins(gwen, names).FirstOrDefault(s => s.SkinIndex == 48);
            if (gwen48 is not null)
            {
                Assert.DoesNotContain("scrolltex", gwen48.DefaultTexturePath ?? "", StringComparison.OrdinalIgnoreCase);
                _out.WriteLine($"Gwen Skin48 defaultTex={gwen48.DefaultTexturePath}, submeshes={string.Join(", ", (gwen48.SubmeshTextures ?? new Dictionary<string, string>()).Select(kv => $"{kv.Key}={Path.GetFileName(kv.Value)}"))}");
            }
        }

        // Aatrox Skin 33 must prioritize DefaultMaterialHash / body diffuse over stale/VFX texture
        var aatrox = champs.FirstOrDefault(c => c.Alias.Equals("Aatrox", StringComparison.OrdinalIgnoreCase));
        if (aatrox is not null)
        {
            var a33 = ChampionCatalogService.LoadChampionSkins(aatrox, names).FirstOrDefault(s => s.SkinIndex == 33);
            if (a33 is not null)
            {
                Assert.NotNull(a33.SubmeshTextures);
                Assert.NotEmpty(a33.SubmeshTextures!);
                _out.WriteLine($"Aatrox Skin33 defaultTex={a33.DefaultTexturePath}, submeshes={string.Join(", ", a33.SubmeshTextures!.Select(kv => $"{kv.Key}={Path.GetFileName(kv.Value)}"))}");
            }
        }
    }

    [Fact]
    public void LittleLegends_TftChampions_RichChampion_And_BgmCatalog_Work()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();
        var (_, pluginsDir) = WadScanner.ResolveInstallDirectories(@"D:\RuneterraVault_TestCache\lol-testdata\LeagueClient\Plugins");
        using var lcu = new LeagueClientDataService(pluginsDir!);

        // Check category labels
        Assert.Contains(LeagueClientDataService.EncyclopediaCategories, c => c.Label == "守卫皮肤");
        Assert.DoesNotContain(LeagueClientDataService.EncyclopediaCategories, c => c.Label.Contains("眼皮") || c.Label.Contains("档案"));
        Assert.Contains(LeagueClientDataService.EncyclopediaCategories, c => c.Label == "英雄");
        Assert.Contains(LeagueClientDataService.EncyclopediaCategories, c => c.Key == "bgm" && c.Label == "背景音乐");

        // TFT Champions must load cleanly (previously crashed on character_record nesting)
        var tftChamps = lcu.LoadCategory("tft-champions");
        Assert.True(tftChamps.Count > 500, $"Expected > 500 tft champions, got {tftChamps.Count}");
        _out.WriteLine($"TFT Champions loaded cleanly: {tftChamps.Count}");

        // Rich Champion Profile: Ahri (103) vertical skin portraits + chromas
        var ahriRich = lcu.LoadRichChampionProfile(103);
        Assert.NotNull(ahriRich);
        Assert.NotNull(ahriRich!.Passive);
        Assert.Equal(4, ahriRich.Spells.Count);
        Assert.True(ahriRich.Skins.Count > 10);
        Assert.All(ahriRich.Skins, sk => Assert.False(string.IsNullOrWhiteSpace(sk.LoadScreenPath)));
        Assert.Contains(ahriRich.Skins, sk => sk.Chromas.Count > 0);
        _out.WriteLine($"Ahri Rich Profile: {ahriRich.Name}, spells={ahriRich.Spells.Count}, skins={ahriRich.Skins.Count}, chromas={ahriRich.Skins.Sum(s => s.Chromas.Count)}");

        // Little Legends discovery + variant 3D models
        var compMeta = lcu.LoadCompanionsByItemId();
        Assert.True(compMeta.Count > 500);
        var companions = LittleLegendsCatalogService.DiscoverLittleLegends(@"D:\RuneterraVault_TestCache\lol-testdata", compMeta, names);
        Assert.True(companions.Count > 100, $"Expected > 100 little legends, got {companions.Count}");
        var sampleComp = companions.FirstOrDefault(c => c.SpeciesKey.Contains("gwen", StringComparison.OrdinalIgnoreCase)) ?? companions[0];
        var variants = LittleLegendsCatalogService.LoadVariants(sampleComp, compMeta, names);
        Assert.NotEmpty(variants);
        Assert.Contains(variants, v => !string.IsNullOrEmpty(v.SimpleSkinPath) && v.TexturePaths.Count > 0);
        _out.WriteLine($"Little Legends: {companions.Count} species, {sampleComp.DisplayTitle} has {variants.Count} variants");

        // BGM catalog with Chinese usage descriptions
        var bgms = LeagueClientDataService.LoadBgmCatalog(@"D:\RuneterraVault_TestCache\lol-testdata", names);
        Assert.True(bgms.Count > 5, $"Expected BGM tracks, got {bgms.Count}");
        Assert.All(bgms, b => Assert.False(string.IsNullOrWhiteSpace(b.UsageScenario)));
        _out.WriteLine($"BGM catalog loaded {bgms.Count} tracks; sample: [{bgms[0].CategoryTag}] {bgms[0].Title} -> {bgms[0].UsageScenario}");
    }

    [Fact]
    public void AudioNoteStore_DeleteLocal_RemovesSpecificRecordOnly()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"rv-notes-{Guid.NewGuid():N}");
        try
        {
            var settings = new AppSettingsStore(tmpDir);
            var api = new VaultApiClient(settings);
            var auth = new HolosAuthService(settings, api);
            var store = new AudioNoteStore(settings, auth, api);
            store.UpsertLocal("Ahri", "Skin 0", "zh_CN", "Play_vo_Ahri_Move3D", 1111, "备注一", "manual", "acct1");
            store.UpsertLocal("Ahri", "Skin 0", "zh_CN", "Play_vo_Ahri_Attack3D", 2222, "备注二", "whisper", "acct1");
            Assert.Equal(2, store.ListOrdered("acct1").Count);

            var deleted = store.DeleteLocal("Ahri", "zh_CN", 1111, "acct1");
            Assert.Equal("", deleted.Note);
            var remaining = store.ListOrdered("acct1");
            Assert.Single(remaining);
            Assert.Equal("2222", remaining[0].WemId);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void TextureResolution_ExcludesRootBin_And_RepairsLittleLegendDefaults_And_MigratesServerUrl()
    {
        var settings = new AppSettingsStore();
        var names = new HashTableService(settings, new VaultApiClient(settings)).LoadBestAvailable();
        var (_, pluginsDir) = WadScanner.ResolveInstallDirectories(@"D:\RuneterraVault_TestCache\lol-testdata\LeagueClient\Plugins");
        using var lcu = new LeagueClientDataService(pluginsDir!);

        // 1. Exclude root.bin (Skin 999) and repair Morgana Skin 60 null DefaultTexturePath
        var champs = ChampionCatalogService.DiscoverChampions(TestDataRoot);
        var morgana = champs.First(c => c.Alias.Equals("Morgana", StringComparison.OrdinalIgnoreCase));
        var morgSkins = ChampionCatalogService.LoadChampionSkins(morgana, names);
        Assert.DoesNotContain(morgSkins, s => s.BinPath.EndsWith("/root.bin", StringComparison.OrdinalIgnoreCase));
        var m60 = morgSkins.FirstOrDefault(s => s.SkinIndex == 60);
        if (m60 is not null)
        {
            Assert.False(StaticMaterialInfo.IsWeakDefaultTexture(m60.DefaultTexturePath), $"Expected body default texture for Morgana skin 60, got {m60.DefaultTexturePath}");
        }

        // 2. Little Legends: PetChibiGwen body default != _face, PetBubbleTeaBear default != blank.tex and no wind_noise override on Pearl01
        var compMeta = lcu.LoadCompanionsByItemId();
        var companions = LittleLegendsCatalogService.DiscoverLittleLegends(@"D:\RuneterraVault_TestCache\lol-testdata", compMeta, names);

        var gwen = companions.First(c => c.SpeciesKey.Equals("petchibigwen", StringComparison.OrdinalIgnoreCase));
        var gwenVar = LittleLegendsCatalogService.LoadVariants(gwen, compMeta, names).First();
        Assert.False(StaticMaterialInfo.IsWeakDefaultTexture(gwenVar.DefaultTexturePath), $"Expected non-face body texture for PetChibiGwen, got {gwenVar.DefaultTexturePath}");
        Assert.Contains("_face", gwenVar.FaceTexturePath ?? "", StringComparison.OrdinalIgnoreCase);

        var bear = companions.First(c => c.SpeciesKey.Equals("petbubbleteabear", StringComparison.OrdinalIgnoreCase));
        var bearVars = LittleLegendsCatalogService.LoadVariants(bear, compMeta, names);
        Assert.NotEmpty(bearVars);
        foreach (var bv in bearVars)
        {
            Assert.False(StaticMaterialInfo.IsWeakDefaultTexture(bv.DefaultTexturePath), $"Expected real body texture for {bear.SpeciesKey} variant {bv.SkinIndex}, got {bv.DefaultTexturePath}");
            Assert.Contains("_face", bv.FaceTexturePath ?? "", StringComparison.OrdinalIgnoreCase);
            if (bv.SubmeshTextures is not null && bv.SubmeshTextures.TryGetValue("Pearl01", out var pearlTex))
                Assert.DoesNotContain("noise", pearlTex, StringComparison.OrdinalIgnoreCase);
        }

        // 2b. Facial submesh classifier & cross-theme / extra face submeshes (Buglet / ChibiEzreal / ChibiAnnie)
        Assert.True(StaticMaterialInfo.IsFacialSubmeshName("Lip"));
        Assert.True(StaticMaterialInfo.IsFacialSubmeshName("Lip_Base"));
        Assert.True(StaticMaterialInfo.IsFacialSubmeshName("Eyeshadow_Base"));
        Assert.True(StaticMaterialInfo.IsFacialSubmeshName("ClosedMouth_MAT"));
        Assert.True(StaticMaterialInfo.IsFacialSubmeshName("Eye_MAT"));
        Assert.False(StaticMaterialInfo.IsFacialSubmeshName("Eyeglass"));
        Assert.False(StaticMaterialInfo.IsFacialSubmeshName("Body"));

        var buglet = companions.FirstOrDefault(c => c.SpeciesKey.Equals("petbuglet", StringComparison.OrdinalIgnoreCase));
        if (buglet is not null)
        {
            var bugBase = LittleLegendsCatalogService.LoadVariants(buglet, compMeta, names).OrderBy(v => v.SkinIndex).FirstOrDefault();
            Assert.NotNull(bugBase);
            Assert.False(StaticMaterialInfo.IsWeakDefaultTexture(bugBase!.DefaultTexturePath));
            if (!string.IsNullOrWhiteSpace(bugBase.FaceTexturePath))
                Assert.DoesNotContain("kaiju2", bugBase.FaceTexturePath, StringComparison.OrdinalIgnoreCase);
        }

        var ez = companions.FirstOrDefault(c => c.SpeciesKey.Equals("petchibiezreal", StringComparison.OrdinalIgnoreCase));
        if (ez is not null)
        {
            var ezBase = LittleLegendsCatalogService.LoadVariants(ez, compMeta, names).FirstOrDefault();
            Assert.NotNull(ezBase);
            Assert.False(string.IsNullOrWhiteSpace(ezBase!.FaceTexturePath));
        }

        // 3. _LayerTex sampler ranking
        var layerMat = new StaticMaterialInfo
        {
            Samplers = { ("_LayerTex01", "assets/characters/petbubbleteabear/skins/base/petbubbleteabear_base_classic_body_tx_cm.tex", 0) }
        };
        var (_, _, score) = layerMat.PickDiffuseTexture(names);
        Assert.True(score >= 90, $"Expected _LayerTex01 diffuse score >= 90, got {score}");

        // 4. Stale ServerBaseUrl / FallbackServerUrl auto-migration
        var tmpSettingsDir = Path.Combine(Path.GetTempPath(), $"rv-cfg-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tmpSettingsDir);
            File.WriteAllText(Path.Combine(tmpSettingsDir, "settings.json"),
                "{\"ServerBaseUrl\":\"http://127.0.0.1:4019\",\"FallbackServerUrl\":\"http://64.83.0.75:4015\"}");
            var migrated = new AppSettingsStore(tmpSettingsDir).Load();
            Assert.Equal(AppSettings.DefaultProductionServerUrl, migrated.ServerBaseUrl);
            Assert.Equal(AppSettings.DefaultProductionServerUrl, migrated.FallbackServerUrl);
        }
        finally
        {
            if (Directory.Exists(tmpSettingsDir)) Directory.Delete(tmpSettingsDir, true);
        }
    }

    [Fact]
    public void MetaStatsScaling_And_SessionPreloadCache_Lifecycle_Work()
    {
        // 1. Official LoL Lv.1 -> Lv.18 growth curve math
        double hp1 = MetaChampionStatsBase.ScaleStat(590.0, 96.0, 1);
        double hp18 = MetaChampionStatsBase.ScaleStat(590.0, 96.0, 18);
        Assert.Equal(590.0, hp1, 3);
        Assert.Equal(2222.0, hp18, 2);

        double as1 = MetaChampionStatsBase.ScaleAttackSpeed(0.668, 2.2, 1);
        double as18 = MetaChampionStatsBase.ScaleAttackSpeed(0.668, 2.2, 18);
        Assert.Equal(0.668, as1, 4);
        Assert.True(as18 > 0.90 && as18 < 0.96, $"Unexpected scaled AS@18: {as18}");

        // 2. SessionPreloadCache prepares clean dir, caches JSON/bytes across instances, and purges on exit
        var rootDir = Path.Combine(Path.GetTempPath(), $"rv-session-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            var settingsKeep = Path.Combine(rootDir, "settings.json");
            File.WriteAllText(settingsKeep, "{\"Theme\":\"Dark\"}");

            var settingsStore = new AppSettingsStore(rootDir);
            var cache = new SessionPreloadCache(settingsStore);
            Directory.CreateDirectory(cache.RootDirectory);
            var staleFile = Path.Combine(cache.RootDirectory, "stale.bin");
            File.WriteAllBytes(staleFile, new byte[] { 1, 2, 3 });

            cache.PrepareFreshSession();
            Assert.True(Directory.Exists(cache.RootDirectory));
            Assert.False(File.Exists(staleFile));

            var payload = new MetaTierListResponse
            {
                Region = "kr",
                Mode = "ranked",
                Patch = "16.23"
            };
            cache.StoreJson("meta:tl:kr:ranked", payload);
            Assert.True(cache.TryGetJson<MetaTierListResponse>("meta:tl:kr:ranked", out var memHit));
            Assert.Equal("16.23", memHit!.Patch);

            var imgUrl = "https://example.invalid/ahri.png";
            var imgBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
            cache.StoreBytes(imgUrl, imgBytes);
            Assert.True(cache.TryGetBytes(imgUrl, out var hitImg));
            Assert.Equal(imgBytes, hitImg);

            // Second instance simulates fast intra-session hit backed by disk cache
            var cache2 = new SessionPreloadCache(settingsStore);
            Assert.True(cache2.TryGetJson<MetaTierListResponse>("meta:tl:kr:ranked", out var diskHit));
            Assert.Equal("kr", diskHit!.Region);
            Assert.True(cache2.TryGetBytes(imgUrl, out var diskImg));
            Assert.Equal(imgBytes, diskImg);

            // Exit cleanup must delete session-cache completely while preserving settings.json
            cache.ClearOnExit();
            Assert.False(Directory.Exists(cache.RootDirectory));
            Assert.True(File.Exists(settingsKeep));
        }
        finally
        {
            if (Directory.Exists(rootDir)) Directory.Delete(rootDir, true);
        }
    }

    [Fact]
    public void VaultModuleRegistry_Preserves_DisplayOrder()
    {
        var registry = new VaultModuleRegistry();
        registry.Register(new StubModule("data-meta", "数据"));
        registry.Register(new StubModule("lol-extractor", "资源"));
        registry.Register(new StubModule("esports", "赛事"));
        registry.Register(new StubModule("media", "影片"));
        registry.Register(new StubModule("tools", "工具"));

        Assert.Equal(new[] { "数据", "资源", "赛事", "影片", "工具" }, registry.Modules.Select(m => m.Descriptor.DisplayName).ToArray());
    }

    [Fact]
    public void MatchEloAdvisor_And_SgpServerMapping_Work_Correctly()
    {
        var hn1 = SgpMatchClient.ResolveServer("HN1");
        var bgp2 = SgpMatchClient.ResolveServer("TENCENT_BGP2");
        Assert.Equal("艾欧尼亚", hn1.NameZh);
        Assert.Equal("峡谷之巅", bgp2.NameZh);

        double akariCarry = MatchEloAdvisor.ComputeAkariGameScore(12, 2, 10, true, 0.34, 0.25, 0.15, 8.6, 0.27, 0.78, 1.6);
        double akariWeak = MatchEloAdvisor.ComputeAkariGameScore(1, 9, 2, false, 0.10, 0.18, 0.02, 4.1, 0.14, 0.25, 0.4);
        Assert.InRange(akariCarry, 8.0, 17.0);
        Assert.InRange(akariWeak, 0.0, 4.0);
        Assert.True(akariCarry > akariWeak);

        var demo = MatchEloAdvisor.BuildDemoScoutingSession();
        Assert.Equal(5, demo.BlueTeam.Count);
        Assert.Equal(5, demo.RedTeam.Count);
        Assert.Contains(demo.RedTeam, p => p.Alerts.Any(a => a.Severity is "HighRisk" or "Premade"));
        Assert.All(demo.BlueTeam.Concat(demo.RedTeam), p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.MmrTierHint));
            Assert.True(p.AvgKp > 0);
            Assert.True(p.AvgDamageShare > 0);
            Assert.True(p.AvgCsPerMin > 0);
        });

        var prof = new MetaSummonerProfileResponse
        {
            RiotId = "Test#KR1",
            Ranks = demo.RedTeam[1].EloScore > 0
                ? [new MetaSummonerRankEntry { QueueType = "单双排位", Tier = "超凡大师", Division = "I", Lp = 200 }]
                : [],
            RecentMatches = demo.RedTeam[1].RecentMatches
        };
        MatchEloAdvisor.ApplyProfileSummary(prof);
        Assert.True(prof.EstimatedMmr >= 1800);
        Assert.False(string.IsNullOrWhiteSpace(prof.MmrGrade));
        Assert.False(string.IsNullOrWhiteSpace(prof.MmrTierHint));
        Assert.True(prof.AvgKp > 0);
        Assert.True(prof.AvgDmgShare > 0);

        // Verify Bot/Script detection & Match Win Probability prediction
        var botPlayer = MatchEloAdvisor.EvaluatePlayer("", "召唤师", "RED", 22, "Ashe", "艾希", "", [], [], "", isOfficialBotFlag: false, summonerLevel: 12, enforceIdentityBotCheck: true);
        Assert.True(botPlayer.IsBotSuspected);
        Assert.True(botPlayer.BotConfidence >= 55);
        Assert.Contains(botPlayer.Alerts, a => a.Severity == "Bot");

        Assert.InRange(demo.BlueWinProbability, 5.0, 95.0);
        Assert.Equal(100.0, Math.Round(demo.BlueWinProbability + demo.RedWinProbability, 1));
        Assert.True(demo.RedWinProbability > demo.BlueWinProbability);
        Assert.False(string.IsNullOrWhiteSpace(demo.PredictionDetail));
        Assert.True(demo.HasLiveTelemetry);
        Assert.True(demo.BlueLive.TotalSpentGold > 10000);
        Assert.All(demo.BlueTeam, p => Assert.True(p.Live.HasLiveData && p.Live.Items.Count > 0));

        // Verify live 2999 JSON parser & live winrate shift when Blue gains a huge item/objective lead
        const string sampleLiveJson = """
        {
          "gameData": { "gameMode": "KIWI", "gameTime": 960.0 },
          "allPlayers": [
            { "riotIdGameName": "艾欧剑圣", "riotIdTagLine": "2048", "summonerName": "艾欧剑圣", "team": "ORDER", "level": 15, "isDead": false, "respawnTimer": 0, "rawChampionName": "game_character_displayname_Aatrox", "scores": { "kills": 12, "deaths": 1, "assists": 6, "creepScore": 180, "wardScore": 20 }, "items": [ { "itemID": 6692, "displayName": "星蚀", "price": 2800, "count": 1, "slot": 0, "consumable": false }, { "itemID": 6610, "displayName": "焚天", "price": 3100, "count": 1, "slot": 1, "consumable": false }, { "itemID": 3071, "displayName": "黑切", "price": 3000, "count": 1, "slot": 2, "consumable": false } ], "playerAugment1": 212 },
            { "riotIdGameName": "孤影上路", "riotIdTagLine": "9001", "summonerName": "孤影上路", "team": "CHAOS", "level": 11, "isDead": true, "respawnTimer": 25.0, "rawChampionName": "game_character_displayname_Jax", "scores": { "kills": 1, "deaths": 7, "assists": 2, "creepScore": 95, "wardScore": 8 }, "items": [ { "itemID": 3078, "displayName": "三相", "price": 3333, "count": 1, "slot": 0, "consumable": false } ] }
          ],
          "events": { "Events": [ { "EventName": "TurretKilled", "TurretKilled": "Turret_T2_L_01_A", "KillerName": "艾欧剑圣" }, { "EventName": "DragonKill", "KillerName": "艾欧剑圣" } ] }
        }
        """;
        using var liveDoc = System.Text.Json.JsonDocument.Parse(sampleLiveJson);
        var augLookup = new Dictionary<int, (string, string, string, double)> { [212] = ("狂徒快跑", "棱彩", "", 56.2) };
        var parsedLive = MatchEloAdvisor.ParseLiveClientData(liveDoc.RootElement, "16.23.1", augLookup);
        Assert.Equal(960.0, parsedLive.GameTimeSeconds);
        Assert.Equal(1, parsedLive.BlueTeamState.TowersDestroyed);
        Assert.Equal(1, parsedLive.BlueTeamState.DragonsSlain);
        var updatedSnap = MatchEloAdvisor.FinalizeSnapshot("InProgress", "对局实时进行中", "海克斯大乱斗", "国服", true, demo.BlueTeam.ToList(), demo.RedTeam.ToList(), "mayhem", parsedLive);
        Assert.True(updatedSnap.BlueWinProbability > demo.BlueWinProbability + 15.0,
            $"Expected live swing in favor of Blue: base={demo.BlueWinProbability}, updated={updatedSnap.BlueWinProbability}");
        Assert.Contains(updatedSnap.BlueTeam[0].Live.Augments, a => a.AugmentId == 212 && a.NameZh == "狂徒快跑");
    }

    [Fact]
    public void S19NotePattern_And_AudioEngine_Behave_Correctly()
    {
        var guofeng = RuneterraVault.Modules.Tools.Services.S19NotePatternBuilder.BuildPattern("gf-top", "Guofeng", "pentatonic", 16);
        var kda = RuneterraVault.Modules.Tools.Services.S19NotePatternBuilder.BuildPattern("kda-top", "KDA", "pentatonic", 16);
        Assert.Contains(guofeng, n => n.Label is "宫" or "商" or "角" or "徵" or "羽");
        Assert.DoesNotContain(kda, n => n.Label is "宫" or "商" or "角" or "徵" or "羽");
        Assert.Contains(kda, n => n.Label is "C" or "D" or "E" or "G" or "A");

        using var engine = new RuneterraVault.Modules.Tools.Services.S19AudioMixerEngine();
        engine.EnsureInitialized();
        engine.Seek(12.5);
        engine.Play();
        double pStart = engine.CurrentPositionSeconds;
        System.Threading.Thread.Sleep(350);
        double pEnd = engine.CurrentPositionSeconds;
        Assert.InRange(pStart, 12.0, 82.0);
        Assert.True(pEnd > pStart + 0.10, $"Expected timeline to scroll during playback: start={pStart:F3}, end={pEnd:F3}");
        engine.Pause();
    }

    [Fact]
    public void LiveMayhemSync_ActivePlayer_And_ChibiDetection_Work_Cleanly()
    {
        var demo = MatchEloAdvisor.BuildDemoScoutingSession("16.23.1");
        var liveJson = """
        {
          "gameData": { "gameTime": 640.0, "gameMode": "KIWI" },
          "activePlayer": {
            "riotIdGameName": "艾欧剑圣",
            "riotIdTagLine": "2048",
            "riotId": "艾欧剑圣#2048",
            "augments": ["珠光护手"]
          },
          "allPlayers": [
            {
              "summonerName": "艾欧剑圣",
              "riotIdGameName": "艾欧剑圣",
              "riotIdTagLine": "2048",
              "team": "ORDER",
              "level": 11,
              "isDead": false,
              "respawnTimer": 0,
              "rawChampionName": "game_character_displayname_Aatrox",
              "scores": { "kills": 7, "deaths": 2, "assists": 9, "creepScore": 42, "wardScore": 0 },
              "items": [],
              "augments": [212]
            }
          ]
        }
        """;
        using var doc = System.Text.Json.JsonDocument.Parse(liveJson);
        var augLookup = new Dictionary<int, (string, string, string, double)>
        {
            [212] = ("狂徒快跑", "棱彩", "", 56.2),
            [318] = ("珠光护手", "棱彩", "", 55.4)
        };
        var parsed = MatchEloAdvisor.ParseLiveClientData(doc.RootElement, "16.23.1", augLookup);
        Assert.Equal("艾欧剑圣#2048", parsed.LocalPlayerRiotId);
        Assert.Equal("Aatrox", parsed.LocalChampionKey);

        var snap = MatchEloAdvisor.FinalizeSnapshot("InProgress", "对局进行中", "海克斯大乱斗", "国服", true, demo.BlueTeam.ToList(), demo.RedTeam.ToList(), "mayhem", parsed);
        var local = snap.BlueTeam.FirstOrDefault(p => p.IsLocalPlayer);
        Assert.NotNull(local);
        Assert.Equal("艾欧剑圣#2048", local!.RiotId);
        Assert.Contains(local.Live.Augments, a => a.AugmentId == 212 && a.IsPicked);
        Assert.Contains(local.Live.Augments, a => a.AugmentId == 318 && a.IsPicked);

        var chibi = new RuneterraVault.Modules.Tools.ViewModels.PetCardVm(new PetDescriptorDto { Id = "chibi-gwen", Alias = "petchibigwen", NameZh = "小小格温" });
        var standard = new RuneterraVault.Modules.Tools.ViewModels.PetCardVm(new PetDescriptorDto { Id = "yasuo", Alias = "yasuo", NameZh = "疾风剑豪", EnglishName = "Yasuo" });
        Assert.True(chibi.IsChibi);
        Assert.False(standard.IsChibi);
        Assert.Null(typeof(RuneterraVault.Modules.Tools.ViewModels.MatchScoutViewModel).GetProperty("ShowElevationButton"));
    }

    [Fact]
    public void NavigationRequests_And_Settings_Persist_Safely()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), $"rv-nav-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootDir);
        try
        {
            var store = new AppSettingsStore(rootDir);
            store.Save();

            var navMeta = new MetaNavigationRequest(SummonerRiotId: "Hide on bush#KR1", Region: "kr", GameMode: "lol", SubTabIndex: 3, ProPlayerQuery: "Faker");
            Assert.Equal("Faker", navMeta.ProPlayerQuery);
            Assert.Equal(3, navMeta.SubTabIndex);
        }
        finally
        {
            if (Directory.Exists(rootDir)) Directory.Delete(rootDir, true);
        }
    }

    private sealed class StubModule : IVaultModule
    {
        public StubModule(string id, string displayName) =>
            Descriptor = new VaultModuleDescriptor(id, displayName, id, "1.0.0", "Cat", "Desc", VaultModuleStatus.Active, "");

        public VaultModuleDescriptor Descriptor { get; }
        public object CreateView(VaultShellContext context) => new();
        public void OnActivated() { }
        public void Dispose() { }
    }
}
