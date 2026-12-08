using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using RuneterraVault.Modules.Tools.Services;
using RuneterraVault.Modules.Tools.ViewModels;

namespace RuneterraVault.Modules.Tools.Views;

public partial class ToolsView : UserControl
{
    private ToolsViewModel? _vm;
    private bool _previewReady;
    private string? _pendingModelPath;
    private string? _pendingActionHint;
    private DesktopPetWindow? _floatingPetWin;

    public ToolsView()
    {
        InitializeComponent();
        RollCanvas.SeekRequested += sec =>
        {
            if (DataContext is ToolsViewModel vm)
                vm.Mixer.SeekSeconds(sec);
        };
        RollCanvas.ScrubStateChanged += scrubbing =>
        {
            if (DataContext is ToolsViewModel vm)
                vm.Mixer.IsScrubbing = scrubbing;
        };
        DataContextChanged += OnDataContextChanged;
        Unloaded += OnUnloaded;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Pet.LoadModelRequested -= OnPetLoadRequested;
            _vm.Pet.PlayAnimationRequested -= OnPetPlayRequested;
            _vm.Pet.ToggleFloatingPetRequested -= OnToggleFloatingPet;
        }
        _vm = e.NewValue as ToolsViewModel;
        if (_vm is not null)
        {
            _vm.Pet.LoadModelRequested += OnPetLoadRequested;
            _vm.Pet.PlayAnimationRequested += OnPetPlayRequested;
            _vm.Pet.ToggleFloatingPetRequested += OnToggleFloatingPet;
            _vm.Pet.AutoWanderChanged += OnPetAutoWanderChanged;
        }
    }

    private void OnPetAutoWanderChanged(bool enabled)
    {
        Dispatcher.Invoke(() => _floatingPetWin?.SetAutoWander(enabled));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _vm?.Quotes.StopAudio();
    }

    private async void OnPetLoadRequested(string modelPath, string hint)
    {
        _pendingModelPath = modelPath;
        _pendingActionHint = hint;
        await EnsurePreviewViewerAsync();
        FlushPreviewPending();
    }

    private void OnPetPlayRequested(string hint)
    {
        _pendingActionHint = hint;
        if (!_previewReady || PetPreviewWebView.CoreWebView2 is null) return;
        _ = PetPreviewWebView.ExecuteScriptAsync(PetWebViewHelper.BuildPlayAnimationScript(hint));
    }

    private void OnToggleFloatingPet(bool show, int sizePx, string modelPath, string hint)
    {
        Dispatcher.Invoke(() =>
        {
            if (!show)
            {
                if (_floatingPetWin is not null)
                {
                    _floatingPetWin.Close();
                    _floatingPetWin = null;
                }
                return;
            }
            if (_floatingPetWin is null)
            {
                _floatingPetWin = new DesktopPetWindow();
                _floatingPetWin.SetAutoWander(_vm?.Pet.AutoWander ?? true);
                _floatingPetWin.AutoWanderToggled += enabled =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (_vm is not null && _vm.Pet.AutoWander != enabled)
                            _vm.Pet.AutoWander = enabled;
                    });
                };
                _floatingPetWin.SwitchPetRequested += () =>
                {
                    Dispatcher.Invoke(() => _vm?.Pet.CycleNextPet());
                };
                _floatingPetWin.Closed += (_, _) =>
                {
                    _floatingPetWin = null;
                    _vm?.Pet.NotifyFloatingClosedByUser();
                };
                _floatingPetWin.Show();
            }
            _floatingPetWin.UpdateSize(sizePx);
            _floatingPetWin.LoadOrPlay(modelPath, hint, _vm?.Pet.SelectedPet?.IsChibi);
        });
    }

    private async Task EnsurePreviewViewerAsync()
    {
        if (PetPreviewWebView.CoreWebView2 is not null) return;
        try
        {
            await PetWebViewHelper.InitializePetWebViewAsync(
                PetPreviewWebView,
                "preview",
                (type, root) =>
                {
                    if (type == "viewer-ready")
                    {
                        Dispatcher.Invoke(() =>
                        {
                            _previewReady = true;
                            FlushPreviewPending();
                        });
                    }
                    else if (type == "clips-ready" && root.TryGetProperty("clips", out var clipsEl))
                    {
                        var names = new List<string>();
                        foreach (var el in clipsEl.EnumerateArray())
                        {
                            if (el.GetString() is string s && !string.IsNullOrWhiteSpace(s))
                                names.Add(s);
                        }
                        _vm?.Pet.UpdateDiscoveredClips(names);
                    }
                });
        }
        catch { }
    }

    private void FlushPreviewPending()
    {
        if (!_previewReady || PetPreviewWebView.CoreWebView2 is null || string.IsNullOrEmpty(_pendingModelPath))
            return;
        _ = PetPreviewWebView.ExecuteScriptAsync(
            PetWebViewHelper.BuildLoadModelScript(_pendingModelPath, _pendingActionHint ?? "idle_base,idle", _vm?.Pet.SelectedPet?.IsChibi));
    }

    public async Task<bool> CapturePetPreviewAsync(string pngPath)
    {
        if (PetPreviewWebView.CoreWebView2 is null) return false;
        using var fs = File.Create(pngPath);
        await PetPreviewWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        return true;
    }

    public async Task<bool> CaptureFloatingPetAsync(string pngPath)
    {
        if (_floatingPetWin is null) return false;
        return await _floatingPetWin.CaptureAsync(pngPath);
    }
}
