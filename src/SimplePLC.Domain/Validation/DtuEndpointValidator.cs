namespace SimplePLC.Domain.Validation;

/// <summary>
/// Bộ kiểm định thuần miền nghiệp vụ (Domain) cho cấu hình điểm cuối HTTP Client và TCP Socket của DTU Gateway.
/// Đảm bảo Single Source of Truth giữa giao diện người dùng (Studio) và bước kiểm tra trước khi nạp (Deploy Preflight).
/// </summary>
public static class DtuEndpointValidator
{
    /// <summary>
    /// Độ dài tối đa của HTTP URL trên đường truyền MCU (87 ký tự + NUL terminator trong 44 thanh ghi +20..+63).
    /// </summary>
    public const int MaxHttpUrlLength = 87;

    /// <summary>
    /// Độ dài tối đa của HTTP Custom Headers trên đường truyền MCU (95 bytes + NUL terminator trong 48 thanh ghi 0x3900..0x3BFF).
    /// </summary>
    public const int MaxHttpHeadersLength = 95;

    /// <summary>
    /// Độ dài tối đa của TCP Remote Host trên đường truyền MCU (63 ký tự ASCII + NUL).
    /// </summary>
    public const int MaxTcpHostLength = 63;

    /// <summary>
    /// Độ dài tối đa của chuỗi TCP Heartbeat Payload trên đường truyền MCU (15 ký tự ASCII + NUL).
    /// </summary>
    public const int MaxTcpHeartbeatLength = 15;

    /// <summary>
    /// Độ dài tối đa của chuỗi TCP Registration Payload trên đường truyền MCU (31 ký tự ASCII + NUL).
    /// </summary>
    public const int MaxTcpRegistrationLength = 31;

