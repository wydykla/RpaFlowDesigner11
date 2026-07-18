namespace RpaFlowDesigner.Models;

/// <summary>工作流变量</summary>
public class WorkflowVariable : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private string _name = string.Empty;
    private VariableDataType _dataType = VariableDataType.String;
    private VariableScope _scope = VariableScope.Global;
    private string _value = string.Empty;
    private string _description = string.Empty;
    private string? _defaultValue;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public VariableDataType DataType { get => _dataType; set => SetProperty(ref _dataType, value); }
    public VariableScope Scope { get => _scope; set => SetProperty(ref _scope, value); }
    public string Value { get => _value; set => SetProperty(ref _value, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string? DefaultValue { get => _defaultValue; set => SetProperty(ref _defaultValue, value); }

    public bool IsUsedInWorkflow { get; set; }
}

/// <summary>错误处理配置</summary>
public class ErrorHandlingConfig : ObservableObject
{
    private ErrorHandlingStrategy _strategy = ErrorHandlingStrategy.Terminate;
    private int _maxRetries = 3;
    private int _retryDelayMs = 1000;
    private bool _captureScreenshotOnError = false;
    private string _customErrorMessage = string.Empty;
    private string _fallbackNodeId = string.Empty;
    private bool _sendNotification;
    private NotificationChannel _notificationChannel = NotificationChannel.Email;

    public ErrorHandlingStrategy Strategy { get => _strategy; set => SetProperty(ref _strategy, value); }
    public int MaxRetries { get => _maxRetries; set => SetProperty(ref _maxRetries, value); }
    public int RetryDelayMs { get => _retryDelayMs; set => SetProperty(ref _retryDelayMs, value); }
    public bool CaptureScreenshotOnError { get => _captureScreenshotOnError; set => SetProperty(ref _captureScreenshotOnError, value); }
    public string CustomErrorMessage { get => _customErrorMessage; set => SetProperty(ref _customErrorMessage, value); }
    public string FallbackNodeId { get => _fallbackNodeId; set => SetProperty(ref _fallbackNodeId, value); }
    public bool SendNotification { get => _sendNotification; set => SetProperty(ref _sendNotification, value); }
    public NotificationChannel NotificationChannel { get => _notificationChannel; set => SetProperty(ref _notificationChannel, value); }
}

public enum NotificationChannel { Email, DingTalk, WeChat }

/// <summary>高级节点设置</summary>
public class AdvancedNodeSettings : ObservableObject
{
    private int _timeoutSeconds = 30;
    private int _preDelayMs;
    private int _postDelayMs;
    private bool _captureBefore;
    private bool _captureAfter;
    private LogLevel _logLevel = LogLevel.Info;
    private bool _parallelExecution;

    public int TimeoutSeconds { get => _timeoutSeconds; set => SetProperty(ref _timeoutSeconds, value); }
    public int PreDelayMs { get => _preDelayMs; set => SetProperty(ref _preDelayMs, value); }
    public int PostDelayMs { get => _postDelayMs; set => SetProperty(ref _postDelayMs, value); }
    public bool CaptureBefore { get => _captureBefore; set => SetProperty(ref _captureBefore, value); }
    public bool CaptureAfter { get => _captureAfter; set => SetProperty(ref _captureAfter, value); }
    public LogLevel LogLevel { get => _logLevel; set => SetProperty(ref _logLevel, value); }
    public bool ParallelExecution { get => _parallelExecution; set => SetProperty(ref _parallelExecution, value); }
}

/// <summary>断点</summary>
public class Breakpoint : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private string _nodeId = string.Empty;
    private string _nodeName = string.Empty;
    private bool _isEnabled = true;
    private string? _condition;
    private int _hitCount;
    private int _requiredHitCount;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string NodeId { get => _nodeId; set => SetProperty(ref _nodeId, value); }
    public string NodeName { get => _nodeName; set => SetProperty(ref _nodeName, value); }
    public bool IsEnabled { get => _isEnabled; set => SetProperty(ref _isEnabled, value); }
    public string? Condition { get => _condition; set => SetProperty(ref _condition, value); }
    public int HitCount { get => _hitCount; set => SetProperty(ref _hitCount, value); }
    public int RequiredHitCount { get => _requiredHitCount; set => SetProperty(ref _requiredHitCount, value); }
}
