using System.IO;
using System.Windows;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner;

public partial class App : Application
{
    private AutoSaveService? _autoSaveService;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            var msg = ex != null
                ? $"未处理的异常: {ex.Message}\n\n{ex.StackTrace}"
                : $"未处理的异常: {args.ExceptionObject}";
            WriteCrashLog("AppDomain.UnhandledException", ex, msg);
            MessageBox.Show(msg,
                "RPA 流程设计器", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        DispatcherUnhandledException += (sender, args) =>
        {
            var ex = args.Exception;
            var msg = $"UI 线程异常: {ex.Message}\n\n{ex.StackTrace}";
            WriteCrashLog("DispatcherUnhandledException", ex, msg);
            MessageBox.Show(msg,
                "RPA 流程设计器", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        // 直接打开主窗口（影刀风格）
        var main = new MainWindow();
        main.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _autoSaveService?.Dispose();
        base.OnExit(e);
    }

    public void SetAutoSaveService(AutoSaveService service)
    {
        _autoSaveService = service;
    }

    private void App_Startup(object sender, StartupEventArgs e)
    {
    }

    /// <summary>把崩溃堆栈写入工作目录下的 rpa_crash.log，便于无 GUI 时回查。</summary>
    private static void WriteCrashLog(string source, Exception? ex, string userMessage)
    {
        try
        {
            var path = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                "RpaFlowDesigner", "rpa_crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}\r\n" +
                (ex != null ? ex.ToString() : userMessage) +
                "\r\n\r\n");
        }
        catch { /* 写日志本身失败不抛出 */ }
    }
}
