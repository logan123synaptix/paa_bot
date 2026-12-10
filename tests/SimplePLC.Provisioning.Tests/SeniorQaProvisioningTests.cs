using SimplePLC.Application.Abstractions;
using SimplePLC.Application.Models;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;
using SimplePLC.Provisioning.Core.Services;

namespace SimplePLC.Provisioning.Tests;

/// <summary>
/// Senior QA fault-injection and boundary tests for Factory Provisioning and Device Verification.
/// </summary>
public sealed class SeniorQaProvisioningTests
{
    private sealed class CorruptingProgrammer : IMcuProgrammer
    {
        private readonly byte[] _uid;
        public bool WriteProtected { get; private set; }
        public bool ProductStateLocked { get; private set; }

        public CorruptingProgrammer(byte[] uid)
        {
            _uid = uid;
        }

        public Task<byte[]> ReadUid96BitAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
            => Task.FromResult(_uid);

        public Task WriteBinaryAsync(uint address, byte[] data, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<byte[]> ReadBinaryAsync(uint address, int length, CancellationToken cancellationToken = default)
        {
            // Inject bit corruption on readback
            byte[] garbage = new byte[length];
            garbage[0] = 0xDE;
            garbage[1] = 0xAD;
            return Task.FromResult(garbage);
        }

        public Task EnableSectorWriteProtectionAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
        {
            WriteProtected = true;
            return Task.CompletedTask;
        }

        public Task LockProductStateAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
        {
            ProductStateLocked = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FailingConnectionFactory : IDeviceConnectionFactory
    {
        private readonly bool _throwException;

        public FailingConnectionFactory(bool throwException = false)
        {
            _throwException = throwException;
        }

        public Task<DeviceConnectionResult> ConnectAsync(DeviceEndpoint endpoint, byte slaveId = 1, CancellationToken cancellationToken = default)
        {
            if (_throwException)
            {
                throw new TimeoutException("Simulated wire timeout.");
            }
            return Task.FromResult(DeviceConnectionResult.Failed("Simulated handshake rejection."));
        }
    }

    [Fact]
    public async Task FactoryProvisioningService_PostWriteReadbackCorrupted_FailsBeforeWriteProtectAndChipLock()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_qa_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var signer = PemFileCaSigner.CreateNewAndSave(Path.Combine(tempDir, "ca.pem"));
            var prog = new CorruptingProgrammer(Convert.FromHexString("112233445566778899AABBCC"));
            var service = new FactoryProvisioningService(prog);

            await Assert.ThrowsAsync<InvalidDataException>(() => service.ProvisionAsync(
                McuProvisioningProfile.Stm32H523Ccu6,
                signer,
                hwRevision: 0x0200,
                certFlags: 0x0001,
                strictSecurityEnforced: true,
                lockChip: true));

            Assert.False(prog.WriteProtected);
            Assert.False(prog.ProductStateLocked);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task FactoryProvisioningService_FatFailure_RefusesChipLock()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_fat_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var signer = PemFileCaSigner.CreateNewAndSave(Path.Combine(tempDir, "ca.pem"));
            await using var prog = new SimulatedMcuProgrammer(Convert.FromHexString("112233445566778899AABBCC"));
            var service = new FactoryProvisioningService(prog, new FailingConnectionFactory());

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ProvisionAsync(
                McuProvisioningProfile.Stm32H523Ccu6,
                signer,
                hwRevision: 0x0200,
                certFlags: 0x0001,
                strictSecurityEnforced: true,
                fatEndpointFactory: _ => new SimulatorEndpoint(UseSecureTunnel: true),
                lockChip: true));

            Assert.False(prog.IsProductStateLocked);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(13)]
    public void SecurityPartitionBuilder_InvalidUidLength_ThrowsArgumentException(int uidLength)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_uid_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var signer = PemFileCaSigner.CreateNewAndSave(Path.Combine(tempDir, "ca.pem"));
            Assert.Throws<ArgumentException>(() => SecurityPartitionBuilder.BuildPartition(
                new ProvisioningOptions(new byte[uidLength], 0x0100, 0x0001, true),
                signer,
                out _));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeviceVerificationService_WhenConnectionFailsOrThrows_ReturnsErrorReportSafely(bool throwException)
    {
        var verifier = new DeviceVerificationService(new FailingConnectionFactory(throwException));
        DeviceVerificationReport report = await verifier.VerifyAsync(new SimulatorEndpoint(UseSecureTunnel: true));

        Assert.False(report.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(report.ErrorMessage));
    }
}
