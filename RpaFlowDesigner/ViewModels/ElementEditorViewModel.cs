using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>
/// 应用内元素编辑器 ViewModel：
/// - 基于 Windows UI Automation 实时追踪并高亮光标下的桌面 UI 元素（不依赖浏览器插件）
/// - 锁定后构建元素树（从目标回溯父链，可懒加载子节点）
/// - 展示选中元素属性并生成/编辑选择器
/// - 维护可复用的元素库（随项目持久化）
/// </summary>
public class ElementEditorViewModel : ObservableObject
{
    private readonly ElementSpyService _spy;
    private readonly MainViewModel _host;

    private bool _isSpying;
    private UiElementSnapshot? _hoverPreview;
    private UiElementSnapshot? _selected;
    private string _selectorKey = "automationid";
    private string _desktopSelectorType = "ui"; // 桌面默认以 UiPath 风格输出
    private string _selectorText = "";
    private string _libraryName = "";
    private string _statusText = "就绪。点击「开始捕捉」后，将鼠标移到目标软件上，单击锁定元素，右键/Esc 取消。";
    private CapturedElementInfo? _selectedLibraryItem;

    public ObservableCollection<ElementNodeViewModel> TreeRoots { get; } = new();
    public ObservableCollection<CapturedElementInfo> ElementLibrary { get; } = new();
    public List<string> SelectorKeys { get; } = new() { "automationid", "name", "classname" };

    public ElementEditorViewModel(ElementSpyService spy, MainViewModel host)
    {
        _spy = spy;
        _host = host;

        StartSpyCommand = new RelayCommand(_ => StartSpy(), _ => !_isSpying);
        StopSpyCommand = new RelayCommand(_ => StopSpy(), _ => _isSpying);
        LockCommand = new RelayCommand(_ => LockNow(), _ => _isSpying);
        SelectNodeCommand = new RelayCommand(SelectNode);
        LoadChildrenCommand = new RelayCommand(LoadChildren);
        ApplySelectorKeyCommand = new RelayCommand(ApplySelectorKey);
        CopySelectorCommand = new RelayCommand(_ => CopySelector());
        SaveToLibraryCommand = new RelayCommand(_ => SaveToLibrary(), _ => _selected != null);
        ApplyToNodeCommand = new RelayCommand(_ => ApplyToNode(), _ => !string.IsNullOrWhiteSpace(_selectorText));
        SelectLibraryItemCommand = new RelayCommand(SelectLibraryItem);
        DeleteLibraryItemCommand = new RelayCommand(DeleteLibraryItem);
        SetDesktopSelectorTypeCommand = new RelayCommand(p => SetDesktopSelectorType(p as string));

        _spy.ElementHovered += (s, e) =>
        {
            HoverPreview = e;
            if (e?.Element != null) _spy.Highlight(e.Element); // 鼠标移动时高亮框实时跟随
        };
        _spy.ElementLocked += (s, e) => BuildTree(e);
        _spy.ElementLockFailed += (s, e) =>
        {
            IsSpying = false;
            StatusText = "⚠ 锁定失败：目标元素已失效，请重新把鼠标移到目标组件上，再次单击锁定。";
        };

        RefreshLibrary();
    }

    public bool IsSpying
    {
        get => _isSpying;
        private set => SetProperty(ref _isSpying, value);
    }

    public UiElementSnapshot? HoverPreview
    {
        get => _hoverPreview;
        set => SetProperty(ref _hoverPreview, value);
    }

    public UiElementSnapshot? Selected
    {
        get => _selected;
        private set
        {
            if (SetProperty(ref _selected, value) && value != null)
                SelectorText = BuildSelectorText(value, _selectorKey);
        }
    }

    public string SelectorKey
    {
        get => _selectorKey;
        set
        {
            if (SetProperty(ref _selectorKey, value) && _selected != null)
                SelectorText = BuildSelectorText(_selected, value);
        }
    }

    /// <summary>桌面选择器的输出格式：ui（UiPath 风格）/ native（desktop:// 原生）。</summary>
    public string DesktopSelectorType
    {
        get => _desktopSelectorType;
        set
        {
            if (SetProperty(ref _desktopSelectorType, value) && _selected != null)
                SelectorText = BuildSelectorText(_selected, _selectorKey);
        }
    }

    public ICommand SetDesktopSelectorTypeCommand { get; }

    public string SelectorText
    {
        get => _selectorText;
        set => SetProperty(ref _selectorText, value);
    }

