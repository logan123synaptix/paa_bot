namespace SimplePLC.Domain.Models;

/// <summary>
/// Single Source of Truth for hardware block capacities, per-block pin limits,
/// and string field lengths associated with a <see cref="ProductDefinition"/>.
/// </summary>
public sealed record BlockProtocolLimits
{
    /// <summary>Default limits matching Wire Profile V3/V4 baseline.</summary>
    public static readonly BlockProtocolLimits Default = new();

    // Block capacities
    public int MaxTimers { get; init; } = 8;
    public int MaxCounters { get; init; } = 8;
    public int MaxDirectWriteBlocks { get; init; } = 8;
    public int MaxModbusReadBlocks { get; init; } = 4;
    public int MaxModbusWriteBlocks { get; init; } = 4;
    public int MaxOutboundSlots { get; init; } = 16;
    public int MaxMqttSubBlocks { get; init; } = 8;
    public int MaxTcpClientBlocks { get; init; } = 2;

    // Per-block pin / field capacities
    public int MaxModbusPinsPerBlock { get; init; } = 4;
    public int MaxMqttSubPinsPerBlock { get; init; } = 4;
    public int MaxMqttPubTagsPerBlock { get; init; } = 8;
    public int MaxHttpFieldsPerSlot { get; init; } = 8;
    public int MaxTcpFieldsPerSlot { get; init; } = 8;

    // String length limits (excluding NUL terminator)
    public int HttpUrlMaxChars { get; init; } = 87;
    public int HttpHeadersMaxChars { get; init; } = 95;
    public int HttpBodyMaxChars { get; init; } = 512;
    public int HttpFieldKeyMaxChars { get; init; } = 15;
    public int HttpFieldUnitMaxChars { get; init; } = 5;
    public int MqttPubTopicMaxChars { get; init; } = 64;
    public int MqttTemplateMaxChars { get; init; } = 512;
    public int MqttSubTopicMaxChars { get; init; } = 32;
    public int MqttSubJsonKeyMaxChars { get; init; } = 24;
    public int TcpHostMaxChars { get; init; } = 63;
    public int TcpHeartbeatMaxChars { get; init; } = 15;
    public int TcpRegistrationMaxChars { get; init; } = 31;
    public int TcpTemplateMaxChars { get; init; } = 255;
}
