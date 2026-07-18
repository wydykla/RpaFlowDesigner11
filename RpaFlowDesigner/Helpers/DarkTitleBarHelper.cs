using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RpaFlowDesigner.Helpers;

/// <summary>
/// 给指定窗口的原生标题栏应用 Windows 深色模式。
/// 依赖 Win10 1903+ / Win11，调用失败时静默忽略。
/// 使用：在窗口的 OnSourceInitialized 重写中调用 <see cref="ApplyDarkTitleBar"/>。
/// </summary>
public static class DarkTitleBarHelper
{
    // Win10 1903 (build 18985) 引入，Win11 沿用同一属性。
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    // 旧版（1809）的对应值
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    /// <summary>
    /// 在窗口句柄创建后（OnSourceInitialized）调用一次即可。
    /// </summary>
    public static void ApplyDarkTitleBar(Window window)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            int useDark = 1;
            // 优先使用新版属性
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            // 旧版也尝试一次（兼容老系统不会受影响）
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref useDark, sizeof(int));
        }
        catch
        {
            // 静默忽略，避免在不支持的系统上崩溃
        }
    }
}
