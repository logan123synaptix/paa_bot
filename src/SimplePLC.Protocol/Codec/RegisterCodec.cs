using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Protocol.Codec;

/// <summary>
/// Thư viện giải mã / đóng gói thanh ghi Modbus chuẩn theo Data Contract V1.7.
/// Tuân thủ nguyên tắc:
/// - R3: Khế ước wire cố định 16 thanh ghi (32 bytes) cho mỗi RuleRecord.
/// - R4: Codec tường minh, không dùng memory marshal/cast trực tiếp.
/// - R8: Reserved registers luôn ghi 0x0000; receiver bỏ qua.
/// - Zero memory allocation khi dùng Span.
/// </summary>
public static class RegisterCodec
{
    // ==========================================
    // 1. RULE RECORD CODEC (32 BYTES = 16 REGISTERS)
    // ==========================================

    /// <summary>
    /// Mã hóa một RuleRecordDto thành 16 thanh ghi Modbus vào Span đích.
    /// </summary>
    public static void EncodeRuleRecord(RuleRecordDto rule, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.RegistersPerRule)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.RegistersPerRule} registers.", nameof(destination));

        // +0..+1: threshold_lo (int32_t, High Word -> Low Word)
        EncodeInt32(rule.ThresholdLo, destination.Slice(0, 2));

        // +2..+3: threshold_hi (int32_t, High Word -> Low Word)
        EncodeInt32(rule.ThresholdHi, destination.Slice(2, 2));

        // +4..+5: for_ms (uint32_t, High Word -> Low Word)
        EncodeUInt32(rule.ForMs, destination.Slice(4, 2));

        // +6..+7: action_param (int32_t, High Word -> Low Word)
        EncodeInt32(rule.ActionParam, destination.Slice(6, 2));

        // +8: trigger_tag (uint16_t)
        destination[8] = rule.TriggerTag;

        // +9: action_tag (uint16_t)
        destination[9] = rule.ActionTag;

        // +10: guard_tag (uint16_t: bit 0..14 index, bit 15 NEGATE)
        destination[10] = rule.GuardTag;

        // +11: enabled / trigger_type (2 x uint8_t: High byte = enabled, Low byte = trigger_type)
        byte enabledByte = rule.Enabled ? (byte)1 : (byte)0;
        byte triggerTypeByte = (byte)rule.TriggerType;
        destination[11] = PackBytes(enabledByte, triggerTypeByte);

        // +12: compare_op / action_type (2 x uint8_t: High byte = compare_op, Low byte = action_type)
        byte compareOpByte = (byte)rule.CompareOp;
        byte actionTypeByte = (byte)rule.ActionType;
        destination[12] = PackBytes(compareOpByte, actionTypeByte);

        // +13: flags / reserved_byte (High byte = flags, Low byte = 0)
        destination[13] = PackBytes(rule.Flags, 0);

        // +14..+15: aux_param (int32_t / float32_t, High Word -> Low Word)
        EncodeInt32(rule.AuxParam, destination.Slice(14, 2));
    }

    /// <summary>
    /// Giải mã 16 thanh ghi Modbus thành RuleRecordDto.
    /// </summary>
    public static RuleRecordDto DecodeRuleRecord(ReadOnlySpan<ushort> source)
    {
        var dto = new RuleRecordDto();
        DecodeRuleRecordInto(source, dto);
        return dto;
    }

    /// <summary>
    /// Giải mã 16 thanh ghi Modbus trực tiếp vào một thể hiện <see cref="RuleRecordDto"/> tái sử dụng (zero heap allocation).
    /// </summary>
    /// <param name="source">Span nguồn chứa ít nhất 16 thanh ghi Modbus.</param>
    /// <param name="target">Đối tượng DTO đích để ghi đè các trường đã giải mã.</param>
    public static void DecodeRuleRecordInto(ReadOnlySpan<ushort> source, RuleRecordDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (source.Length < ModbusRegisterMap.RegistersPerRule)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.RegistersPerRule} registers.", nameof(source));

        UnpackBytes(source[11], out byte enabledByte, out byte triggerTypeByte);
        UnpackBytes(source[12], out byte compareOpByte, out byte actionTypeByte);
        UnpackBytes(source[13], out byte flagsByte, out _);

        target.ThresholdLo = DecodeInt32(source.Slice(0, 2));
        target.ThresholdHi = DecodeInt32(source.Slice(2, 2));
        target.ForMs = DecodeUInt32(source.Slice(4, 2));
        target.ActionParam = DecodeInt32(source.Slice(6, 2));
        target.TriggerTag = source[8];
        target.ActionTag = source[9];
        target.GuardTag = source[10];
        target.Enabled = enabledByte != 0;
        target.TriggerType = (SPLC_TriggerType)triggerTypeByte;
        target.CompareOp = (SPLC_CompareOp)compareOpByte;
        target.ActionType = (SPLC_ActionType)actionTypeByte;
        target.Flags = flagsByte;
        target.AuxParam = DecodeInt32(source.Slice(14, 2));
    }

    /// <summary>
    /// Mã hóa danh sách RuleRecordDto thành mảng thanh ghi liên tiếp.
    /// </summary>
    public static void EncodeRuleRecords(ReadOnlySpan<RuleRecordDto> rules, Span<ushort> destination)
    {
        int requiredLength = rules.Length * ModbusRegisterMap.RegistersPerRule;
        if (destination.Length < requiredLength)
            throw new ArgumentException($"Destination span requires {requiredLength} registers, but got {destination.Length}.", nameof(destination));

        for (int i = 0; i < rules.Length; i++)
        {
            EncodeRuleRecord(rules[i], destination.Slice(i * ModbusRegisterMap.RegistersPerRule, ModbusRegisterMap.RegistersPerRule));
        }
    }

    /// <summary>
    /// Giải mã mảng thanh ghi Modbus thành mảng RuleRecordDto.
    /// </summary>
    public static RuleRecordDto[] DecodeRuleRecords(ReadOnlySpan<ushort> source, int count)
    {
        int requiredLength = count * ModbusRegisterMap.RegistersPerRule;
        if (source.Length < requiredLength)
            throw new ArgumentException($"Source span requires {requiredLength} registers, but got {source.Length}.", nameof(source));

        var result = new RuleRecordDto[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = DecodeRuleRecord(source.Slice(i * ModbusRegisterMap.RegistersPerRule, ModbusRegisterMap.RegistersPerRule));
        }
        return result;
    }

    // ==========================================
    // 2. DEVICE DESCRIPTOR CODEC (10 REGISTERS)
    // ==========================================

    public static DeviceDescriptorDto DecodeDeviceDescriptor(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.DeviceDescriptorLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DeviceDescriptorLength} registers.", nameof(source));

        return new DeviceDescriptorDto
        {
            DeviceClass = (SPLC_DeviceClass)source[0],
            DeviceVariant = source[1],
            HwVersionMajor = source[2],
            HwVersionMinor = source[3],
            HwVersionPatch = source[4],
            FwVersionMajor = source[5],
            FwVersionMinor = source[6],
            FwVersionPatch = source[7],
            ProtocolVersion = source[8],
            RuleFormatVersion = source[9]
        };
    }

    public static void EncodeDeviceDescriptor(DeviceDescriptorDto descriptor, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.DeviceDescriptorLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DeviceDescriptorLength} registers.", nameof(destination));

        destination[0] = (ushort)descriptor.DeviceClass;
        destination[1] = descriptor.DeviceVariant;
        destination[2] = descriptor.HwVersionMajor;
        destination[3] = descriptor.HwVersionMinor;
        destination[4] = descriptor.HwVersionPatch;
        destination[5] = descriptor.FwVersionMajor;
        destination[6] = descriptor.FwVersionMinor;
        destination[7] = descriptor.FwVersionPatch;
        destination[8] = descriptor.ProtocolVersion;
        destination[9] = descriptor.RuleFormatVersion;
    }

    // ==========================================
    // 2.1 DEVICE RESOURCE INFO CODEC (10 REGISTERS - CONTRACT V1.9)
    // ==========================================

    public static DeviceResourceInfoDto DecodeDeviceResourceInfo(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.DeviceResourceInfoLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DeviceResourceInfoLength} registers.", nameof(source));

        return new DeviceResourceInfoDto
        {
            WireProfile = source[0],
            MaxRules = source[1],
            RuntimeTagCount = source[2],
            DigitalInputCount = source[3],
            DigitalOutputCount = source[4],
            AnalogInputCount = source[5],
            VirtualFlagCount = source[6],
            VirtualRegisterCount = source[7],
            RetentiveRegisterCount = source[8],
            CounterCount = source[9]
        };
    }

    public static ushort[] EncodeDeviceResourceInfo(DeviceResourceInfoDto info)
    {
        var result = new ushort[ModbusRegisterMap.DeviceResourceInfoLength];
        EncodeDeviceResourceInfo(info, result);
        return result;
    }

    public static void EncodeDeviceResourceInfo(DeviceResourceInfoDto info, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.DeviceResourceInfoLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DeviceResourceInfoLength} registers.", nameof(destination));

        destination[0] = info.WireProfile;
        destination[1] = info.MaxRules;
        destination[2] = info.RuntimeTagCount;
        destination[3] = info.DigitalInputCount;
        destination[4] = info.DigitalOutputCount;
        destination[5] = info.AnalogInputCount;
        destination[6] = info.VirtualFlagCount;
        destination[7] = info.VirtualRegisterCount;
        destination[8] = info.RetentiveRegisterCount;
        destination[9] = info.CounterCount;
    }

    // ==========================================
    // 3. DEVICE HEALTH CODEC (10 REGISTERS)
    // ==========================================

    public static DeviceHealthDto DecodeDeviceHealth(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.DeviceHealthLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.DeviceHealthLength} registers.", nameof(source));

        return new DeviceHealthDto
        {
            UptimeSeconds = DecodeUInt32(source.Slice(0, 2)),
            ResetReason = (SPLC_ResetReason)source[2],
            HealthFlags = (SPLC_HealthFlags)source[3],
            CpuLoadPercent = source[4],
            RamUsagePercent = source[5],
            ScanTimeMs = DecodeUInt32(source.Slice(6, 2)),
            MaxScanTimeMs = DecodeUInt32(source.Slice(8, 2))
        };
    }

    public static void EncodeDeviceHealth(DeviceHealthDto health, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.DeviceHealthLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.DeviceHealthLength} registers.", nameof(destination));

        EncodeUInt32(health.UptimeSeconds, destination.Slice(0, 2));
        destination[2] = (ushort)health.ResetReason;
        destination[3] = (ushort)health.HealthFlags;
        destination[4] = health.CpuLoadPercent;
        destination[5] = health.RamUsagePercent;
        EncodeUInt32(health.ScanTimeMs, destination.Slice(6, 2));
        EncodeUInt32(health.MaxScanTimeMs, destination.Slice(8, 2));
    }

    // ==========================================
    // 3.1 HARDWARE CAPABILITIES CODEC (2 REGISTERS / 32-BIT UINT)
    // ==========================================

    /// <summary>
    /// Giải mã 2 thanh ghi Modbus tại 0x0A08 thành SPLC_HardwareCapabilities (Big-Endian uint32).
    /// </summary>
    public static SPLC_HardwareCapabilities DecodeHardwareCapabilities(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.HardwareCapabilitiesLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.HardwareCapabilitiesLength} registers.", nameof(source));

        return (SPLC_HardwareCapabilities)DecodeUInt32(source);
    }

    /// <summary>
    /// Mã hóa SPLC_HardwareCapabilities thành 2 thanh ghi Modbus (Big-Endian uint32).
    /// </summary>
    public static void EncodeHardwareCapabilities(SPLC_HardwareCapabilities capabilities, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.HardwareCapabilitiesLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.HardwareCapabilitiesLength} registers.", nameof(destination));

        EncodeUInt32((uint)capabilities, destination);
    }

    // ==========================================
    // 4. RUNTIME TAG CODEC (2 REGISTERS / INT32)
    // ==========================================

    public static int DecodeRuntimeTagValue(ReadOnlySpan<ushort> source)
    {
        return DecodeInt32(source);
    }

    public static void EncodeRuntimeTagValue(int value, Span<ushort> destination)
    {
        EncodeInt32(value, destination);
    }

    // ==========================================
    // 5. HELPER NGUYÊN THỦY (BIG-ENDIAN 32-BIT & PACKING)
    // ==========================================

    /// <summary>
    /// Đóng gói 2 byte vào 1 register: High Byte trước, Low Byte sau.
    /// Ví dụ: high=0x01, low=0x02 -> 0x0102.
    /// </summary>
    public static ushort PackBytes(byte highByte, byte lowByte)
    {
        return (ushort)((highByte << 8) | lowByte);
    }

    /// <summary>
    /// Mở gói 1 register thành 2 byte: High Byte và Low Byte.
    /// </summary>
    public static void UnpackBytes(ushort register, out byte highByte, out byte lowByte)
    {
        highByte = (byte)(register >> 8);
        lowByte = (byte)(register & 0xFF);
    }

    /// <summary>
    /// Mã hóa int32 thành 2 thanh ghi theo thứ tự High Word trước, Low Word sau.
    /// Ví dụ: 0x12345678 -> dest[0]=0x1234, dest[1]=0x5678.
    /// </summary>
    public static void EncodeInt32(int value, Span<ushort> destination)
    {
        uint u = (uint)value;
        destination[0] = (ushort)(u >> 16);
        destination[1] = (ushort)(u & 0xFFFF);
    }

    /// <summary>
    /// Giải mã 2 thanh ghi Modbus thành int32 theo thứ tự High Word trước, Low Word sau.
    /// </summary>
    public static int DecodeInt32(ReadOnlySpan<ushort> source)
    {
        uint u = ((uint)source[0] << 16) | source[1];
        return (int)u;
    }

    /// <summary>
    /// Mã hóa uint32 thành 2 thanh ghi theo thứ tự High Word trước, Low Word sau.
    /// </summary>
    public static void EncodeUInt32(uint value, Span<ushort> destination)
    {
        destination[0] = (ushort)(value >> 16);
        destination[1] = (ushort)(value & 0xFFFF);
    }

    /// <summary>
    /// Giải mã 2 thanh ghi Modbus thành uint32 theo thứ tự High Word trước, Low Word sau.
    /// </summary>
    public static uint DecodeUInt32(ReadOnlySpan<ushort> source)
    {
        return ((uint)source[0] << 16) | source[1];
    }

    /// <summary>
    /// Mã hóa số thực float IEEE-754 thành 2 thanh ghi Modbus theo thứ tự High Word trước, Low Word sau.
    /// </summary>
    public static void EncodeFloat(float value, Span<ushort> destination)
    {
        int bits = BitConverter.SingleToInt32Bits(value);
        EncodeInt32(bits, destination);
    }

    /// <summary>
    /// Giải mã 2 thanh ghi Modbus thành số thực float IEEE-754 theo thứ tự High Word trước, Low Word sau.
    /// </summary>
    public static float DecodeFloat(ReadOnlySpan<ushort> source)
    {
        int bits = DecodeInt32(source);
        return BitConverter.Int32BitsToSingle(bits);
    }

    // ==========================================
    // 7. RTC CLOCK CODEC (8 BYTES = 4 REGISTERS)
    // ==========================================

    /// <summary>
    /// Mã hóa RtcClockDto thành 4 thanh ghi Modbus vào Span đích.
    /// [0..1] = EpochUtcSeconds (uint32)
    /// [2]    = TimezoneOffsetMinutes (int16)
    /// [3]    = Status Flags (uint16)
    /// </summary>
    public static void EncodeRtcClock(RtcClockDto rtc, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.RtcClockLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.RtcClockLength} registers.", nameof(destination));

        EncodeUInt32(rtc.EpochUtcSeconds, destination.Slice(0, 2));
        destination[2] = (ushort)(short)rtc.TimezoneOffsetMinutes;

        ushort flags = 0;
        if (rtc.IsSynced) flags |= ModbusRegisterMap.RtcFlagSynced;
        if (rtc.HasHardwareRtc) flags |= ModbusRegisterMap.RtcFlagHwPresent;
        if (rtc.IsBatteryLow) flags |= ModbusRegisterMap.RtcFlagBatteryLow;
        destination[3] = flags;
    }

    /// <summary>
    /// Giải mã 4 thanh ghi Modbus thành RtcClockDto.
    /// </summary>
    public static RtcClockDto DecodeRtcClock(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.RtcClockLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.RtcClockLength} registers.", nameof(source));

        uint epoch = DecodeUInt32(source.Slice(0, 2));
        short tzOffset = (short)source[2];
        ushort flags = source[3];

        return new RtcClockDto
        {
            EpochUtcSeconds = epoch,
            TimezoneOffsetMinutes = tzOffset,
            IsSynced = (flags & ModbusRegisterMap.RtcFlagSynced) != 0,
            HasHardwareRtc = (flags & ModbusRegisterMap.RtcFlagHwPresent) != 0,
            IsBatteryLow = (flags & ModbusRegisterMap.RtcFlagBatteryLow) != 0
        };
    }

    // ==========================================
    // 8. TAG DATA TYPES REGISTRY (64 REGISTERS = 128 BYTES)
    // ==========================================

    /// <summary>
    /// Mã hóa bảng kiểu dữ liệu Tag (128 tags, mỗi tag 1 byte) thành 64 thanh ghi Modbus (0x0080..0x00BF).
    /// Mỗi thanh ghi: High Byte = Tag 2k, Low Byte = Tag 2k + 1.
    /// </summary>
    public static void EncodeTagDataTypes(ReadOnlySpan<byte> tagDataTypes, Span<ushort> destination)
    {
        if (destination.Length < ModbusRegisterMap.TagDataTypesLength)
            throw new ArgumentException($"Destination span must have at least {ModbusRegisterMap.TagDataTypesLength} registers.", nameof(destination));

        destination.Slice(0, ModbusRegisterMap.TagDataTypesLength).Clear();
        int maxTags = Math.Min(tagDataTypes.Length, ModbusRegisterMap.MaxRuntimeTags);

        for (int k = 0; k < ModbusRegisterMap.TagDataTypesLength; k++)
        {
            int idxHigh = k * 2;
            int idxLow = k * 2 + 1;

            byte high = idxHigh < maxTags ? tagDataTypes[idxHigh] : (byte)0;
            byte low = idxLow < maxTags ? tagDataTypes[idxLow] : (byte)0;

            destination[k] = (ushort)((high << 8) | low);
        }
    }

    /// <summary>
    /// Giải mã 64 thanh ghi Modbus (0x0080..0x00BF) thành mảng kiểu dữ liệu cho 128 tags.
    /// </summary>
    public static byte[] DecodeTagDataTypes(ReadOnlySpan<ushort> source)
    {
        if (source.Length < ModbusRegisterMap.TagDataTypesLength)
            throw new ArgumentException($"Source span must have at least {ModbusRegisterMap.TagDataTypesLength} registers.", nameof(source));

        var result = new byte[ModbusRegisterMap.MaxRuntimeTags];
        for (int k = 0; k < ModbusRegisterMap.TagDataTypesLength; k++)
        {
            ushort reg = source[k];
            result[k * 2] = (byte)(reg >> 8);
            result[k * 2 + 1] = (byte)(reg & 0xFF);
        }
        return result;
    }
}
