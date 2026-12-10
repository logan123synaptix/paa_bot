using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace SimplePLC.Protocol.Security;

/// <summary>
/// Cài đặt thuần .NET 8 theo chuẩn RFC 8439 (<c>AEAD_ChaCha20_Poly1305</c>)
/// đảm bảo hoạt động đồng nhất trên mọi phiên bản Windows (bao gồm Windows 10) và Linux
/// mà không phụ thuộc CNG OS hay gói NuGet bên thứ ba.
/// </summary>
public static class ChaCha20Poly1305Rfc8439
{
    private static readonly BigInteger Poly1305Prime = (BigInteger.One << 130) - 5;

    /// <summary>
    /// Mã hóa và tạo thẻ xác thực Poly1305 theo chuẩn RFC 8439 Mục 2.8.
    /// Ưu tiên dùng API chuẩn hệ điều hành (<see cref="ChaCha20Poly1305"/>) khi hỗ trợ; tự động fallback sang thuần .NET trên Windows 10 cũ.
    /// </summary>
    public static void Encrypt(
        ReadOnlySpan<byte> key32,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> plaintext,
        Span<byte> ciphertext,
        Span<byte> tag16,
        ReadOnlySpan<byte> aad = default)
    {
        if (key32.Length != 32) throw new ArgumentException("Key must be 32 bytes.", nameof(key32));
        if (nonce12.Length != 12) throw new ArgumentException("Nonce must be 12 bytes.", nameof(nonce12));
        if (ciphertext.Length < plaintext.Length) throw new ArgumentException("Ciphertext buffer too small.", nameof(ciphertext));
        if (tag16.Length < 16) throw new ArgumentException("Tag buffer must be 16 bytes.", nameof(tag16));

        if (System.Security.Cryptography.ChaCha20Poly1305.IsSupported)
        {
            using var aead = new System.Security.Cryptography.ChaCha20Poly1305(key32);
            aead.Encrypt(nonce12, plaintext, ciphertext[..plaintext.Length], tag16[..16], aad);
            return;
        }

        EncryptFallback(key32, nonce12, plaintext, ciphertext, tag16, aad);
    }

    /// <summary>
    /// Nhánh mã hóa thuần .NET (dùng làm fallback khi hệ điều hành không hỗ trợ <see cref="ChaCha20Poly1305"/>).
    /// </summary>
    public static void EncryptFallback(
        ReadOnlySpan<byte> key32,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> plaintext,
        Span<byte> ciphertext,
        Span<byte> tag16,
        ReadOnlySpan<byte> aad = default)
    {
        Span<byte> otk = stackalloc byte[64];
        ChaCha20Block(key32, 0, nonce12, otk);

        ChaCha20Xor(key32, 1, nonce12, plaintext, ciphertext[..plaintext.Length]);
        ComputePoly1305AeadTag(otk[..32], aad, ciphertext[..plaintext.Length], tag16[..16]);

        CryptographicOperations.ZeroMemory(otk);
    }

    /// <summary>
    /// Xác thực thẻ Poly1305 (constant-time) và giải mã theo chuẩn RFC 8439 Mục 2.8.
    /// </summary>
    public static bool TryDecrypt(
        ReadOnlySpan<byte> key32,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag16,
        Span<byte> plaintext,
        ReadOnlySpan<byte> aad = default)
    {
        if (key32.Length != 32 || nonce12.Length != 12 || tag16.Length != 16 || plaintext.Length < ciphertext.Length)
        {
            return false;
        }

        if (System.Security.Cryptography.ChaCha20Poly1305.IsSupported)
        {
            try
            {
                using var aead = new System.Security.Cryptography.ChaCha20Poly1305(key32);
                aead.Decrypt(nonce12, ciphertext, tag16, plaintext[..ciphertext.Length], aad);
                return true;
            }
            catch (AuthenticationTagMismatchException)
            {
                return false;
            }
        }

        return TryDecryptFallback(key32, nonce12, ciphertext, tag16, plaintext, aad);
    }

    /// <summary>
    /// Nhánh giải mã thuần .NET (dùng làm fallback khi hệ điều hành không hỗ trợ <see cref="ChaCha20Poly1305"/>).
    /// </summary>
    public static bool TryDecryptFallback(
        ReadOnlySpan<byte> key32,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag16,
        Span<byte> plaintext,
        ReadOnlySpan<byte> aad = default)
    {
        if (key32.Length != 32 || nonce12.Length != 12 || tag16.Length != 16 || plaintext.Length < ciphertext.Length)
        {
            return false;
        }

        Span<byte> otk = stackalloc byte[64];
        Span<byte> expectedTag = stackalloc byte[16];
        try
        {
            ChaCha20Block(key32, 0, nonce12, otk);
            ComputePoly1305AeadTag(otk[..32], aad, ciphertext, expectedTag);

            if (!CryptographicOperations.FixedTimeEquals(tag16, expectedTag))
            {
                return false;
            }

            ChaCha20Xor(key32, 1, nonce12, ciphertext, plaintext[..ciphertext.Length]);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(otk);
            CryptographicOperations.ZeroMemory(expectedTag);
        }
    }

