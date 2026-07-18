using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>桌面自动化命令的执行结果</summary>
public class DesktopExecutionResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string? Output { get; init; }
}

/// <summary>
/// 桌面 UI 组件执行引擎：消费 <c>desktop://控件类型[键=值]</c> 选择器，
/// 通过 Windows UI Automation 定位桌面程序的真实控件并执行点击 / 输入 / 激活 / 关闭 / 取信息。
/// </summary>
public class DesktopAutomationEngine
{
    private static readonly Regex SelectorRegex =
        new(@"^(?:aa|java|desktop)://([^\[]+)\[([^=]+)=(.*)\]$", RegexOptions.IgnoreCase);

    /// <summary>最近一次捕获的桌面元素（供空选择器自动回填，仅本次执行使用）</summary>
    public ICapturedElement? LastCapturedElement { get; set; }

    /// <summary>执行一个桌面命令。</summary>
    /// <param name="commandName">内部命令名，如 ClickWindow</param>
    /// <param name="parameters">节点参数（Name -> Value）</param>
    /// <param name="variables">流程变量上下文，用于解析 {变量} 占位符</param>
    public DesktopExecutionResult Execute(string commandName,
        IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        // 空选择器自动回填最近捕获（仅本次执行使用，不改写节点参数）
        string autoFillNote = "";
        var rawSelector = parameters.TryGetValue("Selector", out var s) ? s ?? "" : "";
        if (string.IsNullOrWhiteSpace(rawSelector) && LastCapturedElement != null
            && !string.IsNullOrWhiteSpace(LastCapturedElement.BestSelector))
        {
            rawSelector = LastCapturedElement.BestSelector;
            parameters = new Dictionary<string, string>(parameters) { ["Selector"] = rawSelector };
            autoFillNote = "（已自动使用最近捕获的选择器）";
        }

        string Sel(string n) => Resolve(parameters.TryGetValue(n, out var v) ? v ?? "" : "", variables);

        try
        {
            var result = commandName switch
            {
                "ClickWindow" => Click(Sel("Selector"), Sel("WindowTitle"), Sel("X"), Sel("Y")),
                "SendKeys" => SendKeys(Sel("Selector"), Sel("WindowTitle"), Sel("Keys")),
                "GetWindowInfo" => GetInfo(Sel("Selector"), Sel("WindowTitle")),
                "ActivateWindow" => Activate(Sel("Selector"), Sel("WindowTitle")),
                "CloseWindow" => Close(Sel("Selector"), Sel("WindowTitle")),
                _ => Fail($"未实现的桌面命令: {commandName}")
            };
            if (!string.IsNullOrEmpty(autoFillNote) && result.Success)
                result = new DesktopExecutionResult { Success = result.Success, Message = result.Message + autoFillNote, Output = result.Output };
            return result;
        }
        catch (ElementNotAvailableException ex)
        {
            return Fail($"目标组件已失效: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Fail($"执行 {commandName} 出错: {ex.Message}");
        }
    }

    // ===================== 各命令实现 =====================

    private DesktopExecutionResult Click(string selector, string windowTitle, string xStr, string yStr)
    {
        var el = FindElement(selector, windowTitle);
        if (el == null) return Fail("未找到目标组件/窗口（请检查选择器或窗口标题）");

        BringToFront(el);

        // UI 元素优先使用原生 Invoke 模式（按钮等），最稳定
        if (el is UiElement ui && ui.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invokeObj)
            && invokeObj is InvokePattern invoke)
        {
            invoke.Invoke();
            return Ok($"已点击（Invoke）: {Describe(el)}");
        }

        // 否则用鼠标点击控件中心（AA/JAVA 元素或无法 Invoke 的 UI 元素）
        var r = el.Rect;
        if (r.Width <= 0 || r.Height <= 0)
            return Fail("目标组件无有效位置，无法点击");

        int cx = (int)(r.X + r.Width / 2);
        int cy = (int)(r.Y + r.Height / 2);
        MouseInput.Click(cx, cy);
        return Ok($"已鼠标点击坐标 ({cx},{cy}): {Describe(el)}");
    }

