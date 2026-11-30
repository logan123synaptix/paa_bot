# 1. Không gian Hệ thống — System (`Ctrl+1`)

<div class="doc-meta-bar">
  <span><strong>Mã tài liệu:</strong> SYNX-DOC-WS-001</span>
  <span><strong>Không gian làm việc:</strong> Tab 1 &bull; Phím tắt <code>Ctrl+1</code></span>
  <span><strong>Phạm vi:</strong> Cấu hình Tham số Hệ thống, Ngoại vi Truyền thông &amp; Quản trị Kết nối Thiết bị</span>
  <span><strong>Tiêu chuẩn:</strong> IEC/IEEE 82079-1 &bull; ANSI/ISA-101 &bull; IEC 61131-3</span>
</div>

---

## 1. Mục đích & Vai trò Vận hành

**Không gian Hệ thống — System Workspace** (`Ctrl+1`) là trung tâm quản trị cấu hình hệ thống, thiết lập bus truyền thông công nghiệp và giám sát kết nối thiết bị của SynaptiX IDE. Mọi thiết bị phần cứng trong hệ sinh thái SynaptiX—từ module I/O phân tán (Remote I/O), bộ ghi dữ liệu (Data Logger), bộ chuyển đổi giao thức (Gateway) đến bộ truyền tin chuyên dụng (DTU)—đều quản lý toàn bộ tham số ngoại vi tại không gian này.

Xét theo vòng đời kỹ thuật nhà máy, **System Workspace** đảm nhiệm 4 vai trò cốt lõi:

1. **Quản trị Kết nối & Lựa chọn Kênh Truyền thông (`F4`):** Chuyển đổi tức thời giữa cáp lập trình nối tiếp cục bộ (USB CDC), mạng Ethernet/Wi-Fi công nghiệp (Modbus TCP) và bộ mô phỏng chu kỳ chính xác tích hợp (`SIMULATOR (VIRTUAL)`), đi kèm cơ chế tự động khôi phục phiên khi đường truyền gián đoạn tạm thời.
2. **Khai phá Năng lực Phần cứng (`HardwareCapabilities`):** Tự động truy vấn thiết bị mục tiêu để nhận diện lớp phần cứng (`DeviceClass`), biến thể I/O (`DeviceVariant`), chuẩn firmware và hạn mức bộ nhớ. Hệ thống tự động kích hoạt hoặc ẩn các phân hệ ngoại vi tương ứng, bảo đảm giao diện phản ánh trung thực 100% năng lực vật lý của thiết bị.
3. **Cấu hình Ngoại vi Mạng & IoT Hợp nhất (3 Cột):** Cung cấp giao diện trực quan cấu hình 6 phân hệ truyền thông: **RS-485 Modbus**, **Wi-Fi**, **MQTT Cloud Uplink**, **HTTP REST Client**, **Raw TCP Socket** và **Zigbee Wireless Mesh**.
4. **Giám sát Khung truyền Thời gian thực (Live Wire Frame Inspector):** Tích hợp bộ bắt và giải mã gói tin truyền thông trực tiếp, hiển thị từng byte nhị phân Hex, mã hàm Function Code, kiểm tra lỗi CRC và đo độ trễ đường truyền (Latency) giúp kỹ sư chẩn đoán sự cố ngay tại tủ điện mà không cần máy hiện sóng hay thiết bị bắt gói tin rời.

::: tip TỰ ĐỘNG ẨN TAB CHO THIẾT BỊ KHÔNG CÓ NGOẠI VI TRUYỀN THÔNG
Đối với các dòng thiết bị không trang bị ngoại vi truyền thông (ví dụ module Remote I/O cơ bản không mạng), Tab **Hệ thống** sẽ tự động ẩn hoàn toàn khỏi thanh điều hướng (`HasSystemTab == false`). Khi đó, SynaptiX IDE sẽ mở trực tiếp vào Tab **Sơ đồ Logic** (`Ctrl+2`) để kỹ sư bắt đầu lập trình FBD ngay lập tức.
:::

---

## 2. Bố cục Trực quan & Kiến trúc 3 Cột (System Workspace Anatomy)

Phần thân chính của **System Workspace** được thiết kế theo kiến trúc 3 cột công nghiệp chuẩn ANSI/ISA-101, tối ưu hóa thao tác cấu hình từ trái qua phải:

![Không gian Cấu hình Hệ thống SynaptiX IDE](/images/synaptix_system_workspace.png)

### Bảng Phân vùng Kiến trúc 3 Cột

