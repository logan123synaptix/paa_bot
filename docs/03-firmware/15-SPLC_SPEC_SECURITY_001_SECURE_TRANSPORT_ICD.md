# SPLC-SPEC-SECURITY-001: SynaptiX Secure Transport & Mutual Ecosystem Authentication Protocol (Wire Contract ICD)

**Tài liệu:** `SPLC-SPEC-SECURITY-001`  
**Phiên bản:** `2.0` (Nâng cấp Asymmetric Factory PKI & Modbus FC `0x64` Encapsulation)  
**Trạng thái:** `OFFICIAL SPECIFICATION`  
**Tiêu chuẩn liên quan:** `IEC 62443-4-2` (An ninh mạng Hệ thống Tự động hóa Công nghiệp), `RFC 8439` (ChaCha20-Poly1305 AEAD), `NIST SP 800-56A Rev 3` (ECDH P-256), `FIPS 186-5` (ECDSA P-256), `RFC 5869` (HKDF-SHA256)  
**Đối tượng:** Kỹ sư Firmware STM32 (C/C++), Kỹ sư Phần mềm SynaptiX Studio (`.NET 8 C#` & `SimplePLC.NativeSecurity.dll`)  
**Tài liệu kiến trúc liên quan:** [`09-SPLC_SPEC_APP_SECURITY_AND_ANTI_CLONE_ARCHITECTURE.md`](../01-architecture/09-SPLC_SPEC_APP_SECURITY_AND_ANTI_CLONE_ARCHITECTURE.md)

---

## 1. Mục Đích & Bối Cảnh Bảo Vệ (Threat Modeling & Objectives)

Hệ sinh thái tự động hóa **SynaptiX** bao gồm phần mềm lập trình **SynaptiX IDE (SimplePLC Studio)** và dòng điều khiển biên công nghiệp chạy trên nền vi điều khiển **STM32 MCU**.

Tiêu chuẩn **SPLC-SPEC-SECURITY-001 v2.0** xác lập giao thức truyền thông an ninh khép kín đáp ứng **4 mục tiêu cốt lõi**:

1. **Che giấu tuyệt đối giao thức (Dark Tunnel / Anti-Sniffing):**
   - Toàn bộ dữ liệu kênh kỹ thuật `IDE ↔ PLC` (nạp rule 32-byte, cấu hình MQTT/WiFi/DTU, Live Watch, Diagnostics) được mã hóa bằng **ChaCha20-Poly1305 AEAD** với khóa phiên tạm thời (**Forward Secrecy**).
2. **Khóa chống phần cứng nhái bằng PKI Bất đối xứng (Asymmetric Anti-Hardware Cloning):**
   - Nâng cấp từ v1.0: Thay thế khóa đối xứng `MASTER_PRODUCTION_KEY` bằng **Factory Root CA (ECDSA P-256)**.
   - SynaptiX IDE chỉ nhúng **Root CA Public Key** trong `SimplePLC.NativeSecurity.dll`. Ngay cả khi đối thủ dịch ngược hoàn toàn App, họ cũng **không thể tạo chứng chỉ giả cho bo mạch clone**.
3. **Khóa chống ứng dụng lạ & Bảo vệ IP khách hàng (Anti-Unauthorized App & PLC Password):**
   - MCU xác thực App qua `vendor_token` (tính trong Native C++ DLL). Gói tin không hợp lệ bị **Silent Drop**.
   - Hỗ trợ **PLC Access Password** (tùy chọn) bên trong Secure Tunnel để khóa đọc ngược rule/cấu hình của khách hàng.
4. **Chống tấn công phát lại & Tương thích Fieldbus (Anti-Replay & Dual-Transport):**
   - Dùng `Monotonic Packet Counter (UINT64)` + `Poly1305 Tag (16B)`.
   - Hỗ trợ đóng gói qua **Custom Modbus Function Code `0x64`** để dùng chung bus RS-485 / Modbus TCP với các thiết bị Modbus chuẩn (đồng hồ điện, biến tần, HMI) mà không xung đột khung truyền.

