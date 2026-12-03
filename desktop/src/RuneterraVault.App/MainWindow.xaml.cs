using System.Windows;
using RuneterraVault.App.ViewModels;

namespace RuneterraVault.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new ShellViewModel();
        DataContext = ViewModel;
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
        Closed += (_, _) => ViewModel.Dispose();
    }

    public ShellViewModel ViewModel { get; }
}
