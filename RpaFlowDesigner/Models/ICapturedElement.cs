namespace RpaFlowDesigner.Models;

/// <summary>捕获到的可定位元素（网页或桌面），供选择器回写统一使用</summary>
public interface ICapturedElement
{
    /// <summary>最优先使用的选择器字符串</summary>
    string BestSelector { get; }
    /// <summary>用于属性面板展示的简短描述</summary>
    string Summary { get; }
    /// <summary>元素文本（可为空）</summary>
    string Text { get; }
}