    private DesktopExecutionResult SendKeys(string selector, string windowTitle, string keys)
    {
        var el = FindElement(selector, windowTitle);
        if (el == null) return Fail("未找到目标组件/窗口");

        BringToFront(el);
        if (el is UiElement ui) { try { ui.Element.SetFocus(); } catch { /* 某些控件不可聚焦，忽略 */ } }

        if (string.IsNullOrEmpty(keys))
            return Ok("按键序列为空，已跳过");

        KeyboardInput.Send(keys);
        return Ok($"已向 {Describe(el)} 发送按键: {keys}");
    }

    private DesktopExecutionResult GetInfo(string selector, string windowTitle)
    {
        var el = FindElement(selector, windowTitle);
        if (el == null) return Fail("未找到目标组件/窗口");

        var r = el.Rect;
        var info = $"名称={el.Name}; 类型={el.ControlType}; 类={el.ClassName}; " +
                   $"AutomationId={el.AutomationId}; 坐标=({r.X:0},{r.Y:0}) 大小={r.Width:0}x{r.Height:0}";
        return new DesktopExecutionResult { Success = true, Message = "窗口信息: " + info, Output = info };
    }

    private DesktopExecutionResult Activate(string selector, string windowTitle)
    {
        var el = FindElement(selector, windowTitle);
        if (el == null) return Fail("未找到目标窗口");
        BringToFront(el);
        return Ok($"已激活窗口: {el.Name}");
    }

    private DesktopExecutionResult Close(string selector, string windowTitle)
    {
        var el = FindElement(selector, windowTitle);
        if (el == null) return Fail("未找到目标窗口");

        if (el is UiElement ui && ui.Element.TryGetCurrentPattern(WindowPattern.Pattern, out var wpObj) && wpObj is WindowPattern wp)
        {
            wp.Close();
            return Ok($"已关闭窗口: {el.Name}");
        }

        var hwnd = el.HWnd;
        if (hwnd == IntPtr.Zero && el is UiElement u2) hwnd = u2.Element.Current.NativeWindowHandle;
        if (hwnd != IntPtr.Zero)
        {
            PostMessage(hwnd, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero);
            return Ok($"已发送关闭消息: {el.Name}");
        }
        return Fail("无法关闭目标窗口");
    }

    // ===================== 定位逻辑 =====================

    /// <summary>供编辑器「校验 / 高亮」使用：返回选择器命中的所有元素（最多取前若干，避免整树遍历过慢）。</summary>
    public List<AutomationElement> FindAll(string selector) => FindElements(selector);

    /// <summary>供编辑器高亮使用：返回选择器命中的首个元素（UIA 路径，向后兼容）。</summary>
    public AutomationElement? FindFirst(string selector)
    {
        var list = FindElements(selector);
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>供编辑器「校验 / 高亮」使用：按选择器方案路由（UI→UIA，AA→MSAA，JAVA→JAB），返回统一桌面元素。</summary>
    public List<DesktopElement> FindAllElements(string selector) => FindElementsBySelector(selector);

    /// <summary>供编辑器高亮使用：返回选择器命中的首个统一桌面元素。</summary>
    public DesktopElement? FindFirstElement(string selector)
    {
        var list = FindElementsBySelector(selector);
        return list.Count > 0 ? list[0] : null;
    }

    private List<DesktopElement> FindElementsBySelector(string selector)
    {
        var sel = (selector ?? "").Trim();
        if (sel.StartsWith("aa://", StringComparison.OrdinalIgnoreCase))
            return MsaaFind(sel);
        if (sel.StartsWith("java://", StringComparison.OrdinalIgnoreCase))
            return JavaFind(sel);
        // UI 路径：desktop:// 或 UiPath <ui>
        var uiList = FindElements(sel);
        return uiList.ConvertAll(e => (DesktopElement)new UiElement(e));
    }

    private static List<DesktopElement> MsaaFind(string selector)
    {
        var m = SelectorRegex.Match(selector);
        if (!m.Success) return new List<DesktopElement>();
        var ctl = m.Groups[1].Value.Trim();
        var key = m.Groups[2].Value.Trim().ToLowerInvariant();
        var rawVal = UnescapeSelector(m.Groups[3].Value.Trim());
        var conds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [key] = rawVal };
        return MsaaEngine.FindAll(ctl, conds, null).ConvertAll(e => (DesktopElement)e);
    }

