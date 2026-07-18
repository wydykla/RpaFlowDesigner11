using System.Collections.ObjectModel;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>搜索关键字匹配结果：命中方式</summary>
public static class CommandMatcher
{
    /// <summary>
    /// 判断命令是否匹配关键字：匹配 显示名 / 英文名 / 描述 / 分类名 / 拼音（全拼或首字母）。
    /// 关键字为纯 ASCII 时额外做拼音匹配（区分大小写无关）。
    /// </summary>
    public static bool Matches(AutomationCommand cmd, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var k = keyword.Trim();
        if (string.IsNullOrEmpty(k)) return true;

        var lower = k.ToLowerInvariant();
        var isAscii = k.All(c => c <= 127);

        if (cmd.DisplayName.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        if (cmd.Name.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(cmd.Description) &&
            cmd.Description.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        if (cmd.Category.ToString().Contains(k, StringComparison.OrdinalIgnoreCase)) return true;

        // 拼音匹配：仅当查询为 ASCII（字母/数字）时启用，避免中文被无意义地比对
        if (isAscii && !string.IsNullOrEmpty(cmd.Pinyin))
        {
            // cmd.Pinyin 形如 "dakai|dk"
            var parts = cmd.Pinyin.Split('|');
            foreach (var p in parts)
            {
                if (!string.IsNullOrEmpty(p) && p.Contains(lower))
                    return true;
            }
        }
        return false;
    }
}

/// <summary>自动化命令注册中心 - 管理所有可用命令及分类</summary>
public class CommandRegistryService
{
    public ObservableCollection<CommandCategory> Categories { get; } = new();
    public ObservableCollection<AutomationCommand> RecentCommands { get; } = new();
    public ObservableCollection<AutomationCommand> FavoriteCommands { get; } = new();

    private readonly UserComponentService _userComponentService;
    private CommandCategory? _userCategory;

    private const int MaxRecentCommands = 20;

    public CommandRegistryService(UserComponentService userComponentService)
    {
        _userComponentService = userComponentService;
        _userComponentService.Changed += (_, _) => RebuildUserComponents();
        InitializeCommands();
        InitializeFavorites();
    }

    /// <summary>用户组件持久化服务，供命令面板直接删除/管理组件。</summary>
    public UserComponentService UserComponents => _userComponentService;

    private void InitializeCommands()
    {
        // 网页自动化
        var webCat = new CommandCategory
        {
            Name = "WebAutomation", DisplayName = "网页自动化", CategoryName = CommandCategoryName.WebAutomation, Order = 0
        };
        webCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("OpenPage", "打开页面", "打开指定的URL页面", CommandCategoryName.WebAutomation, "🌐"),
            CreateCommand("ClickElement", "点击元素", "点击页面上的指定元素", CommandCategoryName.WebAutomation, "👆"),
            CreateCommand("InputText", "输入文本", "在输入框中输入文本", CommandCategoryName.WebAutomation, "⌨️"),
            CreateCommand("ExtractData", "提取数据", "从页面提取数据", CommandCategoryName.WebAutomation, "📊"),
            CreateCommand("ScrollPage", "滚动页面", "向上或向下滚动页面", CommandCategoryName.WebAutomation, "📜"),
            CreateCommand("WaitElement", "等待元素", "等待元素出现或消失", CommandCategoryName.WebAutomation, "⏳"),
            CreateCommand("TakeScreenshot", "截图", "截取当前页面", CommandCategoryName.WebAutomation, "📸"),
            CreateCommand("ClosePage", "关闭页面", "关闭当前浏览器页面", CommandCategoryName.WebAutomation, "❌"),
        });
        Categories.Add(webCat);

        // 桌面自动化
        var desktopCat = new CommandCategory
        {
            Name = "DesktopAutomation", DisplayName = "桌面自动化", CategoryName = CommandCategoryName.DesktopAutomation, Order = 1
        };
        desktopCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("ClickWindow", "点击窗口", "点击指定窗口区域", CommandCategoryName.DesktopAutomation, "🖱️"),
            CreateCommand("SendKeys", "输入按键", "向窗口发送键盘按键", CommandCategoryName.DesktopAutomation, "🔑"),
            CreateCommand("GetWindowInfo", "获取窗口信息", "获取窗口标题、位置、大小", CommandCategoryName.DesktopAutomation, "ℹ️"),
            CreateCommand("ActivateWindow", "激活窗口", "将窗口置于前台", CommandCategoryName.DesktopAutomation, "🪟"),
            CreateCommand("CloseWindow", "关闭窗口", "关闭指定窗口", CommandCategoryName.DesktopAutomation, "✖️"),
        });
        Categories.Add(desktopCat);

        // Excel 操作
        var excelCat = new CommandCategory
        {
            Name = "ExcelOperations", DisplayName = "Excel 操作", CategoryName = CommandCategoryName.ExcelOperations, Order = 2
        };
        excelCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("OpenWorkbook", "打开工作簿", "打开现有Excel文件", CommandCategoryName.ExcelOperations, "📁"),
            CreateCommand("ReadCell", "读取单元格", "读取指定单元格的值", CommandCategoryName.ExcelOperations, "📖"),
            CreateCommand("WriteCell", "写入单元格", "向指定单元格写入数据", CommandCategoryName.ExcelOperations, "✏️"),
            CreateCommand("ReadRange", "读取范围", "读取指定单元格范围的数据", CommandCategoryName.ExcelOperations, "📋"),
            CreateCommand("WriteRange", "写入范围", "向指定单元格范围写入数据", CommandCategoryName.ExcelOperations, "📝"),
            CreateCommand("SaveWorkbook", "保存工作簿", "保存当前Excel工作簿", CommandCategoryName.ExcelOperations, "💾"),
            CreateCommand("CloseWorkbook", "关闭工作簿", "关闭Excel工作簿", CommandCategoryName.ExcelOperations, "🚪"),
        });
        Categories.Add(excelCat);

        // 数据库操作
        var dbCat = new CommandCategory
        {
            Name = "DatabaseOperations", DisplayName = "数据库操作", CategoryName = CommandCategoryName.DatabaseOperations, Order = 3
        };
        dbCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("ConnectDB", "连接数据库", "建立数据库连接", CommandCategoryName.DatabaseOperations, "🔗"),
            CreateCommand("ExecuteSQL", "执行 SQL", "执行SQL语句", CommandCategoryName.DatabaseOperations, "▶️"),
            CreateCommand("QueryData", "查询", "执行查询并获取结果", CommandCategoryName.DatabaseOperations, "🔍"),
            CreateCommand("InsertData", "插入", "向表中插入数据", CommandCategoryName.DatabaseOperations, "➕"),
            CreateCommand("UpdateData", "更新", "更新表中的数据", CommandCategoryName.DatabaseOperations, "🔄"),
            CreateCommand("DeleteData", "删除", "从表中删除数据", CommandCategoryName.DatabaseOperations, "➖"),
            CreateCommand("CloseConnection", "关闭连接", "关闭数据库连接", CommandCategoryName.DatabaseOperations, "🔌"),
        });
        Categories.Add(dbCat);

        // 逻辑控制
        var logicCat = new CommandCategory
        {
            Name = "LogicControl", DisplayName = "逻辑控制", CategoryName = CommandCategoryName.LogicControl, Order = 4
        };
        logicCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("End", "结束 (End)", "流程结束节点", CommandCategoryName.LogicControl, "🔴", NodeType.End),
            CreateCommand("IfCondition", "If 条件", "条件判断", CommandCategoryName.LogicControl, "🔀", NodeType.Condition),
            CreateCommand("Else", "Else", "否则分支", CommandCategoryName.LogicControl, "🔀", NodeType.Condition),
            CreateCommand("ElseIf", "Else If", "否则如果分支", CommandCategoryName.LogicControl, "🔀", NodeType.Condition),
            CreateCommand("EndIf", "If 结束", "条件块结束标记（与 If 配对）", CommandCategoryName.LogicControl, "🔚", NodeType.Action),
            CreateCommand("ForLoop", "For 循环", "指定次数的循环", CommandCategoryName.LogicControl, "🔄", NodeType.Loop),
            CreateCommand("WhileLoop", "While 循环", "条件满足时循环", CommandCategoryName.LogicControl, "🔄", NodeType.Loop),
            CreateCommand("Break", "Break", "跳出循环", CommandCategoryName.LogicControl, "⏹️"),
            CreateCommand("Continue", "Continue", "继续下一次循环", CommandCategoryName.LogicControl, "⏭️"),
            CreateCommand("TryCatch", "Try-Catch", "异常捕获处理", CommandCategoryName.LogicControl, "🛡️", NodeType.TryCatch),
        });
        Categories.Add(logicCat);

        // 鼠标与键盘
        var mouseCat = new CommandCategory
        {
            Name = "MouseAndKeyboard", DisplayName = "鼠标与键盘", CategoryName = CommandCategoryName.MouseAndKeyboard, Order = 5
        };
        mouseCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("MoveMouse", "移动鼠标", "将鼠标移动到指定坐标", CommandCategoryName.MouseAndKeyboard, "🖱️"),
            CreateCommand("LeftClick", "单击", "鼠标左键单击", CommandCategoryName.MouseAndKeyboard, "🖱️"),
            CreateCommand("DoubleClick", "双击", "鼠标左键双击", CommandCategoryName.MouseAndKeyboard, "🖱️"),
            CreateCommand("RightClick", "右击", "鼠标右键单击", CommandCategoryName.MouseAndKeyboard, "🖱️"),
            CreateCommand("DragDrop", "拖动", "拖放操作", CommandCategoryName.MouseAndKeyboard, "✋"),
            CreateCommand("ScrollMouse", "滚动", "鼠标滚轮滚动", CommandCategoryName.MouseAndKeyboard, "📜"),
            CreateCommand("TypeText", "输入文本", "模拟键盘输入文本", CommandCategoryName.MouseAndKeyboard, "⌨️"),
            CreateCommand("Hotkey", "快捷键", "发送组合快捷键", CommandCategoryName.MouseAndKeyboard, "⚡"),
        });
        Categories.Add(mouseCat);

        // 文件与文件夹
        var fileCat = new CommandCategory
        {
            Name = "FileAndFolder", DisplayName = "文件与文件夹", CategoryName = CommandCategoryName.FileAndFolder, Order = 6
        };
        fileCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("CreateFolder", "创建文件夹", "创建新文件夹", CommandCategoryName.FileAndFolder, "📂"),
            CreateCommand("CopyFile", "复制文件", "复制文件到目标位置", CommandCategoryName.FileAndFolder, "📄"),
            CreateCommand("MoveFile", "移动文件", "移动文件到目标位置", CommandCategoryName.FileAndFolder, "📦"),
            CreateCommand("DeleteFile", "删除文件", "删除指定文件", CommandCategoryName.FileAndFolder, "🗑️"),
            CreateCommand("ReadFile", "读取文件", "读取文件内容", CommandCategoryName.FileAndFolder, "📖"),
            CreateCommand("WriteFile", "写入文件", "写入内容到文件", CommandCategoryName.FileAndFolder, "✏️"),
            CreateCommand("ListFiles", "列出文件", "列出目录下的所有文件", CommandCategoryName.FileAndFolder, "📋"),
        });
        Categories.Add(fileCat);

        // 邮件操作
        var emailCat = new CommandCategory
        {
            Name = "EmailOperations", DisplayName = "邮件操作", CategoryName = CommandCategoryName.EmailOperations, Order = 7
        };
        emailCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("SendEmail", "发送邮件", "发送电子邮件", CommandCategoryName.EmailOperations, "📧"),
            CreateCommand("ReadEmail", "读取邮件", "读取收件箱中的邮件", CommandCategoryName.EmailOperations, "📨"),
            CreateCommand("DownloadAttachment", "下载附件", "下载邮件附件", CommandCategoryName.EmailOperations, "📎"),
            CreateCommand("SearchEmail", "搜索邮件", "搜索符合条件的邮件", CommandCategoryName.EmailOperations, "🔍"),
        });
        Categories.Add(emailCat);

        // AI 与 NLP
        var aiCat = new CommandCategory
        {
            Name = "AiAndNlp", DisplayName = "AI 与 NLP", CategoryName = CommandCategoryName.AiAndNlp, Order = 8
        };
        aiCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("AiWorkflowNode", "AI 工作流节点", "调用AI处理工作流", CommandCategoryName.AiAndNlp, "🤖"),
            CreateCommand("OCR", "OCR 识别", "图片文字识别", CommandCategoryName.AiAndNlp, "👁️"),
            CreateCommand("TextExtraction", "文本提取", "从非结构化数据提取文本", CommandCategoryName.AiAndNlp, "📝"),
            CreateCommand("SentimentAnalysis", "情感分析", "分析文本情感倾向", CommandCategoryName.AiAndNlp, "😊"),
            CreateCommand("TextGeneration", "文本生成", "AI文本内容生成", CommandCategoryName.AiAndNlp, "✨"),
        });
        Categories.Add(aiCat);

        // 系统操作
        var sysCat = new CommandCategory
        {
            Name = "SystemOperations", DisplayName = "系统操作", CategoryName = CommandCategoryName.SystemOperations, Order = 9
        };
        sysCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("ExecuteCommand", "执行命令", "执行系统命令或批处理", CommandCategoryName.SystemOperations, "⚙️"),
            CreateCommand("RunProgram", "运行程序", "启动外部程序", CommandCategoryName.SystemOperations, "🚀"),
            CreateCommand("Wait", "等待", "等待指定时间", CommandCategoryName.SystemOperations, "⏳"),
            CreateCommand("Delay", "延迟", "延迟执行（毫秒）", CommandCategoryName.SystemOperations, "⏰"),
            CreateCommand("GetSystemInfo", "获取系统信息", "获取操作系统信息", CommandCategoryName.SystemOperations, "💻"),
            CreateCommand("WriteLog", "记录日志", "在运行日志中输出一条自定义日志", CommandCategoryName.SystemOperations, "📝"),
        });
        Categories.Add(sysCat);

        // 自定义 Python
        var pythonCat = new CommandCategory
        {
            Name = "CustomPython", DisplayName = "自定义 Python", CategoryName = CommandCategoryName.CustomPython, Order = 10
        };
        pythonCat.Commands = new ObservableCollection<AutomationCommand>(new[]
        {
            CreateCommand("ExecutePython", "执行 Python 脚本", "运行Python脚本代码", CommandCategoryName.CustomPython, "🐍"),
            CreateCommand("ImportLibrary", "导入库", "导入Python第三方库", CommandCategoryName.CustomPython, "📦"),
            CreateCommand("DefineFunction", "定义函数", "定义Python函数", CommandCategoryName.CustomPython, "🔧"),
        });
        Categories.Add(pythonCat);

        // 用户自定义组件（动态分类，内容来自 UserComponentService，随保存/删除实时刷新）
        _userCategory = new CommandCategory
        {
            Name = "UserComponents", DisplayName = "用户组件", CategoryName = CommandCategoryName.UserComponents, Order = 100
        };
        Categories.Add(_userCategory);
        RebuildUserComponents();
    }

    /// <summary>根据已保存的用户组件重建「用户组件」分类下的命令项。</summary>
    private void RebuildUserComponents()
    {
        if (_userCategory == null) return;
        _userCategory.Commands.Clear();
        foreach (var component in _userComponentService.Components)
        {
            _userCategory.Commands.Add(new AutomationCommand
            {
                Name = "UC__" + component.Id,
                DisplayName = component.Name,
                Description = component.Description,
                Category = CommandCategoryName.UserComponents,
                Icon = component.Icon,
                NodeType = NodeType.Action,
                UserComponentId = component.Id,
                Pinyin = PinyinUtil.GetPinyin(component.Name)
            });
        }
    }

    public UserComponent? GetUserComponentById(string id) => _userComponentService.GetById(id);

    private void InitializeFavorites()
    {
        // 默认收藏一些常用命令
        var common = GetAllCommands()
            .Where(c => c.Name is "ClickElement" or "InputText" or "IfCondition" or "ForLoop" or "SendEmail")
            .ToList();
        foreach (var cmd in common)
        {
            cmd.IsFavorite = true;
            FavoriteCommands.Add(cmd);
        }
    }

    private static AutomationCommand CreateCommand(string name, string displayName, string description,
        CommandCategoryName category, string icon, NodeType nodeType = NodeType.Action)
    {
        var cmd = new AutomationCommand
        {
            Name = name,
            DisplayName = displayName,
            Description = description,
            Category = category,
            Icon = icon,
            NodeType = nodeType
        };
        cmd.Pinyin = PinyinUtil.GetPinyin(displayName + " " + name);
        AddDefaultParameters(cmd);
        return cmd;
    }

    private static void AddDefaultParameters(AutomationCommand cmd)
    {
        switch (cmd.Name)
        {
            case "OpenPage":
                cmd.DefaultParameters.Add(MakeParam("Url", "目标 URL", "String", "https://", true));
                cmd.DefaultParameters.Add(MakeParam("Browser", "浏览器", "String", "默认",
                    description: "选择用于打开页面的浏览器（默认=系统默认浏览器）",
                    options: new List<string> { "默认", "Chrome", "Edge", "Firefox" },
                    group: ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("Timeout", "超时(秒)", "Number", "30", group: ParamGroup.Advanced));
                cmd.DefaultParameters.Add(MakeParam("WaitLoaded", "等待页面加载", "Boolean", "True", group: ParamGroup.Behavior));
                break;
            case "ClickElement":
                cmd.DefaultParameters.Add(MakeParam("Selector", "元素选择器", "String", "", true, "CSS 选择器或 XPath", group: ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("WaitBefore", "点击前等待(ms)", "Number", "500", group: ParamGroup.Behavior));
                cmd.DefaultParameters.Add(MakeParam("DoubleClick", "双击", "Boolean", "False", group: ParamGroup.Behavior));
                break;
            case "InputText":
                cmd.DefaultParameters.Add(MakeParam("Selector", "元素选择器", "String", "", true, group: ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("Text", "输入文本", "String", "", true, group: ParamGroup.Behavior));
                cmd.DefaultParameters.Add(MakeParam("ClearFirst", "先清空", "Boolean", "True", group: ParamGroup.Behavior));
                break;
            case "ExtractData":
                cmd.DefaultParameters.Add(MakeParam("Selector", "元素选择器", "String", "", true, group: ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("Attribute", "提取属性", "String", "innerText", false,
                    "innerText,outerHTML,src,href", new List<string> { "innerText", "outerHTML", "src", "href", "class" }, group: ParamGroup.Behavior));
                cmd.DefaultParameters.Add(MakeParam("VariableName", "存入变量", "String", "", group: ParamGroup.Data));
                break;
            case "TakeScreenshot":
                cmd.DefaultParameters.Add(MakeParam("SavePath", "保存路径", "String", "screenshot.png", group: ParamGroup.Data));
                cmd.DefaultParameters.Add(MakeParam("FullPage", "全页截图", "Boolean", "True", group: ParamGroup.Behavior));
                break;
            case "ClickWindow":
                cmd.DefaultParameters.Add(MakeParam("Selector", "组件选择器", "String", "", false, "由桌面拾取器生成，优先于窗口标题/坐标"));
                cmd.DefaultParameters.Add(MakeParam("WindowTitle", "窗口标题", "String", "", false));
                cmd.DefaultParameters.Add(MakeParam("X", "X 坐标", "Number", "0"));
                cmd.DefaultParameters.Add(MakeParam("Y", "Y 坐标", "Number", "0"));
                break;
            case "ReadCell":
                cmd.DefaultParameters.Add(MakeParam("WorkbookPath", "工作簿路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Sheet", "工作表", "String", "Sheet1"));
                cmd.DefaultParameters.Add(MakeParam("Cell", "单元格", "String", "A1", true));
                cmd.DefaultParameters.Add(MakeParam("VariableName", "存入变量", "String", ""));
                break;
            case "WriteCell":
                cmd.DefaultParameters.Add(MakeParam("WorkbookPath", "工作簿路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Sheet", "工作表", "String", "Sheet1"));
                cmd.DefaultParameters.Add(MakeParam("Cell", "单元格", "String", "A1", true));
                cmd.DefaultParameters.Add(MakeParam("Value", "写入值", "String", "", true));
                break;
            case "IfCondition":
                cmd.DefaultParameters.Add(MakeParam("Expression", "条件表达式", "String", "", true, "例如: {变量} == \"值\""));
                break;
            case "ForLoop":
                cmd.DefaultParameters.Add(MakeParam("Start", "起始值", "Number", "0"));
                cmd.DefaultParameters.Add(MakeParam("End", "结束值", "Number", "10", true));
                cmd.DefaultParameters.Add(MakeParam("Step", "步长", "Number", "1"));
                cmd.DefaultParameters.Add(MakeParam("LoopVariable", "循环变量", "String", "i"));
                break;
            case "WhileLoop":
                cmd.DefaultParameters.Add(MakeParam("Condition", "循环条件", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("MaxIterations", "最大迭代次数", "Number", "1000"));
                break;
            case "SendEmail":
                cmd.DefaultParameters.Add(MakeParam("To", "收件人", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Subject", "主题", "String", ""));
                cmd.DefaultParameters.Add(MakeParam("Body", "正文", "String", ""));
                cmd.DefaultParameters.Add(MakeParam("SmtpServer", "SMTP 服务器", "String", "smtp.qq.com"));
                cmd.DefaultParameters.Add(MakeParam("Port", "端口", "Number", "465"));
                cmd.DefaultParameters.Add(MakeParam("Username", "用户名", "String", ""));
                cmd.DefaultParameters.Add(MakeParam("Password", "密码", "String", ""));
                break;
            case "AiWorkflowNode":
                cmd.DefaultParameters.Add(MakeParam("Prompt", "提示词", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Model", "模型", "String", "gpt-4",
                    false, "", new List<string> { "gpt-4", "gpt-3.5-turbo", "claude-3", "wenxin" }));
                cmd.DefaultParameters.Add(MakeParam("Temperature", "温度", "Number", "0.7"));
                cmd.DefaultParameters.Add(MakeParam("MaxTokens", "最大 Token", "Number", "2048"));
                break;
            case "ExecutePython":
                cmd.DefaultParameters.Add(MakeParam("Script", "Python 脚本", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("ScriptPath", "脚本文件路径", "String", ""));
                cmd.DefaultParameters.Add(MakeParam("Arguments", "命令行参数", "String", ""));
                break;
            case "ExecuteCommand":
                cmd.DefaultParameters.Add(MakeParam("Command", "命令", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("WorkingDirectory", "工作目录", "String", ""));
                cmd.DefaultParameters.Add(MakeParam("WaitForExit", "等待完成", "Boolean", "True"));
                break;
            case "RunProgram":
                cmd.DefaultParameters.Add(MakeParam("FilePath", "程序路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Arguments", "参数", "String", ""));
                break;
            case "Wait":
            case "Delay":
                cmd.DefaultParameters.Add(MakeParam("Milliseconds", "等待时间(ms)", "Number", "1000", true));
                break;
            case "SendKeys":
                cmd.DefaultParameters.Add(MakeParam("Selector", "组件选择器", "String", "", false, "由桌面拾取器生成，优先于窗口标题"));
                cmd.DefaultParameters.Add(MakeParam("Keys", "按键序列", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("WindowTitle", "目标窗口", "String", ""));
                break;
            case "GetWindowInfo":
                cmd.DefaultParameters.Add(MakeParam("Selector", "组件选择器", "String", "", false, "由桌面拾取器生成，优先于窗口标题"));
                cmd.DefaultParameters.Add(MakeParam("WindowTitle", "窗口标题", "String", "", false));
                break;
            case "ActivateWindow":
                cmd.DefaultParameters.Add(MakeParam("Selector", "组件选择器", "String", "", false, "由桌面拾取器生成，优先于窗口标题"));
                cmd.DefaultParameters.Add(MakeParam("WindowTitle", "窗口标题", "String", "", false));
                break;
            case "CloseWindow":
                cmd.DefaultParameters.Add(MakeParam("Selector", "组件选择器", "String", "", false, "由桌面拾取器生成，优先于窗口标题"));
                cmd.DefaultParameters.Add(MakeParam("WindowTitle", "窗口标题", "String", "", false));
                break;
            case "MoveMouse":
                cmd.DefaultParameters.Add(MakeParam("X", "X 坐标", "Number", "0", true));
                cmd.DefaultParameters.Add(MakeParam("Y", "Y 坐标", "Number", "0", true));
                break;
            case "LeftClick":
            case "DoubleClick":
            case "RightClick":
                cmd.DefaultParameters.Add(MakeParam("X", "X 坐标", "Number", "-1"));
                cmd.DefaultParameters.Add(MakeParam("Y", "Y 坐标", "Number", "-1"));
                break;
            case "ExecuteSQL":
                cmd.DefaultParameters.Add(MakeParam("ConnectionString", "连接字符串", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("SQL", "SQL 语句", "String", "", true));
                break;
            case "ConnectDB":
                cmd.DefaultParameters.Add(MakeParam("ConnectionString", "连接字符串", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Timeout", "超时(秒)", "Number", "30"));
                break;
            case "SendNotification":
                cmd.DefaultParameters.Add(MakeParam("Channel", "通知渠道", "String", "Email",
                    false, "", new List<string> { "Email", "DingTalk", "WeChat" }));
                cmd.DefaultParameters.Add(MakeParam("WebhookUrl", "Webhook 地址", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Message", "消息内容", "String", "", true));
                break;
            case "OCR":
                cmd.DefaultParameters.Add(MakeParam("ImagePath", "图片路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Language", "语言", "String", "chi_sim",
                    false, "", new List<string> { "chi_sim", "eng", "jpn", "kor" }));
                break;
            case "TextGeneration":
                cmd.DefaultParameters.Add(MakeParam("Prompt", "提示词", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("MaxLength", "最大长度", "Number", "500"));
                break;
            case "CreateFolder":
                cmd.DefaultParameters.Add(MakeParam("FolderPath", "文件夹路径", "String", "", true));
                break;
            case "CopyFile":
                cmd.DefaultParameters.Add(MakeParam("SourcePath", "源路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("DestPath", "目标路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Overwrite", "覆盖", "Boolean", "True"));
                break;
            case "DeleteFile":
                cmd.DefaultParameters.Add(MakeParam("FilePath", "文件路径", "String", "", true));
                break;
            case "ReadFile":
                cmd.DefaultParameters.Add(MakeParam("FilePath", "文件路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Encoding", "编码", "String", "UTF-8",
                    false, "", new List<string> { "UTF-8", "GBK", "ASCII", "Unicode" }));
                break;
            case "WriteFile":
                cmd.DefaultParameters.Add(MakeParam("FilePath", "文件路径", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Content", "内容", "String", "", true));
                cmd.DefaultParameters.Add(MakeParam("Append", "追加模式", "Boolean", "False"));
                break;
            case "TryCatch":
                cmd.DefaultParameters.Add(MakeParam("ErrorMessage", "错误消息变量", "String", "errorMessage"));
                break;
            case "GetSystemInfo":
                cmd.DefaultParameters.Add(MakeParam("InfoType", "信息类型", "String", "OS",
                    false, "", new List<string> { "OS", "CPU", "Memory", "Disk", "Network" }));
                break;
            case "WriteLog":
                cmd.DefaultParameters.Add(MakeParam("Level", "日志级别", "String", "Info",
                    false, "输出日志的级别（Debug/Info/Warning/Error）",
                    new List<string> { "Debug", "Info", "Warning", "Error" }, ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("Message", "日志内容", "String", "", true,
                    "要输出的日志文本；开启「解析变量」时，{变量名} 会被替换为流程变量的当前值", group: ParamGroup.Basic));
                cmd.DefaultParameters.Add(MakeParam("IsVariable", "解析变量", "Boolean", "True", false,
                    "开启后，日志内容中的 {变量名} 会被替换为流程变量的当前值；关闭则原样输出文本（适合输出字面量 {变量}）", group: ParamGroup.Basic));
                break;
        }
    }

    private static NodeParameter MakeParam(string name, string displayName, string type, string defaultValue,
        bool isRequired = false, string description = "", List<string>? options = null,
        string? group = null)
    {
        return new NodeParameter
        {
            Name = name,
            DisplayName = displayName,
            ParameterType = type,
            Value = defaultValue,
            IsRequired = isRequired,
            Description = string.IsNullOrEmpty(description) ? displayName : description,
            Options = options,
            Group = string.IsNullOrEmpty(group) ? GuessGroup(name) : group!
        };
    }

    /// <summary>按参数名启发式推断分组（找不到显式 group 时使用）</summary>
    private static string GuessGroup(string name) => name switch
    {
        "Selector" or "WindowTitle" or "Url" or "FilePath" or "WorkbookPath" or "Sheet" or "ConnectionString"
            or "SmtpServer" or "SourcePath" or "DestPath" or "XPath" or "CSSSelector" => ParamGroup.Basic,
        "VariableName" or "SavePath" or "Output" or "Result" => ParamGroup.Data,
        "Timeout" or "PreDelay" or "PostDelay" or "Delay" or "LogLevel" or "Parallel" or "MaxRetries"
            or "RetryDelay" => ParamGroup.Advanced,
        _ => ParamGroup.Behavior
    };

    public IEnumerable<AutomationCommand> GetAllCommands()
    {
        return Categories.SelectMany(c => c.Commands);
    }

    public IEnumerable<AutomationCommand> SearchCommands(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
            return GetAllCommands();
        return GetAllCommands().Where(c => CommandMatcher.Matches(c, keyword));
    }

    public void RecordCommandUsage(AutomationCommand command)
    {
        command.LastUsed = DateTime.Now;
        RecentCommands.Remove(command);
        RecentCommands.Insert(0, command);
        if (RecentCommands.Count > MaxRecentCommands)
            RecentCommands.RemoveAt(RecentCommands.Count - 1);
    }

    public void ToggleFavorite(AutomationCommand command)
    {
        command.IsFavorite = !command.IsFavorite;
        if (command.IsFavorite)
        {
            if (!FavoriteCommands.Contains(command))
                FavoriteCommands.Add(command);
        }
        else
        {
            FavoriteCommands.Remove(command);
        }
    }

    public AutomationCommand? GetCommandByName(string name)
    {
        return GetAllCommands().FirstOrDefault(c => c.Name == name);
    }
}
