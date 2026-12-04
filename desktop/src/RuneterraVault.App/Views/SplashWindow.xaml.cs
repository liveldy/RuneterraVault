using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RuneterraVault.App.Views;

public partial class SplashWindow : Window
{
    private bool _closing;
    private double _currentFillWidth;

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

        double trackWidth = ProgressTrack.ActualWidth > 0 ? ProgressTrack.ActualWidth : 460.0;
        double targetWidth = trackWidth * clamped;

        var anim = new DoubleAnimation
        {
            From = _currentFillWidth,
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(clamped >= 0.99 ? 260 : 180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        _currentFillWidth = targetWidth;
        ProgressFill.BeginAnimation(FrameworkElement.WidthProperty, anim);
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
}
