using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using NAudio.Lame;
using NAudio.Wave;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Core.LoL;

public enum AudioOutputFormat
{
    KeepWem,
    Wav,
    Mp3
}

public static class AudioTranscoder
{
    public const string VgmstreamReleaseUrl = "https://github.com/vgmstream/vgmstream/releases/download/r2168/vgmstream-win64.zip";

    public static string? FindVgmstream(AppSettingsStore settings)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", "vgmstream", "vgmstream-cli.exe"),
            Path.Combine(settings.ToolsDirectory, "vgmstream", "vgmstream-cli.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DawnResourceExtractionTool", "tools", "vgmstream", "vgmstream-cli.exe")
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        if (Directory.Exists(settings.ToolsDirectory))
        {
            var found = Directory.EnumerateFiles(settings.ToolsDirectory, "vgmstream-cli.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(found)) return found;
        }
        return null;
    }

    public static async Task<string> EnsureVgmstreamAsync(AppSettingsStore settings, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (FindVgmstream(settings) is { } existing) return existing;

        var targetDir = Path.Combine(settings.ToolsDirectory, "vgmstream");
        Directory.CreateDirectory(targetDir);
        var zipPath = Path.Combine(Path.GetTempPath(), $"vgmstream-{Guid.NewGuid():N}.zip");
        progress?.Report("正在下载 vgmstream 音频解码组件...");

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RuneterraVault", "1.0.0"));
            using var resp = await http.GetAsync(VgmstreamReleaseUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = File.Create(zipPath))
                await src.CopyToAsync(dst, ct).ConfigureAwait(false);

            progress?.Report("正在解压 vgmstream...");
            ZipFile.ExtractToDirectory(zipPath, targetDir, overwriteFiles: true);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
        }

        return FindVgmstream(settings) ?? throw new FileNotFoundException("未找到 vgmstream-cli.exe");
    }

    public static void DecodeWemToWav(string vgmstreamExe, byte[] wemBytes, string wavOutputPath, CancellationToken ct = default) =>
        DecodeAudioToWav(vgmstreamExe, wemBytes, ".wem", wavOutputPath, ct);

    public static void DecodeAudioToWav(string vgmstreamExe, byte[] audioBytes, string extension, string wavOutputPath, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(wavOutputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var ext = string.IsNullOrWhiteSpace(extension) ? ".wem" : (extension.StartsWith('.') ? extension : "." + extension);
        var tempAudio = Path.Combine(Path.GetTempPath(), $"rv-{Guid.NewGuid():N}{ext}");
        File.WriteAllBytes(tempAudio, audioBytes);
        try
        {
            DecodeWemFileToWav(vgmstreamExe, tempAudio, wavOutputPath, ct);
        }
        finally
        {
            try { if (File.Exists(tempAudio)) File.Delete(tempAudio); } catch { }
        }
    }

    public static void DecodeWemFileToWav(string vgmstreamExe, string wemPath, string wavOutputPath, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(wavOutputPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var psi = new ProcessStartInfo(vgmstreamExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(wavOutputPath);
        psi.ArgumentList.Add(wemPath);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("启动 vgmstream-cli 失败");
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0 || !File.Exists(wavOutputPath))
            throw new InvalidOperationException($"vgmstream 解码失败 ({proc.ExitCode}): {stderr.Trim()}");
    }

    public static void ConvertWavToMp3(string wavPath, string mp3Path, int bitRateKbps = 192)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(mp3Path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var reader = new WaveFileReader(wavPath);
        using var writer = new LameMP3FileWriter(mp3Path, reader.WaveFormat, bitRateKbps);
        reader.CopyTo(writer);
    }

    public static string ExportAudioStream(
        string? vgmstreamExe,
        byte[] rawStreamBytes,
        string destinationWithoutExt,
        AudioOutputFormat format,
        CancellationToken ct = default)
    {
        if (format == AudioOutputFormat.KeepWem || string.IsNullOrEmpty(vgmstreamExe))
        {
            var wemOut = destinationWithoutExt + ".wem";
            var dir = Path.GetDirectoryName(wemOut);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(wemOut, rawStreamBytes);
            return wemOut;
        }

        if (format == AudioOutputFormat.Wav)
        {
            var wavOut = destinationWithoutExt + ".wav";
            DecodeWemToWav(vgmstreamExe, rawStreamBytes, wavOut, ct);
            return wavOut;
        }

        // MP3: decode to temp wav then encode mp3
        var tempWav = Path.Combine(Path.GetTempPath(), $"rv-{Guid.NewGuid():N}.wav");
        try
        {
            DecodeWemToWav(vgmstreamExe, rawStreamBytes, tempWav, ct);
            var mp3Out = destinationWithoutExt + ".mp3";
            ConvertWavToMp3(tempWav, mp3Out);
            return mp3Out;
        }
        finally
        {
            try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
        }
    }
}