| Phân vùng Giao diện | Chiều rộng / Vị trí | Thành phần Trọng tâm | Vai trò Vận hành |
| :--- | :--- | :--- | :--- |
| **Cột 1: Điều hướng Phân hệ (Subsystems Nav)** | `220px` &bull; Trái | Danh sách 6 phân hệ ngoại vi kèm huy hiệu trạng thái & nút **Lưu Cấu hình** | Cho phép chuyển mạch nhanh giữa các bus truyền thông (`RS-485`, `Wi-Fi`, `MQTT`, `HTTP`, `TCP`, `Zigbee`). Tự động hiển thị/ẩn dựa theo cờ năng lực phần cứng của thiết bị. |
| **Cột 2: Biểu mẫu Tham số (Parameter Form)** | Linh hoạt &bull; Giữa | Bảng thiết lập cổng, tốc độ Baud, danh sách quét thanh ghi, thông số mạng IP và chứng chỉ | Cung cấp các trường nhập dữ liệu tích hợp cơ chế bảo vệ chống nhập sai (Bad-Data Defense), chuyển mạch chế độ Master/Slave và bộ chọn định dạng dữ liệu. |
| **Cột 3: Giám sát Ngữ cảnh (Live Context Inspector)** | `340px` &bull; Phải | Bắt gói tin Hex thời gian thực, sơ đồ chân đấu dây nhanh & đo tải đường truyền | Hiển thị chuỗi TX/RX thực tế trên đường truyền, mã lỗi CRC, ước tính dung lượng gói tin và sơ đồ đấu dây chân chống nhiễu. |

---

## 3. Ma trận 6 Phân hệ Ngoại vi Truyền thông

Tùy theo cấu hình phần cứng mục tiêu, Tab Hệ thống cung cấp các phân hệ chuyên biệt:

```mermaid
flowchart LR
    subgraph Target["Thiết bị Phần cứng Mục tiêu"]
        direction TB
        HW["SynaptiX Hardware<br/>(Remote IO / Gateway / DTU)"]
    end

    subgraph Subsystems["6 Phân hệ Ngoại vi trong System Workspace"]
        direction TB
        S1["01. RS-485 Modbus<br/>Master / Slave / Passthrough"]
        S2["02. Wi-Fi Network<br/>Station / SoftAP / Static IP"]
        S3["03. MQTT Cloud Uplink<br/>AWS IoT / EMQX / TLS mTLS"]
        S4["04. HTTP REST Client<br/>POST / PUT Webhook Uplink"]
        S5["05. Raw TCP Socket<br/>Industrial Client Socket"]
        S6["06. Zigbee Wireless Mesh<br/>Coordinator / Router / Leaves"]
    end

    HW --> S1
    HW --> S2
    HW --> S3
    HW --> S4
    HW --> S5
    HW --> S6
```

### 3.1. Phân hệ `01. RS-485 Modbus`
- **Chế độ Modbus Master:** Quét định kỳ danh sách cảm biến, đồng hồ điện năng, biến tần (`Slave ID 1..247`, hàm đọc `FC01..FC04`, ghi `FC05..FC16`, kiểu dữ liệu `INT16`, `UINT16`, `INT32`, `REAL/Float32`, `BOOL`, đảo thứ tự byte `ABCD`, `CDAB`, `BADC`, `DCBA`).
- **Chế độ Modbus Slave:** Cấu hình trạm ngoại vi phục vụ hệ thống SCADA/HMI trung tâm đọc ghi thanh ghi theo [Bản đồ Thanh ghi SCADA Cố định](/vi/tools/rs485-and-scada-slave).
- **Chế độ Truyền Trong suốt (Passthrough):** Bắt và chuyển tiếp toàn bộ luồng byte thô (cân điện tử, đầu đọc barcode) dựa theo khoảng ngắt khung `FrameTimeoutDelayMs` (`20 ms`).

### 3.2. Phân hệ `02. Wi-Fi Network`
- Hỗ trợ băng tần 2.4 GHz chuẩn công nghiệp.
- Chế độ **Station (STA)** kết nối vào mạng Wi-Fi nhà máy hoặc **SoftAP** phục vụ bảo trì tại chỗ.
- Cấu hình linh hoạt giữa **DHCP** tự động và **IP Tĩnh (Static IPv4)** (`IP`, `Subnet Mask`, `Gateway`, `Primary/Secondary DNS`).
- Quét và hiển thị cường độ tín hiệu sóng không dây (`dBm`) kèm địa chỉ MAC phần cứng.

