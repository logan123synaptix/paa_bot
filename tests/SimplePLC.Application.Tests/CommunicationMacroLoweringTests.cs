namespace SimplePLC.Application.Tests;

using System.Linq;
using SimplePLC.Application.Logic.Compilation;
using SimplePLC.Application.Logic.Graph;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using Xunit;

/// <summary>
/// Kiểm thử TDD cho CommunicationMacroLowering:
/// 1) Hạ cấp chuỗi Trigger / Guard / Comparator nối vào PUB.Trig thành VFLAG trung gian (Reset -> Set).
/// 2) Hạ cấp chân trạng thái Done / Valid / Busy / Err trên MqttPublish, MqttSubscribe, HttpClient, TcpClient.
/// </summary>
public class CommunicationMacroLoweringTests
{
    private readonly ProductDefinition _product = ProductDefinition.CreateRemoteIo8Di8Do4Ai();
    private readonly RuleCompiler _compiler = new();

    [Fact]
    public void MqttPublish_TriggerRisingAndGuardNegated_AllocatesVflagAndEmitsResetBeforeSetRules()
    {
        var vflag4 = _product.FindTagByName("VFLAG4")!;
        var vflag3 = _product.FindTagByName("VFLAG3")!;
        var ai0 = _product.FindTagByName("AI0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_V4", vflag4.TagIndex));
        graph.Nodes.Add(LogicNode.CreateTrigger("TRG1", TriggerKind.OnRise));
        graph.Nodes.Add(LogicNode.CreateGuard("GRD1", vflag3.TagIndex, negated: true));
        graph.Nodes.Add(LogicNode.CreateMqttPublish("PUB1", null, ai0.TagIndex, "synaptix/test", "Event"));

        graph.Edges.Add(new LogicEdge("IN_V4", "TRG1"));
        graph.Edges.Add(new LogicEdge("TRG1", "GRD1"));
        graph.Edges.Add(new LogicEdge("GRD1", "PUB1", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);

        var pubCfg = Assert.Single(result.Program!.MqttTelemetryConfigs);
        Assert.NotNull(pubCfg.EnTagIndex);
        Assert.NotEqual(vflag3.TagIndex, pubCfg.EnTagIndex!.Value);
        Assert.NotEqual(vflag4.TagIndex, pubCfg.EnTagIndex!.Value);

        ushort enVflag = pubCfg.EnTagIndex.Value;
        var rules = result.Program.Rules.ToList();
        Assert.Equal(2, rules.Count);

        // Rule 0: Auto-reset VFLAG_en = 0 MUST precede Set rule
        Assert.Equal(enVflag, rules[0].Trigger.Tag.TagIndex);
        Assert.Equal(ActionKind.SetTag, rules[0].Action.Type);
        Assert.Equal(0, rules[0].Action.Parameter);

        // Rule 1: Trigger(VFLAG4, OnRise) & Guard(NOT VFLAG3) -> Set VFLAG_en = 1
        Assert.Equal(vflag4.TagIndex, rules[1].Trigger.Tag.TagIndex);
        Assert.Equal(TriggerKind.OnRise, rules[1].Trigger.Type);
        Assert.True(rules[1].Guard.HasGuard);
        Assert.Equal(vflag3.TagIndex, rules[1].Guard.Tag!.TagIndex);
        Assert.True(rules[1].Guard.Negated);
        Assert.Equal(enVflag, rules[1].Action.TargetTag.TagIndex);
        Assert.Equal(ActionKind.SetTag, rules[1].Action.Type);
        Assert.Equal(1, rules[1].Action.Parameter);
    }

