using System.Collections.ObjectModel;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>调试工具栏 ViewModel</summary>
public class DebugToolbarViewModel : ObservableObject
{
    private readonly WorkflowExecutionService _executionService;
    private readonly BreakpointService _breakpointService;

    private bool _isExecuting;
    private bool _isPaused;
    private bool _canStep;
    private string _currentNodeName = string.Empty;
    private string _statusText = "就绪";
    private long _totalDuration;
    private string _thresholdText = "5000";

    public DebugToolbarViewModel(WorkflowExecutionService executionService, BreakpointService breakpointService)
    {
        _executionService = executionService;
        _breakpointService = breakpointService;

        // 订阅执行事件
        _executionService.StateChanged += OnExecutionStateChanged;
        _executionService.NodeExecutionStarted += OnNodeExecutionStarted;
        _executionService.NodeExecutionCompleted += OnNodeExecutionCompleted;
        _executionService.ExecutionCompleted += OnExecutionCompleted;

        RunCommand = new RelayCommand(Run);
        PauseCommand = new RelayCommand(Pause);
        StopCommand = new RelayCommand(Stop);
        RestartCommand = new RelayCommand(Restart);
        StepOverCommand = new RelayCommand(StepOver);
        StepIntoCommand = new RelayCommand(StepInto);
        StepOutCommand = new RelayCommand(StepOut);
        ToggleBreakpointCommand = new RelayCommand(() => ToggleBreakpoint(string.Empty, string.Empty));
        HighlightSlowNodesCommand = new RelayCommand(HighlightSlowNodes);
        ClearLogCommand = new RelayCommand(() => _executionService.ExecutionLog.Clear());
    }

    public bool IsExecuting { get => _isExecuting; set => SetProperty(ref _isExecuting, value); }
    public bool IsPaused { get => _isPaused; set => SetProperty(ref _isPaused, value); }
    public bool CanStep { get => _canStep; set => SetProperty(ref _canStep, value); }
    public string CurrentNodeName { get => _currentNodeName; set => SetProperty(ref _currentNodeName, value); }
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
    public long TotalDuration { get => _totalDuration; set => SetProperty(ref _totalDuration, value); }
    public string ThresholdText { get => _thresholdText; set => SetProperty(ref _thresholdText, value); }

    public ObservableCollection<ExecutionLogEntry> ExecutionLog => _executionService.ExecutionLog;
    public ObservableCollection<NodePerformanceMetric> PerformanceMetrics => _executionService.PerformanceMetrics;
    public ObservableCollection<Breakpoint> Breakpoints { get; } = new();

    /// <summary>运行前的准备回调（由 MainViewModel 注入）：把画布最新的节点/连线同步进当前工程并重新加载工作流。
    /// 若缺少此步，RunAsync 会基于空/过期的 _currentProject.Connections 执行，导致「只跑第一个节点」。</summary>
    public Action? PrepareRun { get; set; }

    // 执行控制命令
    public void Run()
    {
        // 先同步画布数据到工程并加载完整工作流，再运行整条流程。
        PrepareRun?.Invoke();
        _ = _executionService.RunAsync();
    }

    public void StepInto()
    {
        _executionService.StepInto();
    }

    public void StepOver()
    {
        _executionService.StepInto();
    }

    public void StepOut()
    {
        _executionService.StepOut();
    }

    public void Pause()
    {
        _executionService.Pause();
    }

    public void Stop()
    {
        _executionService.Stop();
    }

    public void Restart()
    {
        _executionService.Restart();
    }

    // 断点管理
    public void ToggleBreakpoint(string nodeId, string nodeName)
    {
        _breakpointService.ToggleBreakpoint(nodeId, nodeName);
        RefreshBreakpoints();
    }

    public void AddConditionalBreakpoint(string nodeId, string nodeName, string condition)
    {
        var bp = new Breakpoint
        {
            NodeId = nodeId,
            NodeName = nodeName,
            Condition = condition,
            IsEnabled = true
        };
        _breakpointService.AddBreakpoint(nodeId, nodeName);
        _breakpointService.UpdateBreakpoint(bp);
        RefreshBreakpoints();
    }

    public void RemoveBreakpoint(string nodeId)
    {
        _breakpointService.RemoveBreakpoint(nodeId);
        RefreshBreakpoints();
    }

    public void ClearAllBreakpoints()
    {
        _breakpointService.ClearAll();
        RefreshBreakpoints();
    }

    private void RefreshBreakpoints()
    {
        Breakpoints.Clear();
        foreach (var bp in _breakpointService.Breakpoints)
            Breakpoints.Add(bp);
    }

    // 性能分析
    public void ExportPerformanceReport()
    {
        // 导出性能报告
    }

    public void HighlightSlowNodes()
    {
        var threshold = int.TryParse(_thresholdText, out var t) ? t : 5000;
        foreach (var metric in PerformanceMetrics)
        {
            metric.IsSlowNode = metric.AverageDurationMs > threshold;
        }
    }

    public ICommand RunCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand RestartCommand { get; }
    public ICommand StepOverCommand { get; }
    public ICommand StepIntoCommand { get; }
    public ICommand StepOutCommand { get; }
    public ICommand ToggleBreakpointCommand { get; }
    public ICommand HighlightSlowNodesCommand { get; }
    public ICommand ClearLogCommand { get; }

    private void OnExecutionStateChanged(object? sender, WorkflowExecutionState state)
    {
        IsExecuting = state == WorkflowExecutionState.Running || state == WorkflowExecutionState.Stepping;
        IsPaused = state == WorkflowExecutionState.Paused;
        CanStep = state == WorkflowExecutionState.Paused || state == WorkflowExecutionState.Idle;

        StatusText = state switch
        {
            WorkflowExecutionState.Idle => "就绪",
            WorkflowExecutionState.Running => "运行中...",
            WorkflowExecutionState.Paused => "已暂停",
            WorkflowExecutionState.Stepping => "单步执行",
            WorkflowExecutionState.Completed => "执行完成",
            WorkflowExecutionState.Failed => "执行失败",
            WorkflowExecutionState.Stopped => "已停止",
            _ => "未知"
        };
    }

    private void OnNodeExecutionStarted(object? sender, string nodeId)
    {
        CurrentNodeName = nodeId;
    }

    private void OnNodeExecutionCompleted(object? sender, string nodeId)
    {
        TotalDuration = _executionService.TotalExecutionDurationMs;
    }

    private void OnExecutionCompleted(object? sender, EventArgs e)
    {
        TotalDuration = _executionService.TotalExecutionDurationMs;
        StatusText = _executionService.CurrentState == WorkflowExecutionState.Completed
            ? $"执行完成 (耗时: {TotalDuration}ms)" : "已停止";
    }
}
