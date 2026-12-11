using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

public sealed class AntiCloneAndFaultInjectionTests
{
    private static readonly byte[] TestVendorSecret = Enumerable.Range(0x70, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public async Task ConnectAsync_ClonedHardwareWithRogueCaCert_ThrowsCryptographicException()
    {
        // Genuine App trusts genuineRootCaPubXY, but connects to a cloned MCU signed by a rogue CA
        (_, byte[] genuineRootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        (McuSecurityModule clonedMcu, _) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);

        var clonedServer = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = clonedMcu
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, genuineRootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) => clonedServer.ProcessFrameAsync(tx, ct),
            session);

        await Assert.ThrowsAsync<CryptographicException>(() => client.ConnectAsync());
        Assert.False(client.IsConnected);
        Assert.Null(session.VerifiedCertificate);
    }

    [Fact]
    public async Task ProcessFrameAsync_ReplayedEncryptedFrame_IsSilentlyDropped()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        byte[]? capturedWriteFrame = null;
        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient(
            (tx, ct) =>
            {
                if (tx.Span[2] == SecureWireConstants.SubFcSecureData)
                {
                    capturedWriteFrame = tx.ToArray();
                }
                return server.ProcessFrameAsync(tx, ct);
            },
            session);

        await client.ConnectAsync();
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.NotNull(capturedWriteFrame);

        // Attacker replays the exact captured FC 0x64 SubFC 0x03 frame
        byte[] replayResponse = await server.ProcessFrameAsync(capturedWriteFrame);
        Assert.Empty(replayResponse); // Silent Drop
    }

    [Fact]
    public async Task ProcessFrameAsync_TamperedCiphertext_IsSilentlyDropped()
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

        // Build a valid encrypted frame, flip 1 bit in ciphertext, and recompute outer Modbus CRC16
        byte[] validFrame = session.EncryptAndWrap(1, new byte[] { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01, 0x84, 0x0A });
        validFrame[20] ^= 0x01;
        ushort newCrc = Crc16Modbus.Compute(validFrame.AsSpan(0, validFrame.Length - 2));
        BinaryPrimitives.WriteUInt16LittleEndian(validFrame.AsSpan(validFrame.Length - 2, 2), newCrc);

        byte[] response = await server.ProcessFrameAsync(validFrame);
        Assert.Empty(response); // Silent Drop due to Poly1305 verification failure
    }

    [Fact]
    public async Task Handshake_ThreeInvalidVendorTokensIn10Seconds_Triggers5SecondPenaltyLockout()
    {
        var fakeTime = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(
            TestVendorSecret,
            timeProvider: fakeTime);

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        byte[] wrongVendorSecret = Enumerable.Repeat((byte)0xFF, 32).ToArray();

        // 3 failed handshake attempts within 10s
        for (int i = 0; i < 3; i++)
        {
            using var badCrypto = new ManagedSecureCryptoEngine();
            var badSession = new SecureTunnelSession(badCrypto, rootCaPubXY, wrongVendorSecret);
            await using var badClient = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), badSession);
            await Assert.ThrowsAsync<CryptographicException>(() => badClient.ConnectAsync());
            fakeTime.Advance(TimeSpan.FromSeconds(1));
        }

        // Now even a GENUINE client is locked out (GetCert returns empty Silent Drop)
        using var goodCrypto = new ManagedSecureCryptoEngine();
        var goodSession = new SecureTunnelSession(goodCrypto, rootCaPubXY, TestVendorSecret);
        await using var goodClient = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), goodSession);
        await Assert.ThrowsAsync<InvalidOperationException>(() => goodClient.ConnectAsync());

        // Advance time past 5s lockout -> genuine client succeeds
        fakeTime.Advance(TimeSpan.FromSeconds(6));
        await goodClient.ConnectAsync();
        Assert.True(goodClient.IsConnected);
    }

    [Fact]
    public async Task ProcessFrameAsync_StrictSecurityEnforced_SilentlyDropsPlaintextModbus()
    {
        (McuSecurityModule mcuSec, _) = McuSecurityModule.CreateProvisionedForTesting(
            TestVendorSecret,
            strictSecurityEnforced: true);

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        byte[] plaintextFc03 = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x01, 0x84, 0x0A };
        byte[] response = await server.ProcessFrameAsync(plaintextFc03);
        Assert.Empty(response);
    }

    [Fact]
    public async Task PlcAccessPassword_BlocksRegisterAccessUntilUnlockedWithCorrectPassword()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        mcuSec.SetPlcPassword("SynaptiX@2026");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);

        await client.ConnectAsync();
        Assert.True(session.IsPasswordRequired);

        // Reading registers before unlocking fails with Modbus exception 0x04
        var lockedEx = await Assert.ThrowsAsync<SimplePLC.Protocol.Exceptions.ModbusProtocolException>(
            () => client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1));
        Assert.Equal(SimplePLC.Protocol.Enums.ModbusExceptionCode.SlaveDeviceFailure, lockedEx.ExceptionCode);

        // Wrong password fails
        Assert.False(await client.UnlockPlcAsync("WrongPassword"));

        // Correct password unlocks full access
        Assert.True(await client.UnlockPlcAsync("SynaptiX@2026"));
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 4);
        ushort[] result = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 4 }, result);
    }

    [Fact]
    public async Task UnlockPlc_FiveConsecutiveFailedAttempts_TriggersLockedOutAndPersistsAcrossReconnect()
    {
        var fakeTime = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(
            TestVendorSecret,
            timeProvider: fakeTime);
        mcuSec.SetPlcPassword("SynaptiX@2026");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.False(await client.UnlockPlcAsync("WrongPassword"));
        }

        // 6th attempt triggers LockedOut and sets _lockoutUntil
        byte[] innerUnlock = SecureWireCodec.WrapModbusFc64RtuFrame(
            1,
            SecureWireConstants.SubCmdAuthUnlock,
            Encoding.UTF8.GetBytes("WrongPassword"));
        byte[] encryptedReq = session.EncryptAndWrap(1, innerUnlock);
        byte[] encryptedResp = await server.ProcessFrameAsync(encryptedReq);
        byte[] innerResp = session.UnwrapAndDecrypt(encryptedResp);
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(innerResp.AsMemory(), out _, out byte subCmd, out ReadOnlyMemory<byte> payload));
        Assert.Equal(SecureWireConstants.SubCmdAuthUnlock, subCmd);
        Assert.Equal((byte)SecureStatusCode.LockedOut, payload.Span[0]);

        // Reconnect attempt while locked out is silently dropped even after ZeroizeSession
        mcuSec.ZeroizeSession();
        using var crypto2 = new ManagedSecureCryptoEngine();
        var session2 = new SecureTunnelSession(crypto2, rootCaPubXY, TestVendorSecret);
        await using var client2 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client2.ConnectAsync());

        // Advance time past 5s lockout -> reconnect and unlock succeed
        fakeTime.Advance(TimeSpan.FromSeconds(6));
        await client2.ConnectAsync();
        Assert.True(await client2.UnlockPlcAsync("SynaptiX@2026"));
    }

    [Fact]
    public async Task ClearPlcPassword_FiveConsecutiveFailedAttempts_TriggersLockedOutAndPersistsAcrossReconnect()
    {
        var fakeTime = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(
            TestVendorSecret,
            timeProvider: fakeTime);
        mcuSec.SetPlcPassword("SynaptiX@2026");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(SecureStatusCode.InvalidToken, await client.ClearPlcPasswordAsync("WrongPassword"));
        }

        Assert.Equal(SecureStatusCode.LockedOut, await client.ClearPlcPasswordAsync("WrongPassword"));

        // Lockout persists across ZeroizeSession + reconnect
        mcuSec.ZeroizeSession();
        using var crypto2 = new ManagedSecureCryptoEngine();
        var session2 = new SecureTunnelSession(crypto2, rootCaPubXY, TestVendorSecret);
        await using var client2 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client2.ConnectAsync());

        // Advance time past 5s lockout -> reconnect and clear succeed
        fakeTime.Advance(TimeSpan.FromSeconds(6));
        await client2.ConnectAsync();
        Assert.Equal(SecureStatusCode.Ok, await client2.ClearPlcPasswordAsync("SynaptiX@2026"));
        Assert.False(mcuSec.IsPasswordLocked);
    }

    [Fact]
    public async Task PlcPasswordAttempts_ZeroizeBeforeLockout_PersistsFailedCountAcrossReconnect()
    {
        var fakeTime = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(
            TestVendorSecret,
            timeProvider: fakeTime);
        mcuSec.SetPlcPassword("SynaptiX@2026");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto1 = new ManagedSecureCryptoEngine();
        var session1 = new SecureTunnelSession(crypto1, rootCaPubXY, TestVendorSecret);
        await using var client1 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session1);
        await client1.ConnectAsync();

        for (int i = 0; i < 4; i++)
        {
            Assert.False(await client1.UnlockPlcAsync("WrongPassword"));
        }

        // Disconnect / zeroize before 5th failure
        mcuSec.ZeroizeSession();

        using var crypto2 = new ManagedSecureCryptoEngine();
        var session2 = new SecureTunnelSession(crypto2, rootCaPubXY, TestVendorSecret);
        await using var client2 = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session2);
        await client2.ConnectAsync();

        // 5th failure on new session -> next call triggers LockedOut
        Assert.Equal(SecureStatusCode.InvalidToken, await client2.ClearPlcPasswordAsync("WrongPassword"));
        Assert.Equal(SecureStatusCode.LockedOut, await client2.ClearPlcPasswordAsync("WrongPassword"));
    }

    [Fact]
    public async Task SetPlcPassword_WhilePasswordLocked_ReturnsPasswordRequired()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        mcuSec.SetPlcPassword("SynaptiX@2026");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        SecureStatusCode status = await client.SetPlcPasswordAsync("NewPassword@2026");
        Assert.Equal(SecureStatusCode.PasswordRequired, status);
    }

    [Fact]
    public async Task InnerSecurityCommand_BadLengthPayload_ReturnsBadLength()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        // SubCmdAuthSetPwd requires SaltSize (16) + 32 = 48 bytes; send 10 bytes -> BadLength
        byte[] badSetPwd = SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubCmdAuthSetPwd, new byte[10]);
        byte[] setPwdResp = session.UnwrapAndDecrypt(await server.ProcessFrameAsync(session.EncryptAndWrap(1, badSetPwd)));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(setPwdResp.AsMemory(), out _, out byte setSubCmd, out ReadOnlyMemory<byte> setPayload));
        Assert.Equal(SecureWireConstants.SubCmdAuthSetPwd, setSubCmd);
        Assert.Equal((byte)SecureStatusCode.BadLength, setPayload.Span[0]);

        // SubCmdAuthClearPwd with empty payload when password is set -> BadLength
        mcuSec.SetPlcPassword("SynaptiX@2026");
        byte[] badClearPwd = SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubCmdAuthClearPwd, Array.Empty<byte>());
        byte[] clearPwdResp = session.UnwrapAndDecrypt(await server.ProcessFrameAsync(session.EncryptAndWrap(1, badClearPwd)));
        Assert.True(SecureWireCodec.TryUnwrapModbusFc64RtuFrame(clearPwdResp.AsMemory(), out _, out byte clearSubCmd, out ReadOnlyMemory<byte> clearPayload));
        Assert.Equal(SecureWireConstants.SubCmdAuthClearPwd, clearSubCmd);
        Assert.Equal((byte)SecureStatusCode.BadLength, clearPayload.Span[0]);
    }

    [Fact]
    public async Task InnerSecurityCommand_UnknownSubCmd_ReturnsIllegalFunctionException()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        byte[] unknownCmd = SecureWireCodec.WrapModbusFc64RtuFrame(1, 0x7F, new byte[] { 0x01 });
        byte[] innerResp = session.UnwrapAndDecrypt(await server.ProcessFrameAsync(session.EncryptAndWrap(1, unknownCmd)));

        Assert.Equal(5, innerResp.Length);
        Assert.Equal((byte)(SecureWireConstants.ModbusFunctionSecure | 0x80), innerResp[1]);
        Assert.Equal((byte)0x01, innerResp[2]);
    }

    [Fact]
    public async Task WriteMultipleRegistersAsync_OutOfRangeCount_ThrowsArgumentOutOfRangeException()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret);
        await using var client = new SecureModbusRtuClient((tx, ct) => server.ProcessFrameAsync(tx, ct), session);
        await client.ConnectAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.WriteMultipleRegistersAsync(1, 0, Array.Empty<ushort>()));

        // Auto-chunking: ghi 124 thanh ghi (> 103) vào vùng ghi được 0x2000 phải thành công qua 2 chunk (103 + 21)
        await client.WriteMultipleRegistersAsync(1, 0x2000, new ushort[124]);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
