using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 应用内桌面元素捕捉服务。支持四种选择器引擎：
/// - UI（UI Automation）、AA（Active Accessibility / MSAA）、JAVA（Java Access Bridge）、网页（浏览器插件，见 WebSelectorBridge）。
/// 桌面引擎按当前 Engine 分派取点技术：UI 走 AutomationElement.FromPoint；AA 走 AccessibleObjectFromPoint（可识别没有 UIA provider 的老程序）；
/// JAVA 走 Java Access Bridge。提供鼠标移动实时高亮、锁定后构建父链树、懒加载子节点、按需高亮任意元素。
/// </summary>
public class ElementSpyService
{
    public event EventHandler<UiElementSnapshot>? ElementHovered;
    public event EventHandler<UiElementSnapshot>? ElementLocked;
    /// <summary>锁定/快照失败时触发（元素已失效），供 UI 提示用户重新捕捉。</summary>
    public event EventHandler? ElementLockFailed;
    /// <summary>F4 被按下（无 Alt），请求 UI 切换到下一个选择器引擎。</summary>
    public event EventHandler? EngineSwitchRequested;
    /// <summary>F2 被按下，请求暂停捕捉若干秒。</summary>
    public event EventHandler<int>? PauseRequested;

    private const int WhMouseLl = 14;
    private const int WhKeyboardLl = 13;
    private const int WmMousemove = 0x0200;
    private const int WmLbuttondown = 0x0201;
    private const int WmRbuttondown = 0x0204;
    private const int WmKeydown = 0x0100;
    private const int VkEscape = 0x1B;
    private const int VkF2 = 0x71;
    private const int VkF4 = 0x73;
    private const int VkMenu = 0x12; // Alt
    private const int VkLmenu = 0xA4;
    private const int VkRmenu = 0xA5;

    private readonly HookProc _mouseProc;
    private readonly HookProc _keyboardProc;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private HighlightWindow? _hl;
    private IntPtr _hlHwnd;
    private double _dpiScale = 1.0;
    private bool _spying;
    private DesktopElement? _lastElement;
    private DateTime _pauseUntil = DateTime.MinValue;
    private readonly object _lock = new();
    private int _lastHoverX = -10000;
    private int _lastHoverY = -10000;
    private DateTime _lastHoverTime = DateTime.MinValue;

    /// <summary>当前捕捉引擎。由选择器 ViewModel 在切换/开始捕捉前设置。</summary>
    public DesktopEngineKind Engine { get; set; } = DesktopEngineKind.Ui;

    public ElementSpyService()
    {
        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;
    }

    public bool IsSpying => _spying;

    /// <summary>当前是否处于「F2 暂停」状态（暂停期间不更新高亮、忽略锁定点击）。</summary>
    public bool IsPaused => DateTime.Now < _pauseUntil;

    /// <summary>剩余暂停秒数（用于 UI 倒计时显示）。</summary>
    public int PauseRemainingSeconds => IsPaused ? (int)Math.Ceiling((_pauseUntil - DateTime.Now).TotalSeconds) : 0;

    /// <summary>F2 暂停：冻结捕捉若干秒，方便用户在目标程序里展开子菜单/触发悬浮后再继续。</summary>
    public void Pause(int seconds = 5)
    {
        _pauseUntil = DateTime.Now.AddSeconds(seconds);
    }

    public void Resume()
    {
        _pauseUntil = DateTime.MinValue;
    }

