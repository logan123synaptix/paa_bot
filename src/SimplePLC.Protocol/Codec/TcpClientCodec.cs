using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Bộ mã hóa/giải mã không cấp phát bộ nhớ thừa cho cấu hình slot <c>TCP_CLIENT</c>
/// (<c>160</c> thanh ghi = <c>320</c> bytes mỗi slot tại <c>0x3900..0x3B7F</c>).
/// </summary>
public static class TcpClientCodec
{
    /// <summary>
    /// Mã hóa <see cref="TcpClientSlotConfigDto"/> thành 160 thanh ghi Modbus.
    /// </summary>
    /// <param name="config">Cấu hình slot TCP Client.</param>
    /// <param name="destination">Vùng nhớ đích có kích thước tối thiểu 160 thanh ghi.</param>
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

        ushort control = (ushort)(
            (config.Enabled ? 0x0001 : 0x0000)
            | (((int)config.PayloadMode & 0x03) << 1)
            | (((int)config.RegistrationType & 0x03) << 3)
            | ((config.FramingDelimiterMode & 0x03) << 5));

        destination[0] = control;
        destination[1] = config.RemotePort;
        destination[2] = config.ReconnectDelaySec;
        destination[3] = config.HeartbeatIntervalSec;
        destination[4] = config.SendTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[5] = config.ConnectedTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[6] = config.DoneTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[7] = config.ErrorTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[8] = config.DataTagIndex ?? ModbusRegisterMap.TagIndexNone;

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

        MqttTelemetryCodec.EncodePackedAscii(
            config.CustomDelimiterText ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotDelimiterOffsetRegisters, ModbusRegisterMap.TcpSlotDelimiterRegisters),
            ModbusRegisterMap.TcpSlotDelimiterMaxChars);

        MqttTelemetryCodec.EncodePackedAscii(
            config.CustomTemplate ?? string.Empty,
            destination.Slice(ModbusRegisterMap.TcpSlotTemplateOffsetRegisters, ModbusRegisterMap.TcpSlotTemplateRegisters),
            ModbusRegisterMap.TcpSlotTemplateMaxChars);
    }

    /// <summary>
    /// Giải mã 160 thanh ghi Modbus thành <see cref="TcpClientSlotConfigDto"/>.
    /// </summary>
    /// <param name="source">Vùng nhớ nguồn có kích thước tối thiểu 160 thanh ghi.</param>
    /// <param name="blockIndex">Chỉ số slot TCP (0..3).</param>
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

        return new TcpClientSlotConfigDto
        {
            BlockIndex = blockIndex,
            Enabled = (control & 0x0001) != 0,
            PayloadMode = (DtuPayloadMode)((control >> 1) & 0x03),
            RegistrationType = (DtuTcpRegistrationType)((control >> 3) & 0x03),
            FramingDelimiterMode = (byte)((control >> 5) & 0x03),
            RemotePort = source[1],
            ReconnectDelaySec = source[2],
            HeartbeatIntervalSec = source[3],
            SendTagIndex = OptionalTag(source, 4),
            ConnectedTagIndex = OptionalTag(source, 5),
            DoneTagIndex = OptionalTag(source, 6),
            ErrorTagIndex = OptionalTag(source, 7),
            DataTagIndex = OptionalTag(source, 8),
            RemoteHost = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotRemoteHostOffsetRegisters, ModbusRegisterMap.TcpSlotRemoteHostRegisters)),
            HeartbeatPayload = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotHeartbeatOffsetRegisters, ModbusRegisterMap.TcpSlotHeartbeatRegisters)),
            RegistrationPayload = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotRegistrationOffsetRegisters, ModbusRegisterMap.TcpSlotRegistrationRegisters)),
            CustomDelimiterText = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotDelimiterOffsetRegisters, ModbusRegisterMap.TcpSlotDelimiterRegisters)),
            CustomTemplate = MqttTelemetryCodec.DecodePackedAscii(
                source.Slice(ModbusRegisterMap.TcpSlotTemplateOffsetRegisters, ModbusRegisterMap.TcpSlotTemplateRegisters))
        };
    }
}
