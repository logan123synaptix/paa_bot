using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Sessions;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

public sealed class SecureTunnelEndToEndTests
{
    private static readonly byte[] TestVendorSecret = Enumerable.Range(0x50, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public async Task SecureModbusRtuClient_WriteAndReadHoldingRegisters_EncryptsOnWireAndRoundtrips()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        var capturedFrames = new List<byte[]>();
        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);

        await using var client = new SecureModbusRtuClient(
            async (tx, ct) =>
            {
                capturedFrames.Add(tx.ToArray());
                byte[] rx = await server.ProcessFrameAsync(tx, ct);
                capturedFrames.Add(rx);
                return rx;
            },
            session);

        await client.ConnectAsync();
        Assert.True(client.IsConnected);
        Assert.NotNull(session.VerifiedCertificate);

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);

        ushort[] valuesToWrite = Enumerable.Range(0, 16).Select(i => (ushort)(0x1234 + i)).ToArray();
        await client.WriteMultipleRegistersAsync(1, ModbusRegisterMap.StagingRuleTableBaseAddress, valuesToWrite);

        ushort[] readBack = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 1 }, readBack);

        // Verify all wire frames are FC 0x64 <= 256 bytes and do NOT expose plaintext staging values 0x1234..0x1235
        Assert.All(capturedFrames, f =>
        {
            Assert.Equal(SecureWireConstants.ModbusFunctionSecure, f[1]);
            Assert.True(f.Length <= SecureWireConstants.MaxModbusRtuAduSize);
        });

        byte[] encryptedWriteFrame = capturedFrames[6]; // After GetCert(2) + Handshake(2) + FC06(2)
        Assert.False(ContainsBytes(encryptedWriteFrame, new byte[] { 0x12, 0x34, 0x12, 0x35 }));
    }

    [Fact]
    public async Task SecureModbusRtuClient_WhenPacketCounterHitsRekeyThreshold_AutomaticallyRekeys()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret)
        {
            RekeyThreshold = 2 // Force re-key after 2 encrypted requests
        };

        await using var client = new SecureModbusRtuClient(
            (tx, ct) => server.ProcessFrameAsync(tx, ct),
            session);

        await client.ConnectAsync();
        uint initialSessionId = session.CurrentSessionId;

        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 2);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 3);
        Assert.Equal(initialSessionId, session.CurrentSessionId);

        // 3rd request triggers transparent Re-keying
        ushort[] read = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 3 }, read);
        Assert.NotEqual(initialSessionId, session.CurrentSessionId);
    }

    [Fact]
    public async Task DeviceConnectionFactory_TcpEndpointWithUseSecureTunnel_HandshakesAndReadsDescriptorOverMbap()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = RunLoopbackMbapSecureServerAsync(listener, server, cts.Token);

        var factory = new DeviceConnectionFactory();
        var endpoint = new TcpEndpoint(
            "127.0.0.1",
            port,
            TimeoutMs: 3000,
            UseSecureTunnel: true,
            RootCaPublicKeyXY: rootCaPubXY,
            VendorSecret: TestVendorSecret);

        DeviceConnectionResult result = await factory.ConnectAsync(endpoint, slaveId: 1, cts.Token);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Session);
        await using var session = result.Session;

        Assert.True(session.IsActive);
        Assert.NotNull(session.Descriptor);

        cts.Cancel();
        try { await serverTask; } catch (OperationCanceledException) { /* Expected on teardown */ }
    }

    [Fact]
    public async Task DeviceConnectionFactory_TcpEndpointWithUseSecureTunnel_WrongVendorSecret_FailsConnection()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = RunLoopbackMbapSecureServerAsync(listener, server, cts.Token);

        byte[] wrongSecret = Enumerable.Repeat((byte)0xAA, 32).ToArray();
        var factory = new DeviceConnectionFactory();
        var endpoint = new TcpEndpoint(
            "127.0.0.1",
            port,
            TimeoutMs: 1000,
            UseSecureTunnel: true,
            RootCaPublicKeyXY: rootCaPubXY,
            VendorSecret: wrongSecret);

        DeviceConnectionResult result = await factory.ConnectAsync(endpoint, slaveId: 1, cts.Token);
        Assert.False(result.IsSuccess);

        cts.Cancel();
        try { await serverTask; } catch (OperationCanceledException) { /* Expected on teardown */ }
    }

    [Fact]
    public async Task SecurityGateway_SetUnlockClearPassword_RoundtripsAndHandlesPhase1NotSupported()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);

        await using var client = new SecureModbusRtuClient(
            (tx, ct) => server.ProcessFrameAsync(tx, ct),
            session);

        await client.ConnectAsync();

        var gateway = new SecurityGateway(client);
        Assert.True(gateway.IsSecureTunnelActive);

        // Phase 1 simulation: MCU returns 0x06 NotSupported
        mcuSec.SupportsPlcPasswordCommands = false;
        Assert.Equal(SecureStatusCode.NotSupported, await gateway.SetPlcPasswordAsync("Secret#123"));

        // Phase 2 simulation: Set password -> Lock -> Unlock -> Clear
        mcuSec.SupportsPlcPasswordCommands = true;
        Assert.Equal(SecureStatusCode.Ok, await gateway.SetPlcPasswordAsync("Secret#123"));
        Assert.True(await client.UnlockPlcAsync("Secret#123"));
        Assert.Equal(SecureStatusCode.Ok, await gateway.ClearPlcPasswordAsync("Secret#123"));

        // Plaintext client reports IsSecureTunnelActive = false and NotSupported
        var plaintextGateway = new SecurityGateway(new FakeModbusClient(new McuReferenceSimulator(), isConnected: true));
        Assert.False(plaintextGateway.IsSecureTunnelActive);
        Assert.Equal(SecureStatusCode.NotSupported, await plaintextGateway.SetPlcPasswordAsync("Secret#123"));
    }

    [Fact]
    public async Task DeviceConnectionFactory_SimulatorEndpointWithUseSecureTunnel_EnablesSecurityGateway()
    {
        var factory = new DeviceConnectionFactory();
        var endpoint = new SimulatorEndpoint(UseSecureTunnel: true);

        DeviceConnectionResult result = await factory.ConnectAsync(endpoint, slaveId: 1);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Session);
        await using var session = result.Session;

        Assert.True(session.Security.IsSecureTunnelActive);
        Assert.Equal(SecureStatusCode.Ok, await session.Security.SetPlcPasswordAsync("SimPass#2026"));
        Assert.Equal(SecureStatusCode.Ok, await session.Security.ClearPlcPasswordAsync("SimPass#2026"));
    }

    [Fact]
    public async Task DeviceConnectionFactory_TcpEndpointWithUseSecureTunnel_Read105RegistersWithin260B_Succeeds()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        Task serverTask = RunLoopbackMbapSecureServerAsync(listener, server, cts.Token);

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync(IPAddress.Loopback, port, cts.Token);
        await using NetworkStream stream = tcpClient.GetStream();

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret, framer: new TcpMbapSecureWireFramer());
        await using var client = new SecureModbusRtuClient(
            async (tx, ct) =>
            {
                await stream.WriteAsync(tx, ct);
                byte[] header = new byte[6];
                await ReadExactOrZeroAsync(stream, header, ct);
                ushort rem = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2));
                byte[] full = new byte[6 + rem];
                header.CopyTo(full, 0);
                await ReadExactOrZeroAsync(stream, full.AsMemory(6, rem), ct);
                return full;
            },
            session);

        try
        {
            await client.ConnectAsync(cts.Token);

            // Lựa chọn A: tối đa 105 thanh ghi / lần đọc (5 + 2*105 = 215B <= 216B ciphertext -> 256B MBAP <= 260B)
            ushort[] regs = await client.ReadHoldingRegistersAsync(
                1,
                SimplePLC.Protocol.Constants.ModbusRegisterMap.ActiveRuleTableBaseAddress,
                105,
                cts.Token);
            Assert.Equal(105, regs.Length);
        }
        finally
        {
            cts.Cancel();
            try { await serverTask; } catch (OperationCanceledException) { /* Expected on teardown */ }
        }
    }

    [Fact]
    public async Task ManagedCrypto_DirectionalKeys_CrossDirectionDecryptFailsAndTamperedStatusRejected()
    {
        byte[] sharedSecret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        byte[] appSalt = Enumerable.Range(0xA0, 16).Select(i => (byte)i).ToArray();
        byte[] mcuSalt = Enumerable.Range(0xB0, 16).Select(i => (byte)i).ToArray();

        ManagedSecureCryptoEngine.DeriveSessionKeys(
            sharedSecret,
            appSalt,
            mcuSalt,
            out byte[] appToMcuKey,
            out byte[] mcuToAppKey,
            out uint sessionId);

        Assert.NotEqual(appToMcuKey, mcuToAppKey);

        using var engine = new ManagedSecureCryptoEngine();
        byte[] reqEncrypted = engine.EncryptFrame(appToMcuKey, sessionId, 0, new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01 });

        // C1: Chiều MCU->App (dùng mcuToAppKey) không thể giải mã nhầm gói của chiều App->MCU (kể cả cùng counter = 0)
        Assert.False(engine.TryDecryptFrame(mcuToAppKey, sessionId, 0, reqEncrypted, out _, out _));
        Assert.True(engine.TryDecryptFrame(appToMcuKey, sessionId, 0, reqEncrypted, out _, out _));

        // M2: Chữ ký Challenge bao gồm status_code và version; lật status_code phải bị từ chối
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        byte[] certFrame = await mcuSec.ProcessFc64FrameAsync(1, SecureWireConstants.SubFcGetCert, ReadOnlyMemory<byte>.Empty, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(certFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> certMem));
        DeviceCertificate cert = SecureWireCodec.DecodeDeviceCertificate(certMem.Span);

        HandshakeRequest req = engine.BuildHandshakeRequest(TestVendorSecret, out byte[] appPubXY, out byte[] localAppSalt);
        byte[] reqBytes = new byte[SecureWireConstants.HandshakeReqSize];
        SecureWireCodec.EncodeHandshakeRequest(req, reqBytes);
        byte[] respFrame = await mcuSec.ProcessFc64FrameAsync(1, SecureWireConstants.SubFcHandshakeReq, reqBytes, (_, _) => Task.FromResult(Array.Empty<byte>()));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(respFrame.AsMemory(), out _, out _, out ReadOnlyMemory<byte> respMem));
        HandshakeResponse resp = SecureWireCodec.DecodeHandshakeResponse(respMem.Span);

        HandshakeResponse tamperedStatusResp = resp with { StatusCode = SecureStatusCode.PasswordRequired };
        Assert.False(engine.VerifyCertAndCompleteHandshake(
            rootCaPubXY,
            cert,
            tamperedStatusResp,
            localAppSalt,
            appPubXY,
            out _,
            out _,
            out _));
    }

    [Fact]
    public async Task SecurityGateway_ClearPlcPasswordWithWrongPassword_ReturnsInvalidTokenAndRemainsLocked()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        mcuSec.SetPlcPassword("RealPass#2026");
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) => server.ProcessFrameAsync(tx, ct),
            session);

        await client.ConnectAsync();
        var gateway = new SecurityGateway(client);

        Assert.Equal(SecureStatusCode.InvalidToken, await gateway.ClearPlcPasswordAsync("WrongPass!"));
        Assert.True(mcuSec.IsPasswordLocked);
        Assert.Equal(SecureStatusCode.Ok, await gateway.ClearPlcPasswordAsync("RealPass#2026"));
        Assert.False(mcuSec.IsPasswordLocked);
    }

    [Fact]
    public async Task McuSecurityModule_StrayHandshakeReq_DoesNotDropActiveSessionUntilNewSessionPromotes()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto1 = new ManagedSecureCryptoEngine();
        var session1 = new SecureTunnelSession(crypto1, rootCaPubXY, TestVendorSecret);
        await using var client1 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session1);
        await client1.ConnectAsync();

        // Gửi một HandshakeReq khác (nhưng chưa gửi SubFC 0x03 từ phiên mới)
        using var crypto2 = new ManagedSecureCryptoEngine();
        var session2 = new SecureTunnelSession(crypto2, rootCaPubXY, TestVendorSecret);
        await session2.EstablishAsync(1, (tx, ct) => server.ProcessFrameAsync(tx, ct));

        // M1: Phiên 1 đang hoạt động vẫn đọc thanh ghi thành công, không bị đá văng!
        ushort[] regs1 = await client1.ReadHoldingRegistersAsync(1, 0x0000, 4);
        Assert.Equal(4, regs1.Length);

        // Khi phiên 2 thực sự gửi gói SubFC 0x03 hợp lệ, MCU mới promote sang phiên 2
        await using var client2 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session2);
        ushort[] regs2 = await client2.ReadHoldingRegistersAsync(1, 0x0000, 4);
        Assert.Equal(4, regs2.Length);
    }

    [Fact]
    public async Task SecureModbusRtuClient_ReadHoldingRegisters_Over105_AutoChunksSafely()
    {
        var sim = new McuReferenceSimulator();
        SeedHoldingRegisters(sim, 0x2000, 250, 0x3000);

        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(sim, slaveId: 1) { SecurityModule = mcuSec };

        int secureDataCalls = 0;
        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) =>
            {
                if (tx.Length > 3 && tx.Span[1] == SecureWireConstants.ModbusFunctionSecure && tx.Span[2] == SecureWireConstants.SubFcSecureData)
                {
                    secureDataCalls++;
                }
                return server.ProcessFrameAsync(tx, ct);
            },
            session);
        await client.ConnectAsync();

        ushort[] read250 = await client.ReadHoldingRegistersAsync(1, 0x2000, 250);
        Assert.Equal(3, secureDataCalls); // 105 + 105 + 40
        Assert.Equal(250, read250.Length);
        for (int i = 0; i < 250; i++)
        {
            Assert.Equal((ushort)(0x3000 + i), read250[i]);
        }
    }

    [Fact]
    public async Task SecureModbusRtuClient_WriteMultipleRegisters_Over103_AutoChunksSafely()
    {
        var sim = new McuReferenceSimulator();
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(sim, slaveId: 1) { SecurityModule = mcuSec };

        int secureWriteCalls = 0;
        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) =>
            {
                if (tx.Length > 3 && tx.Span[1] == SecureWireConstants.ModbusFunctionSecure && tx.Span[2] == SecureWireConstants.SubFcSecureData)
                {
                    secureWriteCalls++;
                }
                return server.ProcessFrameAsync(tx, ct);
            },
            session);
        await client.ConnectAsync();

        var payload = new ushort[110];
        for (int i = 0; i < payload.Length; i++) payload[i] = (ushort)(0x5000 + i);

        await client.WriteMultipleRegistersAsync(1, 0x2000, payload);
        Assert.Equal(2, secureWriteCalls); // 103 + 7

        ushort[] readBack = await client.ReadHoldingRegistersAsync(1, 0x2000, 110);
        Assert.Equal(payload, readBack);
    }

    [Fact]
    public async Task SecureTunnelSession_UnwrapAndDecrypt_WhenMcuReturnsFc0xE4Exception_SurfacesModbusProtocolException()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1) { SecurityModule = mcuSec };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await session.EstablishAsync(1, (tx, ct) => server.ProcessFrameAsync(tx, ct));

        byte[] exFrame = new byte[5];
        exFrame[0] = 1;
        exFrame[1] = SecureWireConstants.ModbusFunctionSecureException;
        exFrame[2] = (byte)SimplePLC.Protocol.Enums.ModbusExceptionCode.IllegalDataValue;
        ushort crc = SimplePLC.Protocol.Cryptography.Crc16Modbus.Compute(exFrame.AsSpan(0, 3));
        BinaryPrimitives.WriteUInt16LittleEndian(exFrame.AsSpan(3, 2), crc);

        var ex = Assert.Throws<SimplePLC.Protocol.Exceptions.ModbusProtocolException>(() => session.UnwrapAndDecrypt(exFrame));
        Assert.Equal(SimplePLC.Protocol.Enums.ModbusExceptionCode.IllegalDataValue, ex.ExceptionCode);
        Assert.Equal(SecureWireConstants.ModbusFunctionSecure, ex.FunctionCode);
    }

    [Fact]
    public async Task SecureModbusRtuClient_WhenInnerMcuReturnsModbusException_ThrowsModbusProtocolException()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1) { SecurityModule = mcuSec };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        // Ghi vào địa chỉ read-only 0x0000 để MCU trả về Modbus Exception bên trong đường hầm FC 0x64
        var ex = await Assert.ThrowsAsync<SimplePLC.Protocol.Exceptions.ModbusProtocolException>(
            () => client.WriteMultipleRegistersAsync(1, 0x0000, new ushort[] { 1, 2 }));
        Assert.Equal((byte)0x10, ex.FunctionCode);
    }

    private static void SeedHoldingRegisters(McuReferenceSimulator sim, ushort startAddr, int count, int baseValue)
    {
        var span = sim.Memory.InternalMutableSpan(startAddr, count);
        for (int i = 0; i < count; i++)
        {
            span[i] = (ushort)(baseValue + i);
        }
    }

    private static async Task RunLoopbackMbapSecureServerAsync(
        TcpListener listener,
        McuModbusRtuServer rtuServer,
        CancellationToken ct)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();

        byte[] header = new byte[6];
        while (!ct.IsCancellationRequested)
        {
            int got = await ReadExactOrZeroAsync(stream, header, ct).ConfigureAwait(false);
            if (got == 0) break;

            ushort remaining = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2));
            byte[] mbapFrame = new byte[6 + remaining];
            header.CopyTo(mbapFrame, 0);
            int bodyGot = await ReadExactOrZeroAsync(stream, mbapFrame.AsMemory(6, remaining), ct).ConfigureAwait(false);
            if (bodyGot == 0) break;

            if (!SecureWireCodec.TryUnwrapModbusFc64TcpFrame(mbapFrame.AsMemory(), out ushort txId, out byte unitId, out byte subFc, out ReadOnlyMemory<byte> payload))
            {
                break;
            }

            byte[] rtuReq = SecureWireCodec.WrapModbusFc64RtuFrame(unitId, subFc, payload.Span, enforceRtuAduLimit: false);
            byte[] rtuResp = await rtuServer.ProcessFrameAsync(rtuReq, ct).ConfigureAwait(false);
            if (rtuResp.Length == 0)
            {
                // Silent Drop simulation
                continue;
            }

            if (SecureWireCodec.TryUnwrapModbusFc64RtuFrame(rtuResp.AsMemory(), out byte respUnit, out byte respSubFc, out ReadOnlyMemory<byte> respPayload))
            {
                byte[] mbapResp = SecureWireCodec.WrapModbusFc64TcpFrame(txId, respUnit, respSubFc, respPayload.Span);
                await stream.WriteAsync(mbapResp, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task<int> ReadExactOrZeroAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (n == 0) return 0;
            total += n;
        }
        return total;
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return true;
            }
        }
        return false;
    }
}
