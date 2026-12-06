using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using RuneterraVault.Modules.Tools.Services;
using Color = System.Drawing.Color;

namespace RuneterraVault.Modules.Tools.Views;

public partial class DesktopPetWindow : Window
{
    private static readonly string[] CuteHints =
    [
        "dance_loop,dance_in,dance",
        "taunt,tuant",
        "joke",
        "cast_cycle,cast_animation",
        "recall,interact",
        "run_haste,run_base",
        "idle_base,idle"
    ];

    private int _cuteIdx;
    private bool _viewerReady;
    private string? _pendingModelPath;
    private string? _pendingActionHint;
    private string? _loadedModel;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref Margins pMarInset);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public DesktopPetWindow()
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(20, workArea.Right - Width - 36);
        Top = Math.Max(20, workArea.Bottom - Height - 32);
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
                target.BackgroundColor = Colors.Transparent;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch { }
    }

    public void UpdateSize(int sizePx)
    {
        int clamped = Math.Clamp(sizePx, 180, 420);
        Width = clamped;
        Height = clamped + 30;
    }

    public async void LoadOrPlay(string modelPath, string actionHint)
    {
        _pendingModelPath = modelPath;
        _pendingActionHint = actionHint;
        await EnsureViewerAsync();
        FlushPending();
    }

    public void PlayAction(string hint)
    {
        _pendingActionHint = hint;
        if (!_viewerReady || FloatingPetWebView.CoreWebView2 is null) return;
        _ = FloatingPetWebView.ExecuteScriptAsync(PetWebViewHelper.BuildPlayAnimationScript(hint));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await EnsureViewerAsync();
        FlushPending();
    }

    private async Task EnsureViewerAsync()
    {
        if (FloatingPetWebView.CoreWebView2 is not null) return;
        try
        {
            FloatingPetWebView.DefaultBackgroundColor = Color.Transparent;
            await PetWebViewHelper.InitializePetWebViewAsync(
                FloatingPetWebView,
                "floating",
                (type, _) =>
                {
                    if (type == "viewer-ready")
                    {
                        Dispatcher.Invoke(() =>
                        {
                            _viewerReady = true;
                            FlushPending();
                        });
                    }
                    else if (type == "drag-start")
                    {
                        Dispatcher.Invoke(() =>
                        {
                            var hwnd = new WindowInteropHelper(this).Handle;
                            ReleaseCapture();
                            SendMessage(hwnd, 0x00A1, (IntPtr)2, IntPtr.Zero);
                        });
                    }
                    else if (type == "pet-poke")
                    {
                        Dispatcher.Invoke(TriggerNextCuteAction);
                    }
                });
        }
        catch { }
    }

    private void FlushPending()
    {
        if (!_viewerReady || FloatingPetWebView.CoreWebView2 is null) return;
        if (!string.IsNullOrEmpty(_pendingModelPath) && !string.Equals(_loadedModel, _pendingModelPath, StringComparison.OrdinalIgnoreCase))
        {
            _loadedModel = _pendingModelPath;
            _ = FloatingPetWebView.ExecuteScriptAsync(
                PetWebViewHelper.BuildLoadModelScript(_pendingModelPath, _pendingActionHint ?? "idle_base,idle"));
        }
        else if (!string.IsNullOrEmpty(_pendingActionHint))
        {
            PlayAction(_pendingActionHint);
        }
    }

    private void TriggerNextCuteAction()
    {
        var hint = CuteHints[_cuteIdx % CuteHints.Length];
        _cuteIdx++;
        PlayAction(hint);
    }

    private void DragBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void NextAction_Click(object sender, RoutedEventArgs e) => TriggerNextCuteAction();

    private void ClosePet_Click(object sender, RoutedEventArgs e) => Close();
}
