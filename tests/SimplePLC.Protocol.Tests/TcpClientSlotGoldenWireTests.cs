using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using Xunit;

namespace SimplePLC.Protocol.Tests;

/// <summary>
/// Kiểm thử Golden Wire độc lập dựa trực tiếp trên đặc tả TCP_CLIENT V3/V4
/// (0x3C00..0x3D9F, 2 slot × 208 thanh ghi/slot) — không bám theo hằng số C#.
/// </summary>
public sealed class TcpClientSlotGoldenWireTests
{
    [Fact]
    public void Encode_MatchesCStructOffsetsBitmasksAndNulTermination()
    {
        // Chọn các giá trị khác nhau hoàn toàn cho từng trường để bắt lỗi hoán đổi offset
        var dto = new TcpClientSlotConfigDto
        {
            BlockIndex = 1,
            Enabled = true,
            IsCyclicTrigger = true,                         // bit1 = 0x0002
            RegistrationType = DtuTcpRegistrationType.OnConnect, // 1 << 2 = 0x0004
            PayloadMode = DtuPayloadMode.Custom,            // 2 << 4 = 0x0020
            RemotePort = 19001,
            ReconnectDelaySec = 7,
            HeartbeatIntervalSec = 43,
            IntervalSec = 15,
            SendTagIndex = 11,
            ConnectedTagIndex = 17,
            BusyTagIndex = 19,
            DoneTagIndex = 23,
            ErrorTagIndex = 29,
            TagIndices = new ushort[] { 31, 32, 33 },
            RemoteHost = "  tcp.plant-01.local  ",
            HeartbeatPayload = "HB_OK",
            RegistrationPayload = "REG#99",
            CustomTemplate = "{\"v\":{val1}}"
        };

        ushort[] regs = new ushort[208];
        TcpClientCodec.Encode(dto, regs);

        // +0 control_flags: Enable(0x0001) | Cyclic(0x0002) | OnConnect(0x0004) | Custom(0x0020) = 0x0027
        Assert.Equal((ushort)0x0027, regs[0]);
        Assert.Equal((ushort)19001, regs[1]);
        Assert.Equal((ushort)7, regs[2]);
        Assert.Equal((ushort)43, regs[3]);
        Assert.Equal((ushort)15, regs[4]);
        Assert.Equal((ushort)11, regs[5]);
        Assert.Equal((ushort)17, regs[6]);
        Assert.Equal((ushort)19, regs[7]);
        Assert.Equal((ushort)23, regs[8]);
        Assert.Equal((ushort)29, regs[9]);
        Assert.Equal((ushort)3, regs[10]); // tag_count
        Assert.Equal((ushort)31, regs[11]);
        Assert.Equal((ushort)32, regs[12]);
        Assert.Equal((ushort)33, regs[13]);
        for (int i = 14; i <= 18; i++)
        {
            Assert.Equal((ushort)0xFFFF, regs[i]);
        }

        // +19 reserved_0 = 0
        Assert.Equal((ushort)0, regs[19]);

        // +20 remote_host[64]: trimmed "tc" = 0x7463
        Assert.Equal((ushort)0x7463, regs[20]);
        // +52 heartbeat_payload[16]: "HB" = 0x4842
        Assert.Equal((ushort)0x4842, regs[52]);
        // +60 registration_payload[32]: "RE" = 0x5245
        Assert.Equal((ushort)0x5245, regs[60]);
        // +76..+79 reserved_1 = 0
        for (int i = 76; i <= 79; i++)
        {
            Assert.Equal((ushort)0, regs[i]);
        }
        // +80 custom_template[256]: "{\"" = 0x7B22
        Assert.Equal((ushort)0x7B22, regs[80]);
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
            IntervalSec = 0,
            RemoteHost = new string('h', 80),          // > 63 -> cắt còn 63 + NUL
            HeartbeatPayload = new string('b', 30),    // > 15 -> cắt còn 15 + NUL
            RegistrationPayload = new string('r', 50), // > 31 -> cắt còn 31 + NUL
            CustomTemplate = new string('t', 280)      // > 255 -> cắt còn 255 + NUL
        };

        ushort[] regs = new ushort[208];
        TcpClientCodec.Encode(dto, regs);

        // Byte cuối của mỗi buffer C phải luôn là 0x00 (NUL-terminated)
        Assert.Equal(0, regs[51] & 0x00FF);  // remote_host[63]
        Assert.Equal(0, regs[59] & 0x00FF);  // heartbeat_payload[15]
        Assert.Equal(0, regs[75] & 0x00FF);  // registration_payload[31]
        Assert.Equal(0, regs[207] & 0x00FF); // custom_template[255]

        var decoded = TcpClientCodec.Decode(regs, blockIndex: 1);
        Assert.Equal((byte)1, decoded.BlockIndex);
        Assert.Equal((ushort)65535, decoded.RemotePort);
        Assert.Equal((ushort)0, decoded.ReconnectDelaySec);
        Assert.Equal((ushort)0, decoded.HeartbeatIntervalSec);
        Assert.Null(decoded.SendTagIndex);
        Assert.Null(decoded.ConnectedTagIndex);
        Assert.Null(decoded.BusyTagIndex);
        Assert.Null(decoded.DoneTagIndex);
        Assert.Null(decoded.ErrorTagIndex);
        Assert.Empty(decoded.TagIndices);
        Assert.Null(decoded.DataTagIndex);
        Assert.Equal(63, decoded.RemoteHost.Length);
        Assert.Equal(15, decoded.HeartbeatPayload.Length);
        Assert.Equal(31, decoded.RegistrationPayload.Length);
        Assert.Equal(255, decoded.CustomTemplate.Length);
    }

    [Fact]
    public void EncodeAndDecode_ShortBuffers_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TcpClientCodec.Encode(new TcpClientSlotConfigDto(), new ushort[207]));
        Assert.Throws<ArgumentException>(() => TcpClientCodec.Decode(new ushort[207]));
    }
}
