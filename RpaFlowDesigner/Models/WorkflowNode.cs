using System.Collections.ObjectModel;
using Newtonsoft.Json;

namespace RpaFlowDesigner.Models;

/// <summary>工作流节点模型</summary>
public class WorkflowNode : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private NodeType _nodeType;
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _category = string.Empty;
    private double _x;
    private double _y;
    private double _width = 200;
    private double _height = 80;
    private bool _isSelected;
    private bool _hasBreakpoint;
    private bool _isExecutionHighlighted;
    private bool _isExecutionSuccess;
    private bool _isExecutionFailed;
    private bool _isDropAbove;
    private bool _isDropBelow;
    private ErrorHandlingConfig _errorHandling = new();
    private AdvancedNodeSettings _advancedSettings = new();
    private string _subProcessId = string.Empty;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public NodeType NodeType { get => _nodeType; set => SetProperty(ref _nodeType, value); }

    /// <summary>内部命令名（如 ClickWindow），用于执行引擎分派；与命令注册表一致</summary>
    public string CommandName { get; set; } = string.Empty;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string Category { get => _category; set => SetProperty(ref _category, value); }
    public double X { get => _x; set => SetProperty(ref _x, value); }
    public double Y { get => _y; set => SetProperty(ref _y, value); }
    public double Width { get => _width; set => SetProperty(ref _width, value); }
    public double Height { get => _height; set => SetProperty(ref _height, value); }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool HasBreakpoint { get => _hasBreakpoint; set => SetProperty(ref _hasBreakpoint, value); }
    public bool IsExecutionHighlighted { get => _isExecutionHighlighted; set => SetProperty(ref _isExecutionHighlighted, value); }
    /// <summary>运行时：本节点最近一次执行是否成功（画布绿色高亮）</summary>
    [JsonIgnore] public bool IsExecutionSuccess { get => _isExecutionSuccess; set => SetProperty(ref _isExecutionSuccess, value); }
    /// <summary>运行时：本节点最近一次执行是否失败（画布红色高亮）</summary>
    [JsonIgnore] public bool IsExecutionFailed { get => _isExecutionFailed; set => SetProperty(ref _isExecutionFailed, value); }

    /// <summary>拖拽重排时的临时 UI 标记：作为放置目标时，指示插入到其上方/下方</summary>
    [JsonIgnore] public bool IsDropAbove { get => _isDropAbove; set => SetProperty(ref _isDropAbove, value); }
    [JsonIgnore] public bool IsDropBelow { get => _isDropBelow; set => SetProperty(ref _isDropBelow, value); }
    public ErrorHandlingConfig ErrorHandling { get => _errorHandling; set => SetProperty(ref _errorHandling, value); }
    public AdvancedNodeSettings AdvancedSettings { get => _advancedSettings; set => SetProperty(ref _advancedSettings, value); }
    public string SubProcessId { get => _subProcessId; set => SetProperty(ref _subProcessId, value); }

    /// <summary>图标（来自命令定义）</summary>
    public string Icon { get; set; } = "▢";

    // ===== 层级 / 折叠相关 UI 状态（不序列化；由 FlowCanvasViewModel.RecomputeHierarchy 计算） =====

    /// <summary>嵌套层级：0 表示顶层，块内步骤逐级 +1（用于画布左侧缩进「一层一层」显示）。</summary>
    [JsonIgnore] public int IndentLevel { get => _indentLevel; set => SetProperty(ref _indentLevel, value); }
    private int _indentLevel;

    /// <summary>是否为「块起始」命令（If / 循环 / TryCatch），可显示折叠按钮。</summary>
    [JsonIgnore] public bool CanCollapse { get => _canCollapse; set => SetProperty(ref _canCollapse, value); }
    private bool _canCollapse;

    /// <summary>是否为「块结束」命令（EndIf / EndLoop / EndTry / End），用于画布底色呼应。</summary>
    [JsonIgnore] public bool IsBlockEnd { get => _isBlockEnd; set => SetProperty(ref _isBlockEnd, value); }
    private bool _isBlockEnd;

    /// <summary>块是否处于折叠（收起）状态，仅对 CanCollapse 节点有意义，由用户点击切换。</summary>
    [JsonIgnore] public bool IsCollapsed { get => _isCollapsed; set => SetProperty(ref _isCollapsed, value); }
    private bool _isCollapsed;

    /// <summary>是否因祖先块被折叠而隐藏（折叠时不渲染其块体）。</summary>
    [JsonIgnore] public bool IsHidden { get => _isHidden; set => SetProperty(ref _isHidden, value); }
    private bool _isHidden;

    /// <summary>可见步骤的序号（折叠后连续编号），用于画布左侧编号槽。</summary>
    [JsonIgnore] public int DisplayIndex { get => _displayIndex; set => SetProperty(ref _displayIndex, value); }
    private int _displayIndex;



    /// <summary>节点参数 - 键值对</summary>
    public ObservableCollection<NodeParameter> Parameters { get; set; } = new();

    /// <summary>输入端口</summary>
    public ObservableCollection<Port> InputPorts { get; set; } = new() { new Port { Id = "in", Name = "In", PortType = PortType.Input } };

    /// <summary>输出端口</summary>
    public ObservableCollection<Port> OutputPorts { get; set; } = new()
    {
        new Port { Id = "out", Name = "Out", PortType = PortType.Output }
    };

    /// <summary>条件节点额外输出端口</summary>
    public ObservableCollection<Port> ExtraPorts { get; set; } = new();

    [JsonIgnore] public double CenterX => X + Width / 2;
    [JsonIgnore] public double CenterY => Y + Height / 2;
}

