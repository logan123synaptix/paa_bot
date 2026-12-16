# SPLC-SPEC-OUTBOUND-V3 — Đặc Tả Chuẩn Hóa 16-Slot Outbound (`MQTT_PUB` + `HTTP_CLIENT`) & `8 MQTT_SUB`

| Thuộc tính | Giá trị |
| :--- | :--- |
| **Mã tài liệu** | `SPLC-SPEC-OUTBOUND-V3` |
| **Trạng thái** | `APPROVED / ACTIVE SPECIFICATION` (Phạm vi: **MQTT_PUB + HTTP_CLIENT**) |
| **Ngày cập nhật** | `2026-12-14` |
| **Phạm vi** | `16 Outbound Slots (MQTT_PUB + HTTP_CLIENT <= 16)`, `8 MQTT_SUB`, `16 HTTP Headers (0x3900..0x3BFF)`, `0x0A08` (Wi-Fi Caps) |
| **Ngoài phạm vi đợt này** | **`TCP_CLIENT`** (dời sang giai đoạn sau ở vùng địa chỉ mới, không dùng `0x3900..0x3BFF`) |
| **Tài liệu liên quan** | [`12-SPLC_SPEC_DTU_TCP_AND_ROUTING_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/12-SPLC_SPEC_DTU_TCP_AND_ROUTING_ICD.md), [`02-SPLC_SPEC_OUTBOUND_MQTT_HTTP_001_ICD.md`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/02-SPLC_SPEC_OUTBOUND_MQTT_HTTP_001_ICD.md), [`99-splc_dtu_wire.h`](file:///g:/HoaNV/Projects/SimplePLC/docs/03-firmware/99-splc_dtu_wire.h) |

---

## 1. Mục tiêu & Thống nhất phạm vi

1. **Chuẩn hóa `HTTP_CLIENT` dùng chung 16 slot Outbound với `MQTT_PUB`:**
   $$\text{Count}(\text{MQTT\_PUB}) + \text{Count}(\text{HTTP\_CLIENT}) \le 16$$
   - Cho phép người dùng đặt **nhiều block `HTTP_CLIENT`** (nhiều URL/Webhook khác nhau) và phối hợp tự do với `MQTT_PUB` trong tổng 16 slot.
   - Truyền đầy đủ `Url`, `CustomHeaders` (`0x3900..0x3BFF`), `Template` (Custom JSON, tối đa 512 ký tự), `tag_count` (`0..8`), `tag_indices[8]`, `Trig`, `Busy`, `Done`, `Err`, `Status` xuống MCU và **Upload ngược (`F6`)** khôi phục nguyên vẹn 100% (bảng 8 trường riêng của HTTP đã gộp theo mô hình `MQTT_PUB`).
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
| **HTTP Custom Headers** (`16 × 48` regs) | *(Nằm trong slot cũ)* | **`0x3900..0x3BFF`** *(slot `k` ở `0x3900 + 0x30 × k`, 95 ký tự + NUL)* | *(N/A)* |
| **DTU / TCP hiện tại** | `0x1600..0x16BF` | `0x1600..0x16BF` *(giữ nguyên cho Serial DTU legacy)* | `0x1600..0x16BF` *(giữ nguyên)* |

---

## 4. Cấu trúc Slot Outbound 320 Thanh Ghi (`MQTT_PUB` & `HTTP_CLIENT`)

### 4.1. Định danh `BlockKind` tại `CONTROL_FLAGS` (Offset `+0`, Bits `8..10`)
- **`0`** = `MQTT_PUB` *(Mặc định cũ — dự án chỉ dùng MQTT giữ nguyên 100% từng bit)*
- **`1`** = `HTTP_CLIENT`
- **`2..7`** = *(Reserved cho giai đoạn sau, ví dụ `2 = TCP_CLIENT`)*

### 4.2. Ánh xạ chi tiết 320 Thanh Ghi (`640 bytes`)

| Offset (Reg) | Kích thước | `MQTT_PUB (BlockKind = 0)` *(hiện tại)* | `HTTP_CLIENT (BlockKind = 1)` *(chốt 2026-12-14)* |
| :---: | :---: | :--- | :--- |
| **`+0`** | 1 reg | `ControlFlags` (`Bit 8..10 = 0`) | `ControlFlags`: `Bit 0` Enabled; `Bit 1..2` Method (`1=POST, 2=PUT`); `Bit 3` Trigger (`0=Event, 1=Cyclic`); `Bit 4..5` PayloadMode (**chỉ nhận `2=Custom`**, `0` & `1` bị từ chối mã `6`); `Bit 6` `UseMtls`; `Bit 7` `CaSource`; `Bit 8..10 = 1`; `Bit 11..15 = 0` |
| **`+1`** | 1 reg | `EnTagIndex` | `HttpTrigTagIndex` (chân `Trig`) |
| **`+2..+3`** | 2 regs | `IntervalMs` (`uint32`) | `PeriodicIntervalSec` (`+2`), `TimeoutSec` (`+3`) |
| **`+4..+5`** | 2 regs | `Deadband` (`float32`) | `HttpBusyTagIndex` (`+4`), `HttpStatusTagIndex` (`+5`) |
| **`+6..+14`** | 9 regs | `TagCount` (`1..8`) + `TagIndices[8]` | `tag_count` (`+6`, **`0..8`**; với `0` dùng cho webhook tĩnh và `+7..+14` phải ghi `0xFFFF`, sai bị từ chối mã `6`) + `tag_indices[8]` (`+7..+14`, ô trống ghi `0xFFFF`) |
| **`+15`** | 1 reg | `DoneTagIndex` | `HttpDoneTagIndex` (chân `Done`) |
| **`+16`** | 1 reg | `ErrTagIndex` | `HttpErrorTagIndex` (chân `Err`) |
| **`+17`** | 1 reg | `tag_decimals` (2 bit/tag, App ghi `0`) | `tag_decimals` (giống MQTT Pub, App ghi `0`) |
| **`+18..+19`** | 2 regs | *(Trống)* | `Reserved` (`0x0000`) |
| **`+20..+63`** | 44 regs (**`88B`**) | *(+18..+31 trống)* / `Topic` (`+32..+63`, 64B) | **`Url`** (liền một khối: tối đa **`87 ký tự + NUL`**) |
| **`+64..+319`** | 256 regs (**`512B`**) | `Template` (`512B`) | **`Template`** (tối đa **`512 ký tự`**, dùng chung cơ chế bung token như MQTT Pub) |

> [!NOTE]
> **Cửa sổ HTTP Custom Headers riêng (`0x3900..0x3BFF`):**
> - Mỗi slot `k` (`0..15`) chiếm **48 thanh ghi** (`0x3900 + 0x30 × k`), lưu tối đa **95 ký tự + NUL**. Các dòng `Name: Value` phân tách bằng `\n`.
> - **Xóa trắng slot không dùng / đang tắt:** Với mọi slot không phải `HTTP_CLIENT` (`MQTT_PUB` hoặc slot trống) hoặc slot `HTTP_CLIENT` đang tắt (`Enabled == 0`), App **ghi toàn bộ 48 thanh ghi của cửa sổ Headers bằng `0`**. Nếu còn dữ liệu khác `0`, Firmware COMMIT trả mã lỗi `5` (`RESERVED_NONZERO`).
> - **Quy ước `Content-Type`:** Nếu người dùng dùng mặc định `application/json`, App **không ghi dòng `Content-Type:` xuống wire** (dành trọn 95 ký tự cho `Authorization` / header khác); khi không thấy `Content-Type`, Firmware tự thêm `Content-Type: application/json`, và khi Upload `F6` App tự hiển thị lại `application/json`. Cấm ghi `Content-Type:` với giá trị rỗng.
> - **Token & Giới hạn độ dài xấu nhất (dùng chung HTTP & MQTT Pub):**
>   - Hỗ trợ `{val}`, `{val1}..{val8}`, `{val1:N}`, `{vals}`, `{ts}`, `{device}`, `{tag}`, `{tag1}..{tag8}`. **Bỏ `{unit}`** (Firmware từ chối nếu có `{unit}`).
>   - Độ dài worst-case: `{val}` = `12`, `{ts}` = `10`, `{device}` = `32`, `{tag}` = `5`; `{vals}` = `0` nếu `tag_count == 0` (HTTP tĩnh), ngược lại `tag_count × 12 + (tag_count - 1)` (tối đa `103` khi 8 tag). Tổng độ dài sau bung <= `512` bytes.

### 4.3. Yêu cầu phía Firmware khi Commit & Thực thi
1. **Commit & Lưu Flash (`0x38E0..0x38E5`):**
   - Lưu cả 16 slot Outbound đang bật (`BlockKind = 0` và `1`) và cửa sổ `HTTP Headers` (`0x3900..0x3BFF`) vào Flash khi nhận magic `0xA5A5` tại `0x38E0`.
   - `+3` (`0x38E3`) `ActivePubCount` chỉ đếm các slot `BlockKind == 0`; `+4` (`0x38E4`) `ActiveSubCount` đếm `MQTT_SUB`; `+5` (`0x38E5`) `ActiveHttpCount` đếm các slot `BlockKind == 1`.
   - Bảng mã lỗi `0x38E2`: `0=NONE, 1=TOPIC_EMPTY, 2=BROKER_INVALID, 3=JSON_SYNTAX, 4=TOO_LONG, 5=RESERVED_NONZERO, 6=INVALID_FIELD, 7=FLASH (Status=SUCCESS nhưng lưu Flash lỗi, App phải nhắc Deploy lại), 8=URL_INVALID`.
   - Không ghi HTTP vào vùng cũ `0x1600..0x163F` (chỉ dùng duy nhất Option A `0x2000..0x33FF` + Headers `0x3900..0x3BFF`).
2. **Cách ly Task thực thi & HTTP Phase 1:**
   - **Task MQTT Publish** chỉ xử lý slot `BlockKind == 0` — tuyệt đối bỏ qua slot `BlockKind == 1` (`MQTT Pub` giữ `tag_count = 1..8` cho đến phiên bản sau).
   - **Task HTTP Client** xử lý các slot `BlockKind == 1` (`tag_count = 0..8`, `PayloadMode = 2 Custom`); Phase 1 chạy `http://` (từ chối `https://` mã `8`, `UseMtls = 1` và `CaSource = 1` mã `6`); Phase 2 mở `https://` & mTLS sau khi đo kiểm trên board ST67W.
3. **Thứ tự nạp Deploy (`RuleTableWriter`):** App thực hiện cố định theo 3 bước: (1) Ghi Outbound/Sub/Broker/Will/TLS (`0x2000..0x38C6`) + HTTP Custom Headers (`0x3900..0x3BFF`) và Commit Global Comm (`0x38E0 = 0xA5A5`) -> (2) Ghi & Commit Rule Table (`0x9000` / `0xA000 = 0xA5A5`) -> (3) Bật DTU Routing (`0x1680`) sau cùng (tránh mất xung `ON_RISE` khi bật kênh truyền thông).

---

## 5. Bật cờ năng lực (`0x0A08..0x0A09`) & `WireProfile V3` (`0x0020`)

IDE đã mở `HTTP_CLIENT` (và `TCP_CLIENT`) cho cả 4 dòng Wi-Fi/IP (`SYNX-RIO-440-WF`, `SYNX-DL-424`, `SYNX-GW-220`, `SYNX-DTU-485`). Firmware V3 cần:
- **Tại `0x0020` (`DeviceResourceInfo.WireProfile`):** Trả về **`3` (`WireProfileV3 = 3`)** để định danh bản đồ thanh ghi Option A V3 (`0x2000..0x38E5`). App kiểm tra `WireProfile >= 3` trước khi Deploy; nếu `< 3` sẽ dừng ngay.
- **Tại `0x0A08..0x0A09` (`HardwareCapabilities`):**
  - `SPLC_CAP_FLOAT32 = (1U << 11)` (`0x00000800`)
  - `SPLC_CAP_HTTP_CLIENT = (1U << 12)` (`0x00001000`)
  - `SPLC_CAP_TRANSPARENT_STREAM = (1U << 13)` (`0x00002000`, DTU cũ `0x1640`)
  - `SPLC_CAP_TCP_CLIENT = (1U << 17)` (`0x00020000`, khối TCP Client V4 `0x3C00..0x3D9F`)

---

## 6. Checklist Chốt Quyết Định (Firmware Sign-Off)

| STT | Hạng mục cần chốt | Lựa chọn đã chốt | Trạng thái |
| :---: | :--- | :--- | :---: |
| **1** | Địa chỉ 16 Outbound + 8 Sub | Phương án A (`0x2000..0x33FF` + dịch Sub/Broker/Will/TLS/Commit sang `0x3400..0x38E5`) | `[x] Đã chốt PA A` |
| **2** | `BlockKind` tại `+0` Bit `8..10` | `0 = MQTT_PUB`, `1 = HTTP_CLIENT`, `2..7 = Reserved` (`TCP` giữ nguyên ở `0x1640`) | `[x] Đã chốt` |
| **3** | Commit Counts (`0x38E3..0x38E6`) | `0x38E3 = ActivePub`, `0x38E4 = ActiveSub`, `0x38E5 = ActiveHttp`, `0x38E6 = ActiveTcp (RO, 0..2)` | `[x] Đã chốt` |
| **4** | Version Map tại `0x0020` & Caps `0x0A08` | Nâng `WireProfile = 3` (`0x0020`); bật `HTTP_CLIENT` (`1<<12`), `TCP_CLIENT` (`1<<17` = `0x00020000`) | `[x] Đã chốt` |

---

## 7. Đặc tả Chính thức Phân vùng `TCP_CLIENT` Độc lập (Chuẩn hóa theo `HTTP_CLIENT` — `2` Slot × `255` Ký tự)

> [!IMPORTANT]
> Dải **`0x3900..0x3BFF`** đã cấp phát cho `HTTP Custom Headers`. Phân vùng **`TCP_CLIENT`** độc lập gồm **`2` slot** giữ kết nối bền vững (Persistent), đặt tại **`0x3C00..0x3D9F`** (stride `208` thanh ghi = `0x00D0` mỗi slot), `0x38E6` (`ActiveTcpCount`, **RO**, `0..2`) do Firmware tự tính khi COMMIT chung tại **`0x38E0 = 0xA5A5`**.
> Mỗi slot chạy độc lập khi **`Enable == 1`** (không dùng `k < ActiveCount` làm điều kiện chặn).

### 7.1. Ràng buộc Phần cứng & Kiểu Kết nối (Chờ ma trận đo cuối trên ST67)
- **Ngân sách socket ST67:** Tối đa `5` kết nối đồng thời (`+ 1` listener). Trần tạm thời `2 TCP + 1 HTTP` (chờ Firmware đo lại trên board với cả trường hợp có client Modbus TCP nối vào trước khi chốt giới hạn cứng).
- **Kiểu kết nối:** **Giữ mở lâu (Persistent)** để duy trì `Conn`, `Heartbeat PING` và `Registration OnConnect`.
- **Trần số slot:** Tối đa **`2` slot TCP Client** (`MaxTcpClientBlocks = 2`, `0x38E6` RO báo số slot bật `0..2`).
- **Hành vi `reconnect_delay_sec = 0` & Lỗi kết nối:**
  - `Conn` giữ theo **mức** (`1 = đã kết nối`, `0 = ngắt`); `Done` và `Err` là **xung 1 chu kỳ quét**.
  - Khi `reconnect_delay_sec > 0`: tự động nối lại sau mỗi `N` giây khi mất kết nối.
  - Khi `reconnect_delay_sec = 0`: không tự nối lại theo timer; **(i)** khối `Cyclic` mất kết nối sẽ thử nối lại mỗi `interval_sec`, **(ii)** nếu nối/gửi thất bại phát xung `Err = 1` trong 1 chu kỳ quét, **(iii)** sau COMMIT/khởi động chỉ nối ngay 1 lần nếu khối có `OnConnect` hoặc `Heartbeat` (khối `Event` thuần chờ xung `Trig` đầu tiên).
- **Quy tắc kiểm tra khi COMMIT (`0x38E0 = 0xA5A5`):** Slot `Enable == 0` bị bỏ qua; slot `Enable == 1` trả mã `1` nếu `remote_host` rỗng, mã `8` nếu `remote_host` sai định dạng (`[A-Za-z0-9._-]`, đầu/cuối chữ hoặc số, không `..`, `:`, `/`, không IPv6), mã `6` nếu `Cyclic` mà `interval_sec = 0` / `OnConnect` mà `registration_payload` rỗng / `heartbeat_interval_sec > 0` mà `heartbeat_payload` rỗng / `tag_count = 0` mà `tag_indices != 0xFFFF`, mã `5` nếu thanh ghi `Reserved != 0`, mã `4` nếu template bung > `255` B.

### 7.2. Bản đồ Địa chỉ & Bố cục Thanh ghi Slot TCP (`208` reg / slot = `0x00D0`)
- **Slot `k` (`k = 0..1`)** bắt đầu tại: **`0x3C00 + 0x00D0 × k`** (`Slot 0: 0x3C00..0x3CCF`, `Slot 1: 0x3CD0..0x3D9F`).
- Chuỗi ASCII đóng gói `2` ký tự/thanh ghi (byte cao trước), kết thúc bằng `\0` (`NUL`). Phần dữ liệu thực trên Flash khoảng `~400 B / slot` (`~800 B` cho 2 slot, dư `~660 B` trong sector Config).

| Offset | Số reg | Tên trường | Quy cách & Giá trị hợp lệ |
| :---: | :---: | :--- | :--- |
| **`+0`** | `1` | `ControlFlags` | Bitmask điều khiển (chi tiết bảng 7.3) |
| **`+1`** | `1` | `remote_port` | Cổng TCP đích (`1..65535`) |
| **`+2`** | `1` | `reconnect_delay_sec` | Thời gian chờ nối lại khi mất kết nối (`0..65535` giây) |
| **`+3`** | `1` | `heartbeat_interval_sec` | Chu kỳ gửi Heartbeat (`0 = Tắt`, `1..65535` giây) |
| **`+4`** | `1` | `interval_sec` | Chu kỳ gửi tự động khi `TriggerMode = Cyclic` (`1..65535` giây) |
| **`+5`** | `1` | `trig_tag` | Chỉ số Tag kích gửi (`0xFFFF` nếu không nối) |
| **`+6`** | `1` | `conn_tag` | Chỉ số Tag xuất trạng thái kết nối `Conn` (`0xFFFF` nếu không nối) |
| **`+7`** | `1` | `busy_tag` | Chỉ số Tag xuất trạng thái `Busy` (`0xFFFF` nếu không nối) |
| **`+8`** | `1` | `done_tag` | Chỉ số Tag xuất xung `Done` (`0xFFFF` nếu không nối) |
| **`+9`** | `1` | `error_tag` | Chỉ số Tag xuất xung/cờ `Err` (`0xFFFF` nếu không nối) |
| **`+10`** | `1` | `tag_count` | Số lượng tag dữ liệu (`0..8`) |
| **`+11..+18`** | `8` | `tag_indices[8]` | Chỉ số các tag dữ liệu (`0xFFFF` nếu không dùng; khi `tag_count = 0` cả 8 ô phải bằng `0xFFFF`) |
| **`+19`** | `1` | `reserved_0` | Dự trữ, bắt buộc ghi `0` (khác `0` trả mã lỗi `5`) |
| **`+20..+51`** | `32` | `remote_host` | IP / Hostname đích, tối đa **`63` ký tự** + `NUL` |
| **`+52..+59`** | `8` | `heartbeat_payload` | Nội dung gói PING, tối đa **`15` ký tự** + `NUL` |
| **`+60..+75`** | `16` | `registration_payload` | Nội dung gói báo danh OnConnect, tối đa **`31` ký tự** + `NUL` |
| **`+76..+79`** | `4` | `reserved_1` | Dự trữ, bắt buộc ghi `0` (khác `0` trả mã lỗi `5`) |
| **`+80..+207`** | `128` | `custom_template` | Mẫu Payload, tối đa **`255` ký tự** + `NUL` (`256 B`); từ chối `{unit}`; độ dài bung xấu nhất `<= 255` bytes (vượt trả mã `4`) |

### 7.3. Bit Layout của `ControlFlags` (`+0`)
| Bit | Tên trường | Giá trị hợp lệ |
| :---: | :--- | :--- |
| `0` | `Enable` | `0 = Tắt slot`, `1 = Bật slot` |
| `1` | `TriggerMode` | `0 = Event (On Trig)`, `1 = Cyclic (Interval)` |
| `2..3` | `RegistrationType` | `0 = None`, `1 = OnConnect` (`2, 3` từ chối mã lỗi trường không hợp lệ) |
| `4..5` | `PayloadMode` | `2 = Custom` (`0, 1, 3` từ chối — `Raw` đã bỏ hoàn toàn) |
| `6..15` | `Reserved` | Bắt buộc ghi `0` |

### 7.4. Chân Logic Graph & Quy tắc `IsWiredFromCanvas` trên App
- **Chân Logic Graph:** Inputs `Trig` + `0..8` chân (`JSON Fields` / `Custom Tokens`, fallback `Data`); Outputs `Conn`, `Busy`, `Done`, `Err`.
- **Single Source of Truth:** Chân đã nối dây trên Logic Graph tự động khóa ComboBox Tag & nút xóa trong Dialog (`IsWiredFromCanvas`).



