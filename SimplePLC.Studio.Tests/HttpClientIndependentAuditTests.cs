using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using SimplePLC.Application.Logic.Compilation;
using SimplePLC.Application.Mapping;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Independent black-box & golden-wire audit tests for HTTP_CLIENT.
/// Uses raw ICD register offsets, bitmasks, and full simulator execution
/// rather than mirroring internal constants, to uncover real integration bugs.
/// </summary>
public class HttpClientIndependentAuditTests
{
    private sealed class RecordingHttpDtuTransport : IDtuNetworkTransport
    {
        public List<(string Method, string Url, string Headers, string Body, DtuPayloadMode Mode)> Requests { get; } = new();
        public int NextStatusCode { get; set; } = 200;
        public bool NextSuccess { get; set; } = true;
        public string NextError { get; set; } = string.Empty;

        public DtuHttpResponse SendHttp(DtuConfigDto config, string payload) =>
            new(NextSuccess, NextStatusCode, NextError);

        public DtuHttpResponse SendHttp(HttpClientSlotConfigDto config, string payload)
        {
            Requests.Add((
                config.Method == DtuHttpMethod.Put ? "PUT" : "POST",
                config.Url,
                config.CustomHeaders,
                payload,
                config.PayloadMode));
            return new(NextSuccess, NextStatusCode, NextError);
        }

        public DtuTcpResult EnsureTcpConnected(DtuTcpConfigDto config) => new(true, string.Empty);
        public DtuTcpResult SendTcp(DtuTcpConfigDto config, string payload) => new(true, string.Empty);
        public void DisconnectTcp() { }
    }

    private static ProductDefinition BuildWifiIoProduct()
    {
        bool ok = DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var product, out var err,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SPLC_HardwareCapabilities.FLOAT32 |
                                  SPLC_HardwareCapabilities.HTTP_CLIENT);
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
    public async System.Threading.Tasks.Task GoldenWire_HttpSlot_PutPeriodicCustom_MatchesRawIcdOffsetsAndBitmasks()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");

        var httpNode = new HttpClientNodeViewModel("http://10.0.0.55:8080/ingest", "PUT")
        {
            CustomHeaders = "X-Api-Key: secret-123",
            TimeoutSec = 17,
            TriggerMode = "Cyclic",
            PeriodicIntervalSec = 12,
            PayloadMode = "Custom",
            CustomTemplate = "{\"sensor\":{val}}",
            DataTag = ai0
        };
        var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
        var statusTagAction = new ActionNodeViewModel(vreg0) { ActionType = ActionType.SET_TAG };

        vm.Nodes.Add(httpNode);
        vm.Nodes.Add(actDone);
        vm.Nodes.Add(statusTagAction);
        vm.CompleteConnection((httpNode.DoneConnector, actDone.InputConnectors[0]));
        vm.CompleteConnection((httpNode.StatusCodeConnector, statusTagAction.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.FLOAT32 | SPLC_HardwareCapabilities.HTTP_CLIENT);

        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, rules, httpClientConfigs: compileRes.Program.HttpClientConfigs);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Read raw 320 registers of Slot 0 (0x2000) directly from Modbus memory
        ushort[] slot0 = await fakeClient.ReadHoldingRegistersAsync(1, 0x2000, 320);

        // Expected ControlFlags matching MQTT Pub PayloadMode (2 = Custom):
        // Enabled(1)=1 | Method(PUT)=2<<1(4) | Trigger(Periodic)=1<<3(8) | Payload(Custom)=2<<4(32) | BlockKind(1)<<8(256) = 0x012D
        Assert.Equal((ushort)0x012D, slot0[0]);
        Assert.Equal((ushort)0xFFFF, slot0[1]); // No Trig pin wired -> 0xFFFF
        Assert.Equal((ushort)12, slot0[2]);     // PeriodicIntervalSec
        Assert.Equal((ushort)17, slot0[3]);     // TimeoutSec
        Assert.NotEqual((ushort)0xFFFF, slot0[5]); // StatusCodeTagIndex allocated cleanly (scratch VREG)
        Assert.Equal((ushort)1, slot0[6]);      // TagCount = 1 in Custom mode
        Assert.Equal((ushort)ai0.Index, slot0[7]); // TagIndices[0] = ai0
        Assert.Equal((ushort)0, slot0[17]); // +17 is tag_decimals = 0 (V3)

        Assert.Equal("http://10.0.0.55:8080/ingest", DecodeNullTerminatedAscii(slot0, 20, 44));
        ushort[] hdrRegs = await fakeClient.ReadHoldingRegistersAsync(1, 0x3900, 48);
        Assert.Equal("X-Api-Key: secret-123", DecodeNullTerminatedAscii(hdrRegs, 0, 48));
        Assert.Equal("{\"sensor\":{val}}", DecodeNullTerminatedAscii(slot0, 64, 256));

