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
using RuneterraVault.Modules.Meta.ViewModels;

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
        void Trace(string msg)
        {
            try { File.AppendAllText(Path.Combine(outDir, "verify_trace.log"), $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\n"); } catch { }
        }
        try
        {
            Trace("Start RunAsync");
            var shell = win.ViewModel;
            var metaNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "data-meta", StringComparison.OrdinalIgnoreCase));
            var lolNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "lol-extractor", StringComparison.OrdinalIgnoreCase));
            var esportsNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "esports", StringComparison.OrdinalIgnoreCase));
            var lolModule = lolNav?.Module;

            // Preserve user's initial theme so automated visual verification is non-destructive
            bool initialIsDark = shell.IsDarkTheme;
            try
            {
                if (!shell.IsDarkTheme)
                {
                    shell.ToggleThemeCommand.Execute(null);
                    await Task.Delay(500);
                }

                // 1. Verify 数据 (Meta) module first (default startup tab)
                if (metaNav is not null)
                {
                    shell.ActivateModuleCommand.Execute(metaNav);
                    await Task.Delay(400);
                    if (shell.ActiveView is FrameworkElement mFe && mFe.DataContext is MetaViewModel metaVm)
                    {
                        await metaVm.EnsureInitializedAsync();
                        for (int i = 0; i < 30 && (metaVm.IsBusy || metaVm.FilteredTierRows.Count == 0); i++)
                            await Task.Delay(350);
                        await Task.Delay(800);
                        CaptureWindow(win, Path.Combine(outDir, "01_meta_tierlist_dark.png"));

                        // Hero Dossier: switch to Ahri for rich skills/runes/builds/curves verification
                        await metaVm.OpenChampionAsync("Ahri", switchTab: true);
                        for (int i = 0; i < 30 && metaVm.IsHeroLoading; i++)
                            await Task.Delay(300);
                        await Task.Delay(700);
                        metaVm.HeroDetailTab = 0;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02_meta_herodossier_builds_dark.png"));

                        metaVm.HeroDetailTab = 1;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02b_meta_herodossier_matchups_dark.png"));

                        metaVm.HeroDetailTab = 2;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02c_meta_herodossier_charts_dark.png"));

                        metaVm.HeroDetailTab = 3;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02d_meta_herodossier_skills_dark.png"));

                        // Arena mode check + Cross-region Compare
                        metaVm.SelectedSubTab = 2;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "03_meta_compare_dark.png"));

                        // Summoner Lookup (Hide on bush#KR1)
                        Trace("Before Summoner lookup");
                        metaVm.SelectedSubTab = 3;
                        await Task.WhenAny(metaVm.SearchSummonerCommand.ExecuteAsync(null), Task.Delay(12000));
                        for (int i = 0; i < 20 && metaVm.IsSummonerLoading; i++)
                            await Task.Delay(350);
                        await Task.Delay(700);
                        Trace("Capturing 04_meta_summoner_dark.png");
                        CaptureWindow(win, Path.Combine(outDir, "04_meta_summoner_dark.png"));

                        // Arena Tier List in Light Theme
                        metaVm.SelectedSubTab = 0;
                        var arenaOpt = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "arena");
                        if (arenaOpt is not null)
                        {
                            metaVm.SelectedMode = arenaOpt;
                            await Task.Delay(1200);
                            CaptureWindow(win, Path.Combine(outDir, "05a_meta_arena_dark.png"));
                            var rankedOpt = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "ranked");
                            if (rankedOpt is not null) metaVm.SelectedMode = rankedOpt;
                            await Task.Delay(600);
                        }

                        if (shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(500);
                        CaptureWindow(win, Path.Combine(outDir, "05_meta_tierlist_light.png"));
                        if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(450);
                    }
                }

                // 2. Verify 资源 (LoL Resources + 3D)
                if (lolNav is not null)
                {
                    shell.ActivateModuleCommand.Execute(lolNav);
                    await Task.Delay(400);
                }
                var lolVm = shell.ActiveView is FrameworkElement fe ? fe.DataContext as LolWorkbenchViewModel : null;

                // Wait for initial game data scan & first Ahri skin load
                for (int i = 0; i < 60; i++)
                {
                    await Task.Delay(350);
                    if (lolVm is not null && !lolVm.IsBusy && lolVm.Champions.Count > 0 && lolVm.SelectedSkin is not null && !string.IsNullOrEmpty(lolVm.CatalogSkinSummary))
                        break;
                }
                await Task.Delay(1000);
                CaptureWindow(win, Path.Combine(outDir, "01_hero_3d_dark.png"));

                if (lolVm is not null)
                {
                    lolVm.ActiveTabIndex = 1;
                    await Task.Delay(1000);
                    var chibiGwen = lolVm.LittleLegends.FirstOrDefault(c =>
                        c.LittleLegend?.SpeciesKey.Contains("gwen", StringComparison.OrdinalIgnoreCase) == true)
                        ?? lolVm.LittleLegends.FirstOrDefault();
                    if (chibiGwen is not null)
                    {
                        lolVm.SelectedCompanion = chibiGwen;
                        await Task.Delay(1200);
                        CaptureWindow(win, Path.Combine(outDir, "04_little_legends_3d.png"));
                    }
                    lolVm.ActiveTabIndex = 0;
                    await Task.Delay(400);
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

                // Verify Cross-Module Esports -> Meta navigation jump ("Azir")
                if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                await Task.Delay(400);
                if (esportsNav is not null)
                {
                    shell.ActivateModuleCommand.Execute(esportsNav);
                    await Task.Delay(250);
                    if (shell.ActiveView is FrameworkElement eFe2 && eFe2.DataContext is EsportsViewModel eVm2)
                    {
                        eVm2.OpenMetaChampionCommand.Execute("Azir");
                        for (int w = 0; w < 25; w++)
                        {
                            await Task.Delay(350);
                            if (shell.ActiveModule?.Descriptor.Id == "data-meta" &&
                                shell.ActiveView is FrameworkElement mFe2 &&
                                mFe2.DataContext is MetaViewModel mVm2 &&
                                !mVm2.IsHeroLoading &&
                                string.Equals(mVm2.ActiveChampion?.Encyclopedia.Key, "Azir", StringComparison.OrdinalIgnoreCase))
                            {
                                break;
                            }
                        }
                        await Task.Delay(600);
                        CaptureWindow(win, Path.Combine(outDir, "16_esports_to_meta_link.png"));
                    }
                }

                // Test Porcelain Light theme toggle on Esports
                if (esportsNav is not null) shell.ActivateModuleCommand.Execute(esportsNav);
                await Task.Delay(350);
                if (shell.IsDarkTheme)
                    shell.ToggleThemeCommand.Execute(null);
                await Task.Delay(700);
                CaptureWindow(win, Path.Combine(outDir, "15_esports_light_theme.png"));
            }
            finally
            {
                if (shell.IsDarkTheme != initialIsDark)
                    shell.ToggleThemeCommand.Execute(null);
            }
        }
        catch (Exception ex)
        {
            Trace("EXCEPTION: " + ex);
            File.WriteAllText(Path.Combine(outDir, "verify_error.txt"), ex.ToString());
        }
        finally
        {
            Trace("Shutdown");
            Application.Current.Shutdown();
        }
    }

    public static void CaptureWindow(Window win, string path)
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
