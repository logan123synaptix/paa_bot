using System;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Codec mã hóa và giải mã cấu hình toàn diện DTU Gateway (HTTP 0x1600, TCP 0x1640, Routing 0x1680).
/// Tuân thủ quy chuẩn đặc tả SPLC-SPEC-DTU-001.
/// </summary>
public static class DtuConfigCodec
{
    public const ushort HttpControlBitEnabled = 0x0001;
    public const ushort HttpControlMethodMask = 0x0006;
    public const int HttpControlMethodShift = 1;

    public const ushort TcpControlBitEnabled = 0x0001;
    public const ushort TcpControlSocketModeMask = 0x0002;
    public const int TcpControlSocketModeShift = 1;

    public const ushort RoutingControlBitEnabled = 0x0001;
    public const ushort RoutingControlSerialModeMask = 0x000E;
    public const int RoutingControlSerialModeShift = 1;
    public const ushort RoutingControlUplinkModeMask = 0x00F0;
    public const int RoutingControlUplinkModeShift = 4;
    public const ushort RoutingControlPortIndexMask = 0xFF00;
    public const int RoutingControlPortIndexShift = 8;

    // --- HTTP Config (64 regs = 128 bytes) ---
    public static void EncodeHttp(DtuHttpConfigDto config, Span<ushort> destination)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (destination.Length < ModbusRegisterMap.DtuHttpConfigRegisters)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DtuHttpConfigRegisters} registers.", nameof(destination));

        destination.Slice(0, ModbusRegisterMap.DtuHttpConfigRegisters).Fill(0);

        ushort control = 0;
        if (config.Enabled) control |= HttpControlBitEnabled;
        control |= (ushort)(((int)config.Method << HttpControlMethodShift) & HttpControlMethodMask);
        destination[0] = control;

        destination[1] = config.TimeoutSec;
        destination[2] = config.PeriodicIntervalSec;
        destination[3] = (ushort)config.TriggerMode;

        MqttTelemetryCodec.EncodePackedAscii(config.Url?.Trim() ?? string.Empty, destination.Slice(4, 32), ModbusRegisterMap.DtuHttpUrlMaxChars);
        MqttTelemetryCodec.EncodePackedAscii(config.CustomHeaders?.Trim() ?? string.Empty, destination.Slice(36, 28), ModbusRegisterMap.DtuHttpHeadersMaxChars);
    }

    public static DtuHttpConfigDto DecodeHttp(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.DtuHttpConfigRegisters)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DtuHttpConfigRegisters} registers.", nameof(source));

        ushort control = source[0];
        bool enabled = (control & HttpControlBitEnabled) != 0;
        ushort methodVal = (ushort)((control & HttpControlMethodMask) >> HttpControlMethodShift);
        var method = Enum.IsDefined(typeof(DtuHttpMethod), methodVal) ? (DtuHttpMethod)methodVal : DtuHttpMethod.Post;

        ushort timeout = source[1];
        ushort periodic = source[2];
        ushort triggerVal = source[3];
        var triggerMode = Enum.IsDefined(typeof(DtuHttpTriggerMode), triggerVal) ? (DtuHttpTriggerMode)triggerVal : DtuHttpTriggerMode.OnDataReceived;

        string url = MqttTelemetryCodec.DecodePackedAscii(source.Slice(4, 32));
        string headers = MqttTelemetryCodec.DecodePackedAscii(source.Slice(36, 28));

        return new DtuHttpConfigDto
        {
            Enabled = enabled,
            Method = method,
            TimeoutSec = timeout,
            PeriodicIntervalSec = periodic,
            TriggerMode = triggerMode,
            Url = url,
            CustomHeaders = headers
        };
    }

    // --- TCP Config (64 regs = 128 bytes) ---
    public static void EncodeTcp(DtuTcpConfigDto config, Span<ushort> destination)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (destination.Length < ModbusRegisterMap.DtuTcpConfigRegisters)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DtuTcpConfigRegisters} registers.", nameof(destination));

        destination.Slice(0, ModbusRegisterMap.DtuTcpConfigRegisters).Fill(0);

        ushort control = 0;
        if (config.Enabled) control |= TcpControlBitEnabled;
        control |= (ushort)(((int)config.SocketMode << TcpControlSocketModeShift) & TcpControlSocketModeMask);
        destination[0] = control;

        destination[1] = config.RemotePort;
        destination[2] = config.LocalPort;
        destination[3] = config.ReconnectDelaySec;
        destination[4] = config.HeartbeatIntervalSec;
        destination[5] = (ushort)config.RegistrationType;
        destination[6] = 0;
        destination[7] = 0;

        MqttTelemetryCodec.EncodePackedAscii(config.RemoteHost?.Trim() ?? string.Empty, destination.Slice(8, 32), 64);
        MqttTelemetryCodec.EncodePackedAscii(config.HeartbeatPayload, destination.Slice(40, 8), 16);
        MqttTelemetryCodec.EncodePackedAscii(config.RegistrationPayload, destination.Slice(48, 16), 32);
    }

    public static DtuTcpConfigDto DecodeTcp(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.DtuTcpConfigRegisters)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DtuTcpConfigRegisters} registers.", nameof(source));

        ushort control = source[0];
        bool enabled = (control & TcpControlBitEnabled) != 0;
        ushort modeVal = (ushort)((control & TcpControlSocketModeMask) >> TcpControlSocketModeShift);
        var socketMode = Enum.IsDefined(typeof(DtuTcpSocketMode), modeVal) ? (DtuTcpSocketMode)modeVal : DtuTcpSocketMode.Client;

        ushort remotePort = source[1];
        ushort localPort = source[2];
        ushort reconnectDelay = source[3];
        ushort heartbeatInterval = source[4];
        ushort regTypeVal = source[5];
        var regType = Enum.IsDefined(typeof(DtuTcpRegistrationType), regTypeVal) ? (DtuTcpRegistrationType)regTypeVal : DtuTcpRegistrationType.None;

        string host = MqttTelemetryCodec.DecodePackedAscii(source.Slice(8, 32));
        string heartbeat = MqttTelemetryCodec.DecodePackedAscii(source.Slice(40, 8));
        string registration = MqttTelemetryCodec.DecodePackedAscii(source.Slice(48, 16));

        return new DtuTcpConfigDto
        {
            Enabled = enabled,
            SocketMode = socketMode,
            RemotePort = remotePort,
            LocalPort = localPort,
            ReconnectDelaySec = reconnectDelay,
            HeartbeatIntervalSec = heartbeatInterval,
            RegistrationType = regType,
            RemoteHost = host,
            HeartbeatPayload = heartbeat,
            RegistrationPayload = registration
        };
    }

    // --- Routing Config (64 regs = 128 bytes) ---
    public static void EncodeRouting(DtuConfigDto config, Span<ushort> destination)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (destination.Length < ModbusRegisterMap.DtuRoutingConfigRegisters)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DtuRoutingConfigRegisters} registers.", nameof(destination));

        destination.Slice(0, ModbusRegisterMap.DtuRoutingConfigRegisters).Fill(0);

        ushort control = 0;
        if (config.Enabled) control |= RoutingControlBitEnabled;
        control |= (ushort)(((int)config.SerialMode << RoutingControlSerialModeShift) & RoutingControlSerialModeMask);
        control |= (ushort)(((int)config.UplinkMode << RoutingControlUplinkModeShift) & RoutingControlUplinkModeMask);
        control |= (ushort)(((int)config.PortIndex << RoutingControlPortIndexShift) & RoutingControlPortIndexMask);
        destination[0] = control;

        destination[1] = config.FrameTimeoutDelayMs;
        destination[2] = config.MaxPacketSize;
        destination[3] = (ushort)(((ushort)config.PayloadMode & 0x00FF) | ((ushort)config.PayloadFlags << 8));
        destination[ModbusRegisterMap.DtuRoutingHttpBusyTagOffset] = config.HttpBusyTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingHttpDoneTagOffset] = config.HttpDoneTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingHttpErrorTagOffset] = config.HttpErrorTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingTcpDoneTagOffset] = config.TcpDoneTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingTcpErrorTagOffset] = config.TcpErrorTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingHttpTrigTagOffset] = config.HttpTrigTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingHttpStatusTagOffset] = config.HttpStatusTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingTcpSendTagOffset] = config.TcpSendTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.DtuRoutingTcpConnectedTagOffset] = config.TcpConnectedTagIndex ?? ModbusRegisterMap.TagIndexNone;
    }

    public static void DecodeRouting(ReadOnlySpan<ushort> source, DtuConfigDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (source.Length < ModbusRegisterMap.DtuRoutingConfigRegisters)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DtuRoutingConfigRegisters} registers.", nameof(source));

        ushort control = source[0];
        target.Enabled = (control & RoutingControlBitEnabled) != 0;
        
        ushort serialModeVal = (ushort)((control & RoutingControlSerialModeMask) >> RoutingControlSerialModeShift);
        target.SerialMode = Enum.IsDefined(typeof(DtuSerialMode), serialModeVal) ? (DtuSerialMode)serialModeVal : DtuSerialMode.Transference;

        ushort uplinkModeVal = (ushort)((control & RoutingControlUplinkModeMask) >> RoutingControlUplinkModeShift);
        target.UplinkMode = Enum.IsDefined(typeof(DtuUplinkMode), uplinkModeVal) ? (DtuUplinkMode)uplinkModeVal : DtuUplinkMode.None;

        target.PortIndex = (byte)((control & RoutingControlPortIndexMask) >> RoutingControlPortIndexShift);
        target.FrameTimeoutDelayMs = source[1];
        target.MaxPacketSize = source[2];

        ushort payloadMeta = source[3];
        ushort payloadModeVal = (ushort)(payloadMeta & 0x00FF);
        target.PayloadMode = Enum.IsDefined(typeof(DtuPayloadMode), payloadModeVal) ? (DtuPayloadMode)payloadModeVal : DtuPayloadMode.Standard;
        target.PayloadFlags = (byte)((payloadMeta >> 8) & 0x00FF);

        ushort httpBusy = source[ModbusRegisterMap.DtuRoutingHttpBusyTagOffset];
        ushort httpDone = source[ModbusRegisterMap.DtuRoutingHttpDoneTagOffset];
        ushort httpErr = source[ModbusRegisterMap.DtuRoutingHttpErrorTagOffset];
        ushort tcpDone = source[ModbusRegisterMap.DtuRoutingTcpDoneTagOffset];
        ushort tcpErr = source[ModbusRegisterMap.DtuRoutingTcpErrorTagOffset];
        ushort httpTrig = source[ModbusRegisterMap.DtuRoutingHttpTrigTagOffset];
        ushort httpStatus = source[ModbusRegisterMap.DtuRoutingHttpStatusTagOffset];
        ushort tcpSend = source[ModbusRegisterMap.DtuRoutingTcpSendTagOffset];
        ushort tcpConn = source[ModbusRegisterMap.DtuRoutingTcpConnectedTagOffset];

        target.HttpBusyTagIndex = httpBusy != ModbusRegisterMap.TagIndexNone ? httpBusy : null;
        target.HttpDoneTagIndex = httpDone != ModbusRegisterMap.TagIndexNone ? httpDone : null;
        target.HttpErrorTagIndex = httpErr != ModbusRegisterMap.TagIndexNone ? httpErr : null;
        target.TcpDoneTagIndex = tcpDone != ModbusRegisterMap.TagIndexNone ? tcpDone : null;
        target.TcpErrorTagIndex = tcpErr != ModbusRegisterMap.TagIndexNone ? tcpErr : null;
        target.HttpTrigTagIndex = httpTrig != ModbusRegisterMap.TagIndexNone ? httpTrig : null;
        target.HttpStatusTagIndex = httpStatus != ModbusRegisterMap.TagIndexNone ? httpStatus : null;
        target.TcpSendTagIndex = tcpSend != ModbusRegisterMap.TagIndexNone ? tcpSend : null;
        target.TcpConnectedTagIndex = tcpConn != ModbusRegisterMap.TagIndexNone ? tcpConn : null;
    }
}
