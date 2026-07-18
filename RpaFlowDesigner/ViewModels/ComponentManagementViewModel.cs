using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.ViewModels;

/// <summary>影刀风格主页 - 应用列表</summary>
public class ComponentManagementViewModel : ObservableObject
{
    private string _searchText = string.Empty;
    private ProjectListItem? _selectedProject;
    private readonly System.Action<ProjectListItem> _onOpen;
    private readonly System.Action _onAdd;

    public ObservableCollection<ProjectListItem> Projects { get; } = new();
    public ObservableCollection<ProjectListItem> FilteredProjects { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) ApplyFilter(); }
    }

    public ProjectListItem? SelectedProject
    {
        get => _selectedProject;
        set => SetProperty(ref _selectedProject, value);
    }

    public string ProjectCountText => $"共 {FilteredProjects.Count} 个应用";

    public ICommand RefreshCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenSelectedCommand { get; }

    public ComponentManagementViewModel(
        System.Action<ProjectListItem> onOpen,
        System.Action onAdd)
    {
        _onOpen = onOpen;
        _onAdd = onAdd;
        RefreshCommand = new RelayCommand(_ => Refresh());
        AddCommand = new RelayCommand(_ => _onAdd());
        DeleteCommand = new RelayCommand(_ => DeleteSelected(), _ => SelectedProject != null);
        OpenSelectedCommand = new RelayCommand(_ =>
        {
            if (SelectedProject != null) _onOpen(SelectedProject);
        });
        Refresh();
    }

    /// <summary>扫描应用内部项目目录（%LOCALAPPDATA%\RpaFlowDesigner\Projects\*.rpaflow），真实读取项目。</summary>
    public void Refresh()
    {
        Projects.Clear();
        var dir = ProjectsDir;
        try { Directory.CreateDirectory(dir); } catch { /* 目录创建失败也不影响列表展示 */ }
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.rpaflow"))
            {
                var info = new FileInfo(file);
                var (displayName, icon, status) = TryReadProjectMeta(file);
                Projects.Add(MakeItem(
                    displayName,
                    icon,
                    info.LastWriteTime,
                    status,
                    file));
            }
        }
        ApplyFilter();
        OnPropertyChanged(nameof(ProjectCountText));
    }

    /// <summary>应用内部项目存储目录（与 MainViewModel 保持一致）。</summary>
    public static string ProjectsDir => Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        "RpaFlowDesigner", "Projects");

    /// <summary>读取 .rpaflow 中的项目名/节点数等元数据；失败时回退到文件名。</summary>
    private static (string name, string icon, string status) TryReadProjectMeta(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;
            string name = root.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
                ? (n.GetString() ?? "")
                : "";
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(file);

            int nodeCount = 0;
            if (root.TryGetProperty("Nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
                nodeCount = nodes.GetArrayLength();

            string icon = name.Length > 0 ? name.Substring(0, 1).ToUpper() : "·";
            string status = nodeCount == 0 ? "草稿" : $"编辑中 · {nodeCount} 步";
            return (name, icon, status);
        }
        catch
        {
            // 文件损坏/格式不识别，回退到文件名
            var fallbackName = Path.GetFileNameWithoutExtension(file);
            return (fallbackName, fallbackName.Length > 0 ? fallbackName.Substring(0, 1).ToUpper() : "·", "已保存");
        }
    }

    private static ProjectListItem MakeItem(string name, string icon, DateTime updated, string status, string fullPath)
    {
        var diff = DateTime.Now - updated;
        string updatedText = diff.TotalDays < 1
            ? "今天"
            : diff.TotalDays < 30 ? $"{diff.Days}天前"
            : diff.TotalDays < 365 ? $"{diff.Days / 30}个月前"
            : $"{diff.Days / 365}年前";
        var colors = new[] { "#3B82F6", "#10B981", "#F59E0B", "#8B5CF6", "#EC4899", "#06B6D4" };
        var hash = Math.Abs(name.GetHashCode());
        return new ProjectListItem
        {
            Name = name,
            Icon = icon,
            IconColor = colors[hash % colors.Length],
            UpdatedText = updatedText,
            StatusText = status,
            FullPath = fullPath
        };
    }

    private void DeleteSelected()
    {
        if (SelectedProject == null || string.IsNullOrEmpty(SelectedProject.FullPath)) return;
        if (File.Exists(SelectedProject.FullPath)) File.Delete(SelectedProject.FullPath);
        Refresh();
    }

    private void ApplyFilter()
    {
        FilteredProjects.Clear();
        var q = (SearchText ?? string.Empty).Trim().ToLower();
        foreach (var p in Projects)
        {
            if (string.IsNullOrEmpty(q) || p.Name.ToLower().Contains(q))
                FilteredProjects.Add(p);
        }
        OnPropertyChanged(nameof(ProjectCountText));
    }
}

