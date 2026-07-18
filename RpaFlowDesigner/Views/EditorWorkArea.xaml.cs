using System.Collections.Specialized;
using System.Windows.Controls;

namespace RpaFlowDesigner.Views;

public partial class EditorWorkArea : UserControl
{
    public EditorWorkArea()
    {
        InitializeComponent();
    }

    // 日志新增时自动滚动到底部，方便查看最新执行/异常信息。
    private void LogList_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not ListBox list) return;
        if (list.Items is INotifyCollectionChanged notify)
        {
            notify.CollectionChanged += (s, args) =>
            {
                if (args.NewItems != null && list.Items.Count > 0)
                {
                    list.ScrollIntoView(list.Items[^1]);
                }
            };
        }
    }
}
