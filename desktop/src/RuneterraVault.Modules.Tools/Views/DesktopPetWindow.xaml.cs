using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RuneterraVault.Modules.Tools.Services;
using Color = System.Drawing.Color;

namespace RuneterraVault.Modules.Tools.Views;

public partial class DesktopPetWindow : Window
{
    private enum PetMood { Idle, Walk, Emote }

    private static readonly string[] CuteEmoteHints =
    [
        "dance_loop,dance_in,dance",
        "dive_in,dive_out",
        "joke",
        "taunt,tuant",
        "recall,interact",
        "cast_cycle,cast_animation"
    ];

    private const string WalkHint = "run_haste,run_base,run";
    private const string IdleHint = "idle_base,idle";

    private readonly Random _rng = new();
    private readonly DispatcherTimer _wanderTimer;
    private readonly MenuItem _wanderMenuItem;

    private int _cuteIdx;
    private bool _viewerReady;
    private string? _pendingModelPath;
    private string? _pendingActionHint;
    private bool? _pendingIsChibi;
    private string? _loadedModel;
    private bool _autoWander = true;
    private bool _isDragging;
    private bool _isMenuOpen;
    private PetMood _mood = PetMood.Idle;
    private DateTime _stateUntilUtc = DateTime.UtcNow.AddSeconds(1.8);
    private DateTime _lastTickUtc = DateTime.UtcNow;
    private double _targetLeft;
    private double _targetTop;
    private double _walkSpeedPxPerSec = 96.0;

    public event Action<bool>? AutoWanderToggled;
    public event Action? SwitchPetRequested;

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
        Left = Math.Max(workArea.Left + 20, workArea.Right - Width - 48);
        Top = Math.Max(workArea.Top + 20, workArea.Bottom - Height - 36);
        _targetLeft = Left;
        _targetTop = Top;

        _wanderMenuItem = new MenuItem { Header = "桌面自由漫步", IsCheckable = true, IsChecked = _autoWander };
        _wanderMenuItem.Click += (_, _) =>
        {
            SetAutoWander(_wanderMenuItem.IsChecked);
            AutoWanderToggled?.Invoke(_autoWander);
        };

        var ctx = new ContextMenu();
        var actItem = new MenuItem { Header = "随机可爱动作" };
        actItem.Click += (_, _) => TriggerNextCuteAction();
        var switchItem = new MenuItem { Header = "切换小小英雄" };
        switchItem.Click += (_, _) => SwitchPetRequested?.Invoke();
        var closeItem = new MenuItem { Header = "收回桌面宠物" };
        closeItem.Click += (_, _) => Close();
        ctx.Items.Add(actItem);
        ctx.Items.Add(_wanderMenuItem);
        ctx.Items.Add(switchItem);
        ctx.Items.Add(new Separator());
        ctx.Items.Add(closeItem);
        ctx.Opened += (_, _) => _isMenuOpen = true;
        ctx.Closed += (_, _) => _isMenuOpen = false;
        ContextMenu = ctx;

