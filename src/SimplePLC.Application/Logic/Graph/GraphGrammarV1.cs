namespace SimplePLC.Application.Logic.Graph;

using SimplePLC.Application.Logic.Compilation;

/// <summary>
/// Bộ quy tắc ngữ pháp đồ thị FBD chuẩn IEC 61131-3 và kiểm tra tính toàn vẹn cấu trúc kết nối.
/// </summary>
public static class GraphGrammarV1
{
    public const string ErrSameNode = "SPLC-GRAPH-001";
    public const string ErrActionSource = "SPLC-GRAPH-002";
    public const string ErrInputTarget = "SPLC-GRAPH-003";
    public const string ErrInputToAction = "SPLC-GRAPH-004";
    public const string ErrInputToGuard = "SPLC-GRAPH-005";
    public const string ErrTriggerToTrigger = "SPLC-GRAPH-006";
    public const string ErrChainedGuards = "SPLC-GRAPH-007";
    public const string ErrGuardToTrigger = "SPLC-GRAPH-008";
    public const string ErrInvalidTransition = "SPLC-GRAPH-009";
    public const string ErrMultipleInputsOnPort = "SPLC-GRAPH-010";
    public const string ErrCycleDetected = "SPLC-GRAPH-011";

    public static bool CanConnect(LogicNodeKind sourceKind, LogicNodeKind targetKind) =>
        CanConnect(sourceKind, targetKind, out _, out _);

    public static bool CanConnect(LogicNodeKind sourceKind, LogicNodeKind targetKind, out string errorCode, out string errorReason)
    {
        if (sourceKind == LogicNodeKind.Action)
        {
            errorCode = ErrActionSource;
            errorReason = "Action node has no output connectors.";
            return false;
        }

        if (sourceKind == LogicNodeKind.MqttPublish)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MQTT-OUT";
            errorReason = "MQTT Publish output connectors (Done/Err) can only connect to Action, Trigger, Guard, Timer, Counter, Modbus Write, or Direct Write.";
            return false;
        }

