namespace SimplePLC.Application.Logic.Compilation.MacroLowering;

using SimplePLC.Application.Logic.Graph;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Protocol.Dto;

/// <summary>
/// Hạ cấp (Macro Lowering) cho các khối truyền thông (MQTT Publish, MQTT Subscribe, HTTP Client, TCP Client):
/// 1) Hạ cấp chuỗi logic điều kiện (Trigger / Guard / Comparator) nối vào PUB.Trig thành cặp Rule Reset/Set trên VFLAG ảo.
/// 2) Hạ cấp các chân ngõ ra trạng thái (Done / Valid / Busy / Err) nối sang Action / Guard / Trigger thành các Rule chuẩn.
/// </summary>
public static class CommunicationMacroLowering
{
    /// <summary>
    /// Thực hiện hạ cấp toàn bộ logic đầu vào PUB.Trig và các ngõ ra trạng thái của các khối truyền thông.
    /// </summary>
    public static void Lower(
        LogicGraph graph,
        ProductDefinition product,
        IReadOnlyDictionary<string, LogicNode> nodeMap,
        IReadOnlyList<LogicNode> mqttPubNodes,
        IReadOnlyList<LogicNode> mqttSubNodes,
        IReadOnlyList<LogicNode> httpNodes,
        IReadOnlyList<LogicNode> tcpNodes,
        PeripheralExtractionResult peripheralResult,
        List<CandidateRule> candidateRules,
        List<CompileDiagnostic> diagnostics)
    {
        var usedTags = CollectUsedTags(graph, candidateRules, peripheralResult);

        LowerMqttPublishTriggers(graph, product, nodeMap, mqttPubNodes, peripheralResult.MqttConfigs, usedTags, candidateRules, diagnostics);

        foreach (var pubNode in mqttPubNodes)
        {
            var cfg = peripheralResult.MqttConfigs.FirstOrDefault(c => c.NodeId == pubNode.Id);
            if (cfg == null) continue;

            LowerStatusOutputPin(graph, product, nodeMap, pubNode, new[] { "Done" }, TriggerKind.OnRise,
                () => cfg.DoneTagIndex, v => cfg.DoneTagIndex = v, "MQTT_PUB", usedTags, candidateRules, diagnostics);
            LowerStatusOutputPin(graph, product, nodeMap, pubNode, new[] { "Err", "Error" }, TriggerKind.OnRise,
                () => cfg.ErrTagIndex, v => cfg.ErrTagIndex = v, "MQTT_PUB", usedTags, candidateRules, diagnostics);
        }

        foreach (var subNode in mqttSubNodes)
        {
            var cfg = peripheralResult.MqttSubConfigs.FirstOrDefault(c => c.NodeId == subNode.Id);
            if (cfg == null) continue;

            LowerStatusOutputPin(graph, product, nodeMap, subNode, new[] { "Valid" }, TriggerKind.OnRise,
                () => cfg.ValidTagIndex, v => cfg.ValidTagIndex = v, "MQTT_SUB", usedTags, candidateRules, diagnostics);
            LowerStatusOutputPin(graph, product, nodeMap, subNode, new[] { "Err", "Error" }, TriggerKind.OnRise,
                () => cfg.ErrorTagIndex, v => cfg.ErrorTagIndex = v, "MQTT_SUB", usedTags, candidateRules, diagnostics);
        }

        if (peripheralResult.DtuConfig != null)
        {
            var dtu = peripheralResult.DtuConfig;
            var firstHttp = httpNodes.FirstOrDefault();
            if (firstHttp != null)
            {
                LowerStatusOutputPin(graph, product, nodeMap, firstHttp, new[] { "Busy" }, TriggerKind.OnRise,
                    () => dtu.HttpBusyTagIndex, v => dtu.HttpBusyTagIndex = v, "HTTP", usedTags, candidateRules, diagnostics);
                LowerStatusOutputPin(graph, product, nodeMap, firstHttp, new[] { "Done" }, TriggerKind.OnRise,
                    () => dtu.HttpDoneTagIndex, v => dtu.HttpDoneTagIndex = v, "HTTP", usedTags, candidateRules, diagnostics);
                LowerStatusOutputPin(graph, product, nodeMap, firstHttp, new[] { "Err", "Error" }, TriggerKind.OnRise,
                    () => dtu.HttpErrorTagIndex, v => dtu.HttpErrorTagIndex = v, "HTTP", usedTags, candidateRules, diagnostics);
            }

            var firstTcp = tcpNodes.FirstOrDefault();
            if (firstTcp != null)
            {
                LowerStatusOutputPin(graph, product, nodeMap, firstTcp, new[] { "Done" }, TriggerKind.OnRise,
                    () => dtu.TcpDoneTagIndex, v => dtu.TcpDoneTagIndex = v, "TCP", usedTags, candidateRules, diagnostics);
                LowerStatusOutputPin(graph, product, nodeMap, firstTcp, new[] { "Err", "Error" }, TriggerKind.OnRise,
                    () => dtu.TcpErrorTagIndex, v => dtu.TcpErrorTagIndex = v, "TCP", usedTags, candidateRules, diagnostics);
            }
        }
    }

