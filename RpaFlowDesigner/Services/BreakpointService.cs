using System.Collections.ObjectModel;

namespace RpaFlowDesigner.Services;

/// <summary>断点管理服务</summary>
public class BreakpointService
{
    private readonly Dictionary<string, Breakpoint> _breakpoints = new();

    public event EventHandler<Breakpoint>? BreakpointAdded;
    public event EventHandler<Breakpoint>? BreakpointRemoved;
    public event EventHandler<Breakpoint>? BreakpointChanged;

    public IReadOnlyCollection<Breakpoint> Breakpoints => _breakpoints.Values;

    public void ToggleBreakpoint(string nodeId, string nodeName)
    {
        if (_breakpoints.ContainsKey(nodeId))
        {
            RemoveBreakpoint(nodeId);
        }
        else
        {
            AddBreakpoint(nodeId, nodeName);
        }
    }

    public void AddBreakpoint(string nodeId, string nodeName)
    {
        if (_breakpoints.ContainsKey(nodeId)) return;

        var bp = new Breakpoint
        {
            NodeId = nodeId,
            NodeName = nodeName,
            IsEnabled = true
        };
        _breakpoints[nodeId] = bp;
        BreakpointAdded?.Invoke(this, bp);
    }

    public void RemoveBreakpoint(string nodeId)
    {
        if (_breakpoints.TryGetValue(nodeId, out var bp))
        {
            _breakpoints.Remove(nodeId);
            BreakpointRemoved?.Invoke(this, bp);
        }
    }

    public void UpdateBreakpoint(Breakpoint breakpoint)
    {
        if (_breakpoints.ContainsKey(breakpoint.NodeId))
        {
            _breakpoints[breakpoint.NodeId] = breakpoint;
            BreakpointChanged?.Invoke(this, breakpoint);
        }
    }

    public bool HasBreakpoint(string nodeId)
    {
        return _breakpoints.ContainsKey(nodeId) && _breakpoints[nodeId].IsEnabled;
    }

    public bool ShouldBreak(string nodeId, Dictionary<string, object>? context = null)
    {
        if (!_breakpoints.TryGetValue(nodeId, out var bp) || !bp.IsEnabled) return false;

        // 命中次数检查
        bp.HitCount++;
        if (bp.RequiredHitCount > 0 && bp.HitCount < bp.RequiredHitCount)
            return false;

        // 条件断点检查
        if (!string.IsNullOrEmpty(bp.Condition))
        {
            // 这里会在执行引擎中解析条件表达式
            return EvaluateCondition(bp.Condition, context);
        }

        return true;
    }

    private static bool EvaluateCondition(string condition, Dictionary<string, object>? context)
    {
        if (context == null) return true;
        // 简化的条件求值 - 实际项目中使用表达式引擎
        try
        {
            var parts = condition.Split(new[] { "==", "!=", ">", "<", ">=", "<=" }, StringSplitOptions.None);
            if (parts.Length == 2)
            {
                var varName = parts[0].Trim();
                var expectedValue = parts[1].Trim().Trim('\'');
                if (context.TryGetValue(varName, out var actualValue))
                {
                    var op = condition.Replace(varName, "").Replace(expectedValue, "").Trim();
                    return op switch
                    {
                        "==" => actualValue?.ToString() == expectedValue,
                        "!=" => actualValue?.ToString() != expectedValue,
                        _ => true
                    };
                }
            }
        }
        catch { }
        return true;
    }

    public void ClearAll()
    {
        var keys = _breakpoints.Keys.ToList();
        foreach (var key in keys)
        {
            RemoveBreakpoint(key);
        }
    }

    public List<Breakpoint> GetBreakpointsForNode(string nodeId)
    {
        return _breakpoints.Values.Where(b => b.NodeId == nodeId).ToList();
    }

    public void LoadFromProject(WorkflowProject project)
    {
        _breakpoints.Clear();
        foreach (var bp in project.Breakpoints)
        {
            _breakpoints[bp.NodeId] = bp;
        }
    }

    public void SaveToProject(WorkflowProject project)
    {
        project.Breakpoints = _breakpoints.Values.ToList();
    }
}
