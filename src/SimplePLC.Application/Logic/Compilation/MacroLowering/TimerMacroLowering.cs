namespace SimplePLC.Application.Logic.Compilation.MacroLowering;

using SimplePLC.Application.Logic.Graph;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;

/// <summary>
/// Hạ cấp (Macro Lowering) các khối Timer (TON, TOF, TP, CYCLE) thành tập luật logic cơ sở.
/// </summary>
public static class TimerMacroLowering
{
    /// <summary>
    /// Thực hiện mở rộng các Timer nodes thành các CandidateRule.
    /// </summary>
    public static void Lower(
        LogicGraph graph,
        ProductDefinition product,
        IReadOnlyDictionary<string, LogicNode> nodeMap,
        IReadOnlyList<LogicNode> timerNodes,
        List<CandidateRule> candidateRules,
        List<CompileDiagnostic> diagnostics)
    {
        foreach (var timerNode in timerNodes)
        {
            var tData = timerNode.TimerData ?? new TimerNodeData();
            ushort resolvedInTagIndex = tData.InTagIndex;
            ushort resolvedQTagIndex = tData.QTagIndex;
            TriggerNodeData? customTrigData = null;
            GuardModel interlockGuard = GuardModel.Empty;

            // Phân giải kết nối ngõ vào của Timer:
            // Hỗ trợ nhận từ Input (Boolean), Trigger (Comparator/Edge), hoặc Guard (Interlock)
            var inEdge = graph.GetIncomingEdges(timerNode.Id).FirstOrDefault();
            if (inEdge != null && nodeMap.TryGetValue(inEdge.SourceNodeId, out var srcNode))
            {
                if (srcNode.Kind == LogicNodeKind.Input && srcNode.InputData != null)
                {
                    resolvedInTagIndex = srcNode.InputData.TagIndex;
                }
                else if (srcNode.Kind == LogicNodeKind.Trigger && srcNode.TriggerData != null)
                {
                    customTrigData = srcNode.TriggerData;
                    var trigInEdge = graph.GetIncomingEdges(srcNode.Id).FirstOrDefault();
                    if (trigInEdge != null && nodeMap.TryGetValue(trigInEdge.SourceNodeId, out var inpNode) && inpNode.Kind == LogicNodeKind.Input && inpNode.InputData != null)
                    {
                        resolvedInTagIndex = inpNode.InputData.TagIndex;
                    }
                }
                else if (srcNode.Kind == LogicNodeKind.Guard && srcNode.GuardData != null)
                {
                    var gTag = product.FindTagByIndex(srcNode.GuardData.TagIndex);
                    if (gTag != null)
                    {
                        interlockGuard = new GuardModel(gTag, srcNode.GuardData.Negated);
                    }

                    // Upstream của Guard là Trigger
                    var guardInEdge = graph.GetIncomingEdges(srcNode.Id).FirstOrDefault();
                    if (guardInEdge != null && nodeMap.TryGetValue(guardInEdge.SourceNodeId, out var trigNode) && trigNode.Kind == LogicNodeKind.Trigger && trigNode.TriggerData != null)
                    {
                        customTrigData = trigNode.TriggerData;
                        var trigInEdge = graph.GetIncomingEdges(trigNode.Id).FirstOrDefault();
                        if (trigInEdge != null && nodeMap.TryGetValue(trigInEdge.SourceNodeId, out var inpNode) && inpNode.Kind == LogicNodeKind.Input && inpNode.InputData != null)
                        {
                            resolvedInTagIndex = inpNode.InputData.TagIndex;
                        }
                    }
                }
            }

            // Phân giải các kết nối ngõ ra: hỗ trợ Fan-out ra nhiều Action nodes
            var downstreamActions = new List<(LogicNode ActionNode, ActionNodeData ActionData, TagDefinition TargetTag)>();
            foreach (var outEdge in graph.GetOutgoingEdges(timerNode.Id))
            {
                if (nodeMap.TryGetValue(outEdge.TargetNodeId, out var tgtNode) &&
                    tgtNode.Kind == LogicNodeKind.Action &&
                    tgtNode.ActionData != null)
                {
                    var aTag = product.FindTagByIndex(tgtNode.ActionData.TargetTagIndex);
                    if (aTag != null)
                    {
                        downstreamActions.Add((tgtNode, tgtNode.ActionData, aTag));
                    }
                }
            }

            // Fallback: Nếu không nối dây Action nào mà Timer có chọn QTagIndex trong Inspector (Standalone mode)
            if (downstreamActions.Count == 0 && resolvedQTagIndex != 0)
            {
                var standaloneTag = product.FindTagByIndex(resolvedQTagIndex);
                if (standaloneTag != null)
                {
                    downstreamActions.Add((timerNode, new ActionNodeData { TargetTagIndex = standaloneTag.TagIndex, Type = ActionKind.SetTag, Parameter = 1 }, standaloneTag));
                }
            }

            var inTag = product.FindTagByIndex(resolvedInTagIndex);
            var timerLabel = CompilationHelpers.GetNodeLabel(timerNode, "Timer");
            if (inTag == null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrTagNotFound,
                    DiagnosticSeverity.Error,
                    $"Timer node '{timerLabel}' references unknown Input Tag {resolvedInTagIndex}.",
                    NodeId: timerNode.Id));
                continue;
            }

