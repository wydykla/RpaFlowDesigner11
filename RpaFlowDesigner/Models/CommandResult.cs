namespace RpaFlowDesigner.Models;

/// <summary>所有命令类别统一的执行结果（区别于 DesktopAutomationEngine 的 DesktopExecutionResult / WebSelectorBridge 的 WebExecResult）</summary>
public class CommandExecutionResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public string? Output { get; init; }
    public object? Data { get; init; }

    /// <summary>执行后需要写回流程变量的集合（如 ReadCell 的 VariableName）</summary>
    public Dictionary<string, object>? CapturedVariables { get; init; }

    public static CommandExecutionResult Ok(string message, string? output = null, object? data = null)
        => new() { Success = true, Message = message, Output = output, Data = data };

    public static CommandExecutionResult Fail(string message)
        => new() { Success = false, Message = message };
}
