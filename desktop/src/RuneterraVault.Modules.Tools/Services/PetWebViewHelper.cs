using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RuneterraVault.Modules.Tools.Services;

internal static class PetWebViewHelper
{
    public static async Task InitializePetWebViewAsync(
        WebView2 control,
        string mode,
        Action<string, JsonElement> onMessage)
    {
        var userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RuneterraVault",
            "WebView2Pets");
        var env = await CoreWebView2Environment.CreateAsync(null, userData);
        await control.EnsureCoreWebView2Async(env);
        var core = control.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;

        var viewerDir = Path.Combine(AppContext.BaseDirectory, "Assets", "PetViewer");
        Directory.CreateDirectory(viewerDir);

        core.SetVirtualHostNameToFolderMapping("petviewer.local", viewerDir, CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += (_, args) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                var type = doc.RootElement.TryGetProperty("type", out var tp) ? tp.GetString() ?? "" : "";
                onMessage(type, doc.RootElement.Clone());
            }
            catch { }
        };

        control.Source = new Uri($"https://petviewer.local/pet.html?mode={Uri.EscapeDataString(mode)}");
    }

    public static bool IsChibiModel(string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath)) return false;
        var name = Path.GetFileName(modelPath);
        return name.Contains("chibi", StringComparison.OrdinalIgnoreCase);
    }

    public static string BuildLoadModelScript(string modelPath, string actionHint, bool? isChibiOverride = null)
    {
        if (!File.Exists(modelPath))
            return "console.error('pet model missing');";
        var b64 = Convert.ToBase64String(File.ReadAllBytes(modelPath));
        bool isChibi = isChibiOverride ?? IsChibiModel(modelPath);
        return $"window.loadPetModelFromBase64 && window.loadPetModelFromBase64({JsonSerializer.Serialize(b64)}, {JsonSerializer.Serialize(actionHint)}, {(isChibi ? "true" : "false")});";
    }

    public static string BuildPlayAnimationScript(string actionHint) =>
        $"window.playPetAnimation && window.playPetAnimation({JsonSerializer.Serialize(actionHint)});";

    public static string BuildSetFacingScript(double yawRad) =>
        $"window.setPetFacing && window.setPetFacing({yawRad.ToString("F4", CultureInfo.InvariantCulture)});";
}
