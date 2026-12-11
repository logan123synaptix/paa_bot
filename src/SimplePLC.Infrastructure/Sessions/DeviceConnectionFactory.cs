using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Mapping;
using SimplePLC.Application.Models;
using SimplePLC.Domain.Enums;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Gateways;
using SimplePLC.Infrastructure.Security;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Infrastructure.Validators;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Sessions;

/// <summary>
/// Nhà máy khởi tạo phiên kết nối vi điều khiển duy nhất (R2).
/// Xử lý phân nhánh giữa phần cứng thật (UsbCdcEndpoint) và môi trường giả lập (SimulatorEndpoint).
/// Thực hiện quy trình: Mở Transport -> Tạo Client -> Đọc Descriptor -> Thẩm định tương thích -> Tạo Session.
/// </summary>
public sealed class DeviceConnectionFactory : IDeviceConnectionFactory
{
    private readonly IDeviceCompatibilityValidator _validator;
    private readonly Func<UsbCdcOptions, IUsbCdcTransport>? _transportFactory;
    private readonly object _simSecurityLock = new();
    private (McuSecurityModule Module, byte[] RootCaPubXY, byte[] VendorSecret)? _simSecurityState;

    private (McuSecurityModule Module, byte[] RootCaPubXY, byte[] VendorSecret) GetOrCreateSimulatorSecurityState()
    {
        lock (_simSecurityLock)
        {
            if (_simSecurityState is null)
            {
                byte[] simVendorSecret = Enumerable.Range(0x41, 32).Select(i => (byte)i).ToArray();
                (McuSecurityModule mcuSec, byte[] rootCaPubXY) = McuSecurityModule.CreateProvisionedForTesting(simVendorSecret);
                _simSecurityState = (mcuSec, rootCaPubXY, simVendorSecret);
            }
            return _simSecurityState.Value;
        }
    }

    public DeviceConnectionFactory(
        IDeviceCompatibilityValidator? validator = null,
        Func<UsbCdcOptions, IUsbCdcTransport>? transportFactory = null)
    {
        _validator = validator ?? new StandardDeviceCompatibilityValidator();
        _transportFactory = transportFactory;
    }

    private static (ISecureChannelProvider? Provider, string? ErrorMessage) CreateSecureChannelProviderOrError(
        byte[]? rootCaPublicKeyXY,
        byte[]? vendorSecret)
    {
        if (rootCaPublicKeyXY is null)
        {
            return (null, "Secure Tunnel requires RootCaPublicKeyXY.");
        }

        var cryptoProvider = NativeSecureChannelProvider.CreateBestAvailable();
        if (cryptoProvider is not NativeSecureChannelProvider && vendorSecret is null)
        {
            if (cryptoProvider is IDisposable disposable)
            {
                disposable.Dispose();
            }

            return (null, "Secure Tunnel requires VendorSecret when NativeSecurity library is unavailable.");
        }

        return (cryptoProvider, null);
    }

