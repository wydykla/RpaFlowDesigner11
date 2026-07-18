using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Newtonsoft.Json;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;
using RpaFlowDesigner.Views;

namespace RpaFlowDesigner.ViewModels;

/// <summary>主窗口 ViewModel - 集成所有面板</summary>
public class MainViewModel : ObservableObject
{
    private readonly UndoRedoService _undoRedoService;
    private readonly AutoSaveService _autoSaveService;
    private readonly ImportExportService _importExportService;
    private readonly ValidationService _validationService;
    private readonly CommandRegistryService _commandRegistry;
    private readonly BreakpointService _breakpointService;
    private readonly WorkflowExecutionService _executionService;
    private readonly UserComponentService _userComponentService;
    private readonly WebSelectorBridge _webBridge = new();
    private readonly DesktopSelectorService _desktopSelector = new();
    private readonly ElementSpyService _elementSpy = new();

    private bool _isDarkTheme;
    private bool _showTutorial = true;
    private bool _showShortcutCheatSheet;
    private bool _showValidationPanel;
    private bool _showThumbnailOverview;
    private string _currentFileName = "未命名流程";
    private string? _currentFilePath;
    private string _statusBarText = "就绪";
    private string _webPickerStatus = string.Empty;
    private string _searchPanelText = string.Empty;
    private List<ValidationResultItem> _validationResults = new();
    private int _autoSaveCount;
    private bool _isBusy;
    private string _activeModule = "ComponentManagement";
    private string _welcomeMessage = "";

