namespace RpaFlowDesigner.Models;

/// <summary>执行日志条目</summary>
public class ExecutionLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string NodeId { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public LogLevel Level { get; set; } = LogLevel.Info;
    public long? DurationMs { get; set; }
    /// <summary>步骤序号（节点在流程中的第几个，从 1 开始；0 表示与具体步骤无关）</summary>
    public int StepIndex { get; set; } = 0;
}

/// <summary>工作流执行状态</summary>
public enum WorkflowExecutionState
{
    Idle,
    Running,
    Paused,
    Stepping,
    Completed,
    Failed,
    Stopped
}

/// <summary>性能指标（每个节点）</summary>
public class NodePerformanceMetric : ObservableObject
{
    private string _nodeId = string.Empty;
    private string _nodeName = string.Empty;
    private int _executionCount;
    private long _totalDurationMs;
    private long _averageDurationMs;
    private long _maxDurationMs;
    private bool _isSlowNode;

    public string NodeId { get => _nodeId; set => SetProperty(ref _nodeId, value); }
    public string NodeName { get => _nodeName; set => SetProperty(ref _nodeName, value); }
    public int ExecutionCount { get => _executionCount; set => SetProperty(ref _executionCount, value); }
    public long TotalDurationMs { get => _totalDurationMs; set => SetProperty(ref _totalDurationMs, value); }
    public long AverageDurationMs { get => _averageDurationMs; set => SetProperty(ref _averageDurationMs, value); }
    public long MaxDurationMs { get => _maxDurationMs; set => SetProperty(ref _maxDurationMs, value); }
    public bool IsSlowNode { get => _isSlowNode; set => SetProperty(ref _isSlowNode, value); }
}

/// <summary>撤销/重做操作</summary>
public class UndoRedoAction
{
    public string Description { get; set; } = string.Empty;
    public Action Undo { get; set; } = () => { };
    public Action Redo { get; set; } = () => { };
}

/// <summary>子流程参数传递</summary>
public class SubProcessParameter : ObservableObject
{
    private string _name = string.Empty;
    private VariableDataType _dataType = VariableDataType.String;
    private ParameterDirection _direction = ParameterDirection.Input;
    private string _value = string.Empty;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public VariableDataType DataType { get => _dataType; set => SetProperty(ref _dataType, value); }
    public ParameterDirection Direction { get => _direction; set => SetProperty(ref _direction, value); }
    public string Value { get => _value; set => SetProperty(ref _value, value); }
}

public enum ParameterDirection { Input, Output, InputOutput }

/// <summary>快捷键定义</summary>
public class KeyboardShortcut
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Gesture { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>教程步骤</summary>
public class TutorialStep
{
    public int StepNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string TargetElement { get; set; } = string.Empty;
    public TutorialHighlightType HighlightType { get; set; }
}

public enum TutorialHighlightType
{
    None,
    CommandPanel,
    FlowCanvas,
    PropertyPanel,
    VariableManager,
    DebugToolbar
}
