using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Bộ mã hóa/giải mã tệp dự án <c>.synx</c> bằng AES-256-GCM và PBKDF2-HMAC-SHA256
/// theo đặc tả <c>SPLC-SPEC-APP-SECURITY-001</c> Mục 4.3 (Header 64 bytes <c>"SPLCENC1"</c>).
/// </summary>
internal static class ProjectEncryptionCodec
{
    private const int HeaderSize = 64;
    private const ushort FormatVersion = 0x0001;
    private const ushort KdfPbkdf2Sha256 = 0x0001;
    private const int DefaultIterations = 100_000;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static ReadOnlySpan<byte> MagicBytes => "SPLCENC1"u8;

    /// <summary>
    /// Kiểm tra xem dữ liệu tệp dự án có bắt đầu bằng header mã hóa <c>"SPLCENC1"</c> hay không.
    /// </summary>
    public static bool IsEncrypted(ReadOnlySpan<byte> fileBytes)
    {
        return fileBytes.Length >= HeaderSize && fileBytes[..8].SequenceEqual(MagicBytes);
    }

    /// <summary>
    /// Mã hóa dữ liệu JSON dự án UTF-8 bằng AES-256-GCM với khóa dẫn xuất từ mật khẩu.
    /// </summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plaintextUtf8, string password, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (iterations < 10_000)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), "KDF iterations must be at least 10,000.");
        }

        byte[] output = new byte[HeaderSize + plaintextUtf8.Length];
        Span<byte> header = output.AsSpan(0, HeaderSize);

        MagicBytes.CopyTo(header[..8]);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..10], FormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..12], KdfPbkdf2Sha256);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..16], iterations);

        Span<byte> salt = header.Slice(16, SaltSize);
        RandomNumberGenerator.Fill(salt);

        Span<byte> nonce = header.Slice(32, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        Span<byte> tag = header.Slice(44, TagSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[60..64], plaintextUtf8.Length);

        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintextUtf8, output.AsSpan(HeaderSize), tag, header[..44]);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Giải mã tệp dự án <c>.synx</c> đã mã hóa; ném <see cref="CryptographicException"/> nếu sai mật khẩu hoặc dữ liệu bị sửa đổi.
    /// </summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> encryptedBytes, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (!IsEncrypted(encryptedBytes))
        {
            throw new InvalidDataException("Invalid encrypted project header (missing SPLCENC1 magic).");
        }

        ReadOnlySpan<byte> header = encryptedBytes[..HeaderSize];
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]);
        ushort kdf = BinaryPrimitives.ReadUInt16LittleEndian(header[10..12]);
        int iterations = BinaryPrimitives.ReadInt32LittleEndian(header[12..16]);
        if (version != FormatVersion || kdf != KdfPbkdf2Sha256 || iterations < 10_000 || iterations > 2_000_000)
        {
            throw new InvalidDataException("Unsupported encrypted project format or KDF parameters.");
        }

        ReadOnlySpan<byte> salt = header.Slice(16, SaltSize);
        ReadOnlySpan<byte> nonce = header.Slice(32, NonceSize);
        ReadOnlySpan<byte> tag = header.Slice(44, TagSize);
        int plainLen = BinaryPrimitives.ReadInt32LittleEndian(header[60..64]);

        if (plainLen < 0 || encryptedBytes.Length != HeaderSize + plainLen)
        {
            throw new InvalidDataException("Corrupted encrypted project length.");
        }

        byte[] plaintext = new byte[plainLen];
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, encryptedBytes[HeaderSize..], tag, plaintext, header[..44]);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