---

## 2. Ngăn Xếp Mật Mã Lõi (Cryptographic Stack v2.0)

```
┌────────────────────────────────────────────────────────────────────────┐
│                     SYNAPTIX CRYPTO STACK v2.0                         │
├────────────────────────┬───────────────────────────────────────────────┤
│ Xác thực Phần cứng     │ • ECDSA NIST P-256 (FIPS 186-5)               │
│ (Asymmetric PKI)       │ • Offline Factory Root CA ➔ Device Cert (UID) │
├────────────────────────┼───────────────────────────────────────────────┤
│ Giai đoạn Bắt tay      │ • Trao đổi khóa: Ephemeral ECDH NIST P-256    │
│ (Handshake Phase)      │ • Dẫn xuất khóa: HKDF-SHA256 (RFC 5869)       │
│                        │ • Xác thực App: HMAC-SHA256 Vendor Token      │
├────────────────────────┼───────────────────────────────────────────────┤
│ Giai đoạn Vận chuyển   │ • Mã hóa đối xứng: ChaCha20 (RFC 8439)        │
│ (Transport Tunnel)     │ • Xác thực toàn vẹn: Poly1305 MAC (16 bytes)  │
│                        │ • Vector khởi tạo: 12-byte Monotonic Nonce    │
├────────────────────────┼───────────────────────────────────────────────┤
│ Thực thi & Lưu trữ     │ • STM32: PKA (P-256) + HASH + Flash RDP2      │
│                        │ • Studio: SimplePLC.NativeSecurity.dll (C++20)│
└────────────────────────┴───────────────────────────────────────────────┘
```

---

## 3. Quy Trình Bắt Tay Xác Thực 2 Chiều (2-Way Handshake Protocol v2.0)

```mermaid
sequenceDiagram
    autonumber
    participant Studio as SynaptiX IDE (NativeSecurity.dll)
    participant Bus as USB-CDC / RS-485 / TCP
    participant MCU as STM32 Firmware (RDP2)

    Note over Studio: Bước 1: Lấy Chứng chỉ Thiết bị (có thể cache theo UID khi Re-key)
    Studio->>Bus: FC 0x64 SubFC 0x04 (GetDeviceCert, 2B Req)
    Bus->>MCU: UART/TCP RX
    MCU->>Bus: SPLC_DeviceCert_t (144 Bytes, Tổng khung RTU = 149B <= 256B)
    Bus->>Studio: Rx Buffer
    Note over Studio: Xác minh chữ ký Factory Root CA trên DeviceCert

    Note over Studio: Bước 2: Sinh Ephemeral ECDH Keypair (P-256)<br/>Sinh app_salt (16B) & vendor_token (8B)
    Studio->>Bus: SPLC_HandshakeReq_t (92 Bytes, SOF 0x53 0x48 / SubFC 0x01)
    Bus->>MCU: UART/TCP RX

    Note over MCU: 1. Xác minh vendor_token. Sai ➔ SILENT DROP.<br/>2. Sinh MCU Ephemeral ECDH Keypair & mcu_salt (16B).<br/>3. Tính SharedSecret = ECDH(mcu_priv, app_pub).<br/>4. Dẫn xuất SessionKey = HKDF-SHA256(SharedSecret, app_salt||mcu_salt).<br/>5. Ký ECDSA Challenge Sig bằng DevicePrivateKey.

    MCU->>Bus: SPLC_HandshakeResp_t (148 Bytes, SOF 0x53 0x53 / SubFC 0x02)
    Bus->>Studio: Rx Buffer

    Note over Studio: 1. Xác minh mcu_challenge_sig bằng device_cert.device_pubkey.<br/>2. Tính SharedSecret & SessionKey bên trong Native C++ DLL.

    alt Xác thực PKI & Challenge Thành Công
        Note over Studio,MCU: ACTIVE SECURE TUNNEL (ChaCha20-Poly1305)
        Studio->>MCU: Encrypted Modbus Frame (SOF 0x53 0x58 / FC 0x64)
    else Chứng chỉ giả hoặc sai chữ ký
        Note over Studio: Ngắt kết nối & Báo lỗi "Thiết bị không chính hãng"
    end
```

