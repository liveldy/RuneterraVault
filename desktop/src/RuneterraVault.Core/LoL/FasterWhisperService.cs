using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RuneterraVault.Core.Services;

namespace RuneterraVault.Core.LoL;

public sealed class TranscriptSegment
{
    [JsonPropertyName("start")] public double Start { get; set; }
    [JsonPropertyName("end")] public double End { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class WhisperResult
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("language")] public string Language { get; set; } = "";
    [JsonPropertyName("language_probability")] public double LanguageProbability { get; set; }
    [JsonPropertyName("duration")] public double Duration { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("segments")] public List<TranscriptSegment> Segments { get; set; } = new();
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("device")] public string? Device { get; set; }
    [JsonPropertyName("compute_type")] public string? ComputeType { get; set; }
}

/// <summary>
/// Manages a persistent SYSTRAN/faster-whisper Python worker process for high-speed
/// CUDA / CPU int8 game voice transcription.
/// </summary>
public sealed class FasterWhisperService : IAsyncDisposable
{
    private readonly AppSettingsStore _settings;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _proc;
    private StreamWriter? _stdin;
    private StreamReader? _stdout;
    private string? _loadedModel;
    private string? _loadedDevice;

    public FasterWhisperService(AppSettingsStore settings)
    {
        _settings = settings;
    }

    public static string? FindWorkerScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            var direct = Path.Combine(dir.FullName, "tools", "whisper_worker.py");
            if (File.Exists(direct)) return direct;
            var underDesktop = Path.Combine(dir.FullName, "desktop", "tools", "whisper_worker.py");
            if (File.Exists(underDesktop)) return underDesktop;
        }
        return null;
    }

    public static string? FindPython(AppSettingsStore settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.Current.PythonExecutable) && File.Exists(settings.Current.PythonExecutable))
            return settings.Current.PythonExecutable;

        foreach (var candidate in new[]
        {
            @"D:\python\python.exe",
            @"C:\Python311\python.exe",
            @"C:\Python312\python.exe"
        })
        {
            if (File.Exists(candidate)) return candidate;
        }

        // Check PATH
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var seg in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(seg.Trim(), OperatingSystem.IsWindows() ? "python.exe" : "python3");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public async Task<(bool Available, string Detail)> ProbeAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            var res = await SendCommandAsync(new { cmd = "ping", id = "ping" }, ct).ConfigureAwait(false);
            return (res.Ok, res.Ok ? $"faster-whisper 就绪 ({res.Device}/{res.ComputeType})" : (res.Error ?? "未知错误"));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<WhisperResult> TranscribeAsync(
        string wavFilePath,
        string language = "zh",
        string? model = null,
        string? device = null,
        string? initialPrompt = null,
        CancellationToken ct = default)
    {
        var modelName = string.IsNullOrWhiteSpace(model) ? _settings.Current.WhisperModel : model;
        var dev = string.IsNullOrWhiteSpace(device) ? _settings.Current.WhisperDevice : device;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);

            if (!string.Equals(_loadedModel, modelName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_loadedDevice, dev, StringComparison.OrdinalIgnoreCase))
            {
                var initRes = await SendCommandAsync(new
                {
                    cmd = "init",
                    id = Guid.NewGuid().ToString("N"),
                    model = modelName,
                    device = dev,
                    compute_type = "auto"
                }, ct).ConfigureAwait(false);

                if (!initRes.Ok)
                    throw new InvalidOperationException($"初始化 faster-whisper 模型失败: {initRes.Error}");
                _loadedModel = modelName;
                _loadedDevice = dev;
            }

            var reqId = Guid.NewGuid().ToString("N");
            var res = await SendCommandAsync(new
            {
                cmd = "transcribe",
                id = reqId,
                audio_path = wavFilePath,
                language = string.IsNullOrWhiteSpace(language) ? "auto" : language,
                initial_prompt = initialPrompt,
                vad_filter = true,
                beam_size = 5
            }, ct).ConfigureAwait(false);

            if (!res.Ok)
                throw new InvalidOperationException($"faster-whisper 转文字失败: {res.Error}");
            return res;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureStartedAsync(CancellationToken ct)
    {
        if (_proc is { HasExited: false } && _stdin is not null && _stdout is not null)
            return;

        var python = FindPython(_settings) ?? throw new InvalidOperationException("未找到可用的 Python 解释器");
        var worker = FindWorkerScript() ?? throw new FileNotFoundException("未找到 tools/whisper_worker.py");

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var psi = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8NoBom,
            StandardOutputEncoding = utf8NoBom
        };
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HF_ENDPOINT")))
            psi.Environment["HF_ENDPOINT"] = "https://hf-mirror.com";
        psi.Environment["HF_HUB_DISABLE_XET"] = "1";
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(worker);

        _proc = Process.Start(psi) ?? throw new InvalidOperationException("启动 faster-whisper 工作进程失败");
        _stdin = _proc.StandardInput;
        _stdout = _proc.StandardOutput;

        var readyLine = await _stdout.ReadLineAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"faster-whisper 工作进程意外退出: {_proc.StandardError.ReadToEnd()}");

        using var doc = JsonDocument.Parse(readyLine);
        if (!doc.RootElement.TryGetProperty("ready", out var r) || !r.GetBoolean())
        {
            var err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : readyLine;
            throw new InvalidOperationException(err ?? "faster-whisper 未就绪");
        }
    }

    private async Task<WhisperResult> SendCommandAsync(object payload, CancellationToken ct)
    {
        if (_stdin is null || _stdout is null)
            throw new InvalidOperationException("Whisper 工作进程未运行");

        var json = JsonSerializer.Serialize(payload);
        await _stdin.WriteLineAsync(json.AsMemory(), ct).ConfigureAwait(false);
        await _stdin.FlushAsync(ct).ConfigureAwait(false);

        var line = await _stdout.ReadLineAsync(ct).ConfigureAwait(false)
            ?? throw new EndOfStreamException("faster-whisper 工作进程返回空响应");
        return JsonSerializer.Deserialize<WhisperResult>(line)
            ?? throw new InvalidDataException("无法解析 faster-whisper 返回 JSON");
    }

    public static string FormatSrt(IEnumerable<TranscriptSegment> segments, string fallbackText = "", double fallbackDuration = 3.0)
    {
        var list = segments.ToList();
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(fallbackText))
            list.Add(new TranscriptSegment { Start = 0, End = Math.Max(1.0, fallbackDuration), Text = fallbackText });

        var sb = new StringBuilder();
        for (int i = 0; i < list.Count; i++)
        {
            sb.AppendLine((i + 1).ToString());
            sb.AppendLine($"{FormatSrtTime(list[i].Start)} --> {FormatSrtTime(list[i].End)}");
            sb.AppendLine(list[i].Text);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string FormatSrtTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_proc is not null)
        {
            try
            {
                if (!_proc.HasExited && _stdin is not null)
                {
                    await _stdin.WriteLineAsync("{\"cmd\":\"quit\"}").ConfigureAwait(false);
                    await _stdin.FlushAsync().ConfigureAwait(false);
                    _proc.WaitForExit(1500);
                }
                if (!_proc.HasExited) _proc.Kill(true);
            }
            catch { }
            _proc.Dispose();
            _proc = null;
        }
        _gate.Dispose();
    }
}