### 3.3. Phân hệ `03. MQTT Cloud Uplink`
- Kết nối tới Broker trung tâm (AWS IoT Core, ThingsBoard, EMQX, HiveMQ, Mosquitto).
- Cổng kết nối tiêu chuẩn `1883` (TCP không mã hóa) và `8883` (Bảo mật TLS với chứng chỉ Root CA / mutual TLS mTLS).
- Cấu hình Publish Topic, Subscribe Topic, mức chất lượng dịch vụ (`QoS 0/1/2`), cờ lưu trữ `Retain`.
- Thiết lập bản tin di chúc **Last Will and Testament (LWT)** báo cáo sự cố ngắt kết nối đột ngột của thiết bị.

### 3.4. Phân hệ `04. HTTP REST Client`
- Đẩy dữ liệu trực tiếp lên các Web API / Webhook máy chủ doanh nghiệp (ERP, MES, Cloud Ingestion).
- Phương thức hỗ trợ: `POST` hoặc `PUT` chuẩn RFC 9110.
- Thiết lập Custom Headers (ví dụ: `Authorization: Bearer <token>`, `Content-Type: application/json`).
- Kích hoạt gửi định kỳ theo chu kỳ giây hoặc tức thời khi có biến động dữ liệu (`OnDataChanged`).

### 3.5. Phân hệ `05. Raw TCP Socket`
- Tạo kết nối Socket TCP/IP công nghiệp thuần túy tới máy chủ giám sát nội bộ hoặc trạm thu thập dữ liệu tập trung.
- Cơ chế Heartbeat Ping định kỳ giữ phiên sống (Keep-Alive) qua mạng không dây 4G/LTE.
- Tự động kết nối lại khi đứt kết nối (`Auto Reconnect Delay`).

### 3.6. Phân hệ `06. Zigbee Wireless Mesh`
- Quản trị nút điều phối mạng **Zigbee Coordinator** gắn trên thiết bị.
- Giám sát cây tô-pô mạng dạng Mesh: các trạm lặp (Routers) và nút cảm biến đầu cuối (End-Devices).
- Thu nhận dữ liệu không dây từ các cảm biến nhiệt độ, áp suất, độ ẩm phân tán và ánh xạ tự động vào [Danh mục Biến — Tag Catalog](/vi/workspaces/tag-catalog-tab).

---

## 4. Thanh Kết nối Nhanh & Lệnh Quản trị Thiết bị (Menu Device)

### 4.1. Thanh Kết nối Nhanh (Top Quick-Connect Bar)
Nằm ngay dưới thanh menu chính, cho phép thao tác kết nối tức thì:
- **Nút chuyển đổi giao thức:** Gạt chọn giữa `USB CDC` (cáp nối tiếp) và `Modbus TCP` (mạng Ethernet).
- **Bộ chọn Cổng:** Liệt kê các cổng COM hiện hành, mục ảo `SIMULATOR (VIRTUAL)` hoặc ô nhập địa chỉ `Host : Port`.
- **Nút Kết nối / Ngắt kết nối (`F4`):** Khởi tạo hoặc ngắt phiên kết nối.
- **Huy hiệu trạng thái:** Phản hồi 5 trạng thái tất định: `Disconnected` (Xám), `Connecting` (Cam), `Connected` (Xanh lá chuẩn ISA-101), `Reconnecting` (Vàng chớp nháy), `Restarting` (Xanh dương).

### 4.2. Các Lệnh Quản trị Thiết bị Cốt lõi
- **Đọc Cấu hình từ Thiết bị (`F6` — Upload from Device):** Tải toàn bộ cấu hình mạng, bảng quét RS-485 và thuật toán logic đang lưu trên Flash vi điều khiển về SynaptiX IDE.
- **Nạp Cấu hình Nguyên tử (`Ctrl+F5` — Atomic Deploy):** Biên dịch và nạp đồng thời cấu hình hệ thống cùng tập luật điều khiển xuống bộ nhớ thiết bị theo quy trình 2 pha an toàn tuyệt đối.
- **Đồng bộ Đồng hồ RTC (`Sync Clock`):** Đọc và ghi đồng thời chuẩn thời gian Epoch UTC kèm độ lệch múi giờ xuống vi mạch RTC tích hợp trên phần cứng (hoặc bộ đếm `SysTick`).
- **Khởi động lại Mềm (`Soft Reboot`):** Gửi mã lệnh khởi động lại vi điều khiển mà không cần rút nguồn điện tủ điều khiển.
- **Khôi phục Cài đặt Gốc (`Factory Reset`):** Xóa toàn bộ cấu hình trên bộ nhớ Flash và đưa thiết bị về trạng thái xuất xưởng (yêu cầu xác nhận an toàn 2 bước).

---

## 5. Quy trình Thao tác Chuẩn từng Bước

### Quy trình 5.1: Kết nối và Khởi tạo Cấu hình Hệ thống

