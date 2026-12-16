using SimplePLC.Application.Abstractions;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Infrastructure.Devices;

/// <summary>
/// Hiện thực nạp bảng quy tắc xuống MCU qua Staging và Commit theo quy chuẩn 4 bước (R10).
/// </summary>
public sealed class RuleTableWriter : IRuleTableWriter
{
    private readonly IModbusClient _client;

    public RuleTableWriter(IModbusClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        CancellationToken cancellationToken = default) =>
        DeployRulesAsync(slaveId, rules, timers, counters, null, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs,
        CancellationToken cancellationToken = default) =>
        DeployRulesAsync(slaveId, rules, timers, counters, mqttConfigs, null, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs,
        MqttBrokerConfigDto? brokerConfig,
        CancellationToken cancellationToken = default) =>
        DeployRulesAsync(slaveId, rules, timers, counters, mqttConfigs, brokerConfig, null, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs,
        MqttBrokerConfigDto? brokerConfig,
        IReadOnlyList<MqttSubscriptionConfigDto>? mqttSubConfigs,
        CancellationToken cancellationToken = default) =>
        DeployRulesAsync(slaveId, rules, timers, counters, mqttConfigs, brokerConfig, mqttSubConfigs, null, cancellationToken);

    public Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs,
        MqttBrokerConfigDto? brokerConfig,
        IReadOnlyList<MqttSubscriptionConfigDto>? mqttSubConfigs,
        IReadOnlyList<ModbusMasterReadConfigDto>? modbusMasterConfigs,
        CancellationToken cancellationToken = default) =>
        DeployRulesAsync(slaveId, rules, timers, counters, mqttConfigs, brokerConfig, mqttSubConfigs, modbusMasterConfigs, null, null, null, null, null, null, null, null, cancellationToken, null);

    public async Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        IReadOnlyList<FbTimerRecordDto>? timers,
        IReadOnlyList<FbCounterRecordDto>? counters,
        IReadOnlyList<MqttTelemetryConfigDto>? mqttConfigs,
        MqttBrokerConfigDto? brokerConfig,
        IReadOnlyList<MqttSubscriptionConfigDto>? mqttSubConfigs,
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
        BlockProtocolLimits? blockLimits = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        var limits = blockLimits ?? BlockProtocolLimits.Default;

        // 0. Nạp bảng kiểu dữ liệu Tag Catalog (0x0080..0x00BF, 64 thanh ghi = 128 bytes)
        if (tagDataTypes != null && tagDataTypes.Count > 0)
        {
            var typeRegs = new ushort[ModbusRegisterMap.TagDataTypesLength];
            byte[] typeBytes = tagDataTypes is byte[] arr ? arr : tagDataTypes.ToArray();
            RegisterCodec.EncodeTagDataTypes(typeBytes, typeRegs);

            progressLogger?.Invoke($"[TAG TYPES] Writing {typeRegs.Length} registers to 0x{ModbusRegisterMap.TagDataTypesBaseAddress:X04} (Tag DataType Registry)...");
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                ModbusRegisterMap.TagDataTypesBaseAddress,
                typeRegs.AsMemory());

            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        // 1. Nạp cấu hình Timer blocks (0x0B00) nếu có
        // Giới hạn tối đa 3 khối (24 thanh ghi = 48 bytes payload, frame 57 bytes <= 64 bytes RX buffer của MCU)
        const int maxBlocksPerChunk = 3;

        if (timers != null && timers.Count > 0)
        {
            for (int offset = 0; offset < timers.Count; offset += maxBlocksPerChunk)
            {
                int count = Math.Min(maxBlocksPerChunk, timers.Count - offset);
                ushort startAddr = (ushort)(ModbusRegisterMap.FbTimerTableBaseAddress + (offset * ModbusRegisterMap.FbRegistersPerBlock));
                var chunkRegs = new ushort[count * ModbusRegisterMap.FbRegistersPerBlock];
                for (int i = 0; i < count; i++)
                {
                    FunctionBlockCodec.EncodeTimer(
                        timers[offset + i],
                        chunkRegs.AsSpan(i * ModbusRegisterMap.FbRegistersPerBlock, ModbusRegisterMap.FbRegistersPerBlock));
                }
                await _client.WriteMultipleRegistersAsync(slaveId, startAddr, chunkRegs, cancellationToken).ConfigureAwait(false);
            }
        }

        // 2. Nạp cấu hình Counter blocks (0x0B40) nếu có (tối đa 3 khối mỗi frame)
        if (counters != null && counters.Count > 0)
        {
            for (int offset = 0; offset < counters.Count; offset += maxBlocksPerChunk)
            {
                int count = Math.Min(maxBlocksPerChunk, counters.Count - offset);
                ushort startAddr = (ushort)(ModbusRegisterMap.FbCounterTableBaseAddress + (offset * ModbusRegisterMap.FbRegistersPerBlock));
                var chunkRegs = new ushort[count * ModbusRegisterMap.FbRegistersPerBlock];
                for (int i = 0; i < count; i++)
                {
                    FunctionBlockCodec.EncodeCounter(
                        counters[offset + i],
                        chunkRegs.AsSpan(i * ModbusRegisterMap.FbRegistersPerBlock, ModbusRegisterMap.FbRegistersPerBlock));
                }
                await _client.WriteMultipleRegistersAsync(slaveId, startAddr, chunkRegs, cancellationToken).ConfigureAwait(false);
            }
        }

        // 3. Nạp cấu hình MQTT Telemetry & Broker (0x2000, 0x2300, 0x2500) nếu thiết bị có năng lực MQTT tương ứng (0x0A08)
        bool hasHttpOutboundWork = httpClientConfigs != null && httpClientConfigs.Count > 0;
        bool hasHttpSlotWork = httpClientConfigs != null;
        bool hasTcpSlotWork = tcpClientConfigs != null && tcpClientConfigs.Count > 0;
        bool hasMqttPub = mqttConfigs != null && mqttConfigs.Count > 0;
        bool hasMqttSub = mqttSubConfigs != null && mqttSubConfigs.Count > 0;
        bool hasBroker = brokerConfig != null && brokerConfig.Enabled;
        bool hasTlsWork = (brokerConfig != null && brokerConfig.UseTls) ||
                          (hasHttpOutboundWork && tlsCertificates != null && tlsCertificates.HasAnyCertificates);
        bool hasMqttWork = hasMqttPub || hasMqttSub || hasBroker || hasTlsWork;
        bool hasMbRead = modbusMasterConfigs != null && modbusMasterConfigs.Count > 0;
        bool hasMbWrite = modbusMasterWriteConfigs != null && modbusMasterWriteConfigs.Count > 0;
        bool hasMbPorts = modbusPortConfigs != null && modbusPortConfigs.Count > 0;
        bool hasSlavePort = modbusPortConfigs != null && modbusPortConfigs.Any(p => p.Role == ModbusPortRole.Slave && p.Enabled);
        bool hasModbusWork = hasMbRead || hasMbWrite || hasMbPorts || hasSlavePort;
        bool hasDtuWork = dtuConfig != null && dtuConfig.Enabled;
        ushort physicalRs485PortCount = 2;

        bool isMqttPubSupported = false;
        bool isMqttSubSupported = false;
        bool isMqttTlsSupported = false;
        bool isHttpCapSupported = false;
        bool isTcpCapSupported = false;
        SPLC_HardwareCapabilities caps = SPLC_HardwareCapabilities.NONE;
        Exception? capsReadException = null;

        bool hasCapabilitiesChecked = false;
        if (hasMqttWork || hasModbusWork || hasDtuWork || hasHttpSlotWork || hasTcpSlotWork || mqttConfigs != null || brokerConfig != null || mqttSubConfigs != null || tcpClientConfigs != null)
        {
            hasCapabilitiesChecked = true;
            try
            {
                progressLogger?.Invoke($"[CAPS] Reading hardware capabilities at 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}...");
                // Kiểm tra năng lực phần cứng thực tế qua thanh ghi HardwareCapabilities tại 0x0A08
                var rawCaps = await _client.ReadHoldingRegistersAsync(
                    slaveId,
                    ModbusRegisterMap.HardwareCapabilitiesAddress,
                    ModbusRegisterMap.HardwareCapabilitiesLength,
                    cancellationToken).ConfigureAwait(false);

                if (rawCaps != null && rawCaps.Length >= ModbusRegisterMap.HardwareCapabilitiesLength)
                {
                    caps = RegisterCodec.DecodeHardwareCapabilities(rawCaps);
                    isMqttPubSupported = (caps & SPLC_HardwareCapabilities.MQTT_PUB) != 0;
                    isMqttSubSupported = (caps & SPLC_HardwareCapabilities.MQTT_SUB) != 0;
                    isMqttTlsSupported = (caps & SPLC_HardwareCapabilities.MQTT_TLS_CERT) != 0;
                    isHttpCapSupported = (caps & SPLC_HardwareCapabilities.HTTP_CLIENT) != 0;
                    isTcpCapSupported = (caps & SPLC_HardwareCapabilities.TCP_CLIENT) != 0;
                    progressLogger?.Invoke($"[CAPS] MCU capabilities: 0x{(uint)caps:X8} (MQTT_PUB: {isMqttPubSupported}, MQTT_SUB: {isMqttSubSupported}, MQTT_TLS: {isMqttTlsSupported}, HTTP: {isHttpCapSupported}, TCP: {isTcpCapSupported})");
                }
                else
                {
                    progressLogger?.Invoke($"[CAPS WARNING] Empty or short response when reading 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}.");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                capsReadException = ex;
                isMqttPubSupported = false;
                isMqttSubSupported = false;
                isMqttTlsSupported = false;
                progressLogger?.Invoke($"[CAPS WARNING] Error reading 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}: {ex.Message}");
            }

            // Cơ chế an toàn Fail-Fast: Chặn triển khai nếu dự án có dùng hoặc xóa phân vùng MQTT/HTTP V3 nhưng phần cứng không đáp ứng
            bool hasOutboundClearWork = (mqttConfigs != null && isMqttPubSupported) || (httpClientConfigs != null && isHttpCapSupported);
            if (hasMqttWork || hasHttpOutboundWork || hasOutboundClearWork)
            {
                if (capsReadException != null)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Communication error reading hardware capabilities at 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}: {capsReadException.Message}. Deployment aborted for safety.");
                }

                if (hasHttpOutboundWork && !isHttpCapSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not support HTTP Client (Reported caps: 0x{(uint)caps:X8}, missing HTTP_CLIENT 0x1000 at 0x0A08). Deployment aborted for safety.");
                }

                if (hasTcpSlotWork && !isTcpCapSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not support TCP Client (Reported caps: 0x{(uint)caps:X8}, missing TCP_CLIENT 0x00020000 at 0x0A08). Deployment aborted for safety.");
                }

                if (hasMqttPub && !isMqttPubSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not support MQTT Telemetry PUB (Reported caps: 0x{(uint)caps:X8}, missing SPLC_CAP_MQTT_PUB at 0x0A08). Deployment aborted for safety.");
                }

                if (hasMqttSub && !isMqttSubSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not support MQTT Inbound SUB (Reported caps: 0x{(uint)caps:X8}, missing SPLC_CAP_MQTT_SUB at 0x0A08). Deployment aborted for safety.");
                }

                if (hasTlsWork && !isMqttTlsSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not declare MQTT TLS Certificate capability (Reported caps: 0x{(uint)caps:X8}, missing SPLC_CAP_MQTT_TLS_CERT 0x0080 at 0x0A08). Deployment aborted for safety.");
                }

                // Kiểm tra WireProfile tại 0x0020 (đúng kiến trúc DeviceResourceInfo): Option A yêu cầu WireProfile >= 3
                var rawWireProfile = await _client.ReadHoldingRegistersAsync(
                    slaveId,
                    ModbusRegisterMap.DeviceResourceInfoAddress,
                    1,
                    cancellationToken).ConfigureAwait(false);
                ushort wireProfile = (rawWireProfile != null && rawWireProfile.Length > 0) ? rawWireProfile[0] : (ushort)0;
                if (wireProfile < ModbusRegisterMap.WireProfileV3)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device firmware reports WireProfile V{wireProfile} at 0x{ModbusRegisterMap.DeviceResourceInfoAddress:X04}. Option A unified communication requires WireProfile V{ModbusRegisterMap.WireProfileV3}. Please upgrade firmware.");
                }

                if (hasBroker && !isMqttPubSupported && !isMqttSubSupported)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not declare any MQTT capability (Reported caps: 0x{(uint)caps:X8}, missing MQTT_PUB/SUB at 0x0A08). Deployment aborted for safety.");
                }
            }

            // Cơ chế an toàn Fail-Fast: Chặn triển khai nếu dự án dùng Modbus Master nhưng phần cứng không đáp ứng
            if (hasModbusWork)
            {
                if (capsReadException != null && (hasMbRead || hasMbWrite || hasSlavePort))
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Communication error reading hardware capabilities at 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}: {capsReadException.Message}. Modbus deployment aborted for safety.");
                }

                try
                {
                    var rawPortRegs = await _client.ReadHoldingRegistersAsync(
                        slaveId,
                        ModbusRegisterMap.Rs485PhysicalPortCountAddress,
                        ModbusRegisterMap.Rs485PhysicalPortCountLength,
                        cancellationToken).ConfigureAwait(false);

                    if (rawPortRegs != null && rawPortRegs.Length >= ModbusRegisterMap.Rs485PhysicalPortCountLength)
                    {
                        physicalRs485PortCount = rawPortRegs[0];
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Fallback an toàn cho firmware đời cũ
                    bool hasMbCap = (caps & SPLC_HardwareCapabilities.MODBUS_MASTER) != 0;
                    physicalRs485PortCount = hasMbCap ? (ushort)2 : (ushort)0;
                }

                bool isModbusMasterSupported = (caps & SPLC_HardwareCapabilities.MODBUS_MASTER) != 0;
                if (!isModbusMasterSupported && (hasMbRead || hasMbWrite))
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not declare Modbus Master capability (Reported caps: 0x{(uint)caps:X8}, missing SPLC_CAP_MODBUS_MASTER at 0x0A08). Deployment aborted for safety.");
                }

                if (hasSlavePort && (caps & SPLC_HardwareCapabilities.MODBUS_SLAVE) == 0)
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        $"Device does not support Modbus Slave (Reported caps: 0x{(uint)caps:X8}, missing SPLC_CAP_MODBUS_SLAVE at 0x0A08). Deployment aborted for safety.");
                }

                if (physicalRs485PortCount == 0 && (hasMbRead || hasMbWrite))
                {
                    return new RuleDeployResult(
                        false,
                        (ushort)SPLC_CommandStatus.ERROR,
                        SPLC_ErrorCode.UNSUPPORTED,
                        0,
                        "Device declares 0 physical RS-485 ports (0x0A0A). Modbus Master deployment aborted for safety.");
                }

                if (hasMbRead)
                {
                    var invalidRead = modbusMasterConfigs!.FirstOrDefault(c => c.PortIndex >= physicalRs485PortCount);
                    if (invalidRead != null)
                    {
                        return new RuleDeployResult(
                            false,
                            (ushort)SPLC_CommandStatus.ERROR,
                            SPLC_ErrorCode.UNSUPPORTED,
                            0,
                            $"Modbus Master Read block targets Port {invalidRead.PortIndex + 1}, exceeding device's physical RS-485 port count ({physicalRs485PortCount}). Deployment aborted for safety.");
                    }
                }

                if (hasMbWrite)
                {
                    var invalidWrite = modbusMasterWriteConfigs!.FirstOrDefault(c => c.PortIndex >= physicalRs485PortCount);
                    if (invalidWrite != null)
                    {
                        return new RuleDeployResult(
                            false,
                            (ushort)SPLC_CommandStatus.ERROR,
                            SPLC_ErrorCode.UNSUPPORTED,
                            0,
                            $"Modbus Master Write block targets Port {invalidWrite.PortIndex + 1}, exceeding device's physical RS-485 port count ({physicalRs485PortCount}). Deployment aborted for safety.");
                    }
                }
            }
        }

        // 3.1 Nạp cấu hình Outbound Communication slots (MQTT_PUB BlockKind=0 + HTTP_CLIENT BlockKind=1)
        bool isHttpSupported = (caps & SPLC_HardwareCapabilities.HTTP_CLIENT) != 0;
        bool hasOutboundWrite = (isMqttPubSupported && mqttConfigs != null) || (isHttpSupported && httpClientConfigs != null);
        if (hasOutboundWrite)
        {
            int pubCount = (isMqttPubSupported && mqttConfigs != null)
                ? Math.Min(mqttConfigs.Count, layout.Outbound.Count)
                : 0;
            int httpCount = (isHttpSupported && httpClientConfigs != null)
                ? Math.Min(httpClientConfigs.Count, layout.Outbound.Count - pubCount)
                : 0;

            int slotIdx = 0;
            var zeroHeaderRegs = new ushort[layout.HttpHeaders.Stride];
            for (int i = 0; i < pubCount; i++, slotIdx++)
            {
                var blockRegs = new ushort[layout.Outbound.Stride];
                MqttTelemetryCodec.EncodeBlock(mqttConfigs![i], blockRegs);

                ushort blockStartAddr = layout.Outbound.GetBlockAddress(slotIdx);
                progressLogger?.Invoke($"[MQTT PUB] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (Outbound Slot {slotIdx}, BlockKind=0)...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(blockStartAddr, blockRegs.AsMemory());
                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }

                // Non-HTTP slot must zero all 48 registers of its HTTP Headers window (else Firmware COMMIT returns error 5)
                if (slotIdx < layout.HttpHeaders.Count)
                {
                    ushort hdrAddr = layout.HttpHeaders.GetBlockAddress(slotIdx);
                    await _client.WriteMultipleRegistersAsync(slaveId, hdrAddr, zeroHeaderRegs.AsMemory(), cancellationToken).ConfigureAwait(false);
                }
            }

            for (int i = 0; i < httpCount; i++, slotIdx++)
            {
                var blockRegs = new ushort[layout.Outbound.Stride];
                MqttTelemetryCodec.EncodeHttpBlock(httpClientConfigs![i], blockRegs, layout.Outbound.Stride, limits.HttpBodyMaxChars, limits.HttpUrlMaxChars);

                ushort blockStartAddr = layout.Outbound.GetBlockAddress(slotIdx);
                progressLogger?.Invoke($"[HTTP CLIENT] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (Outbound Slot {slotIdx}, BlockKind=1)...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(blockStartAddr, blockRegs.AsMemory());
                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }

                if (slotIdx < layout.HttpHeaders.Count)
                {
                    var hdrRegs = new ushort[layout.HttpHeaders.Stride];
                    if (httpClientConfigs[i].Enabled)
                    {
                        MqttTelemetryCodec.EncodeHttpHeadersWindow(httpClientConfigs[i].CustomHeaders, hdrRegs, limits.HttpHeadersMaxChars);
                    }
                    ushort hdrAddr = layout.HttpHeaders.GetBlockAddress(slotIdx);
                    var hdrChunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(hdrAddr, hdrRegs.AsMemory());
                    foreach (var (chunkAddress, chunkMemory) in hdrChunks)
                    {
                        await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            // Vô hiệu hóa (disable) các slot Outbound cũ không còn nằm trong cấu hình triển khai và xóa trắng 48 reg Headers
            for (int j = slotIdx; j < layout.Outbound.Count; j++)
            {
                ushort staleBlockAddr = layout.Outbound.GetBlockAddress(j);
                await _client.WriteSingleRegisterAsync(slaveId, staleBlockAddr, 0, cancellationToken).ConfigureAwait(false);
                if (j < layout.HttpHeaders.Count)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, layout.HttpHeaders.GetBlockAddress(j), zeroHeaderRegs.AsMemory(), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        // 3.2 Nạp cấu hình MQTT Inbound Subscribe blocks nếu thiết bị hỗ trợ SUB (SPLC-SPEC-MQTT-002)
        if (isMqttSubSupported && mqttSubConfigs != null)
        {
            int blockCount = Math.Min(mqttSubConfigs.Count, layout.MqttSubscribe.Count);
            for (int i = 0; i < blockCount; i++)
            {
                var blockRegs = new ushort[layout.MqttSubscribe.Stride];
                MqttSubscriptionCodec.EncodeBlock(mqttSubConfigs[i], blockRegs);

                ushort blockStartAddr = layout.MqttSubscribe.GetBlockAddress(i);
                progressLogger?.Invoke($"[MQTT SUB] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (Block {i})...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                    blockStartAddr,
                    blockRegs.AsMemory());

                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }

            // Vô hiệu hóa (disable) các khối MQTT SUB cũ không còn nằm trong cấu hình triển khai
            for (int j = blockCount; j < layout.MqttSubscribe.Count; j++)
            {
                ushort staleBlockAddr = layout.MqttSubscribe.GetBlockAddress(j);
                await _client.WriteSingleRegisterAsync(slaveId, staleBlockAddr, 0, cancellationToken).ConfigureAwait(false);
            }
        }

        // 3.3 Nạp cấu hình MQTT Broker nếu thiết bị hỗ trợ ít nhất một phân hệ MQTT
        if ((isMqttPubSupported || isMqttSubSupported) && brokerConfig != null)
        {
            var brokerRegs = new ushort[layout.MqttBroker.Stride];
            MqttBrokerConfigCodec.Encode(brokerConfig, brokerRegs);

            progressLogger?.Invoke($"[MQTT Broker] Writing {brokerRegs.Length} registers to 0x{layout.MqttBroker.BaseAddress:X04} (Host: {brokerConfig.Host}, Port: {brokerConfig.Port})...");
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                layout.MqttBroker.BaseAddress,
                brokerRegs.AsMemory());

            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        // 3.4 Nạp cấu hình & phân đoạn chứng chỉ MQTT TLS / mTLS (0x2580 - 0x25C6) nếu có
        if (hasTlsWork && isMqttTlsSupported)
        {
            var tlsResult = await DeployTlsCertificatesAsync(
                slaveId,
                brokerConfig,
                tlsCertificates,
                cancellationToken,
                progressLogger).ConfigureAwait(false);

            if (!tlsResult.IsSuccess)
            {
                return tlsResult;
            }
        }

        // 4.1 Nạp cấu hình Modbus RTU Master blocks nếu có
        if (modbusMasterConfigs != null && modbusMasterConfigs.Count > 0)
        {
            int blockCount = Math.Min(modbusMasterConfigs.Count, layout.ModbusRead.Count);
            for (int i = 0; i < blockCount; i++)
            {
                var blockRegs = new ushort[layout.ModbusRead.Stride];
                ModbusMasterCodec.EncodeBlock(modbusMasterConfigs[i], blockRegs, layout.ModbusRead.Stride, layout.ModbusRead.MaxPins);

                ushort blockStartAddr = layout.ModbusRead.GetBlockAddress(i);
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                    blockStartAddr,
                    blockRegs.AsMemory());

                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }

            // Vô hiệu hóa (disable) các khối Modbus Master cũ không còn trong cấu hình
            for (int j = blockCount; j < layout.ModbusRead.Count; j++)
            {
                ushort staleBlockAddr = layout.ModbusRead.GetBlockAddress(j);
                await _client.WriteSingleRegisterAsync(slaveId, staleBlockAddr, 0, cancellationToken).ConfigureAwait(false);
            }
        }

        // 4.2 Nạp cấu hình Modbus RTU Master Write blocks nếu có
        if (modbusMasterWriteConfigs != null && modbusMasterWriteConfigs.Count > 0)
        {
            int blockCount = Math.Min(modbusMasterWriteConfigs.Count, layout.ModbusWrite.Count);
            for (int i = 0; i < blockCount; i++)
            {
                var blockRegs = new ushort[layout.ModbusWrite.Stride];
                ModbusMasterCodec.EncodeWriteBlock(modbusMasterWriteConfigs[i], blockRegs, layout.ModbusWrite.Stride, layout.ModbusWrite.MaxPins);

                ushort blockStartAddr = layout.ModbusWrite.GetBlockAddress(i);
                progressLogger?.Invoke($"[MB WRITE] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (Block {i})...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                    blockStartAddr,
                    blockRegs.AsMemory());

                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }

            // Vô hiệu hóa các khối Modbus Master Write cũ không còn trong cấu hình (xóa sạch stride thanh ghi về 0)
            var zeroMmwBlock = new ushort[layout.ModbusWrite.Stride];
            for (int j = blockCount; j < layout.ModbusWrite.Count; j++)
            {
                ushort staleBlockAddr = layout.ModbusWrite.GetBlockAddress(j);
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(staleBlockAddr, zeroMmwBlock.AsMemory());
                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        // 4.3 Nạp cấu hình PULSE_OUT / Direct Write blocks nếu có
        if (directWriteConfigs != null && directWriteConfigs.Count > 0)
        {
            int blockCount = Math.Min(directWriteConfigs.Count, layout.DirectWrite.Count);
            for (int i = 0; i < blockCount; i++)
            {
                var blockRegs = new ushort[layout.DirectWrite.Stride];
                DirectWriteCodec.EncodeBlock(directWriteConfigs[i], blockRegs);

                ushort blockStartAddr = layout.DirectWrite.GetBlockAddress(i);
                progressLogger?.Invoke($"[PULSE_OUT] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (Block {i})...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                    blockStartAddr,
                    blockRegs.AsMemory());

                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }

            // Vô hiệu hóa các khối PULSE_OUT cũ không còn trong cấu hình (xóa sạch stride thanh ghi về 0)
            var zeroPulseBlock = new ushort[layout.DirectWrite.Stride];
            for (int j = blockCount; j < layout.DirectWrite.Count; j++)
            {
                ushort staleBlockAddr = layout.DirectWrite.GetBlockAddress(j);
                await _client.WriteMultipleRegistersAsync(slaveId, staleBlockAddr, zeroPulseBlock, cancellationToken).ConfigureAwait(false);
            }
        }

        // 4.4 Nạp cấu hình Cổng RS-485 Modbus Master nếu có (SPLC-SPEC-MBM-003)
        if (modbusPortConfigs != null && modbusPortConfigs.Count > 0)
        {
            var portRegs = new ushort[layout.Rs485Ports.Count * layout.Rs485Ports.Stride];
            ModbusPortConfigCodec.EncodeAllPorts(modbusPortConfigs, portRegs);

            progressLogger?.Invoke($"[RS-485 Ports] Writing {portRegs.Length} registers to 0x{layout.Rs485Ports.BaseAddress:X04} (Multi-Port Config)...");
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                layout.Rs485Ports.BaseAddress,
                portRegs.AsMemory());

            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        // 4.4.1 Bảng Ánh Xạ Modbus Slave (0x1500 cũ) đã bị hủy bỏ theo kiến trúc Fixed Memory Map v2.12.0 (Zero Legacy)
        // Firmware sử dụng bản đồ cố định được nạp sẵn từ nhà máy (O(1) direct dispatch), không còn nạp bảng 0x1500.

        // 4.5 Nạp cấu hình MQTT Will Message nếu có
        var effectiveWill = mqttWillConfig ?? dtuConfig?.MqttWillConfig;
        if (effectiveWill != null && effectiveWill.Enabled)
        {
            var willRegs = new ushort[layout.MqttWill.Stride];
            MqttWillConfigCodec.Encode(effectiveWill, willRegs);
            progressLogger?.Invoke($"[MQTT LWT] Writing {willRegs.Length} registers to 0x{layout.MqttWill.BaseAddress:X04} (Will Topic: {effectiveWill.Topic})...");
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                layout.MqttWill.BaseAddress,
                willRegs.AsMemory());
            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (effectiveWill != null && !effectiveWill.Enabled)
        {
            // Vô hiệu hóa (disable) an toàn theo SPLC-SPEC-MQTT-004: ghi stride registers về 0 (will_control = 0)
            var zeroWillRegs = new ushort[layout.MqttWill.Stride];
            progressLogger?.Invoke($"[MQTT LWT] Disabling LWT: clearing {zeroWillRegs.Length} registers at 0x{layout.MqttWill.BaseAddress:X04}...");
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                layout.MqttWill.BaseAddress,
                zeroWillRegs.AsMemory());
            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        // 4.5.1 Nạp & xác thực toàn cục cấu hình MQTT/HTTP IIoT qua Magic 0xA5A5
        bool hasMqttDeployment = (isMqttPubSupported && mqttConfigs != null) ||
                                 (isMqttSubSupported && mqttSubConfigs != null) ||
                                 brokerConfig != null ||
                                 (effectiveWill != null && effectiveWill.Enabled);
        bool hasHttpOutboundDeployment = isHttpSupported && httpClientConfigs != null && httpClientConfigs.Count > 0;

        if ((hasMqttDeployment && (isMqttPubSupported || isMqttSubSupported)) || hasHttpOutboundDeployment || hasOutboundWrite)
        {
            var commitFailResult = await CommitGlobalCommunicationAsync(slaveId, progressLogger, layout, cancellationToken).ConfigureAwait(false);
            if (commitFailResult != null)
            {
                return commitFailResult;
            }
        }

        // 5. Tiến hành Staging và Commit Rule Table trước khi kích hoạt TCP Client & DTU Routing
        // để đảm bảo Rule Engine đã sẵn sàng bắt cạnh lên (ON_RISE) của các cờ trạng thái TCP/HTTP ngay từ chu kỳ quét đầu tiên.
        var ruleResult = await DeployRulesAsync(slaveId, rules, cancellationToken).ConfigureAwait(false);
        if (!ruleResult.IsSuccess)
        {
            return ruleResult;
        }

        // 5.5 Nạp TCP Client độc lập & xác thực qua Global Commit sau khi Rule Table đã sẵn sàng
        bool hasTcpSlotWrite = isTcpCapSupported && tcpClientConfigs != null;
        if (hasTcpSlotWrite)
        {
            int tcpCount = Math.Min(tcpClientConfigs!.Count, layout.TcpClient.Count);
            for (int i = 0; i < tcpCount; i++)
            {
                var blockRegs = new ushort[layout.TcpClient.Stride];
                TcpClientCodec.Encode(tcpClientConfigs[i], blockRegs);

                ushort blockStartAddr = layout.TcpClient.GetBlockAddress(i);
                progressLogger?.Invoke($"[TCP CLIENT] Writing {blockRegs.Length} registers to 0x{blockStartAddr:X04} (TCP Slot {i})...");
                var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(blockStartAddr, blockRegs.AsMemory());
                foreach (var (chunkAddress, chunkMemory) in chunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }

            for (int j = tcpCount; j < layout.TcpClient.Count; j++)
            {
                ushort staleBlockAddr = layout.TcpClient.GetBlockAddress(j);
                await _client.WriteSingleRegisterAsync(slaveId, staleBlockAddr, 0, cancellationToken).ConfigureAwait(false);
            }

            var tcpCommitFail = await CommitGlobalCommunicationAsync(slaveId, progressLogger, layout, cancellationToken).ConfigureAwait(false);
            if (tcpCommitFail != null)
            {
                return tcpCommitFail;
            }
        }

        // 6. Nạp hoặc xóa sạch cấu hình DTU Gateway (0x1640 - 0x16BF) nếu phần cứng hỗ trợ (SPLC-SPEC-DTU-001)
        if (!hasCapabilitiesChecked)
        {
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
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Minimal test mocks without 0x0A08 keep caps = NONE
            }
        }

        bool isDtuSupported = (caps & SPLC_HardwareCapabilities.TRANSPARENT_STREAM) != 0;
        if (dtuConfig != null && dtuConfig.Enabled)
        {
            if (!isDtuSupported)
            {
                progressLogger?.Invoke($"[DTU NOTICE] Connected device does not declare DTU Gateway capability (Caps: 0x{(uint)caps:X8} at 0x{ModbusRegisterMap.HardwareCapabilitiesAddress:X04}). Safely skipping DTU partition 0x1640..0x16BF.");
            }
            else
            {
                // A. TCP Socket Client/Server (0x1640) — HTTP Client uses unified Option A slots (0x2000..0x33FF)
                bool hasActiveTcp = dtuConfig.TcpConfig != null && (dtuConfig.UplinkMode == DtuUplinkMode.TcpClient || dtuConfig.UplinkMode == DtuUplinkMode.TcpServer || dtuConfig.TcpConfig.Enabled);
                if (hasActiveTcp)
                {
                    var tcpRegs = new ushort[layout.DtuTcp.Stride];
                    DtuConfigCodec.EncodeTcp(dtuConfig.TcpConfig!, tcpRegs);
                    progressLogger?.Invoke($"[DTU TCP] Writing {tcpRegs.Length} registers to 0x{layout.DtuTcp.BaseAddress:X04} ({dtuConfig.TcpConfig!.SocketMode} Port: {dtuConfig.TcpConfig.RemotePort})...");
                    var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                        layout.DtuTcp.BaseAddress,
                        tcpRegs.AsMemory());
                    foreach (var (chunkAddress, chunkMemory) in chunks)
                    {
                        await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    var zeroTcpRegs = new ushort[layout.DtuTcp.Stride];
                    var zeroTcpChunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                        layout.DtuTcp.BaseAddress,
                        zeroTcpRegs.AsMemory());
                    foreach (var (chunkAddress, chunkMemory) in zeroTcpChunks)
                    {
                        await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                    }
                }

                // C. Routing & Serial Mode
                var routingRegs = new ushort[layout.DtuRouting.Stride];
                DtuConfigCodec.EncodeRouting(dtuConfig, routingRegs);
                progressLogger?.Invoke($"[DTU ROUTING] Writing {routingRegs.Length} registers to 0x{layout.DtuRouting.BaseAddress:X04} (Serial: {dtuConfig.SerialMode}, Uplink: {dtuConfig.UplinkMode})...");
                var routingChunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                    layout.DtuRouting.BaseAddress,
                    routingRegs.AsMemory());
                foreach (var (chunkAddress, chunkMemory) in routingChunks)
                {
                    await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        else if (isDtuSupported)
        {
            // Dọn sạch DTU TCP & Routing khi user xóa hết TCP/HTTP DTU khỏi project
            var zeroTcpRegs = new ushort[layout.DtuTcp.Stride];
            foreach (var (chunkAddress, chunkMemory) in ModbusChunkPlanner.PlanWriteChunks<ushort>(layout.DtuTcp.BaseAddress, zeroTcpRegs.AsMemory()))
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }

            var zeroRoutingRegs = new ushort[layout.DtuRouting.Stride];
            foreach (var (chunkAddress, chunkMemory) in ModbusChunkPlanner.PlanWriteChunks<ushort>(layout.DtuRouting.BaseAddress, zeroRoutingRegs.AsMemory()))
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        return ruleResult;
    }

    public async Task<RuleDeployResult> DeployRulesAsync(
        byte slaveId,
        IReadOnlyList<RuleRecordDto> rules,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Count > ModbusRegisterMap.MaxRules)
        {
            return new RuleDeployResult(
                IsSuccess: false,
                ConfigStatus: 4,
                ErrorCode: SPLC_ErrorCode.INVALID_PARAMETER,
                ErrorMessage: $"Rule count ({rules.Count}) exceeds maximum capacity of {ModbusRegisterMap.MaxRules} rules."
            );
        }

        ushort ruleCount = (ushort)rules.Count;
        int totalRegisters = ruleCount * ModbusRegisterMap.RegistersPerRule;

        // 1. Mã hóa toàn bộ RuleRecordDto thành mảng thanh ghi và tính CRC-16/MODBUS
        var stagingRegisters = new ushort[totalRegisters];
        if (ruleCount > 0)
        {
            var ruleArray = rules is RuleRecordDto[] arr ? arr : rules.ToArray();
            RegisterCodec.EncodeRuleRecords(ruleArray, stagingRegisters);
        }

        ushort expectedCrc = Crc16Modbus.ComputeFromRegisters(stagingRegisters);

        // 2. Bước 1 (R10): Ghi RULE_COUNT_STAGED (0x9002) và EXPECTED_CRC16 (0x9003)
        ushort[] transferInfo = [ruleCount, expectedCrc];
        await _client.WriteMultipleRegistersAsync(
            slaveId,
            ModbusRegisterMap.RuleCountStagedAddress,
            transferInfo,
            cancellationToken
        ).ConfigureAwait(false);

        // 3. Bước 2 (R10): Ghi STAGING_RULE_TABLE (0x9010) theo các chunks an toàn (16 regs = 1 rule)
        if (totalRegisters > 0)
        {
            var chunks = ModbusChunkPlanner.PlanWriteChunks<ushort>(
                ModbusRegisterMap.StagingRuleTableBaseAddress,
                stagingRegisters.AsMemory()
            );

            foreach (var (chunkAddress, chunkMemory) in chunks)
            {
                await _client.WriteMultipleRegistersAsync(slaveId, chunkAddress, chunkMemory, cancellationToken).ConfigureAwait(false);
            }
        }

        // Đọc phiên bản Active Rule Version hiện tại trước khi commit để kiểm chứng sau commit
        ushort initialVersion = 0;
        try
        {
            var initVerRegs = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.ActiveRuleVersionAddress,
                1,
                cancellationToken
            ).ConfigureAwait(false);
            if (initVerRegs.Length > 0)
            {
                initialVersion = initVerRegs[0];
            }
        }
        catch
        {
            // Bỏ qua lỗi đọc phiên bản ban đầu nếu thiết bị chưa có phiên bản
        }

        // 4. Bước 3 (R10): Ghi COMMIT_COMMAND (0xA000) với Magic 0xA5A5
        await _client.WriteSingleRegisterAsync(
            slaveId,
            ModbusRegisterMap.CommitCommandAddress,
            ModbusRegisterMap.CommitMagic,
            cancellationToken
        ).ConfigureAwait(false);

        // 5. Bước 4 (R10): Chờ MCU xác thực CRC và kiểm tra trạng thái CONFIG_STATUS
        return await WaitForCommitCompletionAsync(slaveId, initialVersion, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RuleDeployResult> WaitForCommitCompletionAsync(byte slaveId, ushort initialVersion, CancellationToken cancellationToken)
    {
        var timeoutAt = DateTime.UtcNow.AddSeconds(5);

        while (DateTime.UtcNow < timeoutAt)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var statusRegs = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.ConfigStatusAddress,
                2, // Đọc cả CONFIG_STATUS (0x9000) và CONFIG_ERROR_CODE (0x9001)
                cancellationToken
            ).ConfigureAwait(false);

            ushort status = statusRegs[0];
            var errorCode = (SPLC_ErrorCode)statusRegs[1];

            // 0=IDLE, 1=RECEIVING, 2=VERIFYING, 3=READY, 4=ERROR
            if (status == 4) // ERROR
            {
                return new RuleDeployResult(
                    IsSuccess: false,
                    ConfigStatus: status,
                    ErrorCode: errorCode,
                    ErrorMessage: $"MCU commit failed with error code: {errorCode}"
                );
            }

            var verRegs = await _client.ReadHoldingRegistersAsync(
                slaveId,
                ModbusRegisterMap.ActiveRuleVersionAddress,
                1,
                cancellationToken
            ).ConfigureAwait(false);
            ushort currentVersion = verRegs.Length > 0 ? verRegs[0] : (ushort)0;

            if (status == 3 && (currentVersion != initialVersion || (initialVersion == 0 && currentVersion > 0)))
            {
                return new RuleDeployResult(
                    IsSuccess: true,
                    ConfigStatus: status,
                    ErrorCode: SPLC_ErrorCode.NONE,
                    ActiveVersion: currentVersion
                );
            }

            await Task.Delay(35, cancellationToken).ConfigureAwait(false);
        }

        return new RuleDeployResult(
            IsSuccess: false,
            ConfigStatus: 4,
            ErrorCode: SPLC_ErrorCode.BUSY,
            ErrorMessage: $"Timed out waiting for MCU to verify and commit staged rules (Active version remained at {initialVersion})."
        );
    }

    private async Task<RuleDeployResult> DeployTlsCertificatesAsync(
        byte slaveId,
        MqttBrokerConfigDto? brokerConfig,
        MqttTlsCertificatesDto? tlsCertificates,
        CancellationToken cancellationToken,
        Action<string>? progressLogger)
    {
        progressLogger?.Invoke($"[MQTT TLS] Checking MCU certificate status at 0x{ModbusRegisterMap.MqttCertActiveTypeMaskAddress:X04}...");

        var statusRegs = await _client.ReadHoldingRegistersAsync(
            slaveId,
            ModbusRegisterMap.MqttCertActiveTypeMaskAddress,
            4,
            cancellationToken).ConfigureAwait(false);

        ushort activeMask = statusRegs != null && statusRegs.Length >= 1 ? statusRegs[0] : (ushort)0;
        ushort storedCrcRootCa = statusRegs != null && statusRegs.Length >= 2 ? statusRegs[1] : (ushort)0;
        ushort storedCrcClientCert = statusRegs != null && statusRegs.Length >= 3 ? statusRegs[2] : (ushort)0;
        ushort storedCrcClientKey = statusRegs != null && statusRegs.Length >= 4 ? statusRegs[3] : (ushort)0;

        // 1. Đồng bộ Server Root CA
        if (tlsCertificates?.RootCaBytes != null && tlsCertificates.RootCaBytes.Length > 0)
        {
            var caResult = await SyncSingleCertificateAsync(
                slaveId,
                ModbusRegisterMap.MqttCertTypeRootCa,
                tlsCertificates.RootCaBytes,
                activeMaskBit: 0x0001,
                currentActiveMask: activeMask,
                storedCrc: storedCrcRootCa,
                cancellationToken,
                progressLogger).ConfigureAwait(false);

            if (!caResult.IsSuccess) return caResult;
        }

        // 2. Đồng bộ Mutual TLS (mTLS) Client Certificate & Client Key nếu được bật
        if (brokerConfig?.UseMtls == true)
        {
            if (tlsCertificates?.ClientCertBytes != null && tlsCertificates.ClientCertBytes.Length > 0)
            {
                var clientCertResult = await SyncSingleCertificateAsync(
                    slaveId,
                    ModbusRegisterMap.MqttCertTypeClientCert,
                    tlsCertificates.ClientCertBytes,
                    activeMaskBit: 0x0002,
                    currentActiveMask: activeMask,
                    storedCrc: storedCrcClientCert,
                    cancellationToken,
                    progressLogger).ConfigureAwait(false);

                if (!clientCertResult.IsSuccess) return clientCertResult;
            }

            if (tlsCertificates?.ClientKeyBytes != null && tlsCertificates.ClientKeyBytes.Length > 0)
            {
                var clientKeyResult = await SyncSingleCertificateAsync(
                    slaveId,
                    ModbusRegisterMap.MqttCertTypeClientKey,
                    tlsCertificates.ClientKeyBytes,
                    activeMaskBit: 0x0004,
                    currentActiveMask: activeMask,
                    storedCrc: storedCrcClientKey,
                    cancellationToken,
                    progressLogger).ConfigureAwait(false);

                if (!clientKeyResult.IsSuccess) return clientKeyResult;
            }
        }

        return new RuleDeployResult(true, 0, SPLC_ErrorCode.NONE, 0);
    }

    private async Task<RuleDeployResult> SyncSingleCertificateAsync(
        byte slaveId,
        byte certType,
        byte[] certBytes,
        ushort activeMaskBit,
        ushort currentActiveMask,
        ushort storedCrc,
        CancellationToken cancellationToken,
        Action<string>? progressLogger)
    {
        string certName = certType switch
        {
            ModbusRegisterMap.MqttCertTypeRootCa => "Root CA",
            ModbusRegisterMap.MqttCertTypeClientCert => "Client Certificate",
            ModbusRegisterMap.MqttCertTypeClientKey => "Client Private Key",
            _ => $"Certificate 0x{certType:X02}"
        };

        // 1. Tính toán CRC-16 Checksum của file chứng chỉ
        ushort localCrc = Crc16Modbus.Compute(certBytes);

        // 2. Kiểm tra Smart Sync Checksum: Nếu cert đã active và trùng khớp CRC-16 -> Bỏ qua
        bool isAlreadyActive = (currentActiveMask & activeMaskBit) != 0;
        if (isAlreadyActive && storedCrc == localCrc)
        {
            progressLogger?.Invoke($"[MQTT TLS] {certName} is up-to-date on MCU (CRC-16 matched: 0x{localCrc:X04}). Skipping chunk upload.");
            return new RuleDeployResult(true, 0, SPLC_ErrorCode.NONE, 0);
        }

        // 3. Phân mảnh chứng chỉ theo struct 128 bytes (64 registers)
        var chunks = TlsCertificateCodec.SliceCertificate(certType, certBytes);
        progressLogger?.Invoke($"[MQTT TLS] Slicing {certName} ({certBytes.Length} bytes) into {chunks.Count} chunks...");

        var chunkRegs = new ushort[ModbusRegisterMap.MqttCertChunkRegisters];

        for (int i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            TlsCertificateCodec.EncodeChunk(chunk, chunkRegs);

            const int maxRetries = 3;
            bool chunkAccepted = false;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                // Ghi 64 thanh ghi vào phân vùng Cert Staging (0x2580)
                await _client.WriteMultipleRegistersAsync(
                    slaveId,
                    ModbusRegisterMap.MqttCertStagingBaseAddress,
                    chunkRegs,
                    cancellationToken).ConfigureAwait(false);

                // Đọc phản hồi ACK (0x25C0) và Trạng thái lỗi (0x25C1)
                var ackRegs = await _client.ReadHoldingRegistersAsync(
                    slaveId,
                    ModbusRegisterMap.MqttCertAckAddress,
                    2,
                    cancellationToken).ConfigureAwait(false);

                if (ackRegs != null && ackRegs.Length >= 2)
                {
                    ushort ackIndex = ackRegs[0];
                    ushort statusCode = ackRegs[1];

                    if (statusCode == 0 && ackIndex == chunk.ChunkIndex)
                    {
                        chunkAccepted = true;
                        break;
                    }

                    progressLogger?.Invoke($"[MQTT TLS WARNING] {certName} Chunk {i} attempt {attempt}/{maxRetries} failed (ACK={ackIndex}, Status={statusCode}). Retrying...");
                }
            }

            if (!chunkAccepted)
            {
                return new RuleDeployResult(
                    false,
                    (ushort)SPLC_CommandStatus.ERROR,
                    SPLC_ErrorCode.FLASH,
                    0,
                    $"Failed to stage {certName} chunk {i}/{chunks.Count} after {maxRetries} attempts.");
            }
        }

        // 4. Phát lệnh Atomic Commit (ghi 0xA5A5 vào 0x0F42)
        progressLogger?.Invoke($"[MQTT TLS] Emitting Atomic Commit magic 0xA5A5 to 0x{ModbusRegisterMap.MqttCertCommitAddress:X04} for {certName}...");
        await _client.WriteSingleRegisterAsync(
            slaveId,
            ModbusRegisterMap.MqttCertCommitAddress,
            ModbusRegisterMap.MqttCertCommitMagic,
            cancellationToken).ConfigureAwait(false);

        // 5. Xác thực sau commit
        var verifyRegs = await _client.ReadHoldingRegistersAsync(
            slaveId,
            ModbusRegisterMap.MqttCertStatusAddress,
            3,
            cancellationToken).ConfigureAwait(false);

        if (verifyRegs != null && verifyRegs.Length >= 3)
        {
            ushort status = verifyRegs[0];
            ushort newMask = verifyRegs[2];

            if (status != 0 || (newMask & activeMaskBit) == 0)
            {
                return new RuleDeployResult(
                    false,
                    (ushort)SPLC_CommandStatus.ERROR,
                    SPLC_ErrorCode.FLASH,
                    0,
                    $"MCU reported error finalizing {certName} commit (Status={status}, ActiveMask=0x{newMask:X04}).");
            }
        }

        progressLogger?.Invoke($"[MQTT TLS OK] {certName} committed successfully to MCU Flash (CRC-16: 0x{localCrc:X04}).");
        return new RuleDeployResult(true, 0, SPLC_ErrorCode.NONE, 0);
    }

    private async Task<RuleDeployResult?> CommitGlobalCommunicationAsync(
        byte slaveId,
        Action<string>? progressLogger,
        WireBlockLayout layout,
        CancellationToken cancellationToken)
    {
        ushort commitCmdAddr = layout.MqttCommit.BaseAddress;
        ushort commitStatusAddr = (ushort)(layout.MqttCommit.BaseAddress + 1);
        progressLogger?.Invoke($"[MQTT COMMIT] Emitting Global Commit magic 0xA5A5 to 0x{commitCmdAddr:X04}...");
        await _client.WriteSingleRegisterAsync(
            slaveId,
            commitCmdAddr,
            ModbusRegisterMap.MqttGlobalCommitMagic,
            cancellationToken).ConfigureAwait(false);

        var commitStatusRegs = await _client.ReadHoldingRegistersAsync(
            slaveId,
            commitStatusAddr,
            2,
            cancellationToken).ConfigureAwait(false);

        ushort commitStatus = commitStatusRegs[0];
        ushort commitErrorCode = commitStatusRegs[1];

        if (commitStatus == 3 || commitErrorCode != 0) // 3 = ERROR; ErrorCode == 7 (FLASH) also must alert user even if Status == SUCCESS
        {
            string errMsg = commitErrorCode switch
            {
                1 => "Outbound block is enabled with an empty required target (MQTT topic or TCP remote_host) (TOPIC_EMPTY).",
                2 => "MQTT Broker or Last Will configuration was rejected (BROKER_INVALID).",
                3 => "Outbound template has invalid syntax or token (JSON_SYNTAX).",
                4 => "Outbound payload exceeds worst-case buffer limit (512B MQTT/HTTP or 255B TCP) (TOO_LONG).",
                5 => "Communication block has non-zero reserved registers (RESERVED_NONZERO).",
                6 => "Outbound slot has invalid field or unsupported configuration (INVALID_FIELD).",
                7 => "Configuration is active in RAM, but failed to save to Flash and will be lost on reboot. Please Deploy again (ERR_FLASH).",
                8 => "HTTP Client URL or TCP remote_host is empty or invalid (URL_INVALID / HOST_INVALID).",
                _ => $"Outbound Global Commit failed with error code 0x{commitErrorCode:X04}."
            };

            progressLogger?.Invoke($"[MQTT COMMIT ERROR] {errMsg}");
            return new RuleDeployResult(
                false,
                (ushort)SPLC_CommandStatus.ERROR,
                (SPLC_ErrorCode)commitErrorCode,
                0,
                $"MQTT Global Commit failed: {errMsg}");
        }

        progressLogger?.Invoke($"[MQTT COMMIT OK] Global MQTT configuration committed successfully (Status={commitStatus}).");
        return null;
    }
}