            if (downstreamActions.Count == 0)
            {
                diagnostics.Add(new CompileDiagnostic(
                    RuleCompiler.ErrTagNotFound,
                    DiagnosticSeverity.Error,
                    $"Timer node '{timerLabel}' references unknown Output Tag {tData.QTagIndex}.",
                    NodeId: timerNode.Id));
                continue;
            }

            // Master Q tag dùng cho trạng thái định thời & khóa liên động (ưu tiên Action tích cực != 0 đầu tiên, fallback về Action đầu tiên)
            var primaryAction = downstreamActions
                .FirstOrDefault(a => a.ActionData.Type != ActionKind.SetTag || a.ActionData.Parameter != 0);
            if (primaryAction.TargetTag == null)
            {
                primaryAction = downstreamActions[0];
            }
            var primaryQTag = primaryAction.TargetTag;
            string macroId = timerNode.Id;
            string labelPrefix = !string.IsNullOrWhiteSpace(timerNode.Label) ? timerNode.Label : timerNode.Id;

            // Sắp xếp thứ tự hạ cấp: các Action phụ chạy TRƯỚC primaryAction ở pha EXPIRE/OFF
            // để tránh việc primaryQTag bị ghi về 0 trước khi các Action phụ kịp đọc trạng thái kích.
            var orderedActions = downstreamActions
                .Where(a => a.TargetTag.TagIndex != primaryQTag.TagIndex)
                .Concat(downstreamActions.Where(a => a.TargetTag.TagIndex == primaryQTag.TagIndex))
                .ToList();

