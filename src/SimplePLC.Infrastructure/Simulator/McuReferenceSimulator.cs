using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Cryptography;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;

namespace SimplePLC.Infrastructure.Simulator;

/// <summary>
/// Trình giả lập vi điều khiển MCU STM32 chuẩn tham chiếu (MCU Reference Simulator).
/// Mô phỏng 100% observable behavior tại ranh giới giao tiếp Modbus RTU / Native USB CDC V1.7:
/// - Phân định ranh giới chặt chẽ giữa Volatile RAM và Non-Volatile Flash.
/// - Kiểm tra tính hợp lệ của địa chỉ và quyền đọc/ghi nghiêm ngặt như firmware NanoModbus.
/// - Máy trạng thái Staging & Atomic Commit với Written Range Tracker hoàn chỉnh.
/// - Phân biệt tường minh giữa Software Reboot (SOFTWARE) và Power Cycle (POWER_ON).
/// - Tách biệt hoàn toàn API giao thức MCU và API điều khiển kiểm thử (SimulatorControl).
/// </summary>
public sealed class McuReferenceSimulator
{
    private readonly WireBlockLayout _wireLayout;
    private readonly BlockProtocolLimits _blockLimits;
    private readonly SimulatorRegisterMemory _memory;
    private readonly SimulatorFlash _flash = new();
    private readonly SimulatorClock _clock = new();
    private readonly RuntimeTagGenerator _tagGenerator;
    private readonly SimulatorFaultProfile _faults = new();

    private readonly bool[] _stagingRegistersWritten = new bool[ModbusRegisterMap.StagingRuleTableMaxLength];
    private ushort _stagedRuleCount = 0;
    private ushort _activeVersion = 0;
    private bool _hasCommittedCurrentStaging = false;

    private SPLC_ResetReason _resetReason = SPLC_ResetReason.POWER_ON;
    private int _writeTransactionCount = 0;
    private readonly ushort _wireProfile;

    private readonly bool[] _prevCounterCu = new bool[ModbusRegisterMap.FbMaxCounters];
    private readonly bool[] _prevCounterCd = new bool[ModbusRegisterMap.FbMaxCounters];
    private readonly bool[] _prevCounterR = new bool[ModbusRegisterMap.FbMaxCounters];
    private readonly bool[] _prevTimerIn = new bool[ModbusRegisterMap.FbMaxTimers];

    private uint _epochUtcSeconds = 0;
    private short _tzOffsetMinutes = 420; // default UTC+7
    private bool _rtcSynced = false;
    private bool _hasHardwareRtc = false;
    private bool _batteryLow = false;
    private uint _rtcAccumulatorMs = 0;
    private ulong _totalScanPasses = 0;
    private ulong _totalElapsedMs = 0;
    private readonly int[] _lastTriggeredMinute = new int[ModbusRegisterMap.MaxRules];
    private readonly int[] _prevTagValues = new int[ModbusRegisterMap.MaxRuntimeTags];
    private readonly uint[] _ruleDwellElapsedMs = new uint[ModbusRegisterMap.MaxRules];
    private readonly uint[] _ruleIntervalElapsedMs = new uint[ModbusRegisterMap.MaxRules];

    private readonly List<byte> _stagedCertBuffer = new();
    private byte _stagedCertType = 0;

    private ulong _lastModbusRequestTickMs = 0;
    private uint _modbusWatchdogTimeoutMs = 3000;
    private bool _hasReceivedFirstModbusRequest = false;
    private bool _isMqttConnected = false;
    private ushort _healthFlags = (ushort)SPLC_HealthFlags.NONE;
    private ulong _mathFaultTimestampMs = 0;

    private ulong _dtuTcpHeartbeatElapsedMs = 0;
    private ulong _dtuTcpReconnectElapsedMs = 0;
    private bool _dtuTcpConnected = false;
    private bool _dtuTcpRegisteredOnConnect = false;
    private bool _dtuHttpManualTriggerPending = false;
    private bool _dtuTcpManualSendPending = false;
    private string? _dtuTcpManualPayload = null;
    private bool _dtuTcpDonePulseActive = false;
    private int _dtuPrevTcpSendVal = 0;
    private readonly ulong[] _httpSlotElapsedMs;
    private readonly int[] _httpSlotPrevTrigVal;
    private readonly bool[] _httpSlotDonePulseActive;
    private readonly bool[] _httpSlotErrorPulseActive;
    private readonly bool[] _tcpSlotConnected;
    private readonly bool[] _tcpSlotRegisteredOnConnect;
    private readonly bool[] _tcpSlotInitialConnectPending;
    private readonly ulong[] _tcpSlotReconnectElapsedMs;
    private readonly ulong[] _tcpSlotHeartbeatElapsedMs;
    private readonly ulong[] _tcpSlotCyclicElapsedMs;
    private readonly int[] _tcpSlotPrevSendVal;
    private readonly bool[] _tcpSlotDonePulseActive;
    private readonly bool[] _tcpSlotErrorPulseActive;
    private readonly RuleRecordDto _scratchRule = new();
    private readonly FbTimerRecordDto _scratchTimer = new();
    private readonly FbCounterRecordDto _scratchCounter = new();

    /// <summary>
    /// Trình vận chuyển mạng DTU (mặc định <see cref="SimulatedDtuTransport"/>).
    /// </summary>
    public IDtuNetworkTransport DtuTransport { get; set; } = new SimulatedDtuTransport();

    /// <summary>
    /// Đặc tả nội suy tải trọng và ký tự ngắt khung cho phân hệ DTU trong chế độ mô phỏng.
    /// </summary>
    public DtuSimulationPayloadSpec DtuPayloadSpec { get; set; } = new();

    /// <summary>
    /// Tổng số yêu cầu HTTP đã được DTU thực thi.
    /// </summary>
    public uint DtuHttpRequestCount { get; private set; }

    /// <summary>
    /// Mã trạng thái HTTP gần nhất của DTU.
    /// </summary>
    public int DtuHttpLastStatusCode { get; private set; }

    /// <summary>
    /// Tổng số gói tin TCP đã được DTU truyền đi.
    /// </summary>
    public uint DtuTcpSendCount { get; private set; }

    /// <summary>
    /// Cho biết kết nối TCP Client của DTU đang hoạt động hay không.
    /// </summary>
    public bool DtuTcpConnected => _dtuTcpConnected;

    /// <summary>
    /// Thông báo lỗi DTU gần nhất (nếu có).
    /// </summary>
    public string DtuLastError { get; private set; } = string.Empty;

    internal SimulatorRegisterMemory Memory => _memory;

    public bool IsOnline { get; private set; } = true;
    public bool IsRebooting { get; private set; } = false;
    public bool SupportsFloatRules { get; set; } = true;

    /// <summary>
    /// Bề mặt điều khiển kiểm thử độc lập (Test & Simulation Control API).
    /// </summary>
    public SimulatorControl Control { get; }

    public DeviceResourceInfoDto GetResourceInfo()
    {
        if (_faults.OverrideResourceInfo != null)
        {
            return _faults.OverrideResourceInfo;
        }

        Span<ushort> buffer = stackalloc ushort[ModbusRegisterMap.DeviceResourceInfoLength];
        for (int i = 0; i < ModbusRegisterMap.DeviceResourceInfoLength; i++)
        {
            buffer[i] = _memory.InternalRead((ushort)(ModbusRegisterMap.DeviceResourceInfoAddress + i));
        }
        return RegisterCodec.DecodeDeviceResourceInfo(buffer);
    }

    public TagLayoutMap GetTagLayout()
    {
        var res = GetResourceInfo();
        return ModbusRegisterMap.ComputeLayout(
            res.DigitalInputCount,
            res.DigitalOutputCount,
            res.AnalogInputCount,
            res.VirtualFlagCount,
            res.VirtualRegisterCount,
            res.RetentiveRegisterCount,
            res.CounterCount);
    }

    public McuReferenceSimulator(
        ushort wireProfile = ModbusRegisterMap.WireProfileV3,
        WireBlockLayout? wireLayout = null,
        BlockProtocolLimits? blockLimits = null)
    {
        _wireProfile = wireProfile;
        _wireLayout = wireLayout ?? WireBlockLayout.Default;
        _blockLimits = blockLimits ?? BlockProtocolLimits.Default;
        _memory = new SimulatorRegisterMemory(_wireLayout);

        int outboundCap = Math.Max(ModbusRegisterMap.MqttMaxBlocks, _wireLayout.Outbound.Count);
        _httpSlotElapsedMs = new ulong[outboundCap];
        _httpSlotPrevTrigVal = new int[outboundCap];
        _httpSlotDonePulseActive = new bool[outboundCap];
        _httpSlotErrorPulseActive = new bool[outboundCap];

        int tcpCap = Math.Max(ModbusRegisterMap.TcpClientMaxBlocks, _wireLayout.TcpClient.Count);
        _tcpSlotConnected = new bool[tcpCap];
        _tcpSlotRegisteredOnConnect = new bool[tcpCap];
        _tcpSlotInitialConnectPending = new bool[tcpCap];
        _tcpSlotReconnectElapsedMs = new ulong[tcpCap];
        _tcpSlotHeartbeatElapsedMs = new ulong[tcpCap];
        _tcpSlotCyclicElapsedMs = new ulong[tcpCap];
        _tcpSlotPrevSendVal = new int[tcpCap];
        _tcpSlotDonePulseActive = new bool[tcpCap];
        _tcpSlotErrorPulseActive = new bool[tcpCap];

        _tagGenerator = new RuntimeTagGenerator(_memory);
        Control = new SimulatorControl(this, _faults, _flash, _clock, _tagGenerator);

        InitializeHardwareDescriptor();
        InitializeDefaultState();
    }

    private void InitializeHardwareDescriptor()
    {
        // 0x0000 - 0x0009: Bất biến phần cứng vĩnh cửu
        _memory.InternalWrite(0, (ushort)SPLC_DeviceClass.REMOTE_IO);
        _memory.InternalWrite(1, (ushort)SPLC_RemoteIoVariant.VARIANT_RIO_884);
        _memory.InternalWrite(2, 1); // HW Major
        _memory.InternalWrite(3, 0); // HW Minor
        _memory.InternalWrite(4, 0); // HW Patch

        if (_wireProfile >= 2)
        {
            _memory.InternalWrite(5, 2); // FW Major
            _memory.InternalWrite(6, 0); // FW Minor
            _memory.InternalWrite(7, 0); // FW Patch
            _memory.InternalWrite(8, 2); // Protocol Version (V2.0)
            _memory.InternalWrite(9, 7); // Rule Format Version (V2.0 32-byte rules)
        }
        else
        {
            _memory.InternalWrite(5, 1); // FW Major
            _memory.InternalWrite(6, 7); // FW Minor
            _memory.InternalWrite(7, 0); // FW Patch
            _memory.InternalWrite(8, 1); // Protocol Version (v1.7)
            _memory.InternalWrite(9, 1); // Rule Format Version (v1.7)
        }

        // 0x0020 - 0x0029: Device Resource Info (Wire Profile V1 / Contract V1.9)
        var defaultResourceInfo = DeviceResourceInfoDto.CreateRemoteIo8Di8Do4Ai();
        defaultResourceInfo.WireProfile = _wireProfile;
        var resourceRegs = RegisterCodec.EncodeDeviceResourceInfo(defaultResourceInfo);
        for (int i = 0; i < resourceRegs.Length; i++)
        {
            _memory.InternalWrite((ushort)(ModbusRegisterMap.DeviceResourceInfoAddress + i), resourceRegs[i]);
        }

        // 0x0A08 - 0x0A09: HardwareCapabilities (32-bit uint32, Big-Endian)
        if (_wireProfile >= 2)
        {
            var caps = SPLC_HardwareCapabilities.BASE_LOGIC |
                       SPLC_HardwareCapabilities.RETENTIVE |
                       SPLC_HardwareCapabilities.RTC |
                       SPLC_HardwareCapabilities.ETHERNET |
                       SPLC_HardwareCapabilities.WIFI |
                       SPLC_HardwareCapabilities.MQTT_PUB |
                       SPLC_HardwareCapabilities.MQTT_SUB |
                       SPLC_HardwareCapabilities.MQTT_TLS_CERT |
                       SPLC_HardwareCapabilities.MODBUS_MASTER |
                       SPLC_HardwareCapabilities.MODBUS_TCP |
                       SPLC_HardwareCapabilities.FLOAT32 |
                       SPLC_HardwareCapabilities.SD_DATALOG |
                       SPLC_HardwareCapabilities.MODBUS_SLAVE |
                       SPLC_HardwareCapabilities.MATH_ALU |
                       SPLC_HardwareCapabilities.HTTP_CLIENT |
                       SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
                       SPLC_HardwareCapabilities.TCP_CLIENT;
            Span<ushort> capsRegs = stackalloc ushort[2];
            RegisterCodec.EncodeHardwareCapabilities(caps, capsRegs);
            _memory.InternalWrite(ModbusRegisterMap.HardwareCapabilitiesAddress, capsRegs[0]);
            _memory.InternalWrite((ushort)(ModbusRegisterMap.HardwareCapabilitiesAddress + 1), capsRegs[1]);

            // 0x0A0A: Số cổng RS-485 vật lý hiện hữu (Mặc định 2 cổng Standard)
            _memory.InternalWrite(ModbusRegisterMap.Rs485PhysicalPortCountAddress, 2);
        }
    }

    public void SetPhysicalRs485PortCount(ushort portCount)
    {
        _memory.InternalWrite(ModbusRegisterMap.Rs485PhysicalPortCountAddress, portCount);
    }

    /// <summary>
    /// Gán định danh phân lớp thiết bị (DeviceClass) và biến thể thương mại (DeviceVariant).
    /// </summary>
    public void SetDeviceIdentity(SPLC_DeviceClass deviceClass, ushort variant)
    {
        _memory.InternalWrite(0, (ushort)deviceClass);
        _memory.InternalWrite(1, variant);
    }

    public void SetHardwareCapabilities(SPLC_HardwareCapabilities caps)
    {
        Span<ushort> capsRegs = stackalloc ushort[2];
        RegisterCodec.EncodeHardwareCapabilities(caps, capsRegs);
        _memory.InternalWrite(ModbusRegisterMap.HardwareCapabilitiesAddress, capsRegs[0]);
        _memory.InternalWrite((ushort)(ModbusRegisterMap.HardwareCapabilitiesAddress + 1), capsRegs[1]);
    }

    private void InitializeDefaultState()
    {
        // 0x0010: Rule Table Info
        _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, 0);

        // 0x0800 - 0x0809: Device Health
        UpdateHealthRegisters();

