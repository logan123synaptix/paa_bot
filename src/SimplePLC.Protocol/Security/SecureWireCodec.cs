using System.Buffers.Binary;
using SimplePLC.Protocol.Cryptography;

namespace SimplePLC.Protocol.Security;

/// <summary>
/// Bộ mã hóa/giải mã nhị phân không cấp phát bộ nhớ thừa (zero-allocation codec)
/// cho các khung truyền bảo mật <c>SPLC-SPEC-SECURITY-001</c> v2.0 và khung bọc Modbus FC <c>0x64</c>.
/// </summary>
public static class SecureWireCodec
{
    /// <summary>
    /// Tuần tự hóa <see cref="DeviceCertificate"/> thành đúng 144 bytes.
    /// </summary>
    /// <param name="cert">Chứng chỉ thiết bị nguồn.</param>
    /// <param name="destination">Bộ đệm đích có kích thước tối thiểu 144 bytes.</param>
    public static void EncodeDeviceCertificate(DeviceCertificate cert, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(cert);
        ValidateLength(cert.Uid96Bit, SecureWireConstants.UidSize, nameof(cert.Uid96Bit));
        ValidateLength(cert.DevicePublicKeyXY, SecureWireConstants.PubKeyXYSize, nameof(cert.DevicePublicKeyXY));
        ValidateLength(cert.FactoryCaSignatureRS, SecureWireConstants.SignatureRSSize, nameof(cert.FactoryCaSignatureRS));
        if (destination.Length < SecureWireConstants.DeviceCertSize)
        {
            throw new ArgumentException($"Destination must be at least {SecureWireConstants.DeviceCertSize} bytes.", nameof(destination));
        }

        cert.Uid96Bit.CopyTo(destination[..12]);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[12..14], cert.HwRevision);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[14..16], cert.CertFlags);
        cert.DevicePublicKeyXY.CopyTo(destination[16..80]);
        cert.FactoryCaSignatureRS.CopyTo(destination[80..144]);
    }

    /// <summary>
    /// Giải mã 144 bytes thành <see cref="DeviceCertificate"/>.
    /// </summary>
    /// <param name="source">Dữ liệu nhị phân đúng 144 bytes.</param>
    /// <returns>Đối tượng <see cref="DeviceCertificate"/>.</returns>
    public static DeviceCertificate DecodeDeviceCertificate(ReadOnlySpan<byte> source)
    {
        if (source.Length != SecureWireConstants.DeviceCertSize)
        {
            throw new ArgumentException($"DeviceCertificate must be exactly {SecureWireConstants.DeviceCertSize} bytes.", nameof(source));
        }

        return new DeviceCertificate(
            source[..12].ToArray(),
            BinaryPrimitives.ReadUInt16LittleEndian(source[12..14]),
            BinaryPrimitives.ReadUInt16LittleEndian(source[14..16]),
            source[16..80].ToArray(),
            source[80..144].ToArray());
    }

    /// <summary>
    /// Tuần tự hóa <see cref="HandshakeRequest"/> thành đúng 92 bytes.
    /// </summary>
    /// <param name="request">Yêu cầu bắt tay nguồn.</param>
    /// <param name="destination">Bộ đệm đích có kích thước tối thiểu 92 bytes.</param>
    public static void EncodeHandshakeRequest(HandshakeRequest request, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateLength(request.AppPublicKeyXY, SecureWireConstants.PubKeyXYSize, nameof(request.AppPublicKeyXY));
        ValidateLength(request.AppSalt, SecureWireConstants.SaltSize, nameof(request.AppSalt));
        ValidateLength(request.VendorToken, SecureWireConstants.VendorTokenSize, nameof(request.VendorToken));
        if (destination.Length < SecureWireConstants.HandshakeReqSize)
        {
            throw new ArgumentException($"Destination must be at least {SecureWireConstants.HandshakeReqSize} bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination[..2], SecureWireConstants.SofHandshakeReq);
        destination[2] = request.ProtocolVersion;
        destination[3] = 0x00;
        request.AppPublicKeyXY.CopyTo(destination[4..68]);
        request.AppSalt.CopyTo(destination[68..84]);
        request.VendorToken.CopyTo(destination[84..92]);
    }

    /// <summary>
    /// Giải mã 92 bytes thành <see cref="HandshakeRequest"/>.
    /// </summary>
    /// <param name="source">Dữ liệu nhị phân đúng 92 bytes.</param>
    /// <returns>Đối tượng <see cref="HandshakeRequest"/>.</returns>
    public static HandshakeRequest DecodeHandshakeRequest(ReadOnlySpan<byte> source)
    {
        if (source.Length != SecureWireConstants.HandshakeReqSize)
        {
            throw new ArgumentException($"HandshakeRequest must be exactly {SecureWireConstants.HandshakeReqSize} bytes.", nameof(source));
        }

        ushort sof = BinaryPrimitives.ReadUInt16LittleEndian(source[..2]);
        if (sof != SecureWireConstants.SofHandshakeReq)
        {
            throw new InvalidDataException($"Invalid HandshakeRequest SOF: 0x{sof:X4}.");
        }

        return new HandshakeRequest(
            source[2],
            source[4..68].ToArray(),
            source[68..84].ToArray(),
            source[84..92].ToArray());
    }

    /// <summary>
    /// Tuần tự hóa <see cref="HandshakeResponse"/> thành đúng 148 bytes.
    /// </summary>
    /// <param name="response">Phản hồi bắt tay nguồn.</param>
    /// <param name="destination">Bộ đệm đích có kích thước tối thiểu 148 bytes.</param>
    public static void EncodeHandshakeResponse(HandshakeResponse response, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(response);
        ValidateLength(response.McuPublicKeyXY, SecureWireConstants.PubKeyXYSize, nameof(response.McuPublicKeyXY));
        ValidateLength(response.McuSalt, SecureWireConstants.SaltSize, nameof(response.McuSalt));
        ValidateLength(response.McuChallengeSignatureRS, SecureWireConstants.SignatureRSSize, nameof(response.McuChallengeSignatureRS));
        if (destination.Length < SecureWireConstants.HandshakeRespSize)
        {
            throw new ArgumentException($"Destination must be at least {SecureWireConstants.HandshakeRespSize} bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination[..2], SecureWireConstants.SofHandshakeResp);
        destination[2] = (byte)response.StatusCode;
        destination[3] = response.McuHwRevision;
        response.McuPublicKeyXY.CopyTo(destination[4..68]);
        response.McuSalt.CopyTo(destination[68..84]);
        response.McuChallengeSignatureRS.CopyTo(destination[84..148]);
    }

    /// <summary>
    /// Giải mã 148 bytes thành <see cref="HandshakeResponse"/>.
    /// </summary>
    /// <param name="source">Dữ liệu nhị phân đúng 148 bytes.</param>
    /// <returns>Đối tượng <see cref="HandshakeResponse"/>.</returns>
    public static HandshakeResponse DecodeHandshakeResponse(ReadOnlySpan<byte> source)
    {
        if (source.Length != SecureWireConstants.HandshakeRespSize)
        {
            throw new ArgumentException($"HandshakeResponse must be exactly {SecureWireConstants.HandshakeRespSize} bytes.", nameof(source));
        }

        ushort sof = BinaryPrimitives.ReadUInt16LittleEndian(source[..2]);
        if (sof != SecureWireConstants.SofHandshakeResp)
        {
            throw new InvalidDataException($"Invalid HandshakeResponse SOF: 0x{sof:X4}.");
        }

        return new HandshakeResponse(
            (SecureStatusCode)source[2],
            source[3],
            source[4..68].ToArray(),
            source[68..84].ToArray(),
            source[84..148].ToArray());
    }

    /// <summary>
    /// Tuần tự hóa <see cref="SecureFrameHeader"/> thành đúng 16 bytes (AAD).
    /// </summary>
    /// <param name="header">Header khung dữ liệu mã hóa.</param>
    /// <param name="destination">Bộ đệm đích tối thiểu 16 bytes.</param>
    public static void EncodeSecureHeader(in SecureFrameHeader header, Span<byte> destination)
    {
        if (destination.Length < SecureWireConstants.SecureHeaderSize)
        {
            throw new ArgumentException($"Destination must be at least {SecureWireConstants.SecureHeaderSize} bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination[..2], SecureWireConstants.SofSecureData);
        BinaryPrimitives.WriteUInt16LittleEndian(destination[2..4], header.PayloadLength);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..8], header.SessionId);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..16], header.PacketCounter);
    }

    /// <summary>
    /// Giải mã 16 bytes thành <see cref="SecureFrameHeader"/>.
    /// </summary>
    /// <param name="source">Dữ liệu nhị phân đúng 16 bytes.</param>
    /// <returns>Cấu trúc <see cref="SecureFrameHeader"/>.</returns>
    public static SecureFrameHeader DecodeSecureHeader(ReadOnlySpan<byte> source)
    {
        if (source.Length < SecureWireConstants.SecureHeaderSize)
        {
            throw new ArgumentException($"Source must be at least {SecureWireConstants.SecureHeaderSize} bytes.", nameof(source));
        }

        ushort sof = BinaryPrimitives.ReadUInt16LittleEndian(source[..2]);
        if (sof != SecureWireConstants.SofSecureData)
        {
            throw new InvalidDataException($"Invalid SecureFrame SOF: 0x{sof:X4}.");
        }

        return new SecureFrameHeader(
            BinaryPrimitives.ReadUInt16LittleEndian(source[2..4]),
            BinaryPrimitives.ReadUInt32LittleEndian(source[4..8]),
            BinaryPrimitives.ReadUInt64LittleEndian(source[8..16]));
    }

    /// <summary>
    /// Đóng gói payload vào khung Modbus RTU FC <c>0x64</c>: <c>[SlaveID][0x64][SubFC][Payload][CRC16 LE]</c>.
    /// </summary>
    /// <param name="slaveId">Địa chỉ nút PLC (1..247).</param>
    /// <param name="subFunction">Mã hàm phụ (<c>0x01..0x04</c>).</param>
    /// <param name="payload">Dữ liệu bên trong.</param>
    /// <param name="enforceRtuAduLimit">Nếu <c>true</c>, kiểm tra tổng khung &lt;= 256 bytes theo chuẩn Modbus RTU.</param>
    /// <returns>Khung Modbus RTU hoàn chỉnh kèm CRC-16.</returns>
    public static byte[] WrapModbusFc64RtuFrame(
        byte slaveId,
        byte subFunction,
        ReadOnlySpan<byte> payload,
        bool enforceRtuAduLimit = true)
    {
        int totalLength = 5 + payload.Length; // SlaveID(1) + FC(1) + SubFC(1) + Payload + CRC16(2)
        if (enforceRtuAduLimit && totalLength > SecureWireConstants.MaxModbusRtuAduSize)
        {
            throw new ArgumentException(
                $"Modbus RTU FC 0x64 frame ({totalLength} bytes) exceeds maximum ADU size ({SecureWireConstants.MaxModbusRtuAduSize} bytes).",
                nameof(payload));
        }

        var frame = new byte[totalLength];
        frame[0] = slaveId;
        frame[1] = SecureWireConstants.ModbusFunctionSecure;
        frame[2] = subFunction;
        payload.CopyTo(frame.AsSpan(3));

        ushort crc = Crc16Modbus.Compute(frame.AsSpan(0, totalLength - 2));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(totalLength - 2, 2), crc);
        return frame;
    }

    /// <summary>
    /// Kiểm tra CRC-16 và tách phần payload bên trong khung Modbus RTU FC <c>0x64</c>.
    /// </summary>
    /// <param name="frame">Khung Modbus RTU nhận được.</param>
    /// <param name="slaveId">Slave ID trích xuất.</param>
    /// <param name="subFunction">Mã hàm phụ trích xuất.</param>
    /// <param name="payload">Vùng dữ liệu bên trong.</param>
    /// <returns><c>true</c> nếu khung hợp lệ về độ dài, FC 0x64 và CRC-16.</returns>
    public static bool TryUnwrapModbusFc64RtuFrame(
        ReadOnlySpan<byte> frame,
        out byte slaveId,
        out byte subFunction,
        out ReadOnlySpan<byte> payload)
    {
        slaveId = 0;
        subFunction = 0;
        payload = ReadOnlySpan<byte>.Empty;

        if (frame.Length < 5 || frame[1] != SecureWireConstants.ModbusFunctionSecure)
        {
            return false;
        }

        ushort expectedCrc = Crc16Modbus.Compute(frame[..^2]);
        ushort actualCrc = BinaryPrimitives.ReadUInt16LittleEndian(frame[^2..]);
        if (expectedCrc != actualCrc)
        {
            return false;
        }

        slaveId = frame[0];
        subFunction = frame[2];
        payload = frame[3..^2];
        return true;
    }

    /// <summary>
    /// Phiên bản dùng <see cref="ReadOnlyMemory{T}"/> an toàn cho các phương thức <c>async</c>.
    /// </summary>
    public static bool TryUnwrapModbusFc64RtuFrame(
        ReadOnlyMemory<byte> frame,
        out byte slaveId,
        out byte subFunction,
        out ReadOnlyMemory<byte> payload)
    {
        if (!TryUnwrapModbusFc64RtuFrame(frame.Span, out slaveId, out subFunction, out _))
        {
            payload = ReadOnlyMemory<byte>.Empty;
            return false;
        }

        payload = frame[3..^2];
        return true;
    }

    /// <summary>
    /// Đóng gói payload vào khung Modbus TCP MBAP FC <c>0x64</c>:
    /// <c>[TxId 2B BE][ProtoId 0x0000 2B][Len 2B BE][UnitId 1B][0x64][SubFC][Payload]</c>.
    /// </summary>
    /// <param name="transactionId">Mã giao dịch MBAP (Big-Endian).</param>
    /// <param name="unitId">Địa chỉ logic PLC (1..247).</param>
    /// <param name="subFunction">Mã hàm phụ (<c>0x01..0x04</c>).</param>
    /// <param name="payload">Dữ liệu bên trong.</param>
    /// <returns>Khung Modbus TCP hoàn chỉnh (không kèm CRC-16).</returns>
    /// <summary>
    /// Đóng gói một gói tin Secure Wire vào khung Modbus TCP MBAP FC 0x64 (không có CRC16 cuối khung).
    /// </summary>
    /// <param name="transactionId">Mã giao dịch MBAP 16-bit.</param>
    /// <param name="unitId">Unit Identifier (Slave ID).</param>
    /// <param name="subFunction">Mã lệnh con (<c>0x01..0x03</c>).</param>
    /// <param name="payload">Nội dung gói tin bảo mật.</param>
    /// <param name="enforceTcp260Limit">Khi <c>true</c> (mặc định), kiểm tra tổng khung không vượt quá 260 bytes.</param>
    /// <returns>Mảng byte khung Modbus TCP MBAP hoàn chỉnh.</returns>
    public static byte[] WrapModbusFc64TcpFrame(
        ushort transactionId,
        byte unitId,
        byte subFunction,
        ReadOnlySpan<byte> payload,
        bool enforceTcp260Limit = true)
    {
        int totalLength = 9 + payload.Length; // MBAP(7) + FC(1) + SubFC(1) + Payload
        if (enforceTcp260Limit && totalLength > SecureWireConstants.MaxModbusTcpAduSize)
        {
            throw new ArgumentException(
                $"Khung Modbus TCP FC 0x64 ({totalLength} bytes) vượt quá giới hạn {SecureWireConstants.MaxModbusTcpAduSize} bytes của firmware non_os.",
                nameof(payload));
        }

        var frame = new byte[totalLength];
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0, 2), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2, 2), 0x0000);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4, 2), checked((ushort)(3 + payload.Length)));
        frame[6] = unitId;
        frame[7] = SecureWireConstants.ModbusFunctionSecure;
        frame[8] = subFunction;
        payload.CopyTo(frame.AsSpan(9));
        return frame;
    }

    /// <summary>
    /// Kiểm tra MBAP Header và tách phần payload bên trong khung Modbus TCP FC <c>0x64</c>.
    /// </summary>
    /// <param name="frame">Khung Modbus TCP nhận được.</param>
    /// <param name="transactionId">Mã giao dịch MBAP trích xuất.</param>
    /// <param name="unitId">Unit ID trích xuất.</param>
    /// <param name="subFunction">Mã hàm phụ trích xuất.</param>
    /// <param name="payload">Vùng dữ liệu bên trong.</param>
    /// <returns><c>true</c> nếu khung hợp lệ về độ dài, Protocol ID, MBAP Length và FC 0x64.</returns>
    public static bool TryUnwrapModbusFc64TcpFrame(
        ReadOnlySpan<byte> frame,
        out ushort transactionId,
        out byte unitId,
        out byte subFunction,
        out ReadOnlySpan<byte> payload)
    {
        transactionId = 0;
        unitId = 0;
        subFunction = 0;
        payload = ReadOnlySpan<byte>.Empty;

        if (frame.Length < 9)
        {
            return false;
        }

        ushort protoId = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(2, 2));
        ushort mbapLen = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(4, 2));
        if (protoId != 0x0000 || mbapLen < 3 || frame.Length != 6 + mbapLen || frame[7] != SecureWireConstants.ModbusFunctionSecure)
        {
            return false;
        }

        transactionId = BinaryPrimitives.ReadUInt16BigEndian(frame[..2]);
        unitId = frame[6];
        subFunction = frame[8];
        payload = frame[9..];
        return true;
    }

    /// <summary>
    /// Phiên bản dùng <see cref="ReadOnlyMemory{T}"/> của <see cref="TryUnwrapModbusFc64TcpFrame(ReadOnlySpan{byte}, out ushort, out byte, out byte, out ReadOnlySpan{byte})"/>.
    /// </summary>
    public static bool TryUnwrapModbusFc64TcpFrame(
        ReadOnlyMemory<byte> frame,
        out ushort transactionId,
        out byte unitId,
        out byte subFunction,
        out ReadOnlyMemory<byte> payload)
    {
        if (!TryUnwrapModbusFc64TcpFrame(frame.Span, out transactionId, out unitId, out subFunction, out _))
        {
            payload = ReadOnlyMemory<byte>.Empty;
            return false;
        }

        payload = frame[9..];
        return true;
    }

    private static void ValidateLength(byte[]? data, int expected, string paramName)
    {
        if (data is null || data.Length != expected)
        {
            throw new ArgumentException($"{paramName} must be exactly {expected} bytes.", paramName);
        }
    }
}
