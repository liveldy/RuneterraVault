using System.IO.Hashing;
using System.Text;
using LeagueToolkit.IO.PropertyBin;
using LeagueToolkit.IO.WadFile;
using Xunit;
using Xunit.Abstractions;

namespace RuneterraVault.Tests;

public class AhriProbeTests
{
    private readonly ITestOutputHelper _out;
    private const string TestDataFinal = @"C:\Users\Nelson\.gemini\antigravity\brain\5d0ee50b-e13c-461d-874a-4cd323fb8c3a\scratch\lol-testdata\Game\DATA\FINAL";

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
        var doc = RuneterraVault.Core.LoL.PropertyBinDocument.Parse(raw);
        var meta = doc.ExtractSkinMetadata();
        _out.WriteLine($"Skin0 BankUnits: {meta.BankUnits.Count}");
        foreach (var u in meta.BankUnits)
        {
            _out.WriteLine($"  Cat={u.Category} VO={u.VoiceOver} Events={u.Events.Count} Paths={string.Join(" | ", u.BankPaths)}");
        }
        var names = new RuneterraVault.Core.LoL.HashTableService(new RuneterraVault.Core.Services.AppSettingsStore(), new RuneterraVault.Core.Services.VaultApiClient(new RuneterraVault.Core.Services.AppSettingsStore())).LoadBestAvailable();
        using var zhWad = RuneterraVault.Core.LoL.ReadOnlyWadArchive.Open(Path.Combine(TestDataFinal, "Champions", "Ahri.zh_CN.wad.client"));
        _out.WriteLine($"Ahri.zh_CN.wad.client entries: {zhWad.EntryCount}");
        foreach (var e in zhWad.ReadEntries(names).Take(20))
            _out.WriteLine($"  zh entry: {e.Path ?? RuneterraVault.Core.LoL.PathHashing.ToHex(e.Hash)} ({e.UncompressedSize} B)");
    }
}