    private static void LowerMqttPublishTriggers(
        LogicGraph graph,
        ProductDefinition product,
        IReadOnlyDictionary<string, LogicNode> nodeMap,
        IReadOnlyList<LogicNode> mqttPubNodes,
        List<MqttTelemetryConfigDto> mqttConfigs,
        HashSet<ushort> usedTags,
        List<CandidateRule> candidateRules,
        List<CompileDiagnostic> diagnostics)
    {
        foreach (var mqttNode in mqttPubNodes)
        {
            var mData = mqttNode.MqttPublishData;
            if (mData == null || !string.Equals(mData.PublishMode, "Event", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cfg = mqttConfigs.FirstOrDefault(c => c.NodeId == mqttNode.Id);
            if (cfg == null || cfg.EnTagIndex.HasValue)
            {
                continue;
            }

            var trigEdge = graph.GetIncomingEdges(mqttNode.Id).FirstOrDefault(e =>
                string.Equals(e.TargetPort, "Trig", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.TargetPort, "EN", StringComparison.OrdinalIgnoreCase));

            if (trigEdge == null || !nodeMap.TryGetValue(trigEdge.SourceNodeId, out var directSource))
            {
                continue;
            }

            if (directSource.Kind is not (LogicNodeKind.Trigger or LogicNodeKind.Guard or LogicNodeKind.Comparator))
            {
                continue;
            }

            if (!ActionPathTracer.TryTraceConditionChain(
                    graph, product, nodeMap, mqttNode, directSource, diagnostics,
                    out var triggerModel, out var guardModel))
            {
                continue;
            }

            var scratchVflag = CompilationHelpers.AllocateScratchVflag(product, usedTags);
            if (scratchVflag == null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrCapacityExceeded,
                    DiagnosticSeverity.Error,
                    $"No free Virtual Flag (VFLAG) available to lower trigger chain for MQTT Publish '{CompilationHelpers.GetNodeLabel(mqttNode, "MQTT_PUB")}'.",
                    NodeId: mqttNode.Id));
                continue;
            }

            cfg.EnTagIndex = scratchVflag.TagIndex;
            mData.EnTagIndex = scratchVflag.TagIndex;

            string labelPrefix = CompilationHelpers.GetNodeLabel(mqttNode, "MQTT_PUB");
            string macroId = $"{mqttNode.Id}_EN";

            // Rule 0: Auto-reset VFLAG_en = 0 (ordered BEFORE Set rule so Set pulse survives to end of Rule Engine scan)
            var resetTrigger = new TriggerModel(scratchVflag, TriggerKind.OnRise);
            var resetAction = new ActionModel(scratchVflag, ActionKind.SetTag, 0);
            var resetOrigin = new GeneratedRuleOrigin(mqttNode.Id, macroId, "MQTT_PUB", 0, $"{labelPrefix} (EN Reset)");
            candidateRules.Add(new CandidateRule(mqttNode, resetTrigger, resetAction, GuardModel.Empty, $"{labelPrefix}_EN_RESET", resetOrigin));

            // Rule 1: Condition -> Set VFLAG_en = 1
            var setAction = new ActionModel(scratchVflag, ActionKind.SetTag, 1);
            var setOrigin = new GeneratedRuleOrigin(mqttNode.Id, macroId, "MQTT_PUB", 1, $"{labelPrefix} (EN Set)");
            candidateRules.Add(new CandidateRule(mqttNode, triggerModel!, setAction, guardModel!, $"{labelPrefix}_EN_SET", setOrigin));
        }
    }

