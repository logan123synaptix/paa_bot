using SimplePLC.Application.UseCases;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Application.Tests;

public class DeployRulesUseCaseTests
{
    private readonly ProductDefinition _product = ProductDefinition.CreateRemoteIo8Di8Do4Ai();

    [Fact]
    public async Task ExecuteAsync_ValidRules_DeploysSuccessfullyToMCU()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        var trigger = new TriggerModel(di0, TriggerKind.OnRise);
        var action = new ActionModel(do0, ActionKind.SetTag, 1);
        table.AddRule(new Rule(0, "R1", trigger, action));

        // Act
        var result = await useCase.ExecuteAsync(table);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.DeployedRuleCount);
        Assert.Equal(SPLC_ErrorCode.NONE, result.ErrorCode);

        // Verify MCU Active Table count at 0x0010
        var activeCountReg = await fakeClient.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleTableInfoAddress, 1);
        Assert.Equal(1, activeCountReg[0]);
    }

    [Fact]
    public async Task ExecuteAsync_DomainValidationFails_RejectsWithoutCallingHardware()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var di1 = _product.FindTagByName("DI1")!; // Read-Only!

        // Target tag is Read-Only DI1!
        var trigger = new TriggerModel(di0, TriggerKind.OnChange);
        var action = new ActionModel(di1, ActionKind.SetTag, 1);
        table.AddRule(new Rule(0, "InvalidRule", trigger, action));

        // Act
        var result = await useCase.ExecuteAsync(table);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.NotEmpty(result.ValidationErrors);
        Assert.Contains(result.ValidationErrors, e => e.Code == "ERR_ACTION_TAG_READONLY");

        // MCU should have 0 active rules
        var activeCountReg = await fakeClient.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleTableInfoAddress, 1);
        Assert.Equal(0, activeCountReg[0]);
    }

    [Fact]
    public async Task ExecuteAsync_HardwareErrorInjected_ReturnsHardwareErrorResult()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        fakeClient.CorruptStagingCrcOnCommit = true;

        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        table.AddRule(new Rule(0, "R1", new TriggerModel(di0, TriggerKind.OnChange), new ActionModel(do0, ActionKind.ToggleTag)));

        // Act
        var result = await useCase.ExecuteAsync(table);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(SPLC_ErrorCode.CRC_MISMATCH, result.ErrorCode);
    }

    [Fact]
    public async Task ExecuteAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        table.AddRule(new Rule(0, "R1", new TriggerModel(di0, TriggerKind.OnChange), new ActionModel(do0, ActionKind.ToggleTag)));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => useCase.ExecuteAsync(table, ct: cts.Token));
    }

    [Fact]
    public async Task ExecuteAsync_ThroughGateway_WithMqttAndTimers_DeploysAllHoldingRegisters()
    {
        // Arrange: Mô phỏng chính xác luồng Studio (DeployRulesUseCase -> RuleTableGateway -> RuleTableWriter)
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);

        var gateway = new SimplePLC.Infrastructure.Gateways.RuleTableGateway(fakeClient);
        var useCase = new DeployRulesUseCase(gateway);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        table.AddRule(new Rule(0, "R1", new TriggerModel(di0, TriggerKind.OnRise), new ActionModel(do0, ActionKind.SetTag, 1)));

        var timers = new List<SimplePLC.Protocol.Dto.FbTimerRecordDto>
        {
            new() { Mode = SPLC_TimerMode.TON, PresetMs = 3000, RuleRef = 1 }
        };

        var mqttConfigs = new List<SimplePLC.Protocol.Dto.MqttTelemetryConfigDto>
        {
            new() { Topic = "factory/telemetry", IntervalMs = 500 }
        };

        var brokerConfig = new SimplePLC.Protocol.Dto.MqttBrokerConfigDto
        {
            Enabled = true,
            Host = "10.0.0.1",
            Port = 1883
        };

        var logs = new List<string>();

        // Act
        var result = await useCase.ExecuteAsync(
            table,
            timers: timers,
            counters: null,
            mqttConfigs: mqttConfigs,
            brokerConfig: brokerConfig,
            mqttSubConfigs: null,
            modbusMasterConfigs: null,
            slaveId: 1,
            ct: default,
            progressLogger: logs.Add);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.DeployedRuleCount);

        // 1. Logs viễn trắc [CAPS] và [MQTT] phải được chuyển tiếp qua UseCase -> Gateway -> Writer
        Assert.Contains(logs, l => l.Contains("[CAPS] Reading hardware capabilities at 0x0A08"));
        Assert.Contains(logs, l => l.Contains($"[MQTT PUB] Writing {ModbusRegisterMap.MqttRegistersPerBlock} registers to 0x{ModbusRegisterMap.MqttTelemetryTableBaseAddress:X04}"));
        Assert.Contains(logs, l => l.Contains($"[MQTT Broker] Writing 96 registers to 0x{ModbusRegisterMap.MqttBrokerConfigBaseAddress:X04}"));

        // 2. Kiểm tra thanh ghi Timer 0x0B00 và MQTT 0x2000 đã được ghi thực sự
        var timerModeReg = await fakeClient.ReadHoldingRegistersAsync(1, (ushort)(ModbusRegisterMap.FbTimerTableBaseAddress + 1), 1);
        Assert.Equal((ushort)SPLC_TimerMode.TON, timerModeReg[0]);

        var mqttControlReg = await fakeClient.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttTelemetryTableBaseAddress, 1);
        Assert.NotEqual(0, mqttControlReg[0]);
    }

    [Fact]
    public async Task ExecuteAsync_WithMqttWillConfig_ForwardsLwtToWriterAndLogsWillAddress()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        table.AddRule(new Rule(0, "R1", new TriggerModel(di0, TriggerKind.OnRise), new ActionModel(do0, ActionKind.SetTag, 1)));

        var brokerConfig = new SimplePLC.Protocol.Dto.MqttBrokerConfigDto
        {
            Enabled = true,
            Host = "10.0.0.1",
            Port = 1883
        };

        var willConfig = new SimplePLC.Protocol.Dto.MqttWillConfigDto
        {
            Enabled = true,
            Topic = "device/node01/status",
            Payload = "offline",
            Qos = 1,
            Retain = true
        };

        var logs = new List<string>();

        // Act
        var result = await useCase.ExecuteAsync(
            table,
            timers: null,
            counters: null,
            mqttConfigs: null,
            brokerConfig: brokerConfig,
            mqttSubConfigs: null,
            modbusMasterConfigs: null,
            modbusMasterWriteConfigs: null,
            directWriteConfigs: null,
            modbusPortConfigs: null,
            slaveMapConfigs: null,
            tagDataTypes: null,
            dtuConfig: null,
            mqttWillConfig: willConfig,
            tlsCertificates: null,
            slaveId: 1,
            ct: default,
            progressLogger: logs.Add);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Contains(logs, l => l.Contains($"[MQTT LWT] Writing 32 registers to 0x{ModbusRegisterMap.MqttWillConfigBaseAddress:X04}") && l.Contains("device/node01/status"));
    }

    [Fact]
    public async Task ExecuteAsync_With8PubAnd8SubBlocks_DeploysAll16BlocksAcross0x2000And0x2900Ranges()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1", 115200);
        var writer = new RuleTableWriter(fakeClient);
        var useCase = new DeployRulesUseCase(writer);

        var table = new RuleTable();
        var di0 = _product.FindTagByName("DI0")!;
        var do0 = _product.FindTagByName("DO0")!;
        table.AddRule(new Rule(0, "R1", new TriggerModel(di0, TriggerKind.OnRise), new ActionModel(do0, ActionKind.SetTag, 1)));

        var pubConfigs = new List<SimplePLC.Protocol.Dto.MqttTelemetryConfigDto>();
        for (int i = 0; i < 8; i++)
        {
            pubConfigs.Add(new SimplePLC.Protocol.Dto.MqttTelemetryConfigDto
            {
                Topic = $"plant/line{i + 1}/data",
                PublishMode = "Periodic",
                IntervalMs = 1000,
                PayloadMode = "JSON"
            });
        }

        var subConfigs = new List<SimplePLC.Protocol.Dto.MqttSubscriptionConfigDto>();
        for (int i = 0; i < 8; i++)
        {
            subConfigs.Add(new SimplePLC.Protocol.Dto.MqttSubscriptionConfigDto
            {
                Topic = $"plant/line{i + 1}/control",
                Qos = 1,
                QueueMode = MqttQueueMode.Fifo
            });
        }

        var brokerConfig = new SimplePLC.Protocol.Dto.MqttBrokerConfigDto
        {
            Enabled = true,
            Host = "192.168.1.100",
            Port = 1883
        };

        var logs = new List<string>();

        // Act
        var result = await useCase.ExecuteAsync(
            table,
            timers: null,
            counters: null,
            mqttConfigs: pubConfigs,
            brokerConfig: brokerConfig,
            mqttSubConfigs: subConfigs,
            modbusMasterConfigs: null,
            modbusMasterWriteConfigs: null,
            directWriteConfigs: null,
            modbusPortConfigs: null,
            slaveMapConfigs: null,
            tagDataTypes: null,
            dtuConfig: null,
            mqttWillConfig: null,
            tlsCertificates: null,
            slaveId: 1,
            ct: default,
            progressLogger: logs.Add);

        // Assert
        Assert.True(result.IsSuccess, $"Deploy failed: {result.ErrorCode} - {result.ErrorMessage}");

        // Verify all 8 Pub blocks logged with addresses 0x2000 .. 0x28C0
        for (int i = 0; i < 8; i++)
        {
            ushort expectedPubAddr = (ushort)(0x2000 + i * 320);
            Assert.Contains(logs, l => l.Contains($"[MQTT PUB] Writing 320 registers to 0x{expectedPubAddr:X04} (Outbound Slot {i}, BlockKind=0)..."));
        }

        // Verify all 8 Sub blocks logged with addresses 0x3400 .. 0x3780
        for (int i = 0; i < 8; i++)
        {
            ushort expectedSubAddr = (ushort)(0x3400 + i * 128);
            Assert.Contains(logs, l => l.Contains($"[MQTT SUB] Writing 128 registers to 0x{expectedSubAddr:X04} (Block {i})..."));
        }

        // Verify physical registers in Simulator memory for block 7 of both Pub and Sub
        var pub7Control = await fakeClient.ReadHoldingRegistersAsync(1, 0x28C0, 1);
        Assert.True((pub7Control[0] & ModbusRegisterMap.MqttControlBitEnabled) != 0);

        var sub7Control = await fakeClient.ReadHoldingRegistersAsync(1, 0x3780, 1);
        Assert.True((sub7Control[0] & ModbusRegisterMap.MqttSubControlBitEnabled) != 0);
    }
}

