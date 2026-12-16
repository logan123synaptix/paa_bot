using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Represents a single parsed field entry reconstructed from a canonical flat JSON payload template.
/// </summary>
/// <param name="Key">JSON property key.</param>
/// <param name="TagIndex">Resolved PLC runtime tag index.</param>
public sealed record ParsedTemplateField(string Key, ushort TagIndex);

/// <summary>
/// Result of reverse-parsing a flat JSON payload template into structured Field Builder settings.
/// </summary>
/// <param name="IncludeDevice">Whether <c>"device":"{device}"</c> is present.</param>
/// <param name="IncludeTimestamp">Whether <c>"ts":{ts}</c> is present.</param>
/// <param name="WrapValues">Whether fields are wrapped inside a <c>"values":{...}</c> object.</param>
/// <param name="Fields">Ordered list of reconstructed field keys and tag indices.</param>
public sealed record ParsedTemplateFieldsResult(
    bool IncludeDevice,
    bool IncludeTimestamp,
    bool WrapValues,
    IReadOnlyList<ParsedTemplateField> Fields);

/// <summary>
/// Shared bidirectional builder and reverse-parser for canonical flat JSON payload templates
/// used by both <c>MQTT_PUB</c> and <c>HTTP_CLIENT</c> across compile and F6 Upload reconstruction.
/// </summary>
public static partial class PayloadTemplateParser
{
    private const string TsSentinel = "__SPLC_TS__";
    private const string ValSentinelPrefix = "__SPLC_VAL_";

    [GeneratedRegex(@":\s*\{ts\}", RegexOptions.CultureInvariant)]
    private static partial Regex UnquotedTsRegex();

    [GeneratedRegex(@":\s*\{val(\d+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex UnquotedValRegex();

    [GeneratedRegex(@"^__SPLC_VAL_(\d+)__$", RegexOptions.CultureInvariant)]
    private static partial Regex ValSentinelRegex();

    /// <summary>
    /// Builds a canonical flat JSON template string matching the <c>MQTT_PUB</c> and <c>HTTP_CLIENT</c> wire format.
    /// </summary>
    public static string BuildFlatJsonTemplate(
        bool includeDevice,
        bool includeTimestamp,
        bool wrapValues,
        IReadOnlyList<string> fieldKeys)
    {
        ArgumentNullException.ThrowIfNull(fieldKeys);

        var sb = new StringBuilder();
        sb.Append('{');
        bool needComma = false;

        if (includeDevice)
        {
            sb.Append("\"device\":\"{device}\"");
            needComma = true;
        }

        if (includeTimestamp)
        {
            if (needComma) sb.Append(',');
            sb.Append("\"ts\":{ts}");
            needComma = true;
        }

        if (wrapValues)
        {
            if (needComma) sb.Append(',');
            sb.Append("\"values\":{");
            needComma = false;
        }

        for (int i = 0; i < fieldKeys.Count; i++)
        {
            if (needComma) sb.Append(',');
            string key = string.IsNullOrWhiteSpace(fieldKeys[i]) ? $"val{i + 1}" : fieldKeys[i].Trim();
            string encodedKey = JsonEncodedText.Encode(key).ToString();
            sb.Append($"\"{encodedKey}\":{{val{i + 1}}}");
            needComma = true;
        }

        if (wrapValues)
        {
            sb.Append('}');
        }

        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// Attempts to reverse-parse a flat JSON payload template back into structured Field Builder entries
    /// using the slot's <paramref name="tagIndices"/> array. Returns <c>false</c> for nested or custom templates.
    /// </summary>
    public static bool TryParseToFields(
        string? template,
        IReadOnlyList<ushort> tagIndices,
        out ParsedTemplateFieldsResult? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(template) || tagIndices == null)
        {
            return false;
        }

        string normalized = UnquotedTsRegex().Replace(template.Trim(), $":\"{TsSentinel}\"");
        normalized = UnquotedValRegex().Replace(normalized, $":\"{ValSentinelPrefix}$1__\"");

        try
        {
            using var doc = JsonDocument.Parse(normalized);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            bool includeDevice = false;
            bool includeTimestamp = false;
            bool wrapValues = false;
            var fields = new List<ParsedTemplateField>();

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "device", StringComparison.Ordinal) &&
                    prop.Value.ValueKind == JsonValueKind.String &&
                    string.Equals(prop.Value.GetString(), "{device}", StringComparison.Ordinal))
                {
                    includeDevice = true;
                    continue;
                }

                if (string.Equals(prop.Name, "ts", StringComparison.Ordinal) &&
                    prop.Value.ValueKind == JsonValueKind.String &&
                    string.Equals(prop.Value.GetString(), TsSentinel, StringComparison.Ordinal))
                {
                    includeTimestamp = true;
                    continue;
                }

                if (string.Equals(prop.Name, "values", StringComparison.Ordinal) &&
                    prop.Value.ValueKind == JsonValueKind.Object &&
                    !wrapValues)
                {
                    wrapValues = true;
                    foreach (var inner in prop.Value.EnumerateObject())
                    {
                        if (!TryReadValField(inner, tagIndices, out var parsedInner))
                        {
                            return false;
                        }
                        fields.Add(parsedInner!);
                    }
                    continue;
                }

                if (wrapValues || !TryReadValField(prop, tagIndices, out var parsedField))
                {
                    return false;
                }

                fields.Add(parsedField!);
            }

            if (fields.Count == 0)
            {
                return false;
            }

            result = new ParsedTemplateFieldsResult(includeDevice, includeTimestamp, wrapValues, fields);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadValField(
        JsonProperty prop,
        IReadOnlyList<ushort> tagIndices,
        out ParsedTemplateField? field)
    {
        field = null;
        if (prop.Value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? rawVal = prop.Value.GetString();
        if (string.IsNullOrEmpty(rawVal))
        {
            return false;
        }

        // Accept both unquoted {valN} (replaced by sentinel) and quoted "{valN}"
        int oneBasedSlot = -1;
        var sentinelMatch = ValSentinelRegex().Match(rawVal);
        if (sentinelMatch.Success && int.TryParse(sentinelMatch.Groups[1].Value, out int parsedSentinel))
        {
            oneBasedSlot = parsedSentinel;
        }
        else if (rawVal.StartsWith("{val", StringComparison.Ordinal) &&
                 rawVal.EndsWith("}", StringComparison.Ordinal) &&
                 int.TryParse(rawVal.AsSpan(4, rawVal.Length - 5), out int parsedBraced))
        {
            oneBasedSlot = parsedBraced;
        }

        if (oneBasedSlot < 1 || oneBasedSlot > tagIndices.Count)
        {
            return false;
        }

        ushort tagIndex = tagIndices[oneBasedSlot - 1];
        if (tagIndex == 0xFFFF)
        {
            return false;
        }

        field = new ParsedTemplateField(prop.Name, tagIndex);
        return true;
    }
}