    public MainViewModel(
        UndoRedoService undoRedoService,
        AutoSaveService autoSaveService,
        ImportExportService importExportService,
        ValidationService validationService,
        CommandRegistryService commandRegistry,
        BreakpointService breakpointService,
        UserComponentService userComponentService)
    {
        _undoRedoService = undoRedoService;
        _autoSaveService = autoSaveService;
        _importExportService = importExportService;
        _validationService = validationService;
        _commandRegistry = commandRegistry;
        _breakpointService = breakpointService;
        _userComponentService = userComponentService;

        // 初始化子 ViewModel
        CommandPanel = new CommandPanelViewModel(commandRegistry);
        FlowCanvas = new FlowCanvasViewModel(undoRedoService, commandRegistry);
        PropertyPanel = new PropertyPanelViewModel(undoRedoService);
        VariableManager = new VariableManagerViewModel(importExportService);
        _executionService = new WorkflowExecutionService(breakpointService, _webBridge);
        DebugToolbar = new DebugToolbarViewModel(_executionService, breakpointService);
        // 顶部「运行 ▶」按钮：运行整条流程前，必须把画布最新的节点/连线同步进工程并重新加载，
        // 否则执行引擎读取的是空/过期的 Connections，会表现为「只能运行第一行」。
        DebugToolbar.PrepareRun = () =>
        {
            SyncToProject();
            if (CurrentProject != null)
                _executionService.LoadWorkflow(CurrentProject);
        };

        // === 命令初始化：必须在 EditorWorkArea / ComponentManagement 构造之前完成，
        // 使编辑器工作区工具栏按钮（保存 / 另存为 / 校验 / 拾取 / 元素编辑器等）在构造时
        // 直接拿到真实命令，避免「先构造 no-op、再回填」的脆弱时序导致点击无反应。===
        ValidateWorkflowCommand = new RelayCommand(ValidateWorkflow);
        CloseTutorialCommand = new RelayCommand(() => ShowTutorial = false);
        DontShowTutorialAgainCommand = new RelayCommand(() => ShowTutorial = false);
        CloseShortcutCheatSheetCommand = new RelayCommand(() => ShowShortcutCheatSheet = !ShowShortcutCheatSheet);
        ShowShortcutCheatSheetCommand = new RelayCommand(() => ShowShortcutCheatSheet = !ShowShortcutCheatSheet);
        CloseValidationCommand = new RelayCommand(() => ShowValidationPanel = false);
        RequestPickCommand = new RelayCommand(() => _webBridge.RequestPick());
        RequestDesktopPickCommand = new RelayCommand(() =>
        {
            _desktopSelector.StartPicking();
            StatusBarText = "🖥 已进入桌面拾取：在目标软件中点击要操作的 UI 组件";
        });
        // 拾取元素按钮：弹出模式选择框，让用户选网页 / 桌面
        OpenPickModeCommand = new RelayCommand(() =>
        {
            var win = new PickModeWindow(this) { Owner = Application.Current.MainWindow };
            win.ShowDialog();
        });
        // 应用内元素编辑器：纯 UI Automation 捕捉，不依赖浏览器插件
        OpenElementEditorCommand = new RelayCommand(() =>
        {
            var win = new ElementSelectorWindow(this, _webBridge, _elementSpy)
            {
                Owner = Application.Current.MainWindow
            };
            win.Show();
        });
        // 统一元素选择器（编辑器 + 选择器融合，支持 AA/UI/JAVA/网页，F2 暂停、F4 切换）
        OpenElementSelectorCommand = new RelayCommand(() =>
        {
            var win = new ElementSelectorWindow(this, _webBridge, _elementSpy)
            {
                Owner = Application.Current.MainWindow
            };
            win.Show();
        });
        // 保存选中步骤为可复用组件
        SaveSelectionAsComponentCommand = new RelayCommand(_ => SaveSelectionAsComponent());
        // 单节点运行（影刀式「运行此指令」）
        RunSelectedNodeCommand = new RelayCommand(
            _ => _ = RunSelectedNodeAsync(),
            _ => FlowCanvas.SelectedNode != null
                 && _executionService.CurrentState != WorkflowExecutionState.Running
                 && _executionService.CurrentState != WorkflowExecutionState.Stepping);
        // 文件：保存 / 另存为 / 打开
        SaveCommand = new RelayCommand(_ => _ = SaveProjectAsync());
        SaveAsCommand = new RelayCommand(_ => _ = SaveAsProjectAsync());
        OpenCommand = new RelayCommand(_ => _ = OpenProjectAsync());

        // 组件管理 + 编辑器工作区
        ComponentManagement = new ComponentManagementViewModel(
            onOpen: project =>
            {
                if (!string.IsNullOrEmpty(project.FullPath))
                    _ = LoadProjectAsync(project.FullPath);
                else
                    NewProject();
                ActiveModule = "Editor";
            },
            onAdd: () =>
            {
                var dlg = new InputDialog("新建流程", "请输入流程名称：", "未命名流程")
                {
                    Owner = Application.Current?.MainWindow
                };
                if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Result))
                    return;
                NewProject();
                _ = SaveNewProjectAsync(dlg.Result.Trim());
                StatusBarText = $"新建流程：{dlg.Result.Trim()}";
                ActiveModule = "Editor";
            });
        EditorWorkArea = new EditorWorkAreaViewModel(
            CommandPanel, FlowCanvas, PropertyPanel,
            saveCommand: SaveCommand,
            saveAsCommand: SaveAsCommand,
            undoCommand: new RelayCommand(() => Undo()),
            redoCommand: new RelayCommand(() => Redo()),
            runCommand: new RelayCommand(async () => await RunWorkflowAsync(),
                () => FlowCanvas?.Nodes.Count > 0 && _executionService.CurrentState != WorkflowExecutionState.Running),
            stopCommand: new RelayCommand(() => { /* TODO: stop running */ StatusBarText = "已请求停止"; }),
            validateCommand: ValidateWorkflowCommand,
            exportCommand: new RelayCommand(() => { try { var json = ExportToJson(); System.Windows.Clipboard.SetText(json); StatusBarText = "已导出 JSON 到剪贴板"; } catch (Exception ex) { StatusBarText = $"导出失败: {ex.Message}"; } }),
            openPickCommand: OpenPickModeCommand,
            openElementEditorCommand: OpenElementEditorCommand,
            tutorialCommand: CloseTutorialCommand);

        // 主页操作通过 MainWindow.xaml.cs 中的按钮事件直接控制 ActiveModule

        // 连接画布选中节点 → 属性面板
        FlowCanvas.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(FlowCanvasViewModel.SelectedNode))
                PropertyPanel.CurrentNode = FlowCanvas.SelectedNode;
        };

        // 步骤结构变更 → 标记脏数据（自动保存）
        FlowCanvas.StructureChanged += (s, e) => MarkDirty();

        // 创建新项目
        NewProject();

        // 启动网页元素选择器桥接（与浏览器扩展通信）
        if (_webBridge.Start())
        {
            _webBridge.ElementCaptured += (s, el) =>
            {
                var app = System.Windows.Application.Current;
                if (app != null) app.Dispatcher.Invoke(() => OnWebElementCaptured(el));
                else OnWebElementCaptured(el);
            };
            _webBridge.PickerStatusChanged += (s, online) =>
                WebPickerStatus = online ? "🌐 网页拾取器: 已连接" : "🌐 网页拾取器: 未连接";
            WebPickerStatus = "🌐 网页拾取器: 等待连接";
        }
        else
        {
            WebPickerStatus = _webBridge.LastError ?? "网页拾取器桥接未启动";
        }

        // 桌面 UI 组件拾取器（UI Automation）
        _desktopSelector.ElementCaptured += (s, el) => OnDesktopElementCaptured(el);


        // 自动保存事件
        _autoSaveService.AutoSaved += (s, e) =>
        {
            _autoSaveCount++;
            StatusBarText = $"自动保存成功 ({_autoSaveCount})";
        };


    }

    // 子 ViewModel
    public CommandPanelViewModel CommandPanel { get; }
    public FlowCanvasViewModel FlowCanvas { get; }
    public PropertyPanelViewModel PropertyPanel { get; }
    public VariableManagerViewModel VariableManager { get; }
    public DebugToolbarViewModel DebugToolbar { get; }
    public ComponentManagementViewModel ComponentManagement { get; }
    public EditorWorkAreaViewModel EditorWorkArea { get; }

    /// <summary>当前激活的模块（ComponentManagement / Editor）</summary>
    public string ActiveModule
    {
        get => _activeModule;
        set => SetProperty(ref _activeModule, value);
    }

    /// <summary>欢迎消息（顶部用户区）</summary>
    public string WelcomeMessage
    {
        get => _welcomeMessage;
        set => SetProperty(ref _welcomeMessage, value);
    }

    // 单节点运行（影刀式「运行此指令」）
    public ICommand RunSelectedNodeCommand { get; private set; } = null!;

    // 文件操作
    public ICommand SaveCommand { get; private set; } = null!;
    public ICommand SaveAsCommand { get; private set; } = null!;
    public ICommand OpenCommand { get; private set; } = null!;

    // 当前工作流项目
    public WorkflowProject? CurrentProject { get; private set; }

    // 主题
    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (SetProperty(ref _isDarkTheme, value))
                ApplyTheme();
        }
    }

    // 辅助功能状态
    public bool ShowTutorial { get => _showTutorial; set => SetProperty(ref _showTutorial, value); }
    public bool ShowShortcutCheatSheet { get => _showShortcutCheatSheet; set => SetProperty(ref _showShortcutCheatSheet, value); }
    public bool ShowValidationPanel { get => _showValidationPanel; set => SetProperty(ref _showValidationPanel, value); }
    public bool ShowThumbnailOverview { get => _showThumbnailOverview; set => SetProperty(ref _showThumbnailOverview, value); }
    public string CurrentFileName { get => _currentFileName; set => SetProperty(ref _currentFileName, value); }
    public string StatusBarText { get => _statusBarText; set => SetProperty(ref _statusBarText, value); }
    public string WebPickerStatus { get => _webPickerStatus; set => SetProperty(ref _webPickerStatus, value); }
    /// <summary>网页拾取器桥接（与浏览器扩展通信），供网页捕捉窗口订阅捕获事件。</summary>
    public WebSelectorBridge WebBridge => _webBridge;
    /// <summary>应用内桌面 Spy 服务（UI Automation），供统一元素选择器窗口使用。</summary>
    public ElementSpyService ElementSpy => _elementSpy;
    public string SearchPanelText { get => _searchPanelText; set => SetProperty(ref _searchPanelText, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public bool CanUndo => _undoRedoService.CanUndo;
    public bool CanRedo => _undoRedoService.CanRedo;
    public string UndoDescription => _undoRedoService.UndoDescription;
    public string RedoDescription => _undoRedoService.RedoDescription;

    public List<ValidationResultItem> ValidationResults
    {
        get => _validationResults;
        set
        {
            if (SetProperty(ref _validationResults, value))
            {
                OnPropertyChanged(nameof(ValidationResultsCount));
            }
        }
    }

    public int ValidationResultsCount => _validationResults?.Count ?? 0;

    // 快捷键列表
    public List<KeyboardShortcut> Shortcuts { get; } = new()
    {
        new() { Id = "run", DisplayName = "运行流程", Gesture = "F5", Category = "调试", Description = "开始执行当前工作流" },
        new() { Id = "stepInto", DisplayName = "单步进入", Gesture = "F11", Category = "调试", Description = "进入子流程或循环" },
        new() { Id = "stepOver", DisplayName = "单步跳过", Gesture = "F10", Category = "调试", Description = "执行当前节点跳至下一个" },
        new() { Id = "toggleBreakpoint", DisplayName = "切换断点", Gesture = "F9", Category = "调试", Description = "在选中节点切换断点" },
        new() { Id = "undo", DisplayName = "撤销", Gesture = "Ctrl+Z", Category = "编辑", Description = "撤销上一步操作" },
        new() { Id = "redo", DisplayName = "重做", Gesture = "Ctrl+Y", Category = "编辑", Description = "重做已撤销的操作" },
        new() { Id = "copy", DisplayName = "复制", Gesture = "Ctrl+C", Category = "编辑", Description = "复制选中节点" },
        new() { Id = "paste", DisplayName = "粘贴", Gesture = "Ctrl+V", Category = "编辑", Description = "粘贴复制的内容" },
        new() { Id = "delete", DisplayName = "删除", Gesture = "Delete", Category = "编辑", Description = "删除选中节点或连接" },
        new() { Id = "selectAll", DisplayName = "全选", Gesture = "Ctrl+A", Category = "编辑", Description = "选择所有节点" },
        new() { Id = "save", DisplayName = "保存", Gesture = "Ctrl+S", Category = "文件", Description = "保存当前工作流" },
        new() { Id = "open", DisplayName = "打开", Gesture = "Ctrl+O", Category = "文件", Description = "打开工作流文件" },
        new() { Id = "export", DisplayName = "导出", Gesture = "Ctrl+E", Category = "文件", Description = "导出为JSON" },
        new() { Id = "shortcuts", DisplayName = "快捷键速查", Gesture = "Ctrl+K", Category = "帮助", Description = "显示快捷键速查表" },
        new() { Id = "help", DisplayName = "上下文帮助", Gesture = "F1", Category = "帮助", Description = "显示当前元素的帮助文档" },
        new() { Id = "zoomIn", DisplayName = "放大", Gesture = "Ctrl+=", Category = "视图", Description = "放大画布视图" },
        new() { Id = "zoomOut", DisplayName = "缩小", Gesture = "Ctrl+-", Category = "视图", Description = "缩小画布视图" },
        new() { Id = "zoomToFit", DisplayName = "适应视图", Gesture = "Ctrl+0", Category = "视图", Description = "自动缩放显示所有节点" },
        new() { Id = "toggleGrid", DisplayName = "切换网格", Gesture = "Ctrl+G", Category = "视图", Description = "显示或隐藏网格" },
        new() { Id = "validate", DisplayName = "校验流程", Gesture = "Ctrl+Shift+V", Category = "工具", Description = "检查流程中的错误" },
    };

    // 教程步骤
    public List<TutorialStep> TutorialSteps { get; } = new()
    {
        new() { StepNumber = 1, Title = "欢迎使用 RPA 流程设计器", Description = "本教程将引导您快速上手。首先，左侧是命令面板，您可以将自动化命令拖拽到中央画布。", HighlightType = TutorialHighlightType.CommandPanel },
        new() { StepNumber = 2, Title = "拖拽命令到画布", Description = "从命令面板中选择所需的自动化操作，拖拽至中央画布区域来创建工作流节点。", HighlightType = TutorialHighlightType.FlowCanvas },
        new() { StepNumber = 3, Title = "配置节点属性", Description = "选中画布上的节点后，可以在右侧属性面板中配置参数、变量和异常处理策略。", HighlightType = TutorialHighlightType.PropertyPanel },
        new() { StepNumber = 4, Title = "管理变量", Description = "底部面板集中管理所有变量。您可以添加、编辑、删除变量，支持从Excel/CSV导入导出。", HighlightType = TutorialHighlightType.VariableManager },
        new() { StepNumber = 5, Title = "调试与运行", Description = "使用顶部调试工具栏运行工作流，支持单步执行、断点调试和性能分析。", HighlightType = TutorialHighlightType.DebugToolbar },
    };

    // ===== 文件操作 =====
    public void NewProject()
    {
        CurrentProject = new WorkflowProject();

        _currentFilePath = null;
        _autoSaveService.SetProject(CurrentProject);
        FlowCanvas.LoadProject(CurrentProject);
        VariableManager.LoadProject(CurrentProject);
        _undoRedoService.Clear();
        RefreshSavedElements();
        CurrentFileName = "未命名流程";
        StatusBarText = "新建流程";
    }

    /// <summary>把当前项目的元素库同步到属性面板的「元素下拉框」。</summary>
    public void RefreshSavedElements()
        => PropertyPanel.RefreshSavedElements(CurrentProject?.Elements);

    // 应用内部项目存储目录（不依赖系统文件对话框，项目保存在应用自己的数据目录下）
    private static readonly string InternalProjectsDir = ComponentManagementViewModel.ProjectsDir;

    /// <summary>把当前项目保存到应用内部存储。已有内部路径则直接覆盖；否则提示命名后保存。</summary>
    public async Task SaveProjectAsync(string? filePath = null)
    {
        if (CurrentProject == null) return;
        SyncToProject();

        if (string.IsNullOrEmpty(filePath))
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
                filePath = _currentFilePath;
            else
            {
                var name = PromptProjectName("保存流程", "请输入流程名称：", CurrentProject.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                CurrentProject.Name = name.Trim();
                filePath = GetInternalFilePath(CurrentProject.Name);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        await _importExportService.SaveToFileAsync(CurrentProject, filePath);
        _currentFilePath = filePath;
        CurrentFileName = CurrentProject.Name;
        StatusBarText = $"已保存（应用内部）: {CurrentProject.Name}";
        _autoSaveService.IsDirty = false;
    }

    /// <summary>新建项目后立即保存到内部存储目录（不弹提示框），使"我开发的应用"列表能看到它。</summary>
    public async Task SaveNewProjectAsync(string name)
    {
        if (CurrentProject == null) return;
        SyncToProject();
        CurrentProject.Name = name.Trim();
        var filePath = GetInternalFilePath(CurrentProject.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        await _importExportService.SaveToFileAsync(CurrentProject, filePath);
        _currentFilePath = filePath;
        CurrentFileName = CurrentProject.Name;
        _autoSaveService.IsDirty = false;
    }

    /// <summary>「另存为」：提示新名称，复制保存到应用内部存储。</summary>
    public async Task SaveAsProjectAsync()
    {
        if (CurrentProject == null) return;
        var name = PromptProjectName("另存为", "请输入新流程名称：", CurrentProject.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        SyncToProject();
        CurrentProject.Name = name.Trim();
        var filePath = GetInternalFilePath(CurrentProject.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        await _importExportService.SaveToFileAsync(CurrentProject, filePath);
        _currentFilePath = filePath;
        CurrentFileName = CurrentProject.Name;
        StatusBarText = $"已另存为（应用内部）: {CurrentProject.Name}";
        _autoSaveService.IsDirty = false;
    }

    /// <summary>
    /// 静默地把当前项目（含元素库）落地到 .rpaflow，不弹任何对话框：
    /// - 已有内部文件路径（已保存 / 新建已命名）→ 直接覆盖该文件；
    /// - 尚无路径（全新未命名项目）→ 自动命名后写入应用内部目录，避免与同名其它项目冲突。
    /// 用于「保存元素到库 / 删除库元素」后即时持久化——否则元素只留内存 + 临时自动保存，
    /// 而启动无自动恢复，用户未手动保存整流程时重启会导致元素库丢失。
    /// </summary>
    public async Task SaveProjectSilentlyAsync()
    {
        var project = CurrentProject;
        if (project == null) return;
        SyncToProject();

        var filePath = _currentFilePath;
        if (string.IsNullOrEmpty(filePath))
            filePath = GetUniqueInternalFilePath(project.Name);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await _importExportService.SaveToFileAsync(project, filePath);
            _currentFilePath = filePath;
            CurrentFileName = project.Name;
            StatusBarText = $"已保存元素库到: {project.Name}";
            _autoSaveService.IsDirty = false;
        }
        catch (Exception ex)
        {
            // 写盘失败不阻断 UI：回退到临时自动保存兜底
            StatusBarText = $"元素库落地失败，已转临时自动保存: {ex.Message}";
            MarkDirty();
        }
    }

    /// <summary>「打开」：从应用内部存储的项目库中选择已保存的流程。</summary>
    public async Task OpenProjectAsync()
    {
        var win = new ProjectLibraryWindow(InternalProjectsDir)
        {
            Owner = Application.Current?.MainWindow
        };
        if (win.ShowDialog() != true) return;
        if (win.CreateNewRequested)
        {
            NewProject();
            return;
        }
        if (!string.IsNullOrEmpty(win.SelectedFilePath))
            await LoadProjectAsync(win.SelectedFilePath);
    }

    private static string GetInternalFilePath(string name)
    {
        var safe = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safe)) safe = "未命名流程";
        return Path.Combine(InternalProjectsDir, safe + ".rpaflow");
    }

    /// <summary>
    /// 为尚未保存过的新项目推导一个不会覆盖他人项目的 .rpaflow 路径：
    /// 若同名文件已存在且属于当前项目则直接复用；属于其它项目则追加序号。
    /// </summary>
    private string GetUniqueInternalFilePath(string name)
    {
        var basePath = GetInternalFilePath(name);
        if (!File.Exists(basePath)) return basePath;
        try
        {
            var existing = _importExportService.ImportFromJson(File.ReadAllText(basePath));
            if (existing != null && existing.Id == CurrentProject?.Id) return basePath;
        }
        catch
        {
            return basePath; // 文件损坏，直接覆盖
        }
        var dir = Path.GetDirectoryName(basePath)!;
        var baseName = Path.GetFileNameWithoutExtension(basePath);
        var i = 2;
        string candidate;
        do { candidate = Path.Combine(dir, $"{baseName}_{i}.rpaflow"); i++; }
        while (File.Exists(candidate));
        return candidate;
    }

    private static string? PromptProjectName(string title, string prompt, string defaultValue)
    {
        var dlg = new InputDialog(title, prompt, defaultValue)
        {
            Owner = Application.Current?.MainWindow
        };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    public async Task LoadProjectAsync(string filePath)
    {
        try
        {
            var project = await _importExportService.LoadFromFileAsync(filePath);
            if (project != null)
            {
                CurrentProject = project;
                _currentFilePath = filePath;
                _autoSaveService.SetProject(project);
                _breakpointService.LoadFromProject(project);
                FlowCanvas.LoadProject(project);
                VariableManager.LoadProject(project);
                RefreshSavedElements();
                CurrentFileName = project.Name;
                StatusBarText = $"已加载（应用内部）: {project.Name}";
            }
        }
        catch (Exception ex)
        {
            StatusBarText = $"加载失败: {ex.Message}";
        }
    }

    public async Task SaveWithVersionNoteAsync(string note)
    {
        if (CurrentProject == null) return;
        CurrentProject.VersionNote = note;
        await SaveProjectAsync();
    }

    public string ExportToJson()
    {
        SyncToProject();
        return CurrentProject != null ? _importExportService.ExportToJson(CurrentProject) : "{}";
    }

    public void ImportFromJson(string json)
    {
        var project = _importExportService.ImportFromJson(json);
        if (project != null)
        {
            CurrentProject = project;
            _breakpointService.LoadFromProject(project);
            FlowCanvas.LoadProject(project);
            VariableManager.LoadProject(project);
            _autoSaveService.SetProject(project);
        }
    }

    // ===== 流程校验 =====
    public void ValidateWorkflow()
    {
        SyncToProject();
        if (CurrentProject != null)
        {
            ValidationResults = _validationService.Validate(CurrentProject);
            ShowValidationPanel = ValidationResults.Any();
            StatusBarText = $"校验完成: {ValidationResults.Count(r => r.Severity == ValidationSeverity.Error)} 个错误, " +
                          $"{ValidationResults.Count(r => r.Severity == ValidationSeverity.Warning)} 个警告";
        }
    }

    // ===== 撤销/重做 =====
    public void Undo()
    {
        if (_undoRedoService.Undo())
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            StatusBarText = $"撤销: {_undoRedoService.UndoDescription}";
        }
    }

    public void Redo()
    {
        if (_undoRedoService.Redo())
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            StatusBarText = $"重做: {_undoRedoService.RedoDescription}";
        }
    }

    // ===== 主题 =====
    private void ApplyTheme()
    {
        var themeUri = _isDarkTheme
            ? new Uri("Resources/Themes/DarkTheme.xaml", UriKind.Relative)
            : new Uri("Resources/Themes/LightTheme.xaml", UriKind.Relative);

        if (Application.Current != null)
        {
            // 保留 CommonStyles（全局样式/画刷基座），避免切换主题时丢失全局
            // TextBlock/ComboBoxItem 等隐式样式，导致文字变黑或下拉看不清。
            var common = new ResourceDictionary
            {
                Source = new Uri("Resources/Styles/CommonStyles.xaml", UriKind.Relative)
            };
            var theme = new ResourceDictionary { Source = themeUri };

            Application.Current.Resources.MergedDictionaries.Clear();
            Application.Current.Resources.MergedDictionaries.Add(common);
            Application.Current.Resources.MergedDictionaries.Add(theme);
        }
    }

    // ===== 快捷键 =====
    public void ShowContextHelp()
    {
        ShowTutorial = true;
    }

    public ICommand ValidateWorkflowCommand { get; }
    public ICommand CloseTutorialCommand { get; }
    public ICommand DontShowTutorialAgainCommand { get; }
    public ICommand CloseShortcutCheatSheetCommand { get; }
    public ICommand ShowShortcutCheatSheetCommand { get; }
    public ICommand CloseValidationCommand { get; }

    /// <summary>请求浏览器扩展开始拾取网页元素</summary>
    public ICommand RequestPickCommand { get; }

    /// <summary>进入桌面 UI 组件拾取模式（UI Automation）</summary>
    public ICommand RequestDesktopPickCommand { get; }

    /// <summary>弹出拾取方式选择框（网页 / 桌面）</summary>
    public ICommand OpenPickModeCommand { get; }

    /// <summary>打开应用内元素编辑器（纯 UI Automation，不依赖浏览器插件）</summary>
    public ICommand OpenElementEditorCommand { get; }

    /// <summary>打开统一元素选择器（编辑器 + 选择器融合，支持 AA/UI/JAVA/网页）</summary>
    public ICommand OpenElementSelectorCommand { get; }

    /// <summary>把当前选中（Ctrl 多选或单选）的步骤保存为可复用「用户组件」</summary>
    public ICommand SaveSelectionAsComponentCommand { get; }

    // ===== 同步数据到项目 =====
    private void SyncToProject()
    {
        if (CurrentProject == null) return;
        CurrentProject.Nodes = FlowCanvas.Nodes.ToList();
        CurrentProject.Connections = FlowCanvas.Connections.ToList();
        CurrentProject.Variables = VariableManager.Variables.ToList();
        _breakpointService.SaveToProject(CurrentProject);
        CurrentProject.ModifiedAt = DateTime.Now;
    }

    public void MarkDirty()
    {
        _autoSaveService.MarkDirty();
        StatusBarText = "未保存的更改";
    }

    // ===== 单节点运行（影刀式「运行此指令」） =====

    /// <summary>运行当前选中的单个步骤</summary>
    public async Task RunSelectedNodeAsync()
    {
        var node = FlowCanvas.SelectedNode;
        if (node == null) { StatusBarText = "请先选中一个步骤再运行"; return; }
        await RunNodeAsync(node);
    }

    /// <summary>运行当前选中的多个步骤（多选模式下「运行选中命令」），按画布顺序依次执行</summary>
    public async Task RunSelectedNodesAsync()
    {
        if (_executionService.CurrentState == WorkflowExecutionState.Running
            || _executionService.CurrentState == WorkflowExecutionState.Stepping)
        {
            StatusBarText = "正在执行中，请稍候…";
            return;
        }

        // 多选优先；否则回退到当前单选节点
        var nodes = FlowCanvas.SelectedNodes.Where(n => n != null).ToList();
        if (nodes.Count == 0 && FlowCanvas.SelectedNode != null)
            nodes = new List<WorkflowNode> { FlowCanvas.SelectedNode };
        if (nodes.Count == 0)
        {
            StatusBarText = "请先选中一个或多个步骤再运行";
            return;
        }

        // 按画布中的步骤顺序排序，保证「先点 A 后点 C」也按 A→C 执行
        var order = FlowCanvas.Nodes.ToList();
        nodes = nodes.OrderBy(n => order.IndexOf(n)).ToList();

        SyncToProject();
        if (!_executionService.IsWorkflowLoaded)
            _executionService.LoadWorkflow(CurrentProject!);

        StatusBarText = $"▶ 运行选中步骤: {nodes.Count} 个";
        await _executionService.RunMultipleNodesAsync(nodes);
    }

    /// <summary>运行指定节点（影刀式单指令调试，不遍历后续节点）</summary>
    public async Task RunNodeAsync(WorkflowNode? node)
    {
        if (node == null) return;
        if (_executionService.CurrentState == WorkflowExecutionState.Running
            || _executionService.CurrentState == WorkflowExecutionState.Stepping)
        {
            StatusBarText = "正在执行中，请稍候…";
            return;
        }

        SyncToProject();
        // 仅首次（尚未加载工作流）初始化变量上下文；之后复用，避免清空已有执行日志
        if (!_executionService.IsWorkflowLoaded)
            _executionService.LoadWorkflow(CurrentProject!);

        StatusBarText = $"▶ 单独运行: {node.Name}";
        await _executionService.RunSingleNodeAsync(node);
    }

    /// <summary>运行整条流程：先确保顺序连线完整、同步画布数据到工程、重新加载工作流，
    /// 再从第一个节点沿 Sequential 连线完整执行（区别于「运行选中节点」的单步调试）。</summary>
    public async Task RunWorkflowAsync()
    {
        if (_executionService.CurrentState == WorkflowExecutionState.Running
            || _executionService.CurrentState == WorkflowExecutionState.Stepping)
        {
            StatusBarText = "正在执行中，请稍候…";
            return;
        }
        if (FlowCanvas == null || FlowCanvas.Nodes.Count == 0)
        {
            StatusBarText = "流程为空，没有可执行的步骤";
            return;
        }

        // 确保顺序连线完整（从文件加载的流程可能缺少 Sequential 连线，导致只能跑到第一个节点）
        FlowCanvas.RebuildSequentialLinks();
        SyncToProject();
        if (CurrentProject == null) return;

        _executionService.LoadWorkflow(CurrentProject);
        StatusBarText = $"▶ 运行流程: {CurrentProject.Nodes.Count} 个步骤";
        await _executionService.RunAsync();
    }

    // ===== 网页元素选择器回传 =====
    private void OnWebElementCaptured(ICapturedElement el)
        => WriteSelectorToNode(el, "ClickElement");

    // ===== 桌面 UI 组件选择器回传 =====
    private void OnDesktopElementCaptured(ICapturedElement el)
    {
        _executionService.LastDesktopCapture = el;
        WriteSelectorToNode(el, "ClickWindow");
    }

    /// <summary>将选择器写入当前选中节点的 Selector 参数；若无选中且具有 Selector 的命令则自动追加。</summary>
    private void WriteSelectorToNode(ICapturedElement el, string fallbackCommandName)
    {
        var node = FlowCanvas.SelectedNode;
        var selectorParam = node?.Parameters.FirstOrDefault(p => p.Name == "Selector");

        if (selectorParam == null)
        {
            // 当前没有选中带 Selector 的步骤 → 自动追加一个兜底命令
            var cmd = _commandRegistry.GetCommandByName(fallbackCommandName);
            if (cmd != null)
            {
                node = FlowCanvas.AppendNode(cmd);
                selectorParam = node?.Parameters.FirstOrDefault(p => p.Name == "Selector");
            }
        }

        if (selectorParam != null && node != null)
        {
            selectorParam.Value = el.BestSelector;
            var textHint = string.IsNullOrWhiteSpace(el.Text) ? "" : Truncate(el.Text, 24);
            node.Description = $"{el.Summary} {textHint}".Trim();

            // 选中该节点并刷新属性面板，确保用户能立即看到写入的选择器
            FlowCanvas.SelectedNode = node;
            PropertyPanel.CurrentNode = node;

            StatusBarText = $"✅ 已捕获 {el.Summary} → 已写入选择器: {Truncate(el.BestSelector, 40)}";
        }
        else
        {
            StatusBarText = $"⚠ 已捕获 {el.Summary}，但当前步骤无「选择器」参数";
        }
        MarkDirty();
    }

    /// <summary>元素编辑器调用：把生成的选择器写入当前选中节点的「选择器」参数。</summary>
    /// <param name="fallbackCommand">当无选中节点且需自动追加步骤时，使用的命令名（网页用 ClickElement，桌面用 ClickWindow）。</param>
    public void ApplyCapturedSelector(string selector, string summary, string text, string fallbackCommand = "ClickWindow", WorkflowNode? targetNode = null)
    {
        // 优先写回「打开元素选择器时选中的目标节点」，避免用户在选择器窗口打开期间切到别的命令导致填错节点
        var node = targetNode ?? FlowCanvas.SelectedNode;
        var selectorParam = node?.Parameters.FirstOrDefault(p => p.Name == "Selector");

        if (selectorParam == null)
        {
            var cmd = _commandRegistry.GetCommandByName(fallbackCommand);
            if (cmd != null)
            {
                node = FlowCanvas.AppendNode(cmd);
                selectorParam = node?.Parameters.FirstOrDefault(p => p.Name == "Selector");
            }
        }

        if (selectorParam != null && node != null)
        {
            selectorParam.Value = selector;
            var textHint = string.IsNullOrWhiteSpace(text) ? "" : Truncate(text, 24);
            node.Description = $"{summary} {textHint}".Trim();
            FlowCanvas.SelectedNode = node;
            PropertyPanel.CurrentNode = node;
            StatusBarText = $"✅ 已写入选择器: {Truncate(selector, 40)}";
        }
        else
        {
            StatusBarText = fallbackCommand == "ClickElement"
                ? "⚠ 当前步骤无「选择器」参数，请先选中一个网页自动化步骤"
                : "⚠ 当前步骤无「选择器」参数，请先选中一个桌面自动化步骤";
        }
        MarkDirty();
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..max] + "…";

    // ===== 用户组件：保存选中步骤为可复用组件 =====
    private void SaveSelectionAsComponent()
    {
        if (FlowCanvas == null) return;

        // 多选优先；否则回退到当前单选节点
        var nodes = FlowCanvas.SelectedNodes.Where(n => n != null).ToList();
        if (nodes.Count == 0 && FlowCanvas.SelectedNode != null)
            nodes = new List<WorkflowNode> { FlowCanvas.SelectedNode };

        if (nodes.Count == 0)
        {
            StatusBarText = "请先选中要保存的步骤（Ctrl+点击多选，或单击选中单步）";
            return;
        }

        var name = PromptProjectName("保存为组件", "请输入组件名称：", "我的组件");
        if (string.IsNullOrWhiteSpace(name)) return;

        var component = new UserComponent
        {
            Name = name.Trim(),
            Description = name.Trim(),
            Icon = "📦"
        };

        // 深拷贝选中节点（避免与流程中现有节点共享对象）
        foreach (var n in nodes)
            component.Nodes.Add(JsonClone(n));

        // 仅保留组件内部节点彼此之间的连线
        var ids = nodes.Select(n => n.Id).ToHashSet();
        foreach (var c in FlowCanvas.Connections)
            if (ids.Contains(c.SourceNodeId) && ids.Contains(c.TargetNodeId))
                component.Connections.Add(JsonClone(c));

        _userComponentService.Save(component);

        // 清空多选高亮
        foreach (var n in nodes) n.IsSelected = false;
        FlowCanvas.SelectedNodes.Clear();

        StatusBarText = $"✅ 已保存组件「{component.Name}」（{component.Nodes.Count} 步），可在命令面板「用户组件」中插入复用";
    }

    private static T JsonClone<T>(T obj)
    {
        var json = JsonConvert.SerializeObject(obj);
        return JsonConvert.DeserializeObject<T>(json)!;
    }
}
