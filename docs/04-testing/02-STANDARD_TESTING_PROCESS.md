# Quy Trình Kiểm Thử Tiêu Chuẩn Toàn Hệ Thống (Standard Testing Process)

**Tài liệu:** `SPLC-SPEC-QA-002`  
**Phiên bản:** `1.0`  
**Phạm vi áp dụng:** Toàn bộ hệ sinh thái **SynaptiX IDE** (`.NET 8 WPF`), **SimplePLC Core** (`Domain`, `Protocol`, `Application`, `Infrastructure`), **Native C++ DLL** (`SimplePLC.NativeSecurity.dll`), **Factory Tool** (`SynaptixFactoryTool.exe`), và **McuEmulator**.  
**Tài liệu liên kết:** [`01-HARDWARE_INTEGRATION_TEST_PLAN.md`](01-HARDWARE_INTEGRATION_TEST_PLAN.md), [`AGENTS.md`](../../AGENTS.md), [`synaptix-qa-tdd/SKILL.md`](../../.agents/skills/synaptix-qa-tdd/SKILL.md).

---

## 1. Mục Tiêu & Bài Học Thực Tế (Vì Sao Nhiều Test Vẫn Lọt Lỗi?)

Sở hữu hơn `3,100` unit test giúp bảo vệ tốt logic nội bộ, nhưng **số lượng test lớn không đồng nghĩa với độ tin cậy thực tế** nếu test bị rơi vào các điểm mù cấu trúc. Từ thực tế tích hợp với phần cứng thật (STM32H523), 5 nguyên nhân gốc rễ khiến bug lọt lưới gồm:

1. **Giả lập tự khớp (Circular Self-Mocking):** Bộ giả lập (`McuSecurityModule`, `McuReferenceSimulator`, `FakeModbusClient`) do chính đội App viết lại vô tình lặp lại đúng giả định sai của App (ví dụ: nhét cùng giá trị `0x20` vào cả `McuHwRevision` và `protocol_version`, hoặc giả lập đọc cứng 2B thừa thay vì 0B). Hai bên tự khớp nhau trong test nhưng gãy khi gặp firmware thật.
2. **Test đứt đoạn (Test Myopia):** Chỉ test hàm tiện ích rời rạc (`Codec.Encode`, `SmartInputParser.TryParse`) mà không test xuyên chuỗi từ `ViewModel` / `DeviceConnectionFactory` đến raw wire frame.
3. **Bỏ sót nhánh biên dịch khác cấu hình (`#if !DEBUG` / Release / Obfuscar):** Suite test chỉ chạy trên `Debug`, bỏ qua nhánh `Release` (ví dụ `VendorSecret: null` dùng khóa C++ DLL hoặc lỗi Obfuscar đổi tên symbol binding/P/Invoke).
4. **Mock đường truyền lý tưởng (Ideal Transport Assumption):** Mock trả về nguyên vẹn 1 gói tin trong `0 ms` thay vì mô phỏng chia mảnh USB-CDC (`64B + 64B + ...`), trễ phản hồi (`150–800 ms`), hoặc thiết bị im lặng (Silent Drop / Timeout).
5. **Thiên lệch Happy Path:** Nhiều test case lặp lại cùng một kịch bản hợp lệ, thiếu các bài test biên, dữ liệu nhiễu/độc hại (adversarial input), và từ chối sai định dạng.

---

## 2. Mô Hình "4 Cổng Kiểm Thử" (4-Gate Standard)

Mọi tính năng mới, sửa lỗi, hoặc nâng cấp giao thức trên toàn hệ thống phải đi qua **4 Cổng Kiểm Thử** tương ứng với phạm vi thay đổi:

```mermaid
flowchart LR
    G1["Cổng 1: Unit Triad<br/>(Happy / Boundary / Fault)"] --> G2["Cổng 2: E2E & Golden Wire<br/>(Chống Self-Mocking)"]
    G2 --> G3["Cổng 3: Debug + Release Parity<br/>(Native DLL & Obfuscar)"]
    G3 --> G4["Cổng 4: Physical Loopback<br/>(COM7↔COM9 / TCP / Hardware)"]
```

### Cổng 1 — Unit Triad (IEC 61508-3)
Mỗi đơn vị logic (`Domain`, `Application`, `Protocol`, `ViewModel`) bắt buộc kiểm tra đủ 3 trục:
- **Happy Path:** Thực thi đúng hợp đồng với dữ liệu hợp lệ.
- **Boundary & Overflow:** Giá trị min/max (`INT16`, `INT32`, `REAL`), mảng rỗng, vượt giới hạn khung (`> 216 B` SecureData, `> 64` rules, `> 128` tags, thanh ghi lẻ/chẵn).
- **Fault Injection & Negative Input:** Sai CRC-16/CRC-32, sai Auth Tag, đứt kết nối giữa chừng, mất gói/sai thứ tự counter, nhập liệu sai kiểu trên UI (`"25.5"` vào ô `INT` phải revert về giá trị hợp lệ cũ).

