using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Bộ mã hóa/giải mã không cấp phát bộ nhớ thừa cho cấu hình slot <c>TCP_CLIENT</c>
/// (<c>208</c> thanh ghi = <c>0x00D0</c> mỗi slot tại <c>0x3C00..0x3D9F</c>).
/// </summary>
public static class TcpClientCodec
{
    /// <summary>
    /// Mã hóa <see cref="TcpClientSlotConfigDto"/> thành 208 thanh ghi Modbus theo SPLC-SPEC-UNIFIED-OUTBOUND-V3 Mục 7.
    /// </summary>
    /// <param name="config">Cấu hình slot TCP Client.</param>
    /// <param name="destination">Vùng nhớ đích có kích thước tối thiểu 208 thanh ghi.</param>
    public static void Encode(TcpClientSlotConfigDto config, Span<ushort> destination)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (destination.Length < ModbusRegisterMap.TcpClientRegistersPerBlock)
        {
            throw new ArgumentException(
                $"Destination span must be at least {ModbusRegisterMap.TcpClientRegistersPerBlock} registers.",
                nameof(destination));
        }

        destination.Slice(0, ModbusRegisterMap.TcpClientRegistersPerBlock).Fill(0);

        // ControlFlags (+0): bit0=Enable, bit1=TriggerMode (0=Event,1=Cyclic), bit2..3=RegType (0=None,1=OnConnect), bit4..5=PayloadMode (2=Custom)
        ushort control = (ushort)(
            (config.Enabled ? 0x0001 : 0x0000)
            | (config.IsCyclicTrigger ? 0x0002 : 0x0000)
            | (((int)config.RegistrationType & 0x03) << 2)
            | (2 << 4)); // PayloadMode = 2 (Custom)

        destination[0] = control;
        destination[1] = config.RemotePort;
        destination[2] = config.ReconnectDelaySec;
        destination[3] = config.HeartbeatIntervalSec;
        destination[4] = config.IntervalSec;
        destination[5] = config.SendTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[6] = config.ConnectedTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[7] = config.BusyTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[8] = config.DoneTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[9] = config.ErrorTagIndex ?? ModbusRegisterMap.TagIndexNone;

        var tags = config.TagIndices is { Length: > 0 }
            ? config.TagIndices
            : (config.DataTagIndex.HasValue ? new[] { config.DataTagIndex.Value } : Array.Empty<ushort>());
        int tagCount = Math.Min(tags.Length, 8);
        destination[10] = (ushort)tagCount;
        for (int i = 0; i < 8; i++)
        {
            destination[11 + i] = i < tagCount ? tags[i] : ModbusRegisterMap.TagIndexNone;
        }
        // +19 reserved_0 = 0

        MqttTelemetryCodec.EncodePackedAscii(
            config.RemoteHost?.Trim() ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotRemoteHostOffsetRegisters, ModbusRegisterMap.TcpSlotRemoteHostRegisters),
            ModbusRegisterMap.TcpSlotRemoteHostMaxChars);

        MqttTelemetryCodec.EncodePackedAscii(
            config.HeartbeatPayload ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotHeartbeatOffsetRegisters, ModbusRegisterMap.TcpSlotHeartbeatRegisters),
            ModbusRegisterMap.TcpSlotHeartbeatMaxChars);

        MqttTelemetryCodec.EncodePackedAscii(
            config.RegistrationPayload ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotRegistrationOffsetRegisters, ModbusRegisterMap.TcpSlotRegistrationRegisters),
            ModbusRegisterMap.TcpSlotRegistrationMaxChars);

        // +76..+79 reserved_1 = 0

        MqttTelemetryCodec.EncodePackedAscii(
            config.CustomTemplate ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotTemplateOffsetRegisters, ModbusRegisterMap.TcpSlotTemplateRegisters),
            ModbusRegisterMap.TcpSlotTemplateMaxChars);
    }

    /// <summary>
    /// Giải mã 208 thanh ghi Modbus thành <see cref="TcpClientSlotConfigDto"/>.
    /// </summary>
    /// <param name="source">Vùng nhớ nguồn có kích thước tối thiểu 208 thanh ghi.</param>
    /// <param name="blockIndex">Chỉ số slot TCP (0..1).</param>
    /// <returns>DTO cấu hình slot TCP Client đã giải mã.</returns>
    public static TcpClientSlotConfigDto Decode(ReadOnlySpan<ushort> source, byte blockIndex = 0)
    {
        if (source.Length < ModbusRegisterMap.TcpClientRegistersPerBlock)
        {
            throw new ArgumentException(
                $"Source span must be at least {ModbusRegisterMap.TcpClientRegistersPerBlock} registers.",
                nameof(source));
        }

        ushort control = source[0];
        static ushort? OptionalTag(ReadOnlySpan<ushort> regs, int offset) =>
            regs[offset] != ModbusRegisterMap.TagIndexNone ? regs[offset] : null;

        int tagCount = Math.Clamp((int)source[10], 0, 8);
        var tagIndices = new ushort[tagCount];
        for (int i = 0; i < tagCount; i++)
        {
            tagIndices[i] = source[11 + i];
        }

        return new TcpClientSlotConfigDto
        {
            BlockIndex = blockIndex,
            Enabled = (control & 0x0001) != 0,
            IsCyclicTrigger = (control & 0x0002) != 0,
            RegistrationType = (DtuTcpRegistrationType)((control >> 2) & 0x03),
            PayloadMode = (DtuPayloadMode)((control >> 4) & 0x03),
            RemotePort = source[1],
            ReconnectDelaySec = source[2],
            HeartbeatIntervalSec = source[3],
            IntervalSec = source[4],
            SendTagIndex = OptionalTag(source, 5),
            ConnectedTagIndex = OptionalTag(source, 6),
            BusyTagIndex = OptionalTag(source, 7),
            DoneTagIndex = OptionalTag(source, 8),
            ErrorTagIndex = OptionalTag(source, 9),
            TagIndices = tagIndices,
            DataTagIndex = tagCount > 0 && tagIndices[0] != ModbusRegisterMap.TagIndexNone ? tagIndices[0] : null,
            RemoteHost = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotRemoteHostOffsetRegisters, ModbusRegisterMap.TcpSlotRemoteHostRegisters)),
            HeartbeatPayload = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotHeartbeatOffsetRegisters, ModbusRegisterMap.TcpSlotHeartbeatRegisters)),
            RegistrationPayload = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotRegistrationOffsetRegisters, ModbusRegisterMap.TcpSlotRegistrationRegisters)),
            CustomTemplate = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotTemplateOffsetRegisters, ModbusRegisterMap.TcpSlotTemplateRegisters))
        };
    }
}
