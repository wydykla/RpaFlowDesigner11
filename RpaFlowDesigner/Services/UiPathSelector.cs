using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// UiPath 风格「描述式选择器」的生成与还原。
/// 生成形如：
///   &lt;html app='msedge.exe' title='Encoder (70×32)' /&gt;
///   &lt;webctrl tag='IMG' class='logo' src='...' /&gt;
/// 该格式便于人读、便于跨工具移植；运行时再还原为浏览器扩展可执行的 CSS 选择器。
/// </summary>
public static class UiPathSelector
{
    /// <summary>判断字符串是否为 UiPath 风格的描述式选择器。</summary>
    public static bool IsUiPathSelector(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.TrimStart();
        return t.StartsWith("<html", System.StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("<webctrl", System.StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("<ui", System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>是否为「网页」UiPath 选择器（含 &lt;webctrl）。</summary>
    public static bool IsWebUiPathSelector(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        return s.Contains("<webctrl", System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>是否为「桌面」UiPath 选择器（含 &lt;ui）。</summary>
    public static bool IsDesktopUiPathSelector(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        return Regex.IsMatch(s, @"<ui\b", RegexOptions.IgnoreCase);
    }

    /// <summary>由网页捕获元素生成 UiPath 风格的网页选择器。</summary>
    public static string BuildWebSelector(CapturedWebElement el)
    {
        var sb = new StringBuilder();
        var app = DeriveApp(el.PageUrl);
        var title = Escape(el.PageTitle);
        sb.Append($"<html app='{app}' title='{title}' />");
        sb.AppendLine();

        var attrs = BuildWebCtrlAttributes(el);
        sb.Append("<webctrl " + string.Join(" ", attrs) + " />");
        return sb.ToString();
    }

    private static string DeriveApp(string pageUrl)
    {
        if (string.IsNullOrWhiteSpace(pageUrl)) return "msedge.exe";
        if (pageUrl.StartsWith("edge:", System.StringComparison.OrdinalIgnoreCase)) return "msedge.exe";
        if (pageUrl.StartsWith("chrome:", System.StringComparison.OrdinalIgnoreCase)) return "chrome.exe";
        if (pageUrl.StartsWith("firefox:", System.StringComparison.OrdinalIgnoreCase)) return "firefox.exe";
        return "msedge.exe";
    }

    private static List<string> BuildWebCtrlAttributes(CapturedWebElement el)
    {
        var result = new List<string>();
        result.Add($"tag='{el.Tag.ToUpperInvariant()}'");

        bool hasLocator = false;

        if (!string.IsNullOrWhiteSpace(el.Id))
        {
            result.Add($"id='{Escape(el.Id)}'");
            hasLocator = true;
        }
        if (!string.IsNullOrWhiteSpace(el.ClassName))
        {
            var cls = string.Join(" ", el.ClassName.Split(' ', System.StringSplitOptions.RemoveEmptyEntries).Take(3));
            result.Add($"class='{Escape(cls)}'");
            hasLocator = true;
        }

        var tag = el.Tag.ToLowerInvariant();
        if (el.Attributes != null)
        {
            if (el.Attributes.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name))
            {
                result.Add($"name='{Escape(name)}'");
                hasLocator = true;
            }
            if (tag is "img" or "image"
                && el.Attributes.TryGetValue("src", out var src) && !string.IsNullOrWhiteSpace(src))
            {
                result.Add($"src='{Escape(Truncate(src, 80))}'");
                hasLocator = true;
            }
            if (tag == "a"
                && el.Attributes.TryGetValue("href", out var href) && !string.IsNullOrWhiteSpace(href))
            {
                result.Add($"href='{Escape(Truncate(href, 80))}'");
                hasLocator = true;
            }
            if (el.Attributes.TryGetValue("type", out var type) && !string.IsNullOrWhiteSpace(type))
            {
                result.Add($"type='{Escape(type)}'");
                hasLocator = true;
            }
            if (el.Attributes.TryGetValue("role", out var role) && !string.IsNullOrWhiteSpace(role))
            {
                result.Add($"role='{Escape(role)}'");
                hasLocator = true;
            }
        }

        // 始终内嵌扩展捕获时生成的原始 CSS（最可靠）：运行时 ToCss 会优先使用它，
        // 避免「元素有 id/class 时丢弃原始 CSS、改用更严格的 tag#id.class[...] 拼装」
        // 导致在真实页面上匹配不到（表现为「校验/高亮 0 个匹配」）。
        // 该原始 CSS 由 picker 在真实 DOM 上为被捕获元素生成，按构造保证可匹配。
        if (!string.IsNullOrWhiteSpace(el.CssSelector))
            result.Add($"css='{Escape(el.CssSelector)}'");

        // 没有任何可定位属性时，退化用文本辅助（仅展示，运行时还原会忽略文本）。
        if (!hasLocator && !string.IsNullOrWhiteSpace(el.Text))
            result.Add($"text='{Escape(Truncate(el.Text, 40))}'");

        return result;
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("'", "''");

    /// <summary>将 UiPath 风格的描述式选择器还原为浏览器扩展可执行的 CSS 选择器或 XPath。</summary>
    /// <remarks>
    /// 支持完整层级：选择器里可以出现任意多个 &lt;webctrl&gt;（父子/后代链），以及顶部的
    /// &lt;html app='...' title='...' /&gt;（描述浏览器窗口，仅作元信息 / 校验提示，不参与 DOM 定位）。
    /// 只要任一 webctrl 含文本类属性（aaname/text/innertext），整体改用 XPath（用 // 后代轴串联各层），
    /// 否则退化为 CSS 后代链（tag#id.class 以空格分隔）。
    /// </remarks>
    public static string ToCss(string uiPathSelector)
    {
        var webctrls = ParseAllWebCtrls(uiPathSelector);
        if (webctrls.Count == 0) return uiPathSelector;

        // 内嵌的原始 css 优先（最可靠）：仅当「目标（最后一个）webctrl」自带 css 时直接使用。
        var target = webctrls[^1];
        if (target.TryGetValue("css", out var rawCss) && !string.IsNullOrWhiteSpace(rawCss))
            return rawCss;

        // 任一 webctrl 含文本类属性（aaname / text / innertext）或序数属性（idx）时改用 XPath：
        // 文本无法用 CSS 表达，idx（取第 N 个匹配）用 XPath 位置谓词 [N] 最稳妥。
        if (AnyTextAttr(webctrls) || AnyIdxAttr(webctrls))
            return ToXPath(webctrls);

        // 退化：拼装 CSS 后代链（各 webctrl 以空格分隔，表示后代关系）
        var steps = webctrls.Select(BuildCssStep).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var css = string.Join(" ", steps);
        return string.IsNullOrWhiteSpace(css) ? uiPathSelector : css;
    }

    /// <summary>提取选择器里全部 &lt;webctrl … /&gt;（按出现顺序，即 UiPath 的祖先→后代层级）。</summary>
    private static List<Dictionary<string, string>> ParseAllWebCtrls(string selector)
    {
        var list = new List<Dictionary<string, string>>();
        foreach (Match m in Regex.Matches(selector, @"<webctrl\b([^>]*)/>",
                     RegexOptions.IgnoreCase | RegexOptions.Singleline))
            list.Add(ParseAttrs(m.Groups[1].Value));
        return list;
    }

    /// <summary>提取顶部 &lt;html … /&gt; 的元信息（app / title），用于校验时与当前页面核对。</summary>
    public static (string App, string Title) ParseHtmlMeta(string selector)
    {
        var m = Regex.Match(selector, @"<html\b([^>]*)/>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return ("", "");
        var attrs = ParseAttrs(m.Groups[1].Value);
        return (attrs.TryGetValue("app", out var a) ? a : "",
                attrs.TryGetValue("title", out var t) ? t : "");
    }

    /// <summary>按单个 webctrl 的属性拼一段 CSS（不含文本类属性）。</summary>
    private static string? BuildCssStep(Dictionary<string, string> attrs)
    {
        var sb = new StringBuilder();
        if (attrs.TryGetValue("tag", out var tag) && !string.IsNullOrWhiteSpace(tag))
            sb.Append(tag.ToLowerInvariant());
        else
            sb.Append('*');

        if (attrs.TryGetValue("id", out var id) && !string.IsNullOrWhiteSpace(id))
            sb.Append('#').Append(CssEscape(id));

        if (attrs.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls))
            foreach (var c in cls.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
                sb.Append('.').Append(CssEscape(c));

        foreach (var key in new[] { "name", "src", "href", "type", "role", "title", "alt" })
        {
            if (attrs.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                sb.Append($"[{key}*='{val.Replace("'", "\\'")}']");
        }
        return sb.ToString();
    }

    private static Dictionary<string, string> ParseAttrs(string block)
    {
        var dict = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(block, @"(\w+)\s*=\s*'([^']*)'|(\w+)\s*=\s*""([^""]*)"""))
        {
            var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value;
            var val = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value;
            dict[key] = val.Replace("''", "'");
        }
        return dict;
    }

    private static string CssEscape(string s)
        => Regex.Replace(s, @"([^a-zA-Z0-9_-])", m => "\\" + m.Value);

    /// <summary>
    /// 将一组有序的 webctrl 属性还原为 XPath（用于含文本类属性或需要多层级定位的场景）。
    /// 各 webctrl 之间以 // 后代轴串联，因此支持「父容器 + 子元素 + 文本」任意组合定位。
    /// 文本类属性（aaname/text/innertext）按元素文本包含匹配；其余属性按 @attr 处理。
    /// </summary>
    private static string ToXPath(List<Dictionary<string, string>> webctrls)
    {
        var steps = new List<string>();
        foreach (var attrs in webctrls)
        {
            var tag = attrs.TryGetValue("tag", out var t) && !string.IsNullOrWhiteSpace(t)
                ? t.ToLowerInvariant() : "*";

            var conds = new List<string>();
            if (attrs.TryGetValue("id", out var id) && !string.IsNullOrWhiteSpace(id))
                conds.Add($"@id={XPathLit(id)}");
            if (attrs.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls))
            {
                foreach (var c in cls.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
                    conds.Add($"contains(concat(' ',normalize-space(@class),' '),{XPathLit(" " + c + " ")})");
            }
            foreach (var key in new[] { "name", "src", "href", "type", "role", "title", "alt" })
            {
                if (attrs.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                    conds.Add($"@{key}={XPathLit(val)}");
            }
            // 任意未显式处理的属性也尽量按 @attr 参与定位（兜底，覆盖用户自定义的其它属性）
            foreach (var kv in attrs)
            {
                var k = kv.Key.ToLowerInvariant();
                if (k is "tag" or "id" or "class" or "css" or "name" or "src" or "href"
                    or "type" or "role" or "title" or "alt" or "aaname" or "text" or "innertext" or "idx")
                    continue;
                if (!string.IsNullOrWhiteSpace(kv.Value))
                    conds.Add($"@{kv.Key}={XPathLit(kv.Value)}");
            }
            // 文本类属性：aaname / text / innertext → 按元素文本包含匹配
            foreach (var k in new[] { "aaname", "text", "innertext" })
            {
                if (attrs.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v))
                    conds.Add($"contains(normalize-space(.),{XPathLit(v)})");
            }

            var step = tag + (conds.Count > 0 ? "[" + string.Join(" and ", conds) + "]" : "");
            steps.Add(step);
        }

        var xpath = "//" + string.Join("//", steps);
        // idx：取「所有匹配该选择器的元素」中的第 N 个（UiPath 1 基全局序数）。
        // 必须用全局位置谓词 (xpath)[N]，而非各步内部的 [N]（后者是「每个父节点下的第 N 个」，语义不同）。
        if (AnyIdxAttr(webctrls))
        {
            var target = webctrls[^1];
            if (target.TryGetValue("idx", out var idxStr)
                && int.TryParse(idxStr, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var idxN)
                && idxN >= 1)
                xpath = $"({xpath})[{idxN}]";
        }
        return xpath;
    }

    private static bool HasTextAttr(Dictionary<string, string> attrs)
    {
        foreach (var k in new[] { "aaname", "text", "innertext" })
            if (attrs.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v))
                return true;
        return false;
    }

    private static bool AnyTextAttr(List<Dictionary<string, string>> webctrls)
    {
        foreach (var w in webctrls)
            if (HasTextAttr(w)) return true;
        return false;
    }

    private static bool AnyIdxAttr(List<Dictionary<string, string>> webctrls)
    {
        foreach (var w in webctrls)
            if (w.TryGetValue("idx", out var v) && !string.IsNullOrWhiteSpace(v))
                return true;
        return false;
    }

    /// <summary>生成 XPath 字符串字面量，正确处理单引号（用 concat 拼接）。</summary>
    private static string XPathLit(string s)
    {
        if (!s.Contains("'")) return "'" + s + "'";
        var parts = s.Split('\'');
        return "concat('" + string.Join("', \"'\", '", parts) + "')";
    }

    // ==================== 桌面（UI Automation）UiPath 风格 ====================

    /// <summary>
    /// 由桌面捕获快照生成 UiPath 风格的桌面选择器，例如：
    ///   &lt;html app='notepad.exe' title='无标题 - 记事本' /&gt;
    ///   &lt;ui ctrl='Button' automationid='15' name='确定' /&gt;
    /// </summary>
    public static string BuildDesktopSelector(UiElementSnapshot snap, string keyType)
        => BuildDesktopSelector(snap.ControlType, snap.AutomationId, snap.ClassName,
            snap.Name, snap.ProcessName, snap.WindowTitle, keyType);

    /// <summary>由结构化字段生成桌面 UiPath 选择器（便于非快照场景复用）。</summary>
    public static string BuildDesktopSelector(string controlType, string? automationId,
        string? className, string? name, string? processName, string? windowTitle, string keyType)
    {
        var app = string.IsNullOrWhiteSpace(processName) ? "" : processName + ".exe";
        var sb = new StringBuilder();
        sb.Append($"<html app='{Escape(app)}' title='{Escape(windowTitle ?? "")}' />");
        sb.AppendLine();

        var attrs = new List<string> { $"ctrl='{Escape(controlType)}'" };
        var primary = keyType switch
        {
            "automationid" => ("automationid", automationId),
            "name" => ("name", name),
            "classname" => ("class", className),
            _ => ("name", name)
        };
        if (!string.IsNullOrWhiteSpace(primary.Item2))
            attrs.Add($"{primary.Item1}='{Escape(primary.Item2)}'");

        // 额外补充可读/可定位属性
        if (primary.Item1 != "automationid" && !string.IsNullOrWhiteSpace(automationId))
            attrs.Add($"automationid='{Escape(automationId)}'");
        if (primary.Item1 != "name" && !string.IsNullOrWhiteSpace(name))
            attrs.Add($"name='{Escape(name)}'");
        if (primary.Item1 != "class" && !string.IsNullOrWhiteSpace(className))
            attrs.Add($"class='{Escape(className)}'");

        sb.Append("<ui " + string.Join(" ", attrs) + " />");
        return sb.ToString();
    }

    /// <summary>将 UiPath 风格的桌面选择器还原为内部 desktop:// 选择器，供执行引擎消费。</summary>
    public static string ToDesktopSelector(string uiPathSelector)
    {
        var match = Regex.Match(uiPathSelector, @"<ui\b([^>]*)/>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!match.Success) return uiPathSelector;

        var attrs = ParseAttrs(match.Groups[1].Value);
        var ctl = attrs.TryGetValue("ctrl", out var c) ? c : "";

        string keyType, keyVal;
        if (attrs.TryGetValue("automationid", out var aid) && !string.IsNullOrWhiteSpace(aid))
        {
            keyType = "automationid"; keyVal = aid;
        }
        else if (attrs.TryGetValue("name", out var nm) && !string.IsNullOrWhiteSpace(nm))
        {
            keyType = "name"; keyVal = nm;
        }
        else if (attrs.TryGetValue("class", out var cls) && !string.IsNullOrWhiteSpace(cls))
        {
            keyType = "classname"; keyVal = cls;
        }
        else
            return uiPathSelector;

        // 还原为 desktop://{ctl}[keyType=value]，需对 \ 与 ] 转义以匹配引擎解析
        var esc = keyVal.Replace("\\", "\\\\").Replace("]", "\\]");
        return $"desktop://{ctl}[{keyType}={esc}]";
    }
}
