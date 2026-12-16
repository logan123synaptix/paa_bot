using System;
using System.Globalization;

namespace SimplePLC.Studio.Services;

/// <summary>
/// Kết quả kiểm tra tính hợp lệ của một trường nhập số dạng chuỗi (giữ nguyên chuỗi sai để báo lỗi đỏ, chỉ chuẩn hóa khi hợp lệ).
/// </summary>
/// <typeparam name="T">Kiểu số đích (byte, ushort, int, uint, double).</typeparam>
public readonly record struct NumericValidationResult<T>(
    bool IsValid,
    T Value,
    string DisplayText,
    string ErrorMessage);

/// <summary>
/// Bộ kiểm tra và chuẩn hóa cho các trường nhập số trong SynaptiX IDE.
/// </summary>
public static class NumericTextCommitHelper
{
    /// <summary>
    /// Kiểm tra chuỗi nhập số nguyên 8-bit không dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// Giữ nguyên chuỗi người dùng nhập khi không hợp lệ và trả về thông báo lỗi song ngữ EN/VI.
    /// </summary>
    public static NumericValidationResult<byte> ValidateBoundedByte(
        string? rawText, byte currentValue, byte min, byte max)
    {
        var r = ValidateIntegral(rawText, currentValue, min, max);
        return new NumericValidationResult<byte>(r.IsValid, (byte)r.Value, r.DisplayText, r.ErrorMessage);
    }

