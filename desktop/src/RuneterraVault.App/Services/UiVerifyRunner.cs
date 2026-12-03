using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RuneterraVault.App.Views;
using RuneterraVault.Modules.Lol.Controls;
using RuneterraVault.Modules.Lol.ViewModels;

namespace RuneterraVault.App.Services;

/// <summary>
/// Headless-safe visual verification helper triggered only via CLI `--verify-ui &lt;dir&gt;`.
/// Exercises live views and writes PNG screenshots for visual quality inspection.
/// </summary>
public static class UiVerifyRunner
{
    public static async Task RunAsync(MainWindow win, string outDir)
    {
        Directory.CreateDirectory(outDir);
        try
        {
            var shell = win.ViewModel;
            var lolModule = shell.Modules.FirstOrDefault()?.Module;
            var lolVm = shell.ActiveView is FrameworkElement fe ? fe.DataContext as LolWorkbenchViewModel : null;

            // Preserve user's initial theme so automated visual verification is non-destructive
            bool initialIsDark = shell.IsDarkTheme;
            try
            {
                if (!shell.IsDarkTheme)
                {
                    shell.ToggleThemeCommand.Execute(null);
                    await Task.Delay(500);
                }

                // Wait for initial game data scan & first Ahri skin load
                for (int i = 0; i < 60; i++)
                {
                    await Task.Delay(350);
                    if (lolVm is not null && !lolVm.IsBusy && lolVm.Champions.Count > 0 && lolVm.SelectedSkin is not null && !string.IsNullOrEmpty(lolVm.CatalogSkinSummary))
                        break;
                }
                await Task.Delay(1200);
                CaptureWindow(win, Path.Combine(outDir, "01_hero_3d_dark.png"));

                // Open 3D Debug panel, enable skeleton overlay & start an animation clip
                var viewport = FindChild<Model3DViewport>(win);
                if (viewport is not null)
                {
                    if (viewport.FindName("InspectorToggle") is ToggleButton insp)
                        insp.IsChecked = true;
                    if (viewport.FindName("ChkShowSkeleton") is CheckBox sklChk)
                    {
                        sklChk.IsChecked = true;
                        sklChk.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    }
                    if (viewport.FindName("AnimSelector") is ComboBox animCb && animCb.Items.Count > 1)
                    {
                        animCb.SelectedIndex = 1;
                    }
                    await Task.Delay(700);
                    CaptureWindow(win, Path.Combine(outDir, "02_hero_3d_skeleton_anim_debug.png"));

                    // Also inspect Viego Skin 4 (multi-material + Recall/Wraith hidden check)
                    if (lolVm is not null)
                    {
                        var viego = lolVm.Champions.FirstOrDefault(c => c.Alias.Equals("Viego", StringComparison.OrdinalIgnoreCase));
                        if (viego is not null)
                        {
                            lolVm.SelectedChampion = viego;
                            await Task.Delay(900);
                            var skin4 = lolVm.SelectedChampionSkins.FirstOrDefault(s => s.SkinIndex == 4)
                                        ?? lolVm.SelectedChampionSkins.LastOrDefault();
                            if (skin4 is not null)
                                lolVm.SelectedSkin = skin4;
                            await Task.Delay(1200);
                            CaptureWindow(win, Path.Combine(outDir, "03_viego_3d_debug.png"));
                        }
                        var ahri = lolVm.Champions.FirstOrDefault(c => c.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase));
                        if (ahri is not null)
                        {
                            lolVm.SelectedChampion = ahri;
                            await Task.Delay(900);
                        }
                    }
                }

                // Tab 1: 语音与转文字 + Editable Note test
                if (lolVm is not null)
                {
                    lolVm.ActiveTabIndex = 1;
                    await Task.Delay(1200);
                    var firstRow = lolVm.FilteredVoiceLines.FirstOrDefault();
                    if (firstRow is not null && string.IsNullOrEmpty(firstRow.Note))
                    {
                        firstRow.SetNoteSilent("（测试演示备注：阿狸出场语音）");
                        lolVm.SelectedVoiceLine = firstRow;
                    }
                    await Task.Delay(400);
                    CaptureWindow(win, Path.Combine(outDir, "04_voice_notes.png"));

                    // Tab 2: 多源资料百科 (Plugins)
                    lolVm.ActiveTabIndex = 2;
                    await Task.Delay(500);
                    var itemsCat = lolVm.EncyclopediaCategories.FirstOrDefault(c => c.Key == "items");
                    if (itemsCat is not null)
                        lolVm.SelectedEncyclopediaCategory = itemsCat;
                    await Task.Delay(1200);
                    CaptureWindow(win, Path.Combine(outDir, "05_plugins_encyclopedia.png"));

                    // Tab 3: WAD Explorer showing [Plugins] WADs + GridSplitters
                    lolVm.ActiveTabIndex = 3;
                    await Task.Delay(900);
                    CaptureWindow(win, Path.Combine(outDir, "06_wad_explorer.png"));

                    // Back to Hero 3D in Porcelain Light theme
                    lolVm.ActiveTabIndex = 0;
                    await Task.Delay(500);
                }

                // Test Personal Profile Popup Window in Obsidian Dark first
                shell.RefreshProfileNotes();
                var profileWinDark = new ProfileWindow(shell)
                {
                    Owner = win
                };
                profileWinDark.Show();
                await Task.Delay(500);
                CaptureWindow(profileWinDark, Path.Combine(outDir, "08_profile_popup_dark.png"));
                profileWinDark.Close();

                // Test Porcelain Light theme toggle
                if (shell.IsDarkTheme)
                    shell.ToggleThemeCommand.Execute(null);
                await Task.Delay(700);
                CaptureWindow(win, Path.Combine(outDir, "07_light_theme.png"));
            }
            finally
            {
                if (shell.IsDarkTheme != initialIsDark)
                    shell.ToggleThemeCommand.Execute(null);
            }
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    private static void CaptureWindow(Window win, string path)
    {
        win.UpdateLayout();
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

        int w = Math.Max(800, (int)Math.Ceiling(win.ActualWidth));
        int h = Math.Max(500, (int)Math.Ceiling(win.ActualHeight));
        var target = win.Content as Visual ?? win;
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(target);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }
}
