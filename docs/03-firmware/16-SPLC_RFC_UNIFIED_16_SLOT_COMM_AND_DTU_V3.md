# SPLC-RFC-COMM-V3 — Đề Xuất Chuẩn Hóa 16-Slot Outbound (`MQTT_PUB` + `HTTP_CLIENT`) & `8 MQTT_SUB`

| Thuộc tính | Giá trị |
| :--- | :--- |
| **Mã tài liệu** | `SPLC-RFC-COMM-V3` |
| **Trạng thái** | `PROPOSED FOR FIRMWARE ALIGNMENT` (Phạm vi ưu tiên: **MQTT_PUB + HTTP_CLIENT**) |
| **Ngày cập nhật** | `2026-12-09` |
| **Phạm vi** | `16 Outbound Slots (MQTT_PUB + HTTP_CLIENT <= 16)`, `8 MQTT_SUB`, Flash `splc_flash_define.h`, `0x0A08` (Wi-Fi Caps) |
| **Ngoài phạm vi đợt này** | **`TCP_CLIENT`** giữ nguyên ở `0x1640..0x16BF` (không thay đổi, mở rộng ở giai đoạn sau) |
| **Tài liệu liên quan** | [`12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/12-SPLC_SPEC_DTU_001_ROUTING_AND_GATEWAY_ICD.md), [`02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/02-SPLC_SPEC_MQTT_001_TELEMETRY_ICD.md), [`99-splc_dtu_wire.h`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/99-splc_dtu_wire.h) |

---

## 1. Mục tiêu & Thống nhất phạm vi

1. **Chuẩn hóa `HTTP_CLIENT` dùng chung 16 slot Outbound với `MQTT_PUB`:**
   $$\text{Count}(\text{MQTT\_PUB}) + \text{Count}(\text{HTTP\_CLIENT}) \le 16$$
   - Cho phép người dùng đặt **nhiều block `HTTP_CLIENT`** (nhiều URL/Webhook khác nhau) và phối hợp tự do với `MQTT_PUB` trong tổng 16 slot.
   - Truyền đầy đủ `Url`, `CustomHeaders`, `CustomTemplate`, `Fields`, `DataTag`, `Trig`, `Busy`, `Done`, `Err`, `Status` xuống MCU và **Upload ngược (`F6`)** khôi phục nguyên vẹn 100%.
2. **Giữ nguyên 8 khối `MQTT_SUB` (`<= 8`)** theo phản hồi của Firmware.
3. **Tạm giữ nguyên `TCP_CLIENT` ở `0x1640..0x16BF`:** Không đụng vào cấu trúc TCP hiện tại để đảm bảo ổn định; phần `TCP Server` / `DataOut` / multi-TCP sẽ làm ở giai đoạn sau.

---

## 2. Đối chiếu trực tiếp với bảng Flash STM32 (`splc_flash_define.h`)

Dựa trên bảng phân bổ sector Flash (mỗi sector = **8,192 bytes**):

| Sector Flash trên STM32 | Cấp phát | Đang dùng (tối đa) | Còn thừa | Phương án ánh xạ cho 16 Outbound (`MQTT_PUB + HTTP`) |
| :--- | :---: | :---: | :---: | :--- |
| **`Payload`** | `8,192 B` | `8,192 B` (`16 × 512 B`) | `0 B` | **Vừa khít 100%:** Mỗi slot Outbound (`+64..+319`, 512B) lưu thẳng vào 1 slot `512 B` trong sector `Payload`. |
| **`Rule`** | `8,192 B` | `6,224 B` | `>= 1,968 B` | Giữ `8 Sub (1,408 B)` + `8 Pub (1,220 B)`; metadata của 8 slot thêm mới (~`1,220 B`) vẫn nằm gọn trong `1,968 B` dư (hoặc đưa metadata HTTP sang sector `Config`). |
| **`Config`** | `8,192 B` | `1,538 B` (`18.8%`) | **`>= 6,654 B`** | **Dư rất rộng (81.2%):** Khuyến nghị lưu phần Header/Endpoint (`Url`, `CustomHeaders`, `Timeout`, `Method`) của các block HTTP vào sector `Config` để sector `Rule` luôn thoáng. |

---

## 3. Quy hoạch Bản đồ Địa chỉ Modbus (16 Outbound + 8 Sub)

