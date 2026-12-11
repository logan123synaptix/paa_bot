using System.Threading.Tasks;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using Xunit;

namespace SimplePLC.Infrastructure.Tests;

public sealed class WifiClientTests
{
    [Fact]
    public async Task WriteAndReadWifiConfig_Roundtrip_ShouldSucceed()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1");
        var wifiClient = new WifiClient(fakeClient);

        var config = new WifiConfigDto
        {
            Enabled = true,
            Mode = 0,
            IsDhcp = false,
            AutoReconnect = true,
            Ssid = "SmartFactory_ST67",
            Password = "SecurePassword2026",
            StaticIp = "192.168.1.88",
            StaticSubnet = "255.255.255.0",
            StaticGateway = "192.168.1.1",
            StaticDns = "8.8.8.8"
        };

        // Act
        await wifiClient.WriteWifiConfigAsync(1, config);
        var readConfig = await wifiClient.ReadWifiConfigAsync(1);

        // Assert
        Assert.True(readConfig.Enabled);
        Assert.Equal(0, readConfig.Mode);
        Assert.False(readConfig.IsDhcp);
        Assert.True(readConfig.AutoReconnect);
        Assert.Equal("SmartFactory_ST67", readConfig.Ssid);
        Assert.Equal("SecurePassword2026", readConfig.Password);
        Assert.Equal("192.168.1.88", readConfig.StaticIp);
        Assert.Equal("255.255.255.0", readConfig.StaticSubnet);
        Assert.Equal("192.168.1.1", readConfig.StaticGateway);
        Assert.Equal("8.8.8.8", readConfig.StaticDns);
    }

    [Fact]
    public async Task TriggerWifiCommand_ShouldWriteSingleRegister()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1");
        var wifiClient = new WifiClient(fakeClient);

        // Act
        await wifiClient.TriggerWifiCommandAsync(1, ModbusRegisterMap.WifiCmdStartScan);

        // Assert
        var status = await wifiClient.ReadWifiScanStatusAsync(1);
        Assert.Equal(ModbusRegisterMap.WifiCmdStartScan, status.Command);
    }

    [Fact]
    public async Task ReadWifiScanResults_ShouldDecodeFromSimulator()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1");
        var wifiClient = new WifiClient(fakeClient);

        // Ghi giả lập 1 AP vào bảng scan 0x1350 của Simulator qua internal memory của MCU
        var apRegisters = new ushort[ModbusRegisterMap.WifiRegistersPerAp];
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodePackedAscii("ST67_Demo_AP", apRegisters.AsSpan(0, 16), 32);
        apRegisters[16] = unchecked((ushort)(short)-50); // -50 dBm
        apRegisters[17] = (3 << 8) | 6; // WPA2-PSK, Ch 6
        apRegisters[18] = 0x0080;
        apRegisters[19] = 0xE101;
        apRegisters[20] = 0x0203;

        apRegisters.CopyTo(fakeClient.Simulator.Memory.InternalMutableSpan(ModbusRegisterMap.WifiScanTableBaseAddress, ModbusRegisterMap.WifiRegistersPerAp));

        // Act
        var results = await wifiClient.ReadWifiScanResultsAsync(1, 1);

        // Assert
        Assert.Single(results);
        Assert.Equal("ST67_Demo_AP", results[0].Ssid);
        Assert.Equal(-50, results[0].RssiDbm);
        Assert.Equal(3, results[0].AuthMode);
        Assert.Equal("WPA2-PSK", results[0].AuthModeDisplay);
        Assert.Equal(6, results[0].Channel);
        Assert.Equal("00:80:E1:01:02:03", results[0].Bssid);
    }

    [Fact]
    public async Task ReadWifiScanResults_WhenCountExceedsModbusLimit_ShouldChunkRequestsSuccessfully()
    {
        // Arrange: 8 APs = 176 registers (> 125 register limit of Modbus FC03)
        var fakeClient = new FakeModbusClient();
        await fakeClient.ConnectAsync("COM1");
        var wifiClient = new WifiClient(fakeClient);

        // Ghi giả lập 8 APs vào simulator memory
        for (int i = 0; i < 8; i++)
        {
            var ap = new ushort[ModbusRegisterMap.WifiRegistersPerAp];
            SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodePackedAscii($"AP_{i + 1}", ap.AsSpan(0, 16), 32);
            ap[16] = unchecked((ushort)(short)(-50 - i * 5)); // RSSI from -50 dBm to -85 dBm (signed 16-bit)
            ap[17] = (ushort)((3 << 8) | (i + 1)); // WPA2-PSK, Channel i+1

            ushort addr = (ushort)(ModbusRegisterMap.WifiScanTableBaseAddress + i * ModbusRegisterMap.WifiRegistersPerAp);
            ap.CopyTo(fakeClient.Simulator.Memory.InternalMutableSpan(addr, ModbusRegisterMap.WifiRegistersPerAp));
        }

        // Act: Đọc toàn bộ 8 APs (trước đây throw ArgumentOutOfRangeException do 176 > 125)
        var results = await wifiClient.ReadWifiScanResultsAsync(1, 8);

        // Assert: Cả 8 APs phải được giải mã đầy đủ qua 2 chunk (4 APs + 4 APs, mỗi chunk 88 thanh ghi <= 105)
        Assert.Equal(8, results.Count);
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal($"AP_{i + 1}", results[i].Ssid);
            Assert.Equal(-50 - i * 5, results[i].RssiDbm);
            Assert.Equal(i + 1, results[i].Channel);
        }
    }

    [Fact]
    public async Task ReadWifiScanResultsAsync_8Aps_OverSecureTunnel_Chunks88RegsPerRequest_AndSucceeds()
    {
        var sim = new SimplePLC.Infrastructure.Simulator.McuReferenceSimulator();
        for (int i = 0; i < 8; i++)
        {
            var ap = new ushort[ModbusRegisterMap.WifiRegistersPerAp];
            SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodePackedAscii($"SEC_AP_{i + 1}", ap.AsSpan(0, 16), 32);
            ap[16] = unchecked((ushort)(short)(-45 - i * 3));
            ap[17] = (ushort)((3 << 8) | (i + 1));

            ushort addr = (ushort)(ModbusRegisterMap.WifiScanTableBaseAddress + i * ModbusRegisterMap.WifiRegistersPerAp);
            ap.CopyTo(sim.Memory.InternalMutableSpan(addr, ModbusRegisterMap.WifiRegistersPerAp));
        }

        byte[] vendorSecret = new byte[32];
        for (int i = 0; i < vendorSecret.Length; i++) vendorSecret[i] = (byte)(i + 0x20);
        (var mcuSec, byte[] rootCaPubXY) = SimplePLC.Infrastructure.Security.McuSecurityModule.CreateProvisionedForTesting(vendorSecret);
        var server = new SimplePLC.Infrastructure.Simulator.McuModbusRtuServer(sim, slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        int secureDataRequests = 0;
        using var crypto = new SimplePLC.Protocol.Security.ManagedSecureCryptoEngine();
        var session = new SimplePLC.Infrastructure.Security.SecureTunnelSession(crypto, rootCaPubXY, vendorSecret);
        await using var secureClient = new SimplePLC.Infrastructure.Security.SecureModbusRtuClient(
            (tx, ct) =>
            {
                if (tx.Length > 3 && tx.Span[1] == SimplePLC.Protocol.Security.SecureWireConstants.ModbusFunctionSecure &&
                    tx.Span[2] == SimplePLC.Protocol.Security.SecureWireConstants.SubFcSecureData)
                {
                    secureDataRequests++;
                }
                return server.ProcessFrameAsync(tx, ct);
            },
            session);
        await secureClient.ConnectAsync();

        var wifiClient = new WifiClient(secureClient);
        var results = await wifiClient.ReadWifiScanResultsAsync(1, 8);

        Assert.Equal(2, secureDataRequests); // 4 APs (88 regs) + 4 APs (88 regs) <= 105 regs
        Assert.Equal(8, results.Count);
        Assert.Equal("SEC_AP_1", results[0].Ssid);
        Assert.Equal("SEC_AP_8", results[7].Ssid);
    }
}