### Cổng 2 — E2E Chain & Golden Wire (Chống Self-Mocking & Test Myopia)
- **Với Giao Thức / Wire (`Modbus`, `RuleTable`, `MQTT`, `DTU`, `Security`):**
  - Bắt buộc có **Golden Wire Transcript** đối chiếu **từng byte thô** (raw hex frame) lấy từ đặc tả ICD hoặc log bắt từ firmware thật / công cụ độc lập (Python), không chỉ chạy vòng qua simulator C#.
  - Khi test handshake hoặc header có nhiều trường độc lập (`McuHwRevision`, `StatusCode`, `ProtocolVersion`), **bắt buộc gán giá trị khác nhau** (ví dụ `McuHwRevision = 0x00 / 0x07 / 0xFF` trong khi `ProtocolVersion = 0x02`) để ngăn lỗi đọc nhầm trường.
- **Với Compiler & Runtime (`FBD Graph` $\rightarrow$ `Rule Bytecode` $\rightarrow$ `Scan`):**
  - Bắt buộc test xuyên suốt từ `LogicGraph` $\rightarrow$ `Compiler` $\rightarrow$ `RuleRecord (32 B)` $\rightarrow$ `McuReferenceSimulator` (xác nhận đầu ra vật lý DO/VFLAG/AI sau khi quét chu kỳ, không chỉ assert số lượng rule sinh ra).
- **Với Studio UI (`WPF Views`, `ViewModels`, `Dialogs`):**
  - Bắt buộc test trực tiếp trên `ViewModel` (`ActionNodeViewModel`, `TimerNodeViewModel`, `LiveWatchViewModel`, `MainViewModel`, `PlcPasswordDialog`...) đủ 3 trạng thái: *Nominal* $\rightarrow$ *Auto-Normalize* $\rightarrow$ *Negative Auto-Revert*, kèm kiểm tra phím `Enter`/`Escape` trên binding `UpdateSourceTrigger=PropertyChanged` và chặn `NaN`/`Infinity`.
  - **Persistence & Reconstruct Parity:** Mọi Node/Gateway (`MqttPublish`, `MqttSubscribe`, `TcpClient`, `ModbusPort`, `.synx` mã hóa `SPLCENC1`) phải có test **Save $\rightarrow$ Reload $\rightarrow$ Recompile** giữ nguyên cả giá trị biên `0` (VD: `HeartbeatIntervalSec = 0`) và mật khẩu; luồng `Reconstruct` phải tiêu thụ hết rule hạ tầng (`TON`/`TOF`/`TP`).
  - **Memory Leak & Dispatcher Shutdown Safety:** Các ViewModel/Dialog dùng `DispatcherTimer` hoặc subscribe sự kiện singleton (`LanguageChanged`, `SessionChanged`, `HealthUpdated`, `RequestClose`) phải triển khai `IDisposable`/hủy đăng ký khi `Closed`, kiểm tra bằng `WeakReference` GC audit (`0` đối tượng sống sót) và an toàn khi `Dispatcher.HasShutdownStarted = true`.

### Cổng 3 — Debug + Release Parity & Obfuscation Gate
Áp dụng bắt buộc cho mọi thay đổi chạm tới `#if !DEBUG` / `#if DEBUG`, P/Invoke (`SimplePLC.NativeSecurity.dll`), Reflection/JSON Serialization, hoặc WPF Binding:
- Chạy bộ test liên quan ở **cả `-c Debug` và `-c Release`**.
- Kiểm tra kịch bản đặc thù của bản Release (ví dụ `VendorSecret = null` khi khởi tạo `DeviceConnectionFactory` và `SecureTunnelSession`).
- Sau khi chạy `installer/build-installer.ps1`, chạy kiểm tra runtime trực tiếp trên các assembly đã qua **Obfuscar** tại `installer/dist/staging/`.

### Cổng 4 — Physical Loopback & Hardware-Style Verification
Trước khi đóng gói Release hoặc chốt giao tiếp với Firmware:
- Chạy kiểm thử nối tiếp thực tế qua cặp cổng `COM7 <-> COM9` (`SimplePLC.HardwareTest` cho cả Security 14 cases và MQTT/Modbus suite) và test TCP loopback.
- Kiểm tra kịch bản chia mảnh gói tin (chunked serial read), timeout `2,500 ms` (handshake) / `450 ms` (data), và kiểm chứng cuối trên board thật (`COM` / `TCP`) theo [`01-HARDWARE_INTEGRATION_TEST_PLAN.md`](01-HARDWARE_INTEGRATION_TEST_PLAN.md).

---

## 3. Ma Trận Áp Dụng Theo Từng Phân Hệ

