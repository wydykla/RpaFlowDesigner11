using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>变量管理器 ViewModel - 底部面板</summary>
public class VariableManagerViewModel : ObservableObject
{
    private readonly ImportExportService _importExportService;
    private string _searchText = string.Empty;
    private VariableScope? _scopeFilter;
    private VariableDataType? _typeFilter;
    private string _sortColumn = "名称";
    private bool _sortAscending = true;
    private WorkflowVariable? _selectedVariable;
    private WorkflowProject? _currentProject;

    // 每个变量最后确认过的合法名称，用于改名冲突时回退
    private readonly Dictionary<WorkflowVariable, string> _validNames = new();
    private string _statusMessage = string.Empty;
    private DispatcherTimer? _statusTimer;

    // 实时视图：过滤/排序在视图层完成，新增变量时不再 Clear+重建集合，
    // 避免 DataGrid 提交新行时被打断导致「无法创建变量」。
    private readonly ICollectionView _filteredView;

    public VariableManagerViewModel(ImportExportService importExportService)
    {
        _importExportService = importExportService;

        _filteredView = CollectionViewSource.GetDefaultView(Variables);
        _filteredView.Filter = FilterPredicate;
        ApplySort();

        AddVariableCommand = new RelayCommand(AddVariable);
        DeleteVariableCommand = new RelayCommand(v => { if (v is WorkflowVariable wv) RemoveVariable(wv); });
        ImportCsvCommand = new RelayCommand(async _ => await ImportCsvAsync());
        ExportCsvCommand = new RelayCommand(async _ => await ExportCsvAsync());
        ClosePanelCommand = new RelayCommand(() => { });
    }

