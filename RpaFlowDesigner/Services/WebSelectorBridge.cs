using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 网页元素选择器桥接服务（与设计器的浏览器扩展通信）。
/// 扩展通过本地 HTTP 把捕捉到的元素选择器回传；设计器通过 /poll 长轮询通知扩展开始拾取。
/// 同时支持「执行通道」：设计器通过 /exec 让扩展在页面内真实执行单击/输入等动作（影刀式「运行此指令」）。
/// </summary>
public class WebSelectorBridge
{
    public const int Port = 57999;
    public const string BaseUrl = "http://127.0.0.1:57999";

    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _cts;
    private readonly System.Timers.Timer _onlineTimer;
    private readonly ConcurrentQueue<HttpListenerContext> _pollWaiters = new();
    private readonly object _pollLock = new();
    private bool _pendingPick;
    private DateTime _lastContactUtc = DateTime.MinValue;

    // 执行通道（设计器→扩展执行网页动作）：扩展通过 /exec 长轮询拉取命令，设计器把待执行命令放入 _pendingExec；
    // 扩展在页面 content 中真正执行后，通过 /exec-result POST 回传结果，唤醒 _execTcs。
    private WebExecCommand? _pendingExec;
    private TaskCompletionSource<WebExecResult>? _execTcs;
    private readonly object _execLock = new();

    public bool IsRunning { get; private set; }
    public bool IsPickerOnline { get; private set; }

    /// <summary>最近一次捕获的网页元素（供空选择器自动回填，仅本次执行使用）</summary>
    public ICapturedElement? LastCapturedElement { get; set; }

    /// <summary>扩展捕获到元素时触发</summary>
    public event EventHandler<CapturedWebElement>? ElementCaptured;

    /// <summary>选择器扩展在线状态变化</summary>
    public event EventHandler<bool>? PickerStatusChanged;

    public WebSelectorBridge()
    {
        _onlineTimer = new System.Timers.Timer(15000) { AutoReset = true };
        _onlineTimer.Elapsed += (_, _) =>
        {
            var online = (DateTime.UtcNow - _lastContactUtc).TotalSeconds < 45;
            if (online != IsPickerOnline)
            {
                IsPickerOnline = online;
                PickerStatusChanged?.Invoke(this, online);
            }
        };
    }

