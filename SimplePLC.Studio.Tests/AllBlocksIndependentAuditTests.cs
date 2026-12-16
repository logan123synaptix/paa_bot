using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Mapping;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Independent user-perspective & golden-wire E2E audit tests across TCP_CLIENT,
/// MQTT_PUB, MQTT_SUB, MODBUS_WRITE, Scale, Comparator, and Canvas wiring/deletion.
/// </summary>
public class AllBlocksIndependentAuditTests
{
    private sealed class RecordingAllNetworkTransport : IDtuNetworkTransport
    {
        public List<string> TcpFrames { get; } = new();
        public List<(string Method, string Url, string Body)> HttpRequests { get; } = new();

        public DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload)
        {
            HttpRequests.Add((config.Method == DtuHttpMethod.Put ? "PUT" : "POST", config.Url, payload));
            return new(true, 200);
        }

        public DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config) => new(true);

        public DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload)
        {
            TcpFrames.Add(payload);
            return new(true);
        }

        public void DisconnectTcp() { }
    }

    private static ProductDefinition BuildFullDtuProduct()
    {
        bool ok = DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var product, out var err,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SPLC_HardwareCapabilities.FLOAT32 |
                                  SPLC_HardwareCapabilities.HTTP_CLIENT |
                                  SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
                                  SPLC_HardwareCapabilities.TCP_CLIENT |
                                  SPLC_HardwareCapabilities.MQTT_PUB |
                                  SPLC_HardwareCapabilities.MQTT_SUB |
                                  SPLC_HardwareCapabilities.MATH_ALU |
                                  SPLC_HardwareCapabilities.MODBUS_MASTER);
        Assert.True(ok, err);
        return product!;
    }

    private static string DecodeNullTerminatedAscii(ushort[] regs, int startOffset, int regCount)
    {
        var bytes = new List<byte>(regCount * 2);
        for (int i = 0; i < regCount; i++)
        {
            ushort w = regs[startOffset + i];
            byte hi = (byte)(w >> 8);
            byte lo = (byte)(w & 0xFF);
            if (hi == 0) break;
            bytes.Add(hi);
            if (lo == 0) break;
            bytes.Add(lo);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [Fact]
    public async Task TcpClient_UserDialogTriggerAndMultipleEdges_VerifiesRaw0x3900AndTransmitsAllFrames()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inDi0 = new InputNodeViewModel(di0);
        var trigNode = new TriggerNodeViewModel(); // ON_RISE
        var inAi0 = new InputNodeViewModel(ai0);
        var tcpNode = new TcpClientNodeViewModel();
        var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(trigNode);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(tcpNode);
        vm.Nodes.Add(actDone);

        vm.CompleteConnection((inDi0.OutputConnectors[0], trigNode.InputConnectors[0]));
        vm.CompleteConnection((trigNode.OutputConnectors[0], tcpNode.SendConnector));
        vm.CompleteConnection((inAi0.OutputConnectors[0], tcpNode.DataInConnector));
        vm.CompleteConnection((tcpNode.DoneConnector, actDone.InputConnectors[0]));

        Assert.Equal(ai0, tcpNode.DataTag);

        // User edits TCP Dialog with adversarial inputs first -> keeps raw text & blocks Apply, then valid settings
        var dialogVm = new TcpClientConfigDialogViewModel(tcpNode, tagCatalog);
        dialogVm.RemotePortText = "0";
        dialogVm.CommitRemotePort();
        Assert.Equal((ushort)8888, dialogVm.RemotePort);
        Assert.Equal("0", dialogVm.RemotePortText);
        Assert.True(dialogVm.HasRemotePortError);
        Assert.False(dialogVm.TryApply());

        dialogVm.RemotePortText = "99999";
        dialogVm.CommitRemotePort();
        Assert.Equal((ushort)8888, dialogVm.RemotePort);
        Assert.True(dialogVm.HasRemotePortError);

        dialogVm.ReconnectDelaySecText = "abc";
        dialogVm.CommitReconnectDelaySec();
        Assert.Equal((ushort)5, dialogVm.ReconnectDelaySec);
        Assert.True(dialogVm.HasReconnectDelaySecError);
        Assert.False(dialogVm.TryApply());

        // Fix valid values -> Apply succeeds
        dialogVm.ReconnectDelaySecText = "5";
        dialogVm.RemoteHost = "10.20.30.40";
        dialogVm.RemotePortText = "7070";
        dialogVm.CommitRemotePort();
        dialogVm.RegistrationType = "OnConnect";
        dialogVm.RegistrationPayload = "REG_TCP_1";
        dialogVm.PayloadMode = "Custom";
        dialogVm.CustomTemplate = "{\"v\":{val}}";
        Assert.True(dialogVm.TryApply());
        var valPin = tcpNode.InputConnectors.Single(c => c.Title == "Val");
        vm.CompleteConnection((inAi0.OutputConnectors[0], valPin));
        Assert.Equal(ai0, tcpNode.DataTag);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var recorder = new RecordingAllNetworkTransport();
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.FLOAT32 |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        fakeClient.Simulator.DtuTransport = recorder;

        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(
            1, rules, tcpClientConfigs: compileRes.Program.TcpClientConfigs);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Verify raw registers at TCP slot 0 (0x3C00, 208 regs) & ActiveTcpCount at 0x38E6
        ushort[] slot0 = await fakeClient.ReadHoldingRegistersAsync(1, 0x3C00, 208);
        // ControlFlags: Enabled(1) | TriggerEvent(0<<1) | RegOnConnect(1<<2=4) | PayloadCustom(2<<4=32) = 37 (0x0025)
        Assert.Equal((ushort)0x0025, slot0[0]);
        Assert.Equal((ushort)7070, slot0[1]);
        Assert.Equal((ushort)1, slot0[10]); // TagCount at +10
        Assert.Equal((ushort)ai0.Index, slot0[11]); // TagIndices[0] at +11
        Assert.Equal("10.20.30.40", DecodeNullTerminatedAscii(slot0, 20, 32));
        Assert.Equal("REG_TCP_1", DecodeNullTerminatedAscii(slot0, 60, 16));
        Assert.Equal("{\"v\":{val}}", DecodeNullTerminatedAscii(slot0, 80, 128));

        ushort[] activeTcp = await fakeClient.ReadHoldingRegistersAsync(1, 0x38E6, 1);
        Assert.Equal((ushort)1, activeTcp[0]);

        // Scan 1: DI0=0, AI0=111 -> OnConnect registration sent, no Send frame yet
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 111);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Single(recorder.TcpFrames);
        Assert.Equal("REG_TCP_1\r\n", recorder.TcpFrames[0]);

        // Rising Edge 1: DI0=1 -> Frame #1
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(2, recorder.TcpFrames.Count);
        Assert.Equal("{\"v\":111}", recorder.TcpFrames[1]);

        // Falling edge + Rising Edge 2: DI0=0 then DI0=1 with AI0=222 -> Frame #2
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 222);
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(3, recorder.TcpFrames.Count);
        Assert.Equal("{\"v\":222}", recorder.TcpFrames[2]);

        // User deletes Data wire with Delete key -> tcpNode.DataTag must clear
        var dataConn = vm.Connections.Single(c => c.Target == valPin);
        vm.DeleteConnection(dataConn);
        Assert.Null(tcpNode.DataTag);
    }

    [Fact]
    public async Task MqttPublish_TriggerAndFieldWireSync_FiresMultipleRisingEdgesAndCleansOnDeleteKey()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");

        var inDi0 = new InputNodeViewModel(di0);
        var trigNode = new TriggerNodeViewModel();
        var inAi0 = new InputNodeViewModel(ai0);
        var mqttNode = new MqttPublishNodeViewModel(null, "plant/line1/telemetry")
        {
            PublishMode = "Event",
            PayloadMode = "JSON",
            IncludeDevice = false,
            IncludeTimestamp = false
        };
        mqttNode.AddFieldWithDetails("temp", null, "C");
        var tempField = mqttNode.Fields[0];

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(trigNode);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(mqttNode);

        vm.CompleteConnection((inDi0.OutputConnectors[0], trigNode.InputConnectors[0]));
        vm.CompleteConnection((trigNode.OutputConnectors[0], mqttNode.TriggerConnector));
        vm.CompleteConnection((inAi0.OutputConnectors[0], tempField.Connector!));

        Assert.Equal(ai0, tempField.Tag);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.FLOAT32 |
            SPLC_HardwareCapabilities.MQTT_PUB);

        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var broker = new MqttBrokerConfigDto { Host = "127.0.0.1", Port = 1883, ClientId = "splc_test" };
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(
            1, rules, mqttConfigs: compileRes.Program.MqttTelemetryConfigs, brokerConfig: broker);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Verify raw 0x2000 slot and 0x38E3 ActivePubCount == 1
        ushort[] slot0 = await fakeClient.ReadHoldingRegistersAsync(1, 0x2000, 320);
        ushort enVflagIdx = slot0[1];
        Assert.NotEqual((ushort)0xFFFF, enVflagIdx);
        Assert.Equal("plant/line1/telemetry", DecodeNullTerminatedAscii(slot0, 32, 32));
        Assert.Equal("{\"values\":{\"temp\":{val1}}}", DecodeNullTerminatedAscii(slot0, 64, 64));
        ushort[] activePub = await fakeClient.ReadHoldingRegistersAsync(1, 0x38E3, 1);
        Assert.Equal((ushort)1, activePub[0]);

        // Scan 1: DI0=0 -> VFLAG_en stays 0
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue(enVflagIdx));

        // Rising edge 1: DI0=1 -> VFLAG_en pulses 1, then auto-resets to 0 on next scan
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue(enVflagIdx));
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue(enVflagIdx));

        // Falling edge then Rising edge 2: DI0=0 -> 1 -> VFLAG_en pulses 1 again!
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue(enVflagIdx));

        // User deletes wire to temp field via Delete key -> tempField.Tag must clear
        var fieldConn = vm.Connections.Single(c => c.Target == tempField.Connector);
        vm.DeleteConnection(fieldConn);
        Assert.Null(tempField.Tag);
    }

    [Fact]
    public async Task ScaleComparatorAction_UserFlowAndDeleteKeyCleanup_EvaluatesAndClearsCleanly()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inAi0 = new InputNodeViewModel(ai0);
        var scaleNode = new ScaleNodeViewModel(ai0, vreg0)
        {
            Gain = 0.1,
            Offset = 0.0,
            Unit = "C"
        };
        var cmpNode = new ComparatorNodeViewModel(vreg0, CompareOp.GT, 50);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(scaleNode);
        vm.Nodes.Add(cmpNode);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inAi0.OutputConnectors[0], scaleNode.InputConnectors[0]));
        vm.CompleteConnection((scaleNode.OutputConnectors[0], cmpNode.InputConnectors[0]));
        vm.CompleteConnection((cmpNode.OutputConnectors[0], actDo0.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, rules);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // AI0 = 400 -> scaled 40 <= 50 -> DO0 stays 0
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 400);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(40, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        string ruleSummary = string.Join(" | ", compileRes.Program.Rules.Select(r => $"{r.Name}:{r.Trigger.Tag.Name}({r.Trigger.Type},{r.Trigger.CompareOp},{r.Trigger.ThresholdLo})->{r.Action.TargetTag.Name}={r.Action.Parameter}"));
        Assert.True(0 == fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index), $"DO0 was {fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index)}. Rules: {ruleSummary}");

        // AI0 = 600 -> scaled 60 > 50 -> DO0 turns 1
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 600);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(60, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // User deletes wire into Scale via Delete key -> scaleNode.InputTag must clear
        var scaleConn = vm.Connections.Single(c => c.Target == scaleNode.InputConnectors[0]);
        vm.DeleteConnection(scaleConn);
        Assert.Null(scaleNode.InputTag);
    }

    [Fact]
    public async Task Timer_TonAndDeleteWire_VerifiesSimulatorTimingAndTagCleanup()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inDi0 = new InputNodeViewModel(di0);
        var timerNode = new TimerNodeViewModel("TON", presetMs: 500) { OutputTag = vflag0 };
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(timerNode);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inDi0.OutputConnectors[0], timerNode.InputConnectors[0]));
        vm.CompleteConnection((timerNode.OutputConnectors[0], actDo0.InputConnectors[0]));

        Assert.Equal(2, vm.Connections.Count);
        Assert.Equal(di0, timerNode.InputTag);
        Assert.Equal(do0, timerNode.OutputTag);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, rules);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // DI0 = 1, 200ms elapsed (< 500ms) -> DO0 stays 0
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(100);
        fakeClient.Simulator.ExecuteScanPass(100);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // +400ms (600ms >= 500ms) -> DO0 turns 1
        for (int i = 0; i < 4; i++)
            fakeClient.Simulator.ExecuteScanPass(100);
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // DI0 = 0 -> TON resets DO0 = 0
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // User deletes wire into Timer via Delete key -> timerNode.InputTag must clear
        var timerConn = vm.Connections.Single(c => c.Target == timerNode.InputConnectors[0]);
        vm.DeleteConnection(timerConn);
        Assert.Null(timerNode.InputTag);
    }

    [Fact]
    public async Task Counter_CtuAndReset_VerifiesSimulatorCountingAndDeleteWire()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inDi0 = new InputNodeViewModel(di0);
        var inDi1 = new InputNodeViewModel(di1);
        var counterNode = new CounterNodeViewModel("CTU", cvTag: vreg0, qTag: vflag0, presetValue: 3);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(inDi1);
        vm.Nodes.Add(counterNode);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inDi0.OutputConnectors[0], counterNode.InputConnectors[0])); // CU
        vm.CompleteConnection((inDi1.OutputConnectors[0], counterNode.InputConnectors[1])); // R
        vm.CompleteConnection((counterNode.OutputConnectors[0], actDo0.InputConnectors[0])); // Q -> Action

        Assert.Equal(di0, counterNode.InputTag);
        Assert.Equal(di1, counterNode.ResetTag);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, rules);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Pulse DI0 3 times
        for (int pulse = 0; pulse < 3; pulse++)
        {
            fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
            fakeClient.Simulator.ExecuteScanPass(50);
            fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
            fakeClient.Simulator.ExecuteScanPass(50);
        }
        // One extra scan pass if Action is chained after Counter
        fakeClient.Simulator.ExecuteScanPass(50);

        Assert.Equal(do0, counterNode.OutputTag);
        Assert.Equal(3, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // Pulse Reset DI1
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // User deletes wire into Counter.R via Delete key -> counterNode.ResetTag must clear
        var resetConn = vm.Connections.Single(c => c.Target == counterNode.InputConnectors[1]);
        vm.DeleteConnection(resetConn);
        Assert.Null(counterNode.ResetTag);
    }

    [Fact]
    public async Task Math_AddToComparatorToAction_VerifiesSimulatorExecutionAndDeleteWire()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = tagCatalog.AllTags.First(t => t.Name == "AI1");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inAi0 = new InputNodeViewModel(ai0);
        var inAi1 = new InputNodeViewModel(ai1);
        var mathNode = new MathNodeViewModel(vreg0) { Operator = MathOperator.Add };
        var cmpNode = new ComparatorNodeViewModel(vreg0, CompareOp.GT, 100);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(inAi1);
        vm.Nodes.Add(mathNode);
        vm.Nodes.Add(cmpNode);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inAi0.OutputConnectors[0], mathNode.InputConnectors[0]));
        vm.CompleteConnection((inAi1.OutputConnectors[0], mathNode.InputConnectors[1]));
        vm.CompleteConnection((mathNode.OutputConnectors[0], cmpNode.InputConnectors[0]));
        vm.CompleteConnection((cmpNode.OutputConnectors[0], actDo0.InputConnectors[0]));

        Assert.Equal(ai0, mathNode.Pins[0].Tag);
        Assert.Equal(ai1, mathNode.Pins[1].Tag);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, rules);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // AI0=40, AI1=50 -> 90 <= 100 -> DO0=0
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 40);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai1.Index, 50);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(90, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // AI0=60, AI1=55 -> 115 > 100 -> DO0=1
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 60);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai1.Index, 55);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(115, fakeClient.Simulator.Control.GetTagValue((ushort)vreg0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));

        // User deletes wire into Math.IN2 via Delete key -> mathNode.Pins[1].Tag must clear
        var mathConn2 = vm.Connections.Single(c => c.Target == mathNode.InputConnectors[1]);
        vm.DeleteConnection(mathConn2);
        Assert.Null(mathNode.Pins[1].Tag);
    }

    [Fact]
    public void ModbusRead_DialogApplyCancelAndDeleteWire_PreservesConnectorsAndCompiles()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inDi0 = new InputNodeViewModel(di0);
        var mbRead = new ModbusReadNodeViewModel();
        var cmpNode = new ComparatorNodeViewModel(vreg0, CompareOp.GT, 10);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        // Configure via Dialog -> Apply
        var dlg1 = new ModbusReadConfigDialogViewModel(mbRead, tagCatalog);
        dlg1.SlaveId = 3;
        dlg1.StartAddress = 100;
        dlg1.PollIntervalMs = 500;
        if (mbRead.Pins.Count == 0) dlg1.AddPinCommand.Execute(null);
        mbRead.Pins[0].Label = "Temp";
        mbRead.Pins[0].TargetTag = vreg0;
        dlg1.Apply();

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(mbRead);
        vm.Nodes.Add(cmpNode);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inDi0.OutputConnectors[0], mbRead.EnableConnector));
        var pinConnBefore = mbRead.Pins[0].Connector!;
        vm.CompleteConnection((pinConnBefore, cmpNode.InputConnectors[0]));
        vm.CompleteConnection((cmpNode.OutputConnectors[0], actDo0.InputConnectors[0]));
        Assert.Equal(3, vm.Connections.Count);

        // Open dialog again, mutate, then Cancel -> must preserve SlaveId=3 and same Connector ref
        var dlg2 = new ModbusReadConfigDialogViewModel(mbRead, tagCatalog);
        dlg2.SlaveId = 9;
        mbRead.Pins[0].Label = "Mutated";
        dlg2.RollbackIfCancelled();

        Assert.Equal((byte)3, mbRead.SlaveId);
        Assert.Equal("Temp", mbRead.Pins[0].Label);
        Assert.Same(pinConnBefore, mbRead.Pins[0].Connector);
        Assert.Equal(3, vm.Connections.Count);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        Assert.Single(compileRes.Program!.ModbusMasterConfigs);
        Assert.Equal((byte)3, compileRes.Program.ModbusMasterConfigs[0].SlaveId);
        Assert.Equal((ushort)100, compileRes.Program.ModbusMasterConfigs[0].StartAddress);

        // User deletes wire into EN via Delete key -> connection removed cleanly
        var enConn = vm.Connections.Single(c => c.Target == mbRead.EnableConnector);
        vm.DeleteConnection(enConn);
        Assert.DoesNotContain(vm.Connections, c => c.Target == mbRead.EnableConnector);
    }

    [Fact]
    public void ModbusWrite_DirectRegisters_DialogApplyAndDeleteWire_PreservesConnectorsAndCompiles()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");

        var inDi0 = new InputNodeViewModel(di0);
        var inAi0 = new InputNodeViewModel(ai0);
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 5, mode: ModbusWriteMode.DirectRegisters);

        var dlg = new ModbusWriteConfigDialogViewModel(mbWrite, tagCatalog);
        dlg.StartAddress = 200;
        if (mbWrite.Pins.Count == 0) dlg.AddPinCommand.Execute(null);
        mbWrite.Pins[0].Label = "SP";
        mbWrite.Pins[0].TargetTag = ai0;
        dlg.Apply();

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(mbWrite);

        vm.CompleteConnection((inDi0.OutputConnectors[0], mbWrite.TrigConnector));
        var pinConn = mbWrite.Pins[0].Connector!;
        vm.CompleteConnection((inAi0.OutputConnectors[0], pinConn));

        // Re-open dialog, change SlaveId=7, Apply -> Pin connector ref must stay wired
        var dlg2 = new ModbusWriteConfigDialogViewModel(mbWrite, tagCatalog);
        dlg2.SlaveId = 7;
        dlg2.Apply();
        Assert.Same(pinConn, mbWrite.Pins[0].Connector);
        Assert.Contains(vm.Connections, c => c.Target == pinConn);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        Assert.Single(compileRes.Program!.ModbusMasterWriteConfigs);
        Assert.Equal((byte)7, compileRes.Program.ModbusMasterWriteConfigs[0].SlaveId);
        Assert.Equal((ushort)200, compileRes.Program.ModbusMasterWriteConfigs[0].StartAddress);

        var trigConn = vm.Connections.Single(c => c.Target == mbWrite.TrigConnector);
        vm.DeleteConnection(trigConn);
        Assert.DoesNotContain(vm.Connections, c => c.Target == mbWrite.TrigConnector);
    }

    [Fact]
    public void DirectWrite_DigitalOutput_CompilesAndDeletesWireCleanly()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var inDi0 = new InputNodeViewModel(di0);
        var dwNode = new DirectWriteNodeViewModel(DirectWriteTargetPin.Do0, DirectWriteMode.DigitalOutput);

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(dwNode);
        vm.CompleteConnection((inDi0.OutputConnectors[0], dwNode.TrigConnector));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        Assert.Single(compileRes.Program!.DirectWriteConfigs);
        Assert.Equal((ushort)di0.Index, compileRes.Program.DirectWriteConfigs[0].TrigTagIndex);

        var trigConn = vm.Connections.Single(c => c.Target == dwNode.TrigConnector);
        vm.DeleteConnection(trigConn);
        Assert.DoesNotContain(vm.Connections, c => c.Target == dwNode.TrigConnector);
    }

    [Fact]
    public async Task MqttSub_CompilesAndDeploysTo0x3400_AndDeletesWireCleanly()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var mqttSub = new MqttSubscribeNodeViewModel("factory/cmd");
        mqttSub.Pins.Add(new MqttPinBindingViewModel
        {
            Label = "pump",
            JsonPath = "pump",
            TargetTag = vflag0
        });
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(mqttSub);
        vm.Nodes.Add(actDo0);
        vm.CompleteConnection((mqttSub.ValidConnector, actDo0.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        Assert.Single(compileRes.Program!.MqttSubscriptionConfigs);

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await writer.DeployRulesAsync(1, rules, null, null, null, null, compileRes.Program.MqttSubscriptionConfigs.ToList(), System.Threading.CancellationToken.None);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Read back raw 0x3400 slot 0 registers
        var rawRegs = await fakeClient.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttSubscribeTableBaseAddress, 64);
        Assert.Equal(1, rawRegs[0] & 0x01); // Enabled bit
        Assert.Equal("factory/cmd", DecodeNullTerminatedAscii(rawRegs, 8, 32));

        var validConn = vm.Connections.Single(c => c.Source == mqttSub.ValidConnector);
        vm.DeleteConnection(validConn);
        Assert.Empty(vm.Connections);
    }

    [Fact]
    public void ProjectSaveLoad_RoundTripAllBlocks_PreservesHttpPeriodicFieldsAndOtherNodes()
    {
        var project = new ProjectModel
        {
            Metadata = new ProjectMetadata { ProjectName = "AuditRoundTrip", TargetDevice = "DTU Gateway" },
            Nodes = new List<ProjectNodeData>
            {
                new()
                {
                    Id = "http-1",
                    Type = "HttpClient",
                    HttpMethod = "PUT",
                    HttpUrl = "http://api.example.com/telemetry",
                    HttpHeaders = "Authorization: Bearer abc",
                    HttpTimeoutSec = 15,
                    HttpTriggerMode = "Periodic",
                    HttpIntervalSec = 12,
                    HttpPayloadMode = "JSON",
                    HttpFields = new List<MqttPayloadFieldData>
                    {
                        new() { Key = "temp", TagName = "AI0" }
                    }
                },
                new()
                {
                    Id = "timer-1",
                    Type = "Timer",
                    TimerMode = "CYCLE",
                    OnTimeMs = 1500,
                    OffTimeMs = 2500,
                    StartWithOn = false
                },
                new()
                {
                    Id = "math-1",
                    Type = "Math",
                    MathOperator = "Mul",
                    MathTypeMode = "ForceReal"
                }
            }
        };

        string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"synx_audit_{Guid.NewGuid():N}.synx");
        try
        {
            ProjectFileService.SaveProject(tempPath, project, allowEmptyOverwrite: true);
            var loaded = ProjectFileService.LoadProject(tempPath);

            Assert.Equal(3, loaded.Nodes.Count);
            var loadedHttp = loaded.Nodes.Single(n => n.Id == "http-1");
            Assert.Equal("PUT", loadedHttp.HttpMethod);
            Assert.Equal("http://api.example.com/telemetry", loadedHttp.HttpUrl);
            Assert.Equal("Periodic", loadedHttp.HttpTriggerMode);
            Assert.Equal((ushort)12, loadedHttp.HttpIntervalSec);
            Assert.Equal("JSON", loadedHttp.HttpPayloadMode);
            Assert.Single(loadedHttp.HttpFields);
            Assert.Equal("temp", loadedHttp.HttpFields[0].Key);

            var loadedTimer = loaded.Nodes.Single(n => n.Id == "timer-1");
            Assert.Equal("CYCLE", loadedTimer.TimerMode);
            Assert.Equal((uint)1500, loadedTimer.OnTimeMs);
            Assert.Equal((uint)2500, loadedTimer.OffTimeMs);
            Assert.False(loadedTimer.StartWithOn);

            var loadedMath = loaded.Nodes.Single(n => n.Id == "math-1");
            Assert.Equal("Mul", loadedMath.MathOperator);
            Assert.Equal("ForceReal", loadedMath.MathTypeMode);
        }
        finally
        {
            if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
            if (System.IO.File.Exists(tempPath + ".bak")) System.IO.File.Delete(tempPath + ".bak");
        }
    }
}
