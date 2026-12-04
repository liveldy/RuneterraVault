using System.Windows;
using System.Windows.Controls;
using RuneterraVault.Modules.Lol.ViewModels;

namespace RuneterraVault.Modules.Lol.Views;

public partial class LolWorkbenchView : UserControl
{
    public LolWorkbenchView(LolWorkbenchViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.SkinSceneUpdated += payload =>
        {
            var target = payload.Target switch
            {
                SceneTarget.WadExplorer => WadModelViewport,
                SceneTarget.LittleLegend => CompanionModelViewport,
                _ => CatalogModelViewport
            };
            target.SetSkinScene(
                payload.Model,
                payload.DefaultTexture,
                payload.SubmeshTextures,
                payload.SubmeshTexturePaths,
                payload.InitialHiddenSubmeshes,
                payload.Rig,
                payload.AvailableTextures,
                payload.TextureLoader,
                payload.AnimationChoices,
                payload.AnimationLoader,
                payload.VfxHiddenSubmeshes);
        };
    }

    private void EncyclopediaTile_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is LolWorkbenchViewModel vm && sender is FrameworkElement { DataContext: EncyclopediaRowVm row })
            vm.RequestEncyclopediaThumb(row);
    }
}
