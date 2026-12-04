using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using RuneterraVault.App.Services;
using RuneterraVault.App.ViewModels;
using RuneterraVault.App.Views;

namespace RuneterraVault.App;

public partial class App : Application
{
    private ShellViewModel? _shellVm;

    protected override async void OnStartup(StartupEventArgs e)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("RUNETERRAVAULT_SW_RENDER"), "1", StringComparison.Ordinal))
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }
        string? verifyDir = null;
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (string.Equals(e.Args[i], "--game-data", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("RUNETERRAVAULT_GAME_DATA", e.Args[i + 1]);
            }
            else if (string.Equals(e.Args[i], "--verify-ui", StringComparison.OrdinalIgnoreCase))
            {
                verifyDir = e.Args[i + 1];
                Environment.SetEnvironmentVariable("RUNETERRAVAULT_VERIFY_UI", verifyDir);
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }
        }
        verifyDir ??= Environment.GetEnvironmentVariable("RUNETERRAVAULT_VERIFY_UI");

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"符文藏馆遇到未处理异常:\n{args.Exception.Message}", "符文藏馆", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        Exit += (_, _) => _shellVm?.Dispose();

        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _shellVm = new ShellViewModel();

        SplashWindow? splash = null;
        try
        {
            splash = new SplashWindow();
            splash.Show();

            var splashShownAt = Environment.TickCount64;
            await _shellVm.PreloadAllAsync((status, pct, readyKey) =>
            {
                splash.UpdateProgress(status, pct);
                if (!string.IsNullOrWhiteSpace(readyKey))
                    splash.MarkModuleReady(readyKey);
            }, CancellationToken.None);

            // Ensure minimum visual presentation time so splash video/progress renders smoothly
            var elapsed = Environment.TickCount64 - splashShownAt;
            var minDelay = string.IsNullOrWhiteSpace(verifyDir) ? 900 : 1200;
            if (elapsed < minDelay)
                await Task.Delay((int)(minDelay - elapsed));

            if (!string.IsNullOrWhiteSpace(verifyDir))
            {
                Directory.CreateDirectory(verifyDir);
                UiVerifyRunner.CaptureWindow(splash, Path.Combine(verifyDir, "00_splash_preload.png"));
            }

            var mainWindow = new MainWindow(_shellVm);
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"启动初始化失败:\n{ex.Message}", "符文藏馆", MessageBoxButton.OK, MessageBoxImage.Error);
            _shellVm?.Dispose();
            Shutdown(1);
        }
        finally
        {
            splash?.StopAndClose();
        }
    }
}