    public ObservableCollection<WorkflowVariable> Variables { get; } = new();
    public ICollectionView FilteredVariables => _filteredView;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
                RefreshView();
        }
    }

    public VariableScope? ScopeFilter
    {
        get => _scopeFilter;
        set
        {
            if (SetProperty(ref _scopeFilter, value))
                RefreshView();
        }
    }

    public VariableDataType? TypeFilter
    {
        get => _typeFilter;
        set
        {
            if (SetProperty(ref _typeFilter, value))
                RefreshView();
        }
    }

    public WorkflowVariable? SelectedVariable
    {
        get => _selectedVariable;
        set => SetProperty(ref _selectedVariable, value);
    }

    /// <summary>顶部瞬时提示（重名/空名等），3 秒后自动清除</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public void LoadProject(WorkflowProject project)
    {
        _currentProject = project;
        Variables.Clear();
        _validNames.Clear();
        foreach (var variable in project.Variables)
        {
            TrackVariable(variable);
            Variables.Add(variable);
        }
        RefreshView();
    }

    public void AddVariable()
    {
        var variable = new WorkflowVariable
        {
            Name = GenerateUniqueName(),
            DataType = VariableDataType.String,
            Scope = VariableScope.Global
        };
        TrackVariable(variable);
        Variables.Add(variable);
        _currentProject?.Variables.Add(variable);
        RefreshView();
    }

    /// <summary>生成一个不与现有变量重名的默认名（变量_N），N 为当前数量+1，再兜底防重名。</summary>
    public string GenerateUniqueName()
    {
        var existing = new HashSet<string>(Variables.Select(v => v.Name), StringComparer.Ordinal);
        var n = Variables.Count + 1;
        var name = $"变量_{n}";
        while (!existing.Add(name)) n++;
        return name;
    }

    /// <summary>检查候选名称是否合法：非空、且不与集合中其它变量重名（忽略大小写）。
    /// 返回错误文本，空串表示合法。</summary>
    public string GetNameValidationError(string candidate, WorkflowVariable self)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return "变量名不能为空";
        var name = candidate.Trim();
        if (Variables.Any(o => !ReferenceEquals(o, self) &&
                               string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)))
            return $"变量名「{name}」已存在，不可重名";
        return string.Empty;
    }

    public void AddVariable(WorkflowVariable variable)
    {
        TrackVariable(variable);
        if (!Variables.Contains(variable))
            Variables.Add(variable);
        if (_currentProject != null && !_currentProject.Variables.Contains(variable))
            _currentProject.Variables.Add(variable);
        RefreshView();
    }

    // DataGrid 内联新增行提交时调用：仅把新变量挂到当前工程，不要再次加入 Variables
    // （视图已把它加入 Variables，重复加入会引发异常 / 重复项）。
    public void AttachToProject(WorkflowVariable variable)
    {
        TrackVariable(variable);
        if (_currentProject != null && !_currentProject.Variables.Contains(variable))
            _currentProject.Variables.Add(variable);
    }

    public void RemoveVariable(WorkflowVariable variable)
    {
        if (variable.IsUsedInWorkflow)
        {
            // 引用警告 - 由UI层展示确认对话框
        }

        UntrackVariable(variable);
        Variables.Remove(variable);
        _currentProject?.Variables.Remove(variable);
        RefreshView();
    }

    /// <summary>监听变量属性变化，改名时校验：空名 / 与已有变量重名则回退到上一个合法名称。</summary>
    private void TrackVariable(WorkflowVariable variable)
    {
        if (variable == null || _validNames.ContainsKey(variable)) return;
        _validNames[variable] = variable.Name;
        variable.PropertyChanged += OnVariablePropertyChanged;
    }

    private void UntrackVariable(WorkflowVariable variable)
    {
        if (variable == null) return;
        variable.PropertyChanged -= OnVariablePropertyChanged;
        _validNames.Remove(variable);
    }

    private void OnVariablePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not WorkflowVariable v || e.PropertyName != nameof(WorkflowVariable.Name))
            return;

        // 名称合法（非空且不与其它变量重名）时记录为当前有效名称。
        // 重名 / 空名由 CellEditEnding 在编辑提交时统一拦截并取消，不会作为提交值到达此处。
        if (!string.IsNullOrWhiteSpace(v.Name) &&
            !Variables.Any(o => !ReferenceEquals(o, v) &&
                                string.Equals(o.Name, v.Name, StringComparison.OrdinalIgnoreCase)))
        {
            _validNames[v] = v.Name;
        }
    }

    public void ShowStatus(string message)
    {
        StatusMessage = message;
        if (_statusTimer == null)
        {
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _statusTimer.Tick += (_, _) =>
            {
                StatusMessage = string.Empty;
                _statusTimer.Stop();
            };
        }
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    public void UpdateVariable(WorkflowVariable variable)
    {
        var existing = Variables.FirstOrDefault(v => v.Id == variable.Id);
        if (existing != null)
        {
            var idx = Variables.IndexOf(existing);
            Variables[idx] = variable;
            if (_currentProject != null)
            {
                var projVar = _currentProject.Variables.FirstOrDefault(v => v.Id == variable.Id);
                if (projVar != null)
                {
                    var projIdx = _currentProject.Variables.IndexOf(projVar);
                    _currentProject.Variables[projIdx] = variable;
                }
            }
        }
        RefreshView();
    }

    public void ChangeSort(string column)
    {
        if (_sortColumn == column)
            _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }
        ApplySort();
    }

    private void ApplySort()
    {
        _filteredView.SortDescriptions.Clear();
        var direction = _sortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending;
        var prop = _sortColumn switch
        {
            "名称" => nameof(WorkflowVariable.Name),
            "类型" => nameof(WorkflowVariable.DataType),
            "作用域" => nameof(WorkflowVariable.Scope),
            "值" => nameof(WorkflowVariable.Value),
            _ => nameof(WorkflowVariable.Name)
        };
        _filteredView.SortDescriptions.Add(new SortDescription(prop, direction));
    }

    private bool FilterPredicate(object obj)
    {
        if (obj is not WorkflowVariable v) return false;

        if (!string.IsNullOrWhiteSpace(_searchText) &&
            !(v.Name.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
              v.Description.Contains(_searchText, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (_scopeFilter.HasValue && v.Scope != _scopeFilter.Value) return false;
        if (_typeFilter.HasValue && v.DataType != _typeFilter.Value) return false;

        return true;
    }

    private void RefreshView() => _filteredView.Refresh();

    public async Task ImportFromCsvAsync(string filePath)
    {
        try
        {
            var csv = await File.ReadAllTextAsync(filePath);
            var imported = _importExportService.ImportVariablesFromCsv(csv);
            foreach (var variable in imported)
            {
                TrackVariable(variable);
                Variables.Add(variable);
                _currentProject?.Variables.Add(variable);
            }
            RefreshView();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"从CSV导入变量失败: {ex.Message}", ex);
        }
    }

    public async Task ExportToCsvAsync(string filePath)
    {
        try
        {
            var csv = _importExportService.ExportToCsv(Variables);
            await File.WriteAllTextAsync(filePath, csv);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"导出变量到CSV失败: {ex.Message}", ex);
        }
    }

    public void Clear()
    {
        Variables.Clear();
        RefreshView();
    }

    public ICommand AddVariableCommand { get; }
    public ICommand DeleteVariableCommand { get; }
    public ICommand ImportCsvCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand ClosePanelCommand { get; }

    private Task ImportCsvAsync()
    {
        // UI层会调用具体的文件选择对话框
        return Task.CompletedTask;
    }

    private Task ExportCsvAsync()
    {
        // UI层会调用具体的文件选择对话框
        return Task.CompletedTask;
    }
}
