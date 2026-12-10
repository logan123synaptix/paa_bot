using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Protocol.Security;
using SimplePLC.Provisioning.Core.Models;

namespace SimplePLC.Provisioning.Core.Programmers;

/// <summary>
/// Bộ nạp giả lập STM32H523 trong bộ nhớ (In-Memory) phục vụ kiểm thử toàn trình
/// không cần mạch nạp ST-LINK vật lý. Tự động dựng máy chủ Modbus TCP bảo mật từ chính khối 256B vừa nạp.
/// </summary>
public sealed class SimulatedMcuProgrammer : IMcuProgrammer, IAsyncDisposable
{
    private readonly byte[] _uid96Bit;
    private readonly Dictionary<uint, byte[]> _flashBlocks = new();
    private TcpListener? _fatListener;
    private CancellationTokenSource? _fatCts;
    private Task? _fatServerTask;

    /// <summary>Cho biết sector bảo mật đã được bật Write Protection hay chưa.</summary>
    public bool IsWriteProtected { get; private set; }

    /// <summary>Cho biết chip giả lập đã chuyển sang <c>PRODUCT_STATE Closed</c> hay chưa.</summary>
    public bool IsProductStateLocked { get; private set; }

    /// <summary>
    /// Khởi tạo <see cref="SimulatedMcuProgrammer"/> với mã UID 96-bit tùy chọn.
    /// </summary>
    /// <param name="uid96Bit">Mã UID 12 bytes (nếu bỏ trống sẽ tự sinh mã cố định hợp lệ).</param>
    public SimulatedMcuProgrammer(byte[]? uid96Bit = null)
    {
        _uid96Bit = uid96Bit is { Length: 12 }
            ? (byte[])uid96Bit.Clone()
            : Convert.FromHexString("53544D333248353233444556");
    }

    /// <inheritdoc />
    public Task<byte[]> ReadUid96BitAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
        => Task.FromResult((byte[])_uid96Bit.Clone());

    /// <inheritdoc />
    public Task WriteBinaryAsync(uint address, byte[] data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        _flashBlocks[address] = (byte[])data.Clone();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<byte[]> ReadBinaryAsync(uint address, int length, CancellationToken cancellationToken = default)
    {
        if (!_flashBlocks.TryGetValue(address, out byte[]? block) || block.Length < length)
        {
            byte[] empty = new byte[length];
            Array.Fill(empty, (byte)0xFF);
            return Task.FromResult(empty);
        }

        return Task.FromResult(block[..length]);
    }

    /// <inheritdoc />
    public Task EnableSectorWriteProtectionAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
    {
        IsWriteProtected = true;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task LockProductStateAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
    {
        IsProductStateLocked = true;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Khởi động thiết bị STM32 ảo lắng nghe Modbus TCP loopback từ chính khối 256B vừa nạp,
    /// trả về <see cref="TcpEndpoint"/> để <c>FactoryProvisioningService</c> chạy kiểm tra FAT thật.
    /// </summary>
    /// <param name="profile">Hồ sơ MCU chứa địa chỉ khối bảo mật.</param>
    /// <param name="rootCaPublicKeyXY">Khóa công khai Root CA 64 bytes.</param>
    /// <param name="vendorSecret">Khóa bí mật Vendor 32 bytes.</param>
    /// <returns><see cref="TcpEndpoint"/> trỏ tới thiết bị ảo đang lắng nghe.</returns>
    public TcpEndpoint StartSimulatedFatEndpoint(
        McuProvisioningProfile profile,
        byte[] rootCaPublicKeyXY,
        byte[] vendorSecret)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!_flashBlocks.TryGetValue(profile.SecurityPartitionAddress, out byte[]? partition) || partition.Length != 256)
        {
            throw new InvalidOperationException("Security partition (256B) has not been flashed to simulated MCU yet.");
        }

        byte[] devPrivKey = partition[0x08..0x28];
        DeviceCertificate cert = SecureWireCodec.DecodeDeviceCertificate(partition.AsSpan(0x28, SecureWireConstants.DeviceCertSize));
        bool strict = partition[0x04] != 0x00;

        var mcuSec = new McuSecurityModule(cert, devPrivKey, vendorSecret)
        {
            StrictSecurityEnforced = strict
        };
        var rtuServer = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        _fatListener = new TcpListener(IPAddress.Loopback, 0);
        _fatListener.Start();
        int port = ((IPEndPoint)_fatListener.LocalEndpoint).Port;

        _fatCts = new CancellationTokenSource();
        _fatServerTask = RunLoopbackMbapServerAsync(_fatListener, rtuServer, _fatCts.Token);

        return new TcpEndpoint(
            "127.0.0.1",
            port,
            TimeoutMs: 3000,
            UseSecureTunnel: true,
            RootCaPublicKeyXY: rootCaPublicKeyXY,
            VendorSecret: vendorSecret);
    }

    private static async Task RunLoopbackMbapServerAsync(TcpListener listener, McuModbusRtuServer rtuServer, CancellationToken ct)
    {
        try
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();

            byte[] header = new byte[6];
            while (!ct.IsCancellationRequested)
            {
                if (await ReadExactOrZeroAsync(stream, header, ct).ConfigureAwait(false) == 0) break;
                ushort remaining = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2));
                byte[] mbapFrame = new byte[6 + remaining];
                header.CopyTo(mbapFrame, 0);
                if (await ReadExactOrZeroAsync(stream, mbapFrame.AsMemory(6, remaining), ct).ConfigureAwait(false) == 0) break;

                if (!SecureWireCodec.TryUnwrapModbusFc64TcpFrame(mbapFrame.AsMemory(), out ushort txId, out byte unitId, out byte subFc, out ReadOnlyMemory<byte> payload))
                {
                    break;
                }

                byte[] rtuReq = SecureWireCodec.WrapModbusFc64RtuFrame(unitId, subFc, payload.Span, enforceRtuAduLimit: false);
                byte[] rtuResp = await rtuServer.ProcessFrameAsync(rtuReq, ct).ConfigureAwait(false);
                if (rtuResp.Length == 0) continue;

                if (SecureWireCodec.TryUnwrapModbusFc64RtuFrame(rtuResp.AsMemory(), out byte respUnit, out byte respSubFc, out ReadOnlyMemory<byte> respPayload))
                {
                    byte[] mbapResp = SecureWireCodec.WrapModbusFc64TcpFrame(txId, respUnit, respSubFc, respPayload.Span);
                    await stream.WriteAsync(mbapResp, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ARCH_ALLOW_SWALLOW: Expected on simulated FAT teardown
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

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_fatCts is not null)
        {
            _fatCts.Cancel();
            if (_fatServerTask is not null)
            {
                try { await _fatServerTask.ConfigureAwait(false); } catch (OperationCanceledException) { /* ARCH_ALLOW_SWALLOW: Teardown */ }
            }
            _fatCts.Dispose();
            _fatCts = null;
        }
        _fatListener?.Stop();
    }
}
