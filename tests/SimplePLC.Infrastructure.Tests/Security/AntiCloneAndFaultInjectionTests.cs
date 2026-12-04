using System.Buffers.Binary;
using System.Security.Cryptography;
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
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1));

        // Wrong password fails
        Assert.False(await client.UnlockPlcAsync("WrongPassword"));

        // Correct password unlocks full access
        Assert.True(await client.UnlockPlcAsync("SynaptiX@2026"));
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 4);
        ushort[] result = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.RuleCountStagedAddress, 1);
        Assert.Equal(new ushort[] { 4 }, result);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset initialUtcNow) => _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
