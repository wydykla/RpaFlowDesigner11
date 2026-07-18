using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows.Input;
using Newtonsoft.Json;
using RpaFlowDesigner.Helpers;
using RpaFlowDesigner.Models;
using RpaFlowDesigner.Services;

namespace RpaFlowDesigner.ViewModels;

/// <summary>流程画布 ViewModel - 中央工作区</summary>
public class FlowCanvasViewModel : ObservableObject
{
    private readonly UndoRedoService _undoRedoService;
    private readonly CommandRegistryService _commandRegistry;

    private double _scale = 1.0;
    private double _offsetX;
    private double _offsetY;
    private bool _showGrid = true;
    private bool _snapToGrid = true;
    private const double GridSize = 20;
    private WorkflowNode? _selectedNode;
    private NodeConnection? _selectedConnection;
    private WorkflowProject? _currentProject;
    private WorkflowProject? _currentSubProcess;
    private string _breadcrumbPath = "主流程";

    public FlowCanvasViewModel(UndoRedoService undoRedoService, CommandRegistryService commandRegistry)
    {
        _undoRedoService = undoRedoService;
        _commandRegistry = commandRegistry;

        ZoomInCommand = new RelayCommand(ZoomIn);
        ZoomOutCommand = new RelayCommand(ZoomOut);
        ZoomToFitCommand = new RelayCommand(ZoomToFit);
        NavigateBackCommand = new RelayCommand(NavigateBack);
        DeleteCommand = new RelayCommand(Delete);
    }

    public ObservableCollection<WorkflowNode> Nodes { get; } = new();
    public ObservableCollection<NodeConnection> Connections { get; } = new();
    public ObservableCollection<WorkflowNode> SelectedNodes { get; } = new();

    /// <summary>暴露命令注册表，供画布顶部的「命令快速插入」搜索框匹配命令</summary>
    public CommandRegistryService CommandRegistry => _commandRegistry;

    public double Scale { get => _scale; set => SetProperty(ref _scale, Math.Clamp(value, 0.1, 3.0)); }
    public double OffsetX { get => _offsetX; set => SetProperty(ref _offsetX, value); }
    public double OffsetY { get => _offsetY; set => SetProperty(ref _offsetY, value); }
    public bool ShowGrid { get => _showGrid; set => SetProperty(ref _showGrid, value); }
    public bool SnapToGrid { get => _snapToGrid; set => SetProperty(ref _snapToGrid, value); }
    public string BreadcrumbPath { get => _breadcrumbPath; set => SetProperty(ref _breadcrumbPath, value); }
    public bool IsInSubProcess => _currentSubProcess != null;

