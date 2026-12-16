# SimplePLC Platform Contract Changelog

## [2.17.1 / Studio v2.15.26..v2.15.29] - 2026-12-15 (SECURE TUNNEL CHUNKING, BLOCKPROTOCOLLIMITS, HTTP V3 0x3900..0x3BFF & 87-CHAR URL)
- **HTTP Client V3 Memory Alignment & `BlockProtocolLimits` (`v2.15.28`–`v2.15.29`):**
  - Introduced `BlockProtocolLimits` (`SimplePLC.Domain/Models/BlockProtocolLimits.cs`) as Single Source of Truth for block capacities and string limits (`HttpUrlMaxChars = 87`, `HttpHeadersMaxChars = 95`, `HttpBodyMaxChars = 512`, `HttpFieldKeyMaxChars = 15`, `HttpFieldUnitMaxChars = 5`).
  - Allocated `0x3900..0x3BFF` (`16 × 48` regs) for `HTTP_CLIENT` Custom Headers (`95 chars + NUL`), aligned HTTP `Url` to `87 chars` (`+20..+63`, 44 regs), merged HTTP `CustomTemplate` into the `512`-byte Outbound template buffer (`+64..+319`), and fixed Visual Field Builder live preview.
- **Auto-Chunked Secure Tunnel & `TCP_CLIENT` Partition (`v2.15.26`–`v2.15.27`, `626c58b`):**
  - Added automatic chunking for Secure Tunnel `FC03`/`FC16` transfers and `WifiClient` hardening (`0e874b7`).
  - Added 4-Slot `TCP_CLIENT` partition (`TcpClientCodec`, `TcpClientSlotConfigDto`) and Outbound V3 adversarial tests; note `16-SPLC_SPEC_UNIFIED_OUTBOUND_V3_ICD.md` assigns `0x3900..0x3BFF` to HTTP Custom Headers and defers `TCP_CLIENT` to a non-overlapping range.
  - Excluded physical COM HILT tests from hermetic CI/CD pipeline (`626c58b`).

## [2.17.0 / Studio v2.15.25] - 2026-12-11 (UNIFIED OUTBOUND V3, WIREPROFILE V3, HTTP 127-CHAR LIMITS & LEGACY DTU HTTP REMOVAL)
- **Unified 16-Slot Outbound V3 (`WireProfileV3`, `0x2000..0x38E5`, `16-SPLC_SPEC_UNIFIED_OUTBOUND_V3_ICD.md`, `02-SPLC_SPEC_OUTBOUND_MQTT_HTTP_001_ICD.md`):**
  - Consolidated `MQTT_PUB` and `HTTP_CLIENT` into a shared 16-slot Outbound pool at `0x2000..0x33FF` (`BlockKind = 0` MQTT, `BlockKind = 1` HTTP), shifting `MQTT_SUB` (`8` blocks) to `0x3400..0x37FF` and MQTT Broker / LWT / TLS / Commit to `0x3800..0x38E5`.
  - Switched `HardwareDevicePreset` to `DeviceProfileBuilder.WireProfileV3` and removed legacy `DtuHttpConfigDto` (`0x1600` DTU HTTP section removed from `DtuGatewayStudioView.xaml`; HTTP REST is authored exclusively via `HTTP_CLIENT` FBD blocks).
  - Enforced `127`-char null-terminated register ceilings (`HttpSlotUrlMaxChars`, `HttpSlotHeadersMaxChars`, `HttpSlotTemplateMaxChars = 127`) in `ModbusRegisterMap`, `DtuEndpointValidator`, and `HttpClientConfigControl.xaml`.

## [2.16.8 / Studio v2.15.20..v2.15.24] - 2026-12-10 (4-GATE GOLDEN WIRE, 162B PROTOCOL_VERSION=0x02, {unit} TOKEN & QA HARDENING)
- **Security Protocol & Credential Hardening (`v2.15.20`–`v2.15.23`):**
  - Aligned 162-byte challenge signature `protocol_version` byte to `0x02` across C++20 `NativeSecurity`, C# `ManagedSecureCryptoEngine`, and STM32H5 Firmware ICD (`15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`).
  - Synced Sector 25 & `PRODUCT_STATE` security documentation, hardened Device Password & DPAPI credential protection, and expanded E2E/HILT security verification.
- **Compiler, UI Input & 4-Gate Testing Standard (`v2.15.20`–`v2.15.24`):**
  - Added `{unit}` payload macro placeholder, DTU/HTTP string trimming, `TimerNoQSelector`, `NumericTextCommitHelper`, and `RuleTableWriter` / HTTP+TCP `F6` reconstruction hardening.
  - Standardized 4-Gate Golden Wire test suite (`MqttAndHttpGoldenWireTests`, `OutboundSlotCodecTests`, `SecureCryptoGoldenVectorTests`).

## [2.16.7 / Studio v2.15.19] - 2026-12-09 (DTU ROUTING +9..+12 TAGS, WI-FI HTTP/TCP SUPPORT & COM7/COM9 HILT E2E)
- **DTU Routing Register Expansion (`0x1680..0x16BF`, `DtuConfigCodec`, `docs/03-firmware/12-SPLC_SPEC_DTU_TCP_AND_ROUTING_ICD.md`, `99-splc_dtu_wire.h`):**
  - Allocated 4 tag index registers from the `reserved` area of `0x1680`: `HttpTrigTagIndex` (`+9`), `HttpStatusTagIndex` (`+10`), `TcpSendTagIndex` (`+11`), and `TcpConnectedTagIndex` (`+12`) (`0xFFFF` = unused).
  - Extended `CommunicationMacroLowering` to lower `HTTP_CLIENT.Trig`, `HTTP_CLIENT.Status`, `TCP_CLIENT.Send`, and `TCP_CLIENT.Conn` into deterministic ECA rules and VFLAG/VREG bindings, and preserved them in `DeployViewModel`.
- **Rule-Commit-Before-DTU Ordering (`RuleTableWriter.cs`):**
  - Reordered `DeployRulesAsync` to stage and commit the Rule Table before writing `0x1600..0x16BF`, preventing startup rising-edge misses on `Conn`/`Err` during active MCU scan cycles.
- **All Wi-Fi Presets & Simulator Loopback (`HardwareDevicePreset`, `McuReferenceSimulator`, `SimplePLC.McuEmulator`):**
  - Enabled `SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM` for all Wi-Fi device presets (`SYNX_RIO_440_WF`, `SYNX_DL_424`, `SYNX_GW_220`, `SYNX_DTU_485`) and `McuEmulator` (`wifi` / `gateway`, plus `--dtu-loopback`).
  - Added `IDtuNetworkTransport` (`SimulatedDtuTransport` & `LoopbackDtuTransport`), `F8` live simulation visuals (`LogicEditorViewModel`), and real COM7 ↔ COM9 HILT E2E tests (`RealCom7Com9HwHiltTests`).

## [2.16.6 / Studio v2.15.18+] - 2026-12-08 (NATIVE SHA-256/HMAC, SECURITY GATEWAY, FACTORY PROVISIONING & GROUP OPERATIONS)
- **Native Crypto & Security Gateway Hardening (`native/SimplePLC.NativeSecurity/`, `SimplePLC.Infrastructure/Security/`):**
  - Implemented inline SHA-256/HMAC in native C++20 (`splc_native_security.cpp`) and enforced native security provider in `Release` builds (`6f09953`).
  - Added `ISecurityGateway`, `SecurityGateway`, `ISecureWireFramer`, and `AppSecurityKeys` to unify secure tunnel framing (`UseSecureTunnel: true` across USB CDC & Modbus TCP endpoints) and interactive `PLC_PASSWORD_REQUIRED` unlock retry (`PromptPasswordForEndpointIfNeeded`).
  - Added `PlcSecurityConfigDialog` (`Device → PLC Security`) for device security configuration.
- **Factory Provisioning Suite & DTU C Wire Header (`tools/SimplePLC.Provisioning.*`, `tools/SimplePLC.FactoryTool/`):**
  - Added `SimplePLC.Provisioning.Core`, `SimplePLC.FactoryTool` (`SynaptixFactoryTool.exe`), and `SimplePLC.ProvisioningCli` for STM32H5 factory security provisioning (`tests/SimplePLC.Provisioning.Tests/`).
  - Extracted DTU (`0x1600..0x16BF`) C binary wire definitions into [`docs/03-firmware/99-splc_dtu_wire.h`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/99-splc_dtu_wire.h) and synced `09-SPLC_SPEC_APP_SECURITY_AND_ANTI_CLONE_ARCHITECTURE.md` and `15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`.
- **Logic Graph Group Lifecycle & Live Watch Concurrency (`SimplePLC.Studio/`):**
  - Added **Remove from Group** (`RemoveSelectedFromGroupCommand`), **Delete Group & Members** (`DeleteSelectedGroupWithMembersCommand`), and `GraphClipboardData.Groups` support so Copy/Cut/Paste preserves Group Frames and member nodes/wires (`GroupOperationsTests`).
  - Enabled `[RelayCommand(AllowConcurrentExecutions = true)]` in `LiveWatchViewModel` (`LiveWatchConcurrencyTests`) and standardized `RtcSyncDialogView.xaml` to Fluent 2 `DynamicResource` tokens.

## [2.16.5 / Studio v2.15.18] - 2026-12-04 (NATIVE C++20 SECURITY CORE, CHACHA20-POLY1305 TUNNEL, ENCRYPTED .SYNX & INPUT PIN TYPE CONTRACT)
- **Native Security & Anti-Clone Core (`native/SimplePLC.NativeSecurity/`, `installer/obfuscar.xml`):**
  - Implemented native C++20 crypto/anti-clone DLL (`SimplePLC.NativeSecurity.dll`) with RFC 8439 **ChaCha20-Poly1305 AEAD** (`SecureTunnelSession`, `NativeSecureChannelProvider`, `ManagedSecureCryptoEngine`), **Secure Modbus RTU Tunnel** (`SecureModbusRtuClient`), and MCU-side security module (`McuSecurityModule`).
  - Added Obfuscar symbol obfuscation profile (`installer/obfuscar.xml`) and updated architecture & wire ICDs (`docs/01-architecture/09-SPLC_SPEC_APP_SECURITY_AND_ANTI_CLONE_ARCHITECTURE.md`, `docs/03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`, `docs/03-firmware/98-splc_secure_wire.h`).
- **Encrypted `.synx` Project Persistence & PLC Access Protection (`ProjectEncryptionCodec`, `PlcPasswordDialog`):**
  - Added optional password-protected `.synx` project encryption using **AES-256-GCM** + **PBKDF2-HMAC-SHA256** (100,000 iterations, 64-byte `"SPLCENC1"` header) in `ProjectFileService`.
  - Added `PlcPasswordDialog` for unlocking encrypted projects and protected PLC targets.
- **Studio Type-Safety & Wire Reconciliation (`InputPinTypeContract`, `ModbusPinBindingViewModel`, `MqttPinBindingViewModel`):**
  - Introduced `InputPinTypeContract` as Single Source of Truth for `PinTypeRequirement` (`Any`, `BoolOnly`, `RegisterOnly`) shared across UI context-aware tag filtering, connection-time wire guard, and `RuleCompiler`.
  - Hardened two-way dialog/wire reconciliation for `ModbusWrite` / `ModbusRead` / `MqttPub` / `MqttSub`, hardware contract limits, and high-DPI display responsiveness.

## [2.16.4 / Studio v2.15.17] - 2026-12-04 (AUTO-UPDATER PE HEADER VALIDATION & UAC ELEVATION)
- **Self-Updater Hardening (`AppUpdateService`, `app.manifest`):**
  - Added `ValidateDownloadedExecutable` (`>= 1024` bytes + Windows PE `MZ` header verification) and `:Zone.Identifier` ADS cleanup before swapping executables.
  - Added `CanWriteToDirectory` write-probe with automatic UAC elevation (`Verb = "runas"`) when updating installations in protected directories such as `Program Files`.

## [2.16.3 / Studio v2.15.16] - 2026-12-03 (COMMUNICATION MACRO LOWERING, MQTT V2.3 0x2000..0x2EE5, DTU ENDPOINT VALIDATOR & VIRTUAL IO WATCH)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Nâng Cấp Bản Đồ Bộ Nhớ MQTT Telemetry V2.3 (`0x2000..0x2EE5`) & Bổ Sung Tag Trạng Thái Ngõ Ra:**
  - `0x2000..0x29FF`: 8 Blocks MQTT Telemetry Publish (2,560 registers = 5,120 bytes; mỗi block **320 registers**, Header mở rộng lên **64 registers** gồm `DoneTagIndex` tại Offset `+15`, `ErrTagIndex` tại Offset `+16`, `Topic` tại `+32..+63` và `Template` 512 bytes tại `+64..+319`).
  - `0x2A00..0x2DFF`: 8 Blocks MQTT Inbound Subscribe (1,024 registers = 2,048 bytes; bổ sung `ValidTagIndex` tại Offset `+5` và `ErrorTagIndex` tại Offset `+6`).
  - `0x2E00..0x2E5F`: Cấu hình MQTT Broker (96 registers).
  - `0x2E60..0x2E7F`: Cấu hình MQTT Last Will & Testament LWT (32 registers).
  - `0x2E80..0x2EC6`: Vùng nạp phân đoạn chứng chỉ TLS (`0x2E80..0x2EBF`), `Ack` (`0x2EC0`), `Status` (`0x2EC1`), `Commit` (`0x2EC2`), `ActiveMask` (`0x2EC3`), `CRC-16` (`0x2EC4..0x2EC6`).
  - `0x2EE0..0x2EE5`: Vùng MQTT Global Commit & Status (`Cmd = 0x2EE0`, `Status = 0x2EE1`, `ErrorCode = 0x2EE2`, `ActivePubCount = 0x2EE3`, `ActiveSubCount = 0x2EE4`).
  - `0x1680..0x16BF` (`DtuRouting`): Bổ sung 5 chỉ số Tag trạng thái cho HTTP/TCP: `HttpBusyTagIndex` (`+4`), `HttpDoneTagIndex` (`+5`), `HttpErrorTagIndex` (`+6`), `TcpDoneTagIndex` (`+7`), `TcpErrorTagIndex` (`+8`).
- **2. Hạ Cấp Chuỗi Truyền Thông (`CommunicationMacroLowering`):**
  - Tự động hạ cấp chuỗi điều kiện (`Trigger` / `Guard` / `Comparator`) nối vào `MQTT_PUB.Trig` thành cặp Rule Reset/Set trên `VFLAG` ảo (`EnTagIndex`), và hạ cấp các chân ngõ ra trạng thái (`Done`, `Valid`, `Busy`, `Err`) nối tới `Action` / `Guard` / `Trigger` thành các Rule chuẩn thực thi trên MCU.
- **3. Kiểm Định Điểm Cuối DTU (`DtuEndpointValidator`) & Simulation Watch (`SimWatchTagItem`):**
  - Hợp nhất kiểm định chiều dài/ASCII (`HTTP Url <= 64`, `Headers <= 56`, `TCP Host <= 64`, `Heartbeat <= 16`, `Reg <= 32`) giữa Studio UI và Deploy Preflight, kèm đọc ngược `F6` dựng lại khối `HTTP_CLIENT` / `TCP_CLIENT`.
  - Bổ sung bảng theo dõi & cưỡng bức `Simulation Watch & Force` (`SimWatchTagItem`) trong `VirtualIoBoardView` / `LogicEditorView` khi chạy mô phỏng `F5`.

