using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Input;
using RpaFlowDesigner.ViewModels;

namespace RpaFlowDesigner.Views;

public partial class ValidationPanelView : UserControl
{
    private MainViewModel? _vm;

    public ValidationPanelView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null)
            _vm.PropertyChanged -= OnPropertyChanged;
        _vm = e.NewValue as MainViewModel;
        if (_vm != null)
        {
            _vm.PropertyChanged += OnPropertyChanged;
            UpdateSummary();
        }
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ValidationResultsCount))
            UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (_vm != null)
            SummaryTextBlock.Text = $"共 {_vm.ValidationResultsCount} 个问题";
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm != null)
            _vm.ShowValidationPanel = false;
    }
}
