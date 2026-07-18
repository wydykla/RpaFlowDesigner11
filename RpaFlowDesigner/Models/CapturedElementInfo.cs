using System;

namespace RpaFlowDesigner.Models;

/// <summary>
/// 元素库中保存的元素信息（可序列化，随项目持久化）。
/// 代表一次「应用内元素捕捉」得到的可定位 UI 元素。
/// </summary>
public class CapturedElementInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    /// <summary>用户在元素库中给元素起的名字</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>生成的选择器字符串，如 desktop://Button[automationid=btn1]</summary>
    public string Selector { get; set; } = string.Empty;
    /// <summary>控件类型，如 Button / Edit / Window</summary>
    public string ControlType { get; set; } = string.Empty;
    public string AutomationId { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    /// <summary>元素的 Name 属性</summary>
    public string ElementName { get; set; } = string.Empty;
    /// <summary>所属进程名</summary>
    public string ProcessName { get; set; } = string.Empty;
    /// <summary>简短描述，如 Button '确定'</summary>
    public string Summary { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
