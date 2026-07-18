using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Services;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner;

/// <summary>
/// 应用内元素编辑器窗口：基于 Windows UI Automation 实时捕捉桌面 UI 元素，
/// 支持元素树浏览、属性查看、选择器编辑与元素库管理。不依赖任何浏览器插件。
/// </summary>
public partial class ElementEditorWindow : Window
{
    private readonly ElementSpyService _spy;
    private readonly ElementEditorViewModel _vm;

    public ElementEditorWindow(MainViewModel host)
    {
        InitializeComponent();
        _spy = new ElementSpyService();
        _vm = new ElementEditorViewModel(_spy, host);
        DataContext = _vm;
    }

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ElementNodeViewModel node)
            _vm.SelectNodeCommand.Execute(node);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        _spy.Stop();
        base.OnClosed(e);
    }
}
