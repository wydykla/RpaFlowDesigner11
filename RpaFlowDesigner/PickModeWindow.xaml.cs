using System;
using System.Windows;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner;

/// <summary>
/// 拾取模式选择弹窗：点击属性面板的「拾取元素」后弹出，
/// 让用户当场选择网页拾取或桌面拾取。
/// </summary>
public partial class PickModeWindow : Window
{
    public PickModeWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
    }

    private void BtnWeb_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            var win = new ElementSelectorWindow(vm, vm.WebBridge, vm.ElementSpy,
                RpaFlowDesigner.ViewModels.ElementSelectorViewModel.SelectorEngine.Web)
            { Owner = Application.Current.MainWindow };
            win.Show();
        }
        Close();
    }

    private void BtnDesktop_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            var win = new ElementSelectorWindow(vm, vm.WebBridge, vm.ElementSpy,
                RpaFlowDesigner.ViewModels.ElementSelectorViewModel.SelectorEngine.Ui)
            { Owner = Application.Current.MainWindow };
            win.Show();
        }
        Close();
    }

    private void BtnEditor_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            var win = new ElementSelectorWindow(vm, vm.WebBridge, vm.ElementSpy,
                RpaFlowDesigner.ViewModels.ElementSelectorViewModel.SelectorEngine.Ui)
            { Owner = Application.Current.MainWindow };
            win.Show();
        }
        Close();
    }
}