| Phân Hệ | Trọng Tâm Bắt Buộc | Tiêu Chí Đạt (Pass Criteria) |
| :--- | :--- | :--- |
| **Protocol & Wire Codecs** (`Modbus`, `DTU`, `MQTT`, `Security`) | Golden Wire Hex Assert (từng byte), Endianness, Chunked Read, Max Frame Limit (`256 B` RTU / `260 B` TCP) | `0` sai lệch byte so với ICD; mọi gói vượt ngưỡng bị chặn rõ ràng |
| **FBD Compiler & Rule Engine** (`Timer`, `Counter`, `Math`, `Comparator`, `Scale`) | Graph $\rightarrow$ 32B Bytecode $\rightarrow$ Simulator Scan Execution (không chỉ check compile count) | Đúng trạng thái vật lý qua nhiều chu kỳ quét & edge cases (`PV=0`, tràn số) |
| **Studio UI & ViewModels** (`WPF`, `Nodify`, `Dialogs`) | ViewModel Lifecycle Triad (`Nominal`/`Normalize`/`Revert`, `NaN`/`Infinity`, `Escape`), Save/Load/Reconstruct Round-Trip, `WeakReference` Leak & `IDisposable`, XAML Token Validator | `validate-xaml-tokens.ps1` = `0` lỗi; `0` leak qua GC; UI không hiển thị sai với Model |
| **Connection & Security** (`DeviceConnectionFactory`, `NativeSecurity.dll`) | Debug + Release (`VendorSecret=null`), Obfuscar Staging Probe, `COM7↔COM9` 14 cases, Tamper Gate | `run_security_audit_suite.ps1` = `100% PASS` |
| **Factory Tool** (`SynaptixFactoryTool`, `Provisioning.Core`) | 256B Partition Layout (`0x08032000`), CRC-32 Vector 4, Write-Protect Sector, FAT Roundtrip | `SimplePLC.Provisioning.Tests` = `100% PASS` |

---

## 4. Năm Anti-Pattern Nghiêm Cấm Khi Viết Test

| # | Anti-Pattern | Vì Sao Nguy Hiểm | Cách Làm Chuẩn |
| :---: | :--- | :--- | :--- |
| **1** | **Circular Self-Mocking** | Mock do App viết dùng chung hằng số sai với App, tự PASS 100% | Dùng Golden Raw Bytes độc lập; các trường không liên quan phải gán giá trị khác nhau |
| **2** | **Utility-Only Testing** | Hàm `TryParse` đúng nhưng `Binding` / `LostFocus` / `Factory` vẫn sai | Test xuyên qua `ViewModel` hoặc `DeviceConnectionFactory` |
| **3** | **Ideal 0ms Transport Mock** | Mock trả nguyên gói tức thì, bỏ sót lỗi đọc thiếu chunk trên USB-CDC | Có test chia nhỏ RX buffer (VD: `64B + 64B + ...`) và test timeout/Silent Drop |
| **4** | **Debug-Only Test** | Bỏ sót code nằm trong `#if !DEBUG` hoặc lỗi mất symbol sau Obfuscar | Chạy `dotnet test -c Release` và test DLL trong `staging/` |
| **5** | **Happy-Path Inflation** | Viết 10 test cùng 1 kịch bản hợp lệ để tăng số lượng | Mỗi test mới phải phủ ít nhất 1 biên, 1 trạng thái lỗi, hoặc 1 vector độc lập |

---

## 5. Checklist Nghiệm Thu (Definition of Done)

### Khi sửa lỗi (Bugfix)
- [ ] Đã viết **Reproduction Unit Test** tái hiện đúng lỗi trước khi sửa (Fail $\rightarrow$ Fix $\rightarrow$ Pass).
- [ ] Đã kiểm tra xem lỗi có xuất phát từ **Self-Mocking** hay khác biệt **Debug vs Release** không.
- [ ] Nếu là lỗi giao thức/tài liệu: đã cập nhật đồng bộ tài liệu ICD và thêm **Golden Wire Test**.

### Khi phát triển tính năng mới (New Feature)
- [ ] Đủ 3 trục **Happy / Boundary / Fault** (Cổng 1) và **E2E Chain** không bị Test Myopia (Cổng 2).
- [ ] Tên test theo chuẩn `[UnitOfWork]_[StateUnderTest]_[ExpectedBehavior]`.
- [ ] Đã chạy `validate-backend-arch.ps1`, `validate-tdd-docs.ps1`, `validate-xaml-tokens.ps1` (nếu sửa XAML), và `validate-docs.ps1` (nếu sửa tài liệu).

### Trước khi đóng gói phát hành (Release Gate)
- [ ] Giải phóng tiến trình giữ DLL / cổng COM trước khi chạy: `Stop-Process -Name SynaptixIDE,SimplePLC.HardwareTest -Force -ErrorAction SilentlyContinue`.
- [ ] `dotnet build SimplePLC.sln -c Debug` & `dotnet build SimplePLC.sln -c Release`: `0` Errors, `0` Warnings.
- [ ] `dotnet test SimplePLC.sln -c Debug --no-build` & `dotnet test SimplePLC.sln -c Release --no-build`: `100%` PASS.
- [ ] `scripts/run_security_audit_suite.ps1`: `100%` PASS (gồm Debug, Release, `COM7↔COM9`, Obfuscar staging probe, Tamper Gate).
- [ ] Bộ phần cứng ảo chuyên đề trên `COM7↔COM9`: `--diag` (`5/5` Fail-Safe/Lease/Retain PASS) và `--auto-mqtt` (`10/10` Boundary/Capacity/Atomic PASS).
- [ ] `installer/build-installer.ps1` tạo bộ cài sạch và test smoke trên thiết bị thật / board mục tiêu.
