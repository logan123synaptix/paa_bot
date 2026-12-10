using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SimplePLC.Protocol.Security;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;

namespace SimplePLC.Provisioning.Core.Services;

/// <summary>
/// Bộ đóng gói, kiểm tra toàn vẹn và xuất mã nguồn khóa Dev cho phân vùng Flash bảo mật 256 bytes
/// theo chuẩn <c>SPLC-SPEC-SECURITY-001 v2.0</c> (<c>SPLC_FlashSecurityPartition_t</c>).
/// </summary>
public static class SecurityPartitionBuilder
{
    /// <summary>Magic đánh dấu phân vùng đã nạp xưởng (<c>"SPLC"</c>).</summary>
    public const uint PartitionMagic = 0x53504C43u;

    /// <summary>Kích thước cố định của phân vùng Flash bảo mật (bytes).</summary>
    public const int PartitionSize = 256;

    /// <summary>
    /// Tạo phân vùng Flash bảo mật 256 bytes mới cho một mạch PLC.
    /// Tự động sinh cặp khóa ECDSA P-256 riêng cho thiết bị, ký chứng chỉ 144B bằng Root CA và tính CRC-32 IEEE 802.3.
    /// </summary>
    /// <param name="options">Thông số đầu vào (<c>UID 96-bit</c>, <c>HwRevision</c>, <c>CertFlags</c>, <c>Strict</c>).</param>
    /// <param name="caSigner">Bộ ký Offline Factory Root CA.</param>
    /// <param name="devicePublicKeyXY">Khóa công khai 64 bytes của thiết bị vừa sinh (phục vụ ghi Audit Log).</param>
    /// <returns>Mảng đúng 256 bytes sẵn sàng nạp vào địa chỉ <c>0x08032000</c>.</returns>
    public static byte[] BuildPartition(
        ProvisioningOptions options,
        ICaSigner caSigner,
        out byte[] devicePublicKeyXY)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(caSigner);

        if (options.Uid96Bit is null || options.Uid96Bit.Length != SecureWireConstants.UidSize)
        {
            throw new ArgumentException($"UID must be exactly {SecureWireConstants.UidSize} bytes (96-bit).", nameof(options));
        }

        using var devKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters devParams = devKey.ExportParameters(true);
        byte[] devPrivKey = devParams.D!;
        devicePublicKeyXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(devParams);

        try
        {
            if (devPrivKey.Length != SecureWireConstants.PrivateKeySize)
            {
                throw new CryptographicException("Generated P-256 private key has unexpected length.");
            }

            // 1. Xây dựng 80 bytes thân chứng chỉ & ký bằng Factory Root CA
            byte[] certBytes = new byte[SecureWireConstants.DeviceCertSize];
            options.Uid96Bit.CopyTo(certBytes, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(certBytes.AsSpan(12, 2), options.HwRevision);
            BinaryPrimitives.WriteUInt16LittleEndian(certBytes.AsSpan(14, 2), options.CertFlags);
            devicePublicKeyXY.CopyTo(certBytes, 16);

            byte[] caSig = caSigner.SignDeviceCertificateBody(certBytes.AsSpan(0, 80));
            if (caSig.Length != SecureWireConstants.SignatureRSSize)
            {
                throw new CryptographicException("Root CA signature must be 64 bytes.");
            }
            caSig.CopyTo(certBytes, 80);

            // 2. Đóng gói cấu trúc 256 bytes (0x05..0x07 = 0x00, 0xB8..0xFB = 0xFF, 0xFC..0xFF = CRC32 LE)
            byte[] partition = new byte[PartitionSize];
            partition.AsSpan(0xB8, 68).Fill(0xFF);

            BinaryPrimitives.WriteUInt32LittleEndian(partition.AsSpan(0x00, 4), PartitionMagic);
            partition[0x04] = options.StrictSecurityEnforced ? (byte)0x01 : (byte)0x00;
            // 0x05..0x07 giữ nguyên 0x00
            devPrivKey.CopyTo(partition, 0x08);
            certBytes.CopyTo(partition, 0x28);

            uint crc32 = Crc32Ieee8023.Compute(partition.AsSpan(0, 252));
            BinaryPrimitives.WriteUInt32LittleEndian(partition.AsSpan(0xFC, 4), crc32);

            return partition;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(devPrivKey);
        }
    }

