using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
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
