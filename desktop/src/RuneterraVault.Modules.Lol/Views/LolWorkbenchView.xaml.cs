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
            var target = payload.IsWadPreview ? WadModelViewport : CatalogModelViewport;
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
                payload.AnimationLoader);
        };
    }
}
