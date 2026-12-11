namespace SimplePLC.Protocol.Security;

/// <summary>
/// Hằng số giao thức và kích thước khung truyền cho chuẩn bảo mật SPLC-SPEC-SECURITY-001 v2.0.
/// Đồng bộ tuyệt đối với tệp header C <c>docs/03-firmware/98-splc_secure_wire.h</c>.
/// </summary>
public static class SecureWireConstants
{
    /// <summary>Phiên bản giao thức bảo mật V2.0 (Asymmetric Factory PKI).</summary>
    public const byte ProtocolVersionV2 = 0x02;

    /// <summary>Mã hàm Modbus dành riêng cho đường hầm bảo mật (User-Defined FC 0x64).</summary>
    public const byte ModbusFunctionSecure = 0x64;

    /// <summary>Mã ngoại lệ Modbus cho đường hầm bảo mật (<c>0x64 | 0x80 = 0xE4</c>).</summary>
    public const byte ModbusFunctionSecureException = 0xE4;

    /// <summary>Sub-function 0x01: Gói tin yêu cầu bắt tay từ SynaptiX IDE.</summary>
    public const byte SubFcHandshakeReq = 0x01;

    /// <summary>Sub-function 0x02: Gói tin phản hồi bắt tay từ STM32 MCU.</summary>
    public const byte SubFcHandshakeResp = 0x02;

    /// <summary>Sub-function 0x03: Khung dữ liệu đã mã hóa ChaCha20-Poly1305.</summary>
    public const byte SubFcSecureData = 0x03;

    /// <summary>Sub-function 0x04: Yêu cầu đọc Chứng chỉ thiết bị xuất xưởng (144B).</summary>
    public const byte SubFcGetCert = 0x04;

    /// <summary>Lệnh nội bộ (bên trong đường hầm): Mở khóa bằng mật khẩu PLC.</summary>
    public const byte SubCmdAuthUnlock = 0x10;

    /// <summary>Lệnh nội bộ (bên trong đường hầm): Thiết lập mật khẩu PLC mới.</summary>
    public const byte SubCmdAuthSetPwd = 0x11;

    /// <summary>Lệnh nội bộ (bên trong đường hầm): Xóa mật khẩu PLC.</summary>
    public const byte SubCmdAuthClearPwd = 0x12;

    /// <summary>Magic Start-of-Frame cho Handshake Request ('S', 'H' Little-Endian).</summary>
    public const ushort SofHandshakeReq = 0x4853;

    /// <summary>Magic Start-of-Frame cho Handshake Response ('S', 'S' Little-Endian).</summary>
    public const ushort SofHandshakeResp = 0x5353;

    /// <summary>Magic Start-of-Frame cho Secure Data Frame ('S', 'X' Little-Endian).</summary>
    public const ushort SofSecureData = 0x5853;

    /// <summary>Kích thước tối đa payload trên USB-CDC / Modbus TCP / Modbus RTU (bytes, đồng bộ SPLC_MAX_PAYLOAD_SIZE = 216).</summary>
    public const int MaxPayloadSize = 216;

    /// <summary>Số thanh ghi tối đa cho 1 lệnh FC 0x03 bên trong đường hầm bảo mật (<c>5 + 2*N &lt;= 216</c> =&gt; 105).</summary>
    public const int MaxSecureReadRegisters = (MaxPayloadSize - 5) / 2;

    /// <summary>Số thanh ghi tối đa cho 1 lệnh FC 0x10 bên trong đường hầm bảo mật (<c>9 + 2*N &lt;= 216</c> =&gt; 103).</summary>
    public const int MaxSecureWriteRegisters = (MaxPayloadSize - 9) / 2;

    /// <summary>Kích thước tối đa ciphertext trên bus Modbus RTU RS-485 để tổng ADU &lt;= 256B.</summary>
    public const int MaxRtuPayloadSize = 216;

    /// <summary>Kích thước tối đa một khung Modbus RTU ADU chuẩn (bytes).</summary>
    public const int MaxModbusRtuAduSize = 256;

    /// <summary>Kích thước tối đa một khung Modbus TCP MBAP ADU trên firmware non_os (bytes).</summary>
    public const int MaxModbusTcpAduSize = 260;

    /// <summary>Kích thước thẻ xác thực Poly1305 MAC (bytes).</summary>
    public const int AuthTagSize = 16;

    /// <summary>Kích thước Nonce RFC 8439 (bytes).</summary>
    public const int NonceSize = 12;

    /// <summary>Kích thước một tọa độ khóa công khai NIST P-256 (bytes).</summary>
    public const int PubKeyCoordSize = 32;

    /// <summary>Kích thước đầy đủ khóa công khai NIST P-256 (X || Y, bytes).</summary>
    public const int PubKeyXYSize = 64;

    /// <summary>Kích thước chữ ký ECDSA P-256 định dạng IEEE P1363 (r || s, bytes).</summary>
    public const int SignatureRSSize = 64;

    /// <summary>Kích thước khóa bí mật ECDSA/ECDH P-256 (bytes).</summary>
    public const int PrivateKeySize = 32;

    /// <summary>Kích thước khóa phiên ChaCha20-Poly1305 (bytes).</summary>
    public const int SessionKeySize = 32;

    /// <summary>Kích thước Salt ngẫu nhiên trong bắt tay (bytes).</summary>
    public const int SaltSize = 16;

    /// <summary>Kích thước 96-bit Unique ID của chip STM32 (bytes).</summary>
    public const int UidSize = 12;

    /// <summary>Kích thước Vendor Token xác thực App (bytes).</summary>
    public const int VendorTokenSize = 8;

    /// <summary>Kích thước cố định của SPLC_DeviceCert_t (bytes).</summary>
    public const int DeviceCertSize = 144;

    /// <summary>Kích thước cố định của SPLC_HandshakeReq_t (bytes).</summary>
    public const int HandshakeReqSize = 92;

    /// <summary>Kích thước cố định của SPLC_HandshakeResp_t (bytes).</summary>
    public const int HandshakeRespSize = 148;

    /// <summary>Kích thước cố định của SPLC_SecureHeader_t (bytes).</summary>
    public const int SecureHeaderSize = 16;

    /// <summary>Chuỗi Info chuẩn cho HKDF-SHA256 ("SPLC-SEC-V2-SESSION").</summary>
    public static ReadOnlySpan<byte> HkdfInfo => "SPLC-SEC-V2-SESSION"u8;
}
