using System.Windows;
using RuneterraVault.App.ViewModels;

namespace RuneterraVault.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow(ShellViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
