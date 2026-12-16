using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SimplePLC.Domain.Validation;

/// <summary>
/// Bộ kiểm định và chuẩn hóa Chủ đề MQTT (MQTT Topic Sanitizer & Validator)
/// Tuân thủ tiêu chuẩn quốc tế OASIS MQTT v3.1.1 & v5.0 RFC.
/// </summary>
public static class MqttTopicValidator
{
    /// <summary>
    /// Độ dài tối đa của Topic cho khối MQTT Publish (64 ký tự = 32 thanh ghi Modbus).
    /// </summary>
    public const int MaxPubTopicLength = 64;

    /// <summary>
    /// Độ dài tối đa của Topic cho khối MQTT Subscribe (32 ký tự = 16 thanh ghi Modbus).
    /// </summary>
    public const int MaxSubTopicLength = 32;

    /// <summary>
    /// Độ dài tối đa mặc định của Topic Publish (giữ tương thích ngược).
    /// </summary>
    public const int MaxTopicLength = MaxPubTopicLength;

    /// <summary>
    /// Tự động làm sạch chuỗi Topic: xóa khoảng trắng thừa, xóa gạch chéo dư ở đầu/cuối,
    /// chuyển tiếng Việt có dấu thành không dấu, thay khoảng trắng giữa các từ thành gạch dưới '_'.
    /// </summary>
    /// <param name="rawTopic">Chuỗi topic thô người dùng nhập.</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa sau khi làm sạch (mặc định 64 cho PUB, 32 cho SUB).</param>
    /// <param name="allowWildcards">Cho phép giữ lại wildcard MQTT (<c>+</c>, <c>#</c>) khi chuẩn hóa Subscribe topic.</param>
    /// <returns>Chuỗi topic đã được làm sạch và cắt đúng giới hạn.</returns>
    public static string Sanitize(string? rawTopic, int maxLength = MaxPubTopicLength, bool allowWildcards = false)
    {
        if (string.IsNullOrWhiteSpace(rawTopic))
        {
            return string.Empty;
        }

        string topic = rawTopic.Trim();

        // 1. Chuyển tiếng Việt có dấu thành không dấu
        topic = RemoveDiacritics(topic);

        // 2. Tách theo dấu gạch chéo '/' để làm sạch từng level
        string[] parts = topic.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();

        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            // Thay thế khoảng trắng hoặc ký tự phân cách lạ trong 1 level bằng dấu gạch dưới '_'
            part = Regex.Replace(part, @"\s+", "_");

            // Chỉ giữ lại chữ cái, chữ số, gạch dưới, gạch ngang và dấu ngoặc nhọn nếu là macro {device} (cộng +, # nếu là Subscribe)
            if (allowWildcards && (part == "+" || part == "#"))
            {
                // Giữ nguyên wildcard level
            }
            else
            {
                part = Regex.Replace(part, @"[^a-zA-Z0-9_\-\{\}]", "");
            }
            part = part.ToLowerInvariant();

            if (part.Length > 0)
            {
                if (sb.Length > 0)
                {
                    sb.Append('/');
                }
                sb.Append(part);
            }
        }

        string result = sb.ToString();

        // Cắt bớt nếu vượt quá độ dài tối đa
        if (maxLength > 0 && result.Length > maxLength)
        {
            result = result.Substring(0, maxLength).TrimEnd('/');
        }