    /// <summary>
    /// Kiểm định tính hợp lệ của địa chỉ HTTP/HTTPS URL.
    /// </summary>
    /// <param name="url">Chuỗi URL cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateHttpUrl(string? url, out string errorMessage, int maxLength = MaxHttpUrlLength, bool isVietnamese = true)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            errorMessage = isVietnamese ? "URL không được để trống." : "URL cannot be empty.";
            return false;
        }

        string trimmed = url.Trim();
        if (trimmed.Length > maxLength)
        {
            errorMessage = isVietnamese
                ? $"URL ({trimmed.Length} ký tự) vượt quá giới hạn tối đa {maxLength} ký tự của firmware MCU."
                : $"URL ({trimmed.Length} chars) exceeds the {maxLength}-character MCU firmware limit.";
            return false;
        }

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = isVietnamese
                ? "URL phải bắt đầu bằng http:// hoặc https://."
                : "URL must start with http:// or https://.";
            return false;
        }

        if (trimmed.Contains(' '))
        {
            errorMessage = isVietnamese ? "URL không được chứa khoảng trắng." : "URL cannot contain spaces.";
            return false;
        }

        if (!IsAsciiPrintable(trimmed))
        {
            errorMessage = isVietnamese ? "URL chỉ hỗ trợ ký tự ASCII chuẩn." : "URL supports standard ASCII characters only.";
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
    /// <param name="maxLength">Giới hạn độ dài tối đa.</param>
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateHttpHeaders(string? headers, out string errorMessage, int maxLength = MaxHttpHeadersLength, bool isVietnamese = true)
    {
        if (!ValidateOptionalAsciiField(headers, maxLength, "HTTP Headers", out errorMessage, isVietnamese))
            return false;

        if (!string.IsNullOrEmpty(headers))
        {
            var lines = headers.Replace("\r\n", "\n").Split('\n');
            foreach (var rawLine in lines)
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                    continue;

                if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
                {
                    string value = line.Substring("Content-Type:".Length).Trim();
                    if (value.Length == 0)
                    {
                        errorMessage = isVietnamese
                            ? "Dòng 'Content-Type:' không được để giá trị rỗng (Firmware sẽ gửi nguyên dòng rỗng thay vì tự điền application/json)."
                            : "'Content-Type:' header value cannot be empty (Firmware sends an empty header line instead of defaulting to application/json).";
                        return false;
                    }
                }
            }
        }

        errorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// Kiểm định tính hợp lệ của địa chỉ máy chủ TCP (IP hoặc Hostname).
    /// </summary>
    /// <param name="host">Địa chỉ máy chủ cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpHost(string? host, out string errorMessage, bool isVietnamese = true, int maxLength = MaxTcpHostLength)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            errorMessage = isVietnamese ? "Địa chỉ máy chủ (Host) không được để trống." : "Remote host cannot be empty.";
            return false;
        }

        string trimmed = host.Trim();
        if (trimmed.Length > maxLength)
        {
            errorMessage = isVietnamese
                ? $"Địa chỉ máy chủ ({trimmed.Length} ký tự) vượt quá giới hạn tối đa {maxLength} ký tự của firmware MCU."
                : $"Remote host ({trimmed.Length} chars) exceeds the {maxLength}-character MCU firmware limit.";
            return false;
        }

        if (trimmed.Contains(' '))
        {
            errorMessage = isVietnamese ? "Địa chỉ máy chủ không được chứa khoảng trắng." : "Remote host cannot contain spaces.";
            return false;
        }

        if (!IsAsciiPrintable(trimmed))
        {
            errorMessage = isVietnamese ? "Địa chỉ máy chủ chỉ hỗ trợ ký tự ASCII chuẩn." : "Remote host supports standard ASCII characters only.";
            return false;
        }

        static bool IsAsciiAlphaNum(char c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
        static bool IsAllowedHostChar(char c) => IsAsciiAlphaNum(c) || c == '.' || c == '-' || c == '_';

        if (trimmed.Contains(':') || trimmed.Contains('/') || trimmed.Contains("..", StringComparison.Ordinal) ||
            !IsAsciiAlphaNum(trimmed[0]) || !IsAsciiAlphaNum(trimmed[^1]) ||
            !trimmed.All(IsAllowedHostChar))
        {
            errorMessage = isVietnamese
                ? "Địa chỉ máy chủ chỉ chấp nhận IPv4 hoặc tên miền ([A-Za-z0-9._-], bắt đầu/kết thúc bằng chữ hoặc số, không chứa '..', ':', '/' hoặc IPv6)."
                : "Remote host accepts IPv4 or hostname only ([A-Za-z0-9._-], alphanumeric start/end, no '..', ':', '/' or IPv6).";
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
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpHeartbeat(string? payload, out string errorMessage, bool isVietnamese = true, int maxLength = MaxTcpHeartbeatLength) =>
        ValidateOptionalAsciiField(payload, maxLength, "TCP Heartbeat Payload", out errorMessage, isVietnamese);

    /// <summary>
    /// Kiểm định tính hợp lệ của chuỗi TCP Registration Payload.
    /// </summary>
    /// <param name="payload">Chuỗi registration cần kiểm tra (có thể rỗng).</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa.</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateTcpRegistration(string? payload, out string errorMessage, bool isVietnamese = true, int maxLength = MaxTcpRegistrationLength) =>
        ValidateOptionalAsciiField(payload, maxLength, "TCP Registration Payload", out errorMessage, isVietnamese);

    private static bool ValidateOptionalAsciiField(string? value, int maxLength, string fieldLabel, out string errorMessage, bool isVietnamese = true)
    {
        if (string.IsNullOrEmpty(value))
        {
            errorMessage = string.Empty;
            return true;
        }

        if (value.Length > maxLength)
        {
            errorMessage = isVietnamese
                ? $"{fieldLabel} ({value.Length} ký tự) vượt quá giới hạn tối đa {maxLength} ký tự của firmware MCU."
                : $"{fieldLabel} ({value.Length} chars) exceeds the {maxLength}-character MCU firmware limit.";
            return false;
        }

        if (!IsAscii(value))
        {
            errorMessage = isVietnamese
                ? $"{fieldLabel} chỉ hỗ trợ ký tự ASCII chuẩn."
                : $"{fieldLabel} supports standard ASCII characters only.";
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
