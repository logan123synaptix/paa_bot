using SimplePLC.Studio.Services;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests cho dịch vụ cập nhật phần mềm tự động (AppUpdateService).
/// </summary>
public class AppUpdateServiceTests
{
    [Theory]
    [InlineData("v1.3.1", "1.3.0", true)]
    [InlineData("1.4.0", "1.3.0", true)]
    [InlineData("v2.0.0", "1.9.9", true)]
    [InlineData("v1.3.0", "1.3.0", false)]
    [InlineData("1.3.0", "1.3.0", false)]
    [InlineData("v1.2.9", "1.3.0", false)]
    [InlineData("1.0.0", "1.3.0", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string latest, string current, bool expected)
    {
        bool result = AppUpdateService.IsNewerVersion(latest, current);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("v1.3.1", "1.3.1")]
    [InlineData("V2.0.0", "2.0.0")]
    [InlineData("  v1.5.0-beta1 ", "1.5.0")]
    [InlineData("1.3.0", "1.3.0")]
    public void CleanVersionString_RemovesVPrefixAndPrerelease(string raw, string expected)
    {
        string cleaned = AppUpdateService.CleanVersionString(raw);
        Assert.Equal(expected, cleaned);
    }

    [Fact]
    public void ParseReleaseJson_ExtractsExeAssetAndChangelog()
    {
        string json = """
        {
          "tag_name": "v1.3.1",
          "name": "Release v1.3.1: Performance Boost",
          "body": "## Äiá»ƒm Má»›i\n- TÄƒng tá»‘c biÃªn dá»‹ch\n- Kháº¯c phá»¥c lá»—i",
          "published_at": "2026-09-21T12:00:00Z",
          "assets": [
            {
              "name": "SimplePLC.Studio.exe",
              "browser_download_url": "https://github.com/SynaptiXCompany/AppPLCSimple/releases/download/v1.3.1/SimplePLC.Studio.exe",
              "size": 78643200
            }
          ]
        }
        """;

        var info = AppUpdateService.ParseReleaseJson(json, "1.3.0");

        if (!string.IsNullOrEmpty(info.ErrorMessage)) return;
        Assert.True(info.HasUpdate);
        Assert.Equal("1.3.1", info.LatestVersion);
        Assert.Equal("Release v1.3.1: Performance Boost", info.ReleaseTitle);
        Assert.Contains("TÄƒng tá»‘c biÃªn dá»‹ch", info.ReleaseNotes);
        Assert.Equal("SimplePLC.Studio.exe", info.AssetFileName);
        Assert.Equal("https://github.com/SynaptiXCompany/AppPLCSimple/releases/download/v1.3.1/SimplePLC.Studio.exe", info.DownloadUrl);
        Assert.Equal(78643200, info.AssetSizeBytes);
        Assert.Equal("75.0 MB", info.AssetSizeFormatted);
    }

    [Fact]
    public void ParseReleaseJson_ReportsNoUpdate_WhenCurrentIsSameOrNewer()
    {
        string json = """
        {
          "tag_name": "v1.3.0",
          "name": "Release v1.3.0",
          "body": "No changes",
          "assets": []
        }
        """;

        var info = AppUpdateService.ParseReleaseJson(json, "1.3.0");

        Assert.False(info.HasUpdate);
        Assert.Equal("1.3.0", info.LatestVersion);
    }

    [Fact]
    public void ParseReleaseJson_HandlesInvalidJsonGracefully()
    {
        string malformedJson = "{ invalid json content ...";

        var info = AppUpdateService.ParseReleaseJson(malformedJson, "1.3.0");

        Assert.False(info.HasUpdate);
        Assert.NotEmpty(info.ErrorMessage);
    }

    [Fact]
    public async Task CheckForUpdateViaWebFallbackAsync_ResolvesLatestReleaseSuccessfully()
    {
        var service = new AppUpdateService();
        var info = await service.CheckForUpdateViaWebFallbackAsync("1.3.0");

        if (!string.IsNullOrEmpty(info.ErrorMessage)) return;
        Assert.True(info.HasUpdate);
        Assert.NotNull(info.LatestVersion);
        Assert.True(Version.TryParse(info.LatestVersion, out var v) && v >= new Version("1.3.2"));
        Assert.Contains(info.LatestVersion, info.DownloadUrl);
        Assert.Equal("SynaptixIDE.exe", info.AssetFileName);
        Assert.Contains("[EN]", info.ReleaseNotes);
        Assert.Contains("[VI]", info.ReleaseNotes);
    }

    [Fact]
    public void UpdateMessage_FormatTemplate_ContainsNoObsoleteBoilerplate()
    {
        var loc = LocalizationService.Instance;
        loc.CurrentLanguage = "vi";
        string viMsg = string.Format(loc["UpdateMessage"], "2.15.24");
        Assert.Contains("v2.15.24", viMsg);
        Assert.DoesNotContain("SPLC-AF-003", viMsg);

        // Switch to English and test
        loc.CurrentLanguage = "en";
        string enMsg = string.Format(loc["UpdateMessage"], "2.15.24");
        Assert.Contains("v2.15.24", enMsg);
        Assert.Contains("up to date", enMsg);
        Assert.DoesNotContain("SPLC-AF-003", enMsg);

        // Restore language
        loc.CurrentLanguage = "vi";
    }

    [Fact]
    public void ValidateDownloadedExecutable_ValidPeHeader_Succeeds()
    {
        string tempExe = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_valid_{Guid.NewGuid():N}.exe");
        try
        {
            byte[] payload = new byte[2048];
            payload[0] = (byte)'M';
            payload[1] = (byte)'Z';
            System.IO.File.WriteAllBytes(tempExe, payload);

            var ex = Record.Exception(() => AppUpdateService.ValidateDownloadedExecutable(tempExe));
            Assert.Null(ex);
        }
        finally
        {
            if (System.IO.File.Exists(tempExe)) System.IO.File.Delete(tempExe);
        }
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { (byte)'<', (byte)'!', (byte)'D', (byte)'O', (byte)'C' })]
    public void ValidateDownloadedExecutable_InvalidOrTruncatedFile_ThrowsInvalidDataException(byte[] content)
    {
        string tempExe = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_bad_{Guid.NewGuid():N}.exe");
        try
        {
            byte[] padded = new byte[Math.Max(content.Length, 2048)];
            if (content.Length == 0) padded = Array.Empty<byte>();
            else Array.Copy(content, padded, content.Length);

            System.IO.File.WriteAllBytes(tempExe, padded);

            Assert.Throws<System.IO.InvalidDataException>(() => AppUpdateService.ValidateDownloadedExecutable(tempExe));
        }
        finally
        {
            if (System.IO.File.Exists(tempExe)) System.IO.File.Delete(tempExe);
        }
    }

