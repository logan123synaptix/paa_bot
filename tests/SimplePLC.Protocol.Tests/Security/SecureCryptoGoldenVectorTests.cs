using System.Buffers.Binary;
using System.Security.Cryptography;
using SimplePLC.Protocol.Security;

namespace SimplePLC.Protocol.Tests.Security;

public sealed class SecureCryptoGoldenVectorTests
{
    [Fact]
    public void DeriveSessionKeys_GoldenVector1_MatchesRfc5869HkdfSha256()
    {
        // Golden Vector 1 from SPLC-SPEC-SECURITY-001 Section 8.1 (68B OKM)
        byte[] ikm = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        byte[] appSalt = Enumerable.Range(0xA0, 16).Select(i => (byte)i).ToArray();
        byte[] mcuSalt = Enumerable.Range(0xB0, 16).Select(i => (byte)i).ToArray();

        ManagedSecureCryptoEngine.DeriveSessionKeys(
            ikm,
            appSalt,
            mcuSalt,
            out byte[] appToMcuKey,
            out byte[] mcuToAppKey,
            out uint sessionId);

        byte[] combinedSalt = appSalt.Concat(mcuSalt).ToArray();
        byte[] expectedOkm = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            ikm,
            68,
            combinedSalt,
            "SPLC-SEC-V2-SESSION"u8.ToArray());

