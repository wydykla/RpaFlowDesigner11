using System.Runtime.InteropServices;
using System.Threading;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>鼠标与键盘命令执行引擎（真实模拟人工输入）</summary>
public class MouseKeyboardEngine
{
    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        int I(string k, int def = 0) => CommandHelpers.ToInt(S(k), def);
        try
        {
            return commandName.Trim() switch
            {
                "MoveMouse" => Move(I("X"), I("Y")),
                "LeftClick" => Click(I("X"), I("Y"), Mouse.LeftDown, Mouse.LeftUp, "单击"),
                "DoubleClick" => Click(I("X"), I("Y"), Mouse.LeftDown, Mouse.LeftUp, "双击", 2),
                "RightClick" => Click(I("X"), I("Y"), Mouse.RightDown, Mouse.RightUp, "右击"),
                "DragDrop" => Drag(I("SourceX"), I("SourceY"), I("DestX"), I("DestY")),
                "ScrollMouse" => Scroll(I("Amount", 120), I("X", -1), I("Y", -1)),
                "TypeText" => Type(S("Text")),
                "Hotkey" => Hotkey(S("Keys")),
                _ => CommandExecutionResult.Fail($"未实现的鼠标键盘命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private static CommandExecutionResult Move(int x, int y)
    {
        Mouse.SetCursorPos(x, y);
        return CommandExecutionResult.Ok($"鼠标已移动到 ({x},{y})");
    }

    private static CommandExecutionResult Click(int x, int y, uint down, uint up, string label, int times = 1)
    {
        if (x >= 0 && y >= 0) Mouse.SetCursorPos(x, y);
        var where = x >= 0 && y >= 0 ? $"坐标 ({x},{y})" : "当前位置";
        for (int i = 0; i < times; i++)
        {
            Mouse.Press(down, up);
            if (times > 1) Thread.Sleep(60);
        }
        return CommandExecutionResult.Ok($"已{label} {where}");
    }

    private static CommandExecutionResult RightClick(int x, int y)
        => Click(x, y, Mouse.RightDown, Mouse.RightUp, "右击");

    private static CommandExecutionResult Drag(int sx, int sy, int dx, int dy)
    {
        Mouse.SetCursorPos(sx, sy);
        Mouse.Down(Mouse.LeftDown);
        Thread.Sleep(30);
        Mouse.SetCursorPos(dx, dy);
        Thread.Sleep(30);
        Mouse.Up(Mouse.LeftUp);
        return CommandExecutionResult.Ok($"已从 ({sx},{sy}) 拖拽到 ({dx},{dy})");
    }

    private static CommandExecutionResult Scroll(int amount, int x, int y)
    {
        if (x >= 0 && y >= 0) Mouse.SetCursorPos(x, y);
        Mouse.Wheel(amount);
        return CommandExecutionResult.Ok($"已滚动滚轮 delta={amount}");
    }

    private static CommandExecutionResult Type(string text)
    {
        if (string.IsNullOrEmpty(text)) return CommandExecutionResult.Ok("输入文本为空，已跳过");
        Keyboard.Send(text);
        return CommandExecutionResult.Ok($"已输入文本: {text}");
    }

    private static CommandExecutionResult Hotkey(string keys)
    {
        if (string.IsNullOrWhiteSpace(keys)) return CommandExecutionResult.Ok("快捷键为空，已跳过");
        Keyboard.SendHotkey(keys);
        return CommandExecutionResult.Ok($"已发送快捷键: {keys}");
    }

    // ============ 鼠标 P/Invoke ============
    private static class Mouse
    {
        public const uint LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, WheelEvent = 0x0800;

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, int dwExtraInfo);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        public static void Down(uint f) => mouse_event(f, 0, 0, 0, 0);
        public static void Up(uint f) => mouse_event(f == LeftDown ? LeftUp : RightUp, 0, 0, 0, 0);

        public static void Press(uint down, uint up)
        {
            Down(down);
            Thread.Sleep(20);
            Up(up);
        }

        public static void Wheel(int delta) => mouse_event(WheelEvent, 0, 0, (uint)delta, 0);
    }

    // ============ 键盘 P/Invoke（支持中文/特殊键/修饰符） ============
    private static class Keyboard
    {
        private const int InputKeyboard = 1;
        private const uint KeyeventfKeyup = 0x0002;
        private const uint KeyeventfUnicode = 0x0004;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern short VkKeyScan(char ch);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT { public int type; public INPUTUNION u; }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION { [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

        private static readonly Dictionary<string, ushort> KeyVks = new()
        {
            ["ENTER"] = 0x0D, ["RETURN"] = 0x0D, ["TAB"] = 0x09, ["SPACE"] = 0x20,
            ["ESC"] = 0x1B, ["ESCAPE"] = 0x1B, ["BACKSPACE"] = 0x08, ["BACK"] = 0x08,
            ["DELETE"] = 0x2E, ["DEL"] = 0x2E, ["HOME"] = 0x24, ["END"] = 0x23,
            ["LEFT"] = 0x25, ["UP"] = 0x26, ["RIGHT"] = 0x27, ["DOWN"] = 0x28,
            ["INSERT"] = 0x2D, ["PGUP"] = 0x21, ["PGDN"] = 0x22,
            ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73, ["F5"] = 0x74,
            ["F6"] = 0x75, ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79,
            ["F11"] = 0x7A, ["F12"] = 0x7B,
            ["CAPSLOCK"] = 0x14, ["NUMLOCK"] = 0x90, ["PRINTSCREEN"] = 0x2C,
        };

        private static readonly Dictionary<string, ushort> ModifierVks = new()
        {
            ["CTRL"] = 0x11, ["CONTROL"] = 0x11, ["LK_CTRL"] = 0x11,
            ["SHIFT"] = 0x10, ["ALT"] = 0x12, ["MENU"] = 0x12,
            ["WIN"] = 0x5B, ["WINDOWS"] = 0x5B, ["LWIN"] = 0x5B, ["RWIN"] = 0x5C,
        };

        public static void Send(string text)
        {
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c is '^' or '+' or '%')
                {
                    var mod = c; i++;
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

        /// <summary>发送组合快捷键，如 "Ctrl+C"、"Ctrl+Shift+A"，多个用逗号/分号分隔</summary>
        public static void SendHotkey(string hotkeys)
        {
            foreach (var part in hotkeys.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var combo = part.Trim();
                if (string.IsNullOrEmpty(combo)) continue;
                var tokens = combo.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().ToUpperInvariant()).ToList();
                if (tokens.Count == 0) continue;

                var key = tokens[^1];
                var modifiers = tokens.Take(tokens.Count - 1).ToList();

                foreach (var m in modifiers)
                    if (ModifierVks.TryGetValue(m, out var mv)) KeyDown(mv);
                KeyTap(ParseKey(key));
                foreach (var m in ((IEnumerable<string>)modifiers).Reverse())
                    if (ModifierVks.TryGetValue(m, out var mv)) KeyUp(mv);
                Thread.Sleep(20);
            }
        }

        private static ushort ParseKey(string key)
        {
            if (KeyVks.TryGetValue(key.ToUpperInvariant(), out var vk)) return vk;
            if (key.Length == 1)
            {
                char c = key[0];
                if (char.IsLetter(c)) return (ushort)(char.ToUpperInvariant(c) - 'A' + 0x41);
                if (char.IsDigit(c)) return (ushort)(c - '0' + 0x30);
                short v = VkKeyScan(c);
                if (v != -1) return (ushort)(v & 0xff);
            }
            return 0;
        }

        private static void SendWithModifier(char mod, string token)
        {
            ushort modVk = mod == '%' ? (ushort)0x12 : mod == '+' ? (ushort)0x10 : (ushort)0x11;
            KeyDown(modVk);
            if (token.Length == 1) SendCharByVk(token[0]);
            else SendSpecial(token);
            KeyUp(modVk);
        }

        private static void SendSpecial(string token)
        {
            if (KeyVks.TryGetValue(token.ToUpperInvariant(), out var vk)) { KeyTap(vk); return; }
            foreach (var ch in token) SendChar(ch);
        }

        private static void SendChar(char c)
        {
            short v = VkKeyScan(c);
            if (c < 128 && v != -1 && (v & 0xff) != 0) SendCharByVk(c);
            else SendUnicode(c);
        }

        private static void SendCharByVk(char c)
        {
            ushort vk;
            if (char.IsLetter(c)) vk = (ushort)(char.ToUpperInvariant(c) - 'A' + 0x41);
            else if (char.IsDigit(c)) vk = (ushort)(c - '0' + 0x30);
            else { short v = VkKeyScan(c); vk = (ushort)(v & 0xff); }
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

        private static void SendUnicode(char c)
        {
            var down = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wScan = c, dwFlags = KeyeventfUnicode } } };
            var up = new INPUT { type = InputKeyboard, u = new INPUTUNION { ki = new KEYBDINPUT { wScan = c, dwFlags = KeyeventfUnicode | KeyeventfKeyup } } };
            SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
            SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
        }
    }
}