## [2.16.1 / Studio v2.16.1] - 2026-11-30 (MQTT IIOT ZERO-GAP EXPANSION: PUB 512B, SUB 480B, CONTIGUOUS MEMORY MAP 0x2000..0x2E65 & DUAL-PHASE COMMIT)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Quy Hoạch Bản Đồ Bộ Nhớ Liền Mạch Zero-Gap `0x2000..0x2E65` (Không Ô Trống)**:
  - `0x2000..0x297F`: 8 Blocks MQTT Telemetry Publish (2,432 registers = 4,864 bytes). Mỗi block 304 registers (0x130), gồm Header 48 regs (Topic PUB 64 bytes = 32 regs tại `+16..+47`) + Template 256 regs (512 bytes chuỗi mẫu tại `+48..+303`).
  - `0x2980..0x2D7F`: 8 Blocks MQTT Inbound Subscribe (1,024 registers = 2,048 bytes). Mỗi block 128 registers (0x80), gồm Header 32 regs + 4 Pins $\times$ 24 regs (Key 32 bytes ASCII = 16 regs, Tag 1 reg, DataType 1 reg, Default 2 regs, Scale 4 regs), buffer nhận bản tin tối đa 480 bytes.
  - `0x2D80..0x2DDF`: Cấu hình MQTT Broker cấp hệ thống (96 registers).
  - `0x2DE0..0x2DFF`: Cấu hình thông điệp di chúc Last Will & Testament LWT (32 registers).
  - `0x2E00..0x2E3F`: Vùng đệm nạp phân đoạn chứng chỉ số TLS Staging Buffer (64 registers = 128 bytes).
  - `0x2E40..0x2E46`: Vùng điều khiển & xác thực TLS Staging (7 registers: BlockIndex `0x2E40`, BlockCrc `0x2E41`, Commit `0x2E42 = 0xA5A5`, Status `0x2E43`, TotalBytes `0x2E44..0x2E45`, OverallCrc `0x2E46`).
  - `0x2E60..0x2E65`: Vùng chốt toàn bộ cấu hình MQTT Global Commit & Status (6 registers: Magic Commit `0x2E60 = 0xA5A5`, Status `0x2E61`, ErrorCode `0x2E62`, ActivePubCount `0x2E63`, ActiveSubCount `0x2E64`, Reserved `0x2E65`).
- **2. Tách Bạch Hai Cơ Chế Commit (Dual-Phase Commit Architecture)**:
  - `0x2E42`: Chốt riêng chứng chỉ số TLS vào Keystore Flash sau khi nạp xong các chunk 128B.
  - `0x2E60`: Chốt toàn bộ cấu hình MQTT (Broker, Will, 8 Pub, 8 Sub) vào cấu hình hoạt động của runtime MQTT.
- **3. Cơ Chế Thẩm Định Độ Dài Xấu Nhất (Worst-Case Length Calculation)**:
  - Công thức ước tính độ dài xấu nhất trước khi chốt nạp: số nguyên/thực = 12 ký tự, tag index = 5 ký tự, `{ts}` = 10 ký tự, `{device}` = 32 ký tự.
  - Cả Studio (khi soạn thảo và biên dịch) và Firmware (khi nhận lệnh commit tại `0x2E60`) đều kiểm tra độ dài xấu nhất; nếu $> 512$ bytes, từ chối với mã lỗi `ERR_TOO_LONG (0x0004)`.
- **4. Giải Phóng Hoàn Toàn Vùng Cũ**:
  - Giải phóng `0x0C00..0x0FFF` và `0x1800..0x19FF` (Pub/Sub ext cũ) thành vùng dự phòng.
- **5. Đối Xứng Upload Thiết Bị & Bảo Toàn Cấu Hình (Upload Symmetry & Persistence)**:
  - Bổ sung `RuleTableReader.ReadTagDataTypesAsync()` đọc lại bảng kiểu dữ liệu `0x0080..0x00BF` vào `FullDeviceConfigurationDto.TagDataTypes` (fallback an toàn trả về mảng rỗng với firmware cũ).
  - Bảo toàn cấu hình MQTT Broker (Host/Port/ClientId) ngay cả khi cờ `Enabled = false`, đồng thời khôi phục đầy đủ `Timer`/`Counter` Function Blocks, liên kết `MQTT_PUB`/`MQTT_SUB`, vai trò `Master`/`Slave` cổng RS-485 và chuẩn hóa chunking FC03/FC16 qua `ModbusChunkPlanner` trong kiểm thử HIL (288/128 regs vượt khung đơn 123/125 regs).
- **6. Nâng Cấp Tổ Chức Sơ Đồ Canvas & Hạ Cấp Macro Fan-Out / Active-Low (0 Byte MCU Overhead)**:
  - **Studio Canvas Organization (`Flows`, `Groups`, `Comments`, `NetworkTitle`):** Bổ sung quản lý đa trang `FlowTabViewModel`, khung gom nhóm thu gọn & kéo giãn 4 cạnh/góc `GroupNodeViewModel` (`Ctrl+G` / `C`), khối ghi chú `CommentNodeViewModel`, tiêu đề Network tùy chỉnh và lịch sử Undo/Redo đầy đủ (`GraphSnapshot` mở rộng), miễn nhiễm 100% với `RuleCompiler`.
  - **Macro Lowering & Read-Before-Write Topological Ordering:** Chuẩn hóa hạ cấp `TP`/`TOF`/`CYCLE` ưu tiên chọn Action tích cực (`Parameter != 0`) làm `primaryQTag`, sắp xếp các nhánh phụ/reset chạy trước nhánh `primaryQTag` ở pha hết hạn, hỗ trợ Action Active-Low (`SetTag(0)`) trên `TON`/`TOF`/`CTU`/`CTD` trong `WriteConflictValidator`, và bổ sung sắp xếp Anti-Dependency Read-Before-Write trong `RuleDependencyGraph` đảm bảo reader luôn đọc trước rule self-reset trong cùng chu kỳ quét 10ms.

## [2.16.0 / Studio v2.16.0] - 2026-11-30 (MQTT IIOT CLOUD ZONE 0x2000 EXPANSION: 8 PUB + 8 SUB ARCHITECTURAL CLEAN REDESIGN)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Nâng Cấp Năng Lực MQTT Lên 8 Topics Publish & 8 Topics Subscribe Đồng Thời**:
  - Tăng trần khối xuất bản viễn trắc `MqttMaxBlocks` từ 4 lên 8 blocks (tối đa 8 topic phát độc lập, mỗi khối 96 registers = 192 bytes).
  - Tăng trần khối nhận lệnh điều khiển `MqttSubscribeMaxBlocks` từ 2 lên 8 blocks (tối đa 8 topic nhận độc lập, mỗi khối 64 registers = 128 bytes, tối đa 32 pins/tags).
- **2. Tái Quy Hoạch Bản Đồ Bộ Nhớ Modbus Sang Phân Vùng IIoT Cloud Zone Chuyên Biệt `0x2000` (Clean Redesign)**:
  - Di chuyển toàn bộ phân hệ MQTT IIoT sang phân vùng chuyên biệt `0x2000`:
    - `0x2000..0x22FF`: 8 Blocks MQTT Telemetry Publish (768 holding registers = 1.536 bytes).
    - `0x2300..0x24FF`: 8 Blocks MQTT Inbound Subscribe (512 holding registers = 1.024 bytes).
    - `0x2500..0x255F`: Cấu hình máy chủ MQTT Broker cấp hệ thống (96 holding registers = 192 bytes).
    - `0x2560..0x257F`: Cấu hình thông điệp di chúc Last Will & Testament LWT (32 holding registers = 64 bytes).
    - `0x2580..0x25C6`: Vùng đệm nạp phân đoạn chứng chỉ TLS Root CA & mTLS và phản hồi CRC-16 (71 registers).
  - Giải phóng hoàn toàn phân vùng cũ `0x0C00..0x0FFF` (1.024 registers) thành vùng dự phòng (Reserved) cho các khối điều khiển chuyển động (Motion Control: Stepper, Servo, PID loops) trong tương lai.
  - Bảo toàn 100% tính toàn vẹn của các phân vùng mạng trường Fieldbus và ngoại vi cục bộ (`0x1000..0x1700`: Modbus Master, DirectWrite, Wi-Fi ST67, RS-485 Ports, Slave Mapping, DTU Gateway).
- **3. Cập Nhật Hệ Thống Kiểm Thử TDD Triad & Chuẩn Hóa Ràng Buộc Canvas**:
  - Bổ sung bộ kiểm thử `Mqtt8Pub8SubArchitectureAcceptanceTests.cs` kiểm tra toàn diện 3 trục: Happy Path (nạp 8 Pub + 8 Sub), Boundary (khối thứ 8 tại `0x22A0` và `0x24C0`), Fault Injection (bác bỏ khối vượt quá giới hạn).
  - Cập nhật Studio Rule Compiler bổ sung cảnh báo khi vượt quá 8 khối Pub hoặc 8 khối Sub.

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Chuẩn Hóa Vòng Đời Thực Thi Khối Phát Xung PTO (Trig/Done/Busy/Error)**:
  - Cập nhật struct 32 bytes của khối `PULSE_OUT` (`0x1200..0x12FF`) theo đúng Design Pattern chuẩn của SimplePLC:
    - `Reg 11` (Offset 0x16..0x17): `trig_tag_index` (TagIndex sườn lên kích hoạt phát xung, `0xFFFF` nếu không dùng).
    - `Reg 12` (Offset 0x18..0x19): `done_tag_index` (TagIndex cờ hoàn tất 1 vòng quét 10ms, `0xFFFF` nếu không dùng).
    - `Reg 13` (Offset 0x1A..0x1B): `busy_tag_index` (TagIndex cờ bận đang phát xung, `0xFFFF` nếu không dùng).
    - `Reg 14` (Offset 0x1C..0x1D): `error_tag_index` (TagIndex cờ lỗi phần cứng/timer, `0xFFFF` nếu không dùng).
    - `Reg 15` (Offset 0x1E..0x1F): `reserved` (đệm căn chỉnh đủ 32 bytes, ghi `0x0000`).
  - Hỗ trợ số xung động 32-bit (lên đến 2 tỷ xung) thông qua `channel_tag_index` (Reg 7), với fallback 16-bit tại `channel_count` (Reg 1).
  - Tần số phát xung động (Hz) thông qua `param_tag_index` (Reg 8), fallback `pwm_freq_hz` (Reg 4..5).
  - Phân định rõ ràng: khối cấu hình chân phát xung STEP; chân hướng DIR được điều khiển như một DO thông thường do logic FBD quản lý.
- **2. Loại Bỏ COV Khỏi Khối Điều Khiển Phần Cứng Cục Bộ (Hardware Clean Architecture)**:
  - Chuẩn hóa `trigger_mode` của `PULSE_OUT` chỉ gồm 2 chế độ: `0 = OnTriggerRisingEdge` và `1 = Continuous`.
  - Khối DO bám sát mức logic `channel_tag` liên tục (Continuous Level-Following).
- **3. Chuẩn Hóa Generic 1-Wire Addressable Actuator Bus (Không Cá Nhân Hóa Theo Chip)**:
  - Cố định giao thức 1-wire 800 kHz ở tầng driver phần cứng, không đưa trường chọn chip linh kiện rời vào khối.
  - Chuẩn hóa giới hạn `channel_count` lên tối đa 256 kênh (đồng bộ Conformance mục 13.8).

## [2.15.4 / Studio v2.15.4] - 2026-11-19 (MQTT SUB JSON PAYLOAD PERSISTENCE, HARDWARE GROUND TRUTH JSON_KEY & 16-BLOCK COMPREHENSIVE TDD SUITE - GitHub Release v2.15.4)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Bảo Toàn Chuỗi JSON Tùy Biến MQTT Subscribe & Tùy Chọn Bọc Values MQTT Publish**:
  - Bổ sung trường `MqttSubSimPayload` và `MqttWrapValues` vào `ProjectNodeData` để lưu trữ và phục hồi toàn vẹn cấu hình qua chu trình Lưu / Mở file `.splc`.
  - Hộp thoại `MqttSubConfigDialogView` tự động nhận diện dữ liệu mô phỏng tùy biến của người dùng mà không bị ghi đè bởi payload mẫu mặc định.
- **2. Chuẩn Hóa Khóa `json_key` Nạp Xuống Phần Cứng (Hardware Ground Truth Alignment)**:
  - Khắc phục triệt để lỗi ô nhiễm tiền tố `"values."` trong `MqttPinBindingViewModel.ToDto()`. Khóa JSON hạ cấp xuống 12 bytes Modbus vi điều khiển luôn bảo toàn chuỗi cấu hình sạch của người dùng, tương thích tuyệt đối với các hệ thống SCADA gửi JSON phẳng (`{"grid": 10}`).
- **3. Bộ Kiểm Thử TDD Đơn Vị & Tự Động Hóa Toàn Diện Cho 16 Khối Hàm FBD**:
  - Triển khai `EveryBlockComprehensiveUnitAndAutomationTests.cs` kiểm chứng toàn bộ 16 khối hàm theo 4 Tiên đề Kỹ thuật Cốt lõi (Hardware Ground Truth, Visual Truth, FSM Input State Machine, End-to-End Custody).
  - Tích hợp các bài kiểm tra giao diện Startup Hub và phím tắt điều hướng `MainWindow`.

## [2.15.3 / Studio v2.15.3] - 2026-11-18 (TAG IDENTITY PRESERVATION, RESILIENT DATAGRID BINDINGS & AI COPILOT TOKEN OPTIMIZATION - GitHub Release v2.15.3)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Kiến Trúc Bảo Toàn Danh Tính Tag (Tag Identity Preservation Architecture)**:
  - Triển khai cơ chế cập nhật tại chỗ (in-place mutation) trong `TagCatalogViewModel.ApplyDeviceTags` và `SyncToProductDefinition`.
  - Bảo lưu tham chiếu đối tượng `TagModel` hiện hữu, triệt tiêu hoàn toàn lỗi vỡ liên kết dữ liệu (broken DataGrid bindings) và reset lựa chọn ComboBox khi kết nối thiết bị phần cứng.
- **2. Tối Ưu Hóa Ngữ Cảnh & Bộ Đếm Token AI Copilot**:
  - Tinh chỉnh `AiContextAggregator` và `AiPromptBuilder` giảm tải kích thước ngữ cảnh nạp vào mô hình LLM.
  - Hỗ trợ đầy đủ các endpoint tương thích OpenAI (`OpenAiCompatibleApiClient`), mở rộng khả năng tùy biến nhà cung cấp AI.
- **3. Hoàn Thiện Bộ Test TDD Triad & Ổn Định Toàn Diện**:
  - Bổ sung bộ kiểm thử `TagIdentityPreservationTests.cs`, `AiChatBilingualSyncTests.cs`, `AiChatProviderAndTokenOptimizationTests.cs`.
  - Vượt qua 100% kiểm thử tự động toàn hệ thống.

## [2.15.2 / Studio v2.15.2] - 2026-11-18 (MATH ALU CANVAS 2-WAY WIRING, IMPLICIT TYPE PROMOTION, DIALOG ERGONOMICS & AI COPILOT OPENAI-COMPATIBLE ENGINE - GitHub Release v2.15.2)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Đồng Bộ Hai Chiều Dây Nối FBD Canvas & Khối MATH ALU**:
  - Tự động đồng bộ hóa toán hạng khi kéo dây trực tiếp trên Canvas: chân đầu vào có dây tự động nhận Tag nguồn và khóa điều khiển trên hộp thoại cấu hình.
  - Tự động gán và khóa Tag ngõ ra `OUT` khi nối dây từ Math sang khối Action.
  - Cho phép người dùng trực tiếp sửa đổi nhãn tên chân PIN (Rename Pin) trên hộp thoại và phản chiếu đồng bộ tức thì lên Canvas và thanh công thức.
