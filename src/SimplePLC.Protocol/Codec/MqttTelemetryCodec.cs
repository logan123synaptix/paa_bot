using System;
using System.Collections.Generic;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Codec đóng gói và giải mã các khối MQTT Telemetry Publish theo đặc tả SPLC-SPEC-MQTT-001.
/// Mỗi khối chiếm đúng 288 thanh ghi (576 bytes):
/// - 32 thanh ghi đầu: Header, cờ điều khiển, chu kỳ, ngưỡng biến thiên, mảng Tag IDs và Topic string.
/// - 256 thanh ghi sau: Bộ đệm Custom Template (512 bytes ASCII).
/// </summary>
public static class MqttTelemetryCodec
{
    /// <summary>
    /// Mã hóa một MqttTelemetryConfigDto thành 288 thanh ghi Modbus vào Span đích.
    /// </summary>
    public static void EncodeBlock(MqttTelemetryConfigDto config, Span<ushort> destination)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (destination.Length < ModbusRegisterMap.MqttRegistersPerBlock)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.MqttRegistersPerBlock} registers.", nameof(destination));

        destination.Slice(0, ModbusRegisterMap.MqttRegistersPerBlock).Fill(0);

        // 1. Phân tích chế độ PublishMode (0=Event, 1=COV, 2=Periodic)
        ushort pubMode = 0;
        if (string.Equals(config.PublishMode, "COV", StringComparison.OrdinalIgnoreCase))
        {
            pubMode = 1;
        }
        else if (string.Equals(config.PublishMode, "Cyclic", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(config.PublishMode, "Periodic", StringComparison.OrdinalIgnoreCase))
        {
            pubMode = 2;
        }

        // 2. Phân tích chế độ PayloadMode (0=JSON, 1=Raw, 2=Custom)
        ushort payloadMode = 0;
        if (string.Equals(config.PayloadMode, "Raw", StringComparison.OrdinalIgnoreCase))
        {
            payloadMode = 1;
        }
        else if (string.Equals(config.PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            payloadMode = 2;
        }

        // 3. Đóng gói CONTROL_FLAGS (Offset +0)
        ushort control = ModbusRegisterMap.MqttControlBitEnabled;
        control |= (ushort)((pubMode << ModbusRegisterMap.MqttControlModeShift) & ModbusRegisterMap.MqttControlModeMask);
        control |= (ushort)(((config.Qos & 0x03) << ModbusRegisterMap.MqttControlQosShift) & ModbusRegisterMap.MqttControlQosMask);
        if (config.Retain)
        {
            control |= ModbusRegisterMap.MqttControlBitRetain;
        }
        control |= (ushort)((payloadMode << ModbusRegisterMap.MqttControlPayloadModeShift) & ModbusRegisterMap.MqttControlPayloadModeMask);

        destination[0] = control;

        // Offset +1: EN_TAG_INDEX
        destination[1] = config.EnTagIndex ?? 0xFFFF;

        // Offset +2..+3: INTERVAL_MS (uint32)
        RegisterCodec.EncodeUInt32(config.IntervalMs, destination.Slice(2, 2));

        // Offset +4..+5: DEADBAND (float32)
        EncodeFloat((float)config.Deadband, destination.Slice(4, 2));

        // Offset +6..+14: TAG_COUNT & TAG_INDICES[8]
        var fields = config.Fields ?? new List<MqttPayloadFieldDto>();
        ushort tagCount = (ushort)Math.Clamp(fields.Count > 0 ? fields.Count : (config.DataTagIndex.HasValue ? 1 : 0), 0, ModbusRegisterMap.MqttMaxTagsPerBlock);
        destination[6] = tagCount;

        for (int i = 0; i < ModbusRegisterMap.MqttMaxTagsPerBlock; i++)
        {
            if (i < fields.Count)
            {
                destination[7 + i] = fields[i].TagIndex;
            }
            else if (i == 0 && config.DataTagIndex.HasValue)
            {
                destination[7 + i] = config.DataTagIndex.Value;
            }
            else
            {
                destination[7 + i] = 0xFFFF;
            }
        }

        // Offset +15: DONE_TAG_INDEX & Offset +16: ERR_TAG_INDEX (0xFFFF = không dùng)
        destination[ModbusRegisterMap.MqttPubDoneTagOffset] = config.DoneTagIndex ?? ModbusRegisterMap.TagIndexNone;
        destination[ModbusRegisterMap.MqttPubErrTagOffset] = config.ErrTagIndex ?? ModbusRegisterMap.TagIndexNone;

        // Offset +32..+63: TOPIC_STRING (64 bytes ASCII = 32 thanh ghi)
        EncodePackedAscii(
            config.Topic,
            destination.Slice(ModbusRegisterMap.MqttPubTopicOffsetRegisters, ModbusRegisterMap.MqttPubTopicRegisters),
            ModbusRegisterMap.MqttPubTopicMaxChars);

        // Offset +64..+319: CUSTOM_TEMPLATE (512 bytes ASCII = 256 thanh ghi)
        if (payloadMode == 2 && !string.IsNullOrEmpty(config.CustomTemplate))
        {
            EncodePackedAscii(
                config.CustomTemplate,
                destination.Slice(ModbusRegisterMap.MqttHeaderRegisters, ModbusRegisterMap.MqttTemplateRegisters),
                ModbusRegisterMap.MqttTemplateMaxChars);
        }
    }

    /// <summary>
    /// Giải mã 288 thanh ghi Modbus thành MqttTelemetryConfigDto.
    /// </summary>
    public static MqttTelemetryConfigDto DecodeBlock(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.MqttRegistersPerBlock)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.MqttRegistersPerBlock} registers.", nameof(source));

        ushort control = source[0];
        ushort pubModeVal = (ushort)((control & ModbusRegisterMap.MqttControlModeMask) >> ModbusRegisterMap.MqttControlModeShift);
        int qosVal = (control & ModbusRegisterMap.MqttControlQosMask) >> ModbusRegisterMap.MqttControlQosShift;
        bool retainVal = (control & ModbusRegisterMap.MqttControlBitRetain) != 0;
        ushort payloadModeVal = (ushort)((control & ModbusRegisterMap.MqttControlPayloadModeMask) >> ModbusRegisterMap.MqttControlPayloadModeShift);

        string pubMode = pubModeVal switch
        {
            1 => "COV",
            2 => "Periodic",
            _ => "Event"
        };

        string payloadMode = payloadModeVal switch
        {
            1 => "Raw",
            2 => "Custom",
            _ => "JSON"
        };

        ushort enTag = source[1];
        uint intervalMs = RegisterCodec.DecodeUInt32(source.Slice(2, 2));
        float deadband = DecodeFloat(source.Slice(4, 2));

        ushort tagCount = Math.Min(source[6], (ushort)ModbusRegisterMap.MqttMaxTagsPerBlock);
        var fields = new List<MqttPayloadFieldDto>(tagCount);
        for (int i = 0; i < tagCount; i++)
        {
            ushort tIdx = source[7 + i];
            if (tIdx != 0xFFFF)
            {
                fields.Add(new MqttPayloadFieldDto
                {
                    Key = $"tag_{tIdx}",
                    TagIndex = tIdx
                });
            }
        }

        string topic = DecodePackedAscii(source.Slice(ModbusRegisterMap.MqttPubTopicOffsetRegisters, ModbusRegisterMap.MqttPubTopicRegisters));
        string customTemplate = payloadModeVal == 2
            ? DecodePackedAscii(source.Slice(ModbusRegisterMap.MqttHeaderRegisters, ModbusRegisterMap.MqttTemplateRegisters))
            : string.Empty;

        ushort doneTag = source[ModbusRegisterMap.MqttPubDoneTagOffset];
        ushort errTag = source[ModbusRegisterMap.MqttPubErrTagOffset];

        return new MqttTelemetryConfigDto
        {
            Topic = topic,
            PublishMode = pubMode,
            Qos = qosVal,
            Retain = retainVal,
            PayloadMode = payloadMode,
            IntervalMs = intervalMs,
            Deadband = deadband,
            EnTagIndex = enTag != 0xFFFF ? enTag : null,
            DataTagIndex = fields.Count > 0 ? fields[0].TagIndex : null,
            DoneTagIndex = doneTag != 0xFFFF ? doneTag : null,
            ErrTagIndex = errTag != 0xFFFF ? errTag : null,
            Fields = fields,
            CustomTemplate = customTemplate
        };
    }

    /// <summary>
    /// Mã hóa chuỗi ASCII thành các thanh ghi 16-bit Big-Endian (2 ký tự / thanh ghi).
    /// </summary>
    public static void EncodePackedAscii(string? text, Span<ushort> destination, int maxChars)
    {
        destination.Fill(0);
        if (string.IsNullOrEmpty(text)) return;

        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
        int maxCapacity = Math.Min(maxChars, destination.Length * 2);
        int len = Math.Min(bytes.Length, maxCapacity);
        int regCount = destination.Length;

        for (int i = 0; i < len; i += 2)
        {
            int regIdx = i / 2;
            if (regIdx >= regCount) break;

            byte high = bytes[i];
            byte low = (i + 1 < len) ? bytes[i + 1] : (byte)0;
            destination[regIdx] = (ushort)((high << 8) | low);
        }
    }

    /// <summary>
    /// Extracts the Outbound <c>BlockKind</c> discriminator from <c>ControlFlags</c> (+0, Bits 8..10).
    /// </summary>
    /// <param name="controlFlags">Raw 16-bit ControlFlags register at slot offset +0.</param>
    /// <returns>BlockKind value (0 = MQTT_PUB, 1 = HTTP_CLIENT).</returns>
    public static int ReadOutboundBlockKind(ushort controlFlags)
        => (controlFlags & ModbusRegisterMap.OutboundBlockKindMask) >> ModbusRegisterMap.OutboundBlockKindShift;

    /// <summary>
    /// Encodes an <see cref="HttpClientSlotConfigDto"/> into an Outbound slot (<c>BlockKind = 1</c>)
    /// using the unified MQTT Pub layout (URL + 8 TagIndices + 512-char CustomTemplate).
    /// </summary>
    public static void EncodeHttpBlock(
        HttpClientSlotConfigDto config,
        Span<ushort> destination,
        int? strideRegisters = null,
        int? httpBodyMaxChars = null,
        int? httpUrlMaxChars = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        int stride = strideRegisters ?? ModbusRegisterMap.MqttRegistersPerBlock;
        if (destination.Length < stride)
            throw new ArgumentException($"Destination span must be at least {stride} registers.", nameof(destination));

        destination.Slice(0, stride).Fill(0);

        const int urlOffset = 20;
        int templateOffset = ModbusRegisterMap.MqttHeaderRegisters; // +64
        int templateRegs = Math.Max(0, stride - templateOffset);
        int bodyMaxChars = httpBodyMaxChars ?? Math.Min(ModbusRegisterMap.MqttTemplateMaxChars, templateRegs * 2);
        int urlMaxChars = httpUrlMaxChars ?? 87;
        int urlRegs = Math.Min(templateOffset - urlOffset, (urlMaxChars + 2) / 2);

        // Firmware V3 HTTP Client strictly accepts PayloadMode = 2 (Custom) at bits 4..5; codes 0 & 1 are rejected with error 6.
        const ushort wirePayloadMode = 2;

        ushort flags = (ushort)(
            (config.Enabled ? 0x0001 : 0x0000)
            | (((int)config.Method & 0x03) << 1)
            | (((int)config.TriggerMode & 0x01) << 3)
            | ((wirePayloadMode & 0x03) << 4)
            | (config.UseMtls ? 0x0040 : 0x0000)
            | ((config.CaSource & 0x01) << 7)
            | ((ModbusRegisterMap.OutboundBlockKindHttpClient << ModbusRegisterMap.OutboundBlockKindShift) & ModbusRegisterMap.OutboundBlockKindMask));

        destination[0] = flags;
        destination[1] = config.TrigTagIndex ?? 0xFFFF;
        destination[2] = config.PeriodicIntervalSec;
        destination[3] = config.TimeoutSec;
        destination[4] = config.BusyTagIndex ?? 0xFFFF;
        destination[5] = config.StatusCodeTagIndex ?? 0xFFFF;

        int tagCount = Math.Clamp(
            config.Fields.Count > 0 ? config.Fields.Count : (config.DataTagIndex.HasValue ? 1 : 0),
            0,
            ModbusRegisterMap.MqttMaxTagsPerBlock);
        destination[6] = (ushort)tagCount;

        for (int i = 0; i < ModbusRegisterMap.MqttMaxTagsPerBlock; i++)
        {
            if (i < config.Fields.Count)
                destination[7 + i] = config.Fields[i].TagIndex;
            else if (i == 0 && config.DataTagIndex.HasValue)
                destination[7 + i] = config.DataTagIndex.Value;
            else
                destination[7 + i] = ModbusRegisterMap.TagIndexNone;
        }

        destination[ModbusRegisterMap.MqttPubDoneTagOffset] = config.DoneTagIndex ?? 0xFFFF;
        destination[ModbusRegisterMap.MqttPubErrTagOffset] = config.ErrorTagIndex ?? 0xFFFF;
        destination[17] = 0; // tag_decimals (matching MQTT_PUB; reserved 0)

        EncodePackedAscii(config.Url?.Trim() ?? string.Empty, destination.Slice(urlOffset, urlRegs), urlMaxChars);
        EncodePackedAscii(config.CustomTemplate, destination.Slice(templateOffset, templateRegs), bodyMaxChars);
    }

    /// <summary>
    /// Encodes an HTTP slot's Custom Headers into the dedicated HTTP Headers register window (0x3900..0x3BFF).
    /// Omits default <c>Content-Type: application/json</c> so Firmware auto-adds it, preserving 95 chars for other headers.
    /// </summary>
    public static void EncodeHttpHeadersWindow(string? headers, Span<ushort> destination, int maxChars = 95)
    {
        destination.Fill(0);
        if (string.IsNullOrWhiteSpace(headers))
            return;

        var keptLines = new List<string>();
        foreach (string rawLine in headers.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
            {
                string ctVal = line.Substring("Content-Type:".Length).Trim();
                if (string.Equals(ctVal, "application/json", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            keptLines.Add(line);
        }

        if (keptLines.Count > 0)
        {
            EncodePackedAscii(string.Join("\n", keptLines), destination, maxChars);
        }
    }

    /// <summary>
    /// Decodes an HTTP slot's Custom Headers from the dedicated HTTP Headers register window (0x3900..0x3BFF).
    /// Restores <c>Content-Type: application/json</c> when no <c>Content-Type:</c> line is present on wire.
    /// </summary>
    public static string DecodeHttpHeadersWindow(ReadOnlySpan<ushort> source)
    {
        string decoded = DecodePackedAscii(source).Trim();
        if (string.IsNullOrEmpty(decoded))
            return "Content-Type: application/json";

        bool hasContentType = false;
        foreach (string rawLine in decoded.Replace("\r\n", "\n").Split('\n'))
        {
            if (rawLine.TrimStart().StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase))
            {
                hasContentType = true;
                break;
            }
        }

        return hasContentType
            ? decoded
            : $"Content-Type: application/json\n{decoded}";
    }

    /// <summary>
    /// Decodes an Outbound slot (<c>BlockKind = 1</c>) into an <see cref="HttpClientSlotConfigDto"/>.
    /// </summary>
    public static HttpClientSlotConfigDto DecodeHttpBlock(ReadOnlySpan<ushort> source, byte blockIndex = 0, int? strideRegisters = null)
    {
        int stride = strideRegisters ?? ModbusRegisterMap.MqttRegistersPerBlock;
        if (source.Length < stride)
            throw new ArgumentException($"Source span must be at least {stride} registers.", nameof(source));

        int templateOffset = ModbusRegisterMap.MqttHeaderRegisters; // +64
        int templateRegs = Math.Max(0, stride - templateOffset);

        ushort flags = source[0];
        bool enabled = (flags & 0x0001) != 0;
        var method = (SimplePLC.Protocol.Enums.DtuHttpMethod)((flags >> 1) & 0x03);
        var triggerMode = (SimplePLC.Protocol.Enums.DtuHttpTriggerMode)((flags >> 3) & 0x01);
        ushort wirePayloadMode = (ushort)((flags >> 4) & 0x03);
        var payloadMode = wirePayloadMode switch
        {
            1 => SimplePLC.Protocol.Enums.DtuPayloadMode.Raw,
            2 => SimplePLC.Protocol.Enums.DtuPayloadMode.Custom,
            _ => SimplePLC.Protocol.Enums.DtuPayloadMode.Standard
        };
        bool useMtls = (flags & 0x0040) != 0;
        byte caSource = (byte)((flags >> 7) & 0x01);

        static ushort? OptionalTag(ReadOnlySpan<ushort> regs, int offset) => regs[offset] != 0xFFFF ? regs[offset] : null;

        int tagCount = Math.Min((int)source[6], ModbusRegisterMap.MqttMaxTagsPerBlock);
        var fields = new List<HttpClientFieldSlotDto>(tagCount);
        for (int i = 0; i < tagCount; i++)
        {
            ushort tagIdx = source[7 + i];
            if (tagIdx != ModbusRegisterMap.TagIndexNone)
            {
                fields.Add(new HttpClientFieldSlotDto($"tag_{tagIdx}", string.Empty, tagIdx));
            }
        }

        // +17 is tag_decimals (always 0 in V3); derive legacy DataTagIndex from fields[0] if present.
        ushort? dataTag = fields.Count > 0 ? fields[0].TagIndex : null;

        if (method != SimplePLC.Protocol.Enums.DtuHttpMethod.Post && method != SimplePLC.Protocol.Enums.DtuHttpMethod.Put)
            method = SimplePLC.Protocol.Enums.DtuHttpMethod.Post;

        return new HttpClientSlotConfigDto
        {
            BlockIndex = blockIndex,
            Enabled = enabled,
            Method = method,
            TriggerMode = triggerMode,
            PayloadMode = payloadMode,
            UseMtls = useMtls,
            CaSource = caSource,
            TrigTagIndex = OptionalTag(source, 1),
            PeriodicIntervalSec = source[2],
            TimeoutSec = source[3],
            BusyTagIndex = OptionalTag(source, 4),
            StatusCodeTagIndex = OptionalTag(source, 5),
            DoneTagIndex = OptionalTag(source, ModbusRegisterMap.MqttPubDoneTagOffset),
            ErrorTagIndex = OptionalTag(source, ModbusRegisterMap.MqttPubErrTagOffset),
            DataTagIndex = dataTag,
            Url = DecodePackedAscii(source.Slice(20, 44)),
            CustomHeaders = string.Empty,
            CustomTemplate = DecodePackedAscii(source.Slice(templateOffset, templateRegs)),
            Fields = fields
        };
    }

    /// <summary>
    /// Giải mã các thanh ghi 16-bit Big-Endian thành chuỗi ASCII.
    /// </summary>
    public static string DecodePackedAscii(ReadOnlySpan<ushort> source)
    {
        var bytes = new List<byte>(source.Length * 2);
        foreach (var reg in source)
        {
            byte high = (byte)(reg >> 8);
            byte low = (byte)(reg & 0xFF);
            if (high == 0) break;
            bytes.Add(high);
            if (low == 0) break;
            bytes.Add(low);
        }
        return System.Text.Encoding.ASCII.GetString(bytes.ToArray());
    }

    /// <summary>
    /// Mã hóa Float32 IEEE 754 thành 2 thanh ghi (High Word -> Low Word).
    /// </summary>
    public static void EncodeFloat(float value, Span<ushort> destination)
    {
        uint bits = BitConverter.SingleToUInt32Bits(value);
        destination[0] = (ushort)(bits >> 16);
        destination[1] = (ushort)(bits & 0xFFFF);
    }

    /// <summary>
    /// Giải mã 2 thanh ghi thành Float32 IEEE 754.
    /// </summary>
    public static float DecodeFloat(ReadOnlySpan<ushort> source)
    {
        uint bits = ((uint)source[0] << 16) | source[1];
        return BitConverter.UInt32BitsToSingle(bits);
    }
}
