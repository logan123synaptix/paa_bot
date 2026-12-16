using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Mapping;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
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
/// Deep independent audit tests targeting F6 Upload/Reconstruction,
/// Timer (CYCLE/TOF), Counter (CTD), Math (DIV-by-zero), Guard (Negate),
/// and WriteConflictValidator edge cases where bugs commonly hide.
/// </summary>
public class DeepBugAuditTests
{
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
                                  SPLC_HardwareCapabilities.MQTT_PUB |
                                  SPLC_HardwareCapabilities.MQTT_SUB |
                                  SPLC_HardwareCapabilities.MATH_ALU |
                                  SPLC_HardwareCapabilities.MODBUS_MASTER);
        Assert.True(ok, err);
        return product!;
    }

    [Fact]
    public async Task F6Upload_HttpPeriodic_TcpClient_MqttSub_ReconstructsAllPropertiesAndWires()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        // 1. HTTP_CLIENT Periodic PUT JsonFields
        var httpNode = new HttpClientNodeViewModel
        {
            Method = "PUT",
            Url = "http://api.test/v1",
            CustomHeaders = "X-Key: 1",
            TimeoutSec = 15,
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 12,
            PayloadMode = "JSON"
        };
        httpNode.Fields.Clear();
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp", Tag = ai0 });
        httpNode.SynchronizeConnectors();

        // 2. TCP_CLIENT wired DI0 -> Send
        var inDi0 = new InputNodeViewModel(di0);
        var trigNode = new TriggerNodeViewModel();
        var tcpNode = new TcpClientNodeViewModel
        {
            RemoteHost = "10.0.0.50",
            RemotePort = 9000,
            CustomTemplate = "{val}"
        };

        // 3. MQTT_SUB wired Valid -> Action(DO0)
        var mqttSub = new MqttSubscribeNodeViewModel("factory/cmd");
        mqttSub.Pins.Add(new MqttPinBindingViewModel
        {
            Label = "pump",
            JsonPath = "pump",
            TargetTag = vflag0
        });
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(httpNode);
        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(trigNode);
        vm.Nodes.Add(tcpNode);
        vm.Nodes.Add(mqttSub);
        vm.Nodes.Add(actDo0);

        vm.CompleteConnection((inDi0.OutputConnectors[0], trigNode.InputConnectors[0]));
        vm.CompleteConnection((trigNode.OutputConnectors[0], tcpNode.SendConnector));
        vm.CompleteConnection((mqttSub.ValidConnector, actDo0.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(
            1, rules,
            compileRes.Program.FunctionBlockTimers.ToList(),
            compileRes.Program.FunctionBlockCounters.ToList(),
            compileRes.Program.MqttTelemetryConfigs.ToList(),
            null,
            compileRes.Program.MqttSubscriptionConfigs.ToList(),
            compileRes.Program.ModbusMasterConfigs.ToList(),
            compileRes.Program.ModbusMasterWriteConfigs.ToList(),
            compileRes.Program.DirectWriteConfigs.ToList(),
            null, null, null,
            compileRes.Program.DtuConfig,
            null, null,
            CancellationToken.None, null,
            compileRes.Program.HttpClientConfigs.ToList(),
            compileRes.Program.TcpClientConfigs.ToList());
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Act: F6 Upload into a fresh LogicEditorViewModel
        var reader = new RuleTableReader(fakeClient);
        var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);
        var ruleTableVm = new RuleTableViewModel(tagCatalog);
        var domainTable = new RuleTable();
        for (int i = 0; i < fullConfig.Rules.Count; i++)
        {
            domainTable.AddRule(RuleMapper.ToDomain(fullConfig.Rules[i], (ushort)i, product));
        }
        ruleTableVm.LoadFromDomainRuleTable(domainTable);
        ruleTableVm.UpdateSubsystemsFromDevice(fullConfig);

        var uploadVm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        uploadVm.ReconstructFullGraphFromDevice(fullConfig, ruleTableVm.Rules);

        // Assert HTTP_CLIENT reconstructed accurately
        var upHttp = Assert.Single(uploadVm.Nodes.OfType<HttpClientNodeViewModel>());
        Assert.Equal("PUT", upHttp.Method);
        Assert.Equal("http://api.test/v1", upHttp.Url);
        Assert.Equal("Content-Type: application/json\nX-Key: 1", upHttp.CustomHeaders);
        Assert.Equal((ushort)15, upHttp.TimeoutSec);
        Assert.True(upHttp.TriggerMode is "Periodic" or "Cyclic", $"Unexpected TriggerMode: {upHttp.TriggerMode}");
        Assert.Equal((ushort)12, upHttp.PeriodicIntervalSec);
        Assert.Equal("JSON", upHttp.PayloadMode);
        Assert.Single(upHttp.Fields);
        Assert.Equal("temp", upHttp.Fields[0].Key);
        Assert.Equal("AI0", upHttp.Fields[0].Tag?.Name);

        // Assert TCP_CLIENT reconstructed accurately
        var upTcp = Assert.Single(uploadVm.Nodes.OfType<TcpClientNodeViewModel>());
        Assert.Equal("10.0.0.50", upTcp.RemoteHost);
        Assert.Equal((ushort)9000, upTcp.RemotePort);
        Assert.Contains(uploadVm.Connections, c => c.Target == upTcp.SendConnector);

        // Assert MQTT_SUB reconstructed accurately
        var upSub = Assert.Single(uploadVm.Nodes.OfType<MqttSubscribeNodeViewModel>());
        Assert.Equal("factory/cmd", upSub.Topic);
        Assert.Single(upSub.Pins);
        Assert.Equal("pump", upSub.Pins[0].JsonPath);
        Assert.Equal("VFLAG0", upSub.Pins[0].TargetTag?.Name);
    }

    [Fact]
    public async Task Timer_CycleStartWithOff_AndTof_ExecuteAccuratelyOnSimulator()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");

        // 1. CYCLE timer: StartWithOn = false, Off=300ms, On=200ms -> DO0
        var inDi0 = new InputNodeViewModel(di0);
        var cycleTimer = new TimerNodeViewModel("CYCLE", onTimeMs: 200, offTimeMs: 300, startWithOn: false);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        // 2. TOF timer: Preset=300ms -> DO1
        var inDi1 = new InputNodeViewModel(di1);
        var tofTimer = new TimerNodeViewModel("TOF", presetMs: 300);
        var actDo1 = new ActionNodeViewModel(do1) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(cycleTimer);
        vm.Nodes.Add(actDo0);
        vm.Nodes.Add(inDi1);
        vm.Nodes.Add(tofTimer);
        vm.Nodes.Add(actDo1);

        vm.CompleteConnection((inDi0.OutputConnectors[0], cycleTimer.InputConnectors[0]));
        vm.CompleteConnection((cycleTimer.OutputConnectors[0], actDo0.InputConnectors[0]));
        vm.CompleteConnection((inDi1.OutputConnectors[0], tofTimer.InputConnectors[0]));
        vm.CompleteConnection((tofTimer.OutputConnectors[0], actDo1.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList());
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Start CYCLE (StartWithOn=false -> starts OFF for 300ms) and TOF (DI1=1 -> DO1=1 immediately)
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(100);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));

        // Drop DI1=0 -> TOF must keep DO1=1 at 100ms and 200ms, then turn 0 at 300ms
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(100); // CYCLE=200ms, TOF-off=100ms
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));

        fakeClient.Simulator.ExecuteScanPass(100); // CYCLE=300ms (turns ON!), TOF-off=200ms
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));

        fakeClient.Simulator.ExecuteScanPass(100); // TOF-off=300ms (turns OFF!)
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));
    }

    [Fact]
    public async Task CounterCtd_MathDivByZero_AndGuardNegated_ExecuteSafelyOnSimulator()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var di2 = tagCatalog.AllTags.First(t => t.Name == "DI2");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = tagCatalog.AllTags.First(t => t.Name == "AI1");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");

        // 1. CTD Counter Preset=2 -> DO0
        var inDi0 = new InputNodeViewModel(di0);
        var ctd = new CounterNodeViewModel("CTD", cvTag: vreg0, presetValue: 2);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        // 2. Math DIV AI0 / AI1 -> VREG1 (safe when AI1=0)
        var inAi0 = new InputNodeViewModel(ai0);
        var inAi1 = new InputNodeViewModel(ai1);
        var mathDiv = new MathNodeViewModel(vreg1) { Operator = MathOperator.Div };

        // 3. Guard Negated: DI1 -> Trigger -> Guard(Negate=true, DI2) -> Action(DO1=1)
        var inDi1 = new InputNodeViewModel(di1);
        var trig = new TriggerNodeViewModel();
        var guard = new GuardNodeViewModel(di2) { Negate = true };
        var actDo1 = new ActionNodeViewModel(do1) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(ctd);
        vm.Nodes.Add(actDo0);
        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(inAi1);
        vm.Nodes.Add(mathDiv);
        vm.Nodes.Add(inDi1);
        vm.Nodes.Add(trig);
        vm.Nodes.Add(guard);
        vm.Nodes.Add(actDo1);

        vm.CompleteConnection((inDi0.OutputConnectors[0], ctd.InputConnectors[0]));
        vm.CompleteConnection((ctd.OutputConnectors[0], actDo0.InputConnectors[0]));
        vm.CompleteConnection((inAi0.OutputConnectors[0], mathDiv.InputConnectors[0]));
        vm.CompleteConnection((inAi1.OutputConnectors[0], mathDiv.InputConnectors[1]));
        vm.CompleteConnection((inDi1.OutputConnectors[0], trig.InputConnectors[0]));
        vm.CompleteConnection((trig.OutputConnectors[0], guard.InputConnectors[0]));
        vm.CompleteConnection((guard.OutputConnectors[0], actDo1.InputConnectors[0]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(1, compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList());
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        // Math DIV by zero (AI0=100, AI1=0) must not crash or produce garbage
        fakeClient.Simulator.Control.SetTagValue((ushort)ai0.Index, 100);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai1.Index, 0);
        fakeClient.Simulator.Control.SetTagValue((ushort)di2.Index, 1); // Guard negated -> blocks when DI2=1
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)vreg1.Index));
        Assert.Equal(0, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));

        // Now AI1=4 -> VREG1=25; DI2=0 and DI1 rises -> DO1=1
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 0);
        fakeClient.Simulator.Control.SetTagValue((ushort)di2.Index, 0);
        fakeClient.Simulator.Control.SetTagValue((ushort)ai1.Index, 4);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)di1.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(25, fakeClient.Simulator.Control.GetTagValue((ushort)vreg1.Index));
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do1.Index));

        // CTD Preset=2: 2 falling/rising pulses -> DO0=1
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 0);
        fakeClient.Simulator.ExecuteScanPass(50);
        fakeClient.Simulator.Control.SetTagValue((ushort)di0.Index, 1);
        fakeClient.Simulator.ExecuteScanPass(50);
        Assert.Equal(1, fakeClient.Simulator.Control.GetTagValue((ushort)do0.Index));
    }

    [Fact]
    public void ModbusReadAndWriteDialogs_AdversarialBadInputs_AutoRevertAndNormalizeOnLostFocus()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);

        // 1. ModbusReadConfigDialogViewModel
        var mbRead = new ModbusReadNodeViewModel();
        var readDlg = new ModbusReadConfigDialogViewModel(mbRead, tagCatalog);

        // Nominal
        readDlg.SlaveIdText = "12";
        readDlg.CommitSlaveId();
        Assert.Equal((byte)12, readDlg.SlaveId);
        Assert.Equal("12", readDlg.SlaveIdText);

        // Tolerant normalization ("100.0" -> "100", "250,0" -> "250")
        readDlg.StartAddressText = "100.0";
        readDlg.CommitStartAddress();
        Assert.Equal((ushort)100, readDlg.StartAddress);
        Assert.Equal("100", readDlg.StartAddressText);

        readDlg.TimeoutMsText = "250,0";
        readDlg.CommitTimeoutMs();
        Assert.Equal(250u, readDlg.TimeoutMs);
        Assert.Equal("250", readDlg.TimeoutMsText);

        // Adversarial ("25.5", "300", "0", "abc", "10" < 50) -> preserves raw text, sets error, blocks Apply
        readDlg.SlaveIdText = "25.5";
        readDlg.CommitSlaveId();
        Assert.Equal((byte)12, readDlg.SlaveId);
        Assert.Equal("25.5", readDlg.SlaveIdText);
        Assert.True(readDlg.HasSlaveIdError);
        Assert.False(readDlg.TryApply());

        readDlg.SlaveIdText = "300";
        readDlg.CommitSlaveId();
        Assert.Equal((byte)12, readDlg.SlaveId);
        Assert.Equal("300", readDlg.SlaveIdText);
        Assert.True(readDlg.HasSlaveIdError);

        readDlg.StartAddressText = "abc";
        readDlg.CommitStartAddress();
        Assert.Equal((ushort)100, readDlg.StartAddress);
        Assert.Equal("abc", readDlg.StartAddressText);
        Assert.True(readDlg.HasStartAddressError);

        readDlg.TimeoutMsText = "10";
        readDlg.CommitTimeoutMs();
        Assert.Equal(250u, readDlg.TimeoutMs);
        Assert.Equal("10", readDlg.TimeoutMsText);
        Assert.True(readDlg.HasTimeoutMsError);

        readDlg.PollIntervalMsText = "-5";
        readDlg.CommitPollIntervalMs();
        Assert.Equal("-5", readDlg.PollIntervalMsText);
        Assert.True(readDlg.HasPollIntervalMsError);
        Assert.False(readDlg.CanApply);

        // 2. ModbusWriteConfigDialogViewModel
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 5, mode: ModbusWriteMode.DirectRegisters);
        var writeDlg = new ModbusWriteConfigDialogViewModel(mbWrite, tagCatalog);

        writeDlg.SlaveIdText = "9.0";
        writeDlg.CommitSlaveId();
        Assert.Equal((byte)9, writeDlg.SlaveId);
        Assert.Equal("9", writeDlg.SlaveIdText);
        Assert.False(writeDlg.HasSlaveIdError);

        writeDlg.SlaveIdText = "0";
        writeDlg.CommitSlaveId();
        Assert.Equal((byte)9, writeDlg.SlaveId);
        Assert.Equal("0", writeDlg.SlaveIdText);
        Assert.True(writeDlg.HasSlaveIdError);
        Assert.False(writeDlg.TryApply());

        writeDlg.StartAddressText = "200,0";
        writeDlg.CommitStartAddress();
        Assert.Equal((ushort)200, writeDlg.StartAddress);
        Assert.Equal("200", writeDlg.StartAddressText);
        Assert.False(writeDlg.HasStartAddressError);

        writeDlg.CyclicIntervalMsText = "not-a-number";
        writeDlg.CommitCyclicIntervalMs();
        Assert.Equal("not-a-number", writeDlg.CyclicIntervalMsText);
        Assert.True(writeDlg.HasCyclicIntervalMsError);
        Assert.False(writeDlg.CanApply);
    }

    [Fact]
    public void NodeInspectorInvalidInput_BlocksRuleCompilerAndSetsNodeError_AndDynamicRevalidates()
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
        var counterNode = new CounterNodeViewModel("CTU", cvTag: vreg0, presetValue: 5);
        var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(counterNode);
        vm.Nodes.Add(actDo0);
        vm.CompleteConnection((inDi0.OutputConnectors[0], counterNode.InputConnectors[0]));
        vm.CompleteConnection((counterNode.OutputConnectors[0], actDo0.InputConnectors[0]));

        // User types "25.5" into Counter.PresetValueText -> preserves "25.5", sets red error, blocks Compile/Flash
        counterNode.PresetValueText = "25.5";
        Assert.Equal("25.5", counterNode.PresetValueText);
        Assert.True(counterNode.HasPresetValueError);
        Assert.True(counterNode.HasError);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var badRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.False(badRes.IsValid);
        Assert.Contains(badRes.Diagnostics, d => d.NodeId == counterNode.Id && d.IsHardAuthoringError);

        // User fixes to "5.0" -> normalizes to "5" on Commit, clears error, Compile succeeds
        counterNode.PresetValueText = "5.0";
        counterNode.CommitPresetValue();
        Assert.Equal("5", counterNode.PresetValueText);
        Assert.False(counterNode.HasPresetValueError);
        Assert.False(counterNode.HasError);

        var goodRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(goodRes.IsValid, string.Join("; ", goodRes.Diagnostics.Select(d => d.Message)));
    }

    [Fact]
    public void WriteConflict_TwoMqttSubSameTag_IsRejectedByCompiler()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");

        var mqttSub1 = new MqttSubscribeNodeViewModel("factory/cmd1");
        mqttSub1.Pins.Add(new MqttPinBindingViewModel
        {
            Label = "pump1",
            JsonPath = "pump1",
            TargetTag = vflag0
        });

        var mqttSub2 = new MqttSubscribeNodeViewModel("factory/cmd2");
        mqttSub2.Pins.Add(new MqttPinBindingViewModel
        {
            Label = "pump2",
            JsonPath = "pump2",
            TargetTag = vflag0
        });

        vm.Nodes.Add(mqttSub1);
        vm.Nodes.Add(mqttSub2);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.False(compileRes.IsValid);
        Assert.NotEmpty(compileRes.Diagnostics);
    }

    [Fact]
    public void CapabilityGating_WithoutHttpOrMath_CompilerRejectsClearly()
    {
        bool ok = DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 1, 1, 50, 62,
            new ProductResourceProfile(4, 4, 2, 16, 16, 16, 4),
            out var basicProduct, out var err,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC);
        Assert.True(ok, err);

        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(basicProduct!);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var mathNode = new MathNodeViewModel(vreg0);
        vm.Nodes.Add(mathNode);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, basicProduct!);
        Assert.False(compileRes.IsValid);
        Assert.NotEmpty(compileRes.Diagnostics);
    }

    [Fact]
    public void UndoRedo_DeleteConnectionAndDeleteNode_RestoresWiresAndTagsAccurately()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var inAi0 = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel { PayloadMode = "JSON" };
        httpNode.Fields.Clear();
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp" });
        httpNode.SynchronizeConnectors();

        vm.Nodes.Add(inAi0);
        vm.Nodes.Add(httpNode);
        vm.CompleteConnection((inAi0.OutputConnectors[0], httpNode.Fields[0].Connector!));

        Assert.Single(vm.Connections);
        Assert.Equal(ai0, httpNode.Fields[0].Tag);

        // Delete wire via DeleteConnection -> Undo -> Redo
        vm.DeleteConnection(vm.Connections.Single());
        Assert.Empty(vm.Connections);
        Assert.Null(httpNode.Fields[0].Tag);

        vm.Undo();
        Assert.Single(vm.Connections);
        Assert.Equal("AI0", vm.Nodes.OfType<HttpClientNodeViewModel>().Single().Fields[0].Tag?.Name);

        vm.Redo();
        Assert.Empty(vm.Connections);
        Assert.Null(vm.Nodes.OfType<HttpClientNodeViewModel>().Single().Fields[0].Tag);
    }

    [Fact]
    public void Duplicate_HttpClientNode_DeepClonesAllSettingsAndFieldsIndependently()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var httpNode = new HttpClientNodeViewModel
        {
            Method = "PUT",
            Url = "http://api.test/dup",
            CustomHeaders = "X-Test: 1",
            TimeoutSec = 18,
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 25,
            PayloadMode = "JSON"
        };
        httpNode.Fields.Clear();
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp", Tag = ai0 });
        httpNode.SynchronizeConnectors();

        vm.Nodes.Add(httpNode);
        vm.SelectedNode = httpNode;
        vm.Duplicate();

        var httpNodes = vm.Nodes.OfType<HttpClientNodeViewModel>().ToList();
        Assert.Equal(2, httpNodes.Count);
        var clone = httpNodes[1];
        Assert.Equal("PUT", clone.Method);
        Assert.Equal("http://api.test/dup", clone.Url);
        Assert.Equal("X-Test: 1", clone.CustomHeaders);
        Assert.Equal((ushort)18, clone.TimeoutSec);
        Assert.True(clone.TriggerMode is "Periodic" or "Cyclic", $"Clone TriggerMode was {clone.TriggerMode}");
        Assert.Equal((ushort)25, clone.PeriodicIntervalSec);
        Assert.Equal("JSON", clone.PayloadMode);
        Assert.Single(clone.Fields);
        Assert.Equal("temp", clone.Fields[0].Key);
        Assert.Equal("AI0", clone.Fields[0].Tag?.Name);

        // Mutate clone -> must NOT mutate original
        clone.Url = "http://changed.local";
        clone.Fields[0].Key = "mutated";
        Assert.Equal("http://api.test/dup", httpNode.Url);
        Assert.Equal("temp", httpNode.Fields[0].Key);
    }

    [Fact]
    public async Task MixedOutboundSlots_MqttPubAndHttpClient_DeployAndF6UploadWithoutMixing()
    {
        var product = BuildFullDtuProduct();
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");

        var mqttPub = new MqttPublishNodeViewModel()
        {
            Topic = "factory/pub",
            PublishMode = "Event",
            PayloadMode = "JSON"
        };
        mqttPub.Fields.Clear();
        mqttPub.Fields.Add(new MqttPayloadFieldViewModel { Key = "ai0", Tag = ai0 });
        mqttPub.SynchronizeConnectors();

        var inDi0 = new InputNodeViewModel(di0);
        var trig = new TriggerNodeViewModel();
        vm.Nodes.Add(inDi0);
        vm.Nodes.Add(trig);
        vm.Nodes.Add(mqttPub);
        vm.CompleteConnection((inDi0.OutputConnectors[0], trig.InputConnectors[0]));
        vm.CompleteConnection((trig.OutputConnectors[0], mqttPub.TriggerConnector));

        var httpNode = new HttpClientNodeViewModel
        {
            Method = "POST",
            Url = "http://192.168.1.50/hook",
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 10,
            PayloadMode = "JSON"
        };
        httpNode.Fields.Clear();
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "val", Tag = ai0 });
        httpNode.SynchronizeConnectors();
        vm.Nodes.Add(httpNode);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(vm.Nodes, vm.Connections, tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        var writer = new RuleTableWriter(fakeClient);
        var rules = compileRes.Program!.Rules.Select(RuleMapper.ToDto).ToList();
        var deployRes = await ((IRuleTableWriter)writer).DeployRulesAsync(
            1, rules,
            compileRes.Program.FunctionBlockTimers.ToList(),
            compileRes.Program.FunctionBlockCounters.ToList(),
            compileRes.Program.MqttTelemetryConfigs.ToList(),
            null,
            compileRes.Program.MqttSubscriptionConfigs.ToList(),
            compileRes.Program.ModbusMasterConfigs.ToList(),
            compileRes.Program.ModbusMasterWriteConfigs.ToList(),
            compileRes.Program.DirectWriteConfigs.ToList(),
            null, null, null, null, null, null,
            CancellationToken.None, null,
            compileRes.Program.HttpClientConfigs.ToList(),
            compileRes.Program.TcpClientConfigs.ToList());
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        var reader = new RuleTableReader(fakeClient);
        var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);
        Assert.Single(fullConfig.MqttTelemetries);
        Assert.Single(fullConfig.HttpClientConfigs);
        Assert.Equal("factory/pub", fullConfig.MqttTelemetries[0].Topic);
        Assert.Equal("http://192.168.1.50/hook", fullConfig.HttpClientConfigs[0].Url);
    }

    private sealed class ErrFlashStubModbusClient : IModbusClient
    {
        public bool IsConnected => true;
        public event EventHandler<bool>? ConnectionStateChanged { add { } remove { } }
        public Task ConnectAsync(string portName, int baudRate = 115200, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public Task<ushort[]> ReadHoldingRegistersAsync(byte slaveId, ushort startAddress, ushort quantity, CancellationToken cancellationToken = default)
        {
            // WireProfile at 0x0020 -> V3
            if (startAddress == 0x0020)
                return Task.FromResult(new ushort[] { 3 });
            // Device caps at 0x0A08 (32-bit BE word order: 0x00011FB3)
            if (startAddress == 0x0A08 && quantity == 2)
                return Task.FromResult(new ushort[] { 0x0001, 0x1FB3 });
            // Global commit status at 0x38E1..0x38E2 -> Status=2 (SUCCESS), ErrorCode=7 (ERR_FLASH)
            if (startAddress == SimplePLC.Protocol.Constants.ModbusRegisterMap.MqttGlobalCommitStatusAddress && quantity == 2)
                return Task.FromResult(new ushort[] { 2, 7 });
            // ConfigStatus at 0x9000..0x9001 -> Status=3 (APPLIED), ErrorCode=0
            if (startAddress == SimplePLC.Protocol.Constants.ModbusRegisterMap.ConfigStatusAddress && quantity == 2)
                return Task.FromResult(new ushort[] { 3, 0 });
            // RuleTableVersion at 0x0024
            if (startAddress == 0x0024)
                return Task.FromResult(new ushort[] { 1 });
            return Task.FromResult(new ushort[quantity]);
        }
        public Task WriteSingleRegisterAsync(byte slaveId, ushort address, ushort value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task WriteMultipleRegistersAsync(byte slaveId, ushort startAddress, ReadOnlyMemory<ushort> values, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task RuleTableWriter_GlobalCommitStatus2WithErrorCode7Flash_SurfacesErrFlashFailure()
    {
        var stub = new ErrFlashStubModbusClient();
        var writer = new RuleTableWriter(stub);
        var httpSlot = new HttpClientSlotConfigDto
        {
            Enabled = true,
            Method = DtuHttpMethod.Post,
            Url = "http://192.168.1.50/test",
            TimeoutSec = 10
        };

        var res = await ((IRuleTableWriter)writer).DeployRulesAsync(
            1,
            Array.Empty<RuleRecordDto>(),
            null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            CancellationToken.None, null,
            new List<HttpClientSlotConfigDto> { httpSlot },
            null);

        Assert.False(res.IsSuccess);
        Assert.Contains("ERR_FLASH", res.ErrorMessage);
    }

    [Fact]
    public void NodeInputError_OnValidGraph_ImmediatelyTransitionsAutoSyncToInvalidAndClearsProgram()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inp = new InputNodeViewModel(di0);
        var counter = new CounterNodeViewModel("CTU", cvTag: vreg0, presetValue: 10);
        var act = new ActionNodeViewModel(do0) { ActionParam = 1 };

        vm.Nodes.Add(inp);
        vm.Nodes.Add(counter);
        vm.Nodes.Add(act);
        vm.CompleteConnection((inp.OutputConnectors[0], counter.InputConnectors[0]));
        vm.CompleteConnection((counter.OutputConnectors[0], act.InputConnectors[0]));

        vm.SelectedNode = counter;
        vm.CompileAndSaveRules(isAutoSync: true);
        Assert.Equal(CompileState.Valid, vm.CompileState);
        Assert.NotNull(vm.CurrentProgram);

        // Adversarial invalid input without changing committed PresetValue -> must immediately turn Invalid and clear CurrentProgram
        counter.PresetValueText = "12.2";
        Assert.True(counter.HasPresetValueError);
        Assert.True(counter.HasInputValidationError);
        Assert.Equal(CompileState.Invalid, vm.CompileState);
        Assert.Null(vm.CurrentProgram);
        Assert.False(string.IsNullOrWhiteSpace(vm.SaveStatusDetail));

        // Fixing input restores Valid and replaces SaveStatusDetail with valid compile summary (no stale error text)
        counter.PresetValueText = "12";
        Assert.False(counter.HasPresetValueError);
        Assert.Equal(CompileState.Valid, vm.CompileState);
        Assert.NotNull(vm.CurrentProgram);
        Assert.DoesNotContain("integer", vm.SaveStatusDetail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RuleErrors_WriteConflictAndHttpUrlInvalid_ImmediatelyTransitionAutoSyncToInvalid()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inp0 = new InputNodeViewModel(di0);
        var timer0 = new TimerNodeViewModel("TON", presetMs: 1000);
        var act0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

        var inp1 = new InputNodeViewModel(di1);
        var trig1 = new TriggerNodeViewModel() { TriggerType = TriggerType.ON_RISE };
        var act1 = new ActionNodeViewModel(do0) { ActionParam = 0 }; // Write conflict with Timer exclusive output on DO0

        vm.Nodes.Add(inp0);
        vm.Nodes.Add(timer0);
        vm.Nodes.Add(act0);
        vm.Nodes.Add(inp1);
        vm.Nodes.Add(trig1);
        vm.Nodes.Add(act1);

        vm.CompleteConnection((inp0.OutputConnectors[0], timer0.InputConnectors[0]));
        vm.CompleteConnection((timer0.OutputConnectors[0], act0.InputConnectors[0]));
        vm.CompleteConnection((inp1.OutputConnectors[0], trig1.InputConnectors[0]));
        vm.CompleteConnection((trig1.OutputConnectors[0], act1.InputConnectors[0]));

        vm.CompileAndSaveRules(isAutoSync: true);
        Assert.Equal(CompileState.Invalid, vm.CompileState);
        Assert.Null(vm.CurrentProgram);
        Assert.NotEmpty(vm.Diagnostics);

        // Also verify invalid HTTP URL turns AutoSync to Invalid even if unconnected
        vm.Nodes.Clear();
        vm.Connections.Clear();
        var badHttp = new HttpClientNodeViewModel("ftp://invalid-scheme", "POST");
        vm.Nodes.Add(badHttp);
        vm.CompileAndSaveRules(isAutoSync: true);
        Assert.Equal(CompileState.Invalid, vm.CompileState);
        Assert.Null(vm.CurrentProgram);
    }

    [Fact]
    public void NotCompiledState_DisplaysNeutralSlateInsteadOfInvalidRed()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.CompileState = CompileState.NotCompiled;

        Assert.NotEqual("#B91C1C", vm.CompileStateColor);
        Assert.NotEqual("#FEE2E2", vm.CompileStateBackground);
        Assert.Equal("#475569", vm.CompileStateColor);
        Assert.Equal("#F8FAFC", vm.CompileStateBackground);
        Assert.NotEqual(LocalizationService.Tr("CompileStateInvalid"), vm.CompileStateDisplay);
    }

    [Fact]
    public void TimerNode_InvalidDurations_KeepRawTextSetErrorAndTurnAutoSyncInvalid()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var timer = new TimerNodeViewModel("TON", presetMs: 3000);
        vm.Nodes.Add(timer);
        vm.SelectedNode = timer;

        timer.DurationValueText = "ee";
        Assert.Equal("ee", timer.DurationValueText);
        Assert.True(timer.HasDurationValueError);
        Assert.True(timer.HasError);
        Assert.Equal(CompileState.Invalid, vm.CompileState);
        Assert.Null(vm.CurrentProgram);

        // Switch to CYCLE mode and test T_ON = "a", T_OFF = "fdgft"
        timer.TimerMode = "CYCLE";
        timer.OnDurationValueText = "a";
        timer.OffDurationValueText = "fdgft";
        Assert.Equal("a", timer.OnDurationValueText);
        Assert.Equal("fdgft", timer.OffDurationValueText);
        Assert.True(timer.HasOnDurationValueError);
        Assert.True(timer.HasOffDurationValueError);
        Assert.Equal(CompileState.Invalid, vm.CompileState);

        // Fix with tolerant decimals and commit -> normalizes and clears errors
        timer.OnDurationValueText = "2.0";
        timer.OffDurationValueText = "1.5";
        timer.CommitOnDurationValue();
        timer.CommitOffDurationValue();
        Assert.Equal("2", timer.OnDurationValueText);
        Assert.Equal("1.5", timer.OffDurationValueText);
        Assert.False(timer.HasOnDurationValueError);
        Assert.False(timer.HasOffDurationValueError);
        Assert.False(timer.HasInputValidationError);
    }

    [Fact]
    public void TriggerTimeWindowAndScaleCalib_InvalidInputs_KeepRawTextAndTurnInvalid()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        vm.Nodes.Clear();
        vm.Connections.Clear();

        var trig = new TriggerNodeViewModel { TriggerType = TriggerType.TIME_WINDOW };
        vm.Nodes.Add(trig);
        vm.SelectedNode = trig;

        trig.TimeStartHourText = "25";
        Assert.Equal("25", trig.TimeStartHourText);
        Assert.True(trig.HasTimeStartHourError);
        Assert.True(trig.HasInputValidationError);
        Assert.Equal(CompileState.Invalid, vm.CompileState);

        var scale = new ScaleNodeViewModel();
        vm.Nodes.Add(scale);
        vm.SelectedNode = scale;

        scale.CalibX1Text = "bad";
        Assert.Equal("bad", scale.CalibX1Text);
        Assert.True(scale.HasCalibX1Error);
        Assert.True(scale.HasInputValidationError);
        Assert.Equal(CompileState.Invalid, vm.CompileState);

        // Equal X1 == X2 -> division by zero defense
        scale.CalibX1Text = "100";
        scale.CalibX2Text = "100";
        Assert.True(scale.HasCalibX2Error);
        Assert.False(string.IsNullOrWhiteSpace(scale.CalibErrorMessage));
    }

    [Fact]
    public void ModbusReadWriteAndPortConfig_RemainingNumericFields_EnforceKeepRawAndBlockApply()
    {
        var tagCatalog = new TagCatalogViewModel();
        var readNode = new ModbusReadNodeViewModel();
        var readVm = new ModbusReadConfigDialogViewModel(readNode, tagCatalog);

        readVm.RegCountText = "999";
        Assert.Equal("999", readVm.RegCountText);
        Assert.True(readVm.HasRegCountError);
        Assert.False(readVm.CanApply);

        readVm.RegCountText = "2";
        readVm.CommitRegCount();
        Assert.False(readVm.HasRegCountError);

        readVm.AddPin();
        readNode.Pins[0].RegOffsetText = "abc";
        Assert.Equal("abc", readNode.Pins[0].RegOffsetText);
        Assert.True(readNode.Pins[0].HasRegOffsetError);
        Assert.False(readVm.CanApply);

        var writeNode = new ModbusWriteNodeViewModel();
        var writeVm = new ModbusWriteConfigDialogViewModel(writeNode, tagCatalog);
        writeVm.WriteMode = SimplePLC.Protocol.Enums.ModbusWriteMode.ChannelIndexed;
        writeVm.BaseAddressCommandText = "ZZZZ";
        Assert.Equal("ZZZZ", writeVm.BaseAddressCommandText);
        Assert.True(writeVm.HasBaseAddressCommandError);
        Assert.False(writeVm.CanApply);

        var portItem = new ModbusPortItemViewModel(new ModbusPortConfigModel(), tagCatalog);
        portItem.Role = "Master";
        portItem.ResponseTimeoutMsText = "10";
        Assert.Equal("10", portItem.ResponseTimeoutMsText);
        Assert.True(portItem.HasResponseTimeoutMsError);
        Assert.True(portItem.HasPortValidationError);

        var ch = new ModbusMasterChannelItemViewModel();
        ch.ScaleText = "bad";
        ch.CommitScaleText();
        Assert.Equal("bad", ch.ScaleText);
        Assert.True(ch.HasScaleError);
        Assert.True(ch.HasChannelValidationError);
    }

    [Fact]
    public void ComparatorNode_UnboundTagDecimalThreshold_PreservesVisualTruthAndRevalidatesOnIntTag()
    {
        var tagCatalog = new TagCatalogViewModel();
        var cmp = new ComparatorNodeViewModel();
        cmp.ThresholdLoText = "35.3";

        Assert.Equal("35.3", cmp.ThresholdLoText);
        Assert.Equal("IN > 35.3", cmp.FormulaExpression);
        Assert.False(cmp.HasThresholdLoError);

        // Selecting an INT tag preserves "35.3" and flags red error instead of rounding/overwriting
        var intTag = new TagModel { Name = "VREG0", Kind = TagKind.VirtualRegister, Index = 0, DataType = TagDataType.Int32 };
        cmp.InputTag = intTag;
        Assert.Equal("35.3", cmp.ThresholdLoText);
        Assert.True(cmp.HasThresholdLoError);
        Assert.True(cmp.HasError);

        // Also verify ActionNode preserves decimal text & flags red error when switching Float32 -> Int32
        var floatTag = new TagModel { Name = "VREG_F", Kind = TagKind.VirtualRegister, Index = 1, DataType = TagDataType.Float32 };
        var action = new ActionNodeViewModel(floatTag);
        action.ActionParamText = "45.25";
        Assert.False(action.HasActionParamError);
        action.TargetTag = intTag;
        Assert.Equal("45.25", action.ActionParamText);
        Assert.True(action.HasActionParamError);
        Assert.True(action.HasError);
    }

    [Fact]
    public void BlockProtocolLimits_ShrinkTest_EnforcesTighterThanDefaultLimitsAcrossCompilerValidatorsAndDialogs()
    {
        var tightLimits = new BlockProtocolLimits
        {
            MaxTimers = 2,
            MaxCounters = 2,
            MaxDirectWriteBlocks = 2,
            MaxModbusReadBlocks = 2,
            MaxModbusWriteBlocks = 2,
            MaxOutboundSlots = 3,
            MaxMqttSubBlocks = 2,
            MaxModbusPinsPerBlock = 2,
            MaxMqttSubPinsPerBlock = 2,
            MaxMqttPubTagsPerBlock = 3,
            MaxHttpFieldsPerSlot = 3,
            HttpUrlMaxChars = 60,
            HttpHeadersMaxChars = 40,
            HttpBodyMaxChars = 50
        };

        var product = DeviceProfileBuilder.Build(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 3, 12, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.MODBUS_MASTER |
            SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.FLOAT32,
            physicalRs485PortCount: 2,
            blockLimits: tightLimits);

        // 1. Domain validators must reject values that would have passed default 127/16/8
        string url70 = "http://" + new string('a', 63); // 70 chars (> 60 tight, < 127 default)
        Assert.False(SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpUrl(url70, out _, tightLimits.HttpUrlMaxChars));

        Assert.False(SimplePLC.Application.Logic.Compilation.CommunicationCapacityPolicy.Validate(
            mqttPubCount: 2, httpClientCount: 2, mqttSubCount: 1,
            diagnostics: null,
            maxOutboundSlots: tightLimits.MaxOutboundSlots,
            maxSubBlocks: tightLimits.MaxMqttSubBlocks));

        // 2. Studio RuleCompiler must reject 4 outbound blocks (> 3 tight, < 16 default) and 3 pins (> 2 tight, < 4 default)
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        Assert.Equal(tightLimits, tagCatalog.CurrentProduct.BlockLimits);

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var nodes = new List<GraphNodeViewModel>
        {
            new HttpClientNodeViewModel("http://a.com/1", "POST"),
            new HttpClientNodeViewModel("http://a.com/2", "POST"),
            new HttpClientNodeViewModel("http://a.com/3", "POST"),
            new HttpClientNodeViewModel("http://a.com/4", "POST")
        };
        var res = compiler.Compile(nodes, Array.Empty<ConnectionViewModel>(), tagCatalog, product);
        Assert.False(res.IsValid);
        Assert.Contains(res.Diagnostics, d => d.IsHardAuthoringError && d.Message.Contains("3"));

        // 3. ModbusReadConfigDialogViewModel must enforce MaxModbusPinsPerBlock = 2 (< 4 default)
        var mbRead = new ModbusReadNodeViewModel();
        var mbVm = new ModbusReadConfigDialogViewModel(mbRead, tagCatalog, product: product);
        mbVm.AddPin();
        mbVm.AddPin();
        mbVm.AddPin(); // 3rd pin must be blocked
        Assert.Equal(2, mbRead.Pins.Count);
    }

    [Fact]
    public void BlockProtocolLimits_ExpandTest_Allows511Body20Outbound6PinsAndUpdatesAiPrompt()
    {
        var expandedLimits = new BlockProtocolLimits
        {
            MaxOutboundSlots = 20,
            MaxMqttSubBlocks = 12,
            MaxModbusReadBlocks = 6,
            MaxModbusPinsPerBlock = 6,
            MaxMqttSubPinsPerBlock = 6,
            MaxHttpFieldsPerSlot = 10,
            HttpUrlMaxChars = 200,
            HttpHeadersMaxChars = 200,
            HttpBodyMaxChars = 511
        };

        var product = DeviceProfileBuilder.Build(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.MODBUS_MASTER |
            SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.MQTT_SUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.FLOAT32,
            physicalRs485PortCount: 2,
            blockLimits: expandedLimits);

        // 1. HttpClientConfigDialogViewModel with 300-char body (> 127 default, <= 511 expanded)
        var tagCatalog = new TagCatalogViewModel();
        tagCatalog.SyncWithProductDefinition(product);
        var httpNode = new HttpClientNodeViewModel("http://example.com/api", "POST")
        {
            PayloadMode = "Custom",
            CustomTemplate = "{\"msg\":\"" + new string('x', 280) + "\"}"
        };
        var httpVm = new HttpClientConfigDialogViewModel(httpNode, tagCatalog, product: product);
        Assert.Equal(511, httpVm.MaxBodyChars);
        Assert.EndsWith("/511", httpVm.BodyCounterText);

        // 2. Studio RuleCompiler must accept 18 Outbound slots (> 16 default, <= 20 expanded) & 300-byte CustomTemplate
        var nodes = new List<GraphNodeViewModel> { httpNode };
        for (int i = 0; i < 17; i++)
        {
            nodes.Add(new HttpClientNodeViewModel($"http://example.com/{i}", "POST"));
        }
        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(nodes, Array.Empty<ConnectionViewModel>(), tagCatalog, product);
        Assert.True(compileRes.IsValid, string.Join(" | ", compileRes.Diagnostics.Select(d => d.Message)));

        // 3. ModbusRead allows 6 pins (> 4 default)
        var mbRead = new ModbusReadNodeViewModel();
        var mbVm = new ModbusReadConfigDialogViewModel(mbRead, tagCatalog, product: product);
        for (int i = 0; i < 8; i++) mbVm.AddPin();
        Assert.Equal(6, mbRead.Pins.Count);

        // 4. AiPromptBuilder emits expanded limits (511, 20) instead of hardcoded 128/16
        string kernelEn = SimplePLC.Studio.Services.AiPromptBuilder.BuildCompactKernel(isEnglish: true, blockLimits: expandedLimits);
        Assert.Contains("template<=511", kernelEn);
        Assert.Contains("<=20 slots", kernelEn);
    }

    [Fact]
    public async Task ShiftedV4Layout_DeployAndUploadF6_SucceedsWithoutTouchingV3Addresses()
    {
        // Shifted V4 layout where every dynamic region is moved away from V3 addresses
        var v4Layout = new WireBlockLayout
        {
            LayoutSignature32 = 0x56345F31,
            ModbusRead = new WireBlockRegion(0x1000, Count: 4, Stride: 64, MaxPins: 4, HeaderRegs: 16, PinRegs: 12),
            ModbusWrite = new WireBlockRegion(0x1200, Count: 4, Stride: 64, MaxPins: 4, HeaderRegs: 16, PinRegs: 12),
            DirectWrite = new WireBlockRegion(0x1400, Count: 8, Stride: 16, MaxPins: 0, HeaderRegs: 16, PinRegs: 0),
            Wifi = new WireBlockRegion(0x1500, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0),
            Rs485Ports = new WireBlockRegion(0x1600, Count: 4, Stride: 16, MaxPins: 0, HeaderRegs: 16, PinRegs: 0),
            DtuTcp = new WireBlockRegion(0x1700, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0),
            DtuRouting = new WireBlockRegion(0x1740, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0),
            Outbound = new WireBlockRegion(0x2000, Count: 4, Stride: 512, MaxPins: 8, HeaderRegs: 64, PinRegs: 0),
            MqttSubscribe = new WireBlockRegion(0x3C00, Count: 4, Stride: 128, MaxPins: 4, HeaderRegs: 24, PinRegs: 16),
            MqttCommit = new WireBlockRegion(0x3CE0, Count: 1, Stride: 6, MaxPins: 0, HeaderRegs: 6, PinRegs: 0),
            MqttBroker = new WireBlockRegion(0x3D00, Count: 1, Stride: 96, MaxPins: 0, HeaderRegs: 96, PinRegs: 0),
            MqttWill = new WireBlockRegion(0x3D60, Count: 1, Stride: 32, MaxPins: 0, HeaderRegs: 32, PinRegs: 0),
            TcpClient = new WireBlockRegion(0x3E00, Count: 4, Stride: 160, MaxPins: 0, HeaderRegs: 160, PinRegs: 0)
        };
        var v4Limits = new BlockProtocolLimits
        {
            MaxOutboundSlots = 4,
            HttpBodyMaxChars = 511,
            MaxMqttSubBlocks = 4
        };

        var sim = new SimplePLC.Infrastructure.Simulator.McuReferenceSimulator(
            SimplePLC.Protocol.Constants.ModbusRegisterMap.WireProfileV3,
            v4Layout,
            v4Limits);
        var client = new SimplePLC.Infrastructure.Transport.FakeModbusClient(sim, isConnected: true)
        {
            EnableBackgroundScan = false
        };

        var writer = new SimplePLC.Infrastructure.Devices.RuleTableWriter(client);
        var reader = new SimplePLC.Infrastructure.Devices.RuleTableReader(client);
        var wifiClient = new SimplePLC.Infrastructure.Devices.WifiClient(client);

        // 300-char custom HTTP body (> 127 default, fits in stride=512 & HttpBodyMaxChars=511)
        string longBody = "{\"data\":\"" + new string('A', 289) + "\"}";
        Assert.Equal(300, longBody.Length);

        var httpSlot = new HttpClientSlotConfigDto
        {
            Enabled = true,
            BlockIndex = 0,
            Method = SimplePLC.Protocol.Enums.DtuHttpMethod.Post,
            TriggerMode = SimplePLC.Protocol.Enums.DtuHttpTriggerMode.Periodic,
            PeriodicIntervalSec = 5,
            TimeoutSec = 10,
            PayloadMode = SimplePLC.Protocol.Enums.DtuPayloadMode.Custom,
            Url = "http://192.168.1.100:8080/v4",
            CustomHeaders = "Content-Type: application/json",
            CustomTemplate = longBody
        };
        var mbWrite = new ModbusMasterWriteConfigDto
        {
            Enabled = true,
            BlockIndex = 0,
            PortIndex = 0,
            SlaveId = 1,
            FunctionCode = SimplePLC.Protocol.Enums.ModbusMasterWriteFunctionCode.WriteMultipleRegisters,
            StartAddress = 100,
            PointCount = 1,
            WriteMode = SimplePLC.Protocol.Enums.ModbusWriteMode.DirectRegisters
        };
        var pulseOut = new DirectWriteConfigDto
        {
            Id = "dw0",
            TargetPin = SimplePLC.Protocol.Enums.DirectWriteTargetPin.Do0,
            Mode = SimplePLC.Protocol.Enums.DirectWriteMode.DigitalOutput,
            ChannelCount = 1,
            IsExclusiveChannel = false
        };
        var wifiCfg = new WifiConfigDto
        {
            Enabled = true,
            Ssid = "SynaptiX_V4_AP",
            Password = "Password123!",
            IsDhcp = true,
            AutoReconnect = true
        };

        // Act: Deploy using V4 layout & limits (no V3 addresses exist in simulator writable map)
        var deployRes = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: Array.Empty<RuleRecordDto>(),
            timers: null,
            counters: null,
            mqttConfigs: null,
            brokerConfig: null,
            mqttSubConfigs: null,
            modbusMasterConfigs: null,
            modbusMasterWriteConfigs: new[] { mbWrite },
            directWriteConfigs: new[] { pulseOut },
            httpClientConfigs: new[] { httpSlot },
            wireLayout: v4Layout,
            blockLimits: v4Limits);
        Assert.True(deployRes.IsSuccess, deployRes.ErrorMessage);

        await wifiClient.WriteWifiConfigAsync(1, wifiCfg, wireLayout: v4Layout);

        // Upload F6 (ReadFullDeviceConfigurationAsync) using V4 layout & limits
        var uploaded = await reader.ReadFullDeviceConfigurationAsync(1, wireLayout: v4Layout, blockLimits: v4Limits);

        // Assert uploaded configurations match V4 writes
        Assert.Single(uploaded.HttpClientConfigs);
        Assert.Equal(longBody, uploaded.HttpClientConfigs[0].CustomTemplate);
        Assert.Equal("http://192.168.1.100:8080/v4", uploaded.HttpClientConfigs[0].Url);
        Assert.Single(uploaded.ModbusMasterWrites);
        Assert.Single(uploaded.DirectWrites);
        Assert.NotNull(uploaded.WifiConfig);
        Assert.Equal("SynaptiX_V4_AP", uploaded.WifiConfig!.Ssid);

        // Assert V3 legacy addresses are unmapped (0x02) in the V4 simulator, proving zero V3 writes occurred
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, 0x1100, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, 0x1300, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, 0x3400, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, 0x3800, 1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, 0x38E0, 1));
    }

    [Fact]
    public void ProjectMetadata_BlockLimitsAndWireLayout_RoundTripsThroughJson()
    {
        var customLimits = new BlockProtocolLimits
        {
            MaxOutboundSlots = 8,
            HttpBodyMaxChars = 511,
            MaxModbusPinsPerBlock = 6
        };
        var customLayout = new WireBlockLayout
        {
            LayoutSignature32 = 0xCAFEBABE,
            ModbusWrite = new WireBlockRegion(0x1200, Count: 4, Stride: 64, MaxPins: 4, HeaderRegs: 16, PinRegs: 12),
            Outbound = new WireBlockRegion(0x2000, Count: 8, Stride: 512, MaxPins: 8, HeaderRegs: 64, PinRegs: 0),
            MqttCommit = new WireBlockRegion(0x3CE0, Count: 1, Stride: 6, MaxPins: 0, HeaderRegs: 6, PinRegs: 0)
        };

        var project = new SimplePLC.Studio.Models.ProjectModel
        {
            Metadata = new SimplePLC.Studio.Models.ProjectMetadata
            {
                ProjectName = "V4RoundTripTest",
                BlockLimits = customLimits,
                WireLayout = customLayout
            }
        };

        string tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"v4_roundtrip_{Guid.NewGuid():N}.synx");
        try
        {
            SimplePLC.Studio.Services.ProjectFileService.SaveProject(tempFile, project, allowEmptyOverwrite: true);
            var loaded = SimplePLC.Studio.Services.ProjectFileService.LoadProject(tempFile);

            Assert.NotNull(loaded?.Metadata?.BlockLimits);
            Assert.NotNull(loaded?.Metadata?.WireLayout);
            Assert.Equal(customLimits, loaded!.Metadata.BlockLimits);
            Assert.Equal(customLayout, loaded.Metadata.WireLayout);
        }
        finally
        {
            if (System.IO.File.Exists(tempFile)) System.IO.File.Delete(tempFile);
            if (System.IO.File.Exists(tempFile + ".bak")) System.IO.File.Delete(tempFile + ".bak");
        }
    }
}
