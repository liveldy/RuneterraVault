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
using RuneterraVault.Modules.Media.ViewModels;
using RuneterraVault.Modules.Meta.ViewModels;
using RuneterraVault.Modules.Tools.ViewModels;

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
            var mediaNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "media", StringComparison.OrdinalIgnoreCase));
            var toolsNav = shell.Modules.FirstOrDefault(m => string.Equals(m.Descriptor.Id, "tools", StringComparison.OrdinalIgnoreCase));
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
                        CaptureWindow(win, Path.Combine(outDir, "02c_meta_herodossier_compare_dark.png"));

                        metaVm.HeroDetailTab = 3;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02d_meta_herodossier_charts_dark.png"));

                        metaVm.HeroDetailTab = 4;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "02e_meta_herodossier_skills_dark.png"));

                        // Switch server to CN & mode to ARAM Mayhem in Tier List
                        metaVm.SelectedSubTab = 0;
                        var cnOpt = metaVm.RegionOptions.FirstOrDefault(r => r.Key == "cn");
                        if (cnOpt is not null)
                        {
                            metaVm.SelectedRegion = cnOpt;
                            await Task.Delay(250);
                            for (int i = 0; i < 40 && metaVm.IsBusy; i++)
                                await Task.Delay(350);
                            await Task.Delay(400);
                            CaptureWindow(win, Path.Combine(outDir, "01b_meta_cn_tierlist_dark.png"));
                        }
                        var mayhemOpt = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "aram_mayhem");
                        if (mayhemOpt is not null)
                        {
                            metaVm.SelectedMode = mayhemOpt;
                            await Task.Delay(250);
                            for (int i = 0; i < 30 && metaVm.IsBusy; i++)
                                await Task.Delay(350);
                            await Task.Delay(400);
                            CaptureWindow(win, Path.Combine(outDir, "01c_meta_mayhem_tierlist_dark.png"));
                            var rankedBack = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "ranked");
                            var krBack = metaVm.RegionOptions.FirstOrDefault(r => r.Key == "kr");
                            if (rankedBack is not null) metaVm.SelectedMode = rankedBack;
                            if (krBack is not null) metaVm.SelectedRegion = krBack;
                            await Task.Delay(250);
                            for (int i = 0; i < 20 && metaVm.IsBusy; i++)
                                await Task.Delay(300);
                        }

                        // Hextech Mayhem Augment Matrix (Tab 2)
                        metaVm.SelectedSubTab = 2;
                        for (int i = 0; i < 20 && (metaVm.IsMayhemLoading || metaVm.FilteredMayhemAugments.Count == 0); i++)
                            await Task.Delay(350);
                        await Task.Delay(500);
                        CaptureWindow(win, Path.Combine(outDir, "03_meta_mayhem_augments_dark.png"));

                        // Summoner Lookup (Hide on bush#KR1) + Live CN SGP Client Lookup ("me")
                        Trace("Before Summoner lookup");
                        metaVm.SelectedSubTab = 3;
                        var krOptFirst = metaVm.SummonerRegionOptions.FirstOrDefault(r => r.Key == "kr");
                        if (krOptFirst is not null) metaVm.SelectedSummonerRegion = krOptFirst;
                        metaVm.SummonerSearchInput = "Hide on bush#KR1";
                        await Task.WhenAny(metaVm.SearchSummonerCommand.ExecuteAsync(null), Task.Delay(12000));
                        for (int i = 0; i < 20 && metaVm.IsSummonerLoading; i++)
                            await Task.Delay(300);
                        await Task.Delay(400);
                        Trace("Capturing 04_meta_summoner_dark.png");
                        CaptureWindow(win, Path.Combine(outDir, "04_meta_summoner_dark.png"));

                        var cnSumOpt = metaVm.SummonerRegionOptions.FirstOrDefault(r => r.Key == "cn");
                        if (cnSumOpt is not null)
                        {
                            metaVm.SelectedSummonerRegion = cnSumOpt;
                            metaVm.SummonerSearchInput = "me";
                            await Task.WhenAny(metaVm.SearchSummonerCommand.ExecuteAsync(null), Task.Delay(18000));
                            for (int i = 0; i < 20 && metaVm.IsSummonerLoading; i++)
                                await Task.Delay(300);
                            await Task.Delay(500);
                            CaptureWindow(win, Path.Combine(outDir, "04b_meta_cn_summoner_live.png"));
                            var krSumOpt = metaVm.SummonerRegionOptions.FirstOrDefault(r => r.Key == "kr");
                            if (krSumOpt is not null) metaVm.SelectedSummonerRegion = krSumOpt;
                            metaVm.SummonerSearchInput = "Hide on bush#KR1";
                        }

                        // Verify TFT Analytics (SelectedGameIndex = 1)
                        metaVm.SelectedGameIndex = 1;
                        for (int i = 0; i < 30 && (metaVm.IsTftLoading || metaVm.FilteredTftDecks.Count == 0); i++)
                            await Task.Delay(350);
                        await Task.Delay(500);
                        CaptureWindow(win, Path.Combine(outDir, "06_meta_tft_comps_dark.png"));
                        metaVm.TftSubTab = 1;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "06b_meta_tft_champs_dark.png"));
                        metaVm.TftSubTab = 2;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "06c_meta_tft_augs_items_dark.png"));
                        metaVm.SelectedGameIndex = 0;
                        metaVm.SelectedSubTab = 0;
                        await Task.Delay(300);

                        // Arena Tier List in Light Theme
                        metaVm.SelectedSubTab = 0;
                        var arenaOpt = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "arena");
                        if (arenaOpt is not null)
                        {
                            metaVm.SelectedMode = arenaOpt;
                            await Task.Delay(250);
                            for (int i = 0; i < 20 && metaVm.IsBusy; i++)
                                await Task.Delay(300);
                            await Task.Delay(300);
                            CaptureWindow(win, Path.Combine(outDir, "05a_meta_arena_dark.png"));
                            var rankedOpt = metaVm.ModeOptions.FirstOrDefault(m => m.Key == "ranked");
                            if (rankedOpt is not null) metaVm.SelectedMode = rankedOpt;
                            await Task.Delay(250);
                            for (int i = 0; i < 15 && metaVm.IsBusy; i++)
                                await Task.Delay(250);
                        }

                        if (shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(400);
                        CaptureWindow(win, Path.Combine(outDir, "05_meta_tierlist_light.png"));
                        if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(350);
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
                        for (int w = 0; w < 30 && (eVm.IsBusy || eVm.IsTournamentLoading || eVm.ActiveStandings.Count == 0); w++)
                            await Task.Delay(400);
                        await Task.Delay(1000);
                        CaptureWindow(win, Path.Combine(outDir, "12_esports_worlds.png"));

                        // Switch to Knockout Bracket Tree tab
                        eVm.TournamentDetailTab = 1;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "12c_esports_worlds_bracket.png"));

                        // Switch to Champion BP Stats tab
                        eVm.TournamentDetailTab = 2;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "12b_esports_worlds_bp.png"));

                        // Switch to Single-Game BP Details + Video Links tab
                        eVm.TournamentDetailTab = 3;
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "12d_esports_worlds_games.png"));
                        eVm.TournamentDetailTab = 0;

                        // Switch to MSI tab
                        eVm.SelectedSectionIndex = 1;
                        await Task.Delay(350);
                        for (int w = 0; w < 24 && (eVm.IsTournamentLoading || eVm.ActiveStandings.Count == 0); w++)
                            await Task.Delay(400);
                        await Task.Delay(800);
                        CaptureWindow(win, Path.Combine(outDir, "13_esports_msi.png"));

                        // Switch to Hot Pro Players & open Faker
                        eVm.SelectedSectionIndex = 2;
                        await Task.Delay(400);
                        await eVm.OpenPlayerByIdCommand.ExecuteAsync("Faker");
                        for (int w = 0; w < 24 && eVm.IsPlayerLoading; w++)
                            await Task.Delay(400);
                        await Task.Delay(900);
                        CaptureWindow(win, Path.Combine(outDir, "14_esports_players_faker.png"));

                        // Switch to Clubs / Teams tab
                        eVm.SelectedSectionIndex = 3;
                        for (int w = 0; w < 24 && (eVm.IsClubLoading || eVm.ClubsList.Count == 0); w++)
                            await Task.Delay(350);
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "13b_esports_teams_dark.png"));

                        // Switch to TFT Esports tab
                        eVm.SelectedGameIndex = 1;
                        for (int w = 0; w < 24 && (eVm.IsTftLoading || eVm.TftTournaments.Count == 0); w++)
                            await Task.Delay(350);
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "17_esports_tft_dark.png"));
                        eVm.SelectedGameIndex = 0;
                        eVm.SelectedSectionIndex = 2;
                        await Task.Delay(350);
                        eVm.PlayerDetailTab = 0;
                        eVm.LookupPlayerRankedStatsCommand.Execute(null);
                        for (int w = 0; w < 24; w++)
                        {
                            await Task.Delay(300);
                            if (shell.ActiveModule?.Descriptor.Id == "data-meta" &&
                                shell.ActiveView is FrameworkElement mf &&
                                mf.DataContext is MetaViewModel mv &&
                                !mv.IsSummonerLoading && mv.ActiveSummoner is not null)
                            {
                                break;
                            }
                        }
                        await Task.Delay(500);
                        CaptureWindow(win, Path.Combine(outDir, "16b_esports_player_to_summoner.png"));
                    }
                }

                // Verify 影片 (Media) CG gallery + server covers (Dark)
                Trace("Start Media CG gallery");
                if (mediaNav is not null)
                {
                    if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                    shell.ActivateModuleCommand.Execute(mediaNav);
                    await Task.Delay(350);
                    if (shell.ActiveView is FrameworkElement mediaFe && mediaFe.DataContext is MediaViewModel mediaVm)
                    {
                        await mediaVm.EnsureInitializedAsync();
                        for (int w = 0; w < 15 && (mediaVm.IsLoading || mediaVm.FilteredVideos.Count == 0); w++)
                            await Task.Delay(300);
                        await Task.Delay(1200);
                    }
                    CaptureWindow(win, Path.Combine(outDir, "18_media_empty_dark.png"));
                }

                // Verify 工具 (Tools) module: Hub + S19 Mixer (Dark/Light) + Match Scout Demo
                Trace("Start Tools verification");
                if (toolsNav is not null)
                {
                    if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                    shell.ActivateModuleCommand.Execute(toolsNav);
                    await Task.Delay(400);
                    if (shell.ActiveView is FrameworkElement toolsFe && toolsFe.DataContext is ToolsViewModel toolsVm)
                    {
                        await toolsVm.EnsureInitializedAsync();
                        toolsVm.ActiveToolIndex = 0;
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "19_tools_hub_dark.png"));

                        toolsVm.ActiveToolIndex = 1;
                        await toolsVm.Mixer.EnsureInitializedAsync();
                        toolsVm.Mixer.TogglePlayCommand.Execute(null);
                        await Task.Delay(600);
                        toolsVm.Mixer.SetActCommand.Execute("Act2");
                        toolsVm.Mixer.SetTierCommand.Execute("Gold");
                        await Task.Delay(500);
                        toolsVm.Mixer.ResetMixCommand.Execute(null);
                        toolsVm.Mixer.SeekSeconds(14.5);
                        toolsVm.Mixer.TogglePlayCommand.Execute(null);
                        var posBefore = toolsVm.Mixer.PositionSeconds;
                        await Task.Delay(750);
                        var posAfter = toolsVm.Mixer.PositionSeconds;
                        Trace($"Mixer position check: playing={toolsVm.Mixer.IsPlaying}, before={posBefore:F3}, after={posAfter:F3}");
                        if (!toolsVm.Mixer.IsPlaying || posAfter <= posBefore + 0.15)
                            throw new InvalidOperationException($"Mixer playback cursor stalled (playing={toolsVm.Mixer.IsPlaying}, {posBefore:F3} -> {posAfter:F3})");
                        CaptureWindow(win, Path.Combine(outDir, "19b_tools_mixer_dark.png"));

                        if (shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(450);
                        CaptureWindow(win, Path.Combine(outDir, "19c_tools_mixer_light.png"));
                        if (!shell.IsDarkTheme) shell.ToggleThemeCommand.Execute(null);
                        await Task.Delay(350);

                        var kdaPreset = toolsVm.Mixer.Presets.FirstOrDefault(p => p.Id == "kda-heartsteel");
                        if (kdaPreset is not null)
                        {
                            toolsVm.Mixer.ApplyPresetCommand.Execute(kdaPreset);
                            toolsVm.Mixer.SeekSeconds(10.0);
                            await Task.Delay(700);
                            CaptureWindow(win, Path.Combine(outDir, "19d_tools_mixer_kda_dark.png"));
                        }

                        toolsVm.ActiveToolIndex = 2;
                        await toolsVm.Scout.ScanNowCommand.ExecuteAsync(null);
                        await Task.Delay(600);
                        CaptureWindow(win, Path.Combine(outDir, "20b_tools_scout_live_cn.png"));

                        await toolsVm.Scout.LoadDemoMatchCommand.ExecuteAsync(null);
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "20_tools_scout_dark.png"));

                        toolsVm.ActiveToolIndex = 3;
                        await toolsVm.Quotes.EnsureInitializedAsync();
                        await Task.Delay(700);
                        CaptureWindow(win, Path.Combine(outDir, "19e_tools_quotes_dark.png"));

                        toolsVm.ActiveToolIndex = 4;
                        await toolsVm.Pet.EnsureInitializedAsync();
                        for (int pWait = 0; pWait < 24; pWait++)
                        {
                            await Task.Delay(350);
                            if (toolsVm.Pet.RawClips.Count > 0) break;
                        }
                        await Task.Delay(700);
                        Trace($"Pet clips check: count={toolsVm.Pet.RawClips.Count}, status={toolsVm.Pet.StatusText}");
                        CaptureWindow(win, Path.Combine(outDir, "19f_tools_pet_dark.png"));
                        if (toolsFe is RuneterraVault.Modules.Tools.Views.ToolsView tv)
                        {
                            await tv.CapturePetPreviewAsync(Path.Combine(outDir, "19g_tools_pet_3d.png"));
                            toolsVm.Pet.ToggleFloatingPetCommand.Execute(null);
                            await Task.Delay(1300);
                            toolsVm.Pet.TriggerActionCommand.Execute("dive_in,dive_out");
                            await Task.Delay(450);
                            await tv.CaptureFloatingPetAsync(Path.Combine(outDir, "19h_tools_pet_floating_dive_3d.png"));
                            toolsVm.Pet.ToggleFloatingPetCommand.Execute(null);
                            await Task.Delay(250);
                        }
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
