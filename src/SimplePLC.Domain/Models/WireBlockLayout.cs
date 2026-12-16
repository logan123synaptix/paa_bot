namespace SimplePLC.Domain.Models;

/// <summary>
/// Describes the Modbus register geometry of a repeatable or singleton configuration block region.
/// </summary>
public sealed record WireBlockRegion(
    ushort BaseAddress,
    int Count,
    int Stride,
    int MaxPins = 0,
    int HeaderRegs = 0,
    int PinRegs = 0)
{
    /// <summary>
    /// Computes the Modbus starting register address for block slot <paramref name="index"/>.
    /// </summary>
    public ushort GetBlockAddress(int index)
    {
        if (index < 0 || index >= Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"Block index {index} must be between 0 and {Count - 1}.");
        return (ushort)(BaseAddress + (index * Stride));
    }
}

/// <summary>
/// Single Source of Truth for dynamic Modbus register block addresses and strides (Wire Profile V3/V4).
/// </summary>
public sealed record WireBlockLayout
{
    /// <summary>Default baseline layout matching Wire Profile V3 (wifi-io).</summary>
    public static readonly WireBlockLayout Default = new();

    /// <summary>32-bit layout signature generated from firmware splc_config_block descriptor.</summary>
    public uint LayoutSignature32 { get; init; }

    // Chain 1 (0x1000+)
    public WireBlockRegion ModbusRead { get; init; } = new(0x1000, Count: 4, Stride: 64, MaxPins: 4, HeaderRegs: 16, PinRegs: 12);
    public WireBlockRegion ModbusWrite { get; init; } = new(0x1100, Count: 4, Stride: 64, MaxPins: 4, HeaderRegs: 16, PinRegs: 12);
    public WireBlockRegion DirectWrite { get; init; } = new(0x1200, Count: 8, Stride: 16, MaxPins: 0, HeaderRegs: 16, PinRegs: 0);
    public WireBlockRegion Wifi { get; init; } = new(0x1300, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0);
    public WireBlockRegion Rs485Ports { get; init; } = new(0x1400, Count: 4, Stride: 16, MaxPins: 0, HeaderRegs: 16, PinRegs: 0);
    public WireBlockRegion DtuTcp { get; init; } = new(0x1640, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0);
    public WireBlockRegion DtuRouting { get; init; } = new(0x1680, Count: 1, Stride: 64, MaxPins: 0, HeaderRegs: 64, PinRegs: 0);

    // Chain 2 (0x2000+)
    public WireBlockRegion Outbound { get; init; } = new(0x2000, Count: 16, Stride: 320, MaxPins: 8, HeaderRegs: 64, PinRegs: 0);
    public WireBlockRegion MqttSubscribe { get; init; } = new(0x3400, Count: 8, Stride: 128, MaxPins: 4, HeaderRegs: 24, PinRegs: 16);
    public WireBlockRegion MqttBroker { get; init; } = new(0x3800, Count: 1, Stride: 96, MaxPins: 0, HeaderRegs: 96, PinRegs: 0);
    public WireBlockRegion MqttWill { get; init; } = new(0x3860, Count: 1, Stride: 32, MaxPins: 0, HeaderRegs: 32, PinRegs: 0);
    public WireBlockRegion MqttTls { get; init; } = new(0x3880, Count: 1, Stride: 71, MaxPins: 0, HeaderRegs: 71, PinRegs: 0);
    public WireBlockRegion MqttCommit { get; init; } = new(0x38E0, Count: 1, Stride: 6, MaxPins: 0, HeaderRegs: 6, PinRegs: 0);
    public WireBlockRegion TcpClient { get; init; } = new(0x3C00, Count: 2, Stride: 208, MaxPins: 0, HeaderRegs: 208, PinRegs: 0);
    public WireBlockRegion HttpHeaders { get; init; } = new(0x3900, Count: 16, Stride: 48, MaxPins: 0, HeaderRegs: 48, PinRegs: 0);
}
