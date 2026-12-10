using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Bộ chuyển đổi P/Invoke gọi xuống thư viện Native C++20 (<c>SimplePLC.NativeSecurity.dll</c>)
/// thực thi <see cref="ISecureChannelProvider"/>, giúp ẩn khóa và luồng bắt tay khỏi trình dịch ngược .NET IL.
/// </summary>
public sealed class NativeSecureChannelProvider : ISecureChannelProvider, IDisposable
{
    private const string NativeDllName = "SimplePLC.NativeSecurity";
    private IntPtr _sessionHandle;
    private bool _disposed;

    /// <summary>
    /// Kiểm tra xem <c>SimplePLC.NativeSecurity.dll</c> (x64) có sẵn trong thư mục thực thi hay không.
    /// </summary>
    public static bool IsNativeLibraryAvailable()
    {
        if (NativeLibrary.TryLoad(NativeDllName, typeof(NativeSecureChannelProvider).Assembly, null, out IntPtr lib))
        {
            NativeLibrary.Free(lib);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Kiểm tra tính toàn vẹn của thư viện Native C++20 và phát hiện trình gỡ lỗi (Anti-Debug).
    /// </summary>
    /// <param name="allowDebugger">Nếu <c>true</c> (chế độ Debug), bỏ qua kiểm tra gắn debugger.</param>
    /// <returns><c>true</c> nếu DLL hợp lệ và không phát hiện can thiệp/debug.</returns>
    public static bool VerifyAppIntegrity(bool allowDebugger = false)
    {
        if (!IsNativeLibraryAvailable())
        {
            return false;
        }

        try
        {
            return NativeCheckIntegrity(allowDebugger ? 1u : 0u) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Tạo <see cref="ISecureChannelProvider"/>: ở bản Release (<c>#if !DEBUG</c>) bắt buộc dùng
    /// Native C++20 DLL (không fallback sang C#); ở bản Debug cho phép fallback sang <see cref="ManagedSecureCryptoEngine"/>.
    /// </summary>
    public static ISecureChannelProvider CreateBestAvailable(uint nativeFlags = 0)
    {
#if !DEBUG
        return new NativeSecureChannelProvider(nativeFlags);
#else
        return IsNativeLibraryAvailable()
            ? new NativeSecureChannelProvider(nativeFlags)
            : new ManagedSecureCryptoEngine();
#endif
    }

    /// <summary>
    /// Khởi tạo phiên bảo mật bên trong <c>SimplePLC.NativeSecurity.dll</c>.
    /// </summary>
    /// <param name="flags">Cờ cấu hình (0 = Production Anti-Debug bật, 1 = Dev bỏ qua Anti-Debug).</param>
    public NativeSecureChannelProvider(uint flags = 0)
    {
        int rc = NativeCreateSession(out _sessionHandle, flags);
        if (rc != 0 || _sessionHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException($"NativeSecurity session creation failed with error code {rc}.");
        }
    }

    /// <inheritdoc />
    public HandshakeRequest BuildHandshakeRequest(
        ReadOnlySpan<byte> vendorSecret,
        out byte[] appPublicKeyXY,
        out byte[] appSalt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!vendorSecret.IsEmpty && vendorSecret.Length != 32)
        {
            throw new ArgumentException("VendorSecret must be empty (use embedded C++ secret) or 32 bytes.", nameof(vendorSecret));
        }

        byte[]? secretCopy = vendorSecret.IsEmpty ? null : vendorSecret.ToArray();
        byte[] reqBytes = new byte[SecureWireConstants.HandshakeReqSize];
        try
        {
            int rc = NativeBuildHandshakeReq(
                _sessionHandle,
                secretCopy,
                reqBytes,
                out int written);

            if (rc != 0 || written != SecureWireConstants.HandshakeReqSize)
            {
                throw new InvalidOperationException($"NativeBuildHandshakeReq failed with error code {rc}.");
            }
        }
        finally
        {
            if (secretCopy is not null)
            {
                CryptographicOperations.ZeroMemory(secretCopy);
            }
        }

        HandshakeRequest decoded = SecureWireCodec.DecodeHandshakeRequest(reqBytes);
        appPublicKeyXY = decoded.AppPublicKeyXY;
        appSalt = decoded.AppSalt;
        return decoded;
    }

    /// <inheritdoc />
    public bool VerifyCertAndCompleteHandshake(
        ReadOnlySpan<byte> rootCaPublicKeyXY,
        DeviceCertificate certificate,
        HandshakeResponse response,
        ReadOnlySpan<byte> appSalt,
        ReadOnlySpan<byte> appPublicKeyXY,
        out byte[] txKey,
        out byte[] rxKey,
        out uint sessionId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        txKey = Array.Empty<byte>();
        rxKey = Array.Empty<byte>();
        sessionId = 0;

        if (!rootCaPublicKeyXY.IsEmpty && rootCaPublicKeyXY.Length != SecureWireConstants.PubKeyXYSize)
        {
            return false;
        }

        byte[]? rootPubCopy = rootCaPublicKeyXY.IsEmpty ? null : rootCaPublicKeyXY.ToArray();
        byte[] certBytes = new byte[SecureWireConstants.DeviceCertSize];
        SecureWireCodec.EncodeDeviceCertificate(certificate, certBytes);
        byte[] respBytes = new byte[SecureWireConstants.HandshakeRespSize];
        SecureWireCodec.EncodeHandshakeResponse(response, respBytes);

        int rc = NativeVerifyHandshakeResp(
            _sessionHandle,
            rootPubCopy,
            certBytes,
            certBytes.Length,
            respBytes,
            respBytes.Length,
            out _);

        if (rc != 0)
        {
            return false;
        }

        if (NativeGetSessionInfo(_sessionHandle, out sessionId, out _, out _) != 0)
        {
            sessionId = 0;
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public byte[] EncryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint sessionId,
        ulong packetCounter,
        ReadOnlySpan<byte> plaintext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int len = SecureWireConstants.SecureHeaderSize + plaintext.Length + SecureWireConstants.AuthTagSize;
        byte[] outFrame = new byte[len];
        int rc = NativeEncryptFrame(
            _sessionHandle,
            ref MemoryMarshal.GetReference(plaintext),
            plaintext.Length,
            outFrame,
            ref len);

        if (rc != 0)
        {
            throw new InvalidOperationException($"NativeEncryptFrame failed with error code {rc}.");
        }

        return outFrame[..len];
    }

    /// <inheritdoc />
    public bool TryDecryptFrame(
        ReadOnlySpan<byte> sessionKey,
        uint expectedSessionId,
        ulong expectedMinCounter,
        ReadOnlySpan<byte> frame,
        out ulong receivedCounter,
        out byte[] plaintext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        receivedCounter = 0;
        int outLen = frame.Length;
        byte[] buffer = new byte[outLen];
        int rc = NativeDecryptFrame(
            _sessionHandle,
            ref MemoryMarshal.GetReference(frame),
            frame.Length,
            buffer,
            ref outLen);

        if (rc != 0)
        {
            plaintext = Array.Empty<byte>();
            return false;
        }

        if (NativeGetSessionInfo(_sessionHandle, out _, out _, out ulong expectedRxCounter) != 0 ||
            expectedRxCounter == 0)
        {
            plaintext = Array.Empty<byte>();
            return false;
        }

        receivedCounter = expectedRxCounter - 1;
        plaintext = buffer[..outLen];
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        if (_sessionHandle != IntPtr.Zero)
        {
            NativeDestroySession(_sessionHandle);
            _sessionHandle = IntPtr.Zero;
        }
        _disposed = true;
    }

    [DllImport(NativeDllName, EntryPoint = "splc_sec_check_integrity", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCheckIntegrity(uint flags);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_create_session", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCreateSession(out IntPtr outHandle, uint flags);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_build_handshake_req", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeBuildHandshakeReq(
        IntPtr handle,
        byte[]? vendorSecret32,
        [Out] byte[] outReq92,
        out int outWritten);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_verify_handshake_resp", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeVerifyHandshakeResp(
        IntPtr handle,
        byte[]? rootCaPub64,
        byte[] cert144,
        int certLen,
        byte[] resp148,
        int respLen,
        out byte statusCode);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_encrypt_frame", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeEncryptFrame(
        IntPtr handle,
        ref byte plaintext,
        int plainLen,
        [Out] byte[] outFrame,
        ref int inOutLen);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_decrypt_frame", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeDecryptFrame(
        IntPtr handle,
        ref byte inFrame,
        int inLen,
        [Out] byte[] outPlain,
        ref int inOutLen);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_get_session_info", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetSessionInfo(
        IntPtr handle,
        out uint outSessionId,
        out ulong outTxCounter,
        out ulong outExpectedRxCounter);

    [DllImport(NativeDllName, EntryPoint = "splc_sec_destroy_session", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeDestroySession(IntPtr handle);
}