        _wanderTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _wanderTimer.Tick += OnWanderTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += (_, _) => _wanderTimer.Stop();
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
        Height = clamped;
    }

    public void SetAutoWander(bool enabled)
    {
        _autoWander = enabled;
        _wanderMenuItem.IsChecked = enabled;
        if (!enabled && _mood == PetMood.Walk)
            EnterIdleState(3.0);
    }

    public async void LoadOrPlay(string modelPath, string actionHint, bool? isChibi = null)
    {
        _pendingModelPath = modelPath;
        _pendingActionHint = actionHint;
        _pendingIsChibi = isChibi;
        await EnsureViewerAsync();
        FlushPending();
    }

    public void PlayAction(string hint)
    {
        _pendingActionHint = hint;
        if (!_viewerReady || FloatingPetWebView.CoreWebView2 is null) return;
        _ = FloatingPetWebView.ExecuteScriptAsync(PetWebViewHelper.BuildPlayAnimationScript(hint));
    }

    public async Task<bool> CaptureAsync(string pngPath)
    {
        if (FloatingPetWebView.CoreWebView2 is null) return false;
        using var fs = System.IO.File.Create(pngPath);
        await FloatingPetWebView.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, fs);
        return true;
    }

    private void SetFacing(double yawRad)
    {
        if (!_viewerReady || FloatingPetWebView.CoreWebView2 is null) return;
        _ = FloatingPetWebView.ExecuteScriptAsync(PetWebViewHelper.BuildSetFacingScript(yawRad));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await EnsureViewerAsync();
        FlushPending();
        _lastTickUtc = DateTime.UtcNow;
        _stateUntilUtc = _lastTickUtc.AddSeconds(1.8);
        _wanderTimer.Start();
    }

    private void OnWanderTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        double dt = Math.Clamp((now - _lastTickUtc).TotalSeconds, 0.005, 0.08);
        _lastTickUtc = now;

        if (!_viewerReady || _isDragging || _isMenuOpen) return;
        if (!_autoWander) return;

        if (_mood == PetMood.Walk)
        {
            double dx = _targetLeft - Left;
            double dy = _targetTop - Top;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double step = _walkSpeedPxPerSec * dt;

            if (dist <= Math.Max(5.0, step))
            {
                Left = _targetLeft;
                Top = _targetTop;
                if (_rng.NextDouble() < 0.45)
                    TriggerNextCuteAction();
                else
                    EnterIdleState(1.8 + _rng.NextDouble() * 2.2);
                return;
            }

            double nx = dx / dist;
            double ny = dy / dist;
            var workArea = SystemParameters.WorkArea;
            Left = Math.Clamp(Left + nx * step, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - Width - 8));
            Top = Math.Clamp(Top + ny * step, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - Height - 8));

            if (now >= _stateUntilUtc)
                EnterIdleState(1.6 + _rng.NextDouble() * 1.8);
            return;
        }

        if (now >= _stateUntilUtc)
        {
            if (_mood == PetMood.Emote)
                StartWalkSegment();
            else if (_rng.NextDouble() < 0.72)
                StartWalkSegment();
            else
                TriggerNextCuteAction();
        }
    }

    private void EnterIdleState(double durationSec)
    {
        _mood = PetMood.Idle;
        _stateUntilUtc = DateTime.UtcNow.AddSeconds(durationSec);
        SetFacing(0);
        PlayAction(IdleHint);
    }

    private void StartWalkSegment()
    {
        var workArea = SystemParameters.WorkArea;
        double minX = workArea.Left + 16;
        double maxX = Math.Max(minX + 40, workArea.Right - Width - 16);
        double minY = workArea.Top + Math.Max(40, workArea.Height * 0.18);
        double maxY = Math.Max(minY + 40, workArea.Bottom - Height - 16);

        double bestX = Left;
        double bestY = Top;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            double angle = _rng.NextDouble() * Math.PI * 2;
            double stride = 160 + _rng.NextDouble() * 320;
            double candX = Math.Clamp(Left + Math.Cos(angle) * stride, minX, maxX);
            double candY = Math.Clamp(Top + Math.Sin(angle) * (stride * 0.55), minY, maxY);
            double dCandX = candX - Left;
            double dCandY = candY - Top;
            if (Math.Sqrt(dCandX * dCandX + dCandY * dCandY) >= 90 || attempt == 5)
            {
                bestX = candX;
                bestY = candY;
                break;
            }
        }

        _targetLeft = bestX;
        _targetTop = bestY;
        double dx = _targetLeft - Left;
        double dy = _targetTop - Top;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));

        // Keep 3/4 face visible toward screen while walking left, right, or slightly up/down
        double zBias = Math.Clamp(dy + 0.35 * dist, 0.25 * dist, dist);
        double yaw = Math.Atan2(dx, zBias);

        _walkSpeedPxPerSec = 82.0 + _rng.NextDouble() * 36.0;
        _mood = PetMood.Walk;
        _stateUntilUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(dist / _walkSpeedPxPerSec + 0.6, 1.8, 5.2));
        SetFacing(yaw);
        PlayAction(WalkHint);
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
                            _isDragging = true;
                            SetFacing(0);
                            var hwnd = new WindowInteropHelper(this).Handle;
                            ReleaseCapture();
                            SendMessage(hwnd, 0x00A1, (IntPtr)2, IntPtr.Zero);
                            _isDragging = false;
                            _lastTickUtc = DateTime.UtcNow;
                            EnterIdleState(1.6);
                        });
                    }
                    else if (type == "pet-poke")
                    {
                        Dispatcher.Invoke(TriggerNextCuteAction);
                    }
                    else if (type == "pet-contextmenu")
                    {
                        Dispatcher.Invoke(() =>
                        {
                            if (ContextMenu is not null)
                            {
                                ContextMenu.PlacementTarget = this;
                                ContextMenu.IsOpen = true;
                            }
                        });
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
                PetWebViewHelper.BuildLoadModelScript(_pendingModelPath, _pendingActionHint ?? IdleHint, _pendingIsChibi));
        }
        else if (!string.IsNullOrEmpty(_pendingActionHint))
        {
            PlayAction(_pendingActionHint);
        }
    }

    private void TriggerNextCuteAction()
    {
        var hint = CuteEmoteHints[_cuteIdx % CuteEmoteHints.Length];
        _cuteIdx++;
        _mood = PetMood.Emote;
        _stateUntilUtc = DateTime.UtcNow.AddSeconds(3.6);
        SetFacing(0);
        PlayAction(hint);
    }
}