            if (tData.Type == TimerMacroType.Tp)
            {
                int expIdx = 0;
                var startRules = new List<CandidateRule>();
                var expireRules = new List<CandidateRule>();

                foreach (var (actionNode, actionData, qTag) in orderedActions)
                {
                    bool isZeroSet = actionData.Type == ActionKind.SetTag && actionData.Parameter == 0;
                    string actionSuffix = downstreamActions.Count > 1 ? $"_{qTag.Name}" : "";
                    string displayLabel = downstreamActions.Count > 1 ? $"{timerNode.Label ?? "Timer"} -> {qTag.Name}" : timerNode.Label ?? "Timer";

                    // Nếu Action đặt SetTag(0) trên TP (ví dụ reset cờ VFLAG0 = 0 sau khi hết xung):
                    // KHÔNG sinh rule TP_START (=1), chỉ sinh rule TP_EXPIRE (=0) khi hết PresetMs.
                    if (!isZeroSet)
                    {
                        var actOn = new ActionModel(qTag, actionData.Type, actionData.Parameter);
                        TriggerModel trig0;
                        if (customTrigData != null && customTrigData.CompareOp != CompareOperator.None)
                        {
                            bool cIsFloat = CompilationHelpers.IsFloatThreshold(customTrigData.ThresholdLo, customTrigData.ThresholdHi, inTag);
                            trig0 = new TriggerModel(inTag, customTrigData.Type)
                            {
                                CompareOp = customTrigData.CompareOp,
                                ThresholdLo = customTrigData.ThresholdLo,
                                ThresholdHi = customTrigData.ThresholdHi,
                                IsFloat = cIsFloat,
                                ForMs = 0
                            };
                        }
                        else
                        {
                            trig0 = new TriggerModel(inTag, TriggerKind.OnRise) { ForMs = 0 };
                        }
                        var guard0 = new GuardModel(primaryQTag, negated: true);
                        var origin0 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TP", expIdx++, displayLabel);
                        startRules.Add(new CandidateRule(timerNode, trig0, actOn, guard0, $"{labelPrefix}_TP_START{actionSuffix}", origin0));
                    }

                    var actOff = new ActionModel(qTag, ActionKind.SetTag, 0);
                    var trig1 = new TriggerModel(primaryQTag, TriggerKind.OnRise) { ForMs = tData.PresetMs };
                    var origin1 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TP", 0, displayLabel);
                    expireRules.Add(new CandidateRule(timerNode, trig1, actOff, GuardModel.Empty, $"{labelPrefix}_TP_EXPIRE{actionSuffix}", origin1));
                }

                // Gán ExpansionIndex tuần tự: toàn bộ TP_START trước, rồi các TP_EXPIRE phụ, cuối cùng là TP_EXPIRE của primaryQTag
                foreach (var r in startRules)
                {
                    candidateRules.Add(r);
                }
                foreach (var r in expireRules)
                {
                    var fixedOrigin = r.Origin! with { ExpansionIndex = expIdx++ };
                    candidateRules.Add(r with { Origin = fixedOrigin });
                }
                continue;
            }

            if (tData.Type == TimerMacroType.Tof)
            {
                int expIdx = 0;
                var onRules = new List<CandidateRule>();
                var offRules = new List<CandidateRule>();

                foreach (var (actionNode, actionData, qTag) in orderedActions)
                {
                    bool isZeroSet = actionData.Type == ActionKind.SetTag && actionData.Parameter == 0;
                    var actOn = new ActionModel(qTag, actionData.Type, actionData.Parameter);
                    var actOff = new ActionModel(qTag, ActionKind.SetTag, isZeroSet ? 1 : 0);

                    string actionSuffix = downstreamActions.Count > 1 ? $"_{qTag.Name}" : "";
                    string displayLabel = downstreamActions.Count > 1 ? $"{timerNode.Label ?? "Timer"} -> {qTag.Name}" : timerNode.Label ?? "Timer";

                    if (customTrigData != null && customTrigData.CompareOp != CompareOperator.None)
                    {
                        bool cIsFloat = CompilationHelpers.IsFloatThreshold(customTrigData.ThresholdLo, customTrigData.ThresholdHi, inTag);
                        var trig0 = new TriggerModel(inTag, customTrigData.Type)
                        {
                            CompareOp = customTrigData.CompareOp,
                            ThresholdLo = customTrigData.ThresholdLo,
                            ThresholdHi = customTrigData.ThresholdHi,
                            IsFloat = cIsFloat,
                            ForMs = 0
                        };
                        var origin0 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TOF", expIdx++, displayLabel);
                        onRules.Add(new CandidateRule(timerNode, trig0, actOn, interlockGuard, $"{labelPrefix}_TOF_ON{actionSuffix}", origin0));

                        var invertedOp = CompilationHelpers.InvertCompareOp(customTrigData.CompareOp);
                        var trig1 = new TriggerModel(inTag, TriggerKind.OnChange)
                        {
                            CompareOp = invertedOp,
                            ThresholdLo = customTrigData.ThresholdLo,
                            ThresholdHi = customTrigData.ThresholdHi,
                            IsFloat = cIsFloat,
                            ForMs = tData.PresetMs
                        };
                        var guard1 = new GuardModel(primaryQTag, negated: false);
                        var origin1 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TOF", 0, displayLabel);
                        offRules.Add(new CandidateRule(timerNode, trig1, actOff, guard1, $"{labelPrefix}_TOF_OFF{actionSuffix}", origin1));
                    }
                    else
                    {
                        var trig0 = new TriggerModel(inTag, TriggerKind.OnRise) { ForMs = 0 };
                        var origin0 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TOF", expIdx++, displayLabel);
                        onRules.Add(new CandidateRule(timerNode, trig0, actOn, interlockGuard, $"{labelPrefix}_TOF_ON{actionSuffix}", origin0));

                        var trig1 = new TriggerModel(inTag, TriggerKind.OnFall) { ForMs = tData.PresetMs };
                        var guard1 = new GuardModel(primaryQTag, negated: false);
                        var origin1 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TOF", 0, displayLabel);
                        offRules.Add(new CandidateRule(timerNode, trig1, actOff, guard1, $"{labelPrefix}_TOF_OFF{actionSuffix}", origin1));
                    }
                }

                foreach (var r in onRules)
                {
                    candidateRules.Add(r);
                }
                foreach (var r in offRules)
                {
                    var fixedOrigin = r.Origin! with { ExpansionIndex = expIdx++ };
                    candidateRules.Add(r with { Origin = fixedOrigin });
                }
                continue;
            }

