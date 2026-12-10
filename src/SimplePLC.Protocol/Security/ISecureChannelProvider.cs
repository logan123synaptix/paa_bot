namespace SimplePLC.Protocol.Security;

/// <summary>
/// Cổng trừu tượng mật mã (Clean Architecture Port) phục vụ cho cả tầng Managed (.NET 8)
/// và tầng Native C++20 (<c>SimplePLC.NativeSecurity.dll</c> qua P/Invoke).
/// </summary>
public interface ISecureChannelProvider
{
    /// <summary>
    /// Khởi tạo ngữ cảnh phiên mới ở phía App và tạo yêu cầu bắt tay 92 bytes.
    /// </summary>
    /// <param name="vendorSecret">Khóa bí mật xác thực App (32 bytes).</param>
    /// <param name="appPublicKeyXY">Khóa công khai Ephemeral ECDH P-256 sinh ra (64 bytes).</param>
    /// <param name="appSalt">Salt ngẫu nhiên 16 bytes sinh ra.</param>
    /// <returns>Cấu trúc <see cref="HandshakeRequest"/> sẵn sàng gửi xuống MCU.</returns>
    HandshakeRequest BuildHandshakeRequest(
        ReadOnlySpan<byte> vendorSecret,
        out byte[] appPublicKeyXY,
        out byte[] appSalt);

    /// <summary>
    /// Xác minh chứng chỉ thiết bị bằng Factory Root CA Public Key, kiểm tra chữ ký thử thách của MCU
    /// và dẫn xuất cặp khóa theo chiều (<c>txKey = K_app_to_mcu</c>, <c>rxKey = K_mcu_to_app</c>, <c>sessionId</c>)
    /// từ Ephemeral ECDH + HKDF-SHA256.
    /// </summary>
    /// <param name="rootCaPublicKeyXY">Khóa công khai Factory Root CA (64 bytes).</param>
    /// <param name="certificate">Chứng chỉ thiết bị 144 bytes nhận từ <c>SubFC 0x04</c>.</param>
    /// <param name="response">Phản hồi bắt tay 148 bytes nhận từ <c>SubFC 0x02</c>.</param>
    /// <param name="appSalt">Salt đã gửi trong <see cref="HandshakeRequest"/>.</param>
    /// <param name="appPublicKeyXY">Public Key đã gửi trong <see cref="HandshakeRequest"/>.</param>
    /// <param name="txKey">Khóa mã hóa chiều App -&gt; MCU (32 bytes).</param>
    /// <param name="rxKey">Khóa giải mã chiều MCU -&gt; App (32 bytes).</param>
    /// <param name="sessionId">ID phiên 32-bit dẫn xuất được.</param>
    /// <returns><c>true</c> nếu chứng chỉ, chữ ký và khóa phiên hợp lệ.</returns>
    bool VerifyCertAndCompleteHandshake(
        ReadOnlySpan<byte> rootCaPublicKeyXY,
        DeviceCertificate certificate,
        HandshakeResponse response,
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> appPublicKeyXY,
        out byte[] txKey,
        out byte[] rxKey,
        out uint sessionId);

    /// <summary>
    /// Mã hóa khung dữ liệu gốc (Plaintext Modbus) thành <c>SPLC_SecureFrame</c> hoàn chỉnh.
    /// </summary>
    /// <param name="sessionKey">Khóa phiên 32 bytes.</param>
    /// <param name="sessionId">ID phiên 32-bit.</param>
    /// <param name="packetCounter">Bộ đếm gói tin đơn điệu cho chiều truyền hiện tại.</param>
    /// <param name="plaintext">Dữ liệu gốc cần mã hóa.</param>
    /// <returns>Khung hoàn chỉnh: <c>Header (16B) || Ciphertext (N) || Poly1305 Tag (16B)</c>.</returns>
    byte[] EncryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint sessionId,
        ulong packetCounter,
        ReadOnlySpan<byte> plaintext);

    /// <summary>
    /// Xác thực Poly1305 Tag, kiểm tra <c>SessionId</c>/<c>PacketCounter</c> và giải mã <c>SPLC_SecureFrame</c>.
    /// </summary>
    /// <param name="sessionKey">Khóa phiên 32 bytes.</param>
    /// <param name="expectedSessionId">ID phiên kỳ vọng.</param>
    /// <param name="expectedMinCounter">Giá trị bộ đếm tối thiểu hợp lệ (chống Replay).</param>
    /// <param name="frame">Khung nhận được: <c>Header (16B) || Ciphertext (N) || Tag (16B)</c>.</param>
    /// <param name="receivedCounter">Bộ đếm gói tin thực tế của khung hợp lệ.</param>
    /// <param name="plaintext">Dữ liệu gốc đã giải mã.</param>
    /// <returns><c>true</c> nếu xác thực toàn vẹn và giải mã thành công.</returns>
    bool TryDecryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint expectedSessionId,
        ulong expectedMinCounter,
        ReadOnlySpan<byte> frame,
        out ulong receivedCounter,
        out byte[] plaintext);
}