    public string LibraryName
    {
        get => _libraryName;
        set => SetProperty(ref _libraryName, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public CapturedElementInfo? SelectedLibraryItem
    {
        get => _selectedLibraryItem;
        set => SetProperty(ref _selectedLibraryItem, value);
    }

    public ICommand StartSpyCommand { get; }
    public ICommand StopSpyCommand { get; }
    public ICommand LockCommand { get; }
    public ICommand SelectNodeCommand { get; }
    public ICommand LoadChildrenCommand { get; }
    public ICommand ApplySelectorKeyCommand { get; }
    public ICommand CopySelectorCommand { get; }
    public ICommand SaveToLibraryCommand { get; }
    public ICommand ApplyToNodeCommand { get; }
    public ICommand SelectLibraryItemCommand { get; }
    public ICommand DeleteLibraryItemCommand { get; }

    // ===== 捕捉控制 =====
    private void StartSpy()
    {
        TreeRoots.Clear();
        HoverPreview = null;
        _spy.StartSpying();
        IsSpying = true;
        StatusText = "🔍 捕捉中：把鼠标移到目标软件的 UI 组件上，单击锁定，右键或 Esc 取消。";
    }

    private void StopSpy()
    {
        _spy.Stop();
        IsSpying = false;
        StatusText = "已停止捕捉。";
    }

    private void LockNow()
    {
        _spy.LockCurrent();
    }

    // ===== 树构建 =====
    private void BuildTree(UiElementSnapshot leaf)
    {
        IsSpying = false;
        if (leaf?.Element == null)
        {
            StatusText = "⚠ 锁定失败：无法读取该元素，请重新把鼠标移到目标组件上，再次单击锁定。";
            return;
        }
        var chain = _spy.GetParentChain(leaf.Element);

        TreeRoots.Clear();
        ElementNodeViewModel? prev = null;
        foreach (var snap in chain)
        {
            var node = new ElementNodeViewModel(snap);
            node.LoadChildrenRequested += (s, n) => LoadChildren(n);
            if (prev == null) TreeRoots.Add(node);
            else { prev.Children.Add(node); prev.MarkChildrenLoaded(); }
            prev = node;
        }

        if (prev != null)
        {
            prev.IsSelected = true;
            SelectNode(prev);
        }
        StatusText = $"✅ 已锁定 {leaf.Summary}。可在左侧树中选择其它层级，或编辑右侧选择器。";
    }

    private void LoadChildren(object? param)
    {
        if (param is not ElementNodeViewModel node) return;
        if (node.Element == null || node.Children.Count > 0) { node.MarkChildrenLoaded(); return; }
        node.IsLoading = true;
        try
        {
            var kids = _spy.GetChildren(node.Element);
            foreach (var k in kids)
            {
                var child = new ElementNodeViewModel(k);
                child.LoadChildrenRequested += (s, n) => LoadChildren(n);
                node.Children.Add(child);
            }
            node.MarkChildrenLoaded();
        }
        finally
        {
            node.IsLoading = false;
        }
    }

    // ===== 选中与选择器 =====
    private void SelectNode(object? param)
    {
        if (param is not ElementNodeViewModel node) return;
        Selected = new UiElementSnapshot
        {
            Element = node.Element,
            Name = node.Name,
            AutomationId = node.AutomationId,
            ClassName = node.ClassName,
            ControlType = node.ControlType,
            ProcessName = node.ProcessName,
            Rect = node.Rect,
            Selector = node.Selector,
            Summary = node.Summary
        };
        _spy.Highlight(node.Element);
    }

    private void ApplySelectorKey(object? param)
    {
        if (param is string key && !string.IsNullOrEmpty(key))
            SelectorKey = key;
    }

    private string BuildSelectorText(UiElementSnapshot snap, string keyType)
        => _desktopSelectorType == "ui"
            ? UiPathSelector.BuildDesktopSelector(snap, keyType)
            : ElementSpyService.BuildSelector(snap, keyType);

    private void SetDesktopSelectorType(string? t)
    {
        if (t is "ui" or "native") DesktopSelectorType = t;
    }

    private void CopySelector()
    {
        if (string.IsNullOrEmpty(_selectorText)) return;
        try { Clipboard.SetText(_selectorText); StatusText = "📋 选择器已复制到剪贴板。"; }
        catch { /* 忽略 */ }
    }

    // ===== 元素库 =====
    private void SaveToLibrary()
    {
        var sel = _selected;
        if (sel == null) return;
        var name = string.IsNullOrWhiteSpace(_libraryName)
            ? (sel.Name ?? sel.ControlType)
            : _libraryName;
        var info = new CapturedElementInfo
        {
            Name = name,
            Selector = _selectorText,
            ControlType = sel.ControlType,
            AutomationId = sel.AutomationId,
            ClassName = sel.ClassName,
            ElementName = sel.Name ?? string.Empty,
            ProcessName = sel.ProcessName,
            Summary = sel.Summary
        };
        _host.CurrentProject?.Elements.Add(info);
        _host.MarkDirty();
        RefreshLibrary();
        _host.RefreshSavedElements();
        _ = _host.SaveProjectSilentlyAsync();
        SelectedLibraryItem = info;
        LibraryName = "";
        StatusText = $"💾 已保存到元素库：{name}";
    }

    private void SelectLibraryItem(object? param)
    {
        if (param is not CapturedElementInfo item) return;
        SelectedLibraryItem = item;
        SelectorText = item.Selector;
        StatusText = $"已选中库元素：{item.Name}（{item.Summary}）";
    }

    private void DeleteLibraryItem(object? param)
    {
        if (param is not CapturedElementInfo item || _host.CurrentProject == null) return;
        _host.CurrentProject.Elements.Remove(item);
        if (SelectedLibraryItem == item) SelectedLibraryItem = null;
        RefreshLibrary();
        _host.RefreshSavedElements();
        _host.MarkDirty();
        _ = _host.SaveProjectSilentlyAsync();
        StatusText = $"🗑 已删除库元素：{item.Name}";
    }

    private void RefreshLibrary()
    {
        ElementLibrary.Clear();
        if (_host.CurrentProject?.Elements != null)
            foreach (var e in _host.CurrentProject.Elements)
                ElementLibrary.Add(e);
    }

    // ===== 应用到当前节点 =====
    private void ApplyToNode()
    {
        if (string.IsNullOrWhiteSpace(_selectorText)) return;
        var summary = _selected?.Summary ?? "元素";
        var text = _selected?.Name ?? "";
        _host.ApplyCapturedSelector(_selectorText, summary, text);
        StatusText = $"✅ 选择器已写入当前步骤：{_selectorText}";
    }
}
