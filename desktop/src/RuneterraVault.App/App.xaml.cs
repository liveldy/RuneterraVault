using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RuneterraVault.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("RUNETERRAVAULT_SW_RENDER"), "1", StringComparison.Ordinal))
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }
        for (int i = 0; i < e.Args.Length - 1; i++)
        {
            if (string.Equals(e.Args[i], "--game-data", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("RUNETERRAVAULT_GAME_DATA", e.Args[i + 1]);
            }
            else if (string.Equals(e.Args[i], "--verify-ui", StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("RUNETERRAVAULT_VERIFY_UI", e.Args[i + 1]);
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            }
        }
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"RuneterraVault 遇到未处理异常:\n{args.Exception.Message}", "RuneterraVault", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}
