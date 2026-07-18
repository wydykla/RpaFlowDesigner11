using System.Collections.Generic;
using System.Windows.Automation;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>桌面捕捉/自动化所用的底层技术：UI Automation / MSAA(AA) / Java Access Bridge(JAVA)。</summary>
public enum DesktopEngineKind { Ui, Aa, Java }

/// <summary>
/// 统一的桌面元素抽象：屏蔽 UI Automation / MSAA(AA) / Java Access Bridge(JAVA) 三种底层技术差异，
/// 供捕捉、高亮、元素树、校验、执行共用。
/// </summary>
public abstract class DesktopElement
{
    public DesktopEngineKind Engine { get; }
    public IntPtr HWnd { get; protected set; }
    public string Name { get; protected set; } = "";
    public string ControlType { get; protected set; } = "Custom";
    public string ClassName { get; protected set; } = "";
    public string AutomationId { get; protected set; } = "";
    public RectInfo Rect { get; protected set; } = new();
    public string ProcessName { get; protected set; } = "";
    public string WindowTitle { get; protected set; } = "";

    public string Summary => string.IsNullOrWhiteSpace(Name) ? ControlType : $"{ControlType} '{Name}'";

    protected DesktopElement(DesktopEngineKind engine) { Engine = engine; }

    /// <summary>父级元素（无则 null）。</summary>
    public abstract DesktopElement? Parent { get; }
    /// <summary>直接子元素集合。</summary>
    public abstract List<DesktopElement> Children { get; }

    /// <summary>选择器定位键优先级：AutomationId &gt; Name &gt; ClassName。</summary>
    public (string keyType, string keyValue) PrimaryKey()
    {
        if (!string.IsNullOrWhiteSpace(AutomationId)) return ("automationid", AutomationId);
        if (!string.IsNullOrWhiteSpace(Name)) return ("name", Name);
        return ("classname", ClassName);
    }

    /// <summary>生成原生选择器（aa://、java://、desktop://）。</summary>
    public string BuildSelector(string? forceKey = null)
    {
        var (kt, kv) = forceKey switch
        {
            "automationid" => ("automationid", AutomationId),
            "name" => ("name", Name),
            "classname" => ("classname", ClassName),
            _ => PrimaryKey()
        };
        var scheme = Engine switch
        {
            DesktopEngineKind.Aa => "aa",
            DesktopEngineKind.Java => "java",
            _ => "desktop"
        };
        var esc = kv.Replace("\\", "\\\\").Replace("]", "\\]");
        return $"{scheme}://{ControlType}[{kt}={esc}]";
    }
}

/// <summary>UI Automation 元素封装（.NET 原生 AutomationElement）。</summary>
public class UiElement : DesktopElement
{
    public AutomationElement Element { get; }

    public UiElement(AutomationElement el) : base(DesktopEngineKind.Ui)
    {
        Element = el;
        try
        {
            HWnd = el.Current.NativeWindowHandle;
            Name = el.Current.Name ?? "";
            ClassName = el.Current.ClassName ?? "";
            AutomationId = el.Current.AutomationId ?? "";
            var ctl = el.Current.ControlType?.ProgrammaticName ?? "ControlType.Custom";
            ControlType = ctl.StartsWith("ControlType.") ? ctl["ControlType.".Length..] : ctl;
            var r = el.Current.BoundingRectangle;
            Rect = new RectInfo(r.X, r.Y, r.Width, r.Height);
            if (el.Current.ProcessId > 0)
            {
                try { ProcessName = System.Diagnostics.Process.GetProcessById(el.Current.ProcessId).ProcessName; }
                catch { /* 忽略 */ }
            }
            WindowTitle = ElementSpyService.FindWindowTitle(el);
        }
        catch { /* 元素失效，保留默认值 */ }
    }

    public override DesktopElement? Parent
    {
        get
        {
            try
            {
                var p = TreeWalker.RawViewWalker.GetParent(Element);
                if (p == null || p == AutomationElement.RootElement) return null;
                return new UiElement(p);
            }
            catch { return null; }
        }
    }

    public override List<DesktopElement> Children
    {
        get
        {
            var list = new List<DesktopElement>();
            try
            {
                var w = TreeWalker.RawViewWalker;
                for (var c = w.GetFirstChild(Element); c != null && c != AutomationElement.RootElement; c = w.GetNextSibling(c))
                    list.Add(new UiElement(c));
            }
            catch { /* 忽略 */ }
            return list;
        }
    }
}