- **2. Tự Động Thăng Hạng Kiểu Dữ Liệu Đại Số (Implicit Type Promotion)**:
  - Trình biên dịch `RuleCompiler` và `MathMacroLowering` tự động sinh vi mã `SCALE_TAG` ($k=1.0, b=0$) để chuyển đổi ngầm các biến nguyên sang số thực Float32 khi toán tử chạy ở chế độ REAL, đảm bảo chip STM32 thực thi chuẩn xác trong cùng một scan cycle.
  - Phòng vệ nghiêm ngặt chống chia cho 0 với hằng số ngay tại tầng compiler (`SPLC-COMP-MATH-DIV-ZERO`).
- **3. Tối Ưu Bố Cục Đơn Cột Chuẩn Microsoft Fluent 2 (MathConfigDialogView)**:
  - Tái cấu trúc cửa sổ cấu hình từ 2 cột sang 1 cột tinh gọn ($750 \times 620$), tự động ôm khít nội dung (`SizeToContent="Height"`).
  - Tích hợp thanh tính toán công thức đại số và kết quả mô phỏng tức thời vào chung một dải Inset Console gọn gàng (cao 34px), đồng nhất phông chữ `Consolas` 12px và màu mực kỹ thuật `#111827`.
- **4. Nâng Cấp Nền Tảng AI Copilot Công Nghiệp**:
  - Bổ sung `OpenAiCompatibleApiClient` hỗ trợ đa nhà cung cấp LLM chuẩn OpenAI (DeepSeek, Local LLM, Qwen, v.v.).
  - Tối ưu hóa bộ ngữ cảnh `AiContextAggregator`, bộ phân loại ý định `AiIntentClassifier`, bộ tổng hợp giải thích `AiExplanationSynthesizer`, và đồng bộ song ngữ.
- **5. Năng Lực Phần Cứng & Cờ Giám Sát Sức Khỏe Firmware**:
  - Khai báo Bit 16 `SPLC_CAP_MATH_ALU = 0x00010000` trong `SPLC_HardwareCapabilities` tại thanh ghi `0x0A08`.
  - Khai báo Bit 3 `SPLC_HEALTH_MATH_FAULT = 1 << 3` trong `SPLC_HealthFlags`.

## [2.15.1 / Studio v2.15.1] - 2026-11-16 (INNO SETUP 6 WINDOWS DESKTOP INSTALLER, MATH ALU BLOCK & MULTI-DISTRIBUTION PACKAGING - GitHub Release v2.15.1)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Chuẩn Hóa Cơ Chế Nạp Sang Chuẩn IDE Công Nghiệp Toàn Cầu (Universal Industrial IDE Download Standard)**:
  - Cho phép nạp độc lập cấu hình thiết bị (MQTT Broker, TLS/mTLS, LWT, DTU Gateway, RS-485 Modbus, Wi-Fi...) xuống phần cứng ngay cả khi dự án có 0 logic rule.
  - Phù hợp với thông lệ các nền tảng kỹ thuật công nghiệp hàng đầu (Siemens TIA Portal, Rockwell Studio 5000, Codesys), triệt tiêu rào cản "phải có ít nhất 1 Rule mới được nạp".
- **2. Tối Ưu Hóa Hiệu Năng Chuyển Tab với Bộ Nhớ Đệm Visual Tree (`CachedContentPresenter`)**:
  - Triển khai `CachedContentPresenter` lưu trữ và tái sử dụng Visual Tree của các Tab Views.
  - Triệt tiêu hoàn toàn hiện tượng lag giật, rò rỉ bộ nhớ (memory leaks) và chi phí tái tạo controls khi người dùng chuyển đổi liên tục giữa 7 workspaces.
- **3. Đồng Bộ Hai Chiều Trạng Thái Cổng Modbus Master & Chuẩn Hóa Vòng Đời Modal Dialog**:
  - Giải quyết triệt để lỗi ghi đè cấu hình cũ (stale auto-commit on tab switch) khi chuyển từ Tab Canvas sang Tab Thiết bị.
  - Xử lý dứt điểm ngoại lệ `InvalidOperationException` khi đóng hộp thoại `ModbusPortConfigDialogView`.
- **4. Hệ Thống Trạng Thái Biên Dịch Đa Phân Hệ & Tự Động Đồng Bộ Rule Table**:
  - Chuẩn hóa thông điệp trạng thái biên dịch dạng token rút gọn (`{r} rules, {m} MQTT ready`) tự động co giãn theo phân hệ sử dụng.
  - Tự động đồng bộ hóa 100% dữ liệu sang bảng Rule Table khi chuyển tab mà không yêu cầu thao tác lưu thủ công.
- **5. Dịch Vụ Giám Sát Chẩn Đoán Truyền Thông & System Tag Watchdog**:
  - Bổ sung `ICommDiagnosticsService` theo dõi sức khỏe kết nối phần cứng.
  - Tích hợp watchdog kiểm soát tag hệ thống `SYS_COMM_OK`.
- **6. Cụm Khối hàm Tính toán Số học Công nghiệp (Math Block Cluster - ADD, SUB, MUL, DIV, MOD, ABS)**:
  - Ban hành kiến trúc `07-SPLC_SPEC_MATH_BLOCK_ARCHITECTURE.md` và giao thức truyền thông firmware `14-SPLC_SPEC_MATH_007_ICD.md`.
  - Hỗ trợ đầy đủ các kiểu dữ liệu công nghiệp IEC 61131-3: INT16, INT32, REAL với bảo vệ lỗi chia cho 0 (`0xE001`) và tràn số (`0xE002`).
  - Tích hợp hộp thoại cấu hình kiểu dữ liệu trực quan (`MathConfigDialogView`) và hạ tầng biên dịch vi mã `MathMacroLowering`.
- **7. Bộ Cài đặt Desktop Hoàn Chỉnh & Enterprise Packaging Pipeline (Inno Setup 6)**:
  - Ban hành đặc tả kiến trúc đóng gói `05-DESKTOP_INSTALLER_AND_PACKAGING_SPEC.md` và kịch bản `installer/build-installer.ps1`.
  - Tự động đóng gói ứng dụng self-contained .NET 8 `win-x64` kèm công cụ giả lập phần cứng `Tools/SimplePLC.McuEmulator.exe`.
  - Hỗ trợ triển khai im lặng không can thiệp (`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`), đăng ký dự án `.splc` và sinh mã băm SHA-256.
- **8. Kiểm Thử Tự Động & Độ Tin Cậy Tuyệt Đối (100% Pass Rate)**:
  - Toàn bộ **2,224 unit tests** trên toàn bộ giải pháp đạt 100% PASS (1,452 Studio, 275 Application, 243 Protocol, 199 Infrastructure, 55 Domain).
  - 0 vi phạm kiến trúc Clean Architecture, 0 vi phạm token màu Fluent 2 / IBM Carbon, hoàn thành kiểm tra Web Wiki Portal không lỗi.

## [2.14.1 / Studio v2.14.1] - 2026-11-12 (MQTT TLS/MTLS CERTIFICATE STAGING, LAST WILL & TESTAMENT ICD, EXCLUSIVE TAG INGESTION OWNERSHIP - GitHub Release v2.14.1)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Quy Trình Nạp Chứng Chỉ Bảo Mật MQTT TLS/mTLS X.509 (`0x0F00..0x0F46`, `SPLC-SPEC-MQTT-003`)**:
  - Triển khai toàn diện nạp chứng chỉ Root CA, Client Cert, Client Key dạng phân đoạn chunked payload.
  - Tích hợp Smart Sync CRC (đọc `0x0F43..0x0F46`, bỏ qua các chứng chỉ không thay đổi giúp giảm 90% thời gian nạp).
  - Vòng lặp nạp chịu lỗi tối đa 3 lần thử lại và Atomic Commit với magic code `0xA5A5` tại thanh ghi `0x0F42`.
- **2. Đặc Tả & Mã Hóa Gói Tin MQTT Last Will & Testament (`0x0F50..0x0F5F`, `SPLC-SPEC-MQTT-004`)**:
  - Ban hành tài liệu đặc tả `SPLC_SPEC_MQTT_004_LAST_WILL_ICD.md`.
  - Hỗ trợ DTO, Codec và Wire contract cho thông điệp di chúc (LWT) gồm Topic, Payload, QoS và cờ Retain.
- **3. Dịch Vụ Bảo Vệ Quyền Sở Hữu Ghi Tag Độc Quyền (Exclusive Tag Ingestion Ownership)**:
  - Bổ sung `TagWriteOwnershipService` và `TagOptionItem` kiểm soát chặt chẽ việc gán tag đầu vào.
  - Tự động phát hiện và ngăn chặn tranh chấp ghi giữa Modbus Read, MQTT Subscribe, TCP Ingestion và HTTP Ingestion.
- **4. Tự Động Phản Chiếu Mẫu JSON Test Trong MQTT Command Subscribe (Smart Reactive Auto-Sync)**:
  - Tự động đồng bộ hóa danh sách chân ngõ ra vào khung soạn thảo JSON mẫu kiểm thử khi thêm/sửa/xóa chân.
  - Tự động xóa cache `ResolvedPath` khi đổi tên trường (`FieldName`), triệt tiêu hoàn toàn lỗi parser không tìm thấy trường.
- **5. Kiểm Thử Tự Động & Độ Tin Cậy Tuyệt Đối (100% Pass Rate)**:
  - Toàn bộ **2,111 unit tests** trên toàn bộ giải pháp đạt 100% PASS (1,373 Studio, 253 Application, 241 Protocol, 189 Infrastructure, 55 Domain).
  - 0 vi phạm kiến trúc Clean Architecture, 0 vi phạm token màu Fluent 2 / IBM Carbon, hoàn thành kiểm tra Web Wiki Portal không lỗi.

## [2.14.0 / Studio v2.14.0] - 2026-11-12 (STARTUP HUB & START PAGE, BLUEPRINTS HARDWARE COMPATIBILITY, RULECOMPILER MODULARIZATION & FLUENT 2 ERGONOMICS - GitHub Release v2.14.0)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Trung Tâm Khởi Động Hiện Đại (Startup Hub & Start Page)**:
  - Bổ sung màn hình chào đón `StartPageView` chuẩn Fluent 2 Desktop khi khởi động IDE.
  - Quản lý danh sách các dự án gần đây (Recent Projects) kèm đường dẫn, thời gian mở lần cuối và hỗ trợ ghim/mở nhanh.
  - Cho phép tạo mới nhanh dự án theo mẫu phần cứng hoặc mở tệp `.splc` có sẵn trực tiếp từ Start Page.
- **2. Thư Viện Bản Thiết Kế Mẫu & Bộ Lọc Tương Thích Phần Cứng (Blueprints Hardware Compatibility)**:
  - Lọc động danh mục Blueprint theo năng lực phần cứng thực tế của thiết bị (`HasMqttCapability`, `HasWifiCapability`, `HasZigbeeCapability`).
  - Hiển thị chi tiết số lượng I/O yêu cầu, nhãn phiên bản và thẻ tương thích trực quan trên `BlueprintsView`.
- **3. Mô-đun Hóa Trình Biên Dịch Quy Tắc (RuleCompiler Modularization)**:
  - Tách biệt kiến trúc biên dịch logic thành các mô-đun độc lập: `ActionPathTracer`, `CandidateRule`, `MacroLowering`, `PeripheralConfigExtractor`.
  - Triệt tiêu độ phức tạp chu trình cyclomatic complexity, đảm bảo tính tất định và tuân thủ tiêu chuẩn an toàn IEC 61508-3.
- **4. Tinh Chỉnh Công Thái Học Giao Diện Fluent 2 Desktop (Ergonomic Refinements)**:
  - Chuẩn hóa toàn bộ chiều cao controls biểu mẫu (TextBox, ComboBox, segmented buttons) về đồng nhất `28px`.
  - Căn lề trên (`Top`) cho các khung xem trước Payload nhiều dòng (`AcceptsReturn="True"`).
  - Chuẩn hóa phông chữ biểu mẫu về `Segoe UI` và bảo vệ nghiêm ngặt phông `Consolas` cho vùng dữ liệu kỹ thuật (JSON preview, Hex dump, Modbus address).
  - Căn giữa dấu kiểm CheckBox và khôi phục icon nút Refresh trên thanh Quick Connect.
- **5. Tái Cấu Trúc Định Nghĩa Miền & Bản Đồ Thẻ (Clean Architecture Domain Refactoring)**:
  - Di chuyển `TagLayoutMap`, `SPLC_HardwareCapabilities` và các enum thiết bị (`DeviceEnums`, `ModbusSlaveAccessRight`, `MqttDataType`) về tầng `SimplePLC.Domain`.
  - Đảm bảo 100% nguyên tắc phụ thuộc một chiều trong Clean Architecture.
- **6. Kiểm Thử Tự Động & Độ Tin Cậy Tuyệt Đối (100% Pass Rate)**:
  - Toàn bộ **2,063 unit tests** trên toàn bộ giải pháp đạt 100% PASS (1,341 Studio, 252 Application, 233 Protocol, 182 Infrastructure, 55 Domain).
  - 0 vi phạm kiến trúc Clean Architecture, 0 vi phạm token màu Fluent 2 / IBM Carbon, hoàn thành kiểm tra Web Wiki Portal không lỗi.
- **7. Chuẩn Hóa Phân Đoạn Chứng Chỉ Bảo Mật MQTT TLS / mTLS & Checksum Phần Cứng (SPLC-SPEC-MQTT-003, 0x0F00..0x0F46)**:
  - Mở rộng phân vùng Staging Chứng chỉ `0x0F00` thêm 3 thanh ghi phản hồi kiểm tra tính toàn vẹn: `CERT_CRC16_ROOT_CA` (`0x0F44`), `CERT_CRC16_CLIENT_CERT` (`0x0F45`), `CERT_CRC16_CLIENT_KEY` (`0x0F46`).
  - Thiết lập cơ chế Smart Sync trong quy trình Deploy: Host đối soát mã CRC-16 với chứng chỉ đang có trên MCU; tự động bỏ qua việc truyền tải chunks nếu chứng chỉ đã mới nhất, bảo vệ tuổi thọ bộ nhớ Flash và duy trì tốc độ Deploy chu kỳ quét (<100ms).
  - Cập nhật khế ước C header `simpleplc_protocol_v2_0.h` và hằng số `ModbusRegisterMap.cs`.

## [2.13.0 / Studio v2.13.0] - 2026-11-10 (ZIGBEE WIRELESS MODBUS, INDEPENDENT CLOUD UPLINKS, REUSABLE CONTROLS & HARDWARE HIERARCHY - GitHub Release v2.13.0)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Tích Hợp Chuẩn Giao Tiếp Không Dây Zigbee Modbus (Wire Contract V2.0 & SPLC-SPEC-ZIGBEE-006-ICD)**:
  - Bổ sung phân hệ Zigbee Mesh 2.4 GHz với cổng cứng `PortIndex = 4` trên các khối hàm FBD `MB_READ` và `MB_WRITE`.
  - Tự động hiển thị và định tuyến cổng Zigbee trong dialog cấu hình kèm thông tin Kênh và PAN ID khi phân hệ được bật.
  - Tích hợp Hardware Safety Gate chặn gán Slave ID hạn chế (236, 237) tránh xung đột chế độ lệnh AT phần cứng.
- **2. Tách Biệt Độc Lập Các Giao Thức Cloud Uplink (MQTT Client, HTTP Client, TCP Client)**:
  - Tách mục cấu hình Cloud Uplink thành 3 phân hệ dịch vụ độc lập: MQTT Client, HTTP Client và TCP Client hoạt động đồng thời không loại trừ lẫn nhau.
  - Hỗ trợ Dynamic Hardware Capabilities tự động ẩn/hiện dịch vụ theo cờ năng lực phần cứng của từng mẫu thiết bị.
