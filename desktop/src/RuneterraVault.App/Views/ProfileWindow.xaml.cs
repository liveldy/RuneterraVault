using System.Windows;
using RuneterraVault.App.ViewModels;

namespace RuneterraVault.App.Views;

public partial class ProfileWindow : Window
{
    private readonly ShellViewModel _vm;

    public ProfileWindow(ShellViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private async void SyncNotes_Click(object sender, RoutedEventArgs e)
    {
        await _vm.SyncNotesInternalAsync(false);
    }

    private void OpenAbout_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow(_vm) { Owner = this };
        about.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