    public bool Start()
    {
        if (IsRunning) return true;
        try
        {
            _listener.Prefixes.Add($"{BaseUrl}/");
            _listener.Start();
            IsRunning = true;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ListenLoop(_cts.Token));
            _onlineTimer.Start();
            return true;
        }
        catch (HttpListenerException ex)
        {
            // 常见原因：端口需 URL ACL 保留（管理员运行一次即可）
            IsRunning = false;
            LastError = $"桥接启动失败（{ex.Message}）。若提示访问被拒绝，请以管理员身份运行一次本程序以绑定端口。";
            return false;
        }
    }

    public string? LastError { get; private set; }

    public void Stop()
    {
        try { _cts?.Cancel(); _listener.Stop(); _listener.Close(); } catch { }
        IsRunning = false;
        _onlineTimer.Stop();
    }

    /// <summary>通知浏览器扩展开始拾取元素（扩展侧长轮询会收到 pick 指令）</summary>
    public void RequestPick()
    {
        List<HttpListenerContext> waiters;
        lock (_pollLock)
        {
            waiters = new();
            while (_pollWaiters.TryDequeue(out var c)) waiters.Add(c);
            _pendingPick = true;
        }
        foreach (var ctx in waiters)
        {
            try { RespondJson(ctx, new { action = "pick" }); }
            catch { /* 客户端已断开 */ }
        }
    }

    // ==================== 执行通道：设计器→扩展执行网页动作（点击/输入等） ====================

    /// <summary>
    /// 通过浏览器扩展（插件）在页面内真实执行一个网页动作（如单击/输入）。
    /// 阻塞等待扩展执行结果（最长 timeoutMs）。扩展需处于在线状态。
    /// </summary>
    public async Task<WebExecResult> ExecuteWebActionAsync(
        string commandName,
        IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null,
        int timeoutMs = 15000)
    {
        var (action, selector, selectorType, value) = MapCommand(commandName, parameters, variables);
        if (action == null)
            return new WebExecResult { Ok = true, Data = $"未实现的网页命令 {commandName}（已跳过）" };

        // 需要选择器的动作：若选择器为空，尝试用最近一次捕获的元素自动回填（仅本次执行使用）
        bool autoFilled = false;
        if (action is "click" or "input" or "extract" or "wait" && string.IsNullOrWhiteSpace(selector))
        {
            if (LastCapturedElement != null && !string.IsNullOrWhiteSpace(LastCapturedElement.BestSelector))
            {
                selector = LastCapturedElement.BestSelector;
                selectorType = (selector.StartsWith("//") || selector.StartsWith("/html") || selector.StartsWith("xpath="))
                    ? "xpath" : "css";
                autoFilled = true;
            }
        }

        if (action is "click" or "input" or "extract" or "wait" && string.IsNullOrWhiteSpace(selector))
            return new WebExecResult { Ok = false, Error = "选择器为空：请先用 🎯 拾取网页元素，把选择器写入该步骤" };

        var result = await DispatchExecAsync(action, selector, selectorType, value, timeoutMs);
        if (autoFilled && result.Ok)
            result = new WebExecResult { Ok = result.Ok, Error = result.Error, Data = (result.Data ?? "网页动作执行成功") + "（已自动使用最近捕获的选择器）" };
        return result;
    }

    /// <summary>
    /// 校验选择器：通过扩展在当前页面查找匹配元素，返回匹配数量/是否唯一等信息（供网页元素编辑器「校验元素」使用）。
    /// </summary>
    public Task<WebExecResult> ValidateSelectorAsync(string selector, int timeoutMs = 10000)
    {
        var (sel, type) = NormalizeSelector(selector);
        if (string.IsNullOrWhiteSpace(sel))
            return Task.FromResult(new WebExecResult { Ok = false, Error = "选择器为空：请先填写或拾取网页元素" });
        return DispatchExecAsync("validate", sel, type, "", timeoutMs);
    }

    /// <summary>
    /// 高亮选择器：通过扩展在当前页面用红框高亮所有匹配元素（供网页元素编辑器「高亮显示」使用）。
    /// </summary>
    public Task<WebExecResult> HighlightSelectorAsync(string selector, int timeoutMs = 10000)
    {
        var (sel, type) = NormalizeSelector(selector);
        if (string.IsNullOrWhiteSpace(sel))
            return Task.FromResult(new WebExecResult { Ok = false, Error = "选择器为空：请先填写或拾取网页元素" });
        return DispatchExecAsync("highlight", sel, type, "", timeoutMs);
    }

    /// <summary>把 UiPath 风格网页选择器还原为 CSS，并推断 css/xpath 类型。</summary>
    private static (string selector, string type) NormalizeSelector(string selector)
    {
        var sel = (selector ?? "").Trim();
        if (UiPathSelector.IsWebUiPathSelector(sel))
            sel = UiPathSelector.ToCss(sel);
        var type = (sel.StartsWith("//") || sel.StartsWith("/html") || sel.StartsWith("xpath="))
            ? "xpath" : "css";
        return (sel, type);
    }

    /// <summary>把命令放入待执行队列并等待扩展回传结果（统一的执行调度）。</summary>
    private async Task<WebExecResult> DispatchExecAsync(
        string action, string selector, string selectorType, string value, int timeoutMs)
    {
        TaskCompletionSource<WebExecResult> tcs;
        lock (_execLock)
        {
            _pendingExec = new WebExecCommand
            {
                Action = action,
                Selector = selector,
                SelectorType = selectorType,
                Value = value
            };
            tcs = _execTcs = new TaskCompletionSource<WebExecResult>();
        }

        try
        {
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            if (completed != tcs.Task)
                return new WebExecResult
                {
                    Ok = false,
                    Error = "执行超时：浏览器扩展未响应。请确认① 扩展已在 chrome://extensions 重新加载；② 目标网页所在标签页为当前活动标签；③ 该网页已刷新过(加载了 RPA 内容脚本)"
                };
            return await tcs.Task;
        }
        catch (Exception ex)
        {
            return new WebExecResult { Ok = false, Error = ex.Message };
        }
        finally
        {
            lock (_execLock) { _execTcs = null; }
        }
    }

    private static (string? action, string selector, string selectorType, string value) MapCommand(
        string name, IDictionary<string, string> p, IDictionary<string, object>? v)
    {
        string S(string k)
        {
            var raw = p.TryGetValue(k, out var x) ? x ?? "" : "";
            return Resolve(raw, v);
        }
        var selector = S("Selector");
        // 若为网页 UiPath 风格的描述式选择器（<webctrl），先还原为浏览器扩展可执行的 CSS。
        if (UiPathSelector.IsWebUiPathSelector(selector))
            selector = UiPathSelector.ToCss(selector);
        var selectorType = (selector.StartsWith("//") || selector.StartsWith("/html") || selector.StartsWith("xpath="))
            ? "xpath" : "css";
        return name.Trim() switch
        {
            "ClickElement" => ("click", selector, selectorType, ""),
            "InputText" => ("input", selector, selectorType, S("Text")),
            "ExtractData" => ("extract", selector, selectorType, ""),
            "WaitElement" => ("wait", selector, selectorType, ""),
            "ScrollPage" => ("scroll", "", "css", S("Direction")),
            "ClosePage" => ("close", "", "css", ""),
            "TakeScreenshot" => ("screenshot", "", "css", S("SavePath")),
            _ => (null, "", "css", "")
        };
    }

    private static string Resolve(string raw, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrEmpty(raw) || variables == null) return raw;
        return Regex.Replace(raw, @"\{(\w+)\}", m =>
        {
            var name = m.Groups[1].Value;
            return variables.TryGetValue(name, out var val) && val != null ? val.ToString()! : m.Value;
        });
    }

    // ==================== 监听循环 ====================

    private async Task ListenLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (Exception) when (token.IsCancellationRequested) { return; }
            catch { continue; }

            _ = Task.Run(() => HandleRequest(ctx));
        }
    }

    private void HandleRequest(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var method = ctx.Request.HttpMethod;

            if (method == "OPTIONS")
            {
                Respond(ctx, 204, "{}");
                return;
            }

            TouchContact();

            if (path == "/element" && method == "POST")
            {
                HandleElement(ctx);
            }
            else if (path == "/poll")
            {
                HandlePoll(ctx);
            }
            else if (path == "/status")
            {
                RespondJson(ctx, new { ok = true });
            }
            else if (path == "/exec")
            {
                HandleExecPoll(ctx);
            }
            else if (path == "/exec-result" && method == "POST")
            {
                HandleExecResult(ctx);
            }
            else
            {
                Respond(ctx, 404, "{\"error\":\"not found\"}");
            }
        }
        catch (Exception ex)
        {
            try { Respond(ctx, 500, $"{{\"error\":\"{ex.Message}\"}}"); } catch { }
        }
    }

    private void HandleElement(HttpListenerContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8);
        var body = reader.ReadToEnd();
        var element = ParseElement(body);
        RespondJson(ctx, new { ok = true });
        LastCapturedElement = element;
        ElementCaptured?.Invoke(this, element);
    }

    private void HandlePoll(HttpListenerContext ctx)
    {
        bool respondNow;
        lock (_pollLock)
        {
            respondNow = _pendingPick;
            if (!respondNow) _pollWaiters.Enqueue(ctx);
        }
        if (respondNow)
        {
            _pendingPick = false;
            RespondJson(ctx, new { action = "pick" });
            return;
        }
        // 超时强制重连：让扩展侧重新长轮询，避免连接僵死
        Task.Delay(55000).ContinueWith(_ =>
        {
            try { RespondJson(ctx, new { action = "noop" }); } catch { /* 已断开 */ }
        });
    }

    private void HandleExecPoll(HttpListenerContext ctx)
    {
        WebExecCommand? cmd;
        lock (_execLock)
        {
            cmd = _pendingExec;
            _pendingExec = null;
        }
        if (cmd != null)
            RespondJson(ctx, new { action = "run", command = cmd });
        else
            RespondJson(ctx, new { action = "noop" });
    }

    private void HandleExecResult(HttpListenerContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8);
        var body = reader.ReadToEnd();
        WebExecResult result;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            result = new WebExecResult
            {
                Ok = root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True,
                Error = root.TryGetProperty("error", out var err) ? err.GetString() : null,
                Data = root.TryGetProperty("data", out var dat) ? dat.GetString() : null,
                Url = root.TryGetProperty("url", out var url) ? url.GetString() : null,
                Title = root.TryGetProperty("title", out var title) ? title.GetString() : null
            };
        }
        catch
        {
            result = new WebExecResult { Ok = false, Error = "结果解析失败" };
        }
        TaskCompletionSource<WebExecResult>? tcs;
        lock (_execLock) { tcs = _execTcs; _execTcs = null; }
        tcs?.TrySetResult(result);
        RespondJson(ctx, new { ok = true });
    }

    private void TouchContact()
    {
        _lastContactUtc = DateTime.UtcNow;
        if (!IsPickerOnline)
        {
            IsPickerOnline = true;
            PickerStatusChanged?.Invoke(this, true);
        }
    }

    // ==================== 解析扩展发来的元素数据 ====================
    private CapturedWebElement ParseElement(string json)
    {
        var el = new CapturedWebElement();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            el.Tag = GetStr(root, "tag") ?? "";
            el.Id = GetStr(root, "id");
            el.ClassName = GetStr(root, "className") ?? "";
            el.XPath = GetStr(root, "xpath") ?? "";
            el.CssSelector = GetStr(root, "cssSelector") ?? "";
            el.Text = GetStr(root, "text") ?? "";
            el.InnerText = GetStr(root, "innerText") ?? "";
            el.PageUrl = GetStr(root, "pageUrl") ?? "";
            el.PageTitle = GetStr(root, "pageTitle") ?? "";
            if (root.TryGetProperty("rect", out var rect) && rect.ValueKind == JsonValueKind.Object)
                el.Rect = JsonSerializer.Deserialize<Dictionary<string, object>>(rect.GetRawText());
            if (root.TryGetProperty("attributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
                el.Attributes = JsonSerializer.Deserialize<Dictionary<string, string>>(attrs.GetRawText());
        }
        catch
        {
            // 解析失败时至少保留原始文本
            el.Text = json.Length > 200 ? json[..200] : json;
        }
        return el;
    }

    private static string? GetStr(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ==================== 响应工具 ====================
    private void RespondJson(HttpListenerContext ctx, object payload)
        => Respond(ctx, 200, JsonSerializer.Serialize(payload));

    private void Respond(HttpListenerContext ctx, int status, string body)
    {
        var buf = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = buf.Length;
        ctx.Response.AppendHeader("Access-Control-Allow-Origin", "*");
        ctx.Response.AppendHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
        ctx.Response.AppendHeader("Access-Control-Allow-Headers", "*");
        ctx.Response.OutputStream.Write(buf, 0, buf.Length);
        ctx.Response.OutputStream.Close();
    }
}

/// <summary>设计器下发给浏览器扩展执行的网页动作命令</summary>
public class WebExecCommand
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = "";      // click | input | extract | wait | scroll
    [JsonPropertyName("selector")]
    public string Selector { get; set; } = "";     // CSS 选择器或 XPath
    [JsonPropertyName("selectorType")]
    public string SelectorType { get; set; } = "css"; // css | xpath
    [JsonPropertyName("value")]
    public string Value { get; set; } = "";        // input 时的文本 / scroll 时的方向
}

/// <summary>浏览器扩展回传的执行结果</summary>
public class WebExecResult
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Data { get; init; }
    public string? Url { get; init; }
    public string? Title { get; init; }
}