        if (sourceKind is LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite or LogicNodeKind.MqttPublish)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-DTU-OUT";
            errorReason = "DTU Gateway output connectors (Done/Busy/Err) can only connect to Action, Trigger, Guard, Timer, Counter, Modbus Write, Direct Write, or MQTT Publish.";
            return false;
        }

        if (targetKind is LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Comparator or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.MqttSubscribe or LogicNodeKind.ModbusRead or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-DTU-IN";
            errorReason = "DTU Gateway node can only receive an upstream connection from Input, Trigger, Guard, Comparator, Timer, Counter, MQTT Subscribe, Modbus Read, Modbus Write, or Direct Write.";
            return false;
        }

        if (targetKind == LogicNodeKind.MqttPublish)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Scale or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Comparator or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.MqttSubscribe or LogicNodeKind.ModbusRead or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MQTT-IN";
            errorReason = "MQTT Publish node can only receive an upstream connection from Input, Scale, Trigger, Guard, Comparator, Timer, Counter, MQTT Subscribe, Modbus Read, Modbus Write, or Direct Write.";
            return false;
        }

        if (sourceKind == LogicNodeKind.MqttSubscribe)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.Scale or LogicNodeKind.MqttPublish or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MQTTSUB-OUT";
            errorReason = "MQTT Subscribe output connectors (Valid/Err/Data) can only connect to Action, Trigger, Guard, Timer, Counter, Scale, MQTT Publish, Modbus Write, Direct Write, or DTU Gateway.";
            return false;
        }

        if (targetKind == LogicNodeKind.MqttSubscribe)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Guard or LogicNodeKind.Trigger)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MQTTSUB-IN";
            errorReason = "MQTT Subscribe EN input can only receive upstream connection from Input, Trigger, or Guard.";
            return false;
        }

        if (sourceKind == LogicNodeKind.ModbusRead)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.Scale or LogicNodeKind.Comparator or LogicNodeKind.MqttPublish or LogicNodeKind.ModbusWrite or LogicNodeKind.DirectWrite or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MBM-OUT";
            errorReason = "Modbus Read output connectors (Valid/Err/Data) can only connect to Action, Trigger, Guard, Timer, Counter, Scale, Comparator, MQTT Publish, Modbus Write, Direct Write, or DTU Gateway.";
            return false;
        }

        if (targetKind == LogicNodeKind.ModbusRead)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Guard or LogicNodeKind.Trigger or LogicNodeKind.Timer or LogicNodeKind.Counter)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MBM-IN";
            errorReason = "Modbus Read EN input can only receive upstream connection from Input, Trigger, Guard, Timer, or Counter.";
            return false;
        }

        if (sourceKind == LogicNodeKind.ModbusWrite)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.MqttPublish or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MBW-OUT";
            errorReason = "Modbus Write output connectors (Done/Busy/Error/ErrCode) can only connect to Action, Trigger, Guard, Timer, Counter, MQTT Publish, or DTU Gateway.";
            return false;
        }

        if (targetKind == LogicNodeKind.ModbusWrite)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Guard or LogicNodeKind.Trigger or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.Scale or LogicNodeKind.Comparator or LogicNodeKind.MqttSubscribe or LogicNodeKind.ModbusRead or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MBW-IN";
            errorReason = "Modbus Write input connectors can only receive upstream connection from Input, Trigger, Guard, Timer, Counter, Scale, Comparator, MQTT Subscribe, Modbus Read, or DTU Gateway.";
            return false;
        }

        if (sourceKind == LogicNodeKind.DirectWrite)
        {
            if (targetKind is LogicNodeKind.Action or LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.MqttPublish or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-DIRW-OUT";
            errorReason = "Direct Write output connectors (Done/Busy/Error/ErrCode) can only connect to Action, Trigger, Guard, Timer, Counter, MQTT Publish, or DTU Gateway.";
            return false;
        }

        if (targetKind == LogicNodeKind.DirectWrite)
        {
            if (sourceKind is LogicNodeKind.Input or LogicNodeKind.Guard or LogicNodeKind.Trigger or LogicNodeKind.Timer or LogicNodeKind.Counter or LogicNodeKind.Scale or LogicNodeKind.Comparator or LogicNodeKind.MqttSubscribe or LogicNodeKind.ModbusRead or LogicNodeKind.DtuGateway or LogicNodeKind.HttpClient or LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-DIRW-IN";
            errorReason = "Direct Write input connectors can only receive upstream connection from Input, Trigger, Guard, Timer, Counter, Scale, Comparator, MQTT Subscribe, Modbus Read, or DTU Gateway.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Timer)
        {
            if (targetKind == LogicNodeKind.Action || targetKind == LogicNodeKind.MqttPublish || targetKind == LogicNodeKind.DtuGateway || targetKind == LogicNodeKind.HttpClient || targetKind == LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-TIMER-OUT";
            errorReason = "Timer output Q can only connect to an Action, MQTT Publish, or DTU Gateway node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Counter)
        {
            if (targetKind == LogicNodeKind.Action || targetKind == LogicNodeKind.MqttPublish || targetKind == LogicNodeKind.DtuGateway || targetKind == LogicNodeKind.HttpClient || targetKind == LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-COUNTER-OUT";
            errorReason = "Counter output Q can only connect to an Action, MQTT Publish, or DTU Gateway node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Scale)
        {
            if (targetKind == LogicNodeKind.Action || targetKind == LogicNodeKind.Trigger || targetKind == LogicNodeKind.Comparator || targetKind == LogicNodeKind.Math || targetKind == LogicNodeKind.MqttPublish || targetKind == LogicNodeKind.DtuGateway || targetKind == LogicNodeKind.HttpClient || targetKind == LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-SCALE-OUT";
            errorReason = "Scale output can connect to an Action, Trigger, Comparator, Math, MQTT Publish, or DTU Gateway node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Math)
        {
            if (targetKind == LogicNodeKind.Action || targetKind == LogicNodeKind.Trigger || targetKind == LogicNodeKind.Comparator || targetKind == LogicNodeKind.Scale || targetKind == LogicNodeKind.Math || targetKind == LogicNodeKind.MqttPublish || targetKind == LogicNodeKind.DtuGateway || targetKind == LogicNodeKind.HttpClient || targetKind == LogicNodeKind.TcpClient || targetKind == LogicNodeKind.ModbusWrite || targetKind == LogicNodeKind.DirectWrite)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MATH-OUT";
            errorReason = "Math output can connect to an Action, Trigger, Comparator, Scale, Math, MQTT Publish, or Peripheral node.";
            return false;
        }

        if (targetKind == LogicNodeKind.Math)
        {
            if (sourceKind == LogicNodeKind.Input || sourceKind == LogicNodeKind.Scale || sourceKind == LogicNodeKind.Math || sourceKind == LogicNodeKind.Timer || sourceKind == LogicNodeKind.Counter || sourceKind == LogicNodeKind.ModbusRead || sourceKind == LogicNodeKind.MqttSubscribe)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-MATH-IN";
            errorReason = "Math input can only receive an upstream numeric value from an Input, Scale, Math, Timer, Counter, or Fieldbus node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Comparator)
        {
            if (targetKind == LogicNodeKind.Trigger || targetKind == LogicNodeKind.Guard || targetKind == LogicNodeKind.Action || targetKind == LogicNodeKind.MqttPublish || targetKind == LogicNodeKind.DtuGateway || targetKind == LogicNodeKind.HttpClient || targetKind == LogicNodeKind.TcpClient)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-CMP-OUT";
            errorReason = "Comparator output (BOOL) can connect to a Trigger, Guard, Action, or MQTT Publish node.";
            return false;
        }

        if (targetKind == LogicNodeKind.Comparator)
        {
            if (sourceKind == LogicNodeKind.Input || sourceKind == LogicNodeKind.Scale || sourceKind == LogicNodeKind.Math)
            {
                errorCode = string.Empty;
                errorReason = string.Empty;
                return true;
            }

            errorCode = "SPLC-GRAPH-CMP-IN";
            errorReason = "Comparator node can only receive an upstream numeric value from an Input, Scale, or Math node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Scale)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (targetKind == LogicNodeKind.Scale)
        {
            errorCode = "SPLC-GRAPH-SCALE-IN";
            errorReason = "Scale node can only receive an upstream connection from an Input node.";
            return false;
        }

        if (targetKind == LogicNodeKind.Input)
        {
            errorCode = ErrInputTarget;
            errorReason = "Input node has no input connectors.";
            return false;
        }

        // Allowed transitions
        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Trigger)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Timer)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Trigger && targetKind == LogicNodeKind.Timer)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Guard && targetKind == LogicNodeKind.Timer)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (targetKind == LogicNodeKind.Timer)
        {
            errorCode = "SPLC-GRAPH-TIMER-IN";
            errorReason = "Timer macro node can only receive an upstream connection from an Input, Trigger, or Guard node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Counter)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Trigger && targetKind == LogicNodeKind.Counter)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Guard && targetKind == LogicNodeKind.Counter)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (targetKind == LogicNodeKind.Counter)
        {
            errorCode = "SPLC-GRAPH-COUNTER-IN";
            errorReason = "Counter macro node can only receive an upstream connection from an Input, Trigger, or Guard node.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Trigger && targetKind == LogicNodeKind.Action)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Trigger && targetKind == LogicNodeKind.Guard)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Guard && targetKind == LogicNodeKind.Action)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        // Allowed transitions: Input can feed directly into Action or Guard (compiler auto-synthesizes Trigger)
        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Action)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Input && targetKind == LogicNodeKind.Guard)
        {
            errorCode = string.Empty;
            errorReason = string.Empty;
            return true;
        }

        if (sourceKind == LogicNodeKind.Trigger && targetKind == LogicNodeKind.Trigger)
        {
            errorCode = ErrTriggerToTrigger;
            errorReason = "Trigger cannot connect directly to another Trigger.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Guard && targetKind == LogicNodeKind.Guard)
        {
            errorCode = ErrChainedGuards;
            errorReason = "Chained Guards are not supported in SimplePLC V1. Use a VFLAG intermediate tag to combine multiple conditions.";
            return false;
        }

        if (sourceKind == LogicNodeKind.Guard && targetKind == LogicNodeKind.Trigger)
        {
            errorCode = ErrGuardToTrigger;
            errorReason = "Guard cannot connect back into a Trigger.";
            return false;
        }

        errorCode = ErrInvalidTransition;
        errorReason = $"Connection from {sourceKind} to {targetKind} is not supported.";
        return false;
    }

    public static List<CompileDiagnostic> ValidateStructure(LogicGraph graph)
    {
        var diagnostics = new List<CompileDiagnostic>();
        var nodeMap = graph.Nodes.ToDictionary(n => n.Id);

        // 1. Check duplicate incoming edges to same target port
        var targetPortCounts = new Dictionary<(string NodeId, string Port), int>();
        foreach (var edge in graph.Edges)
        {
            var key = (edge.TargetNodeId, edge.TargetPort);
            targetPortCounts[key] = targetPortCounts.GetValueOrDefault(key) + 1;
            if (targetPortCounts[key] > 1)
            {
                diagnostics.Add(new CompileDiagnostic(
                    ErrMultipleInputsOnPort,
                    DiagnosticSeverity.Error,
                    $"Port '{edge.TargetPort}' on node '{edge.TargetNodeId}' can only receive 1 incoming connection.",
                    NodeId: edge.TargetNodeId,
                    EdgeId: edge.Id));
            }
        }

        // 2. Validate each edge matches grammar
        foreach (var edge in graph.Edges)
        {
            if (!nodeMap.TryGetValue(edge.SourceNodeId, out var src))
            {
                diagnostics.Add(new CompileDiagnostic(
                    "SPLC-GRAPH-SRC-NOTFOUND",
                    DiagnosticSeverity.Error,
                    $"Source node '{edge.SourceNodeId}' not found.",
                    EdgeId: edge.Id));
                continue;
            }

            if (!nodeMap.TryGetValue(edge.TargetNodeId, out var tgt))
            {
                diagnostics.Add(new CompileDiagnostic(
                    "SPLC-GRAPH-TGT-NOTFOUND",
                    DiagnosticSeverity.Error,
                    $"Target node '{edge.TargetNodeId}' not found.",
                    EdgeId: edge.Id));
                continue;
            }

            if (src.Id == tgt.Id)
            {
                diagnostics.Add(new CompileDiagnostic(
                    ErrSameNode,
                    DiagnosticSeverity.Error,
                    "A node cannot connect to itself.",
                    NodeId: src.Id,
                    EdgeId: edge.Id));
                continue;
            }

            if (!CanConnect(src.Kind, tgt.Kind, out var code, out var reason))
            {
                diagnostics.Add(new CompileDiagnostic(
                    code,
                    DiagnosticSeverity.Error,
                    reason,
                    NodeId: tgt.Id,
                    EdgeId: edge.Id));
            }
        }

        // 3. Cycle Detection using DFS
        var visited = new Dictionary<string, int>(); // 0: unvisited, 1: visiting (in stack), 2: visited
        foreach (var node in graph.Nodes)
        {
            if (!visited.ContainsKey(node.Id))
            {
                if (DetectCycleDfs(node.Id, graph, visited, out var cyclePath))
                {
                    diagnostics.Add(new CompileDiagnostic(
                        ErrCycleDetected,
                        DiagnosticSeverity.Error,
                        $"Graph contains a circular dependency: {string.Join(" -> ", cyclePath)}",
                        NodeId: cyclePath.FirstOrDefault()));
                    break;
                }
            }
        }

        return diagnostics;
    }

    private static bool DetectCycleDfs(
        string currentId,
        LogicGraph graph,
        Dictionary<string, int> visited,
        out List<string> cyclePath)
    {
        visited[currentId] = 1; // visiting
        cyclePath = new List<string> { currentId };

        foreach (var edge in graph.GetOutgoingEdges(currentId))
        {
            var nextId = edge.TargetNodeId;
            if (visited.TryGetValue(nextId, out int state))
            {
                if (state == 1) // Cycle found!
                {
                    cyclePath.Add(nextId);
                    return true;
                }
            }
            else
            {
                if (DetectCycleDfs(nextId, graph, visited, out var subPath))
                {
                    cyclePath.AddRange(subPath);
                    return true;
                }
            }
        }

        visited[currentId] = 2; // done
        return false;
    }
}
