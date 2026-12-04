using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RuneterraVault.App.Views;
using RuneterraVault.Modules.Esports.ViewModels;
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
                        animCb.SelectedIndex = 1;
                    await Task.Delay(700);
                    CaptureWindow(win, Path.Combine(outDir, "02_hero_3d_skeleton_anim_debug.png"));

                    // Inspect Viego Skin 4 (multi-material + Recall/Wraith hidden check)
                    if (lolVm is not null)
                    {
                        async Task CaptureHeroSkinAsync(string alias, int? skinIdx, string shotName)
                        {
                            var row = lolVm.Champions.FirstOrDefault(c => c.Champion?.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase) == true);
                            if (row is null) return;
                            lolVm.SelectedChampion = row;
                            await Task.Delay(1100);
                            if (skinIdx is int si)
                            {
                                var targetSkin = lolVm.SelectedChampionSkins.FirstOrDefault(s => s.Node.SkinIndex == si)
                                                 ?? lolVm.SelectedChampionSkins.LastOrDefault();
                                if (targetSkin is not null)
                                    lolVm.SelectedSkin = targetSkin;
                                await Task.Delay(1200);
                            }
                            CaptureWindow(win, Path.Combine(outDir, shotName));
                        }

                        await CaptureHeroSkinAsync("Viego", 4, "03_viego_3d_debug.png");
                        await CaptureHeroSkinAsync("Kayle", 0, "03b_kayle_wings_debug.png");
                        await CaptureHeroSkinAsync("Aatrox", 33, "03c_aatrox_wings_debug.png");
                        await CaptureHeroSkinAsync("Gwen", 48, "03d_gwen_dress_debug.png");
                        await CaptureHeroSkinAsync("Morgana", 60, "03f_morgana_skin60.png");

                        // Verify English toggle
                        lolVm.ShowChineseNames = false;
                        await Task.Delay(400);
                        CaptureWindow(win, Path.Combine(outDir, "03e_english_names.png"));
                        lolVm.ShowChineseNames = true;

                        // Restore Ahri for voice preview below
                        var ahri = lolVm.Champions.FirstOrDefault(c => c.Champion?.Alias.Equals("Ahri", StringComparison.OrdinalIgnoreCase) == true);
                        if (ahri is not null)
                        {
                            lolVm.SelectedChampion = ahri;
                            await Task.Delay(900);
                        }
                    }
                }

                // Tab 1: 小小英雄与 3D 预览
                if (lolVm is not null)
                {
                    lolVm.ActiveTabIndex = 1;
                    await Task.Delay(1100);
                    var chibiGwen = lolVm.LittleLegends.FirstOrDefault(c =>
                        c.LittleLegend?.SpeciesKey.Contains("gwen", StringComparison.OrdinalIgnoreCase) == true)
                        ?? lolVm.LittleLegends.FirstOrDefault();
                    if (chibiGwen is not null)
                    {
                        lolVm.SelectedCompanion = chibiGwen;
                        await Task.Delay(1400);
                        CaptureWindow(win, Path.Combine(outDir, "04_little_legends_3d.png"));

                        var gwenSkin3 = lolVm.SelectedCompanionVariants.FirstOrDefault(v => v.Node.SkinIndex == 3)
                                        ?? lolVm.SelectedCompanionVariants.Skip(2).FirstOrDefault();
                        if (gwenSkin3 is not null)
                        {
                            lolVm.SelectedCompanionVariant = gwenSkin3;
                            await Task.Delay(1200);
                            CaptureWindow(win, Path.Combine(outDir, "04c_little_legends_gwen_skin3.png"));
                        }
                    }

                    var teaBear = lolVm.LittleLegends.FirstOrDefault(c =>
                        c.LittleLegend?.SpeciesKey.Equals("petbubbleteabear", StringComparison.OrdinalIgnoreCase) == true);
                    if (teaBear is not null)
                    {
                        lolVm.SelectedCompanion = teaBear;
                        await Task.Delay(1400);
                        CaptureWindow(win, Path.Combine(outDir, "04b_little_legends_tea_bear.png"));
                    }

                    var chibiEz = lolVm.LittleLegends.FirstOrDefault(c =>
                        c.LittleLegend?.SpeciesKey.Equals("petchibiezreal", StringComparison.OrdinalIgnoreCase) == true);
                    if (chibiEz is not null)
                    {
                        lolVm.SelectedCompanion = chibiEz;
                        await Task.Delay(1400);
                        CaptureWindow(win, Path.Combine(outDir, "04d_little_legends_ezreal.png"));
                    }

                    var petMoth = lolVm.LittleLegends.FirstOrDefault(c =>
                        c.LittleLegend?.SpeciesKey.Equals("petmoth", StringComparison.OrdinalIgnoreCase) == true);
                    if (petMoth is not null)
                    {
                        lolVm.SelectedCompanion = petMoth;
                        await Task.Delay(1400);
                        CaptureWindow(win, Path.Combine(outDir, "04e_little_legends_moth.png"));
                    }

                    // Tab 2: 语音与转文字 + Editable Note test
                    lolVm.ActiveTabIndex = 2;
                    await Task.Delay(1200);
                    var firstRow = lolVm.FilteredVoiceLines.FirstOrDefault();
                    if (firstRow is not null && string.IsNullOrEmpty(firstRow.Note))
                    {
                        firstRow.SetNoteSilent("（测试演示备注：阿狸出场语音）");
                        lolVm.SelectedVoiceLine = firstRow;
                    }
                    await Task.Delay(400);
                    CaptureWindow(win, Path.Combine(outDir, "05_voice_notes.png"));

                    // Tab 3: 多源资源 (纯图标宫格 + 英雄竖屏/臻彩详情)
                    lolVm.ActiveTabIndex = 3;
                    await Task.Delay(900);
                    var champCat = lolVm.EncyclopediaCategories.FirstOrDefault(c => c.Key == "champions");
                    if (champCat is not null)
                    {
                        lolVm.SelectedEncyclopediaCategory = champCat;
                        await Task.Delay(1600);
                        var ahriRow = lolVm.FilteredEncyclopediaItems.FirstOrDefault(r => r.Id == "103")
                                      ?? lolVm.FilteredEncyclopediaItems.FirstOrDefault();
                        if (ahriRow is not null)
                        {
                            lolVm.SelectedEncyclopediaItem = ahriRow;
                            await Task.Delay(1600);
                        }
                        CaptureWindow(win, Path.Combine(outDir, "06_resources_champions.png"));

                        // Scroll champion detail down to showcase vertical skin portraits & chromas
                        var sv = FindDescendant<ScrollViewer>(win, s => s.Name == "ChampDetailScroller");
                        if (sv is not null)
                        {
                            sv.ScrollToVerticalOffset(Math.Min(sv.ScrollableHeight, 760));
                            await Task.Delay(500);
                            CaptureWindow(win, Path.Combine(outDir, "06b_resources_ahri_skins.png"));
                        }
                    }

                    var tftCat = lolVm.EncyclopediaCategories.FirstOrDefault(c => c.Key == "tft-champions");
                    if (tftCat is not null)
                    {
                        lolVm.SelectedEncyclopediaCategory = tftCat;
                        await Task.Delay(1800);
                        CaptureWindow(win, Path.Combine(outDir, "07_resources_tft_champions.png"));
                    }

                    var bgmCat = lolVm.EncyclopediaCategories.FirstOrDefault(c => c.Key == "bgm");
                    if (bgmCat is not null)
                    {
                        lolVm.SelectedEncyclopediaCategory = bgmCat;
                        await Task.Delay(1800);
                        CaptureWindow(win, Path.Combine(outDir, "08_resources_bgm.png"));
                    }

                    // Tab 4: WAD Explorer showing [Plugins] WADs + GridSplitters
                    lolVm.ActiveTabIndex = 4;
                    await Task.Delay(900);
                    CaptureWindow(win, Path.Combine(outDir, "09_wad_explorer.png"));

                    // Back to Hero 3D in Porcelain Light theme
                    lolVm.ActiveTabIndex = 0;
                    await Task.Delay(500);
                }

                // Test Personal Profile Popup Window in Obsidian Dark first (no audio notes!)
                var profileWinDark = new ProfileWindow(shell)
                {
                    Owner = win
                };
                profileWinDark.Show();
                await Task.Delay(500);
                CaptureWindow(profileWinDark, Path.Combine(outDir, "11_profile_popup_dark.png"));
                profileWinDark.Close();

                // Verify new 赛事 (Esports) module: Worlds, Champion BP, MSI, Faker Dossier & Light Mode
                var esportsNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "esports", StringComparison.OrdinalIgnoreCase));
                if (esportsNav is not null)
                {
                    shell.ActivateModuleCommand.Execute(esportsNav);
                    await Task.Delay(500);
                    if (shell.ActiveView is FrameworkElement eFe && eFe.DataContext is EsportsViewModel eVm)
                    {
                        await eVm.EnsureInitializedAsync();
                        // Wait until initial overview + tournament details populate
                        for (int w = 0; w < 40 && (eVm.IsBusy || eVm.IsTournamentLoading || eVm.ActiveStandings.Count == 0); w++)
                            await Task.Delay(500);
                        await Task.Delay(3200);
                        CaptureWindow(win, Path.Combine(outDir, "12_esports_worlds.png"));

                        // Switch to Knockout Bracket Tree tab
                        eVm.TournamentDetailTab = 1;
                        await Task.Delay(1500);
                        CaptureWindow(win, Path.Combine(outDir, "12c_esports_worlds_bracket.png"));

                        // Switch to Champion BP Stats tab
                        eVm.TournamentDetailTab = 2;
                        await Task.Delay(1500);
                        CaptureWindow(win, Path.Combine(outDir, "12b_esports_worlds_bp.png"));

                        // Switch to Single-Game BP Details + Video Links tab
                        eVm.TournamentDetailTab = 3;
                        await Task.Delay(1500);
                        CaptureWindow(win, Path.Combine(outDir, "12d_esports_worlds_games.png"));
                        eVm.TournamentDetailTab = 0;

                        // Switch to MSI tab
                        eVm.SelectedSectionIndex = 1;
                        await Task.Delay(500);
                        for (int w = 0; w < 30 && (eVm.IsTournamentLoading || eVm.ActiveStandings.Count == 0); w++)
                            await Task.Delay(500);
                        await Task.Delay(2800);
                        CaptureWindow(win, Path.Combine(outDir, "13_esports_msi.png"));

                        // Switch to Hot Pro Players & open Faker
                        eVm.SelectedSectionIndex = 2;
                        await Task.Delay(600);
                        await eVm.OpenPlayerByIdCommand.ExecuteAsync("Faker");
                        for (int w = 0; w < 30 && eVm.IsPlayerLoading; w++)
                            await Task.Delay(500);
                        await Task.Delay(3200);
                        CaptureWindow(win, Path.Combine(outDir, "14_esports_players_faker.png"));

                        // Player Champion Pool tab
                        eVm.PlayerDetailTab = 1;
                        await Task.Delay(1500);
                        CaptureWindow(win, Path.Combine(outDir, "14b_esports_faker_champs.png"));
                        eVm.PlayerDetailTab = 0;
                    }
                }

                // Test Porcelain Light theme toggle on Esports + switch back to 资源 for Light capture
                if (shell.IsDarkTheme)
                    shell.ToggleThemeCommand.Execute(null);
                await Task.Delay(700);
                CaptureWindow(win, Path.Combine(outDir, "15_esports_light_theme.png"));

                if (lolModule is not null)
                {
                    var lolNav = shell.Modules.FirstOrDefault(m => m.Module == lolModule);
                    if (lolNav is not null) shell.ActivateModuleCommand.Execute(lolNav);
                    await Task.Delay(500);
                }
                CaptureWindow(win, Path.Combine(outDir, "10_light_theme.png"));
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

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject =>
        FindDescendant<T>(root, _ => true);

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && predicate(match)) return match;
            var nested = FindDescendant(child, predicate);
            if (nested is not null) return nested;
        }
        return null;
    }
}
