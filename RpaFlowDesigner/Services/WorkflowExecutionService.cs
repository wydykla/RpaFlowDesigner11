using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>工作流执行引擎（控制流解释器 + 按类别分派到真实执行引擎）</summary>
public class WorkflowExecutionService
{
    private readonly BreakpointService _breakpointService;
    private readonly DesktopAutomationEngine _desktopEngine = new();
    private readonly WebSelectorBridge _webBridge;

    // 各分类真实执行引擎
    private readonly MouseKeyboardEngine _mouseKb = new();
    private readonly FileAutomationEngine _file = new();
    private readonly SystemAutomationEngine _system = new();
    private readonly ExcelAutomationEngine _excel = new();
    private readonly DatabaseAutomationEngine _db = new();
    private readonly EmailAutomationEngine _email = new();
    private readonly AiNlpAutomationEngine _ai = new();
    private readonly PythonAutomationEngine _python = new();

    private CancellationTokenSource? _cts;
    private WorkflowProject? _currentProject;
    /// <summary>流程终止标志（由「错误策略=终止」置位，用于干净地停止递归遍历，而不是靠抛异常）</summary>
    private bool _aborted;

    // 控制流运行时状态
    private readonly Dictionary<string, LoopState> _loopStates = new();
    private readonly Stack<LoopState> _loopStack = new();
    private readonly HashSet<string> _brokenLoops = new();
    private readonly HashSet<string> _loopExited = new();

    public event EventHandler<WorkflowExecutionState>? StateChanged;
    public event EventHandler<ExecutionLogEntry>? LogEntryAdded;
    public event EventHandler<string>? NodeExecutionStarted;
    public event EventHandler<string>? NodeExecutionCompleted;
    public event EventHandler? ExecutionCompleted;
    public event EventHandler<string>? BreakpointHit;
    public event EventHandler<NodePerformanceMetric>? NodePerformanceUpdated;

    public WorkflowExecutionState CurrentState { get; private set; } = WorkflowExecutionState.Idle;
    public string? CurrentNodeId { get; private set; }
    public bool IsWorkflowLoaded => _currentProject != null;
    public Dictionary<string, object> VariableContext { get; } = new();

    /// <summary>最近一次捕获的桌面元素（供空选择器自动回填，由 ViewModel 写入）</summary>
    public ICapturedElement? LastDesktopCapture { get; set; }

    public ObservableCollection<ExecutionLogEntry> ExecutionLog { get; } = new();
    public ObservableCollection<NodePerformanceMetric> PerformanceMetrics { get; } = new();
    public long TotalExecutionDurationMs { get; private set; }

    // 运行日志落盘（纯文本日志，含异常堆栈；组件内不截图）
    private StreamWriter? _runLogWriter;
    private readonly object _logLock = new();

    public WorkflowExecutionService(BreakpointService breakpointService, WebSelectorBridge webBridge)
    {
        _breakpointService = breakpointService;
        _webBridge = webBridge;
    }

    public void LoadWorkflow(WorkflowProject project)
    {
        _currentProject = project;
        PerformanceMetrics.Clear();
        ExecutionLog.Clear();
        VariableContext.Clear();
        _loopStates.Clear();
        _loopStack.Clear();
        _brokenLoops.Clear();
        _loopExited.Clear();
        foreach (var variable in project.Variables)
            VariableContext[variable.Name] = variable.DefaultValue ?? string.Empty;
    }

