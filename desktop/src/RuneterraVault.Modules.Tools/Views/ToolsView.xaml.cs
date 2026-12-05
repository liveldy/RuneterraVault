using System.Windows.Controls;
using RuneterraVault.Modules.Tools.ViewModels;

namespace RuneterraVault.Modules.Tools.Views;

public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
        RollCanvas.SeekRequested += sec =>
        {
            if (DataContext is ToolsViewModel vm)
                vm.Mixer.SeekSeconds(sec);
        };
        RollCanvas.ScrubStateChanged += scrubbing =>
        {
            if (DataContext is ToolsViewModel vm)
                vm.Mixer.IsScrubbing = scrubbing;
        };
    }
}