---

## 4. Định Dạng Khung Bắt Tay (Handshake Frame Formats — v2.0)

### 4.1. Gói Tin 1: Yêu Cầu Bắt Tay từ App (`SPLC_HandshakeReq_t`)
Kích thước cố định: **92 bytes** (Little-Endian cho trường số nguyên khung Header, Big-Endian cho tọa độ ECC/Modbus bên trong).

| Byte Offset | Tên Trường | Kiểu Dữ Liệu | Giá Trị / Ý Nghĩa |
| :---: | :--- | :---: | :--- |
| `0..1` | `magic_sof` | UINT16 | `0x4853` (Little-Endian của `'S'`, `'H'`: `0x53`, `0x48`). |
| `2` | `protocol_version` | UINT8 | `0x02` (Phiên bản giao thức bảo mật V2.0 — PKI). |
| `3` | `reserved` | UINT8 | `0x00` (Dự phòng căn lề byte). |
| `4..67` | `app_pubkey_xy` | UINT8[64] | Tọa độ $X$ (32 bytes) và $Y$ (32 bytes) của App Ephemeral Public Key trên NIST P-256. |
| `68..83` | `app_salt` | UINT8[16] | Chuỗi ngẫu nhiên 128-bit do CSPRNG trong `NativeSecurity.dll` sinh ra. |
| `84..91` | `vendor_token` | UINT8[8] | 64-bit HMAC-SHA256(`app_salt \|\| app_pubkey_xy`, `SYNAPTIX_VENDOR_SECRET`)[0..7]. |

### 4.2. Cấu Trúc Chứng Chỉ Thiết Bị (`SPLC_DeviceCert_t` — Trả về qua `SubFC 0x04`)
Kích thước cố định: **144 bytes** (nạp tại nhà máy vào vùng Flash bảo mật, ký bởi **Offline Factory Root CA**; tổng khung Modbus RTU = `149 bytes <= 256B`).

| Byte Offset | Tên Trường | Kiểu Dữ Liệu | Giá Trị / Ý Nghĩa |
| :---: | :--- | :---: | :--- |
| `0..11` | `uid_96bit` | UINT8[12] | Mã định danh phần cứng 96-bit đọc từ thanh ghi `UID_BASE` của STM32 (Little-Endian word order). |
| `12..13` | `hw_revision` | UINT16 (LE) | Mã phiên bản phần cứng bo mạch (Little-Endian, ví dụ `0x0200` = Rev 2.0). |
| `14..15` | `cert_flags` | UINT16 (LE) | Cờ phân loại sản phẩm / model PLC (Little-Endian). |
| `16..79` | `device_pubkey_xy` | UINT8[64] | Public Key ECDSA P-256 độc bản của thiết bị (X: 32B Big-Endian, Y: 32B Big-Endian). |
| `80..143` | `factory_ca_sig_rs` | UINT8[64] | Chữ ký ECDSA P-256 (`r \|\| s`, mỗi phần 32B Big-Endian) của **Factory Root CA** trên `SHA256(bytes[0..79])`. |

### 4.3. Gói Tin 2: Phản Hồi Bắt Tay từ MCU (`SPLC_HandshakeResp_t`)
Kích thước cố định: **148 bytes** (tổng khung Modbus RTU = `153 bytes <= 256B`).

