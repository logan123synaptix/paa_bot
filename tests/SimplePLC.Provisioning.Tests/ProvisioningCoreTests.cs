using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Application.Models;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;
using SimplePLC.Provisioning.Core.Services;

namespace SimplePLC.Provisioning.Tests;

public sealed class ProvisioningCoreTests
{
    [Fact]
    public void Crc32Ieee8023_Compute_MatchesIcdVector4Exactly()
    {
        byte[] input = new byte[252];
        input[0] = 0x43; // 'C'
        input[1] = 0x4C; // 'L'
        input[2] = 0x50; // 'P'
        input[3] = 0x53; // 'S' -> 0x53504C43 LE

        uint crc = Crc32Ieee8023.Compute(input);
        Assert.Equal(0xD5E47684u, crc);
    }

    [Fact]
    public void SecurityPartitionBuilder_BuildAndVerify_EnforcesLayoutAndRejectsTampering()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_ca_{Guid.NewGuid():N}");
        try
        {
            string pemPath = Path.Combine(tempDir, "ca.pem");
            using var signer = PemFileCaSigner.CreateNewAndSave(pemPath, "ProdPass#1");
            using var reloaded = PemFileCaSigner.LoadFromPemFile(pemPath, "ProdPass#1");

            byte[] uid = Convert.FromHexString("0102030405060708090A0B0C");
            byte[] partition = SecurityPartitionBuilder.BuildPartition(
                new ProvisioningOptions(uid, HwRevision: 0x0200, CertFlags: 0x0003, StrictSecurityEnforced: true),
                reloaded,
                out byte[] devPub);

            Assert.Equal(256, partition.Length);
            Assert.Equal(64, devPub.Length);
            Assert.Equal(new byte[] { 0x00, 0x00, 0x00 }, partition[0x05..0x08]);
            Assert.All(partition[0xB8..0xFC], b => Assert.Equal((byte)0xFF, b));

            PartitionVerificationResult valid = SecurityPartitionBuilder.VerifyPartition(partition, reloaded.RootCaPublicKeyXY);
            Assert.True(valid.IsValid, valid.Error);
            Assert.True(valid.StrictSecurityEnforced);
            Assert.Equal(uid, valid.Uid96Bit);
            Assert.Equal((ushort)0x0200, valid.HwRevision);
            Assert.Equal((ushort)0x0003, valid.CertFlags);

            // Corrupt 1 byte -> CRC failure
            byte[] badCrc = (byte[])partition.Clone();
            badCrc[0x10] ^= 0x01;
            Assert.False(SecurityPartitionBuilder.VerifyPartition(badCrc, reloaded.RootCaPublicKeyXY).IsValid);

            // Rogue CA pubkey -> Signature failure
            using var rogueCa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            byte[] roguePub = SimplePLC.Protocol.Security.ManagedSecureCryptoEngine.ExportPublicKeyXY(rogueCa.ExportParameters(false));
            Assert.False(SecurityPartitionBuilder.VerifyPartition(partition, roguePub).IsValid);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task FactoryProvisioningService_HappyPath_WritesVerifiesWriteProtectsAndAuditsWithoutPrivKey()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_prov_{Guid.NewGuid():N}");
        try
        {
            string pemPath = Path.Combine(tempDir, "ca.pem");
            string auditPath = Path.Combine(tempDir, "audit.jsonl");
            using var signer = PemFileCaSigner.CreateNewAndSave(pemPath);

            byte[] uid = Convert.FromHexString("A1B2C3D4E5F60718293A4B5C");
            var fakeProg = new FakeMcuProgrammer(uid);
            var service = new FactoryProvisioningService(fakeProg);

            ProvisioningAuditRecord record = await service.ProvisionAsync(
                McuProvisioningProfile.Stm32H523Ccu6,
                signer,
                hwRevision: 0x0200,
                certFlags: 0x0001,
                strictSecurityEnforced: true,
                fatEndpoint: new SimulatorEndpoint(UseSecureTunnel: true),
                lockChip: true,
                auditLogPath: auditPath);

            Assert.Equal("A1B2C3D4E5F60718293A4B5C", record.UidHex);
            Assert.True(record.FatPassed);
            Assert.True(record.ChipLocked);
            Assert.True(fakeProg.WriteProtected);
            Assert.True(fakeProg.ProductStateLocked);

            string auditContent = await File.ReadAllTextAsync(auditPath);
            Assert.Contains("A1B2C3D4E5F60718293A4B5C", auditContent);
            Assert.DoesNotContain(Convert.ToHexString(fakeProg.FlashMemory![0x08..0x28]), auditContent);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task FactoryProvisioningService_CorruptedReadback_AbortsBeforeWriteProtectOrLock()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_fault_{Guid.NewGuid():N}");
        try
        {
            string pemPath = Path.Combine(tempDir, "ca.pem");
            using var signer = PemFileCaSigner.CreateNewAndSave(pemPath);

            var fakeProg = new FakeMcuProgrammer(Convert.FromHexString("112233445566778899AABBCC"))
            {
                CorruptOnReadback = true
            };
            var service = new FactoryProvisioningService(fakeProg);

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                service.ProvisionAsync(
                    McuProvisioningProfile.Stm32H523Ccu6,
                    signer,
                    hwRevision: 0x0200,
                    certFlags: 0x0001,
                    strictSecurityEnforced: true,
                    lockChip: true));

            Assert.False(fakeProg.WriteProtected);
            Assert.False(fakeProg.ProductStateLocked);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SecurityPartitionBuilder_GenerateDevKeyBundle_CreatesPemAndHeaderFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_dev_{Guid.NewGuid():N}");
        try
        {
            string privPem = SecurityPartitionBuilder.GenerateDevKeyBundle(tempDir);
            Assert.True(File.Exists(privPem));
            Assert.True(File.Exists(Path.Combine(tempDir, "dev_root_ca_pub.pem")));
            Assert.True(File.Exists(Path.Combine(tempDir, "dev_keys.h")));
            Assert.True(File.Exists(Path.Combine(tempDir, "DevKeys.cs")));

            string cHeader = File.ReadAllText(Path.Combine(tempDir, "dev_keys.h"));
            Assert.Contains("SPLC_DEV_VENDOR_SECRET[32]", cHeader);
            Assert.Contains("SPLC_DEV_ROOT_CA_PUBKEY_XY[64]", cHeader);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SimulatedMcuProgrammer_FullProvisioningAndRealTcpFatHandshake_SucceedsEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"splc_sim_{Guid.NewGuid():N}");
        try
        {
            string privPem = SecurityPartitionBuilder.GenerateDevKeyBundle(tempDir, out byte[] vendorSecret);
            using var signer = PemFileCaSigner.LoadFromPemFile(privPem);
            await using var simProg = new SimulatedMcuProgrammer();
            var service = new FactoryProvisioningService(simProg);

            ProvisioningAuditRecord record = await service.ProvisionAsync(
                McuProvisioningProfile.Stm32H523Ccu6,
                signer,
                hwRevision: 0x0200,
                certFlags: 0x0101,
                strictSecurityEnforced: true,
                fatEndpoint: null,
                lockChip: true,
                auditLogPath: Path.Combine(tempDir, "audit.jsonl"),
                fatEndpointFactory: prof => simProg.StartSimulatedFatEndpoint(prof, signer.RootCaPublicKeyXY, vendorSecret));

            Assert.True(record.FatPassed);
            Assert.True(record.ChipLocked);
            Assert.True(simProg.IsWriteProtected);
            Assert.True(simProg.IsProductStateLocked);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeMcuProgrammer : IMcuProgrammer
    {
        private readonly byte[] _uid;
        public byte[]? FlashMemory { get; private set; }
        public bool WriteProtected { get; private set; }
        public bool ProductStateLocked { get; private set; }
        public bool CorruptOnReadback { get; set; }

        public FakeMcuProgrammer(byte[] uid) => _uid = uid;

        public Task<byte[]> ReadUid96BitAsync(McuProvisioningProfile profile, CancellationToken cancellationToken = default)
            => Task.FromResult((byte[])_uid.Clone());

        public Task WriteBinaryAsync(uint address, byte[] data, CancellationToken cancellationToken = default)
        {
            FlashMemory = (byte[])data.Clone();
            return Task.CompletedTask;
        }

        public Task<byte[]> ReadBinaryAsync(uint address, int length, CancellationToken cancellationToken = default)
        {
            byte[] copy = (byte[])FlashMemory!.Clone();
            if (CorruptOnReadback) copy[10] ^= 0xFF;
            return Task.FromResult(copy);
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
}
