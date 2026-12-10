using System.Security.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Provisioning.Core.Crypto;

/// <summary>
/// Trừu tượng hóa bộ ký Offline Factory Root CA (ECDSA NIST P-256)
/// cho phép thay thế linh hoạt giữa tệp PEM PKCS#8 và phần cứng HSM / USB Token.
/// </summary>
public interface ICaSigner : IDisposable
{
    /// <summary>
    /// Khóa công khai của Factory Root CA ở định dạng <c>X (32B) || Y (32B)</c> Big-Endian.
    /// </summary>
    byte[] RootCaPublicKeyXY { get; }

    /// <summary>
    /// Ký băm SHA-256 trên 80 bytes thân chứng chỉ (<c>SPLC_DeviceCert_t[0..79]</c>).
    /// </summary>
    /// <param name="certBody80Bytes">80 bytes đầu của chứng chỉ thiết bị.</param>
    /// <returns>Chữ ký ECDSA P-256 định dạng IEEE P1363 (<c>r || s</c>, 64 bytes).</returns>
    byte[] SignDeviceCertificateBody(ReadOnlySpan<byte> certBody80Bytes);
}

/// <summary>
/// Bộ ký Factory Root CA lưu khóa bí mật theo chuẩn PEM PKCS#8 (hỗ trợ mã hóa passphrase).
/// </summary>
public sealed class PemFileCaSigner : ICaSigner
{
    private readonly ECDsa _ecdsa;

    /// <inheritdoc />
    public byte[] RootCaPublicKeyXY { get; }

    private PemFileCaSigner(ECDsa ecdsa)
    {
        _ecdsa = ecdsa;
        ECParameters p = ecdsa.ExportParameters(false);
        RootCaPublicKeyXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(p);
    }

    /// <summary>
    /// Sinh cặp khóa Factory Root CA NIST P-256 mới và lưu xuống tệp PEM PKCS#8.
    /// </summary>
    /// <param name="privatePemPath">Đường dẫn lưu tệp khóa bí mật Root CA.</param>
    /// <param name="passphrase">Mật khẩu bảo vệ tệp PKCS#8 (để trống nếu dùng cho môi trường Dev).</param>
    /// <returns>Instance <see cref="PemFileCaSigner"/> sẵn sàng ký.</returns>
    public static PemFileCaSigner CreateNewAndSave(string privatePemPath, string? passphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privatePemPath);
        string? dir = Path.GetDirectoryName(privatePemPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = string.IsNullOrEmpty(passphrase)
            ? ecdsa.ExportPkcs8PrivateKeyPem()
            : ecdsa.ExportEncryptedPkcs8PrivateKeyPem(
                passphrase,
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100_000));

        File.WriteAllText(privatePemPath, pem);
        return new PemFileCaSigner(ecdsa);
    }

    /// <summary>
    /// Nạp bộ ký Factory Root CA từ tệp PEM PKCS#8 hiện có.
    /// </summary>
    /// <param name="privatePemPath">Đường dẫn tệp PEM khóa bí mật Root CA.</param>
    /// <param name="passphrase">Mật khẩu giải mã nếu tệp được mã hóa.</param>
    /// <returns>Instance <see cref="PemFileCaSigner"/>.</returns>
    public static PemFileCaSigner LoadFromPemFile(string privatePemPath, string? passphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privatePemPath);
        string pem = File.ReadAllText(privatePemPath);
        var ecdsa = ECDsa.Create();
        if (string.IsNullOrEmpty(passphrase))
        {
            ecdsa.ImportFromPem(pem);
        }
        else
        {
            ecdsa.ImportFromEncryptedPem(pem, passphrase);
        }
        return new PemFileCaSigner(ecdsa);
    }

    /// <summary>
    /// Xuất khóa công khai Root CA ra tệp PEM chuẩn X.509 SubjectPublicKeyInfo.
    /// </summary>
    /// <param name="publicPemPath">Đường dẫn tệp PEM khóa công khai.</param>
    public void ExportPublicPem(string publicPemPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicPemPath);
        string? dir = Path.GetDirectoryName(publicPemPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(publicPemPath, _ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    /// <summary>
    /// Nạp khóa công khai Root CA 64 bytes (<c>X || Y</c>) từ tệp PEM hoặc chuỗi Hex 128 ký tự.
    /// </summary>
    /// <param name="pemPathOrHex">Đường dẫn tệp PEM công khai hoặc chuỗi Hex 64 bytes.</param>
    /// <returns>Mảng 64 bytes <c>X || Y</c> Big-Endian.</returns>
    public static byte[] LoadRootCaPublicKeyXY(string pemPathOrHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pemPathOrHex);
        if (File.Exists(pemPathOrHex))
        {
            using var pub = ECDsa.Create();
            pub.ImportFromPem(File.ReadAllText(pemPathOrHex));
            return ManagedSecureCryptoEngine.ExportPublicKeyXY(pub.ExportParameters(false));
        }

        byte[] raw = Convert.FromHexString(pemPathOrHex.Replace(" ", string.Empty, StringComparison.Ordinal));
        if (raw.Length != SecureWireConstants.PubKeyXYSize)
        {
            throw new ArgumentException($"Root CA Public Key must be {SecureWireConstants.PubKeyXYSize} bytes.", nameof(pemPathOrHex));
        }
        return raw;
    }

    /// <inheritdoc />
    public byte[] SignDeviceCertificateBody(ReadOnlySpan<byte> certBody80Bytes)
    {
        if (certBody80Bytes.Length != 80)
        {
            throw new ArgumentException("Device certificate body must be exactly 80 bytes.", nameof(certBody80Bytes));
        }

        return _ecdsa.SignData(certBody80Bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <inheritdoc />
    public void Dispose() => _ecdsa.Dispose();
}
