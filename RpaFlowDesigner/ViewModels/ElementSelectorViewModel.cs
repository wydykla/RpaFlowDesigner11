using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>
/// 统一「元素编辑器 + 元素选择器」：
/// - 支持四种选择器引擎：AA（Active Accessibility）、UI（UI Automation）、JAVA（Java Access Bridge）、网页（浏览器插件）。
/// - 桌面引擎（AA/UI/JAVA）基于 Windows UI Automation 实时捕捉并高亮，锁定后构建父链树，可懒加载子节点。
/// - 网页引擎通过 WebSelectorBridge 与本地已打开的浏览器扩展通信，在真实页面上拾取。
/// - 快捷键：F2 暂停 5 秒（便于在目标程序里展开子菜单后再继续）；F4 在四种引擎间循环切换。
/// 桌面选择器默认以 UiPath 风格输出（&lt;html app='...' title='...' /&gt; &lt;ui ctrl='...' ... /&gt;），也可切回 desktop:// 原生格式。
/// </summary>
public class ElementSelectorViewModel : ObservableObject
{
    public enum SelectorEngine { Aa, Ui, Java, Web }

    private readonly ElementSpyService _spy;
    private readonly WebSelectorBridge _bridge;
    private readonly MainViewModel _host;
    private readonly DesktopAutomationEngine _desktop = new();
    /// <summary>打开选择器时选中的目标节点：拾取结果一律写回它，避免用户在窗口打开期间切换选中节点而填错/丢失。</summary>
    private readonly WorkflowNode? _targetNode;
    private bool _desktopBusy;

    private bool _isSpying;
    private UiElementSnapshot? _hoverPreview;
    private UiElementSnapshot? _selected;
    private string _selectorKey = "automationid";
    private string _desktopSelectorType = "ui"; // 桌面默认以 UiPath 风格输出
    private string _selectorText = "";
    private string _libraryName = "";
    private string _statusText = "选择左上角的引擎（AA / UI / JAVA / 网页），点「开始捕捉」后把鼠标移到目标上，单击锁定，F2 暂停，F4 切换引擎，右键 / Esc 取消。";
    private CapturedElementInfo? _selectedLibraryItem;

    private CapturedWebElement? _webCaptured;
    private string _webSelectorType = "ui";
    private bool _webOnline;
    private bool _webBusy;

    private SelectorEngine _engine = SelectorEngine.Ui;

    public ObservableCollection<ElementNodeViewModel> TreeRoots { get; } = new();
    public ObservableCollection<CapturedElementInfo> ElementLibrary { get; } = new();
    public List<string> SelectorKeys { get; } = new() { "automationid", "name", "classname" };
    public List<SelectorEngine> Engines { get; } = new() { SelectorEngine.Aa, SelectorEngine.Ui, SelectorEngine.Java, SelectorEngine.Web };
    public ObservableCollection<AttributeItem> WebAttributes { get; } = new();