            if (tData.Type == TimerMacroType.Cycle)
            {
                int expIdx = 0;
                uint onTime = tData.OnTimeMs > 0 ? tData.OnTimeMs : (tData.PresetMs > 0 ? tData.PresetMs : 1000);
                uint offTime = tData.OffTimeMs > 0 ? tData.OffTimeMs : 1000;
                bool startWithOn = tData.StartWithOn;

                var startRules = new List<CandidateRule>();
                var onExpireRules = new List<CandidateRule>();
                var offExpireRules = new List<CandidateRule>();
                var stopRules = new List<CandidateRule>();

                foreach (var (actionNode, actionData, qTag) in orderedActions)
                {
                    bool isZeroSet = actionData.Type == ActionKind.SetTag && actionData.Parameter == 0;
                    var actOn = new ActionModel(qTag, actionData.Type, actionData.Parameter);
                    var actOff = new ActionModel(qTag, ActionKind.SetTag, isZeroSet ? 1 : 0);

                    string actionSuffix = downstreamActions.Count > 1 ? $"_{qTag.Name}" : "";
                    string displayLabel = downstreamActions.Count > 1 ? $"{timerNode.Label ?? "Timer"} -> {qTag.Name}" : timerNode.Label ?? "Timer";

                    var trig0 = new TriggerModel(inTag, TriggerKind.OnRise) { ForMs = startWithOn ? 0 : offTime };
                    var guard0 = new GuardModel(primaryQTag, negated: true);
                    startRules.Add(new CandidateRule(timerNode, trig0, actOn, guard0, $"{labelPrefix}_CYCLE_START{actionSuffix}",
                        new GeneratedRuleOrigin(timerNode.Id, macroId, "CYCLE", 0, displayLabel)));

                    var trig1 = new TriggerModel(primaryQTag, TriggerKind.OnRise) { ForMs = onTime };
                    onExpireRules.Add(new CandidateRule(timerNode, trig1, actOff, GuardModel.Empty, $"{labelPrefix}_CYCLE_ON_EXPIRE{actionSuffix}",
                        new GeneratedRuleOrigin(timerNode.Id, macroId, "CYCLE", 0, displayLabel)));

                    var trig2 = new TriggerModel(primaryQTag, TriggerKind.OnFall) { ForMs = offTime };
                    var guard2 = new GuardModel(inTag, negated: false);
                    offExpireRules.Add(new CandidateRule(timerNode, trig2, actOn, guard2, $"{labelPrefix}_CYCLE_OFF_EXPIRE{actionSuffix}",
                        new GeneratedRuleOrigin(timerNode.Id, macroId, "CYCLE", 0, displayLabel)));

                    var trig3 = new TriggerModel(inTag, TriggerKind.OnFall) { ForMs = 0 };
                    stopRules.Add(new CandidateRule(timerNode, trig3, actOff, GuardModel.Empty, $"{labelPrefix}_CYCLE_STOP{actionSuffix}",
                        new GeneratedRuleOrigin(timerNode.Id, macroId, "CYCLE", 0, displayLabel)));
                }

                foreach (var r in startRules.Concat(onExpireRules).Concat(offExpireRules).Concat(stopRules))
                {
                    var fixedOrigin = r.Origin! with { ExpansionIndex = expIdx++ };
                    candidateRules.Add(r with { Origin = fixedOrigin });
                }
                continue;
            }

