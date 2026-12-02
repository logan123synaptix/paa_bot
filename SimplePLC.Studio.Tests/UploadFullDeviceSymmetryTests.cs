using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using SimplePLC.Application.Mapping;
using SimplePLC.Domain.Enums;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests kiểm thử tính đối xứng giữa Deploy và Upload toàn bộ Config &amp; Rule từ thiết bị
/// (<see cref="RuleTableReader"/>, <see cref="LogicEditorViewModel.ReconstructFullGraphFromDevice"/>, <see cref="MainViewModel.UploadFromDeviceAsync"/>).
/// </summary>
[Collection("AppServicesDeployTests")]
public class UploadFullDeviceSymmetryTests
{
    [Fact]
    public async Task RuleTableReader_ReadFullDeviceConfiguration_ReadsAllRulesAndDisabledBrokerWithHost()
    {
        // Arrange: ghi 15 rules và Broker (Enabled=false nhưng có Host) vào FakeModbusClient
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");

        const int expectedRuleCount = 15;
        var rules = Enumerable.Range(0, expectedRuleCount).Select(i => new RuleRecordDto
        {
            Enabled = true,
            TriggerType = SPLC_TriggerType.ON_RISE,
            TriggerTag = (ushort)(i % 4),
            ActionType = SPLC_ActionType.SET_TAG,
            ActionTag = (ushort)(4 + (i % 4)),
            ActionParam = 1
        }).ToList();

        var writer = new RuleTableWriter(fakeClient);
        var deployRes = await writer.DeployRulesAsync(1, rules);
        Assert.True(deployRes.IsSuccess);

        // Ghi Broker config với Enabled = false nhưng vẫn có Host/Port/ClientId
        var brokerRegs = new ushort[ModbusRegisterMap.MqttBrokerConfigRegisters];
        MqttBrokerConfigCodec.Encode(new MqttBrokerConfigDto
        {
            Enabled = false,
            Host = "broker.emqx.io",
            Port = 8883,
            ClientId = "HVC001"
        }, brokerRegs);
        foreach (var chunk in ModbusChunkPlanner.PlanWriteChunks<ushort>(ModbusRegisterMap.MqttBrokerConfigBaseAddress, brokerRegs))
        {
            await fakeClient.WriteMultipleRegistersAsync(1, chunk.Address, chunk.Chunk);
        }

        var reader = new RuleTableReader(fakeClient);

        // Act
        var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);

