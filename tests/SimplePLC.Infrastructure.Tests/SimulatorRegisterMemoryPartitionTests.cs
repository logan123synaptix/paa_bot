using System;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Constants;
using Xunit;

namespace SimplePLC.Infrastructure.Tests;

/// <summary>
/// Unit tests chuyên biệt kiểm tra quyền truy cập (Access Control) và tính toàn vẹn phân vùng nhớ
/// của SimulatorRegisterMemory đối với vùng nhớ Cloud & IIoT Zone 0x2000 (SPLC V2.1).
/// </summary>
public sealed class SimulatorRegisterMemoryPartitionTests : IDisposable
{
    private readonly SimulatorRegisterMemory _memory = new();

    public void Dispose()
    {
        _memory.Dispose();
    }

    [Fact]
    public void IsReadableRange_MqttTelemetry_All8BlocksAndFullTable_AreReadable()
    {
        // Toàn bộ bảng Telemetry 768 thanh ghi tại 0x2000
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttTelemetryTableBaseAddress, ModbusRegisterMap.MqttTableTotalLength));

        // Từng khối lẻ trong 8 khối Telemetry (mỗi khối 96 thanh ghi)
        for (int i = 0; i < ModbusRegisterMap.MqttMaxBlocks; i++)
        {
            ushort blockAddr = ModbusRegisterMap.GetMqttBlockAddress(i);
            Assert.True(SimulatorRegisterMemory.IsReadableRange(blockAddr, ModbusRegisterMap.MqttRegistersPerBlock),
                $"Block {i} at 0x{blockAddr:X04} must be readable.");
        }
    }

    [Fact]
    public void IsReadableRange_MqttSubscribe_All8BlocksAndFullTable_AreReadable()
    {
        // Toàn bộ bảng Subscribe 512 thanh ghi tại 0x2300
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttSubscribeTableBaseAddress, ModbusRegisterMap.MqttSubscribeTableTotalLength));

        // Từng khối lẻ trong 8 khối Subscribe (mỗi khối 64 thanh ghi)
        for (int i = 0; i < ModbusRegisterMap.MqttSubscribeMaxBlocks; i++)
        {
            ushort blockAddr = ModbusRegisterMap.GetMqttSubscribeBlockAddress(i);
            Assert.True(SimulatorRegisterMemory.IsReadableRange(blockAddr, ModbusRegisterMap.MqttSubscribeRegistersPerBlock),
                $"Subscribe Block {i} at 0x{blockAddr:X04} must be readable.");
        }
    }

    [Fact]
    public void IsReadableRange_BrokerAndWillAndCertStaging_AreReadable()
    {
        // Broker 96 thanh ghi tại 0x2500
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttBrokerConfigBaseAddress, ModbusRegisterMap.MqttBrokerConfigRegisters));

        // Will 32 thanh ghi tại 0x2560
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters));

        // Cert staging buffer 64 thanh ghi tại 0x2580
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttCertStagingBaseAddress, ModbusRegisterMap.MqttCertChunkRegisters));

        // Cert feedback/status registers (0x25C0..0x25C6, 7 registers)
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttCertAckAddress, 7));
    }

    [Fact]
    public void IsWritableRange_CloudZoneWritablePartitions_MatchExpectedPermissions()
    {
        // Telemetry table (0x2000, 768 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttTelemetryTableBaseAddress, ModbusRegisterMap.MqttTableTotalLength));

        // Subscribe table (0x2300, 512 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttSubscribeTableBaseAddress, ModbusRegisterMap.MqttSubscribeTableTotalLength));

        // Broker config (0x2500, 96 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttBrokerConfigBaseAddress, ModbusRegisterMap.MqttBrokerConfigRegisters));

        // Will config (0x2560, 32 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters));

        // Cert staging buffer (0x2580, 64 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertStagingBaseAddress, ModbusRegisterMap.MqttCertChunkRegisters));

        // Cert commit magic register (0x25C2, 1 reg)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCommitAddress, 1));
    }

    [Fact]
    public void IsWritableRange_ReadOnlyCertStatusRegisters_AreNotWritable()
    {
        // Các thanh ghi phản hồi/trạng thái chứng chỉ chỉ cho phép ĐỌC, cấm GHI
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertAckAddress, 1)); // 0x25C0 ACK
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertStatusAddress, 1)); // 0x25C1 Status
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertActiveTypeMaskAddress, 1)); // 0x25C3 Active Mask
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcRootCaAddress, 1)); // 0x25C4 Root CA CRC
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcClientCertAddress, 1)); // 0x25C5 Client Cert CRC
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcClientKeyAddress, 1)); // 0x25C6 Client Key CRC
    }

    [Theory]
    [InlineData(0x1FFF, 1)]        // Ngay trước vùng 0x2000
    [InlineData(0x2000, 769)]       // Vượt quá độ dài vùng Telemetry (768)
    [InlineData(0x2300, 513)]       // Vượt quá độ dài vùng Subscribe (512)
    [InlineData(0x25C7, 1)]        // Ngay sau vùng Cert Feedback
    [InlineData(0x3000, 10)]       // Vùng nhớ không định nghĩa
    public void FaultInjection_UnmappedOrOverflowAddress_IsRejected(ushort address, ushort count)
    {
        Assert.False(SimulatorRegisterMemory.IsReadableRange(address, count));
        Assert.False(SimulatorRegisterMemory.IsWritableRange(address, count));

        Assert.Throws<InvalidOperationException>(() => _memory.ReadRegisters(address, count));
    }

    [Fact]
    public void WriteAndReadBack_AcrossBoundaryBlocks_ExecutesWithHighFidelity()
    {
        // 1. Ghi & đọc lại tại khối Telemetry cuối cùng (Block 7 tại 0x22A0)
        ushort block7PubAddr = ModbusRegisterMap.GetMqttBlockAddress(7);
        var pubData = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        pubData[0] = 0x0001; // Enabled
        pubData[1] = 50;     // En tag
        pubData[95] = 0xBEEF;
        _memory.WriteRegisters(block7PubAddr, pubData);

        var pubReadBack = _memory.ReadRegisters(block7PubAddr, ModbusRegisterMap.MqttRegistersPerBlock);
        Assert.Equal(pubData, pubReadBack);

        // 2. Ghi & đọc lại tại khối Subscribe cuối cùng (Block 7 tại 0x24C0)
        ushort block7SubAddr = ModbusRegisterMap.GetMqttSubscribeBlockAddress(7);
        var subData = new ushort[ModbusRegisterMap.MqttSubscribeRegistersPerBlock];
        subData[0] = 0x0001; // Enabled
        subData[63] = 0xCAFE;
        _memory.WriteRegisters(block7SubAddr, subData);

        var subReadBack = _memory.ReadRegisters(block7SubAddr, ModbusRegisterMap.MqttSubscribeRegistersPerBlock);
        Assert.Equal(subData, subReadBack);

        // 3. Ghi & đọc lại tại Broker Config (0x2500) và Will Config (0x2560)
        var brokerData = new ushort[ModbusRegisterMap.MqttBrokerConfigRegisters];
        brokerData[0] = 0x0001;
        brokerData[1] = 1883; // Port
        _memory.WriteRegisters(ModbusRegisterMap.MqttBrokerConfigBaseAddress, brokerData);
        Assert.Equal(brokerData, _memory.ReadRegisters(ModbusRegisterMap.MqttBrokerConfigBaseAddress, ModbusRegisterMap.MqttBrokerConfigRegisters));

        var willData = new ushort[ModbusRegisterMap.MqttWillConfigRegisters];
        willData[0] = 0x0001;
        willData[31] = 0x1234;
        _memory.WriteRegisters(ModbusRegisterMap.MqttWillConfigBaseAddress, willData);
        Assert.Equal(willData, _memory.ReadRegisters(ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters));
    }
}
