using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.Services.Security;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests for <see cref="ProjectEncryptionCodec"/> verifying project encryption, decryption, and error handling.
/// </summary>
public sealed class ProjectEncryptionCodecTests
{
    [Fact]
    public void EncryptDecrypt_ValidPassword_RoundtripsExactUtf8Json()
    {
        byte[] jsonBytes = "{\"metadata\":{\"projectName\":\"DemoPLC\"}}"u8.ToArray();
        byte[] encrypted = ProjectEncryptionCodec.Encrypt(jsonBytes, "SynaptiX#2026");

        Assert.True(ProjectEncryptionCodec.IsEncrypted(encrypted));
        Assert.Equal(64 + jsonBytes.Length, encrypted.Length);

        byte[] decrypted = ProjectEncryptionCodec.Decrypt(encrypted, "SynaptiX#2026");
        Assert.Equal(jsonBytes, decrypted);
    }

    [Fact]
    public void Decrypt_WrongPassword_ThrowsCryptographicException()
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt("{\"secret\":1}"u8, "CorrectPass");
        Assert.ThrowsAny<CryptographicException>(() => ProjectEncryptionCodec.Decrypt(encrypted, "WrongPass"));
    }

    [Fact]
    public void Decrypt_TamperedCiphertext_ThrowsCryptographicException()
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt("{\"secret\":1}"u8, "CorrectPass");
        encrypted[^1] ^= 0x01;
        Assert.ThrowsAny<CryptographicException>(() => ProjectEncryptionCodec.Decrypt(encrypted, "CorrectPass"));
    }

    [Fact]
    public void ProjectFileService_SaveAndLoadEncryptedSynx_RoundtripsAndBlocksMissingPassword()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"test_{Guid.NewGuid():N}.synx");
        string recentTemp = Path.Combine(Path.GetTempPath(), $"recent_{Guid.NewGuid():N}.json");
        ProjectFileService.CustomRecentProjectsFilePath = recentTemp;

        try
        {
            var project = new ProjectModel();
            project.Metadata.ProjectName = "EncryptedPlant";

            ProjectFileService.SaveProject(tempFile, project, allowEmptyOverwrite: true, password: "PlantLock99");
            Assert.True(ProjectEncryptionCodec.IsEncrypted(File.ReadAllBytes(tempFile)));

            Assert.Throws<UnauthorizedAccessException>(() => ProjectFileService.LoadProject(tempFile));

            ProjectModel loaded = ProjectFileService.LoadProject(tempFile, "PlantLock99");
            Assert.Equal("EncryptedPlant", loaded.Metadata.ProjectName);
        }
        finally
        {
            ProjectFileService.CustomRecentProjectsFilePath = null;
            if (File.Exists(tempFile)) File.Delete(tempFile);
            if (File.Exists(tempFile + ".bak")) File.Delete(tempFile + ".bak");
            if (File.Exists(recentTemp)) File.Delete(recentTemp);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Encrypt_NullOrEmptyPassword_ThrowsArgumentException(string? password)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            ProjectEncryptionCodec.Encrypt("{\"test\":1}"u8, password!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Decrypt_NullOrEmptyPassword_ThrowsArgumentException(string? password)
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt("{\"test\":1}"u8, "ValidPass123");
        Assert.ThrowsAny<ArgumentException>(() =>
            ProjectEncryptionCodec.Decrypt(encrypted, password!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9999)]
    [InlineData(-1)]
    public void Encrypt_IterationsBelowMinimum_ThrowsArgumentOutOfRangeException(int iterations)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProjectEncryptionCodec.Encrypt("{\"test\":1}"u8, "ValidPass123", iterations));
    }

    [Fact]
    public void EncryptDecrypt_ZeroBytePlaintext_RoundtripsEmptyArray()
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt(ReadOnlySpan<byte>.Empty, "ValidPass123");
        Assert.True(ProjectEncryptionCodec.IsEncrypted(encrypted));
        Assert.Equal(64, encrypted.Length);

        byte[] decrypted = ProjectEncryptionCodec.Decrypt(encrypted, "ValidPass123");
        Assert.Empty(decrypted);
    }

    [Fact]
    public void Decrypt_BadMagicHeader_ThrowsInvalidDataException()
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt("{\"test\":1}"u8, "ValidPass123");
        encrypted[0] = (byte)'X';

        Assert.False(ProjectEncryptionCodec.IsEncrypted(encrypted));
        Assert.Throws<InvalidDataException>(() =>
            ProjectEncryptionCodec.Decrypt(encrypted, "ValidPass123"));
    }

    [Fact]
    public void Decrypt_TamperedPlainLength_ThrowsInvalidDataException()
    {
        byte[] encrypted = ProjectEncryptionCodec.Encrypt("{\"test\":1}"u8, "ValidPass123");
        // Corrupt plainLen field at header bytes [60..64]
        BinaryPrimitives.WriteInt32LittleEndian(encrypted.AsSpan(60, 4), 99999);

        Assert.Throws<InvalidDataException>(() =>
            ProjectEncryptionCodec.Decrypt(encrypted, "ValidPass123"));
    }

    [Fact]
    public void ProjectFileService_SaveUnencrypted_ProtectsMetadataSecretsOnDiskAndRoundtrips()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"test_secrets_{Guid.NewGuid():N}.synx");
        string recentTemp = Path.Combine(Path.GetTempPath(), $"recent_sec_{Guid.NewGuid():N}.json");
        ProjectFileService.CustomRecentProjectsFilePath = recentTemp;

        try
        {
            var project = new ProjectModel();
            project.Metadata.ProjectName = "SecretMetadataPlant";
            project.Metadata.MqttPassword = "MqttSecretPassword!1";
            project.Metadata.MqttTlsClientKeyPem = "-----BEGIN PRIVATE KEY-----\nSECRET_KEY_DATA\n-----END PRIVATE KEY-----";
            project.Metadata.MqttTlsClientKeyPassword = "KeyPass!2";
            project.Metadata.WifiPassword = "WifiSecret!3";

            ProjectFileService.SaveProject(tempFile, project, allowEmptyOverwrite: true);

            // In-memory metadata must remain plaintext (not mutated)
            Assert.Equal("MqttSecretPassword!1", project.Metadata.MqttPassword);
            Assert.Equal("WifiSecret!3", project.Metadata.WifiPassword);

            // On-disk JSON must NOT contain plaintext secrets
            string rawJson = File.ReadAllText(tempFile);
            Assert.DoesNotContain("MqttSecretPassword!1", rawJson);
            Assert.DoesNotContain("SECRET_KEY_DATA", rawJson);
            Assert.DoesNotContain("KeyPass!2", rawJson);
            Assert.DoesNotContain("WifiSecret!3", rawJson);
            Assert.Contains(CredentialProtectionService.V1Prefix, rawJson);
            Assert.False(File.Exists(tempFile + ".tmp"));

            // LoadProject must transparently unprotect secrets
            ProjectModel loaded = ProjectFileService.LoadProject(tempFile);
            Assert.Equal("MqttSecretPassword!1", loaded.Metadata.MqttPassword);
            Assert.Contains("SECRET_KEY_DATA", loaded.Metadata.MqttTlsClientKeyPem);
            Assert.Equal("KeyPass!2", loaded.Metadata.MqttTlsClientKeyPassword);
            Assert.Equal("WifiSecret!3", loaded.Metadata.WifiPassword);
        }
        finally
        {
            ProjectFileService.CustomRecentProjectsFilePath = null;
            if (File.Exists(tempFile)) File.Delete(tempFile);
            if (File.Exists(tempFile + ".bak")) File.Delete(tempFile + ".bak");
            if (File.Exists(recentTemp)) File.Delete(recentTemp);
        }
    }
}
