using System.Windows.Controls;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class VariableManagerView : UserControl
{
    public VariableManagerView()
    {
        InitializeComponent();
    }

    private void DataGrid_InitializingNewItem(object? sender, InitializingNewItemEventArgs e)
    {
        if (e.NewItem is WorkflowVariable v && DataContext is VariableManagerViewModel vm)
        {
            // 用全局唯一短名，避免多行同名触发 WPF 校验失败导致整行红框且无法编辑。
            v.Name = vm.GenerateUniqueName();
            v.DataType = VariableDataType.String;
            v.Scope = VariableScope.Global;
        }
    }

    private void DataGrid_AddingNewItem(object? sender, AddingNewItemEventArgs e)
    {
        if (e.NewItem is WorkflowVariable v && DataContext is VariableManagerViewModel vm)
        {
            // 仅挂到当前工程；Variables 已由视图（ICollectionView）自动加入，不要重复 Add。
            vm.AttachToProject(v);
        }
    }

    // 名称单元格编辑结束时做最终去重校验：空名 / 与已有变量重名则取消提交（源保持原值）。
    private void DataGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (sender is not DataGrid) return;
        if (e.Row.Item is not WorkflowVariable v) return;
        if (e.Column.Header?.ToString() != "名称") return;
        if (e.EditingElement is not TextBox tb) return;
        if (DataContext is not VariableManagerViewModel vm) return;

        var error = vm.GetNameValidationError(tb.Text, v);
        if (error.Length > 0)
        {
            // 取消提交：WPF 会回滚源，单元格恢复显示原值（v.Name）。
            e.Cancel = true;
            vm.ShowStatus(error);
            // 同时弹出醒目对话框，避免标题栏红字被忽略。
            System.Windows.MessageBox.Show(error, "变量名无效",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }
}
