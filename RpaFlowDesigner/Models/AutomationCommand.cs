using System.Collections.ObjectModel;
using Newtonsoft.Json;

namespace RpaFlowDesigner.Models;

/// <summary>可观察对象基类</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>自动化命令定义</summary>
public class AutomationCommand : ObservableObject
{
    private string _id = Guid.NewGuid().ToString();
    private string _name = string.Empty;
    private string _displayName = string.Empty;
    private string _description = string.Empty;
    private CommandCategoryName _category;
    private string _icon = string.Empty;
    private NodeType _nodeType = NodeType.Action;
    private bool _isFavorite;
    private DateTime? _lastUsed;

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public CommandCategoryName Category { get => _category; set => SetProperty(ref _category, value); }
    public string Icon { get => _icon; set => SetProperty(ref _icon, value); }
    public NodeType NodeType { get => _nodeType; set => SetProperty(ref _nodeType, value); }

    /// <summary>非空表示该命令是「用户组件」，其值为对应 UserComponent 的 Id；插入时会展开为多个节点。</summary>
    public string? UserComponentId { get; set; }
    public bool IsFavorite { get => _isFavorite; set => SetProperty(ref _isFavorite, value); }
    public DateTime? LastUsed { get => _lastUsed; set => SetProperty(ref _lastUsed, value); }

    /// <summary>预计算的拼音（全拼 + 首字母），用于搜索框的拼音匹配；无拼音库的用户组件可能为空。</summary>
    [JsonIgnore] public string Pinyin { get; set; } = string.Empty;

    /// <summary>默认参数</summary>
    public ObservableCollection<NodeParameter> DefaultParameters { get; set; } = new();
}

/// <summary>命令分类</summary>
public class CommandCategory : ObservableObject
{
    private string _name = string.Empty;
    private string _displayName = string.Empty;
    private CommandCategoryName _categoryName;
    private bool _isExpanded = true;
    private int _order;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public CommandCategoryName CategoryName { get => _categoryName; set => SetProperty(ref _categoryName, value); }
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
    public int Order { get => _order; set => SetProperty(ref _order, value); }

    public ObservableCollection<AutomationCommand> Commands { get; set; } = new();
}

/// <summary>工作流项目（包含完整流程定义）</summary>
public class WorkflowProject
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "未命名流程";
    public string Description { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime ModifiedAt { get; set; } = DateTime.Now;
    public string? VersionNote { get; set; }

    public List<WorkflowNode> Nodes { get; set; } = new();
    public List<NodeConnection> Connections { get; set; } = new();
    public List<WorkflowVariable> Variables { get; set; } = new();
    public List<Breakpoint> Breakpoints { get; set; } = new();
    /// <summary>元素库：应用内捕捉并保存的可复用 UI 元素</summary>
    public List<CapturedElementInfo> Elements { get; set; } = new();

    /// <summary>子流程定义</summary>
    public List<WorkflowProject> SubProcesses { get; set; } = new();
}
