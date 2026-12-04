using System.IO;
using System.Security.Cryptography;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.Tests;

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
}