    public ElementSelectorViewModel(ElementSpyService spy, WebSelectorBridge bridge, MainViewModel host)
    {
        _spy = spy;
        _bridge = bridge;
        _host = host;
        _targetNode = _host.FlowCanvas?.SelectedNode;

        StartSpyCommand = new RelayCommand(_ => StartSpy(), _ => !_isSpying);
        StopSpyCommand = new RelayCommand(_ => StopSpy(), _ => _isSpying);
        PauseCommand = new RelayCommand(_ => DoPause(), _ => _isSpying && !IsWeb);
        SwitchEngineCommand = new RelayCommand(_ => SwitchEngine());
        LockCommand = new RelayCommand(_ => LockNow(), _ => _isSpying && !IsWeb);
        SelectNodeCommand = new RelayCommand(SelectNode);
        LoadChildrenCommand = new RelayCommand(LoadChildren);
        ApplySelectorKeyCommand = new RelayCommand(ApplySelectorKey);
        CopySelectorCommand = new RelayCommand(_ => CopySelector());
        SaveToLibraryCommand = new RelayCommand(_ => SaveToLibrary(), _ => CanSave);
        ApplyToNodeCommand = new RelayCommand(_ => ApplyToNode(), _ => CanApply);
        SelectLibraryItemCommand = new RelayCommand(SelectLibraryItem);
        UseLibraryItemCommand = new RelayCommand(UseLibraryItem);
        DeleteLibraryItemCommand = new RelayCommand(DeleteLibraryItem);
        SetSelectorTypeCommand = new RelayCommand(p => SetSelectorType(p as string));
        SetDesktopSelectorTypeCommand = new RelayCommand(p => SetDesktopSelectorType(p as string));
        RequestWebPickCommand = new RelayCommand(_ => _bridge.RequestPick());
        ValidateWebCommand = new RelayCommand(async _ => await ValidateWebAsync(), _ => IsWeb && !string.IsNullOrWhiteSpace(SelectorText) && !_webBusy);
        HighlightWebCommand = new RelayCommand(async _ => await HighlightWebAsync(), _ => IsWeb && !string.IsNullOrWhiteSpace(SelectorText) && !_webBusy);
        ValidateDesktopCommand = new RelayCommand(async _ => await ValidateDesktopAsync(), _ => !IsWeb && !string.IsNullOrWhiteSpace(SelectorText) && !_desktopBusy);
        HighlightDesktopCommand = new RelayCommand(async _ => await HighlightDesktopAsync(), _ => !IsWeb && !string.IsNullOrWhiteSpace(SelectorText) && !_desktopBusy);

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
        _bridge.ElementCaptured += (s, el) =>
            Application.Current.Dispatcher.Invoke(() => OnWebCaptured(el));
        _bridge.PickerStatusChanged += (s, online) =>
            Application.Current.Dispatcher.Invoke(() => WebOnline = online);
        WebOnline = _bridge.IsPickerOnline;

        RefreshLibrary();
    }

    // ===== 命令 =====
    public ICommand StartSpyCommand { get; }
    public ICommand StopSpyCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand SwitchEngineCommand { get; }
    public ICommand LockCommand { get; }
    public ICommand SelectNodeCommand { get; }
    public ICommand LoadChildrenCommand { get; }
    public ICommand ApplySelectorKeyCommand { get; }
    public ICommand CopySelectorCommand { get; }
    public ICommand SaveToLibraryCommand { get; }
    public ICommand ApplyToNodeCommand { get; }
    public ICommand SelectLibraryItemCommand { get; }
    public ICommand UseLibraryItemCommand { get; }
    public ICommand DeleteLibraryItemCommand { get; }
    public ICommand SetSelectorTypeCommand { get; }
    public ICommand SetDesktopSelectorTypeCommand { get; }
    public ICommand RequestWebPickCommand { get; }
    public ICommand ValidateWebCommand { get; }
    public ICommand HighlightWebCommand { get; }
    public ICommand ValidateDesktopCommand { get; }
    public ICommand HighlightDesktopCommand { get; }

    // ===== 通用状态 =====
    public bool IsSpying
    {
        get => _isSpying;
        private set => SetProperty(ref _isSpying, value);
    }

