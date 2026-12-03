using RuneterraVault.Core.LoL;
using RuneterraVault.Core.Services;
using Xunit;
using Xunit.Abstractions;

namespace RuneterraVault.Tests;

public class CoreIntegrationTests
{
    private readonly ITestOutputHelper _out;
    private const string TestDataRoot = @"C:\Users\Nelson\.gemini\antigravity\brain\5d0ee50b-e13c-461d-874a-4cd323fb8c3a\scratch\lol-testdata\Game\DATA";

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
}
