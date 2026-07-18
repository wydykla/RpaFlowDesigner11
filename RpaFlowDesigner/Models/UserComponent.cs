using System.Collections.Generic;

namespace RpaFlowDesigner.Models;

/// <summary>用户自定义可复用组件：由一组流程步骤（节点 + 内部连线）组成，可保存并在命令面板中插入复用。</summary>
public class UserComponent
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Icon { get; set; } = "📦";
    public System.DateTime CreatedAt { get; set; } = System.DateTime.Now;

    /// <summary>组件内的节点快照（深拷贝自流程中的选中步骤）</summary>
    public List<WorkflowNode> Nodes { get; set; } = new();

    /// <summary>组件内部的连线快照（仅保存节点彼此之间的连线）</summary>
    public List<NodeConnection> Connections { get; set; } = new();
}
