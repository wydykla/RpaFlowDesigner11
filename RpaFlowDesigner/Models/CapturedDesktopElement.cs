namespace RpaFlowDesigner.Models;

/// <summary>由桌面 UI 组件拾取器（UI Automation）捕获的元素信息</summary>
public class CapturedDesktopElement : ICapturedElement
{
    public string BestSelector { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}