| Byte Offset | Tên Trường | Kiểu Dữ Liệu | Giá Trị / Ý Nghĩa |
| :---: | :--- | :---: | :--- |
| `0..1` | `magic_sof` | UINT16 | `0x5353` (Little-Endian của `'S'`, `'S'`: `0x53`, `0x53`). |
| `2` | `status_code` | UINT8 | `0x00` = Success, `0x01` = Invalid Token, `0x02` = Crypto Busy, `0x03` = Password Required. |
| `3` | `mcu_hw_revision` | UINT8 | Phiên bản bo mạch phần cứng rút gọn (`0x20` = Rev 2.0). |
| `4..67` | `mcu_pubkey_xy` | UINT8[64] | Tọa độ $X, Y$ của MCU Ephemeral ECDH Public Key (Big-Endian). |
| `68..83` | `mcu_salt` | UINT8[16] | Chuỗi số ngẫu nhiên 128-bit từ bộ TRNG của STM32. |
| `84..147` | `mcu_challenge_sig_rs` | UINT8[64] | Chữ ký ECDSA P-256 bằng `DevicePrivateKey` trên `SHA256(app_salt \|\| mcu_salt \|\| mcu_pubkey_xy \|\| app_pubkey_xy)`. |

---

## 5. Cấu Trúc Khung Dữ Liệu Mã Hóa & Đóng Gói Modbus FC `0x64`

### 5.1. Khung Vận Chuyển An Ninh (`SPLC_SecureFrame`)

```
Byte Offset:   0    1      2      3      4               15   16               16+N-1  16+N           16+N+15
             ┌──────────┬──────────────┬───────────────────┬────────────────────────┬──────────────────────┐
Field:       │ SOF (2B) │  Length (2B) │    Nonce (12B)    │  Ciphertext (N Bytes)  │  Poly1305 Tag (16B)  │
Value:       │  'S' 'X' │  1..1024     │  SessionID+Count  │   ChaCha20 Encrypted   │   Message Auth Tag   │
             └──────────┴──────────────┴───────────────────┴────────────────────────┴──────────────────────┘
```

| Byte Offset | Tên Trường | Kích Thước | Kiểu | Mô Tả Kỹ Thuật |
| :---: | :--- | :---: | :---: | :--- |
| `0..1` | `magic_sof` | 2 Bytes | UINT16 | `0x5853` (Little-Endian của `'S'`, `'X'`: `0x53`, `0x58`). |
| `2..3` | `payload_len` | 2 Bytes | UINT16 | Độ dài chính xác của `Ciphertext` ($1 \le N \le 1024$ bytes). |
| `4..7` | `session_id` | 4 Bytes | UINT32 | Mã định danh phiên ngẫu nhiên (dẫn xuất từ HKDF). |
| `8..15` | `packet_counter` | 8 Bytes | UINT64 | Bộ đếm gói tin tăng dần đơn điệu ($0, 1, 2, \dots$). Mỗi chiều truyền duy trì bộ đếm riêng. |
| `16..(16+N-1)` | `ciphertext` | $N$ Bytes | BYTE[N] | Khung Modbus RTU gốc đã mã hóa bằng **ChaCha20** với `SessionKey`. |
| `(16+N)..(31+N)` | `auth_tag` | 16 Bytes | BYTE[16] | Mã xác thực **Poly1305** tính trên AAD (`Header 16B`) + `Ciphertext`. |

### 5.2. Đóng Gói Trên Bus Dùng Chung (Custom Modbus Function Code `0x64`)
Khi truyền qua bus **RS-485** hoặc **Modbus TCP** có nhiều thiết bị bên thứ 3 dùng chung đường truyền, các gói Secure Transport được bọc trong khung Modbus chuẩn với Function Code dành riêng **`0x64`** (User-Defined Function Code theo chuẩn Modbus Organization):