- **3. Thống Nhất Kiến Trúc & Tái Sử Dụng Giao Diện (Reusable UserControls)**:
  - Trích xuất và đồng bộ hóa 1:1 các UserControl dùng chung: `HttpClientConfigControl.xaml` và `TcpClientConfigControl.xaml` giữa Màn hình Thiết bị (`DtuGatewayStudioView`) và Hộp thoại FBD (`HttpClientConfigDialogView`, `TcpClientConfigDialogView`).
  - Tự động khóa và làm mờ giao diện cấu hình kèm thông báo trực quan khi dịch vụ bị vô hiệu hóa.
- **4. Trình Thanh Tra & Kiểm Tra Trực Tiếp Kênh Modbus (Modbus Live Test Inspector)**:
  - Bổ sung `ModbusLiveTestInspectorViewModel` & `ModbusLiveTestInspectorControl` cho phép kiểm tra trực tiếp đường truyền, lọc kênh Modbus Master/Slave và đồng bộ tức thời.
- **5. Hệ Thống System Tags Runtime & Trình Biên Dịch Kích Hoạt Đa Nguồn**:
  - Hỗ trợ toàn diện System Tags (SYS_*) phục vụ giám sát chẩn đoán và tự động hóa mức hệ thống.
  - Hoàn thiện trình biên dịch hỗ trợ kích hoạt Trigger từ nhiều nguồn tín hiệu.
- **6. Cơ Chế Phòng Vệ Nhập Liệu Công Nghiệp (Industrial Form Input Defense)**:
  - Triển khai nghiêm ngặt hành vi `LostFocus` và `Enter` với tính năng Auto-Normalize và Auto-Revert trên toàn bộ các TextBox thông số công nghiệp, đảm bảo nguyên tắc Visual Truth (Axiom 2).
- **7. Chuẩn Hóa Phân Tầng Danh Mục Thiết Bị (Hardware Hierarchy)**:
  - Phân tách rõ ràng 3 cấp độ định danh: Device Class (Remote I/O, Gateway, Data Logger), Target Device Model, và Hardware/Firmware Version trên `DeviceInfoDialogView` và `NewProjectDialogView`.
- **8. Kiểm Thử Tự Động & Độ Tin Cậy Tuyệt Đối (100% Pass Rate)**:
  - Toàn bộ **2,001 unit tests** trên toàn bộ giải pháp đạt 100% PASS (1,301 Studio, 242 Application, 223 Protocol, 180 Infrastructure, 55 Domain).
  - 0 vi phạm kiến trúc Clean Architecture, 0 vi phạm token màu Fluent 2 / IBM Carbon, hoàn thành kiểm tra Web Wiki Portal không lỗi.

## [2.12.0 / Studio v2.12.0] - 2026-11-02 (DTU GATEWAY MULTI-PROTOCOL ROUTING STUDIO, BIDIRECTIONAL SYNC, MQTT MASTER SWITCH & COMPACT BROKER DIALOG - GitHub #10)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Đồng Bộ Hóa Toàn Diện Master Specification (`SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`)**:
  - Bổ sung phân hệ DTU Gateway vào mục Subsystem Detailed ICDs (Mục 9 liên kết `SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md`).
  - Mở rộng Master Memory Map V2.0 với 192 thanh ghi Holding Registers (`0x1600..0x16BF`, 384 Bytes) gồm 3 khối: HTTP REST Client (`0x1600`), TCP Socket (`0x1640`), và Routing & Payload Format (`0x1680`).
  - Thêm đặc tả cấu trúc C `SPLC_DtuHttpConfig_t`, `SPLC_DtuTcpConfig_t`, `SPLC_DtuRoutingConfig_t`, các hằng số thanh ghi và macro kiểm tra tĩnh `_Static_assert` trong `simpleplc_protocol_v2_0.h`.
  - Mở rộng Conformance Checklist với tiêu chí `CHKL-24: DTU Gateway Multi-Channel Routing & Wire Conformance (0x1600..0x16BF & SPLC-SPEC-DTU-001)`.
  - Hoàn thiện toàn diện chỉ mục tra cứu Master Specification với đủ 15 liên kết tới toàn bộ Subsystem Wire ICDs, MCU Conformance Spec và 5 Sổ tay khối hàm IEC 61131-3 FBD.
- **2. Đồng Bộ Hai Chiều & Vòng Đời Tự Động DTU Gateway Studio (Bidirectional Sync & Auto-Refresh Lifecycle)**:
  - Đồng bộ hóa 2 chiều tức thì giữa Studio DTU Gateway và các Dialog cấu hình toàn cục (Global Modbus Master Ports & Global MQTT Broker Settings).
  - Tự động nạp và phản chiếu cấu hình khi mở DTU Studio (`OnNavigatedToAsync`) hoặc thay đổi thông số mạng.
- **3. Cải Tiến Hộp Thoại MQTT Broker & Tính Năng Tự Động Đổi Cổng (Auto-Switching 1883/8883)**:
  - Bố cục 1 cột tinh gọn Fluent 2 Desktop (Compact 1-Column Layout) thay thế layout dàn trải cũ.
  - Tự động chuyển đổi cổng mạng thông minh: Bật TLS $\rightarrow$ 8883, Tắt TLS $\rightarrow$ 1883 (bảo toàn cổng tùy biến người dùng).
  - Tích hợp Master Switch ("Kích hoạt dịch vụ MQTT Client trên thiết bị"): Khi tắt, tự động làm mờ (`Opacity="0.55"`) và khóa toàn bộ các card cấu hình Broker, Network, TLS và nút Test Connection.
  - Loại bỏ hoàn toàn khối inline TLS thừa trên DTU view, thay bằng nút điều hướng chuyên dụng `[Certs & Advanced...]` mở hộp thoại cấu hình TLS/mTLS tập trung.
- **4. Tinh Gọn Khối Lập Trình Canvas: Gỡ Bỏ Khối DTU Node Thừa**:
  - Loại bỏ hoàn toàn khối DTU Gateway trên FBD Canvas (`DtuGatewayNodeViewModel`, toolbox item) nhằm giải phóng không gian lập trình logic cho người dùng, chuyển đổi 100% việc cấu hình DTU sang Studio chuyên dụng độc lập.
- **5. Chuẩn Hóa Thuật Ngữ Giao Diện Người Dùng (Zero Vi Điều Khiển / Zero PLC)**:
  - Thay thế toàn bộ các từ ngữ kỹ thuật nội bộ "vi điều khiển", "MCU" và "PLC" bằng "thiết bị" / "device" trên toàn bộ giao diện và từ điển song ngữ.
- **6. Chuẩn Hóa 3 Chế Độ Định Dạng Dữ Liệu DTU (Standard IEC JSON / Custom Template / Raw Passthrough)**:
  - Cho phép tùy chọn linh hoạt giữa định dạng IEC JSON tự động, nạp template tùy biến từ Studio, hoặc truyền dòng byte thô nguyên bản (Raw Passthrough) triệt tiêu hoàn toàn chi phí xử lý chuỗi và tối ưu bộ nhớ vi điều khiển.
- **7. Hoàn Thiện Giao Tiếp HTTP REST & TCP Socket**:
  - Hỗ trợ HTTP kích hoạt theo sự kiện (`OnDataReceived`) hoặc gửi theo chu kỳ (`Periodic`).
  - Hỗ trợ gói tin báo danh kết nối TCP Socket (Registration Packet: None, OnConnect, PrependToEveryPacket) và heartbeat giữ phiên PING.
  - Khôi phục chuẩn Host đồng nhất toàn nền tảng: Giữ nguyên `remote_host` = 64 bytes (32 registers, khớp 100% với MQTT Broker Host), phân bổ `heartbeat_payload` = 16 bytes và `registration_payload` = 32 bytes (vừa vặn cho MAC/IMEI/Station ID), đảm bảo tổng đúng 128 bytes (64 registers).
- **8. Kiểm Thử Đầy Đủ & Độ Tin Cậy Tuyệt Đối (100% Pass Rate)**:
  - Toàn bộ 1,697 unit tests trên 5 tầng kiến trúc Clean Architecture đều PASS (1,012 Studio, 218 Protocol, 180 Infrastructure, 233 Application, 54 Domain).
  - 0 vi phạm kiến trúc Clean Architecture, 0 vi phạm token màu/hình học XAML.

## [2.11.4 / Studio v2.11.4] - 2026-10-29 (MODBUS SLAVE INDUSTRIAL FIXED MEMORY MAP, MOXA SEGMENTED TABS & 5-COLUMN LEAN DATAGRID - GitHub #11)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Chuẩn Hóa Bản Đồ Địa Chỉ Bộ Nhớ Modbus Slave Cố Định (Industrial Fixed Memory Map, SPLC-SPEC-SLAVE-001)**:
  - Loại bỏ hoàn toàn bảng ánh xạ động thủ công (`0x1500..0x157F`); chuyển đổi sang bản đồ địa chỉ cố định từ nhà máy chuẩn công nghiệp (tương tự Schneider Electric, Moxa ioLogik, Advantech ADAM).
  - Truy xuất trực tiếp RAM $O(1)$, triệt tiêu độ trễ phân giải và tối ưu hóa tài nguyên MCU.
  - Hỗ trợ đồng thời truy cập cấp Bit (Coils 0xxxx FC 01/05/15, Discrete Inputs 1xxxx FC 02) và cấp Word (Holding Registers 4xxxx FC 03/06/16).
- **2. Tinh Gọn Tham Số Cấu Hình Cổng Slave**:
  - Loại bỏ 2 thông số nội bộ không cần thiết trên giao diện: `Inter-frame Delay (ms)` (được quản lý tự động bởi phần cứng RTU $t_{3.5}$) và `ModbusSlaveSandboxLabel` (vùng sandbox `0x1500` cũ).
- **3. Phân Đoạn Bộ Nhớ Dạng Tab Phong Cách Moxa (Segmented Navigation Tabs)**:
  - Thêm 4 tab điều hướng với bộ đếm số lượng trực tiếp: `Tất cả (11)`, `Holding Registers 4xxxx (8)`, `Coils 0xxxx (2)`, `Discrete Inputs 1xxxx (1)`.
  - Giúp kỹ sư tra cứu tập trung, không cần cuộn dọc tìm kiếm giữa các phân vùng khác nhau.
- **4. Tinh Giản Bảng Địa Chỉ 5 Cột Vàng & Chuẩn Hóa Typography**:
  - Rút gọn bảng DataGrid còn 5 cột cốt lõi: `Modbus Address (1-based)` (kèm hover Tooltip hiển thị Protocol Wire Offset Hex và Modbus Function Code), `Device Tag`, `Data Type`, `Access Right`, và `Description` (kèm công thức tính offset và chỉ dẫn High Word First).
  - Căn lề trái toàn bộ các cột, chuẩn hóa phông chữ hệ thống `Segoe UI` tạo thẩm mỹ đồng bộ Fluent 2 Desktop.
- **5. Kiểm Thử Tự Động & Tài Liệu Sống (100% Pass Rate)**:
  - Vượt qua 100% toàn bộ 1,646 unit tests (967 tests Studio, 215 tests Protocol, 179 tests Infrastructure, 231 tests Application, 54 tests Domain).
  - Biên soạn lại toàn diện tài liệu tích hợp SCADA: `docs-portal/vi/tools/MODBUS_SLAVE_MAPPING_AND_SCADA_INTEGRATION_MANUAL.md`.

## [2.11.3 / Studio v2.11.3] - 2026-10-26 (RS-485 MODBUS MULTI-PORT MASTER & SLAVE SCADA INTEGRATION, MEMORY SANDBOX, 0x1500 EXPORT & DIALOG ERGONOMICS)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Đa Cổng RS-485 Hỗ Trợ Master & Slave (`0x1400..0x143F`, SPLC-SPEC-MBM-003)**:
  - Cấu hình vai trò cổng `Master` hoặc `Slave` độc lập cho từng cổng RS-485 vật lý.
  - Phân vùng cấu hình cổng mở rộng trường `PORT_ROLE (0=Master, 1=Slave)` và `SLAVE_ID (1..247)`.
  - Tự động lọc sạch dropdown của các khối Master (`MB_READ`/`MB_WRITE`): Chỉ hiển thị các cổng Master thực sự khả dụng, loại bỏ chuỗi thô `[SLAVE - UNAVAILABLE]`, tự động chuyển sang cổng Master hợp lệ đầu tiên nếu cổng cũ chuyển thành Slave.
- **2. Bảng Ánh Xạ Bộ Nhớ Modbus Slave & Cơ Chế Sandbox 3 Cấp Độ (`0x1500..0x157F`, SPLC-SPEC-SLAVE-001)**:
  - Khai báo tối đa 32 bản ghi ánh xạ thanh ghi nhị phân (mỗi entry 4 regs = 8 bytes).
  - Sandbox bảo vệ an toàn 3 tầng: Khóa cứng `🔒 ReadOnly` đối với ngõ vào vật lý `DI0..DI7`, `AI0..AI3` (ngăn SCADA ghi đè làm sai lệch cảm biến và nút E-Stop); cho phép tùy biến quyền `ReadOnly` / `ReadWrite` cho `VREG`, `VFLAG`, `DO`.
  - Chặn đứng mọi truy vấn ngoài bảng hoặc vào vùng nạp rule (`0x9000`) và commit (`0xA000`) với ngoại lệ `Modbus Exception 0x02` (Illegal Data Address).
- **3. Xuất Bản Đồ Ánh Xạ Không Giật Lag (Zero-Lag Async Export)**:
  - Xuất bảng Modbus Slave Map ra tệp `.csv` (mã hóa chuẩn UTF-8 kèm BOM tương thích 100% Microsoft Excel tiếng Việt) và `.md` (Markdown).
  - Triệt tiêu hoàn toàn hiện tượng freeze/lag UI: Chạy ngầm đa luồng `Task.Run`, cung cấp Owner Window handle, giới hạn thư mục duyệt Shell MRU và nút `[📁 Mở thư mục]` điều hướng tức thì.
- **4. Safety Gate Trình Biên Dịch (`RuleCompilerSlavePortSafetyGate`)**:
  - Chặn đứng tại thời điểm biên dịch F7 nếu phát hiện khối lệnh `MB_READ` hoặc `MB_WRITE` định tuyến vào cổng đang đặt chế độ `Slave`, cảnh báo rõ ràng mã lỗi và tên cổng.
- **5. Công Thái Học Cửa Sổ & Chuẩn Hóa Đa Ngữ (Dialog Ergonomics & Localization)**:
  - Nâng cấp kích thước hộp thoại cấu hình cổng RS-485 lên `1020 x 680` (hỗ trợ thu phóng tối thiểu `920 x 560`).
  - Hỗ trợ độc lập Minimize/Maximize (`WindowChromeHelper.EnableIndependentMinimize="True"`).
  - Việt hóa và Anh hóa 100% tất cả nhãn, thẻ thông tin Master, tooltip và huy hiệu trạng thái.
- **6. Kiểm Thử Tự Động & Đo Lường Hiệu Năng (Test Automation & Benchmark Verification)**:
  - Vượt qua 100% toàn bộ 31 kịch bản kiểm thử tự động trên cặp cổng nối tiếp vật lý thực `COM7` <-> `COM9` (115200 bps).
  - Vượt qua 100% toàn bộ 229 bài kiểm thử chuyên biệt Modbus Master/Slave và 1,515+ tests toàn solution.
  - Đo lường BenchmarkDotNet: Bộ giải mã nhị phân Wire V2 chạy ở mức nanosecond/microsecond, biên dịch FBD chỉ mất 38 µs, tính toán CRC-16 3.2KB đạt 6.8 µs (Zero-Alloc).