        return result;
    }

    /// <summary>
    /// Kiểm tra tính hợp lệ của Topic theo chuẩn Publish của MQTT (tối đa 64 ký tự, cấm wildcard).
    /// </summary>
    /// <param name="topic">Chuỗi topic cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa của topic.</param>
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool Validate(string? topic, out string errorMessage, int maxLength = MaxPubTopicLength, bool isVietnamese = true) =>
        ValidateCore(topic, maxLength, allowWildcards: false, out errorMessage, isVietnamese);

    /// <summary>
    /// Kiểm tra tính hợp lệ của Topic theo chuẩn Subscribe của MQTT (mặc định tối đa 32 ký tự, cho phép wildcard '+' và '#').
    /// </summary>
    /// <param name="topic">Chuỗi topic cần kiểm tra.</param>
    /// <param name="errorMessage">Thông báo lỗi chi tiết nếu không hợp lệ.</param>
    /// <param name="maxLength">Giới hạn độ dài tối đa của topic.</param>
    /// <param name="isVietnamese">Chọn ngôn ngữ thông báo lỗi (mặc định Tiếng Việt).</param>
    /// <returns><c>true</c> nếu hợp lệ; ngược lại <c>false</c>.</returns>
    public static bool ValidateSubscribe(string? topic, out string errorMessage, int maxLength = MaxSubTopicLength, bool isVietnamese = true) =>
        ValidateCore(topic, maxLength, allowWildcards: true, out errorMessage, isVietnamese);

    private static bool ValidateCore(string? topic, int maxLength, bool allowWildcards, out string errorMessage, bool isVietnamese = true)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            errorMessage = isVietnamese ? "Chủ đề MQTT không được để trống." : "MQTT topic cannot be empty.";
            return false;
        }

        string trimmed = topic.Trim();

        if (trimmed.Length > maxLength)
        {
            errorMessage = isVietnamese
                ? $"Độ dài Chủ đề MQTT ({trimmed.Length}) vượt quá giới hạn tối đa cho phép của MCU ({maxLength} ký tự)."
                : $"MQTT topic length ({trimmed.Length}) exceeds the {maxLength}-character MCU firmware limit.";
            return false;
        }

        // Ký tự Wildcard '+' và '#' bị cấm tuyệt đối khi Publish
        if (!allowWildcards && (trimmed.Contains('+') || trimmed.Contains('#')))
        {
            errorMessage = isVietnamese
                ? "Ký tự wildcard '+' và '#' chỉ dùng khi nhận tin (Subscribe), cấm dùng khi phát tin (Publish)."
                : "Wildcards '+' and '#' are only allowed in Subscribe topics, not Publish topics.";
            return false;
        }

        // Tiền tố '$' dành riêng cho Broker nội bộ
        if (trimmed.StartsWith('$'))
        {
            errorMessage = isVietnamese
                ? "Tiền tố '$' chỉ dành riêng cho hệ thống nội bộ của Broker (ví dụ $SYS/)."
                : "Prefix '$' is reserved for internal Broker system topics (e.g. $SYS/).";
            return false;
        }

        // Không được bắt đầu hoặc kết thúc bằng '/'
        if (trimmed.StartsWith('/') || trimmed.EndsWith('/'))
        {
            errorMessage = isVietnamese
                ? "Chủ đề không được bắt đầu hoặc kết thúc bằng dấu gạch chéo ('/')."
                : "MQTT topic cannot start or end with '/'.";
            return false;
        }

        // Không được chứa khoảng trắng
        if (trimmed.Contains(' '))
        {
            errorMessage = isVietnamese
                ? "Chủ đề MQTT không được chứa khoảng trắng."
                : "MQTT topic cannot contain spaces.";
            return false;
        }

        // Kiểm tra dấu gạch chéo rỗng liên tiếp '//'
        if (trimmed.Contains("//"))
        {
            errorMessage = isVietnamese
                ? "Chủ đề không được chứa dấu gạch chéo liên tiếp ('//')."
                : "MQTT topic cannot contain consecutive slashes ('//').";
            return false;
        }

        // Kiểm tra ký tự điều khiển hoặc ký tự Unicode ngoài chuẩn ASCII
        foreach (char c in trimmed)
        {
            if (char.IsControl(c) || c == '\0')
            {
                errorMessage = isVietnamese
                    ? "Chủ đề chứa ký tự điều khiển không hợp lệ."
                    : "MQTT topic contains invalid control characters.";
                return false;
            }

            if (c > 127)
            {
                errorMessage = isVietnamese
                    ? "Chủ đề không được chứa ký tự tiếng Việt có dấu hoặc ký tự ngoài bảng mã chuẩn ASCII."
                    : "MQTT topic must contain standard ASCII characters only.";
                return false;
            }
        }

        errorMessage = string.Empty;
        return true;
    }

    /// <summary>
    /// Chuyển đổi chuỗi tiếng Việt có dấu thành không dấu (Slugify helper).
    /// </summary>
    private static string RemoveDiacritics(string text)
    {
        string normalized = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();

        foreach (char c in normalized)
        {
            var unicodeCategory = CharUnicodeInfo.GetUnicodeCategory(c);
            if (unicodeCategory != UnicodeCategory.NonSpacingMark)
            {
                if (c == 'đ' || c == 'Đ')
                {
                    sb.Append(c == 'đ' ? 'd' : 'D');
                }
                else
                {
                    sb.Append(c);
                }
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
