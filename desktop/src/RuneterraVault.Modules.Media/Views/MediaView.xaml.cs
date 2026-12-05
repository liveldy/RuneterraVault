using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using RuneterraVault.Modules.Media.ViewModels;

namespace RuneterraVault.Modules.Media.Views;

public partial class MediaView : UserControl
{
    private MediaViewModel? _hookedVm;
    private bool _webViewReady;

    public MediaView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) => _hookedVm?.NotifyDeactivatedOrClosing();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_hookedVm is not null)
        {
            _hookedVm.StreamReadyRequested -= OnStreamReady;
            _hookedVm.StreamCloseRequested -= OnStreamClose;
        }
        _hookedVm = e.NewValue as MediaViewModel;
        if (_hookedVm is not null)
        {
            _hookedVm.StreamReadyRequested += OnStreamReady;
            _hookedVm.StreamCloseRequested += OnStreamClose;
        }
    }

    private async void OnStreamReady(string streamUrl, string title)
    {
        try
        {
            if (!_webViewReady)
            {
                var userData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RuneterraVault",
                    "WebView2Media");
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await PlayerWebView.EnsureCoreWebView2Async(env);
                PlayerWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                PlayerWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _webViewReady = true;
            }

            var safeUrl = WebUtility.HtmlEncode(streamUrl);
            var safeTitle = WebUtility.HtmlEncode(title);
            var html = $@"<!DOCTYPE html>
<html>
<head>
<meta charset=""utf-8"">
<title>{safeTitle}</title>
<style>
  html, body {{ margin:0; padding:0; width:100%; height:100%; background:#050811; overflow:hidden; display:flex; align-items:center; justify-content:center; }}
  video {{ width:100%; height:100%; object-fit:contain; outline:none; background:#050811; }}
</style>
</head>
<body>
  <video id=""rvPlayer"" controls autoplay playsinline preload=""auto"" src=""{safeUrl}""></video>
</body>
</html>";
            PlayerWebView.NavigateToString(html);
        }
        catch (Exception ex)
        {
            if (_hookedVm is not null)
                _hookedVm.PrepareErrorText = $"播放器初始化失败: {ex.Message}";
        }
    }

    private void OnStreamClose()
    {
        try
        {
            if (_webViewReady && PlayerWebView.CoreWebView2 is not null)
                PlayerWebView.NavigateToString("<html><body style='background:#050811'></body></html>");
        }
        catch { }
    }
}