    public WorkflowNode? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_selectedNode != null) _selectedNode.IsSelected = false;
            _selectedNode = value;
            if (_selectedNode != null) _selectedNode.IsSelected = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public NodeConnection? SelectedConnection
    {
        get => _selectedConnection;
        set
        {
            if (_selectedConnection != null) _selectedConnection.IsSelected = false;
            _selectedConnection = value;
            if (_selectedConnection != null) _selectedConnection.IsSelected = true;
            OnPropertyChanged();
        }
    }

    public bool HasSelection => SelectedNode != null || SelectedConnection != null;

    public void LoadProject(WorkflowProject project)
    {
        _currentProject = project;
        _currentSubProcess = null;
        Nodes.Clear();
        Connections.Clear();
        BreadcrumbPath = "主流程";

        foreach (var node in project.Nodes)
            Nodes.Add(node);
        foreach (var conn in project.Connections)
            Connections.Add(conn);
        RecomputeHierarchy();
    }

    public WorkflowNode AddNode(AutomationCommand command, double x, double y)
    {
        var node = CreateNode(command);
        node.X = x; node.Y = y;
        Nodes.Add(node);
        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = $"添加节点: {node.Name}",
            Undo = () => Nodes.Remove(node),
            Redo = () => Nodes.Add(node)
        });
        SelectedNode = node;
        return node;
    }

    /// <summary>根据命令创建节点对象（含默认参数与端口）</summary>
    private WorkflowNode CreateNode(AutomationCommand command)
    {
        var node = new WorkflowNode
        {
            Name = command.DisplayName,
            CommandName = command.Name,
            Description = command.Description,
            NodeType = command.NodeType,
            Category = command.Category.ToString(),
            Icon = command.Icon
        };

        foreach (var param in command.DefaultParameters)
        {
            node.Parameters.Add(new NodeParameter
            {
                Name = param.Name,
                DisplayName = param.DisplayName,
                Value = param.Value,
                ParameterType = param.ParameterType,
                IsRequired = param.IsRequired,
                Description = param.Description,
                Options = param.Options?.ToList(),
                Group = param.Group
            });
        }

        if (node.NodeType == NodeType.Condition)
        {
            node.ExtraPorts.Add(new Port { Id = "true", Name = "True", PortType = PortType.ConditionTrue });
            node.ExtraPorts.Add(new Port { Id = "false", Name = "False", PortType = PortType.ConditionFalse });
        }
        if (node.NodeType is NodeType.Loop or NodeType.TryCatch)
        {
            node.ExtraPorts.Add(new Port { Id = "body", Name = "Body", PortType = PortType.Loop });
        }

        if (node.NodeType == NodeType.Start) node.InputPorts.Clear();
        if (node.NodeType == NodeType.End) node.OutputPorts.Clear();
        return node;
    }

    // ===== 线性序列（影刀式一行一行）编辑 =====

    /// <summary>结构发生变化（增删/移动步骤），用于触发自动保存</summary>
    public event EventHandler? StructureChanged;
    private void OnStructureChanged() => StructureChanged?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// 块起始命令（与 RelinkChain 保持一致）：这些命令会开启一个带配对的块，
    /// 它们的块体（直到对应 End 命令）会被缩进一层，且块头可折叠。
    /// </summary>
    private static readonly HashSet<string> BlockStartCommands = new()
    {
        "IfCondition", "ForLoop", "WhileLoop", "TryCatch"
    };

    /// <summary>
    /// 块结束命令：与 BlockStartCommands 配对，自身回到与块头相同的缩进层级，
    /// 并作为折叠边界（折叠时块体隐藏，但块头与其本身仍可见）。
    /// </summary>
    private static readonly HashSet<string> BlockEndCommands = new()
    {
        "EndIf", "EndLoop", "EndTry", "End"
    };

    /// <summary>
    /// 重新计算每个节点的层级缩进、折叠可见性与可见序号。
    /// 任何增删/移动/折叠切换后都应调用，使画布「一层一层」且可收缩。
    /// </summary>
    public void RecomputeHierarchy()
    {
        var depthStack = new Stack<int>();      // 各层「块头」自己的 IndentLevel
        var collapseStack = new Stack<bool>();  // 对应块是否处于折叠状态
        int displayIndex = 0;

        foreach (var node in Nodes)
        {
            string cmd = node.CommandName;

            if (BlockEndCommands.Contains(cmd))
            {
                // 关闭当前最内层块：自身回到块头的缩进层级，并弹出该块的折叠态
                int blockStartLevel = depthStack.Count > 0 ? depthStack.Pop() : 0;
                if (collapseStack.Count > 0) collapseStack.Pop();
                node.IndentLevel = blockStartLevel;
                // 块结束标记只在「更外层」被折叠时才隐藏（自身所处块折叠时仍可见）
                node.IsHidden = collapseStack.Contains(true);
            }
            else
            {
                int level = depthStack.Count;
                node.IndentLevel = level;
                // 仅当存在「任意一层」被折叠时才隐藏块体；展开的块不应隐藏其步骤
                node.IsHidden = collapseStack.Contains(true);

                if (BlockStartCommands.Contains(cmd))
                {
                    depthStack.Push(level);
                    collapseStack.Push(node.IsCollapsed);
                }
            }

            node.CanCollapse = BlockStartCommands.Contains(cmd);
            node.IsBlockEnd = BlockEndCommands.Contains(cmd);
            node.DisplayIndex = node.IsHidden ? 0 : ++displayIndex;
        }
    }

    /// <summary>切换块的折叠/展开状态并刷新层级显示。</summary>
    public void ToggleCollapse(WorkflowNode node)
    {
        if (!BlockStartCommands.Contains(node.CommandName)) return;
        node.IsCollapsed = !node.IsCollapsed;
        RecomputeHierarchy();
    }

    /// <summary>从命令面板点击命令：在选中步骤之后插入，否则追加到末尾</summary>
    public void AddCommandToSequence(AutomationCommand command)
    {
        if (!string.IsNullOrEmpty(command.UserComponentId))
        {
            ExpandUserComponent(command.UserComponentId, null);
            return;
        }
        if (SelectedNode != null && Nodes.Contains(SelectedNode))
            InsertNode(command, Nodes.IndexOf(SelectedNode) + 1);
        else
            AppendNode(command);
    }

    /// <summary>
    /// 块起始命令 → 其配对「块结束」命令名。
    /// 当前仅 IfCondition 的 EndIf 已在命令注册表注册，故只有 If 会自动补结束标记；
    /// 待注册表补充 EndLoop / EndTry 后，把 For/While/TryCatch 也加进来即可让循环/异常块同样自动闭合。
    /// </summary>
    private static readonly Dictionary<string, string> BlockEndMarkerName = new()
    {
        ["IfCondition"] = "EndIf"
    };

    /// <summary>若 command 是块起始命令，返回自动补上的「块结束」节点；否则返回 null。</summary>
    private WorkflowNode? TryCreateEndMarker(AutomationCommand command)
    {
        if (!BlockEndMarkerName.TryGetValue(command.Name, out var endName))
            return null;
        var endCmd = _commandRegistry.GetCommandByName(endName);
        return endCmd == null ? null : CreateNode(endCmd);
    }

    /// <summary>追加一个步骤到序列末尾</summary>
    public WorkflowNode AppendNode(AutomationCommand command)
    {
        if (!string.IsNullOrEmpty(command.UserComponentId))
            return ExpandUserComponent(command.UserComponentId, null);

        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();
        var node = CreateNode(command);
        Nodes.Add(node);
        // 块起始命令（如 If 条件）自动补一个结束标记（EndIf），保证条件块能正确分支，
        // 用户无需手动理解块结构即可正常使用。
        var endNode = TryCreateEndMarker(command);
        if (endNode != null)
        {
            endNode.X = node.X;
            endNode.Y = node.Y + 80;
            Nodes.Add(endNode);
        }
        RelinkChain();
        SelectedNode = node;
        RecordStructure($"添加步骤: {node.Name}", beforeN, beforeC);
        return node;
    }

    /// <summary>在指定索引处插入一个步骤</summary>
    public WorkflowNode InsertNode(AutomationCommand command, int index)
    {
        if (!string.IsNullOrEmpty(command.UserComponentId))
            return ExpandUserComponent(command.UserComponentId, index);

        index = Math.Clamp(index, 0, Nodes.Count);
        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();
        var node = CreateNode(command);
        Nodes.Insert(index, node);
        // 块起始命令自动补结束标记，插到起始节点正后方，形成完整块。
        var endNode = TryCreateEndMarker(command);
        if (endNode != null)
        {
            endNode.X = node.X;
            endNode.Y = node.Y + 80;
            Nodes.Insert(index + 1, endNode);
        }
        RelinkChain();
        SelectedNode = node;
        RecordStructure($"插入步骤: {node.Name}", beforeN, beforeC);
        return node;
    }

    /// <summary>把用户组件展开为一组节点并插入到 index 处（null = 选中步骤后 / 末尾）。</summary>
    private WorkflowNode ExpandUserComponent(string componentId, int? index)
    {
        var component = _commandRegistry.GetUserComponentById(componentId);
        if (component == null || component.Nodes.Count == 0) return null!;

        int idx = index
            ?? (SelectedNode != null && Nodes.Contains(SelectedNode) ? Nodes.IndexOf(SelectedNode) + 1 : Nodes.Count);
        idx = Math.Clamp(idx, 0, Nodes.Count);

        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();

        // 深拷贝并重新生成节点 Id
        var clones = component.Nodes.Select(JsonClone).ToList();
        var idMap = new Dictionary<string, string>();
        foreach (var c in clones)
        {
            idMap[c.Id] = System.Guid.NewGuid().ToString();
            c.Id = idMap[c.Id];
        }

        // 拷贝组件内部连线（仅节点彼此之间的连线），重映射节点 Id；端口 Id 为常量无需重映射
        foreach (var conn in component.Connections)
        {
            if (idMap.TryGetValue(conn.SourceNodeId, out var s) && idMap.TryGetValue(conn.TargetNodeId, out var t))
            {
                var cc = JsonClone(conn);
                cc.Id = System.Guid.NewGuid().ToString();
                cc.SourceNodeId = s;
                cc.TargetNodeId = t;
                Connections.Add(cc);
            }
        }

        foreach (var node in clones)
            Nodes.Insert(idx++, node);

        RelinkChain();
        if (clones.Count > 0) SelectedNode = clones[0];
        RecordStructure($"插入组件: {component.Name}", beforeN, beforeC);
        return clones.Count > 0 ? clones[0] : null!;
    }

    private static T JsonClone<T>(T obj)
    {
        var json = JsonConvert.SerializeObject(obj);
        return JsonConvert.DeserializeObject<T>(json)!;
    }

    /// <summary>上移/下移步骤（delta = -1 上移，+1 下移）</summary>
    public void MoveNode(WorkflowNode node, int delta)
    {
        var idx = Nodes.IndexOf(node);
        var newIdx = idx + delta;
        if (idx < 0 || newIdx < 0 || newIdx >= Nodes.Count) return;
        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();
        Nodes.Move(idx, newIdx);
        RelinkChain();
        RecordStructure("移动步骤", beforeN, beforeC);
    }

    /// <summary>拖拽重排：把 dragged 节点移动到 target 节点之前(上方)或之后(下方)</summary>
    public void ReorderNode(WorkflowNode dragged, WorkflowNode target, bool placeBelow)
    {
        var from = Nodes.IndexOf(dragged);
        var to = Nodes.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;

        // 期望的最终落点索引（在原始集合中的语义位置）
        int insertFinal = placeBelow ? to + 1 : to;
        // ObservableCollection.Move 的 newIndex 是「移除 from 之后」的索引，
        // 若 from 在 target 之前，移除会使 target 及其后的元素整体前移一位，需减 1 修正
        if (from < to) insertFinal--;

        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();
        Nodes.Move(from, insertFinal);
        RelinkChain();
        SelectedNode = dragged;
        RecordStructure($"移动步骤: {dragged.Name}", beforeN, beforeC);
    }

    /// <summary>清除所有节点的拖拽放置标记（用于隐藏插入指示线）</summary>
    public void ClearDropMarkers()
    {
        foreach (var n in Nodes)
        {
            n.IsDropAbove = false;
            n.IsDropBelow = false;
        }
    }

    public void RemoveNode(WorkflowNode node)
    {
        if (!Nodes.Contains(node)) return;
        var beforeN = Nodes.ToList();
        var beforeC = Connections.ToList();
        var relatedConnections = Connections.Where(c => c.SourceNodeId == node.Id || c.TargetNodeId == node.Id).ToList();

        Nodes.Remove(node);
        foreach (var conn in relatedConnections)
            Connections.Remove(conn);
        RelinkChain();

        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = $"删除步骤: {node.Name}",
            Undo = () => RestoreState(beforeN, beforeC),
            Redo = () => { Nodes.Remove(node); foreach (var c in relatedConnections) Connections.Remove(c); RelinkChain(); }
        });

        if (SelectedNode == node) SelectedNode = null;
        OnStructureChanged();
    }

    /// <summary>公开：运行整条流程前调用，确保顺序连线完整（尤其是从文件加载、未做过增删步骤的流程）。</summary>
    public void RebuildSequentialLinks() => RelinkChain();

    /// <summary>
    /// 按当前 Nodes 顺序重建连线。对普通步骤保持 Sequential 直连（自上而下线性执行）；
    /// 对 If 条件块（IfCondition … [Else] … EndIf）则生成 ConditionTrue / ConditionFalse 分支连接，
    /// 使执行引擎能按条件只走一个分支，而不是把 then/else 都顺序执行。
    /// </summary>
    private void RelinkChain()
    {
        Connections.Clear();
        var nodes = Nodes;
        for (int i = 0; i < nodes.Count; i++)
        {
            var name = nodes[i].CommandName;

            if (name == "IfCondition")
            {
                // 扫描配对的 Else/ElseIf 与 EndIf（用深度计数处理嵌套）
                int elseIdx = -1, endIdx = -1, depth = 0;
                for (int k = i + 1; k < nodes.Count; k++)
                {
                    var cn = nodes[k].CommandName;
                    if (cn is "IfCondition" or "ForLoop" or "WhileLoop" or "TryCatch") depth++;
                    else if (cn == "EndIf") { if (depth == 0) { endIdx = k; break; } depth--; }
                    else if (depth == 0 && (cn is "Else" or "ElseIf")) { if (elseIdx < 0) elseIdx = k; }
                }

                if (endIdx < 0)
                {
                    // 没有 EndIf：退化为普通顺序连接，保持旧行为（不会分支）
                    if (i + 1 < nodes.Count)
                        AddRawConnection(nodes[i], nodes[i + 1], ConnectionType.Sequential, "out", "in");
                    continue;
                }

                // then 分支：If → 第一个 then 节点（ConditionTrue）
                int thenStart = i + 1;
                int thenEnd = elseIdx >= 0 ? elseIdx : endIdx; // 不含
                if (thenStart < thenEnd)
                    AddRawConnection(nodes[i], nodes[thenStart], ConnectionType.ConditionTrue, "true", "in");

                // else 分支：If → 第一个 else 节点（ConditionFalse）；没有 Else 则直接连到 EndIf 之后
                if (elseIdx >= 0)
                {
                    int elseBodyStart = elseIdx + 1;
                    if (elseBodyStart < endIdx)
                        AddRawConnection(nodes[i], nodes[elseBodyStart], ConnectionType.ConditionFalse, "false", "in");
                }
                else if (endIdx + 1 < nodes.Count)
                {
                    AddRawConnection(nodes[i], nodes[endIdx + 1], ConnectionType.ConditionFalse, "false", "in");
                }

                i = endIdx; // 跳过整个 If 块（EndIf 自身的出入边由条件连接接管，无需直连）
                continue;
            }

            // 块内边界节点（Else / ElseIf / EndIf）：不自动连出，也不允许前驱直连进入，
            // 它们的可达性由所在 If 的条件连接决定。
            if (name is "Else" or "ElseIf" or "EndIf")
                continue;

            // 普通 / 控制起始节点（For/While/TryCatch 仍保持直连旧行为）
            if (i + 1 < nodes.Count)
            {
                var nn = nodes[i + 1].CommandName;
                if (nn is "Else" or "ElseIf" or "EndIf") continue; // 不直连进入块内边界
                AddRawConnection(nodes[i], nodes[i + 1], ConnectionType.Sequential, "out", "in");
            }
        }
        RecomputeHierarchy();
        OnStructureChanged();
    }

    /// <summary>在不触发撤销记录的前提下直接创建一条连接（RelinkChain 整体重建时使用）。</summary>
    private void AddRawConnection(WorkflowNode s, WorkflowNode t, ConnectionType type, string sourcePort, string targetPort)
    {
        Connections.Add(new NodeConnection
        {
            Id = System.Guid.NewGuid().ToString(),
            SourceNodeId = s.Id,
            TargetNodeId = t.Id,
            SourcePortId = sourcePort,
            TargetPortId = targetPort,
            ConnectionType = type,
            Label = type switch
            {
                ConnectionType.ConditionTrue => "是",
                ConnectionType.ConditionFalse => "否",
                ConnectionType.Loop => "循环",
                ConnectionType.Error => "异常",
                _ => string.Empty
            }
        });
    }

    /// <summary>结构变更统一记录撤销（整段节点+连线快照）</summary>
    private void RecordStructure(string desc, List<WorkflowNode> beforeN, List<NodeConnection> beforeC)
    {
        var afterN = Nodes.ToList();
        var afterC = Connections.ToList();
        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = desc,
            Undo = () => RestoreState(beforeN, beforeC),
            Redo = () => RestoreState(afterN, afterC)
        });
        OnStructureChanged();
    }

    private void RestoreState(List<WorkflowNode> nodes, List<NodeConnection> conns)
    {
        Nodes.Clear();
        foreach (var n in nodes) Nodes.Add(n);
        Connections.Clear();
        foreach (var c in conns) Connections.Add(c);
        OnStructureChanged();
    }

    public NodeConnection AddConnection(string sourceNodeId, string targetNodeId,
        string sourcePortId, string targetPortId, ConnectionType type = ConnectionType.Sequential)
    {
        var conn = new NodeConnection
        {
            SourceNodeId = sourceNodeId,
            TargetNodeId = targetNodeId,
            SourcePortId = sourcePortId,
            TargetPortId = targetPortId,
            ConnectionType = type,
            Label = type switch
            {
                ConnectionType.ConditionTrue => "是",
                ConnectionType.ConditionFalse => "否",
                ConnectionType.Loop => "循环",
                _ => string.Empty
            }
        };

        // 自动布线
        AutoRouteConnection(conn);

        Connections.Add(conn);

        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = "添加连接",
            Undo = () => Connections.Remove(conn),
            Redo = () => Connections.Add(conn)
        });

        return conn;
    }

    public void RemoveConnection(NodeConnection connection)
    {
        Connections.Remove(connection);

        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = "删除连接",
            Undo = () => Connections.Add(connection),
            Redo = () => Connections.Remove(connection)
        });

        if (SelectedConnection == connection) SelectedConnection = null;
    }

    public void AutoRouteConnection(NodeConnection connection)
    {
        var sourceNode = Nodes.FirstOrDefault(n => n.Id == connection.SourceNodeId);
        var targetNode = Nodes.FirstOrDefault(n => n.Id == connection.TargetNodeId);
        if (sourceNode == null || targetNode == null) return;

        var dx = targetNode.CenterX - sourceNode.CenterX;
        var dy = targetNode.CenterY - sourceNode.CenterY;
        var midX = (sourceNode.CenterX + targetNode.CenterX) / 2;
        var midY = (sourceNode.CenterY + targetNode.CenterY) / 2;

        // 贝塞尔控制点 - 避开重叠节点
        connection.ControlPoint1 = new Point(midX - dy * 0.2, midY + dx * 0.2);
        connection.ControlPoint2 = new Point(midX + dy * 0.2, midY - dx * 0.2);
    }

    public void ZoomIn()
    {
        Scale = Math.Min(Scale + 0.1, 3.0);
    }

    public void ZoomOut()
    {
        Scale = Math.Max(Scale - 0.1, 0.1);
    }

    public void ZoomToFit()
    {
        if (Nodes.Count == 0) return;
        var minX = Nodes.Min(n => n.X);
        var minY = Nodes.Min(n => n.Y);
        var maxX = Nodes.Max(n => n.X + n.Width);
        var maxY = Nodes.Max(n => n.Y + n.Height);

        var canvasWidth = 1200;
        var canvasHeight = 800;
        var fitScale = Math.Min(canvasWidth / (maxX - minX + 100), canvasHeight / (maxY - minY + 100));
        Scale = Math.Clamp(fitScale * 0.9, 0.1, 3.0);
        OffsetX = -(minX - 50) * Scale;
        OffsetY = -(minY - 50) * Scale;
    }

    public void SelectNodesInRectangle(Rect rect)
    {
        SelectedNodes.Clear();
        foreach (var node in Nodes)
        {
            if (rect.Contains(new Point(node.X, node.Y)))
            {
                node.IsSelected = true;
                SelectedNodes.Add(node);
            }
        }
    }

    public void ClearSelection()
    {
        foreach (var node in Nodes) node.IsSelected = false;
        SelectedNodes.Clear();
        SelectedNode = null;
        SelectedConnection = null;
    }

    /// <summary>普通单选：清掉所有高亮与多选集，再把指定节点设为唯一选中（供属性面板/运行用）。</summary>
    public void ClearSelectionKeepSingle(WorkflowNode node)
    {
        foreach (var n in SelectedNodes)
            if (n != node) n.IsSelected = false;
        SelectedNodes.Clear();
        SelectedNodes.Add(node);
        node.IsSelected = true;
        SelectedNode = node;
    }

    /// <summary>多选模式 / Ctrl·Shift 点击：切换节点选中态并累加/移除，不触发 SelectedNode 的互斥高亮清除。</summary>
    public void ToggleMultiSelect(WorkflowNode node)
    {
        node.IsSelected = !node.IsSelected;
        if (node.IsSelected)
        {
            if (!SelectedNodes.Contains(node)) SelectedNodes.Add(node);
        }
        else
        {
            SelectedNodes.Remove(node);
        }
    }

    public void AlignSelectedNodes(Alignment alignment)
    {
        if (SelectedNodes.Count < 2) return;

        var snapshot = _undoRedoService.CreateSnapshot(SelectedNodes.ToList());

        switch (alignment)
        {
            case Alignment.Left:
                var left = SelectedNodes.Min(n => n.X);
                foreach (var n in SelectedNodes) n.X = left;
                break;
            case Alignment.Right:
                var right = SelectedNodes.Max(n => n.X + n.Width);
                foreach (var n in SelectedNodes) n.X = right - n.Width;
                break;
            case Alignment.Top:
                var top = SelectedNodes.Min(n => n.Y);
                foreach (var n in SelectedNodes) n.Y = top;
                break;
            case Alignment.Bottom:
                var bottom = SelectedNodes.Max(n => n.Y + n.Height);
                foreach (var n in SelectedNodes) n.Y = bottom - n.Height;
                break;
            case Alignment.CenterHorizontal:
                var avgY = SelectedNodes.Average(n => n.Y + n.Height / 2);
                foreach (var n in SelectedNodes) n.Y = avgY - n.Height / 2;
                break;
            case Alignment.CenterVertical:
                var avgX = SelectedNodes.Average(n => n.X + n.Width / 2);
                foreach (var n in SelectedNodes) n.X = avgX - n.Width / 2;
                break;
        }

        _undoRedoService.RecordAction(new UndoRedoAction
        {
            Description = "对齐节点",
            Undo = () => { /* restore snapshot */ },
            Redo = () => { /* reapply */ }
        });
    }

    // 子流程导航
    public void NavigateToSubProcess(WorkflowNode subProcessNode)
    {
        if (_currentProject == null || string.IsNullOrEmpty(subProcessNode.SubProcessId)) return;

        var subProcess = _currentProject.SubProcesses.FirstOrDefault(s => s.Id == subProcessNode.SubProcessId);
        if (subProcess == null) return;

        _currentSubProcess = subProcess;
        Nodes.Clear();
        Connections.Clear();
        foreach (var node in subProcess.Nodes) Nodes.Add(node);
        foreach (var conn in subProcess.Connections) Connections.Add(conn);
        RecomputeHierarchy();
        BreadcrumbPath += $" / {subProcess.Name}";
    }

    public void NavigateBack()
    {
        if (_currentProject == null || _currentSubProcess == null) return;
        _currentSubProcess = null;
        Nodes.Clear();
        Connections.Clear();
        foreach (var node in _currentProject.Nodes) Nodes.Add(node);
        foreach (var conn in _currentProject.Connections) Connections.Add(conn);
        RecomputeHierarchy();
        BreadcrumbPath = "主流程";
    }

    public void CopySelectedNodes()
    {
        // 复制逻辑 - 由视图层调用剪贴板
    }

    public void PasteNodes(double x, double y)
    {
        // 粘贴逻辑
    }

    public bool ValidateConnection(string sourceNodeId, string targetNodeId)
    {
        // 防止自连接
        if (sourceNodeId == targetNodeId) return false;
        // 防止重复连接
        if (Connections.Any(c => c.SourceNodeId == sourceNodeId && c.TargetNodeId == targetNodeId)) return false;
        return true;
    }

    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ZoomToFitCommand { get; }
    public ICommand NavigateBackCommand { get; }
    public ICommand DeleteCommand { get; }

    /// <summary>删除节点 / 连接。参数为具体对象时删除该对象，否则删除当前选中项。</summary>
    public void Delete(object? param)
    {
        if (param is WorkflowNode node) RemoveNode(node);
        else if (param is NodeConnection conn) RemoveConnection(conn);
        else if (SelectedConnection != null) RemoveConnection(SelectedConnection);
        else if (SelectedNode != null) RemoveNode(SelectedNode);
    }
}

public enum Alignment { Left, Right, Top, Bottom, CenterHorizontal, CenterVertical }
