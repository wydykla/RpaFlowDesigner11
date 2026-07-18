using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 桌面 UI 组件拾取器：基于 Windows UI Automation，配合全局鼠标/键盘钩子，
/// 在屏幕上高亮捕获任意桌面程序的控件，生成可供自动化命令使用的选择器。
/// </summary>
public class DesktopSelectorService
{
    public event EventHandler<CapturedDesktopElement>? ElementCaptured;

    // ---- 钩子常量 ----
    private const int WhMouseLl = 14;
    private const int WhKeyboardLl = 13;
    private const int WmMousemove = 0x0200;
    private const int WmLbuttondown = 0x0201;
    private const int WmRbuttondown = 0x0204;
    private const int WmKeydown = 0x0100;
    private const int VkEscape = 0x1B;

    private readonly HookProc _mouseProc;
    private readonly HookProc _keyboardProc;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private HighlightWindow? _hl;
    private double _dpiScale = 1.0;
    private bool _picking;
    private AutomationElement? _lastElement;

    public DesktopSelectorService()
    {
        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;
    }

    /// <summary>进入桌面组件拾取模式。需在 UI 线程调用。</summary>
    public void StartPicking()
    {
        if (_picking) return;
        _picking = true;

        try { _dpiScale = GetDpiForSystem() / 96.0; }
        catch { _dpiScale = 1.0; }

        _hl = new HighlightWindow();
        _hl.Show();

        var hModule = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, hModule, 0);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, hModule, 0);
    }

    private void StopPicking()
    {
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_keyboardHook != IntPtr.Zero) { UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; }
        _hl?.Hide();
        _hl?.Close();
        _hl = null;
        _picking = false;
    }

    // ---------- 鼠标钩子 ----------
    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            switch (wParam.ToInt32())
            {
                case WmMousemove:
                    var ms = Marshal.PtrToStructure<Msllhookstruct>(lParam);
                    UpdateHighlight(ms.pt.x, ms.pt.y);
                    break;
                case WmLbuttondown:
                    CaptureAtCursor();
                    return new IntPtr(1); // 吞掉点击，避免触发目标程序
                case WmRbuttondown:
                    StopPicking();
                    return new IntPtr(1); // 右键取消，避免弹出菜单
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    // ---------- 键盘钩子 ----------
    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == WmKeydown)
        {
            var kb = Marshal.PtrToStructure<Kbdllhookstruct>(lParam);
            if (kb.vkCode == VkEscape)
            {
                StopPicking();
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private void UpdateHighlight(int physX, int physY)
    {
        var wpfX = physX / _dpiScale;
        var wpfY = physY / _dpiScale;
        try
        {
            var el = AutomationElement.FromPoint(new System.Windows.Point(wpfX, wpfY));
            if (el == null || el == AutomationElement.RootElement) return;
            _lastElement = el;
            var r = el.Current.BoundingRectangle;
            _hl?.SetRect(r.X / _dpiScale, r.Y / _dpiScale,
                r.Width / _dpiScale, r.Height / _dpiScale);
        }
        catch { /* 元素失效或非 UIA 窗口，忽略 */ }
    }

    private void CaptureAtCursor()
    {
        try
        {
            AutomationElement? el = _lastElement;
            if (el == null)
            {
                GetCursorPos(out var p);
                el = AutomationElement.FromPoint(new System.Windows.Point(p.x / _dpiScale, p.y / _dpiScale));
            }

            if (el != null && el != AutomationElement.RootElement)
            {
                var captured = BuildCaptured(el);
                StopPicking();
                ElementCaptured?.Invoke(this, captured);
                return;
            }
        }
        catch { /* 忽略捕获异常 */ }
        StopPicking();
    }

    private static CapturedDesktopElement BuildCaptured(AutomationElement el)
    {
        var name = el.Current.Name ?? "";
        var autoId = el.Current.AutomationId ?? "";
        var className = el.Current.ClassName ?? "";
        var ctlProg = el.Current.ControlType?.ProgrammaticName ?? "ControlType.Custom";
        var ctl = ctlProg.StartsWith("ControlType.") ? ctlProg["ControlType.".Length..] : ctlProg;
        var ctlLocal = el.Current.ControlType?.LocalizedControlType ?? "element";

        // 选择器优先级：AutomationId > Name > ClassName
        string keyType, keyValue;
        if (!string.IsNullOrWhiteSpace(autoId)) { keyType = "automationid"; keyValue = autoId; }
        else if (!string.IsNullOrWhiteSpace(name)) { keyType = "name"; keyValue = name; }
        else { keyType = "classname"; keyValue = className; }

        var selector = $"desktop://{ctl}[{keyType}={Escape(keyValue)}]";

        var summary = string.IsNullOrWhiteSpace(name) ? ctlLocal : $"{ctlLocal} '{name}'";

        return new CapturedDesktopElement
        {
            BestSelector = selector,
            Summary = summary,
            Text = name
        };
    }

    private static string Escape(string v) => v.Replace("\\", "\\\\").Replace("]", "\\]");

    // ---------- 高亮覆盖窗 ----------
    private class HighlightWindow : Window
    {
        private readonly Border _box;
        public HighlightWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            IsHitTestVisible = false;
            _box = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Width = 0,
                Height = 0,
                Margin = new Thickness(0),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0, 120, 215)),
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(40, 0, 120, 215))
            };
            Content = _box;
        }
        public void SetRect(double x, double y, double w, double h)
        {
            _box.Margin = new Thickness(x, y, 0, 0);
            _box.Width = Math.Max(0, w);
            _box.Height = Math.Max(0, h);
        }
    }

    // ---------- P/Invoke ----------
    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msllhookstruct
    {
        public Point pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Kbdllhookstruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
