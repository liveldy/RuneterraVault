using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RuneterraVault.App.Views;

public partial class SplashWindow : Window
{
    private static readonly SolidColorBrush ReadyBg = FreezeBrush(15, 42, 66);
    private static readonly SolidColorBrush ReadyBorder = FreezeBrush(34, 211, 238);
    private static readonly SolidColorBrush ReadyFg = FreezeBrush(224, 242, 254);

    private bool _closing;

    public SplashWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var videoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "splash-load.mp4");
            if (File.Exists(videoPath))
            {
                SplashVideo.Source = new Uri(videoPath, UriKind.Absolute);
                SplashVideo.Play();
            }
            else
            {
                SplashVideo.Visibility = Visibility.Collapsed;
            }
        }
        catch
        {
            SplashVideo.Visibility = Visibility.Collapsed;
        }
    }

    private void ClipRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ClipRoot.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 18, 18);
    }

    private void SplashVideo_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        try
        {
            SplashVideo.Position = TimeSpan.Zero;
            SplashVideo.Play();
        }
        catch
        {
            SplashVideo.Visibility = Visibility.Collapsed;
        }
    }

    private void SplashVideo_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        SplashVideo.Visibility = Visibility.Collapsed;
    }

    public void UpdateProgress(string status, double progress)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => UpdateProgress(status, progress));
            return;
        }

        double clamped = Math.Clamp(progress, 0.0, 1.0);
        StatusText.Text = status;
        PercentText.Text = $"{(int)Math.Round(clamped * 100)}%";

        double trackWidth = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 836;
        ProgressFill.Width = trackWidth * clamped;
    }

    public void MarkModuleReady(string moduleKey)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => MarkModuleReady(moduleKey));
            return;
        }

        Border? chip = moduleKey switch
        {
            "meta" => ChipMeta,
            "lol" => ChipLol,
            "esports" => ChipEsports,
            _ => null
        };
        TextBlock? text = moduleKey switch
        {
            "meta" => ChipMetaText,
            "lol" => ChipLolText,
            "esports" => ChipEsportsText,
            _ => null
        };
        if (chip is null || text is null) return;
        chip.Background = ReadyBg;
        chip.BorderBrush = ReadyBorder;
        text.Foreground = ReadyFg;
        if (!text.Text.StartsWith("✓ ", StringComparison.Ordinal))
            text.Text = "✓ " + text.Text;
    }

    public void StopAndClose()
    {
        _closing = true;
        try
        {
            SplashVideo.Stop();
            SplashVideo.Close();
            SplashVideo.Source = null;
        }
        catch { }
        Close();
    }

    private static SolidColorBrush FreezeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