    private static List<DesktopElement> JavaFind(string selector)
    {
        var m = SelectorRegex.Match(selector);
        if (!m.Success) return new List<DesktopElement>();
        var ctl = m.Groups[1].Value.Trim();
        var key = m.Groups[2].Value.Trim().ToLowerInvariant();
        var rawVal = UnescapeSelector(m.Groups[3].Value.Trim());
        var conds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [key] = rawVal };
        return JavaEngine.FindAll(ctl, conds, null).ConvertAll(e => (DesktopElement)e);
    }

    private static string UnescapeSelector(string v)
        => v.Replace("\\\\", "\\").Replace("\\]", "]");

    private DesktopElement? FindElement(string? selector, string? windowTitle)
    {
        if (!string.IsNullOrWhiteSpace(selector))
        {
            var list = FindElementsBySelector(selector!);
            if (list.Count > 0) return list[0];
        }
        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            var w = FindWindowByTitle(windowTitle!);
            return w == null ? null : new UiElement(w);
        }
        return null;
    }

    /// <summary>
    /// 把任意桌面选择器（aa://、java://、desktop:// 原生格式，或 UiPath 风格的
    /// &lt;html .../&gt;&lt;ui .../&gt;）还原为一组匹配元素。
    /// 多属性（automationid / name / class）按 AND 组合，并可选按 &lt;html title&gt; 或顶层窗口标题限定范围，
    /// 命中多个时可用 idx 取第 N 个（1 基），与影刀 / UiPath 行为一致。
    /// </summary>
    private List<AutomationElement> FindElements(string selector)
    {
        var sel = selector.Trim();
        if (UiPathSelector.IsDesktopUiPathSelector(sel))
            return FindByUiPath(sel);

        var m = SelectorRegex.Match(sel);
        if (!m.Success) return new List<AutomationElement>();

        var ctl = m.Groups[1].Value.Trim();
        var key = m.Groups[2].Value.Trim().ToLowerInvariant();
        var rawVal = m.Groups[3].Value.Trim()
            .Replace("\\]", "]")
            .Replace("\\\\", "\\");

        var conds = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase) { [key] = rawVal };
        return FindByConditions(ctl, conds, null);
    }

    /// <summary>解析 UiPath 风格桌面选择器 &lt;ui .../&gt;，支持多属性 + 控件类型 + 窗口标题限定 + idx。</summary>
    private static List<AutomationElement> FindByUiPath(string selector)
    {
        var uiMatch = Regex.Match(selector, @"<ui\b([^>]*)/>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!uiMatch.Success) return new List<AutomationElement>();

        var attrs = ParseAttrs(uiMatch.Groups[1].Value);
        var ctl = attrs.TryGetValue("ctrl", out var c) ? c.Trim() : "";

        var conds = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[] { "automationid", "name", "class" })
            if (attrs.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v))
                conds[k] = v;

        // 窗口标题限定：来自 <html title='...'>
        string? windowTitle = null;
        var (_, title) = UiPathSelector.ParseHtmlMeta(selector);
        if (!string.IsNullOrWhiteSpace(title)) windowTitle = title;

        var list = FindByConditions(ctl, conds, windowTitle);

        // idx：取全部匹配中的第 N 个（UiPath 1 基全局序数）
        if (attrs.TryGetValue("idx", out var idxStr)
            && int.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idxN)
            && idxN >= 1 && idxN <= list.Count)
            return new List<AutomationElement> { list[idxN - 1] };

        return list;
    }

    /// <summary>按属性条件 AND 组合查找，并在指定控件类型 / 窗口范围内过滤。</summary>
    private static List<AutomationElement> FindByConditions(
        string ctl, Dictionary<string, string> conds, string? windowTitle)
    {
        if (conds.Count == 0 && string.IsNullOrWhiteSpace(ctl))
            return new List<AutomationElement>();

        var conditions = new List<System.Windows.Automation.Condition>();
        foreach (var kv in conds)
        {
            var prop = kv.Key.ToLowerInvariant() switch
            {
                "automationid" => AutomationElement.AutomationIdProperty,
                "class" => AutomationElement.ClassNameProperty,
                _ => AutomationElement.NameProperty
            };
            conditions.Add(new PropertyCondition(prop, kv.Value, PropertyConditionFlags.IgnoreCase));
        }
        System.Windows.Automation.Condition cond = conditions.Count == 1 ? conditions[0] : new AndCondition(conditions.ToArray());

        // 先按窗口标题缩小范围（命中更精准，避免自动化 id 重名导致选错窗口）
        AutomationElement scope = AutomationElement.RootElement;
        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            var w = FindWindowByTitle(windowTitle!);
            if (w != null) scope = w;
        }

        var result = new List<AutomationElement>();
        try
        {
            var all = scope.FindAll(TreeScope.Subtree, cond);
            foreach (AutomationElement el in all)
            {
                if (!string.IsNullOrWhiteSpace(ctl))
                {
                    var prog = el.Current.ControlType?.ProgrammaticName ?? "";
                    if (prog != "ControlType." + ctl) continue;
                }
                result.Add(el);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DesktopAutomation] 查找失败: {ex.Message}");
        }
        return result;
    }

    private static Dictionary<string, string> ParseAttrs(string block)
    {
        var dict = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(block, @"(\w+)\s*=\s*'([^']*)'|(\w+)\s*=\s*""([^""]*)"""))
        {
            var key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value;
            var val = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value;
            dict[key] = val;
        }
        return dict;
    }

    private static AutomationElement? FindWindowByTitle(string title)
    {
        try
        {
            var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
            var all = AutomationElement.RootElement.FindAll(TreeScope.Children, cond);
            foreach (AutomationElement el in all)
            {
                var n = el.Current.Name ?? "";
                if (n.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
                    return el;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DesktopAutomation] 窗口查找失败: {ex.Message}");
        }
        return null;
    }

    private static void BringToFront(DesktopElement el)
    {
        try
        {
            var hwnd = el.HWnd;
            if (hwnd == IntPtr.Zero && el is UiElement ui) hwnd = ui.Element.Current.NativeWindowHandle;
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        }
        catch { /* 前台锁定策略可能拒绝，忽略 */ }
    }

    // ===================== 工具 =====================

    private static string Describe(DesktopElement el)
    {
        var name = el.Name;
        var ctl = el.ControlType ?? "element";
        return string.IsNullOrWhiteSpace(name) ? ctl : $"{ctl} '{name}'";
    }

    private static string Describe(AutomationElement el)
    {
        var name = el.Current.Name;
        var ctl = el.Current.ControlType?.LocalizedControlType ?? "element";
        return string.IsNullOrWhiteSpace(name) ? ctl : $"{ctl} '{name}'";
    }

    private static DesktopExecutionResult Ok(string msg) => new() { Success = true, Message = msg };
    private static DesktopExecutionResult Fail(string msg) => new() { Success = false, Message = msg };

    private static string Resolve(string raw, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrEmpty(raw) || variables == null) return raw;
        return Regex.Replace(raw, @"\{(\w+)\}", match =>
        {
            var name = match.Groups[1].Value;
            return variables.TryGetValue(name, out var v) && v != null ? v.ToString()! : match.Value;
        });
    }

    // ===================== P/Invoke =====================

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    /// <summary>鼠标输入：移动到指定屏幕坐标并左键点击（坐标为物理像素）</summary>
    private static class MouseInput
    {
        private const uint MouseEventfLeftdown = 0x0002;
        private const uint MouseEventfLeftup = 0x0004;

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, int dwExtraInfo);

        public static void Click(int x, int y)
        {
            SetCursorPos(x, y);
            mouse_event(MouseEventfLeftdown, x, y, 0, 0);
            mouse_event(MouseEventfLeftup, x, y, 0, 0);
        }
    }

    /// <summary>键盘输入：支持普通文本（含中文）、{Enter}/{Tab} 等特殊键，以及 ^Ctrl +Shift %Alt 修饰符</summary>
    private static class KeyboardInput
    {
        private const int InputKeyboard = 1;
        private const uint KeyeventfKeyup = 0x0002;
        private const uint KeyeventfUnicode = 0x0004;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern short VkKeyScan(char ch);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public INPUTUNION u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public static void Send(string text)
        {
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c is '^' or '+' or '%')
                {
                    var mod = c;
                    i++;
                    if (i < text.Length && text[i] == '{')
                    {
                        var end = text.IndexOf('}', i);
                        if (end > i) { SendWithModifier(mod, text.Substring(i + 1, end - i - 1)); i = end + 1; continue; }
                    }
                    if (i < text.Length) { SendWithModifier(mod, text[i].ToString()); i++; continue; }
                }
                else if (c == '{')
                {
                    var end = text.IndexOf('}', i);
                    if (end > i) { SendSpecial(text.Substring(i + 1, end - i - 1)); i = end + 1; continue; }
                }
                else if (c != '}')
                {
                    SendChar(c);
                }
                i++;
            }
        }

        private static void SendWithModifier(char mod, string token)
        {
            ushort modVk = mod == '%' ? (ushort)0x12 : mod == '+' ? (ushort)0x10 : (ushort)0x11; // ALT / SHIFT / CTRL
            KeyDown(modVk);
            if (token.Length == 1) SendCharByVk(token[0]);
            else SendSpecial(token);
            KeyUp(modVk);
        }

        private static void SendSpecial(string token)
        {
            switch (token.ToUpperInvariant())
            {
                case "ENTER": KeyTap(0x0D); break;
                case "TAB": KeyTap(0x09); break;
                case "SPACE": KeyTap(0x20); break;
                case "ESC": case "ESCAPE": KeyTap(0x1B); break;
                case "BACKSPACE": KeyTap(0x08); break;
                case "DELETE": KeyTap(0x2E); break;
                case "HOME": KeyTap(0x24); break;
                case "END": KeyTap(0x23); break;
                case "LEFT": KeyTap(0x25); break;
                case "UP": KeyTap(0x26); break;
                case "RIGHT": KeyTap(0x27); break;
                case "DOWN": KeyTap(0x28); break;
                case "F1": KeyTap(0x70); break;
                case "F2": KeyTap(0x71); break;
                case "F3": KeyTap(0x72); break;
                case "F4": KeyTap(0x73); break;
                case "F5": KeyTap(0x74); break;
                case "F6": KeyTap(0x75); break;
                case "F7": KeyTap(0x76); break;
                case "F8": KeyTap(0x77); break;
                case "F9": KeyTap(0x78); break;
                case "F10": KeyTap(0x79); break;
                case "F11": KeyTap(0x7A); break;
                case "F12": KeyTap(0x7B); break;
                default:
                    foreach (var ch in token) SendChar(ch);
                    break;
            }
        }

        private static void SendChar(char c)
        {
            // 基本 Latin 字符用虚拟键（保证 Ctrl+A 等组合键生效），其余（含中文）用 Unicode 输入
            short v = VkKeyScan(c);
            if (c < 128 && v != -1 && (v & 0xff) != 0)
                SendCharByVk(c);
            else
                SendUnicode(c);
        }

        private static void SendCharByVk(char c)
        {
            ushort vk;
            if (char.IsLetter(c)) vk = (ushort)(char.ToUpperInvariant(c) - 'A' + 0x41);
            else if (char.IsDigit(c)) vk = (ushort)(c - '0' + 0x30);
            else
            {
                short v = VkKeyScan(c);
                vk = (ushort)(v & 0xff);
            }
            KeyTap(vk);
        }

        private static void KeyTap(ushort vk) { KeyDown(vk); KeyUp(vk); }

        private static void KeyDown(ushort vk)
        {
            var inp = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk } } };
            SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
        }

        private static void KeyUp(ushort vk)
        {
            var inp = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = KeyeventfKeyup } } };
            SendInput(1, new[] { inp }, Marshal.SizeOf<INPUT>());
        }

        public static void SendUnicode(char c)
        {
            var down = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wScan = c, dwFlags = KeyeventfUnicode } } };
            var up = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wScan = c, dwFlags = KeyeventfUnicode | KeyeventfKeyup } } };
            SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
            SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
        }
    }
}