| Byte Offset | Trường | Giá Trị | Mô Tả |
| :---: | :--- | :---: | :--- |
| `0` | `SlaveID` | `0x01..0xF7` | Địa chỉ nút PLC mục tiêu. |
| `1` | `FunctionCode` | `0x64` | Mã hàm Secure Tunnel độc quyền của SynaptiX. |
| `2` | `SubFunction` | `0x01..0x04` | `0x01` = HandshakeReq (`92B`), `0x02` = HandshakeResp (`148B`), `0x03` = SecureDataFrame, `0x04` = GetDeviceCert (`144B`). |
| `3..(3+M-1)` | `SecurePayload` | $M$ Bytes | Nội dung gói tin tương ứng (`M <= 248B` trên RS-485 để tổng khung ADU $\le 253\text{B} \le 256\text{B}$). |
| `Last 2B` | `CRC16` | UINT16 (LE) | Modbus CRC-16 chuẩn (`0xA001`) trên RS-485 (Modbus TCP dùng MBAP Header thay cho SlaveID/CRC16). |

> [!NOTE]
> - Thiết bị Modbus bên thứ 3 (đồng hồ điện, biến tần, HMI) trên cùng đường RS-485 vẫn hoạt động bình thường với các mã hàm chuẩn (`0x01..0x10`) vì bộ lọc khung chỉ chuyển hướng `FC 0x64` vào Secure Tunnel Engine.
> - **Giới hạn RTU ADU 256-Byte:** Khi truyền `SecureDataFrame` (`SubFC 0x03`) qua bus RS-485, độ dài `Ciphertext` tối đa là `SPLC_MAX_RTU_PAYLOAD_SIZE = 216` bytes (`216 + 16 Header + 16 Tag + 5 Modbus = 253 bytes <= 256B`). Trên USB-CDC/TCP không bị giới hạn này và hỗ trợ tối đa `1024 bytes`.

### 5.3. Nguyên Tắc Nonce & Timing Budget
- **Nonce Invariant:** `Nonce (12B) = session_id (4B) || packet_counter (8B)`. Không bao giờ tái sử dụng cặp `(SessionKey, Nonce)`. Khi `packet_counter` tiệm cận giới hạn hoặc đổi phiên, bắt buộc Re-keying.
- **Timing Budget (115200 bps):**
  - Thời gian Handshake ECDH+ECDSA trên STM32 (PKA HW): $\le 35\text{ms}$ (Timeout IDE: $500\text{ms}$).
  - Độ trễ giải mã ChaCha20-Poly1305 mỗi gói tin: $< 200\mu\text{s}$ (không ảnh hưởng chu kỳ quét PLC).

---

## 6. Xử Lý Sự Cố, Mật Khẩu Dự Án & Phòng Vệ (Fail-Safe Defense)

1. **Silent Drop & Penalty Lockout:**
   - Khi bật `STRICT_SECURITY_ENFORCED = 1` hoặc trong phiên đang active, mọi gói tin sai `vendor_token` hoặc sai `Poly1305 Tag` đều bị hủy im lặng (**Silent Drop**).
   - 3 lần Handshake sai liên tiếp trong 10 giây $\rightarrow$ khóa cổng giao tiếp **5 giây** (chống Brute-force).
2. **Tự hủy khóa trong RAM (Key Zeroization):**
   - Mất kết nối $> 500\text{ms}$ hoặc đóng cổng $\rightarrow$ xóa trắng `session_key` và `shared_secret` trong cả RAM MCU (`memset_s` / volatile zero) lẫn bộ nhớ unmanaged của `SimplePLC.NativeSecurity.dll`.
3. **PLC Access Password (Tùy chọn bảo vệ logic khách hàng):**
   - Nếu `status_code == 0x03` (`SPLC_STATUS_PASSWORD_REQUIRED`), IDE phải gửi lệnh xác thực mật khẩu bên trong Secure Tunnel trước khi MCU cho phép đọc/ghi Rule Table hoặc Flash Config.

### 6.1. Giao Thức Mật Khẩu PLC Bên Trong Secure Tunnel (Inner Commands)
Sau khi hoàn tất Handshake (đã có `SessionKey`), các lệnh quản lý mật khẩu PLC được bọc thành khung Modbus nội bộ (`[SlaveID][FC 0x64][SubCmd][Payload][CRC16]`) và mã hóa bởi ChaCha20-Poly1305:

| `SubCmd` | Tên Lệnh | Payload Gửi Xuống | Phản Hồi Từ MCU |
| :---: | :--- | :--- | :--- |
| `0x10` | `AUTH_UNLOCK` | `PasswordVerifier (32B)` = HMAC-SHA256(`mcu_salt`, `PBKDF2(pwd, flash_salt)`) | `0x00 = Unlocked`, `0x03 = WrongPwd`, `0x05 = LockedOut` |
| `0x11` | `AUTH_SET_PWD` | `NewSalt (16B) \|\| NewVerifierHash (32B)` (yêu cầu đang ở trạng thái Unlocked) | `0x00 = Flash Committed` |
| `0x12` | `AUTH_CLEAR_PWD` | `CurrentVerifier (32B)` | `0x00 = Cleared` |

### 6.2. Phân Vùng Flash Bảo Mật STM32 & Quy Trình Nạp Xưởng (Factory Provisioning)
Trên STM32, vùng Flash bảo mật (Dedicated OTP / OBKeys / Protected Sector 256 Bytes) lưu trữ cấu trúc cố định trước khi kích hoạt **RDP Level 2**:

| Offset | Trường | Kích Thước | Mô Tả |
| :---: | :--- | :---: | :--- |
| `0x00..0x03` | `magic_provisioned` | 4 Bytes | `0x53504C43` (`"SPLC"`) — đánh dấu mạch đã nạp PKI xưởng. |
| `0x04` | `strict_security_enforced` | 1 Byte | `0x01` = Khóa cứng chế độ Silent Drop (tắt Dual-Mode plaintext). |
| `0x05..0x07` | `reserved` | 3 Bytes | `0x00` (căn lề 32-bit). |
| `0x08..0x27` | `device_privkey` | 32 Bytes | Private Key ECDSA P-256 độc bản của mạch (chỉ đọc bởi Firmware). |
| `0x28..0xB7` | `device_cert` | 144 Bytes | Cấu trúc `SPLC_DeviceCert_t` đã ký bởi Factory Root CA. |
| `0xB8..0xE7` | `pwd_salt_and_hash` | 48 Bytes | `PwdSalt (16B) \|\| PwdHash (32B)` (toàn `0xFF` nếu chưa đặt mật khẩu). |

**Trình tự nạp tại dây chuyền sản xuất (Mass Production Jig):**
1. Nạp Bootloader + Firmware chính qua SWD/JTAG (khi chip đang ở RDP0).
2. Jig đọc `96-bit UID` từ thanh ghi `UID_BASE` của STM32.
3. Jig sinh cặp khóa `device_privkey / device_pubkey`, dùng **Offline Root CA Private Key** ký tạo `SPLC_DeviceCert_t` (144B).
4. Ghi khối `256 Bytes` vào vùng Flash bảo mật và chạy kiểm tra kết nối thử nghiệm (FAT).
5. Chỉ khi FAT PASS 100%, Jig ghi Option Bytes nâng lên **RDP Level 2** (khóa vĩnh viễn SWD/JTAG).