    public void StartSpying()
    {
        if (_spying) return;
        _spying = true;
        try { _dpiScale = GetDpiForSystem() / 96.0; }
        catch { _dpiScale = 1.0; }

        // 清理上一次捕捉残留的覆盖窗（如锁定后停留在选中元素上的高亮窗），避免叠加
        if (_hl != null) { try { _hl.Hide(); _hl.Close(); } catch { /* 忽略 */ } _hl = null; }
        _hl = new HighlightWindow();
        _hl.Show();
        _hlHwnd = new WindowInteropHelper(_hl).Handle;

        var hModule = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, hModule, 0);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, hModule, 0);
    }

    public void Stop()
    {
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_keyboardHook != IntPtr.Zero) { UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; }
        _hl?.Hide();
        _hl?.Close();
        _hl = null;
        _hlHwnd = IntPtr.Zero;
        _spying = false;
    }

    /// <summary>锁定当前光标下的元素，并构建其到桌面根的父链快照。</summary>
    public void LockCurrent()
    {
        GetCursorPos(out var p);
        var el = FromPoint(p.x, p.y) ?? _lastElement;
        var app = Application.Current;
        if (app != null)
            // 在钩子回调（UI 线程）中切勿用 Invoke 同步等待，会冻结/导致系统断开钩子
            app.Dispatcher.BeginInvoke(new Action(() => BuildAndStop(el)));
        else
            BuildAndStop(el);
    }

    private UiElementSnapshot? BuildAndStop(DesktopElement? el)
    {
        Stop();
        if (el == null)
        {
            // 最后用光标位置再取一次，避免 hover 缓存已失时效
            GetCursorPos(out var p);
            el = FromPoint(p.x, p.y);
        }
        if (el == null)
        {
            ElementLockFailed?.Invoke(this, EventArgs.Empty);
            return null;
        }
        var snap = Snapshot(el);
        if (snap == null)
        {
            // 元素在锁定瞬间已失效（拿不到几何信息），通知 UI 让用户重试
            ElementLockFailed?.Invoke(this, EventArgs.Empty);
            return null;
        }
        ElementLocked?.Invoke(this, snap);
        return snap;
    }

    /// <summary>高亮指定桌面元素（供树节点选中时预览）。</summary>
    public void Highlight(DesktopElement? el)
    {
        if (el == null) return;
        try
        {
            var r = el.Rect;
            EnsureHighlight();
            var scale = GetDpiScaleAt(r.X + r.Width / 2, r.Y + r.Height / 2);
            _hl?.SetRect(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale);
        }
        catch { /* 元素失效，忽略 */ }
    }

    /// <summary>在屏幕上高亮一个桌面元素（供选择器「高亮」校验用），不依赖捕捉会话，自动按 DPI 校正。</summary>
    public void ShowElement(DesktopElement? el)
    {
        if (el == null) return;
        try
        {
            var r = el.Rect;
            EnsureHighlight();
            var scale = GetDpiScaleAt(r.X + r.Width / 2, r.Y + r.Height / 2);
            _hl?.SetRect(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale);
        }
        catch { /* 元素失效，忽略 */ }
    }

    public void HideHighlight()
    {
        _hl?.SetRect(0, 0, 0, 0);
    }

    /// <summary>按父链从上到下（根→叶子）返回快照集合，供元素树构建。</summary>
    public List<UiElementSnapshot> GetParentChain(DesktopElement el)
    {
        var chain = new List<DesktopElement>();
        var cur = el;
        int guard = 0;
        while (cur != null && guard++ < 60)
        {
            chain.Add(cur);
            var p = cur.Parent;
            if (p == null) break;
            cur = p;
        }
        chain.Reverse();
        var snaps = new List<UiElementSnapshot>();
        foreach (var e in chain)
        {
            var s = Snapshot(e);
            if (s != null) snaps.Add(s);
        }
        return snaps;
    }

    /// <summary>懒加载某元素的直接子节点快照。</summary>
    public List<UiElementSnapshot> GetChildren(DesktopElement el)
    {
        var result = new List<UiElementSnapshot>();
        try
        {
            foreach (var c in el.Children)
            {
                var s = Snapshot(c);
                if (s != null) result.Add(s);
            }
        }
        catch { /* 忽略 */ }
        return result;
    }

    private void EnsureHighlight()
    {
        if (_hl == null)
        {
            _hl = new HighlightWindow();
            _hl.Show();
            _hlHwnd = new WindowInteropHelper(_hl).Handle;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (_spying && nCode >= 0)
        {
            switch (wParam.ToInt32())
            {
                case WmMousemove:
                    if (IsPaused) break; // 暂停期间不更新高亮，便于用户在目标里操作
                    {
                        var ms = Marshal.PtrToStructure<Msllhookstruct>(lParam);
                        var now = DateTime.Now;
                        // 节流：移动不足 3 像素且距上次不足 40ms 则不处理，避免每次 WM_MOUSEMOVE 都做昂贵的取点
                        if ((now - _lastHoverTime).TotalMilliseconds < 40
                            && Math.Abs(ms.pt.x - _lastHoverX) < 3
                            && Math.Abs(ms.pt.y - _lastHoverY) < 3)
                            break;
                        _lastHoverX = ms.pt.x;
                        _lastHoverY = ms.pt.y;
                        _lastHoverTime = now;
                        UpdateHover(ms.pt.x, ms.pt.y);
                    }
                    break;
                case WmLbuttondown:
                    if (IsPaused) return new IntPtr(1); // 暂停期间吞掉点击，避免误锁
                    LockCurrent();
                    return new IntPtr(1); // 吞掉点击，避免触发目标程序
                case WmRbuttondown:
                    Stop();
                    return new IntPtr(1);
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (_spying && nCode >= 0 && wParam.ToInt32() == WmKeydown)
        {
            var kb = Marshal.PtrToStructure<Kbdllhookstruct>(lParam);
            if (kb.vkCode == VkEscape)
            {
                Stop();
                return new IntPtr(1);
            }
            // F2：暂停 5 秒（吞掉，避免触发目标程序）
            if (kb.vkCode == VkF2)
            {
                Pause(5);
                PauseRequested?.Invoke(this, 5);
                return new IntPtr(1);
            }
            // F4（无 Alt）：切换选择器引擎（吞掉，避免触发系统菜单）
            if (kb.vkCode == VkF4 && !IsMenuDown())
            {
                EngineSwitchRequested?.Invoke(this, EventArgs.Empty);
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private static bool IsMenuDown()
        => GetAsyncKeyState(VkMenu) < 0 || GetAsyncKeyState(VkLmenu) < 0 || GetAsyncKeyState(VkRmenu) < 0;

    private void UpdateHover(int physX, int physY)
    {
        var el = FromPoint(physX, physY);
        if (el == null) return;
        _lastElement = el;
        var app = Application.Current;
        if (app != null)
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                var snap = Snapshot(el, false); // 悬停预览无需生成选择器，降低开销
                if (snap != null) ElementHovered?.Invoke(this, snap);
            }));
        else
        {
            var snap = Snapshot(el, false);
            if (snap != null) ElementHovered?.Invoke(this, snap);
        }
    }

    /// <summary>
    /// 取光标下的桌面元素。用 WindowFromPoint 拿到真实目标窗口句柄（它会自动跳过 WS_EX_TRANSPARENT 的覆盖窗），
    /// 再由各引擎在该窗口内解析。这样：① 不再每次鼠标移动都显隐覆盖窗 → 消除闪烁；② 能正确识别其它窗口。
    /// </summary>
    private DesktopElement? FromPoint(int physX, int physY)
    {
        IntPtr hwnd = WindowFromPoint(physX, physY);
        if (hwnd == IntPtr.Zero || hwnd == _hlHwnd) return null; // 极端情况下仍命中覆盖窗则跳过
        try
        {
            return Engine switch
            {
                DesktopEngineKind.Aa => MsaaEngine.FromPoint(physX, physY, hwnd),
                DesktopEngineKind.Java => JavaEngine.FromPoint(physX, physY, hwnd),
                _ => UiFromPoint(physX, physY, hwnd)
            };
        }
        catch { return null; }
    }

    private static DesktopElement? UiFromPoint(int physX, int physY, IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            var el = DescendToPoint(root, physX, physY);
            return el == null ? null : new UiElement(el);
        }
        catch { return null; }
    }

    /// <summary>从窗口根元素逐层向下命中测试，返回包含坐标的最深子元素（等价于 FromPoint，但无需隐藏覆盖窗）。</summary>
    private static AutomationElement? DescendToPoint(AutomationElement root, int x, int y)
    {
        var walker = TreeWalker.RawViewWalker;
        var current = root;
        for (int depth = 0; depth < 50; depth++)
        {
            AutomationElement? hit = null;
            try
            {
                for (var child = walker.GetFirstChild(current); child != null; child = walker.GetNextSibling(child))
                {
                    var r = child.Current.BoundingRectangle;
                    if (r.Width <= 0 || r.Height <= 0) continue;
                    if (x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom)
                    {
                        hit = child;
                        break;
                    }
                }
            }
            catch { break; }
            if (hit == null) break;
            current = hit;
        }
        return current;
    }

    /// <summary>按坐标所在显示器取有效 DPI 缩放比（多屏 / 不同 DPI 下高亮框才不会偏移）。</summary>
    private double GetDpiScaleAt(double x, double y)
    {
        try
        {
            var hMon = MonitorFromPoint((int)Math.Round(x), (int)Math.Round(y), MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero)
            {
                uint dx = 0, dy = 0;
                if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, ref dx, ref dy) == 0 && dx > 0)
                    return dx / 96.0;
            }
        }
        catch { /* 忽略，回退 */ }
        return _dpiScale > 0 ? _dpiScale : 1.0;
    }

    /// <summary>把一个桌面元素拍平成可绑定的快照。元素已失效时返回 null 而不抛异常。</summary>
    public UiElementSnapshot? Snapshot(DesktopElement el) => Snapshot(el, true);

    /// <summary>
    /// 拍平快照。includeSelector=false 时跳过选择器生成（用于悬停预览，避免每次鼠标移动都遍历父链、显著降低开销）。
    /// </summary>
    public UiElementSnapshot? Snapshot(DesktopElement el, bool includeSelector)
    {
        if (el == null) return null;
        try
        {
            return new UiElementSnapshot
            {
                Element = el,
                Name = el.Name,
                AutomationId = el.AutomationId,
                ClassName = el.ClassName,
                ControlType = el.ControlType,
                ProcessName = el.ProcessName,
                WindowTitle = el.WindowTitle,
                Rect = el.Rect,
                Selector = includeSelector ? el.BuildSelector() : "",
                Summary = el.Summary
            };
        }
        catch { return null; }
    }

    /// <summary>向上回溯到顶层窗口，取出其标题，用于 UiPath 风格选择器的 &lt;html title='...' /&gt;。</summary>
    public static string FindWindowTitle(AutomationElement el)
    {
        try
        {
            var cur = el;
            for (int i = 0; i < 60 && cur != null && cur != AutomationElement.RootElement; i++)
            {
                var ctl = cur.Current.ControlType;
                if (ctl != null && ctl.ProgrammaticName == "ControlType.Window")
                    return cur.Current.Name ?? "";
                var parent = TreeWalker.RawViewWalker.GetParent(cur);
                if (parent == null || parent == AutomationElement.RootElement) break;
                cur = parent;
            }
        }
        catch { /* 忽略 */ }
        return "";
    }

    /// <summary>基于快照的某个属性键重新生成选择器（供用户手动选择定位键）。</summary>
    public static string BuildSelector(UiElementSnapshot snap, string keyType)
    {
        var value = keyType switch
        {
            "automationid" => snap.AutomationId,
            "name" => snap.Name,
            "classname" => snap.ClassName,
            _ => snap.Name
        };
        var scheme = snap.Element?.Engine switch
        {
            DesktopEngineKind.Aa => "aa",
            DesktopEngineKind.Java => "java",
            _ => "desktop"
        };
        var esc = value.Replace("\\", "\\\\").Replace("]", "\\]");
        return $"{scheme}://{snap.ControlType}[{keyType}={esc}]";
    }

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

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // 让覆盖窗对「命中测试 / UI Automation 取点」完全透明（AA 引擎 hit-test 取点会穿透）。
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT);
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
    private static extern IntPtr WindowFromPoint(int x, int y);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(int x, int y, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, ref uint dpiX, ref uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;
}

/// <summary>UI 元素的可绑定快照（已脱离底层元素生存周期限制）。</summary>
public class UiElementSnapshot
{
    /// <summary>底层桌面元素引用（UI/AA/JAVA 任一引擎），用于高亮与子节点枚举。</summary>
    public DesktopElement? Element { get; set; }
    public string Name { get; set; } = "";
    public string AutomationId { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string ControlType { get; set; } = "";
    public string ProcessName { get; set; } = "";
    /// <summary>所属顶层窗口标题（用于 UiPath 风格选择器的 &lt;html title='...' /&gt;）。</summary>
    public string WindowTitle { get; set; } = "";
    public RectInfo Rect { get; set; } = new();
    public string Selector { get; set; } = "";
    public string Summary { get; set; } = "";

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"{ControlType} ({ClassName})" : $"{ControlType} '{Name}'";
}

public class RectInfo
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public RectInfo() { }
    public RectInfo(double x, double y, double w, double h) { X = x; Y = y; Width = w; Height = h; }
    public override string ToString() => $"X={X:0} Y={Y:0} {Width:0}×{Height:0}";
}
