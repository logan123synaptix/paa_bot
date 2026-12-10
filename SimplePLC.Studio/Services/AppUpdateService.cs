using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Chứa thông tin chi tiết về phiên bản cập nhật phần mềm SynaptiX IDE từ máy chủ từ xa.
/// </summary>
public class UpdateInfo
{
    public bool HasUpdate { get; set; }
    public string CurrentVersion { get; set; } = AppUpdateService.GetCurrentAppVersion();
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseTitle { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string AssetFileName { get; set; } = string.Empty;
    public long AssetSizeBytes { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;

    public string AssetSizeFormatted
    {
        get
        {
            if (AssetSizeBytes <= 0) return string.Empty;
            double mb = AssetSizeBytes / (1024.0 * 1024.0);
            return $"{mb:F1} MB";
        }
    }
}

/// <summary>
/// Dịch vụ kiểm tra và cập nhật phiên bản phần mềm SynaptiX IDE qua GitHub Releases API.
/// </summary>
public class AppUpdateService
{
    private readonly HttpClient _httpClient;
    public const string GitHubRepoOwner = "SynaptiXCompany";
    public const string GitHubRepoName = "SynaptiX-IDE-Releases";
    public const string ReleasesApiUrl = $"https://api.github.com/repos/{GitHubRepoOwner}/{GitHubRepoName}/releases/latest";

    /// <summary>
    /// Địa chỉ cổng Web Wiki tài liệu kỹ thuật trực tuyến của nền tảng SynaptiX (VitePress Portal).
    /// </summary>
    public const string DocumentationPortalUrl = "https://SynaptiXCompany.github.io/SynaptiX-IDE-Releases/";

    public string CurrentVersion { get; }

    public AppUpdateService(HttpClient? httpClient = null, string? currentVersionOverride = null)
    {
        CurrentVersion = currentVersionOverride ?? GetCurrentAppVersion();

        _httpClient = httpClient ?? new HttpClient();
        if (httpClient == null)
        {
            if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
            {
                _httpClient.DefaultRequestHeaders.Add("User-Agent", "SynaptiX-IDE-AutoUpdater");
            }
            _httpClient.Timeout = TimeSpan.FromSeconds(15);
        }
    }

    public static string GetCurrentAppVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var ver = asm.GetName().Version;
        if (ver != null)
        {
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }
        return "2.0.0";
    }

    public const string WebLatestReleaseUrl = $"https://github.com/{GitHubRepoOwner}/{GitHubRepoName}/releases/latest";

    /// <summary>
    /// Kiểm tra phiên bản phát hành mới nhất trên GitHub Releases.
    /// Tự động fallback qua Web 302 Redirect khi GitHub API chạm giới hạn 60 requests/giờ (HTTP 403 Rate Limit).
    /// </summary>
    public async Task<UpdateInfo> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var info = new UpdateInfo
        {
            CurrentVersion = CurrentVersion
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
            if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
            {
                req.Headers.Add("User-Agent", "SynaptiX-IDE-AutoUpdater");
            }

            using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return ParseReleaseJson(json, CurrentVersion);
            }

            // Nếu gặp lỗi (403 Rate Limit, 404 hoặc mạng), tự động fallback qua Web 302 Redirect không giới hạn
            var fallback = await CheckForUpdateViaWebFallbackAsync(CurrentVersion, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(fallback.ErrorMessage))
            {
                return fallback;
            }

            bool isVi = LocalizationService.Instance.IsVietnamese;
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                info.ErrorMessage = isVi
                    ? "Không tìm thấy bản phát hành nào (Mã lỗi: 404).\nKho mã nguồn trên GitHub đang ở chế độ Riêng tư (Private) hoặc chưa có bản Release nào được tạo."
                    : "No release found on GitHub (HTTP 404).\nThe repository may be private or no release has been published yet.";
            }
            else
            {
                info.ErrorMessage = isVi
                    ? $"GitHub API trả về mã lỗi: {(int)resp.StatusCode} ({resp.ReasonPhrase})"
                    : $"GitHub API returned error code: {(int)resp.StatusCode} ({resp.ReasonPhrase})";
            }
            return info;
        }
        catch (Exception ex)
        {
            try
            {
                var fallback = await CheckForUpdateViaWebFallbackAsync(CurrentVersion, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(fallback.ErrorMessage))
                {
                    return fallback;
                }
            }
            catch
            {
                // Ignore fallback exception to return original message
            }

            info.ErrorMessage = ex.Message;
            return info;
        }
    }

    /// <summary>
    /// Cơ chế dự phòng: Kiểm tra phiên bản qua Header Location của HTTP 302 Redirect từ GitHub Web.
    /// Hoàn toàn KHÔNG bị áp đặt giới hạn 60 req/giờ của GitHub REST API.
    /// </summary>
    public async Task<UpdateInfo> CheckForUpdateViaWebFallbackAsync(string currentVersion, CancellationToken ct = default)
    {
        var info = new UpdateInfo
        {
            CurrentVersion = currentVersion
        };

        try
        {
            using var handler = new SocketsHttpHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("User-Agent", "SynaptiX-IDE-AutoUpdater");

            using var req = new HttpRequestMessage(HttpMethod.Get, WebLatestReleaseUrl);
            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);

            string? redirectUrl = resp.Headers.Location?.ToString();
            if (!string.IsNullOrEmpty(redirectUrl))
            {
                int tagIdx = redirectUrl.LastIndexOf("/tag/", StringComparison.OrdinalIgnoreCase);
                if (tagIdx >= 0)
                {
                    string rawTag = redirectUrl.Substring(tagIdx + 5).Trim('/');
                    info.LatestVersion = CleanVersionString(rawTag);
                    info.ReleaseTitle = $"SynaptiX IDE {rawTag}";
                    info.ReleaseNotes = $"""
                        # [EN]
                        Official release {rawTag} of SynaptiX IDE.
                        - Industrial hardware: SynaptiX Industrial Controller & Edge Gateways support.
                        - Automated safe in-place update and file swap pipeline.

                        # [VI]
                        Phiên bản chính thức {rawTag} của SynaptiX IDE.
                        - Chuẩn phần cứng: Hỗ trợ SynaptiX Industrial Controller và Edge Gateways.
                        - Tự động cập nhật và hoán đổi tệp an toàn.
                        """;
                    info.DownloadUrl = $"https://github.com/{GitHubRepoOwner}/{GitHubRepoName}/releases/download/{rawTag}/SynaptixIDE.exe";
                    info.AssetFileName = "SynaptixIDE.exe";
                    info.HasUpdate = IsNewerVersion(info.LatestVersion, currentVersion);
                    return info;
                }
            }

            bool isVi = LocalizationService.Instance.IsVietnamese;
            info.ErrorMessage = isVi
                ? "Không thể lấy thông tin phiên bản từ Web Redirect."
                : "Unable to retrieve release version from Web Redirect.";
            return info;
        }
        catch (Exception ex)
        {
            bool isVi = LocalizationService.Instance.IsVietnamese;
            info.ErrorMessage = isVi
                ? $"Lỗi kiểm tra cập nhật qua Web: {ex.Message}"
                : $"Web update check error: {ex.Message}";
            return info;
        }
    }

    /// <summary>
    /// Xử lý chuỗi JSON từ GitHub Releases API và xác định xem có bản mới hơn không.
    /// </summary>
    public static UpdateInfo ParseReleaseJson(string json, string currentVersion)
    {
        var info = new UpdateInfo
        {
            CurrentVersion = currentVersion
        };

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
            string releaseTitle = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : tagName;
            string body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;
            DateTime? publishedAt = root.TryGetProperty("published_at", out var pubProp) && pubProp.TryGetDateTime(out var dt) ? dt : null;

            info.LatestVersion = CleanVersionString(tagName);
            info.ReleaseTitle = releaseTitle;
            info.ReleaseNotes = body;
            info.PublishedAt = publishedAt;

            // Tìm asset tệp nhị phân .exe (hoặc .zip)
            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string assetName = asset.TryGetProperty("name", out var anProp) ? anProp.GetString() ?? string.Empty : string.Empty;
                    string downloadUrl = asset.TryGetProperty("browser_download_url", out var dlProp) ? dlProp.GetString() ?? string.Empty : string.Empty;
                    long size = asset.TryGetProperty("size", out var sProp) && sProp.TryGetInt64(out var sz) ? sz : 0;

                    if (assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        info.AssetFileName = assetName;
                        info.DownloadUrl = downloadUrl;
                        info.AssetSizeBytes = size;
                        break;
                    }
                    else if (string.IsNullOrEmpty(info.DownloadUrl) && assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        info.AssetFileName = assetName;
                        info.DownloadUrl = downloadUrl;
                        info.AssetSizeBytes = size;
                    }
                }
            }

            info.HasUpdate = IsNewerVersion(info.LatestVersion, currentVersion);
        }
        catch (Exception ex)
        {
            info.ErrorMessage = $"Lỗi phân tích cú pháp dữ liệu release: {ex.Message}";
        }

        return info;
    }

    public static string CleanVersionString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        string clean = raw.Trim().TrimStart('v', 'V');
        int dashIdx = clean.IndexOf('-');
        if (dashIdx > 0)
        {
            clean = clean.Substring(0, dashIdx);
        }
        return clean;
    }

    /// <summary>
    /// So sánh xem phiên bản remote có lớn hơn phiên bản hiện tại hay không theo Semantic Versioning.
    /// </summary>
    public static bool IsNewerVersion(string latestVerStr, string currentVerStr)
    {
        string cleanLatest = CleanVersionString(latestVerStr);
        string cleanCurrent = CleanVersionString(currentVerStr);

        if (Version.TryParse(NormalizeVersion(cleanLatest), out var vLatest) &&
            Version.TryParse(NormalizeVersion(cleanCurrent), out var vCurrent))
        {
            return vLatest > vCurrent;
        }

        return string.Compare(cleanLatest, cleanCurrent, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static string NormalizeVersion(string ver)
    {
        var parts = ver.Split('.');
        if (parts.Length == 1) return $"{parts[0]}.0.0";
        if (parts.Length == 2) return $"{parts[0]}.{parts[1]}.0";
        return ver;
    }

    /// <summary>
    /// Đường dẫn mặc định lưu nhật ký quá trình hoán đổi tệp cập nhật trong thư mục tạm.
    /// </summary>
    public static string DefaultUpdateLogPath => Path.Combine(Path.GetTempPath(), "SynaptiX_Update.log");

    /// <summary>
    /// Đường dẫn tệp đánh dấu lỗi cập nhật để cảnh báo người dùng ở lần khởi động kế tiếp.
    /// </summary>
    public static string DefaultFailedMarkerPath => Path.Combine(Path.GetTempPath(), "SynaptiX_Update_Failed.txt");

    /// <summary>
    /// Tải tệp cập nhật về thư mục tạm với tiến trình phần trăm và kiểm tra tính toàn vẹn PE.
    /// </summary>
    public async Task<string> DownloadUpdateAsync(string downloadUrl, IProgress<double> progress, CancellationToken ct = default)
    {
        string tempDir = Path.GetTempPath();
        string tempFile = Path.Combine(tempDir, $"SynaptiX_Update_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.exe");

        using var response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long? totalBytes = response.Content.Headers.ContentLength;

        using (var contentStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        using (var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        {
            var buffer = new byte[81920];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead, ct).ConfigureAwait(false);
                totalRead += bytesRead;

                if (totalBytes.HasValue && totalBytes.Value > 0)
                {
                    double pct = (double)totalRead / totalBytes.Value * 100.0;
                    progress.Report(pct);
                }
            }

            if (totalBytes.HasValue && totalBytes.Value > 0 && totalRead != totalBytes.Value)
            {
                throw new InvalidDataException($"Downloaded payload size ({totalRead} bytes) does not match expected Content-Length ({totalBytes.Value} bytes).");
            }

            await fileStream.FlushAsync(ct).ConfigureAwait(false);
        }

        TryClearZoneIdentifier(tempFile);
        ValidateDownloadedExecutable(tempFile);

        return tempFile;
    }

    /// <summary>
    /// Kiểm tra tệp cập nhật đã tải xuống có tồn tại, đủ kích thước và mang chữ ký PE hợp lệ ('MZ') hay không.
    /// </summary>
    /// <param name="filePath">Đường dẫn tệp .exe đã tải.</param>
    public static void ValidateDownloadedExecutable(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new InvalidDataException("Downloaded update file does not exist.");
        }

        var fi = new FileInfo(filePath);
        if (fi.Length < 1024)
        {
            throw new InvalidDataException($"Downloaded update file is too small ({fi.Length} bytes) to be a valid executable.");
        }

        Span<byte> header = stackalloc byte[2];
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Read(header) < 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
        {
            throw new InvalidDataException("Downloaded update file is not a valid Windows executable (missing MZ header).");
        }
    }

    /// <summary>
    /// Kiểm tra quyền ghi vào thư mục cài đặt ứng dụng bằng tệp thăm dò tạm thời.
    /// </summary>
    /// <param name="directoryPath">Đường dẫn thư mục chứa tệp thực thi.</param>
    /// <returns><c>true</c> nếu tiến trình hiện tại có quyền ghi trực tiếp; ngược lại <c>false</c> (cần UAC).</returns>
    public static bool CanWriteToDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return false;
        }

        string probePath = Path.Combine(directoryPath, $".synaptix_write_probe_{Guid.NewGuid():N}.tmp");
        try
        {
            using (File.Create(probePath)) { }
            File.Delete(probePath);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sinh kịch bản .cmd hoán đổi tệp thực thi an toàn (chờ PID thoát, thử ghi đè nhiều lần, ghi log và đánh dấu lỗi nếu thất bại).
    /// </summary>
    public static string BuildUpdaterCmdScript(
        int currentPid,
        string downloadedTempFile,
        string targetExePath,
        string logFilePath,
        string failedMarkerPath)
    {
        return $@"@echo off
setlocal enabledelayedexpansion
set ""PID={currentPid}""
set ""SRC={downloadedTempFile}""
set ""DST={targetExePath}""
set ""LOG={logFilePath}""
set ""ERRFLAG={failedMarkerPath}""

echo [%date% %time%] Starting SynaptiX update swap for PID %PID% > ""%LOG%""
if exist ""%ERRFLAG%"" del /f /q ""%ERRFLAG%"" >nul 2>&1

set /a WAIT_COUNT=0
:waitloop
tasklist /FI ""PID eq %PID%"" 2>nul | find ""%PID%"" >nul
if %ERRORLEVEL%==0 (
    set /a WAIT_COUNT+=1
    if !WAIT_COUNT! GEQ 20 goto docopy
    powershell -NoProfile -Command ""Start-Sleep -Milliseconds 500"" >nul 2>&1
    if %ERRORLEVEL% NEQ 0 ping -n 2 127.0.0.1 >nul
    goto waitloop
)

:docopy
set ""COPIED=0""
for /L %%i in (1,1,30) do (
    copy /Y ""%SRC%"" ""%DST%"" >> ""%LOG%"" 2>&1
    if !ERRORLEVEL!==0 (
        set ""COPIED=1""
        goto aftercopy
    )
    ping -n 2 127.0.0.1 >nul
)

:aftercopy
if ""!COPIED!""==""1"" (
    echo [%date% %time%] Update binary copied successfully. >> ""%LOG%""
    del /f /q ""%SRC%"" >nul 2>&1
    start """" ""%DST%""
    del /f /q ""%~f0"" >nul 2>&1
    exit /b 0
)

echo [%date% %time%] FAILED to overwrite ""%DST%"" after 30 attempts. >> ""%LOG%""
echo Failed to overwrite SynaptixIDE.exe (Access Denied or locked by Antivirus). See log: %LOG% > ""%ERRFLAG%""
start """" ""%DST%""
del /f /q ""%~f0"" >nul 2>&1
exit /b 1
";
    }

    /// <summary>
    /// Đọc và xóa tệp đánh dấu lỗi cập nhật từ lần chạy trước (nếu có).
    /// </summary>
    /// <param name="markerPathOverride">Đường dẫn tùy chọn phục vụ kiểm thử đơn vị.</param>
    /// <returns>Nội dung thông báo lỗi hoặc <c>null</c> nếu không có lỗi.</returns>
    public static string? ConsumeFailedUpdateMarker(string? markerPathOverride = null)
    {
        string path = markerPathOverride ?? DefaultFailedMarkerPath;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string content = File.ReadAllText(path).Trim();
            File.Delete(path);
            return string.IsNullOrWhiteSpace(content) ? "Update swap failed." : content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryClearZoneIdentifier(string filePath)
    {
        try
        {
            string zoneStream = filePath + ":Zone.Identifier";
            if (File.Exists(zoneStream))
            {
                File.Delete(zoneStream);
            }
        }
        catch
        {
            // Best-effort removal of NTFS Alternate Data Stream; failure is non-fatal.
        }
    }

    /// <summary>
    /// Áp dụng bản cập nhật: kiểm tra quyền ghi (tự xin UAC nếu cần), chạy script .cmd hoán đổi tệp .exe an toàn và khởi động lại SynaptiX IDE.
    /// </summary>
    public void ApplyUpdateAndRestart(string downloadedTempFile, string? targetExePath = null)
    {
        targetExePath ??= Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(targetExePath) || !File.Exists(targetExePath))
        {
            throw new InvalidOperationException("Không thể xác định đường dẫn tệp thực thi của ứng dụng hiện tại.");
        }

        ValidateDownloadedExecutable(downloadedTempFile);

        string? targetDir = Path.GetDirectoryName(targetExePath);
        bool needsElevation = !CanWriteToDirectory(targetDir);

        int currentPid = Process.GetCurrentProcess().Id;
        string updaterCmdPath = Path.Combine(Path.GetTempPath(), $"SynaptiX_Updater_{Guid.NewGuid():N}.cmd");
        string script = BuildUpdaterCmdScript(
            currentPid,
            downloadedTempFile,
            targetExePath,
            DefaultUpdateLogPath,
            DefaultFailedMarkerPath);

        File.WriteAllText(updaterCmdPath, script, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"{updaterCmdPath}\"",
            UseShellExecute = needsElevation,
            Verb = needsElevation ? "runas" : string.Empty,
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = !needsElevation
        };

        try
        {
            Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            try { File.Delete(updaterCmdPath); } catch { /* Best-effort cleanup after UAC cancel */ }
            throw new InvalidOperationException("Cập nhật đã bị hủy vì không được cấp quyền Quản trị (UAC).", ex);
        }

        // Tắt app hiện tại để giải phóng file lock
        try
        {
            System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
            {
                System.Windows.Application.Current.Shutdown();
            });
        }
        catch
        {
            // Ignore dispatch errors during app teardown
        }

        Environment.Exit(0);
    }
}