### 6.3. Quy Chuẩn Dẫn Xuất Khóa HKDF & AEAD (Interoperability Spec)
Để đảm bảo tính tương thích tuyệt đối (bit-for-bit) giữa `SimplePLC.NativeSecurity.dll` (C++20), `SimplePLC.Protocol` (C#) và STM32 Firmware (C):
- **HKDF-SHA256 Extract & Expand (`RFC 5869`):**
  - `IKM` = `ECDH_SharedSecret (32 Bytes)` (tọa độ $X$ theo Big-Endian).
  - `Salt` = `app_salt (16B) || mcu_salt (16B)` (tổng `32 Bytes`).
  - `Info` = Chuỗi ASCII cố định `"SPLC-SEC-V2-SESSION"` (`19 Bytes`, không kèm ký tự NULL).
  - `OKM (36 Bytes)` = `SessionKey (32 Bytes) || SessionID (4 Bytes)`.
- **ChaCha20-Poly1305 AEAD (`RFC 8439`):**
  - `Key` = `SessionKey (32 Bytes)`.
  - `Nonce` = `SessionID (4B, Little-Endian) || packet_counter (8B, Little-Endian)` = `12 Bytes`.
  - `AAD` = Toàn bộ `SPLC_SecureHeader_t` (`16 Bytes`: `magic_sof`, `payload_len`, `session_id`, `packet_counter`).

---

## 7. File Header C Quy Chuẩn (`splc_secure_wire.h` — v2.0)

```c
#ifndef SPLC_SECURE_WIRE_H
#define SPLC_SECURE_WIRE_H

#include <stdint.h>
#include <stdbool.h>

#ifdef __cplusplus
extern "C" {
#endif

#define SPLC_SECURE_PROTO_V2      0x02
#define SPLC_MODBUS_FC_SECURE     0x64
#define SPLC_SUBFC_HANDSHAKE_REQ  0x01
#define SPLC_SUBFC_HANDSHAKE_RSP  0x02
#define SPLC_SUBFC_SECURE_DATA    0x03
#define SPLC_SUBFC_GET_CERT       0x04

#define SPLC_SOF_HANDSHAKE_REQ    0x4853  /* Little-Endian of 'S', 'H' */
#define SPLC_SOF_HANDSHAKE_RESP   0x5353  /* Little-Endian of 'S', 'S' */
#define SPLC_SOF_SECURE_DATA      0x5853  /* Little-Endian of 'S', 'X' */

#define SPLC_MAX_PAYLOAD_SIZE     1024
#define SPLC_MAX_RTU_PAYLOAD_SIZE 216
#define SPLC_AUTH_TAG_SIZE       16
#define SPLC_NONCE_SIZE          12
#define SPLC_PUBKEY_SIZE         64
#define SPLC_SIG_SIZE            64
#define SPLC_SALT_SIZE           16
#define SPLC_UID_SIZE            12

#pragma pack(push, 1)

/**
 * @brief Chứng chỉ thiết bị xuất xưởng ký bởi Offline Factory Root CA (144 Bytes)
 */
typedef struct {
    uint8_t  uid_96bit[SPLC_UID_SIZE];       /* 96-bit STM32 Unique ID */
    uint16_t hw_revision;                    /* Phiên bản phần cứng */
    uint16_t cert_flags;                     /* Cờ model / tính năng */
    uint8_t  device_pubkey_xy[SPLC_PUBKEY_SIZE]; /* ECDSA P-256 Public Key của MCU */
    uint8_t  factory_ca_sig_rs[SPLC_SIG_SIZE];   /* Chữ ký Root CA trên bytes[0..79] */
} SPLC_DeviceCert_t;

/**
 * @brief Gói tin yêu cầu bắt tay từ SynaptiX IDE (92 Bytes)
 */
typedef struct {
    uint16_t magic_sof;                      /* 0x4853 ('S', 'H') */
    uint8_t  protocol_version;               /* 0x02 */
    uint8_t  reserved;                       /* 0x00 */
    uint8_t  app_pubkey_xy[SPLC_PUBKEY_SIZE];/* App Ephemeral ECDH P-256 PubKey */
    uint8_t  app_salt[SPLC_SALT_SIZE];       /* Random Salt từ App */
    uint8_t  vendor_token[8];                /* HMAC xác thực App chính hãng */
} SPLC_HandshakeReq_t;

/**
 * @brief Gói tin phản hồi bắt tay từ MCU (148 Bytes, vừa 1 khung Modbus RTU <= 256B)
 */
typedef struct {
    uint16_t magic_sof;                      /* 0x5353 ('S', 'S') */
    uint8_t  status_code;                    /* 0x00: OK, 0x03: Password Required */
    uint8_t  mcu_hw_revision;                /* Phiên bản bo mạch */
    uint8_t  mcu_pubkey_xy[SPLC_PUBKEY_SIZE];/* MCU Ephemeral ECDH P-256 PubKey */
    uint8_t  mcu_salt[SPLC_SALT_SIZE];       /* Random Salt từ TRNG MCU */
    uint8_t  mcu_challenge_sig_rs[SPLC_SIG_SIZE]; /* Chữ ký ECDSA chứng minh sở hữu PrivKey */
} SPLC_HandshakeResp_t;

/**
 * @brief Tiêu đề Khung vận chuyển dữ liệu mã hóa (16 Bytes Header)
 */
typedef struct {
    uint16_t magic_sof;                      /* 0x5853 ('S', 'X') */
    uint16_t payload_len;                    /* Độ dài ciphertext (1..1024) */
    uint32_t session_id;                     /* ID phiên làm việc */
    uint64_t packet_counter;                 /* Bộ đếm gói tin tăng dần (chống Replay) */
} SPLC_SecureHeader_t;

#pragma pack(pop)

/* --- Static Assertions for Wire Contract Integrity (C11) --- */
_Static_assert(sizeof(SPLC_DeviceCert_t) == 144, "SPLC_DeviceCert_t must be 144 bytes");
_Static_assert(sizeof(SPLC_HandshakeReq_t) == 92, "SPLC_HandshakeReq_t must be 92 bytes");
_Static_assert(sizeof(SPLC_HandshakeResp_t) == 148, "SPLC_HandshakeResp_t must be 148 bytes");
_Static_assert(sizeof(SPLC_SecureHeader_t) == 16, "SPLC_SecureHeader_t must be 16 bytes");

#ifdef __cplusplus
}
#endif

#endif /* SPLC_SECURE_WIRE_H */
```

---

## 8. Golden Test Vectors (Kiểm Chứng Liên Thông C# / C++ / STM32 C)

Các nhóm phát triển (Native C++, C# Protocol, STM32 Firmware) sử dụng bộ vector chuẩn hóa sau để kiểm tra khớp bit-for-bit ở tầng `HKDF-SHA256` và `ChaCha20-Poly1305` (RFC 8439):

### 8.1. Vector 1 — Dẫn Xuất Khóa `HKDF-SHA256`
- `IKM (ECDH SharedSecret, 32B)`: `00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F`
- `Salt (app_salt 16B || mcu_salt 16B)`: `A0 A1 A2 A3 A4 A5 A6 A7 A8 A9 AA AB AC AD AE AF B0 B1 B2 B3 B4 B5 B6 B7 B8 B9 BA BB BC BD BE BF`
- `Info (19B ASCII)`: `"SPLC-SEC-V2-SESSION"` (`53 50 4C 43 2D 53 45 43 2D 56 32 2D 53 45 53 53 49 4F 4E`)
- **Kết quả bắt buộc:** Bộ test tự động trên C++ và Firmware phải sinh ra cùng `OKM (36B) = SessionKey (32B) || SessionID (4B)` khớp với `System.Security.Cryptography.HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 36, salt, info)` của .NET 8.

### 8.2. Vector 2 — Đóng Gói Khung `SPLC_SecureFrame` (Đọc 1 Thanh Ghi `0x0820`)
- `Plaintext (Modbus RTU Read Holding 0x0820, Qty 1, 8 Bytes)`: `01 03 08 20 00 01 86 60`
- `Header (AAD, 16 Bytes, LE)`:
  - `magic_sof`: `53 58` (`0x5853`)
  - `payload_len`: `08 00` (`8`)
  - `session_id`: `78 56 34 12` (`0x12345678`)
  - `packet_counter`: `00 00 00 00 00 00 00 00` (`0`)
- `Nonce (12 Bytes)`: `78 56 34 12 00 00 00 00 00 00 00 00` (`session_id || packet_counter`)
- `Total Wire Frame`: `16B Header + 8B Ciphertext + 16B Poly1305 Tag = 40 Bytes` (nếu bọc `FC 0x64 SubFC 0x03`: `45 Bytes`).
