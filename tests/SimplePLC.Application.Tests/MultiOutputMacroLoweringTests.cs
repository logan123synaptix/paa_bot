namespace SimplePLC.Application.Tests;

using SimplePLC.Application.Logic.Compilation;
using SimplePLC.Application.Logic.Graph;
using SimplePLC.Application.Mapping;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Dto;
using Xunit;

/// <summary>
/// Bộ kiểm thử TDD cho các kịch bản hạ cấp Macro đa ngõ ra (Fan-out), tham số Action = 0,
/// và thứ tự thực thi Read-Before-Write trên <see cref="McuReferenceSimulator"/>.
/// </summary>
public sealed class MultiOutputMacroLoweringTests
{
    private readonly ProductDefinition _product = ProductDefinition.CreateRemoteIo8Di8Do4Ai(wireProfile: 2);
    private readonly RuleCompiler _compiler = new();

    private static void CommitRules(McuReferenceSimulator sim, params RuleRecordDto[] rules)
    {
        sim.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, (ushort)rules.Length).GetAwaiter().GetResult();
        ushort[] stagedBuf = new ushort[rules.Length * ModbusRegisterMap.RegistersPerRule];
        RegisterCodec.EncodeRuleRecords(rules, stagedBuf);

        sim.WriteMultipleRegistersAsync(1, ModbusRegisterMap.StagingRuleTableBaseAddress, stagedBuf).GetAwaiter().GetResult();

