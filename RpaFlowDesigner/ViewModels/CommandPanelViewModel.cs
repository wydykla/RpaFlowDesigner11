using System.Collections.ObjectModel;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.ViewModels;

/// <summary>命令面板 ViewModel - 左侧栏</summary>
public class CommandPanelViewModel : ObservableObject
{
    private readonly CommandRegistryService _commandService;
    private string _searchText = string.Empty;
    private bool _showRecentFirst;
    private bool _showFavoritesOnly;
    private AutomationCommand? _selectedCommand;

    public CommandPanelViewModel(CommandRegistryService commandService)
    {
        _commandService = commandService;
        Categories = commandService.Categories;
        RecentCommands = commandService.RecentCommands;
        FavoriteCommands = commandService.FavoriteCommands;

        InitializeCommands();

        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
        ExpandAllCommand = new RelayCommand(ExpandAll);
        CollapseAllCommand = new RelayCommand(CollapseAll);
        DeleteUserComponentCommand = new RelayCommand(param =>
        {
            if (param is AutomationCommand cmd && !string.IsNullOrEmpty(cmd.UserComponentId))
                _commandService.UserComponents.Delete(cmd.UserComponentId);
        });
    }

    public ObservableCollection<CommandCategory> Categories { get; }
    public ObservableCollection<AutomationCommand> RecentCommands { get; }
    public ObservableCollection<AutomationCommand> FavoriteCommands { get; }
    public ObservableCollection<AutomationCommand> FilteredCommands { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
                FilterCommands();
        }
    }

    public bool ShowRecentFirst
    {
        get => _showRecentFirst;
        set => SetProperty(ref _showRecentFirst, value);
    }

    public bool ShowFavoritesOnly
    {
        get => _showFavoritesOnly;
        set
        {
            if (SetProperty(ref _showFavoritesOnly, value))
                FilterCommands();
        }
    }

    public AutomationCommand? SelectedCommand
    {
        get => _selectedCommand;
        set => SetProperty(ref _selectedCommand, value);
    }

    private bool _showNoMatch;
    /// <summary>搜索无匹配结果时显示提示</summary>
    public bool ShowNoMatch
    {
        get => _showNoMatch;
        set => SetProperty(ref _showNoMatch, value);
    }

    private void InitializeCommands()
    {
        FilterCommands();
    }

    public void FilterCommands()
    {
        FilteredCommands.Clear();

        IEnumerable<AutomationCommand> source;

        if (ShowFavoritesOnly)
        {
            source = FavoriteCommands;
        }
        else if (ShowRecentFirst && RecentCommands.Count > 0)
        {
            source = RecentCommands;
        }
        else
        {
            source = _commandService.GetAllCommands();
        }

        var filtered = string.IsNullOrWhiteSpace(SearchText)
            ? source
            : source.Where(c => CommandMatcher.Matches(c, SearchText));

        foreach (var cmd in filtered)
        {
            FilteredCommands.Add(cmd);
        }

        // 更新分类展开状态
        foreach (var cat in Categories)
        {
            cat.IsExpanded = string.IsNullOrWhiteSpace(SearchText) ||
                            cat.Commands.Any(c =>
                                c.DisplayName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                                c.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase));
        }

        // 默认选中第一个匹配项：回车即插入它；保持上一选中项（若仍在结果中）
        if (FilteredCommands.Count > 0)
        {
            if (SelectedCommand == null || !FilteredCommands.Contains(SelectedCommand))
                SelectedCommand = FilteredCommands[0];
        }
        else
        {
            SelectedCommand = null;
        }

        ShowNoMatch = !string.IsNullOrWhiteSpace(SearchText) && FilteredCommands.Count == 0;
    }

    /// <summary>在匹配结果列表中上下移动选中项（供搜索框 ↑/↓ 键调用）</summary>
    public void MoveSelection(int delta)
    {
        if (FilteredCommands.Count == 0) return;
        int idx = SelectedCommand == null ? -1 : FilteredCommands.IndexOf(SelectedCommand);
        idx = Math.Clamp(idx + delta, 0, FilteredCommands.Count - 1);
        SelectedCommand = FilteredCommands[idx];
    }

    public void RecordCommandUsage(AutomationCommand command)
    {
        _commandService.RecordCommandUsage(command);
    }

    public void ToggleFavorite(AutomationCommand command)
    {
        _commandService.ToggleFavorite(command);
    }

    public void ExpandAll()
    {
        foreach (var cat in Categories)
            cat.IsExpanded = true;
    }

    public void CollapseAll()
    {
        foreach (var cat in Categories)
            cat.IsExpanded = false;
    }

    public ICommand ClearSearchCommand { get; }
    public ICommand ExpandAllCommand { get; }
    public ICommand CollapseAllCommand { get; }

    /// <summary>删除一个用户自定义组件（仅对「用户组件」分类下的命令有效）。</summary>
    public ICommand DeleteUserComponentCommand { get; }
}