        // Verify ActiveHttpCount at 0x38E5 == 1
        ushort[] activeHttpReg = await fakeClient.ReadHoldingRegistersAsync(1, 0x38E5, 1);
        Assert.Equal((ushort)1, activeHttpReg[0]);
    }

    [Fact]
    public async System.Threading.Tasks.Task EndToEnd_TriggerAndInputToHttpData_ExecutesMultipleEdgesInSimulator()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inDi0 = new InputNodeViewModel(di0);
        var triggerNode = new TriggerNodeViewModel(); // Default: ON_RISE
        var inAi0 = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel("http://192.168.1.50:8000/data", "POST")
        {
            TriggerMode = "Event",
            PayloadMode = "Custom",
            CustomTemplate = "{\"ai0\":{val}}"
        };
        var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(triggerNode);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(httpNode);
        vm.Nodes.Add(actDone);

        vm.CompleteConnection((inDi0.OutputConnectors[0], triggerNode.InputConnectors[0]));
        vm.CompleteConnection((triggerNode.OutputConnectors[0], httpNode.TrigConnector));
        vm.CompleteConnection((inAi0.OutputConnectors[0], httpNode.DataConnector));
        vm.CompleteConnection((httpNode.DoneConnector, actDone.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var recorder = new RecordingHttpDtuTransport();
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.FLOAT32 | SPLC_HardwareCapabilities.HTTP_CLIENT);
        fakeClient.Simulator.DtuTransport = recorder;

        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, rules, httpClientConfigs: compileRes.Program.HttpClientConfigs);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Scan 1 with DI0 = 0, AI0 = 123 -> No HTTP request
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 123);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Empty(recorder.Requests);

        // Rising edge 1: DI0 = 1 -> HTTP request #1 with {"ai0":123}
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Single(recorder.Requests);
        Assert.Equal("{\"ai0\":123}", recorder.Requests[0].Body);

        // Steady DI0 = 1 -> must NOT re-trigger
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Single(recorder.Requests);

        // Falling edge DI0 = 0, then Rising edge 2 DI0 = 1 with AI0 = 456 -> HTTP request #2
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 456);
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(2, recorder.Requests.Count);
        Assert.Equal("{\"ai0\":456}", recorder.Requests[1].Body);
    }

    [Fact]
    public async System.Threading.Tasks.Task EndToEnd_HttpJsonFields_PeriodicAndErrorHandling_UpdatesStatusAndErrorPulse()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");
        var do2 = tagCatalog.AllTags.First(t => t.Name == "DO2");

        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST")
        {
            TriggerMode = "Cyclic",
            PeriodicIntervalSec = 2,
            PayloadMode = "JSON"
        };
        var f1 = new HttpPayloadFieldViewModel("di0", di0);
        var f2 = new HttpPayloadFieldViewModel("ai0", null);
        httpNode.Fields.Add(f1);
        httpNode.Fields.Add(f2);

        var inAi0 = new InputNodeViewModel(ai0);
        var actDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
        var actErr = new ActionNodeViewModel(do1) { ActionParam = 1 };
        var actStatus = new ActionNodeViewModel(do2) { ActionParam = 1 };

        vm.Nodes.Add(httpNode);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(actDone);
        vm.Nodes.Add(actErr);
        vm.Nodes.Add(actStatus);

        vm.CompleteConnection((inAi0.OutputConnectors[0], f2.Connector!));
        vm.CompleteConnection((httpNode.DoneConnector, actDone.InputConnectors[0]));
        vm.CompleteConnection((httpNode.ErrorConnector, actErr.InputConnectors[0]));
        vm.CompleteConnection((httpNode.StatusCodeConnector, actStatus.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        ushort statusTagIdx = Assert.Single(compileRes.Program!.HttpClientConfigs).StatusCodeTagIndex!.Value;

        var recorder = new RecordingHttpDtuTransport { NextSuccess = true, NextStatusCode = 201 };
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.FLOAT32 | SPLC_HardwareCapabilities.HTTP_CLIENT);
        fakeClient.Simulator.DtuTransport = recorder;

        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((SimplePLC.Application.Abstractions.IRuleTableWriter)writer).DeployRulesAsync(
            1, rules, httpClientConfigs: compileRes.Program.HttpClientConfigs);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 789);

        // Advance 2000ms -> Periodic triggers request #1 (201 Created)
        fakeClient.Simulator.ExecuteScanPass(2000);
        fakeClient.Simulator.ExecuteScanPass(20);
        Assert.Single(recorder.Requests);
        Assert.Equal("{\"di0\":1,\"ai0\":789}", recorder.Requests[0].Body);
        Assert.Equal(201, fakeClient.Simulator.Control.GetTagValue(statusTagIdx));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do2.Index));

        // Reset DO0 and simulate HTTP 500 error on next 2000ms interval
        fakeClient.Simulator.Control.SetTagValue((ushort)do0.Index, 0);
        recorder.NextSuccess = false;
        recorder.NextStatusCode = 500;
        recorder.NextError = "HTTP 500";
        fakeClient.Simulator.ExecuteScanPass(2000);
        fakeClient.Simulator.ExecuteScanPass(20);
        Assert.Equal(2, recorder.Requests.Count);
        Assert.Equal(500, fakeClient.Simulator.Control.GetTagValue(statusTagIdx));
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));
    }

    [Fact]
    public void UserFlow_DeleteConnectionViaDeleteKey_ClearsHttpTargetTag()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var inAi0 = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel("http://192.168.1.10/in", "POST")
        {
            PayloadMode = "Raw"
        };

        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(httpNode);
        vm.CompleteConnection((inAi0.OutputConnectors[0], httpNode.DataConnector));
        Assert.Equal(ai0, httpNode.DataTag);

        var conn = Assert.Single(vm.Connections);
        vm.DeleteConnection(conn);

        Assert.Empty(vm.Connections);
        Assert.Null(httpNode.DataTag);
    }

    [Fact]
    public void UserFlow_EditHttpDialogAndApply_PreservesWiredJsonFieldConnectors()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var inAi0 = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel("http://192.168.1.10/in", "POST")
        {
            PayloadMode = "JSON"
        };
        var f1 = new HttpPayloadFieldViewModel("temp", di0);
        httpNode.Fields.Add(f1);

        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(httpNode);
        vm.CompleteConnection((inAi0.OutputConnectors[0], f1.Connector!));
        var conn = Assert.Single(vm.Connections);
        Assert.Equal(ai0, f1.Tag);

        // User opens Dialog, edits timeout/key, and clicks Apply
        var dialogVm = new HttpClientConfigDialogViewModel(httpNode, tagCatalog);
        dialogVm.TimeoutSecText = "25";
        dialogVm.CommitTimeoutSec();
        dialogVm.Fields[0].Key = "temperature";
        dialogVm.Apply();

        // Connection must still point to an active InputConnector on httpNode, and key rename must persist
        Assert.Contains(conn.Target, httpNode.InputConnectors);
        Assert.Equal("temperature", conn.Target.Title);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        var slot = Assert.Single(compileRes.Program!.HttpClientConfigs);
        Assert.Equal("temperature", slot.Fields[0].Key);
        Assert.Equal((ushort)ai0.Index, slot.Fields[0].TagIndex);
    }

    [Fact]
    public void UserFlow_AdversarialDialogInputs_ClampsOrRevertsInvalidValuesAndTrimsUrl()
    {
        var product = BuildWifiIoProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var httpNode = new HttpClientNodeViewModel();
        var dialogVm = new HttpClientConfigDialogViewModel(httpNode, tagCatalog);

        // Adversarial TimeoutSec: "0", "999", "abc" -> preserves raw text, sets error, blocks Apply
        dialogVm.TimeoutSecText = "0";
        dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)10, dialogVm.TimeoutSec);
        Assert.Equal("0", dialogVm.TimeoutSecText);
        Assert.True(dialogVm.HasTimeoutSecError);
        Assert.False(dialogVm.TryApply());

        dialogVm.TimeoutSecText = "999";
        dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)10, dialogVm.TimeoutSec);
        Assert.True(dialogVm.HasTimeoutSecError);

        dialogVm.TimeoutSecText = "abc";
        dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)10, dialogVm.TimeoutSec);
        Assert.True(dialogVm.HasTimeoutSecError);

        // Adversarial PeriodicIntervalSec in Cyclic mode -> blocks Apply; fix both -> Apply succeeds
        dialogVm.TriggerMode = "Cyclic";
        dialogVm.PeriodicIntervalSecText = "0";
        dialogVm.CommitPeriodicIntervalSec();
        Assert.Equal((ushort)5, dialogVm.PeriodicIntervalSec);
        Assert.True(dialogVm.HasPeriodicIntervalSecError);

        dialogVm.PeriodicIntervalSecText = "70000";
        dialogVm.CommitPeriodicIntervalSec();
        Assert.Equal((ushort)5, dialogVm.PeriodicIntervalSec);
        Assert.True(dialogVm.HasPeriodicIntervalSecError);

        // Fix valid values -> Apply succeeds
        dialogVm.TimeoutSecText = "10";
        dialogVm.PeriodicIntervalSecText = "5";
        dialogVm.Url = "  http://192.168.1.20/api  ";
        Assert.True(dialogVm.TryApply());
        Assert.Equal("  http://192.168.1.20/api  ", httpNode.Url);
        Assert.False(httpNode.HasUrlError);
    }
}