        ushort crc = Crc16Modbus.ComputeFromRegisters(stagedBuf);
        sim.WriteSingleRegisterAsync(1, ModbusRegisterMap.ExpectedCrc16Address, crc).GetAwaiter().GetResult();
        sim.WriteSingleRegisterAsync(1, ModbusRegisterMap.CommitCommandAddress, ModbusRegisterMap.CommitMagic).GetAwaiter().GetResult();
    }

    [Fact]
    public void TimerMacroLowering_TpWithPrimary1AndSecondary0_Generates3RulesInSafeOrder()
    {
        // Arrange: VFLAG0 -> Trigger(OnRise) -> TP(1000ms) -> [DO0 = 1, VFLAG0 = 0]
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var inp = LogicNode.CreateInput("inp_vflag0", vflag0.TagIndex, "VFLAG0");
        var trig = LogicNode.CreateTrigger("trig_1", TriggerKind.OnRise, inputTagIndex: vflag0.TagIndex);
        var tp = LogicNode.CreateTimer("tp_1", TimerMacroType.Tp, inTagIndex: vflag0.TagIndex, presetMs: 1000, qTagIndex: do0.TagIndex, executionOrder: 0, label: "TP Timer");
        var actDo0 = LogicNode.CreateAction("act_do0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1, label: "DO0 = 1");
        var actVflag0 = LogicNode.CreateAction("act_vflag0", vflag0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 2, label: "VFLAG0 = 0");

        graph.Nodes.AddRange(new[] { inp, trig, tp, actDo0, actVflag0 });
        graph.Edges.Add(new LogicEdge(inp.Id, trig.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(trig.Id, tp.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(tp.Id, actDo0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(tp.Id, actVflag0.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);
        Assert.Equal(3, result.Program.Rules.Count);

        // Không được sinh rule Set VFLAG0 = 1
        Assert.DoesNotContain(result.Program.Rules, r =>
            r.Action.TargetTag.TagIndex == vflag0.TagIndex && r.Action.Parameter != 0);

        // Rule 1: TP_START -> Set DO0 = 1
        var rStart = result.Program.Rules[0];
        Assert.Equal(vflag0.TagIndex, rStart.Trigger.Tag.TagIndex);
        Assert.Equal(TriggerKind.OnRise, rStart.Trigger.Type);
        Assert.Equal(do0.TagIndex, rStart.Action.TargetTag.TagIndex);
        Assert.Equal(1, rStart.Action.Parameter);

        // Rule 2: TP_EXPIRE (secondary) -> Set VFLAG0 = 0 (PHẢI chạy trước Set DO0 = 0)
        var rExpireSecondary = result.Program.Rules[1];
        Assert.Equal(do0.TagIndex, rExpireSecondary.Trigger.Tag.TagIndex);
        Assert.Equal(1000u, rExpireSecondary.Trigger.ForMs);
        Assert.Equal(vflag0.TagIndex, rExpireSecondary.Action.TargetTag.TagIndex);
        Assert.Equal(0, rExpireSecondary.Action.Parameter);

        // Rule 3: TP_EXPIRE (primary) -> Set DO0 = 0
        var rExpirePrimary = result.Program.Rules[2];
        Assert.Equal(do0.TagIndex, rExpirePrimary.Trigger.Tag.TagIndex);
        Assert.Equal(1000u, rExpirePrimary.Trigger.ForMs);
        Assert.Equal(do0.TagIndex, rExpirePrimary.Action.TargetTag.TagIndex);
        Assert.Equal(0, rExpirePrimary.Action.Parameter);

        // FbTimer RuleRef phải trỏ đúng vào rule TP_EXPIRE của primaryQTag (Rule 3 -> RuleRef = 3)
        Assert.Single(result.Program.FunctionBlockTimers);
        Assert.Equal((ushort)3, result.Program.FunctionBlockTimers[0].RuleRef);
    }

    [Fact]
    public void McuSimulator_TpWithDo0AndVflag0Reset_PulsesDo0AndResetsVflag0AfterPreset()
    {
        // Arrange
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var inp = LogicNode.CreateInput("inp_vflag0", vflag0.TagIndex);
        var trig = LogicNode.CreateTrigger("trig_1", TriggerKind.OnRise, inputTagIndex: vflag0.TagIndex);
        var tp = LogicNode.CreateTimer("tp_1", TimerMacroType.Tp, inTagIndex: vflag0.TagIndex, presetMs: 1000, qTagIndex: do0.TagIndex, executionOrder: 0, label: "TP Timer");
        var actDo0 = LogicNode.CreateAction("act_do0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);
        var actVflag0 = LogicNode.CreateAction("act_vflag0", vflag0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 2);

        graph.Nodes.AddRange(new[] { inp, trig, tp, actDo0, actVflag0 });
        graph.Edges.Add(new LogicEdge(inp.Id, trig.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(trig.Id, tp.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(tp.Id, actDo0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(tp.Id, actVflag0.Id, "Q", "In"));

        var result = _compiler.Compile(graph, _product);
        Assert.True(result.IsSuccess);

        var sim = new McuReferenceSimulator();
        var dtos = result.Program!.Rules.Select(RuleMapper.ToDto).ToArray();
        CommitRules(sim, dtos);

        // Initial scan
        sim.ExecuteScanPass(50);
        Assert.Equal(0, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(vflag0.TagIndex));

        // Trigger VFLAG0 = 1 -> DO0 phải lên 1 ngay, VFLAG0 giữ = 1 trong suốt xung
        sim.Control.SetTagValue(vflag0.TagIndex, 1);
        sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(1, sim.Control.GetTagValue(vflag0.TagIndex));

        // Giữa xung (t = 500ms): DO0 = 1 và VFLAG0 = 1
        for (int i = 0; i < 9; i++) sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(1, sim.Control.GetTagValue(vflag0.TagIndex));

        // Đủ 1000ms (t >= 1000ms): Cả DO0 = 0 VÀ VFLAG0 = 0
        for (int i = 0; i < 12; i++) sim.ExecuteScanPass(50);
        Assert.Equal(0, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(vflag0.TagIndex));
    }

    [Fact]
    public void TimerMacroLowering_TpWithReversedActionOrder_SelectsActiveHighAsPrimaryQTag()
    {
        // Arrange: VFLAG0 = 0 được nối trước DO0 = 1
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var tp = LogicNode.CreateTimer("tp_1", TimerMacroType.Tp, inTagIndex: vflag0.TagIndex, presetMs: 1000, qTagIndex: 0, executionOrder: 0, label: "TP Timer");
        var actVflag0 = LogicNode.CreateAction("act_vflag0", vflag0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 1);
        var actDo0 = LogicNode.CreateAction("act_do0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 2);

        graph.Nodes.AddRange(new[] { tp, actVflag0, actDo0 });
        graph.Edges.Add(new LogicEdge(tp.Id, actVflag0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(tp.Id, actDo0.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(3, result.Program!.Rules.Count);
        Assert.Equal(do0.TagIndex, result.Program.Rules[0].Action.TargetTag.TagIndex);
        Assert.Equal(vflag0.TagIndex, result.Program.Rules[1].Action.TargetTag.TagIndex);
        Assert.Equal(0, result.Program.Rules[1].Action.Parameter);
        Assert.Equal(do0.TagIndex, result.Program.Rules[2].Action.TargetTag.TagIndex);
        Assert.Equal(0, result.Program.Rules[2].Action.Parameter);
    }

    [Fact]
    public void TimerMacroLowering_TofWithFanOut_OrdersSecondaryOffBeforePrimaryOff()
    {
        // Arrange: DI0 -> TOF(500ms) -> [DO0 = 1, DO1 = 1]
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;

        var graph = new LogicGraph();
        var tof = LogicNode.CreateTimer("tof_1", TimerMacroType.Tof, inTagIndex: di0.TagIndex, presetMs: 500, qTagIndex: do0.TagIndex, executionOrder: 0, label: "TOF");
        var act0 = LogicNode.CreateAction("act_0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);
        var act1 = LogicNode.CreateAction("act_1", do1.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 2);

        graph.Nodes.AddRange(new[] { tof, act0, act1 });
        graph.Edges.Add(new LogicEdge(tof.Id, act0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(tof.Id, act1.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));

        // Simulate on McuReferenceSimulator
        var sim = new McuReferenceSimulator();
        CommitRules(sim, result.Program!.Rules.Select(RuleMapper.ToDto).ToArray());

        sim.ExecuteScanPass(50);
        sim.Control.SetTagValue(di0.TagIndex, 1);
        sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(1, sim.Control.GetTagValue(do1.TagIndex));

        // Drop DI0 = 0 -> sau 500ms cả DO0 và DO1 đều phải về 0
        sim.Control.SetTagValue(di0.TagIndex, 0);
        for (int i = 0; i < 12; i++) sim.ExecuteScanPass(50);
        Assert.Equal(0, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(do1.TagIndex));
    }

    [Fact]
    public void TimerMacroLowering_TonWithParameterZero_GeneratesActiveLowPair()
    {
        // Arrange: DI0 -> TON(500ms) -> DO0 = 0 (Active-Low)
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var ton = LogicNode.CreateTimer("ton_1", TimerMacroType.Ton, inTagIndex: di0.TagIndex, presetMs: 500, qTagIndex: do0.TagIndex, executionOrder: 0, label: "TON");
        var act0 = LogicNode.CreateAction("act_0", do0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 1);

        graph.Nodes.AddRange(new[] { ton, act0 });
        graph.Edges.Add(new LogicEdge(ton.Id, act0.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, result.Program!.Rules.Count);
        Assert.Equal(0, result.Program.Rules[0].Action.Parameter); // TON_ON -> Set DO0 = 0
        Assert.Equal(1, result.Program.Rules[1].Action.Parameter); // TON_OFF -> Set DO0 = 1
    }

    [Fact]
    public void CounterMacroLowering_WithParameterZero_GeneratesActiveLowTripAndClear()
    {
        // Arrange: DI0 -> CTU(Preset=3) -> DO0 = 0 (Active-Low)
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        var cnt0 = _product.FindTagByName("COUNTER0")!;

        var graph = new LogicGraph();
        var ctu = LogicNode.CreateCounter("ctu_1", CounterMacroType.Ctu, cuTagIndex: di0.TagIndex, resetTagIndex: null, cvTagIndex: cnt0.TagIndex, presetValue: 3, qTagIndex: do0.TagIndex, executionOrder: 0, label: "CTU");
        var act0 = LogicNode.CreateAction("act_0", do0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 1);

        graph.Nodes.AddRange(new[] { ctu, act0 });
        graph.Edges.Add(new LogicEdge(ctu.Id, act0.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var tripRule = Assert.Single(result.Program!.Rules, r => r.Name.Contains("TRIP"));
        var clearRule = Assert.Single(result.Program.Rules, r => r.Name.Contains("CLEAR"));
        Assert.Equal(0, tripRule.Action.Parameter);
        Assert.Equal(1, clearRule.Action.Parameter);
    }

    [Fact]
    public void RuleCompiler_TriggerFanOutWithSelfReset_ExecutesConsumerBeforeReset()
    {
        // Arrange: VFLAG0(OnRise) -> [VFLAG0 = 0 (Order 0), DO0 = 1 (Order 1)]
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var inp = LogicNode.CreateInput("inp_vflag0", vflag0.TagIndex);
        var trig = LogicNode.CreateTrigger("trig_1", TriggerKind.OnRise, inputTagIndex: vflag0.TagIndex);
        var actReset = LogicNode.CreateAction("act_reset", vflag0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 0);
        var actDo0 = LogicNode.CreateAction("act_do0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);

        graph.Nodes.AddRange(new[] { inp, trig, actReset, actDo0 });
        graph.Edges.Add(new LogicEdge(inp.Id, trig.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(trig.Id, actReset.Id, "Out", "In"));
        graph.Edges.Add(new LogicEdge(trig.Id, actDo0.Id, "Out", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, result.Program!.Rules.Count);

        // Consumer (Set DO0 = 1) PHẢI đứng trước Self-Reset (Set VFLAG0 = 0)
        Assert.Equal(do0.TagIndex, result.Program.Rules[0].Action.TargetTag.TagIndex);
        Assert.Equal(vflag0.TagIndex, result.Program.Rules[1].Action.TargetTag.TagIndex);

        // Verify trên Simulator: kích VFLAG0 = 1 -> DO0 lên 1 và VFLAG0 tự về 0
        var sim = new McuReferenceSimulator();
        CommitRules(sim, result.Program.Rules.Select(RuleMapper.ToDto).ToArray());

        sim.ExecuteScanPass(50);
        sim.Control.SetTagValue(vflag0.TagIndex, 1);
        sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(vflag0.TagIndex));
    }

    [Fact]
    public void RuleDependencyGraph_SelfResettingWriterAndReader_OrdersReaderBeforeResetWithoutCycle()
    {
        // Arrange
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var actResetNode = LogicNode.CreateAction("act_reset", vflag0.TagIndex, ActionKind.SetTag, parameter: 0, executionOrder: 0);
        var actDo0Node = LogicNode.CreateAction("act_do0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);

        var resetInfo = RuleAccessAnalyzer.Analyze(
            actResetNode,
            new TriggerModel(vflag0, TriggerKind.OnRise),
            new ActionModel(vflag0, ActionKind.SetTag, 0),
            GuardModel.Empty,
            "ResetVflag");

        var do0Info = RuleAccessAnalyzer.Analyze(
            actDo0Node,
            new TriggerModel(vflag0, TriggerKind.OnRise),
            new ActionModel(do0, ActionKind.SetTag, 1),
            GuardModel.Empty,
            "SetDo0");

        // Act
        var depGraph = new RuleDependencyGraph(new[] { resetInfo, do0Info });
        var cycle = depGraph.DetectCycle();
        var sorted = StableTopologicalSorter.Sort(depGraph);

        // Assert
        Assert.Null(cycle);
        Assert.Equal(2, sorted.Count);
        Assert.Equal("SetDo0", sorted[0].RuleName);
        Assert.Equal("ResetVflag", sorted[1].RuleName);
    }

    [Fact]
    public void TimerMacroLowering_CycleWithFanOut_GeneratesSynchronizedMultiActionRules()
    {
        // Arrange: DI0 -> CYCLE(On=500ms, Off=500ms) -> [DO0 = 1, DO1 = 1]
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;

        var graph = new LogicGraph();
        var cyc = LogicNode.CreateTimer(
            "cyc_1",
            TimerMacroType.Cycle,
            inTagIndex: di0.TagIndex,
            presetMs: 500,
            qTagIndex: do0.TagIndex,
            executionOrder: 0,
            label: "CYCLE",
            onTimeMs: 500,
            offTimeMs: 500,
            startWithOn: true);
        var act0 = LogicNode.CreateAction("act_0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);
        var act1 = LogicNode.CreateAction("act_1", do1.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 2);

        graph.Nodes.AddRange(new[] { cyc, act0, act1 });
        graph.Edges.Add(new LogicEdge(cyc.Id, act0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(cyc.Id, act1.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);
        Assert.Equal(8, result.Program.Rules.Count);
        Assert.Single(result.Program.FunctionBlockTimers);
        Assert.True(result.Program.FunctionBlockTimers[0].RuleRef >= 1);
        var refRule = result.Program.Rules[result.Program.FunctionBlockTimers[0].RuleRef - 1];
        Assert.Contains("_CYCLE_ON_EXPIRE", refRule.Name);
        Assert.Equal(do0.TagIndex, refRule.Action.TargetTag.TagIndex);
    }

    [Fact]
    public void McuSimulator_CycleTimerFanOut_AlternatesBothOutputsWhileInputHigh()
    {
        // Arrange: DI0 -> CYCLE(On=200ms, Off=200ms) -> [DO0 = 1, DO1 = 1]
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;

        var graph = new LogicGraph();
        var cyc = LogicNode.CreateTimer(
            "cyc_1",
            TimerMacroType.Cycle,
            inTagIndex: di0.TagIndex,
            presetMs: 200,
            qTagIndex: do0.TagIndex,
            executionOrder: 0,
            label: "CYCLE",
            onTimeMs: 200,
            offTimeMs: 200,
            startWithOn: true);
        var act0 = LogicNode.CreateAction("act_0", do0.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 1);
        var act1 = LogicNode.CreateAction("act_1", do1.TagIndex, ActionKind.SetTag, parameter: 1, executionOrder: 2);

        graph.Nodes.AddRange(new[] { cyc, act0, act1 });
        graph.Edges.Add(new LogicEdge(cyc.Id, act0.Id, "Q", "In"));
        graph.Edges.Add(new LogicEdge(cyc.Id, act1.Id, "Q", "In"));

        var result = _compiler.Compile(graph, _product);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));

        var sim = new McuReferenceSimulator();
        CommitRules(sim, result.Program!.Rules.Select(RuleMapper.ToDto).ToArray());

        // Start: DI0 = 1 -> DO0 = 1, DO1 = 1
        sim.ExecuteScanPass(50);
        sim.Control.SetTagValue(di0.TagIndex, 1);
        sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(1, sim.Control.GetTagValue(do1.TagIndex));

        // After >= 200ms ON phase expires (Scan 4), at Scan 6 (+250ms) both are OFF and OFF-dwell is at 150ms
        for (int i = 0; i < 5; i++) sim.ExecuteScanPass(50);
        Assert.Equal(0, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(do1.TagIndex));

        // Next 2 scans (+100ms): OFF-dwell reaches 200ms -> both turn ON again and remain ON mid-pulse
        for (int i = 0; i < 2; i++) sim.ExecuteScanPass(50);
        Assert.Equal(1, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(1, sim.Control.GetTagValue(do1.TagIndex));

        // Drop DI0 = 0 -> immediate stop
        sim.Control.SetTagValue(di0.TagIndex, 0);
        sim.ExecuteScanPass(50);
        Assert.Equal(0, sim.Control.GetTagValue(do0.TagIndex));
        Assert.Equal(0, sim.Control.GetTagValue(do1.TagIndex));
    }

    [Fact]
    public void TimerMacroLowering_TpAllZeroSet_CompilesWithoutNullCrash()
    {
        // Arrange: Boundary where TP only drives a SetTag(0) reset action
        var vflag0 = _product.FindTagByName("VFLAG0")!;
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        var tp = LogicNode.CreateTimer("tp_zero", TimerMacroType.Tp, inTagIndex: vflag0.TagIndex, presetMs: 500, qTagIndex: do0.TagIndex);
        var actZero = LogicNode.CreateAction("act_zero", do0.TagIndex, ActionKind.SetTag, parameter: 0);

        graph.Nodes.AddRange(new[] { tp, actZero });
        graph.Edges.Add(new LogicEdge(tp.Id, actZero.Id, "Q", "In"));

        // Act
        var result = _compiler.Compile(graph, _product);

        // Assert: Must not throw NullReferenceException and emits the single expire reset rule
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var rule = Assert.Single(result.Program!.Rules);
        Assert.Equal(0, rule.Action.Parameter);
    }
}