    public async Task<DeviceConnectionResult> ConnectAsync(
        DeviceEndpoint endpoint,
        byte slaveId = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeCts.CancelAfter(TimeSpan.FromSeconds(5));
        var ct = handshakeCts.Token;

        IUsbCdcTransport? transport = null;
        IModbusClient? client = null;

        try
        {
            if (endpoint is UsbCdcEndpoint usbCdc)
            {
                var options = new UsbCdcOptions(usbCdc.PortName);
                var realTransport = _transportFactory != null ? _transportFactory(options) : new UsbCdcTransport();
                await realTransport.OpenAsync(options, ct).ConfigureAwait(false);
                transport = realTransport;

                if (usbCdc.UseSecureTunnel)
                {
                    (ISecureChannelProvider? cryptoProvider, string? providerError) =
                        CreateSecureChannelProviderOrError(usbCdc.RootCaPublicKeyXY, usbCdc.VendorSecret);
                    if (cryptoProvider is null)
                    {
                        await CloseTransportOrClientAsync(transport, client).ConfigureAwait(false);
                        return DeviceConnectionResult.Failed(providerError!);
                    }

                    var secureSession = new SecureTunnelSession(cryptoProvider, usbCdc.RootCaPublicKeyXY, usbCdc.VendorSecret);
                    var secureClient = new SecureModbusRtuClient(
                        (tx, token) => TransceiveUsbCdcAsync(realTransport, tx, token),
                        secureSession,
                        slaveId,
                        ownedTransport: realTransport);
                    client = secureClient;

                    await secureClient.ConnectAsync(ct).ConfigureAwait(false);
                    if (secureSession.IsPasswordRequired)
                    {
                        if (string.IsNullOrEmpty(usbCdc.PlcPassword) ||
                            !await secureClient.UnlockPlcAsync(usbCdc.PlcPassword, ct).ConfigureAwait(false))
                        {
                            await CloseTransportOrClientAsync(transport, secureClient).ConfigureAwait(false);
                            client = null;
                            transport = null;
                            return DeviceConnectionResult.Failed("PLC_PASSWORD_REQUIRED");
                        }
                    }
                }
                else
                {
                    client = new ModbusRtuClient(transport);
                }
            }
            else if (endpoint is TcpEndpoint tcpEp)
            {
                var tcpClient = new ModbusTcpClient(tcpEp.Host, tcpEp.Port, tcpEp.TimeoutMs);
                await tcpClient.ConnectAsync(ct).ConfigureAwait(false);

                if (tcpEp.UseSecureTunnel)
                {
                    (ISecureChannelProvider? cryptoProvider, string? providerError) =
                        CreateSecureChannelProviderOrError(tcpEp.RootCaPublicKeyXY, tcpEp.VendorSecret);
                    if (cryptoProvider is null)
                    {
                        await tcpClient.DisposeAsync().ConfigureAwait(false);
                        return DeviceConnectionResult.Failed(providerError!);
                    }

                    var secureSession = new SecureTunnelSession(
                        cryptoProvider,
                        tcpEp.RootCaPublicKeyXY,
                        tcpEp.VendorSecret,
                        new TcpMbapSecureWireFramer());

                    var secureClient = new SecureModbusRtuClient(
                        (tx, token) => TransceiveModbusTcpAsync(tcpClient, tx, token),
                        secureSession,
                        slaveId,
                        ownedTransport: tcpClient);

                    try
                    {
                        await secureClient.ConnectAsync(ct).ConfigureAwait(false);
                        if (secureSession.IsPasswordRequired)
                        {
                            if (string.IsNullOrEmpty(tcpEp.PlcPassword) ||
                                !await secureClient.UnlockPlcAsync(tcpEp.PlcPassword, ct).ConfigureAwait(false))
                            {
                                await secureClient.DisposeAsync().ConfigureAwait(false);
                                return DeviceConnectionResult.Failed("PLC_PASSWORD_REQUIRED");
                            }
                        }
                    }
                    catch
                    {
                        await secureClient.DisposeAsync().ConfigureAwait(false);
                        throw;
                    }

                    client = secureClient;
                }
                else
                {
                    client = tcpClient;
                }
            }
            else if (endpoint is SimulatorEndpoint simEp)
            {
                var fakeTransport = new FakeUsbCdcTransport { IsOpen = true };
                transport = fakeTransport;
                var sim = new McuReferenceSimulator();
                if (simEp.InitialCapabilities.HasValue)
                {
                    sim.SetHardwareCapabilities(simEp.InitialCapabilities.Value);
                }
                if (simEp.DeviceClass.HasValue && simEp.DeviceVariant.HasValue)
                {
                    sim.SetDeviceIdentity((SPLC_DeviceClass)simEp.DeviceClass.Value, simEp.DeviceVariant.Value);
                }

                if (simEp.UseSecureTunnel)
                {
                    (McuSecurityModule mcuSec, byte[] rootCaPubXY, byte[] simVendorSecret) = GetOrCreateSimulatorSecurityState();
                    var rtuServer = new McuModbusRtuServer(sim, slaveId)
                    {
                        SecurityModule = mcuSec
                    };

                    var cryptoProvider = NativeSecureChannelProvider.CreateBestAvailable();
                    var secureSession = new SecureTunnelSession(cryptoProvider, rootCaPubXY, simVendorSecret);
                    var secureClient = new SecureModbusRtuClient(
                        (tx, token) => rtuServer.ProcessFrameAsync(tx, token),
                        secureSession,
                        slaveId);
                    client = secureClient;

                    await secureClient.ConnectAsync(ct).ConfigureAwait(false);
                    if (secureSession.IsPasswordRequired)
                    {
                        if (string.IsNullOrEmpty(simEp.PlcPassword) ||
                            !await secureClient.UnlockPlcAsync(simEp.PlcPassword, ct).ConfigureAwait(false))
                        {
                            await secureClient.DisposeAsync().ConfigureAwait(false);
                            client = null;
                            return DeviceConnectionResult.Failed("PLC_PASSWORD_REQUIRED");
                        }
                    }
                }
                else
                {
                    client = new FakeModbusClient(sim, isConnected: true);
                }
            }
            else
            {
                return DeviceConnectionResult.Failed($"Unsupported endpoint type: {endpoint.GetType().Name}");
            }

            // 1. Đọc DeviceDescriptor
            var descriptorReader = new DeviceDescriptorReader(client);
            var descriptor = await descriptorReader.ReadDescriptorAsync(slaveId, ct).ConfigureAwait(false);

            // 2. Thẩm định tính tương thích cơ bản của Descriptor
            var compatibility = _validator.Validate(descriptor);
            if (!compatibility.IsCompatible)
            {
                await CloseTransportOrClientAsync(transport, client).ConfigureAwait(false);
                return DeviceConnectionResult.Incompatible(compatibility);
            }

            // 3. Đọc DeviceResourceInfo tại 0x0020
            var resourceInfo = await descriptorReader.ReadResourceInfoAsync(slaveId, ct).ConfigureAwait(false);

            // 3.1 Đọc HardwareCapabilities tại 0x0A08 (nếu Wire Profile V2)
            var capabilities = SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.NONE;
            ushort? rs485PortCount = null;
            if (resourceInfo.WireProfile >= 2)
            {
                capabilities = await descriptorReader.ReadHardwareCapabilitiesAsync(slaveId, ct).ConfigureAwait(false);
                bool hasModbus = (capabilities & SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.MODBUS_MASTER) != 0;
                rs485PortCount = await descriptorReader.ReadPhysicalRs485PortCountAsync(slaveId, hasModbus, ct).ConfigureAwait(false);
            }

            // 4. Thẩm định Wire Profile V1 và dựng ProductDefinition tại runtime
            if (!DeviceProfileMapper.TryBuildProductDefinition(descriptor, resourceInfo, out var product, out var profileError, capabilities, rs485PortCount))
            {
                await CloseTransportOrClientAsync(transport, client).ConfigureAwait(false);
                return DeviceConnectionResult.Incompatible(
                    CompatibilityResult.Incompatible(CompatibilityStatus.UnsupportedDeviceVariant, profileError ?? "Invalid device profile."));
            }

            // 5. Khởi tạo Gateway hợp nhất (Rules) và các capabilities khác
            var ruleGateway = new RuleTableGateway(client);
            var tagReader = new RuntimeTagReader(client);
            var healthReader = new DeviceHealthReader(client);
            var commandClient = new SystemCommandClient(client);

            // 6. Đóng gói vào DeviceSession với ProductDefinition động
            var session = new DeviceSession(
                endpoint,
                descriptor,
                slaveId,
                transport,
                client,
                ruleGateway,
                tagReader,
                healthReader,
                commandClient,
                resourceInfo,
                product!);

            return DeviceConnectionResult.Success(session);
        }
        catch (OperationCanceledException)
        {
            await CloseTransportOrClientAsync(transport, client).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            return DeviceConnectionResult.Failed("Connection timed out waiting for device handshake response.");
        }
        catch (Exception ex)
        {
            await CloseTransportOrClientAsync(transport, client).ConfigureAwait(false);
            return DeviceConnectionResult.Failed(ex.Message);
        }
    }

