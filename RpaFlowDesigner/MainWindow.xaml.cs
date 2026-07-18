using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using RpaFlowDesigner.Services;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly UndoRedoService _undoRedoService;
    private readonly AutoSaveService _autoSaveService;
    private readonly ImportExportService _importExportService;
    private readonly ValidationService _validationService;
    private readonly CommandRegistryService _commandRegistry;
    private readonly BreakpointService _breakpointService;
    private readonly UserComponentService _userComponentService;

    // Win32 API：使 Win10/11 标题栏变为深色
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    public MainWindow(string? username = null)
    {
        InitializeComponent();

        _userComponentService = new UserComponentService();
        _commandRegistry = new CommandRegistryService(_userComponentService);
        _undoRedoService = new UndoRedoService();
        _importExportService = new ImportExportService();
        _validationService = new ValidationService();
        _breakpointService = new BreakpointService();
        _autoSaveService = new AutoSaveService(_importExportService);

        if (Application.Current is App app)
            app.SetAutoSaveService(_autoSaveService);

        _viewModel = new MainViewModel(
            _undoRedoService, _autoSaveService, _importExportService,
            _validationService, _commandRegistry, _breakpointService, _userComponentService);

        if (!string.IsNullOrEmpty(username))
            _viewModel.WelcomeMessage = $"欢迎，{username}";

        DataContext = _viewModel;

        _viewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveModule))
                UpdateModule();
        };

        Loaded += (s, e) =>
        {
            EnableDarkTitleBar();
            RegisterGlobalShortcuts();
            UpdateModule();
        };
    }

    private void UpdateModule()
    {
        bool isEditor = _viewModel.ActiveModule == "Editor";
        if (ComponentMgmtLayer != null)
            ComponentMgmtLayer.Visibility = isEditor ? Visibility.Collapsed : Visibility.Visible;
        if (EditorLayer != null)
            EditorLayer.Visibility = isEditor ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===== 顶栏菜单按钮 =====
    private async void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Views.InputDialog("新建流程", "请输入流程名称：", "未命名流程")
        {
            Owner = this
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Result))
            return;
        var name = dlg.Result.Trim();
        _viewModel.NewProject();
        await _viewModel.SaveNewProjectAsync(name);
        _viewModel.StatusBarText = $"新建流程：{name}";
        _viewModel.ActiveModule = "Editor";
    }

    private void NavMyApps_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveModule = "ComponentManagement";
        _viewModel.ComponentManagement?.Refresh();
        _viewModel.StatusBarText = "我开发的应用";
    }

    private void NavMyCollect_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.StatusBarText = "我获取的应用（暂未实现）";
    }

    private void NavMyCommands_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.StatusBarText = "我开发的指令（暂未实现）";
    }

    // ===== 快捷键 =====
    private void RegisterGlobalShortcuts()
    {
        var saveCmd = new RoutedCommand("Save", typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(saveCmd, (s, e) => _ = _viewModel.SaveProjectAsync()));

        var openCmd = new RoutedCommand("Open", typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(openCmd, async (s, e) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "RPA 流程文件 (*.rpaflow)|*.rpaflow|JSON (*.json)|*.json",
                DefaultExt = ".rpaflow"
            };
            if (d.ShowDialog() == true) await _viewModel.LoadProjectAsync(d.FileName);
        }));

        var newCmd = new RoutedCommand("New", typeof(MainWindow));
        CommandBindings.Add(new CommandBinding(newCmd, (s, e) => NewProject_Click(this, new RoutedEventArgs())));

        var undoBinding = new KeyBinding { Key = Key.Z, Modifiers = ModifierKeys.Control };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo,
            (s, e) => _viewModel.Undo(), (s, e) => e.CanExecute = _undoRedoService.CanUndo));
        InputBindings.Add(undoBinding);

        var redoBinding = new KeyBinding { Key = Key.Y, Modifiers = ModifierKeys.Control };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo,
            (s, e) => _viewModel.Redo(), (s, e) => e.CanExecute = _undoRedoService.CanRedo));
        InputBindings.Add(redoBinding);

        var deleteBinding = new KeyBinding(ApplicationCommands.Delete, Key.Delete, ModifierKeys.None);
        InputBindings.Add(deleteBinding);
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete,
            (s, e) => DeleteSelection(), (s, e) => e.CanExecute = _viewModel.FlowCanvas.HasSelection));
    }

    private void DeleteSelection()
    {
        var focused = Keyboard.FocusedElement;
        if (focused is TextBox || focused is PasswordBox || focused is ComboBox) return;
        if (_viewModel.FlowCanvas.SelectedNode != null)
            _viewModel.FlowCanvas.RemoveNode(_viewModel.FlowCanvas.SelectedNode);
    }

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int useDark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch { /* 仅 Win10 20H1+ 支持，静默忽略 */ }
    }

    protected override void OnClosed(EventArgs e)
    {
        _autoSaveService.Dispose();
        base.OnClosed(e);
    }
}