- **7. Khế Ước Năng Lực Phần Cứng `SPLC_CAP_MODBUS_SLAVE = 0x4000` (Bit 14) & Fail-Fast Deploy Gate (`0x0A08`)**:
  - Chuẩn hóa cờ `SPLC_CAP_MODBUS_SLAVE = 0x4000` (Bit 14) tại thanh ghi `0x0A08` cho MCU Firmware và App Studio.
  - Tích hợp chốt Fail-Fast tại `RuleTableWriter.cs`: Khi project có cổng Slave bật, nếu MCU thiếu cờ `0x4000` thì lập tức dừng nạp và báo lỗi an toàn.
  - Kích hoạt tiến trình nạp 128 thanh ghi bảng ánh xạ Sandbox `0x1500..0x157F` xuống MCU trong quy trình Deploy.

---

## [2.11.2 / Studio v2.11.2] - 2026-10-24 (MQTT PUB COMMIT VALIDATION, AUTO-GENERATED CUSTOM TEMPLATE & TAG DATA TYPE REGISTRY 0x0080 SYNC)

### Added & Fixed (Firmware MCU & App Studio Alignment)
- **1. Đồng Bộ Bảng Kiểu Dữ Liệu Tag Registry (`0x0080..0x00BF`, 128 Tags x 1 Byte, SPLC-SPEC-IEC-002)**:
  - Tự động nạp bảng kiểu dữ liệu (`1=BOOL, 2=INT32, 3=REAL`) từ Tag Catalog trước khi thực hiện COMMIT.
  - Tự động nhận diện các chân kiểu `Real` từ khối `MB_READ` và đánh dấu kiểu `REAL (3)` cho tag đích (như tag 40, 72), khắc phục triệt để hiện tượng in số thực dưới dạng số nguyên raw bit (như 1130823396 thay vì 229.5).
- **2. Tự Động Sinh Template Chuẩn Trong Chế Độ Visual Fields / JSON**:
  - Studio tự động sinh Custom Template chuẩn từ danh sách Key và ánh xạ tới các token `{val1}`..`{val8}` tương ứng với `bound_tags[0..7]`:
    `{"device":"{device}","ts":{ts},"values":{"v_avg":{val1},"i_avg":{val2}}}`
    và chuyển cờ nạp xuống thiết bị thành `PayloadMode = 2 (Custom)`.
  - Giúp broker nhận được JSON có đầy đủ tên thuộc tính đúng như Payload Preview mà không đòi hỏi MCU phải lưu trữ chuỗi tên trường.
  - Chặn các token tùy biến không hợp lệ trong chế độ nhập tay, cảnh báo người dùng ngay trên giao diện.
- **3. Bắt Lỗi Commit Trung Thực & Xác Thực Phiên Bản (`ActiveRuleVersion 0xA001`)**:
  - Khắc phục lỗi false positive (Studio báo thành công dù MCU từ chối commit do sai cú pháp template).
  - Đọc phiên bản active ban đầu tại `0xA001`, bắt lập tức trạng thái `CONFIG_STATUS == 4 (ERROR)` và hiển thị mã lỗi chi tiết từ `0xA003 (CONFIG_ERROR)`.
  - Chỉ công nhận Deploy thành công khi `CONFIG_STATUS == 3 (READY)` VÀ `ActiveRuleVersion` thực sự tăng lên.
- **4. Kiểm Thử Tự Động (Verification & Test Coverage)**:
  - Bổ sung bộ kiểm thử `RuleCompiler_VisualFieldsMode_GeneratesCustomTemplateWithValPlaceholders` và xác thực xử lý lỗi commit.
  - Vượt qua 100% toàn bộ 1,489 bài kiểm thử tự động trên toàn giải pháp.

---

## [2.11.1 / Studio v2.11.1] - 2026-10-24 (MODBUS CONFIG PERSISTENCE, DIALOG ERGONOMICS, VECTOR REMOVE ICONS & PIN DISPLAY SIMPLIFICATION)

### Added & Standardized
- **1. Bảo Toàn Cấu Hình Modbus Master Khi Tải/Đổi Cổng RS-485 (`ModbusReadConfigDialogViewModel`, `ModbusWriteConfigDialogViewModel`)**:
  - Triển khai cơ chế đồng bộ in-place (`RefreshAvailablePorts`): Cập nhật danh sách cổng mà không xóa/gán lại toàn bộ collection, bảo toàn 100% `PortIndex`, `ReadMode`, `FunctionCode`, `TriggerMode`.
  - Khắc phục hoàn toàn tình trạng mất dữ liệu cấu hình và viền đỏ validation ComboBox khi mở lại hộp thoại cấu hình cổng.
- **2. Chuẩn Hóa Cửa Sổ Cấu Hình & Công Thái Học HMI (ISA-101 / Slate Gray Ergonomics)**:
  - Loại bỏ hoàn toàn nút Minimize và Maximize (`ResizeMode="NoResize"`) trên toàn bộ 5 hộp thoại cấu hình (`ModbusReadConfigDialogView`, `ModbusWriteConfigDialogView`, `MqttConfigDialogView`, `MqttSubConfigDialogView`, `DirectWriteConfigDialogView`), chỉ giữ lại duy nhất nút đóng **[X]**.
  - Thiết kế `TableRowDeleteBtnStyle` chuẩn kích thước `25x25px`, vector `Path` đối xứng 4 chiều (`M 3,3 L 13,13 M 13,3 L 3,13`) nằm chính giữa `Canvas (16x16)` & `Viewbox (9x9)`, triệt tiêu hiện tượng lệch subpixel và méo viền nút xóa.
  - Đồng bộ chiều cao toàn bộ các điều khiển trên dòng cấu hình (`Height="25"` cho TextBox, ComboBox, Type Border, Remove Button), loại bỏ rung giật baseline khi hiển thị.
- **3. Tối Giản Nhãn Chân Khối Modbus FBD (Nodify Canvas Clarity)**:
  - Đơn giản hóa `DisplayTitle` và `Connector.Title` của `ModbusPinBindingViewModel` chỉ hiển thị nhãn ngắn gọn của Pin (ví dụ: `Total_kWh`), triệt tiêu xung đột va chạm chữ với các tham số khối ở cột trái trên Canvas.
  - Lưu giữ thông tin thanh ghi chi tiết (`offset +58`, `VREG_RETAIN...`) trong tooltip `Connector.Description` đa ngữ.
- **4. Tách Bạch Khối Đọc Modbus và Khối Phát MQTT Qua Thanh Ghi PLC**:
  - Chuẩn hóa kiến trúc kết nối: `MB_READ` đưa trực tiếp dữ liệu vào các thanh ghi PLC (`VREG`, `VREG_RETAIN`), `MQTT_PUB` trỏ trực tiếp đến thanh ghi trong bảng cấu hình mà không cần dây nối bắc cầu phức tạp.
- **5. Kiểm Thử & Kiểm Định Độ Tin Cậy (Verification & 100% Pass Rate)**:
  - Bổ sung bộ kiểm thử `DialogStylingAndWindowResizeTests` và `ModbusReadNodeViewModelTests`.
  - Khắc phục race condition trong stress test `F3_02_Unplug_During_ActivePolling_TerminatesLoop_RecoversOnReplug`.
  - Vượt qua toàn bộ 1,483 / 1,483 test case (0 Failed) trên toàn bộ 5 dự án test.

---

## [2.12.0 / Studio v2.8.0] - 2026-10-23 (WIRE PROTOCOL V2.0 CONTRACT HARMONIZATION: TAG REGISTRY 0x0080, ORTHOGONAL RULE FLAGS & MB_WRITE HARDWARE LIMITS)

### Added & Standardized (Firmware MCU & App Studio Alignment)
- **1. Bảng Kiểu Dữ Liệu Tag (`0x0080..0x00BF`) & Bit Capability `SPLC_CAP_FLOAT32` (0x0800)**:
  - Khởi tạo chính thức bit capability phần cứng `SPLC_CAP_FLOAT32 = 0x0800` (Bit 11) trong thanh ghi `0x0A08` (`simpleplc_protocol_v2_0.h`, `DeviceEnums.cs`).
  - Hiện thực hóa hàm mã hóa/giải mã bảng kiểu tag `RegisterCodec.EncodeTagDataTypes` và `DecodeTagDataTypes` (64 registers = 128 bytes, 2 tags/reg: High Byte = Tag $2k$, Low Byte = Tag $2k+1$).
  - Tích hợp bước nạp an toàn bảng `0x0080..0x00BF` qua `ModbusChunkPlanner` trong `RuleTableWriter.DeployRulesAsync` trước khi kích hoạt atomic commit `0xA000 = 0xA5A5`.
  - Mặc định byte `0 = SPLC_DATA_TYPE_NONE` được coi là `INT32` tương thích ngược 100%.
- **2. Chuẩn Hóa Ranh Giới Giới Hạn Khung Tin `MB_WRITE` (ICD MBM-002 Alignment)**:
  - Hiệu chỉnh tài liệu ICD MBM-002: Direct Mode giới hạn `1..16` coils/registers (khớp chính xác với mảng vật lý `direct_pins[4]` và bộ đệm RTOS MCU); Channel-Indexed Mode giới hạn `1..64` kênh.
  - Bổ sung chốt an toàn xác thực 2 cấp: Chặn ngay tại UI Dialog (`ModbusWriteConfigDialogViewModel.cs`) và chặn tại `RuleCompiler.cs` với chẩn đoán lỗi `ERR_MB_WRITE_DIRECT_LIMIT` / `ERR_MB_WRITE_CHANNEL_LIMIT`.
  - Xác nhận dùng chung bit capability `SPLC_CAP_MODBUS_MASTER = 0x0100` cho cả `MB_READ` và `MB_WRITE`.
- **3. Phân Tách Trực Giao Cờ `flags` Rule (Orthogonal Rule Flags - Khắc Phục Lỗi Ép Kiểu IEEE-754)**:
  - Tách trường `flags` (Byte 13 High trong `SPLC_RuleRecord_t`) thành 2 cờ độc lập:
    * `Bit 0 (0x01)`: `SPLC_RULE_FLAG_TRIGGER_FLOAT` (Quy định ngưỡng `threshold_lo` và `threshold_hi` là số thực Float32 IEEE-754).
    * `Bit 1 (0x02)`: `SPLC_RULE_FLAG_ACTION_FLOAT` (Quy định tham số tác động `action_param` là số thực Float32 IEEE-754).
    * `0x03`: `SPLC_RULE_FLAG_FLOAT_DATA` (Legacy alias khi cả Trigger và Action đều là Float32).
  - Khắc phục triệt để lỗi ép kiểu sai số nhị phân khi Trigger là số nguyên INT32 (ví dụ `AI > 80`) nhưng Action là số thực REAL (ví dụ `SET VREG_REAL = 2.5f`), đảm bảo MCU so sánh nguyên chính xác và ghi đúng giá trị float.
  - Chuẩn hóa: `ACT_SCALE_TAG` dùng `flags = 0x03`, `INC_COUNTER` chỉ hỗ trợ số nguyên, `ADD_TAG` hỗ trợ số thực khi `flags & 0x02`.
- **4. Độ Tin Cậy & Bộ Kiểm Thử (Verification & Testing)**:
  - Bổ sung kiểm thử `RegisterCodecTests` cho bảng `0x0080` và cờ trực giao `SPLC_RuleFlags`.
  - Bổ sung kiểm thử `RuleMapperTests` cho mixed rule (Trigger Int + Action Float).
  - Bổ sung kiểm thử `McuReferenceSimulatorTests` đọc/ghi `0x0080` và quét chu kỳ thực tế với mixed rule.
  - Toàn bộ 1,446 unit tests trên cả 5 project test suite (`Protocol`, `Application`, `Domain`, `Infrastructure`, `Studio`) đều vượt qua 100%.

---

## [2.11.0 / Studio v2.7.0] - 2026-10-23 (MULTI-SUBSYSTEM RULE TABLE HUB, LEFT-ALIGNED INDUSTRIAL ERGONOMICS & TWO-WAY CANVAS DELETION SYNC)

### Added & Standardized
- **Trung Tâm Quản Trị Luật & Phân Hệ Đa Dịch Vụ 4 Sub-Tabs (`RuleTableView.xaml`, `RuleTableViewModel.cs`)**:
  - Tái cấu trúc màn hình Rule Table thành trung tâm chỉ huy 4 Sub-Tabs chuyên biệt:
    1. **SubTab 0 (Logic Rules)**: Tập luật điều khiển tự động hóa (Trigger - Guard - Action), bộ lọc Status Pills (All / Active / Disabled), tìm kiếm thời gian thực, thẻ thanh tra giải mã bytecode 32-byte.
    2. **SubTab 1 (Modbus Master)**: Tổng hợp toàn bộ lệnh `MB_READ`/`MB_WRITE` từ Canvas (FC01/FC02/FC03/FC04/FC05/FC06/FC15/FC16), phân định cổng RS-485 Port 1..4, Slave ID, Địa chỉ thanh ghi (Hex/Dec), Độ dài, Chế độ đọc/ghi (Periodic/Event), Chân/VREG đích.
    3. **SubTab 2 (MQTT Services)**: Tổng hợp toàn bộ dịch vụ viễn trắc `MQTT_PUB` và điều khiển `MQTT_SUB`, Topic URI, Cấp độ QoS (0/1/2), Payload Summary và trạng thái kết nối.
    4. **SubTab 3 (Function Blocks)**: Tổng hợp các khối hàm chuẩn IEC 61131-3 (Bộ định thời TON/TOF/TP/CYCLE, Bộ đếm CTU/CTD, Khối chuẩn hóa Scale), thông số Preset ($PT$, $PV$), Tín hiệu vào/ra.
- **Cơ Chế Đồng Bộ & Xóa Hai Chiều (Bidirectional Deletion & Canvas Sync)**:
  - Bổ sung lệnh xóa và callback điều phối: `DeleteModbusCommandCommand`, `DeleteMqttServiceCommand`, `DeleteFunctionBlockCommand`.
  - Khi xóa một dòng lệnh từ bất kỳ Sub-Tab nào trong Rule Table, hệ thống tự động tìm và xóa node tương ứng trên FBD Canvas, ngắt các dây kết nối liên quan, dọn dẹp Tag Catalog và cập nhật lại bộ nhớ định mức.
  - Tách bạch cấu hình logic và phần cứng: Các thông số vật lý (Baud rate cổng RS-485, Wi-Fi credentials, MQTT Broker IP) được liên kết trực tiếp tới hộp thoại Device Settings.
- **Chuẩn Hóa Công Thái Học & Thẩm Mỹ Công Nghiệp (ISA-101 / Slate Gray Ergonomics)**:
  - **Căn lề trái thẳng hàng tuyệt đối (Left-Aligned Precision)**: Toàn bộ Column Headers và Text Cells trong các bảng đều được căn lề trái chuẩn xác với lề thụt `Margin="10,0"` khớp với `Padding="10,8"` của Header, khắc phục hoàn toàn hiện tượng lệch hàng ziczac.
  - **Triệt tiêu ô Selection dư thừa (Hidden RowHeader)**: Cấu hình `HeadersVisibility="Column"` và ẩn triệt để `DataGridRowHeader (Width=0, Visibility=Collapsed)` trên toàn bộ hệ thống Studio.
  - **Chuẩn hóa cột Action đồng bộ (Uniform 120px Action Column)**: Cột Action trên cả 4 Sub-Tabs đều có độ rộng cố định `120px` với 2 nút icon xúc giác nhỏ gọn: `[ ✏️ ]` (*View on Canvas*) và `[ 🗑️ ]` (*Delete*) kèm Tooltip đa ngữ đầy đủ.
