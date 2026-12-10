# SPLC-SPEC-APP-SECURITY-001: SynaptiX IDE Application Protection & End-to-End Anti-Cloning Architecture

**Tài liệu:** `SPLC-SPEC-APP-SECURITY-001`  
**Phiên bản:** `2.0` (Đồng bộ triển khai `NativeSecurity.dll`, `SynaptixFactoryTool.exe`, `.synx` & `PlcPassword`)  
**Trạng thái:** `IMPLEMENTED & VERIFIED (READY FOR DEVICE TEST)`  
**Tiêu chuẩn liên quan:** `IEC 62443-4-1` (Secure Development Lifecycle), `IEC 62443-4-2` (Technical Security Requirements), `RFC 8439` (ChaCha20-Poly1305), `NIST SP 800-56A Rev 3` (ECDH P-256), `FIPS 186-5` (ECDSA P-256)  
**Tài liệu liên kết:** [`15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`](../03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md) (Wire Contract v2.0), [`05-DESKTOP_INSTALLER_AND_PACKAGING_SPEC.md`](../02-platform/05-DESKTOP_INSTALLER_AND_PACKAGING_SPEC.md)

---

## 1. Tổng Quan & Mô Hình Đe Dọa (Threat Model)

Hệ sinh thái **SynaptiX IDE (`.NET 8 WPF`)** và bộ điều khiển **SimplePLC (`STM32 MCU`)** đối mặt với 4 vector tấn công sao chép (cloning) chính từ đối thủ:

| Vector Tấn Công | Mục Tiêu Của Đối Thủ | Biện Pháp Đối Phó Trong Kiến Trúc |
| :--- | :--- | :--- |
| **1. Dịch ngược App (.NET IL Decompilation)** | Dùng ILSpy/dnSpy đọc mã nguồn C#, lấy thuật toán biên dịch bytecode, giao thức giao tiếp, hoặc khóa bí mật. | **Kiến trúc Hybrid:** Tách lõi mật mã, handshake, và framing xuống **Native C++20 DLL** (`SimplePLC.NativeSecurity.dll`) + **Obfuscar/ConfuserEx** cho các DLL `.NET 8`. |
| **2. Nghe lén đường truyền (Wire Sniffing)** | Dùng Logic Analyzer / Wireshark / Serial Monitor bắt gói tin USB-CDC, RS-485, hoặc TCP để giải mã cấu trúc thanh ghi và rule 32-byte. | **Secure Tunnel v2.0:** Mã hóa toàn bộ kênh kỹ thuật `IDE ↔ PLC` bằng **ECDH P-256 + ChaCha20-Poly1305 AEAD** với khóa phiên tạm thời (Forward Secrecy). |
| **3. Làm giả phần cứng (Hardware Cloning)** | Sao chép PCB, trích xuất khóa từ App để tạo thiết bị nhái chạy được với SynaptiX IDE chính hãng. | **Asymmetric Factory PKI (ECDSA P-256):** App chỉ giữ **Root CA Public Key**. Mỗi MCU thật có Private Key trong **Flash Sector 25 (`0x08032000`, Write Protect + `PRODUCT_STATE Closed`/`Locked`)** + Chứng chỉ gắn **96-bit UID**. |
| **4. Đánh cắp logic dự án (`.synx` / Bytecode Theft)** | Dùng phần mềm lạ đọc ngược rule từ PLC thật hoặc mở file `.synx` của khách hàng. | **Mutual Auth + PLC Password:** MCU từ chối phần mềm lạ (Silent Drop) và chặn kết nối ngay tại `DeviceConnectionFactory` nếu sai mật khẩu (`PlcPasswordDialog`); file `.synx` hỗ trợ mã hóa **AES-256-GCM** (`SPLCENC1`). |

---

## 2. Kiến Trúc Bảo Vệ Ứng Dụng Desktop (Hybrid Native + .NET 8 WPF)

Vì `.NET 8 WPF` sử dụng Reflection rộng rãi cho XAML/BAML và `CommunityToolkit.Mvvm` (không tương thích hoàn toàn với `PublishAot`), hệ thống áp dụng mô hình **Hybrid Security Boundary**:

```mermaid
flowchart TB
    subgraph Managed [".NET 8 Managed Layer (Obfuscated via Obfuscar/ConfuserEx)"]
        Studio["SimplePLC.Studio (WPF UI / ViewModels)"]
        App["SimplePLC.Application (Compilers / Use Cases)"]
        Domain["SimplePLC.Domain (Pure Entities — Zero Deps)"]
        Infra["SimplePLC.Infrastructure (Serial / TCP / SecureChannelAdapter)"]
    end

    subgraph Native ["Native Unmanaged Layer (MSVC C++20 /O2 + Anti-Debug)"]
        Core["SimplePLC.NativeSecurity.dll"]
        Crypto["ECDH P-256 / ECDSA P-256 / HKDF / ChaCha20-Poly1305"]
        Keys["Obfuscated Root CA Public Key & App Vendor Secret"]
        AntiDbg["Anti-Debug / Timing Check / Zeroization"]
    end

    Studio --> App --> Domain
    Infra -->|ISecureChannelProvider| App
    Infra -->|P/Invoke Interop| Core
    Core --> Crypto
    Core --> Keys
    Core --> AntiDbg
```

### 2.1. Phân Tách Trách Nhiệm (Clean Architecture Compliance)
- **`SimplePLC.Domain` & `SimplePLC.Application`:** Giữ nguyên 100% C# thuần, không phụ thuộc OS hay P/Invoke. Giao tiếp với tầng bảo mật thông qua interface `ISecureChannelProvider` đặt tại `SimplePLC.Protocol` / `SimplePLC.Application`.
- **`SimplePLC.Infrastructure`:** Chứa `NativeSecureChannelProvider` gọi P/Invoke vào `SimplePLC.NativeSecurity.dll` trong môi trường Production, và `TestSecureChannelProvider` (hoặc gọi thẳng Native DLL trong môi trường test `win-x64`) cho `SimplePLC.McuEmulator` và bộ kiểm thử tự động.
- **`SimplePLC.NativeSecurity.dll` (C++20):**
  - Thực thi toàn bộ: sinh cặp khóa Ephemeral ECDH, xác minh chứng chỉ ECDSA của MCU, tạo chữ ký/token xác thực App, dẫn xuất `SessionKey` bằng HKDF-SHA256, và mã hóa/giải mã khung ChaCha20-Poly1305.
  - **Không bao giờ** trả `SessionKey` hay `AppVendorSecret` ngược về bộ nhớ Managed (`.NET Heap`) để tránh bị dump RAM qua công cụ phân tích .NET GC.
  - Áp dụng: Compile-time String Encryption (XOR/obfuscated literals), Symbol Stripping (`/DEBUG:NONE`), Control-Flow Flattening, và Anti-Debug (`IsDebuggerPresent`, `CheckRemoteDebuggerPresent`, kiểm tra sai lệch thời gian thực thi).

### 2.2. Quy Trình Obfuscation .NET 8 Trong `build-installer.ps1`
Tích hợp tự động vào bước `[3/5]` của `installer/build-installer.ps1` (sau `dotnet publish`, trước khi đóng gói Inno Setup):
1. Chạy **Obfuscar** (hoặc **ConfuserEx 2 CLI**) trên tập DLL nội bộ:
   - `SimplePLC.Studio.dll` (chỉ đổi tên `private`/`internal`, **loại trừ** các `ViewModel` properties binding XAML và `[ObservableProperty]`/`[RelayCommand]` để bảo toàn WPF DataBinding).
   - `SimplePLC.Application.dll`, `SimplePLC.Infrastructure.dll`, `SimplePLC.Protocol.dll`, `SimplePLC.Domain.dll` (bật đổi tên symbol mạnh, mã hóa chuỗi, làm rối luồng điều khiển).
   - Loại trừ các thư viện bên thứ 3 (`Nodify.dll`, `CommunityToolkit.Mvvm.dll`).
2. Ký số (Code Signing — nếu có chứng chỉ doanh nghiệp) lên `SynaptixIDE.exe` và `SimplePLC.NativeSecurity.dll` để giảm thiểu cảnh báo nhầm từ Windows Defender / Antivirus.

### 2.3. Đặc Tả C-ABI & P/Invoke Boundary (`SimplePLC.NativeSecurity.dll`)
Thư viện C++20 xuất khẩu các hàm C thuần (`__declspec(dllexport)`, calling convention `CallingConvention.Cdecl`), không ném C++ exception qua biên giới DLL và không cấp phát bộ nhớ trả về cho C# tự giải phóng:

| Hàm Export (C-ABI) | Tham Số Chính | Mã Trả Về (`int32_t`) | Mô Tả |
| :--- | :--- | :---: | :--- |
| `splc_sec_check_integrity` | `uint32_t flags` | `0 = OK`, `-2 = Tamper` | Kiểm tra toàn vẹn tiến trình và Anti-Debug (`IsDebuggerPresent`, `CheckRemoteDebuggerPresent`, timing). |
| `splc_sec_create_session` | `void** out_handle, uint32_t flags` | `0 = OK`, `< 0 = Error` | Khởi tạo ngữ cảnh phiên, kiểm tra Anti-Debug (`IsDebuggerPresent`, timing). |
| `splc_sec_build_handshake_req` | `void* handle, const uint8_t* vendor_secret32, uint8_t* out_req92, int32_t* out_written` | `0 = OK`, `-2 = Tamper` | Sinh Ephemeral ECDH P-256 + `app_salt` + `vendor_token` (dùng `vendor_secret32`), ghi đúng 92 bytes `SPLC_HandshakeReq_t`. |
| `splc_sec_verify_handshake_resp` | `void* handle, const uint8_t* root_ca_pub64, const uint8_t* cert144, int32_t cert_len, const uint8_t* resp148, int32_t resp_len, uint8_t* out_status_code` | `0 = OK`, `-3 = BadCert`, `-4 = BadSig` | Xác minh `cert144` bằng `root_ca_pub64`, xác minh `mcu_challenge_sig_rs` trong `resp148`, tính `SessionKey` qua HKDF-SHA256. |
| `splc_sec_encrypt_frame` | `void* handle, const uint8_t* plaintext, int32_t plain_len, uint8_t* out_frame, int32_t* in_out_len` | `0 = OK`, `-5 = RekeyReq` | Đóng gói `SPLC_SecureHeader_t` (16B) + ChaCha20 Ciphertext + Poly1305 Tag (16B), tự tăng `packet_counter`. Khi trả `-5`, lớp Adapter tự động chạy lại `SubFC 0x01/0x02` (Re-key) dùng `cert144` đã cache. |
| `splc_sec_decrypt_frame` | `void* handle, const uint8_t* in_frame, int32_t in_len, uint8_t* out_plain, int32_t* in_out_len` | `0 = OK`, `-6 = AuthFail`, `-7 = Replay` | Xác thực Poly1305 Tag + kiểm tra `packet_counter` đơn điệu, giải mã về khung Modbus gốc. |
| `splc_sec_get_session_info` | `void* handle, uint32_t* out_session_id, uint64_t* out_tx_counter, uint64_t* out_expected_rx_counter` | `0 = OK`, `-1 = InvalidArg` | Truy vấn `session_id`, `tx_counter`, và `expected_rx_counter` từ `SessionContext` đã thiết lập (không rò rỉ khóa phiên). |
| `splc_sec_destroy_session` | `void* handle` | `0 = OK` | Ghi đè `SecureZeroMemory` lên `SessionKey`, `SharedSecret`, Ephemeral PrivKey trước khi `free()`. |

> [!CAUTION]
> **Quy tắc Anti-Debug & Zeroization:** Nếu `splc_sec_create_session` hoặc `splc_sec_build_handshake_req` phát hiện Debugger đang gắn (`IsDebuggerPresent` / `CheckRemoteDebuggerPresent`), hàm lập tức xóa trắng vùng nhớ khóa phiên, trả mã `-2 (ERR_TAMPER_DETECTED)` và từ chối sinh `vendor_token`.

### 2.4. Quy Tắc Loại Trừ Obfuscation Cho WPF & CommunityToolkit.Mvvm
Để tránh lỗi `BindingExpression path error` hoặc hỏng `XAML BAML` khi chạy `Obfuscar`, file cấu hình `obfuscar.xml` bắt buộc tuân thủ các quy tắc:
- `<Var name="KeepPublicApi" value="true" />` cho `SimplePLC.Studio.dll` (hoặc giữ nguyên tên mọi class kế thừa `ObservableObject` / `Window` / `UserControl` và mọi property có `{Binding ...}`).
- `<Var name="HideStrings" value="true" />` và `<Var name="RenameProperties" value="false" />` trên namespace `SimplePLC.Studio.ViewModels.*`.
- Bật đổi tên toàn bộ (`KeepPublicApi = false`, `HidePrivateApi = true`) cho các assembly lõi: `SimplePLC.Protocol.dll`, `SimplePLC.Application.dll`, `SimplePLC.Domain.dll`.

---

## 3. Hệ Thống PKI Xuất Xưởng & Chống Clone Phần Cứng (Asymmetric Factory PKI)

Để loại bỏ hoàn toàn rủi ro lộ Master Key khi đối thủ dịch ngược App, hệ thống chuyển từ xác thực đối xứng sang **Chữ ký số Bất đối xứng (ECDSA P-256)**:

```mermaid
flowchart LR
    subgraph Factory ["Nhà Máy / Trạm Nạp Offline (Air-Gapped)"]
        RootCA["Factory Root CA Private Key (Tuyệt đối không xuất ra ngoài)"]
        Jig["Mass Production Jig"]
        RootCA -->|Ký Device Cert| Jig
    end

    subgraph MCU ["STM32 MCU (Sector 25 Write-Protected + PRODUCT_STATE)"]
        UID["96-bit MCU UID"]
        DevPriv["Device Private Key (Sinh riêng cho từng chip)"]
        DevCert["Device Certificate (UID + DevPubKey + RootSig)"]
        Jig -->|Nạp & Khóa PRODUCT_STATE| DevPriv
        Jig -->|Nạp| DevCert
    end

    subgraph IDE ["SynaptiX IDE (NativeSecurity.dll)"]
        RootPub["Factory Root CA Public Key (Chỉ có Public Key)"]
        IDE_Verify["Xác minh RootSig(UID, DevPubKey) + Ephemeral Sig"]
        RootPub --> IDE_Verify
    end

    DevCert -->|Handshake Resp| IDE_Verify
```

### 3.1. Nguyên Tắc Bất Khả Giả Mạo
1. **Factory Root CA Private Key** chỉ tồn tại trên máy trạm nạp firmware tại nhà máy (Air-gapped HSM/USB Token).
2. Khi sản xuất mỗi bo mạch PLC:
   - Trạm nạp đọc **96-bit Unique ID (`UID`)** của chip STM32.
   - Sinh cặp khóa **Device Keypair (ECDSA P-256)** riêng biệt cho chip đó.
   - Ký **Device Certificate** (gồm `UID`, `HwRevision`, `DevicePublicKey`) bằng `Factory Root CA Private Key`.
   - Ghi `DevicePrivateKey` + `DeviceCertificate` vào vùng Flash bảo mật (Sector riêng `0x08032000..0x08033FFF`, không dùng OTP) kèm **Write Protection**, và kích hoạt **`PRODUCT_STATE Closed` / `Locked`** sau khi PASS 100% bài test FAT.
3. **SynaptiX IDE** chỉ nhúng **Factory Root CA Public Key** (64 bytes). Kẻ tấn công có dịch ngược hoàn toàn App cũng chỉ lấy được Public Key — **không thể tự ký được Device Certificate hợp lệ cho bo mạch clone**.

### 3.2. Quy Trình Quản Lý Dev CA vs Production CA
Để kỹ sư phần mềm và firmware phát triển/kiểm thử thuận tiện mà không chạm vào khóa sản xuất:

| Môi trường | Root CA Sử Dụng | Trạng Thái Bảo Vệ MCU | Nguồn Nạp Khóa |
| :--- | :--- | :---: | :--- |
| **Local Dev / Unit Test / `McuEmulator`** | **Dev Root CA** (Cặp khóa thử nghiệm cố định trong test) | `Open` / `Provisioned` | C++ `Debug` build hoặc `ManagedSecureCryptoEngine` |
| **CI/CD Release (`SynaptixIDE.exe`)** | **Production Root CA Public Key** (64B) | N/A | Nạp qua GitHub Actions Secret / Header sinh lúc build Release |
| **Mass Production Jig (Nhà máy)** | **Production Root CA Private Key** (Air-gapped) | **`Closed` / `Locked`** | HSM / USB Token offline tại xưởng |

---

## 4. Xác Thực Hai Chiều & Khóa Bảo Vệ Dự Án (Mutual Auth & Project Encryption)

### 4.1. Chống Phần Mềm Lạ Kết Nối MCU (Device Verifies App) & Rủi Ro Tồn Dư
- Trong gói `HandshakeReq`, App gửi kèm `vendor_token` được tính bên trong `SimplePLC.NativeSecurity.dll`.
- Nếu sai token, MCU thực hiện **Silent Drop** (im lặng hoàn toàn) và kích hoạt **Penalty Lockout** (khóa cổng 5 giây sau 3 lần thử sai trong 10 giây).
- **Rủi ro tồn dư (Residual Risk):** `SYNAPTIX_VENDOR_SECRET` là khóa đối xứng nhúng trong bản phân phối trên PC (`AppSecurityKeys.cs` cho Dev Test và `SimplePLC.NativeSecurity.dll` inline HMAC không lộ plaintext `.rdata` cho Release). Nếu chuyên gia dịch ngược trích xuất được khóa này, họ vẫn **không thể làm giả phần cứng** (vì bị chặn bởi Factory Root CA), nhưng có thể mở phiên với PLC thật nếu PLC chưa đặt mật khẩu. Do đó, đối với các dây chuyền cần bảo vệ bí mật logic tuyệt đối, **khuyến nghị người dùng bật thêm PLC Access Password** qua `PlcSecurityConfigDialog` (lưu dạng hash PBKDF2-SHA256 + salt trên MCU; khi Connect gặp `PLC_PASSWORD_REQUIRED`, `MainViewModel` bật `PlcPasswordDialog` và `DeviceConnectionFactory` ngắt ngay nếu sai mật khẩu).

