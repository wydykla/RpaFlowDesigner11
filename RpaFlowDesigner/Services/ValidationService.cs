namespace RpaFlowDesigner.Services;

/// <summary>流程校验结果条目</summary>
public class ValidationResultItem
{
    public ValidationSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? NodeId { get; set; }
    public string? TargetElement { get; set; }
}

public enum ValidationSeverity { Info, Warning, Error }

/// <summary>流程校验服务</summary>
public class ValidationService
{
    public List<ValidationResultItem> Validate(WorkflowProject project)
    {
        var results = new List<ValidationResultItem>();

        if (project == null)
        {
            results.Add(new ValidationResultItem
            {
                Severity = ValidationSeverity.Error,
                Message = "项目为空，无法校验"
            });
            return results;
        }

        // 1. 检查孤立节点（没有任何连接）
        var connectedNodeIds = new HashSet<string>();
        foreach (var conn in project.Connections)
        {
            connectedNodeIds.Add(conn.SourceNodeId);
            connectedNodeIds.Add(conn.TargetNodeId);
        }
        foreach (var node in project.Nodes)
        {
            if (!connectedNodeIds.Contains(node.Id))
            {
                results.Add(new ValidationResultItem
                {
                    Severity = ValidationSeverity.Warning,
                    Message = $"节点 \"{node.Name}\" 为孤立节点，没有与其他节点连接",
                    NodeId = node.Id
                });
            }
        }

        // 3. 检查节点的必需参数
        foreach (var node in project.Nodes)
        {
            foreach (var param in node.Parameters.Where(p => p.IsRequired))
            {
                if (string.IsNullOrWhiteSpace(param.Value))
                {
                    results.Add(new ValidationResultItem
                    {
                        Severity = ValidationSeverity.Error,
                        Message = $"节点 \"{node.Name}\" 的必需参数 \"{param.DisplayName}\" 未设置",
                        NodeId = node.Id
                    });
                }
            }
        }

        // 4. 检查条件节点的连接完整性
        var conditionNodes = project.Nodes.Where(n => n.NodeType == NodeType.Condition).ToList();
        foreach (var node in conditionNodes)
        {
            var outgoingConnections = project.Connections.Where(c => c.SourceNodeId == node.Id).ToList();
            if (outgoingConnections.Count == 0)
            {
                results.Add(new ValidationResultItem
                {
                    Severity = ValidationSeverity.Warning,
                    Message = $"条件节点 \"{node.Name}\" 没有输出连接",
                    NodeId = node.Id
                });
            }
        }

        // 5. 检查变量使用一致性
        foreach (var node in project.Nodes)
        {
            foreach (var param in node.Parameters)
            {
                var variableRefs = ExtractVariableReferences(param.Value);
                foreach (var varRef in variableRefs)
                {
                    if (!project.Variables.Any(v => v.Name == varRef))
                    {
                        results.Add(new ValidationResultItem
                        {
                            Severity = ValidationSeverity.Error,
                            Message = $"节点 \"{node.Name}\" 引用了不存在的变量 \"{varRef}\"",
                            NodeId = node.Id
                        });
                    }
                }
            }
        }

        // 6. 检查循环连接
        var cycleNodes = DetectCycles(project);
        foreach (var nodeId in cycleNodes)
        {
            var node = project.Nodes.FirstOrDefault(n => n.Id == nodeId);
            if (node != null)
            {
                results.Add(new ValidationResultItem
                {
                    Severity = ValidationSeverity.Error,
                    Message = $"检测到循环依赖，涉及节点 \"{node.Name}\"",
                    NodeId = nodeId
                });
            }
        }

        // 7. 检查子流程引用
        foreach (var node in project.Nodes.Where(n => n.NodeType == NodeType.SubProcess))
        {
            if (string.IsNullOrEmpty(node.SubProcessId))
            {
                results.Add(new ValidationResultItem
                {
                    Severity = ValidationSeverity.Error,
                    Message = $"子流程节点 \"{node.Name}\" 未关联子流程定义",
                    NodeId = node.Id
                });
            }
            else if (project.SubProcesses.All(s => s.Id != node.SubProcessId))
            {
                results.Add(new ValidationResultItem
                {
                    Severity = ValidationSeverity.Error,
                    Message = $"子流程节点 \"{node.Name}\" 引用了不存在的子流程",
                    NodeId = node.Id
                });
            }
        }

        return results;
    }

    private static List<string> ExtractVariableReferences(string? value)
    {
        var refs = new List<string>();
        if (string.IsNullOrEmpty(value)) return refs;

        int start = 0;
        while ((start = value.IndexOf('{', start)) != -1)
        {
            int end = value.IndexOf('}', start);
            if (end != -1)
            {
                var varName = value.Substring(start + 1, end - start - 1);
                if (!string.IsNullOrWhiteSpace(varName))
                    refs.Add(varName);
                start = end + 1;
            }
            else break;
        }
        return refs;
    }

    private static List<string> DetectCycles(WorkflowProject project)
    {
        var visited = new HashSet<string>();
        var recursionStack = new HashSet<string>();
        var cycleNodes = new List<string>();

        void Dfs(string nodeId)
        {
            visited.Add(nodeId);
            recursionStack.Add(nodeId);

            foreach (var conn in project.Connections.Where(c => c.SourceNodeId == nodeId))
            {
                if (!visited.Contains(conn.TargetNodeId))
                    Dfs(conn.TargetNodeId);
                else if (recursionStack.Contains(conn.TargetNodeId))
                    cycleNodes.Add(conn.TargetNodeId);
            }

            recursionStack.Remove(nodeId);
        }

        foreach (var node in project.Nodes)
        {
            if (!visited.Contains(node.Id))
                Dfs(node.Id);
        }

        return cycleNodes.Distinct().ToList();
    }
}
