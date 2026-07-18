using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class PropertyPanelView : UserControl
{
    public PropertyPanelView()
    {
        InitializeComponent();
    }

    // 点击参数分组标题时折叠/展开
    private void GroupHeader_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ParamGroupViewModel group)
        {
            group.IsExpanded = !group.IsExpanded;
        }
    }
}
