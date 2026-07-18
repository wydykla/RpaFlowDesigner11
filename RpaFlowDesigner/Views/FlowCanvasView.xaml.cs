using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class FlowCanvasView : UserControl
{
    public FlowCanvasView()
    {
        InitializeComponent();
    }

    private FlowCanvasViewModel? Vm => DataContext as FlowCanvasViewModel;

    // 选中某一行步骤
    private void Row_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node && Vm != null)
        {
            // 右键：仅打开上下文菜单，不要改动现有选择（保留 Ctrl 多选，否则「保存为组件」会丢步骤）
            if (e.ChangedButton == MouseButton.Right)
            {
                if (Vm.SelectedNodes.Count == 0 && Vm.SelectedNode != node)
                    Vm.SelectedNode = node;
                return;
            }

        // Ctrl / Shift + 点击：在现有多选基础上增/减一个或多个步骤（保存组件用）
        // 用 Keyboard.Modifiers 检测（兼容远程桌面等环境）；若键盘修饰键不可用，可用画布上的「多选模式」开关
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 ||
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            Vm.ToggleMultiSelect(node);
            e.Handled = true;
            return;
        }

        // 多选模式开启时：点击 = 切换该步骤的选中态（累加/移除），不清除其它步骤
        if (MultiSelectChk.IsChecked == true)
        {
            Vm.ToggleMultiSelect(node);
            e.Handled = true;
            return;
        }

        // 普通左键单击：单选（清空多选集，并把该步骤纳入 SelectedNodes，便于「保存为组件」取到）
        Vm.ClearSelectionKeepSingle(node);
        // 双击节点 = 影刀式「运行此指令」（单节点调试）
        if (e.ClickCount == 2)
            _ = MainVm?.RunNodeAsync(node);
        e.Handled = true;
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node)
            Vm?.MoveNode(node, -1);
        e.Handled = true;
    }

    // 右键节点时先选中它，保证「运行此指令」作用于该节点
    private void Row_RightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node && Vm != null)
        {
            // 多选模式 / 已选多个步骤时，不要改动选择（保留多步高亮，供「保存为组件」使用）
            if (MultiSelectChk.IsChecked == true) return;
            if (Vm.SelectedNodes.Count > 1) return;
            Vm.SelectedNode = node;
        }
    }

    // 运行当前节点（影刀式「运行此指令」）
    private void RunThisNode_Click(object sender, RoutedEventArgs e)
    {
        var node = (sender as FrameworkElement)?.DataContext as WorkflowNode ?? Vm?.SelectedNode;
        if (node != null) _ = MainVm?.RunNodeAsync(node);
        e.Handled = true;
    }

    // 右键「保存为组件」：把当前选中（Ctrl 多选或单选）的步骤保存为可复用组件
    private void SaveAsComponent_Click(object sender, RoutedEventArgs e)
    {
        MainVm?.SaveSelectionAsComponentCommand.Execute(null);
        e.Handled = true;
    }

    // 右键「运行选中命令」：按画布顺序运行当前选中的多个（或单个）步骤
    private void RunSelectedNodes_Click(object sender, RoutedEventArgs e)
    {
        _ = MainVm?.RunSelectedNodesAsync();
        e.Handled = true;
    }

    private MainViewModel? MainVm => Application.Current?.MainWindow?.DataContext as MainViewModel;

    // ===== 拖拽重排步骤（不用连接线，直接拖动改变运行顺序） =====
    private Point _dragStartPoint;
    private bool _dragStartedOnButton;
    private const string ReorderFormat = "RpaNodeReorder";

    private void Row_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode)
        {
            _dragStartPoint = e.GetPosition(null);
            // 记录拖拽是否起始于操作按钮，后续在 PreviewMouseMove 中跳过拖拽启动
            _dragStartedOnButton = FindButton(e.OriginalSource as DependencyObject) != null;
        }
    }

    private void Row_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Vm == null) return;
        // 起始于按钮上时不启动拖拽，避免干扰按钮 Click
        if (_dragStartedOnButton) return;
        var diff = e.GetPosition(null) - _dragStartPoint;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node)
        {
            var data = new DataObject(ReorderFormat, node);
            DragDrop.DoDragDrop(fe, data, DragDropEffects.Move);
        }
    }

    private void Row_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(ReorderFormat) || Vm == null)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        var target = (sender as FrameworkElement)?.DataContext as WorkflowNode;
        var dragged = e.Data.GetData(ReorderFormat) as WorkflowNode;
        Vm.ClearDropMarkers();
        if (target == null || dragged == null || dragged == target) return;

        // 依据光标在目标行内的纵向位置决定插入到上方还是下方
        if (sender is FrameworkElement fe && fe.ActualHeight > 0)
        {
            var y = e.GetPosition(fe).Y;
            if (y > fe.ActualHeight / 2) target.IsDropBelow = true;
            else target.IsDropAbove = true;
        }
    }

    private void Row_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(ReorderFormat) || Vm == null) return;
        e.Handled = true;
        var dragged = e.Data.GetData(ReorderFormat) as WorkflowNode;
        var target = (sender as FrameworkElement)?.DataContext as WorkflowNode;
        var placeBelow = target?.IsDropBelow ?? false;
        Vm.ClearDropMarkers();
        if (dragged != null && target != null && dragged != target)
            Vm.ReorderNode(dragged, target, placeBelow);
    }


    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node)
            Vm?.MoveNode(node, 1);
        e.Handled = true;
    }

    // 折叠 / 展开块体（仅块起始命令有效）
    private void CollapseToggle_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node && Vm != null)
        {
            Vm.ToggleCollapse(node);
            e.Handled = true;   // 阻止冒泡到卡片的选中/运行逻辑
        }
    }

    private void DeleteRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WorkflowNode node)
            Vm?.Delete(node);
        e.Handled = true;
    }

    // 点击空白处取消选中
    private void EmptyArea_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FindNode(e.OriginalSource as DependencyObject) == null)
            Vm?.ClearSelection();
    }

    private WorkflowNode? FindNode(DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is FrameworkElement fe && fe.DataContext is WorkflowNode node)
                return node;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return null;
    }

    /// <summary>沿视觉树向上查找按钮（用于判断手势是否起始于操作按钮）</summary>
    private static Button? FindButton(DependencyObject? obj)
    {
        while (obj != null)
        {
            if (obj is Button b) return b;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return null;
    }

    // 支持从命令面板拖拽添加（作为追加）
    private void Canvas_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReorderFormat))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
            Vm?.ClearDropMarkers();   // 悬停在空白处时清除插入指示线
            return;
        }
        e.Effects = e.Data.GetDataPresent(typeof(AutomationCommand))
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Canvas_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(AutomationCommand)) && Vm != null)
        {
            var cmd = (AutomationCommand)e.Data.GetData(typeof(AutomationCommand));
            Vm.AppendNode(cmd);
            e.Handled = true;
        }
    }

    // ===== 命令快速插入（画布顶部搜索条） =====
    private readonly List<AutomationCommand> _cmdMatches = new();
    private int _cmdSelIndex = -1;
    private int _insertIndex = -1;   // 插入位置：点「➕ 添加步骤」/ 右键「插入」时记录

    private void CmdSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = CmdSearchBox.Text.Trim();
        if (Vm == null) return;

        _cmdMatches.Clear();
        if (!string.IsNullOrEmpty(text))
        {
            foreach (var c in Vm.CommandRegistry.GetAllCommands())
            {
                if (CommandMatcher.Matches(c, text))
                    _cmdMatches.Add(c);
            }
        }

        CmdMatchList.ItemsSource = null;
        CmdMatchList.ItemsSource = _cmdMatches;  // 重建 ItemsSource 强制刷新
        _cmdSelIndex = _cmdMatches.Count > 0 ? 0 : -1;
        SyncCmdSelection();
    }

    private void CmdSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (_cmdSelIndex >= 0 && _cmdSelIndex < _cmdMatches.Count)
                {
                    e.Handled = true;
                    InsertCmd(_cmdMatches[_cmdSelIndex]);
                }
                break;
            case Key.Down:
                if (_cmdMatches.Count > 0)
                {
                    e.Handled = true;
                    _cmdSelIndex = Math.Min(_cmdSelIndex + 1, _cmdMatches.Count - 1);
                    SyncCmdSelection();
                }
                break;
            case Key.Up:
                if (_cmdMatches.Count > 0)
                {
                    e.Handled = true;
                    _cmdSelIndex = Math.Max(_cmdSelIndex - 1, 0);
                    SyncCmdSelection();
                }
                break;
            case Key.Escape:
                CloseCmdSearchPanel();
                e.Handled = true;
                break;
        }
    }

    // 单击结果项 = 选中高亮（不插入），便于在中文输入法下稳定选择
    private void CmdMatchList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (CmdMatchList.SelectedIndex >= 0 && CmdMatchList.SelectedIndex < _cmdMatches.Count)
        {
            _cmdSelIndex = CmdMatchList.SelectedIndex;
            SyncCmdSelection();
        }
    }

    // 双击结果项 = 插入当前选中项（绕开输入法对 Enter 的吞键问题）
    private void CmdMatchList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CmdMatchList.SelectedIndex >= 0 && CmdMatchList.SelectedIndex < _cmdMatches.Count)
            InsertCmd(_cmdMatches[CmdMatchList.SelectedIndex]);
    }

    // 注意：不要在此关闭 Popup——点击结果项时焦点会离开 TextBox 触发本事件，
    // 若此时关闭 Popup 会导致 MouseUp 无法触发、无法插入。Popup 的 StaysOpen=False 已处理外部点击收起。
    private void CmdSearchBox_LostFocus(object sender, RoutedEventArgs e) { }

    // 点击搜索面板以外的区域 → 收起搜索面板（实现「点别处关闭」）
    private void RootGrid_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (CmdSearchPanel.Visibility == Visibility.Visible &&
            !CmdSearchPanel.IsAncestorOf(e.OriginalSource as DependencyObject))
        {
            CloseCmdSearchPanel();
        }
    }

    private void SyncCmdSelection()
    {
        CmdMatchList.SelectedIndex = _cmdSelIndex;
        if (_cmdSelIndex >= 0 && CmdMatchList.SelectedItem != null)
            CmdMatchList.ScrollIntoView(CmdMatchList.SelectedItem);
    }

    // 在指定位置（步骤正下方 / 末尾）就地展开命令搜索框
    private void OpenInsertSearch(UIElement target, int insertIndex)
    {
        if (Vm == null) return;
        _insertIndex = insertIndex;
        EndAddBtn.Visibility = Visibility.Collapsed;  // 隐藏「添加步骤」按钮，让搜索框占其原位
        CmdSearchPanel.Visibility = Visibility.Visible;
        CmdSearchBox.Text = string.Empty;
        Keyboard.Focus(CmdSearchBox);
    }

    // 关闭搜索面板：恢复「添加步骤」按钮的显示
    private void CloseCmdSearchPanel()
    {
        CmdSearchPanel.Visibility = Visibility.Collapsed;
        EndAddBtn.Visibility = Visibility.Visible;
    }

    // 右键菜单「➕ 插入步骤」：插入到该步骤正下方
    private void InsertAtNode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Parent is ContextMenu cm
            && cm.PlacementTarget is FrameworkElement border
            && border.DataContext is WorkflowNode node && Vm != null)
            OpenInsertSearch(border, Vm.Nodes.IndexOf(node) + 1);
    }

    // 画布空白处双击：在流程末尾添加
    private void EmptyArea_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindNode(e.OriginalSource as DependencyObject) != null) return;  // 点在步骤上则不处理
        if (Vm == null) return;
        OpenInsertSearch(EndAddBtn, Vm.Nodes.Count);
    }

    // 末尾「➕ 添加步骤」：插入到流程末尾
    private void EndAddBtn_Click(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        OpenInsertSearch(EndAddBtn, Vm.Nodes.Count);
    }

    private void InsertCmd(AutomationCommand cmd)
    {
        if (Vm == null || _insertIndex < 0) return;
        Vm.InsertNode(cmd, _insertIndex);   // 一律插到记录的位置（步骤正下方 / 末尾）
        Vm.CommandRegistry.RecordCommandUsage(cmd);
        CmdSearchBox.Text = string.Empty;
        CloseCmdSearchPanel();
        Keyboard.ClearFocus();
    }
}
