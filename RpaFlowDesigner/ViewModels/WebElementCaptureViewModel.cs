using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>
/// 插件版网页元素捕捉 ViewModel：
/// 与浏览器扩展（插件）通过 WebSelectorBridge 通信，在用户「本地已打开的页面」上做元素捕捉，
/// 不内嵌任何浏览器。扩展把捕捉到的元素经 /element 回传 → 本 VM 展示并支持应用/存库/复制。
/// </summary>
public class WebElementCaptureViewModel : ObservableObject
{
    private readonly WebSelectorBridge _bridge;
    private readonly MainViewModel _host;

    private CapturedWebElement? _captured;
    private string _selectorType = "css";
    private string _selectorText = "";
    private string _statusText =
        "请在浏览器打开目标网页，点击扩展图标 / 右键「选择网页元素」开始拾取；或点击下方「开始捕捉」自动触发扩展。";
    private string _libraryName = "";
    private bool _isOnline;
    private bool _isBusy;

    public ObservableCollection<AttributeItem> Attributes { get; } = new();

    public WebElementCaptureViewModel(MainViewModel host, WebSelectorBridge bridge)
    {
        _host = host;
        _bridge = bridge;

        RequestPickCommand = new RelayCommand(_ => _bridge.RequestPick());
        ApplyToNodeCommand = new RelayCommand(_ => ApplyToNode(), _ => _captured != null);
        SaveToLibraryCommand = new RelayCommand(_ => SaveToLibrary(), _ => _captured != null);
        CopySelectorCommand = new RelayCommand(_ => CopySelector(), _ => !string.IsNullOrEmpty(_selectorText));
        SetSelectorTypeCommand = new RelayCommand(p => SetSelectorType(p as string));
        ValidateCommand = new RelayCommand(async _ => await ValidateAsync(), _ => !string.IsNullOrWhiteSpace(_selectorText) && !_isBusy);
        HighlightCommand = new RelayCommand(async _ => await HighlightAsync(), _ => !string.IsNullOrWhiteSpace(_selectorText) && !_isBusy);

        _bridge.ElementCaptured += (s, el) =>
            Application.Current.Dispatcher.Invoke(() => OnCaptured(el));
        _bridge.PickerStatusChanged += (s, online) =>
            Application.Current.Dispatcher.Invoke(() => IsOnline = online);
        IsOnline = _bridge.IsPickerOnline;
    }

    public bool IsOnline
    {
        get => _isOnline;
        set => SetProperty(ref _isOnline, value);
    }

    public CapturedWebElement? Captured
    {
        get => _captured;
        private set
        {
            if (!SetProperty(ref _captured, value)) return;
            if (value != null)
            {
                // 默认以 UiPath 风格的描述式选择器输出，更符合用户预期；也可切回 CSS/XPath。
                SelectorType = "ui"; // 触发 UpdateSelectorText -> 生成描述式选择器，并保持单选按钮同步
                Attributes.Clear();
                if (value.Attributes != null)
                    foreach (var kv in value.Attributes.Take(200))
                        Attributes.Add(new AttributeItem { Key = kv.Key, Value = kv.Value });
                StatusText = $"✅ 已捕获 {value.Summary}（{value.PageTitle}）— 已自动写入当前步骤的选择器，可微调后重新应用。";
            }
        }
    }

    public string SelectorType
    {
        get => _selectorType;
        set { if (SetProperty(ref _selectorType, value)) UpdateSelectorText(); }
    }

