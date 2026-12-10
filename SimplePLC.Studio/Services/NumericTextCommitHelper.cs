using System;
using System.Globalization;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Bộ chuẩn hóa và hoàn nguyên (Auto-Normalize / Auto-Revert) cho các trường nhập số nguyên không dấu trong hộp thoại cấu hình công nghiệp.
/// Tuân thủ máy trạng thái Drafting vs. Committed (AGENTS.md §0.3 &amp; §1.6).
/// </summary>
public static class NumericTextCommitHelper
{
    /// <summary>
    /// Kiểm tra chuỗi nhập <paramref name="rawText"/> trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// Nếu hợp lệ (bao gồm dạng dung sai như "15.0" hoặc "15,0"), tự chuẩn hóa về chuỗi số nguyên chuẩn.
    /// Nếu không hợp lệ hoặc ngoài biên, tự hoàn nguyên về <paramref name="currentValue"/>.
    /// </summary>
    /// <param name="rawText">Chuỗi đang soạn thảo trong TextBox.</param>
    /// <param name="currentValue">Giá trị hợp lệ đã cam kết gần nhất.</param>
    /// <param name="min">Giá trị nhỏ nhất cho phép.</param>
    /// <param name="max">Giá trị lớn nhất cho phép.</param>
    /// <param name="committedValue">Giá trị số kết quả sau khi chuẩn hóa hoặc hoàn nguyên.</param>
    /// <param name="normalizedText">Chuỗi hiển thị đã chuẩn hóa hoặc hoàn nguyên.</param>
    /// <returns>True nếu đầu vào hợp lệ và được chấp nhận; False nếu bị từ chối và hoàn nguyên.</returns>
    public static bool CommitBoundedUShort(
        string? rawText,
        ushort currentValue,
        ushort min,
        ushort max,
        out ushort committedValue,
        out string normalizedText)
    {
        string trimmed = rawText?.Trim() ?? string.Empty;
        if (ushort.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort directVal) &&
            directVal >= min && directVal <= max)
        {
            committedValue = directVal;
            normalizedText = directVal.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        string dotNormalized = trimmed.Replace(',', '.');
        if (double.TryParse(dotNormalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double dblVal) &&
            !double.IsNaN(dblVal) &&
            !double.IsInfinity(dblVal) &&
            Math.Abs(dblVal - Math.Round(dblVal)) < 1e-6)
        {
            double rounded = Math.Round(dblVal);
            if (rounded >= min && rounded <= max)
            {
                committedValue = (ushort)rounded;
                normalizedText = committedValue.ToString(CultureInfo.InvariantCulture);
                return true;
            }
        }

        committedValue = currentValue;
        normalizedText = currentValue.ToString(CultureInfo.InvariantCulture);
        return false;
    }
}
