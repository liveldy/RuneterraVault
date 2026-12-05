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
        void LogBoot(string m)
        {
            if (string.IsNullOrWhiteSpace(verifyDir)) return;
            try { Directory.CreateDirectory(verifyDir); File.AppendAllText(Path.Combine(verifyDir, "boot_trace.log"), $"[{DateTime.Now:HH:mm:ss.fff}] {m}\n"); } catch { }
        }
        LogBoot("OnStartup begin");

        DispatcherUnhandledException += (_, args) =>
        {
            if (IsBenignCancellation(args.Exception))
            {
                args.Handled = true;
                return;
            }
            if (!string.IsNullOrWhiteSpace(verifyDir))
            {
                try { Directory.CreateDirectory(verifyDir); File.AppendAllText(Path.Combine(verifyDir, "verify_error.log"), args.Exception + "\n"); } catch { }
            }
            else
            {
                MessageBox.Show($"符文藏馆遇到未处理异常:\n{args.Exception.Message}", "符文藏馆", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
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
            LogBoot("Splash shown, calling PreloadAllAsync");

            await _shellVm.PreloadAllAsync((status, pct, _) =>
            {
                LogBoot($"Preload {pct:P0}: {status}");
                splash.UpdateProgress(status, pct);
            }, CancellationToken.None);
            LogBoot("PreloadAllAsync finished");

            // Allow the 100% progress animation and visual transition to complete cleanly (~1s as requested)
            await Task.Delay(1050);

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
            if (!string.IsNullOrWhiteSpace(verifyDir))
            {
                try { Directory.CreateDirectory(verifyDir); File.AppendAllText(Path.Combine(verifyDir, "verify_error.log"), ex + "\n"); } catch { }
            }
            else
            {
                MessageBox.Show($"启动初始化失败:\n{ex.Message}", "符文藏馆", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            _shellVm?.Dispose();
            Shutdown(1);
        }
        finally
        {
            splash?.StopAndClose();
        }
    }

    private static bool IsBenignCancellation(Exception ex)
    {
        if (ex is OperationCanceledException) return true;
        if (ex is AggregateException agg)
            return agg.Flatten().InnerExceptions.All(e => e is OperationCanceledException);
        return ex.InnerException is not null && IsBenignCancellation(ex.InnerException);
    }
}
