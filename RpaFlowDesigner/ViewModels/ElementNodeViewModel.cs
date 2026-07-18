using System.Collections.ObjectModel;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>元素编辑器中的树节点，封装一个桌面元素（UI/AA/JAVA 任一引擎）并支持懒加载子节点。</summary>
public class ElementNodeViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded;
    private bool _childrenLoaded;
    private bool _isLoading;

    public DesktopElement? Element { get; }
    public string Name { get; }
    public string AutomationId { get; }
    public string ClassName { get; }
    public string ControlType { get; }
    public string ProcessName { get; }
    public RectInfo Rect { get; }
    public string Selector { get; }
    public string Summary { get; }

    public ObservableCollection<ElementNodeViewModel> Children { get; } = new();

    /// <summary>请求父级（编辑器 VM）加载子节点。</summary>
    public event EventHandler<ElementNodeViewModel>? LoadChildrenRequested;

    public ElementNodeViewModel(UiElementSnapshot snap)
    {
        Element = snap.Element;
        Name = snap.Name;
        AutomationId = snap.AutomationId;
        ClassName = snap.ClassName;
        ControlType = snap.ControlType;
        ProcessName = snap.ProcessName;
        Rect = snap.Rect;
        Selector = snap.Selector;
        Summary = snap.Summary;
    }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) ? $"{ControlType} ({ClassName})" : $"{ControlType} '{Name}'";

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value && !_childrenLoaded && !_isLoading)
                LoadChildrenRequested?.Invoke(this, this);
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public void MarkChildrenLoaded() => _childrenLoaded = true;

    public bool HasElement => Element != null;
}