/// <summary>节点参数</summary>
public class NodeParameter : ObservableObject
{
    private string _name = string.Empty;
    private string _displayName = string.Empty;
    private string _value = string.Empty;
    private string _parameterType = "String";
    private string _description = string.Empty;
    private bool _isRequired;
    private List<string>? _options;
    private string _group = ParamGroup.Behavior;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string Value { get => _value; set => SetProperty(ref _value, value); }
    public string ParameterType { get => _parameterType; set => SetProperty(ref _parameterType, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public bool IsRequired { get => _isRequired; set => SetProperty(ref _isRequired, value); }
    public List<string>? Options { get => _options; set => SetProperty(ref _options, value); }

    /// <summary>所属参数分组（基础/数据/行为/高级），用于元素编辑器按组渲染与折叠</summary>
    public string Group { get => _group; set => SetProperty(ref _group, value); }
}

/// <summary>参数分组常量（影刀式「元素编辑器」按区段展示）</summary>
public static class ParamGroup
{
    /// <summary>基础：选择器/目标（决定定位到哪个元素）</summary>
    public const string Basic = "基础";
    /// <summary>数据：把结果存到变量 / 写入数据</summary>
    public const string Data = "数据";
    /// <summary>行为：动作相关的具体行为参数（等待、双击、输入、滚动方向…）</summary>
    public const string Behavior = "行为";
    /// <summary>高级：通用执行参数（超时、延迟、日志级别…）</summary>
    public const string Advanced = "高级";
}

/// <summary>端口</summary>
public class Port : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private string _name = string.Empty;
    private PortType _portType;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public PortType PortType { get => _portType; set => SetProperty(ref _portType, value); }
}

public enum PortType { Input, Output, ConditionTrue, ConditionFalse, Loop, Error }

/// <summary>节点连接</summary>
public class NodeConnection : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private string _sourceNodeId = string.Empty;
    private string _targetNodeId = string.Empty;
    private string _sourcePortId = string.Empty;
    private string _targetPortId = string.Empty;
    private ConnectionType _connectionType = ConnectionType.Sequential;
    private string _label = string.Empty;
    private bool _isSelected;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string SourceNodeId { get => _sourceNodeId; set => SetProperty(ref _sourceNodeId, value); }
    public string TargetNodeId { get => _targetNodeId; set => SetProperty(ref _targetNodeId, value); }
    public string SourcePortId { get => _sourcePortId; set => SetProperty(ref _sourcePortId, value); }
    public string TargetPortId { get => _targetPortId; set => SetProperty(ref _targetPortId, value); }
    public ConnectionType ConnectionType { get => _connectionType; set => SetProperty(ref _connectionType, value); }
    public string Label { get => _label; set => SetProperty(ref _label, value); }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }

    /// <summary>贝塞尔曲线控制点</summary>
    public Point ControlPoint1 { get; set; }
    public Point ControlPoint2 { get; set; }
}
