namespace SimplePLC.Protocol.Dto;

using SimplePLC.Protocol.Enums;

/// <summary>
/// DTO đại diện cho 1 trong 4 slot TCP_CLIENT độc lập tại phân vùng <c>0x3900..0x3B7F</c>
/// (mỗi slot 160 thanh ghi = 320 bytes), tách biệt hoàn toàn với Option A HTTP/MQTT (<c>0x2000..0x33FF</c>)
/// và phân vùng cầu nối Serial DTU (<c>0x1640..0x16BF</c>).
/// </summary>
public sealed class TcpClientSlotConfigDto
{
    /// <summary>Chỉ số slot (0..3) trong bảng 4 slot TCP Client.</summary>
    public byte BlockIndex { get; set; }

    /// <summary>Trạng thái kích hoạt slot TCP Client.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Địa chỉ IP hoặc Hostname máy chủ TCP đích (tối đa 63 bytes + NUL).</summary>
    public string RemoteHost { get; set; } = string.Empty;

    /// <summary>Cổng TCP máy chủ đích (1..65535).</summary>
    public ushort RemotePort { get; set; } = 8888;

    /// <summary>Thời gian trễ kết nối lại khi mất kết nối (giây).</summary>
    public ushort ReconnectDelaySec { get; set; } = 5;

    /// <summary>Chu kỳ gửi gói tin Heartbeat giữ kết nối (giây, 0 = tắt).</summary>
    public ushort HeartbeatIntervalSec { get; set; } = 30;

    /// <summary>Nội dung gói tin Heartbeat (tối đa 15 bytes + NUL).</summary>
    public string HeartbeatPayload { get; set; } = "PING";

    /// <summary>Chế độ gửi gói tin định danh Registration (None, OnConnect, PrependToEveryPacket).</summary>
    public DtuTcpRegistrationType RegistrationType { get; set; } = DtuTcpRegistrationType.None;

    /// <summary>Nội dung gói tin Registration (tối đa 31 bytes + NUL).</summary>
    public string RegistrationPayload { get; set; } = string.Empty;

    /// <summary>Chế độ định dạng Payload (Custom hoặc Raw).</summary>
    public DtuPayloadMode PayloadMode { get; set; } = DtuPayloadMode.Custom;

    /// <summary>Mẫu chuỗi Custom Template (tối đa 127 bytes + NUL).</summary>
    public string CustomTemplate { get; set; } = string.Empty;

    /// <summary>Kiểu ký tự ngắt khung (0=None, 1=CRLF, 2=LF, 3=Custom).</summary>
    public byte FramingDelimiterMode { get; set; }

    /// <summary>Chuỗi ngắt khung tùy chỉnh khi <see cref="FramingDelimiterMode"/> = 3 (tối đa 15 bytes + NUL).</summary>
    public string CustomDelimiterText { get; set; } = string.Empty;

    /// <summary>Chỉ số Tag kích hoạt gửi TCP (rising-edge, 0xFFFF / null nếu không nối).</summary>
    public ushort? SendTagIndex { get; set; }

    /// <summary>Chỉ số Tag dữ liệu đầu vào cho chế độ Raw/Custom (0xFFFF / null nếu không nối).</summary>
    public ushort? DataTagIndex { get; set; }

    /// <summary>Chỉ số Tag phản hồi trạng thái kết nối TCP Connected (0xFFFF / null nếu không nối).</summary>
    public ushort? ConnectedTagIndex { get; set; }

    /// <summary>Chỉ số Tag xuất xung Done 1 chu kỳ quét (0xFFFF / null nếu không nối).</summary>
    public ushort? DoneTagIndex { get; set; }

    /// <summary>Chỉ số Tag xuất xung Error 1 chu kỳ quét (0xFFFF / null nếu không nối).</summary>
    public ushort? ErrorTagIndex { get; set; }
}
