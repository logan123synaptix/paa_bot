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
        // Toàn bộ bảng Subscribe 1024 thanh ghi tại 0x2900
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttSubscribeTableBaseAddress, ModbusRegisterMap.MqttSubscribeTableTotalLength));

        // Từng khối lẻ trong 8 khối Subscribe (mỗi khối 128 thanh ghi)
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
        // Broker 96 thanh ghi tại 0x2D00
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttBrokerConfigBaseAddress, ModbusRegisterMap.MqttBrokerConfigRegisters));

        // Will 32 thanh ghi tại 0x2D60
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters));

        // Cert staging buffer 64 thanh ghi tại 0x2D80
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttCertStagingBaseAddress, ModbusRegisterMap.MqttCertChunkRegisters));

        // Cert feedback/status registers (0x2DC0..0x2DC6, 7 registers)
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttCertAckAddress, 7));

        // Global commit & status registers (0x2DE0..0x2DE5, 6 registers)
        Assert.True(SimulatorRegisterMemory.IsReadableRange(ModbusRegisterMap.MqttGlobalCommitBaseAddress, ModbusRegisterMap.MqttGlobalCommitRegisters));
    }

    [Fact]
    public void IsWritableRange_CloudZoneWritablePartitions_MatchExpectedPermissions()
    {
        // Telemetry table (0x2000, 2304 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttTelemetryTableBaseAddress, ModbusRegisterMap.MqttTableTotalLength));

        // Subscribe table (0x2900, 1024 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttSubscribeTableBaseAddress, ModbusRegisterMap.MqttSubscribeTableTotalLength));

        // Broker config (0x2D00, 96 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttBrokerConfigBaseAddress, ModbusRegisterMap.MqttBrokerConfigRegisters));

        // Will config (0x2D60, 32 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttWillConfigBaseAddress, ModbusRegisterMap.MqttWillConfigRegisters));

        // Cert staging buffer (0x2D80, 64 regs)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertStagingBaseAddress, ModbusRegisterMap.MqttCertChunkRegisters));

        // Cert commit magic register (0x2DC2, 1 reg)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCommitAddress, 1));

        // MQTT Global Commit magic register (0x2DE0, 1 reg)
        Assert.True(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttGlobalCommitCmdAddress, 1));
    }

    [Fact]
    public void IsWritableRange_ReadOnlyCertStatusRegisters_AreNotWritable()
    {
        // Các thanh ghi phản hồi/trạng thái chứng chỉ chỉ cho phép ĐỌC, cấm GHI
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertAckAddress, 1)); // 0x2DC0 ACK
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertStatusAddress, 1)); // 0x2DC1 Status
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertActiveTypeMaskAddress, 1)); // 0x2DC3 Active Mask
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcRootCaAddress, 1)); // 0x2DC4 Root CA CRC
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcClientCertAddress, 1)); // 0x2DC5 Client Cert CRC
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttCertCrcClientKeyAddress, 1)); // 0x2DC6 Client Key CRC

        // Các thanh ghi phản hồi Global Commit chỉ cho phép ĐỌC, cấm GHI
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttGlobalCommitStatusAddress, 1)); // 0x2DE1 Status
        Assert.False(SimulatorRegisterMemory.IsWritableRange(ModbusRegisterMap.MqttGlobalCommitErrorCodeAddress, 1)); // 0x2DE2 ErrorCode
    }

    [Theory]
    [InlineData(0x1FFF, 1)]        // Ngay trước vùng 0x2000
    [InlineData(0x2000, 5121)]     // Vượt quá độ dài vùng Unified Outbound (5120)
    [InlineData(0x3400, 1025)]     // Vượt quá độ dài vùng Subscribe (1024)
    [InlineData(0x38C7, 1)]        // Vùng Reserved Gap (0x38C7..0x38DF)
    [InlineData(0x38E7, 1)]        // Ngay sau vùng Global Commit (0x38E0..0x38E6)
    [InlineData(0x3F00, 10)]       // Vùng nhớ không định nghĩa sau TCP placeholder (0x3C00..0x3E7F)
    public void FaultInjection_UnmappedOrOverflowAddress_IsRejected(ushort address, ushort count)
    {
        Assert.False(SimulatorRegisterMemory.IsReadableRange(address, count));
        Assert.False(SimulatorRegisterMemory.IsWritableRange(address, count));
        Assert.Throws<InvalidOperationException>(() => _memory.ReadRegisters(address, count));
    }

    [Fact]
    public void WriteAndReadBack_AcrossBoundaryBlocks_ExecutesWithHighFidelity()
    {
        // 1. Ghi & đọc lại tại khối Telemetry cuối cùng (Block 7 tại 0x27E0)
        ushort block7PubAddr = ModbusRegisterMap.GetMqttBlockAddress(7);
        var pubData = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        pubData[0] = 0x0001; // Enabled
        pubData[1] = 50;     // En tag
        pubData[319] = 0xBEEF;
        _memory.WriteRegisters(block7PubAddr, pubData);

        var pubReadBack = _memory.ReadRegisters(block7PubAddr, ModbusRegisterMap.MqttRegistersPerBlock);
        Assert.Equal(pubData, pubReadBack);

        // 2. Ghi & đọc lại tại khối Subscribe cuối cùng (Block 7 tại 0x2C80)
        ushort block7SubAddr = ModbusRegisterMap.GetMqttSubscribeBlockAddress(7);
        var subData = new ushort[ModbusRegisterMap.MqttSubscribeRegistersPerBlock];
        subData[0] = 0x0001; // Enabled
        subData[127] = 0xCAFE;
        _memory.WriteRegisters(block7SubAddr, subData);

        var subReadBack = _memory.ReadRegisters(block7SubAddr, ModbusRegisterMap.MqttSubscribeRegistersPerBlock);
        Assert.Equal(subData, subReadBack);

        // 3. Ghi & đọc lại tại Broker Config (0x2D00) và Will Config (0x2D60)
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
