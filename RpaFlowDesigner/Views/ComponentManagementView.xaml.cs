using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class ComponentManagementView : UserControl
{
    public ComponentManagementView()
    {
        InitializeComponent();
    }

    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ViewModels.ProjectListItem item
            && DataContext is ComponentManagementViewModel vm)
        {
            vm.SelectedProject = item;
            vm.OpenSelectedCommand?.Execute(null);
        }
    }
}
