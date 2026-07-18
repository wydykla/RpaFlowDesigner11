using System;
using System.Windows;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner;

/// <summary>
/// 网页元素捕捉窗口（插件版）：在用户本地已打开的浏览器页面上，通过浏览器扩展（插件）捕捉元素，
/// 不内嵌任何浏览器。扩展经 WebSelectorBridge 把元素回传，本窗口负责展示与应用。
/// </summary>
public partial class WebElementEditorWindow : Window
{
    private readonly WebElementCaptureViewModel _vm;

    public WebElementEditorWindow(MainViewModel host)
    {
        InitializeComponent();
        _vm = new WebElementCaptureViewModel(host, host.WebBridge);
        DataContext = _vm;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBarHelper.ApplyDarkTitleBar(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        // ViewModel 仅订阅事件，无需要显式释放；窗口关闭即结束捕捉预览。
        base.OnClosed(e);
    }
}
