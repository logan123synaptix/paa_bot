# SynaptixFactoryTool — Công cụ nạp khóa xuất xưởng STM32

Công cụ nạp phân vùng bảo mật 256-byte (SPLC Security Partition v2.0) qua ST-LINK và kiểm tra bắt tay Secure Tunnel (`FC 0x64`) cho các dòng thiết bị SynaptiX PLC / Remote I/O.

---

## 1. Yêu cầu hệ thống

- **Hệ điều hành:** Windows 10 / Windows 11 (64-bit). *(Đã đóng gói sẵn .NET 8 Runtime bên trong `.exe`, không cần cài thêm).*
- **Phần mềm nạp ST:** Cài đặt **STM32CubeProgrammer** (bản mới nhất từ STMicroelectronics) ở thư mục mặc định (`C:\Program Files\STMicroelectronics\STM32Cube\STM32CubeProgrammer\bin\STM32_Programmer_CLI.exe`) và driver **ST-LINK**.

---

## 2. Cấu trúc thư mục phân phối

```text
SynaptixFactoryTool/
├── SynaptixFactoryTool.exe   # Chương trình chính (chạy trực tiếp)
├── README.md                 # Tài liệu hướng dẫn này
└── Keys/                     # Thư mục chứa bộ khóa gốc cố định đồng bộ với SynaptixIDE
    ├── dev_root_ca_priv.pem  # Khóa bí mật Root CA (chỉ dùng tại trạm nạp)
    ├── dev_root_ca_pub.pem   # Khóa công khai Root CA
    ├── dev_keys.h            # Header C đồng bộ cho đội Firmware (nếu cần)
    └── DevKeys.cs            # Khóa C# đồng bộ với SynaptixIDE
```

> **Lưu ý quan trọng về bảo mật & đồng bộ:**
> - **Không xóa hoặc tự ý đổi bộ khóa trong thư mục `Keys/`** nếu chưa có chỉ định cập nhật đồng bộ cùng `SynaptixIDE`.
> - Khi mở `SynaptixFactoryTool.exe`, công cụ sẽ tự động nạp sẵn khóa trong thư mục `Keys/` cạnh file `.exe`.
> - Mỗi lần nạp một board mới, công cụ **giữ nguyên bộ khóa gốc** và chỉ cấp cặp khóa riêng + chứng chỉ `DeviceCert (144 B)` gắn với `MCU_UID` 12-byte của chip đó.

---

## 3. Quy trình nạp khóa cho từng mạch (3 bước)

1. **Kết nối phần cứng:** Cắm mạch nạp **ST-LINK** vào cổng SWD của board STM32 và cấp nguồn cho board.
2. **Mở `SynaptixFactoryTool.exe`:**
   - Kiểm tra dòng tóm tắt ở thanh dưới cùng đã hiển thị đúng tên file `Khóa gốc` (mặc định tự nhận từ `Keys/`).
   - Nếu cần đổi sang Firmware khác, chọn **Cài đặt...** để trỏ tới file `.bin` / `.hex` (hoặc để trống nếu chỉ nạp phân vùng khóa bảo mật 256 B).
3. **Chọn chế độ kiểm tra sau nạp & Bấm nạp:**
   - *Chỉ nạp qua ST-LINK:* Nạp phân vùng bảo mật + kiểm tra CRC-32.
   - *Kiểm tra qua Modbus TCP / USB-CDC (COM):* Sau khi nạp sẽ bắt tay thử (`SubFC 0x01/0x02`) với board để xác nhận khóa hoạt động.
   - *Giả lập ST-LINK + Mạch:* Dùng để kiểm tra phần mềm mà không cần cắm mạch thật.
   - Bấm **Nạp khóa & Kiểm tra mạch** và chờ 3 bước báo xanh hoàn tất.

---

## 4. Xử lý sự cố thường gặp

| Hiện tượng | Nguyên nhân & Cách xử lý |
| :--- | :--- |
| **Không tìm thấy `STM32_Programmer_CLI.exe`** | Cài đặt `STM32CubeProgrammer` từ ST, hoặc mở **Cài đặt...** để trỏ trực tiếp tới file `STM32_Programmer_CLI.exe`. |
| **Lỗi kết nối ST-LINK** | Kiểm tra dây SWD (`SWDIO`, `SWCLK`, `GND`), nguồn cấp board, và đảm bảo không có phần mềm khác (STM32CubeIDE / CubeProgrammer GUI) đang chiếm ST-LINK. |
| **Lỗi không đọc/ghi được chip (`PRODUCT_STATE Closed`)** | Chip đã bị khóa bảo vệ SWD ở lần nạp trước; cần mở khóa qua quy trình Debug Authentication của ST. |
| **Bắt tay thử báo lỗi `vendor_token` / chứng chỉ** | Kiểm tra lại Firmware trên board và App đang dùng đúng cùng một bộ khóa trong `Keys/`. |
