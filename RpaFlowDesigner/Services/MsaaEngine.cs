using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// Active Accessibility (MSAA) 引擎：使用 Win32 <c>AccessibleObjectFromPoint</c> 取点，
/// 通过 IAccessible COM 接口读取元素名称/角色/位置。可识别没有 UIA provider 的老程序（即「其他窗口」），
/// 这正是 UI 引擎（UIA）识别不了的那些程序。
/// </summary>
public static class MsaaEngine
{
    private static readonly Guid IID_IAccessible = new("618736E0-3C3D-11CF-810C-00AA00389B71");
    private const uint OBJID_CLIENT = 0xFFFFFFFC;

    [DllImport("oleacc.dll", PreserveSig = false)]
    private static extern void AccessibleObjectFromPoint(System.Windows.Point pt,
        [MarshalAs(UnmanagedType.IDispatch)] out object ppAcc, out object ppChild);

    [DllImport("oleacc.dll", PreserveSig = false)]
    private static extern void AccessibleObjectFromWindow(IntPtr hwnd, uint idObject, ref Guid riid,
        [MarshalAs(UnmanagedType.IDispatch)] out object ppAcc);

    [DllImport("oleacc.dll", PreserveSig = false)]
    public static extern void WindowFromAccessibleObject(object pAcc, out IntPtr phwnd);

