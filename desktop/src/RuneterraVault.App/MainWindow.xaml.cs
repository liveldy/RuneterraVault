using System.Windows;
using RuneterraVault.App.ViewModels;

namespace RuneterraVault.App;

public partial class MainWindow : Window
{
    public MainWindow() : this(new ShellViewModel())
    {
    }

    public MainWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = ViewModel;
        Loaded += async (_, _) =>
        {
            await ViewModel.InitializeAsync();
            var verifyDir = Environment.GetEnvironmentVariable("RUNETERRAVAULT_VERIFY_UI");
            if (!string.IsNullOrWhiteSpace(verifyDir))
                await Services.UiVerifyRunner.RunAsync(this, verifyDir);
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    public ShellViewModel ViewModel { get; }
}
