using System.IO;
using System.Linq;
using System.Text;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>文件与文件夹操作命令执行引擎（基于 System.IO）</summary>
public class FileAutomationEngine
{
    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "CreateFolder" => CreateFolder(S("FolderPath")),
                "CopyFile" => CopyFile(S("SourcePath"), S("DestPath"), CommandHelpers.ToBool(S("Overwrite"))),
                "MoveFile" => MoveFile(S("SourcePath"), S("DestPath"), CommandHelpers.ToBool(S("Overwrite"))),
                "DeleteFile" => DeleteFile(S("FilePath")),
                "ReadFile" => ReadFile(S("FilePath"), S("Encoding"), S("VariableName"), variables),
                "WriteFile" => WriteFile(S("FilePath"), S("Content"), CommandHelpers.ToBool(S("Append"))),
                "ListFiles" => ListFiles(S("Path"), S("VariableName"), variables),
                _ => CommandExecutionResult.Fail($"未实现的文件命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private static CommandExecutionResult CreateFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return CommandExecutionResult.Fail("文件夹路径为空");
        Directory.CreateDirectory(path);
        return CommandExecutionResult.Ok($"已创建文件夹: {path}");
    }

    private static CommandExecutionResult CopyFile(string src, string dst, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dst))
            return CommandExecutionResult.Fail("源路径或目标路径为空");
        if (!File.Exists(src)) return CommandExecutionResult.Fail($"源文件不存在: {src}");
        File.Copy(src, dst, overwrite);
        return CommandExecutionResult.Ok($"已复制: {src} -> {dst}");
    }

    private static CommandExecutionResult MoveFile(string src, string dst, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dst))
            return CommandExecutionResult.Fail("源路径或目标路径为空");
        if (!File.Exists(src)) return CommandExecutionResult.Fail($"源文件不存在: {src}");
        if (File.Exists(dst) && overwrite) File.Delete(dst);
        File.Move(src, dst, overwrite);
        return CommandExecutionResult.Ok($"已移动: {src} -> {dst}");
    }

    private static CommandExecutionResult DeleteFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return CommandExecutionResult.Fail("文件路径为空");
        if (!File.Exists(path)) return CommandExecutionResult.Fail($"文件不存在: {path}");
        File.Delete(path);
        return CommandExecutionResult.Ok($"已删除文件: {path}");
    }

    private static CommandExecutionResult ReadFile(string path, string encoding, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(path)) return CommandExecutionResult.Fail("文件路径为空");
        if (!File.Exists(path)) return CommandExecutionResult.Fail($"文件不存在: {path}");
        Encoding enc = TryEncoding(encoding);
        var content = File.ReadAllText(path, enc);
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, content);
        return CommandExecutionResult.Ok($"已读取文件: {path}（{content.Length} 字符）", content);
    }

    private static CommandExecutionResult WriteFile(string path, string content, bool append)
    {
        if (string.IsNullOrWhiteSpace(path)) return CommandExecutionResult.Fail("文件路径为空");
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (append) File.AppendAllText(path, content ?? "");
        else File.WriteAllText(path, content ?? "");
        return CommandExecutionResult.Ok($"已写入文件: {path}（{(append ? "追加" : "覆盖")}）");
    }

    private static CommandExecutionResult ListFiles(string dir, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(dir)) dir = Directory.GetCurrentDirectory();
        if (!Directory.Exists(dir)) return CommandExecutionResult.Fail($"目录不存在: {dir}");
        var files = Directory.GetFiles(dir).Select(Path.GetFileName).ToList();
        var dirs = Directory.GetDirectories(dir).Select(d => Path.GetFileName(d) + "/").ToList();
        var all = dirs.Concat(files).ToList();
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, all);
        return CommandExecutionResult.Ok($"已列出 {all.Count} 项: {dir}", string.Join("\n", all));
    }

    private static Encoding TryEncoding(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Encoding.UTF8;
        try
        {
            return name.Trim().ToUpperInvariant() switch
            {
                "GBK" => Encoding.GetEncoding("GBK"),
                "ASCII" => Encoding.ASCII,
                "UNICODE" => Encoding.Unicode,
                _ => Encoding.GetEncoding(name)
            };
        }
        catch { return Encoding.UTF8; }
    }
}
