namespace RpaFlowDesigner.Models;

/// <summary>节点类型</summary>
public enum NodeType
{
    Action,        // 普通动作
    Condition,     // 条件判断
    Loop,          // 循环
    SubProcess,    // 子流程
    Start,         // 起始节点
    End,           // 结束节点
    TryCatch,      // 异常捕获
    Parallel       // 并行分支
}

/// <summary>连接类型</summary>
public enum ConnectionType
{
    Sequential,    // 顺序
    ConditionTrue,  // 条件为真
    ConditionFalse, // 条件为假
    Loop,          // 循环
    Error,         // 异常
    Default        // 默认
}

/// <summary>变量作用域</summary>
public enum VariableScope
{
    Global,
    Local,
    Loop
}

/// <summary>变量数据类型</summary>
public enum VariableDataType
{
    String,
    Number,
    Boolean,
    List,
    Dictionary,
    DataTable,
    Object
}

/// <summary>错误处理策略</summary>
public enum ErrorHandlingStrategy
{
    Retry,
    Continue,
    Terminate,
    Fallback
}

/// <summary>日志级别</summary>
public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}

/// <summary>命令分类名称</summary>
public enum CommandCategoryName
{
    WebAutomation,
    DesktopAutomation,
    ExcelOperations,
    DatabaseOperations,
    LogicControl,
    MouseAndKeyboard,
    FileAndFolder,
    EmailOperations,
    AiAndNlp,
    SystemOperations,
    CustomPython,
    UserComponents
}