        // Assert
        Assert.Equal(expectedRuleCount, fullConfig.Rules.Count);
        Assert.NotNull(fullConfig.BrokerConfig);
        Assert.False(fullConfig.BrokerConfig!.Enabled);
        Assert.Equal("broker.emqx.io", fullConfig.BrokerConfig.Host);
        Assert.Equal(8883, fullConfig.BrokerConfig.Port);
        Assert.Equal("HVC001", fullConfig.BrokerConfig.ClientId);
    }

    [Fact]
    public void ReconstructFullGraphFromDevice_WithTimersCountersMqttAndMultipleRules_PreservesAllNodesAndRules()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var vflag1 = tagCatalog.AllTags.First(t => t.Name == "VFLAG1");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var vregRetain0 = tagCatalog.AllTags.First(t => t.Name == "VREG_RETAIN0");

        var ruleTableVm = new RuleTableViewModel(tagCatalog);
        var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);

        var ruleDtos = Enumerable.Range(0, 10).Select(i => new RuleRecordDto
        {
            Enabled = true,
            TriggerType = i == 0 ? SPLC_TriggerType.ON_CHANGE : SPLC_TriggerType.ON_RISE,
            TriggerTag = i == 0 ? (ushort)65535 : (ushort)di0.Index,
            ActionType = SPLC_ActionType.SET_TAG,
            ActionTag = (ushort)do0.Index,
            ActionParam = 1
        }).ToList();

        var fullConfig = new FullDeviceConfigurationDto
        {
            Rules = ruleDtos,
            Timers = new List<FbTimerRecordDto>
            {
                new() { Mode = SPLC_TimerMode.TON, PresetMs = 5000, RuleRef = 1 },
                new() { Mode = SPLC_TimerMode.TOF, PresetMs = 2500, RuleRef = 2 }
            },
            Counters = new List<FbCounterRecordDto>
            {
                new() { Mode = SPLC_CounterMode.CTU, PresetValue = 10, RetainTagIndex = (ushort)vregRetain0.Index }
            },
            MqttTelemetries = new List<MqttTelemetryConfigDto>
            {
                new()
                {
                    Topic = "factory/telemetry",
                    Qos = 1,
                    PublishMode = "Event",
                    DataTagIndex = (ushort)vreg0.Index,
                    EnTagIndex = (ushort)vflag0.Index,
                    Fields = new List<MqttPayloadFieldDto>
                    {
                        new() { Key = "temp", TagIndex = (ushort)vreg0.Index, Unit = "C" }
                    }
                }
            },
            MqttSubscriptions = new List<MqttSubscriptionConfigDto>
            {
                new()
                {
                    Topic = "factory/cmd",
                    Qos = 1,
                    Pins = new List<MqttPinBindingDto>
                    {
                        new() { Id = "p1", Label = "open", JsonPath = "open", DataType = MqttDataType.Bool, TargetTagIndex = (ushort)vflag1.Index }
                    }
                }
            }
        };

        var domainTable = RuleMapper.ToDomainTable(ruleDtos, tagCatalog.BuildProductFromCurrentTags());
        ruleTableVm.LoadFromDomainRuleTable(domainTable);
        Assert.Equal(10, ruleTableVm.Rules.Count);

        // Act
        logicEditor.ReconstructFullGraphFromDevice(fullConfig, ruleTableVm.Rules);

        // Assert: Canvas có đủ Timers, Counters, MQTT Publish (có DataTag & TriggerTag), MQTT Subscribe
        Assert.Equal(2, logicEditor.Nodes.OfType<TimerNodeViewModel>().Count());
        var counterNode = Assert.Single(logicEditor.Nodes.OfType<CounterNodeViewModel>());
        Assert.Same(vregRetain0, counterNode.CvTag);

        var pubNode = Assert.Single(logicEditor.Nodes.OfType<MqttPublishNodeViewModel>());
        Assert.Same(vreg0, pubNode.DataTag);
        Assert.Same(vflag0, pubNode.TriggerTag);

        var subNode = Assert.Single(logicEditor.Nodes.OfType<MqttSubscribeNodeViewModel>());
        Assert.Same(vflag1, Assert.Single(subNode.Pins).TargetTag);

        // Assert: Không bị mất bất kỳ rule nào trong RuleTableVM.Rules
        Assert.True(ruleTableVm.Rules.Count >= 10, $"Expected at least 10 rules preserved, got {ruleTableVm.Rules.Count}");
    }

    [Fact]
    public async Task MainViewModel_UploadFromDeviceAsync_RestoresTagDataTypesModbusRoleAndAllConfigs()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        AppServices.Instance.SetModbusClient(fakeClient);

        var mainVm = new MainViewModel
        {
            SelectedPort = "SIMULATOR (VIRTUAL)",
            MessageBoxHandler = (_, _, _, _) => { },
            ConfirmBoxHandler = (_, _, _, _) => MessageBoxResult.Yes
        };

        await mainVm.ToggleConnect();
        Assert.True(mainVm.IsConnected);

        // Chuẩn bị TagDataTypes (VREG0 = Float32), Modbus Port #1 (Role = Slave) và 3 rules qua RuleTableWriter
        var vreg0 = mainVm.TagCatalogVM.AllTags.First(t => t.Name == "VREG0");
        var tagTypeBytes = new byte[ModbusRegisterMap.MaxRuntimeTags];
        tagTypeBytes[vreg0.Index] = (byte)TagDataType.Float32;

        var portConfigs = new List<ModbusPortConfigDto>
        {
            new() { PortIndex = 0, PortName = "RS-485 #1", Enabled = true, Role = ModbusPortRole.Slave, BaudRate = 115200 }
        };

        var rules = Enumerable.Range(0, 3).Select(i => new RuleRecordDto
        {
            Enabled = true,
            TriggerType = SPLC_TriggerType.ON_RISE,
            TriggerTag = (ushort)i,
            ActionType = SPLC_ActionType.SET_TAG,
            ActionTag = (ushort)(4 + i),
            ActionParam = 1
        }).ToList();

        var writer = new RuleTableWriter(fakeClient);
        var deployRes = await writer.DeployRulesAsync(
            1,
            rules,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            portConfigs,
            null,
            tagTypeBytes);
        Assert.True(deployRes.IsSuccess);

        var rawPortRegs = await fakeClient.ReadHoldingRegistersAsync(1, ModbusRegisterMap.ModbusPortConfigBaseAddress, 16);
        Assert.Equal((ushort)ModbusPortRole.Slave, rawPortRegs[14]);
        var directRead = await AppServices.Instance.RuleReader.ReadActiveModbusPortsAsync(1);
        Assert.Equal(ModbusPortRole.Slave, directRead[0].Role);

        // Act
        await mainVm.UploadFromDeviceAsync();

        // Assert
        Assert.Equal(3, mainVm.RuleTableVM.Rules.Count);
        Assert.Equal(TagDataType.Float32, mainVm.TagCatalogVM.AllTags.First(t => t.Name == "VREG0").DataType);
        Assert.Equal("Slave", mainVm.CurrentProjectMetadata.ModbusPorts[0].Role);
    }

    [Fact]
    public void ReconstructFullGraphFromDevice_SkipsDisabledTimersCounters_AndPreservesTpAndFloat32Pin()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");
        vreg1.DataType = TagDataType.Float32;

        var ruleTableVm = new RuleTableViewModel(tagCatalog);
        var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);

        var fullConfig = new FullDeviceConfigurationDto
        {
            Timers = new List<FbTimerRecordDto>
            {
                new() { Mode = SPLC_TimerMode.DISABLED, PresetMs = 1000, RuleRef = 0 },
                new() { Mode = SPLC_TimerMode.TP, PresetMs = 3000, RuleRef = 0 }
            },
            Counters = new List<FbCounterRecordDto>
            {
                new() { Mode = SPLC_CounterMode.DISABLED, PresetValue = 5, RetainTagIndex = ModbusRegisterMap.FbCounterRetainNone },
                new() { Mode = SPLC_CounterMode.CTD, PresetValue = 25, RetainTagIndex = ModbusRegisterMap.FbCounterRetainNone }
            },
            MqttSubscriptions = new List<MqttSubscriptionConfigDto>
            {
                new()
                {
                    Topic = "factory/setpoint",
                    Qos = 1,
                    Pins = new List<MqttPinBindingDto>
                    {
                        new()
                        {
                            Id = "sp",
                            Label = "setpoint",
                            JsonPath = "setpoint",
                            DataType = MqttDataType.Float,
                            TargetTagIndex = (ushort)vreg1.Index
                        }
                    }
                }
            }
        };

        // Act
        logicEditor.ReconstructFullGraphFromDevice(fullConfig, Array.Empty<RuleItemModel>());

        // Assert
        var timer = Assert.Single(logicEditor.Nodes.OfType<TimerNodeViewModel>());
        Assert.Equal("TP", timer.TimerMode);
        Assert.Equal(3000u, timer.PresetMs);

        var counter = Assert.Single(logicEditor.Nodes.OfType<CounterNodeViewModel>());
        Assert.Equal("CTD", counter.CounterMode);
        Assert.Equal(25, counter.PresetValue);
        Assert.Null(counter.CvTag);

        var subNode = Assert.Single(logicEditor.Nodes.OfType<MqttSubscribeNodeViewModel>());
        var pin = Assert.Single(subNode.Pins);
        Assert.Same(vreg1, pin.TargetTag);
        Assert.Equal(MqttDataType.Float, pin.DataType);
    }
}