        // 0x9000 - 0x9005: Staging metadata
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 0); // IDLE
        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);
        _memory.InternalWrite(ModbusRegisterMap.RuleCountStagedAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.ExpectedCrc16Address, 0xFFFF);
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, 0xFFFF);

        // 0xA001: Active Rule Version
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, _activeVersion);

        // Xóa Staging RAM
        Array.Clear(_stagingRegistersWritten, 0, _stagingRegistersWritten.Length);
        _memory.InternalClear(ModbusRegisterMap.StagingRuleTableBaseAddress, ModbusRegisterMap.StagingRuleTableMaxLength);

        // Phân vùng Function Block V2 (0x0B00..0x0B7F)
        _memory.InternalClear(ModbusRegisterMap.FbTimerTableBaseAddress, ModbusRegisterMap.FbTableTotalLength);
        Array.Clear(_prevCounterCu, 0, _prevCounterCu.Length);
        Array.Clear(_prevCounterCd, 0, _prevCounterCd.Length);
        Array.Clear(_prevCounterR, 0, _prevCounterR.Length);
        Array.Clear(_prevTimerIn, 0, _prevTimerIn.Length);

        // Phân vùng Diagnostic Block (0x0A20..0x0A24)
        _memory.InternalWrite(ModbusRegisterMap.DiagCommandAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.DiagStateAddress, (ushort)SPLC_DiagState.ENGINE_RUNNING);
        _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);

        // Phân vùng RTC Clock (0x0810..0x0813)
        UpdateRtcRegisters();
        UpdateSystemRegisters();
        Array.Fill(_lastTriggeredMinute, -1);
        Array.Clear(_prevTagValues, 0, _prevTagValues.Length);
        Array.Clear(_ruleDwellElapsedMs, 0, _ruleDwellElapsedMs.Length);
        Array.Clear(_ruleIntervalElapsedMs, 0, _ruleIntervalElapsedMs.Length);

        // Phân vùng Wi-Fi
        ushort wifiBase = _wireLayout.Wifi.BaseAddress;
        _memory.InternalWrite(wifiBase, (ushort)(ModbusRegisterMap.WifiControlBitEnable | ModbusRegisterMap.WifiControlBitDhcp | ModbusRegisterMap.WifiControlBitAutoReconnect));
        _memory.InternalWrite((ushort)(wifiBase + 57), ModbusRegisterMap.WifiConnDisconnected);
        _memory.InternalWrite((ushort)(wifiBase + 58), unchecked((ushort)(short)-100));
        _memory.InternalWrite((ushort)(wifiBase + 61), 0x0080);
        _memory.InternalWrite((ushort)(wifiBase + 62), 0xE101);
        _memory.InternalWrite((ushort)(wifiBase + 63), 0x0203);
    }

    private void UpdateRtcRegisters()
    {
        Span<ushort> rtcBuf = stackalloc ushort[ModbusRegisterMap.RtcClockLength];
        RegisterCodec.EncodeRtcClock(new RtcClockDto
        {
            EpochUtcSeconds = _epochUtcSeconds,
            TimezoneOffsetMinutes = _tzOffsetMinutes,
            IsSynced = _rtcSynced,
            HasHardwareRtc = _hasHardwareRtc,
            IsBatteryLow = _batteryLow
        }, rtcBuf);

        for (int i = 0; i < ModbusRegisterMap.RtcClockLength; i++)
        {
            _memory.InternalWrite((ushort)(ModbusRegisterMap.RtcClockAddress + i), rtcBuf[i]);
        }
    }

    /// <summary>
    /// Cập nhật 8 thanh ghi hệ thống System Tags (0x0820..0x0827, RO).
    /// </summary>
    private void UpdateSystemRegisters()
    {
        long localSec = (long)_epochUtcSeconds + ((long)_tzOffsetMinutes * 60);
        uint secInDay = (uint)((localSec % 86400 + 86400) % 86400);
        int currentHour = (int)(secInDay / 3600);
        int currentMinute = (int)((secInDay % 3600) / 60);

        // 0x0820: SYS_FIRST_SCAN (1 nếu scanPasses == 1)
        _memory.InternalWrite(ModbusRegisterMap.SystemRegistersBaseAddress, (ushort)(_totalScanPasses == 1 ? 1 : 0));
        // 0x0821: SYS_ON (luôn bằng 1)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 1), 1);
        // 0x0822: SYS_OFF (luôn bằng 0)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 2), 0);
        // 0x0823: SYS_CLOCK_1S (1.0 Hz, 500ms ON / 500ms OFF)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 3), (ushort)((_totalElapsedMs / 500) % 2 == 0 ? 1 : 0));
        // 0x0824: SYS_CLOCK_100MS (10.0 Hz, 50ms ON / 50ms OFF)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 4), (ushort)((_totalElapsedMs / 50) % 2 == 0 ? 1 : 0));
        // 0x0825: SYS_RTC_HOUR (0..23)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 5), (ushort)currentHour);
        // 0x0826: SYS_RTC_MINUTE (0..59)
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 6), (ushort)currentMinute);
        // 0x0827: SYS_COMM_OK (1 nếu có Modbus trong 3s hoặc MQTT connected; 0 nếu timeout/offline)
        bool isModbusAlive = _hasReceivedFirstModbusRequest &&
                             (_totalElapsedMs >= _lastModbusRequestTickMs) &&
                             ((_totalElapsedMs - _lastModbusRequestTickMs) <= _modbusWatchdogTimeoutMs);
        bool isMqttAlive = _isMqttConnected;
        ushort commOk = (ushort)((isModbusAlive || isMqttAlive) ? 1 : 0);
        _memory.InternalWrite((ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + 7), commOk);
    }

    private void NotifyModbusActivity()
    {
        _lastModbusRequestTickMs = _totalElapsedMs;
        _hasReceivedFirstModbusRequest = true;
        UpdateSystemRegisters();
    }

    /// <summary>
    /// Giả lập hoặc cập nhật trạng thái kết nối MQTT của thiết bị.
    /// </summary>
    /// <param name="isConnected">True nếu đã kết nối Broker và Ping bình thường.</param>
    internal void SetSimulatedMqttConnectionState(bool isConnected)
    {
        _isMqttConnected = isConnected;
        UpdateSystemRegisters();
    }

    /// <summary>
    /// Cấu hình thời gian timeout của Modbus Watchdog (mặc định 3000ms).
    /// </summary>
    /// <param name="timeoutMs">Thời gian timeout tính bằng mili-giây.</param>
    internal void SetSimulatedModbusWatchdogTimeoutMs(uint timeoutMs)
    {
        _modbusWatchdogTimeoutMs = timeoutMs;
        UpdateSystemRegisters();
    }

    /// <summary>
    /// Giả lập khoảng thời gian tĩnh lặng (silence) không nhận bất kỳ gói tin Modbus nào.
    /// </summary>
    /// <param name="elapsedSilenceMs">Số mili-giây trôi qua mà không có request từ Master.</param>
    internal void SimulateModbusSilence(uint elapsedSilenceMs)
    {
        _totalElapsedMs += elapsedSilenceMs;
        UpdateSystemRegisters();
    }

    internal void SetHardwareRtcState(bool hasHardwareRtc, bool batteryLow)
    {
        _hasHardwareRtc = hasHardwareRtc;
        _batteryLow = batteryLow;
        UpdateRtcRegisters();
    }

    internal void SyncRtcClock(uint epochUtcSeconds, short timezoneOffsetMinutes)
    {
        _epochUtcSeconds = epochUtcSeconds;
        _tzOffsetMinutes = timezoneOffsetMinutes;
        _rtcSynced = true;
        _hasHardwareRtc = true;
        _batteryLow = false;
        UpdateRtcRegisters();
    }

    private void UpdateHealthRegisters()
    {
        uint uptime = _clock.GetUptimeSeconds();
        _memory.InternalWrite(0x0800, (ushort)(uptime >> 16));
        _memory.InternalWrite(0x0801, (ushort)(uptime & 0xFFFF));
        _memory.InternalWrite(0x0802, (ushort)_resetReason);

        // Tự hạ MATH_FAULT sau 3000 ms nếu không phát sinh lỗi mới
        ulong nowMs = (ulong)uptime * 1000;
        if ((_healthFlags & (ushort)SPLC_HealthFlags.MATH_FAULT) != 0 && nowMs > _mathFaultTimestampMs + 3000)
        {
            _healthFlags &= (ushort)~SPLC_HealthFlags.MATH_FAULT;
        }

        _memory.InternalWrite(0x0803, _healthFlags);
        _memory.InternalWrite(0x0804, _clock.GetCpuLoadPercent());
        _memory.InternalWrite(0x0805, 40); // RAM 40%

        uint scanTime = _clock.GetScanTimeMs();
        uint maxScanTime = _clock.GetMaxScanTimeMs();
        _memory.InternalWrite(0x0806, (ushort)(scanTime >> 16));
        _memory.InternalWrite(0x0807, (ushort)(scanTime & 0xFFFF));
        _memory.InternalWrite(0x0808, (ushort)(maxScanTime >> 16));
        _memory.InternalWrite(0x0809, (ushort)(maxScanTime & 0xFFFF));
    }

    /// <summary>
    /// Thực thi một chu kỳ quét Scan Pass của MCU (danh định 10ms), bao gồm:
    /// 1. Đánh giá bảng 8 Dedicated Timers (0x0B00..0x0B3F).
    /// 2. Đánh giá bảng 8 Dedicated Counters (0x0B40..0x0B7F) và đồng bộ VREG_RETAIN.
    /// Tuân thủ 100% thuật toán tham chiếu trong Mục 9.5 của Data Contract V2.
    /// </summary>
    public void ExecuteScanPass(uint deltaMs = 10)
    {
        EnsureOnline();
        _totalScanPasses++;
        _totalElapsedMs += deltaMs;
        UpdateSystemRegisters();

        var diagState = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
        bool isDiagMode = diagState == SPLC_DiagState.DIAG_CONTROL;

        // 1. Thực thi Dedicated Timers (0x0B00..0x0B3F) - Chỉ chạy khi không ở chế độ DIAG_CONTROL
        if (!isDiagMode)
        {
            for (int i = 0; i < ModbusRegisterMap.FbMaxTimers; i++)
            {
                ushort baseAddr = ModbusRegisterMap.GetFbTimerAddress(i);
            Span<ushort> timerRegs = _memory.InternalMutableSpan(baseAddr, ModbusRegisterMap.FbRegistersPerBlock);
            FunctionBlockCodec.DecodeTimerInto(timerRegs, _scratchTimer);
            var timer = _scratchTimer;

            if (timer.Mode == SPLC_TimerMode.DISABLED)
                continue;

            bool inState = timer.In;
            bool resetState = timer.Reset;

            if (resetState)
            {
                // Ngắt khẩn cấp / Reset có độ ưu tiên cao nhất
                timer.ElapsedMs = 0;
                timer.Running = false;
                timer.Q = false;
                if (timer.RuleRef >= 1 && timer.RuleRef <= ModbusRegisterMap.MaxRules)
                {
                    _ruleDwellElapsedMs[timer.RuleRef - 1] = 0;
                    timer.Reset = false;
                }
            }
            else if (timer.RuleRef == 0)
            {
                switch (timer.Mode)
                {
                    case SPLC_TimerMode.TON:
                        if (inState)
                        {
                            if (timer.ElapsedMs < timer.PresetMs)
                            {
                                timer.ElapsedMs += deltaMs;
                                if (timer.ElapsedMs >= timer.PresetMs)
                                {
                                    timer.ElapsedMs = timer.PresetMs;
                                    timer.Q = true;
                                    timer.Running = false;
                                }
                                else
                                {
                                    timer.Running = true;
                                    timer.Q = false;
                                }
                            }
                        }
                        else
                        {
                            timer.ElapsedMs = 0;
                            timer.Running = false;
                            timer.Q = false;
                        }
                        break;

                    case SPLC_TimerMode.TOF:
                        if (inState)
                        {
                            timer.ElapsedMs = 0;
                            timer.Q = true;
                            timer.Running = false;
                        }
                        else
                        {
                            if (timer.Q)
                            {
                                timer.ElapsedMs += deltaMs;
                                if (timer.ElapsedMs >= timer.PresetMs)
                                {
                                    timer.ElapsedMs = timer.PresetMs;
                                    timer.Q = false;
                                    timer.Running = false;
                                }
                                else
                                {
                                    timer.Running = true;
                                }
                            }
                        }
                        break;

                    case SPLC_TimerMode.TP:
                        bool rise = inState && !_prevTimerIn[i];
                        if (rise && !timer.Running)
                        {
                            timer.ElapsedMs = Math.Min(timer.PresetMs, deltaMs);
                            timer.Running = timer.ElapsedMs < timer.PresetMs;
                            timer.Q = true;
                        }
                        else if (timer.Running)
                        {
                            timer.ElapsedMs += deltaMs;
                            if (timer.ElapsedMs >= timer.PresetMs)
                            {
                                timer.ElapsedMs = timer.PresetMs;
                                timer.Running = false;
                                timer.Q = false;
                            }
                        }
                        break;

                    case SPLC_TimerMode.CYCLE:
                        if (inState)
                        {
                            timer.ElapsedMs += deltaMs;
                            uint period = timer.PresetMs > 0 ? timer.PresetMs : 1000;
                            if (timer.ElapsedMs >= period)
                            {
                                timer.ElapsedMs = 0;
                                timer.Q = !timer.Q;
                            }
                            timer.Running = true;
                        }
                        else
                        {
                            timer.ElapsedMs = 0;
                            timer.Running = false;
                            timer.Q = false;
                        }
                        break;
                }
            }

            _prevTimerIn[i] = inState;
            FunctionBlockCodec.EncodeTimer(timer, timerRegs);
        }
        }

        // 2. Thực thi Dedicated Counters (0x0B40..0x0B7F) - Chỉ chạy khi không ở chế độ DIAG_CONTROL
        if (!isDiagMode)
        {
            Span<ushort> cvRegs = stackalloc ushort[2];
            for (int i = 0; i < ModbusRegisterMap.FbMaxCounters; i++)
            {
                ushort baseAddr = ModbusRegisterMap.GetFbCounterAddress(i);
                Span<ushort> counterRegs = _memory.InternalMutableSpan(baseAddr, ModbusRegisterMap.FbRegistersPerBlock);
                FunctionBlockCodec.DecodeCounterInto(counterRegs, _scratchCounter);
                var counter = _scratchCounter;

                if (counter.Mode == SPLC_CounterMode.DISABLED)
                    continue;

                bool cuNow = counter.Cu;
                bool cdNow = counter.Cd;
                bool rNow = counter.Reset;
                bool directEdge = false;

                if (rNow && !_prevCounterR[i])
                {
                    // Sườn lên của chân Reset: đưa về 0
                    counter.CurrentValue = 0;
                    counter.Q = false;
                    directEdge = true;
                }
                else if (cuNow && !_prevCounterCu[i])
                {
                    // Sườn lên của chân CU: đếm tiến
                    counter.CurrentValue++;
                    if (counter.CurrentValue >= counter.PresetValue)
                    {
                        counter.Q = true;
                    }
                    directEdge = true;
                }
                else if (cdNow && !_prevCounterCd[i])
                {
                    // Sườn lên của chân CD: đếm lùi
                    counter.CurrentValue--;
                    if (counter.CurrentValue <= 0)
                    {
                        counter.Q = true;
                    }
                    directEdge = true;
                }

                _prevCounterCu[i] = cuNow;
                _prevCounterCd[i] = cdNow;
                _prevCounterR[i] = rNow;

                FunctionBlockCodec.EncodeCounter(counter, counterRegs);

                var layout = GetTagLayout();

                // Đồng bộ sang thanh ghi lưu trữ (VREG, VREG_RETAIN, VFLAG, COUNTER...) khi có xung trực tiếp trên StatusBits
                if (directEdge &&
                    counter.RetainTagIndex != ModbusRegisterMap.FbCounterRetainNone &&
                    counter.RetainTagIndex < layout.TotalTags)
                {
                    WriteTagValue(counter.RetainTagIndex, counter.CurrentValue);
                }
            }
        }

        // 3. Quản lý Lease Watchdog của Diagnostic & Commissioning Subsystem (0x0A20..0x0A24)
        diagState = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
        if (diagState == SPLC_DiagState.DIAG_CONTROL)
        {
            ushort remainingMs = _memory.InternalRead(ModbusRegisterMap.DiagLeaseRemainingAddress);
            if (remainingMs <= deltaMs)
            {
                // Lease hết hạn: Tự động thu hồi quyền, chuyển về ENGINE_RUNNING, bật mã lỗi LEASE_EXPIRED
                _memory.InternalWrite(ModbusRegisterMap.DiagStateAddress, (ushort)SPLC_DiagState.ENGINE_RUNNING);
                var flags = (SPLC_DiagFlags)_memory.InternalRead(ModbusRegisterMap.DiagFlagsAddress);
                _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(flags & ~SPLC_DiagFlags.LEASE_ACTIVE));
                _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, 0);
                _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.LEASE_EXPIRED);

                // Fail-safe: Tự động trả các ngõ ra DO (0x0910..0x091F) về 0 an toàn
                var currentLayout = GetTagLayout();
                for (int doIdx = 0; doIdx < currentLayout.DoCount; doIdx++)
                {
                    ushort doAddr = ModbusRegisterMap.GetRuntimeTagAddress((ushort)(currentLayout.DoBase + doIdx));
                    _memory.InternalWrite(doAddr, 0);
                    _memory.InternalWrite((ushort)(doAddr + 1), 0);
                }
            }
            else
            {
                _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, (ushort)(remainingMs - deltaMs));
            }
        }

        // 4. Cập nhật đồng hồ thời gian thực RTC (0x0810..0x0813)
        _rtcAccumulatorMs += deltaMs;
        if (_rtcAccumulatorMs >= 1000)
        {
            uint addSec = _rtcAccumulatorMs / 1000;
            _rtcAccumulatorMs %= 1000;
            _epochUtcSeconds += addSec;
            UpdateRtcRegisters();
        }

        // [SAFETY GATE — SPLC-SPEC-DIAG-001]
        // Khi kỹ sư đang ở chế độ DIAG_CONTROL, Rule Engine phải nhường quyền kiểm soát I/O.
        // Timer (Step 1), Counter (Step 2), Watchdog Lease (Step 3) và RTC (Step 4) vẫn chạy bình thường
        // để tính năng auto-timeout (Lease Expired → ENGINE_RUNNING) hoạt động chính xác.
        // Nếu Rule Engine tiếp tục chạy, nó sẽ ghi đè ngõ ra DO mà kỹ sư đang cưỡng bức thủ công
        // → Race Condition nguy hiểm trong môi trường dây chuyền sản xuất thực tế.
        var diagStateForRuleEngine = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
        if (diagStateForRuleEngine == SPLC_DiagState.DIAG_CONTROL)
            return; // Rule Engine tạm nhường quyền; sẽ tự khôi phục khi Lease hết hạn hoặc EXIT_DIAG.

        // 4.5. Thực thi phân hệ DTU Gateway (HTTP 0x1600, TCP 0x1640, Routing 0x1680)
        ExecuteDtuStep(deltaMs);

        // 5. Thực thi Rule Engine toàn diện (Active Rule Table 0x1000..)
        ushort activeRuleCount = _memory.InternalRead(ModbusRegisterMap.ActiveRuleCountAddress);
        if (activeRuleCount == 0)
        {
            activeRuleCount = _memory.InternalRead(ModbusRegisterMap.RuleTableInfoAddress);
        }

        if (activeRuleCount > 0)
        {
            long localSec = (long)_epochUtcSeconds + ((long)_tzOffsetMinutes * 60);
            uint secInDay = (uint)((localSec % 86400 + 86400) % 86400);
            int currentHour = (int)(secInDay / 3600);
            int currentMinute = (int)((secInDay % 3600) / 60);
            int currentHhmm = currentHour * 100 + currentMinute;
            int currentMinuteOfDay = currentHour * 60 + currentMinute;

            for (int r = 0; r < activeRuleCount && r < ModbusRegisterMap.MaxRules; r++)
            {
                ushort ruleAddr = (ushort)(ModbusRegisterMap.ActiveRuleTableBaseAddress + r * ModbusRegisterMap.RegistersPerRule);
                Span<ushort> memSpan = _memory.InternalMutableSpan(ruleAddr, ModbusRegisterMap.RegistersPerRule);
                RegisterCodec.DecodeRuleRecordInto(memSpan, _scratchRule);
                var rule = _scratchRule;
                if (!rule.Enabled)
                {
                    _ruleDwellElapsedMs[r] = 0;
                    continue;
                }

                // SPLC-SPEC-MATH-007: Khối MATH là tổ hợp không trạng thái. Mỗi scan, rule bật đều được tính.
                // Không dùng GuardTag làm điều kiện chặn (GuardTag là Op2), không dùng trigger_type / for_ms / ngưỡng.
                if (rule.ActionType == SPLC_ActionType.MATH_OP)
                {
                    ExecuteAction(rule);
                    continue;
                }

                // Check Guard
                if (rule.GuardTag != ModbusRegisterMap.GuardTagNone)
                {
                    ushort guardIndex = (ushort)(rule.GuardTag & ModbusRegisterMap.GuardTagIndexMask);
                    bool negate = (rule.GuardTag & ModbusRegisterMap.GuardTagNegateMask) != 0;
                    int guardVal = ReadTagValue(guardIndex);
                    bool guardOpen = negate ? (guardVal == 0) : (guardVal != 0);
                    if (!guardOpen)
                    {
                        _ruleDwellElapsedMs[r] = 0;
                        continue;
                    }
                }

                bool triggerFired = false;

                switch (rule.TriggerType)
                {
                    case SPLC_TriggerType.TIME_WINDOW:
                        if (_rtcSynced)
                        {
                            if (rule.CompareOp == SPLC_CompareOp.EQ)
                            {
                                // Mốc thời gian (At Time / Alarm): nổ 1 lần duy nhất trong phút đó
                                if (currentHhmm == rule.ThresholdLo)
                                {
                                    if (_lastTriggeredMinute[r] != currentMinuteOfDay)
                                    {
                                        _lastTriggeredMinute[r] = currentMinuteOfDay;
                                        triggerFired = true;
                                    }
                                }
                                else
                                {
                                    _lastTriggeredMinute[r] = -1;
                                }
                            }
                            else if (rule.CompareOp == SPLC_CompareOp.BETWEEN)
                            {
                                // Khung thời gian (Time Window / Range)
                                bool inWindow = rule.ThresholdLo <= rule.ThresholdHi
                                    ? (currentHhmm >= rule.ThresholdLo && currentHhmm < rule.ThresholdHi)
                                    : (currentHhmm >= rule.ThresholdLo || currentHhmm < rule.ThresholdHi);

                                if (inWindow)
                                {
                                    triggerFired = true;
                                }
                            }
                        }
                        break;

                    case SPLC_TriggerType.INTERVAL:
                        _ruleIntervalElapsedMs[r] += deltaMs;
                        uint targetInterval = rule.ForMs > 0 ? rule.ForMs : 1000;
                        if (_ruleIntervalElapsedMs[r] >= targetInterval)
                        {
                            _ruleIntervalElapsedMs[r] = 0;
                            triggerFired = true;
                        }
                        break;

                    case SPLC_TriggerType.ON_RISE:
                    case SPLC_TriggerType.ON_FALL:
                    case SPLC_TriggerType.ON_CHANGE:
                        if (rule.TriggerTag < ModbusRegisterMap.MaxRuntimeTags)
                        {
                            int currVal = ReadTagValue(rule.TriggerTag);
                            int prevVal = _prevTagValues[rule.TriggerTag];

                            bool condMet = false;
                            if (rule.TriggerType == SPLC_TriggerType.ON_RISE)
                            {
                                bool riseEdge = (prevVal == 0 && currVal != 0);
                                bool riseHeld = currVal != 0;
                                condMet = rule.ForMs > 0 ? riseHeld : riseEdge;
                            }
                            else if (rule.TriggerType == SPLC_TriggerType.ON_FALL)
                            {
                                bool fallEdge = (prevVal != 0 && currVal == 0);
                                bool fallHeld = currVal == 0;
                                condMet = rule.ForMs > 0 ? fallHeld : fallEdge;
                            }
                            else // ON_CHANGE
                            {
                                if (rule.CompareOp != SPLC_CompareOp.NONE)
                                {
                                    condMet = EvaluateCompare(rule.CompareOp, currVal, rule.ThresholdLo, rule.ThresholdHi, rule.IsTriggerFloat);
                                }
                                else
                                {
                                    condMet = (prevVal != currVal);
                                }
                            }

                            if (condMet)
                            {
                                if (rule.ForMs > 0)
                                {
                                    _ruleDwellElapsedMs[r] += deltaMs;
                                    if (_ruleDwellElapsedMs[r] >= rule.ForMs)
                                    {
                                        _ruleDwellElapsedMs[r] = rule.ForMs;
                                        triggerFired = true;
                                    }
                                }
                                else
                                {
                                    triggerFired = true;
                                }
                            }
                            else
                            {
                                _ruleDwellElapsedMs[r] = 0;
                            }
                        }
                        break;
                }

                if (triggerFired)
                {
                    ExecuteAction(rule);
                }
            }
        }

        // 6. Đồng bộ trạng thái Telemetry từ Rule Engine và Runtime Tags ngược về bảng Function Block (0x0B00 / 0x0B40)
        SynchronizeFunctionBlockTelemetry(activeRuleCount);

        // Cập nhật giá trị chu kỳ trước cho lần quét tiếp theo
        for (int i = 0; i < ModbusRegisterMap.MaxRuntimeTags; i++)
        {
            _prevTagValues[i] = ReadTagValue((ushort)i);
        }
    }

    private void SynchronizeFunctionBlockTelemetry(ushort activeRuleCount)
    {
        var layout = GetTagLayout();

        // 6a. Đồng bộ Timers có RuleRef >= 1 với quy tắc đếm thời gian tương ứng trong Active Rule Table
        for (int i = 0; i < ModbusRegisterMap.FbMaxTimers; i++)
        {
            ushort baseAddr = ModbusRegisterMap.GetFbTimerAddress(i);
            Span<ushort> timerRegs = _memory.InternalMutableSpan(baseAddr, ModbusRegisterMap.FbRegistersPerBlock);
            FunctionBlockCodec.DecodeTimerInto(timerRegs, _scratchTimer);
            var timer = _scratchTimer;

            if (timer.Mode == SPLC_TimerMode.DISABLED || timer.RuleRef == 0 || timer.RuleRef > activeRuleCount || timer.RuleRef > ModbusRegisterMap.MaxRules)
                continue;

            int r = timer.RuleRef - 1;
            ushort ruleAddr = (ushort)(ModbusRegisterMap.ActiveRuleTableBaseAddress + r * ModbusRegisterMap.RegistersPerRule);
            Span<ushort> ruleSpan = _memory.InternalMutableSpan(ruleAddr, ModbusRegisterMap.RegistersPerRule);
            RegisterCodec.DecodeRuleRecordInto(ruleSpan, _scratchRule);
            var rule = _scratchRule;

            uint dwellMs = _ruleDwellElapsedMs[r];
            bool qNow = rule.ActionTag < ModbusRegisterMap.MaxRuntimeTags && ReadTagValue(rule.ActionTag) != 0;
            bool trigTagActive = rule.TriggerTag < ModbusRegisterMap.MaxRuntimeTags && ReadTagValue(rule.TriggerTag) != 0;

            switch (timer.Mode)
            {
                case SPLC_TimerMode.TON:
                    timer.In = dwellMs > 0 || qNow || trigTagActive;
                    timer.Q = qNow;
                    timer.ElapsedMs = qNow ? timer.PresetMs : Math.Min(dwellMs, timer.PresetMs);
                    timer.Running = timer.In && !timer.Q && timer.ElapsedMs > 0;
                    break;

                case SPLC_TimerMode.TOF:
                    timer.Q = qNow;
                    timer.In = qNow && dwellMs == 0 && !trigTagActive ? false : (qNow && dwellMs == 0);
                    timer.ElapsedMs = Math.Min(dwellMs, timer.PresetMs);
                    timer.Running = timer.Q && dwellMs > 0 && dwellMs < timer.PresetMs;
                    break;

                case SPLC_TimerMode.TP:
                case SPLC_TimerMode.CYCLE:
                    timer.Q = qNow;
                    timer.In = qNow || dwellMs > 0;
                    timer.ElapsedMs = Math.Min(dwellMs, timer.PresetMs);
                    timer.Running = dwellMs > 0 && dwellMs < timer.PresetMs;
                    break;
            }

            FunctionBlockCodec.EncodeTimer(timer, timerRegs);
        }

        // 6b. Đồng bộ Counters có RetainTagIndex hợp lệ từ giá trị Tag thực tế sau khi Rule Engine thực thi
        for (int i = 0; i < ModbusRegisterMap.FbMaxCounters; i++)
        {
            ushort baseAddr = ModbusRegisterMap.GetFbCounterAddress(i);
            Span<ushort> counterRegs = _memory.InternalMutableSpan(baseAddr, ModbusRegisterMap.FbRegistersPerBlock);
            FunctionBlockCodec.DecodeCounterInto(counterRegs, _scratchCounter);
            var counter = _scratchCounter;

            if (counter.Mode == SPLC_CounterMode.DISABLED ||
                counter.RetainTagIndex == ModbusRegisterMap.FbCounterRetainNone ||
                counter.RetainTagIndex >= layout.TotalTags)
            {
                continue;
            }

            int tagCv = ReadTagValue(counter.RetainTagIndex);
            counter.CurrentValue = tagCv;
            counter.Q = counter.Mode == SPLC_CounterMode.CTU
                ? tagCv >= counter.PresetValue
                : tagCv <= 0;

            FunctionBlockCodec.EncodeCounter(counter, counterRegs);
        }
    }

    private static bool EvaluateCompare(SPLC_CompareOp op, int val, int lo, int hi, bool isFloat = false)
    {
        if (!isFloat)
        {
            return op switch
            {
                SPLC_CompareOp.EQ => val == lo,
                SPLC_CompareOp.NEQ => val != lo,
                SPLC_CompareOp.GT => val > lo,
                SPLC_CompareOp.LT => val < lo,
                SPLC_CompareOp.GTE => val >= lo,
                SPLC_CompareOp.LTE => val <= lo,
                SPLC_CompareOp.BETWEEN => val >= lo && val <= hi,
                _ => true
            };
        }

        float valFloat = BitConverter.Int32BitsToSingle(val);
        float loFloat = BitConverter.Int32BitsToSingle(lo);
        float hiFloat = BitConverter.Int32BitsToSingle(hi);

        return op switch
        {
            SPLC_CompareOp.EQ => Math.Abs(valFloat - loFloat) <= 1e-5f,
            SPLC_CompareOp.NEQ => Math.Abs(valFloat - loFloat) > 1e-5f,
            SPLC_CompareOp.GT => valFloat > loFloat,
            SPLC_CompareOp.LT => valFloat < loFloat,
            SPLC_CompareOp.GTE => valFloat >= loFloat,
            SPLC_CompareOp.LTE => valFloat <= loFloat,
            SPLC_CompareOp.BETWEEN => valFloat >= loFloat && valFloat <= hiFloat,
            _ => true
        };
    }

    private int ReadTagValue(ushort tagIndex)
    {
        if (tagIndex >= 1000 && tagIndex <= 1007)
        {
            ushort sysAddr = (ushort)(ModbusRegisterMap.SystemRegistersBaseAddress + (tagIndex - 1000));
            return (int)_memory.InternalRead(sysAddr);
        }
        ushort tagAddr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        return RegisterCodec.DecodeInt32(_memory.InternalMutableSpan(tagAddr, 2));
    }

    private void WriteTagValue(ushort tagIndex, int value)
    {
        ushort tagAddr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        Span<ushort> buf = stackalloc ushort[2];
        RegisterCodec.EncodeInt32(value, buf);
        _memory.InternalWrite(tagAddr, buf[0]);
        _memory.InternalWrite((ushort)(tagAddr + 1), buf[1]);
    }

    private void ExecuteAction(RuleRecordDto rule)
    {
        switch (rule.ActionType)
        {
            case SPLC_ActionType.SET_TAG:
                WriteTagValue(rule.ActionTag, rule.ActionParam);
                break;
            case SPLC_ActionType.TOGGLE_TAG:
                int cur = ReadTagValue(rule.ActionTag);
                WriteTagValue(rule.ActionTag, cur == 0 ? 1 : 0);
                break;
            case SPLC_ActionType.INC_COUNTER:
                int val = ReadTagValue(rule.ActionTag);
                WriteTagValue(rule.ActionTag, val + rule.ActionParam);
                break;
            case SPLC_ActionType.SCALE_TAG:
                if (rule.IsActionFloat || rule.IsTriggerFloat)
                {
                    int rawTrigVal = ReadTagValue(rule.TriggerTag);
                    bool isIntSource = (rule.Flags & (byte)SPLC_RuleFlags.INT_TO_FLOAT) != 0 || !rule.IsTriggerFloat;
                    float trigValFloat = isIntSource ? (float)rawTrigVal : BitConverter.Int32BitsToSingle(rawTrigVal);
                    float gain = rule.ActionParamFloat;
                    // Hỗ trợ cả AuxParamFloat chuẩn mới và fallback sang ThresholdHiFloat nếu AuxParam=0
                    float offset = (rule.AuxParam != 0 || rule.ThresholdHi == 0) ? rule.AuxParamFloat : rule.ThresholdHiFloat;
                    float scaledFloat = trigValFloat * gain + offset;
                    WriteTagValue(rule.ActionTag, BitConverter.SingleToInt32Bits(scaledFloat));
                }
                else
                {
                    int trigVal = ReadTagValue(rule.TriggerTag);
                    int offset = (rule.AuxParam != 0 || rule.ThresholdHi == 0) ? rule.AuxParam : rule.ThresholdHi;
                    int scaledVal = (int)((long)trigVal * rule.ActionParam / 1000 + offset);
                    WriteTagValue(rule.ActionTag, scaledVal);
                }
                break;
            case SPLC_ActionType.ADD_TAG:
                if (rule.IsActionFloat)
                {
                    int rawTrig = ReadTagValue(rule.TriggerTag);
                    float tValF = rule.IsTriggerFloat ? BitConverter.Int32BitsToSingle(rawTrig) : (float)rawTrig;
                    float aValF = BitConverter.Int32BitsToSingle(ReadTagValue(rule.ActionTag));
                    WriteTagValue(rule.ActionTag, BitConverter.SingleToInt32Bits(aValF + tValF));
                }
                else
                {
                    int tVal = ReadTagValue(rule.TriggerTag);
                    int aVal = ReadTagValue(rule.ActionTag);
                    WriteTagValue(rule.ActionTag, aVal + tVal);
                }
                break;
            case SPLC_ActionType.MATH_OP:
                ExecuteMathOp(rule);
                break;

            case SPLC_ActionType.SEND_ALARM:
            case SPLC_ActionType.WRITE_REMOTE:
            case SPLC_ActionType.LOG_EVENT:
                WriteTagValue(rule.ActionTag, rule.ActionParam);
                break;
        }
    }

    /// <summary>
    /// Thực thi phép toán số học ALU công nghiệp thuần túy giữa 2 toán hạng Op1 và Op2.
    /// Tuân thủ quy tắc số học SPLC-SPEC-MATH-007:
    /// - INT32: ADD/SUB quấn mod 2^32, MUL kẹp 64-bit clamp, DIV/MOD zero check, INT32_MIN/-1, INT32_MIN%-1.
    /// - REAL (Float32): IEEE-754, fmodf, bảo vệ zero và NaN/Inf.
    /// </summary>
    public static int EvaluateMathAlu(int rawOp1, int rawOp2, byte mathOp, bool isReal)
    {
        if (isReal)
        {
            float f1 = BitConverter.Int32BitsToSingle(rawOp1);
            float f2 = BitConverter.Int32BitsToSingle(rawOp2);
            float resF;

            switch (mathOp)
            {
                case 0: resF = f1 + f2; break; // Add
                case 1: resF = f1 - f2; break; // Subtract
                case 2: resF = f1 * f2; break; // Multiply
                case 3:                        // Divide
                    resF = (f2 != 0.0f && f2 != -0.0f) ? (f1 / f2) : 0.0f;
                    break;
                case 4:                        // Modulo
                    resF = (f2 != 0.0f && f2 != -0.0f) ? (f1 % f2) : 0.0f;
                    break;
                default: resF = f1; break;
            }

            if (float.IsNaN(resF) || float.IsInfinity(resF)) resF = 0.0f;
            return BitConverter.SingleToInt32Bits(resF);
        }
        else
        {
            int i1 = rawOp1;
            int i2 = rawOp2;
            int resI;

            switch (mathOp)
            {
                case 0: resI = unchecked((int)((uint)i1 + (uint)i2)); break; // Add: quấn mod 2^32
                case 1: resI = unchecked((int)((uint)i1 - (uint)i2)); break; // Subtract: quấn mod 2^32
                case 2: resI = (int)Math.Clamp((long)i1 * (long)i2, int.MinValue, int.MaxValue); break; // Multiply: kẹp [INT32_MIN, INT32_MAX]
                case 3:
                    if (i2 == 0) resI = 0;
                    else if (i1 == int.MinValue && i2 == -1) resI = int.MaxValue;
                    else resI = i1 / i2;
                    break;
                case 4:
                    if (i2 == 0) resI = 0;
                    else if (i1 == int.MinValue && i2 == -1) resI = 0; // INT32_MIN % -1 -> 0
                    else resI = i1 % i2;
                    break;
                default: resI = i1; break;
            }

            return resI;
        }
    }

    private void ExecuteMathOp(RuleRecordDto rule)
    {
        int rawOp1 = ReadTagValue(rule.TriggerTag);

        bool isTagOp2 = rule.GuardTag != ModbusRegisterMap.GuardTagNone && rule.GuardTag != 0xFFFF;
        int rawOp2 = isTagOp2
            ? ReadTagValue((ushort)(rule.GuardTag & ModbusRegisterMap.GuardTagIndexMask))
            : rule.AuxParam;

        bool isFloat = (rule.Flags & 0x03) == 0x03 || rule.IsActionFloat || rule.IsTriggerFloat;
        byte mathOp = (byte)rule.CompareOp;

        if (isFloat)
        {
            float f1 = BitConverter.Int32BitsToSingle(rawOp1);
            float f2 = BitConverter.Int32BitsToSingle(rawOp2);

            // Kiểm tra chia cho 0: số chia là 0.0f hoặc -0.0f
            if ((mathOp == 3 || mathOp == 4) && (f2 == 0.0f || f2 == -0.0f))
            {
                TriggerMathFault();
                return; // Giữ nguyên giá trị cũ của ActionTag (không ghi đè)
            }

            float resF = mathOp switch
            {
                0 => f1 + f2,
                1 => f1 - f2,
                2 => f1 * f2,
                3 => f1 / f2,
                4 => f1 % f2,
                _ => f1
            };

            // Kiểm tra kết quả NaN hoặc +-Inf
            if (float.IsNaN(resF) || float.IsInfinity(resF))
            {
                TriggerMathFault();
                return; // Giữ nguyên giá trị cũ của ActionTag (không ghi đè)
            }

            WriteTagValue(rule.ActionTag, BitConverter.SingleToInt32Bits(resF));
        }
        else
        {
            int i1 = rawOp1;
            int i2 = rawOp2;

            // Kiểm tra chia cho 0
            if ((mathOp == 3 || mathOp == 4) && i2 == 0)
            {
                TriggerMathFault();
                return; // Giữ nguyên giá trị cũ của ActionTag (không ghi đè)
            }

            // Trường hợp biên INT32_MIN / -1 -> ghi INT32_MAX và bật cờ lỗi
            if (mathOp == 3 && i1 == int.MinValue && i2 == -1)
            {
                TriggerMathFault();
                WriteTagValue(rule.ActionTag, int.MaxValue);
                return;
            }

            // Trường hợp biên INT32_MIN % -1 -> trả về 0, KHÔNG bật cờ lỗi
            if (mathOp == 4 && i1 == int.MinValue && i2 == -1)
            {
                WriteTagValue(rule.ActionTag, 0);
                return;
            }

            int resI = mathOp switch
            {
                0 => unchecked((int)((uint)i1 + (uint)i2)), // ADD: quấn mod 2^32
                1 => unchecked((int)((uint)i1 - (uint)i2)), // SUB: quấn mod 2^32
                2 => (int)Math.Clamp((long)i1 * (long)i2, int.MinValue, int.MaxValue), // MUL: kẹp
                3 => i1 / i2,
                4 => i1 % i2,
                _ => i1
            };

            WriteTagValue(rule.ActionTag, resI);
        }
    }

    private void TriggerMathFault()
    {
        _healthFlags |= (ushort)SPLC_HealthFlags.MATH_FAULT;
        _mathFaultTimestampMs = (ulong)_clock.GetUptimeSeconds() * 1000;
        _memory.InternalWrite(0x0803, _healthFlags);
    }

    // =========================================================
    // 1. GIAO THỨC TRUY XUẤT MODBUS THỰC TẾ (OBSERVABLE PROTOCOL)
    // =========================================================

    public Task<ushort[]> ReadHoldingRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ushort count,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureOnline();
        NotifyModbusActivity();

        if (_faults.TimeoutOnAddress.HasValue && _faults.TimeoutOnAddress.Value == startAddress)
        {
            throw new TimeoutException($"Simulated Modbus read timeout at address 0x{startAddress:X4}.");
        }

        // Cập nhật telemetry động trước khi trả về
        if (startAddress <= 0x0809 && startAddress + count > 0x0800)
        {
            UpdateHealthRegisters();
        }

        // Cập nhật RTC trước khi đọc nếu đọc vùng 0x0810..0x0813
        if (startAddress <= ModbusRegisterMap.RtcClockAddress + ModbusRegisterMap.RtcClockLength - 1 &&
            startAddress + count > ModbusRegisterMap.RtcClockAddress)
        {
            UpdateRtcRegisters();
        }

        // Cập nhật System Registers trước khi đọc nếu đọc vùng 0x0820..0x0827
        if (startAddress <= ModbusRegisterMap.SystemRegistersBaseAddress + ModbusRegisterMap.SystemRegistersLength - 1 &&
            startAddress + count > ModbusRegisterMap.SystemRegistersBaseAddress)
        {
            UpdateSystemRegisters();
        }

        // Đọc từ bộ nhớ thanh ghi với kiểm tra phạm vi hợp lệ
        var result = _memory.ReadRegisters(startAddress, count);

        // Xử lý cấy lỗi Descriptor không tương thích
        if (_faults.UnsupportedDescriptor && startAddress <= 9 && startAddress + count > 9)
        {
            int offset = 9 - startAddress;
            result[offset] = 0x0200; // Fake version 2.0
        }

        if (_faults.OverrideDescriptor != null && startAddress <= 9 && startAddress + count > 0)
        {
            Span<ushort> descRegs = stackalloc ushort[10];
            RegisterCodec.EncodeDeviceDescriptor(_faults.OverrideDescriptor, descRegs);
            for (int i = 0; i < 10; i++)
            {
                int regAddr = i;
                if (regAddr >= startAddress && regAddr < startAddress + count)
                {
                    result[regAddr - startAddress] = descRegs[i];
                }
            }
        }

        if (_faults.OverrideDeviceClass.HasValue && startAddress == 0 && count > 0)
        {
            result[0] = _faults.OverrideDeviceClass.Value;
        }

        if (_faults.OverrideDeviceVariant.HasValue && startAddress <= 1 && startAddress + count > 1)
        {
            int offset = 1 - startAddress;
            result[offset] = _faults.OverrideDeviceVariant.Value;
        }

        if (_faults.OverrideResourceInfo != null &&
            startAddress <= ModbusRegisterMap.DeviceResourceInfoAddress + ModbusRegisterMap.DeviceResourceInfoLength - 1 &&
            startAddress + count > ModbusRegisterMap.DeviceResourceInfoAddress)
        {
            var encoded = RegisterCodec.EncodeDeviceResourceInfo(_faults.OverrideResourceInfo);
            for (int i = 0; i < ModbusRegisterMap.DeviceResourceInfoLength; i++)
            {
                int regAddr = ModbusRegisterMap.DeviceResourceInfoAddress + i;
                if (regAddr >= startAddress && regAddr < startAddress + count)
                {
                    result[regAddr - startAddress] = encoded[i];
                }
            }
        }

        return Task.FromResult(result);
    }

    public Task WriteMultipleRegistersAsync(
        byte slaveId,
        ushort startAddress,
        ReadOnlyMemory<ushort> values,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureOnline();
        NotifyModbusActivity();
        ProcessWriteFaults(startAddress);

        ReadOnlySpan<ushort> span = values.Span;
        ushort count = (ushort)span.Length;

        // Xử lý ghi RULE_COUNT_STAGED (0x9002) và/hoặc EXPECTED_CRC16 (0x9003)
        if (startAddress == ModbusRegisterMap.RuleCountStagedAddress)
        {
            HandleStagingSessionInit(span[0]);
            if (count > 1)
            {
                _memory.InternalWrite(ModbusRegisterMap.ExpectedCrc16Address, span[1]);
            }
            return Task.CompletedTask;
        }

        // Xử lý ghi STAGING_RULE_TABLE (0x9010..)
        if (startAddress >= ModbusRegisterMap.StagingRuleTableBaseAddress &&
            startAddress < ModbusRegisterMap.StagingRuleTableBaseAddress + ModbusRegisterMap.StagingRuleTableMaxLength)
        {
            HandleStagingRuleWrite(startAddress, span);
            return Task.CompletedTask;
        }

        // Xử lý nạp phân đoạn chứng chỉ MQTT TLS (0x2E00..0x2E3F)
        if (startAddress == ModbusRegisterMap.MqttCertStagingBaseAddress)
        {
            HandleMqttCertChunkWrite(span);
            return Task.CompletedTask;
        }

        // Xử lý lệnh Commit chứng chỉ MQTT TLS qua FC16 ghi 0x2E42
        if (startAddress == ModbusRegisterMap.MqttCertCommitAddress)
        {
            HandleMqttCertCommit(span[0]);
            return Task.CompletedTask;
        }

        // Xử lý lệnh Commit toàn cục MQTT qua FC16
        if (startAddress == _wireLayout.MqttCommit.BaseAddress)
        {
            HandleMqttGlobalCommit(span[0]);
            return Task.CompletedTask;
        }

        // Xử lý ghi RuntimeTagValues (0x0900..0x09FF): chỉ cho phép khi đang ở trạng thái DIAG_CONTROL
        if (startAddress >= ModbusRegisterMap.RuntimeTagValuesBaseAddress &&
            startAddress < ModbusRegisterMap.RuntimeTagValuesBaseAddress + ModbusRegisterMap.RuntimeTagValuesMaxLength)
        {
            var diagState = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
            if (diagState != SPLC_DiagState.DIAG_CONTROL)
            {
                throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): RuntimeTagValues 0x{startAddress:X4} is read-only when not in DIAG_CONTROL mode.");
            }

            for (int i = 0; i < span.Length; i++)
            {
                _memory.InternalWrite((ushort)(startAddress + i), span[i]);
            }

            // Nếu ghi vào vùng VREG_RETAIN (0x09A8..0x09E7), bật cờ RETAIN_DIRTY
            if (startAddress + count > 0x09A8 && startAddress <= 0x09E7)
            {
                var flags = (SPLC_DiagFlags)_memory.InternalRead(ModbusRegisterMap.DiagFlagsAddress);
                _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(flags | SPLC_DiagFlags.RETAIN_DIRTY));
            }

            return Task.CompletedTask;
        }

        // Xử lý ghi RTC Clock (0x0810..0x0813)
        if (startAddress >= ModbusRegisterMap.RtcClockAddress &&
            startAddress < ModbusRegisterMap.RtcClockAddress + ModbusRegisterMap.RtcClockLength)
        {
            _memory.WriteRegisters(startAddress, span);
            var rtcRegs = _memory.ReadRegisters(ModbusRegisterMap.RtcClockAddress, ModbusRegisterMap.RtcClockLength);
            var decoded = RegisterCodec.DecodeRtcClock(rtcRegs);
            _epochUtcSeconds = decoded.EpochUtcSeconds;
            _tzOffsetMinutes = decoded.TimezoneOffsetMinutes;
            _rtcSynced = decoded.IsSynced;
            _hasHardwareRtc = decoded.HasHardwareRtc || _hasHardwareRtc;
            _batteryLow = decoded.IsBatteryLow || _batteryLow;
            UpdateRtcRegisters();
            return Task.CompletedTask;
        }

        // Ghi các thanh ghi cho phép khác
        _memory.WriteRegisters(startAddress, span);
        return Task.CompletedTask;
    }

    public Task WriteSingleRegisterAsync(
        byte slaveId,
        ushort address,
        ushort value,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureOnline();
        NotifyModbusActivity();
        ProcessWriteFaults(address);

        if (address == ModbusRegisterMap.RuleCountStagedAddress)
        {
            HandleStagingSessionInit(value);
            return Task.CompletedTask;
        }

        if (address == ModbusRegisterMap.ExpectedCrc16Address)
        {
            _memory.InternalWrite(ModbusRegisterMap.ExpectedCrc16Address, value);
            return Task.CompletedTask;
        }

        if (address == ModbusRegisterMap.CommitCommandAddress)
        {
            if (value == ModbusRegisterMap.CommitMagic)
            {
                ExecuteCommitProcess();
            }
            return Task.CompletedTask;
        }

        if (address == ModbusRegisterMap.MqttCertCommitAddress)
        {
            HandleMqttCertCommit(value);
            return Task.CompletedTask;
        }

        if (address == _wireLayout.MqttCommit.BaseAddress)
        {
            HandleMqttGlobalCommit(value);
            return Task.CompletedTask;
        }

        if (address == ModbusRegisterMap.SystemCommandAddress)
        {
            ExecuteSystemCommand((SPLC_SystemCommand)value);
            return Task.CompletedTask;
        }

        if (address == ModbusRegisterMap.DiagCommandAddress)
        {
            ExecuteDiagCommand((SPLC_DiagCommand)value);
            return Task.CompletedTask;
        }

        if (address == (ushort)(_wireLayout.Wifi.BaseAddress + 0x0040))
        {
            ExecuteWifiCommand(value);
            return Task.CompletedTask;
        }

        if (address >= ModbusRegisterMap.RuntimeTagValuesBaseAddress &&
            address < ModbusRegisterMap.RuntimeTagValuesBaseAddress + ModbusRegisterMap.RuntimeTagValuesMaxLength)
        {
            var diagState = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
            if (diagState != SPLC_DiagState.DIAG_CONTROL)
            {
                throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): RuntimeTagValues 0x{address:X4} is read-only when not in DIAG_CONTROL mode.");
            }

            _memory.InternalWrite(address, value);
            if (address >= 0x09A8 && address <= 0x09E7)
            {
                var flags = (SPLC_DiagFlags)_memory.InternalRead(ModbusRegisterMap.DiagFlagsAddress);
                _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(flags | SPLC_DiagFlags.RETAIN_DIRTY));
            }
            return Task.CompletedTask;
        }

        // Ghi thanh ghi thông thường
        _memory.WriteSingleRegister(address, value);
        return Task.CompletedTask;
    }

    private void ExecuteDiagCommand(SPLC_DiagCommand cmd)
    {
        _memory.InternalWrite(ModbusRegisterMap.DiagCommandAddress, (ushort)cmd);
        var currentState = (SPLC_DiagState)_memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
        var currentFlags = (SPLC_DiagFlags)_memory.InternalRead(ModbusRegisterMap.DiagFlagsAddress);

        switch (cmd)
        {
            case SPLC_DiagCommand.ENTER_DIAG:
                _memory.InternalWrite(ModbusRegisterMap.DiagStateAddress, (ushort)SPLC_DiagState.DIAG_CONTROL);
                _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(currentFlags | SPLC_DiagFlags.LEASE_ACTIVE));
                _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, ModbusRegisterMap.DiagDefaultLeaseMs);
                _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);
                break;

            case SPLC_DiagCommand.HEARTBEAT:
                if (currentState == SPLC_DiagState.DIAG_CONTROL)
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, ModbusRegisterMap.DiagDefaultLeaseMs);
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);
                }
                else
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.INVALID_COMMAND);
                }
                break;

            case SPLC_DiagCommand.EXIT_DIAG:
                if (currentState == SPLC_DiagState.DIAG_CONTROL)
                {
                    if (currentFlags.HasFlag(SPLC_DiagFlags.RETAIN_DIRTY))
                    {
                        _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.RETAIN_DIRTY);
                    }
                    else
                    {
                        _memory.InternalWrite(ModbusRegisterMap.DiagStateAddress, (ushort)SPLC_DiagState.ENGINE_RUNNING);
                        _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(currentFlags & ~SPLC_DiagFlags.LEASE_ACTIVE));
                        _memory.InternalWrite(ModbusRegisterMap.DiagLeaseRemainingAddress, 0);
                        _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);
                    }
                }
                break;

            case SPLC_DiagCommand.COMMIT_RETAIN:
                if (currentState == SPLC_DiagState.DIAG_CONTROL)
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(currentFlags & ~SPLC_DiagFlags.RETAIN_DIRTY));
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);
                }
                else
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.INVALID_COMMAND);
                }
                break;

            case SPLC_DiagCommand.DISCARD_RETAIN:
                if (currentState == SPLC_DiagState.DIAG_CONTROL)
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagFlagsAddress, (ushort)(currentFlags & ~SPLC_DiagFlags.RETAIN_DIRTY));
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.NONE);
                }
                else
                {
                    _memory.InternalWrite(ModbusRegisterMap.DiagErrorCodeAddress, (ushort)SPLC_DiagErrorCode.INVALID_COMMAND);
                }
                break;
        }
    }

    private void ExecuteWifiCommand(ushort command)
    {
        ushort wifiBase = _wireLayout.Wifi.BaseAddress;
        ushort wifiCtrl = (ushort)(wifiBase + 0x0040);
        _memory.InternalWrite(wifiCtrl, command);

        switch (command)
        {
            case ModbusRegisterMap.WifiCmdStartScan:
                _memory.InternalWrite((ushort)(wifiCtrl + 1), ModbusRegisterMap.WifiScanStateScanning);

                _ = Task.Run(async () =>
                {
                    await Task.Delay(400).ConfigureAwait(false);
                    PopulateSimulatedScanResults();
                });
                break;

            case ModbusRegisterMap.WifiCmdConnect:
                _memory.InternalWrite((ushort)(wifiBase + 57), ModbusRegisterMap.WifiConnConnecting);
                _ = Task.Run(async () =>
                {
                    await Task.Delay(500).ConfigureAwait(false);
                    _memory.InternalWrite((ushort)(wifiBase + 57), ModbusRegisterMap.WifiConnGotIp);
                    _memory.InternalWrite((ushort)(wifiBase + 58), unchecked((ushort)(short)-52));
                    _memory.InternalWrite((ushort)(wifiBase + 59), 0xC0A8);
                    _memory.InternalWrite((ushort)(wifiBase + 60), 0x0164);
                });
                break;

            case ModbusRegisterMap.WifiCmdDisconnect:
                _memory.InternalWrite((ushort)(wifiBase + 57), ModbusRegisterMap.WifiConnDisconnected);
                _memory.InternalWrite((ushort)(wifiBase + 58), unchecked((ushort)(short)-100));
                break;
        }
    }

    private void PopulateSimulatedScanResults()
    {
        ushort wifiCtrl = (ushort)(_wireLayout.Wifi.BaseAddress + 0x0040);
        ushort wifiScanBase = (ushort)(_wireLayout.Wifi.BaseAddress + 0x0050);
        var simulatedAps = new (string Ssid, short Rssi, byte Auth, byte Chan, string Mac)[]
        {
            ("Factory_Cell_5G", -45, 3, 1, "00:80:E1:01:02:01"),
            ("SynaptiX_Industrial_AP", -52, 3, 6, "00:80:E1:01:02:02"),
            ("Warehouse_Robotics", -58, 3, 11, "00:80:E1:01:02:03"),
            ("Line1_S7_Gateway", -65, 3, 1, "00:80:E1:01:02:04"),
            ("Line2_Modbus_Bridge", -71, 3, 6, "00:80:E1:01:02:05"),
            ("PLC_Office_Guest", -76, 0, 11, "00:80:E1:01:02:06"),
            ("Packaging_Sensors", -81, 3, 36, "00:80:E1:01:02:07"),
            ("Backup_LTE_Router", -87, 3, 40, "00:80:E1:01:02:08")
        };

        for (int i = 0; i < simulatedAps.Length; i++)
        {
            var ap = simulatedAps[i];
            ushort apBase = (ushort)(wifiScanBase + i * ModbusRegisterMap.WifiRegistersPerAp);
            var apSpan = _memory.InternalMutableSpan(apBase, ModbusRegisterMap.WifiRegistersPerAp);
            apSpan.Fill(0);

            MqttTelemetryCodec.EncodePackedAscii(ap.Ssid, apSpan.Slice(0, 16), 32);
            apSpan[16] = unchecked((ushort)ap.Rssi);
            apSpan[17] = (ushort)((ap.Auth << 8) | ap.Chan);

            string[] macHex = ap.Mac.Split(':');
            if (macHex.Length == 6)
            {
                apSpan[18] = (ushort)((Convert.ToByte(macHex[0], 16) << 8) | Convert.ToByte(macHex[1], 16));
                apSpan[19] = (ushort)((Convert.ToByte(macHex[2], 16) << 8) | Convert.ToByte(macHex[3], 16));
                apSpan[20] = (ushort)((Convert.ToByte(macHex[4], 16) << 8) | Convert.ToByte(macHex[5], 16));
            }
        }

        _memory.InternalWrite((ushort)(wifiCtrl + 2), (ushort)simulatedAps.Length);
        _memory.InternalWrite((ushort)(wifiCtrl + 3), 0);
        _memory.InternalWrite((ushort)(wifiCtrl + 1), ModbusRegisterMap.WifiScanStateCompleted);
    }

    private void ProcessWriteFaults(ushort address)
    {
        _writeTransactionCount++;

        if (_faults.TimeoutOnWriteNumber.HasValue && _faults.TimeoutOnWriteNumber.Value == _writeTransactionCount)
        {
            throw new TimeoutException($"Simulated write timeout at transaction #{_writeTransactionCount}.");
        }

        if (_faults.TimeoutOnAddress.HasValue && _faults.TimeoutOnAddress.Value == address)
        {
            throw new TimeoutException($"Simulated write timeout at address 0x{address:X4}.");
        }
    }

    // =========================================================
    // 2. MÁY TRẠNG THÁI STAGING & ATOMIC COMMIT
    // =========================================================

    private void HandleStagingSessionInit(ushort count)
    {
        if (count > ModbusRegisterMap.MaxRules)
        {
            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
            _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.INVALID_PARAMETER);
            throw new ArgumentOutOfRangeException(nameof(count), $"Rule count {count} exceeds MaxRules {ModbusRegisterMap.MaxRules}.");
        }

        _stagedRuleCount = count;
        _memory.InternalWrite(ModbusRegisterMap.RuleCountStagedAddress, count);

        // Phục hồi khỏi trạng thái lỗi hoặc reset về IDLE cho phiên mới
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 0); // IDLE
        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);

        // Xóa sạch Staging tracker cho phiên mới
        Array.Clear(_stagingRegistersWritten, 0, _stagingRegistersWritten.Length);
        _hasCommittedCurrentStaging = false;
    }

    private void HandleStagingRuleWrite(ushort startAddress, ReadOnlySpan<ushort> values)
    {
        int offset = startAddress - ModbusRegisterMap.StagingRuleTableBaseAddress;
        int maxAllowedRegisters = _stagedRuleCount * ModbusRegisterMap.RegistersPerRule;

        // Kiểm tra không ghi vượt quá số lượng rule đã khai báo
        if (offset + values.Length > maxAllowedRegisters)
        {
            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
            _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.INVALID_PARAMETER);
            throw new InvalidOperationException($"Write at offset {offset} with length {values.Length} exceeds declared staged capacity {maxAllowedRegisters} registers.");
        }

        // Ghi vào bộ nhớ RAM Staging
        _memory.WriteRegisters(startAddress, values);

        // Đánh dấu completeness tracker
        for (int i = 0; i < values.Length; i++)
        {
            _stagingRegistersWritten[offset + i] = true;
        }

        // Chuyển sang RECEIVING (1)
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 1);
    }

    private void HandleMqttCertChunkWrite(ReadOnlySpan<ushort> span)
    {
        if (span.Length < ModbusRegisterMap.MqttCertChunkRegisters)
        {
            _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 1);
            return;
        }

        var chunk = TlsCertificateCodec.DecodeChunk(span);

        if (chunk.ChunkIndex == 0)
        {
            _stagedCertBuffer.Clear();
            _stagedCertType = chunk.CertType;
        }

        ushort calculatedCrc = Crc16Modbus.Compute(chunk.Payload);
        if (calculatedCrc != chunk.ChunkCrc16)
        {
            _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 1); // CRC Error
            return;
        }

        _stagedCertBuffer.AddRange(chunk.Payload);
        _memory.InternalWrite(ModbusRegisterMap.MqttCertAckAddress, chunk.ChunkIndex);
        _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 0); // OK
    }

    private void HandleMqttCertCommit(ushort commitCommand)
    {
        if (commitCommand != ModbusRegisterMap.MqttCertCommitMagic)
        {
            _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 1);
            return;
        }

        if (_stagedCertBuffer.Count == 0)
        {
            _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 0);
            return;
        }

        ushort fullCrc = Crc16Modbus.Compute(_stagedCertBuffer.ToArray());
        ushort currentMask = _memory.InternalRead(ModbusRegisterMap.MqttCertActiveTypeMaskAddress);

        switch (_stagedCertType)
        {
            case ModbusRegisterMap.MqttCertTypeRootCa:
                _memory.InternalWrite(ModbusRegisterMap.MqttCertCrcRootCaAddress, fullCrc);
                _memory.InternalWrite(ModbusRegisterMap.MqttCertActiveTypeMaskAddress, (ushort)(currentMask | 0x0001));
                break;
            case ModbusRegisterMap.MqttCertTypeClientCert:
                _memory.InternalWrite(ModbusRegisterMap.MqttCertCrcClientCertAddress, fullCrc);
                _memory.InternalWrite(ModbusRegisterMap.MqttCertActiveTypeMaskAddress, (ushort)(currentMask | 0x0002));
                break;
            case ModbusRegisterMap.MqttCertTypeClientKey:
                _memory.InternalWrite(ModbusRegisterMap.MqttCertCrcClientKeyAddress, fullCrc);
                _memory.InternalWrite(ModbusRegisterMap.MqttCertActiveTypeMaskAddress, (ushort)(currentMask | 0x0004));
                break;
        }

        _stagedCertBuffer.Clear();
        _memory.InternalWrite(ModbusRegisterMap.MqttCertStatusAddress, 0); // OK
    }

    private void HandleMqttGlobalCommit(ushort commitCommand)
    {
        ushort commitBase = _wireLayout.MqttCommit.BaseAddress;
        ushort statusAddr = (ushort)(commitBase + 1);
        ushort errAddr = (ushort)(commitBase + 2);
        ushort activePubAddr = (ushort)(commitBase + 3);
        ushort activeSubAddr = (ushort)(commitBase + 4);
        ushort activeHttpAddr = (ushort)(commitBase + 5);
        ushort activeTcpAddr = (ushort)(commitBase + 6);

        if (commitCommand != ModbusRegisterMap.MqttGlobalCommitMagic)
        {
            _memory.InternalWrite(statusAddr, 3); // ERROR
            _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
            return;
        }

        // Chuyển sang VERIFYING (1)
        _memory.InternalWrite(statusAddr, 1);

        ushort activePubCount = 0;
        ushort activeHttpCount = 0;
        // Kiểm tra Outbound slots (MQTT_PUB BlockKind=0 + HTTP_CLIENT BlockKind=1)
        // Lưu ý: Slot Enabled == 0 không bị kiểm (cho phép xóa trắng 0x0000).
        for (int i = 0; i < _wireLayout.Outbound.Count; i++)
        {
            ushort blockAddr = _wireLayout.Outbound.GetBlockAddress(i);
            ushort control = _memory.InternalRead(blockAddr);
            if ((control & ModbusRegisterMap.MqttControlBitEnabled) != 0)
            {
                // Slot dispatcher guard: bit 11..15 phải bằng 0; BlockKind 2..7 dành riêng (không hợp lệ)
                if ((control & 0xF800) != 0)
                {
                    _memory.InternalWrite(statusAddr, 3); // ERROR
                    _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                    return;
                }

                int blockKind = MqttTelemetryCodec.ReadOutboundBlockKind(control);
                if (blockKind >= 2)
                {
                    _memory.InternalWrite(statusAddr, 3); // ERROR
                    _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                    return;
                }

                if (blockKind == ModbusRegisterMap.OutboundBlockKindHttpClient)
                {
                    ushort methodVal = (ushort)((control >> 1) & 0x03);
                    ushort payloadModeVal = (ushort)((control >> 4) & 0x03);
                    bool useMtls = (control & 0x0040) != 0;
                    bool caSource = (control & 0x0080) != 0;

                    // Firmware V3 HTTP Client strictly accepts PayloadMode = 2 (Custom); 0 & 1 rejected with error 6.
                    if (methodVal == 0 || methodVal == 3 || payloadModeVal != 2 || useMtls || caSource)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                        return;
                    }

                    ushort tagCount = _memory.InternalRead((ushort)(blockAddr + 6));
                    if (tagCount > ModbusRegisterMap.MqttMaxTagsPerBlock)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                        return;
                    }

                    for (int t = 0; t < ModbusRegisterMap.MqttMaxTagsPerBlock; t++)
                    {
                        ushort tagIdx = _memory.InternalRead((ushort)(blockAddr + 7 + t));
                        if (t < tagCount)
                        {
                            if (tagIdx == ModbusRegisterMap.TagIndexNone)
                            {
                                _memory.InternalWrite(statusAddr, 3); // ERROR
                                _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                                return;
                            }
                        }
                        else if (tagIdx != ModbusRegisterMap.TagIndexNone)
                        {
                            _memory.InternalWrite(statusAddr, 3); // ERROR
                            _memory.InternalWrite(errAddr, 6); // INVALID_FIELD (when tag_count==0, all tag_indices must be 0xFFFF)
                            return;
                        }
                    }

                    // +17 (tag_decimals) and +18..+23 (reserved) must be 0
                    // Verify reserved registers (+17 tag_decimals, +18..+19 Reserved = 0)
                    for (int r = 17; r <= 19; r++)
                    {
                        if (_memory.InternalRead((ushort)(blockAddr + r)) != 0)
                        {
                            _memory.InternalWrite(statusAddr, 3); // ERROR
                            _memory.InternalWrite(errAddr, 5); // RESERVED_NONZERO
                            return;
                        }
                    }

                    int urlRegsCount = Math.Min(44, (_blockLimits.HttpUrlMaxChars + 2) / 2);
                    var urlRegs = _memory.ReadRegisters(
                        (ushort)(blockAddr + 20),
                        (ushort)urlRegsCount);
                    string url = MqttTelemetryCodec.DecodePackedAscii(urlRegs);
                    if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpUrl(url, out _, _blockLimits.HttpUrlMaxChars))
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 8); // URL_INVALID
                        return;
                    }

                    var httpTemplateRegs = _memory.ReadRegisters((ushort)(blockAddr + ModbusRegisterMap.MqttHeaderRegisters), ModbusRegisterMap.MqttTemplateRegisters);
                    string httpTemplate = MqttTelemetryCodec.DecodePackedAscii(httpTemplateRegs);
                    if (httpTemplate.Contains("{unit}", StringComparison.Ordinal))
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 6); // INVALID_FIELD (unsupported token)
                        return;
                    }

                    var httpCalc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(httpTemplate, tagCount);
                    if (httpCalc.WorstCaseLength > _blockLimits.HttpBodyMaxChars || httpCalc.IsExceeded)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 4); // SPLC_ERROR_MQTT_TOO_LONG (4)
                        return;
                    }

                    activeHttpCount++;
                }
                else if (blockKind == ModbusRegisterMap.OutboundBlockKindMqttPub)
                {
                    activePubCount++;
                    ushort pubTagCount = _memory.InternalRead((ushort)(blockAddr + 6));
                    if (pubTagCount > ModbusRegisterMap.MqttMaxTagsPerBlock)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 6); // INVALID_FIELD
                        return;
                    }

                    ushort payloadModeVal = (ushort)((control & ModbusRegisterMap.MqttControlPayloadModeMask) >> ModbusRegisterMap.MqttControlPayloadModeShift);
                    if (payloadModeVal == 2) // Custom
                    {
                        var templateRegs = _memory.ReadRegisters((ushort)(blockAddr + ModbusRegisterMap.MqttHeaderRegisters), ModbusRegisterMap.MqttTemplateRegisters);
                        string template = MqttTelemetryCodec.DecodePackedAscii(templateRegs);
                        var calc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(template, Math.Max(1, (int)pubTagCount));
                        if (calc.IsExceeded)
                        {
                            _memory.InternalWrite(statusAddr, 3); // ERROR
                            _memory.InternalWrite(errAddr, 4); // SPLC_ERROR_MQTT_TOO_LONG (4)
                            return;
                        }
                    }
                }
            }
        }

        // Kiểm tra cửa sổ HTTP Headers (0x3900..0x3BFF): slot không phải HTTP hoặc đang tắt phải có toàn bộ 48 regs == 0 (lỗi 5 RESERVED_NONZERO)
        for (int i = 0; i < _wireLayout.HttpHeaders.Count && i < _wireLayout.Outbound.Count; i++)
        {
            ushort blockAddr = _wireLayout.Outbound.GetBlockAddress(i);
            ushort control = _memory.InternalRead(blockAddr);
            bool isEnabledHttp = (control & ModbusRegisterMap.MqttControlBitEnabled) != 0 &&
                                 MqttTelemetryCodec.ReadOutboundBlockKind(control) == ModbusRegisterMap.OutboundBlockKindHttpClient;
            if (!isEnabledHttp)
            {
                ushort hdrAddr = _wireLayout.HttpHeaders.GetBlockAddress(i);
                for (int r = 0; r < _wireLayout.HttpHeaders.Stride; r++)
                {
                    if (_memory.InternalRead((ushort)(hdrAddr + r)) != 0)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 5); // RESERVED_NONZERO
                        return;
                    }
                }
            }
        }

        ushort activeSubCount = 0;
        // Kiểm tra các khối Sub
        for (int i = 0; i < _wireLayout.MqttSubscribe.Count; i++)
        {
            ushort blockAddr = _wireLayout.MqttSubscribe.GetBlockAddress(i);
            ushort control = _memory.InternalRead(blockAddr);
            if ((control & ModbusRegisterMap.MqttSubControlBitEnabled) != 0)
            {
                activeSubCount++;
                // Kiểm tra các offset dự trữ: +1, +7, +88..+127 phải bằng 0x0000 (+5=ValidTagIndex, +6=ErrorTagIndex)
                if (_memory.InternalRead((ushort)(blockAddr + 1)) != 0 ||
                    _memory.InternalRead((ushort)(blockAddr + 7)) != 0)
                {
                    _memory.InternalWrite(statusAddr, 3); // ERROR
                    _memory.InternalWrite(errAddr, 2); // SPLC_ERROR_MQTT_INVALID_CONFIG
                    return;
                }

                for (int r = 88; r < 128; r++)
                {
                    if (_memory.InternalRead((ushort)(blockAddr + r)) != 0)
                    {
                        _memory.InternalWrite(statusAddr, 3); // ERROR
                        _memory.InternalWrite(errAddr, 2); // SPLC_ERROR_MQTT_INVALID_CONFIG
                        return;
                    }
                }
            }
        }

        ushort activeTcpCount = 0;
        for (int i = 0; i < _wireLayout.TcpClient.Count; i++)
        {
            ushort slotAddr = _wireLayout.TcpClient.GetBlockAddress(i);
            ushort control = _memory.InternalRead(slotAddr);
            if ((control & 0x0001) != 0)
            {
                var slotRegs = _memory.ReadRegisters(slotAddr, (ushort)_wireLayout.TcpClient.Stride);
                ushort commitErr = ValidateTcpClientSlotForCommit(slotRegs, (byte)i);
                if (commitErr != 0)
                {
                    _memory.InternalWrite(statusAddr, 3); // ERROR
                    _memory.InternalWrite(errAddr, commitErr);
                    return;
                }
                activeTcpCount++;
            }
        }

        _memory.InternalWrite(activePubAddr, activePubCount);
        _memory.InternalWrite(activeSubAddr, activeSubCount);
        _memory.InternalWrite(activeHttpAddr, activeHttpCount);
        _memory.InternalWrite(activeTcpAddr, activeTcpCount);
        _memory.InternalWrite(errAddr, 0); // OK
        _memory.InternalWrite(statusAddr, 2); // SUCCESS (READY)

        // Reset runtime state for TCP Client slots so OnConnect registration runs with full committed config
        for (int i = 0; i < ModbusRegisterMap.TcpClientMaxBlocks; i++)
        {
            _tcpSlotConnected[i] = false;
            _tcpSlotRegisteredOnConnect[i] = false;
            _tcpSlotInitialConnectPending[i] = true;
            _tcpSlotReconnectElapsedMs[i] = 0;
            _tcpSlotHeartbeatElapsedMs[i] = 0;
            _tcpSlotCyclicElapsedMs[i] = 0;
            _tcpSlotPrevSendVal[i] = 0;
            _tcpSlotDonePulseActive[i] = false;
            _tcpSlotErrorPulseActive[i] = false;
        }
    }

    private static ushort ValidateTcpClientSlotForCommit(ushort[] slotRegs, byte blockIndex)
    {
        ushort control = slotRegs[0];
        if ((control & 0xFFC0) != 0 || slotRegs[19] != 0)
            return 5; // RESERVED_NONZERO

        for (int r = 76; r <= 79; r++)
        {
            if (slotRegs[r] != 0)
                return 5; // RESERVED_NONZERO
        }

        int regModeBits = (control >> 2) & 0x03;
        int payloadModeBits = (control >> 4) & 0x03;
        if (payloadModeBits != 2 || regModeBits > 1)
            return 6; // INVALID_FIELD

        ushort tagCount = slotRegs[10];
        if (tagCount > ModbusRegisterMap.MqttMaxTagsPerBlock)
            return 6;

        if (tagCount == 0)
        {
            for (int t = 0; t < ModbusRegisterMap.MqttMaxTagsPerBlock; t++)
            {
                if (slotRegs[11 + t] != 0xFFFF)
                    return 6;
            }
        }

        var tcpSlot = TcpClientCodec.Decode(slotRegs, blockIndex);
        if (string.IsNullOrWhiteSpace(tcpSlot.RemoteHost))
            return 1; // EMPTY_REQUIRED_HOST

        if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHost(tcpSlot.RemoteHost, out _))
            return 8; // HOST_INVALID

        if (tcpSlot.RemotePort == 0 ||
            (tcpSlot.IsCyclicTrigger && tcpSlot.IntervalSec == 0) ||
            (tcpSlot.RegistrationType == DtuTcpRegistrationType.OnConnect && string.IsNullOrWhiteSpace(tcpSlot.RegistrationPayload)) ||
            (tcpSlot.HeartbeatIntervalSec > 0 && string.IsNullOrWhiteSpace(tcpSlot.HeartbeatPayload)) ||
            tcpSlot.CustomTemplate.Contains("{unit}", StringComparison.Ordinal))
        {
            return 6; // INVALID_FIELD
        }

        var calc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(tcpSlot.CustomTemplate, tagCount);
        if (System.Text.Encoding.UTF8.GetByteCount(tcpSlot.CustomTemplate) > ModbusRegisterMap.TcpSlotTemplateMaxChars ||
            calc.WorstCaseLength > ModbusRegisterMap.TcpSlotTemplateMaxChars ||
            calc.IsExceeded)
        {
            return 4; // TOO_LONG
        }

        return 0;
    }

    private void ExecuteCommitProcess()
    {
        if (_faults.DeviceBusy)
        {
            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
            _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.BUSY);
            return;
        }

        // Chuyển sang VERIFYING (2)
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 2);

        // 1. Kiểm tra Completeness: toàn bộ register đã khai báo đều phải được ghi đầy đủ
        int requiredRegisters = _stagedRuleCount * ModbusRegisterMap.RegistersPerRule;

        for (int i = 0; i < requiredRegisters; i++)
        {
            if (!_stagingRegistersWritten[i])
            {
                // Thiếu payload / hổng chunk!
                _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
                _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.INVALID_PARAMETER);
                return;
            }
        }

        // 2. Chống commit đúp (Idempotent)
        if (_hasCommittedCurrentStaging)
        {
            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 3); // READY
            return;
        }

        // 3. Tính toán và xác minh CRC-16
        ReadOnlySpan<ushort> stagingSpan = _memory.InternalSpan(ModbusRegisterMap.StagingRuleTableBaseAddress, requiredRegisters);
        ushort calculatedCrc = Crc16Modbus.ComputeFromRegisters(stagingSpan);

        if (_faults.CorruptCommitCrc)
        {
            calculatedCrc ^= 0xFFFF; // Gây sai lệch CRC
        }

        ushort expectedCrc = _memory.InternalRead(ModbusRegisterMap.ExpectedCrc16Address);

        if (calculatedCrc == expectedCrc)
        {
            if (!SupportsFloatRules)
            {
                for (int r = 0; r < _stagedRuleCount; r++)
                {
                    var ruleSpan = stagingSpan.Slice(r * ModbusRegisterMap.RegistersPerRule, ModbusRegisterMap.RegistersPerRule);
                    var rule = RegisterCodec.DecodeRuleRecord(ruleSpan);
                    if (rule.IsFloatData)
                    {
                        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
                        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.UNSUPPORTED);
                        return;
                    }
                }
            }

            // CRC KHỚP: Hoán đổi sang Active Table & Ghi Flash
            stagingSpan.CopyTo(_memory.InternalMutableSpan(ModbusRegisterMap.ActiveRuleTableBaseAddress, requiredRegisters));

            _activeVersion++;
            _flash.Commit(_stagedRuleCount, _activeVersion, calculatedCrc, stagingSpan);

            // Cập nhật thông tin Active
            _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, _stagedRuleCount);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, _stagedRuleCount);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, calculatedCrc);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, _activeVersion);

            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 3); // READY
            _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);
            _hasCommittedCurrentStaging = true;
            Array.Clear(_httpSlotElapsedMs);
            Array.Clear(_httpSlotPrevTrigVal);
        }
        else
        {
            // CRC SAI LỆCH: Giữ nguyên Active table cũ, không tăng version, báo lỗi
            _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 4); // ERROR
            _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.CRC_MISMATCH);
            return;
        }

        for (int k = 0; k < ModbusRegisterMap.TcpClientMaxBlocks; k++)
        {
            _tcpSlotConnected[k] = false;
            _tcpSlotRegisteredOnConnect[k] = false;
            _tcpSlotInitialConnectPending[k] = true;
            _tcpSlotReconnectElapsedMs[k] = 0;
            _tcpSlotHeartbeatElapsedMs[k] = 0;
            _tcpSlotCyclicElapsedMs[k] = 0;
            ushort sAddr = (ushort)(ModbusRegisterMap.TcpClientTableBaseAddress + (k * ModbusRegisterMap.TcpClientRegistersPerBlock));
            if ((_memory.InternalRead(sAddr) & 0x0001) != 0)
            {
                var sRegs = _memory.ReadRegisters(sAddr, ModbusRegisterMap.TcpClientRegistersPerBlock);
                var sDto = TcpClientCodec.Decode(sRegs, (byte)k);
                if (sDto.ConnectedTagIndex.HasValue)
                {
                    WriteTagValue(sDto.ConnectedTagIndex.Value, 0);
                }
            }
        }
    }

    private void ExecuteSystemCommand(SPLC_SystemCommand command)
    {
        if (command == SPLC_SystemCommand.REBOOT)
        {
            SoftwareReboot();
            return;
        }

        if (command == SPLC_SystemCommand.FACTORY_RESET)
        {
            FactoryReset();
            _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress, (ushort)SPLC_CommandStatus.DONE);
            _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress + 1, (ushort)SPLC_ErrorCode.NONE);
            return;
        }

        if (command == SPLC_SystemCommand.CLEAR_RULES)
        {
            _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, 0);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, 0);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, 0xFFFF);
            _activeVersion++;
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, _activeVersion);

            _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress, (ushort)SPLC_CommandStatus.DONE);
            _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress + 1, (ushort)SPLC_ErrorCode.NONE);
            return;
        }

        _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress, (ushort)SPLC_CommandStatus.ERROR);
        _memory.InternalWrite(ModbusRegisterMap.SystemCommandResultAddress + 1, (ushort)SPLC_ErrorCode.UNSUPPORTED);
    }

    // =========================================================
    // 3. VÒNG ĐỜI THIẾT BỊ (LIFECYCLE & RESET)
    // =========================================================

    internal void SoftwareReboot()
    {
        IsOnline = false;
        IsRebooting = true;
        _resetReason = SPLC_ResetReason.SOFTWARE;
        _clock.Reset();

        // Xóa Staging RAM chưa commit
        Array.Clear(_stagingRegistersWritten, 0, _stagingRegistersWritten.Length);
        _memory.InternalClear(ModbusRegisterMap.StagingRuleTableBaseAddress, ModbusRegisterMap.StagingRuleTableMaxLength);
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 0); // IDLE
        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);

        // Khôi phục Active Table từ Flash
        RestoreFromFlashIfAvailable();

        UpdateHealthRegisters();
        IsRebooting = false;
        IsOnline = true;
    }

    internal void PowerCycle()
    {
        IsOnline = false;
        _resetReason = SPLC_ResetReason.POWER_ON;
        _clock.Reset();

        // Xóa RAM hoàn toàn
        Array.Clear(_stagingRegistersWritten, 0, _stagingRegistersWritten.Length);
        _memory.InternalClear(ModbusRegisterMap.StagingRuleTableBaseAddress, ModbusRegisterMap.StagingRuleTableMaxLength);
        _memory.InternalClear(ModbusRegisterMap.ActiveRuleTableBaseAddress, ModbusRegisterMap.ActiveRuleTableMaxLength);

        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 0); // IDLE
        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);
        _memory.InternalWrite(ModbusRegisterMap.RuleCountStagedAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.ExpectedCrc16Address, 0xFFFF);

        // Khôi phục Active Table từ Flash
        RestoreFromFlashIfAvailable();

        _lastModbusRequestTickMs = 0;
        _hasReceivedFirstModbusRequest = false;
        _isMqttConnected = false;
        ResetDtuState();

        UpdateHealthRegisters();
        UpdateSystemRegisters();
        IsOnline = true;
    }

    internal void FactoryReset()
    {
        _flash.Clear();

        _activeVersion = 0;
        _stagedRuleCount = 0;
        _hasCommittedCurrentStaging = false;

        Array.Clear(_stagingRegistersWritten, 0, _stagingRegistersWritten.Length);
        _memory.InternalClear(ModbusRegisterMap.ActiveRuleTableBaseAddress, ModbusRegisterMap.ActiveRuleTableMaxLength);
        _memory.InternalClear(ModbusRegisterMap.StagingRuleTableBaseAddress, ModbusRegisterMap.StagingRuleTableMaxLength);

        _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, 0);
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, 0xFFFF);
        _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, _activeVersion);
        _memory.InternalWrite(ModbusRegisterMap.ConfigStatusAddress, 0); // IDLE
        _memory.InternalWrite(ModbusRegisterMap.ConfigErrorCodeAddress, (ushort)SPLC_ErrorCode.NONE);

        // Bảo toàn Device Descriptor nguyên vẹn
        InitializeHardwareDescriptor();
        UpdateHealthRegisters();
    }

    private void RestoreFromFlashIfAvailable()
    {
        if (_flash.HasCommittedData)
        {
            if (_flash.Load(out ushort count, out ushort version, out ushort crc,
                _memory.InternalMutableSpan(ModbusRegisterMap.ActiveRuleTableBaseAddress, _flash.StoredRuleCount * 16)))
            {
                _activeVersion = version;
                _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, count);
                _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, count);
                _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, crc);
                _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, version);
            }
        }
        else
        {
            _activeVersion = 0;
            _memory.InternalWrite(ModbusRegisterMap.RuleTableInfoAddress, 0);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCountAddress, 0);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleCrc16Address, 0xFFFF);
            _memory.InternalWrite(ModbusRegisterMap.ActiveRuleVersionAddress, 0);
        }
    }

    private void EnsureOnline()
    {
        if (!IsOnline || _faults.CableDisconnected)
        {
            throw new IOException("Simulated USB CDC communication failure: Device is offline or cable disconnected.");
        }
    }

    internal bool IsStagingRegisterWritten(int index) =>
        index >= 0 && index < _stagingRegistersWritten.Length && _stagingRegistersWritten[index];

    /// <summary>
    /// Giả lập Modbus Master bên ngoài (SCADA/HMI) gửi yêu cầu FC03 đọc thanh ghi qua cổng RS-485 Slave.
    /// Tra cứu trong bảng ánh xạ Modbus Slave tại 0x1500 và trả về giá trị Tag nội bộ trong sandbox an toàn.
    /// </summary>
    /// <summary>
    /// Phương thức hỗ trợ kiểm thử nội bộ để ghi trực tiếp vào bộ nhớ giả lập.
    /// </summary>
    public void InternalWriteRegisters(ushort startAddress, ushort[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            _memory.InternalWrite((ushort)(startAddress + i), values[i]);
        }
    }

    private void ValidateSlavePort(byte portIndex, byte slaveId)
    {
        var portBuffer = _memory.ReadRegisters(
            _wireLayout.Rs485Ports.BaseAddress,
            (ushort)(_wireLayout.Rs485Ports.Count * _wireLayout.Rs485Ports.Stride));
        var ports = ModbusPortConfigCodec.DecodeAllPorts(portBuffer);

        var targetPort = ports.FirstOrDefault(p => p.PortIndex == portIndex);
        if (targetPort == null || !targetPort.Enabled || targetPort.Role != ModbusPortRole.Slave)
        {
            throw new InvalidOperationException($"Port {portIndex + 1} is not configured or not running in Modbus Slave mode.");
        }

        if (targetPort.SlaveId != slaveId)
        {
            throw new InvalidOperationException($"Slave ID mismatch on Port {portIndex + 1}. Expected: {targetPort.SlaveId}, Received: {slaveId}.");
        }
    }

    private ushort ReadFixedHoldingRegister(ushort addr, TagLayoutMap layout)
    {
        // 0x0000: DI_WORD (Packed DI0..DI15)
        if (addr == ModbusSlaveFixedMap.DiWordAddress)
        {
            ushort diWord = 0;
            for (int b = 0; b < Math.Min(16, (int)layout.DiCount); b++)
            {
                if (ReadTagValue((ushort)(layout.DiBase + b)) != 0)
                {
                    diWord |= (ushort)(1 << b);
                }
            }
            return diWord;
        }

        // 0x0001: DO_WORD (Packed DO0..DO15)
        if (addr == ModbusSlaveFixedMap.DoWordAddress)
        {
            ushort doWord = 0;
            for (int b = 0; b < Math.Min(16, (int)layout.DoCount); b++)
            {
                if (ReadTagValue((ushort)(layout.DoBase + b)) != 0)
                {
                    doWord |= (ushort)(1 << b);
                }
            }
            return doWord;
        }

        // 0x0002..0x0003: VFLAG_DWORD (Packed VFLAG0..VFLAG31)
        if (addr >= ModbusSlaveFixedMap.VflagDWordAddress && addr < ModbusSlaveFixedMap.VflagDWordAddress + 2)
        {
            uint vflagDWord = 0;
            for (int b = 0; b < Math.Min(32, (int)layout.VflagCount); b++)
            {
                if (ReadTagValue((ushort)(layout.VflagBase + b)) != 0)
                {
                    vflagDWord |= (1u << b);
                }
            }

            if (addr == ModbusSlaveFixedMap.VflagDWordAddress)
            {
                return (ushort)(vflagDWord >> 16);
            }
            return (ushort)(vflagDWord & 0xFFFF);
        }

        // 0x0010..0x0017: AI0..AI3 (Float32, 2 regs/ch)
        if (addr >= ModbusSlaveFixedMap.AiBaseAddress && addr < ModbusSlaveFixedMap.AiBaseAddress + ModbusSlaveFixedMap.AiTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.AiBaseAddress;
            int chIndex = offset / 2;
            int regIndex = offset % 2;
            if (chIndex < layout.AiCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.AiBase + chIndex) * 2 + regIndex);
                return _memory.ReadRegisters(tagRegAddr, 1)[0];
            }
            return 0;
        }

        // 0x0020..0x005F: VREG0..VREG31 (32-bit, 2 regs/var)
        if (addr >= ModbusSlaveFixedMap.VregBaseAddress && addr < ModbusSlaveFixedMap.VregBaseAddress + ModbusSlaveFixedMap.VregTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.VregBaseAddress;
            int varIndex = offset / 2;
            int regIndex = offset % 2;
            if (varIndex < layout.VregCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.VregBase + varIndex) * 2 + regIndex);
                return _memory.ReadRegisters(tagRegAddr, 1)[0];
            }
            return 0;
        }

        // 0x0060..0x009F: VREG_R0..VREG_R31 (Retentive 32-bit, 2 regs/var)
        if (addr >= ModbusSlaveFixedMap.VregRetainBaseAddress && addr < ModbusSlaveFixedMap.VregRetainBaseAddress + ModbusSlaveFixedMap.VregRetainTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.VregRetainBaseAddress;
            int varIndex = offset / 2;
            int regIndex = offset % 2;
            if (varIndex < layout.VregRetainCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.VregRetainBase + varIndex) * 2 + regIndex);
                return _memory.ReadRegisters(tagRegAddr, 1)[0];
            }
            return 0;
        }

        // 0x00A0..0x00AF: COUNTER0..COUNTER7 (Int32 PV, 2 regs/unit)
        if (addr >= ModbusSlaveFixedMap.CounterBaseAddress && addr < ModbusSlaveFixedMap.CounterBaseAddress + ModbusSlaveFixedMap.CounterTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.CounterBaseAddress;
            int unitIndex = offset / 2;
            int regIndex = offset % 2;
            if (unitIndex < layout.CounterCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.CounterBase + unitIndex) * 2 + regIndex);
                return _memory.ReadRegisters(tagRegAddr, 1)[0];
            }
            return 0;
        }

        // 0x00F0..0x00FF: SYS_DIAG (Uptime, Scan ms, Diag state, RTC)
        if (addr >= ModbusSlaveFixedMap.SystemDiagBaseAddress && addr < ModbusSlaveFixedMap.SystemDiagBaseAddress + ModbusSlaveFixedMap.SystemDiagTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.SystemDiagBaseAddress;
            UpdateHealthRegisters();
            UpdateRtcRegisters();
            if (offset == 0) return _memory.InternalRead(0x0800); // Uptime High Word
            if (offset == 1) return _memory.InternalRead(0x0801); // Uptime Low Word
            if (offset == 2) return _memory.InternalRead(0x0807); // Scan Time ms
            if (offset == 3) return _memory.InternalRead(ModbusRegisterMap.DiagStateAddress);
            if (offset >= 4 && offset < 4 + ModbusRegisterMap.RtcClockLength)
            {
                return _memory.InternalRead((ushort)(ModbusRegisterMap.RtcClockAddress + (offset - 4)));
            }
            return 0;
        }

        throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Modbus address 0x{addr:X04} is not valid in Slave Fixed Register Map.");
    }

    private static int GetHoldingRegisterPartition(ushort addr)
    {
        if (addr == ModbusSlaveFixedMap.DiWordAddress) return 1;
        if (addr == ModbusSlaveFixedMap.DoWordAddress) return 2;
        if (addr >= ModbusSlaveFixedMap.VflagDWordAddress && addr < ModbusSlaveFixedMap.VflagDWordAddress + 2) return 3;
        if (addr >= ModbusSlaveFixedMap.AiBaseAddress && addr < ModbusSlaveFixedMap.AiBaseAddress + ModbusSlaveFixedMap.AiTotalRegisters) return 4;
        if (addr >= ModbusSlaveFixedMap.VregBaseAddress && addr < ModbusSlaveFixedMap.VregBaseAddress + ModbusSlaveFixedMap.VregTotalRegisters) return 5;
        if (addr >= ModbusSlaveFixedMap.VregRetainBaseAddress && addr < ModbusSlaveFixedMap.VregRetainBaseAddress + ModbusSlaveFixedMap.VregRetainTotalRegisters) return 6;
        if (addr >= ModbusSlaveFixedMap.CounterBaseAddress && addr < ModbusSlaveFixedMap.CounterBaseAddress + ModbusSlaveFixedMap.CounterTotalRegisters) return 7;
        if (addr >= ModbusSlaveFixedMap.SystemDiagBaseAddress && addr < ModbusSlaveFixedMap.SystemDiagBaseAddress + ModbusSlaveFixedMap.SystemDiagTotalRegisters) return 8;
        return -1;
    }

    private static void ValidateHoldingRegisterWritable(ushort addr)
    {
        if (addr == ModbusSlaveFixedMap.DiWordAddress)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Address 0x{addr:X04} (DI_WORD) is Read-Only.");
        }

        if (addr >= ModbusSlaveFixedMap.AiBaseAddress && addr < ModbusSlaveFixedMap.AiBaseAddress + ModbusSlaveFixedMap.AiTotalRegisters)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Address 0x{addr:X04} (AI) is Read-Only.");
        }

        if (addr >= ModbusSlaveFixedMap.SystemDiagBaseAddress && addr < ModbusSlaveFixedMap.SystemDiagBaseAddress + ModbusSlaveFixedMap.SystemDiagTotalRegisters)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Address 0x{addr:X04} (SYS_DIAG) is Read-Only.");
        }

        bool isWritable =
            addr == ModbusSlaveFixedMap.DoWordAddress ||
            (addr >= ModbusSlaveFixedMap.VflagDWordAddress && addr < ModbusSlaveFixedMap.VflagDWordAddress + 2) ||
            (addr >= ModbusSlaveFixedMap.VregBaseAddress && addr < ModbusSlaveFixedMap.VregBaseAddress + ModbusSlaveFixedMap.VregTotalRegisters) ||
            (addr >= ModbusSlaveFixedMap.VregRetainBaseAddress && addr < ModbusSlaveFixedMap.VregRetainBaseAddress + ModbusSlaveFixedMap.VregRetainTotalRegisters) ||
            (addr >= ModbusSlaveFixedMap.CounterBaseAddress && addr < ModbusSlaveFixedMap.CounterBaseAddress + ModbusSlaveFixedMap.CounterTotalRegisters);

        if (!isWritable)
        {
            throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Modbus address 0x{addr:X04} is not valid in Slave Fixed Register Map.");
        }
    }

    private void WriteFixedHoldingRegister(ushort addr, ushort val, TagLayoutMap layout)
    {
        if (addr == ModbusSlaveFixedMap.DoWordAddress)
        {
            for (int b = 0; b < Math.Min(16, (int)layout.DoCount); b++)
            {
                bool bitOn = (val & (1 << b)) != 0;
                WriteTagValue((ushort)(layout.DoBase + b), bitOn ? 1 : 0);
            }
            return;
        }

        if (addr == ModbusSlaveFixedMap.VflagDWordAddress)
        {
            // Bits 16..31
            for (int b = 0; b < Math.Min(16, Math.Max(0, layout.VflagCount - 16)); b++)
            {
                bool bitOn = (val & (1 << b)) != 0;
                WriteTagValue((ushort)(layout.VflagBase + 16 + b), bitOn ? 1 : 0);
            }
            return;
        }

        if (addr == (ushort)(ModbusSlaveFixedMap.VflagDWordAddress + 1))
        {
            // Bits 0..15
            for (int b = 0; b < Math.Min(16, (int)layout.VflagCount); b++)
            {
                bool bitOn = (val & (1 << b)) != 0;
                WriteTagValue((ushort)(layout.VflagBase + b), bitOn ? 1 : 0);
            }
            return;
        }

        if (addr >= ModbusSlaveFixedMap.VregBaseAddress && addr < ModbusSlaveFixedMap.VregBaseAddress + ModbusSlaveFixedMap.VregTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.VregBaseAddress;
            int varIndex = offset / 2;
            int regIndex = offset % 2;
            if (varIndex < layout.VregCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.VregBase + varIndex) * 2 + regIndex);
                _memory.InternalWrite(tagRegAddr, val);
            }
            return;
        }

        if (addr >= ModbusSlaveFixedMap.VregRetainBaseAddress && addr < ModbusSlaveFixedMap.VregRetainBaseAddress + ModbusSlaveFixedMap.VregRetainTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.VregRetainBaseAddress;
            int varIndex = offset / 2;
            int regIndex = offset % 2;
            if (varIndex < layout.VregRetainCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.VregRetainBase + varIndex) * 2 + regIndex);
                _memory.InternalWrite(tagRegAddr, val);
            }
            return;
        }

        if (addr >= ModbusSlaveFixedMap.CounterBaseAddress && addr < ModbusSlaveFixedMap.CounterBaseAddress + ModbusSlaveFixedMap.CounterTotalRegisters)
        {
            int offset = addr - ModbusSlaveFixedMap.CounterBaseAddress;
            int unitIndex = offset / 2;
            int regIndex = offset % 2;
            if (unitIndex < layout.CounterCount)
            {
                ushort tagRegAddr = (ushort)(ModbusRegisterMap.RuntimeTagValuesBaseAddress + (layout.CounterBase + unitIndex) * 2 + regIndex);
                _memory.InternalWrite(tagRegAddr, val);
            }
            return;
        }
    }

    /// <summary>
    /// Giả lập Modbus Master đọc các thanh ghi giữ (FC 03) từ cổng RS-485 Slave theo bản đồ địa chỉ cố định.
    /// </summary>
    public Task<ushort[]> ExecuteSlaveReadHoldingRegistersAsync(
        byte portIndex,
        byte slaveId,
        ushort modbusAddress,
        ushort count,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureOnline();
        ValidateSlavePort(portIndex, slaveId);

        if (count == 0 || count > 125)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Count {count} must be between 1 and 125.");
        }

        ushort endAddress = (ushort)(modbusAddress + count - 1);
        int startPart = GetHoldingRegisterPartition(modbusAddress);
        int endPart = GetHoldingRegisterPartition(endAddress);
        if (startPart == -1 || endPart == -1 || startPart != endPart)
        {
            throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Request range 0x{modbusAddress:X04}..0x{endAddress:X04} is invalid or spans across partition boundaries.");
        }

        var layout = GetTagLayout();

        // Kiểm tra tính hợp lệ của toàn bộ dải trước khi đọc
        for (ushort i = 0; i < count; i++)
        {
            ushort addr = (ushort)(modbusAddress + i);
            _ = ReadFixedHoldingRegister(addr, layout);
        }

        var result = new ushort[count];
        for (ushort i = 0; i < count; i++)
        {
            ushort addr = (ushort)(modbusAddress + i);
            result[i] = ReadFixedHoldingRegister(addr, layout);
        }

        return Task.FromResult(result);
    }

    /// <summary>
    /// Giả lập Modbus Master gửi yêu cầu FC06/FC16 ghi thanh ghi giữ qua cổng RS-485 Slave.
    /// Áp dụng cơ chế Sandbox: Cấm ghi ngõ vào vật lý/cảm biến (Exception 0x03), cấm ghi ngoài bản đồ cố định (Exception 0x02).
    /// </summary>
    public Task ExecuteSlaveWriteHoldingRegistersAsync(
        byte portIndex,
        byte slaveId,
        ushort modbusAddress,
        ushort[] values,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureOnline();
        ValidateSlavePort(portIndex, slaveId);

        if (values == null || values.Length == 0 || values.Length > 123)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Values count must be between 1 and 123.");
        }

        ushort endAddress = (ushort)(modbusAddress + values.Length - 1);
        int startPart = GetHoldingRegisterPartition(modbusAddress);
        int endPart = GetHoldingRegisterPartition(endAddress);
        if (startPart == -1 || endPart == -1 || startPart != endPart)
        {
            throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Request range 0x{modbusAddress:X04}..0x{endAddress:X04} is invalid or spans across partition boundaries.");
        }

        var layout = GetTagLayout();

        // 1. Kiểm tra tính hợp lệ và quyền ghi cho toàn bộ khối thanh ghi (Atomic check)
        for (int i = 0; i < values.Length; i++)
        {
            ushort addr = (ushort)(modbusAddress + i);
            ValidateHoldingRegisterWritable(addr);
        }

        // 2. Thực hiện ghi giá trị
        for (int i = 0; i < values.Length; i++)
        {
            ushort addr = (ushort)(modbusAddress + i);
            WriteFixedHoldingRegister(addr, values[i], layout);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Giả lập Modbus Master đọc trạng thái các chân ngõ vào số DI0..DI15 (FC 02) theo địa chỉ bit cố định.
    /// </summary>
    public Task<bool[]> ExecuteSlaveReadDiscreteInputsAsync(
        byte portIndex,
        byte slaveId,
        ushort inputAddress,
        ushort count,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureOnline();
        ValidateSlavePort(portIndex, slaveId);

        if (count == 0 || count > 2000)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Count {count} must be between 1 and 2000.");
        }

        if (inputAddress < ModbusSlaveFixedMap.DiscreteInputsDiBaseAddress ||
            (inputAddress + count) > (ModbusSlaveFixedMap.DiscreteInputsDiBaseAddress + ModbusSlaveFixedMap.DiscreteInputsDiCount))
        {
            throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Input address range {inputAddress}..{inputAddress + count - 1} is out of bounds.");
        }

        var layout = GetTagLayout();
        var result = new bool[count];
        for (int i = 0; i < count; i++)
        {
            int diIdx = (inputAddress - ModbusSlaveFixedMap.DiscreteInputsDiBaseAddress) + i;
            if (diIdx < layout.DiCount)
            {
                result[i] = ReadTagValue((ushort)(layout.DiBase + diIdx)) != 0;
            }
        }

        return Task.FromResult(result);
    }

    /// <summary>
    /// Giả lập Modbus Master đọc trạng thái Coils (FC 01) DO0..DO15 hoặc VFLAG0..VFLAG31 theo địa chỉ bit cố định.
    /// </summary>
    public Task<bool[]> ExecuteSlaveReadCoilsAsync(
        byte portIndex,
        byte slaveId,
        ushort coilAddress,
        ushort count,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureOnline();
        ValidateSlavePort(portIndex, slaveId);

        if (count == 0 || count > 2000)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Count {count} must be between 1 and 2000.");
        }

        var layout = GetTagLayout();
        var result = new bool[count];

        // Vùng DO: 0x0000 .. 0x000F
        if (coilAddress >= ModbusSlaveFixedMap.CoilsDoBaseAddress &&
            (coilAddress + count) <= (ModbusSlaveFixedMap.CoilsDoBaseAddress + ModbusSlaveFixedMap.CoilsDoCount))
        {
            for (int i = 0; i < count; i++)
            {
                int doIdx = (coilAddress - ModbusSlaveFixedMap.CoilsDoBaseAddress) + i;
                if (doIdx < layout.DoCount)
                {
                    result[i] = ReadTagValue((ushort)(layout.DoBase + doIdx)) != 0;
                }
            }
            return Task.FromResult(result);
        }

        // Vùng VFLAG: 0x0064 .. 0x0083 (100 .. 131)
        if (coilAddress >= ModbusSlaveFixedMap.CoilsVflagBaseAddress &&
            (coilAddress + count) <= (ModbusSlaveFixedMap.CoilsVflagBaseAddress + ModbusSlaveFixedMap.CoilsVflagCount))
        {
            for (int i = 0; i < count; i++)
            {
                int vfIdx = (coilAddress - ModbusSlaveFixedMap.CoilsVflagBaseAddress) + i;
                if (vfIdx < layout.VflagCount)
                {
                    result[i] = ReadTagValue((ushort)(layout.VflagBase + vfIdx)) != 0;
                }
            }
            return Task.FromResult(result);
        }

        throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Coil address range {coilAddress}..{coilAddress + count - 1} is out of bounds.");
    }

    /// <summary>
    /// Giả lập Modbus Master ghi trạng thái Coils (FC 05/15) DO0..DO15 hoặc VFLAG0..VFLAG31 theo địa chỉ bit cố định.
    /// </summary>
    public Task ExecuteSlaveWriteCoilsAsync(
        byte portIndex,
        byte slaveId,
        ushort coilAddress,
        bool[] values,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureOnline();
        ValidateSlavePort(portIndex, slaveId);

        if (values == null || values.Length == 0 || values.Length > 1968)
        {
            throw new InvalidOperationException($"Modbus Exception 0x03 (ILLEGAL_DATA_VALUE): Values count must be between 1 and 1968.");
        }

        var layout = GetTagLayout();
        int count = values.Length;

        // Vùng DO: 0x0000 .. 0x000F
        if (coilAddress >= ModbusSlaveFixedMap.CoilsDoBaseAddress &&
            (coilAddress + count) <= (ModbusSlaveFixedMap.CoilsDoBaseAddress + ModbusSlaveFixedMap.CoilsDoCount))
        {
            for (int i = 0; i < count; i++)
            {
                int doIdx = (coilAddress - ModbusSlaveFixedMap.CoilsDoBaseAddress) + i;
                if (doIdx < layout.DoCount)
                {
                    WriteTagValue((ushort)(layout.DoBase + doIdx), values[i] ? 1 : 0);
                }
            }
            return Task.CompletedTask;
        }

        // Vùng VFLAG: 0x0064 .. 0x0083
        if (coilAddress >= ModbusSlaveFixedMap.CoilsVflagBaseAddress &&
            (coilAddress + count) <= (ModbusSlaveFixedMap.CoilsVflagBaseAddress + ModbusSlaveFixedMap.CoilsVflagCount))
        {
            for (int i = 0; i < count; i++)
            {
                int vfIdx = (coilAddress - ModbusSlaveFixedMap.CoilsVflagBaseAddress) + i;
                if (vfIdx < layout.VflagCount)
                {
                    WriteTagValue((ushort)(layout.VflagBase + vfIdx), values[i] ? 1 : 0);
                }
            }
            return Task.CompletedTask;
        }

        throw new InvalidOperationException($"Modbus Exception 0x02 (ILLEGAL_DATA_ADDRESS): Coil address range {coilAddress}..{coilAddress + count - 1} is out of bounds.");
    }

    /// <summary>
    /// Kích hoạt thủ công một giao dịch HTTP Client ở chu kỳ quét tiếp theo (dùng cho chế độ Event / OnDataReceived).
    /// </summary>
    public void TriggerDtuHttp()
    {
        _dtuHttpManualTriggerPending = true;
    }

    /// <summary>
    /// Kích hoạt thủ công một gói tin gửi qua TCP Client ở chu kỳ quét tiếp theo.
    /// </summary>
    /// <param name="payload">Nội dung tùy chọn cần gửi (mặc định gửi chuỗi dữ liệu chuẩn).</param>
    public void TriggerDtuTcp(string? payload = null)
    {
        _dtuTcpManualSendPending = true;
        _dtuTcpManualPayload = payload;
    }

    private void ResetDtuState()
    {
        _dtuTcpHeartbeatElapsedMs = 0;
        _dtuTcpReconnectElapsedMs = 0;
        _dtuTcpConnected = false;
        _dtuTcpRegisteredOnConnect = false;
        _dtuHttpManualTriggerPending = false;
        _dtuTcpManualSendPending = false;
        _dtuTcpManualPayload = null;
        _dtuTcpDonePulseActive = false;
        _dtuPrevTcpSendVal = 0;
        DtuHttpRequestCount = 0;
        DtuHttpLastStatusCode = 0;
        DtuTcpSendCount = 0;
        DtuLastError = string.Empty;
        DtuTransport.DisconnectTcp();
    }

    private void ExecuteDtuStep(uint deltaMs)
    {
        bool hasOptionAHttpSlots = ExecuteOptionAHttpSlotsStep(deltaMs);
        ExecuteIndependentTcpSlotsStep(deltaMs);

        var routingSpan = _memory.InternalMutableSpan(
            _wireLayout.DtuRouting.BaseAddress,
            _wireLayout.DtuRouting.Stride);

        // Zero-allocation fast path when DTU is disabled
        if ((routingSpan[0] & DtuConfigCodec.RoutingControlBitEnabled) == 0)
        {
            return;
        }

        var dtu = new DtuConfigDto();
        DtuConfigCodec.DecodeRouting(routingSpan, dtu);

        var tcpSpan = _memory.InternalMutableSpan(
            _wireLayout.DtuTcp.BaseAddress,
            _wireLayout.DtuTcp.Stride);
        dtu.TcpConfig = DtuConfigCodec.DecodeTcp(tcpSpan);

        if (_dtuTcpDonePulseActive && dtu.TcpDoneTagIndex.HasValue)
        {
            WriteTagValue(dtu.TcpDoneTagIndex.Value, 0);
            _dtuTcpDonePulseActive = false;
        }

        // B. TCP Client Execution
        if (dtu.TcpConfig.Enabled || dtu.UplinkMode == DtuUplinkMode.TcpClient)
        {
            bool tcpSendTagRising = false;
            if (dtu.TcpSendTagIndex.HasValue)
            {
                int sendVal = ReadTagValue(dtu.TcpSendTagIndex.Value);
                if (_dtuPrevTcpSendVal == 0 && sendVal != 0)
                {
                    tcpSendTagRising = true;
                }
                _dtuPrevTcpSendVal = sendVal;
            }
            else
            {
                _dtuPrevTcpSendVal = 0;
            }

            if (!_dtuTcpConnected)
            {
                bool shouldAttemptConnect = _dtuTcpReconnectElapsedMs == 0 ||
                    _dtuTcpReconnectElapsedMs >= (ulong)Math.Max((ushort)1, dtu.TcpConfig.ReconnectDelaySec) * 1000UL;

                if (!shouldAttemptConnect)
                {
                    _dtuTcpReconnectElapsedMs += deltaMs;
                }
                else
                {
                    _dtuTcpReconnectElapsedMs = deltaMs;
                    var connRes = DtuTransport.EnsureTcpConnected(dtu.TcpConfig);
                    if (connRes.IsSuccess)
                    {
                        _dtuTcpConnected = true;
                        _dtuTcpReconnectElapsedMs = 0;
                        DtuLastError = string.Empty;

                        if (dtu.TcpErrorTagIndex.HasValue)
                        {
                            WriteTagValue(dtu.TcpErrorTagIndex.Value, 0);
                        }

                        if (!_dtuTcpRegisteredOnConnect &&
                            dtu.TcpConfig.RegistrationType == DtuTcpRegistrationType.OnConnect &&
                            !string.IsNullOrEmpty(dtu.TcpConfig.RegistrationPayload))
                        {
                            var regRes = DtuTransport.SendTcp(dtu.TcpConfig, dtu.TcpConfig.RegistrationPayload + "\r\n");
                            if (regRes.IsSuccess)
                            {
                                _dtuTcpRegisteredOnConnect = true;
                                DtuTcpSendCount++;
                            }
                            else
                            {
                                _dtuTcpConnected = false;
                                DtuLastError = regRes.ErrorMessage ?? "TCP registration failed";
                                if (dtu.TcpErrorTagIndex.HasValue)
                                {
                                    WriteTagValue(dtu.TcpErrorTagIndex.Value, 1);
                                }
                            }
                        }
                    }
                    else
                    {
                        _dtuTcpConnected = false;
                        DtuLastError = connRes.ErrorMessage ?? "TCP connect failed";
                        if (dtu.TcpErrorTagIndex.HasValue)
                        {
                            WriteTagValue(dtu.TcpErrorTagIndex.Value, 1);
                        }
                    }
                }
            }

            if (_dtuTcpConnected)
            {
                // Manual send trigger or tag-driven rising edge trigger
                if (_dtuTcpManualSendPending || tcpSendTagRising)
                {
                    _dtuTcpManualSendPending = false;
                    string? manualOverride = _dtuTcpManualPayload;
                    _dtuTcpManualPayload = null;
                    string frame = BuildSimulatedTcpFrame(dtu, manualOverride);
                    SendTcpFrameWithStatus(dtu, frame);
                }

                // Periodic Heartbeat
                if (_dtuTcpConnected && dtu.TcpConfig.HeartbeatIntervalSec > 0 && !string.IsNullOrEmpty(dtu.TcpConfig.HeartbeatPayload))
                {
                    _dtuTcpHeartbeatElapsedMs += deltaMs;
                    ulong hbMs = (ulong)dtu.TcpConfig.HeartbeatIntervalSec * 1000UL;
                    if (_dtuTcpHeartbeatElapsedMs >= hbMs)
                    {
                        _dtuTcpHeartbeatElapsedMs %= hbMs;
                        SendTcpFrameWithStatus(dtu, dtu.TcpConfig.HeartbeatPayload + "\r\n");
                    }
                }
            }
            else
            {
                _dtuTcpManualSendPending = false;
                _dtuTcpManualPayload = null;
            }

            if (dtu.TcpConnectedTagIndex.HasValue)
            {
                WriteTagValue(dtu.TcpConnectedTagIndex.Value, _dtuTcpConnected ? 1 : 0);
            }
        }
    }

    private bool ExecuteOptionAHttpSlotsStep(uint deltaMs)
    {
        bool anyActive = false;
        bool manualTrig = _dtuHttpManualTriggerPending;

        for (int i = 0; i < _wireLayout.Outbound.Count; i++)
        {
            ushort blockAddr = _wireLayout.Outbound.GetBlockAddress(i);
            ushort control = _memory.InternalRead(blockAddr);
            if ((control & ModbusRegisterMap.MqttControlBitEnabled) == 0
                || MqttTelemetryCodec.ReadOutboundBlockKind(control) != ModbusRegisterMap.OutboundBlockKindHttpClient)
            {
                _httpSlotPrevTrigVal[i] = 0;
                _httpSlotElapsedMs[i] = 0;
                _httpSlotDonePulseActive[i] = false;
                _httpSlotErrorPulseActive[i] = false;
                continue;
            }

            anyActive = true;
            var slotSpan = _memory.InternalMutableSpan(blockAddr, _wireLayout.Outbound.Stride);
            var slot = MqttTelemetryCodec.DecodeHttpBlock(slotSpan, (byte)i, _wireLayout.Outbound.Stride);
            if (i < _wireLayout.HttpHeaders.Count)
            {
                var hdrSpan = _memory.InternalSpan(_wireLayout.HttpHeaders.GetBlockAddress(i), _wireLayout.HttpHeaders.Stride);
                slot.CustomHeaders = MqttTelemetryCodec.DecodeHttpHeadersWindow(hdrSpan);
            }

            if (_httpSlotDonePulseActive[i] && slot.DoneTagIndex.HasValue)
            {
                WriteTagValue(slot.DoneTagIndex.Value, 0);
                _httpSlotDonePulseActive[i] = false;
            }
            if (_httpSlotErrorPulseActive[i] && slot.ErrorTagIndex.HasValue)
            {
                WriteTagValue(slot.ErrorTagIndex.Value, 0);
                _httpSlotErrorPulseActive[i] = false;
            }

            bool shouldSend = manualTrig;
            int trigVal = 0;
            if (slot.TrigTagIndex.HasValue)
            {
                trigVal = ReadTagValue(slot.TrigTagIndex.Value);
                if (_httpSlotPrevTrigVal[i] == 0 && trigVal != 0)
                    shouldSend = true;
                _httpSlotPrevTrigVal[i] = trigVal;
            }
            else
            {
                _httpSlotPrevTrigVal[i] = 0;
            }

            if (slot.TriggerMode == DtuHttpTriggerMode.Periodic && slot.PeriodicIntervalSec > 0)
            {
                bool cyclicEnabled = !slot.TrigTagIndex.HasValue || trigVal != 0;
                if (cyclicEnabled)
                {
                    _httpSlotElapsedMs[i] += deltaMs;
                    ulong intervalMs = (ulong)slot.PeriodicIntervalSec * 1000UL;
                    if (_httpSlotElapsedMs[i] >= intervalMs)
                    {
                        _httpSlotElapsedMs[i] %= intervalMs;
                        shouldSend = true;
                    }
                }
                else
                {
                    _httpSlotElapsedMs[i] = 0;
                }
            }

            if (!shouldSend) continue;

            if (slot.BusyTagIndex.HasValue)
                WriteTagValue(slot.BusyTagIndex.Value, 1);

            string payload = BuildSimulatedHttpSlotPayload(slot);
            var resp = DtuTransport.SendHttp(slot, payload);
            DtuHttpRequestCount++;
            DtuHttpLastStatusCode = resp.StatusCode;

            if (slot.StatusCodeTagIndex.HasValue)
                WriteTagValue(slot.StatusCodeTagIndex.Value, resp.StatusCode);

            if (slot.BusyTagIndex.HasValue)
                WriteTagValue(slot.BusyTagIndex.Value, 0);

            if (resp.IsSuccess)
            {
                DtuLastError = string.Empty;
                if (slot.DoneTagIndex.HasValue)
                {
                    WriteTagValue(slot.DoneTagIndex.Value, 1);
                    _httpSlotDonePulseActive[i] = true;
                }
                if (slot.ErrorTagIndex.HasValue)
                    WriteTagValue(slot.ErrorTagIndex.Value, 0);
            }
            else
            {
                DtuLastError = resp.ErrorMessage ?? $"HTTP {resp.StatusCode}";
                if (slot.DoneTagIndex.HasValue)
                    WriteTagValue(slot.DoneTagIndex.Value, 0);
                if (slot.ErrorTagIndex.HasValue)
                {
                    WriteTagValue(slot.ErrorTagIndex.Value, 1);
                    _httpSlotErrorPulseActive[i] = true;
                }
            }
        }

        if (anyActive && manualTrig)
            _dtuHttpManualTriggerPending = false;

        return anyActive;
    }

    private void ExecuteIndependentTcpSlotsStep(uint deltaMs)
    {
        for (int i = 0; i < _wireLayout.TcpClient.Count; i++)
        {
            ushort slotAddr = _wireLayout.TcpClient.GetBlockAddress(i);
            var slotSpan = _memory.InternalMutableSpan(slotAddr, _wireLayout.TcpClient.Stride);
            if ((slotSpan[0] & 0x0001) == 0)
            {
                _tcpSlotConnected[i] = false;
                _tcpSlotRegisteredOnConnect[i] = false;
                _tcpSlotInitialConnectPending[i] = false;
                _tcpSlotReconnectElapsedMs[i] = 0;
                _tcpSlotHeartbeatElapsedMs[i] = 0;
                _tcpSlotCyclicElapsedMs[i] = 0;
                _tcpSlotPrevSendVal[i] = 0;
                _tcpSlotDonePulseActive[i] = false;
                _tcpSlotErrorPulseActive[i] = false;
                continue;
            }

            var slot = TcpClientCodec.Decode(slotSpan, (byte)i);

            if (_tcpSlotDonePulseActive[i] && slot.DoneTagIndex.HasValue)
            {
                WriteTagValue(slot.DoneTagIndex.Value, 0);
                _tcpSlotDonePulseActive[i] = false;
            }
            if (_tcpSlotErrorPulseActive[i] && slot.ErrorTagIndex.HasValue)
            {
                WriteTagValue(slot.ErrorTagIndex.Value, 0);
                _tcpSlotErrorPulseActive[i] = false;
            }

            bool sendRising = false;
            if (slot.SendTagIndex.HasValue)
            {
                int sendVal = ReadTagValue(slot.SendTagIndex.Value);
                if (_tcpSlotPrevSendVal[i] == 0 && sendVal != 0)
                {
                    sendRising = true;
                }
                _tcpSlotPrevSendVal[i] = sendVal;
            }
            else
            {
                _tcpSlotPrevSendVal[i] = 0;
            }

            var tcpCfg = new DtuTcpConfigDto
            {
                Enabled = true,
                SocketMode = DtuTcpSocketMode.Client,
                RemoteHost = slot.RemoteHost,
                RemotePort = slot.RemotePort,
                ReconnectDelaySec = slot.ReconnectDelaySec,
                HeartbeatIntervalSec = slot.HeartbeatIntervalSec,
                HeartbeatPayload = slot.HeartbeatPayload,
                RegistrationType = slot.RegistrationType,
                RegistrationPayload = slot.RegistrationPayload
            };

            bool cyclicDue = false;
            if (slot.IsCyclicTrigger && slot.IntervalSec > 0)
            {
                _tcpSlotCyclicElapsedMs[i] += deltaMs;
                ulong cycMs = (ulong)slot.IntervalSec * 1000UL;
                if (_tcpSlotCyclicElapsedMs[i] >= cycMs)
                {
                    _tcpSlotCyclicElapsedMs[i] %= cycMs;
                    cyclicDue = true;
                }
            }

            if (!_tcpSlotConnected[i])
            {
                bool shouldAttemptConnect;
                if (slot.ReconnectDelaySec > 0)
                {
                    _tcpSlotReconnectElapsedMs[i] += deltaMs;
                    ulong delayMs = (ulong)slot.ReconnectDelaySec * 1000UL;
                    shouldAttemptConnect = _tcpSlotInitialConnectPending[i] || _tcpSlotReconnectElapsedMs[i] >= delayMs;
                    if (_tcpSlotReconnectElapsedMs[i] >= delayMs)
                    {
                        _tcpSlotReconnectElapsedMs[i] %= delayMs;
                    }
                }
                else
                {
                    shouldAttemptConnect = _tcpSlotInitialConnectPending[i]
                        ? (slot.RegistrationType == DtuTcpRegistrationType.OnConnect || slot.HeartbeatIntervalSec > 0)
                        : (sendRising || cyclicDue);
                }

                _tcpSlotInitialConnectPending[i] = false;

                if (shouldAttemptConnect)
                {
                    var connRes = DtuTransport.EnsureTcpConnected(tcpCfg);
                    _tcpSlotConnected[i] = connRes.IsSuccess;
                    if (connRes.IsSuccess)
                    {
                        _tcpSlotReconnectElapsedMs[i] = 0;
                        DtuLastError = string.Empty;
                        if (!_tcpSlotRegisteredOnConnect[i] &&
                            slot.RegistrationType == DtuTcpRegistrationType.OnConnect &&
                            !string.IsNullOrEmpty(slot.RegistrationPayload))
                        {
                            var regRes = DtuTransport.SendTcp(tcpCfg, slot.RegistrationPayload + "\r\n");
                            if (regRes.IsSuccess)
                            {
                                _tcpSlotRegisteredOnConnect[i] = true;
                                DtuTcpSendCount++;
                            }
                        }
                    }
                    else
                    {
                        DtuLastError = connRes.ErrorMessage ?? "TCP connect failed";
                        if (slot.ErrorTagIndex.HasValue)
                        {
                            WriteTagValue(slot.ErrorTagIndex.Value, 1);
                            _tcpSlotErrorPulseActive[i] = true;
                        }
                    }
                }
            }

            if (slot.ConnectedTagIndex.HasValue)
            {
                WriteTagValue(slot.ConnectedTagIndex.Value, _tcpSlotConnected[i] ? 1 : 0);
            }

            if (_tcpSlotConnected[i] && slot.HeartbeatIntervalSec > 0 && !string.IsNullOrEmpty(slot.HeartbeatPayload))
            {
                _tcpSlotHeartbeatElapsedMs[i] += deltaMs;
                ulong hbMs = (ulong)slot.HeartbeatIntervalSec * 1000UL;
                if (_tcpSlotHeartbeatElapsedMs[i] >= hbMs)
                {
                    _tcpSlotHeartbeatElapsedMs[i] %= hbMs;
                    var hbRes = DtuTransport.SendTcp(tcpCfg, slot.HeartbeatPayload + "\r\n");
                    DtuTcpSendCount++;
                    if (hbRes.IsSuccess && slot.DoneTagIndex.HasValue)
                    {
                        WriteTagValue(slot.DoneTagIndex.Value, 1);
                        _tcpSlotDonePulseActive[i] = true;
                    }
                    else if (!hbRes.IsSuccess && slot.ErrorTagIndex.HasValue)
                    {
                        WriteTagValue(slot.ErrorTagIndex.Value, 1);
                        _tcpSlotErrorPulseActive[i] = true;
                    }
                }
            }

            if ((!sendRising && !cyclicDue) || !_tcpSlotConnected[i])
            {
                continue;
            }

            if (slot.BusyTagIndex.HasValue)
            {
                WriteTagValue(slot.BusyTagIndex.Value, 1);
            }

            string payload = BuildSimulatedTcpSlotPayload(slot);
            var sendRes = DtuTransport.SendTcp(tcpCfg, payload);
            DtuTcpSendCount++;

            if (slot.BusyTagIndex.HasValue)
            {
                WriteTagValue(slot.BusyTagIndex.Value, 0);
            }
            if (sendRes.IsSuccess)
            {
                DtuLastError = string.Empty;
                if (slot.DoneTagIndex.HasValue)
                {
                    WriteTagValue(slot.DoneTagIndex.Value, 1);
                    _tcpSlotDonePulseActive[i] = true;
                }
            }
            else
            {
                DtuLastError = sendRes.ErrorMessage ?? "TCP send failed";
                if (slot.ErrorTagIndex.HasValue)
                {
                    WriteTagValue(slot.ErrorTagIndex.Value, 1);
                    _tcpSlotErrorPulseActive[i] = true;
                }
            }
        }
    }

    private string BuildSimulatedTcpSlotPayload(TcpClientSlotConfigDto slot)
    {
        if (string.IsNullOrEmpty(slot.CustomTemplate))
        {
            return slot.DataTagIndex.HasValue ? FormatTagValueForJson(slot.DataTagIndex.Value) : (DtuPayloadSpec.TcpCustomTemplate ?? "DATA");
        }

        string body = slot.CustomTemplate;
        var tags = slot.TagIndices is { Length: > 0 }
            ? slot.TagIndices
            : (slot.DataTagIndex.HasValue ? new[] { slot.DataTagIndex.Value } : Array.Empty<ushort>());

        if (tags.Length > 0)
        {
            string firstVal = FormatTagValueForJson(tags[0]);
            body = body.Replace("{val}", firstVal, StringComparison.OrdinalIgnoreCase);
            for (int t = 0; t < tags.Length && t < 8; t++)
            {
                body = body.Replace($"{{val{t + 1}}}", FormatTagValueForJson(tags[t]), StringComparison.OrdinalIgnoreCase);
            }
            if (body.Contains("{vals}", StringComparison.OrdinalIgnoreCase))
            {
                string valsArr = "[" + string.Join(",", tags.Select(FormatTagValueForJson)) + "]";
                body = body.Replace("{vals}", valsArr, StringComparison.OrdinalIgnoreCase);
            }
        }

        return body;
    }

    private bool IsTagFloat32(ushort tagIndex)
    {
        if (tagIndex >= ModbusRegisterMap.MaxRuntimeTags) return false;
        ushort reg = _memory.InternalRead((ushort)(ModbusRegisterMap.TagDataTypesBaseAddress + (tagIndex / 2)));
        byte typeByte = (tagIndex % 2 == 0) ? (byte)(reg >> 8) : (byte)(reg & 0xFF);
        return typeByte == (byte)SPLC_TagDataType.REAL;
    }

    private string FormatTagValueForJson(ushort tagIndex)
    {
        int raw = ReadTagValue(tagIndex);
        if (IsTagFloat32(tagIndex))
        {
            float f = BitConverter.Int32BitsToSingle(raw);
            return float.IsFinite(f) ? f.ToString("G", System.Globalization.CultureInfo.InvariantCulture) : "0";
        }
        return raw.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private string BuildSimulatedHttpSlotPayload(HttpClientSlotConfigDto slot)
    {
        if (slot.PayloadMode == DtuPayloadMode.Standard && slot.Fields.Count > 0)
        {
            var dict = new Dictionary<string, object>(slot.Fields.Count);
            foreach (var f in slot.Fields)
            {
                if (!string.IsNullOrWhiteSpace(f.Key))
                {
                    int raw = ReadTagValue(f.TagIndex);
                    if (IsTagFloat32(f.TagIndex))
                    {
                        float fl = BitConverter.Int32BitsToSingle(raw);
                        dict[f.Key] = float.IsFinite(fl) ? Math.Round(fl, 4) : 0.0;
                    }
                    else
                    {
                        dict[f.Key] = raw;
                    }
                }
            }
            return System.Text.Json.JsonSerializer.Serialize(dict);
        }

        string dataValText = slot.DataTagIndex.HasValue ? FormatTagValueForJson(slot.DataTagIndex.Value) : "0";
        if (slot.PayloadMode == DtuPayloadMode.Custom && !string.IsNullOrWhiteSpace(slot.CustomTemplate))
        {
            string rendered = slot.CustomTemplate
                .Replace("{device}", "SYNX_SIM", StringComparison.Ordinal)
                .Replace("{ts}", _totalElapsedMs.ToString(), StringComparison.Ordinal)
                .Replace("{val}", dataValText, StringComparison.Ordinal)
                .Replace("{tag}", $"TAG_{slot.DataTagIndex ?? 0}", StringComparison.Ordinal);

            for (int i = 0; i < slot.Fields.Count; i++)
            {
                rendered = rendered.Replace($"{{val{i + 1}}}", FormatTagValueForJson(slot.Fields[i].TagIndex), StringComparison.Ordinal);
            }
            return rendered;
        }

        if (slot.PayloadMode == DtuPayloadMode.Raw)
        {
            return slot.DataTagIndex.HasValue ? dataValText : (slot.CustomTemplate ?? string.Empty);
        }

        return "{}";
    }

    private string BuildSimulatedHttpPayload()
    {
        if (DtuPayloadSpec.HttpFields.Count > 0)
        {
            var dict = new Dictionary<string, int>(DtuPayloadSpec.HttpFields.Count);
            foreach (var f in DtuPayloadSpec.HttpFields)
            {
                if (!string.IsNullOrWhiteSpace(f.Key))
                {
                    dict[f.Key] = ReadTagValue(f.TagIndex);
                }
            }
            return System.Text.Json.JsonSerializer.Serialize(dict);
        }

        int dataVal = DtuPayloadSpec.HttpDataTagIndex.HasValue ? ReadTagValue(DtuPayloadSpec.HttpDataTagIndex.Value) : 0;
        if (!string.IsNullOrWhiteSpace(DtuPayloadSpec.HttpCustomTemplate))
        {
            return DtuPayloadSpec.HttpCustomTemplate
                .Replace("{device}", "SYNX_SIM", StringComparison.Ordinal)
                .Replace("{ts}", _totalElapsedMs.ToString(), StringComparison.Ordinal)
                .Replace("{val}", dataVal.ToString(), StringComparison.Ordinal)
                .Replace("{tag}", $"TAG_{DtuPayloadSpec.HttpDataTagIndex ?? 0}", StringComparison.Ordinal);
        }

        return DtuPayloadSpec.HttpDataTagIndex.HasValue
            ? $"{{\"device\":\"SYNX_SIM\",\"ts\":{_totalElapsedMs},\"val\":{dataVal}}}"
            : $"{{\"device\":\"SYNX_SIM\",\"ts\":{_totalElapsedMs}}}";
    }

    private string BuildSimulatedTcpFrame(DtuConfigDto dtu, string? manualOverride)
    {
        string delimiter = DtuPayloadSpec.TcpFramingDelimiter switch
        {
            "LF" => "\n",
            "None" => string.Empty,
            "Custom" => DtuPayloadSpec.TcpCustomDelimiterText ?? ";",
            _ => "\r\n"
        };

        string rawBody;
        if (manualOverride != null)
        {
            rawBody = manualOverride;
        }
        else if (!string.IsNullOrWhiteSpace(DtuPayloadSpec.TcpCustomTemplate))
        {
            int dataVal = DtuPayloadSpec.TcpDataTagIndex.HasValue ? ReadTagValue(DtuPayloadSpec.TcpDataTagIndex.Value) : 0;
            rawBody = DtuPayloadSpec.TcpCustomTemplate
                .Replace("{device}", "SYNX_SIM", StringComparison.Ordinal)
                .Replace("{ts}", _totalElapsedMs.ToString(), StringComparison.Ordinal)
                .Replace("{val}", dataVal.ToString(), StringComparison.Ordinal)
                .Replace("{tag}", $"TAG_{DtuPayloadSpec.TcpDataTagIndex ?? 0}", StringComparison.Ordinal);
        }
        else if (DtuPayloadSpec.TcpDataTagIndex.HasValue)
        {
            rawBody = ReadTagValue(DtuPayloadSpec.TcpDataTagIndex.Value).ToString();
        }
        else
        {
            rawBody = "DATA";
        }

        return dtu.TcpConfig.RegistrationType == DtuTcpRegistrationType.PrependToEveryPacket &&
               !string.IsNullOrEmpty(dtu.TcpConfig.RegistrationPayload)
            ? dtu.TcpConfig.RegistrationPayload + rawBody + delimiter
            : rawBody + delimiter;
    }

    private void SendTcpFrameWithStatus(DtuConfigDto dtu, string frame)
    {
        var sendRes = DtuTransport.SendTcp(dtu.TcpConfig, frame);
        if (sendRes.IsSuccess)
        {
            DtuTcpSendCount++;
            DtuLastError = string.Empty;
            if (dtu.TcpDoneTagIndex.HasValue)
            {
                WriteTagValue(dtu.TcpDoneTagIndex.Value, 1);
                _dtuTcpDonePulseActive = true;
            }
            if (dtu.TcpErrorTagIndex.HasValue)
            {
                WriteTagValue(dtu.TcpErrorTagIndex.Value, 0);
            }
        }
        else
        {
            _dtuTcpConnected = false;
            DtuLastError = sendRes.ErrorMessage ?? "TCP send failed";
            if (dtu.TcpDoneTagIndex.HasValue)
            {
                WriteTagValue(dtu.TcpDoneTagIndex.Value, 0);
            }
            if (dtu.TcpErrorTagIndex.HasValue)
            {
                WriteTagValue(dtu.TcpErrorTagIndex.Value, 1);
            }
        }
    }
}
