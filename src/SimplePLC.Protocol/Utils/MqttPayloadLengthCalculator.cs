using System;

namespace SimplePLC.Protocol.Utils;

/// <summary>
/// Industrial calculator for MQTT Payload Template lengths.
/// Computes static string length and worst-case expanded payload length based on IEC 61131-3 &amp; SimplePLC SPLC-SPEC-MQTT-001 wire contract.
/// </summary>
public static class MqttPayloadLengthCalculator
{
    /// <summary>
    /// Giới hạn độ dài tối đa cho mẫu chuỗi và payload bung giá trị tồi tệ nhất (512 bytes).
    /// </summary>
    public const int MaxPayloadTemplateBytes = 512;

    /// <summary>
    /// Độ dài ký tự tối đa cho số nguyên / số thực ({val}, {valK}, {valK:N}, {vals}): 12 ký tự.
    /// </summary>
    public const int ValPlaceholderMaxChars = 12;

    /// <summary>
    /// Độ dài ký tự tối đa cho chỉ số tag ({tag}, {tagK}): 5 ký tự (0..65535).
    /// </summary>
    public const int TagPlaceholderMaxChars = 5;

    /// <summary>
    /// Độ dài ký tự tối đa cho nhãn thời gian Unix Timestamp ({ts}): 10 ký tự.
    /// </summary>
    public const int TimestampPlaceholderMaxChars = 10;

    /// <summary>
    /// Độ dài ký tự tối đa cho định danh thiết bị ({device}): 32 ký tự.
    /// </summary>
    public const int DevicePlaceholderMaxChars = 32;

    /// <summary>
    /// Tính toán độ dài tĩnh (chuỗi mẫu), độ dài xấu nhất (worst-case sau khi bung placeholder), và cờ vượt quá 512 bytes.
    /// </summary>
    /// <param name="template">Chuỗi mẫu JSON hoặc bản tin có placeholder.</param>
    /// <returns>Bộ 3 giá trị: (StaticLength, WorstCaseLength, IsExceeded).</returns>
    public static (int StaticLength, int WorstCaseLength, bool IsExceeded) Calculate(string? template)
    {
        if (string.IsNullOrEmpty(template))
            return (0, 0, false);

        int staticLen = template.Length;
        int worstCaseLen = 0;
        int i = 0;

        while (i < template.Length)
        {
            if (template[i] == '{')
            {
                int closeIndex = template.IndexOf('}', i);
                if (closeIndex > i)
                {
                    string token = template.Substring(i + 1, closeIndex - i - 1);
                    if (TryParseToken(token, out int expandedLen))
                    {
                        worstCaseLen += expandedLen;
                        i = closeIndex + 1;
                        continue;
                    }
                }
            }

            worstCaseLen++;
            i++;
        }

        bool isExceeded = worstCaseLen > MaxPayloadTemplateBytes;
        return (staticLen, worstCaseLen, isExceeded);
    }

    private static bool TryParseToken(string token, out int expandedLength)
    {
        // 1. {val}, {valK}, {valK:N}, {vals}
        if (token == "val" || token == "vals" || token.StartsWith("val", StringComparison.Ordinal))
        {
            expandedLength = ValPlaceholderMaxChars;
            return true;
        }

        // 2. {tag}, {tagK}
        if (token == "tag" || token.StartsWith("tag", StringComparison.Ordinal))
        {
            expandedLength = TagPlaceholderMaxChars;
            return true;
        }

        // 3. {unit}
        if (token == "unit")
        {
            expandedLength = 16;
            return true;
        }

        // 3. {ts}
        if (token == "ts")
        {
            expandedLength = TimestampPlaceholderMaxChars;
            return true;
        }

        // 4. {device}
        if (token == "device")
        {
            expandedLength = DevicePlaceholderMaxChars;
            return true;
        }

        expandedLength = 0;
        return false;
    }
}
