# Bảo mật & Mật khẩu Bảo vệ Thiết bị

<div class="doc-meta-bar">
  <span><strong>Mã tài liệu:</strong> SYNX-DOC-TOOL-007</span>
  <span><strong>Đường dẫn Menu:</strong> <code>Thiết bị → Bảo mật &amp; Mật khẩu thiết bị...</code></span>
  <span><strong>Phạm vi:</strong> Kết nối trực tuyến <code>USB CDC</code> &amp; <code>Modbus TCP</code></span>
</div>

SynaptiX IDE cho phép kỹ sư vận hành và quản trị viên nhà máy khóa bảo vệ **Bộ Điều khiển SynaptiX** bằng **Mật khẩu Thiết bị**, giúp ngăn chặn việc nạp đè chương trình trái phép, thay đổi thông số mạng hoặc đọc ngược cấu hình logic từ phần cứng tại hiện trường.

::: info Phạm vi Bảo vệ của Mật khẩu Thiết bị
Mật khẩu thiết bị bảo vệ **quyền truy cập trực tuyến vào phần cứng** trên cả hai giao thức `USB CDC` và `Modbus TCP`. Khi đã kích hoạt trên bộ điều khiển, mọi máy trạm khi bấm kết nối (`F4`) đều phải nhập đúng mật khẩu mới có thể mở khóa các thao tác kỹ thuật.
:::

---

## 1. Mở Hộp thoại Quản lý Mật khẩu Thiết bị

1. Kết nối SynaptiX IDE với bộ điều khiển đích (`F4`) qua `USB CDC` hoặc `Modbus TCP`.
2. Trên thanh menu chính phía trên, chọn **Thiết bị (Device) → Bảo mật & Mật khẩu thiết bị...**.
3. Quan sát thanh trạng thái ở đầu hộp thoại **SynaptiX Security — Mật khẩu thiết bị**:
   - **Chấm xanh lá (`Kết nối bảo mật đang hoạt động`):** Phiên kết nối đã sẵn sàng cho phép đặt, đổi hoặc xóa mật khẩu.
   - **Chấm vàng cảnh báo (`Kết nối hiện tại chưa bật bảo mật`):** Cần kết nối với thiết bị phần cứng có hỗ trợ phiên bảo mật trước khi cấu hình mật khẩu.

![Hộp thoại Quản lý Mật khẩu Bảo vệ Thiết bị trên SynaptiX IDE](/images/synaptix_device_password_config.png)

---

## 2. Đặt Mới hoặc Đổi Mật khẩu Thiết bị

Sử dụng khung bên trái (**Đặt hoặc đổi mật khẩu thiết bị**) để khóa bảo vệ thiết bị mới hoặc đổi sang mật khẩu mới khi đang trong phiên đã xác thực:

1. Nhập mật khẩu mong muốn vào ô **Mật khẩu mới**.
2. Nhập lại chính xác mật khẩu đó vào ô **Xác nhận mật khẩu mới**.
3. Nhấn **Lưu mật khẩu**.
4. Xác nhận thông báo màu xanh thành công (`Đã lưu mật khẩu thiết bị thành công.`).

::: tip Quy tắc Kiểm tra Hợp lệ
- Cả hai ô **Mật khẩu mới** và **Xác nhận mật khẩu mới** đều không được để trống và phải khớp nhau hoàn toàn; nếu sai lệch, IDE sẽ báo lỗi ngay trên hộp thoại và không gửi lệnh xuống thiết bị.
:::

---

## 3. Mở khóa Khi Kết nối Thiết bị Có Mật khẩu (`F4`)

Khi bạn nhấn kết nối (`F4`) tới một bộ điều khiển đã được đặt mật khẩu bảo vệ:

1. SynaptiX IDE sẽ tự động bật hộp thoại **Bảo mật truy cập thiết bị** yêu cầu nhập mật khẩu mở khóa.
2. Nhập đúng mật khẩu thiết bị và xác nhận.
3. Sau khi xác thực thành công, toàn bộ tính năng trực tuyến—bao gồm **Nạp chương trình (`Ctrl+F5`)**, **Đọc ngược từ thiết bị (`F6`)**, **Live Watch (`Ctrl+7`)** và **Live Debug (`F8`)**—sẽ hoạt động bình thường trong suốt phiên kết nối.
4. Nếu nhấn **Hủy (Cancel)**, phiên kết nối sẽ dừng an toàn mà không làm ảnh hưởng đến thiết bị đang chạy.

![Hộp thoại Yêu cầu Mật khẩu Mở khóa Kết nối PLC](/images/synaptix_plc_password_prompt.png)

---

## 4. Gỡ bỏ (Xóa) Mật khẩu Thiết bị

Khi cần đưa thiết bị về trạng thái mở khóa để kiểm thử tại xưởng hoặc bàn giao không khóa mật khẩu, sử dụng khung bên phải (**Gỡ bỏ mật khẩu thiết bị**) khi đang kết nối:

1. Mở **Thiết bị (Device) → Bảo mật & Mật khẩu thiết bị...**.
2. Nhập mật khẩu đang dùng vào ô **Mật khẩu hiện tại**.
3. Nhấn **Xóa mật khẩu**.
4. Xác nhận thông báo màu xanh (`Đã xóa mật khẩu bảo vệ thiết bị.`). Từ các lần kết nối (`F4`) tiếp theo, thiết bị sẽ không còn hỏi mật khẩu.

---

## 5. Xử lý Sự cố & Lưu ý Vận hành

| Thông báo / Tình huống | Ý nghĩa & Hướng xử lý |
| :--- | :--- |
| **Khóa tạm thời (`LockedOut`)** | Nhập sai mật khẩu nhiều lần liên tiếp sẽ kích hoạt cơ chế khóa tạm thời trên thiết bị. Hãy chờ hết thời gian khóa rồi thử lại với mật khẩu chính xác. |
| **Firmware chưa hỗ trợ (`NotSupported`)** | Bộ điều khiển đang chạy firmware đời cũ (Giai đoạn 1) chưa hỗ trợ lệnh mật khẩu thiết bị (`mã 0x06`). Cần nâng cấp firmware thiết bị để sử dụng tính năng này. |
| **Quên mật khẩu thiết bị** | Để đảm bảo an ninh công nghiệp, mật khẩu không thể đọc ngược dưới dạng chữ rõ từ phần cứng. Kỹ sư bắt buộc phải lưu lại mật khẩu đã cài đặt vào **biên bản bàn giao nghiệm thu (FAT / SAT)** của tủ điện. |

---

## Tài liệu Liên quan

- [6. Triển khai Nguyên tử (`Ctrl+F5`)](/vi/workspaces/deploy-tab)
- [Dự án Đầu tiên trong 10 Phút](/vi/getting-started/quickstart-first-project)
- [Bảng Mã lỗi & Chẩn đoán Sự cố](/vi/appendices/error-codes-and-troubleshooting)