- **Hỗ Trợ Song Ngữ Toàn Diện (Full Bilingual i18n Vi/En)**:
  - Bản địa hóa 100% các tiêu đề Sub-Tab, tiêu đề cột bảng dữ liệu, thanh thông báo liên kết phần cứng và trạng thái trống (Empty State Cards).
- **Độ Tin Cậy & Bộ Kiểm Thử (Verification & Testing)**:
  - Bổ sung unit test `Test_RuleTableViewModel_DeleteSubsystemItems_RemovesFromCollectionAndFiresCallback` trong `SimplePLC.Studio.Tests`.
  - Bộ kiểm thử 827/827 tests vượt qua 100%, biên dịch sạch 0 cảnh báo, 0 lỗi.

---

## [v2.0.1 / Studio v2.6.1] - 2026-10-22
### Added
- **Cycle Timer Function Block (`REPEAT_CYCLE` / `SPLC_TimerMode.CYCLE = 4`)**:
  - Khối định thời chu kỳ lặp lại tuần hoàn với 2 thông số thời gian độc lập $T_{ON}$ (Thời gian bật) và $T_{OFF}$ (Thời gian nghỉ).
  - Hỗ trợ lựa chọn pha khởi đầu: Bật trước (`StartWithOn = true`) hoặc Nghỉ trước (`StartWithOn = false`).
  - Cơ chế bảo vệ ngắt an toàn tức thì (Instant Fail-Safe Cutoff): Khi $In = 0$, $Q$ rớt về $0$ ngay lập tức và $ET$ reset về $0$.
  - Compiler Step 2b: Phân rã macro thành 4 candidate rules an toàn kết hợp Stable Topological Sort.
  - Đồng bộ bảng Dedicated Timers MCU (`0x0B00..0x0B3F` mode `CYCLE = 4`) và firmware header `SPLC_TIMER_MODE_CYCLE = 4`.
  - Hỗ trợ song ngữ đầy đủ Tiếng Việt và Tiếng Anh trên UI Studio, Inspector và Natural Logic Narrative.

---

## [2.10.0] - 2026-10-22 (HARDWARE-AWARE RS-485 AUTO-SYNC, MULTI-PORT MODBUS MASTER CONFIGURATION & SAFETY GATES)

### Added & Standardized
- **Thanh Ghi Tự Mô Tả Số Cổng RS-485 Vật Lý (`0x0A0A`, SPLC_ADDR_HW_RS485_PORT_COUNT)**:
  - Bổ sung thanh ghi 16-bit `0x0A0A` (uint16, FC03 RO) vào [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h) và [`src/SimplePLC.Protocol/Constants/ModbusRegisterMap.cs`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Constants/ModbusRegisterMap.cs).
  - Phản ánh số lượng cổng RS-485 vật lý thực tế trên vi điều khiển: `0` (None), `1` (Micro), `2` (Standard SimplePLC), `4` (Modular/Gateway).
  - Tự động nhận diện trong bước bắt tay kết nối (Handshake Step 3b); đồng bộ danh sách cổng hiển thị trên Studio, khóa/mờ các cổng không tồn tại, cập nhật ComboBox chọn cổng trên khối FBD.
  - Cơ chế fail-safe fallback: Nếu đọc `0x0A0A` lỗi hoặc timeout trên firmware cũ V1, tự động fallback về 2 cổng nếu có cờ `SPLC_CAP_MODBUS_MASTER (0x0100)` tại `0x0A08`.
- **Phân Vùng Cấu Hình Đa Cổng RS-485 Modbus Master (`0x1400..0x143F`, SPLC-SPEC-MBM-003)**:
  - Quy hoạch 64 thanh ghi nhị phân cố định (128 bytes) cho tối đa 4 cổng RS-485 vật lý (16 thanh ghi = 32 bytes mỗi cổng).
  - Cấu trúc nhị phân C byte-exact `SPLC_ModbusPortConfigRecord_t` `#pragma pack(push, 1)`: Control/Port, BaudRate (uint32 BE), Parity, Framing (Data/Stop bits), Timeout, Delay, Retries, PortName (12B ASCII).
  - Bổ sung codec 2 chiều `ModbusPortConfigCodec.cs` mã hóa/giải mã toàn vẹn 64 thanh ghi.
- **Hai Tầng Chốt An Toàn Chặn Lỗi Vượt Cổng (Safety Gates)**:
  - **Studio Compiler Gate (`RuleCompiler.cs`)**: Quét mọi khối `MB_READ`/`MB_WRITE`. Nếu `PortIndex >= physicalRs485PortCount`, compiler ngắt biên dịch và báo lỗi chặn `DiagnosticSeverity.Error`.
  - **Deploy Gate (`RuleTableWriter.cs`)**: Chặn nạp và trả về `SPLC_ErrorCode.UNSUPPORTED (0x0002)` nếu dự án kích hoạt cổng vượt quá phần cứng thực tế.
- **Tiêu Chí Nghiệm Thu Firmware Mới (CHKL-22)**:
  - Bổ sung `CHKL-22: RS-485 Physical Port Count & Multi-Port Config Conformance` vào cả Master Spec ([`docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md)) và MCU Conformance Spec ([`docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md)).

## [2.9.0] - 2026-10-21 (REAL / FLOAT32 SPECIFICATION STANDARDIZATION, TAG DATA TYPE REGISTRY & FIRMWARE CONFORMANCE SYNC)

### Added & Standardized
- **Bảng Khai Báo Kiểu Dữ Liệu Tag (Tag DataType Registry: `0x0080..0x00BF`)**:
  - Bổ sung phân vùng 64 thanh ghi Modbus (128 bytes) tại địa chỉ `0x0080` (FC03/FC16 R/W) vào [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h) (`SPLC_ADDR_TAG_DATA_TYPES`) và [`src/SimplePLC.Protocol/Constants/ModbusRegisterMap.cs`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Constants/ModbusRegisterMap.cs) (`TagDataTypesBaseAddress`).
  - Mỗi Tag trong Tag Catalog được biểu diễn bởi 1 byte theo enum `SPLC_TagDataType_t`: `1 = BOOL`, `2 = INT32`, `3 = REAL`. Đóng gói 2 tags/register (High Byte: Tag $2k$, Low Byte: Tag $2k+1$).
  - Host Studio ghi mảng này xuống `0x0080` khi nạp cấu hình (Deploy) để MCU nhận biết chính xác kiểu dữ liệu tự nhiên của từng Tag.
- **Quy Chuẩn Xử Lý Số Thực `REAL` (Float32 IEEE-754) Bắt Buộc Cho Firmware MCU**:
  - **Rule Engine**: Khi cờ `rule.flags & 0x01 != 0` (`SPLC_RULE_FLAG_FLOAT_DATA`), MCU bắt buộc thực hiện so sánh số thực Float32 IEEE-754 với sai số $\epsilon = 10^{-5}$ đối với các phép so sánh `=`, `!=`, `>`, `<`, `>=`, `<=`, `BETWEEN`. Tuyệt đối không từ chối nạp hay trả Exception `0x03`.
  - **MB_READ (Modbus Master Poller)**:
    - Nếu chân đọc cấu hình `DATA_TYPE == 6` (`Real`): MCU đọc float IEEE-754, nhân `multiplier`, ghi thẳng vào `g_tag_store[target].as_real`.
    - Nếu chân đọc là số nguyên nhưng `multiplier` có phần lẻ (ví dụ: `0.1`): Tra cứu bảng `0x0080`: nếu Tag đích là `REAL` $\to$ ghi float `as_real` ($25.3$); nếu Tag đích là `INT32` $\to$ làm tròn số nguyên gần nhất `(int32_t)roundf(raw * multiplier)` ($25$).
  - **MQTT Telemetry (`0x0C00`)**: Tra cứu bảng `0x0080`: Tag `REAL` xuất định dạng `snprintf(buf, len, "%.4g", tag.as_real)`; Tag `INT32` xuất `%ld`; Tag `BOOL` xuất `0/1`.
- **Đồng Bộ Hoàn Toàn Các Điểm Lệch Kỹ Thuật Giữa ICD & Header C**:
  - **`SPLC_WifiConfig_t` (128 bytes)**: Loại bỏ triệt để trường `reserved_flags` khỏi mọi tài liệu ([`docs/03-firmware/SPLC_SPEC_WIFI_004_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_WIFI_004_ICD.md) và [`docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md)), đảm bảo kích thước struct đúng 128 bytes (64 registers `0x1300..0x133F`) và vượt qua `_Static_assert` trên GCC C11.
  - **`pwm_freq_hz`**: Thống nhất thứ tự byte **High Word trước (Big-Endian)**, Reg 4 = High Word, Reg 5 = Low Word, khớp 100% giữa ICD và Conformance Spec.
  - **`MB_WRITE`**: Đồng bộ struct trong ICD với header C: khai báo đầy đủ các tag index trạng thái `trig_tag_index` (+11), `done_tag_index` (+12), `busy_tag_index` (+13), `error_tag_index` (+14), `err_code_tag_index` (+15) kèm giá trị sentinel `0xFFFF` khi không gán.

## [2.8.1] - 2026-10-19 (PULSE_OUT STANDARDIZATION, MULTI-SUBSYSTEM DEPLOYMENT SEQUENCE & FIRMWARE CONFORMANCE)

### Added & Standardized
- **Chuẩn Hóa Khối `PULSE_OUT` (Pulse Output / Bộ Phát Xung Phần Cứng)**:
  - Chuẩn hóa tên gọi khối logic từ `DIRECT_WRITE` sang `PULSE_OUT`, huy hiệu Canvas đổi sang **`PULSE`** (thay cho `DIR_WR` bị tràn mép).
  - Loại bỏ hoàn toàn thuật ngữ "cọc", thay bằng "chân ngõ ra số phần cứng" / "ngõ ra số vật lý DO0..DO7".
  - Bổ sung typedef aliases trong [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h):
    `SPLC_ADDR_PULSE_OUT`, `SPLC_LEN_PULSE_OUT`, `SPLC_PulsePin_t`, `SPLC_PulseMode_t`, `SPLC_PulseTrigger_t`, `SPLC_PulseOutBlock_t` kèm `_Static_assert` 32 bytes compile-time.
  - Cập nhật tài liệu ICD [`docs/03-firmware/SPLC_SPEC_DIRECT_WRITE_003_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_DIRECT_WRITE_003_ICD.md) sang mã `SPLC-SPEC-PULSE-003`.
- **Đặc Tả Quy Trình Nạp Cấu Hình Đa Phân Hệ (Multi-Subsystem Staged Deployment Sequence)**:
  - Bổ sung quy trình nạp 6 bước chuẩn vào [`docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md) và [`docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md):
    Khảo sát Capabilities (`0x0A08`) $\to$ Ghi Holding Registers ngoại vi (`0x0B00`, `0x0B40`, `0x0E00`, `0x0C00`, `0x0D80`, `0x1000`, `0x1100`, `0x1200`, `0x1300`) $\to$ Nạp Rule Staging (`0x9010`) $\to$ Ghi CRC-16 (`0x9003`) $\to$ Atomic Commit (`0xA000 = 0xA5A5`) $\to$ MCU tráo bảng nguyên tử và xuất log `app_configured=1 generation=N`.
  - Mở rộng bảng tiêu chí nghiệm thu Firmware lên 21 tiêu chí chuẩn (bổ sung CHKL-20 `PULSE_OUT` và CHKL-21 `ST67 Wi-Fi`).
- **Bảo Vệ Tính Toàn Vẹn Hợp Đồng Triển Khai (Deploy Contract Enforcement)**:
  - Loại bỏ Default Interface Methods gây nuốt tham số trong `IRuleTableWriter`, chuyển toàn bộ overloads tiện ích thành static extension methods.
  - Ép buộc `RuleTableGateway` override và chuyển tiếp đầy đủ 10 tham số xuống `RuleTableWriter`.

## [2.8.0] - 2026-10-19 (ST67 WI-FI SUBSYSTEM, WIRELESS ICD & UNIFIED STUDIO CONFIGURATION)

### Added
- **Phân Hệ Truyền Thông Không Dây Wi-Fi ST67 (`0x1300..0x13FF`)**:
  - Định nghĩa vùng nhớ 256 Holding Registers (512 Bytes) phân làm 3 vùng:
    - `0x1300..0x133F`: Cấu hình mạng (SSID, Password, DHCP/Static IP) và Live Telemetry (Status, RSSI, Current IP, MAC).
    - `0x1340..0x134F`: Bắt tay lệnh (`START_SCAN`, `CONNECT`, `DISCONNECT`, `FORGET`) và trạng thái tiến độ quét sóng.
    - `0x1350..0x13FF`: Bảng kết quả tối đa 8 Access Points quét được (22 registers/AP = 44 bytes/AP).
  - Khai báo bit năng lực phần cứng `SPLC_CAP_WIFI = 0x0200` tại thanh ghi `0x0A08`.
  - Bổ sung các cấu trúc C chuẩn pack(1) trong [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h):
    `SPLC_WifiConfig_t` (128 bytes), `SPLC_WifiScanControl_t` (32 bytes), `SPLC_WifiApInfo_t` (44 bytes), `SPLC_WifiScanTable_t` (352 bytes) kèm `_Static_assert` byte-exact compile-time.
  - Ban hành tài liệu đặc tả ICD hoàn chỉnh: [`docs/03-firmware/SPLC_SPEC_WIFI_004_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_WIFI_004_ICD.md).
- **Giao Diện Cấu Hình Wi-Fi Tinh Gọn (Unified Industrial Flow)**:
  - Hộp thoại cấu hình 1 trang duy nhất không chia tab, tích hợp luồng: Quét sóng trực tiếp $\to$ Click chọn mạng tự điền SSID $\to$ Nhập mật khẩu $\to$ Lưu & Kết nối.
  - Thẻ Live Telemetry giám sát trạng thái sóng, IP thực tế và MAC theo thời gian thực (Polling 1500ms).

## [2.7.0] - 2026-10-19 (ACTUATION SUITE: MODBUS WRITE & DIRECT WRITE, FAIL-SAFE DEPLOY, INDUSTRIAL SLATE PALETTE & SPEC UNIFICATION)

### Added
- **Phân Hệ Điều Khiển Chấp Hành Modbus Master RTU (`MB_WRITE`, `0x1100..0x11FF`)**:
  - Định nghĩa vùng nhớ cấu hình 4 kênh Modbus Master Write tại `0x1100..0x11FF` (256 Holding Registers = 4 kênh $\times$ 64 thanh ghi = 128 bytes/kênh).
  - Bổ sung cấu trúc chuẩn C firmware `SPLC_ModbusMasterWriteBlock_t` (128 bytes/kênh) trong [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h).
  - Hỗ trợ 2 chế độ ghi linh hoạt: `Direct Addressing` (ghi cố định giá trị từ các chân logic) và `Channel-Indexed Addressing` (ghi theo kênh động, tính toán địa chỉ `base_addr + channel_idx * offset`).
  - Hỗ trợ 4 hàm ghi Modbus tiêu chuẩn: FC05 (Write Single Coil), FC06 (Write Single Register), FC15 (Write Multiple Coils), FC16 (Write Multiple Registers).
  - 3 chế độ kích hoạt: `Rising Edge (Trig)`, `On Change`, `Cyclic Interval` kèm các chân trạng thái `Done`, `Busy`, `Error`, `ErrCode`.
  - Ban hành tài liệu đặc tả ICD: [`docs/03-firmware/SPLC_SPEC_MODBUS_MASTER_002_WRITE_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_MODBUS_MASTER_002_WRITE_ICD.md).
- **Phân Hệ Điều Khiển Phần Cứng Cục Bộ (`DIRECT_WRITE`, `0x1200..0x12FF`)**:
  - Hỗ trợ điều khiển trực tiếp 8 cọc đầu ra vật lý `DO0..DO7` theo 4 chế độ: `Digital Output` (0/1), `PWM Duty Cycle` (0..100%), `Pulse Train Output (PTO)` cho động cơ bước/servo, và `Addressable Bus` cho dải LED địa chỉ UCS16703 / WS2812.
  - Ban hành tài liệu đặc tả ICD: [`docs/03-firmware/SPLC_SPEC_DIRECT_WRITE_003_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_DIRECT_WRITE_003_ICD.md).
