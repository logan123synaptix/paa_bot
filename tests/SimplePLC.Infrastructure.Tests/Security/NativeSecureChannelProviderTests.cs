using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Sessions;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

public sealed class NativeSecureChannelProviderTests
{
    private static readonly byte[] TestVendorSecret = Enumerable.Range(0x11, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public void CreateBestAvailable_ReturnsValidISecureChannelProvider()
    {
        using var provider = NativeSecureChannelProvider.CreateBestAvailable(nativeFlags: 1) as IDisposable;
        Assert.NotNull(provider);
        Assert.IsAssignableFrom<ISecureChannelProvider>(provider);

        var channel = (ISecureChannelProvider)provider;
        HandshakeRequest req = channel.BuildHandshakeRequest(TestVendorSecret, out byte[] pubXY, out byte[] salt);

        Assert.Equal(SecureWireConstants.ProtocolVersionV2, req.ProtocolVersion);
        Assert.Equal(64, pubXY.Length);
        Assert.Equal(16, salt.Length);
    }

    [Fact]
    public async Task CreateBestAvailable_FullHandshakeAndEncryptedReadWrite_InteroperatesWithMcuSecurityModule()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        ISecureChannelProvider provider = NativeSecureChannelProvider.CreateBestAvailable(nativeFlags: 1);
        using var session = new SecureTunnelSession(provider, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) => server.ProcessFrameAsync(tx, ct),
            session);