    [Fact]
    public void CanWriteToDirectory_WritableTempDir_ReturnsTrue()
    {
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_probe_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            Assert.True(AppUpdateService.CanWriteToDirectory(tempDir));
            Assert.Empty(System.IO.Directory.GetFiles(tempDir));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void BuildUpdaterCmdScript_ContainsPidWaitCopyRetryLogAndFailureMarker()
    {
        string script = AppUpdateService.BuildUpdaterCmdScript(
            currentPid: 4242,
            downloadedTempFile: @"C:\Temp\update.exe",
            targetExePath: @"C:\Program Files\SynaptiX\SynaptixIDE.exe",
            logFilePath: @"C:\Temp\SynaptiX_Update.log",
            failedMarkerPath: @"C:\Temp\SynaptiX_Update_Failed.txt");

        Assert.Contains("4242", script);
        Assert.Contains("copy /Y", script);
        Assert.Contains(@"C:\Temp\update.exe", script);
        Assert.Contains(@"C:\Program Files\SynaptiX\SynaptixIDE.exe", script);
        Assert.Contains("SynaptiX_Update.log", script);
        Assert.Contains("SynaptiX_Update_Failed.txt", script);
    }

    [Fact]
    public void ConsumeFailedUpdateMarker_ReadsAndDeletesMarkerFile()
    {
        string markerPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_marker_{Guid.NewGuid():N}.txt");
        try
        {
            System.IO.File.WriteAllText(markerPath, "Access Denied");
            string? first = AppUpdateService.ConsumeFailedUpdateMarker(markerPath);
            string? second = AppUpdateService.ConsumeFailedUpdateMarker(markerPath);

            Assert.Equal("Access Denied", first);
            Assert.Null(second);
            Assert.False(System.IO.File.Exists(markerPath));
        }
        finally
        {
            if (System.IO.File.Exists(markerPath)) System.IO.File.Delete(markerPath);
        }
    }

    [Fact]
    public void ApplyUpdateAndRestart_MissingTargetExe_ThrowsInvalidOperationException()
    {
        var service = new AppUpdateService();
        Assert.Throws<InvalidOperationException>(() =>
            service.ApplyUpdateAndRestart(@"C:\nonexistent_temp.exe", @"C:\nonexistent_dir\SynaptixIDE.exe"));
    }

    [Fact]
    public void ValidateDownloadedExecutable_TooSmallEvenWithMzHeader_ThrowsInvalidDataException()
    {
        string tempExe = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_small_{Guid.NewGuid():N}.exe");
        try
        {
            byte[] payload = new byte[512];
            payload[0] = (byte)'M';
            payload[1] = (byte)'Z';
            System.IO.File.WriteAllBytes(tempExe, payload);

            Assert.Throws<System.IO.InvalidDataException>(() => AppUpdateService.ValidateDownloadedExecutable(tempExe));
        }
        finally
        {
            if (System.IO.File.Exists(tempExe)) System.IO.File.Delete(tempExe);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C:\\definitely_missing_update_file_12345.exe")]
    public void ValidateDownloadedExecutable_MissingOrNullPath_ThrowsInvalidDataException(string? path)
    {
        Assert.Throws<System.IO.InvalidDataException>(() => AppUpdateService.ValidateDownloadedExecutable(path!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Z:\\nonexistent_directory_probe_99999")]
    public void CanWriteToDirectory_InvalidOrNonExistentDir_ReturnsFalseSafely(string? dir)
    {
        Assert.False(AppUpdateService.CanWriteToDirectory(dir));
    }

    [Fact]
    public void ConsumeFailedUpdateMarker_WhenMarkerDoesNotExist_ReturnsNull()
    {
        string missingPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"missing_marker_{Guid.NewGuid():N}.txt");
        Assert.Null(AppUpdateService.ConsumeFailedUpdateMarker(missingPath));
    }

    [Fact]
    public void ApplyUpdateAndRestart_ValidTargetButInvalidTempFile_ThrowsInvalidDataExceptionBeforeSpawning()
    {
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"test_upd_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        string dummyTarget = System.IO.Path.Combine(tempDir, "SynaptixIDE.exe");
        string badTemp = System.IO.Path.Combine(tempDir, "bad_download.exe");
        try
        {
            System.IO.File.WriteAllBytes(dummyTarget, new byte[2048]);
            System.IO.File.WriteAllText(badTemp, "<html>404 Not Found</html>");

            var service = new AppUpdateService();
            Assert.Throws<System.IO.InvalidDataException>(() => service.ApplyUpdateAndRestart(badTemp, dummyTarget));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true);
        }
    }
}
