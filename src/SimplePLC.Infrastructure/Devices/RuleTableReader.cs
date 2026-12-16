using SimplePLC.Application.Abstractions;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Exceptions;

namespace SimplePLC.Infrastructure.Devices;

/// <summary>
/// Hiện thực đọc bảng Active Rule Table và toàn bộ các phân hệ chức năng từ MCU qua Modbus FC03 theo từng chunk an toàn.
/// </summary>
public sealed class RuleTableReader : IRuleTableReader
{
    private readonly IModbusClient _client;

    public RuleTableReader(IModbusClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<IReadOnlyList<RuleRecordDto>> ReadActiveRulesAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var infoRegs = await _client.ReadHoldingRegistersAsync(
            slaveId,
            ModbusRegisterMap.RuleTableInfoAddress,
            ModbusRegisterMap.RuleTableInfoLength,
            cancellationToken
        ).ConfigureAwait(false);

        ushort ruleCount = infoRegs[0];
        if (ruleCount == 0)
        {
            return Array.Empty<RuleRecordDto>();
        }

        if (ruleCount > ModbusRegisterMap.MaxRules)
        {
            ruleCount = ModbusRegisterMap.MaxRules;
        }

        ushort totalRegisters = (ushort)(ruleCount * ModbusRegisterMap.RegistersPerRule);
        var buffer = new ushort[totalRegisters];

        var chunks = ModbusChunkPlanner.PlanReadChunks(
            ModbusRegisterMap.ActiveRuleTableBaseAddress,
            totalRegisters
        );

        int bufferOffset = 0;
        foreach (var (chunkAddress, count) in chunks)
        {
            var chunkData = await _client.ReadHoldingRegistersAsync(slaveId, chunkAddress, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(chunkData, 0, buffer, bufferOffset, count);
            bufferOffset += count;
        }

        return RegisterCodec.DecodeRuleRecords(buffer, ruleCount);
    }

    public async Task<IReadOnlyList<FbTimerRecordDto>> ReadActiveTimersAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        ushort totalRegs = ModbusRegisterMap.FbTimerTableLength;
        var chunks = ModbusChunkPlanner.PlanReadChunks(ModbusRegisterMap.FbTimerTableBaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeTimers(buffer);
    }

    private static List<FbTimerRecordDto> DecodeTimers(ushort[] buffer)
    {
        var list = new List<FbTimerRecordDto>();
        for (int i = 0; i < ModbusRegisterMap.FbMaxTimers; i++)
        {
            var span = buffer.AsSpan(i * ModbusRegisterMap.FbRegistersPerBlock, ModbusRegisterMap.FbRegistersPerBlock);
            var timer = FunctionBlockCodec.DecodeTimer(span);
            if (timer.Mode != 0 || timer.PresetMs > 0 || timer.StatusBits != 0)
            {
                list.Add(timer);
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<FbCounterRecordDto>> ReadActiveCountersAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        ushort totalRegs = ModbusRegisterMap.FbCounterTableLength;
        var chunks = ModbusChunkPlanner.PlanReadChunks(ModbusRegisterMap.FbCounterTableBaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeCounters(buffer);
    }

    private static List<FbCounterRecordDto> DecodeCounters(ushort[] buffer)
    {
        var list = new List<FbCounterRecordDto>();
        for (int i = 0; i < ModbusRegisterMap.FbMaxCounters; i++)
        {
            var span = buffer.AsSpan(i * ModbusRegisterMap.FbRegistersPerBlock, ModbusRegisterMap.FbRegistersPerBlock);
            var counter = FunctionBlockCodec.DecodeCounter(span);
            if (counter.Mode != 0 || counter.PresetValue > 0 || counter.StatusBits != 0)
            {
                list.Add(counter);
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<ModbusMasterReadConfigDto>> ReadActiveModbusMasterConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).ModbusRead;
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeModbusMasterConfigs(buffer, region);
    }

    private static List<ModbusMasterReadConfigDto> DecodeModbusMasterConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<ModbusMasterReadConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            var config = ModbusMasterCodec.DecodeBlock(span, i, region.Stride, region.MaxPins);
            if (config.Enabled && config.SlaveId > 0 && config.RegCount > 0)
            {
                list.Add(config);
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<ModbusMasterWriteConfigDto>> ReadActiveModbusMasterWriteConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).ModbusWrite;
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeModbusMasterWriteConfigs(buffer, region);
    }

    private static List<ModbusMasterWriteConfigDto> DecodeModbusMasterWriteConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<ModbusMasterWriteConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            var config = ModbusMasterCodec.DecodeWriteBlock(span, i, region.Stride, region.MaxPins);
            if (config.Enabled && config.SlaveId > 0 && config.PointCount > 0)
            {
                list.Add(config);
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<DirectWriteConfigDto>> ReadActiveDirectWriteConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).DirectWrite;
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeDirectWriteConfigs(buffer, region);
    }

    private static List<DirectWriteConfigDto> DecodeDirectWriteConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<DirectWriteConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            if ((span[2] & 0x01) != 0) // DirectWriteFlagEnabled
            {
                var config = DirectWriteCodec.DecodeBlock(span);
                list.Add(config);
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<MqttTelemetryConfigDto>> ReadActiveMqttTelemetryConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).Outbound;
        var buffer = await ReadOutboundTableBufferAsync(slaveId, region, cancellationToken).ConfigureAwait(false);
        return DecodeMqttTelemetryConfigs(buffer, region);
    }

    /// <summary>
    /// Reads all active Option A HTTP_CLIENT configurations (<c>BlockKind == 1</c>) from the unified Outbound table.
    /// </summary>
    /// <param name="slaveId">Target Modbus slave address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="wireLayout">Optional dynamic wire block layout.</param>
    /// <returns>List of decoded HTTP client slot configurations.</returns>
    public async Task<IReadOnlyList<HttpClientSlotConfigDto>> ReadActiveHttpClientConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        var region = layout.Outbound;
        var buffer = await ReadOutboundTableBufferAsync(slaveId, region, cancellationToken).ConfigureAwait(false);
        var httpSlots = DecodeHttpClientConfigs(buffer, region);
        await PopulateHttpHeadersAsync(slaveId, httpSlots, layout.HttpHeaders, cancellationToken).ConfigureAwait(false);
        return httpSlots;
    }

    private async Task PopulateHttpHeadersAsync(byte slaveId, IReadOnlyList<HttpClientSlotConfigDto> httpSlots, WireBlockRegion headersRegion, CancellationToken cancellationToken)
    {
        if (httpSlots.Count == 0 || headersRegion.Count == 0 || headersRegion.Stride <= 0)
            return;

        foreach (var slot in httpSlots)
        {
            if (slot.BlockIndex < headersRegion.Count)
            {
                ushort addr = headersRegion.GetBlockAddress(slot.BlockIndex);
                var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, (ushort)headersRegion.Stride, cancellationToken).ConfigureAwait(false);
                slot.CustomHeaders = MqttTelemetryCodec.DecodeHttpHeadersWindow(data);
            }
        }
    }