    private static async Task CloseTransportOrClientAsync(IUsbCdcTransport? transport, IModbusClient? client)
    {
        if (client is not null)
        {
            try { await client.DisposeAsync().ConfigureAwait(false); } catch { /* ARCH_ALLOW_SWALLOW: Teardown cleanup */ }
        }
        if (transport is not null)
        {
            try { await transport.CloseAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* ARCH_ALLOW_SWALLOW: Teardown cleanup */ }
            try { await transport.DisposeAsync().ConfigureAwait(false); } catch { /* ARCH_ALLOW_SWALLOW: Teardown cleanup */ }
        }
    }

    private static async Task<byte[]> TransceiveUsbCdcAsync(
        IUsbCdcTransport transport,
        ReadOnlyMemory<byte> txFrame,
        CancellationToken ct)
    {
        transport.DiscardBuffers();
        await transport.WriteAsync(txFrame, ct).ConfigureAwait(false);

        byte[] rxBuffer = new byte[512];
        int totalRead = 0;
        bool isHandshakeReq = txFrame.Length >= 3 &&
                              txFrame.Span[1] == Protocol.Security.SecureWireConstants.ModbusFunctionSecure &&
                              txFrame.Span[2] == Protocol.Security.SecureWireConstants.SubFcHandshakeReq;
        int timeoutMs = isHandshakeReq ? 2500 : 1500;
        using var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readTimeoutCts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

        try
        {
            while (totalRead < rxBuffer.Length)
            {
                int n = await transport.ReadAsync(rxBuffer.AsMemory(totalRead), readTimeoutCts.Token).ConfigureAwait(false);
                if (n <= 0)
                {
                    break;
                }

                totalRead += n;
                if (IsCompleteUsbCdcSecureResponse(rxBuffer, totalRead))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // ARCH_ALLOW_SWALLOW: Inter-frame timeout after silent-drop or end of serial burst
        }

        return rxBuffer[..totalRead];
    }

    private static bool IsCompleteUsbCdcSecureResponse(byte[] rxBuffer, int totalRead)
    {
        if (totalRead < 5)
        {
            return false;
        }

        ReadOnlySpan<byte> current = rxBuffer.AsSpan(0, totalRead);
        return Protocol.Security.SecureWireCodec.TryUnwrapModbusFc64RtuFrame(current, out _, out _, out _) ||
               IsValidOuterFc64ExceptionRtuFrame(current);
    }

    private static bool IsValidOuterFc64ExceptionRtuFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != 5 || frame[1] != Protocol.Security.SecureWireConstants.ModbusFunctionSecureException)
        {
            return false;
        }

        ushort expectedCrc = Protocol.Cryptography.Crc16Modbus.Compute(frame[..3]);
        ushort actualCrc = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(frame[3..5]);
        return expectedCrc == actualCrc;
    }

    private static Task<byte[]> TransceiveModbusTcpAsync(
        ModbusTcpClient tcpClient,
        ReadOnlyMemory<byte> mbapFrame,
        CancellationToken ct)
    {
        bool isHandshakeReq = mbapFrame.Length >= 9 &&
                              mbapFrame.Span[7] == Protocol.Security.SecureWireConstants.ModbusFunctionSecure &&
                              mbapFrame.Span[8] == Protocol.Security.SecureWireConstants.SubFcHandshakeReq;
        int timeoutMs = isHandshakeReq ? 2500 : 1500;
        return tcpClient.TransceiveRawMbapAsync(mbapFrame, timeoutMs, ct);
    }
}
