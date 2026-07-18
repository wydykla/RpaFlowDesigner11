using System.Windows.Controls;
using System.Windows.Input;

namespace RpaFlowDesigner.Views;

public partial class ShortcutCheatSheetView : UserControl
{
    public ShortcutCheatSheetView()
    {
        InitializeComponent();
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.ShowShortcutCheatSheet = false;
        }
    }
}