    private static void LowerStatusOutputPin(
        LogicGraph graph,
        ProductDefinition product,
        IReadOnlyDictionary<string, LogicNode> nodeMap,
        LogicNode sourceNode,
        string[] portNames,
        TriggerKind defaultTriggerKind,
        Func<ushort?> getTagIndex,
        Action<ushort> setTagIndex,
        string macroType,
        HashSet<ushort> usedTags,
        List<CandidateRule> candidateRules,
        List<CompileDiagnostic> diagnostics)
    {
        var outEdges = graph.GetOutgoingEdges(sourceNode.Id)
            .Where(e => portNames.Any(p => string.Equals(e.SourcePort, p, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (outEdges.Count == 0)
        {
            return;
        }

        TagDefinition? statusTag = null;
        var existingIdx = getTagIndex();
        if (existingIdx.HasValue)
        {
            statusTag = product.FindTagByIndex(existingIdx.Value);
        }

        if (statusTag == null)
        {
            statusTag = CompilationHelpers.AllocateScratchVflag(product, usedTags);
            if (statusTag == null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrCapacityExceeded,
                    DiagnosticSeverity.Error,
                    $"No free Virtual Flag (VFLAG) available for '{portNames[0]}' output on '{CompilationHelpers.GetNodeLabel(sourceNode, macroType)}'.",
                    NodeId: sourceNode.Id));
                return;
            }

            setTagIndex(statusTag.TagIndex);
        }

        string labelPrefix = CompilationHelpers.GetNodeLabel(sourceNode, macroType);
        int expIdx = 0;

        foreach (var edge in outEdges)
        {
            if (!nodeMap.TryGetValue(edge.TargetNodeId, out var targetNode))
            {
                continue;
            }

            EmitDownstreamRulesFromStatusTag(
                graph, product, nodeMap, sourceNode, statusTag, defaultTriggerKind,
                targetNode, GuardModel.Empty, macroType, labelPrefix, portNames[0],
                ref expIdx, candidateRules, diagnostics);
        }
    }

    private static void EmitDownstreamRulesFromStatusTag(
        LogicGraph graph,
        ProductDefinition product,
        IReadOnlyDictionary<string, LogicNode> nodeMap,
        LogicNode commNode,
        TagDefinition statusTag,
        TriggerKind triggerKind,
        LogicNode targetNode,
        GuardModel inheritedGuard,
        string macroType,
        string labelPrefix,
        string portName,
        ref int expIdx,
        List<CandidateRule> candidateRules,
        List<CompileDiagnostic> diagnostics)
    {
        if (targetNode.Kind == LogicNodeKind.Action)
        {
            if (!TryCreateActionModel(product, targetNode, diagnostics, out var actionModel))
            {
                return;
            }

            var trigger = new TriggerModel(statusTag, triggerKind);
            var origin = new GeneratedRuleOrigin(commNode.Id, $"{commNode.Id}_{portName}", macroType, expIdx++, $"{labelPrefix} ({portName})");
            string ruleName = !string.IsNullOrWhiteSpace(targetNode.Label) ? targetNode.Label : $"{labelPrefix}_{portName.ToUpperInvariant()}";
            candidateRules.Add(new CandidateRule(targetNode, trigger, actionModel!, inheritedGuard, ruleName, origin));
            return;
        }

        if (targetNode.Kind == LogicNodeKind.Guard)
        {
            var gData = targetNode.GuardData ?? new GuardNodeData();
            var gTag = product.FindTagByIndex(gData.TagIndex);
            if (gTag == null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrTagNotFound,
                    DiagnosticSeverity.Error,
                    $"Guard Tag index {gData.TagIndex} not found in device profile.",
                    NodeId: targetNode.Id));
                return;
            }

            if (gTag.DataType != TagDataType.Boolean)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrGuardNotBoolean,
                    DiagnosticSeverity.Error,
                    $"Guard Tag '{gTag.Name}' must be Boolean, but found {gTag.DataType}.",
                    NodeId: targetNode.Id));
                return;
            }

            var guard = new GuardModel(gTag, gData.Negated);
            foreach (var nextEdge in graph.GetOutgoingEdges(targetNode.Id))
            {
                if (nodeMap.TryGetValue(nextEdge.TargetNodeId, out var nextTarget))
                {
                    EmitDownstreamRulesFromStatusTag(
                        graph, product, nodeMap, commNode, statusTag, triggerKind,
                        nextTarget, guard, macroType, labelPrefix, portName,
                        ref expIdx, candidateRules, diagnostics);
                }
            }
            return;
        }

        if (targetNode.Kind == LogicNodeKind.Trigger)
        {
            var tData = targetNode.TriggerData ?? new TriggerNodeData { Type = triggerKind };
            foreach (var nextEdge in graph.GetOutgoingEdges(targetNode.Id))
            {
                if (nodeMap.TryGetValue(nextEdge.TargetNodeId, out var nextTarget))
                {
                    EmitDownstreamRulesFromStatusTag(
                        graph, product, nodeMap, commNode, statusTag, tData.Type,
                        nextTarget, inheritedGuard, macroType, labelPrefix, portName,
                        ref expIdx, candidateRules, diagnostics);
                }
            }
        }
    }

    private static bool TryCreateActionModel(
        ProductDefinition product,
        LogicNode actionNode,
        List<CompileDiagnostic> diagnostics,
        out ActionModel? actionModel)
    {
        actionModel = null;
        var actionData = actionNode.ActionData ?? new ActionNodeData();
        var actionTag = product.FindTagByIndex(actionData.TargetTagIndex);
        if (actionTag == null)
        {
            diagnostics.Add(new CompileDiagnostic(
                RuleCompiler.ErrTagNotFound,
                DiagnosticSeverity.Error,
                $"Action Target Tag index {actionData.TargetTagIndex} not found in device profile.",
                NodeId: actionNode.Id));
            return false;
        }

        if (actionTag.IsReadOnly)
        {
            diagnostics.Add(new CompileDiagnostic(
                RuleCompiler.ErrActionReadOnlyTarget,
                DiagnosticSeverity.Error,
                $"Action node '{CompilationHelpers.GetNodeLabel(actionNode, "Action")}' cannot write to read-only tag '{actionTag.Name}'.",
                NodeId: actionNode.Id));
            return false;
        }

        actionModel = new ActionModel(actionTag, actionData.Type, actionData.Parameter);
        return true;
    }

    private static HashSet<ushort> CollectUsedTags(
        LogicGraph graph,
        List<CandidateRule> candidateRules,
        PeripheralExtractionResult peripheralResult)
    {
        var used = new HashSet<ushort>();

        foreach (var r in candidateRules)
        {
            if (r.Trigger.Tag.Kind != TagKind.None) used.Add(r.Trigger.Tag.TagIndex);
            if (r.Guard.HasGuard) used.Add(r.Guard.Tag!.TagIndex);
            used.Add(r.Action.TargetTag.TagIndex);
        }

        foreach (var node in graph.Nodes)
        {
            if (node.InputData != null) used.Add(node.InputData.TagIndex);
            if (node.GuardData != null) used.Add(node.GuardData.TagIndex);
            if (node.ActionData != null) used.Add(node.ActionData.TargetTagIndex);
            if (node.TimerData != null)
            {
                used.Add(node.TimerData.QTagIndex);
            }
            if (node.CounterData != null)
            {
                used.Add(node.CounterData.QTagIndex);
                used.Add(node.CounterData.CvTagIndex);
            }
        }

        foreach (var mq in peripheralResult.MqttConfigs)
        {
            if (mq.EnTagIndex.HasValue) used.Add(mq.EnTagIndex.Value);
            if (mq.DoneTagIndex.HasValue) used.Add(mq.DoneTagIndex.Value);
            if (mq.ErrTagIndex.HasValue) used.Add(mq.ErrTagIndex.Value);
        }

        foreach (var sub in peripheralResult.MqttSubConfigs)
        {
            if (sub.ValidTagIndex.HasValue) used.Add(sub.ValidTagIndex.Value);
            if (sub.ErrorTagIndex.HasValue) used.Add(sub.ErrorTagIndex.Value);
        }

        if (peripheralResult.DtuConfig != null)
        {
            var d = peripheralResult.DtuConfig;
            if (d.HttpBusyTagIndex.HasValue) used.Add(d.HttpBusyTagIndex.Value);
            if (d.HttpDoneTagIndex.HasValue) used.Add(d.HttpDoneTagIndex.Value);
            if (d.HttpErrorTagIndex.HasValue) used.Add(d.HttpErrorTagIndex.Value);
            if (d.TcpDoneTagIndex.HasValue) used.Add(d.TcpDoneTagIndex.Value);
            if (d.TcpErrorTagIndex.HasValue) used.Add(d.TcpErrorTagIndex.Value);
        }

        return used;
    }
}
