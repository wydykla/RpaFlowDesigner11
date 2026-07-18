using System.Text.RegularExpressions;

namespace RpaFlowDesigner.Services;

/// <summary>命令执行通用工具：变量解析、参数读取、类型转换、变量写回</summary>
internal static class CommandHelpers
{
    private static readonly Regex VarRegex = new(@"\{(\w+)\}", RegexOptions.Compiled);

    /// <summary>将 {变量名} 占位符替换为流程变量的当前值</summary>
    public static string Resolve(string raw, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrEmpty(raw) || variables == null) return raw;
        return VarRegex.Replace(raw, m =>
        {
            var name = m.Groups[1].Value;
            return variables.TryGetValue(name, out var v) && v != null ? v.ToString()! : m.Value;
        });
    }

    /// <summary>读取参数并解析 {变量} 占位符</summary>
    public static string Param(this IDictionary<string, string> p, string key, IDictionary<string, object>? vars = null)
    {
        var raw = p.TryGetValue(key, out var v) ? v ?? "" : "";
        return Resolve(raw, vars);
    }

    public static int ToInt(string s, int def = 0)
        => int.TryParse(s, out var n) ? n : def;

    public static long ToLong(string s, long def = 0)
        => long.TryParse(s, out var n) ? n : def;

    public static double ToDouble(string s, double def = 0)
        => double.TryParse(s, out var n) ? n : def;

    public static bool ToBool(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim().ToLowerInvariant();
        return t is "true" or "1" or "yes" or "是" or "y";
    }

    /// <summary>将命令结果写入流程变量上下文</summary>
    public static void SetVar(IDictionary<string, object>? vars, string? name, object value)
    {
        if (vars == null || string.IsNullOrWhiteSpace(name)) return;
        vars[name!] = value;
    }
}