public class ProjectListItem
{
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public string IconColor { get; set; } = "#3B82F6";
    public string UpdatedText { get; set; } = "";
    public string StatusText { get; set; } = "";
    public string FullPath { get; set; } = "";
}

/// <summary>编辑器工作区 ViewModel - 桥接三个子 ViewModel，承载工具栏命令</summary>
public class EditorWorkAreaViewModel : ObservableObject
{
    public CommandPanelViewModel CommandPanel { get; }
    public FlowCanvasViewModel FlowCanvas { get; }
    public PropertyPanelViewModel PropertyPanel { get; }

    // 注意：这些命令属性必须在 MainViewModel 完成命令初始化后回填（见 MainViewModel 构造函数末尾），
    // 并通过 SetProperty 触发 PropertyChanged，否则 XAML 绑定可能在回填前已缓存到构造时的 no-op 而永不刷新。
    private ICommand _saveCommand = new RelayCommand(() => { });
    private ICommand _saveAsCommand = new RelayCommand(() => { });
    private ICommand _undoCommand = new RelayCommand(() => { });
    private ICommand _redoCommand = new RelayCommand(() => { });
    private ICommand _runCommand = new RelayCommand(() => { });
    private ICommand _stopCommand = new RelayCommand(() => { });
    private ICommand _validateCommand = new RelayCommand(() => { });
    private ICommand _exportCommand = new RelayCommand(() => { });
    private ICommand _openPickCommand = new RelayCommand(() => { });
    private ICommand _openElementEditorCommand = new RelayCommand(() => { });
    private ICommand _tutorialCommand = new RelayCommand(() => { });

    public ICommand SaveCommand { get => _saveCommand; set => SetProperty(ref _saveCommand, value); }
    public ICommand SaveAsCommand { get => _saveAsCommand; set => SetProperty(ref _saveAsCommand, value); }
    public ICommand UndoCommand { get => _undoCommand; set => SetProperty(ref _undoCommand, value); }
    public ICommand RedoCommand { get => _redoCommand; set => SetProperty(ref _redoCommand, value); }
    public ICommand RunCommand { get => _runCommand; set => SetProperty(ref _runCommand, value); }
    public ICommand StopCommand { get => _stopCommand; set => SetProperty(ref _stopCommand, value); }
    public ICommand ValidateCommand { get => _validateCommand; set => SetProperty(ref _validateCommand, value); }
    public ICommand ExportCommand { get => _exportCommand; set => SetProperty(ref _exportCommand, value); }
    public ICommand OpenPickCommand { get => _openPickCommand; set => SetProperty(ref _openPickCommand, value); }
    public ICommand OpenElementEditorCommand { get => _openElementEditorCommand; set => SetProperty(ref _openElementEditorCommand, value); }
    public ICommand TutorialCommand { get => _tutorialCommand; set => SetProperty(ref _tutorialCommand, value); }

    public EditorWorkAreaViewModel(
        CommandPanelViewModel commandPanel,
        FlowCanvasViewModel flowCanvas,
        PropertyPanelViewModel propertyPanel,
        ICommand? saveCommand = null,
        ICommand? saveAsCommand = null,
        ICommand? undoCommand = null,
        ICommand? redoCommand = null,
        ICommand? runCommand = null,
        ICommand? stopCommand = null,
        ICommand? validateCommand = null,
        ICommand? exportCommand = null,
        ICommand? openPickCommand = null,
        ICommand? openElementEditorCommand = null,
        ICommand? tutorialCommand = null)
    {
        CommandPanel = commandPanel;
        FlowCanvas = flowCanvas;
        PropertyPanel = propertyPanel;
        SaveCommand = saveCommand ?? new RelayCommand(() => { });
        SaveAsCommand = saveAsCommand ?? new RelayCommand(() => { });
        UndoCommand = undoCommand ?? new RelayCommand(() => { });
        RedoCommand = redoCommand ?? new RelayCommand(() => { });
        RunCommand = runCommand ?? new RelayCommand(() => { });
        StopCommand = stopCommand ?? new RelayCommand(() => { });
        ValidateCommand = validateCommand ?? new RelayCommand(() => { });
        ExportCommand = exportCommand ?? new RelayCommand(() => { });
        OpenPickCommand = openPickCommand ?? new RelayCommand(() => { });
        OpenElementEditorCommand = openElementEditorCommand ?? new RelayCommand(() => { });
        TutorialCommand = tutorialCommand ?? new RelayCommand(() => { });
    }
}