    /// <summary>
    /// Kiểm tra toàn vẹn ngược một khối nhị phân 256 bytes (Magic, CRC-32 IEEE 802.3 và chữ ký Root CA).
    /// </summary>
    /// <param name="partition">Khối dữ liệu đúng 256 bytes.</param>
    /// <param name="rootCaPublicKeyXY">Khóa công khai 64 bytes của Factory Root CA.</param>
    /// <returns>Kết quả thẩm định <see cref="PartitionVerificationResult"/>.</returns>
    public static PartitionVerificationResult VerifyPartition(
        ReadOnlySpan<byte> partition,
        ReadOnlySpan<byte> rootCaPublicKeyXY)
    {
        if (partition.Length != PartitionSize)
        {
            return new PartitionVerificationResult(false, $"Invalid partition length: {partition.Length} (expected 256).", false, Array.Empty<byte>(), 0, 0);
        }

        if (rootCaPublicKeyXY.Length != SecureWireConstants.PubKeyXYSize)
        {
            return new PartitionVerificationResult(false, "Invalid Root CA Public Key length (expected 64 bytes).", false, Array.Empty<byte>(), 0, 0);
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(partition.Slice(0x00, 4));
        if (magic != PartitionMagic)
        {
            return new PartitionVerificationResult(false, $"Invalid magic: 0x{magic:X8} (expected 0x{PartitionMagic:X8}).", false, Array.Empty<byte>(), 0, 0);
        }

        uint expectedCrc = Crc32Ieee8023.Compute(partition.Slice(0, 252));
        uint actualCrc = BinaryPrimitives.ReadUInt32LittleEndian(partition.Slice(0xFC, 4));
        if (expectedCrc != actualCrc)
        {
            return new PartitionVerificationResult(false, $"CRC-32 mismatch: expected 0x{expectedCrc:X8}, got 0x{actualCrc:X8}.", false, Array.Empty<byte>(), 0, 0);
        }

        DeviceCertificate cert = SecureWireCodec.DecodeDeviceCertificate(partition.Slice(0x28, SecureWireConstants.DeviceCertSize));
        if (!ManagedSecureCryptoEngine.VerifyDeviceCertificate(rootCaPublicKeyXY, cert))
        {
            return new PartitionVerificationResult(false, "Factory Root CA signature verification failed.", false, cert.Uid96Bit, cert.HwRevision, cert.CertFlags);
        }

        bool strict = partition[0x04] != 0x00;
        return new PartitionVerificationResult(true, null, strict, cert.Uid96Bit, cert.HwRevision, cert.CertFlags);
    }

    /// <summary>
    /// Sinh bộ khóa Dev dùng chung cho bàn thí nghiệm (Dev Root CA PEM + Dev <c>SYNAPTIX_VENDOR_SECRET</c> 32B),
    /// đồng thời xuất sẵn tệp header C (<c>dev_keys.h</c>) và C# (<c>DevKeys.cs</c>).
    /// </summary>
    /// <param name="outputDirectory">Thư mục xuất bộ khóa Dev.</param>
    /// <returns>Đường dẫn tệp PEM khóa bí mật Dev Root CA vừa tạo.</returns>
    public static string GenerateDevKeyBundle(string outputDirectory)
        => GenerateDevKeyBundle(outputDirectory, out _);

    /// <summary>
    /// Sinh bộ khóa Dev dùng chung cho bàn thí nghiệm và trả về <c>VendorSecret</c> 32 bytes vừa tạo.
    /// </summary>
    /// <param name="outputDirectory">Thư mục xuất bộ khóa Dev.</param>
    /// <param name="vendorSecret">Mảng 32 bytes <c>SYNAPTIX_VENDOR_SECRET</c> vừa sinh.</param>
    /// <returns>Đường dẫn tệp PEM khóa bí mật Dev Root CA vừa tạo.</returns>
    public static string GenerateDevKeyBundle(string outputDirectory, out byte[] vendorSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        string privPemPath = Path.Combine(outputDirectory, "dev_root_ca_priv.pem");
        string pubPemPath = Path.Combine(outputDirectory, "dev_root_ca_pub.pem");
        using var signer = PemFileCaSigner.CreateNewAndSave(privPemPath, passphrase: null);
        signer.ExportPublicPem(pubPemPath);

        vendorSecret = RandomNumberGenerator.GetBytes(32);
        byte[] caPub = signer.RootCaPublicKeyXY;

        File.WriteAllText(Path.Combine(outputDirectory, "dev_keys.h"), BuildCHeader(caPub, vendorSecret));
        File.WriteAllText(Path.Combine(outputDirectory, "DevKeys.cs"), BuildCSharpClass(caPub, vendorSecret));

        return privPemPath;
    }

    private static string BuildCHeader(byte[] caPub, byte[] vendorSecret)
    {
        var sb = new StringBuilder();
        sb.AppendLine("/* AUTO-GENERATED DEV KEYS FOR BENCH TESTING ONLY — DO NOT USE IN PRODUCTION */");
        sb.AppendLine("#ifndef SPLC_DEV_KEYS_H");
        sb.AppendLine("#define SPLC_DEV_KEYS_H");
        sb.AppendLine("#include <stdint.h>");
        sb.AppendLine();
        sb.AppendLine("static const uint8_t SPLC_DEV_VENDOR_SECRET[32] = {");
        sb.Append("    ").AppendLine(FormatHexArray(vendorSecret));
        sb.AppendLine("};");
        sb.AppendLine();
        sb.AppendLine("static const uint8_t SPLC_DEV_ROOT_CA_PUBKEY_XY[64] = {");
        sb.Append("    ").AppendLine(FormatHexArray(caPub));
        sb.AppendLine("};");
        sb.AppendLine("#endif /* SPLC_DEV_KEYS_H */");
        return sb.ToString();
    }

    private static string BuildCSharpClass(byte[] caPub, byte[] vendorSecret)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// AUTO-GENERATED DEV KEYS FOR BENCH TESTING ONLY — DO NOT USE IN PRODUCTION");
        sb.AppendLine("namespace SimplePLC.Provisioning.Dev;");
        sb.AppendLine();
        sb.AppendLine("public static class DevKeys");
        sb.AppendLine("{");
        sb.Append("    public static readonly byte[] VendorSecret = { ").Append(FormatHexArray(vendorSecret)).AppendLine(" };");
        sb.Append("    public static readonly byte[] RootCaPublicKeyXY = { ").Append(FormatHexArray(caPub)).AppendLine(" };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string FormatHexArray(byte[] data)
        => string.Join(", ", data.Select(b => $"0x{b:X2}"));
}