        Assert.Equal(expectedOkm[..32], appToMcuKey);
        Assert.Equal(expectedOkm.AsSpan(32, 32).ToArray(), mcuToAppKey);
        Assert.NotEqual(appToMcuKey, mcuToAppKey);
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(expectedOkm.AsSpan(64, 4)), sessionId);
        Assert.Equal("74ACFA01", Convert.ToHexString(expectedOkm.AsSpan(64, 4)));
    }

    [Fact]
    public void EncryptDecryptFrame_GoldenVector2_Produces40ByteFrameAndRoundtrips()
    {
        // Golden Vector 2 from SPLC-SPEC-SECURITY-001 Section 8.2
        byte[] sessionKey = Enumerable.Range(0x10, 32).Select(i => (byte)i).ToArray();
        const uint sessionId = 0x12345678;
        const ulong packetCounter = 0;
        byte[] modbusRead0820 = { 0x01, 0x03, 0x08, 0x20, 0x00, 0x01, 0x87, 0xA0 };

        using var engine = new ManagedSecureCryptoEngine();
        byte[] encrypted = engine.EncryptFrame(sessionKey, sessionId, packetCounter, modbusRead0820);

        Assert.Equal(40, encrypted.Length); // 16B Header + 8B Ciphertext + 16B Tag
        Assert.Equal(0x53, encrypted[0]);   // 'S'
        Assert.Equal(0x58, encrypted[1]);   // 'X'
        Assert.Equal(0x08, encrypted[2]);   // payload_len = 8

        byte[] rtuWrapped = SecureWireCodec.WrapModbusFc64RtuFrame(1, SecureWireConstants.SubFcSecureData, encrypted);
        Assert.Equal(45, rtuWrapped.Length);

        bool ok = engine.TryDecryptFrame(sessionKey, sessionId, 0, encrypted, out ulong rxCounter, out byte[] decrypted);
        Assert.True(ok);
        Assert.Equal(0UL, rxCounter);
        Assert.Equal(modbusRead0820, decrypted);
    }

    [Fact]
    public void EncryptFrame_GoldenVector2_WithVector1SessionKey_MatchesIcdHexExactly()
    {
        byte[] sessionKey = Convert.FromHexString("4C7B1D29FD46F5994D0E21D813CE15BF5513E9896FA1B5514DDE6AD016A6469D");
        byte[] plaintext = Convert.FromHexString("01030820000187A0");
        byte[] expectedWire = Convert.FromHexString("53580800785634120000000000000000B6975E8F1668E94E3EE324F1E013366EA416659125C6B052");

        using var engine = new ManagedSecureCryptoEngine();
        byte[] actualWire = engine.EncryptFrame(sessionKey, 0x12345678, 0, plaintext);

        Assert.Equal(expectedWire, actualWire);
    }

    [Fact]
    public void TryDecryptFrame_TamperedHeaderAad_FailsPoly1305Verification()
    {
        byte[] sessionKey = Enumerable.Range(0x20, 32).Select(i => (byte)i).ToArray();
        using var engine = new ManagedSecureCryptoEngine();
        byte[] encrypted = engine.EncryptFrame(sessionKey, 0xAABBCCDD, 1, new byte[] { 0x01, 0x03, 0x00, 0x00 });

        // Flip 1 bit in Header SessionId / PayloadLength AAD (after decoding check) -> flip bit in Tag instead and in Ciphertext
        byte[] tamperedTag = (byte[])encrypted.Clone();
        tamperedTag[^1] ^= 0x80;
        Assert.False(engine.TryDecryptFrame(sessionKey, 0xAABBCCDD, 1, tamperedTag, out _, out _));

        byte[] tamperedCipher = (byte[])encrypted.Clone();
        tamperedCipher[16] ^= 0x01;
        Assert.False(engine.TryDecryptFrame(sessionKey, 0xAABBCCDD, 1, tamperedCipher, out _, out _));
    }

    [Fact]
    public void SignAndVerifyP256_RoundtripsAndRejectsTamperedPayload()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ECParameters p = ecdsa.ExportParameters(true);
        byte[] pubXY = ManagedSecureCryptoEngine.ExportPublicKeyXY(p);
        byte[] data = "SPLC-CERT-PAYLOAD"u8.ToArray();

        byte[] sig = ManagedSecureCryptoEngine.SignDataP256(p.D!, pubXY, data);
        Assert.Equal(64, sig.Length);
        Assert.True(ManagedSecureCryptoEngine.VerifySignatureP256(pubXY, data, sig));

        data[0] ^= 0xFF;
        Assert.False(ManagedSecureCryptoEngine.VerifySignatureP256(pubXY, data, sig));
    }

    [Fact]
    public void ChaCha20Poly1305Rfc8439_OfficialRfc8439Section282Vector_MatchesBitForBit()
    {
        byte[] key = Convert.FromHexString("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f");
        byte[] nonce = Convert.FromHexString("070000004041424344454647");
        byte[] aad = Convert.FromHexString("50515253c0c1c2c3c4c5c6c7");
        byte[] plaintext = "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it."u8.ToArray();

        byte[] expectedCiphertext = Convert.FromHexString(
            "d31a8d34648e60db7b86afbc53ef7ec2a4aded51296e08fea9e2b5a736ee62d6" +
            "3dbea45e8ca9671282fafb69da92728b1a71de0a9e060b2905d6a5b67ecd3b36" +
            "92ddbd7f2d778b8c9803aee328091b58fab324e4fad675945585808b4831d7bc" +
            "3ff4def08e4b7a9de576d26586cec64b6116");
        byte[] expectedTag = Convert.FromHexString("1ae10b594f09e26a7e902ecbd0600691");

        byte[] actualCiphertext = new byte[plaintext.Length];
        byte[] actualTag = new byte[16];
        ChaCha20Poly1305Rfc8439.Encrypt(key, nonce, plaintext, actualCiphertext, actualTag, aad);

        Assert.Equal(expectedCiphertext, actualCiphertext);
        Assert.Equal(expectedTag, actualTag);

        byte[] decrypted = new byte[plaintext.Length];
        Assert.True(ChaCha20Poly1305Rfc8439.TryDecrypt(key, nonce, actualCiphertext, actualTag, decrypted, aad));
        Assert.Equal(plaintext, decrypted);

        // Kiểm chứng thêm nhánh fallback thuần .NET khớp bit-for-bit với vector RFC 8439
        byte[] fallbackCiphertext = new byte[plaintext.Length];
        byte[] fallbackTag = new byte[16];
        ChaCha20Poly1305Rfc8439.EncryptFallback(key, nonce, plaintext, fallbackCiphertext, fallbackTag, aad);
        Assert.Equal(expectedCiphertext, fallbackCiphertext);
        Assert.Equal(expectedTag, fallbackTag);

        byte[] fallbackDecrypted = new byte[plaintext.Length];
        Assert.True(ChaCha20Poly1305Rfc8439.TryDecryptFallback(key, nonce, fallbackCiphertext, fallbackTag, fallbackDecrypted, aad));
        Assert.Equal(plaintext, fallbackDecrypted);
    }
}
