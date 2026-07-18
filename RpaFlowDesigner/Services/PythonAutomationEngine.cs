using System.Diagnostics;
using System.IO;
using System.Text;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 自定义 Python 命令执行引擎。通过启动本机 python 进程真实运行脚本；
/// DefineFunction 累积的函数定义会在 ExecutePython 时一并执行。
/// </summary>
public class PythonAutomationEngine
{
    private readonly List<string> _functionSegments = new();

    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "ExecutePython" => Execute(S("Script"), S("ScriptPath"), S("Arguments"), S("VariableName"), variables),
                "ImportLibrary" => Import(S("Library")),
                "DefineFunction" => Define(S("Code")),
                _ => CommandExecutionResult.Fail($"未实现的 Python 命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private CommandExecutionResult Execute(string script, string scriptPath, string arguments, string varName, IDictionary<string, object>? variables)
    {
        var code = new StringBuilder();
        foreach (var seg in _functionSegments) code.AppendLine(seg);
        if (!string.IsNullOrWhiteSpace(script)) code.AppendLine(script);

        string? tempFile = null;
        string runArgs;
        if (!string.IsNullOrWhiteSpace(scriptPath) && File.Exists(scriptPath))
        {
            runArgs = $"\"{scriptPath}\" {(arguments ?? "")}".Trim();
        }
        else
        {
            if (code.Length == 0) return CommandExecutionResult.Fail("脚本内容为空且未指定有效脚本文件");
            tempFile = Path.GetTempFileName() + ".py";
            File.WriteAllText(tempFile, code.ToString());
            runArgs = $"\"{tempFile}\" {(arguments ?? "")}".Trim();
        }

        var psi = new ProcessStartInfo
        {
            FileName = FindPython(),
            Arguments = runArgs,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 Python 进程（请确认已安装 Python 并加入 PATH）");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        if (tempFile != null) { try { File.Delete(tempFile); } catch { } }

        if (proc.ExitCode != 0)
            return CommandExecutionResult.Fail($"Python 执行失败(退出码 {proc.ExitCode}): {stderr}");

        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, stdout.Trim());
        return CommandExecutionResult.Ok($"Python 执行完成（{stdout.Length} 字符输出）", stdout.Trim());
    }

    private CommandExecutionResult Import(string library)
    {
        if (string.IsNullOrWhiteSpace(library)) return CommandExecutionResult.Fail("库名为空");
        var psi = new ProcessStartInfo
        {
            FileName = FindPython(),
            Arguments = $"-m pip install {library}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 Python 进程");
        var err = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return proc.ExitCode == 0
            ? CommandExecutionResult.Ok($"已安装 Python 库: {library}")
            : CommandExecutionResult.Fail($"安装失败: {err}");
    }

    private CommandExecutionResult Define(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return CommandExecutionResult.Fail("函数代码为空");
        _functionSegments.Add(code);
        return CommandExecutionResult.Ok($"已定义 Python 函数（共 {_functionSegments.Count} 段）");
    }

    private static string FindPython()
    {
        foreach (var name in new[] { "python", "python3", "py" })
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = name, Arguments = "--version", RedirectStandardError = true, UseShellExecute = false };
                using var p = Process.Start(psi);
                p?.WaitForExit();
                if (p != null && File.Exists(Which(name))) return name;
            }
            catch { }
        }
        return "python";
    }

    private static string Which(string name)
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        foreach (var dir in paths)
        {
            var full = Path.Combine(dir, name + ".exe");
            if (File.Exists(full)) return full;
        }
        return name;
    }
}