### 4.2. Bảo Vệ File Dự Án (`.synx` — `ProjectEncryptionCodec`)
- **Mặc định (Không đặt mật khẩu):** File `.synx` lưu ở định dạng JSON chuẩn để kỹ sư dễ dàng dùng Git diff, sao lưu và quản lý phiên bản.
- **Khi bật Bảo vệ Dự án (Project Password):**
  - Toàn bộ payload `.synx` được mã hóa bằng **AES-256-GCM**.
  - Khóa mã hóa được dẫn xuất từ mật khẩu người dùng bằng **PBKDF2-HMAC-SHA256** (mặc định 100,000 vòng lặp, salt ngẫu nhiên 16 bytes).
  - Lưu kèm `Salt (16B)`, `Nonce (12B)`, `AuthTag (16B)` trong header file `.synx` (`SPLCENC1`) để phát hiện mọi hành vi chỉnh sửa trái phép.
  - Riêng **Bytecode biên dịch (32-byte rules)** khi nạp xuống PLC **luôn luôn** được mã hóa trên đường truyền qua Secure Tunnel bất kể file `.synx` có đặt mật khẩu hay không.

### 4.3. Định Dạng Header Nhị Phân Của File `.synx` Khi Mã Hóa (64 Bytes)
Khi người dùng bật mật khẩu dự án, file `.synx` sử dụng cấu trúc khung cố định sau (tránh nhầm lẫn với file JSON UTF-8 thông thường):

| Offset | Trường | Kích Thước | Giá Trị / Mô Tả |
| :---: | :--- | :---: | :--- |
| `0..7` | `Magic` | 8 Bytes | `53 50 4C 43 45 4E 43 31` (`"SPLCENC1"`). |
| `8..9` | `FormatVersion` | UINT16 (LE) | `0x0001`. |
| `10..11` | `KdfAlgorithm` | UINT16 (LE) | `0x0001` = PBKDF2-HMAC-SHA256, `0x0002` = Argon2id. |
| `12..15` | `KdfIterations` | UINT32 (LE) | Số vòng lặp KDF (mặc định `100000` cho PBKDF2). |
| `16..31` | `Salt` | 16 Bytes | Chuỗi ngẫu nhiên CSPRNG sinh mới mỗi lần Save. |
| `32..43` | `Nonce` | 12 Bytes | Vector khởi tạo AES-256-GCM (sinh mới mỗi lần Save). |
| `44..59` | `AuthTag` | 16 Bytes | Thẻ xác thực GCM 128-bit (AAD = bytes `0..43`). |
| `60..63` | `PlaintextLen` | UINT32 (LE) | Độ dài dữ liệu JSON gốc trước khi mã hóa. |
| `64..End` | `Ciphertext` | $N$ Bytes | Dữ liệu dự án `.synx` đã mã hóa AES-256-GCM. |

---

## 5. Trạng Thái Triển Khai & Kiểm Chứng

| Giai Đoạn | Hạng Mục | Trạng Thái & Thành Phần |
| :---: | :--- | :--- |
| **Phase 1** | Hoàn thiện đặc tả Wire Contract v2.0 & Golden Vectors | **DONE** — `docs/03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`, `98-splc_secure_wire.h` |
| **Phase 2** | Xây dựng `SimplePLC.NativeSecurity.dll` (C++20) + `ISecureChannelProvider` | **DONE** — `native/SimplePLC.NativeSecurity/`, `src/SimplePLC.Protocol`, `src/SimplePLC.Infrastructure` |
| **Phase 3** | Triển khai `SynaptixFactoryTool.exe` + `McuEmulator` + `PlcPasswordDialog` | **DONE** — `tools/SimplePLC.FactoryTool/`, `tools/SimplePLC.Provisioning.Core/`, `SimplePLC.Studio/Views/` |
| **Phase 4** | Tích hợp Obfuscar, Startup Tamper Gate & mã hóa `.synx` | **DONE** — `installer/build-installer.ps1`, `SimplePLC.Application`, `scripts/run_security_audit_suite.ps1` (`2,878` tests PASS, `14/14` COM7↔COM9, `9/9` binary audit) |