    private static void ChaCha20Xor(
        ReadOnlySpan<byte> key32,
        uint initialCounter,
        ReadOnlySpan<byte> nonce12,
        ReadOnlySpan<byte> input,
        Span<byte> output)
    {
        Span<byte> keystream = stackalloc byte[64];
        uint counter = initialCounter;
        int offset = 0;

        while (offset < input.Length)
        {
            ChaCha20Block(key32, counter++, nonce12, keystream);
            int chunk = Math.Min(64, input.Length - offset);
            for (int i = 0; i < chunk; i++)
            {
                output[offset + i] = (byte)(input[offset + i] ^ keystream[i]);
            }
            offset += chunk;
        }

        CryptographicOperations.ZeroMemory(keystream);
    }

    private static void ChaCha20Block(
        ReadOnlySpan<byte> key32,
        uint counter,
        ReadOnlySpan<byte> nonce12,
        Span<byte> output64)
    {
        Span<uint> state = stackalloc uint[16];
        state[0] = 0x61707865;
        state[1] = 0x3320646e;
        state[2] = 0x79622d32;
        state[3] = 0x6b206574;

        for (int i = 0; i < 8; i++)
        {
            state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key32.Slice(i * 4, 4));
        }

        state[12] = counter;
        state[13] = BinaryPrimitives.ReadUInt32LittleEndian(nonce12[0..4]);
        state[14] = BinaryPrimitives.ReadUInt32LittleEndian(nonce12[4..8]);
        state[15] = BinaryPrimitives.ReadUInt32LittleEndian(nonce12[8..12]);

        Span<uint> working = stackalloc uint[16];
        state.CopyTo(working);

        for (int i = 0; i < 10; i++)
        {
            QuarterRound(working, 0, 4, 8, 12);
            QuarterRound(working, 1, 5, 9, 13);
            QuarterRound(working, 2, 6, 10, 14);
            QuarterRound(working, 3, 7, 11, 15);
            QuarterRound(working, 0, 5, 10, 15);
            QuarterRound(working, 1, 6, 11, 12);
            QuarterRound(working, 2, 7, 8, 13);
            QuarterRound(working, 3, 4, 9, 14);
        }

        for (int i = 0; i < 16; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output64.Slice(i * 4, 4), working[i] + state[i]);
        }
    }

    private static void QuarterRound(Span<uint> s, int a, int b, int c, int d)
    {
        s[a] += s[b]; s[d] = BitOperations.RotateLeft(s[d] ^ s[a], 16);
        s[c] += s[d]; s[b] = BitOperations.RotateLeft(s[b] ^ s[c], 12);
        s[a] += s[b]; s[d] = BitOperations.RotateLeft(s[d] ^ s[a], 8);
        s[c] += s[d]; s[b] = BitOperations.RotateLeft(s[b] ^ s[c], 7);
    }

    private static void ComputePoly1305AeadTag(
        ReadOnlySpan<byte> otk32,
        ReadOnlySpan<byte> aad,
        ReadOnlySpan<byte> ciphertext,
        Span<byte> tag16)
    {
        Span<byte> rBytes = stackalloc byte[16];
        otk32[..16].CopyTo(rBytes);
        rBytes[3] &= 15;
        rBytes[7] &= 15;
        rBytes[11] &= 15;
        rBytes[15] &= 15;
        rBytes[4] &= 252;
        rBytes[8] &= 252;
        rBytes[12] &= 252;

        var r = new BigInteger(rBytes, isUnsigned: true, isBigEndian: false);
        var s = new BigInteger(otk32[16..32], isUnsigned: true, isBigEndian: false);
        BigInteger acc = BigInteger.Zero;

        ProcessPoly1305Padded(ref acc, r, aad);
        ProcessPoly1305Padded(ref acc, r, ciphertext);

        Span<byte> lengthsBlock = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(lengthsBlock[..8], (ulong)aad.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(lengthsBlock[8..16], (ulong)ciphertext.Length);
        ProcessPoly1305Block(ref acc, r, lengthsBlock);

        BigInteger result = acc + s;
        Span<byte> resultBytes = stackalloc byte[32];
        resultBytes.Clear();
        result.TryWriteBytes(resultBytes, out _, isUnsigned: true, isBigEndian: false);
        resultBytes[..16].CopyTo(tag16);
    }

    private static void ProcessPoly1305Padded(ref BigInteger acc, BigInteger r, ReadOnlySpan<byte> data)
    {
        int offset = 0;
        while (offset + 16 <= data.Length)
        {
            ProcessPoly1305Block(ref acc, r, data.Slice(offset, 16));
            offset += 16;
        }

        int remaining = data.Length - offset;
        if (remaining > 0)
        {
            Span<byte> padded = stackalloc byte[16];
            padded.Clear();
            data[offset..].CopyTo(padded);
            ProcessPoly1305Block(ref acc, r, padded);
        }
    }

    private static void ProcessPoly1305Block(ref BigInteger acc, BigInteger r, ReadOnlySpan<byte> block16)
    {
        Span<byte> withHighBit = stackalloc byte[17];
        block16.CopyTo(withHighBit[..16]);
        withHighBit[16] = 0x01;

        var n = new BigInteger(withHighBit, isUnsigned: true, isBigEndian: false);
        acc = ((acc + n) * r) % Poly1305Prime;
    }
}
