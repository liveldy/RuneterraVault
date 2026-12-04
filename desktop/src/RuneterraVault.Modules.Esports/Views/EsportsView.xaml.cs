using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RuneterraVault.Modules.Esports.Views;

public partial class EsportsView : UserControl
{
    public EsportsView()
    {
        InitializeComponent();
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