    public bool WebOnline
    {
        get => _webOnline;
        private set => SetProperty(ref _webOnline, value);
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
                SelectorText = BuildDesktopSelectorText(value, _selectorKey, _engine);
        }
    }

    public string SelectorKey
    {
        get => _selectorKey;
        set
        {
            if (SetProperty(ref _selectorKey, value) && _selected != null && !IsWeb)
                SelectorText = BuildDesktopSelectorText(_selected, value, _engine);
        }
    }

    /// <summary>桌面选择器的输出格式：ui（UiPath 风格）/ native（desktop:// 原生）。</summary>
    public string DesktopSelectorType
    {
        get => _desktopSelectorType;
        set
        {
            if (SetProperty(ref _desktopSelectorType, value) && _selected != null && !IsWeb)
                SelectorText = BuildDesktopSelectorText(_selected, _selectorKey, _engine);
        }
    }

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

    // ===== 引擎 =====
    public SelectorEngine Engine
    {
        get => _engine;
        set
        {
            if (SetProperty(ref _engine, value))
            {
                _spy.Engine = value switch
                {
                    SelectorEngine.Aa => DesktopEngineKind.Aa,
                    SelectorEngine.Java => DesktopEngineKind.Java,
                    _ => DesktopEngineKind.Ui
                };
                OnPropertyChanged(nameof(EngineName));
                OnPropertyChanged(nameof(IsWeb));
                if (_selected != null && !IsWeb)
                    SelectorText = BuildDesktopSelectorText(_selected, _selectorKey, _engine);
                if (!IsWeb) StatusText = $"已切换引擎：{EngineLabel}。点「开始捕捉」后把鼠标移到目标上单击锁定。";
                else StatusText = "已切换引擎：网页（浏览器插件）。点「开始捕捉」会自动通知扩展开始拾取，然后在页面上点选元素。";
            }
        }
    }

    private void SyncEngine() => _spy.Engine = _engine switch
    {
        SelectorEngine.Aa => DesktopEngineKind.Aa,
        SelectorEngine.Java => DesktopEngineKind.Java,
        _ => DesktopEngineKind.Ui
    };

    public string EngineName => _engine.ToString();
    public bool IsWeb => _engine == SelectorEngine.Web;
    public static string EngineLabelOf(SelectorEngine e) => e switch
    {
        SelectorEngine.Aa => "AA（Active Accessibility）",
        SelectorEngine.Ui => "UI（UI Automation）",
        SelectorEngine.Java => "JAVA（Java Access Bridge）",
        SelectorEngine.Web => "网页（浏览器插件）",
        _ => e.ToString()
    };
    public string EngineLabel => EngineLabelOf(_engine);

    public void SetEngine(SelectorEngine engine) => Engine = engine;

    // ===== 网页捕捉 =====
    public CapturedWebElement? WebCaptured
    {
        get => _webCaptured;
        private set
        {
            if (!SetProperty(ref _webCaptured, value)) return;
            if (value != null)
            {
                WebSelectorType = "ui"; // 触发 UpdateWebSelectorText -> 生成描述式选择器
            }
            OnPropertyChanged(nameof(CanSave));
        }
    }

    public string WebSelectorType
    {
        get => _webSelectorType;
        set { if (SetProperty(ref _webSelectorType, value)) UpdateWebSelectorText(); }
    }

    private void UpdateWebSelectorText()
    {
        if (_webCaptured == null) return;
        SelectorText = _webSelectorType switch
        {
            "css" => _webCaptured.CssSelector,
            "xpath" => _webCaptured.XPath,
            _ => UiPathSelector.BuildWebSelector(_webCaptured)
        };
    }

    private void SetSelectorType(string? t)
    {
        if (t is "css" or "xpath" or "ui") WebSelectorType = t;
    }

    private void SetDesktopSelectorType(string? t)
    {
        if (t is "ui" or "native") DesktopSelectorType = t;
    }

    private void OnWebCaptured(CapturedWebElement el)
    {
        WebCaptured = el;
        WebAttributes.Clear();
        if (el.Attributes != null)
            foreach (var kv in el.Attributes.Take(200))
                WebAttributes.Add(new AttributeItem { Key = kv.Key, Value = kv.Value });
        StatusText = $"✅ 已捕获 {el.Summary}（{el.PageTitle}）— 已自动写入当前步骤的选择器，可微调后再次「应用到当前步骤」。";
        ApplyToNode(); // 网页捕获成功后立即写回目标节点（修复此前只提示未真正写入的问题）
    }

    // ===== 捕捉控制 =====
    private void StartSpy()
    {
        if (IsWeb)
        {
            _bridge.RequestPick();
            StatusText = "🔍 已通知浏览器扩展开始拾取，请在页面上点选目标元素。";
        }
        else
        {
            TreeRoots.Clear();
            HoverPreview = null;
            SyncEngine();
            _spy.StartSpying();
            IsSpying = true;
            StatusText = $"🔍 捕捉中（{EngineLabel}）：把鼠标移到目标软件的组件上，单击锁定，右键或 Esc 取消。";
        }
    }

    private void StopSpy()
    {
        if (!IsWeb) _spy.Stop();
        IsSpying = false;
        StatusText = "已停止捕捉。";
    }

    private void DoPause()
    {
        if (IsWeb) return;
        _spy.Pause(5);
        StatusText = "⏸ 已暂停 5 秒，便于在目标程序里展开子菜单 / 触发悬浮后再继续。";
    }

    private void SwitchEngine()
    {
        Engine = _engine switch
        {
            SelectorEngine.Aa => SelectorEngine.Ui,
            SelectorEngine.Ui => SelectorEngine.Java,
            SelectorEngine.Java => SelectorEngine.Web,
            _ => SelectorEngine.Aa
        };
    }

    private void LockNow()
    {
        if (!IsWeb) _spy.LockCurrent();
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
        StatusText = $"✅ 已锁定 {leaf.Summary}。已在右侧生成选择器并自动写入当前步骤，可继续微调后再次「应用到当前步骤」。";
        ApplyToNode(); // 锁定成功后立即写回目标节点，省去手动点「应用到当前步骤」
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
        finally { node.IsLoading = false; }
    }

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

    // ===== 选择器生成（按引擎方案）=====
    private string BuildDesktopSelectorText(UiElementSnapshot snap, string keyType, SelectorEngine engine)
    {
        if (_desktopSelectorType == "ui")
            return UiPathSelector.BuildDesktopSelector(snap, keyType);
        return BuildSelector(snap, keyType, engine);
    }

    private static string BuildSelector(UiElementSnapshot snap, string keyType, SelectorEngine engine)
    {
        var value = keyType switch
        {
            "automationid" => snap.AutomationId,
            "name" => snap.Name,
            "classname" => snap.ClassName,
            _ => snap.Name
        };
        var scheme = engine switch
        {
            SelectorEngine.Aa => "aa",
            SelectorEngine.Java => "java",
            _ => "desktop" // UI 使用运行时可识别的 desktop:// 方案
        };
        return $"{scheme}://{snap.ControlType}[{keyType}={Escape(value)}]";
    }

    private static string Escape(string v) => v.Replace("\\", "\\\\").Replace("]", "\\]");

    // ===== 元素库 =====
    private bool CanSave => IsWeb ? _webCaptured != null : _selected != null;
    private bool CanApply => !string.IsNullOrWhiteSpace(_selectorText);

    private void CopySelector()
    {
        if (string.IsNullOrEmpty(_selectorText)) return;
        try { Clipboard.SetText(_selectorText); StatusText = "📋 选择器已复制到剪贴板。"; }
        catch { /* 忽略 */ }
    }

    /// <summary>校验网页选择器：在目标页面查找匹配元素，反馈数量/是否唯一。</summary>
    private async System.Threading.Tasks.Task ValidateWebAsync()
    {
        if (!IsWeb || string.IsNullOrWhiteSpace(SelectorText)) return;
        _webBusy = true;
        CommandManager.InvalidateRequerySuggested();
        StatusText = "⏳ 正在校验元素（请确保目标网页为浏览器当前活动标签）...";
        try
        {
            var r = await _bridge.ValidateSelectorAsync(SelectorText);
            var pageNote = BuildPageNote(SelectorText, r);
            StatusText = (r.Ok ? r.Data ?? "✅ 校验完成" : $"❌ 校验失败：{r.Error}") + pageNote;
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 校验异常：{ex.Message}";
        }
        finally
        {
            _webBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>高亮网页选择器：在目标页面用红框标出所有匹配元素。</summary>
    private async System.Threading.Tasks.Task HighlightWebAsync()
    {
        if (!IsWeb || string.IsNullOrWhiteSpace(SelectorText)) return;
        _webBusy = true;
        CommandManager.InvalidateRequerySuggested();
        StatusText = "⏳ 正在高亮元素（请切到目标网页标签查看红色边框）...";
        try
        {
            var r = await _bridge.HighlightSelectorAsync(SelectorText);
            var pageNote = BuildPageNote(SelectorText, r);
            StatusText = (r.Ok ? r.Data ?? "🔦 已高亮" : $"❌ 高亮失败：{r.Error}") + pageNote;
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 高亮异常：{ex.Message}";
        }
        finally
        {
            _webBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>校验桌面选择器：在屏幕上实时定位目标程序的元素，反馈数量 / 是否唯一。</summary>
    private async System.Threading.Tasks.Task ValidateDesktopAsync()
    {
        if (IsWeb || string.IsNullOrWhiteSpace(SelectorText)) return;
        _desktopBusy = true;
        CommandManager.InvalidateRequerySuggested();
        StatusText = "⏳ 正在校验桌面元素（请确保目标程序在前台且元素可见）...";
        try
        {
            var list = await System.Threading.Tasks.Task.Run(() => _desktop.FindAllElements(SelectorText));
            if (list.Count == 0)
                StatusText = "❌ 未找到匹配元素（0 个）：" + SelectorText;
            else if (list.Count == 1)
                StatusText = "✅ 校验通过：唯一匹配 1 个元素 → " + DescribeDesktop(list[0]);
            else
                StatusText = $"⚠️ 校验通过但不唯一：匹配 {list.Count} 个元素（建议细化选择器）→ 首个 {DescribeDesktop(list[0])}";
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 校验异常：{ex.Message}";
        }
        finally
        {
            _desktopBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>高亮桌面选择器：在屏幕上用蓝框标出命中元素（约 3 秒）。</summary>
    private async System.Threading.Tasks.Task HighlightDesktopAsync()
    {
        if (IsWeb || string.IsNullOrWhiteSpace(SelectorText)) return;
        _desktopBusy = true;
        CommandManager.InvalidateRequerySuggested();
        StatusText = "⏳ 正在定位并高亮桌面元素...";
        try
        {
            var el = await System.Threading.Tasks.Task.Run(() => _desktop.FindFirstElement(SelectorText));
            if (el == null)
            {
                StatusText = "❌ 未找到可高亮的桌面元素：" + SelectorText;
                return;
            }
            _spy.ShowElement(el);
            StatusText = "🔦 已高亮桌面元素（约 3 秒）：" + DescribeDesktop(el);
            await System.Threading.Tasks.Task.Delay(3000);
            _spy.HideHighlight();
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 高亮异常：{ex.Message}";
        }
        finally
        {
            _desktopBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static string DescribeDesktop(AutomationElement el)
    {
        var name = el.Current.Name;
        var ctl = el.Current.ControlType?.LocalizedControlType ?? "element";
        return string.IsNullOrWhiteSpace(name) ? ctl : $"{ctl} '{name}'";
    }

    private static string DescribeDesktop(DesktopElement el)
    {
        var name = el.Name;
        var ctl = el.ControlType ?? "element";
        return string.IsNullOrWhiteSpace(name) ? ctl : $"{ctl} '{name}'";
    }

    private void SaveToLibrary()
    {
        CapturedElementInfo info;
        if (IsWeb)
        {
            if (_webCaptured == null) return;
            var name = string.IsNullOrWhiteSpace(_libraryName) ? _webCaptured.Summary : _libraryName;
            info = new CapturedElementInfo
            {
                Name = name,
                Selector = _selectorText,
                ControlType = _webCaptured.Tag,
                ElementName = _webCaptured.Text,
                Summary = _webCaptured.Summary
            };
        }
        else
        {
            if (_selected == null) return;
            var name = string.IsNullOrWhiteSpace(_libraryName) ? _selected.Name : _libraryName;
            info = new CapturedElementInfo
            {
                Name = name,
                Selector = _selectorText,
                ControlType = _selected.ControlType,
                AutomationId = _selected.AutomationId,
                ClassName = _selected.ClassName,
                ElementName = _selected.Name,
                ProcessName = _selected.ProcessName,
                Summary = _selected.Summary
            };
        }
        _host.CurrentProject?.Elements.Add(info);
        _host.MarkDirty();
        RefreshLibrary();
        _host.RefreshSavedElements();
        _ = _host.SaveProjectSilentlyAsync();
        SelectedLibraryItem = info;
        LibraryName = "";
        StatusText = $"💾 已保存到元素库：{info.Name}";
    }

    private void SelectLibraryItem(object? param)
    {
        if (param is not CapturedElementInfo item) return;
        SelectedLibraryItem = item;
        SelectorText = item.Selector;
        SwitchEngineToMatchSelector(item.Selector);
        StatusText = $"已选中库元素：{item.Name}（{item.Summary}）";
    }

    private void UseLibraryItem(object? param)
    {
        if (param is not CapturedElementInfo item) return;
        SelectedLibraryItem = item;
        SelectorText = item.Selector;
        SwitchEngineToMatchSelector(item.Selector);
        ApplyToNode();
        StatusText = $"✅ 已使用库元素「{item.Name}」并写入当前步骤：{item.Selector}";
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

    private void ApplyToNode()
    {
        if (string.IsNullOrWhiteSpace(_selectorText)) return;
        var summary = IsWeb ? (_webCaptured?.Summary ?? "网页元素") : (_selected?.Summary ?? "元素");
        var text = IsWeb ? (_webCaptured?.Text ?? "") : (_selected?.Name ?? "");
        var node = _targetNode ?? _host.FlowCanvas?.SelectedNode;
        _host.ApplyCapturedSelector(_selectorText, summary, text, IsWeb ? "ClickElement" : "ClickWindow", node);
        StatusText = $"✅ 选择器已写入当前步骤：{_selectorText}";
    }

    /// <summary>按选择器前缀 / 风格自动切换到对应引擎（用于从元素库载入时）。</summary>
    private void SwitchEngineToMatchSelector(string selector)
    {
        if (string.IsNullOrWhiteSpace(selector)) return;
        var target = selector.StartsWith("aa://") ? SelectorEngine.Aa
            : selector.StartsWith("java://") ? SelectorEngine.Java
            : selector.StartsWith("desktop://") ? SelectorEngine.Ui
            : UiPathSelector.IsWebUiPathSelector(selector) ? SelectorEngine.Web
            : UiPathSelector.IsDesktopUiPathSelector(selector) ? SelectorEngine.Ui
            : SelectorEngine.Web; // css / xpath / http 等视为网页
        if (target != _engine) SetEngine(target);
    }

    /// <summary>拼接校验/高亮结果的页面信息：URL + 页面标题，并与选择器中的 &lt;html title&gt; 比对提示。</summary>
    private static string BuildPageNote(string selector, WebExecResult r)
    {
        if (r == null) return "";
        var note = "";
        if (!string.IsNullOrWhiteSpace(r.Url))
            note += $" ｜ 🌐 {r.Url}";
        if (!string.IsNullOrWhiteSpace(r.Title))
            note += $" ｜ 页面标题：{r.Title}";
        if (!string.IsNullOrWhiteSpace(r.Title) && UiPathSelector.IsWebUiPathSelector(selector))
        {
            var expected = UiPathSelector.ParseHtmlMeta(selector).Title;
            if (!string.IsNullOrWhiteSpace(expected)
                && !r.Title.Contains(expected) && !expected.Contains(r.Title))
                note += $" ｜ ⚠️ 页面标题与选择器 <html title='{expected}'> 不一致，可能选错了页面";
        }
        return note;
    }
}