    public async Task RunAsync()
    {
        if (_currentProject == null) return;
        OpenRunLog();
        _cts = new CancellationTokenSource();
        _loopStates.Clear();
        _loopStack.Clear();
        _brokenLoops.Clear();
        _loopExited.Clear();
        SetState(WorkflowExecutionState.Running);
        ResetNodeExecutionStyles();
        _aborted = false;

        try
        {
            var sw = Stopwatch.StartNew();
            // 执行入口为序列中的第一个节点（已取消「开始」节点概念）
            var startNode = _currentProject.Nodes.FirstOrDefault(n => n.NodeType != NodeType.Start)
                            ?? _currentProject.Nodes.FirstOrDefault();
            if (startNode != null)
                await ExecuteNodeAsync(startNode, _cts.Token);
            sw.Stop();
            TotalExecutionDurationMs = sw.ElapsedMilliseconds;
            // 若因「错误策略=终止」而中途停止，则标记为失败；否则正常完成
            if (_aborted)
            {
                SetState(WorkflowExecutionState.Failed);
                ExecutionCompleted?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                SetState(WorkflowExecutionState.Completed);
                ExecutionCompleted?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            SetState(WorkflowExecutionState.Stopped);
        }
        catch (Exception ex)
        {
            AddLogEntry(new ExecutionLogEntry
            {
                Message = $"执行失败:\n{ExceptionDetails(ex)}",
                Level = LogLevel.Error,
                NodeId = CurrentNodeId ?? string.Empty,
                StepIndex = _currentProject?.Nodes.FirstOrDefault(n => n.Id == (CurrentNodeId ?? string.Empty)) is { } curNode
                    ? GetStepIndex(curNode) : 0
            });
            SetState(WorkflowExecutionState.Failed);
            ExecutionCompleted?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            CloseRunLog();
        }
    }

    /// <summary>执行单个节点核心逻辑（动作执行 + 日志 + 性能指标 + 执行状态着色 + 错误策略），不负责遍历下一个节点</summary>
    private async Task ExecuteNodeCoreAsync(WorkflowNode node, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CurrentNodeId = node.Id;

        // 标记为「运行中」：蓝色高亮
        node.IsExecutionHighlighted = true;
        node.IsExecutionSuccess = false;
        node.IsExecutionFailed = false;
        NodeExecutionStarted?.Invoke(this, node.Id);

        var nodeSw = Stopwatch.StartNew();
        AddLogEntry(new ExecutionLogEntry
        {
            NodeId = node.Id,
            NodeName = node.Name,
            Message = $"执行节点: {node.Name}",
            Level = LogLevel.Info,
            StepIndex = GetStepIndex(node)
        });

        // 执行一次，得到 (是否成功, 消息)
        var (success, message) = await ExecuteByCategoryAsync(node);

        // 失败：按节点错误策略处理（默认「终止」）
        if (!success)
        {
            var strategy = node.ErrorHandling.Strategy;
            if (strategy == ErrorHandlingStrategy.Retry)
            {
                var retriesLeft = node.ErrorHandling.MaxRetries;
                while (!success && retriesLeft > 0)
                {
                    AddLogEntry(new ExecutionLogEntry
                    {
                        NodeId = node.Id,
                        NodeName = node.Name,
                        Message = $"⏳ 执行失败，重试（剩余 {retriesLeft} 次）: {message}",
                        Level = LogLevel.Warning,
                        StepIndex = GetStepIndex(node)
                    });
                    await Task.Delay(node.ErrorHandling.RetryDelayMs, token);
                    (success, message) = await ExecuteByCategoryAsync(node);
                    retriesLeft--;
                }
            }

            if (!success)
            {
                if (strategy == ErrorHandlingStrategy.Continue)
                {
                    // 继续：标红但不中断流程
                    node.IsExecutionHighlighted = false;
                    node.IsExecutionFailed = true;
                    AddLogEntry(new ExecutionLogEntry
                    {
                        NodeId = node.Id,
                        NodeName = node.Name,
                        Message = $"⚠ 节点执行失败，但策略为「继续」，流程继续: {message}",
                        Level = LogLevel.Error,
                        StepIndex = GetStepIndex(node)
                    });
                }
                else
                {
                    // 终止（Terminate，或 Retry 后仍失败）：置位标志并干净退出，不抛异常
                    node.IsExecutionHighlighted = false;
                    node.IsExecutionFailed = true;
                    _aborted = true;
                    AddLogEntry(new ExecutionLogEntry
                    {
                        NodeId = node.Id,
                        NodeName = node.Name,
                        Message = $"❌ 节点「{node.Name}」执行失败，流程已终止: {message}",
                        Level = LogLevel.Error,
                        StepIndex = GetStepIndex(node)
                    });
                    return;
                }
            }
        }

        if (success)
        {
            // 成功：绿色高亮
            node.IsExecutionHighlighted = false;
            node.IsExecutionSuccess = true;
        }

        nodeSw.Stop();
        var metric = PerformanceMetrics.FirstOrDefault(m => m.NodeId == node.Id);
        if (metric == null)
        {
            metric = new NodePerformanceMetric { NodeId = node.Id, NodeName = node.Name };
            PerformanceMetrics.Add(metric);
        }
        metric.ExecutionCount++;
        metric.TotalDurationMs += nodeSw.ElapsedMilliseconds;
        metric.AverageDurationMs = metric.TotalDurationMs / metric.ExecutionCount;
        metric.MaxDurationMs = Math.Max(metric.MaxDurationMs, nodeSw.ElapsedMilliseconds);
        metric.IsSlowNode = metric.AverageDurationMs > 5000;
        NodePerformanceUpdated?.Invoke(this, metric);
        NodeExecutionCompleted?.Invoke(this, node.Id);
    }

    /// <summary>按类别分派到真实执行引擎，执行一次；返回 (是否成功, 消息)。内部异常也视为失败。</summary>
    private async Task<(bool ok, string message)> ExecuteByCategoryAsync(WorkflowNode node)
    {
        var cmdName = string.IsNullOrEmpty(node.CommandName) ? MapDisplayNameToName(node.Name) : node.CommandName;
        var category = node.Category;
        try
        {
            if (category == "DesktopAutomation")
            {
                _desktopEngine.LastCapturedElement = LastDesktopCapture;
                var result = await Task.Run(() => _desktopEngine.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, result.Message, result.Success ? LogLevel.Info : LogLevel.Error));
                return (result.Success, result.Message);
            }
            else if (category == "WebAutomation")
            {
                if (cmdName == "OpenPage")
                {
                    await OpenPageInBrowser(node);
                    return (true, "打开页面");
                }
                if (cmdName == "TakeScreenshot")
                {
                    await TakeScreenshot(node);
                    return (true, "截图");
                }
                var webResult = await Task.Run(() => _webBridge.ExecuteWebActionAsync(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node,
                    webResult.Ok ? $"✅ {webResult.Data ?? "网页动作执行成功"}" : $"⚠ 网页执行失败: {webResult.Error}",
                    webResult.Ok ? LogLevel.Info : LogLevel.Error));
                return (webResult.Ok, webResult.Error ?? "网页动作执行失败");
            }
            else if (category == "MouseAndKeyboard")
            {
                var r = await Task.Run(() => _mouseKb.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "FileAndFolder")
            {
                var r = await Task.Run(() => _file.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "SystemOperations")
            {
                if (cmdName == "WriteLog")
                {
                    var level = GetParam(node, "Level").Trim() switch
                    {
                        "Debug" => LogLevel.Debug,
                        "Warning" => LogLevel.Warning,
                        "Error" => LogLevel.Error,
                        _ => LogLevel.Info
                    };
                    // 按「解析变量」开关决定：开启 → 替换 {变量名}；关闭 → 原样输出字面文本
                    var isVarStr = node.Parameters.FirstOrDefault(p => p.Name == "IsVariable")?.Value?
                        .Trim().ToLowerInvariant();
                    var resolveVars = isVarStr != "false"; // 默认解析（兼容旧节点）
                    var message = resolveVars
                        ? GetParam(node, "Message")
                        : (node.Parameters.FirstOrDefault(p => p.Name == "Message")?.Value ?? "");
                    AddLogEntry(Log(node, $"📝 {message}", level));
                    return (true, $"已记录日志: {message}");
                }
                var r = await Task.Run(() => _system.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "ExcelOperations")
            {
                var r = await Task.Run(() => _excel.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "DatabaseOperations")
            {
                var r = await Task.Run(() => _db.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "EmailOperations")
            {
                var r = await Task.Run(() => _email.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "AiAndNlp")
            {
                var r = await Task.Run(() => _ai.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "CustomPython")
            {
                var r = await Task.Run(() => _python.Execute(cmdName, GetParamDict(node), VariableContext));
                AddLogEntry(Log(node, r.Message, r.Success ? LogLevel.Info : LogLevel.Error));
                return (r.Success, r.Message);
            }
            else if (category == "LogicControl")
            {
                AddLogEntry(Log(node, $"控制节点: {node.Name}", LogLevel.Info));
                return (true, "控制节点");
            }
            else
            {
                AddLogEntry(Log(node, $"未知类别「{category}」，无法执行", LogLevel.Warning));
                return (true, "未知类别");
            }
        }
        catch (Exception ex)
        {
            AddLogEntry(Log(node, $"执行异常:\n{ExceptionDetails(ex)}", LogLevel.Error));
            return (false, ExceptionDetails(ex));
        }
    }

    /// <summary>控制流解释器：执行节点并记录日志/性能，然后按节点类型选择出口</summary>
    private async Task ExecuteNodeAsync(WorkflowNode node, CancellationToken token)
    {
        if (_aborted) return; // 已有步骤失败并选择「终止」，停止后续遍历
        token.ThrowIfCancellationRequested();

        while (CurrentState == WorkflowExecutionState.Paused)
            await Task.Delay(100, token);

        if (_breakpointService.ShouldBreak(node.Id, VariableContext))
        {
            SetState(WorkflowExecutionState.Paused);
            BreakpointHit?.Invoke(this, node.Id);
        }

        await ExecuteNodeCoreAsync(node, token);

        if (_aborted) return; // 本节点失败触发终止，不再查找后续节点

        if (CurrentState == WorkflowExecutionState.Stepping)
            SetState(WorkflowExecutionState.Paused);
        else
        {
            var cmd = string.IsNullOrEmpty(node.CommandName) ? node.Name : node.CommandName;
            switch (cmd)
            {
                case "IfCondition":
                    await HandleIf(node, token);
                    return;
                case "ForLoop":
                case "WhileLoop":
                    await HandleLoop(node, token);
                    return;
                case "Break":
                    await HandleBreak();
                    return;
                case "Continue":
                    await HandleContinue();
                    return;
                case "TryCatch":
                    await HandleTryCatch(node, token);
                    return;
                case "End":
                    return; // 流程终点
                default:
                    foreach (var next in Targets(node, ConnectionType.Sequential))
                        await ExecuteNodeAsync(next, token);
                    return;
            }
        }
    }

    // ============ 条件分支 ============
    /// <summary>
    /// 处理 If 条件块：求值表达式，只执行 then 或 else 分支；执行完毕后跳到 EndIf 之后的节点，
    /// 而不是沿顺序链漏进另一个分支。分支内部节点之间仍通过 RelinkChain 生成的 Sequential 连接顺序执行。
    /// </summary>
    private async Task HandleIf(WorkflowNode node, CancellationToken token)
    {
        if (_currentProject == null) return;
        var nodes = _currentProject.Nodes;
        int idx = nodes.IndexOf(node);
        if (idx < 0) return;

        // 定位配对的 Else/ElseIf 与 EndIf（深度计数处理嵌套 If）
        int elseIdx = -1, endIdx = -1, depth = 0;
        for (int k = idx + 1; k < nodes.Count; k++)
        {
            var cn = nodes[k].CommandName;
            if (cn is "IfCondition" or "ForLoop" or "WhileLoop" or "TryCatch") depth++;
            else if (cn == "EndIf") { if (depth == 0) { endIdx = k; break; } depth--; }
            else if (depth == 0 && (cn is "Else" or "ElseIf")) { if (elseIdx < 0) elseIdx = k; }
        }

        if (endIdx < 0)
        {
            // 没有 EndIf：退化为顺序执行后续（旧行为，不分支）
            foreach (var next in Targets(node, ConnectionType.Sequential))
                await ExecuteNodeAsync(next, token);
            return;
        }

        bool val = ExpressionEvaluator.Eval(GetParam(node, "Expression"), VariableContext);

        // 选定分支的节点区间 [branchStart, branchEndExclusive)
        int branchStart = val ? idx + 1 : (elseIdx >= 0 ? elseIdx + 1 : endIdx + 1);
        int branchEndExclusive = val ? (elseIdx >= 0 ? elseIdx : endIdx) : endIdx;

        if (branchStart < branchEndExclusive)
            await ExecuteNodeAsync(nodes[branchStart], token);

        // 分支执行完后，跳到 EndIf 之后的节点继续（绕过另一分支与 EndIf 标记本身）
        if (endIdx + 1 < nodes.Count)
            await ExecuteNodeAsync(nodes[endIdx + 1], token);
    }

    // ============ 循环 ============
    private async Task HandleLoop(WorkflowNode node, CancellationToken token)
    {
        var state = _loopStates.GetValueOrDefault(node.Id);
        if (state == null)
        {
            state = InitLoopState(node);
            _loopStates[node.Id] = state;
            _loopStack.Push(state);
            AddLogEntry(Log(node, $"进入循环 {node.Name}", LogLevel.Info));
        }
        else
        {
            state.Advance();
        }

        if (_brokenLoops.Contains(node.Id) || _loopExited.Contains(node.Id))
        {
            await EndLoop(node);
            return;
        }

        if (!state.ShouldContinue(VariableContext))
        {
            AddLogEntry(Log(node, $"循环结束 {node.Name}", LogLevel.Info));
            await EndLoop(node);
            return;
        }

        state.Apply(VariableContext);
        var body = Targets(node, ConnectionType.Loop).ToList();
        if (body.Count == 0)
            body = Targets(node, ConnectionType.Sequential).ToList();
        foreach (var next in body)
            await ExecuteNodeAsync(next, token);
        // body 末尾节点通过 Sequential 连接回到本循环节点 in → 触发回边（再次进入 HandleLoop）
    }

    private async Task EndLoop(WorkflowNode node)
    {
        if (_loopExited.Contains(node.Id)) return;
        _loopExited.Add(node.Id);
        _loopStates.Remove(node.Id);
        while (_loopStack.Count > 0 && _loopStack.Peek().LoopNodeId == node.Id)
            _loopStack.Pop();
        _brokenLoops.Remove(node.Id);
        var token = _cts?.Token ?? CancellationToken.None;
        foreach (var next in Targets(node, ConnectionType.Sequential))
            await ExecuteNodeAsync(next, token);
    }

    private async Task HandleBreak()
    {
        if (_loopStack.Count == 0) return;
        var loop = _loopStack.Peek();
        _brokenLoops.Add(loop.LoopNodeId);
        var loopNode = _currentProject?.Nodes.FirstOrDefault(n => n.Id == loop.LoopNodeId);
        if (loopNode != null) await EndLoop(loopNode);
    }

    private async Task HandleContinue()
    {
        if (_loopStack.Count == 0) return;
        var loop = _loopStack.Peek();
        loop.ContinueRequested = true;
        var loopNode = _currentProject?.Nodes.FirstOrDefault(n => n.Id == loop.LoopNodeId);
        if (loopNode != null)
            await ExecuteNodeAsync(loopNode, _cts?.Token ?? CancellationToken.None);
    }

    // ============ 异常捕获 ============
    private async Task HandleTryCatch(WorkflowNode node, CancellationToken token)
    {
        var body = Targets(node, ConnectionType.Loop).ToList();
        if (body.Count == 0)
            body = Targets(node, ConnectionType.Sequential).ToList();

        Exception? caught = null;
        try
        {
            foreach (var next in body)
                await ExecuteNodeAsync(next, token);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { caught = ex; }

        if (caught != null)
        {
            var errVar = GetParam(node, "ErrorMessage");
            if (!string.IsNullOrWhiteSpace(errVar))
                VariableContext[errVar] = caught.Message;
            AddLogEntry(Log(node, $"捕获异常:\n{ExceptionDetails(caught)}", LogLevel.Warning));
            var err = Targets(node, ConnectionType.Error).ToList();
            foreach (var next in err)
                await ExecuteNodeAsync(next, token);
        }

        foreach (var next in Targets(node, ConnectionType.Sequential))
            await ExecuteNodeAsync(next, token);
    }

    // ============ 工具 ============
    private LoopState InitLoopState(WorkflowNode node)
    {
        var s = new LoopState { LoopNodeId = node.Id };
        if (node.CommandName == "WhileLoop")
        {
            s.Kind = "While";
            s.WhileCondition = GetParam(node, "Condition");
            s.WhileMax = CommandHelpers.ToInt(GetParam(node, "MaxIterations"), 1000);
        }
        else // ForLoop
        {
            s.Kind = "For";
            s.ForStart = CommandHelpers.ToInt(GetParam(node, "Start"), 0);
            s.ForEnd = CommandHelpers.ToInt(GetParam(node, "End"), 10);
            s.ForStep = CommandHelpers.ToInt(GetParam(node, "Step"), 1);
            s.ForCurrent = s.ForStart;
            s.LoopVariable = GetParam(node, "LoopVariable");
        }
        return s;
    }

    private async Task OpenPageInBrowser(WorkflowNode node)
    {
        var url = GetParam(node, "Url");
        if (string.IsNullOrWhiteSpace(url)) { AddLogEntry(Log(node, "URL 为空", LogLevel.Error)); return; }
        var browser = GetParam(node, "Browser");
        try
        {
            LaunchBrowser(url, browser);
            var label = string.IsNullOrWhiteSpace(browser) || browser == "默认"
                ? "系统默认浏览器" : browser;
            AddLogEntry(Log(node, $"已用 {label} 打开页面: {url}", LogLevel.Info));
        }
        catch (Exception ex)
        {
            AddLogEntry(Log(node, $"打开页面失败: {ex.Message}", LogLevel.Error));
        }
    }

    /// <summary>按所选浏览器打开 URL；找不到指定浏览器时回退到系统默认浏览器。</summary>
    private static void LaunchBrowser(string url, string browser)
    {
        browser = (browser ?? "默认").Trim();
        if (browser == "默认" || browser == "")
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            return;
        }

        var (exe, args) = browser switch
        {
            "Chrome" => ("chrome", $"--new-window \"{url}\""),
            "Edge" => ("msedge", $"--new-window \"{url}\""),
            "Firefox" => ("firefox", $"-new-window \"{url}\""),
            _ => (browser, $"\"{url}\"")
        };

        try
        {
            // UseShellExecute=true 时 Windows 会通过 App Paths / PATH 解析可执行文件名
            Process.Start(new ProcessStartInfo { FileName = exe, Arguments = args, UseShellExecute = true });
        }
        catch
        {
            // 指定浏览器不可用（未安装/不在 PATH），回退系统默认浏览器
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
    }

    private async Task TakeScreenshot(WorkflowNode node)
    {
        var path = GetParam(node, "SavePath");
        if (string.IsNullOrWhiteSpace(path)) path = "screenshot.png";
        var webResult = await Task.Run(() => _webBridge.ExecuteWebActionAsync("TakeScreenshot", GetParamDict(node), VariableContext));
        if (webResult.Ok && !string.IsNullOrEmpty(webResult.Data) && webResult.Data.StartsWith("data:image"))
        {
            try
            {
                SaveDataUrlToFile(webResult.Data, path);
                AddLogEntry(Log(node, $"✅ 截图已保存到: {path}", LogLevel.Info));
            }
            catch (Exception ex)
            {
                AddLogEntry(Log(node, $"截图已生成但保存失败: {ex.Message}", LogLevel.Error));
            }
        }
        else
        {
            AddLogEntry(Log(node,
                webResult.Ok ? $"✅ 截图完成（{webResult.Data?.Length ?? 0} 字节）" : $"⚠ 截图失败: {webResult.Error}",
                webResult.Ok ? LogLevel.Info : LogLevel.Error));
        }
    }

    private static void SaveDataUrlToFile(string dataUrl, string path)
    {
        var comma = dataUrl.IndexOf(',');
        if (comma < 0) throw new InvalidOperationException("无效的 data URL");
        var bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1));
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, bytes);
    }

    private IEnumerable<WorkflowNode> Targets(WorkflowNode node, ConnectionType type)
    {
        if (_currentProject == null) yield break;
        foreach (var c in _currentProject.Connections.Where(c => c.SourceNodeId == node.Id && c.ConnectionType == type))
        {
            var n = _currentProject.Nodes.FirstOrDefault(x => x.Id == c.TargetNodeId);
            if (n != null) yield return n;
        }
    }

    private string GetParam(WorkflowNode node, string name)
    {
        var p = node.Parameters.FirstOrDefault(x => x.Name == name);
        return p == null ? "" : CommandHelpers.Resolve(p.Value ?? "", VariableContext);
    }

    private static Dictionary<string, string> GetParamDict(WorkflowNode node)
    {
        var dict = new Dictionary<string, string>();
        foreach (var p in node.Parameters)
            dict[p.Name] = p.Value ?? "";
        return dict;
    }

    private static string MapDisplayNameToName(string displayName) => displayName.Trim() switch
    {
        "点击窗口" => "ClickWindow",
        "输入按键" => "SendKeys",
        "获取窗口信息" => "GetWindowInfo",
        "激活窗口" => "ActivateWindow",
        "关闭窗口" => "CloseWindow",
        _ => displayName
    };

    /// <summary>计算节点在流程中的步骤序号（从 1 开始；找不到返回 0）</summary>
    private int GetStepIndex(WorkflowNode node)
    {
        if (_currentProject == null) return 0;
        var idx = _currentProject.Nodes.IndexOf(node);
        return idx >= 0 ? idx + 1 : 0;
    }

    /// <summary>按节点构造一条日志，并自动填入其步骤序号</summary>
    private ExecutionLogEntry Log(WorkflowNode node, string message, LogLevel level) => new()
    {
        NodeId = node.Id,
        NodeName = node.Name,
        Message = message,
        Level = level,
        StepIndex = GetStepIndex(node)
    };

    /// <summary>单独运行一个节点（影刀式「运行此指令」）：只执行该节点本身，不遍历后续节点</summary>
    public async Task RunSingleNodeAsync(WorkflowNode node)
    {
        if (node == null || !IsWorkflowLoaded) return;
        OpenRunLog();
        _cts = new CancellationTokenSource();
        SetState(WorkflowExecutionState.Running);
        ResetNodeExecutionStyles();
        _aborted = false;
        try
        {
            await ExecuteNodeCoreAsync(node, _cts.Token);
            SetState(WorkflowExecutionState.Completed);
            ExecutionCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            SetState(WorkflowExecutionState.Stopped);
        }
        catch (Exception ex)
        {
            AddLogEntry(new ExecutionLogEntry
            {
                Message = $"执行失败:\n{ExceptionDetails(ex)}",
                Level = LogLevel.Error,
                NodeId = node.Id,
                StepIndex = GetStepIndex(node)
            });
            SetState(WorkflowExecutionState.Failed);
            ExecutionCompleted?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            CloseRunLog();
        }
    }

    /// <summary>按顺序运行一组节点（多选模式「运行选中命令」）：依次执行每个节点本身，不遍历其后续节点</summary>
    public async Task RunMultipleNodesAsync(IReadOnlyList<WorkflowNode> nodes)
    {
        if (nodes == null || nodes.Count == 0 || !IsWorkflowLoaded) return;
        OpenRunLog();
        _cts = new CancellationTokenSource();
        SetState(WorkflowExecutionState.Running);
        ResetNodeExecutionStyles();
        _aborted = false;
        try
        {
            foreach (var node in nodes)
            {
                if (_cts.Token.IsCancellationRequested) break;
                await ExecuteNodeCoreAsync(node, _cts.Token);
            }
            SetState(WorkflowExecutionState.Completed);
            ExecutionCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            SetState(WorkflowExecutionState.Stopped);
        }
        catch (Exception ex)
        {
            AddLogEntry(new ExecutionLogEntry
            {
                Message = $"执行失败:\n{ExceptionDetails(ex)}",
                Level = LogLevel.Error
            });
            SetState(WorkflowExecutionState.Failed);
            ExecutionCompleted?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            CloseRunLog();
        }
    }

    public void Pause()
    {
        if (CurrentState == WorkflowExecutionState.Running || CurrentState == WorkflowExecutionState.Stepping)
            SetState(WorkflowExecutionState.Paused);
    }

    public void Resume()
    {
        if (CurrentState == WorkflowExecutionState.Paused)
            SetState(WorkflowExecutionState.Running);
    }

    public void StepInto()
    {
        if (CurrentState is WorkflowExecutionState.Paused or WorkflowExecutionState.Idle)
            SetState(WorkflowExecutionState.Stepping);
    }

    public void StepOut()
    {
        if (CurrentState == WorkflowExecutionState.Paused)
            SetState(WorkflowExecutionState.Stepping);
    }

    public void Stop()
    {
        _cts?.Cancel();
        SetState(WorkflowExecutionState.Stopped);
    }

    public void Restart()
    {
        Stop();
        ExecutionLog.Clear();
        PerformanceMetrics.Clear();
        TotalExecutionDurationMs = 0;
        _ = RunAsync();
    }

    /// <summary>运行前清除所有节点的执行着色状态（高亮/成功/失败），避免上次结果残留</summary>
    private void ResetNodeExecutionStyles()
    {
        if (_currentProject == null) return;
        foreach (var n in _currentProject.Nodes)
        {
            n.IsExecutionHighlighted = false;
            n.IsExecutionSuccess = false;
            n.IsExecutionFailed = false;
        }
    }

    private void SetState(WorkflowExecutionState state)
    {
        CurrentState = state;
        StateChanged?.Invoke(this, state);
    }

    private void AddLogEntry(ExecutionLogEntry entry)
    {
        ExecutionLog.Add(entry);
        LogEntryAdded?.Invoke(this, entry);
        WriteRunLogLine(entry.Level.ToString().ToUpperInvariant(), entry.NodeId, entry.NodeName, entry.Message);
    }

    /// <summary>打开本次运行的日志文件（%LOCALAPPDATA%\RpaFlowDesigner\Logs\execution_*.log）。写盘失败不影响执行。</summary>
    private void OpenRunLog()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RpaFlowDesigner", "Logs");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"execution_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            _runLogWriter = new StreamWriter(path, append: true) { AutoFlush = true };
            WriteRunLogLine("INFO", "", "", "========== 运行开始 ==========");
        }
        catch
        {
            _runLogWriter = null; // 文件日志不可用不影响执行
        }
    }

    private void CloseRunLog()
    {
        try
        {
            WriteRunLogLine("INFO", "", "", "========== 运行结束 ==========");
            _runLogWriter?.Flush();
        }
        finally
        {
            _runLogWriter?.Dispose();
            _runLogWriter = null;
        }
    }

    private void WriteRunLogLine(string level, string nodeId, string nodeName, string message)
    {
        if (_runLogWriter == null) return;
        lock (_logLock)
        {
            try
            {
                _runLogWriter.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t[{level}]\t{nodeName}\t{message}");
            }
            catch { /* 忽略写盘异常 */ }
        }
    }

    /// <summary>展开异常的完整信息：类型 + 消息 + 内部异常链 + 堆栈，便于排查。</summary>
    private static string ExceptionDetails(Exception ex)
    {
        var sb = new System.Text.StringBuilder();
        var e = ex;
        var depth = 0;
        while (e != null)
        {
            sb.AppendLine(depth == 0
                ? $"{e.GetType().Name}: {e.Message}"
                : $"  内部异常: {e.GetType().Name}: {e.Message}");
            e = e.InnerException;
            depth++;
        }
        // 堆栈里的源码绝对路径属于本地隐私，统一去掉路径只保留「文件名:行号」，便于排查又不泄露机器目录
        var stack = ex.StackTrace ?? "（无堆栈信息）";
        stack = System.Text.RegularExpressions.Regex.Replace(
            stack, @"\s+in\s+[^\r\n:]+:line\s+", ":line ");
        sb.AppendLine(stack);
        return sb.ToString().TrimEnd();
    }

    public object? GetVariableValue(string name)
        => VariableContext.TryGetValue(name, out var value) ? value : null;

    public void SetVariableValue(string name, object value)
        => VariableContext[name] = value;

    // ============ 循环运行时状态 ============
    private class LoopState
    {
        public string LoopNodeId = "";
        public string Kind = "For";
        public string? LoopVariable;
        public bool ContinueRequested;
        public int ForCurrent, ForStart, ForEnd, ForStep;
        public int WhileIteration, WhileMax;
        public string? WhileCondition;

        public void Advance()
        {
            if (Kind == "For") ForCurrent += ForStep;
            else WhileIteration++;
        }

        public bool ShouldContinue(IDictionary<string, object> vars)
        {
            if (Kind == "For")
                return ForStep >= 0 ? ForCurrent <= ForEnd : ForCurrent >= ForEnd;
            return WhileIteration < WhileMax && ExpressionEvaluator.Eval(WhileCondition ?? "", vars);
        }

        public void Apply(Dictionary<string, object> vars)
        {
            if (!string.IsNullOrEmpty(LoopVariable))
                vars[LoopVariable] = ForCurrent;
        }
    }

    /// <summary>轻量表达式求值器：支持 {变量} 替换、==/!=/>/</>=/<= 比较，以及 &&/||（and/or）</summary>
    private static class ExpressionEvaluator
    {
        public static bool Eval(string expr, IDictionary<string, object> vars)
        {
            expr = CommandHelpers.Resolve(expr?.Trim() ?? "", vars).Trim();
            if (string.IsNullOrWhiteSpace(expr)) return false;

            if (expr.Contains("&&") || ContainsWord(expr, "and"))
                return SplitTokens(expr, new[] { "&&", " and ", " AND " }).All(IsTrue);
            if (expr.Contains("||") || ContainsWord(expr, "or"))
                return SplitTokens(expr, new[] { "||", " or ", " OR " }).Any(IsTrue);

            var op = FindOperator(expr);
            if (op != null)
            {
                var left = expr.Substring(0, op.Value.Index).Trim();
                var right = expr.Substring(op.Value.Index + op.Value.Text.Length).Trim();
                return Compare(left, op.Value.Text, right);
            }
            return IsTrue(expr);
        }

        private static bool IsTrue(string part)
        {
            part = part.Trim();
            if (bool.TryParse(part, out var b)) return b;
            if (int.TryParse(part, out var n)) return n != 0;
            if (double.TryParse(part, out var d)) return Math.Abs(d) > 1e-9;
            return !string.IsNullOrWhiteSpace(part) && part != "0";
        }

        private static bool Compare(string left, string op, string right)
        {
            if (double.TryParse(left, out var ln) && double.TryParse(right, out var rn))
                return op switch
                {
                    "==" => ln == rn, "!=" => ln != rn,
                    ">" => ln > rn, "<" => ln < rn,
                    ">=" => ln >= rn, "<=" => ln <= rn,
                    _ => false
                };
            var ls = left.Trim();
            var rs = right.Trim();
            var cmp = string.Compare(ls, rs, StringComparison.OrdinalIgnoreCase);
            return op switch
            {
                "==" => cmp == 0, "!=" => cmp != 0,
                ">" => cmp > 0, "<" => cmp < 0,
                ">=" => cmp >= 0, "<=" => cmp <= 0,
                _ => false
            };
        }

        private static (string Text, int Index)? FindOperator(string s)
        {
            string[] ops = { ">=", "<=", "!=", "==", ">", "<" };
            int best = -1; string? bestOp = null;
            foreach (var o in ops)
            {
                int i = s.IndexOf(o, StringComparison.Ordinal);
                if (i >= 0 && (best < 0 || i < best)) { best = i; bestOp = o; }
            }
            return bestOp == null ? null : (bestOp, best);
        }

        private static bool ContainsWord(string s, string word)
            => Regex.IsMatch(s, $@"\b{word}\b", RegexOptions.IgnoreCase);

        private static string[] SplitTokens(string s, string[] separators)
        {
            var parts = new List<string>();
            var current = s;
            while (current.Length > 0)
            {
                int idx = -1; string? used = null;
                foreach (var sep in separators)
                {
                    int i = current.IndexOf(sep, StringComparison.OrdinalIgnoreCase);
                    if (i >= 0 && (idx < 0 || i < idx)) { idx = i; used = sep; }
                }
                if (idx < 0) { parts.Add(current); break; }
                parts.Add(current.Substring(0, idx));
                current = current.Substring(idx + used!.Length);
            }
            return parts.ToArray();
        }
    }
}