    private async Task<ushort[]> ReadOutboundTableBufferAsync(byte slaveId, WireBlockRegion region, CancellationToken cancellationToken)
    {
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return buffer;
    }

    private static List<MqttTelemetryConfigDto> DecodeMqttTelemetryConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<MqttTelemetryConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            if ((span[0] & ModbusRegisterMap.MqttControlBitEnabled) != 0
                && MqttTelemetryCodec.ReadOutboundBlockKind(span[0]) == ModbusRegisterMap.OutboundBlockKindMqttPub)
            {
                var config = MqttTelemetryCodec.DecodeBlock(span);
                if (!string.IsNullOrWhiteSpace(config.Topic))
                {
                    list.Add(config);
                }
            }
        }
        return list;
    }

    private static List<HttpClientSlotConfigDto> DecodeHttpClientConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<HttpClientSlotConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            if ((span[0] & ModbusRegisterMap.MqttControlBitEnabled) != 0
                && MqttTelemetryCodec.ReadOutboundBlockKind(span[0]) == ModbusRegisterMap.OutboundBlockKindHttpClient)
            {
                var config = MqttTelemetryCodec.DecodeHttpBlock(span, (byte)i, region.Stride);
                if (!string.IsNullOrWhiteSpace(config.Url))
                {
                    list.Add(config);
                }
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<MqttSubscriptionConfigDto>> ReadActiveMqttSubscribeConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).MqttSubscribe;
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return DecodeMqttSubscribeConfigs(buffer, region);
    }

    private static List<MqttSubscriptionConfigDto> DecodeMqttSubscribeConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<MqttSubscriptionConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var span = buffer.AsSpan(i * region.Stride, region.Stride);
            if ((span[0] & ModbusRegisterMap.MqttSubControlBitEnabled) != 0)
            {
                var config = MqttSubscriptionCodec.DecodeBlock(span);
                if (!string.IsNullOrWhiteSpace(config.Topic))
                {
                    list.Add(config);
                }
            }
        }
        return list;
    }

    public async Task<MqttBrokerConfigDto?> ReadActiveMqttBrokerConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).MqttBroker;
        ushort totalRegs = (ushort)region.Stride;
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        var config = MqttBrokerConfigCodec.Decode(buffer);
        if ((buffer[0] & ModbusRegisterMap.MqttBrokerControlBitEnabled) == 0 && string.IsNullOrWhiteSpace(config.Host))
        {
            return null;
        }

        return (!string.IsNullOrWhiteSpace(config.Host)) ? config : null;
    }

    /// <summary>
    /// Đọc bảng kiểu dữ liệu Tag (Int32 / Float32) từ phân vùng TagDataTypes (0x0080..0x00BF).
    /// </summary>
    /// <param name="slaveId">Địa chỉ Modbus Slave của thiết bị.</param>
    /// <param name="cancellationToken">Token hủy bất đồng bộ.</param>
    /// <returns>Mảng byte kiểu dữ liệu của các runtime tags, hoặc mảng rỗng nếu thiết bị không hỗ trợ phân vùng này.</returns>
    public async Task<IReadOnlyList<byte>> ReadTagDataTypesAsync(byte slaveId = 1, CancellationToken cancellationToken = default)
    {
        try
        {
            ushort totalRegs = ModbusRegisterMap.TagDataTypesLength;
            var chunks = ModbusChunkPlanner.PlanReadChunks(ModbusRegisterMap.TagDataTypesBaseAddress, totalRegs);
            var buffer = new ushort[totalRegs];
            int offset = 0;
            foreach (var (addr, count) in chunks)
            {
                var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
                Array.Copy(data, 0, buffer, offset, count);
                offset += count;
            }

            return RegisterCodec.DecodeTagDataTypes(buffer);
        }
        catch
        {
            // Graceful fallback if legacy firmware does not expose the 0x0080 TagDataTypes partition
            return Array.Empty<byte>();
        }
    }

    public async Task<IReadOnlyList<ModbusPortConfigDto>> ReadActiveModbusPortsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).Rs485Ports;
        ushort totalRegs = (ushort)(region.Count * region.Stride);
        var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, totalRegs);
        var buffer = new ushort[totalRegs];
        int offset = 0;
        foreach (var (addr, count) in chunks)
        {
            var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
            Array.Copy(data, 0, buffer, offset, count);
            offset += count;
        }

        return ModbusPortConfigCodec.DecodeAllPorts(buffer);
    }

    public Task<IReadOnlyList<ModbusSlaveMapEntryDto>> ReadActiveModbusSlaveMapConfigsAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        // 4.4.1 Bảng Ánh Xạ Modbus Slave (0x1500 cũ) đã bị hủy bỏ theo kiến trúc Fixed Memory Map v2.12.0 (Zero Legacy).
        // Firmware sử dụng bản đồ cố định tiêu chuẩn (O(1) direct dispatch), không còn bảng 0x1500 trên thiết bị.
        // Studio không gửi lệnh đọc xuống 0x1500 để tránh phát sinh Modbus Exception 0x02 từ firmware.
        return Task.FromResult<IReadOnlyList<ModbusSlaveMapEntryDto>>(Array.Empty<ModbusSlaveMapEntryDto>());
    }

    public async Task<MqttWillConfigDto?> ReadActiveMqttWillConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        try
        {
            var region = (wireLayout ?? WireBlockLayout.Default).MqttWill;
            var data = await _client.ReadHoldingRegistersAsync(
                slaveId,
                region.BaseAddress,
                (ushort)region.Stride,
                cancellationToken).ConfigureAwait(false);

            if (data == null || data.Length < region.Stride)
                return null;

            return MqttWillConfigCodec.Decode(data);
        }
        catch
        {
            return null;
        }
    }

    public async Task<DtuConfigDto?> ReadActiveDtuConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        try
        {
            var layout = wireLayout ?? WireBlockLayout.Default;
            var routingData = await _client.ReadHoldingRegistersAsync(
                slaveId,
                layout.DtuRouting.BaseAddress,
                (ushort)layout.DtuRouting.Stride,
                cancellationToken).ConfigureAwait(false);

            if (routingData == null || routingData.Length < layout.DtuRouting.Stride)
                return null;

            var dtuConfig = new DtuConfigDto();
            DtuConfigCodec.DecodeRouting(routingData, dtuConfig);

            var tcpData = await _client.ReadHoldingRegistersAsync(
                slaveId,
                layout.DtuTcp.BaseAddress,
                (ushort)layout.DtuTcp.Stride,
                cancellationToken).ConfigureAwait(false);
            if (tcpData != null && tcpData.Length >= layout.DtuTcp.Stride)
            {
                dtuConfig.TcpConfig = DtuConfigCodec.DecodeTcp(tcpData);
            }

            dtuConfig.MqttWillConfig = await ReadActiveMqttWillConfigAsync(slaveId, cancellationToken, layout).ConfigureAwait(false) ?? new();
            return dtuConfig;
        }
        catch
        {
            return null;
        }
    }

    private async Task<WifiConfigDto?> ReadActiveWifiConfigAsync(byte slaveId, WireBlockLayout layout, CancellationToken cancellationToken)
    {
        try
        {
            var region = layout.Wifi;
            var data = await _client.ReadHoldingRegistersAsync(
                slaveId,
                region.BaseAddress,
                (ushort)region.Stride,
                cancellationToken).ConfigureAwait(false);
            if (data != null && data.Length >= region.Stride)
            {
                return WifiCodec.DecodeConfig(data);
            }
        }
        catch
        {
            // Graceful fallback if device does not support Wi-Fi or registers are unmapped
        }
        return null;
    }

    private async Task<ZigbeeConfigDto?> ReadActiveZigbeeConfigAsync(byte slaveId, CancellationToken cancellationToken)
    {
        try
        {
            var data = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.ZigbeeConfigBaseAddress,
                ModbusRegisterMap.ZigbeeConfigRegisters,
                cancellationToken).ConfigureAwait(false);
            if (data != null && data.Length >= ModbusRegisterMap.ZigbeeConfigRegisters)
            {
                return ZigbeeConfigCodec.Decode(data);
            }
        }
        catch
        {
            // Graceful fallback if device does not support Zigbee or registers are unmapped
        }
        return null;
    }

    public async Task<FullDeviceConfigurationDto> ReadFullDeviceConfigurationAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null, BlockProtocolLimits? blockLimits = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        _ = blockLimits ?? BlockProtocolLimits.Default;
        ushort wireProfile = ModbusRegisterMap.WireProfileV3;
        SimplePLC.Domain.Enums.SPLC_HardwareCapabilities caps = SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.NONE;
        bool hasCaps = false;

        try
        {
            var rawWireProfile = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.DeviceResourceInfoAddress,
                1,
                cancellationToken).ConfigureAwait(false);
            if (rawWireProfile != null && rawWireProfile.Length > 0 && rawWireProfile[0] > 0)
            {
                wireProfile = rawWireProfile[0];
            }
        }
        catch (ModbusProtocolException)
        {
            // Legacy firmware without 0x0020 defaults to V3 read behavior if supported
        }
        catch (NotSupportedException)
        {
            // Minimal test mocks without 0x0020 default to V3 read behavior
        }

        try
        {
            var rawCaps = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.HardwareCapabilitiesAddress,
                ModbusRegisterMap.HardwareCapabilitiesLength,
                cancellationToken).ConfigureAwait(false);
            if (rawCaps != null && rawCaps.Length >= ModbusRegisterMap.HardwareCapabilitiesLength)
            {
                caps = RegisterCodec.DecodeHardwareCapabilities(rawCaps);
                if (caps != SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.NONE)
                {
                    hasCaps = true;
                }
            }
        }
        catch (ModbusProtocolException)
        {
            // Legacy firmware without 0x0A08 falls back gracefully
        }
        catch (NotSupportedException)
        {
            // Minimal test mocks without 0x0A08 fall back gracefully
        }

        bool canReadOptionA = wireProfile >= ModbusRegisterMap.WireProfileV3 &&
            (!hasCaps || (caps & (SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.MQTT_PUB | SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.HTTP_CLIENT)) != 0);
        bool canReadSub = wireProfile >= ModbusRegisterMap.WireProfileV3 &&
            (!hasCaps || (caps & SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.MQTT_SUB) != 0);
        bool canReadBroker = wireProfile >= ModbusRegisterMap.WireProfileV3 &&
            (!hasCaps || (caps & (SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.MQTT_PUB | SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.MQTT_SUB)) != 0);
        bool canReadDtu = !hasCaps || (caps & SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.TRANSPARENT_STREAM) != 0;
        bool canReadTcpSlots = wireProfile >= ModbusRegisterMap.WireProfileV3 &&
            (!hasCaps || (caps & SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.TCP_CLIENT) != 0);

        var rules = await ReadActiveRulesAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var timers = await ReadActiveTimersAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var counters = await ReadActiveCountersAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var mbReads = await ReadActiveModbusMasterConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var mbWrites = await ReadActiveModbusMasterWriteConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var directWrites = await ReadActiveDirectWriteConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);

        IReadOnlyList<MqttTelemetryConfigDto> mqttTelemetries = Array.Empty<MqttTelemetryConfigDto>();
        IReadOnlyList<HttpClientSlotConfigDto> httpClientConfigs = Array.Empty<HttpClientSlotConfigDto>();
        if (canReadOptionA)
        {
            var outboundBuffer = await ReadOutboundTableBufferAsync(slaveId, layout.Outbound, cancellationToken).ConfigureAwait(false);
            mqttTelemetries = DecodeMqttTelemetryConfigs(outboundBuffer, layout.Outbound);
            var decodedHttp = DecodeHttpClientConfigs(outboundBuffer, layout.Outbound);
            await PopulateHttpHeadersAsync(slaveId, decodedHttp, layout.HttpHeaders, cancellationToken).ConfigureAwait(false);
            httpClientConfigs = decodedHttp;
        }

        var mqttSubs = canReadSub
            ? await ReadActiveMqttSubscribeConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false)
            : Array.Empty<MqttSubscriptionConfigDto>();
        var brokerConfig = canReadBroker
            ? await ReadActiveMqttBrokerConfigAsync(slaveId, cancellationToken, layout).ConfigureAwait(false)
            : null;
        var willConfig = canReadBroker
            ? await ReadActiveMqttWillConfigAsync(slaveId, cancellationToken, layout).ConfigureAwait(false)
            : null;
        var dtuConfig = canReadDtu
            ? await ReadActiveDtuConfigAsync(slaveId, cancellationToken, layout).ConfigureAwait(false)
            : null;
        var tcpClientConfigs = canReadTcpSlots
            ? await ReadActiveTcpClientConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false)
            : Array.Empty<TcpClientSlotConfigDto>();
        var wifiConfig = await ReadActiveWifiConfigAsync(slaveId, layout, cancellationToken).ConfigureAwait(false);
        var zigbeeConfig = await ReadActiveZigbeeConfigAsync(slaveId, cancellationToken).ConfigureAwait(false);
        var modbusPorts = await ReadActiveModbusPortsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var slaveMaps = await ReadActiveModbusSlaveMapConfigsAsync(slaveId, cancellationToken, layout).ConfigureAwait(false);
        var tagDataTypes = await ReadTagDataTypesAsync(slaveId, cancellationToken).ConfigureAwait(false);

        return new FullDeviceConfigurationDto
        {
            Rules = rules,
            Timers = timers,
            Counters = counters,
            ModbusMasterReads = mbReads,
            ModbusMasterWrites = mbWrites,
            DirectWrites = directWrites,
            MqttTelemetries = mqttTelemetries,
            HttpClientConfigs = httpClientConfigs,
            TcpClientConfigs = tcpClientConfigs,
            MqttSubscriptions = mqttSubs,
            BrokerConfig = brokerConfig,
            MqttWillConfig = willConfig,
            DtuConfig = dtuConfig,
            WifiConfig = wifiConfig,
            ZigbeeConfig = zigbeeConfig,
            ModbusPorts = modbusPorts,
            ModbusSlaveMaps = slaveMaps,
            TagDataTypes = tagDataTypes
        };
    }

    /// <summary>
    /// Đọc các slot TCP_CLIENT độc lập theo WireBlockLayout.
    /// </summary>
    public async Task<IReadOnlyList<TcpClientSlotConfigDto>> ReadActiveTcpClientConfigsAsync(
        byte slaveId = 1,
        CancellationToken cancellationToken = default,
        WireBlockLayout? wireLayout = null)
    {
        try
        {
            var region = (wireLayout ?? WireBlockLayout.Default).TcpClient;
            int totalRegs = region.Count * region.Stride;
            var buffer = new ushort[totalRegs];
            var chunks = ModbusChunkPlanner.PlanReadChunks(region.BaseAddress, (ushort)totalRegs);
            int offset = 0;
            foreach (var (addr, count) in chunks)
            {
                var data = await _client.ReadHoldingRegistersAsync(slaveId, addr, count, cancellationToken).ConfigureAwait(false);
                Array.Copy(data, 0, buffer, offset, count);
                offset += count;
            }

            return DecodeTcpClientConfigs(buffer, region);
        }
        catch (ModbusProtocolException)
        {
            // Firmware chưa hỗ trợ phân vùng TCP Client trả về 0x02: bỏ qua an toàn
            return Array.Empty<TcpClientSlotConfigDto>();
        }
        catch (NotSupportedException)
        {
            return Array.Empty<TcpClientSlotConfigDto>();
        }
    }

    private static List<TcpClientSlotConfigDto> DecodeTcpClientConfigs(ushort[] buffer, WireBlockRegion region)
    {
        var list = new List<TcpClientSlotConfigDto>();
        for (int i = 0; i < region.Count; i++)
        {
            var slotSpan = buffer.AsSpan(i * region.Stride, region.Stride);
            if ((slotSpan[0] & 0x0001) != 0)
            {
                list.Add(TcpClientCodec.Decode(slotSpan, (byte)i));
            }
        }
        return list;
    }
}
