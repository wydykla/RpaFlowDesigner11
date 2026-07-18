using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>系统操作命令执行引擎（进程/环境/信息，零外部依赖）</summary>
public class SystemAutomationEngine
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
                "ExecuteCommand" => ExecCommand(S("Command"), S("WorkingDirectory"), CommandHelpers.ToBool(S("WaitForExit"))),
                "RunProgram" => RunProgram(S("FilePath"), S("Arguments")),
                "Wait" or "Delay" => Wait(I("Milliseconds", 1000)),
                "GetSystemInfo" => GetInfo(S("InfoType")),
                _ => CommandExecutionResult.Fail($"未实现的系统命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private static CommandExecutionResult ExecCommand(string command, string workDir, bool wait)
    {
        if (string.IsNullOrWhiteSpace(command)) return CommandExecutionResult.Fail("命令为空");
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c {command}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(workDir) && Directory.Exists(workDir))
            psi.WorkingDirectory = workDir;

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动命令进程");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        if (wait) proc.WaitForExit();

        var msg = string.IsNullOrEmpty(stderr) ? "命令执行完成" : "命令执行完成（含错误输出）";
        return CommandExecutionResult.Ok(msg, string.IsNullOrEmpty(stdout) ? stderr : stdout);
    }

    private static CommandExecutionResult RunProgram(string filePath, string arguments)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return CommandExecutionResult.Fail("程序路径为空");
        var psi = new ProcessStartInfo
        {
            FileName = filePath,
            Arguments = arguments ?? "",
            UseShellExecute = true
        };
        using var proc = Process.Start(psi);
        return proc == null
            ? CommandExecutionResult.Fail("程序启动失败")
            : CommandExecutionResult.Ok($"已启动程序: {filePath} (PID={proc.Id})", proc.Id.ToString());
    }

    private static CommandExecutionResult Wait(int ms)
    {
        if (ms < 0) ms = 0;
        Thread.Sleep(ms);
        return CommandExecutionResult.Ok($"已等待 {ms} 毫秒");
    }

    private static CommandExecutionResult GetInfo(string infoType)
    {
        infoType = (infoType ?? "OS").Trim().ToUpperInvariant();
        try
        {
            string result = infoType switch
            {
                "CPU" => $"逻辑处理器数={Environment.ProcessorCount}",
                "MEMORY" => GetMemoryInfo(),
                "DISK" => GetDiskInfo(),
                "NETWORK" => $"机器名={Environment.MachineName}; 用户名={Environment.UserName}",
                "OS" => GetOsInfo(),
                _ => GetOsInfo() + "\n" + GetMemoryInfo() + "\n" + GetDiskInfo()
            };
            return CommandExecutionResult.Ok($"系统信息({infoType}):\n{result}", result);
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"获取系统信息失败: {ex.Message}");
        }
    }

    private static string GetOsInfo()
        => $"OS={RuntimeInformation.OSDescription}; 框架={RuntimeInformation.FrameworkDescription}; 机器名={Environment.MachineName}; 用户名={Environment.UserName}";

    private static string GetDiskInfo()
    {
        var infos = DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => $"{d.Name} 总={d.TotalSize / 1024 / 1024 / 1024}GB 可用={d.AvailableFreeSpace / 1024 / 1024 / 1024}GB");
        return "磁盘:\n" + string.Join("\n", infos);
    }

    private static string GetMemoryInfo()
    {
        var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref ms))
        {
            long total = (long)(ms.ullTotalPhys / (1024 * 1024));
            long avail = (long)(ms.ullAvailPhys / (1024 * 1024));
            return $"总内存={total} MB; 可用={avail} MB; 已用={total - avail} MB";
        }
        return $"可用内存(CLR)={GC.GetTotalMemory(false) / 1024 / 1024} MB（近似值）";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
