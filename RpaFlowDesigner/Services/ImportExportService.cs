using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace RpaFlowDesigner.Services;

/// <summary>流程导入导出服务</summary>
public class ImportExportService
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        TypeNameHandling = TypeNameHandling.Auto,
        Formatting = Formatting.Indented,
        ContractResolver = new CamelCasePropertyNamesContractResolver(),
        NullValueHandling = NullValueHandling.Ignore
    };

    public string ExportToJson(WorkflowProject project)
    {
        project.ModifiedAt = DateTime.Now;
        return JsonConvert.SerializeObject(project, JsonSettings);
    }

    public WorkflowProject? ImportFromJson(string json)
    {
        try
        {
            var project = JsonConvert.DeserializeObject<WorkflowProject>(json, JsonSettings);
            if (project != null)
            {
                // 版本兼容性处理
                project = HandleVersionCompatibility(project);
            }
            return project;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"无法导入流程文件: {ex.Message}", ex);
        }
    }

    public async Task SaveToFileAsync(WorkflowProject project, string filePath)
    {
        var json = ExportToJson(project);
        await File.WriteAllTextAsync(filePath, json);
    }

    public async Task<WorkflowProject?> LoadFromFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("流程文件不存在", filePath);
        var json = await File.ReadAllTextAsync(filePath);
        return ImportFromJson(json);
    }

    public string ExportToCsv(IEnumerable<WorkflowVariable> variables)
    {
        var lines = new List<string> { "名称,类型,作用域,默认值,描述" };
        foreach (var v in variables)
        {
            lines.Add($"\"{v.Name}\",{v.DataType},{v.Scope},\"{v.DefaultValue}\",\"{v.Description}\"");
        }
        return string.Join("\r\n", lines);
    }

    public List<WorkflowVariable> ImportVariablesFromCsv(string csv)
    {
        var variables = new List<WorkflowVariable>();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Trim().Split(',');
            if (parts.Length >= 4)
            {
                variables.Add(new WorkflowVariable
                {
                    Name = parts[0].Trim('"'),
                    DataType = Enum.TryParse<VariableDataType>(parts[1], out var dt) ? dt : VariableDataType.String,
                    Scope = Enum.TryParse<VariableScope>(parts[2], out var sc) ? sc : VariableScope.Global,
                    DefaultValue = parts[3].Trim('"'),
                    Description = parts.Length > 4 ? parts[4].Trim('"') : string.Empty
                });
            }
        }
        return variables;
    }

    private static WorkflowProject HandleVersionCompatibility(WorkflowProject project)
    {
        if (string.IsNullOrEmpty(project.Version))
            project.Version = "1.0.0";

        // 未来版本兼容逻辑可在此扩展
        return project;
    }
}
