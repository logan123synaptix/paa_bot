namespace SimplePLC.Domain.Validation;

/// <summary>
/// Bộ kiểm định thuần miền nghiệp vụ (Domain) cho cấu hình điểm cuối HTTP Client và TCP Socket của DTU Gateway.
/// Đảm bảo Single Source of Truth giữa giao diện người dùng (Studio) và bước kiểm tra trước khi nạp (Deploy Preflight).
/// </summary>
public static class DtuEndpointValidator
{
    /// <summary>
    /// Độ dài tối đa của HTTP URL trên đường truyền MCU (127 bytes + NUL terminator trong 64 thanh ghi).
    /// </summary>
    public const int MaxHttpUrlLength = 127;

    /// <summary>
    /// Độ dài tối đa của HTTP Custom Headers trên đường truyền MCU (127 bytes + NUL terminator trong 64 thanh ghi).
    /// </summary>
    public const int MaxHttpHeadersLength = 127;

    /// <summary>
    /// Độ dài tối đa của TCP Remote Host trên đường truyền MCU (64 ký tự ASCII).
    /// </summary>
    public const int MaxTcpHostLength = 64;

    /// <summary>
    /// Độ dài tối đa của chuỗi TCP Heartbeat Payload trên đường truyền MCU (16 ký tự ASCII).
    /// </summary>
    public const int MaxTcpHeartbeatLength = 16;

    /// <summary>
    /// Độ dài tối đa của chuỗi TCP Registration Payload trên đường truyền MCU (32 ký tự ASCII).
    /// </summary>
    public const int MaxTcpRegistrationLength = 32;

    /// <summary>
    /// Kiểm định tính hợp lệ của địa chỉ HTTP/HTTPS URL.
    /// </summary>
    /// <param name="url">Chuỗi URL cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateHttpUrl(string? url, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            errorMessage = "URL không được để trống.";
            return false;
        }

        string trimmed = url.Trim();
        if (trimmed.Length > MaxHttpUrlLength)
        {
            errorMessage = $"URL ({trimmed.Length} ký tự) vượt quá giới hạn tối đa {MaxHttpUrlLength} ký tự của firmware MCU.";
            return false;
        }

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = "URL phải bắt đầu bằng http:// hoặc https://.";
            return false;
        }

        if (trimmed.Contains(' '))
        {
            errorMessage = "URL không được chứa khoảng trắng.";
            return false;
        }

        if (!IsAsciiPrintable(trimmed))
        {
            errorMessage = "URL chỉ hỗ trợ ký tự ASCII chuẩn.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// Kiểm định tính hợp lệ của chuỗi HTTP Custom Headers.
    /// </summary>
    /// <param name="headers">Chuỗi headers cần kiểm tra (có thể rỗng).</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateHttpHeaders(string? headers, out string errorMessage) =>
        ValidateOptionalAsciiField(headers, MaxHttpHeadersLength, "HTTP Headers", out errorMessage);

    /// <summary>
    /// Kiểm định tính hợp lệ của địa chỉ máy chủ TCP (IP hoặc Hostname).
    /// </summary>
    /// <param name="host">Địa chỉ máy chủ cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpHost(string? host, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            errorMessage = "Địa chỉ máy chủ (Host) không được để trống.";
            return false;
        }

        string trimmed = host.Trim();
        if (trimmed.Length > MaxTcpHostLength)
        {
            errorMessage = $"Địa chỉ máy chủ ({trimmed.Length} ký tự) vượt quá giới hạn tối đa {MaxTcpHostLength} ký tự của firmware MCU.";
            return false;
        }

        if (trimmed.Contains(' '))
        {
            errorMessage = "Địa chỉ máy chủ không được chứa khoảng trắng.";
            return false;
        }

        if (!IsAsciiPrintable(trimmed))
        {
            errorMessage = "Địa chỉ máy chủ chỉ hỗ trợ ký tự ASCII chuẩn.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// Kiểm định tính hợp lệ của chuỗi TCP Heartbeat Payload.
    /// </summary>
    /// <param name="payload">Chuỗi heartbeat cần kiểm tra (có thể rỗng).</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpHeartbeat(string? payload, out string errorMessage) =>
        ValidateOptionalAsciiField(payload, MaxTcpHeartbeatLength, "TCP Heartbeat Payload", out errorMessage);

    /// <summary>
    /// Kiểm định tính hợp lệ của chuỗi TCP Registration Payload.
    /// </summary>
    /// <param name="payload">Chuỗi registration cần kiểm tra (có thể rỗng).</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpRegistration(string? payload, out string errorMessage) =>
        ValidateOptionalAsciiField(payload, MaxTcpRegistrationLength, "TCP Registration Payload", out errorMessage);

    private static bool ValidateOptionalAsciiField(string? value, int maxLength, string fieldLabel, out string errorMessage)
    {
        if (string.IsNullOrEmpty(value))
        {
            errorMessage = string.Empty;
            return true;
        }

        if (value.Length > maxLength)
        {
            errorMessage = $"{fieldLabel} ({value.Length} ký tự) vượt quá giới hạn tối đa {maxLength} ký tự của firmware MCU.";
            return false;
        }

        if (!IsAscii(value))
        {
            errorMessage = $"{fieldLabel} chỉ hỗ trợ ký tự ASCII chuẩn.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    private static bool IsAsciiPrintable(string value)
    {
        foreach (char c in value)
        {
            if (c < 32 || c > 126)
                return false;
        }
        return true;
    }

    private static bool IsAscii(string value)
    {
        foreach (char c in value)
        {
            if (c > 127 || c == '\0')
                return false;
        }
        return true;
    }
}