- **Phân Hệ Thu Thập Cảm Biến Modbus Master RTU (`MB_READ`, `0x1000..0x10FF`)**:
  - Định nghĩa vùng nhớ cấu hình 4 kênh Modbus Master Read tại `0x1000..0x10FF` (256 Holding Registers = 4 kênh $\times$ 64 thanh ghi = 128 bytes/kênh).
  - Bổ sung cấu trúc chuẩn C firmware `SPLC_ModbusMasterPinBinding_t` (24 bytes/pin, tối đa 4 pins/kênh) và `SPLC_ModbusMasterReadBlock_t` (128 bytes/kênh) trong [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h).
  - Hỗ trợ đầy đủ 4 hàm đọc tiêu chuẩn Modbus: FC03 (Holding Registers), FC04 (Input Registers), FC01 (Coils), FC02 (Discrete Inputs) và 4 quy ước Endianness.
  - Ban hành tài liệu đặc tả ICD: [`docs/03-firmware/SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md).
- **Cơ Chế Khóa An Toàn Khi Nạp Cấu Hình (Fail-Safe Capabilities Deploy Gate)**:
  - Ngăn chặn hoàn toàn lỗi nuốt exception khi đọc thanh ghi `0x0A08` (`HardwareCapabilities`).
  - Tự động kiểm tra và khóa an toàn, báo lỗi tường minh khi nạp sơ đồ logic có cấu hình MQTT/Modbus vào vi điều khiển không hỗ trợ phần cứng tương ứng.
- **Thư Viện Dự Án Mẫu Công Nghiệp Chuẩn Quốc Tế (`examples/`)**:
  - Cung cấp 3 dự án mẫu công nghiệp hoàn chỉnh: `SPX_Sort_To_Light_Logistics_Center.synx`, `IIoT_Cold_Chain_Smart_Gateway.synx`, `Modbus_RTU_Master_VFD_And_Sensor_Loop.synx`.
- **Hệ Thống Kiểm Thử Tự Động Toàn Diện (1.264 / 1.264 Unit Tests + Full UART COM7/COM9 Pass 100%)**:
  - 100% test coverage trên toàn bộ 5 project test (Protocol, Domain, Infrastructure, Application, Studio) và bộ Hardware Automation Test (7/7 steps full, 5/5 diag scenarios, 10/10 mqtt cases).

### Changed
- **Quy Hoạch Tài Liệu Chuẩn Master V2.0 & Dọn Dẹp Bản Nháp**:
  - Hợp nhất toàn bộ bản đồ bộ nhớ, 15 cấu trúc nhị phân và danh mục kiểm tra nghiệm thu vào tài liệu chuẩn duy nhất: [`docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md).
  - Đồng bộ file header C firmware duy nhất: [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h).
  - Di chuyển các bản đặc tả cũ v1.9 vào `docs/02-platform/` và xóa bỏ các tài liệu phân mảnh trùng lặp.
- **Chuẩn Hóa Bảng Màu Công Nghiệp Toàn Diện (Industrial Slate Gray - ISA-101 / IEC 60073)**:
  - Loại bỏ hoàn toàn mã màu neon web, chuẩn hóa toàn bộ các màn hình Studio, FBD Canvas, NodeTemplates, và các hộp thoại cấu hình sang bảng màu công nghiệp ANSI/ISA-101.01-2015.
- **Chuẩn Hóa Thuật Ngữ Quốc Tế Theo Đặc Tả Modbus.org**:
  - Đồng bộ thuật ngữ chuẩn Modbus: `Starting Address` và `Quantity of Registers` kèm cơ chế Smart Auto-Fit.
- **Đồng Bộ Kích Thước Khối Canvas FBD (185px)**:
  - Căn chỉnh chiều ngang khối `MB_READ`, `MB_WRITE`, `DIRECT_WRITE` đồng bộ pixel hoàn hảo với khối `MQTT PUB`, `MQTT SUB` (185px).

## [2.6.0] - 2026-10-14 (IEC 61131-3 DATA TYPES STANDARDIZATION & NATIVE TELEMETRY WIRE PROFILE)

### Added
- **Chuẩn hóa Kiểu Dữ Liệu Quốc Tế IEC 61131-3 Cho Toàn Bộ Hệ Thống (Host & MCU Firmware)**:
  - Bổ sung định nghĩa chuẩn `SPLC_TagDataType_t` (`SPLC_DATA_TYPE_BOOL = 1`, `SPLC_DATA_TYPE_INT32 = 2`, `SPLC_DATA_TYPE_REAL = 3`) và cấu trúc hợp nhất 32-bit `SPLC_TagValue_t` vào file header C chính thức [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h).
  - Ánh xạ rõ ràng kiểu dữ liệu theo bản chất phần cứng và logic:
    - **`BOOL` (1-bit)**: Dành riêng cho `DI` (Discrete Input), `DO` (Discrete Output), `VFLAG` (Virtual Flag), `ModbusCoil`.
    - **`DINT` / `INT32` (32-bit Signed Integer)**: Dành cho `AI` (ADC raw 0..4095), `COUNTER`, `VREG` (số nguyên), `VREG_RETAIN` (số nguyên), `ModbusHolding`.
    - **`REAL` / `Float32` (32-bit Floating Point IEEE-754)**: Dành cho `AI` (kênh đo lường vật lý: °C, bar, RPM, kW), `VREG` (kết quả tính toán thực), `VREG_RETAIN` (ngưỡng setpoint thực), `ModbusHolding`.
  - Hỗ trợ người dùng chuyển đổi linh hoạt kiểu dữ liệu `DINT` <-> `REAL` cho tất cả các thanh ghi 32-bit (`AI`, `VREG`, `VREG_RETAIN`, `ModbusHolding`) trực tiếp tại bảng Tag Catalog trong SimplePLC Studio.
- **Chuẩn hóa Giao Thức MQTT Subscribe ICD (SPLC-SPEC-MQTT-002)**:
  - Định nghĩa vùng nhớ cấu hình thuê bao lệnh điều khiển inbound MQTT SUB tại `0x0D80..0x0DFF` (128 thanh ghi = 2 khối $\times$ 64 thanh ghi).
  - Bổ sung cấu trúc chuẩn C firmware `SPLC_MqttSubPinBinding_t` (12 bytes/pin, tối đa 8 pins/block) và `SPLC_MqttSubscriptionBlock_t` (128 bytes/block) trong `simpleplc_protocol_v2_0.h`.
  - Hỗ trợ cơ chế hàng đợi lệnh (`Fifo` vs `LatestWins`) và chính sách an toàn Fail-Safe Timeout (`KeepLastValue`, `SetToDefault`, `ZeroOutput`) khi mất kết nối Broker.
  - Ban hành tài liệu ICD: `docs/03-firmware/SPLC_SPEC_MQTT_002_SUBSCRIBE_ICD.md`.
- **Giải Pháp Công Nghiệp Đóng Gói SPX Logistics Sort-to-Light**:
  - Ban hành Hồ sơ đề xuất giải pháp kỹ thuật chuẩn quốc tế: `docs/proposals/SPX_Sort_to_Light_Solution_Proposal_V2.docx`.
  - Dự án mẫu `SPX_SortToLight_Standard.synx` tích hợp 2 luồng logic trực giao: Nhận lệnh WMS qua MQTT SUB (Timer TON 5s auto-off) và Cảm biến xác nhận (DI0) gửi viễn trắc MQTT PUB.


### Changed
- **Loại Bỏ Hoàn Toàn Anti-Pattern "Decimals" & Hệ Số Nhân Ảo $10^{dec}$**:
  - Loại bỏ hoàn toàn trường số chữ số lẻ khỏi Tag Catalog và bảng cấu hình MQTT Publish.
  - Bảng cấu hình xuất bản MQTT Telemetry (`0x0C00..0x0D7F`): Chuẩn hóa thanh ghi `Offset +15` thành `reserved_header` (luôn ghi/đọc `0x0000`).
  - Dữ liệu `REAL` được trao đổi trực tiếp trên đường truyền Modbus RTU và bộ nhớ Tag Store (`0x0900..0x09FF`) dưới dạng nhị phân 32-bit IEEE-754 (High Word trước, Low Word sau), đảm bảo độ chính xác tuyệt đối, loại bỏ lỗi làm tròn và đơn giản hóa mã nguồn MCU.
- **Quy Chuẩn Xuất Bản Viễn Trắc Tự Nhiên (Native Telemetry Formatting)**:
  - MCU Firmware phân giải token JSON `{val1}`..`{val8}` / `{val}` / `{vals}` trực tiếp theo kiểu dữ liệu tự nhiên của Tag: `REAL` xuất ra số thực (`%.4g`), `DINT` xuất ra số nguyên (`%ld`), `BOOL` xuất ra boolean (`1`/`0` hoặc `true`/`false`).
- **Nâng Cấp Giao Diện Bảng Tag Catalog Đạt Tiêu Chuẩn Công Nghiệp ISA-101**:
  - Thay thế toàn bộ mã màu neon web bằng bảng màu công nghiệp **Industrial Slate Gray** (`#FFFFFF`, `#D1D5DB`, `#1E293B`, `#E2E8F0`), tương đồng giao diện Siemens TIA Portal V19 / Rockwell Studio 5000.
  - Sửa lỗi crash ứng dụng khi chuyển tab Tag Catalog do sai kiểu enum `KeyboardNavigation.DirectionalNavigation`.
