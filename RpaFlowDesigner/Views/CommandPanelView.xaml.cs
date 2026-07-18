using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class CommandPanelView : UserControl
{
    private Point _dragStartPoint;
    private AutomationCommand? _dragCandidate;

    public CommandPanelView()
    {
        InitializeComponent();
    }

    private void CategoryHeader_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is CommandCategory category)
        {
            category.IsExpanded = !category.IsExpanded;
        }
    }

    private void FavoriteItem_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // 避免点星标时误触发「点击追加」
        _dragCandidate = null;
        if (sender is FrameworkElement element && element.DataContext is AutomationCommand command)
        {
            if (DataContext is ViewModels.CommandPanelViewModel vm)
            {
                vm.ToggleFavorite(command);
            }
            e.Handled = true;
        }
    }

    // ===== 拖拽（Preview 事件，不受子元素事件拦截影响） =====
    private void CategoryList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = FindCommandAtPosition(e.GetPosition(this));
        _dragStartPoint = e.GetPosition(this);
    }

    private void CategoryList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate == null)
            return;

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var command = _dragCandidate;
        _dragCandidate = null; // 防止重复触发

        DragDrop.DoDragDrop(this, command, DragDropEffects.Copy);

        if (DataContext is ViewModels.CommandPanelViewModel vm)
        {
            vm.RecordCommandUsage(command);
        }
    }

    // 点击（未拖动）命令 → 追加到流程序列
    private void CategoryList_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragCandidate != null)
        {
            var command = _dragCandidate;
            _dragCandidate = null;
            AppendCommandToSequence(command);
        }
    }

    private void AppendCommandToSequence(AutomationCommand command)
    {
        if (DataContext is ViewModels.CommandPanelViewModel vm) vm.RecordCommandUsage(command);
        var win = Window.GetWindow(this);
        if (win?.DataContext is MainViewModel mvm)
        {
            mvm.FlowCanvas.AddCommandToSequence(command);
            mvm.MarkDirty();
        }
    }

    private AutomationCommand? FindCommandAtPosition(Point position)
    {
        var hit = InputHitTest(position) as DependencyObject;
        while (hit != null)
        {
            if (hit is FrameworkElement fe && fe.DataContext is AutomationCommand cmd)
                return cmd;
            hit = VisualTreeHelper.GetParent(hit);
        }
        return null;
    }

    // 搜索框 / 结果列表的键盘交互：回车插入选中项，↑/↓ 切换选中项
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CommandPanelViewModel vm) return;
        switch (e.Key)
        {
            case Key.Enter:
                if (vm.SelectedCommand != null)
                {
                    e.Handled = true;
                    AppendCommandToSequence(vm.SelectedCommand);
                }
                break;
            case Key.Down:
                e.Handled = true;
                vm.MoveSelection(1);
                if (vm.SelectedCommand != null) MatchList?.ScrollIntoView(vm.SelectedCommand);
                break;
            case Key.Up:
                e.Handled = true;
                vm.MoveSelection(-1);
                if (vm.SelectedCommand != null) MatchList?.ScrollIntoView(vm.SelectedCommand);
                break;
        }
    }

    // 单击结果列表项即插入对应命令
    private void MatchList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox lb && lb.SelectedItem is AutomationCommand cmd)
            AppendCommandToSequence(cmd);
    }
}
