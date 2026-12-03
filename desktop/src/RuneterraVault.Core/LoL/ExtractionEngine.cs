namespace RuneterraVault.Core.LoL;

public sealed record ExtractionJobOptions(
    string OutputDirectory,
    bool ConvertTexturesToPng = true,
    AudioOutputFormat AudioFormat = AudioOutputFormat.Mp3,
    bool ConvertBinToRitobin = false,
    bool ExportModelAsGlb = false,
    bool OverwriteExisting = true);

public sealed record ExtractionJobResult(
    int ProcessedEntries,
    int WrittenFiles,
    int SkippedEntries,
    int FailedEntries,
    IReadOnlyList<string> Errors);

public static class ExtractionEngine
{
    public static ExtractionJobResult ExtractWadEntries(
        ReadOnlyWadArchive archive,
        IEnumerable<WadEntryItem> entries,
        NameTable names,
        ExtractionJobOptions options,
        IProgress<(int Done, int Total, string Current)>? progress = null,
        CancellationToken ct = default)
    {
        var list = entries.ToList();
        int done = 0, written = 0, skipped = 0, failed = 0;
        var errors = new List<string>();

        foreach (var entry in list)
        {
            ct.ThrowIfCancellationRequested();
            done++;
            var relPath = !string.IsNullOrEmpty(entry.Path)
                ? entry.Path
                : $"__unhashed/{PathHashing.ToHex(entry.Hash)}.{(entry.Extension.Length > 0 ? entry.Extension : "bin")}";

            progress?.Report((done, list.Count, relPath));

            try
            {
                var dest = WadScanner.SafeCombineUnderRoot(options.OutputDirectory, relPath);
                var ext = entry.Extension;
                if (string.IsNullOrEmpty(ext) && entry.Path is not null)
                    ext = Path.GetExtension(entry.Path).TrimStart('.').ToLowerInvariant();

                if (options.ConvertTexturesToPng && ext is "tex" or "dds" or "tga")
                {
                    var pngOut = Path.ChangeExtension(dest, ".png");
                    if (!options.OverwriteExisting && File.Exists(pngOut)) { skipped++; continue; }
                    var raw = archive.ReadBytes(entry.Hash);
                    var img = TextureService.Decode(raw, ext);
                    PngWriter.WriteRgbaToFile(img.Width, img.Height, img.Rgba, pngOut);
                    written++;
                    continue;
                }

                if (options.ConvertBinToRitobin && ext == "bin")
                {
                    var txtOut = Path.ChangeExtension(dest, ".py");
                    if (!options.OverwriteExisting && File.Exists(txtOut)) { skipped++; continue; }
                    var raw = archive.ReadBytes(entry.Hash);
                    var doc = PropertyBinDocument.Parse(raw);
                    EnsureDir(txtOut);
                    File.WriteAllText(txtOut, doc.ToRitobinText(names));
                    written++;
                    continue;
                }

                if (options.ExportModelAsGlb && ext is "skn" or "scb" or "sco")
                {
                    var glbOut = Path.ChangeExtension(dest, ".glb");
                    if (!options.OverwriteExisting && File.Exists(glbOut)) { skipped++; continue; }
                    var raw = archive.ReadBytes(entry.Hash);
                    var model = ModelService.Decode(raw, ext);
                    ModelService.ExportGlb(model, glbOut);
                    written++;
                    continue;
                }

                if (!options.OverwriteExisting && File.Exists(dest)) { skipped++; continue; }
                var rawBytes = archive.ReadBytes(entry.Hash);
                EnsureDir(dest);
                File.WriteAllBytes(dest, rawBytes);
                written++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                if (errors.Count < 50)
                    errors.Add($"{relPath}: {ex.Message}");
            }
        }

        return new ExtractionJobResult(done, written, skipped, failed, errors);
    }

    private static void EnsureDir(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}
