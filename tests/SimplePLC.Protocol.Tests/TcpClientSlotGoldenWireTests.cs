using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Protocol.Tests;

/// <summary>
/// Kiểm thử Golden Wire độc lập dựa trực tiếp trên C struct <c>SPLC_TcpClientSlot_t</c>
/// trong <c>simpleplc_protocol_v2_0.h</c> (0x3900..0x3B7F, 160 thanh ghi/slot) — không bám theo hằng số C#.
/// </summary>
public sealed class TcpClientSlotGoldenWireTests
{
    [Fact]
    public void Encode_MatchesCStructOffsetsBitmasksAndNulTermination()
    {
        // Chọn các giá trị khác nhau hoàn toàn cho từng trường để bắt lỗi hoán đổi offset
        var dto = new TcpClientSlotConfigDto
        {
            BlockIndex = 2,
            Enabled = true,
            PayloadMode = DtuPayloadMode.Raw,                 // 2 << 1 = 0x0004
            RegistrationType = DtuTcpRegistrationType.PrependToEveryPacket, // 2 << 3 = 0x0010
            FramingDelimiterMode = 3,                         // Custom: 3 << 5 = 0x0060
            RemotePort = 19001,
            ReconnectDelaySec = 7,
            HeartbeatIntervalSec = 43,
            SendTagIndex = 11,
            ConnectedTagIndex = 17,
            DoneTagIndex = 23,
            ErrorTagIndex = 29,
            DataTagIndex = 31,
            RemoteHost = "  tcp.plant-01.local  ",
            HeartbeatPayload = "HB_OK",
            RegistrationPayload = "REG#99",
            CustomDelimiterText = "|END|",
            CustomTemplate = "{\"v\":{val}}"
        };

        ushort[] regs = new ushort[160];
        TcpClientCodec.Encode(dto, regs);

        // +0 control_flags: 0x0001 | 0x0004 | 0x0010 | 0x0060 = 0x0075
        Assert.Equal((ushort)0x0075, regs[0]);
        Assert.Equal((ushort)19001, regs[1]);
        Assert.Equal((ushort)7, regs[2]);
        Assert.Equal((ushort)43, regs[3]);
        Assert.Equal((ushort)11, regs[4]);
        Assert.Equal((ushort)17, regs[5]);
        Assert.Equal((ushort)23, regs[6]);
        Assert.Equal((ushort)29, regs[7]);
        Assert.Equal((ushort)31, regs[8]);

        // +9..+15 reserved_header[7] phải luôn là 0
        for (int i = 9; i <= 15; i++)
        {
            Assert.Equal((ushort)0, regs[i]);
        }

        // +16 remote_host[64]: trimmed "tc" = 0x7463
        Assert.Equal((ushort)0x7463, regs[16]);
        // +48 heartbeat_payload[16]: "HB" = 0x4842
        Assert.Equal((ushort)0x4842, regs[48]);
        // +56 registration_payload[32]: "RE" = 0x5245
        Assert.Equal((ushort)0x5245, regs[56]);
        // +72 custom_delimiter[16]: "|E" = 0x7C45
        Assert.Equal((ushort)0x7C45, regs[72]);
        // +80 custom_template[128]: "{\"" = 0x7B22
        Assert.Equal((ushort)0x7B22, regs[80]);

        // +144..+159 reserved_tail[16] phải luôn là 0
        for (int i = 144; i <= 159; i++)
        {
            Assert.Equal((ushort)0, regs[i]);
        }
    }

    [Fact]
    public void EncodeAndDecode_BoundaryMaxStrings_GuaranteesNulTerminatorAndZeroValues()
    {
        var dto = new TcpClientSlotConfigDto
        {
            Enabled = true,
            RemotePort = 65535,
            ReconnectDelaySec = 0,
            HeartbeatIntervalSec = 0,
            RemoteHost = new string('h', 80),          // > 63 -> cắt còn 63 + NUL
            HeartbeatPayload = new string('b', 30),    // > 15 -> cắt còn 15 + NUL
            RegistrationPayload = new string('r', 50), // > 31 -> cắt còn 31 + NUL
            CustomDelimiterText = new string('d', 30), // > 15 -> cắt còn 15 + NUL
            CustomTemplate = new string('t', 150)      // > 127 -> cắt còn 127 + NUL
        };

        ushort[] regs = new ushort[160];
        TcpClientCodec.Encode(dto, regs);

        // Byte cuối của mỗi buffer C phải luôn là 0x00 (NUL-terminated)
        Assert.Equal(0, regs[47] & 0x00FF);  // remote_host[63]
        Assert.Equal(0, regs[55] & 0x00FF);  // heartbeat_payload[15]
        Assert.Equal(0, regs[71] & 0x00FF);  // registration_payload[31]
        Assert.Equal(0, regs[79] & 0x00FF);  // custom_delimiter[15]
        Assert.Equal(0, regs[143] & 0x00FF); // custom_template[127]

        var decoded = TcpClientCodec.Decode(regs, blockIndex: 3);
        Assert.Equal((byte)3, decoded.BlockIndex);
        Assert.Equal((ushort)65535, decoded.RemotePort);
        Assert.Equal((ushort)0, decoded.ReconnectDelaySec);
        Assert.Equal((ushort)0, decoded.HeartbeatIntervalSec);
        Assert.Null(decoded.SendTagIndex);
        Assert.Null(decoded.ConnectedTagIndex);
        Assert.Null(decoded.DoneTagIndex);
        Assert.Null(decoded.ErrorTagIndex);
        Assert.Null(decoded.DataTagIndex);
        Assert.Equal(63, decoded.RemoteHost.Length);
        Assert.Equal(15, decoded.HeartbeatPayload.Length);
        Assert.Equal(31, decoded.RegistrationPayload.Length);
        Assert.Equal(15, decoded.CustomDelimiterText.Length);
        Assert.Equal(127, decoded.CustomTemplate.Length);
    }

    [Fact]
    public void EncodeAndDecode_ShortBuffers_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TcpClientCodec.Encode(new TcpClientSlotConfigDto(), new ushort[159]));
        Assert.Throws<ArgumentException>(() => TcpClientCodec.Decode(new ushort[159]));
    }
}
