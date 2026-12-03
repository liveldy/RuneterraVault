using System.Windows;
using RuneterraVault.Core.Services;

namespace RuneterraVault.App.Services;

public static class ThemeService
{
    private const string DarkUri = "Themes/ObsidianDark.xaml";
    private const string LightUri = "Themes/PorcelainLight.xaml";

    public static void Apply(string themeName)
    {
        var app = Application.Current;
        if (app is null) return;

        bool isLight = string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase);
        var hcSkinUri = new Uri(isLight
            ? "pack://application:,,,/HandyControl;component/Themes/SkinDefault.xaml"
            : "pack://application:,,,/HandyControl;component/Themes/SkinDark.xaml");
        var targetUri = new Uri(isLight ? LightUri : DarkUri, UriKind.Relative);

        var dicts = app.Resources.MergedDictionaries;
        for (int i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source?.OriginalString ?? "";
            if (src.EndsWith("ObsidianDark.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("PorcelainLight.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.Contains("/HandyControl;component/Themes/Skin", StringComparison.OrdinalIgnoreCase))
            {
                dicts.RemoveAt(i);
            }
        }
        dicts.Insert(0, new ResourceDictionary { Source = hcSkinUri });
        dicts.Insert(2, new ResourceDictionary { Source = targetUri });
    }
}