> [!IMPORTANT]
> Đặt 16 slot × 320 regs liên tiếp từ `0x2000` sẽ kéo dài tới **`0x33FF`**, nên cần chọn **Phương án A (Zero-Gap V3 — Khuyên dùng)** hoặc **Phương án B (Giữ `0x2A00..0x2EE5`)**.

| Phân vùng | Hiện tại | **Phương án A (Zero-Gap V3 — Khuyên dùng)** | **Phương án B (Không dịch `0x2A00..0x2EE5`)** |
| :--- | :--- | :--- | :--- |
| **Outbound Slots `0..7`** (`320` regs) | `0x2000..0x29FF` | `0x2000..0x29FF` | `0x2000..0x29FF` |
| **Outbound Slots `8..15`** (`320` regs) | *(Chưa có)* | **`0x2A00..0x33FF`** *(liền mạch)* | **`0x3000..0x39FF`** *(nhảy cóc qua `0x2E00`)* |
| **8 khối `MQTT_SUB`** (`128` regs) | `0x2A00..0x2DFF` | **`0x3400..0x37FF`** *(dịch `+0x0A00`)* | `0x2A00..0x2DFF` *(giữ nguyên)* |
| **MQTT Broker** (`96` regs) | `0x2E00..0x2E5F` | **`0x3800..0x385F`** *(dịch `+0x0A00`)* | `0x2E00..0x2E5F` *(giữ nguyên)* |
| **MQTT Will LWT** (`32` regs) | `0x2E60..0x2E7F` | **`0x3860..0x387F`** *(dịch `+0x0A00`)* | `0x2E60..0x2E7F` *(giữ nguyên)* |
| **MQTT TLS Staging** (`71` regs) | `0x2E80..0x2EC6` | **`0x3880..0x38C6`** *(dịch `+0x0A00`)* | `0x2E80..0x2EC6` *(giữ nguyên)* |
| **Global Commit** (`6` regs) | `0x2EE0..0x2EE5` | **`0x38E0..0x38E5`** *(dịch `+0x0A00`)* | `0x2EE0..0x2EE5` *(giữ nguyên)* |
| **DTU / TCP hiện tại** | `0x1600..0x16BF` | `0x1600..0x16BF` *(giữ nguyên cho TCP & legacy)* | `0x1600..0x16BF` *(giữ nguyên)* |

---

## 4. Cấu trúc Slot Outbound 320 Thanh Ghi (`MQTT_PUB` & `HTTP_CLIENT`)

### 4.1. Định danh `BlockKind` tại `CONTROL_FLAGS` (Offset `+0`, Bits `8..10`)
- **`0`** = `MQTT_PUB` *(Mặc định cũ — dự án chỉ dùng MQTT giữ nguyên 100% từng bit)*
- **`1`** = `HTTP_CLIENT`
- **`2..7`** = *(Reserved cho giai đoạn sau, ví dụ `2 = TCP_CLIENT`)*

### 4.2. Ánh xạ chi tiết 320 Thanh Ghi (`640 bytes`)

| Offset (Reg) | Kích thước | `MQTT_PUB (BlockKind = 0)` *(hiện tại)* | `HTTP_CLIENT (BlockKind = 1)` *(đề xuất)* |
| :---: | :---: | :--- | :--- |
| **`+0`** | 1 reg | `ControlFlags` (`Bit 8..10 = 0`) | `ControlFlags` (`Bit 8..10 = 1`, Method `POST/PUT`, TriggerMode `Event/Cyclic`, PayloadMode `JSON/Custom/Raw`) |
| **`+1`** | 1 reg | `EnTagIndex` | `HttpTrigTagIndex` (chân `Trig`) |
| **`+2..+3`** | 2 regs | `IntervalMs` (`uint32`) | `PeriodicIntervalSec` (`+2`), `TimeoutSec` (`+3`) |
| **`+4..+5`** | 2 regs | `Deadband` (`float32`) | `HttpBusyTagIndex` (`+4`), `HttpStatusTagIndex` (`+5`) |
| **`+6..+14`** | 9 regs | `TagCount` + `TagIndices[8]` | `FieldCount` + `TagIndices[8]` (`Data` tag hoặc tối đa 8 `Fields`) |
| **`+15`** | 1 reg | `DoneTagIndex` | `HttpDoneTagIndex` (chân `Done`) |
| **`+16`** | 1 reg | `ErrTagIndex` | `HttpErrorTagIndex` (chân `Err`) |
| **`+17..+31`** | 15 regs | *(Trống)* | `Reserved` |
| **`+32..+95`** | 64 regs (**`128B`**) | `Topic` (`+32..+63`, 64B) + `Template[0..63]` | **`Url`** (`<= 128` chars — chuẩn IETF RFC 3986 / IIoT Edge $2^7$) |
| **`+96..+159`** | 64 regs (**`128B`**) | `Template[64..191]` | **`CustomHeaders`** (`<= 128` chars — chuẩn RFC 9110 / RFC 6750 Bearer) |
| **`+160..+223`** | 64 regs (**`128B`**) | `Template[192..319]` | **`CustomTemplate`** (`<= 128` chars — chuẩn RFC 8259 JSON) |
| **`+224..+319`** | 96 regs (**`192B`**) | `Template[320..511]` | **`8 Fields` Metadata** (`8 × (Key 16B + Unit 6B + TagIndex 2B) = 192B`) |