    [DllImport("oleacc.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRoleTextW(uint role, StringBuilder lpRole, uint cchRoleMax);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
    private const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    /// <summary>取光标下的 MSAA 元素（物理屏幕坐标）。</summary>
    public static MsaaElement? FromPoint(int x, int y)
    {
        try
        {
            AccessibleObjectFromPoint(new System.Windows.Point(x, y), out var acc, out var child);
            if (acc == null) return null;
            int childId = child is int ci ? ci : 0;
            IntPtr hwnd = IntPtr.Zero;
            try { WindowFromAccessibleObject(acc, out hwnd); } catch { }
            return new MsaaElement(acc, childId, hwnd);
        }
        catch { return null; }
    }

    /// <summary>取光标下的 MSAA 元素。优先用捕捉服务经 WindowFromPoint 解析出的真实窗口句柄（避免命中透明覆盖窗），
    /// 在该窗口内用 accHitTest 定位坐标处的子项；句柄无效时退回屏幕坐标取点。</summary>
    public static MsaaElement? FromPoint(int x, int y, IntPtr hwnd)
    {
        try
        {
            if (hwnd != IntPtr.Zero)
            {
                var riid = IID_IAccessible;
                AccessibleObjectFromWindow(hwnd, OBJID_CLIENT, ref riid, out var acc);
                if (acc != null)
                {
                    object hit;
                    try { hit = ((dynamic)acc).accHitTest(x, y); }
                    catch { return new MsaaElement(acc, 0, hwnd); }
                    if (hit is int ci && ci != 0)
                        return new MsaaElement(acc, ci, hwnd);
                    if (hit != null && !(hit is int) && !(hit is string))
                        return new MsaaElement(hit, 0, hwnd);
                    return new MsaaElement(acc, 0, hwnd);
                }
            }
            AccessibleObjectFromPoint(new System.Windows.Point(x, y), out var acc2, out var child2);
            if (acc2 == null) return null;
            int childId = child2 is int ci2 ? ci2 : 0;
            IntPtr h2 = IntPtr.Zero;
            try { WindowFromAccessibleObject(acc2, out h2); } catch { }
            return new MsaaElement(acc2, childId, h2);
        }
        catch { return null; }
    }

    public static string RoleText(uint role)
    {
        var sb = new StringBuilder(256);
        GetRoleTextW(role, sb, (uint)sb.Capacity);
        return sb.ToString();
    }

    public static string WindowText(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>顶层窗口的标题（用于选择器 &lt;html title&gt; 与窗口限定）。</summary>
    public static string TopLevelWindowText(IntPtr hwnd)
    {
        try { return WindowText(GetAncestor(hwnd, GA_ROOT)); }
        catch { return ""; }
    }

    public static string ProcessNameOf(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid > 0) return System.Diagnostics.Process.GetProcessById(pid).ProcessName;
        }
        catch { /* 忽略 */ }
        return "";
    }

    public static MsaaElement? Wrap(object acc, int childId, IntPtr hwnd)
    {
        if (acc == null) return null;
        if (hwnd == IntPtr.Zero) try { WindowFromAccessibleObject(acc, out hwnd); } catch { }
        return new MsaaElement(acc, childId, hwnd);
    }

    private static object? AccForDesktop()
    {
        try
        {
            var riid = IID_IAccessible;
            AccessibleObjectFromWindow(GetDesktopWindow(), OBJID_CLIENT, ref riid, out var acc);
            return acc;
        }
        catch { return null; }
    }

    private static object? AccForWindow(IntPtr hwnd)
    {
        try
        {
            var riid = IID_IAccessible;
            AccessibleObjectFromWindow(hwnd, OBJID_CLIENT, ref riid, out var acc);
            return acc;
        }
        catch { return null; }
    }

    private static List<IntPtr> TopLevelWindows()
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) => { list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    /// <summary>按控件类型/属性条件在桌面（或指定窗口标题范围内）查找所有匹配 MSAA 元素。</summary>
    public static List<MsaaElement> FindAll(string controlType, Dictionary<string, string> conds, string? windowTitle)
    {
        var result = new List<MsaaElement>();
        object? rootAcc = null;
        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            foreach (var w in TopLevelWindows())
            {
                if (WindowText(w).IndexOf(windowTitle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    rootAcc = AccForWindow(w);
                    break;
                }
            }
        }
        else
        {
            rootAcc = AccForDesktop();
        }
        if (rootAcc == null) return result;
        Traverse(rootAcc, controlType, conds, result, 0);
        return result;
    }

    private static void Traverse(object acc, string controlType, Dictionary<string, string> conds,
        List<MsaaElement> result, int depth)
    {
        if (depth > 200) return;
        var el = Wrap(acc, 0, IntPtr.Zero);
        if (el != null && Matches(el, controlType, conds)) result.Add(el);
        try
        {
            int count = Convert.ToInt32(((dynamic)acc).accChildCount);
            for (int i = 1; i <= count; i++)
            {
                object child;
                try { child = ((dynamic)acc).accChild[i]; }
                catch { continue; }
                if (child == null) continue;
                if (child is string || child.GetType().IsPrimitive) continue; // 非 IAccessible 子项跳过
                Traverse(child, controlType, conds, result, depth + 1);
            }
        }
        catch { /* 忽略 */ }
    }

    private static bool Matches(MsaaElement el, string controlType, Dictionary<string, string> conds)
    {
        if (!string.IsNullOrWhiteSpace(controlType)
            && !string.Equals(el.ControlType, controlType, StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var kv in conds)
        {
            var val = kv.Key.ToLowerInvariant() switch
            {
                "automationid" => el.AutomationId,
                "class" or "classname" => el.ClassName,
                _ => el.Name
            };
            if (!string.Equals(val, kv.Value, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}

/// <summary>MSAA(AA) 元素封装：持有 IAccessible + 子项 ID + 所属窗口句柄。</summary>
public class MsaaElement : DesktopElement
{
    private readonly object _acc;
    private readonly int _childId;

    public MsaaElement(object acc, int childId, IntPtr hwnd) : base(DesktopEngineKind.Aa)
    {
        _acc = acc;
        _childId = childId;
        HWnd = hwnd;
        Load();
    }

    private void Load()
    {
        try
        {
            dynamic d = _acc;
            try { Name = (string)d.accName[_childId]; } catch { /* 忽略 */ }
            try
            {
                uint role = Convert.ToUInt32(d.accRole[_childId]);
                ControlType = MsaaEngine.RoleText(role);
            }
            catch { ControlType = "Custom"; }
            try
            {
                int l = 0, t = 0, w = 0, h = 0;
                d.accLocation(out l, out t, out w, out h, _childId);
                Rect = new RectInfo(l, t, w, h);
            }
            catch { /* 忽略 */ }
            if (HWnd == IntPtr.Zero)
            {
                try { IntPtr hw; MsaaEngine.WindowFromAccessibleObject(_acc, out hw); HWnd = hw; }
                catch { }
            }
            if (HWnd != IntPtr.Zero)
            {
                ClassName = MsaaEngine.ClassOf(HWnd);
                ProcessName = MsaaEngine.ProcessNameOf(HWnd);
                WindowTitle = MsaaEngine.TopLevelWindowText(HWnd);
            }
        }
        catch { /* 忽略 */ }
    }

    public override DesktopElement? Parent
    {
        get
        {
            try
            {
                object p = ((dynamic)_acc).accParent;
                return p == null ? null : MsaaEngine.Wrap(p, 0, IntPtr.Zero);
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
                dynamic d = _acc;
                int count = Convert.ToInt32(d.accChildCount);
                for (int i = 1; i <= count; i++)
                {
                    object child;
                    try { child = d.accChild[i]; }
                    catch { continue; }
                    if (child == null) continue;
                    if (child is string || child.GetType().IsPrimitive) continue;
                    var e = MsaaEngine.Wrap(child, 0, IntPtr.Zero);
                    if (e != null) list.Add(e);
                }
            }
            catch { /* 忽略 */ }
            return list;
        }
    }
}
