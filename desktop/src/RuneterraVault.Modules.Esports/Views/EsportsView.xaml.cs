using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using RuneterraVault.Modules.Esports.ViewModels;

namespace RuneterraVault.Modules.Esports.Views;

public partial class EsportsView : UserControl
{
    public EsportsView()
    {
        InitializeComponent();
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnAnyScrollChanged));
    }

    private void OnAnyScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PlayersListBox) ||
            (e.OriginalSource is ScrollViewer sv && FindVisualAncestor<ListBox>(sv) == PlayersListBox))
        {
            if (e.VerticalChange <= 0 || e.ExtentHeight <= e.ViewportHeight) return;
            if (e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 220)
            {
                if (DataContext is EsportsViewModel vm && vm.HasMorePlayers && !vm.IsLoadingMorePlayers)
                    _ = vm.LoadMorePlayersAsync();
            }
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        var cur = d;
        while (cur is not null)
        {
            if (cur is T match) return match;
            cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
        }
        return null;
    }
}

public sealed class NullToVisConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isNotNull = value is string s ? !string.IsNullOrWhiteSpace(s) : value is not null;
        if (Invert) isNotNull = !isNotNull;
        return isNotNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EqualityToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null && int.TryParse(parameter.ToString(), out int idx))
            return idx;
        return Binding.DoNothing;
    }
}

public sealed class InvertedBoolToVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