### 4.3. Yêu cầu phía Firmware khi Commit & Thực thi
1. **Commit & Lưu Flash (`0x38E0` / `0x2EE0`):**
   - Lưu cả 16 slot Outbound đang bật (`BlockKind = 0` và `1`) vào Flash (`Payload` sector `16 × 512 B`).
   - `ActivePubCount` chỉ đếm các slot có `BlockKind == 0`.
2. **Cách ly Task thực thi:**
   - **Task MQTT Publish** chỉ xử lý slot `BlockKind == 0` — tuyệt đối bỏ qua slot `BlockKind == 1`.
   - **Task HTTP Client** xử lý các slot `BlockKind == 1`.
3. **Thứ tự nạp Rule Table & DTU:** Luôn Commit Rule Table (`0x9000`) **trước** khi bật cấu hình truyền thông để tránh mất xung `ON_RISE` lúc khởi động.

---

## 5. Bật cờ năng lực (`0x0A08..0x0A09`) trên các dòng mạch Wi-Fi

IDE đã mở `HTTP_CLIENT` (và `TCP_CLIENT`) cho cả 4 dòng Wi-Fi/IP (`SYNX-RIO-440-WF`, `SYNX-DL-424`, `SYNX-GW-220`, `SYNX-DTU-485`). Firmware trên các dòng mạch này cần bật đủ bit tại `0x0A08..0x0A09`:
- `SPLC_CAP_HTTP_CLIENT = (1U << 11)` (`0x00000800`)
- `SPLC_CAP_TRANSPARENT_STREAM = (1U << 12)` (`0x00001000`)

---

## 6. Checklist Chốt Quyết Định (Firmware Sign-Off)

| STT | Hạng mục cần chốt | Lựa chọn đề xuất | Trạng thái chốt (Firmware điền) |
| :---: | :--- | :--- | :--- |
| **1** | Địa chỉ 16 Outbound + 8 Sub | Phương án A (`0x2000..0x33FF` + dịch Sub/Broker sang `0x3400..0x38E5`) hay Phương án B (`0x2000` + `0x3000..0x39FF`) | `[ ] PA A  /  [ ] PA B` |
| **2** | `BlockKind` tại `+0` Bit `8..10` | `0 = MQTT_PUB`, `1 = HTTP_CLIENT`, `2..7 = Reserved` (`TCP` giữ nguyên ở `0x1640` đợt này) | `[ ] Đồng ý  /  [ ] Khác` |
| **3** | Lưu Flash theo `splc_flash_define.h` | `16 × 512B` vào sector `Payload`, Header/Endpoint HTTP vào sector `Config` (còn dư `6,654 B`) | `[ ] Đồng ý  /  [ ] Khác` |
| **4** | Cách ly Task MQTT vs HTTP | Task MQTT chỉ chạy `BlockKind == 0`; `ActivePubCount` chỉ đếm `BlockKind == 0` | `[ ] Đồng ý  /  [ ] Khác` |
| **5** | `0x0A08` trên mạch Wi-Fi | Bật `HTTP_CLIENT` (`1<<11`) & `TRANSPARENT_STREAM` (`1<<12`) cho `RIO-440-WF`, `DL-424`, `GW-220` | `[ ] Đã bật  /  [ ] Sẽ bật` |
