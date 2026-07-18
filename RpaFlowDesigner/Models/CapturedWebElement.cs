using System.Text.Json.Serialization;

namespace RpaFlowDesigner.Models;

/// <summary>由网页元素选择器（浏览器扩展）捕获的元素信息</summary>
public class CapturedWebElement : ICapturedElement
{
    public string Tag { get; set; } = string.Empty;
    public string? Id { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string XPath { get; set; } = string.Empty;
    public string CssSelector { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string InnerText { get; set; } = string.Empty;
    public string PageUrl { get; set; } = string.Empty;
    public string PageTitle { get; set; } = string.Empty;

    [JsonPropertyName("rect")]
    public Dictionary<string, object>? Rect { get; set; }

    [JsonPropertyName("attributes")]
    public Dictionary<string, string>? Attributes { get; set; }

    /// <summary>最优先使用的选择器：优先 CSS，其次 XPath</summary>
    [JsonIgnore]
    public string BestSelector => !string.IsNullOrWhiteSpace(CssSelector) ? CssSelector : XPath;

    /// <summary>用于属性面板展示的简短描述，例如 button#submit</summary>
    [JsonIgnore]
    public string Summary
    {
        get
        {
            var idPart = !string.IsNullOrWhiteSpace(Id) ? $"#{Id}" : "";
            var cls = string.IsNullOrWhiteSpace(ClassName)
                ? ""
                : "." + string.Join(".", ClassName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2));
            return $"<{Tag}{idPart}{cls}>";
        }
    }
}