            // TimerMacroType.Ton (chỉ đọc inTag, không phụ thuộc primaryQTag nên giữ nguyên thứ tự downstreamActions)
            for (int actIdx = 0; actIdx < downstreamActions.Count; actIdx++)
            {
                var (actionNode, actionData, qTag) = downstreamActions[actIdx];
                bool isZeroSet = actionData.Type == ActionKind.SetTag && actionData.Parameter == 0;
                var actOn = new ActionModel(qTag, actionData.Type, actionData.Parameter);
                var actOff = new ActionModel(qTag, ActionKind.SetTag, isZeroSet ? 1 : 0);

                string actionSuffix = downstreamActions.Count > 1 ? $"_{qTag.Name}" : "";
                string displayLabel = downstreamActions.Count > 1 ? $"{timerNode.Label ?? "Timer"} -> {qTag.Name}" : timerNode.Label ?? "Timer";

                int expIndexBase = actIdx * 2;
                if (customTrigData != null && customTrigData.CompareOp != CompareOperator.None)
                {
                    bool cIsFloat = CompilationHelpers.IsFloatThreshold(customTrigData.ThresholdLo, customTrigData.ThresholdHi, inTag);
                    var trig0 = new TriggerModel(inTag, customTrigData.Type)
                    {
                        CompareOp = customTrigData.CompareOp,
                        ThresholdLo = customTrigData.ThresholdLo,
                        ThresholdHi = customTrigData.ThresholdHi,
                        IsFloat = cIsFloat,
                        ForMs = tData.PresetMs
                    };
                    var origin0 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TON", expIndexBase, displayLabel);
                    candidateRules.Add(new CandidateRule(timerNode, trig0, actOn, interlockGuard, $"{labelPrefix}_TON_ON{actionSuffix}", origin0));

                    var invertedOp = CompilationHelpers.InvertCompareOp(customTrigData.CompareOp);
                    var trig1 = new TriggerModel(inTag, TriggerKind.OnChange)
                    {
                        CompareOp = invertedOp,
                        ThresholdLo = customTrigData.ThresholdLo,
                        ThresholdHi = customTrigData.ThresholdHi,
                        IsFloat = cIsFloat,
                        ForMs = 0
                    };
                    var origin1 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TON", expIndexBase + 1, displayLabel);
                    candidateRules.Add(new CandidateRule(timerNode, trig1, actOff, GuardModel.Empty, $"{labelPrefix}_TON_OFF{actionSuffix}", origin1));
                }
                else
                {
                    var trigKind0 = customTrigData?.Type ?? TriggerKind.OnRise;
                    var trig0 = new TriggerModel(inTag, trigKind0) { ForMs = tData.PresetMs };
                    var origin0 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TON", expIndexBase, displayLabel);
                    candidateRules.Add(new CandidateRule(timerNode, trig0, actOn, interlockGuard, $"{labelPrefix}_TON_ON{actionSuffix}", origin0));

                    var trig1 = new TriggerModel(inTag, TriggerKind.OnFall) { ForMs = 0 };
                    var origin1 = new GeneratedRuleOrigin(timerNode.Id, macroId, "TON", expIndexBase + 1, displayLabel);
                    candidateRules.Add(new CandidateRule(timerNode, trig1, actOff, GuardModel.Empty, $"{labelPrefix}_TON_OFF{actionSuffix}", origin1));
                }
            }
        }
    }
}
