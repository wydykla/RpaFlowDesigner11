using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Services;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner;

/// <summary>
/// 统一「元素选择器 / 编辑器」窗口：融合元素树、属性、选择器编辑、元素库，
/// 并支持 AA / UI / JAVA / 网页 四种选择器引擎，F2 暂停、F4 切换引擎。
/// </summary>
public partial class ElementSelectorWindow : Window
{
    private readonly ElementSpyService _spy;
    private readonly ElementSelectorViewModel _vm;

    public ElementSelectorWindow(MainViewModel host, WebSelectorBridge bridge, ElementSpyService spy,
        ElementSelectorViewModel.SelectorEngine initialEngine = ElementSelectorViewModel.SelectorEngine.Ui)
    {
        InitializeComponent();
        _spy = spy;
        _vm = new ElementSelectorViewModel(_spy, bridge, host);
        if (initialEngine != ElementSelectorViewModel.SelectorEngine.Ui)
            _vm.SetEngine(initialEngine);
        DataContext = _vm;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
    }

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ElementNodeViewModel node)
            _vm.SelectNodeCommand.Execute(node);
    }

    private void EngineAa_Checked(object sender, RoutedEventArgs e) => _vm.SetEngine(ElementSelectorViewModel.SelectorEngine.Aa);
    private void EngineUi_Checked(object sender, RoutedEventArgs e) => _vm.SetEngine(ElementSelectorViewModel.SelectorEngine.Ui);
    private void EngineJava_Checked(object sender, RoutedEventArgs e) => _vm.SetEngine(ElementSelectorViewModel.SelectorEngine.Java);
    private void EngineWeb_Checked(object sender, RoutedEventArgs e) => _vm.SetEngine(ElementSelectorViewModel.SelectorEngine.Web);

    protected override void OnClosed(EventArgs e)
    {
        _spy.Stop();
        base.OnClosed(e);
    }
}