        await client.ConnectAsync();
        Assert.True(client.IsConnected);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 2);
        ushort[] read = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 2 }, read);

        if (NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            Assert.IsType<NativeSecureChannelProvider>(provider);
        }
        else
        {
            Assert.IsType<ManagedSecureCryptoEngine>(provider);
        }
    }

    [Fact]
    public void VerifyAppIntegrity_WithAllowDebuggerFlag_ReturnsTrueWhenNativeDllPresent()
    {
        bool expected = NativeSecureChannelProvider.IsNativeLibraryAvailable();
        Assert.Equal(expected, NativeSecureChannelProvider.VerifyAppIntegrity(allowDebugger: true));
    }

    [Fact]
    public void NativeProvider_WithEmbeddedSecrets_BuildsValidHandshakeRequest()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        using var native = new NativeSecureChannelProvider(flags: 1);
        HandshakeRequest req = native.BuildHandshakeRequest(ReadOnlySpan<byte>.Empty, out byte[] pubXY, out byte[] salt);
        Assert.Equal(SecureWireConstants.ProtocolVersionV2, req.ProtocolVersion);
        Assert.Equal(64, pubXY.Length);
        Assert.Equal(16, salt.Length);
        Assert.Equal(8, req.VendorToken.Length);
    }

    [Fact]
    public async Task NativeProvider_InlineSha256AndHkdf_InteroperatesAndRejectsTamperedFrame()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1) { SecurityModule = mcuSec };

        using var native = new NativeSecureChannelProvider(flags: 1);
        using var session = new SecureTunnelSession(native, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);

        await client.ConnectAsync();
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 3);

        // Tamper 1 bit in an encrypted FC 0x64 frame -> C++ FixedTimeEquals16 + Poly1305 rejects
        byte[] valid = session.EncryptAndWrap(1, new byte[] { 0x01, 0x03, 0x90, 0x02, 0x00, 0x01, 0x08, 0xCA });
        valid[20] ^= 0x01;
        ushort crc = Crc16Modbus.Compute(valid.AsSpan(0, valid.Length - 2));
        BinaryPrimitives.WriteUInt16LittleEndian(valid.AsSpan(valid.Length - 2, 2), crc);

        byte[] dropped = await server.ProcessFrameAsync(valid);
        Assert.Empty(dropped);
    }

    [Fact]
    public async Task NativeProvider_WrongVendorSecret_RejectedByMcuSilentDrop()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1) { SecurityModule = mcuSec };

        byte[] wrongSecret = Enumerable.Repeat((byte)0xFE, 32).ToArray();
        using var native = new NativeSecureChannelProvider(flags: 1);
        using var session = new SecureTunnelSession(native, rootCaPubXY, wrongSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);

        await Assert.ThrowsAsync<CryptographicException>(() => client.ConnectAsync());
    }

    [Fact]
    public void NativeProvider_SeparateSessions_GenerateDistinctEphemeralKeysAndSalts()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        using var native1 = new NativeSecureChannelProvider(flags: 1);
        using var native2 = new NativeSecureChannelProvider(flags: 1);

        HandshakeRequest req1 = native1.BuildHandshakeRequest(ReadOnlySpan<byte>.Empty, out byte[] pub1, out byte[] salt1);
        HandshakeRequest req2 = native2.BuildHandshakeRequest(ReadOnlySpan<byte>.Empty, out byte[] pub2, out byte[] salt2);

        Assert.False(pub1.AsSpan().SequenceEqual(pub2));
        Assert.False(salt1.AsSpan().SequenceEqual(salt2));
        Assert.False(req1.VendorToken.AsSpan().SequenceEqual(req2.VendorToken));
    }

    [Fact]
    public void MaxPayloadSize_MatchesFirmwareWireContract216()
    {
        Assert.Equal(216, SecureWireConstants.MaxPayloadSize);
    }

    [Fact]
    public async Task NativeProvider_VerifyCertAndTryDecrypt_ReturnsActualSessionIdAndReceivedCounter()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        using var native = new NativeSecureChannelProvider(flags: 1);

        HandshakeRequest req = native.BuildHandshakeRequest(TestVendorSecret, out byte[] appPubXY, out byte[] appSalt);
        byte[] certFrame = await mcuSec.ProcessFc64FrameAsync(
            1, SecureWireConstants.SubFcGetCert, ReadOnlyMemory<byte>.Empty, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(certFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> certBytes));
        DeviceCertificate cert = SecureWireCodec.DecodeDeviceCertificate(certBytes.Span);

        byte[] reqBytes = new byte[SecureWireConstants.HandshakeReqSize];
        SecureWireCodec.EncodeHandshakeRequest(req, reqBytes);
        byte[] respFrame = await mcuSec.ProcessFc64FrameAsync(
            1, SecureWireConstants.SubFcHandshakeReq, reqBytes, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(respFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> respBytes));
        HandshakeResponse resp = SecureWireCodec.DecodeHandshakeResponse(respBytes.Span);

        bool verified = native.VerifyCertAndCompleteHandshake(
            rootCaPubXY, cert, resp, appSalt, appPubXY, out _, out _, out uint sessionId);
        Assert.True(verified);
        Assert.NotEqual(0u, sessionId);

        // Encrypt with native -> MCU decrypts and responds -> native decrypts and reports actual counter
        byte[] innerReq = { 0x01, 0x03, 0x90, 0x02, 0x00, 0x01 };
        byte[] encFrame = native.EncryptFrame(ReadOnlySpan<byte>.Empty, sessionId, 0, innerReq);
        byte[] rtuResp = await mcuSec.ProcessFc64FrameAsync(
            1,
            SecureWireConstants.SubFcSecureData,
            encFrame,
            (_, _) => Task.FromResult(new byte[] { 0x01, 0x03, 0x02, 0x00, 0x05 }));

        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(rtuResp.AsMemory(), out _, out _, out ReadOnlyMemory<byte> respEnvelope));
        // Pass expectedMinCounter = 0; first response has counter 0
        Assert.True(native.TryDecryptFrame(ReadOnlySpan<byte>.Empty, sessionId, 0, respEnvelope.Span, out ulong rxCounter0, out _));
        Assert.Equal(0UL, rxCounter0);

        // Second exchange -> response has counter 1; pass expectedMinCounter = 0 to prove receivedCounter is actual counter (1), not expectedMinCounter (0)
        byte[] encFrame2 = native.EncryptFrame(ReadOnlySpan<byte>.Empty, sessionId, 1, innerReq);
        byte[] rtuResp2 = await mcuSec.ProcessFc64FrameAsync(
            1,
            SecureWireConstants.SubFcSecureData,
            encFrame2,
            (_, _) => Task.FromResult(new byte[] { 0x01, 0x03, 0x02, 0x00, 0x06 }));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(rtuResp2.AsMemory(), out _, out _, out ReadOnlyMemory<byte> respEnvelope2));
        Assert.True(native.TryDecryptFrame(ReadOnlySpan<byte>.Empty, sessionId, 0, respEnvelope2.Span, out ulong rxCounter1, out _));
        Assert.Equal(1UL, rxCounter1);

        // Oversized payload (> 216B) must be rejected by native splc_sec_encrypt_frame
        byte[] oversized = new byte[SecureWireConstants.MaxPayloadSize + 1];
        Assert.Throws<InvalidOperationException>(() =>
            native.EncryptFrame(ReadOnlySpan<byte>.Empty, sessionId, 2, oversized));
    }

    [Fact]
    public async Task SecureTunnelSession_WithNullVendorSecretAndNativeProvider_SendsZeroByteGetCertAndUsesEmbeddedSecret()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        (McuSecurityModule mcuSec, _) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        using var native = new NativeSecureChannelProvider(flags: 1);
        using var session = new SecureTunnelSession(native, rootCaPublicKeyXY: null, vendorSecret: null);

        byte[]? capturedGetCertFrame = null;
        byte[]? capturedHandshakeFrame = null;

        await Assert.ThrowsAnyAsync<Exception>(() => session.EstablishAsync(1, (tx, _) =>
        {
            if (capturedGetCertFrame is null)
            {
                capturedGetCertFrame = tx.ToArray();
                return mcuSec.ProcessFc64FrameAsync(1, SecureWireConstants.SubFcGetCert, ReadOnlyMemory<byte>.Empty, (_, _) => Task.FromResult(Array.Empty<byte>()));
            }

            capturedHandshakeFrame = tx.ToArray();
            return Task.FromResult(Array.Empty<byte>());
        }));

        // GetCert must use 0B payload (total 5B RTU frame) per ICD line 179
        Assert.NotNull(capturedGetCertFrame);
        Assert.Equal(5, capturedGetCertFrame!.Length);
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(capturedGetCertFrame.AsMemory(), out byte slaveId, out byte subFc, out ReadOnlyMemory<byte> payload));
        Assert.Equal((byte)1, slaveId);
        Assert.Equal(SecureWireConstants.SubFcGetCert, subFc);
        Assert.True(payload.IsEmpty);

        // HandshakeReq must still be built cleanly using Native DLL's embedded secret (92B payload -> 97B RTU frame)
        Assert.NotNull(capturedHandshakeFrame);
        Assert.Equal(SecureWireConstants.HandshakeReqSize + 5, capturedHandshakeFrame!.Length);
    }

    [Fact]
    public async Task DeviceConnectionFactory_UsbCdc_WithNullVendorSecret_ProceedsToGetCertAndHandshake()
    {
        if (!NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            return;
        }

        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var capturedTxFrames = new List<byte[]>();
        byte[] pendingRx = Array.Empty<byte>();
        int rxOffset = 0;

        var transport = new CapturingLoopbackUsbCdcTransport(async tx =>
        {
            byte[] frame = tx.ToArray();
            capturedTxFrames.Add(frame);
            if (SecureWireCodec.TryUnwrapModbusFc64RtuFrame(frame.AsMemory(), out byte sid, out byte subFc, out ReadOnlyMemory<byte> payload))
            {
                pendingRx = await mcuSec.ProcessFc64FrameAsync(sid, subFc, payload, (_, _) => Task.FromResult(Array.Empty<byte>()));
                rxOffset = 0;
            }
        }, buffer =>
        {
            int copy = Math.Min(buffer.Length, pendingRx.Length - rxOffset);
            if (copy > 0)
            {
                pendingRx.AsSpan(rxOffset, copy).CopyTo(buffer.Span);
                rxOffset += copy;
            }
            return copy;
        });

        var factory = new DeviceConnectionFactory(transportFactory: _ => transport);
        var endpoint = new UsbCdcEndpoint(
            "COM14",
            UseSecureTunnel: true,
            RootCaPublicKeyXY: rootCaPubXY,
            VendorSecret: null);

        DeviceConnectionResult result = await factory.ConnectAsync(endpoint, slaveId: 1);

        Assert.False(result.IsSuccess);
        Assert.NotEqual("Secure Tunnel requires RootCaPublicKeyXY and VendorSecret.", result.FailureReason);
        Assert.True(capturedTxFrames.Count >= 2, "Expected GetCert (0B) and HandshakeReq (92B) to be transmitted even when VendorSecret is null.");
        Assert.Equal(5, capturedTxFrames[0].Length);
        Assert.Equal(SecureWireConstants.HandshakeReqSize + 5, capturedTxFrames[1].Length);
    }

    [Fact]
    public async Task VerifyCertAndCompleteHandshake_BoardReturnsHwRevisionZero_VerifiesWithProtocolVersion0x02()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        using var managed = new ManagedSecureCryptoEngine();

        byte[] certFrame = await mcuSec.ProcessFc64FrameAsync(
            1, SecureWireConstants.SubFcGetCert, ReadOnlyMemory<byte>.Empty, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(certFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> certMem));
        DeviceCertificate cert = SecureWireCodec.DecodeDeviceCertificate(certMem.Span);

        HandshakeRequest req = managed.BuildHandshakeRequest(TestVendorSecret, out byte[] appPubXY, out byte[] appSalt);
        byte[] reqBytes = new byte[SecureWireConstants.HandshakeReqSize];
        SecureWireCodec.EncodeHandshakeRequest(req, reqBytes);

        byte[] respFrame = await mcuSec.ProcessFc64FrameAsync(
            1, SecureWireConstants.SubFcHandshakeReq, reqBytes, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(respFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> respMem));
        HandshakeResponse resp = SecureWireCodec.DecodeHandshakeResponse(respMem.Span);

        // Board thật trả mcu_hw_revision = 0x00 (hoặc 0x07 trong MockLink) trong khi chữ ký 162B dùng protocol_version = 0x02
        Assert.Equal((byte)0x00, resp.McuHwRevision);
        Assert.True(managed.VerifyCertAndCompleteHandshake(
            rootCaPubXY, cert, resp, appSalt, appPubXY, out _, out _, out uint managedSid));
        Assert.NotEqual(0u, managedSid);

        // Thay đổi McuHwRevision trên wire không làm hỏng chữ ký vì byte 161 là protocol_version = 0x02
        HandshakeResponse respWithHwRev7 = resp with { McuHwRevision = 0x07 };
        using var managed2 = new ManagedSecureCryptoEngine();
        // Verify trực tiếp qua BuildChallengeInput(0x02) + VerifySignatureP256
        byte[] challenge162 = ManagedSecureCryptoEngine.BuildChallengeInput(
            appSalt, respWithHwRev7.McuSalt, respWithHwRev7.McuPublicKeyXY, appPubXY,
            (byte)respWithHwRev7.StatusCode, SecureWireConstants.ProtocolVersionV2);
        Assert.True(ManagedSecureCryptoEngine.VerifySignatureP256(
            cert.DevicePublicKeyXY, challenge162, respWithHwRev7.McuChallengeSignatureRS));

        // Nếu test Native DLL với HandshakeResponse có McuHwRevision = 0x00
        if (NativeSecureChannelProvider.IsNativeLibraryAvailable())
        {
            using var native = new NativeSecureChannelProvider(flags: 1);
            HandshakeRequest nativeReq = native.BuildHandshakeRequest(TestVendorSecret, out byte[] natAppPub, out byte[] natSalt);
            byte[] natReqBytes = new byte[SecureWireConstants.HandshakeReqSize];
            SecureWireCodec.EncodeHandshakeRequest(nativeReq, natReqBytes);

            byte[] natRespFrame = await mcuSec.ProcessFc64FrameAsync(
                1, SecureWireConstants.SubFcHandshakeReq, natReqBytes, (_, _) => Task.FromResult(Array.Empty<byte>()));
            Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(natRespFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> natRespMem));
            HandshakeResponse natResp = SecureWireCodec.DecodeHandshakeResponse(natRespMem.Span);
            Assert.Equal((byte)0x00, natResp.McuHwRevision);

            Assert.True(native.VerifyCertAndCompleteHandshake(
                rootCaPubXY, cert, natResp, natSalt, natAppPub, out _, out _, out uint nativeSid));
            Assert.NotEqual(0u, nativeSid);
        }
    }

    private sealed class CapturingLoopbackUsbCdcTransport(
        Func<ReadOnlyMemory<byte>, Task> onWriteAsync,
        Func<Memory<byte>, int> onRead) : IUsbCdcTransport
    {
        public bool IsOpen { get; private set; }
        public Task OpenAsync(UsbCdcOptions options, CancellationToken cancellationToken = default) { IsOpen = true; return Task.CompletedTask; }
        public Task CloseAsync(CancellationToken cancellationToken = default) { IsOpen = false; return Task.CompletedTask; }
        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => onWriteAsync(data);
        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Task.FromResult(onRead(buffer));
        public void DiscardBuffers() { }
        public ValueTask DisposeAsync() { IsOpen = false; return ValueTask.CompletedTask; }
    }
}