```mermaid
sequenceDiagram
    autonumber
    actor Engineer as Kỹ sư Tự động hóa
    participant IDE as SynaptiX IDE (Tab System)
    participant Target as Thiết bị Phần cứng (Target MCU)

    Engineer->>IDE: Cắm cáp, chọn USB CDC / TCP và nhấn F4
    IDE->>Target: Bắt tay kết nối (Handshake & Read Hardware Capabilities)
    Target-->>IDE: Trả về DeviceClass, Variant, FW Version, Cờ ngoại vi
    IDE->>IDE: Hiển thị trạng thái Connected, lọc các phân hệ hợp lệ
    Engineer->>IDE: Cấu hình tham số RS-485 / Wi-Fi / MQTT
    Engineer->>IDE: Nhấn Save Configuration & nhấn Ctrl+F5 (Deploy)
    IDE->>Target: Nạp cấu hình nguyên tử xuống Flash ROM
    Target-->>IDE: Xác nhận Checksum hợp lệ & kích hoạt vận hành
```

1. Nhấn `Ctrl+1` để mở **Không gian Hệ thống (System Workspace)**.
2. Trên **Thanh Kết nối Nhanh**, chọn cổng kết nối (`COMx` hoặc địa chỉ IP) rồi nhấn `F4`.
3. Kiểm tra huy hiệu chuyển sang `Connected` (màu xanh lá) và quan sát danh sách các phân hệ ngoại vi hợp lệ được mở ở cột bên trái.
4. Chọn phân hệ cần cấu hình (ví dụ `RS-485 Modbus`), nhập các thông số Baudrate, Parity và khai báo danh sách cảm biến cần đọc.
5. Quan sát khung **Live Wire Frame Inspector** ở cột phải để xác nhận các gói tin TX/RX phản hồi tốt (mã lỗi CRC OK, độ trễ thấp).
6. Nhấn nút **Lưu Cấu hình**, sau đó nhấn `Ctrl+F5` để nạp toàn bộ tham số xuống phần cứng.

---

## 6. Thực hành Kỹ thuật Tốt nhất & An toàn Vận hành

::: warning KHÔNG THAY ĐỔI ĐỊA CHỈ IP HOẶC BAUDRATE KHI ĐANG VẬN HÀNH DÂY CHUYỀN
Việc thay đổi tốc độ truyền UART RS-485 hoặc chuyển đổi từ IP Tĩnh sang DHCP sẽ lập tức ngắt quãng luồng truyền thông hiện tại của trạm. Hãy chỉ thực hiện thay đổi tham số mạng trong các khung giờ bảo trì hoặc khi dây chuyền đang ở trạng thái dừng an toàn (Safe Stop).
:::

- **Kiểm tra Trở Đầu cuối RS-485 (120 $\Omega$):** Đảm bảo gạt bật công tắc trở đầu cuối 120 $\Omega$ tại hai điểm mút xa nhất của tuyến cáp RS-485 và tắt điện trở tại các trạm trung gian để triệt tiêu sóng phản xạ gây lỗi CRC.
- **Sử dụng Chức năng Đọc Cấu hình (`F6`) Trước khi Can thiệp:** Luôn luôn nhấn `F6` để tải bản cấu hình đang lưu trên thiết bị về máy tính làm bản lưu trữ dự phòng (Backup) trước khi nạp cấu hình mới.
- **Bảo mật Chứng chỉ MQTT TLS:** Khi đưa thiết bị vào mạng Internet, luôn sử dụng cổng bảo mật `8883` với chứng chỉ CA và khóa riêng tư mTLS để ngăn chặn các cuộc tấn công nghe lén hoặc giả mạo lệnh điều khiển.

---

## Tài liệu Liên quan

- [Tổng quan Hệ sinh thái & Cấu hình Thiết bị](/vi/concepts/ecosystem-overview)
- [2. Sơ đồ Logic — Logic Graph (`Ctrl+2`)](/vi/workspaces/logic-graph-tab)
- [3. Danh mục Biến — Tag Catalog (`Ctrl+3`)](/vi/workspaces/tag-catalog-tab)
- [6. Triển khai — Deploy (`Ctrl+6`)](/vi/workspaces/deploy-tab)
- [Cấu hình RS-485 & Bản đồ SCADA Slave](/vi/tools/rs485-and-scada-slave)
- [Cấu hình MQTT TLS & Mạng Wi-Fi](/vi/tools/mqtt-and-wifi-config)
- [Hướng dẫn Cấu hình Dòng Thiết bị DTU](/vi/tools/dtu-gateway-studio)
- [Mạng Không dây Zigbee Mesh](/vi/tools/zigbee-mesh-config)