- **Hoàn Thiện Bộ Tài Liệu Kỹ Thuật Firmware & Kiến Trúc**:
  - Ban hành tài liệu đặc tả kiến trúc: [`docs/01-architecture/SPLC_SPEC_IEC61131_DATA_TYPES_AND_MQTT_STANDARDIZATION.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/01-architecture/SPLC_SPEC_IEC61131_DATA_TYPES_AND_MQTT_STANDARDIZATION.md).
  - Bổ sung **Mục 13 & Tiêu chí nghiệm thu CHKL-16** trong [`docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/MCU_CONFORMANCE_SPECIFICATION_V2_0.md).
  - Cập nhật [`docs/03-firmware/splc_mqtt_wire.h`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/splc_mqtt_wire.h) và [`docs/03-firmware/SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md).

## [2.5.0] - 2026-10-13 (PLATFORM V2.0 STANDARDIZATION & MULTI-CLASS MCU GATEWAY CONNECTIVITY)

### Added
- **Hỗ trợ Đa chủng loại Thiết bị V2.0 (Multi-Class MCU Capability Profiles)**:
  - Bổ sung cấu hình nhận dạng và tương thích đầy đủ trong `SupportedDeviceProfile` cho các dòng thiết bị chuẩn V2.0:
    - **Remote I/O (`DeviceClass = 0x0001`)**: `RemoteIo8Di8Do4AiV2_0`, `RemoteIo16Di16DoV2_0`.
    - **Datalogger (`DeviceClass = 0x0002`)**: `Datalogger8AiV2_0`.
    - **IoT Gateway (`DeviceClass = 0x0003`)**: `GatewayRs485EthV2_0` (hỗ trợ đầy đủ kết nối MCU Gateway qua Modbus RTU).
    - **Controller (`DeviceClass = 0x0004`)**: `ControllerV2_0`.
  - Bổ sung các bài kiểm thử kết nối thiết bị tự mô tả độc lập trong `SelfDescribingDeviceConnectionTests` cho tất cả các phân lớp thiết bị (Gateway, Datalogger, Controller).
  - Cung cấp 2 dự án ví dụ mẫu (`examples/`) chuyên sâu cho giao thức IIoT MQTT: `MqttTelemetryPublisherExample.splc` (MQTT Publish định kỳ & theo ngưỡng) và `MqttInboundControlExample.splc` (MQTT Subscribe điều khiển động).

### Changed
- **Chuẩn hóa Toàn bộ Hệ sinh thái thuần V2.0**:
  - Loại bỏ hoàn toàn định dạng và file header cũ `simpleplc_protocol_reference_v1_9.h` để làm sạch mã nguồn.
  - Cập nhật chuẩn giao tiếp: `WireProfile = 2`, `ProtocolVersion = 2`, `RuleFormatVersion = 7`, `FirmwareVersion = 2.0.0`.
  - Cập nhật đồng bộ `ProductDefinition`, `DeviceResourceInfoDto`, `HardwareDevicePreset`, `MainViewModel`, `NewProjectViewModel` và `McuReferenceSimulator`.
  - Cập nhật đặc tả kỹ thuật `MCU_CONFORMANCE_SPECIFICATION_V2_0.md` xác nhận sự tương thích với toàn bộ các dải lớp thiết bị `0x0001..0x0004`.
  - Chuẩn hóa ngôn ngữ thông báo không tiền tố biểu tượng, nhất quán hai ngôn ngữ Tiếng Anh / Tiếng Việt.

## [2.4.0] - 2026-10-13 (MQTT IIOT INBOUND SUBSCRIBE & INDUSTRIAL CANVAS STANDARDIZATION)

### Added
- **Phân hệ MQTT Subscribe & Dynamic Data Extraction**:
  - Bổ sung bộ phân tích cú pháp an toàn thời gian thực `MqttSubscriptionParser` áp dụng nguyên lý **Atomic All-or-Nothing Transaction**: Nếu bất kỳ một trường dữ liệu nào bị thiếu, sai kiểu hoặc vượt ngưỡng an toàn, toàn bộ gói tin bị từ chối 100%, bảo vệ an toàn tuyệt đối cho đầu ra PLC khỏi giá trị rác.
  - Hỗ trợ 4 cấp độ định dạng: Flat JSON tự do, Industrial Standard Envelopes (`values`, `data`, `payload`), Nested dot notation (`sensor.temp`) và Single Raw String.
  - Hỗ trợ cơ chế sinh chân ngõ ra động (Dynamic Output Pins) gắn kết tức thì trên FBD Canvas (`MqttSubscribeNodeViewModel`, `MqttPinBindingViewModel`, `MqttSubConfigDialogView`).
  - Hộp thoại cấu hình `MqttSubConfigDialogView`: Khung kiểm thử Sandbox mở rộng, hỗ trợ test payload trực tiếp, loại bỏ trường Topic lặp và nút Reset thừa thãi.
  - Bổ sung 9 bài kiểm thử đơn vị độc lập tầng Protocol (`MqttSubscriptionParserTests`) và 9 bài kiểm thử ViewModel (`MqttSubscribeNodeViewModelTests`), đạt 100% Pass.

### Changed
- **Chuẩn hóa Toàn diện Công thái học Giao diện FBD Canvas & Inspector cho cả MQTT PUB và SUB**:
  - **Khóa chiều rộng cố định chuẩn công nghiệp `185px`**: Đồng bộ hoàn toàn với các khối chuẩn `[TON]`, `[CTU]`, `[Math]`, loại bỏ triệt để hiện tượng vỡ khổ ngang hoặc lệch khối.
  - **Badge Định Danh Phân Loại**: Bổ sung badge góc trên bên phải `[PUB]` và `[SUB]` với tone màu chuẩn `NodeMqttBrush` (`#006487`).
  - **Thân giữa khối (Center Body)**: Loại bỏ hoàn toàn chuỗi Topic dài bị cắt cụt `...`; thay bằng thông số kỹ thuật ngắn gọn (`PublishModeSummaryText`, `PinsCountSummary`) và **Status Pill** thời gian thực (`● READY`, `● 3 msgs`). Chuỗi Topic được xem trọn vẹn tại Inspector và Tooltip.
  - **Thanh thuộc tính Inspector (Node Properties)**: Đồng bộ Header Banner chuẩn Industrial Slate Gray (`#F1F5F9`), tích hợp cụm nút chọn **Quality of Service (QoS): [QoS 0] [QoS 1] [QoS 2]** cho cả hai chiều, và chuẩn hóa nút mở popup sang `TiaTactileBtnStyle`.
  - **Hộp thoại Cấu hình Publish (`MqttConfigDialogView`)**: Loại bỏ 3 checkbox vụn vặt và nút Reset template gây rủi ro mất dữ liệu, mặc định đóng gói chuẩn IIoT quốc tế (`device`, `ts`, `values`).
  - Toàn bộ 47/47 bài test tự động chuyên sâu liên quan đến MQTT đều vượt qua (100% PASS).

## [2.3.2] - 2026-10-12 (RTC CLOCK & GLOBAL TIMEZONE SYNCHRONIZATION)

### Added / Changed
- **Chính sách An toàn Múi giờ khi Kết nối (On-Connect Read-Only Policy)**:
  - Khi Studio kết nối với bộ điều khiển qua cổng COM/Modbus, hệ thống **chỉ thực hiện FC03 đọc** `0x0810..0x0813` để lấy thời gian và trạng thái phần cứng (`HasHardwareRtc`, `IsBatteryLow`) phục vụ giám sát thanh Status Bar.
  - **Tuyệt đối không tự động ghi đè giờ PC xuống MCU khi vừa kết nối**, bảo vệ nguyên vẹn múi giờ quốc tế (ví dụ: UTC-5, UTC+1, UTC+9) đã cấu hình trước đó của dây chuyền trước rủi ro bị máy tính bảo trì ở Việt Nam (UTC+7) ghi đè.
- **Dịch vụ Đồng bộ Múi giờ Vận hành Tùy chọn (`IRtcClockClient.SyncToCustomTimezoneAsync`)**:
  - Hỗ trợ tính toán chính xác epoch UTC và `tz_offset_min` theo bất kỳ múi giờ nào trong số 141 múi giờ toàn cầu chuẩn Windows/IANA.
  - Tự động áp dụng quy tắc Read-Before-Write để bảo toàn cờ `HW_PRESENT` và `BATTERY_LOW` của MCU.
- **Chuẩn hóa Giao diện Hộp thoại RTC (`RtcSyncDialogView`)**:
  - Loại bỏ hoàn toàn khối nhập tay thủ công (Manual Date/Time Override) nhằm triệt tiêu rủi ro sai lệch múi giờ và loại bỏ thanh cuộn dọc (Zero-Scroll Dialog, chiều cao co giãn tự động ~320px).
  - Tái cấu trúc bảng chọn múi giờ: Mục đầu tiên là giờ máy tính hiện tại kèm tên địa lý đầy đủ, tiếp theo là 141 múi giờ quốc tế sắp xếp tuần tự theo trục kinh độ từ Tây sang Đông (`UTC-12:00` đến `UTC+14:00`).
  - Tích hợp tính năng gõ phím tìm kiếm tức thì (`IsTextSearchEnabled="True"`) và căn giữa hoàn hảo theo chiều dọc.
  - Đồng bộ 100% token kiểu dáng, màu sắc công nghiệp Siemens Petrol Blue (`#006487`), font kỹ thuật `Consolas/Segoe UI`, và style nút `BtnSecondary`, `BtnPrimary`.

## [2.3.1] - 2026-10-10 (TIMER TELEMETRY RULE_REF LINKING)

### Added / Changed
- **Function Block Timer `rule_ref` Binding (`0x0B00 + 8*i`, offset +6)**:
  - Nâng cấp thanh ghi offset `+6` (trước đây là reserved, ghi 0) thành `rule_ref` (R/W, 1-based index `1..100`, ghi `0` nếu unlinked/không dùng). Offset `+7` tiếp tục là reserved (ghi 0).
  - Cập nhật struct `SPLC_FbTimerRecord_t` và `SPLC_PlcTimer_t` trong C header và tài liệu Wire Contract.
  - Cập nhật DTO `FbTimerRecordDto.RuleRef` và codec `FunctionBlockCodec` (Encode/Decode).
  - Cập nhật `RuleCompiler`: tính toán và gán `rule_ref = (vị trí rule đếm giờ trong bảng rule gửi xuống, tính từ 0) + 1` sau khi chốt thứ tự topo cuối cùng của bảng Rule.
  - Phục vụ firmware theo dõi bộ đếm thời gian thực của Rule Engine và phản hồi viễn trắc `ET`, `RUNNING`, `Q`, `IN` về `0x0B00`.

## [2.3.0] - 2026-10-10 (MQTT IIOT GATEWAY & TELEMETRY SUBSYSTEM PROFILE)

### Added
- **MQTT IIoT Gateway & Telemetry Binary Structs Specification (`SPLC-DOC-SPEC-V20-MQTT-STRUCTS`)**:
  - Ban hành tài liệu đặc tả nền tảng chuẩn: [`docs/02-platform/SimplePLC_App_MCU_Structs_MQTT_IIoT_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_MQTT_IIoT_Profile.md).
  - Phân vùng cấu hình Máy chủ Broker toàn cục (`0x0E00..0x0E5F`, 96 holding registers = 192 bytes): Host/IP (64B), Port, TLS/SSL, Client ID, Username, Password, KeepAlive và 12 registers phản hồi trạng thái Live từ MCU.
  - Phân vùng 4 khối xuất bản Telemetry FBD (`0x0C00..0x0D7F`, 384 holding registers = 768 bytes): Topic (32B), Timing ms, COV Deadband float32, mảng 8 TagIndex và Bản mẫu Custom JSON Payload (128B).
  - Cập nhật Master Memory Map V2.0 trong [`docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/02-platform/SimplePLC_App_MCU_Structs_v2.0_Self_Describing_Profile.md).
  - Hoàn thiện bộ Codec Host C# (`MqttBrokerConfigCodec.cs`, `MqttTelemetryCodec.cs`) và Authoritative C Header [`docs/03-firmware/splc_mqtt_wire.h`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/splc_mqtt_wire.h).
  - Xác thực nghiệm thu tự động 10/10 test cases qua phần cứng ảo UART `COM7` <-> `COM9` và 100% unit tests.

## [2.2.6] - 2026-10-08 (COUNTER STORAGE BINDING, DYNAMIC TAG MAP & SAVE/LOAD FIX)

### Fixed
- **Counter Storage Register (CV) Binding & Telemetry**:
  - Broadened `RetainTagIndex` binding in `RuleCompiler` to accept any valid storage register (`VREG`, `VREG_RETAIN`, `VFLAG`, `COUNTER`) instead of strictly requiring `VREG_RETAIN`.
  - Firmware now correctly resolves the storage tag index and populates `CurrentValue` in FB Counter telemetry (`0x0B40..0x0B7F`), allowing Canvas Counter nodes to reflect real-time count progression.
  - Automatic fallback to dedicated `COUNTER{i}` tag index when CV is unassigned.
- **Project File Save / Load Graph Preservation**:
  - Fixed issue where saved projects opened as blank canvas by ensuring `RuleTable` loads first and nodes are automatically restored from the project graph or compiled rules.
- **Device Info Dialog Card Ordering**:
  - Corrected order to [1] Device Identification -> [2] I/O & Memory Resource Map -> [3] Physical Communication Parameters.

### Changed
- **Dynamic Tag Index Packing (`TagLayoutMap`)**:
  - Consecutive tag layout dynamically packed from MCU `DeviceResourceInfo` (`0x0020`), removing all hardcoded static offsets.
- **Simulator & Hardware Test Automation**:
  - All 748 unit tests passing 100%.
  - Verified 7/7 physical hardware test steps and 5/5 diagnostic scenarios over UART COM7 <-> COM9.

## [2.1.0] - 2026-10-08 (DYNAMIC TAG LAYOUT ARCHITECTURE)

### Changed
- **Dynamic Tag Index Packing (`TagLayoutMap`)**:
  - Removed static hardcoded Base Indices (`DiBaseIndex=0`, `DoBaseIndex=8`, `AiBaseIndex=16`...).
  - Introduced `TagLayoutMap` struct in `SimplePLC.Protocol.Models` and `ModbusRegisterMap.ComputeLayout(...)`.
  - Tag base offsets are now packed consecutively according to the exact number of hardware pins declared by MCU in `DeviceResourceInfo` (`0x0020`):
    - `DiBase = 0`
    - `DoBase = DiCount` (e.g. 4 DI board has `DO0` at index 4 instead of index 8, eliminating empty dummy slots).
    - `AiBase = DiCount + DoCount`
    - `VflagBase = DiCount + DoCount + AiCount`, etc.
  - Studio `TagCatalogViewModel` dynamically rebuilds Tag Catalog and channel assignments upon receiving device profile via `RebuildFromLayout(TagLayoutMap)`.
  - Updated all simulators, emulators, and test suites across all 5 test projects (747/747 passed).

## [2.0.0] - 2026-10-07 (PLATFORM V2.0 RELEASE)

### Added
- **Diagnostic & Commissioning Subsystem (Wire Profile V2)**:
  - Specified `wire_profile = 2` as a strict superset of Wire Profile V1.
  - Added dedicated `Diagnostic Control Block` at `0x0A20..0x0A24` (5 registers) separated from one-shot system commands:
    - `0x0A20`: `DIAG_COMMAND` (WO command mailbox: `ENTER_DIAG=1`, `HEARTBEAT=2`, `EXIT_DIAG=3`, `COMMIT_RETAIN=4`, `DISCARD_RETAIN=5`).
    - `0x0A21`: `DIAG_STATE` (RO observable state: `ENGINE_RUNNING=1`, `DIAG_CONTROL=2`, `TRANSITIONING=3`, `FAULT=4`).
    - `0x0A22`: `DIAG_FLAGS` (RO bitmask: `RETAIN_DIRTY=bit0`, `LEASE_ACTIVE=bit1`).
    - `0x0A23`: `DIAG_LEASE_REMAINING_MS` (RO countdown in ms, default 3000ms watchdog lease).
    - `0x0A24`: `DIAG_ERROR_CODE` (RO diagnostic error code: `NONE=0`, `DENIED_FAULT=1`, `LEASE_EXPIRED=2`, `FLASH_CRC_MISMATCH=3`, `INVALID_COMMAND=4`, `RETAIN_DIRTY=5`).
  - Defined mutual-exclusive Tag Store ownership: `ENGINE_RUNNING` (Rule Engine owns tags; Modbus writes to `0x0900` locked by safety interlock) vs `DIAG_CONTROL` (Studio owns tags; FC16 writes enabled).
- **Dedicated Function Blocks Subsystem (`0x0B00..0x0B7F`)**:
  - `0x0B00..0x0B3F`: 8 Dedicated Timers (TON, TOF, TP, CYCLE), 8 registers each (16 bytes).
  - `0x0B40..0x0B7F`: 8 Dedicated Counters (CTU, CTD, CTUD), 8 registers each (16 bytes).
- **Real-Time Clock Subsystem (RTC Clock `0x0810..0x0813`)**:
  - `epoch_utc_s` (u32), `tz_offset_min` (i16), `rtc_flags` (u16: `SYNCED 0x0001`, `HW_PRESENT 0x0002`, `BATTERY_LOW 0x0004`).
  - Protocol Read-Before-Write: Studio reads `0x0810..0x0813` prior to synchronization, preserving hardware RTC flags and battery status.
- **Hardware Integration Test Plan V2.0**:
  - Expanded test plan with 14 full hardware test cases (`HIT-001` through `HIT-014`).

---

## [1.9.0] - 2026-09-16 (FROZEN RELEASE)

### Added
- **Self-Describing Device Profile (Contract V1.9)**:
  - Added `DeviceResourceInfo` holding register region at `0x0020..0x0029` (10 registers / 20 bytes, FC03).
  - Added `DeviceResourceInfoDto` wire DTO in `SimplePLC.Protocol`.
  - Added `RegisterCodec.EncodeDeviceResourceInfo` and `RegisterCodec.DecodeDeviceResourceInfo`.
  - Added `DeviceProfileMapper` in `SimplePLC.Application` as a pure data adapter.
  - Added dynamic `ProductDefinition` construction in `SimplePLC.Domain.Builders.DeviceProfileBuilder`.
  - Added runtime capability derivation: `HasRuleEngine` derived from `MaxRules > 0`, `HasRetentiveMemory` derived from `RetentiveRegisters > 0`.
- **Formal Contract Freeze Tests (Phase E)**:
  - Added `WireContractV1_9FreezeTests.cs`: Literal value assertions freezing all register addresses, block lengths, base indices, and binary offsets.
  - Added `ProtocolNumericContractTests.cs`: Literal value assertions freezing all protocol enum integers (`SPLC_DeviceClass`, `SPLC_RemoteIoVariant`, `SPLC_ResetReason`, `SPLC_HealthFlags`, `SPLC_SystemCommand`, `SPLC_CommandStatus`, `SPLC_ConfigStatus`, `SPLC_ErrorCode`, `SPLC_TriggerType`, `SPLC_CompareOp`, `SPLC_ActionType`, `ModbusExceptionCode`).
  - Added `DomainNumericContractAndMappingFreezeTests.cs`: Literal assertions for `TagKind`, `TriggerKind`, `CompareOperator`, `ActionKind` and 1:1 direct cast roundtrip guarantees.
  - Added `PlatformArchitectureRegressionTests.cs`: Behavioral tests verifying mapper adapter purity, builder gatekeeper strictness, and un-hardcoded unknown variant support.
  - Added `GoldenVectorV1_9Tests.cs` and `golden_vectors_v1_9.json`: 9 canonical test vectors (GV-001..GV-009) with mathematically verified Modbus CRC-16 frames and payload checksums.
- **Explicit Enum Definition**:
  - Formalized `SPLC_ConfigStatus` (`0=IDLE, 1=RECEIVING, 2=VERIFYING, 3=READY, 4=ERROR`) in `DeviceEnums.cs` and `simpleplc_protocol_v1_7.h`.
- **Documentation Freeze**:
  - Centralized platform standards in `docs/02-platform/SimplePLC_Wire_Contract_V1_9.md` and `docs/02-platform/SimplePLC_Modbus_Register_Map_V1.md`.

### Changed
- Decoupled product configuration from static C# code: Studio connects to any microcontroller conforming to Wire Profile V1 without code changes or redeployments.
- Standardized scan time field in `DeviceHealth`: confirmed millisecond unit (`scan_time_ms`, nominal 10 ms).
- Clarified CRC scopes: explicitly separated Rule Table Payload CRC16 (staged byte stream) from Modbus RTU Frame CRC16 (transport frame checksum).

---

## [1.7.0] - 2026-09-15

### Added
- Standardized 32-byte `RuleRecord` wire format (16 Modbus registers).
- Atomic staging and commit handshake mechanism via registers `0x9000..0xA001`.
- Commit magic word `0xA5A5` for atomic pointer swap.
- Retentive virtual registers (`VREG_RETAIN0..31` at TagIndex 84..115).
- System maintenance commands (`REBOOT`, `FACTORY_RESET`, `CLEAR_RULES`, `CLEAR_RETAIN` at `0x0A00`).
- Initial C header specification `simpleplc_protocol_v1_7.h`.

---

## [1.0.0] - 2026-09-01

### Added
- Initial SimplePLC Remote I/O V1 specification (8 DI, 8 DO, 4 AI).
- Modbus RTU communication over USB-CDC virtual COM port.
- Basic runtime tag monitoring at `0x0900`.
