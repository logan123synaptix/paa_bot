namespace SimplePLC.Protocol.Dto;

using SimplePLC.Protocol.Enums;

/// <summary>
/// DTO đại diện cho 1 trong 2 slot <c>TCP_CLIENT</c> độc lập tại phân vùng <c>0x3C00..0x3D9F</c>
/// (mỗi slot <c>208</c> thanh ghi = <c>0x00D0</c>), tách biệt hoàn toàn với HTTP Headers (<c>0x3900..0x3BFF</c>)
/// và Option A HTTP/MQTT (<c>0x2000..0x33FF</c>).
/// </summary>
public sealed class TcpClientSlotConfigDto
{
    /// <summary>Chỉ số slot (0..1) trong bảng 2 slot TCP Client.</summary>
    public byte BlockIndex { get; set; }

    /// <summary>Trạng thái kích hoạt slot TCP Client.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Chế độ kích gửi: <c>false</c> = Event (On Trig), <c>true</c> = Cyclic (Interval).</summary>
    public bool IsCyclicTrigger { get; set; }

    /// <summary>Chu kỳ gửi tự động (giây, 1..65535) khi <see cref="IsCyclicTrigger"/> = <c>true</c>.</summary>
    public ushort IntervalSec { get; set; } = 5;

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

    /// <summary>Chế độ định dạng Payload (chỉ nhận <see cref="DtuPayloadMode.Custom"/> = 2).</summary>
    public DtuPayloadMode PayloadMode { get; set; } = DtuPayloadMode.Custom;

    /// <summary>Mẫu chuỗi Custom Template (tối đa 255 bytes + NUL).</summary>
    public string CustomTemplate { get; set; } = string.Empty;

    /// <summary>Kiểu ký tự ngắt khung legacy (giữ lại để tương thích compile các unit cũ, luôn 0 trên wire V3/V4).</summary>
    public byte FramingDelimiterMode { get; set; }

    /// <summary>Chuỗi ngắt khung legacy (không còn ghi xuống wire V3/V4).</summary>
    public string CustomDelimiterText { get; set; } = string.Empty;

    /// <summary>Chỉ số Tag kích hoạt gửi TCP (rising-edge, 0xFFFF / null nếu không nối).</summary>
    public ushort? SendTagIndex { get; set; }

    /// <summary>Chỉ số Tag dữ liệu đầu vào đơn lẻ (ánh xạ sang <see cref="TagIndices"/>[0] khi có 1 tag).</summary>
    public ushort? DataTagIndex { get; set; }

    /// <summary>Danh sách tối đa 8 chỉ số Tag dữ liệu (0..8 tags, các ô trống ghi 0xFFFF).</summary>
    public ushort[] TagIndices { get; set; } = System.Array.Empty<ushort>();

    /// <summary>Chỉ số Tag phản hồi trạng thái kết nối TCP Connected (0xFFFF / null nếu không nối).</summary>
    public ushort? ConnectedTagIndex { get; set; }

    /// <summary>Chỉ số Tag phản hồi trạng thái đang truyền Busy (0xFFFF / null nếu không nối).</summary>
    public ushort? BusyTagIndex { get; set; }

    /// <summary>Chỉ số Tag xuất xung Done 1 chu kỳ quét (0xFFFF / null nếu không nối).</summary>
    public ushort? DoneTagIndex { get; set; }

    /// <summary>Chỉ số Tag xuất xung Error 1 chu kỳ quét (0xFFFF / null nếu không nối).</summary>
    public ushort? ErrorTagIndex { get; set; }
}
