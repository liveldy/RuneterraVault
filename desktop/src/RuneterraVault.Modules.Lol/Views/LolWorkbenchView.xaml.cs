using System.Windows.Controls;
using RuneterraVault.Modules.Lol.ViewModels;

namespace RuneterraVault.Modules.Lol.Views;

public partial class LolWorkbenchView : UserControl
{
    public LolWorkbenchView(LolWorkbenchViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.PreviewModelUpdated += (model, texture) =>
        {
            if (viewModel.ActiveTabIndex == 2)
                WadModelViewport.SetModel(model, texture);
            else
                CatalogModelViewport.SetModel(model, texture);
        };
    }
}
