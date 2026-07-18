using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.ViewModels;

/// <summary>属性面板 ViewModel - 右侧栏</summary>
public class PropertyPanelViewModel : ObservableObject
{
    private readonly UndoRedoService _undoRedoService;
    private WorkflowNode? _currentNode;
    private WorkflowVariable? _selectedVariable;
    private string _variableName = string.Empty;
    private VariableDataType _variableType = VariableDataType.String;
    private VariableScope _variableScope = VariableScope.Global;
    private string _variableValue = string.Empty;
    private string _variableDescription = string.Empty;
    private string _expressionBuilderText = string.Empty;
    private bool _isExpressionBuilderOpen;

    public PropertyPanelViewModel(UndoRedoService undoRedoService)
    {
        _undoRedoService = undoRedoService;
    }

    public WorkflowNode? CurrentNode
    {
        get => _currentNode;
        set
        {
            _currentNode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(NodeName));
            OnPropertyChanged(nameof(NodeDescription));
            OnPropertyChanged(nameof(NodeType));
            OnPropertyChanged(nameof(Parameters));
            OnPropertyChanged(nameof(ParameterGroups));
            OnPropertyChanged(nameof(ErrorHandlingStrategy));
            OnPropertyChanged(nameof(MaxRetries));
            OnPropertyChanged(nameof(RetryDelay));
            OnPropertyChanged(nameof(CaptureScreenshotOnError));
            OnPropertyChanged(nameof(TimeoutSeconds));
            OnPropertyChanged(nameof(PreDelayMs));
            OnPropertyChanged(nameof(PostDelayMs));
            OnPropertyChanged(nameof(LogLevelValue));
            OnPropertyChanged(nameof(ParallelExecution));
            OnPropertyChanged(nameof(SubProcessId));
            OnPropertyChanged(nameof(CurrentCommandName));
            OnPropertyChanged(nameof(IsLogVariable));
            RebuildParameterGroups();
            SyncSelectedSavedElement();
            LoadVariables();
        }
    }

    public bool HasSelection => CurrentNode != null;

    /// <summary>按"元素编辑器"分组后的参数视图模型（用于 XAML 按组渲染，可折叠）</summary>
    public ObservableCollection<ParamGroupViewModel> ParameterGroups { get; } = new();

    /// <summary>已保存的元素（元素库），供属性面板「元素下拉框」直接选择。</summary>
    public ObservableCollection<CapturedElementInfo> SavedElements { get; } = new();

    private CapturedElementInfo? _selectedSavedElement;
    /// <summary>元素下拉框当前选中项；选中即把其 Selector 写入当前节点的 Selector 参数。</summary>
    public CapturedElementInfo? SelectedSavedElement
    {
        get => _selectedSavedElement;
        set
        {
            if (SetProperty(ref _selectedSavedElement, value) && value != null)
            {
                var param = Parameters.FirstOrDefault(p => p.Name == "Selector");
                if (param != null) param.Value = value.Selector;
            }
        }
    }

    /// <summary>从当前项目同步已保存元素列表，并回显当前节点的已选元素。</summary>
    public void RefreshSavedElements(IEnumerable<CapturedElementInfo>? elements)
    {
        SavedElements.Clear();
        if (elements != null)
            foreach (var e in elements) SavedElements.Add(e);
        SyncSelectedSavedElement();
    }

    /// <summary>根据当前节点的 Selector 值，回显下拉框的选中项（不直接回写参数）。</summary>
    private void SyncSelectedSavedElement()
    {
        var selector = Parameters.FirstOrDefault(p => p.Name == "Selector")?.Value;
        var match = string.IsNullOrWhiteSpace(selector)
            ? null
            : SavedElements.FirstOrDefault(e => e.Selector == selector);
        // 用 SetProperty 仅在变更时通知：避免切节点时无谓触发 ComboBox 推 null 回 setter
        // （SetProperty 直接操作字段，不会走 SelectedSavedElement 的 public setter，因此不会误清 Selector 参数）
        SetProperty(ref _selectedSavedElement, match, nameof(SelectedSavedElement));
    }

    /// <summary>按定义顺序展示的参数分组</summary>
    public static readonly IReadOnlyList<string> GroupOrder = new[]
    {
        ParamGroup.Basic, ParamGroup.Behavior, ParamGroup.Data, ParamGroup.Advanced
    };
    public string NodeName
    {
        get => CurrentNode?.Name ?? string.Empty;
        set { if (CurrentNode != null) { CurrentNode.Name = value; OnPropertyChanged(); } }
    }
    public string NodeDescription
    {
        get => CurrentNode?.Description ?? string.Empty;
        set { if (CurrentNode != null) { CurrentNode.Description = value; OnPropertyChanged(); } }
    }
    public NodeType NodeType => CurrentNode?.NodeType ?? NodeType.Action;
    public ObservableCollection<NodeParameter> Parameters => CurrentNode?.Parameters ?? new();

    /// <summary>当前节点命令名（用于属性面板按命令定制 UI，如 WriteLog 的「解析变量」按钮）。</summary>
    public string CurrentCommandName => CurrentNode?.CommandName ?? string.Empty;

    /// <summary>「记录日志」节点的「解析变量」开关：开 → 把 {变量名} 替换为变量值；关 → 原样输出文本。默认开（兼容旧节点）。</summary>
    public bool IsLogVariable
    {
        get
        {
            var p = Parameters.FirstOrDefault(x => x.Name == "IsVariable");
            if (p == null) return true;
            var v = (p.Value ?? string.Empty).Trim().ToLowerInvariant();
            return v != "false";
        }
        set
        {
            var p = Parameters.FirstOrDefault(x => x.Name == "IsVariable");
            if (p != null && p.Value != (value ? "True" : "False"))
            {
                p.Value = value ? "True" : "False";
                OnPropertyChanged();
            }
        }
    }

    /// <summary>当 CurrentNode 变化时，重新订阅参数集合并按 Group 构建视图</summary>
    private void RebuildParameterGroups()
    {
        // 解除旧节点的事件订阅，避免内存泄漏
        if (CurrentNode != null)
        {
            CurrentNode.Parameters.CollectionChanged -= ParametersCollectionChanged;
        }

        ParameterGroups.Clear();
        if (CurrentNode == null) return;

        CurrentNode.Parameters.CollectionChanged += ParametersCollectionChanged;

        foreach (var groupName in GroupOrder)
        {
            var items = CurrentNode.Parameters.Where(p => p.Group == groupName).ToList();
            if (items.Count == 0) continue;
            ParameterGroups.Add(new ParamGroupViewModel(groupName, items));
        }
        // 未识别的分组归到"行为"
        var known = new HashSet<string>(GroupOrder);
        var others = CurrentNode.Parameters.Where(p => !known.Contains(p.Group)).ToList();
        if (others.Count > 0)
            ParameterGroups.Add(new ParamGroupViewModel(ParamGroup.Behavior, others));
    }

    private void ParametersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => RebuildParameterGroups();
    public ErrorHandlingStrategy ErrorHandlingStrategy
    {
        get => CurrentNode?.ErrorHandling.Strategy ?? ErrorHandlingStrategy.Terminate;
        set { if (CurrentNode != null) { CurrentNode.ErrorHandling.Strategy = value; OnPropertyChanged(); OnPropertyChanged(nameof(ErrorHandlingIndex)); } }
    }
    public int ErrorHandlingIndex
    {
        get => (int)ErrorHandlingStrategy;
        set => ErrorHandlingStrategy = (ErrorHandlingStrategy)value;
    }
    public int MaxRetries
    {
        get => CurrentNode?.ErrorHandling.MaxRetries ?? 3;
        set { if (CurrentNode != null) { CurrentNode.ErrorHandling.MaxRetries = value; OnPropertyChanged(); } }
    }
    public int RetryDelay
    {
        get => CurrentNode?.ErrorHandling.RetryDelayMs ?? 1000;
        set { if (CurrentNode != null) { CurrentNode.ErrorHandling.RetryDelayMs = value; OnPropertyChanged(); } }
    }
    public bool CaptureScreenshotOnError
    {
        get => CurrentNode?.ErrorHandling.CaptureScreenshotOnError ?? false;
        set { if (CurrentNode != null) { CurrentNode.ErrorHandling.CaptureScreenshotOnError = value; OnPropertyChanged(); } }
    }
    public int TimeoutSeconds
    {
        get => CurrentNode?.AdvancedSettings.TimeoutSeconds ?? 30;
        set { if (CurrentNode != null) { CurrentNode.AdvancedSettings.TimeoutSeconds = value; OnPropertyChanged(); } }
    }
    public int PreDelayMs
    {
        get => CurrentNode?.AdvancedSettings.PreDelayMs ?? 0;
        set { if (CurrentNode != null) { CurrentNode.AdvancedSettings.PreDelayMs = value; OnPropertyChanged(); } }
    }
    public int PostDelayMs
    {
        get => CurrentNode?.AdvancedSettings.PostDelayMs ?? 0;
        set { if (CurrentNode != null) { CurrentNode.AdvancedSettings.PostDelayMs = value; OnPropertyChanged(); } }
    }
    public LogLevel LogLevelValue
    {
        get => CurrentNode?.AdvancedSettings.LogLevel ?? LogLevel.Info;
        set { if (CurrentNode != null) { CurrentNode.AdvancedSettings.LogLevel = value; OnPropertyChanged(); OnPropertyChanged(nameof(LogLevelIndex)); } }
    }
    public int LogLevelIndex
    {
        get => (int)LogLevelValue;
        set => LogLevelValue = (LogLevel)value;
    }
    public bool ParallelExecution
    {
        get => CurrentNode?.AdvancedSettings.ParallelExecution ?? false;
        set { if (CurrentNode != null) { CurrentNode.AdvancedSettings.ParallelExecution = value; OnPropertyChanged(); } }
    }
    public string SubProcessId
    {
        get => CurrentNode?.SubProcessId ?? string.Empty;
        set { if (CurrentNode != null) { CurrentNode.SubProcessId = value; OnPropertyChanged(); } }
    }

    // 变量管理
    public ObservableCollection<WorkflowVariable> Variables { get; } = new();
    public ObservableCollection<WorkflowVariable> FilteredVariables { get; } = new();

    public WorkflowVariable? SelectedVariable
    {
        get => _selectedVariable;
        set
        {
            _selectedVariable = value;
            OnPropertyChanged();
            if (value != null)
            {
                _variableName = value.Name;
                _variableType = value.DataType;
                _variableScope = value.Scope;
                _variableValue = value.Value;
                _variableDescription = value.Description;
                OnPropertyChanged(nameof(VariableName));
                OnPropertyChanged(nameof(VariableTypeValue));
                OnPropertyChanged(nameof(VariableScopeValue));
                OnPropertyChanged(nameof(VariableValue));
                OnPropertyChanged(nameof(VariableDescription));
            }
        }
    }

    public string VariableName { get => _variableName; set => SetProperty(ref _variableName, value); }
    public VariableDataType VariableTypeValue { get => _variableType; set => SetProperty(ref _variableType, value); }
    public VariableScope VariableScopeValue { get => _variableScope; set => SetProperty(ref _variableScope, value); }
    public string VariableValue { get => _variableValue; set => SetProperty(ref _variableValue, value); }
    public string VariableDescription { get => _variableDescription; set => SetProperty(ref _variableDescription, value); }
    public string ExpressionBuilderText { get => _expressionBuilderText; set => SetProperty(ref _expressionBuilderText, value); }
    public bool IsExpressionBuilderOpen { get => _isExpressionBuilderOpen; set => SetProperty(ref _isExpressionBuilderOpen, value); }

    public void LoadVariables()
    {
        // 变量由 VariableManagerViewModel 管理，此处同步
        OnPropertyChanged(nameof(Variables));
    }

    public void AddVariable()
    {
        var variable = new WorkflowVariable
        {
            Name = _variableName,
            DataType = _variableType,
            Scope = _variableScope,
            Value = _variableValue,
            Description = _variableDescription
        };
        Variables.Add(variable);
        FilteredVariables.Add(variable);
        ClearVariableForm();
    }

    public void RemoveVariable(WorkflowVariable variable)
    {
        Variables.Remove(variable);
        FilteredVariables.Remove(variable);
    }

    public void UpdateVariable()
    {
        if (_selectedVariable == null) return;
        _selectedVariable.Name = _variableName;
        _selectedVariable.DataType = _variableType;
        _selectedVariable.Scope = _variableScope;
        _selectedVariable.Value = _variableValue;
        _selectedVariable.Description = _variableDescription;
    }

    public void ClearVariableForm()
    {
        _variableName = string.Empty;
        _variableValue = string.Empty;
        _variableDescription = string.Empty;
        _variableType = VariableDataType.String;
        _variableScope = VariableScope.Global;
        OnPropertyChanged(nameof(VariableName));
        OnPropertyChanged(nameof(VariableValue));
        OnPropertyChanged(nameof(VariableDescription));
        OnPropertyChanged(nameof(VariableTypeValue));
        OnPropertyChanged(nameof(VariableScopeValue));
    }

    public void OpenExpressionBuilder()
    {
        IsExpressionBuilderOpen = true;
    }

    public void InsertVariableToParameter(string variableName)
    {
        // 将变量引用插入到当前选中的参数中
    }

    public void UpdateParameterValue(string paramName, string value)
    {
        var param = Parameters.FirstOrDefault(p => p.Name == paramName);
        if (param != null)
        {
            param.Value = value;
        }
    }
}

/// <summary>参数分组视图模型（"基础/数据/行为/高级"等，可折叠展开）</summary>
public class ParamGroupViewModel : ObservableObject
{
    public string Name { get; }
    public ObservableCollection<NodeParameter> Parameters { get; }

    private bool _isExpanded = true;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public ParamGroupViewModel(string name, IEnumerable<NodeParameter> parameters)
    {
        Name = name;
        Parameters = new ObservableCollection<NodeParameter>(parameters);
    }
}
