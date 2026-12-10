using System.Security.Cryptography;
using System.Text.Json;
using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Models;
using SimplePLC.Infrastructure.Sessions;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;

namespace SimplePLC.Provisioning.Core.Services;

/// <summary>
/// Điều phối quy trình nạp xưởng khép kín:
/// Đọc UID -> Sinh khối 256B -> Ghi Flash -> Đọc lại kiểm CRC-32 -> Write Protect -> FAT -> Khóa chip -> Audit Log.
/// </summary>
public sealed class FactoryProvisioningService
{
    private readonly IMcuProgrammer _programmer;
    private readonly IDeviceConnectionFactory _connectionFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Khởi tạo <see cref="FactoryProvisioningService"/>.
    /// </summary>
    /// <param name="programmer">Bộ nạp phần cứng (<see cref="IMcuProgrammer"/>).</param>
    /// <param name="connectionFactory">Nhà máy kết nối kiểm thử FAT (tùy chọn).</param>
    /// <param name="timeProvider">Nguồn thời gian đơn điệu/tiêm được cho kiểm thử.</param>
    public FactoryProvisioningService(
        IMcuProgrammer programmer,
        IDeviceConnectionFactory? connectionFactory = null,
        TimeProvider? timeProvider = null)
    {
        _programmer = programmer ?? throw new ArgumentNullException(nameof(programmer));
        _connectionFactory = connectionFactory ?? new DeviceConnectionFactory();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Thực thi trọn vẹn quy trình nạp xưởng cho một bo mạch đang kết nối.
    /// </summary>
    public async Task<ProvisioningAuditRecord> ProvisionAsync(
        McuProvisioningProfile profile,
        ICaSigner caSigner,
        ushort hwRevision,
        ushort certFlags,
        bool strictSecurityEnforced,
        DeviceEndpoint? fatEndpoint = null,
        bool lockChip = false,
        string? auditLogPath = null,
        CancellationToken cancellationToken = default,
        string? firmwareBinaryPath = null,
        uint firmwareBaseAddress = 0x08000000u,
        IProgress<int>? stepProgress = null,
        Func<McuProvisioningProfile, DeviceEndpoint>? fatEndpointFactory = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(caSigner);

        stepProgress?.Report(1);
        if (!string.IsNullOrWhiteSpace(firmwareBinaryPath))
        {
            byte[] fwBytes = await File.ReadAllBytesAsync(firmwareBinaryPath, cancellationToken).ConfigureAwait(false);
            await _programmer.WriteBinaryAsync(firmwareBaseAddress, fwBytes, cancellationToken).ConfigureAwait(false);
        }

        byte[] uid = await _programmer.ReadUid96BitAsync(profile, cancellationToken).ConfigureAwait(false);
        stepProgress?.Report(2);
        var options = new ProvisioningOptions(uid, hwRevision, certFlags, strictSecurityEnforced);
        byte[] partition = SecurityPartitionBuilder.BuildPartition(options, caSigner, out byte[] devPubXY);

        try
        {
            await _programmer.WriteBinaryAsync(profile.SecurityPartitionAddress, partition, cancellationToken).ConfigureAwait(false);

            // Bắt buộc đọc lại kiểm tra CRC-32 + Root CA trước khi Write Protect hoặc khóa chip
            byte[] readBack = await _programmer.ReadBinaryAsync(profile.SecurityPartitionAddress, SecurityPartitionBuilder.PartitionSize, cancellationToken).ConfigureAwait(false);
            PartitionVerificationResult verify = SecurityPartitionBuilder.VerifyPartition(readBack, caSigner.RootCaPublicKeyXY);
            if (!verify.IsValid)
            {
                throw new InvalidDataException($"Post-write readback verification failed: {verify.Error}");
            }

            await _programmer.EnableSectorWriteProtectionAsync(profile, cancellationToken).ConfigureAwait(false);

            stepProgress?.Report(3);

            bool fatPassed = false;
            DeviceEndpoint? resolvedFatEndpoint = fatEndpoint ?? fatEndpointFactory?.Invoke(profile);
            if (resolvedFatEndpoint is not null)
            {
                DeviceConnectionResult fatResult = await _connectionFactory.ConnectAsync(resolvedFatEndpoint, 1, cancellationToken).ConfigureAwait(false);
                if (!fatResult.IsSuccess || fatResult.Session is null)
                {
                    throw new InvalidOperationException("Factory Acceptance Test (FAT) handshake failed.");
                }
                await using (fatResult.Session)
                {
                    fatPassed = fatResult.Session.IsActive;
                }
            }

            bool chipLocked = false;
            if (lockChip)
            {
                if (resolvedFatEndpoint is not null && !fatPassed)
                {
                    throw new InvalidOperationException("Refusing to lock chip because FAT did not pass.");
                }
                await _programmer.LockProductStateAsync(profile, cancellationToken).ConfigureAwait(false);
                chipLocked = true;
            }

            var record = new ProvisioningAuditRecord(
                _timeProvider.GetUtcNow(),
                profile.Name,
                Convert.ToHexString(uid),
                Convert.ToHexString(devPubXY),
                hwRevision,
                certFlags,
                strictSecurityEnforced,
                fatPassed,
                chipLocked);

            if (!string.IsNullOrWhiteSpace(auditLogPath))
            {
                string? dir = Path.GetDirectoryName(auditLogPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                string line = JsonSerializer.Serialize(record) + Environment.NewLine;
                await File.AppendAllTextAsync(auditLogPath, line, cancellationToken).ConfigureAwait(false);
            }

            return record;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(partition);
        }
    }
}
