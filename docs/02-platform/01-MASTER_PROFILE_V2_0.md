# SimplePLC Platform V2.0 — App-to-MCU Binary Structs & Self-Describing Device Profile Master Specification



**Document ID:** `SPLC-DOC-SPEC-V20-MASTER`  

**Standard Release:** SimplePLC Platform V2.0 (Superset of Wire Profile V1.9)  

**Protocol Version:** `2`  

**Rule Format Version:** `7` (32-byte canonical records)  

**Wire Profile:** `2` (Diagnostic Control, IEC 61131-3 FBs, MQTT IIoT, Modbus Master & Direct Write)  

**Target Audience:** Senior Embedded Firmware Engineers (STM32, ESP32, RP2040, GD32), System Integrators & Automation Engineers  



> [!IMPORTANT]

> **TÀI LIỆU CHUẨN CỐT LÕI DUY NHẤT (AUTHORITATIVE MASTER SPECIFICATION)**  

> Đây là bản đặc tả kỹ thuật chuẩn tổng quan duy nhất của nền tảng SimplePLC Platform V2.0. Toàn bộ kiến trúc, bản đồ thanh ghi Modbus, cấu trúc nhị phân C, quy chuẩn an toàn và checklist nghiệm thu đều được quy định tại đây. Khi cần triển khai sâu vào driver từng phân hệ chuyên biệt, kỹ sư tham khảo các tài liệu ICD chi tiết theo danh mục liên kết bên dưới.



### Tài Liệu & Mã Nguồn Giao Thức Chuẩn Đi Kèm:

* **Tệp C/C++ Header Nhúng Duy Nhất (Single Authoritative C Header):**  

  [`src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h) (Chứa 100% struct byte-exact `#pragma pack(push, 1)`, hằng số thanh ghi và macro kiểm tra tĩnh `_Static_assert`).

* **Bộ Kiểm Thử Đối Chiếu Byte-Exact (Golden Test Vectors V2.0):**  

  [`tests/SimplePLC.Protocol.Tests/GoldenVectors/golden_vectors_v2_0.json`](file:///g:/HoaNV/Projects/SimplePLC/tests/SimplePLC.Protocol.Tests/GoldenVectors/golden_vectors_v2_0.json)

* **Tập Tài Liệu Đặc Tả Giao Diện Kỹ Thuật Chuyên Sâu (Subsystem Detailed Wire ICDs):**

  1. *Xuất bản Đo xa MQTT Telemetry (0x2000):* [`docs/03-firmware/02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md)

  2. *Nhận lệnh Điều khiển MQTT Subscribe (0x2A00):* [`docs/03-firmware/03-SPLC_SPEC_MQTT_002_SUBSCRIBE_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/03-SPLC_SPEC_MQTT_002_SUBSCRIBE_ICD.md)

  3. *Nạp Chứng chỉ Bảo Mật TLS Root CA & Enterprise mTLS (0x2E80):* [`docs/03-firmware/04-SPLC_SPEC_MQTT_003_TLS_CERTIFICATE_WIRE_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/04-SPLC_SPEC_MQTT_003_TLS_CERTIFICATE_WIRE_ICD.md)

  4. *Đọc Cảm biến Modbus Master (0x1000):* [`docs/03-firmware/06-SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/06-SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md)

  5. *Xuất Lệnh Chấp hành Modbus Master (0x1100):* [`docs/03-firmware/07-SPLC_SPEC_MODBUS_MASTER_002_WRITE_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/07-SPLC_SPEC_MODBUS_MASTER_002_WRITE_ICD.md)

  6. *Khối Phát Xung & Chấp Hành Phần Cứng PULSE_OUT (0x1200):* [`docs/03-firmware/08-SPLC_SPEC_DIRECT_WRITE_003_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/08-SPLC_SPEC_DIRECT_WRITE_003_ICD.md)

  7. *Phân hệ Wi-Fi Station / AP & Quét Mạng ST67W (0x1300..0x13FF):* [`docs/03-firmware/09-SPLC_SPEC_WIFI_004_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/09-SPLC_SPEC_WIFI_004_ICD.md)

  8. *Giao Thức Modbus TCP & Tích Hợp Industrial Ethernet IP:* [`docs/03-firmware/10-SPLC_SPEC_MODBUS_TCP_005_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/10-SPLC_SPEC_MODBUS_TCP_005_ICD.md)

  9. *Định tuyến Đa Cổng RS-485 Modbus Master & Nhận thức Phần cứng (0x0A0A & 0x1400):* [`docs-portal/vi/tools/rs485-and-scada-slave.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/rs485-and-scada-slave.md) & [`docs/01-architecture/05-SPLC_SPEC_HARDWARE_AWARE_RS485_AUTO_SYNC.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/01-architecture/05-SPLC_SPEC_HARDWARE_AWARE_RS485_AUTO_SYNC.md)

  10. *Đặc Tả Bản Đồ Bộ Nhớ Cố Định Modbus RTU Slave (SPLC-SPEC-SLAVE-001):* [`docs/03-firmware/11-SPLC_SPEC_SLAVE_001_FIXED_MEMORY_MAP_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/11-SPLC_SPEC_SLAVE_001_FIXED_MEMORY_MAP_ICD.md) & [`docs-portal/vi/tools/rs485-and-scada-slave.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/rs485-and-scada-slave.md)

  11. *Định Tuyến & Cổng Chuyển Tiếp Dữ Liệu DTU Gateway (0x1600..0x16BF):* [`docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md)

  12. *An Toàn Giao Vận & Xác Thực Sinh Thái IEC 62443-4-2 (SPLC-SPEC-SECURITY-001):* [`docs/03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md)

* **Quy Chuẩn Kiểm Thử & Sổ Tay Hướng Dẫn Vận Hành (Conformance & Engineering Manuals):**

  13. *Quy Chuẩn Kiểm Thử & Nghiệm Thu Phần Cứng Firmware V2.0:* [`docs/03-firmware/00-MCU_CONFORMANCE_SPECIFICATION_V2_0.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/00-MCU_CONFORMANCE_SPECIFICATION_V2_0.md)

  14. *Hướng Dẫn Tích Hợp & Vận Hành Thiết Bị DTU Gateway (SYNX-DTU-485):* [`docs-portal/vi/tools/dtu-gateway.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/dtu-gateway.md)

  15. *Sổ Tay Hướng Dẫn Khối Hàm IEC 61131-3 FBD:*
      * Khối Đo xa MQTT: [`docs-portal/vi/tools/mqtt-broker.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/mqtt-broker.md)
      * Khối Nhận lệnh MQTT: [`docs-portal/vi/tools/mqtt-broker.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/mqtt-broker.md)
      * Khối Đọc Cảm biến Modbus: [`docs-portal/vi/tools/modbus-master.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/modbus-master.md)
      * Khối Ghi Chấp hành Modbus: [`docs-portal/vi/tools/modbus-master.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/modbus-master.md)
      * Khối Định thời Chu kỳ: [`docs-portal/vi/fbd-editor/canvas-navigation.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/fbd-editor/canvas-navigation.md)

  16. *Đặc Tả Thẻ Hệ Thống & Đồng Hồ Định Thời Chuẩn (SPLC-SPEC-SYSTEM-TAGS-006):* [`docs/03-firmware/01-SPLC_SPEC_SYSTEM_TAGS_006_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/01-SPLC_SPEC_SYSTEM_TAGS_006_ICD.md)

  17. *Đặc Tả Cấu Hình Mạng Không Dây Zigbee Mesh (SPLC-SPEC-ZIGBEE-006):* [`docs/03-firmware/13-SPLC_SPEC_ZIGBEE_006_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/13-SPLC_SPEC_ZIGBEE_006_ICD.md)

  18. *Cẩm Nang Kiến Trúc & Hướng Dẫn Phát Triển Phần Mềm (Clean Architecture & Lowering Pipeline):* [`docs/01-architecture/01-DEVELOPER_GUIDE.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/01-architecture/01-DEVELOPER_GUIDE.md)

  19. *Cổng Thông Tin & Sổ Tay Vận Hành Trực Tuyến SynaptiX (International Bilingual Web Wiki):* [`docs-portal/`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/) (VitePress)

---



## 1. Mục đích & Nguyên lý Thiết kế (Executive Summary & Paradigm)



Tài liệu này xác lập đặc tả cấu trúc dữ liệu nhị phân cấp thấp (**Byte-Exact Binary Structs**), bố cục bộ nhớ thanh ghi Modbus (**Holding Register Layout**) và khế ước hồ sơ tự mô tả (**Self-Describing Device Profile Contract**) giữa phần mềm máy tính **SimplePLC Studio** (Host Modbus Master) và các bộ vi điều khiển nhúng **MCU** (Modbus Slave).



```text

+-----------------------------------------------------------------------------------+

|                         SimplePLC Studio (Host Application)                       |

+-----------------------------------------------------------------------------------+

                                         ▲

                                         │ Standard Modbus RTU (FC03, FC06, FC16)

                                         │ Wire Endianness: 16-bit Big-Endian

                                         │ 32-bit: [High16, Low16] | CRC16: Little-Endian

                                         ▼

+-----------------------------------------------------------------------------------+

|                  MCU Firmware Engine (STM32, ESP32, RP2040, GD32)                 |

|   ┌───────────────────────────────┐     ┌─────────────────────────────────────┐   |

|   │ DeviceDescriptor (0x0000)     │     │ Diagnostic Override Engine (0x0A20) │   |

|   │ Protocol V2, RuleFormat V7    │     │ 3000ms Lease Watchdog & Failsafe DO │   |

|   ├───────────────────────────────┤     ├─────────────────────────────────────┤   |

|   │ Self-Describing Info (0x0020) │     │ IEC 61131-3 Timers/Counters (0x0B00)│   |

|   │ Wire Profile V2, Dynamic Tags │     │ TON, TOF, TP, CTU, CTD Subsystem    │   |

|   ├───────────────────────────────┤     ├─────────────────────────────────────┤   |

|   │ Real-Time Clock RTC (0x0810)  │     │ Atomic Staging & Commit (0x9000)    │   |

|   │ Epoch UTC + Timezone Offset   │     │ Double-Buffer RAM & Flash Retain    │   |

|   ├───────────────────────────────┼─────────────────────────────────────┤   |

|   │ MQTT Broker Config (0x2E00)   │     │ MQTT Telemetry Blocks (0x2000)      │   |

|   │ Host, Port, TLS, Credentials  │     │ 8x Blocks, COV Deadband, JSON Mẫu   │   |

|   ├───────────────────────────────┼─────────────────────────────────────┤   |

|   │ Modbus Master Poller (0x1000) │     │ MQTT Inbound Subscribe (0x2A00)     │   |

|   │ 4x Channels, RS-485 Sensors   │     │ 8x Blocks, 4 Pins, FailSafe Watchdog│   |
|   ├───────────────────────────────┼─────────────────────────────────────┤   |
|   │ DTU Gateway Routing (0x1680)  │     │ DTU HTTP & TCP Sockets (0x1600)     │   |
|   │ RS-485 Transference & Uplink  │     │ REST Client / TCP Socket C/S        │   |

|   └───────────────────────────────┴─────────────────────────────────────┘   |

+-----------------------------------------------------------------------------------+

```



### Các nguyên tắc bất biến cấp kiến trúc (Architectural Invariants)



1. **MCU là Nguồn Chân lý Duy nhất cho Năng lực Thiết bị (Single Source of Truth)**:

   Host Application tuyệt đối không hard-code số lượng chân hay cấu hình I/O trong mã nguồn. Khi kết nối, Host đọc khối `DeviceResourceInfo` (`0x0020..0x0029`) để tự động sinh ra danh mục Tag (`TagCatalog`) tương thích 100% với phần cứng thực tế.

2. **Tuân thủ Chuẩn Modbus RTU Thuần túy (Zero Proprietary Function Codes)**:

   Chỉ sử dụng 3 mã hàm Modbus công nghiệp tiêu chuẩn:

   * **`FC03 (0x03)`**: Read Holding Registers

   * **`FC06 (0x06)`**: Write Single Register

   * **`FC16 (0x10)`**: Write Multiple Registers

3. **Quy ước Thứ tự Byte & Từ trên Đường truyền (Wire Endianness & Word Ordering)**:

   * Thanh ghi 16-bit: **Big-Endian** (Byte cao truyền trước, Byte thấp truyền sau).

   * Giá trị 32-bit (`int32_t`, `uint32_t`): Chiếm 2 thanh ghi liên tiếp, **High Word truyền trước, Low Word truyền sau** (`[Reg0: High16, Reg1: Low16]`).

   * Mã kiểm tra frame Modbus CRC-16 (Đa thức `0xA001`, Init `0xFFFF`): **Little-Endian** ở 2 byte cuối cùng của frame RTU (`[CRC_Lo, CRC_Hi]`).

4. **Đóng gói Byte-Exact Tuyệt đối (Strict Packing)**:

   Mọi cấu trúc dữ liệu C/C++ đều phải sử dụng chỉ thị `#pragma pack(push, 1)` và được kiểm tra kích thước tĩnh tại thời điểm biên dịch bằng `_Static_assert` (C11) hoặc `static_assert` (C++11).



---



## 2. Bản đồ Bộ nhớ Thanh ghi Modbus Toàn diện (Master Memory Map V2.0)



| Vùng thanh ghi | Tên phân vùng | Chiều | FC | Kích thước | Mô tả kiến trúc V2.0 |

| :--- | :--- | :---: | :---: | :--- | :--- |

| `0x0000..0x0009` | **Device Descriptor** | R | FC03 | 10 regs (20 B) | Thông tin định danh: Class=1..5 (5=DTU), Variant (DTU: 1=RS485_NET), HW, FW, ProtocolVersion=2, RuleFormatVersion=7. |

| `0x0010` | **Rule Table Info** | R | FC03 | 1 reg (2 B) | Số lượng Rule đang chạy (`active_rule_count`, 0..100). |

| `0x0020..0x0029` | **Device Resource Info** | R | FC03 | 10 regs (20 B) | Hồ sơ tự mô tả: WireProfile=2, MaxRules=100, ActiveTags=124, 8DI/8DO/4AI/32VFLAG/32VREG/32RETAIN/8COUNTER. |

| `0x0080..0x00BF` | **Tag DataType Registry** | R/W | FC03/FC16 | 64 regs (128 B) | Bảng đăng ký kiểu dữ liệu Tag Catalog IEC 61131-3 (1 byte/tag: 1=BOOL, 2=INT32, 3=REAL). Studio nạp xuống MCU khi deploy. |

| `0x0100..0x073F` | **Active Rule Table** | R | FC03 | Max 1600 regs | Bảng Rule logic thực thi (tối đa 100 rules × 16 thanh ghi = 3200 bytes). |

| `0x0800..0x0809` | **Device Health** | R | FC03 | 10 regs (20 B) | Uptime (s), Reset Reason, Health Flags, CPU load, RAM load, Scan Time (ms), Max Scan Time (ms). |

| `0x0810..0x0813` | **Real-Time Clock (RTC)** | R/W | FC03/FC16 | 4 regs (8 B) | Đồng hồ thời gian thực: `epoch_utc_s` (u32), `tz_offset_min` (i16), `status_flags` (u16). |

| `0x0820..0x0827` | **System Tags & Clocks** | R | FC03 | 8 regs (16 B) | 8 Thẻ Hệ thống chuẩn IEC (SPLC-SPEC-SYSTEM-TAGS-006, Index 1000..1007): SYS_FIRST_SCAN, SYS_ON, SYS_OFF, SYS_CLOCK_1S, SYS_CLOCK_100MS, SYS_RTC_HOUR, SYS_RTC_MINUTE, SYS_COMM_OK. |

| `0x0900..0x09FF` | **Runtime Tag Values** | R/W | FC03/FC16 | 256 regs (128 tags)| Giá trị nhị phân 32-bit của 128 Tags. Chỉ được phép ghi khi ở trạng thái `DIAG_CONTROL`. |

| `0x0A00` | **System Command** | W | FC06/FC16 | 1 reg (2 B) | Lệnh bảo dưỡng: REBOOT (1), FACTORY_RESET (2), CLEAR_RULES (3), CLEAR_RETAIN (4). |

| `0x0A01..0x0A02` | **System Command Result** | R | FC03 | 2 regs (4 B) | Kết quả lệnh bảo dưỡng: `[0]=CommandStatus`, `[1]=ErrorCode`. |

| `0x0A08..0x0A09` | **Hardware Capabilities** | R | FC03 | 2 regs (4 B) | Khai báo 32-bit năng lực phần cứng thực tế (`SPLC_HardwareCapabilities_t`, Big-Endian): Logic (0x1), Retain (0x2), RTC (0x4), Ethernet (0x8), MQTT PUB (0x10), MQTT SUB (0x20), SD (0x40), TLS CERT (0x80), Modbus Master (0x100), WiFi ST67 (0x200). |

| `0x0A0A` | **RS-485 Physical Port Count** | R | FC03 | 1 reg (2 B) | Số lượng cổng RS-485 vật lý khả dụng trên phần cứng MCU (uint16, FC03 RO). Giá trị: `0` (None), `1` (Micro/Compact), `2` (Standard SimplePLC), `4` (Modular/Gateway). Host tự động đồng bộ danh sách cổng và khóa an toàn các cổng vượt quá giới hạn phần cứng. |

| `0x0A20..0x0A24` | **Diagnostic Control Block**| R/W | FC03/FC06/FC16| 5 regs (10 B) | Phân hệ chẩn đoán: `Command` (0x0A20), `State` (0x0A21), `Flags` (0x0A22), `LeaseMs` (0x0A23), `ErrorCode` (0x0A24). |

| `0x0B00..0x0B3F` | **FB Timers (TON/TOF/TP)**| R/W | FC03/FC16 | 64 regs (128 B) | 8 Timers IEC 61131-3, mỗi khối 8 thanh ghi. Ghi cấu hình (Mode, PT) qua FC16; đọc viễn trắc (Status, ET) qua FC03. |

| `0x0B40..0x0B7F` | **FB Counters (CTU/CTD)** | R/W | FC03/FC16 | 64 regs (128 B) | 8 Counters IEC 61131-3, mỗi khối 8 thanh ghi. Ghi cấu hình (Mode, PV, RetainTag) qua FC16; đọc viễn trắc (Status, CV) qua FC03. |

| `0x0C00..0x0FFF` | **Reserved (Motion / PID)**| - | - | 1024 regs (2048 B)| Phân vùng dự phòng cho các khối điều khiển chuyển động, PID, Cam profiles trong tương lai. |

| `0x1000..0x10FF` | **Modbus Master Poller (MB_READ)**| R/W | FC03/FC16 | 256 regs (512 B) | Cấu hình 4 kênh Modbus RTU Master thu thập cảm biến (SPLC-SPEC-MBM-001). Mỗi kênh 64 thanh ghi (128 bytes) gồm: Header cấu hình (+0..+15) và 4 Dynamic Pin Bindings (+16..+63). |

| `0x1100..0x11FF` | **Modbus Master Writer (MB_WRITE)**| R/W | FC03/FC16 | 256 regs (512 B) | Cấu hình 4 kênh phát lệnh Modbus RTU Master xuất tín hiệu xuống thiết bị chấp hành (SPLC-SPEC-MBM-002, mỗi kênh 64 registers = 128 bytes). |

| `0x1200..0x12FF` | **Direct Hardware Output (PULSE_OUT)**| R/W | FC03/FC16 | 128 regs (256 B) | Cấu hình 8 kênh điều khiển xung/bật tắt trực tiếp chân rơle/transistor (SPLC-SPEC-DIRECT-WRITE-003, mỗi kênh 16 registers = 32 bytes). |

| `0x1300..0x13FF` | **Wi-Fi ST67 Subsystem**   | R/W | FC03/FC16 | 256 regs (512 B) | Cấu hình mạng Wi-Fi AP/Station và bảng quét mạng Access Points (SPLC-SPEC-WIFI-004). |

| `0x1400..0x143F` | **Multi-Port RS-485 Config**| R/W | FC03/FC16 | 64 regs (128 B)  | Cấu hình 4 cổng RS-485 vật lý độc lập (SPLC-SPEC-MBM-003, mỗi cổng 16 registers = 32 bytes). |

| `0x1500..0x157F` | **Modbus Slave Data Mapping**| R/W | FC03/FC16 | 128 regs (256 B) | Bảng ánh xạ 16 thanh ghi Slave RTU với Tag hệ thống (SPLC-SPEC-SLAVE-001, mỗi entry 8 registers = 16 bytes). |

| `0x1600..0x16BF` | **DTU Gateway & Protocols** | R/W | FC03/FC16 | 192 regs (384 B) | Cấu hình định tuyến DTU HTTP Client, TCP Socket Client/Server và Rule Forwarding (SPLC-SPEC-DTU-001/002/003). |

| `0x1700..0x173F` | **Zigbee Subsystem**       | R/W | FC03/FC16 | 64 regs (128 B)  | Cấu hình mạng không dây công nghiệp Zigbee Mesh Coordinator/Router (SPLC-SPEC-ZIGBEE-001). |

| `0x2000..0x29FF` | **MQTT Telemetry Blocks**  | R/W | FC03/FC16 | 2560 regs (5120 B)| Cấu hình 8 khối xuất bản dữ liệu viễn trắc MQTT IIoT (SPLC-SPEC-MQTT-001). Mỗi khối 320 thanh ghi (640 bytes) gồm: Header/Topic/Timing (32 regs) và Payload Template JSON (256 regs = 512 bytes). |

| `0x2A00..0x2DFF` | **MQTT Subscribe Blocks**  | R/W | FC03/FC16 | 1024 regs (2048 B)| Cấu hình 8 khối nhận lệnh điều khiển Inbound MQTT SUB (SPLC-SPEC-MQTT-002). Mỗi khối 128 thanh ghi (256 bytes) gồm: Control/Timing/Topic (32 regs) và 4 Pin Bindings (JSON Key 32 bytes). |

| `0x2E00..0x2E5F` | **MQTT Broker Configuration**| R/W | FC03/FC16 | 96 regs (192 B) | Cấu hình kết nối mạng máy chủ MQTT Broker cấp hệ thống: Host/IP (64B), Port, TLS/SSL, Client ID, Username, Password, KeepAlive và 12 regs phản hồi trạng thái Live. |

| `0x2E60..0x2E7F` | **MQTT Last Will & Testament (LWT)**| R/W | FC03/FC16 | 32 regs (64 B) | Cấu hình thông điệp di chúc khi thiết bị mất kết nối đột ngột (SPLC-SPEC-MQTT-004): Control/QoS/Retain, Will Topic (32B), Will Payload (32B). |

| `0x2E80..0x2EC6` | **MQTT TLS Certificate Staging**| R/W | FC03/FC16 | 71 regs (142 B) | Vùng đệm nạp phân đoạn chứng chỉ X.509 Root CA & mTLS theo khối struct 128 bytes (SPLC-SPEC-MQTT-003): Staging Buffer (`0x2E80..0x2EBF`), ACK (`0x2EC0`), Error (`0x2EC1`), TLS Atomic Commit (`0x2EC2`, `0xA5A5`), ActiveMask (`0x2EC3`), Checksum CRC-16 Flash (`0x2EC4..0x2EC6`). |

| `0x2EE0..0x2EE5` | **MQTT Global Commit & Status**| R/W | FC03/FC16 | 6 regs (12 B) | Lệnh Magic Commit `0xA5A5` (`0x2EE0`) kích hoạt thẩm định Worst-case $\le 512$ B và lưu Flash nguyên tử toàn bộ cụm MQTT; phản hồi Status (`0x2EE1`) và ErrorCode (`0x2EE2`). |

| `0x1200..0x12FF` | **Pulse Output / Hardware Actuator (PULSE_OUT)**| R/W | FC03/FC16 | 256 regs (512 B) | Cấu hình tối đa 8 khối phát xung & chấp hành ngõ ra số vật lý DO0..DO7 (SPLC-SPEC-PULSE-003, tương thích DIRECT_WRITE, mỗi khối 16 registers = 32 bytes). |

| `0x1300..0x13FF` | **Wi-Fi Subsystem (ST67 Module)**| R/W | FC03/FC06/FC16 | 256 regs (512 B) | Cấu hình mạng Wi-Fi ST67W (`0x1300`), bắt tay lệnh quét sóng & kết nối (`0x1340`), và bảng kết quả tối đa 8 AP lân cận (`0x1350`) theo ICD SPLC-SPEC-WIFI-004. |

| `0x1400..0x143F` | **Modbus Multi-Port RS-485 Config**| R/W | FC03/FC16 | 64 regs (128 B) | Cấu hình tham số truyền thông cho tối đa 4 cổng RS-485 Master/Slave vật lý (SPLC-SPEC-MBM-003, mỗi cổng 16 registers = 32 bytes: Control/Port/Role, BaudRate, Parity, Framing, Timeout, Delay, Retries, PortName, Role, SlaveId). Host nạp xuống MCU khi deploy. |

| `0x1440..0x14FF` | **Reserved / RS-485 Extended** | - | - | 192 regs (384 B)| Vùng dự phòng mở rộng giao tiếp nối tiếp RS-485. |

| `0x1500..0x157F` | **Reserved / Legacy Slave Map** | - | - | 128 regs (256 B) | Phân vùng dự phòng. Từ V2.12+, Modbus Slave sử dụng Bản đồ địa chỉ bộ nhớ cố định (Industrial Fixed Memory Map, SPLC-SPEC-SLAVE-001) truy xuất trực tiếp RAM $O(1)$ mà không cần nạp bảng ánh xạ trung gian. |
| `0x1600..0x163F` | **DTU HTTP REST Client Config**| R/W | FC03/FC16 | 64 regs (128 B) | Cấu hình HTTP REST Client (SPLC-SPEC-DTU-001): Method (POST/PUT), Timeout (s), Trigger Mode (OnDataReceived/Periodic), Periodic Interval (s), URL (64B) và Custom Headers (56B). |
| `0x1640..0x167F` | **DTU TCP Socket Client/Server Config**| R/W | FC03/FC16 | 64 regs (128 B) | Cấu hình TCP Socket Client / Server (SPLC-SPEC-DTU-001): Mode (Client/Server), Remote/Local Port, Reconnect Delay, Heartbeat Frame & Interval, Registration Packet (None/OnConnect/Prepend). |
| `0x1680..0x16BF` | **DTU Routing & Uplink Config**| R/W | FC03/FC16 | 64 regs (128 B) | Cấu hình định tuyến DTU (SPLC-SPEC-DTU-001): Port RS-485 (#1..#4), Serial Mode (Transference, Modbus Master, Modbus Slave), Uplink Mode (MQTT, HTTP, TCP Client, TCP Server), Frame Timeout ngắt DMA t3.5 (ms), Max Packet Size (bytes), Payload Format Mode (Standard IEC, Custom, Raw) và Payload Flags mask. |

| `0x1700..0x173F` | **Zigbee Wireless Modbus Config**| R/W | FC03/FC16 | 64 regs (128 B) | Cấu hình mạng không dây công nghiệp Zigbee (SPLC-SPEC-ZIGBEE-006): Role (Coordinator/Router), PanID, Channel (11..26), BaudRate UART nội bộ, AES-128 Encryption Key (Write-Only), viễn trắc Link State/RSSI/LQI/Packets. Host nạp xuống MCU khi deploy. |

| `0x9000..0x9005` | **Staging Handshake** | R/W | FC03/FC16 | 6 regs (12 B) | Trạng thái bắt tay nạp Rule: Status, ErrorCode, StagedCount, ExpectedCRC, ActiveCount, ActiveCRC. |

| `0x9010..0x964F` | **Staging Rule Buffer** | W | FC16 | Max 1600 regs | RAM đệm nạp Rule mới (nạp theo từng block tối đa 120 thanh ghi). |

| `0xA000` | **Commit Command** | W | FC06/FC16 | 1 reg (2 B) | Ghi `0xA5A5` (`SPLC_COMMIT_MAGIC`) để MCU kiểm tra CRC và hoán đổi con trỏ bảng Rule. |

| `0xA001` | **Active Rule Version** | R | FC03 | 1 reg (2 B) | Phiên bản Rule đang hoạt động (tăng 1 sau mỗi lần commit thành công). |



---



## 3. Đặc tả Cấu trúc Nhị phân Byte-Exact (Binary Structs Specification)



### 3.1. `SPLC_DeviceDescriptor_t` (0x0000, 10 thanh ghi = 20 Bytes)

Khối thông tin định danh bất biến của thiết bị.



```c

typedef struct SPLC_PACKED {

    uint16_t device_class;        /* 0x00: SPLC_DeviceClass_t (1=REMOTE_IO, 2=EXPANSION, 3=GATEWAY, 4=MOTION, 5=DTU) */

    uint16_t device_variant;      /* 0x02: SPLC_DeviceVariant (Class 1: 1=8DI_8DO_4AI; Class 5 DTU: 1=RS485_NET) */

    uint16_t hw_version_major;    /* 0x04: Hardware Major (e.g. 1) */

    uint16_t hw_version_minor;    /* 0x06: Hardware Minor (e.g. 0) */

    uint16_t hw_version_patch;    /* 0x08: Hardware Patch (e.g. 0) */

    uint16_t fw_version_major;    /* 0x0A: Firmware Major (e.g. 2) */

    uint16_t fw_version_minor;    /* 0x0C: Firmware Minor (e.g. 0) */

    uint16_t fw_version_patch;    /* 0x0E: Firmware Patch (e.g. 0) */

    uint16_t protocol_version;    /* 0x10: Bắt buộc = 2 trong Platform V2.0 */

    uint16_t rule_format_version; /* 0x12: Bắt buộc = 7 (Bản ghi 32-byte) */

} SPLC_DeviceDescriptor_t;

#### Chi tiết Định danh Biến thể Phần cứng (`device_variant`)

Trong kiến trúc **SimplePLC Platform V2.0** và **SynaptiX IDE**, trường **`device_variant`** (`uint16_t`, thanh ghi `0x0001`, offset byte `0x02`) là **mã định danh biến thể phần cứng cụ thể** nằm bên trong một nhóm chủng loại thiết bị (`device_class` tại thanh ghi `0x0000`).

Cùng một dòng thiết bị (`device_class`), nhà sản xuất có thể phát hành nhiều model/SKU với cấu hình chân I/O vật lý hoặc chuẩn truyền thông khác nhau:

| Device Class (`0x0000`) | Device Variant (`0x0001`) | Tên biến thể / Model | Cấu hình I/O & Truyền thông Thực tế |
| :--- | :---: | :--- | :--- |
| **`REMOTE_IO` (1)** | `1` | `VARIANT_RIO_884` (SYNX-RIO-884) | 8 Digital In, 8 Digital Out, 4 Analog In, 2x RS-485 |
| | `2` | `VARIANT_RIO_440_WF` (SYNX-RIO-440-WF) | 4 Digital In, 4 Digital Out, Wi-Fi Modbus TCP + MQTT (SPLC-CAP-WIFI) |
| | `3` | `VARIANT_RIO_440` (SYNX-RIO-440) | 4 Digital In, 4 Digital Out Compact |
| | `4` | `VARIANT_RIO_880` (SYNX-RIO-880) | 8 Digital In, 8 Digital Out |
| | `5` | `VARIANT_RIO_440_ZB` (SYNX-RIO-440-ZB) | 4 Digital In, 4 Digital Out, Zigbee Mesh 2.4GHz (SPLC-CAP-ZIGBEE) |
| **`DATALOGGER` (2)**| `1` | `VARIANT_DL_424` (SYNX-DL-424) | 4 Digital In, 2 Digital Out, 4 Analog In, MicroSD + RTC + MQTT |
| **`GATEWAY` (3)** | `1` | `VARIANT_GW_220` (SYNX-GW-220)| 2 Digital In, 2 Digital Out, RS-485, Ethernet, Wi-Fi, MQTT |
| **`CONTROLLER` (4)**| `1` | `Programmable Controller V2.0` | Bộ điều khiển PLC chạy Logic Engine thời gian thực |
| **`DTU` (5)** | `1` | `VARIANT_DTU_485` (SYNX-DTU-485) | Industrial DTU 4x RS-485 lên MQTT, HTTP REST, TCP Socket |

#### Ba Vai trò Cốt lõi của `device_variant` trong Hệ thống:

1. **Cơ chế Hồ sơ Tự mô tả (Self-Describing Device Profile):**
   - Khi SynaptiX IDE kết nối tới MCU qua Serial USB CDC hoặc Modbus TCP, IDE lập tức đọc cặp `(device_class, device_variant)` từ thanh ghi `0x0000..0x0001`. Từ đó, hệ thống tự động nhận diện đúng sơ đồ chân I/O vật lý và nạp mẫu danh mục Tag (`TagCatalog`) tương thích 100% với phần cứng thực tế mà người dùng không cần thiết lập thủ công.
2. **Khóa An toàn Chống Nạp Nhầm Logic (Hardware Compatibility Safety Gate):**
   - Bộ kiểm tra tính tương thích `StandardDeviceCompatibilityValidator` sẽ đối chiếu thông số MCU đọc về với danh sách hồ sơ được hỗ trợ `SupportedDeviceProfile`.
   - Nếu kỹ sư lập trình dự án cho dòng 16 DI / 16 DO nhưng lại cắm cáp nạp vào bo mạch chỉ có 4 DI / 4 DO (`device_variant` không khớp), IDE sẽ kích hoạt chốt chặn an toàn `UnsupportedDeviceVariant` và khóa nút nạp chương trình để triệt tiêu nguy cơ chập cháy hoặc điều khiển sai lệch cơ cấu chấp hành.
3. **Chân lý Thị giác (The Visual Truth):**
   - Trong hộp thoại thông tin thiết bị (`DeviceInfoDialogView`) và giao diện tạo dự án (`NewProjectWizard`), giá trị `device_variant` được chuyển đổi thành tên gọi thương mại tường minh (như *"8DI / 8DO / 4AI"*, *"16DI / 16DO Relay"*) thay vì các mã số nhị phân thô, giúp kỹ sư nhận biết chính xác thiết bị đang thao tác.

```



### 3.2. `SPLC_DeviceResourceInfo_t` (0x0020, 10 thanh ghi = 20 Bytes)

Hồ sơ tự mô tả tài nguyên nhúng của thiết bị. Căn cứ vào khối này, Host tự động thiết lập giao diện và phân bổ TagCatalog.



```c

typedef struct SPLC_PACKED {

    uint16_t wire_profile;        /* 0x00: Bắt buộc = 2 cho Wire Profile V2 */

    uint16_t max_rules;           /* 0x02: Dung lượng Rule tối đa (100) */

    uint16_t runtime_tag_count;   /* 0x04: Tổng số Tag hoạt động (124) */

    uint16_t di_count;            /* 0x06: Số cổng DI vật lý (8) */

    uint16_t do_count;            /* 0x08: Số cổng DO vật lý (8) */

    uint16_t ai_count;            /* 0x0A: Số cổng AI vật lý (4) */

    uint16_t vflag_count;         /* 0x0C: Số cờ Virtual Flag (32) */

    uint16_t vreg_count;          /* 0x0E: Số thanh ghi Virtual Register (32) */

    uint16_t vreg_retain_count;   /* 0x10: Số thanh ghi Retain Flash (32) */

    uint16_t counter_count;       /* 0x12: Số bộ đếm Counter (8) */

} SPLC_DeviceResourceInfo_t;
```

* **Hồ sơ tài nguyên cho thiết bị DTU Gateway (`device_class == 5`, `device_variant == 1`):**
  * `wire_profile` = 2, `max_rules` = 50, `runtime_tag_count` = 100.
  * `di_count` = 0, `do_count` = 0, `ai_count` = 0 (DTU Gateway chuyên dụng không có I/O số/tương tự vật lý).
  * `vflag_count` = 32, `vreg_count` = 32, `vreg_retain_count` = 32, `counter_count` = 4.




### 3.3. `SPLC_DeviceHealth_t` (0x0800, 10 thanh ghi = 20 Bytes)

Khối giám sát sức khỏe và vi sai chu kỳ quét định thời của MCU.



```c

typedef struct SPLC_PACKED {

    uint32_t uptime_s;            /* 0x00: Thời gian hoạt động tính bằng giây (High Word trước) */

    uint16_t reset_reason;        /* 0x04: SPLC_ResetReason_t (1=PowerOn, 2=SW, 3=WDG, 4=Brownout) */

    uint16_t health_flags;        /* 0x06: Bit 0: CPU High, Bit 1: RAM High, Bit 2: Scan Overrun */

    uint16_t cpu_load_percent;    /* 0x08: Tải vi xử lý: 0..100 % */

    uint16_t ram_usage_percent;   /* 0x0A: Sử dụng bộ nhớ RAM: 0..100 % */

    uint32_t scan_time_ms;        /* 0x0C: Chu kỳ quét danh định gần nhất (ms, High Word trước) */

    uint32_t max_scan_time_ms;    /* 0x10: Chu kỳ quét đỉnh lớn nhất từng ghi nhận (ms) */

} SPLC_DeviceHealth_t;

```



### 3.4. `SPLC_RtcClock_t` (0x0810, 4 thanh ghi = 8 Bytes)

Khối đồng bộ thời gian thực cho tự động hóa Time Window.



```c

typedef struct SPLC_PACKED {

    uint32_t epoch_utc_s;         /* 0x00: Unix Epoch UTC (giây tính từ 1970-01-01, High Word trước) */

    int16_t  tz_offset_min;       /* 0x04: Độ lệch múi giờ theo phút (+420 = UTC+7 Việt Nam) */

    uint16_t status_flags;        /* 0x06: Cờ trạng thái RTC */

} SPLC_RtcClock_t;

```

* **Bitmask `status_flags`**:

  * `0x0001` (`SPLC_RTC_FLAG_SYNCED`): `1` = Đã đồng bộ với Host PC; `0` = Chưa đồng bộ. (Host PC bật cờ này khi gửi giờ chuẩn).

  * `0x0002` (`SPLC_RTC_FLAG_HW_PRESENT`): `1` = Có IC phần cứng RTC rời (DS3231, PCF8563...) hoặc thạch anh 32.768kHz (LSE); `0` = Đếm giờ bằng phần mềm SysTick. *(Do MCU tự xác định lúc boot, Host PC không được tự ý xóa).*

  * `0x0004` (`SPLC_RTC_FLAG_BATTERY_LOW`): `1` = Pin nuôi RTC bị yếu/hết pin (< 2.0V) hoặc mất pin; `0` = Pin tốt (> 2.5V). *(Do MCU đo đạc / đọc từ thanh ghi cảnh báo của IC RTC để báo cáo cho Host PC).*

* **Quy tắc Read-Before-Write**: Host PC **phải đọc FC03** tại `0x0810` trước khi kết nối để lấy thông tin phần cứng và cờ pin. Khi gửi lệnh FC16 đồng bộ, Host PC **bắt buộc phải bảo toàn** cờ `HW_PRESENT` và `BATTERY_LOW` từ MCU, chỉ cập nhật `SYNCED = 1`.

### 3.4.1. `SPLC_SystemTagsBlock_t` (0x0820, 8 thanh ghi = 16 Bytes)

Khối 8 Thẻ Hệ thống chuẩn công nghiệp (SPLC-SPEC-SYSTEM-TAGS-006) phục vụ lập trình logic IEC 61131-3 mà không cần cấp phát biến ảo hay timer phụ trợ. Ánh xạ kiến trúc Tag Index `1000..1007` trong struct nhị phân Rule 32-byte (`TriggerTag`, `GuardTag`, `ActionTag`).

```c
typedef struct SPLC_PACKED {
    uint16_t first_scan;   /* 0x00: SYS_FIRST_SCAN (Tag 1000) - Mức 1 trong chu kỳ quét đầu tiên, về 0 từ chu kỳ 2 */
    uint16_t always_on;    /* 0x02: SYS_ON (Tag 1001) - Mức 1 hằng số (Logical TRUE) */
    uint16_t always_off;   /* 0x04: SYS_OFF (Tag 1002) - Mức 0 hằng số (Logical FALSE) */
    uint16_t clock_1s;     /* 0x06: SYS_CLOCK_1S (Tag 1003) - Xung vuông đối xứng 1.0 Hz (500ms ON / 500ms OFF) */
    uint16_t clock_100ms;  /* 0x08: SYS_CLOCK_100MS (Tag 1004) - Xung vuông đối xứng 10.0 Hz (50ms ON / 50ms OFF) */
    int16_t  rtc_hour;     /* 0x0A: SYS_RTC_HOUR (Tag 1005) - Giờ hiện tại (0..23) lấy từ RTC */
    int16_t  rtc_minute;   /* 0x0C: SYS_RTC_MINUTE (Tag 1006) - Phút hiện tại (0..59) lấy từ RTC */
    uint16_t comm_ok;      /* 0x0E: SYS_COMM_OK (Tag 1007) - Mức 1 nếu đường truyền Modbus/Serial đang thông suốt */
} SPLC_SystemTagsBlock_t;
_Static_assert(sizeof(SPLC_SystemTagsBlock_t) == 16, "SPLC_SystemTagsBlock_t size must be 16 bytes");
```

* **Quy tắc Vận hành Firmware:**
  - Vùng nhớ này có thuộc tính **Read-Only (RO)** đối với Modbus Master.
  - MCU cập nhật lại 8 thanh ghi này ở **đầu mỗi chu kỳ quét (Scan Cycle)** trước khi thực thi bảng Rule logic.
  - Cờ `first_scan` được khởi tạo thành `1` khi boot/reset và tự động xóa về `0` khi kết thúc chu kỳ quét thứ nhất.



### 3.5. `SPLC_DiagBlock_t` (0x0A20, 5 thanh ghi = 10 Bytes)

Khối chẩn đoán, cưỡng bức ngõ ra và kiểm soát Watchdog Lease.



```c

typedef struct SPLC_PACKED {

    uint16_t command;             /* 0x00: SPLC_DiagCommand_t (WO) */

    uint16_t state;               /* 0x02: SPLC_DiagState_t (RO) */

    uint16_t flags;               /* 0x04: SPLC_DiagFlags_t (RO) */

    uint16_t lease_remaining_ms;  /* 0x06: Bộ đếm lùi thời gian thuê (ms, đếm từ 3000 về 0) */

    uint16_t error_code;          /* 0x08: SPLC_DiagErrorCode_t (RO) */

} SPLC_DiagBlock_t;

```

* **`SPLC_DiagCommand_t` (Ghi vào 0x0A20)**:

  * `1 = ENTER_DIAG`: Xin quyền điều khiển chẩn đoán thủ công.

  * `2 = HEARTBEAT`: Gia hạn thời gian thuê (reset Lease về 3000 ms).

  * `3 = EXIT_DIAG`: Nhả quyền chẩn đoán, trả quyền tự động cho Rule Engine.

  * `4 = COMMIT_RETAIN`: Ghi toàn bộ dữ liệu Retain từ RAM vào Flash.

  * `5 = DISCARD_RETAIN`: Hủy bỏ thay đổi Retain trong RAM, nạp lại dữ liệu cũ từ Flash.

* **`SPLC_DiagState_t` (Đọc từ 0x0A21)**:

  * `1 = ENGINE_RUNNING`: Chế độ tự động bình thường.

  * `2 = DIAG_CONTROL`: Chế độ chẩn đoán thủ công (Host có quyền ghi cưỡng bức).

  * `3 = TRANSITIONING`: Đang chuyển tiếp tại scan boundary.

  * `4 = FAULT`: Lỗi phần cứng nghiêm trọng.

* **Bitmask `flags` (Đọc từ 0x0A22)**:

  * `0x0001` (`RETAIN_DIRTY`): `1` = Dữ liệu Retain trong RAM bị sửa đổi nhưng chưa lưu Flash.

  * `0x0002` (`LEASE_ACTIVE`): `1` = Bộ đếm thời gian thuê Lease đang hoạt động.

* **`SPLC_DiagErrorCode_t` (Đọc từ 0x0A24)**:

  * `0 = NONE`, `1 = DENIED_FAULT`, `2 = LEASE_EXPIRED`, `3 = FLASH_CRC_MISMATCH`, `4 = INVALID_COMMAND`, `5 = RETAIN_DIRTY`.



### 3.6. `SPLC_FbTimerRecord_t` (0x0B00..0x0B3F, 8 Timers × 8 regs = 16 Bytes)

Bảng viễn trắc 8 khối Timer chuẩn IEC 61131-3 (TON, TOF, TP). Địa chỉ Timer `i`: `0x0B00 + (i * 8)`.



```c

typedef struct SPLC_PACKED {

    uint16_t status_bits;         /* 0x00: Bit 0: IN, Bit 1: Q, Bit 2: RESET, Bit 3: RUNNING (Read-Only) */

    uint16_t mode;                /* 0x02: SPLC_TimerMode_t (1=TON, 2=TOF, 3=TP) */

    uint32_t pt_ms;               /* 0x04: Preset Time tính bằng ms (High Word trước) */

    uint32_t et_ms;               /* 0x08: Elapsed Time tính bằng ms (High Word trước, Read-Only) */

    uint16_t rule_ref;            /* 0x0C: 1-based index của rule đếm giờ (1..100, 0=unlinked/không dùng, R/W) */

    uint16_t reserved;            /* 0x0E: Dự phòng, luôn ghi 0x0000 */

} SPLC_FbTimerRecord_t;

```

* **Ý nghĩa trường `rule_ref` (Offset +6 / 0x0C)**:

  * Được App tính toán sau khi đã chốt thứ tự cuối cùng của bảng Rule: `rule_ref = (vị trí rule đếm giờ trong bảng rule gửi xuống, tính từ 0) + 1` (1-based index: 1..100).

  * Timer không dùng hoặc không có rule đếm giờ: ghi `0`.

  * Dải hợp lệ: `0..100` (ngoài dải firmware trả exception `0x03`).

  * Firmware dùng `rule_ref` để tra cứu bộ đếm thời gian thực của Rule Engine và phản hồi `ET`, `RUNNING`, `Q`, `IN` về thanh ghi `0x0B00 + (8 * i)`.





### 3.7. `SPLC_FbCounterRecord_t` (0x0B40..0x0B7F, 8 Counters × 8 regs = 16 Bytes)

Bảng viễn trắc 8 khối Counter chuẩn IEC 61131-3 (CTU, CTD). Địa chỉ Counter `i`: `0x0B40 + (i * 8)`.



```c

typedef struct SPLC_PACKED {

    uint16_t status_bits;         /* 0x00: Bit 0: CU, Bit 1: CD, Bit 2: RESET, Bit 3: Q */

    uint16_t mode;                /* 0x02: SPLC_CounterMode_t (1=CTU, 2=CTD) */

    int32_t  preset_value;        /* 0x04: Preset Value PV (High Word trước) */

    int32_t  current_value;       /* 0x08: Current Value CV (High Word trước) */

    uint16_t retain_tag_index;    /* 0x0C: TagIndex của thanh ghi lưu CV (VREG, VREG_RETAIN, VFLAG, COUNTER) hoặc 0xFFFF nếu Unbound */

    uint16_t reserved;            /* 0x0E: Dự phòng, luôn ghi 0x0000 */

} SPLC_FbCounterRecord_t;

```



### 3.8. `SPLC_RuleRecord_t` (0x0100 & 0x9010, 16 thanh ghi = 32 Bytes)

Bản ghi logic nhị phân chuẩn hóa thực thi trên MCU Rule Engine, hỗ trợ kép: **Chế độ Số nguyên (Legacy Int32)** và **Chế độ Số thực dấu phẩy động (IEEE-754 Float32 / REAL)**:



```c

/* Cờ định dạng dữ liệu trực giao (Rule Flags) lưu tại Reg 13 High */

typedef enum {

    SPLC_RULE_FLAG_NONE          = 0x00, /* 0x00: Chế độ số nguyên Int32 (Mặc định) */

    SPLC_RULE_FLAG_TRIGGER_FLOAT = 0x01, /* Bit 0 (0x01): Ngưỡng Trigger là số thực Float32 IEEE-754 */

    SPLC_RULE_FLAG_ACTION_FLOAT  = 0x02, /* Bit 1 (0x02): Tham số Action là số thực Float32 IEEE-754 */

    SPLC_RULE_FLAG_FLOAT_DATA    = 0x03  /* 0x03: Cả Trigger và Action đều là Float32 (Legacy alias) */

} SPLC_RuleFlags_t;



typedef struct SPLC_PACKED {

    union {

        int32_t  threshold_lo;    /* [0..1]   Ngưỡng dưới Int32 / Giờ bắt đầu HHmm (High Word trước) */

        float    threshold_lo_f;  /* [0..1]   Ngưỡng dưới số thực Float32 IEEE-754 (khi flags & 0x01) */

    };

    union {

        int32_t  threshold_hi;    /* [2..3]   Ngưỡng trên Int32 / Giờ kết thúc HHmm (High Word trước) */

        float    threshold_hi_f;  /* [2..3]   Ngưỡng trên số thực Float32 IEEE-754 (khi flags & 0x01) */

    };

    uint32_t for_ms;              /* [4..5]   Thời gian duy trì / chu kỳ định thời (ms) */

    union {

        int32_t  action_param;    /* [6..7]   Giá trị tham số tác động Int32 */

        float    action_param_f;  /* [6..7]   Giá trị tham số tác động Float32 (Hệ số góc k khi SCALE_TAG) */

    };

    uint16_t trigger_tag;         /* [8]      TagIndex kích hoạt (0..127) */

    uint16_t action_tag;          /* [9]      TagIndex tác động (0..127) */

    uint16_t guard_tag;           /* [10]     Bit 15: NEGATE, Bit 0..14: TagIndex (0x7FFF=None) */

    uint8_t  enabled;             /* [11H]    1 = Kích hoạt, 0 = Vô hiệu */

    uint8_t  trigger_type;        /* [11L]    SPLC_TriggerType_t */

    uint8_t  compare_op;          /* [12H]    SPLC_CompareOp_t */

    uint8_t  action_type;         /* [12L]    SPLC_ActionType_t */

    uint8_t  flags;               /* [13H]    SPLC_RuleFlags_t: Bit 0=TRIGGER_FLOAT (0x01), Bit 1=ACTION_FLOAT (0x02) */

    uint8_t  reserved[5];         /* [13L..15] Luôn ghi 0x00; receiver bỏ qua */

} SPLC_RuleRecord_t;

```

* **Chế độ Số thực Float32**: Khi bit 0 của trường `flags` (`0x01`) được bật, bộ nạp và MCU Rule Engine đối sánh các giá trị ngưỡng dưới dạng chuẩn số thực IEEE-754 với dung sai $\epsilon = 1 \times 10^{-5}$. Hành động `SCALE_TAG` thực thi công thức tuyến tính chính xác cao: $y_{\text{float}} = x_{\text{float}} \times \text{action\_param\_f} + \text{threshold\_hi\_f}$.

* **Tương thích ngược**: Nếu `flags == 0x00`, cấu trúc vận hành hoàn toàn tương thích với mã nguồn và dữ liệu số nguyên cũ.



### 3.9. `SPLC_MqttTelemetryBlock_t` (0x2000..0x29FF, 8 blocks × 320 regs = 640 Bytes/block)

Cấu trúc khối xuất bản dữ liệu viễn trắc MQTT IIoT qua mạng công nghiệp (SPLC-SPEC-MQTT-001). Địa chỉ Block $i$: `0x2000 + (i * 320) = 0x2000 + (i * 0x140)`.



```c

typedef struct SPLC_PACKED {

    /* --- HEADER (48 thanh ghi = 96 Bytes) --- */

    uint16_t control_flags;        /* 0x00: Bit 0: Enable, Bit 1..2: Mode (0=Event, 1=COV, 2=Periodic), Bit 3..4: QoS, Bit 5: Retain, Bit 6..7: Payload */

    uint16_t en_tag_index;         /* 0x02: Tag cho phép kích hoạt (0xFFFF nếu luôn cho phép) */

    uint32_t interval_ms;          /* 0x04: Chu kỳ xuất bản định kỳ (ms, High Word trước) */

    float    deadband;             /* 0x08: Ngưỡng biến thiên COV (Float32 IEEE 754, High Word trước) */

    uint16_t tag_count;            /* 0x0C: Số lượng Tag liên kết (1..8) */

    uint16_t bound_tags[8];        /* 0x0E: Mảng 8 TagIndex liên kết (0xFFFF nếu slot trống) */

    uint16_t reserved_header;      /* 0x1E: Dự phòng (0x0000) */

    char     topic[64];            /* 0x20: Topic MQTT PUB (64 ký tự ASCII, 2 bytes/reg Big-Endian null-padded) */



    /* --- PAYLOAD TEMPLATE (256 thanh ghi = 512 Bytes) --- */

    char     payload_template[512];/* 0x60: Bản mẫu JSON/Webhook tùy chỉnh (512 ký tự ASCII null-padded, worst-case <= 512 B) */

} SPLC_MqttTelemetryBlock_t;

```

*Chi tiết cơ chế COV Deadband, Token Replacement (`{val}`, `{tag}`, `{ts}`, `{device}`) xem tại [`docs/03-firmware/02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md).*



### 3.10. `SPLC_MqttBrokerConfig_t` (0x2E00..0x2E5F, 96 thanh ghi = 192 Bytes)

Cấu trúc cấu hình máy chủ MQTT Broker cấp hệ thống và phản hồi trạng thái viễn trắc trực tiếp từ MCU:



```c

typedef struct SPLC_PACKED {

    uint16_t broker_control;       /* 0x00: Bit 0: Enable, Bit 1: TLS (8883), Bit 2: CleanSession, Bit 3..4: Protocol (0=v3.1.1, 1=v5.0) */

    uint16_t broker_port;          /* 0x02: Port TCP (1883 hoặc 8883) */

    uint16_t keepalive_sec;        /* 0x04: Chu kỳ Ping PINGREQ (mặc định 60s) */

    uint16_t reserved_0;           /* 0x06: Dự phòng (0x0000) */

    char     broker_host[64];      /* 0x08: Host IP/Domain (64 ký tự ASCII null-padded) */

    char     client_id[32];        /* 0x48: Client ID gửi trong CONNECT (32 ký tự ASCII) */

    char     username[32];         /* 0x68: Tên đăng nhập xác thực (32 ký tự ASCII) */

    char     password[32];         /* 0x88: Mật khẩu xác thực (32 ký tự ASCII) */



    /* --- LIVE FEEDBACK (MCU cập nhật trực tiếp tại 0x0E54..0x0E5F, Read-Only) --- */

    uint16_t status_flags;         /* 0xA8 (0x0E54): Bit 0: Connected, Bit 1: TLS Active, Bit 2: Auth OK */

    uint16_t connection_latency;   /* 0xAA (0x0E55): Round-trip Ping latency (ms) */

    uint32_t tx_message_count;     /* 0xAC (0x0E56): Tổng số gói tin đã xuất bản (High Word trước) */

    uint32_t tx_byte_count;        /* 0xB0 (0x0E58): Tổng dung lượng byte đã truyền (High Word trước) */

    uint16_t last_error_code;      /* 0xB4 (0x0E5A): 0=OK, 1=DNS, 2=TCP Reset, 3=Auth Fail, 4=Timeout */

    uint16_t reserved_status[5];   /* 0xB6 (0x0E5B): Dự phòng */

} SPLC_MqttBrokerConfig_t;

```



### 3.11. `SPLC_CertChunk_t` (0x2E80..0x2EC6, 71 thanh ghi, SPLC-SPEC-MQTT-003)

Cấu trúc khối dữ liệu nạp phân đoạn chứng chỉ bảo mật TLS/SSL (Root CA, Client Cert, Client Key) qua Modbus RTU:



```c

#pragma pack(push, 1)



typedef struct SPLC_PACKED {

    /* --- HEADER (4 thanh ghi = 8 Bytes tại 0x2E80..0x2E83) --- */

    uint8_t  cert_type;        /* 0x00: Loại chứng chỉ (0x01: Root CA, 0x02: Client Cert, 0x03: Client Key) */

    uint8_t  chunk_index;      /* 0x01: Chỉ số khối (0, 1, ..., total_chunks - 1) */

    uint8_t  total_chunks;     /* 0x02: Tổng số khối cấu thành toàn bộ chứng chỉ (1..32) */

    uint8_t  chunk_len;        /* 0x03: Số byte dữ liệu thực tế trong payload của khối này (1..120) */

    uint16_t total_cert_size;  /* 0x04: Tổng dung lượng (bytes) của toàn bộ chứng chỉ PEM/DER */

    uint16_t chunk_crc16;      /* 0x06: Checksum CRC-16 (Modbus polynomial 0xA001) tính trên payload */



    /* --- PAYLOAD (60 thanh ghi = 120 Bytes tại 0x2E84..0x2EBF) --- */

    uint8_t  payload[120];     /* 0x08: Dữ liệu phân mảnh ASCII PEM hoặc nhị phân DER (0x00-padded) */

} SPLC_CertChunk_t;



#pragma pack(pop)

```



#### Thanh ghi điều khiển & bắt tay nạp chứng chỉ:

* `0x2EC0` (`CERT_ACK_CHUNK_INDEX`): MCU phản hồi chỉ số `chunk_index` vừa nạp và lưu thành công vào RAM buffer tạm.

* `0x2EC1` (`CERT_STATUS_ERROR`): Trạng thái lỗi (0=Ready, 1=Lỗi CRC khối, 2=Tràn bộ nhớ, 3=Lỗi ghi Flash).

* `0x2EC2` (`CERT_COMMIT_COMMAND`): Ghi `0xA5A5` để MCU đối soát toàn vẹn, ghi vĩnh viễn vào Flash và nạp vào mbedTLS/WolfSSL.

* `0x2EC3` (`CERT_ACTIVE_TYPE_MASK`): Cờ phản ánh chứng chỉ đang hiệu lực (Bit 0: Root CA, Bit 1: Client Cert, Bit 2: Client Key).
* `0x2EC4` (`CERT_CRC16_ROOT_CA`): Mã kiểm tra CRC-16 Modbus của file Root CA đang lưu trong Flash MCU.
* `0x2EC5` (`CERT_CRC16_CLIENT_CERT`): Mã kiểm tra CRC-16 Modbus của file Client Certificate đang lưu trong Flash MCU.
* `0x2EC6` (`CERT_CRC16_CLIENT_KEY`): Mã kiểm tra CRC-16 Modbus của file Client Private Key đang lưu trong Flash MCU.



#### Quy trình Bắt tay Nạp Chứng chỉ Thông minh (Smart Sync Handshake Sequence):

```text

Host (Studio)                                                      MCU Gateway

     │                                                                  │

     │ 1. Đọc HardwareCapabilities (0x0A08)                             │

     ├─────────────────────────────────────────────────────────────────>│

     │<─────────────────────────────────────────────────────────────────┤ (Có cờ 0x0080: MQTT_TLS_CERT)

     │                                                                  │

     │ 2. Gửi Chunk 0: FC16 Write 64 regs vào 0x2E80                   │

     ├─────────────────────────────────────────────────────────────────>│

     │                                                                  │ Kiểm tra chunk_crc16

     │                                                                  │ Ghi nối tiếp vào Flash/RAM buffer

     │                                                                  │ Set CERT_ACK = 0 (0x2EC0)

     │ 3. Đọc CERT_ACK (0x2EC0)                                         │

     ├─────────────────────────────────────────────────────────────────>│

     │<─────────────────────────────────────────────────────────────────┤ ACK = 0, Status = 0

     │                                                                  │

     │ ... Lặp lại cho đến khi gửi xong Chunk (N - 1) ...               │

     │                                                                  │

     │ 4. Ghi COMMIT_COMMAND: FC16 Write 0xA5A5 vào 0x2EC2              │

     ├─────────────────────────────────────────────────────────────────>│

     │                                                                  │ Chốt file /spiffs/ca.crt

     │                                                                  │ Nạp vào mbedTLS context

     │                                                                  │ Set CERT_ACTIVE_MASK (0x2EC3)

     │ 5. Đọc xác nhận hoàn tất                                         │

     │<─────────────────────────────────────────────────────────────────┤ Status = OK, ActiveMask = 0x01

```



#### Cơ chế Xử lý Ngoại lệ & Fail-Safe:

1. **Lỗi CRC Khối (`CERT_STATUS_ERROR = 1`):** Nếu MCU tính lại CRC-16 của 120 bytes payload không khớp với trường `chunk_crc16`, MCU giữ nguyên `CERT_ACK` cũ và đặt `CERT_STATUS_ERROR = 1`. Host sẽ tự động thử lại (Retry) tối đa 3 lần.

2. **Hết thời gian chờ (Timeout):** Mỗi lệnh ghi khối có timeout 1.500 ms. Nếu sau 3 lần retry không nhận được ACK, Host hủy bỏ quá trình nạp và giữ nguyên chứng chỉ cũ.

3. **Rollback an toàn:** Chứng chỉ mới chỉ được kích hoạt thay thế chứng chỉ cũ sau khi lệnh COMMIT `0xA5A5` được thực thi thành công. Nếu quá trình truyền bị ngắt quãng giữa chừng, MCU tự động hủy bỏ vùng đệm tạm thời sau 30 giây.



---



### 3.12. `SPLC_ModbusMasterBlock_t` (0x1000..0x10FF, SPLC-SPEC-MBM-001)

Cấu trúc 4 kênh Modbus RTU Master Polling thu thập dữ liệu cảm biến ngoại vi qua cổng RS-485. Mỗi kênh chiếm đúng 64 thanh ghi (128 bytes):



```c

#pragma pack(push, 1)



typedef struct SPLC_PACKED {

    uint16_t target_tag_index;  /* +0: Chỉ số Tag nhận dữ liệu (0xFFFF nếu chưa gán) */

    uint16_t reg_offset;        /* +1: Độ lệch thanh ghi tính từ StartAddress */

    uint16_t data_type;         /* +2: 0=Bool, 1=Int16, 2=UInt16, 3=Real, 4=Int32, 5=UInt32 */

    uint16_t endianness;        /* +3: 0=ABCD, 1=CDAB (Word-Swap), 2=BADC, 3=DCBA */

    float    multiplier;        /* +4..+5: Hệ số nhân tỷ lệ (Float32 IEEE 754 Big-Endian) */

    char     pin_label[12];     /* +6..+11: Nhãn kỹ thuật của chân (12 bytes Packed ASCII) */

} SPLC_ModbusMasterPinBinding_t;



typedef struct SPLC_PACKED {

    /* --- HEADER (16 thanh ghi = 32 Bytes tại Offset +0..+15) --- */

    uint16_t control_flags;     /* +0: Bit 0 = Enabled (1=Bật, 0=Tắt), Bit 1 = Mode (0=Cyclic, 1=OnTriggerRisingEdge) */

    uint16_t fc_and_slave_id;   /* +1: High Byte = FunctionCode, Low Byte = SlaveID (1..247) */

    uint16_t start_address;     /* +2: Starting Address trên Slave */

    uint16_t reg_count;         /* +3: Quantity of Registers (1..125) */

    uint32_t poll_interval_ms;  /* +4..+5: Chu kỳ quét (ms), uint32 Big-Endian (khi ở Cyclic) */

    uint32_t timeout_ms;        /* +6..+7: Thời gian chờ phản hồi tối đa (ms) */

    uint16_t valid_tag_index;   /* +8: Tag nhận xung Valid (0xFFFF = Unmapped) */

    uint16_t error_tag_index;   /* +9: Tag nhận cờ Err (0xFFFF = Unmapped) */

    uint16_t err_code_tag_index;/* +10: Tag nhận mã lỗi ErrCode (1=Timeout, 2=CRC, 3=Exc, 4=Malformed) */

    uint16_t pin_count;         /* +11: Số lượng chân cấu hình (0..4) */

    uint16_t trig_tag_index;    /* +12: Tag nhận xung kích hoạt sườn lên (0xFFFF = Unmapped / Chế độ Cyclic) */

    uint16_t reserved[3];       /* +13..+15: Dự phòng (= 0x0000) */



    /* --- PINS (48 thanh ghi = 96 Bytes tại Offset +16..+63) --- */

    SPLC_ModbusMasterPinBinding_t pins[4];

} SPLC_ModbusMasterBlock_t;



#pragma pack(pop)

```



*Chi tiết quy trình quét, xử lý ngoại lệ và chuyển đổi Endianness xem tại [`docs/03-firmware/06-SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/06-SPLC_SPEC_MODBUS_MASTER_001_READ_ICD.md).*



---



### 3.13. `SPLC_ModbusMasterWriteBlock_t` (0x1100..0x11FF, SPLC-SPEC-MBM-002)

Cấu trúc 4 kênh Modbus RTU Master Writer xuất tín hiệu điều khiển xuống thiết bị chấp hành qua cổng RS-485. Mỗi kênh chiếm đúng 64 thanh ghi (128 bytes):



```c

#pragma pack(push, 1)



typedef struct SPLC_PACKED {

    /* --- HEADER (16 thanh ghi = 32 Bytes tại Offset +0..+15) --- */

    uint16_t control_flags;      /* +0: Bit 0=Enabled, Bit 1=Continuous, Bit 2..15=Reserved */

    uint16_t fc_and_slave_id;    /* +1: High Byte = FunctionCode (FC05/FC06/FC15/FC16), Low Byte = SlaveID (1..247) */

    uint16_t target_address;     /* +2: Starting Address trên Slave đích */

    uint16_t quantity;           /* +3: Số lượng Coils/Registers ghi xuống */

    uint32_t trigger_timeout_ms; /* +4..+5: Thời gian chờ phản hồi tối đa (ms), uint32 Big-Endian */

    uint16_t trig_tag_index;     /* +6: Tag kích hoạt xung ghi (0xFFFF = Unmapped) */

    uint16_t done_tag_index;     /* +7: Tag nhận xung Done hoàn thành (0xFFFF = Unmapped) */

    uint16_t err_tag_index;      /* +8: Tag nhận cờ báo lỗi Err (0xFFFF = Unmapped) */

    uint16_t err_code_tag_index; /* +9: Tag nhận mã lỗi (1=Timeout, 2=CRC, 3=Exc, 4=Malformed) */

    uint16_t pin_count;          /* +10: Số lượng chân nguồn dữ liệu (1..4) */

    uint16_t reserved[5];        /* +11..+15: Dự phòng (= 0x0000) */



    /* --- PINS (48 thanh ghi = 96 Bytes tại Offset +16..+63) --- */

    SPLC_ModbusMasterPinBinding_t pins[4];

} SPLC_ModbusMasterWriteBlock_t;



#pragma pack(pop)

```



---



### 3.14. `SPLC_PulseOutBlock_t` / `SPLC_DirectWriteBlock_t` (0x1200..0x12FF, SPLC-SPEC-PULSE-003 v2.2.0)

Cấu trúc tối đa 8 khối phát xung & chấp hành ngõ ra số phần cứng DO0..DO7 (Addressable Bus WS2812B/UCS16703, PWM Duty, PTO, hoặc Digital Output). Huy hiệu hiển thị Canvas: `PULSE`. Mỗi khối chiếm 16 thanh ghi (32 bytes):

```c
#pragma pack(push, 1)

typedef struct SPLC_PACKED {
    uint8_t  target_pin;        /* +0 (Lo): Chỉ số chân ngõ ra số DO0..DO7 (0..7) */
    uint8_t  mode;              /* +0 (Hi): 0=DO, 1=PWM, 2=PTO, 3=Bus */
    uint16_t channel_count;     /* +1: Số kênh Bus (1..256) hoặc số xung phát PTO dự phòng */
    uint8_t  flags;             /* +2 (Lo): Bit 0: ActiveHigh, Bit 1: Exclusive, Bit 2: FailSafe (Bits 3..7 reserved) */
    uint8_t  trigger_mode;      /* +2 (Hi): 0=RisingEdge, 1=Continuous */
    uint16_t pulse_width_us;    /* +3: Độ rộng xung cơ sở (µs) */
    uint32_t pwm_freq_hz;       /* +4..+5: Tần số sóng mang PWM / PTO mặc định (Hz, Big-Endian) */
    uint8_t  duty_min;          /* +6 (Lo): Giới hạn Duty nhỏ nhất % (0..100) */
    uint8_t  duty_max;          /* +6 (Hi): Giới hạn Duty lớn nhất % (0..100) */
    uint16_t channel_tag_index; /* +7: TagIndex số xung động 32-bit (PTO) / Logic In (DO) / Duty % (PWM) / Kênh (Bus) */
    uint16_t param_tag_index;   /* +8: TagIndex tần số phát Hz (PTO) / Enable En (DO) / Màu RGB (Bus) */
    uint32_t default_color_rgb; /* +9..+10: Tham số màu mặc định 24-bit RGB */
    uint16_t trig_tag_index;    /* +11: TagIndex kích hoạt sườn lên chân Trig (0xFFFF = Unmapped) */
    uint16_t done_tag_index;    /* +12: TagIndex cờ báo hoàn tất 1 vòng quét 10ms (0xFFFF = Unmapped) */
    uint16_t busy_tag_index;    /* +13: TagIndex cờ báo đang bận phát xung (0xFFFF = Unmapped) */
    uint16_t error_tag_index;   /* +14: TagIndex cờ báo lỗi phần cứng/timer (0xFFFF = Unmapped) */
    uint16_t reserved;          /* +15: Dự phòng căn chỉnh đúng 32 bytes (luôn ghi 0x0000) */
} SPLC_PulseOutBlock_t;

typedef SPLC_PulseOutBlock_t SPLC_DirectWriteBlock_t; /* Alias tương thích ngược */

#pragma pack(pop)
```



---



### 3.15. Khai Báo Năng Lực Phần Cứng `HardwareCapabilities` (`0x0A08`), Nhận Thức Số Cổng RS-485 (`0x0A0A`) & Quy Chuẩn Fail-Safe

Địa chỉ: `0x0A08` (32-bit uint32, 2 holding registers Big-Endian: `0x0A08` High Word, `0x0A09` Low Word, FC03 Read-Only).



Bitmask định nghĩa (`SPLC_HardwareCapabilities_t` trong `simpleplc_protocol_v2_0.h`):

* `0x0001` (`SPLC_CAP_BASE_LOGIC`): Hỗ trợ Rule Engine FBD.

* `0x0002` (`SPLC_CAP_RETENTIVE`): Hỗ trợ lưu trữ Flash/NVRAM/FRAM.

* `0x0004` (`SPLC_CAP_RTC`): Có IC RTC DS3231 hoặc LSE crystal.

* `0x0008` (`SPLC_CAP_ETHERNET`): Có cổng mạng vật lý (LAN/WiFi).

* `0x0010` (`SPLC_CAP_MQTT_PUB`): Hỗ trợ xuất bản dữ liệu viễn trắc MQTT PUB (`0x2000`).

* `0x0020` (`SPLC_CAP_MQTT_SUB`): Hỗ trợ nhận lệnh điều khiển Inbound MQTT SUB (`0x2A00`).

* `0x0040` (`SPLC_CAP_SD_DATALOG`): Có khe cắm thẻ nhớ MicroSD.

* `0x0080` (`SPLC_CAP_MQTT_TLS_CERT`): Hỗ trợ nạp chứng chỉ TLS/SSL qua struct chunk (`0x2E80`).

* `0x0100` (`SPLC_CAP_MODBUS_MASTER`): Hỗ trợ phân hệ RS-485 Modbus Master (`0x1000..0x11FF`, `0x1400..0x143F`).

* `0x0200` (`SPLC_CAP_WIFI`): Hỗ trợ phân hệ truyền thông không dây Wi-Fi ST67 (`0x1300..0x13FF`).

* `0x0400` (`SPLC_CAP_MODBUS_TCP`): Hỗ trợ phân hệ Modbus TCP Server qua Ethernet/Wi-Fi (Port 502).

* `0x0800` (`SPLC_CAP_FLOAT32`): Hỗ trợ tính toán phần cứng số thực Float32 IEEE-754 / REAL math.

* `0x1000` (`SPLC_CAP_HTTP_CLIENT`): Hỗ trợ phân hệ REST API HTTP/HTTPS Client (`0x1600..0x163F`).

* `0x2000` (`SPLC_CAP_TRANSPARENT_STREAM`): Hỗ trợ truyền trong suốt Serial-to-Network Passthrough.

* `0x4000` (`SPLC_CAP_MODBUS_SLAVE`): Hỗ trợ phân hệ RS-485 Modbus RTU Slave với Bản đồ bộ nhớ cố định (SPLC-SPEC-SLAVE-001).



#### 3.15.1. Thanh Ghi Tự Mô Tả Số Cổng RS-485 Vật Lý (`0x0A0A`, SPLC_ADDR_HW_RS485_PORT_COUNT)

Địa chỉ: `0x0A0A` (16-bit uint16, 1 holding register, FC03 Read-Only).



Khế ước nhị phân quy định số cổng RS-485 vật lý thực tế được trang bị trên phần cứng MCU:

* `0`: Không có cổng RS-485 Modbus Master vật lý (phiên bản Micro/Compact thuần I/O).

* `1`: 1 cổng vật lý RS-485 (ví dụ: SimplePLC Compact 1-Port).

* `2`: 2 cổng vật lý RS-485 (chuẩn phần cứng tiêu chuẩn SimplePLC Remote I/O V1/V2).

* `4`: 4 cổng vật lý RS-485 (SimplePLC Modular Gateway / Multi-Drop High-Density Controller).



**Cơ chế Tương thích ngược & Tự phục hồi an toàn (Fail-Safe Fallback):**

* Host SimplePLC Studio luôn đọc thanh ghi `0x0A0A` ngay sau `0x0A08..0x0A09` trong bước bắt tay kết nối (Handshake Step 3b).

* Nếu đọc `0x0A0A` thất bại (Timeout, CRC Error hoặc thiết bị firmware đời cũ V1 phản hồi Modbus Exception `0x02 Illegal Data Address`):

  - Nếu `HardwareCapabilities` có bật cờ `SPLC_CAP_MODBUS_MASTER (0x0100)`: Host **tự động fallback về 2 cổng vật lý danh định** (`Standard SimplePLC`).

  - Nếu `HardwareCapabilities` không bật cờ `0x0100`: Host gán số cổng là **0**.



**Hai Chốt An Toàn Chặn Lỗi (Safety Gates):**

1. **Studio Compiler Gate (`RuleCompiler.cs`):** Khi biên dịch logic đồ thị FBD sang bảng luật nhị phân, bộ biên dịch quét toàn bộ các khối `MB_READ` và `MB_WRITE`. Nếu phát hiện bất kỳ khối nào được gán `PortIndex >= physicalRs485PortCount`, compiler lập tức ngắt quá trình biên dịch và phát sinh chẩn đoán lỗi chặn `DiagnosticSeverity.Error`:  

   *`"Khối MB_READ sử dụng Cổng {port} vượt quá số cổng RS-485 vật lý của thiết bị ({count} cổng)."`*

2. **Deploy Gate (`RuleTableWriter.cs`):** Khi nạp cấu hình xuống MCU, App đối chiếu cấu hình cổng trong dự án và các poller/writer. Nếu có cổng hoặc luồng giao tiếp trỏ vào cổng không tồn tại trên phần cứng, App **hủy quá trình nạp ngay lập tức**, trả về `SPLC_ErrorCode.UNSUPPORTED (0x0002)` và tuyệt đối không thực thi lệnh commit `0xA000`.



**Quy chuẩn Fail-Safe khi Deploy từ App (SimplePLC Studio):**

1. **Bắt buộc đọc 0x0A08 & 0x0A0A trước khi Deploy:** App luôn gửi lệnh FC03 đọc `0x0A08..0x0A0A` để xác minh năng lực và số cổng vật lý trước khi nạp bất kỳ cấu hình nào.

2. **Fail-Fast (Chống nạp ảo):** Nếu sơ đồ có dùng khối MQTT (hoặc Broker Enabled) mà đọc `0x0A08` lỗi (Timeout, CRC) hoặc firmware thiếu cờ `0x0010 / 0x0020`, App lập tức **DỪNG NẠP**, trả về mã lỗi `UNSUPPORTED (0x0002)` và báo Deploy THẤT BẠI. Tương tự, nếu sơ đồ dùng cổng RS-485 vượt quá giá trị đọc được từ `0x0A0A`, Deploy bị hủy ngay từ bước tiền kiểm tra.

3. **Tương thích ngược bo mạch cũ:** Nếu sơ đồ không dùng MQTT/RS485 vượt giới hạn và thiết bị cũ không có thanh ghi `0x0A08` (phản hồi Modbus Exception `0x02`), App cảnh báo và vẫn nạp logic FBD bình thường.



---



### 3.16. Phân Hệ Wi-Fi ST67 (`0x1300..0x13FF`, SPLC-SPEC-WIFI-004)

Bao gồm 3 phân vùng thanh ghi chuyên biệt quản lý module Wi-Fi 6 ST67W611M1:



```c

#pragma pack(push, 1)



/* 1. Cấu hình & Giám sát Live Status (0x1300..0x133F, 64 thanh ghi = 128 Bytes) */

typedef struct SPLC_PACKED {

    uint16_t control_flags;     /* Bit 0: Enable, Bit 1..2: Mode (0=STA, 1=AP), Bit 3: DHCP, Bit 4: Auto-reconnect */

    char     ssid[32];          /* Tên mạng (ASCII null-terminated) */

    char     password[64];      /* Mật khẩu WPA2/WPA3 (ASCII null-terminated) */

    uint32_t static_ip;         /* Static IPv4 (Network byte order / Big-Endian) */

    uint32_t static_subnet;     /* Static Subnet Mask */

    uint32_t static_gateway;    /* Static Gateway */

    uint32_t static_dns;        /* Static DNS */

    /* Phản hồi thời gian thực từ ST67 (RO) */

    uint16_t conn_status;       /* 0=Idle, 1=Connecting, 2=Connected, 3=Got IP, 4=Auth Failed, 5=SSID Not Found */

    int16_t  rssi_dbm;          /* Cường độ sóng thực tế (-100..0 dBm) */

    uint32_t current_ip;        /* IP thực tế MCU đang sử dụng */

    uint8_t  mac_addr[6];       /* Địa chỉ MAC phần cứng của module ST67 */

} SPLC_WifiConfig_t;



/* 2. Bắt tay Điều khiển Quét sóng (0x1340..0x134F, 16 thanh ghi = 32 Bytes) */

typedef struct SPLC_PACKED {

    uint16_t command;           /* W: 0x0001=START_SCAN, 0x0002=CONNECT, 0x0003=DISCONNECT, 0x0004=FORGET */

    uint16_t scan_state;        /* R: 0=Idle, 1=Scanning, 2=Completed, 3=Failed */

    uint16_t ap_found_count;    /* R: Số AP phát hiện được (0 .. 8) */

    uint16_t error_code;        /* R: Mã lỗi chi tiết */

    uint8_t  reserved[24];

} SPLC_WifiScanControl_t;



/* 3. Bản ghi 1 Access Point quét được (0x1350..0x13FF, 8 APs * 22 regs = 176 thanh ghi = 352 Bytes) */

typedef struct SPLC_PACKED {

    char    ssid[32];           /* Tên mạng Wi-Fi */

    int16_t rssi_dbm;           /* Cường độ tín hiệu */

    uint8_t auth_mode;          /* 0=Open, 1=WEP, 2=WPA, 3=WPA2, 4=WPA3 */

    uint8_t channel;            /* Kênh phát sóng (1..14) */

    uint8_t bssid[6];           /* Địa chỉ MAC trạm phát */

    uint8_t reserved[2];

} SPLC_WifiApInfo_t;



#pragma pack(pop)

```



---



### 3.17. Phân Vùng Cấu Hình Cổng RS-485 Modbus Master (`0x1400..0x143F`, SPLC-SPEC-MBM-003)

Quy hoạch 64 thanh ghi nhị phân cố định (128 bytes) quản lý độc lập tối đa **4 cổng RS-485 vật lý**, mỗi cổng chiếm đúng **16 thanh ghi (32 bytes)**:



| Chỉ số Cổng | Địa chỉ Base | Độ dài | Tên Cổng Mặc định | Cấu hình Mặc định Ban đầu |

|:---:|:---:|:---:|:---|:---|

| **Cổng 1 (`Port 0`)** | `0x1400 .. 0x140F` | 16 Regs (32B) | `RS-485 #1` | `9600-8-N-1` · Timeout `200ms` · Retries `1` · **ENABLED** |

| **Cổng 2 (`Port 1`)** | `0x1410 .. 0x141F` | 16 Regs (32B) | `RS-485 #2` | `19200-8-E-1` · Timeout `200ms` · Retries `1` · **ENABLED** |

| **Cổng 3 (`Port 2`)** | `0x1420 .. 0x142F` | 16 Regs (32B) | `RS-485 #3` | `9600-8-N-1` · Timeout `200ms` · Retries `1` · *Disabled* |

| **Cổng 4 (`Port 3`)** | `0x1430 .. 0x143F` | 16 Regs (32B) | `RS-485 #4` | `9600-8-N-1` · Timeout `200ms` · Retries `1` · *Disabled* |



```c

#pragma pack(push, 1)



/**

 * @brief Bản ghi cấu hình 1 cổng RS-485 Modbus Master (16 thanh ghi = 32 bytes).

 * SPLC-SPEC-MBM-003: Định tuyến truyền thông đa cổng vật lý.

 */

typedef struct SPLC_PACKED {

    uint16_t control_flags;        /* +0: Bit 8: ENABLED (0x0100), Bit 0..7: PORT_NUMBER (1..4) */

    uint32_t baud_rate;            /* +1..+2: Tốc độ truyền baud rate (uint32 Big-Endian) */

    uint16_t parity;               /* +3: 0 = None, 1 = Even (chuẩn IEC), 2 = Odd */

    uint16_t framing;              /* +4: High Byte: data_bits (7, 8), Low Byte: stop_bits (1, 2) */

    uint16_t response_timeout_ms;  /* +5: Thời gian chờ phản hồi tối đa từ Slave (50..5000 ms) */

    uint16_t inter_frame_delay_ms; /* +6: Thời gian giãn cách giải phóng bus giữa 2 khung (10..500 ms) */

    uint16_t retry_count;          /* +7: Số lần phát lại khi timeout (0..5) */

    char     port_name[12];        /* +8..+13: 12 bytes ASCII packed string null-padded */

    uint16_t reserved[2];          /* +14..+15: Dự phòng (luôn ghi 0x0000; MCU bỏ qua) */

} SPLC_ModbusPortConfigRecord_t;



#pragma pack(pop)

```



#### Chi tiết 16 thanh ghi cấu hình của từng cổng:

| Offset | Tên trường | Kiểu dữ liệu | Mô tả chi tiết |

|:---:|:---|:---:|:---|

| `+0` | `CONTROL_AND_PORT` | `uint16` | **Bit 8:** `ENABLED` (1=Bật, 0=Tắt) · **Bit 0..7:** `PORT_NUMBER` (1-based, 1..4) |

| `+1..+2` | `BAUD_RATE` | `uint32` (Big-Endian) | Tốc độ truyền (High Word ở Offset +1, Low Word ở Offset +2): 9600, 19200, 38400, 57600, 115200 |

| `+3` | `PARITY` | `uint16` | `0` = None, `1` = Even (chẵn chuẩn Modbus RTU), `2` = Odd (lẻ) |

| `+4` | `FRAMING` | `uint16` | **High Byte:** `DATA_BITS` (8 hoặc 7) · **Low Byte:** `STOP_BITS` (1 hoặc 2) |

| `+5` | `TIMEOUT_MS` | `uint16` | Thời gian chờ phản hồi tối đa từ thiết bị Slave (`50..5000 ms`, mặc định `200ms`) |

| `+6` | `DELAY_MS` | `uint16` | Thời gian trễ giải phóng bus giữa các khung (`10..500 ms`, mặc định `20ms`) |

| `+7` | `RETRY_COUNT` | `uint16` | Số lần phát lại khi lỗi timeout (`0..5`, mặc định `1`) |

| `+8..+13` | `PORT_NAME` | `ASCII[12]` (6 Regs) | Tên nhãn đại diện của cổng (ví dụ: `"RS-485 #1"`, `"VFD_BUS"`), 2 ký tự/reg Big-Endian null-padded |

| `+14` | `PORT_ROLE` | `uint16` | Vai trò cổng RS-485: `0` = Modbus RTU Master, `1` = Modbus RTU Slave (Server) |

| `+15` | `SLAVE_ID` | `uint16` | Mã trạm Modbus Slave (`1..247`) khi `PORT_ROLE = 1`; ghi `0` khi là Master |



```c

#pragma pack(push, 1)



/**

 * @brief Bản ghi cấu hình cổng RS-485 hỗ trợ cả Master & Slave (32 bytes).

 */

typedef struct SPLC_PACKED {

    uint16_t control_flags;        /* +0: Bit 8: ENABLED, Bit 9: ROLE_SLAVE (0x0200), Bit 0..7: PORT_NUM */

    uint32_t baud_rate;            /* +1..+2: Tốc độ Baud (uint32 Big-Endian) */

    uint16_t parity;               /* +3: 0 = None, 1 = Even, 2 = Odd */

    uint16_t framing;              /* +4: High Byte: data_bits (7, 8), Low Byte: stop_bits (1, 2) */

    uint16_t response_timeout_ms;  /* +5: Thời gian chờ phản hồi tối đa (Master) */

    uint16_t inter_frame_delay_ms; /* +6: Thời gian giãn cách giải phóng bus */

    uint16_t retry_count;          /* +7: Số lần phát lại khi timeout (Master) */

    char     port_name[12];        /* +8..+13: 12 bytes ASCII packed string null-padded */

    uint16_t port_role;            /* +14: 0 = Master, 1 = Slave */

    uint16_t slave_id;             /* +15: Slave ID (1..247) */

} SPLC_ModbusPortConfigRecord_v2_t;



#pragma pack(pop)

```



---



### 3.18. Đặc Tả Bản Đồ Địa Chỉ Bộ Nhớ Modbus Slave Cố Định (SPLC-SPEC-SLAVE-001)



Nhằm phục vụ hệ thống SCADA, DCS hoặc màn hình HMI bên ngoài đọc/ghi tham số an toàn với hiệu năng cao nhất, hệ thống áp dụng **Bản Đồ Địa Chỉ Bộ Nhớ Cố Định (Industrial Fixed Memory Map, SPLC-SPEC-SLAVE-001)** được cấu hình sẵn từ nhà máy:

* **Truy xuất trực tiếp $O(1)$ vào RAM:** Không yêu cầu nạp bảng ánh xạ trung gian tại `0x1500` (được giải phóng/dự phòng), triệt tiêu hoàn toàn độ trễ tra cứu và tiết kiệm tài nguyên vi điều khiển.

* **Hỗ trợ truy cập kép (Dual-Access):** Cho phép SCADA truy xuất đồng thời cấp Bit (Coils 0xxxx qua FC 01/05/15, Discrete Inputs 1xxxx qua FC 02) và cấp Word (Holding Registers 4xxxx qua FC 03/06/16).

* **Bản đồ địa chỉ đầy đủ:** Xem chi tiết tại [`docs-portal/vi/tools/rs485-and-scada-slave.md`](file:///g:/HoaNV/Projects/SimplePLC/docs-portal/vi/tools/rs485-and-scada-slave.md).



#### Cơ chế Bảo vệ Vùng nhớ 3 Cấp độ & Ranh giới Phân vùng (Boundary Protection):

1. **Tier 1 - Vùng Cấm Tuyệt Đối (Restricted System Area):** Tuyệt đối cô lập SCADA với vùng nạp rule (`0x9000`), lệnh chốt Flash COMMIT (`0xA000`), và cấu hình Wi-Fi/MQTT. Mọi yêu cầu ghi/đọc ngoài bản đồ hợp lệ đều bị phản hồi **Modbus Exception 0x02 (Illegal Data Address)**.

2. **Tier 2 - Vùng Cấm Ghi (Read-Only):** Ngõ vào số gom `DI_WORD`, ngõ vào tương tự `AI0..AI3`, chẩn đoán `SYS_DIAG`, và các chân ngõ vào số vật lý `DI0..DI15`. Khóa cứng quyền `ReadOnly`. Nếu SCADA gửi lệnh ghi FC05/FC06/FC15/FC16, bộ điều khiển lập tức từ chối và phản hồi **Modbus Exception 0x03 (Illegal Data Value / Access Denied)**.

3. **Tier 3 - Vùng Cho Phép Can Thiệp (Read/Write Safe Area):** Ngõ ra Relay (`DO_WORD`, `DO0..DO15`), cờ logic (`VFLAG_DWORD`, `VFLAG0..VFLAG31`), thanh ghi số (`VREG0..VREG31`), thanh ghi lưu giữ không mất điện (`VREG_R0..VREG_R31`), và bộ đếm (`COUNTER0..COUNTER7`). Cho phép đọc và ghi dữ liệu an toàn.

4. **Cross-Boundary Protection:** Nghiêm cấm mọi truy vấn Modbus đọc/ghi trải dài chéo qua 2 phân vùng chức năng khác nhau. Mọi vi phạm đều bị phản hồi **Modbus Exception 0x02 (Illegal Data Address)**.

---

### 3.19. Phân Hệ DTU Gateway & Cổng Chuyển Tiếp Dữ Liệu (0x1600..0x16BF, SPLC-SPEC-DTU-001)

Nhằm phục vụ truyền thông cổng nối tiếp công nghiệp (Serial-to-Cloud / Serial-to-Ethernet Converter), MCU hỗ trợ phân hệ **DTU Gateway (Data Transfer Unit)** với khả năng kết nối 2 chiều giữa bus nối tiếp RS-485 (#1..#4) và các kênh mạng thượng tầng (MQTT, HTTP REST, TCP Socket Client, TCP Socket Server).

Tài liệu đặc tả chi tiết giao diện kỹ thuật chuyên sâu: [`docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md).

#### 3.19.1. Phân Bổ Bản Đồ Vùng Nhớ DTU Wire (192 Holding Registers = 384 Bytes)
* **`0x1600..0x163F`** (64 regs = 128 Bytes): Cấu hình REST API HTTP Client (`SPLC_DtuHttpConfig_t`, FC03/FC16, RW).
* **`0x1640..0x167F`** (64 regs = 128 Bytes): Cấu hình TCP Socket Client / Server (`SPLC_DtuTcpConfig_t`, FC03/FC16, RW).
* **`0x1680..0x16BF`** (64 regs = 128 Bytes): Cấu hình Định tuyến Cổng, Delimiter Timeout $t_{3.5}$ & Payload Mode (`SPLC_DtuRoutingConfig_t`, FC03/FC16, RW).

#### 3.19.2. `SPLC_DtuHttpConfig_t` (0x1600, 64 thanh ghi = 128 Bytes)
```c
typedef struct SPLC_PACKED {
    uint16_t http_control;          /* +0: Bit 0=Enabled, Bit 1..2=Method (1=POST, 2=PUT) */
    uint16_t timeout_sec;           /* +1: Request Timeout in seconds (mặc định 10s) */
    uint16_t periodic_interval_sec; /* +2: Chu kỳ gửi định kỳ khi trigger_mode = 1 (mặc định 5s) */
    uint16_t trigger_mode;          /* +3: 0 = OnDataReceived (Event-Driven), 1 = Periodic (Cyclic) */
    char     url[64];               /* +4..35: REST API Endpoint URL (64 bytes ASCII, null-terminated) */
    char     custom_headers[56];    /* +36..63: Headers HTTP (56 bytes ASCII, e.g. "Authorization: Bearer ...") */
} SPLC_DtuHttpConfig_t;
```
* **Bitmask `http_control`**:
  * Bit 0 (`0x0001`): `1` = DTU HTTP Enabled, `0` = Disabled.
  * Bit 1..2 (`0x0006`): `1` = HTTP POST (`SPLC_DTU_HTTP_METHOD_POST`), `2` = HTTP PUT (`SPLC_DTU_HTTP_METHOD_PUT`).
* **`trigger_mode` (+3)**:
  * `0` (`OnDataReceived`): Kích hoạt gửi HTTP Request ngay khi nhận được khung ký tự RS-485 từ cảm biến / thiết bị trường (Event-Driven). Trường `periodic_interval_sec` bị vô hiệu hóa trên UI và runtime.
  * `1` (`Periodic`): Gửi dữ liệu định kỳ mỗi `periodic_interval_sec` giây (Cyclic).

#### 3.19.3. `SPLC_DtuTcpConfig_t` (0x1640, 64 thanh ghi = 128 Bytes)
```c
typedef struct SPLC_PACKED {
    uint16_t tcp_control;                     /* +0: Bit 0=Enabled, Bit 1=SocketMode (0=Client, 1=Server) */
    uint16_t remote_port;                     /* +1: Remote Port (khi SocketMode = Client) */
    uint16_t local_port;                      /* +2: Local Port (khi SocketMode = Server) */
    uint16_t reconnect_delay_sec;             /* +3: Thời gian thử lại kết nối socket khi ngắt (s) */
    uint16_t heartbeat_interval_sec;          /* +4: Chu kỳ gửi heartbeat giữ phiên PING (s) */
    uint16_t registration_type;               /* +5: 0=None, 1=OnConnect, 2=PrependToEveryPacket */
    uint16_t reserved[2];                     /* +6..7: Reserved (4 bytes) */
    char     remote_host[64];                 /* +8..39: Host/IP Server (64 bytes ASCII) */
    char     heartbeat_payload[16];           /* +40..47: Chuỗi ký tự Heartbeat (16 bytes ASCII, mặc định "PING") */
    char     registration_payload[32];        /* +48..63: Chuỗi gói tin báo danh (32 bytes ASCII, e.g. "ID:STATION_01") */
} SPLC_DtuTcpConfig_t;
```
* **Bitmask `tcp_control`**:
  * Bit 0 (`0x0001`): `1` = DTU TCP Enabled, `0` = Disabled.
  * Bit 1 (`0x0002`): `0` = TCP Client (`SPLC_DTU_TCP_SOCKET_CLIENT`), `1` = TCP Server (`SPLC_DTU_TCP_SOCKET_SERVER`).
* **`registration_type` (+5)**:
  * `0` (`None`): Không gửi gói tin báo danh kết nối.
  * `1` (`OnConnect`): Gửi gói tin `registration_payload` một lần duy nhất ngay sau khi bắt tay TCP 3 bước thành công.
  * `2` (`PrependToEveryPacket`): Tự động chèn tiền tố `registration_payload` vào trước mỗi frame dữ liệu RS-485 chuyển tiếp lên mạng.

#### 3.19.4. `SPLC_DtuRoutingConfig_t` (0x1680, 64 thanh ghi = 128 Bytes)
```c
typedef struct SPLC_PACKED {
    uint16_t routing_control;                 /* +0: Bit 0=Enabled, Bit 1..3=SerialMode, Bit 4..7=UplinkMode, Bit 8..15=PortIndex */
    uint16_t frame_timeout_delay_ms;          /* +1: Ngắt phân khung UART DMA t3.5 (ms, 5..500 ms, mặc định 20ms) */
    uint16_t max_packet_size;                 /* +2: Kích thước tối đa bộ đệm gói tin (bytes, 512..2048) */
    uint16_t payload_meta;                    /* +3: Low Byte = payload_mode, High Byte = payload_flags */
    uint16_t http_busy_tag;                   /* +4: Chỉ số Tag Busy của HTTP Client (0xFFFF = không dùng) */
    uint16_t http_done_tag;                   /* +5: Chỉ số Tag Done của HTTP Client (0xFFFF = không dùng) */
    uint16_t http_error_tag;                  /* +6: Chỉ số Tag Error của HTTP Client (0xFFFF = không dùng) */
    uint16_t tcp_done_tag;                    /* +7: Chỉ số Tag Done của TCP Client (0xFFFF = không dùng) */
    uint16_t tcp_error_tag;                   /* +8: Chỉ số Tag Error của TCP Client (0xFFFF = không dùng) */
    uint16_t http_trig_tag;                   /* +9: Chỉ số Tag kích hoạt Event HTTP Client (0xFFFF = không dùng) */
    uint16_t http_status_tag;                 /* +10: Chỉ số Tag mã trạng thái HTTP StatusCode (0xFFFF = không dùng) */
    uint16_t tcp_send_tag;                    /* +11: Chỉ số Tag kích hoạt gửi TCP Client (0xFFFF = không dùng) */
    uint16_t tcp_connected_tag;               /* +12: Chỉ số Tag trạng thái kết nối TCP Conn (0xFFFF = không dùng) */
    uint16_t reserved[51];                    /* +13..63: Reserved (102 bytes) */
} SPLC_DtuRoutingConfig_t;
```
* **Bitmask `routing_control`**:
  * Bit 0 (`0x0001`): `1` = DTU Routing Enabled, `0` = Disabled.
  * Bit 1..3 (`0x000E`): `SerialMode`: `0` = Transference (`SPLC_DTU_SERIAL_TRANSFERENCE`), `1` = Modbus Master (`SPLC_DTU_SERIAL_MODBUS_MASTER`), `2` = Modbus Slave (`SPLC_DTU_SERIAL_MODBUS_SLAVE`).
  * Bit 4..7 (`0x00F0`): `UplinkMode`: `0` = None, `1` = MQTT Client, `2` = HTTP REST Client, `3` = TCP Socket Client, `4` = TCP Socket Server.
  * Bit 8..15 (`0xFF00`): `PortIndex`: Chỉ số cổng RS-485 vật lý (`0` = Port 1, `1` = Port 2...).

* **Định nghĩa Trường `payload_meta` (+3)**:
  * **Low Byte (Bits 0..7) - `payload_mode`**:
    * `0` (`SPLC_DTU_PAYLOAD_STANDARD`): Chuẩn hóa IEC JSON (Tự động đóng gói: device_id, timestamp, port, seq, payload).
    * `1` (`SPLC_DTU_PAYLOAD_CUSTOM`): Custom Payload Template (Nạp từ SynaptiX Studio hoặc Flash, hỗ trợ thế chỗ thẻ placeholder `$DEVICE_ID$`, `$TIMESTAMP$`, `$HEX_PAYLOAD$`).
    * `2` (`SPLC_DTU_PAYLOAD_RAW`): Raw Passthrough (Truyền dòng byte thô nguyên bản không qua đóng gói JSON, triệt tiêu 100% chi phí xử lý chuỗi trên MCU).
  * **High Byte (Bits 8..15) - `payload_flags`** (Chỉ áp dụng khi `payload_mode == 0`):
    * Bit 8 (`0x01`): `INCLUDE_DEVICE_ID` — Kèm trường `"device_id": "..."`
    * Bit 9 (`0x02`): `INCLUDE_TIMESTAMP` — Kèm trường `"timestamp": "YYYY-MM-DDTHH:mm:ssZ"`
    * Bit 10 (`0x04`): `INCLUDE_PORT` — Kèm trường `"port": 1`
    * Bit 11 (`0x08`): `INCLUDE_SEQUENCE` — Kèm trường `"seq": 1042`
    * Bit 12 (`0x10`): `INCLUDE_HEX_STREAM` — Kèm trường `"hex": "48454C4C4F..."`
    * Bit 13 (`0x20`): `INCLUDE_PAYLOAD_LEN` — Kèm trường `"len": 18`
    * Bit 14..15: Dự phòng (`0`).

#### 3.19.5. Cơ Chế Bắt Khung Ký Tự UART DMA IDLE Line ($t_{3.5}$)
Để loại bỏ hoàn toàn tải CPU (Zero CPU Overhead), firmware MCU kết hợp Circular DMA với ngắt rảnh dòng **UART IDLE Line**:
1. Nhận dữ liệu nối tiếp trực tiếp vào Ring Buffer thông qua DMA.
2. Khi phát hiện khoảng lặng không có byte mới (IDLE Line), ngắt phần cứng khởi động Hardware Timer đếm lùi `frame_timeout_delay_ms` (mặc định $20\text{ms}$).
3. Khi hết thời gian $t_{3.5}$, đóng khung và chuyển giao sang bộ định dạng dữ liệu (Payload Formatter) để phát lên Uplink.



---



## 4. Phân bổ `TagIndex` Remote I/O V1 (124 Active Tags)



Địa chỉ thanh ghi Modbus của mỗi Tag được ánh xạ cố định theo công thức bất biến:

`Modbus Address = 0x0900 + (TagIndex * 2)`



```text

TagIndex    Ký hiệu Tag     Số lượng   Loại Tag                  Địa chỉ Modbus     Quyền truy cập

--------------------------------------------------------------------------------------------------

0   .. 7    DI0 .. DI7      8          DiscreteInput (DI)        0x0900 .. 0x090F   Read-Only vật lý

8   .. 15   DO0 .. DO7      8          DiscreteOutput (DO)       0x0910 .. 0x091F   Chỉ ghi trong DIAG

16  .. 19   AI0 .. AI3      4          AnalogInput (AI)          0x0920 .. 0x0927   Read-Only vật lý

20  .. 51   VFLAG0 .. 31    32         VirtualFlag (VFLAG)       0x0928 .. 0x0967   Chỉ ghi trong DIAG

52  .. 83   VREG0 .. 31     32         VirtualRegister (VREG)    0x0968 .. 0x09A7   Chỉ ghi trong DIAG

84  .. 115  VREG_R0 .. 31   32         VREG_RETAIN (Flash)       0x09A8 .. 0x09E7   Chỉ ghi trong DIAG

116 .. 123  COUNTER0 .. 7   8          Counter (Bộ đếm)          0x09E8 .. 0x09F7   Chỉ ghi trong DIAG

124 .. 127  RESERVED        4          Dự phòng                  0x09F8 .. 0x09FF   Khóa truy cập

--------------------------------------------------------------------------------------------------

TỔNG HOẠT ĐỘNG: 124 Tags (248 thanh ghi) | DUNG LƯỢNG KHUNG WIRE: 128 Tags (256 thanh ghi)

```



### 4.2. Chuẩn Hóa Kiểu Dữ Liệu IEC 61131-3 & Cấu Trúc Tag Store 32-bit (`SPLC_TagValue_t`)



Kể từ Platform Release V2.0 (v2.6.0), toàn bộ các biến trong Tag Store (`0x0900..0x09FF`) được chuẩn hóa theo chuẩn quốc tế IEC 61131-3:



```c

/* Định nghĩa kiểu dữ liệu theo chuẩn IEC 61131-3 */

typedef enum {

    SPLC_DATA_TYPE_BOOL   = 1, /* IEC 61131-3 BOOL: 1-bit logic (0 hoặc 1) */

    SPLC_DATA_TYPE_INT32  = 2, /* IEC 61131-3 DINT: Số nguyên có dấu bù hai 32-bit */

    SPLC_DATA_TYPE_REAL   = 3  /* IEC 61131-3 REAL: Số thực dấu phẩy động 32-bit IEEE-754 */

} SPLC_TagDataType_t;



/* Cấu trúc hợp nhất 32-bit đại diện cho một Tag trong bộ nhớ MCU */

typedef union SPLC_PACKED {

    int32_t  as_int32;         /* Truy cập dạng số nguyên có dấu 32-bit (DINT) */

    int32_t  as_dint;          /* Tên chuẩn IEC 61131-3 */

    float    as_real;          /* Truy cập dạng số thực dấu phẩy động IEEE-754 32-bit (REAL) */

    uint32_t as_raw32;         /* Truy cập dạng raw 32-bit không dấu */

    struct {

        uint16_t high_word;    /* Thanh ghi Modbus địa chỉ thấp (Offset 0) - Big-Endian */

        uint16_t low_word;     /* Thanh ghi Modbus địa chỉ cao (Offset 1) */

    } words;

} SPLC_TagValue_t;

```



#### Quy Tắc Phân Bổ Kiểu Dữ Liệu:

1. **`BOOL` (1-bit logic)**:

   - Áp dụng bất biến cho: `DI0..DI7`, `DO0..DO7`, `VFLAG0..VFLAG31`.

   - Lưu trữ trong Tag Store dưới dạng `0` hoặc `1`. Cố định, người dùng không thể đổi kiểu.

2. **`DINT` / `INT32` (32-bit Signed Integer)**:

   - Áp dụng cho: `COUNTER0..COUNTER7` (bộ đếm), `AI` (chế độ ADC raw 0..4095), `VREG` (số nguyên), `VREG_RETAIN` (số nguyên), `ModbusHolding`.

   - Trực tiếp chuyển thành số nguyên hai bù mà không cần qua bất kỳ hệ số nhân ảo nào.

3. **`REAL` / `Float32` (32-bit Floating Point IEEE-754)**:

   - Áp dụng cho: `AI` (khi gán đo lường nhiệt độ, áp suất, lưu lượng...), `VREG` (biến tính toán dấu phẩy động), `VREG_RETAIN` (ngưỡng setpoint thực), `ModbusHolding`.

   - **Giao thức đường truyền**: Giá trị được truyền trực tiếp dạng nhị phân 32-bit IEEE-754 qua 2 thanh ghi Modbus liên tiếp (High Word trước, Low Word sau). **Tuyệt đối không nhân chia $10^{dec}$ tạm bợ**.



### 4.3. Bảng Khai Báo Kiểu Dữ Liệu Tag (Tag DataType Registry: `0x0080..0x00BF`)



Nhằm giúp MCU nhận biết chính xác kiểu dữ liệu của từng Tag (đặc biệt khi xuất bản MQTT viễn trắc JSON `{val}` hoặc giải mã đọc Modbus Master ghi vào Tag Store), Contract V2.0 quy định phân vùng **Tag DataType Registry** gồm 64 thanh ghi Modbus (128 bytes):



* **Địa chỉ:** `0x0080 .. 0x00BF` (64 holding registers = 128 bytes, FC03/FC16 Read/Write).

* **Định dạng mảng:** `uint8_t tag_data_types[128];` trong đó mỗi byte biểu diễn kiểu dữ liệu của một Tag theo enum `SPLC_TagDataType_t` (`1 = BOOL`, `2 = INT32`, `3 = REAL`).

* **Quy tắc đóng gói thanh ghi (Big-Endian):**

  * Thanh ghi $\text{Reg}_k = 0\text{x}0080 + k$ ($0 \le k \le 63$):

    * **High Byte (Bits 15..8):** Kiểu dữ liệu của $\text{Tag } 2k$.

    * **Low Byte (Bits 7..0):** Kiểu dữ liệu của $\text{Tag } 2k + 1$.

* **Quy trình hoạt động:**

  1. Khi nạp cấu hình (Deploy), Host Studio ghi mảng kiểu dữ liệu này xuống `0x0080`.

  2. MCU lưu mảng `tag_data_types` vào RAM/NVS.

  3. Khi xử lý **MQTT Telemetry** (`0x2000`): MCU tra cứu `tag_data_types[tag_idx]`:

     * Nếu là `SPLC_DATA_TYPE_REAL` (`3`): format số thực `snprintf(buf, len, "%.4g", tags[tag_idx].as_real);`.

     * Nếu là `SPLC_DATA_TYPE_INT32` (`2`): format số nguyên `snprintf(buf, len, "%ld", (long)tags[tag_idx].as_int32);`.

     * Nếu là `SPLC_DATA_TYPE_BOOL` (`1`): format `0` hoặc `1` `snprintf(buf, len, "%d", tags[tag_idx].as_int32 ? 1 : 0);`.

  4. Trong **Rule Engine** (`0x0100` / `0x9010`): Rule Engine độc lập kiểm tra cờ `flags & 0x01` (`SPLC_RULE_FLAG_FLOAT_DATA`) của từng Rule:

     * Nếu `flags & 0x01`: Ép kiểu `as_real` và so sánh dấu phẩy động IEEE-754 với epsilon $10^{-5}$.

     * Nếu `flags == 0`: So sánh số nguyên `as_int32`.



---



## 5. Quy trình Bắt tay Khám phá Tự mô tả (Self-Describing Handshake)



Khi SimplePLC Studio kết nối vào cổng COM của MCU:



```text

Host (Studio)                                    MCU Firmware

     │                                                │

     ├─ 1. FC03 Đọc 0x0000 (10 regs) ────────────────>│ Trả về DeviceDescriptor:

     │                                                │ ProtocolVersion = 2, RuleFormatVersion = 7

     │                                                │

     ├─ 2. FC03 Đọc 0x0020 (10 regs) ────────────────>│ Trả về DeviceResourceInfo:

     │                                                │ WireProfile = 2, ActiveTags = 124, 8DI/8DO...

     │                                                │

     ├─ 3. FC03 Đọc 0x0A08 (2 regs) ─────────────────>│ Trả về HardwareCapabilities (32-bit):

     │                                                │ Bitmask: BASE_LOGIC | RETENTIVE | RTC | ETHERNET | MODBUS_MASTER | ...

     │                                                │

     ├─ 3b. FC03 Đọc 0x0A0A (1 reg) ─────────────────>│ Trả về RS-485 Physical Port Count (uint16):

     │                                                │ Giá trị: 0, 1, 2, hoặc 4 (Nếu timeout/exc02: fallback = 2)

     │                                                │

     ├─ [Studio kiểm tra WireProfile == 2, Caps & Ports]:

     │  - Sinh động TagCatalog (124 tags)             │

     │  - Tự động đồng bộ số cổng RS-485 vật lý: khóa/mờ cổng không tồn tại, cập nhật ComboBox

     │  - Nhận diện năng lực MQTT PUB/SUB, RTC, NVRAM, Wi-Fi ST67

     │  - Mở khóa phân hệ Chẩn đoán (0x0A20)          │

     │  - Mở khóa phân hệ Function Block (0x0B00)     │

     │                                                │

     ├─ 4a. FC03 Đọc 0x0810..0x0813 (4 regs) ────────>│ Đọc trạng thái RTC (Giờ hiện tại, HW_PRESENT, BATTERY_LOW, SYNCED)

     │                                                │ Studio chỉ Read-Only để hiển thị giờ thực tế lên thanh trạng thái.

     │                                                │ (Tuyệt đối KHÔNG tự ý ghi đè giờ PC xuống MCU khi vừa kết nối).

     │                                                │

     ├─ 4b. [Kỹ sư kích hoạt] FC16 Ghi 0x0810..0x0813>│ Chỉ ghi khi Kỹ sư mở hộp thoại Sync RTC & chọn Múi giờ:

     │     [EpochUtcSeconds, TzOffset, StatusFlags]   │ Studio BẢO TOÀN cờ HW_PRESENT & BATTERY_LOW, bật SYNCED=1

     │                                                │

     └─ 5. Bắt đầu chu kỳ quét viễn trắc (100ms) ────>│ MCU phản hồi Health (0x0800) & Tags (0x0900)

```



---



## 6. Cơ chế An toàn Chẩn đoán & Watchdog Lease Failsafe



### 6.1. Phân quyền Loại trừ Lẫn nhau (Mutual Exclusion)

* Khi `DIAG_STATE == ENGINE_RUNNING (1)`: Rule Engine có toàn quyền trên vùng nhớ Tag Store `0x0900..0x09FF`. Mọi frame FC16 cố tình ghi vào vùng này bị MCU **từ chối ngay lập tức với Modbus Exception `0x02 (Illegal Data Address)`**.

* Khi Host gửi `CMD_ENTER_DIAG (1)`: MCU chuyển sang `DIAG_CONTROL (2)`, Rule Engine tạm dừng logic tại scan boundary kế tiếp, nhường quyền ghi cho Host.



### 6.2. Vòng đời Watchdog Lease & Failsafe DO

* Mỗi lệnh `HEARTBEAT (2)` từ Host gia hạn bộ đếm `lease_remaining_ms = 3000`.

* Định kỳ 10ms, MCU giảm `lease_remaining_ms -= 10`.

* **Sự cố mất kết nối**: Nếu sau 3000ms Host không gửi nhịp tim (do rút cáp, đơ máy):

  1. MCU lập tức chuyển `DIAG_STATE = ENGINE_RUNNING (1)`.

  2. Bật mã lỗi `DIAG_ERROR_CODE = LEASE_EXPIRED (2)`.

  3. **Tự động đưa toàn bộ các ngõ ra DO vật lý (`DO0..DO(do_count-1)` bắt đầu từ chỉ số `DoBase = di_count`) về 0 an toàn** nhằm ngăn chặn tai nạn kẹt cơ cấu chấp hành.



---



## 7. Đánh giá Thuật toán Time Window RTC



MCU tính toán giờ địa phương danh định `HHmm` trong chu kỳ quét 10ms:



```text

local_epoch = epoch_utc_s + (tz_offset_min * 60)

seconds_of_day = local_epoch % 86400

current_hhmm = (floor(seconds_of_day / 3600) * 100) + floor((seconds_of_day % 3600) / 60)

```



* **Khung giờ trong ngày (`Lo <= Hi`, ví dụ 07:00..17:00 → `700..1700`):**

  - Điều kiện đúng: `700 <= current_hhmm <= 1700`.

* **Khung giờ qua nửa đêm (`Lo > Hi`, ví dụ 18:00..06:00 sáng hôm sau → `1800..600`):**

  - Điều kiện đúng: `current_hhmm >= 1800 || current_hhmm <= 600`.

* **Điểm thời gian chính xác (`Op == EQ`, `Lo == Hi`, ví dụ đúng 08:30 → `830`):**

  Chỉ kích hoạt tại sườn lên chuyển phút (minute edge transition), không lặp lại trong suốt 60 giây của phút đó.



---



## 8. Đối chiếu Golden Vectors V2.0 Chuẩn



Mọi triển khai firmware phải so khớp chính xác từng byte frame Modbus RTU với [`tests/SimplePLC.Protocol.Tests/GoldenVectors/golden_vectors_v2_0.json`](file:///g:/HoaNV/Projects/SimplePLC/tests/SimplePLC.Protocol.Tests/GoldenVectors/golden_vectors_v2_0.json):



1. **`GV-001` (DeviceDescriptor)**: FC03 tại `0x0000` (10 regs) → `ProtocolVersion=2`, `RuleFormatVersion=7`.

2. **`GV-002` (DeviceResourceInfo)**: FC03 tại `0x0020` (10 regs) → `WireProfile=2`, `MaxRules=100`, `ActiveTags=124`.

3. **`GV-003` (DeviceHealth)**: FC03 tại `0x0800` (10 regs) → `scan_time_ms=10ms`.

4. **`GV-004` (RTC Clock)**: FC03 tại `0x0810` (4 regs) → Epoch UTC, Timezone Offset +420, Flags=3.

5. **`GV-005` (Diagnostic Block)**: FC03 tại `0x0A20` (5 regs) → `CMD=2`, `STATE=2`, `FLAGS=2`, `LEASE=3000ms`.

6. **`GV-006` (FB Timer 0)**: FC03 tại `0x0B00` (8 regs) → TON, `PT=5000ms`, `ET=2500ms`, `IN=1`, `RUNNING=1`.

7. **`GV-007` (FB Counter 0)**: FC03 tại `0x0B40` (8 regs) → CTU, `PV=10`, `CV=4`, `RetainTag=84`, `CU=1`.

8. **`GV-008` (Time Window Rule)**: 32-byte binary payload cho khung giờ 07:00..17:00 → CRC-16 payload `0xAB68`.

9. **`GV-009` (Diag Heartbeat Write)**: FC06 tại `0x0A20` ghi giá trị `2` → Frame: `01 06 0A 20 00 02 0A 19`.

10. **`GV-010` (Commit Command)**: FC06 tại `0xA000` ghi giá trị `0xA5A5` → Frame: `01 06 A0 00 A5 A5 10 E1`.



---



## 9. Bảng Kiểm Tra Tuân Thủ Toàn Diện (Conformance Checklist CHKL-01 .. CHKL-24)



Trước khi xuất xưởng firmware hoặc tích hợp cùng SimplePLC Studio, firmware MCU bắt buộc phải vượt qua 100% các tiêu chí sau:



- [ ] **CHKL-01: Header Compilation**: Biên dịch firmware với [`simpleplc_protocol_v2_0.h`](file:///g:/HoaNV/Projects/SimplePLC/src/SimplePLC.Protocol/Firmware/simpleplc_protocol_v2_0.h) không có cảnh báo padding hoặc alignment trên trình biên dịch GCC / Clang / Keil ARMCC.

- [ ] **CHKL-02: Device Descriptor Check**: Đọc `0x0000` (10 regs) trả về đúng Device Class hợp lệ (`1` = Remote I/O, `2` = Datalogger, `3` = Gateway, `4` = Controller, `5` = DTU Gateway), `ProtocolVersion=2`, `RuleFormatVersion=7`. Khi `device_class == 5` (DTU), `device_variant` phải là `1` (`SPLC_DTU_VARIANT_RS485_NET`).

- [ ] **CHKL-03: Device Resource Info Check**: Đọc `0x0020` (10 regs) trả về đúng `WireProfile=2`, `MaxRules` và `ActiveTags` khớp với cấu hình profile thiết bị.

- [ ] **CHKL-04: Deterministic Scan Time**: Đọc `0x0800` (10 regs) trường `scan_time_ms` nằm quanh 10 ms danh định (tuyệt đối không phải microsecond).

- [ ] **CHKL-05: Real-Time Clock Sync**: Ghi timestamp UTC và múi giờ vào `0x0810..0x0813` bằng FC16 → MCU cập nhật đúng giờ và tính toán chính xác `current_hhmm`.

- [ ] **CHKL-06: Time Window Cross-Midnight**: Nạp rule kích hoạt từ 22:00 (2200) đến 04:00 (400) → Rule kích hoạt chính xác lúc 23:00 và 02:00, không kích hoạt lúc 12:00.

- [ ] **CHKL-07: Remote IO 124 Tags**: Đọc toàn bộ 248 thanh ghi từ `0x0900` không bị Exception `0x02`.

- [ ] **CHKL-08: Tag Store Mutual Exclusion**: Ghi vào `0x0910` (DO) khi `DIAG_STATE == ENGINE_RUNNING` → MCU từ chối với Modbus Exception `0x02`.

- [ ] **CHKL-09: Diagnostic Override Lease**: Ghi `ENTER_DIAG (1)` vào `0x0A20` → Ghi đè thành công `DO0=1`. Dừng gửi heartbeat → Sau 3000ms MCU tự động đưa `DO0=0` và chuyển về `ENGINE_RUNNING`.

- [ ] **CHKL-10: IEC 61131-3 FB Subsystem**: Đọc `0x0B00` (Timers) và `0x0B40` (Counters) trả về đúng cấu trúc 8 thanh ghi mỗi khối.

- [ ] **CHKL-11: Atomic Staging & CRC Verification**: Nạp payload với CRC giả mạo → MCU từ chối commit tại `0xA000`, giữ nguyên bảng logic đang chạy.

- [ ] **CHKL-12: Non-Volatile Flash Retain**: Ghi giá trị vào `VREG_RETAIN0` (0x09A8) → Reset nguồn MCU → Khởi động lại đọc đúng giá trị đã ghi.

- [ ] **CHKL-13: Retain Dirty Protection**: Thay đổi retain trong chế độ Diag → Gửi `EXIT_DIAG` → MCU từ chối với lỗi `RETAIN_DIRTY (5)` cho đến khi gọi `COMMIT_RETAIN`.

- [ ] **CHKL-14: Hardware Capabilities (0x0A08)**: MCU phản hồi 32-bit tại `0x0A08..0x0A09` theo bitmask `SPLC_HardwareCapabilities_t`. Khi build có MQTT (`MQTT=1`), BẮT BUỘC bật cờ `SPLC_CAP_MQTT_PUB (0x0010)` và `SPLC_CAP_MQTT_SUB (0x0020)`. Nếu không có, App sẽ từ chối nạp an toàn (Fail-Fast).

- [ ] **CHKL-15: MQTT IIoT Gateway & Telemetry Wire Conformance**: Đọc/ghi cấu hình Broker tại `0x2E00` (96 regs) và Telemetry Blocks tại `0x2000..0x29FF` (8 blocks $\times$ 320 regs, mẫu 512 bytes = 256 regs) bằng FC03/FC16 đúng byte-exact; thanh ghi `+15` là `reserved_header` (luôn ghi/đọc `0x0000`); phản hồi trạng thái Live Broker tại `0x2DD4..0x2E5F`.

- [ ] **CHKL-16: IEC 61131-3 Data Types Conformance**: Toàn bộ giá trị 32-bit tại `0x0900..0x09FF` tuân thủ union `SPLC_TagValue_t`. Các kênh số thực `REAL` (`AI`, `VREG`, `VREG_RETAIN`) lưu nhị phân chuẩn IEEE-754 Single Precision (High Word trước, Low Word sau), tuyệt đối không nhân chia $10^{dec}$; bộ phân giải JSON MQTT tự động format số thực `float` hay số nguyên `int` theo kiểu dữ liệu tự nhiên của Tag.

- [ ] **CHKL-17: MQTT Inbound Subscribe Conformance (0x2A00..0x2DFF)**: 8 blocks $\times$ 128 regs = 1024 regs. Lắng nghe bản tin JSON tối đa 480 B, giải mã 4 key-value (mỗi key 32 chars ASCII) vào buffer RTOS Queue và cập nhật vào `g_tag_store` tại đầu chu kỳ quét 10ms. Tự động đưa chân tín hiệu về giá trị mặc định khi quá `failsafe_timeout_ms`.

- [ ] **CHKL-18: MQTT TLS/SSL Certificate Staging & Global Commit Conformance (0x2E80..0x2EE5)**: Hỗ trợ nạp phân đoạn chứng chỉ số X.509 Root CA theo khối struct chuẩn 128 bytes (64 thanh ghi Modbus `SPLC_CertChunk_t`) qua Staging Buffer `0x2E80..0x2EBF`. Phản hồi ACK `0x2EC0` chỉ số khối nhận thành công; kiểm tra CRC-16 của từng khối; chốt lưu Flash vĩnh viễn và nạp vào TLS stack khi nhận lệnh Atomic Commit `0x2EC2` với giá trị `0xA5A5`. Hỗ trợ chốt toàn bộ cấu hình MQTT (Broker, Will, 8 Pub, 8 Sub) tại Global Commit `0x2EE0 = 0xA5A5`, kiểm tra độ dài xấu nhất (worst-case $\le 512$ B) và phản hồi trạng thái tại `0x2EE1..0x2EE2`.

- [ ] **CHKL-19: Modbus Master RTU Sensor Poller Conformance (0x1000..0x10FF)**: Hỗ trợ nạp cấu hình 4 kênh Modbus Master tại `0x1000..0x10FF` (256 regs, SPLC-SPEC-MBM-001). Thực thi polling không nghẽn (Non-blocking RTOS Task), xác thực CRC-16 của frame phản hồi, phân giải 4 chuẩn Endianness (ABCD, CDAB, BADC, DCBA), cập nhật nguyên tử vào `g_tag_store` tại ranh giới chu kỳ quét 10ms.

- [ ] **CHKL-20: Pulse Output & Hardware Actuator (0x1200..0x12FF)**: Hỗ trợ nạp cấu hình tối đa 8 khối `PULSE_OUT` (DO, PWM, PTO, Bus Addressable) điều khiển chân ngõ ra số phần cứng DO0..DO7 theo chuẩn ICD SPLC-SPEC-PULSE-003 (tương thích DIRECT_WRITE).

- [ ] **CHKL-21: ST67 Wi-Fi Capabilities & Wire Conformance (0x1300..0x13FF)**: Hỗ trợ phân hệ Wi-Fi ST67 (SPLC-SPEC-WIFI-004-ICD). Khi MCU có chip ST67, BẮT BUỘC bật cờ `SPLC_CAP_WIFI (0x0200)` tại `0x0A08`. Thực thi quét sóng (START_SCAN `0x0001`) và kết nối mạng (CONNECT `0x0002`) qua FreeRTOS Worker Task nền không làm nghẽn (non-blocking) chu kỳ quét 10ms của PLC; nạp danh sách tối đa 8 AP lân cận vào `0x1350`; phản hồi đúng trạng thái `GOT_IP (3)` và IP thực tế tại `0x133C`. Tự động lưu SSID/Password vào Flash/NVS để tự kết nối lại sau khi mất nguồn.

- [ ] **CHKL-22: RS-485 Physical Port Count & Multi-Port Config Conformance (0x0A0A & 0x1400..0x143F)**: MCU phản hồi đúng số lượng cổng RS-485 vật lý tại thanh ghi `0x0A0A` (uint16, giá trị `0`, `1`, `2`, hoặc `4`). Hỗ trợ cấu hình đa cổng RS-485 tại `0x1400..0x143F` (64 registers = 128 bytes, 4 ports $\times$ 16 regs, SPLC-SPEC-MBM-003) qua FC03/FC16. Khi nhận cấu hình cổng qua FC16, firmware MCU tự động khởi tạo hoặc tái cấu hình driver UART phần cứng tương ứng (BaudRate, Parity, Data/Stop Bits, Inter-frame Delay, PortRole, SlaveId) và áp dụng đúng tham số truyền thông cho các luồng Modbus Master Poller (`0x1000`) và Writer (`0x1100`).

- [ ] **CHKL-23: Modbus Slave Fixed Map & Access Control Conformance (SPLC-SPEC-SLAVE-001 & 0x1400 +14..+15)**: MCU hỗ trợ cấu hình cổng RS-485 sang vai trò Modbus Slave (`PORT_ROLE = 1`, `SLAVE_ID = 1..247`). Thực thi Bản đồ địa chỉ bộ nhớ cố định (SPLC-SPEC-SLAVE-001) truy xuất trực tiếp RAM O(1). Khi Master ngoài (SCADA/HMI) truy vấn qua cổng Slave, MCU phản hồi FC01/02/03/05/06/15/16 theo bản đồ cố định, chặn ghi vào các ô Read-Only (DI/AI/SYS_DIAG) với Modbus Exception 0x03, chặn truy cập ngoài bản đồ hoặc vào vùng cấm 0x9000/0xA000 với Modbus Exception 0x02.
- [ ] **CHKL-24: DTU Gateway Multi-Channel Routing & Wire Conformance (0x1600..0x16BF & SPLC-SPEC-DTU-001)**: Khi thiết bị hỗ trợ DTU Gateway (`device_class == 5` hoặc có cờ năng lực DTU), firmware MCU phải hỗ trợ đọc/ghi dải 192 thanh ghi `0x1600..0x16BF` (`SPLC_DtuHttpConfig_t`, `SPLC_DtuTcpConfig_t`, `SPLC_DtuRoutingConfig_t`) qua FC03/FC16 đúng chuẩn Big-Endian. Xử lý ngắt khung UART DMA IDLE line $t_{3.5}$ chính xác $\pm 2\text{ms}$; hỗ trợ đủ 3 chế độ định dạng dữ liệu (Standard IEC JSON, Custom Template, Raw Passthrough); hỗ trợ gói tin định danh kết nối TCP Socket (Registration Packet: None, OnConnect, PrependToEveryPacket); hỗ trợ kích hoạt HTTP Event-Driven (`OnDataReceived`) hoặc chu kỳ (`Periodic`). Chi tiết xem [`docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md).



---



## 10. Hướng Dẫn Kỹ Thuật Lập Trình Mẫu Cho Kỹ Sư Firmware



Nhằm thống nhất 100% giữa Firmware MCU (C/C++) và SimplePLC Studio (C# .NET), các kỹ sư Firmware cần tuân thủ nghiêm ngặt các quy chuẩn sau:



### 10.1. Quản lý Bộ nhớ Tag Store 32-Bit (`0x0900..0x09FF`)

* Toàn bộ các Tag trong hệ thống đều chiếm đúng **4 bytes = 2 Holding Registers**.

* Khai báo mảng Tag Store trên MCU bằng union `SPLC_TagValue_t` (đã định nghĩa trong `simpleplc_protocol_v2_0.h`):



```c

#include "simpleplc_protocol_v2_0.h"



/* Bộ nhớ Tag Store tập trung trên MCU */

static SPLC_TagValue_t g_tag_store[SPLC_MAX_RUNTIME_TAGS];



/* Đọc giá trị Tag từ Modbus request (High Word trước, Low Word sau) */

void splc_tag_write_from_modbus(uint16_t tag_index, uint16_t high_word, uint16_t low_word) {

    if (tag_index >= SPLC_MAX_RUNTIME_TAGS) return;

    g_tag_store[tag_index].words.high_word = high_word;

    g_tag_store[tag_index].words.low_word  = low_word;

}



/* Đọc giá trị Tag gửi lên Modbus FC03 response */

void splc_tag_read_to_modbus(uint16_t tag_index, uint16_t *out_high_word, uint16_t *out_low_word) {

    if (tag_index >= SPLC_MAX_RUNTIME_TAGS) {

        *out_high_word = 0;

        *out_low_word  = 0;

        return;

    }

    *out_high_word = g_tag_store[tag_index].words.high_word;

    *out_low_word  = g_tag_store[tag_index].words.low_word;

}

```



### 10.2. Quy Tắc Xử Lý Kiểu Dữ Liệu (IEC 61131-3 Data Types)

1. **`BOOL` (1-bit):**

   * Áp dụng cho: `DI0..DI7`, `DO0..DO7`, `VFLAG0..VFLAG31`.

   * Giá trị hợp lệ: `0` (FALSE) hoặc `1` (TRUE).

2. **`DINT` / `INT32` (32-bit Signed Integer):**

   * Áp dụng cho: `COUNTER0..COUNTER15`, `VREG` (mặc định), `VREG_RETAIN` (mặc định).

   * Giá trị: Số nguyên có dấu bù 2 từ $-2,147,483,648$ đến $+2,147,483,647$. Truy cập qua `g_tag_store[tag_idx].as_int32`.

3. **`REAL` (32-bit Floating Point IEEE-754):**

   * Áp dụng cho: `AI` (chế độ số thực đã scale °C, bar,...), `VREG` (chế độ số thực), `VREG_RETAIN` (chế độ số thực).

   * Truy cập trực tiếp qua `g_tag_store[tag_idx].as_real`.

   * **Lưu ý cốt lõi:** Tuyệt đối không nhân chia hệ số $10^{dec}$ tạm bợ vào thanh ghi Modbus. Client và Server trao đổi trực tiếp biểu diễn nhị phân 32-bit của số thực.



### 10.3. Quy Chuẩn Xuất Bản MQTT Telemetry (`0x2000`)

Khi sinh chuỗi JSON từ `payload_template`:

* **Cơ chế Visual Fields (Chế độ Đồ Họa) từ Studio v2.11.2:**

  * Khối Telemetry (`0x2000`) chỉ lưu chỉ số tag liên kết (`bound_tags[8]`), không lưu chuỗi tên thuộc tính JSON.

  * Khi người dùng cấu hình Visual Fields (đặt tên field như `v_avg`, `i_avg`, `p_kw`...), Studio sẽ **tự động sinh chuỗi template Custom** và nạp xuống MCU với cờ `PayloadMode = 2 (Custom)`:

    ```json

    {"device":"{device}","ts":{ts},"values":{"v_avg":{val1},"i_avg":{val2},"p_kw":{val3}}}

    ```

  * Firmware chỉ cần phân giải các token chuẩn `{device}`, `{ts}`, `{val1}`..`{val8}`, `{valK:N}`, `{tagK}`, `{vals}`. Firmware không cần và không chấp nhận token tên riêng lạ (như `{v_avg}` trong ngoặc token).

* **Định Dạng Giá Trị Tag (Lookup `0x0080` Tag DataType Registry):**

  * MCU tra cứu kiểu dữ liệu tại `tag_data_types[bound_tags[K-1]]`:

    * Nếu Tag cấu hình là `REAL` (`3`): Format số thực `snprintf(buf, len, "%.4g", tag.as_real)` (loại bỏ số 0 thừa ở đuôi, ví dụ `229.5` thay vì in nhị phân nguyên `1130823396`).

    * Nếu Tag cấu hình là `DINT`/`INT32` (`2`): Format số nguyên `snprintf(buf, len, "%ld", (long)tag.as_int32)`.

    * Nếu Tag cấu hình là `BOOL` (`1`): Format boolean `snprintf(buf, len, "%d", tag.as_int32 ? 1 : 0)`.

* **Giới Hạn Bộ Nhớ & Đề Xuất Nâng Cấp:**

  * Giới hạn `topic`: Tối đa 32 bytes (16 thanh ghi packed ASCII).

  * Giới hạn `payload_template` hiện tại: 128 bytes (64 thanh ghi packed ASCII).

  * *Đề xuất nâng cấp Firmware:* Mở rộng vùng đệm template lên 256 bytes để đáp ứng các payload JSON telemetry mở rộng nhiều field.

  * Giới hạn buffer xuất bản hoàn chỉnh trên MCU: Tối thiểu 512 bytes.



### 10.4. Hướng Dẫn Tích Hợp Phân Hệ Wi-Fi ST67 (`0x1300..0x13FF`)

Kỹ sư Firmware cần thực hiện các nguyên tắc cốt lõi sau để đảm bảo tính thời gian thực của PLC:

1. **Khai báo năng lực phần cứng (`0x0A08`):**

   * Khi MCU tích hợp chip ST67 (ST67W611M1), BẮT BUỘC gán bit `SPLC_CAP_WIFI = 0x0200` (Bit 9) vào `SPLC_HardwareCapabilities_t` tại `0x0A08`.

2. **Không nghẽn luồng PLC (Non-Blocking FreeRTOS Task):**

   * Quá trình quét sóng (`AT+CWLAP` / `ST67_Wifi_ScanAsync`) và kết nối WPA2/WPA3 (`AT+CWJAP` / `ST67_Wifi_ConnectAsync`) mất từ 1.5 đến 3 giây.

   * Modbus RTU Slave nhận lệnh tại `0x1340` (START_SCAN `0x0001`, CONNECT `0x0002`, DISCONNECT `0x0003`, FORGET `0x0004`) chỉ đẩy message vào FreeRTOS Queue và lập tức trả về `0x0000` cho Host trong $< 10$ms.

   * Một task nền riêng (`wifi_worker_task`) nhận event từ Queue, tương tác với ST67 qua SPI/UART, cập nhật `scan_state` (`0x1341`), `ap_found_count` (`0x1342`), nạp danh sách AP vào `0x1350`, và cập nhật `conn_status` (`0x133A`).

3. **Lưu trữ cấu hình bền vững (NVS/Flash Retention):**

   * Khi kết nối thành công (`conn_status = SPLC_WIFI_CONN_GOT_IP`), MCU tự động lưu `ssid` và `password` vào sector NVS nội bộ. Khi mất nguồn và khởi động lại, worker task tự động kết nối lại mạng mà không cần Host can thiệp.



### 10.5. Quy Trình Nạp Cấu Hình Toàn Diện Đa Phân Hệ (Multi-Subsystem Staged Deployment Sequence)

Kỹ sư Firmware cần lưu ý trình tự chuẩn mà SynaptiX IDE (C# App) sẽ giao tiếp khi người dùng nhấn nút **Deploy**:

1. **Đọc Capabilities (`0x0A08`):** Host kiểm tra các bit năng lực (`SPLC_HardwareCapabilities_t`). Nếu dự án có MQTT, Timer, Wi-Fi,... mà MCU thiếu bit tương ứng, Host sẽ lập tức dừng và cảnh báo `UNSUPPORTED`.

2. **Ghi cấu hình các phân hệ ngoại vi (Holding Registers):** Trước khi nạp bảng luật, Host gửi các gói lệnh Modbus FC16 ghi thẳng vào vùng Holding Registers của từng phân hệ:

   * **Tag DataType Registry (`0x0080..0x00BF`):** 64 regs (128 bytes, 1 byte/tag: 1=BOOL, 2=INT32, 3=REAL). Studio v2.11.2 luôn nạp bảng này (bao gồm cả các tag đích kiểu REAL từ MB_READ) trước khi COMMIT.

   * Timers (`0x0B00..0x0B3F`): 8 khối TON/TOF/TP (mỗi khối 8 regs).

   * Counters (`0x0B40..0x0B7F`): 8 khối CTU/CTD (mỗi khối 8 regs).

   * MQTT PUB (`0x2000..0x29FF`): Tối đa 8 blocks $\times$ 320 regs (2,432 regs, mẫu payload 512 bytes = 256 regs).

   * MQTT SUB (`0x2A00..0x2DFF`): Tối đa 8 blocks $\times$ 128 regs (1,024 regs, tối đa 480 B payload nhận, 4 pins $\times$ key 32 bytes).

   * MQTT Broker (`0x2E00..0x2E5F`): 96 regs.

   * MQTT Will (`0x2E60..0x2E7F`): 32 regs.

   * MQTT TLS Staging (`0x2E80..0x2EC6`): 71 regs (chốt TLS tại `0x2EC2 = 0xA5A5`).

   * MQTT Global Commit & Status (`0x2EE0..0x2EE5`): 6 regs (chốt toàn bộ cấu hình MQTT tại `0x2EE0 = 0xA5A5`, kiểm tra worst-case $\le 512$ B).

   * Modbus Master Read (`0x1000..0x10FF`) & Write (`0x1100..0x11FF`): Tối đa 4 blocks $\times$ 64 regs.

   * Pulse Out (`0x1200..0x12FF`): Tối đa 8 blocks $\times$ 16 regs.

   * Wi-Fi ST67 (`0x1300..0x133F`): 64 regs.

   * Cổng RS-485 Modbus Master & Slave (`0x1400..0x143F`): 4 cổng × 16 regs = 64 regs (SPLC-SPEC-MBM-003).

   * Cổng RS-485 Modbus Slave (`0x1400..0x143F`): Thiết lập vai trò Slave (Server) với bản đồ bộ nhớ cố định (SPLC-SPEC-SLAVE-001).

3. **Nạp luật vào Staging Buffer (`0x9010`):** Host ghi số lượng rule (`0x9002`) và nạp nhị phân từng mảng rule 16-regs vào `0x9010` (chia từng gói $\le 120$ regs).

4. **Ghi CRC-16 (`0x9003`):** Host ghi mã kiểm tra CRC-16 của toàn bộ bảng luật.

5. **Atomic Commit (`0xA000 = 0xA5A5`):** Host gửi FC06/FC16 ghi mã chốt ma thuật `0xA5A5`.

6. **MCU Commit Handshake & Validation:** Firmware kiểm tra tính hợp lệ của Staging Buffer và các phân hệ (bao gồm kiểm tra cú pháp MQTT template):

   * **Nếu hợp lệ:**

     * Tráo con trỏ Active Rule Table tại ranh giới chu kỳ quét 10ms (`Atomic Swap`).

     * Tăng biến phiên bản `active_rule_version` (`0xA001`) thêm 1 (Studio kiểm tra biến này để xác nhận commit thành công).

     * Chuyển trạng thái `CONFIG_STATUS (0xA002)` sang `3 (READY)`.

     * Lưu toàn bộ cấu hình mới vào Flash/NVS nội bộ.

     * Bật cờ `app_configured=1` và xuất log gỡ lỗi qua UART: `app_configured=1 generation=N`.

   * **Nếu từ chối (Validation/CRC Failed):**

     * Giữ nguyên cấu hình Active đang chạy (Fail-Safe bảo toàn).

     * Chuyển `CONFIG_STATUS (0xA002)` sang `4 (ERROR)`.

     * Ghi mã lỗi vào `CONFIG_ERROR (0xA003)` (ví dụ: `3 = BAD_PAYLOAD_TEMPLATE`, `1 = CRC_MISMATCH`).

     * Studio sẽ bắt ngay trạng thái lỗi này và hiển thị thông báo FAIL kèm mã lỗi chi tiết tới kỹ sư vận hành.



### 10.6. Hướng Dẫn Tích Hợp Bản Đồ Cố Định Modbus Slave & Bảo Vệ Vùng Nhớ (SPLC-SPEC-SLAVE-001)

Khi kỹ sư cấu hình ít nhất một cổng RS-485 ở vai trò **Modbus Slave** (`PORT_ROLE = 1`, `SLAVE_ID = 1..247`), firmware MCU đóng vai trò là một Modbus RTU Server độc lập nhận yêu cầu từ SCADA/HMI ngoài:

1. **Kiểm tra Địa chỉ Cổng và Station ID:** MCU chỉ phản hồi các frame Modbus gửi tới đúng `SLAVE_ID` đã cấu hình cho cổng đó.

2. **Truy xuất Trực tiếp RAM O(1) & Xác thực Phân Vùng:**

   * **Khi SCADA gửi lệnh Đọc (FC 01, 02, 03):** MCU phân giải trực tiếp dải địa chỉ sang vùng nhớ RAM tương ứng (DI, DO, AI, VREG, VREG_R, COUNTER, SYS_DIAG). Nếu địa chỉ nằm ngoài dải hợp lệ hoặc trải dài qua 2 phân vùng khác nhau, trả về **Modbus Exception 0x02 (Illegal Data Address)**.

   * **Khi SCADA gửi lệnh Ghi (FC 05, 06, 15, 16):** MCU kiểm tra quyền ghi của phân vùng mục tiêu. Nếu là vùng `ReadOnly` (DI_WORD, AI0..AI3, SYS_DIAG, DI0..DI15), MCU lập tức từ chối và phản hồi **Modbus Exception 0x03 (Illegal Data Value / Access Denied)**. Nếu là vùng cho phép ghi (`DO_WORD`, `VFLAG_DWORD`, `VREG`, `VREG_R`, `COUNTER`), MCU chuyển đổi dữ liệu và ghi nguyên tử vào RAM tại ranh giới chu kỳ quét 10ms.

3. **Tuyệt đối Cô lập Vùng nhớ Hệ thống (Tier 1 Restriction):** Nghiêm cấm SCADA can thiệp vào vùng nạp Rule (`0x9000`), lệnh Commit (`0xA000`), hoặc cấu hình Wi-Fi/MQTT. Mọi truy vấn ngoài bản đồ đều bị MCU chặn đứng với Exception 0x02.





