using SimplePLC.Application.Abstractions;
using SimplePLC.Infrastructure.Abstractions;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Infrastructure.Security;

/// <summary>
/// Hiện thực <see cref="ISecurityGateway"/> ủy quyền các lệnh mật khẩu PLC cho <see cref="SecureModbusRtuClient"/>.
/// Trả về <see cref="SecureStatusCode.NotSupported"/> nếu phiên kết nối hiện tại không chạy qua Secure Tunnel.
/// </summary>
public sealed class SecurityGateway : ISecurityGateway
{
    private readonly SecureModbusRtuClient? _secureClient;

    /// <inheritdoc />
    public bool IsSecureTunnelActive => _secureClient is not null;

    /// <summary>
    /// Khởi tạo <see cref="SecurityGateway"/> từ <see cref="IModbusClient"/> của phiên hiện tại.
    /// </summary>
    /// <param name="modbusClient">Client Modbus đang hoạt động.</param>
    public SecurityGateway(IModbusClient modbusClient)
    {
        _secureClient = modbusClient as SecureModbusRtuClient;
    }

    /// <inheritdoc />
    public Task<SecureStatusCode> SetPlcPasswordAsync(string newPassword, CancellationToken cancellationToken = default)
    {
        if (_secureClient is null)
        {
            return Task.FromResult(SecureStatusCode.NotSupported);
        }

        return _secureClient.SetPlcPasswordAsync(newPassword, cancellationToken);
    }

    /// <inheritdoc />
    public Task<SecureStatusCode> ClearPlcPasswordAsync(string currentPassword, CancellationToken cancellationToken = default)
    {
        if (_secureClient is null)
        {
            return Task.FromResult(SecureStatusCode.NotSupported);
        }

        return _secureClient.ClearPlcPasswordAsync(currentPassword, cancellationToken);
    }
}
