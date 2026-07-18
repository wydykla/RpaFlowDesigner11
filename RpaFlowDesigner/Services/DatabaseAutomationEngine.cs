using System.Data;
using System.Data.Common;
using RpaFlowDesigner.Models;

namespace RpaFlowDesigner.Services;

/// <summary>
/// 数据库操作命令执行引擎。基于 System.Data.Common + DbProviderFactories，
/// 根据连接字符串自动识别数据库类型并获取对应提供程序。
/// 注：需目标机器已安装并注册相应的 ADO.NET 提供程序
/// （如 Microsoft.Data.SqlClient / MySqlConnector / Npgsql / System.Data.SQLite / System.Data.OleDb / System.Data.Odbc）。
/// </summary>
public class DatabaseAutomationEngine
{
    private readonly Dictionary<string, IDbConnection> _connections = new(StringComparer.OrdinalIgnoreCase);
    private const string DefaultKey = "default";

    public CommandExecutionResult Execute(string commandName, IDictionary<string, string> parameters,
        IDictionary<string, object>? variables = null)
    {
        string S(string k) => parameters.TryGetValue(k, out var v) ? CommandHelpers.Resolve(v ?? "", variables) : "";
        try
        {
            return commandName.Trim() switch
            {
                "ConnectDB" => Connect(S("ConnectionString")),
                "CloseConnection" => Close(),
                "ExecuteSQL" => ExecuteSql(S("ConnectionString"), S("SQL")),
                "QueryData" => Query(S("ConnectionString"), S("SQL"), S("VariableName"), variables),
                "InsertData" => BuildAndRun(S("ConnectionString"), "INSERT", S("Table"), S("Columns"), S("Values"), S("Where")),
                "UpdateData" => BuildAndRun(S("ConnectionString"), "UPDATE", S("Table"), S("Set"), null, S("Where")),
                "DeleteData" => BuildAndRun(S("ConnectionString"), "DELETE", S("Table"), null, null, S("Where")),
                _ => CommandExecutionResult.Fail($"未实现的数据库命令: {commandName}")
            };
        }
        catch (Exception ex)
        {
            return CommandExecutionResult.Fail($"{commandName} 出错: {ex.Message}");
        }
    }

    private IDbConnection Acquire(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (_connections.TryGetValue(DefaultKey, out var conn)) return conn;
            throw new InvalidOperationException("未提供连接字符串，且尚未通过「连接数据库」建立连接");
        }
        var factory = GetFactory(connectionString);
        var conn2 = factory.CreateConnection()
            ?? throw new InvalidOperationException("无法创建数据库连接对象");
        conn2.ConnectionString = connectionString;
        conn2.Open();
        return conn2;
    }

    private static DbProviderFactory GetFactory(string connectionString)
    {
        var invariant = DetectProvider(connectionString);
        try
        {
            return DbProviderFactories.GetFactory(invariant);
        }
        catch
        {
            throw new InvalidOperationException(
                $"未找到数据库提供程序「{invariant}」。请安装相应的 NuGet 包（如 Microsoft.Data.SqlClient / MySqlConnector / Npgsql / System.Data.SQLite），" +
                $"并确保运行时可加载该程序集（可在连接字符串中通过 Provider= 显式指定）。");
        }
    }

    private static string DetectProvider(string conn)
    {
        var c = conn.ToLowerInvariant();
        if (c.Contains("provider="))
        {
            var m = System.Text.RegularExpressions.Regex.Match(c, @"provider\s*=\s*([^;]+)");
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        if (c.Contains("sqlite")) return "Microsoft.Data.Sqlite";
        if (c.Contains("mysql")) return "MySqlConnector";
        if (c.Contains("postgres") || c.Contains("port=5432")) return "Npgsql";
        if (c.Contains("odbc") || c.Contains("dsn=")) return "System.Data.Odbc";
        if (c.Contains("oledb")) return "System.Data.OleDb";
        return "Microsoft.Data.SqlClient";
    }

    private CommandExecutionResult Connect(string connStr)
    {
        if (string.IsNullOrWhiteSpace(connStr)) return CommandExecutionResult.Fail("连接字符串为空");
        var conn = Acquire(connStr);
        if (_connections.ContainsKey(DefaultKey)) _connections[DefaultKey].Dispose();
        _connections[DefaultKey] = conn;
        return CommandExecutionResult.Ok($"已连接数据库（{DetectProvider(connStr)}）");
    }

    private CommandExecutionResult Close()
    {
        if (_connections.TryGetValue(DefaultKey, out var conn))
        {
            try { conn.Close(); conn.Dispose(); } catch { }
            _connections.Remove(DefaultKey);
            return CommandExecutionResult.Ok("已关闭数据库连接");
        }
        return CommandExecutionResult.Ok("没有需要关闭的连接");
    }

    private CommandExecutionResult ExecuteSql(string connStr, string sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return CommandExecutionResult.Fail("SQL 语句为空");
        using var conn = Acquire(connStr);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var affected = cmd.ExecuteNonQuery();
        return CommandExecutionResult.Ok($"SQL 执行成功，影响 {affected} 行", affected.ToString());
    }

    private CommandExecutionResult Query(string connStr, string sql, string varName, IDictionary<string, object>? variables)
    {
        if (string.IsNullOrWhiteSpace(sql)) return CommandExecutionResult.Fail("SQL 语句为空");
        using var conn = Acquire(connStr);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object>>();
        var headers = new List<string>();
        for (int i = 0; i < reader.FieldCount; i++) headers.Add(reader.GetName(i));
        while (reader.Read())
        {
            var row = new Dictionary<string, object>();
            for (int i = 0; i < reader.FieldCount; i++)
                row[headers[i]] = reader.IsDBNull(i) ? null! : reader.GetValue(i);
            rows.Add(row);
        }
        var csv = string.Join("\t", headers) + "\n" +
                  string.Join("\n", rows.Select(r => string.Join("\t", headers.Select(h => r[h]?.ToString() ?? ""))));
        CommandHelpers.SetVar(variables, string.IsNullOrWhiteSpace(varName) ? null : varName, rows);
        return CommandExecutionResult.Ok($"查询成功，返回 {rows.Count} 行", csv);
    }

    private CommandExecutionResult BuildAndRun(string connStr, string op, string table, string? columns, string? values, string? where)
    {
        if (string.IsNullOrWhiteSpace(table)) return CommandExecutionResult.Fail("表名为空");
        string sql = op switch
        {
            "INSERT" => $"INSERT INTO {table} ({columns}) VALUES ({values})",
            "UPDATE" => $"UPDATE {table} SET {columns}" + (string.IsNullOrWhiteSpace(where) ? "" : $" WHERE {where}"),
            "DELETE" => $"DELETE FROM {table}" + (string.IsNullOrWhiteSpace(where) ? "" : $" WHERE {where}"),
            _ => throw new InvalidOperationException("未知操作")
        };
        return ExecuteSql(connStr, sql);
    }
}
