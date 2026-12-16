using SimplePLC.Application.Abstractions;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Protocol.Dto;

namespace SimplePLC.Infrastructure.Gateways;

/// <summary>
/// Cổng giao tiếp toàn diện cho bảng quy tắc (Active Table & Staging Table).
/// Hợp nhất IRuleTableReader và IRuleTableWriter theo Clean Architecture.
/// </summary>
public sealed class RuleTableGateway : IRuleTableGateway
{
    private readonly IRuleTableReader _reader;
    private readonly IRuleTableWriter _writer;

    public RuleTableGateway(IRuleTableReader reader, IRuleTableWriter writer)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _writer = writer ?? throw new ArgumentNullException(nameof(writer));
    }

    public RuleTableGateway(IModbusClient client)
        : this(new RuleTableReader(client), new RuleTableWriter(client))
    {
    }

    public Task<IReadOnlyList<RuleRecordDto>> ReadActiveRulesAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveRulesAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<FbTimerRecordDto>> ReadActiveTimersAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveTimersAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<FbCounterRecordDto>> ReadActiveCountersAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveCountersAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<ModbusMasterReadConfigDto>> ReadActiveModbusMasterConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveModbusMasterConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<ModbusMasterWriteConfigDto>> ReadActiveModbusMasterWriteConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveModbusMasterWriteConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<DirectWriteConfigDto>> ReadActiveDirectWriteConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveDirectWriteConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<MqttTelemetryConfigDto>> ReadActiveMqttTelemetryConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveMqttTelemetryConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<MqttSubscriptionConfigDto>> ReadActiveMqttSubscribeConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveMqttSubscribeConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<MqttBrokerConfigDto?> ReadActiveMqttBrokerConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveMqttBrokerConfigAsync(slaveId, cancellationToken, wireLayout);

    public Task<MqttWillConfigDto?> ReadActiveMqttWillConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveMqttWillConfigAsync(slaveId, cancellationToken, wireLayout);

    public Task<DtuConfigDto?> ReadActiveDtuConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveDtuConfigAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<ModbusPortConfigDto>> ReadActiveModbusPortsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveModbusPortsAsync(slaveId, cancellationToken, wireLayout);

    public Task<IReadOnlyList<ModbusSlaveMapEntryDto>> ReadActiveModbusSlaveMapConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null) =>
        _reader.ReadActiveModbusSlaveMapConfigsAsync(slaveId, cancellationToken, wireLayout);

    public Task<FullDeviceConfigurationDto> ReadFullDeviceConfigurationAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null, BlockProtocolLimits? blockLimits = null) =>
        _reader.ReadFullDeviceConfigurationAsync(slaveId, cancellationToken, wireLayout, blockLimits);

    public Task<RuleDeployResult> DeployRulesAsync(byte slaveId, IReadOnlyList<RuleRecordDto> rules, CancellationToken cancellationToken = default) =>
        _writer.DeployRulesAsync(slaveId, rules, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        CancellationToken cancellationToken = default) =>
        _writer.DeployRulesAsync(slaveId, rules, timers, counters, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers = null,
        IReadOnlyList<FbCounterRecordDto>? counters = null,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs = null,
        MqttBrokerConfigDto? brokerConfig = null,
        IReadOnlyList<MqttSubscriptionConfigDto>? mqttSubConfigs = null,
        IReadOnlyList<ModbusMasterReadConfigDto>? modbusMasterConfigs = null,
        IReadOnlyList<ModbusMasterWriteConfigDto>? modbusMasterWriteConfigs = null,
        IReadOnlyList<DirectWriteConfigDto>? directWriteConfigs = null,
        IReadOnlyList<ModbusPortConfigDto>? modbusPortConfigs = null,
        IReadOnlyList<ModbusSlaveMapEntryDto>? slaveMapConfigs = null,
        IReadOnlyList<byte>? tagDataTypes = null,
        DtuConfigDto? dtuConfig = null,
        MqttWillConfigDto? mqttWillConfig = null,
        MqttTlsCertificatesDto? tlsCertificates = null,
        CancellationToken cancellationToken = default,
        Action<string>? progressLogger = null,
        IReadOnlyList<HttpClientSlotConfigDto>? httpClientConfigs = null,
        IReadOnlyList<TcpClientSlotConfigDto>? tcpClientConfigs = null,
        WireBlockLayout? wireLayout = null,
        BlockProtocolLimits? blockLimits = null) =>
        _writer.DeployRulesAsync(
            slaveId,
            rules,
            timers,
            counters,
            mqttConfigs,
            brokerConfig,
            mqttSubConfigs,
            modbusMasterConfigs,
            modbusMasterWriteConfigs,
            directWriteConfigs,
            modbusPortConfigs,
            slaveMapConfigs,
            tagDataTypes,
            dtuConfig,
            mqttWillConfig,
            tlsCertificates,
            cancellationToken,
            progressLogger,
            httpClientConfigs,
            tcpClientConfigs,
            wireLayout,
            blockLimits);
}
