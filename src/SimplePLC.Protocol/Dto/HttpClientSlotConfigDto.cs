namespace SimplePLC.Protocol.Dto;

using SimplePLC.Protocol.Enums;

/// <summary>
/// Represents a single JSON telemetry field mapping stored inside an Option A HTTP_CLIENT Outbound slot.
/// Each field occupies 12 registers (24 bytes): Key (16B) + Unit (6B) + TagIndex (2B).
/// </summary>
/// <param name="Key">JSON property key (up to 16 UTF-8 bytes).</param>
/// <param name="Unit">Optional engineering unit string (up to 6 UTF-8 bytes).</param>
/// <param name="TagIndex">Source PLC tag index (0xFFFF if unbound).</param>
public sealed record HttpClientFieldSlotDto(string Key, string Unit, ushort TagIndex);

/// <summary>
/// DTO representing an Option A unified Outbound slot configured as HTTP_CLIENT (BlockKind = 1)
/// at 0x2000..0x33FF (320 registers / 640 bytes per slot).
/// </summary>
public sealed class HttpClientSlotConfigDto
{
    /// <summary>Zero-based slot index within the 16-slot Outbound table (0..15).</summary>
    public byte BlockIndex { get; set; }

    /// <summary>Whether this HTTP_CLIENT slot is active on the MCU.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>HTTP request method (POST or PUT).</summary>
    public DtuHttpMethod Method { get; set; } = DtuHttpMethod.Post;

    /// <summary>HTTP dispatch trigger mode (OnDataReceived or Periodic).</summary>
    public DtuHttpTriggerMode TriggerMode { get; set; } = DtuHttpTriggerMode.OnDataReceived;

    /// <summary>HTTP payload formatting mode (Standard, Custom, or Raw).</summary>
    public DtuPayloadMode PayloadMode { get; set; } = DtuPayloadMode.Standard;

    /// <summary>Whether HTTPS mutual TLS (mTLS) client certificate is enabled (ControlFlags bit 6, Phase 2+).</summary>
    public bool UseMtls { get; set; }

    /// <summary>CA certificate source selector (ControlFlags bit 7: 0 = Shared/System, 1 = Custom, Phase 2+).</summary>
    public byte CaSource { get; set; }

    /// <summary>HTTP request timeout in seconds (1..60).</summary>
    public ushort TimeoutSec { get; set; } = 10;

    /// <summary>Periodic transmission interval in seconds when TriggerMode is Periodic.</summary>
    public ushort PeriodicIntervalSec { get; set; } = 60;

    /// <summary>Target HTTP/HTTPS endpoint URL (up to 128 UTF-8 bytes).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Custom HTTP headers (up to 128 UTF-8 bytes).</summary>
    public string CustomHeaders { get; set; } = string.Empty;

    /// <summary>Custom JSON body template or raw payload format string (up to 128 UTF-8 bytes).</summary>
    public string CustomTemplate { get; set; } = string.Empty;

    /// <summary>Optional primary DataIn tag index (0xFFFF / null if unbound).</summary>
    public ushort? DataTagIndex { get; set; }

    /// <summary>Optional rising-edge trigger tag index (0xFFFF / null if unbound).</summary>
    public ushort? TrigTagIndex { get; set; }

    /// <summary>Optional Busy status output tag index (0xFFFF / null if unbound).</summary>
    public ushort? BusyTagIndex { get; set; }

    /// <summary>Optional Done pulse output tag index (0xFFFF / null if unbound).</summary>
    public ushort? DoneTagIndex { get; set; }

    /// <summary>Optional Error pulse output tag index (0xFFFF / null if unbound).</summary>
    public ushort? ErrorTagIndex { get; set; }

    /// <summary>Optional HTTP Status Code output tag index (0xFFFF / null if unbound).</summary>
    public ushort? StatusCodeTagIndex { get; set; }

    /// <summary>Visual JSON field definitions (up to 8 entries).</summary>
    public List<HttpClientFieldSlotDto> Fields { get; set; } = new();
}