    /// <summary>
    /// Kiểm tra chuỗi nhập số nguyên 16-bit không dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static NumericValidationResult<ushort> ValidateBoundedUShort(
        string? rawText, ushort currentValue, ushort min, ushort max)
    {
        var r = ValidateIntegral(rawText, currentValue, min, max);
        return new NumericValidationResult<ushort>(r.IsValid, (ushort)r.Value, r.DisplayText, r.ErrorMessage);
    }

    /// <summary>
    /// Kiểm tra chuỗi nhập số nguyên 32-bit có dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static NumericValidationResult<int> ValidateBoundedInt(
        string? rawText, int currentValue, int min, int max)
    {
        var r = ValidateIntegral(rawText, currentValue, min, max);
        return new NumericValidationResult<int>(r.IsValid, (int)r.Value, r.DisplayText, r.ErrorMessage);
    }

    /// <summary>
    /// Kiểm tra chuỗi nhập số nguyên 32-bit không dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static NumericValidationResult<uint> ValidateBoundedUInt(
        string? rawText, uint currentValue, uint min, uint max)
    {
        var r = ValidateIntegral(rawText, currentValue, min, max);
        return new NumericValidationResult<uint>(r.IsValid, (uint)r.Value, r.DisplayText, r.ErrorMessage);
    }

    /// <summary>
    /// Kiểm tra chuỗi nhập số thực trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static NumericValidationResult<double> ValidateBoundedDouble(
        string? rawText, double currentValue, double min, double max)
    {
        bool isVi = LocalizationService.Instance.IsVietnamese;
        string preserved = rawText ?? string.Empty;
        string trimmed = preserved.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new NumericValidationResult<double>(
                false, currentValue, preserved,
                isVi ? $"Không được để trống (yêu cầu {min.ToString(CultureInfo.InvariantCulture)}..{max.ToString(CultureInfo.InvariantCulture)})."
                     : $"Value cannot be empty ({min.ToString(CultureInfo.InvariantCulture)}..{max.ToString(CultureInfo.InvariantCulture)}).");
        }

        string dotNormalized = trimmed.Replace(',', '.');
        if (!double.TryParse(dotNormalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ||
            double.IsNaN(val) || double.IsInfinity(val))
        {
            return new NumericValidationResult<double>(
                false, currentValue, preserved,
                isVi ? "Giá trị số thực không hợp lệ." : "Invalid numeric value.");
        }

        if (val < min || val > max)
        {
            return new NumericValidationResult<double>(
                false, currentValue, preserved,
                isVi ? $"Giá trị phải nằm trong khoảng {min.ToString(CultureInfo.InvariantCulture)}..{max.ToString(CultureInfo.InvariantCulture)}."
                     : $"Value must be between {min.ToString(CultureInfo.InvariantCulture)} and {max.ToString(CultureInfo.InvariantCulture)}.");
        }

        return new NumericValidationResult<double>(true, val, NumericInputHelper.FormatDouble(val), string.Empty);
    }

    private static NumericValidationResult<long> ValidateIntegral(string? rawText, long currentValue, long min, long max)
    {
        bool isVi = LocalizationService.Instance.IsVietnamese;
        string preserved = rawText ?? string.Empty;
        string trimmed = preserved.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new NumericValidationResult<long>(
                false, currentValue, preserved,
                isVi ? $"Không được để trống (yêu cầu số nguyên {min}..{max})."
                     : $"Value cannot be empty (integer {min}..{max}).");
        }

        if (TryParseIntegralInRange(trimmed, min, max, out long parsed, out bool outOfRange))
        {
            return new NumericValidationResult<long>(true, parsed, parsed.ToString(CultureInfo.InvariantCulture), string.Empty);
        }

        string errMsg = outOfRange
            ? (isVi ? $"Giá trị phải nằm trong khoảng {min}..{max}." : $"Value must be between {min} and {max}.")
            : (isVi ? $"Chỉ nhận số nguyên ({min}..{max})." : $"Must be an integer ({min}..{max}).");

        return new NumericValidationResult<long>(false, currentValue, preserved, errMsg);
    }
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
        if (TryParseIntegralInRange(rawText, min, max, out long parsed))
        {
            committedValue = (ushort)parsed;
            normalizedText = committedValue.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        committedValue = currentValue;
        normalizedText = currentValue.ToString(CultureInfo.InvariantCulture);
        return false;
    }

    /// <summary>
    /// Kiểm tra và chuẩn hóa chuỗi nhập số nguyên 32-bit không dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static bool CommitBoundedUInt(
        string? rawText,
        uint currentValue,
        uint min,
        uint max,
        out uint committedValue,
        out string normalizedText)
    {
        if (TryParseIntegralInRange(rawText, min, max, out long parsed))
        {
            committedValue = (uint)parsed;
            normalizedText = committedValue.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        committedValue = currentValue;
        normalizedText = currentValue.ToString(CultureInfo.InvariantCulture);
        return false;
    }

    /// <summary>
    /// Kiểm tra và chuẩn hóa chuỗi nhập số nguyên 8-bit không dấu trong miền [<paramref name="min"/>..<paramref name="max"/>].
    /// </summary>
    public static bool CommitBoundedByte(
        string? rawText,
        byte currentValue,
        byte min,
        byte max,
        out byte committedValue,
        out string normalizedText)
    {
        if (TryParseIntegralInRange(rawText, min, max, out long parsed))
        {
            committedValue = (byte)parsed;
            normalizedText = committedValue.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        committedValue = currentValue;
        normalizedText = currentValue.ToString(CultureInfo.InvariantCulture);
        return false;
    }

    private static bool TryParseIntegralInRange(string? rawText, long min, long max, out long parsedValue)
        => TryParseIntegralInRange(rawText, min, max, out parsedValue, out _);

    private static bool TryParseIntegralInRange(string? rawText, long min, long max, out long parsedValue, out bool outOfRange)
    {
        outOfRange = false;
        string trimmed = rawText?.Trim() ?? string.Empty;
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long directVal))
        {
            if (directVal >= min && directVal <= max)
            {
                parsedValue = directVal;
                return true;
            }
            outOfRange = true;
            parsedValue = 0;
            return false;
        }

        // Không chấp nhận ký pháp khoa học (vd 1e5) cho trường số nguyên
        if (!trimmed.Contains('e', StringComparison.OrdinalIgnoreCase))
        {
            string dotNormalized = trimmed.Replace(',', '.');
            if (double.TryParse(dotNormalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double dblVal) &&
                !double.IsNaN(dblVal) &&
                !double.IsInfinity(dblVal) &&
                Math.Abs(dblVal - Math.Round(dblVal)) < 1e-6)
            {
                double rounded = Math.Round(dblVal);
                if (rounded >= min && rounded <= max)
                {
                    parsedValue = (long)rounded;
                    return true;
                }
                outOfRange = true;
            }
        }

        parsedValue = 0;
        return false;
    }
}
