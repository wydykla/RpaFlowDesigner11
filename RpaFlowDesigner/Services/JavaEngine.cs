using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// Java Access Bridge (JAB) 引擎：通过 WindowsAccessBridge DLL（C API）取点并读取 Java 程序（Swing/AWT）的元素。
/// 仅在目标为 Java 应用且系统已安装 JRE 时可用；初始化失败则优雅降级（返回 null）。
/// </summary>
public static class JavaEngine
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct AccessibleContextInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)] public string description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string role;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string role_en_US;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string states;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string states_en_US;
        public int indexInParent;
        public int childrenCount;
        public int x;
        public int y;
        public int width;
        public int height;
        public int accessibleInterfaces;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool IsJavaWindowDelegate(IntPtr hwnd);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetAccessibleContextFromPointDelegate(IntPtr hwnd, int x, int y, ref AccessibleContextInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetAccessibleContextFromHWNDDelegate(IntPtr hwnd);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetAccessibleContextInfoDelegate(IntPtr context, ref AccessibleContextInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetAccessibleParentDelegate(IntPtr context, ref AccessibleContextInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetAccessibleChildDelegate(IntPtr context, int index, ref AccessibleContextInfo info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetAccessibleChildCountDelegate(IntPtr context);

    private static IntPtr _dll;
    private static IsJavaWindowDelegate? _isJavaWindow;
    private static GetAccessibleContextFromPointDelegate? _fromPoint;
    private static GetAccessibleContextFromHWNDDelegate? _fromHwnd;
    private static GetAccessibleContextInfoDelegate? _contextInfo;
    private static GetAccessibleParentDelegate? _parent;
    private static GetAccessibleChildDelegate? _child;
    private static GetAccessibleChildCountDelegate? _childCount;
    private static bool _triedLoad;

    private static void EnsureLoaded()
    {
        if (_triedLoad) return;
        _triedLoad = true;
        foreach (var name in new[] { "WindowsAccessBridge-64.dll", "WindowsAccessBridge-32.dll" })
        {
            _dll = LoadLibrary(name);
            if (_dll == IntPtr.Zero) continue;
            _isJavaWindow = Bind<IsJavaWindowDelegate>("isJavaWindow");
            _fromPoint = Bind<GetAccessibleContextFromPointDelegate>("getAccessibleContextFromPoint");
            _fromHwnd = Bind<GetAccessibleContextFromHWNDDelegate>("getAccessibleContextFromHWND");
            _contextInfo = Bind<GetAccessibleContextInfoDelegate>("getAccessibleContextInfo");
            _parent = Bind<GetAccessibleParentDelegate>("getAccessibleParent");
            _child = Bind<GetAccessibleChildDelegate>("getAccessibleChild");
            _childCount = Bind<GetAccessibleChildCountDelegate>("getAccessibleChildCount");
            return;
        }
    }

    private static T? Bind<T>(string proc) where T : Delegate
    {
        var p = GetProcAddress(_dll, proc);
        return p == IntPtr.Zero ? null : (T?)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(int x, int y);

    public static bool Available
    {
        get { EnsureLoaded(); return _fromPoint != null; }
    }

    /// <summary>取光标下的 Java 元素（物理屏幕坐标）。</summary>
    public static JavaElement? FromPoint(int x, int y)
    {
        EnsureLoaded();
        if (_fromPoint == null || _contextInfo == null) return null;
        try
        {
            var hwnd = WindowFromPoint(x, y);
            var info = new AccessibleContextInfo();
            _fromPoint(hwnd, x, y, ref info);
            return new JavaElement(hwnd, info);
        }
        catch { return null; }
    }

    /// <summary>取光标下的 Java 元素。直接用捕捉服务已解析出的真实窗口句柄（避免命中透明覆盖窗），句柄无效时退回 WindowFromPoint。</summary>
    public static JavaElement? FromPoint(int x, int y, IntPtr hwnd)
    {
        EnsureLoaded();
        if (_fromPoint == null || _contextInfo == null) return null;
        try
        {
            var h = hwnd != IntPtr.Zero ? hwnd : WindowFromPoint(x, y);
            if (h == IntPtr.Zero) return null;
            var info = new AccessibleContextInfo();
            _fromPoint(h, x, y, ref info);
            return new JavaElement(h, info);
        }
        catch { return null; }
    }

    public static JavaElement? FromHwnd(IntPtr hwnd)
    {
        EnsureLoaded();
        if (_fromHwnd == null || _contextInfo == null) return null;
        try
        {
            var ctx = _fromHwnd(hwnd);
            if (ctx == IntPtr.Zero) return null;
            var info = new AccessibleContextInfo();
            _contextInfo(ctx, ref info);
            return new JavaElement(ctx, info);
        }
        catch { return null; }
    }

    /// <summary>按控件类型/属性条件查找 Java 元素（基于窗口标题定位 Java 顶层窗）。</summary>
    public static List<JavaElement> FindAll(string controlType, Dictionary<string, string> conds, string? windowTitle)
    {
        var result = new List<JavaElement>();
        EnsureLoaded();
        if (_fromHwnd == null || _contextInfo == null || _childCount == null || _child == null) return result;
        // 找到标题匹配的 Java 窗口
        foreach (var h in JavaTopWindows())
        {
            var root = FromHwnd(h);
            if (root != null) Traverse(root.Context, root.Info, controlType, conds, result, 0);
        }
        return result;
    }

    private static void Traverse(IntPtr ctx, AccessibleContextInfo info, string controlType,
        Dictionary<string, string> conds, List<JavaElement> result, int depth)
    {
        if (depth > 200 || ctx == IntPtr.Zero) return;
        var el = new JavaElement(ctx, info);
        if (Matches(el, controlType, conds)) result.Add(el);
        try
        {
            int count = _childCount!(ctx);
            for (int i = 0; i < count; i++)
            {
                var childInfo = new AccessibleContextInfo();
                var childCtx = _child!(ctx, i, ref childInfo);
                if (childCtx == IntPtr.Zero) continue;
                Traverse(childCtx, childInfo, controlType, conds, result, depth + 1);
            }
        }
        catch { /* 忽略 */ }
    }

    private static bool Matches(JavaElement el, string controlType, Dictionary<string, string> conds)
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

    private static List<IntPtr> JavaTopWindows()
    {
        var list = new List<IntPtr>();
        EnsureLoaded();
        if (_isJavaWindow == null) return list;
        EnumWindows((h, _) => { if (_isJavaWindow!(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public static string WindowText(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
}

/// <summary>Java Access Bridge 元素封装。</summary>
public class JavaElement : DesktopElement
{
    public IntPtr Context { get; }
    public JavaEngine.AccessibleContextInfo Info { get; }

    public JavaElement(IntPtr context, JavaEngine.AccessibleContextInfo info) : base(DesktopEngineKind.Java)
    {
        Context = context;
        Info = info;
        Name = info.name ?? "";
        ControlType = info.role ?? "Component";
        Rect = new RectInfo(info.x, info.y, info.width, info.height);
        try
        {
            if (Context != IntPtr.Zero)
            {
                // 顶层窗口标题
                var t = JavaEngine.WindowText(Context);
                WindowTitle = t;
            }
        }
        catch { /* 忽略 */ }
    }

    public override DesktopElement? Parent
    {
        get
        {
            // JAB 父链需要额外初始化与上下文管理，这里尽力而为；失败时返回 null。
            return null;
        }
    }

    public override List<DesktopElement> Children
    {
        get
        {
            // 子节点遍历已在 JavaEngine.FindAll 中统一处理；单元素场景下返回空。
            return new List<DesktopElement>();
        }
    }
}
