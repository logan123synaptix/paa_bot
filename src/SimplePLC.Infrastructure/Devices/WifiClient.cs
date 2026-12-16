using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SimplePLC.Application.Abstractions;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;

namespace SimplePLC.Infrastructure.Devices;

/// <summary>
/// Giao tiếp thực tế với phân hệ Wi-Fi ST67 trên MCU qua Modbus RTU FC03/FC06/FC16 tại vùng 0x1300..0x13FF.
/// Tuân thủ chuẩn SPLC-SPEC-WIFI-004-ICD.
/// </summary>
public sealed class WifiClient : IWifiClient
{
    private readonly IModbusClient _client;

    public WifiClient(IModbusClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<WifiConfigDto> ReadWifiConfigAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var region = (wireLayout ?? WireBlockLayout.Default).Wifi;
        var rawRegisters = await _client.ReadHoldingRegistersAsync(
            slaveId,
            region.BaseAddress,
            (ushort)region.Stride,
            cancellationToken
        ).ConfigureAwait(false);

        return WifiCodec.DecodeConfig(rawRegisters);
    }

    public async Task WriteWifiConfigAsync(byte slaveId, WifiConfigDto config, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var region = (wireLayout ?? WireBlockLayout.Default).Wifi;
        ushort[] buffer = new ushort[region.Stride];
        WifiCodec.EncodeConfig(config, buffer);

        await _client.WriteMultipleRegistersAsync(
            slaveId,
            region.BaseAddress,
            buffer,
            cancellationToken
        ).ConfigureAwait(false);
    }

    public async Task TriggerWifiCommandAsync(byte slaveId, ushort command, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        ushort controlAddr = (ushort)(layout.Wifi.BaseAddress + 0x0040);
        await _client.WriteSingleRegisterAsync(
            slaveId,
            controlAddr,
            command,
            cancellationToken
        ).ConfigureAwait(false);
    }

    public async Task<WifiScanControlDto> ReadWifiScanStatusAsync(byte slaveId = 1, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        ushort controlAddr = (ushort)(layout.Wifi.BaseAddress + 0x0040);
        var rawRegisters = await _client.ReadHoldingRegistersAsync(
            slaveId,
            controlAddr,
            ModbusRegisterMap.WifiControlRegisters,
            cancellationToken
        ).ConfigureAwait(false);

        return WifiCodec.DecodeControl(rawRegisters);
    }

    public async Task<IReadOnlyList<WifiApInfoDto>> ReadWifiScanResultsAsync(byte slaveId = 1, ushort count = 8, CancellationToken cancellationToken = default, WireBlockLayout? wireLayout = null)
    {
        var layout = wireLayout ?? WireBlockLayout.Default;
        ushort scanTableBaseAddr = (ushort)(layout.Wifi.BaseAddress + 0x0050);
        int actualCount = Math.Clamp((int)count, 0, ModbusRegisterMap.WifiMaxScanAps);
        if (actualCount == 0) return Array.Empty<WifiApInfoDto>();

        // Đường hầm bảo mật FC 0x64 giới hạn 216 bytes plaintext => tối đa 105 thanh ghi FC 0x03/request.
        // Mỗi AP chiếm 22 thanh ghi. Do đó 1 request đọc tối đa 4 AP (4 * 22 = 88 thanh ghi <= 105).
        const int maxApsPerChunk = 4;
        var allAps = new List<WifiApInfoDto>(actualCount);

        for (int offset = 0; offset < actualCount; offset += maxApsPerChunk)
        {
            int chunkSize = Math.Min(maxApsPerChunk, actualCount - offset);
            ushort chunkAddress = (ushort)(scanTableBaseAddr + (offset * ModbusRegisterMap.WifiRegistersPerAp));
            ushort regLength = (ushort)(chunkSize * ModbusRegisterMap.WifiRegistersPerAp);

            var rawRegisters = await _client.ReadHoldingRegistersAsync(
                slaveId,
                chunkAddress,
                regLength,
                cancellationToken
            ).ConfigureAwait(false);

            var decodedChunk = WifiCodec.DecodeScanResults(rawRegisters, chunkSize);
            allAps.AddRange(decodedChunk);
        }

        return allAps;
    }
}