    [Fact]
    public void MqttPublish_DirectInputToTrig_BindsInputTagDirectlyWithZeroExtraRules()
    {
        var di0 = _product.FindTagByName("DI0")!;
        var ai0 = _product.FindTagByName("AI0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_DI0", di0.TagIndex));
        graph.Nodes.Add(LogicNode.CreateMqttPublish("PUB1", null, ai0.TagIndex, "synaptix/direct", "Event"));
        graph.Edges.Add(new LogicEdge("IN_DI0", "PUB1", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var pubCfg = Assert.Single(result.Program!.MqttTelemetryConfigs);
        Assert.Equal(di0.TagIndex, pubCfg.EnTagIndex);
        Assert.Empty(result.Program.Rules);
    }

    [Fact]
    public void MqttPublish_IncompleteGuardOnTrig_ReturnsCompileError()
    {
        var vflag3 = _product.FindTagByName("VFLAG3")!;
        var ai0 = _product.FindTagByName("AI0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateGuard("GRD_ORPHAN", vflag3.TagIndex, negated: true));
        graph.Nodes.Add(LogicNode.CreateMqttPublish("PUB1", null, ai0.TagIndex, "synaptix/err", "Event"));
        graph.Edges.Add(new LogicEdge("GRD_ORPHAN", "PUB1", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void MqttPublish_DoneAndErrToActions_AllocatesDoneAndErrVflagsAndEmitsOnRiseRules()
    {
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;
        var ai0 = _product.FindTagByName("AI0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateMqttPublish("PUB1", null, ai0.TagIndex, "synaptix/status", "Periodic"));
        graph.Nodes.Add(LogicNode.CreateAction("ACT_DONE", do0.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("ACT_ERR", do1.TagIndex, ActionKind.SetTag, 1));

        graph.Edges.Add(new LogicEdge("PUB1", "ACT_DONE", "Done", "In"));
        graph.Edges.Add(new LogicEdge("PUB1", "ACT_ERR", "Err", "In"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var pubCfg = Assert.Single(result.Program!.MqttTelemetryConfigs);
        Assert.NotNull(pubCfg.DoneTagIndex);
        Assert.NotNull(pubCfg.ErrTagIndex);
        Assert.NotEqual(pubCfg.DoneTagIndex, pubCfg.ErrTagIndex);

        var rules = result.Program.Rules.ToList();
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == pubCfg.DoneTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do0.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == pubCfg.ErrTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do1.TagIndex);
    }

    [Fact]
    public void MqttSubscribe_ValidAndErrToActions_AllocatesValidAndErrVflagsAndEmitsOnRiseRules()
    {
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(new LogicNode
        {
            Id = "SUB1",
            Kind = LogicNodeKind.MqttSubscribe,
            Label = "SUB1",
            MqttSubscribeData = new MqttSubscribeNodeData { Topic = "synaptix/cmd" }
        });
        graph.Nodes.Add(LogicNode.CreateAction("ACT_VALID", do0.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("ACT_ERR", do1.TagIndex, ActionKind.SetTag, 1));

        graph.Edges.Add(new LogicEdge("SUB1", "ACT_VALID", "Valid", "In"));
        graph.Edges.Add(new LogicEdge("SUB1", "ACT_ERR", "Err", "In"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var subCfg = Assert.Single(result.Program!.MqttSubscriptionConfigs);
        Assert.NotNull(subCfg.ValidTagIndex);
        Assert.NotNull(subCfg.ErrorTagIndex);
        Assert.NotEqual(subCfg.ValidTagIndex, subCfg.ErrorTagIndex);

        var rules = result.Program.Rules.ToList();
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == subCfg.ValidTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do0.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == subCfg.ErrorTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do1.TagIndex);
    }

    [Fact]
    public void HttpAndTcp_StatusOutputsToActions_BindsDtuTagsAndEmitsRules()
    {
        var do0 = _product.FindTagByName("DO0")!;
        var do1 = _product.FindTagByName("DO1")!;
        var do2 = _product.FindTagByName("DO2")!;
        var do3 = _product.FindTagByName("DO3")!;
        var do4 = _product.FindTagByName("DO4")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(new LogicNode
        {
            Id = "HTTP1",
            Kind = LogicNodeKind.HttpClient,
            Label = "HTTP1",
            HttpClientData = new HttpClientNodeData { Url = "https://example.com/api" }
        });
        graph.Nodes.Add(new LogicNode
        {
            Id = "TCP1",
            Kind = LogicNodeKind.TcpClient,
            Label = "TCP1",
            TcpClientData = new TcpClientNodeData { RemoteHost = "10.0.0.1", RemotePort = 9000 }
        });

        graph.Nodes.Add(LogicNode.CreateAction("A_HBUSY", do0.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("A_HDONE", do1.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("A_HERR", do2.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("A_TDONE", do3.TagIndex, ActionKind.SetTag, 1));
        graph.Nodes.Add(LogicNode.CreateAction("A_TERR", do4.TagIndex, ActionKind.SetTag, 1));

        graph.Edges.Add(new LogicEdge("HTTP1", "A_HBUSY", "Busy", "In"));
        graph.Edges.Add(new LogicEdge("HTTP1", "A_HDONE", "Done", "In"));
        graph.Edges.Add(new LogicEdge("HTTP1", "A_HERR", "Err", "In"));
        graph.Edges.Add(new LogicEdge("TCP1", "A_TDONE", "Done", "In"));
        graph.Edges.Add(new LogicEdge("TCP1", "A_TERR", "Err", "In"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program!.DtuConfig);
        var dtu = result.Program.DtuConfig!;
        Assert.NotNull(dtu.HttpBusyTagIndex);
        Assert.NotNull(dtu.HttpDoneTagIndex);
        Assert.NotNull(dtu.HttpErrorTagIndex);
        Assert.NotNull(dtu.TcpDoneTagIndex);
        Assert.NotNull(dtu.TcpErrorTagIndex);

        var rules = result.Program.Rules.ToList();
        Assert.Equal(5, rules.Count);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == dtu.HttpBusyTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do0.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == dtu.HttpDoneTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do1.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == dtu.HttpErrorTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do2.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == dtu.TcpDoneTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do3.TagIndex);
        Assert.Contains(rules, r => r.Trigger.Tag.TagIndex == dtu.TcpErrorTagIndex && r.Trigger.Type == TriggerKind.OnRise && r.Action.TargetTag.TagIndex == do4.TagIndex);
    }

    [Fact]
    public void MqttPublish_ExhaustedVflags_ReturnsCapacityError()
    {
        var di0 = _product.FindTagByName("DI0")!;
        var allVflags = _product.Tags.Where(t => t.Kind == TagKind.VirtualFlag).ToList();

        var graph = new LogicGraph();
        // Occupy every single VFLAG with a user rule
        for (int i = 0; i < allVflags.Count; i++)
        {
            graph.Nodes.Add(LogicNode.CreateInput($"IN_{i}", di0.TagIndex));
            graph.Nodes.Add(LogicNode.CreateAction($"ACT_{i}", allVflags[i].TagIndex, ActionKind.SetTag, 1));
            graph.Edges.Add(new LogicEdge($"IN_{i}", $"ACT_{i}"));
        }

        graph.Nodes.Add(LogicNode.CreateInput("IN_PUB", di0.TagIndex));
        graph.Nodes.Add(LogicNode.CreateTrigger("TRG_PUB", TriggerKind.OnRise));
        graph.Nodes.Add(LogicNode.CreateMqttPublish("PUB_OVER", null, di0.TagIndex, "synaptix/full", "Event"));
        graph.Edges.Add(new LogicEdge("IN_PUB", "TRG_PUB"));
        graph.Edges.Add(new LogicEdge("TRG_PUB", "PUB_OVER", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code == RuleCompiler.ErrCapacityExceeded);
    }

    [Fact]
    public void HttpClient_DirectInputToTrig_BindsHttpTrigTagIndexWithZeroExtraRules()
    {
        var di0 = _product.FindTagByName("DI0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_DI0", di0.TagIndex));
        graph.Nodes.Add(new LogicNode
        {
            Id = "HTTP1",
            Kind = LogicNodeKind.HttpClient,
            Label = "HTTP1",
            HttpClientData = new HttpClientNodeData { Url = "https://example.com/api" }
        });
        graph.Edges.Add(new LogicEdge("IN_DI0", "HTTP1", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program?.DtuConfig);
        Assert.Equal(di0.TagIndex, result.Program!.DtuConfig!.HttpTrigTagIndex);
        Assert.Empty(result.Program.Rules);
    }

    [Fact]
    public void HttpClient_TriggerAndGuardToTrig_AllocatesVflagAndEmitsResetBeforeSetRules()
    {
        var di0 = _product.FindTagByName("DI0")!;
        var vflag3 = _product.FindTagByName("VFLAG3")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_DI0", di0.TagIndex));
        graph.Nodes.Add(LogicNode.CreateTrigger("TRG1", TriggerKind.OnRise));
        graph.Nodes.Add(LogicNode.CreateGuard("GRD1", vflag3.TagIndex, negated: true));
        graph.Nodes.Add(new LogicNode
        {
            Id = "HTTP1",
            Kind = LogicNodeKind.HttpClient,
            Label = "HTTP1",
            HttpClientData = new HttpClientNodeData { Url = "https://example.com/api" }
        });

        graph.Edges.Add(new LogicEdge("IN_DI0", "TRG1"));
        graph.Edges.Add(new LogicEdge("TRG1", "GRD1"));
        graph.Edges.Add(new LogicEdge("GRD1", "HTTP1", "Out", "Trig"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var dtu = result.Program!.DtuConfig!;
        Assert.NotNull(dtu.HttpTrigTagIndex);
        Assert.NotEqual(di0.TagIndex, dtu.HttpTrigTagIndex!.Value);
        Assert.NotEqual(vflag3.TagIndex, dtu.HttpTrigTagIndex!.Value);

        ushort trigVflag = dtu.HttpTrigTagIndex.Value;
        var rules = result.Program.Rules.ToList();
        Assert.Equal(2, rules.Count);

        Assert.Equal(trigVflag, rules[0].Trigger.Tag.TagIndex);
        Assert.Equal(ActionKind.SetTag, rules[0].Action.Type);
        Assert.Equal(0, rules[0].Action.Parameter);

        Assert.Equal(di0.TagIndex, rules[1].Trigger.Tag.TagIndex);
        Assert.Equal(TriggerKind.OnRise, rules[1].Trigger.Type);
        Assert.True(rules[1].Guard.HasGuard);
        Assert.Equal(vflag3.TagIndex, rules[1].Guard.Tag!.TagIndex);
        Assert.True(rules[1].Guard.Negated);
        Assert.Equal(trigVflag, rules[1].Action.TargetTag.TagIndex);
        Assert.Equal(1, rules[1].Action.Parameter);
    }

    [Fact]
    public void HttpClient_StatusOutputToAction_BindsHttpStatusTagIndexAsVregAndEmitsOnChangeRule()
    {
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(new LogicNode
        {
            Id = "HTTP1",
            Kind = LogicNodeKind.HttpClient,
            Label = "HTTP1",
            HttpClientData = new HttpClientNodeData { Url = "https://example.com/api" }
        });
        graph.Nodes.Add(LogicNode.CreateAction("ACT_STATUS", do0.TagIndex, ActionKind.SetTag, 1));
        graph.Edges.Add(new LogicEdge("HTTP1", "ACT_STATUS", "Status", "In"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var dtu = result.Program!.DtuConfig!;
        Assert.NotNull(dtu.HttpStatusTagIndex);

        var statusTag = _product.FindTagByIndex(dtu.HttpStatusTagIndex!.Value);
        Assert.NotNull(statusTag);
        Assert.Equal(TagKind.VirtualRegister, statusTag!.Kind);

        var rule = Assert.Single(result.Program.Rules);
        Assert.Equal(dtu.HttpStatusTagIndex.Value, rule.Trigger.Tag.TagIndex);
        Assert.Equal(TriggerKind.OnChange, rule.Trigger.Type);
        Assert.Equal(do0.TagIndex, rule.Action.TargetTag.TagIndex);
    }

    [Fact]
    public void TcpClient_DirectInputToSend_BindsTcpSendTagIndexWithZeroExtraRules()
    {
        var di1 = _product.FindTagByName("DI1")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_DI1", di1.TagIndex));
        graph.Nodes.Add(new LogicNode
        {
            Id = "TCP1",
            Kind = LogicNodeKind.TcpClient,
            Label = "TCP1",
            TcpClientData = new TcpClientNodeData { RemoteHost = "10.0.0.1", RemotePort = 9000 }
        });
        graph.Edges.Add(new LogicEdge("IN_DI1", "TCP1", "Out", "Send"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program?.DtuConfig);
        Assert.Equal(di1.TagIndex, result.Program!.DtuConfig!.TcpSendTagIndex);
        Assert.Empty(result.Program.Rules);
    }

    [Fact]
    public void TcpClient_TriggerToSend_AllocatesVflagAndEmitsResetBeforeSetRules()
    {
        var di1 = _product.FindTagByName("DI1")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(LogicNode.CreateInput("IN_DI1", di1.TagIndex));
        graph.Nodes.Add(LogicNode.CreateTrigger("TRG1", TriggerKind.OnRise));
        graph.Nodes.Add(new LogicNode
        {
            Id = "TCP1",
            Kind = LogicNodeKind.TcpClient,
            Label = "TCP1",
            TcpClientData = new TcpClientNodeData { RemoteHost = "10.0.0.1", RemotePort = 9000 }
        });

        graph.Edges.Add(new LogicEdge("IN_DI1", "TRG1"));
        graph.Edges.Add(new LogicEdge("TRG1", "TCP1", "Out", "Send"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var dtu = result.Program!.DtuConfig!;
        Assert.NotNull(dtu.TcpSendTagIndex);

        ushort sendVflag = dtu.TcpSendTagIndex!.Value;
        var rules = result.Program.Rules.ToList();
        Assert.Equal(2, rules.Count);
        Assert.Equal(sendVflag, rules[0].Trigger.Tag.TagIndex);
        Assert.Equal(0, rules[0].Action.Parameter);
        Assert.Equal(di1.TagIndex, rules[1].Trigger.Tag.TagIndex);
        Assert.Equal(sendVflag, rules[1].Action.TargetTag.TagIndex);
        Assert.Equal(1, rules[1].Action.Parameter);
    }

    [Fact]
    public void TcpClient_ConnOutputToAction_BindsTcpConnectedTagIndexAndEmitsOnRiseRule()
    {
        var do0 = _product.FindTagByName("DO0")!;

        var graph = new LogicGraph();
        graph.Nodes.Add(new LogicNode
        {
            Id = "TCP1",
            Kind = LogicNodeKind.TcpClient,
            Label = "TCP1",
            TcpClientData = new TcpClientNodeData { RemoteHost = "10.0.0.1", RemotePort = 9000 }
        });
        graph.Nodes.Add(LogicNode.CreateAction("ACT_CONN", do0.TagIndex, ActionKind.SetTag, 1));
        graph.Edges.Add(new LogicEdge("TCP1", "ACT_CONN", "Conn", "In"));

        var result = _compiler.Compile(graph, _product);

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var dtu = result.Program!.DtuConfig!;
        Assert.NotNull(dtu.TcpConnectedTagIndex);

        var rule = Assert.Single(result.Program.Rules);
        Assert.Equal(dtu.TcpConnectedTagIndex!.Value, rule.Trigger.Tag.TagIndex);
        Assert.Equal(TriggerKind.OnRise, rule.Trigger.Type);
        Assert.Equal(do0.TagIndex, rule.Action.TargetTag.TagIndex);
    }
}
