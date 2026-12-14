using System.Windows;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử Black-Box đối nghịch (Adversarial) cho kiến trúc Unified Outbound V3 + TCP_CLIENT 0x3900:
/// vượt trần 4 TCP slots, vượt trần 16 Outbound slots, và vòng đời Compile -> Deploy -> F6 Upload -> Reconstruct.
/// </summary>
[Collection("AppServicesDeployTests")]
public sealed class OutboundV3TcpHttpAdversarialTests
{
    [Fact]
    public void Compiler_Exceeding4TcpClientSlots_ReportsDiagnosticWithoutCrash()
    {
        var vm = new MainViewModel(uiDispatcher: a => a()) { MessageBoxHandler = (_, _, _, _) => { } };
        vm.NewProject();

        for (int i = 0; i < 5; i++)
        {
            vm.LogicEditorVM.Nodes.Add(new TcpClientNodeViewModel($"10.0.0.{10 + i}", (ushort)(8000 + i))
            {
                Location = new Point(100, 80 + (i * 180))
            });
        }

        vm.LogicEditorVM.SaveAndCompile();
        Assert.Equal(CompileState.Invalid, vm.LogicEditorVM.CompileState);
        Assert.NotEmpty(vm.LogicEditorVM.Diagnostics);
    }

    [Fact]
    public void Compiler_Exceeding16UnifiedOutboundSlots_ReportsDiagnosticWithoutCrash()
    {
        var vm = new MainViewModel(uiDispatcher: a => a()) { MessageBoxHandler = (_, _, _, _) => { } };
        vm.NewProject();

        for (int i = 0; i < 9; i++)
        {
            vm.LogicEditorVM.Nodes.Add(new MqttPublishNodeViewModel(topic: $"spx/pub/{i}")
            {
                Location = new Point(80, 60 + (i * 140))
            });
        }

        for (int i = 0; i < 8; i++)
        {
            vm.LogicEditorVM.Nodes.Add(new HttpClientNodeViewModel($"http://api.local/slot/{i}", "POST")
            {
                Location = new Point(420, 60 + (i * 140))
            });
        }

        vm.LogicEditorVM.SaveAndCompile();
        Assert.Equal(CompileState.Invalid, vm.LogicEditorVM.CompileState);
        Assert.NotEmpty(vm.LogicEditorVM.Diagnostics);
    }

    [Fact]
    public async Task MixedTcpHttpMqtt_DeployReadbackAndReconstruct_PreservesZeroIntervalsAndDelimiters()
    {
        var vm = new MainViewModel(uiDispatcher: a => a()) { MessageBoxHandler = (_, _, _, _) => { } };
        vm.NewProject();

        var tcp0 = new TcpClientNodeViewModel("192.168.10.20", 9100)
        {
            HeartbeatIntervalSec = 0,
            ReconnectDelaySec = 0,
            FramingDelimiter = "Custom",
            CustomDelimiterText = "|END|",
            PayloadMode = "Custom",
            CustomTemplate = "{\"t\":{val}}",
            Location = new Point(80, 80)
        };
        var tcp1 = new TcpClientNodeViewModel("192.168.10.21", 9200)
        {
            HeartbeatIntervalSec = 15,
            ReconnectDelaySec = 3,
            FramingDelimiter = "LF",
            PayloadMode = "Raw",
            Location = new Point(80, 260)
        };
        var http0 = new HttpClientNodeViewModel("http://api.local/v1", "PUT")
        {
            TimeoutSec = 10,
            PeriodicIntervalSec = 20,
            TriggerMode = "Periodic",
            Location = new Point(420, 80)
        };
        var pub0 = new MqttPublishNodeViewModel(topic: "spx/test/v3")
        {
            Qos = 1,
            Location = new Point(420, 260)
        };

        vm.LogicEditorVM.Nodes.Add(tcp0);
        vm.LogicEditorVM.Nodes.Add(tcp1);
        vm.LogicEditorVM.Nodes.Add(http0);
        vm.LogicEditorVM.Nodes.Add(pub0);
        vm.LogicEditorVM.SaveAndCompile();

        Assert.Equal(CompileState.Valid, vm.LogicEditorVM.CompileState);
        Assert.NotNull(vm.LogicEditorVM.CurrentProgram);

        var sim = new McuReferenceSimulator(ModbusRegisterMap.WireProfileV3);
        var client = new FakeModbusClient(sim, isConnected: true);
        var writer = new RuleTableWriter(client);
        var reader = new RuleTableReader(client);

        var program = vm.LogicEditorVM.CurrentProgram!;
        var ruleDtos = program.Rules.Select(SimplePLC.Application.Mapping.RuleMapper.ToDto).ToList();
        var deployResult = await writer.DeployRulesAsync(
            slaveId: 1,
            rules: ruleDtos,
            timers: program.FunctionBlockTimers,
            counters: program.FunctionBlockCounters,
            mqttConfigs: program.MqttTelemetryConfigs,
            brokerConfig: null,
            mqttSubConfigs: program.MqttSubscriptionConfigs,
            httpClientConfigs: program.HttpClientConfigs,
            tcpClientConfigs: program.TcpClientConfigs);
        Assert.True(deployResult.IsSuccess, deployResult.ErrorMessage);

        var activeTcpCount = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveTcpCountAddress, 1);
        Assert.Equal((ushort)2, activeTcpCount[0]);

        var fullConfig = await reader.ReadFullDeviceConfigurationAsync(slaveId: 1);
        Assert.Equal(2, fullConfig.TcpClientConfigs.Count);
        Assert.Single(fullConfig.HttpClientConfigs);
        Assert.Single(fullConfig.MqttTelemetries);

        vm.NewProject();
        vm.LogicEditorVM.ReconstructFullGraphFromDevice(fullConfig, Array.Empty<RuleItemModel>());

        var reconstructedTcps = vm.LogicEditorVM.Nodes.OfType<TcpClientNodeViewModel>().OrderBy(t => t.RemotePort).ToList();
        Assert.Equal(2, reconstructedTcps.Count);
        Assert.Equal((ushort)0, reconstructedTcps[0].HeartbeatIntervalSec);
        Assert.Equal((ushort)0, reconstructedTcps[0].ReconnectDelaySec);
        Assert.Equal("Custom", reconstructedTcps[0].FramingDelimiter);
        Assert.Equal("|END|", reconstructedTcps[0].CustomDelimiterText);
        Assert.Equal("LF", reconstructedTcps[1].FramingDelimiter);
        Assert.Single(vm.LogicEditorVM.Nodes.OfType<HttpClientNodeViewModel>());
        Assert.Single(vm.LogicEditorVM.Nodes.OfType<MqttPublishNodeViewModel>());
    }
}
