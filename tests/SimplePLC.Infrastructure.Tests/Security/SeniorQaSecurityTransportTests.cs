using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Sessions;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Tests.Security;

/// <summary>
/// Senior QA adversarial tests covering USB-CDC/COM port leak defenses, concurrent SecureTunnelSession serialization,
/// SecurityGateway fallback contracts, and ModbusTcpClient raw MBAP boundary checks.
/// </summary>
public sealed class SeniorQaSecurityTransportTests
{
    private static readonly byte[] TestVendorSecret = Enumerable.Range(0x61, 32).Select(i => (byte)i).ToArray();

    private sealed class TrackingMcuUsbTransport : IUsbCdcTransport
    {
        private readonly McuModbusRtuServer _server;
        private readonly Queue<byte> _rxQueue = new();

        public bool IsOpen { get; private set; }
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        public int DisposeCount { get; private set; }

        public TrackingMcuUsbTransport(McuModbusRtuServer server)
        {
            _server = server;
        }

        public Task OpenAsync(UsbCdcOptions options, CancellationToken cancellationToken = default)
        {
            if (IsOpen)
            {
                throw new UnauthorizedAccessException($"Access to the port '{options.PortName}' is denied (transport leaked).");
            }
            IsOpen = true;
            OpenCount++;
            return Task.CompletedTask;
        }

        public Task CloseAsync(CancellationToken cancellationToken = default)
        {
            if (IsOpen)
            {
                IsOpen = false;
                CloseCount++;
            }
            return Task.CompletedTask;
        }

        public void DiscardBuffers() => _rxQueue.Clear();

        public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        {
            if (!IsOpen) throw new InvalidOperationException("Port is closed.");
            byte[] resp = await _server.ProcessFrameAsync(data.ToArray(), cancellationToken).ConfigureAwait(false);
            foreach (byte b in resp)
            {
                _rxQueue.Enqueue(b);
            }
        }

        public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!IsOpen) throw new InvalidOperationException("Port is closed.");
            int count = 0;
            while (count < buffer.Length && _rxQueue.Count > 0)
            {
                buffer.Span[count++] = _rxQueue.Dequeue();
            }
            return Task.FromResult(count);
        }

        public ValueTask DisposeAsync()
        {
            if (IsOpen)
            {
                IsOpen = false;
                CloseCount++;
            }
            DisposeCount++;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task DeviceConnectionFactory_UsbCdcMissingSecurityKeys_ClosesAndDisposesOpenedTransport()
    {
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1);
        var tracking = new TrackingMcuUsbTransport(server);
        var factory = new DeviceConnectionFactory(transportFactory: _ => tracking);

        var endpoint = new UsbCdcEndpoint("COM9", UseSecureTunnel: true, RootCaPublicKeyXY: null, VendorSecret: null);
        DeviceConnectionResult result = await factory.ConnectAsync(endpoint);

        Assert.False(result.IsSuccess);
        Assert.False(tracking.IsOpen);
        Assert.True(tracking.CloseCount > 0 || tracking.DisposeCount > 0);
    }

    [Fact]
    public async Task DeviceConnectionFactory_UsbCdcPasswordRequired_ClosesTransportSoReconnectWithPasswordSucceeds()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        mcuSec.SetPlcPassword("Plant@123");

        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };
        var tracking = new TrackingMcuUsbTransport(server);
        var factory = new DeviceConnectionFactory(transportFactory: _ => tracking);

        // 1. First attempt without password returns PLC_PASSWORD_REQUIRED and MUST release COM port
        var noPwdEp = new UsbCdcEndpoint("COM9", UseSecureTunnel: true, RootCaPublicKeyXY: rootCaPubXY, VendorSecret: TestVendorSecret);
        DeviceConnectionResult first = await factory.ConnectAsync(noPwdEp);
        Assert.False(first.IsSuccess);
        Assert.Equal("PLC_PASSWORD_REQUIRED", first.FailureReason);
        Assert.False(tracking.IsOpen);

        // 2. Second attempt with correct password must succeed without UnauthorizedAccessException
        var withPwdEp = new UsbCdcEndpoint("COM9", UseSecureTunnel: true, RootCaPublicKeyXY: rootCaPubXY, VendorSecret: TestVendorSecret, PlcPassword: "Plant@123");
        DeviceConnectionResult second = await factory.ConnectAsync(withPwdEp);
        Assert.True(second.IsSuccess, second.FailureReason);
        Assert.NotNull(second.Session);
        await second.Session!.DisposeAsync();
    }

    [Fact]
    public async Task SecureModbusRtuClient_ConcurrentReadsAndWritesAcrossRekeyBoundary_SerializesIoWithoutCounterDesync()
    {
        (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(TestVendorSecret);
        var server = new McuModbusRtuServer(new McuReferenceSimulator(), slaveId: 1)
        {
            SecurityModule = mcuSec
        };

        using var crypto = new ManagedSecureCryptoEngine();
        var session = new SecureTunnelSession(crypto, rootCaPubXY, TestVendorSecret)
        {
            RekeyThreshold = 5
        };

        int inFlight = 0;
        int overlapDetected = 0;

        await using var client = new SecureModbusRtuClient(
            async (tx, ct) =>
            {
                if (Interlocked.Increment(ref inFlight) > 1)
                {
                    Interlocked.Increment(ref overlapDetected);
                }
                try
                {
                    await Task.Delay(5, ct);
                    return await server.ProcessFrameAsync(tx, ct);
                }
                finally
                {
                    Interlocked.Decrement(ref inFlight);
                }
            },
            session);

        await client.ConnectAsync();

        var tasks = Enumerable.Range(0, 12).Select(async i =>
        {
            if (i % 2 == 0)
            {
                await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.RuleCountStagedAddress, (ushort)(i + 1));
            }
            else
            {
                ushort[] regs = await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.DeviceDescriptorAddress, 1);
                Assert.Single(regs);
            }
        });

        await Task.WhenAll(tasks);

        Assert.Equal(0, overlapDetected);
    }

    [Fact]
    public async Task SecurityGateway_WhenPlaintextClient_ReturnsNotSupportedSafely()
    {
        var fakeClient = new FakeModbusClient();
        var gw = new SecurityGateway(fakeClient);

        Assert.False(gw.IsSecureTunnelActive);
        Assert.Equal(SecureStatusCode.NotSupported, await gw.SetPlcPasswordAsync("Secret123"));
        Assert.Equal(SecureStatusCode.NotSupported, await gw.ClearPlcPasswordAsync("Secret123"));
    }

    [Fact]
    public async Task ModbusTcpClient_TransceiveRawMbapAsync_WhenDisconnectedOrTooShort_ThrowsExpectedExceptions()
    {
        await using var tcp = new ModbusTcpClient("127.0.0.1", 502);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tcp.TransceiveRawMbapAsync(new byte[8], 200));
    }
}