    public string SelectorText
    {
        get => _selectorText;
        set => SetProperty(ref _selectorText, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string LibraryName
    {
        get => _libraryName;
        set => SetProperty(ref _libraryName, value);
    }

    private void SetSelectorType(string? t)
    {
        if (t is "css" or "xpath" or "ui") SelectorType = t;
    }

    private void UpdateSelectorText()
    {
        if (_captured == null) return;
        SelectorText = _selectorType switch
        {
            "css" => _captured.CssSelector,
            "xpath" => _captured.XPath,
            _ => UiPathSelector.BuildWebSelector(_captured)
        };
    }

    private void OnCaptured(CapturedWebElement el) => Captured = el;

    private void ApplyToNode()
    {
        if (_captured == null || string.IsNullOrWhiteSpace(_selectorText)) return;
        _host.ApplyCapturedSelector(_selectorText, _captured.Summary, _captured.Text, "ClickElement");
        StatusText = $"✅ 选择器已写入当前步骤：{_selectorText}";
    }

    private void SaveToLibrary()
    {
        if (_captured == null) return;
        var name = string.IsNullOrWhiteSpace(_libraryName) ? _captured.Summary : _libraryName;
        var info = new CapturedElementInfo
        {
            Name = name,
            Selector = _selectorText,
            ControlType = _captured.Tag,
            ElementName = _captured.Text,
            Summary = _captured.Summary
        };
        _host.CurrentProject?.Elements.Add(info);
        _host.MarkDirty();
        _ = _host.SaveProjectSilentlyAsync();
        LibraryName = "";
        StatusText = $"💾 已保存到元素库：{name}";
    }

    private void CopySelector()
    {
        if (string.IsNullOrEmpty(_selectorText)) return;
        try { Clipboard.SetText(_selectorText); StatusText = "📋 选择器已复制到剪贴板。"; }
        catch { /* 忽略 */ }
    }

    /// <summary>校验当前编辑框中的选择器：在目标页面查找匹配元素，反馈数量/是否唯一。</summary>
    private async System.Threading.Tasks.Task ValidateAsync()
    {
        if (string.IsNullOrWhiteSpace(_selectorText)) return;
        _isBusy = true;
        RaiseCommandsCanExecuteChanged();
        StatusText = "⏳ 正在校验元素（请确保目标网页为浏览器当前活动标签）...";
        try
        {
            var r = await _bridge.ValidateSelectorAsync(_selectorText);
            var pageNote = BuildPageNote(_selectorText, r);
            StatusText = (r.Ok ? r.Data ?? "✅ 校验完成" : $"❌ 校验失败：{r.Error}") + pageNote;
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 校验异常：{ex.Message}";
        }
        finally
        {
            _isBusy = false;
            RaiseCommandsCanExecuteChanged();
        }
    }

    /// <summary>高亮当前编辑框中的选择器：在目标页面用红框标出所有匹配元素。</summary>
    private async System.Threading.Tasks.Task HighlightAsync()
    {
        if (string.IsNullOrWhiteSpace(_selectorText)) return;
        _isBusy = true;
        RaiseCommandsCanExecuteChanged();
        StatusText = "⏳ 正在高亮元素（请切到目标网页标签查看红色边框）...";
        try
        {
            var r = await _bridge.HighlightSelectorAsync(_selectorText);
            var pageNote = BuildPageNote(_selectorText, r);
            StatusText = (r.Ok ? r.Data ?? "🔦 已高亮" : $"❌ 高亮失败：{r.Error}") + pageNote;
        }
        catch (System.Exception ex)
        {
            StatusText = $"❌ 高亮异常：{ex.Message}";
        }
        finally
        {
            _isBusy = false;
            RaiseCommandsCanExecuteChanged();
        }
    }

    private void RaiseCommandsCanExecuteChanged()
        => Application.Current?.Dispatcher.Invoke(CommandManager.InvalidateRequerySuggested);

    public ICommand RequestPickCommand { get; }
    public ICommand ApplyToNodeCommand { get; }
    public ICommand SaveToLibraryCommand { get; }
    public ICommand CopySelectorCommand { get; }
    public ICommand SetSelectorTypeCommand { get; }
    public ICommand ValidateCommand { get; }
    public ICommand HighlightCommand { get; }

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

/// <summary>用于属性面板展示的键值对（网页元素的 attributes）。</summary>
public class AttributeItem
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
