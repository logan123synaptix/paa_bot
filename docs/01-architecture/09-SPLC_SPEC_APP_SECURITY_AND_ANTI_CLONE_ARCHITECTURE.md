# SPLC-SPEC-APP-SECURITY-001: SynaptiX IDE Application Protection & End-to-End Anti-Cloning Architecture

**Tài liệu:** `SPLC-SPEC-APP-SECURITY-001`  
**Phiên bản:** `1.0`  
**Trạng thái:** `APPROVED ARCHITECTURE SPECIFICATION`  
**Tiêu chuẩn liên quan:** `IEC 62443-4-1` (Secure Development Lifecycle), `IEC 62443-4-2` (Technical Security Requirements), `RFC 8439` (ChaCha20-Poly1305), `NIST SP 800-56A Rev 3` (ECDH P-256), `FIPS 186-5` (ECDSA P-256)  
**Tài liệu liên kết:** [`15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`](../03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md) (Wire Contract v2.0), [`05-DESKTOP_INSTALLER_AND_PACKAGING_SPEC.md`](../02-platform/05-DESKTOP_INSTALLER_AND_PACKAGING_SPEC.md)

---

## 1. Tổng Quan & Mô Hình Đe Dọa (Threat Model)

Hệ sinh thái **SynaptiX IDE (`.NET 8 WPF`)** và bộ điều khiển **SimplePLC (`STM32 MCU`)** đối mặt với 4 vector tấn công sao chép (cloning) chính từ đối thủ:

| Vector Tấn Công | Mục Tiêu Của Đối Thủ | Biện Pháp Đối Phó Trong Kiến Trúc |
| :--- | :--- | :--- |
| **1. Dịch ngược App (.NET IL Decompilation)** | Dùng ILSpy/dnSpy đọc mã nguồn C#, lấy thuật toán biên dịch bytecode, giao thức giao tiếp, hoặc khóa bí mật. | **Kiến trúc Hybrid:** Tách lõi mật mã, handshake, và framing xuống **Native C++20 DLL** (`SimplePLC.NativeSecurity.dll`) + **Obfuscar/ConfuserEx** cho các DLL `.NET 8`. |
| **2. Nghe lén đường truyền (Wire Sniffing)** | Dùng Logic Analyzer / Wireshark / Serial Monitor bắt gói tin USB-CDC, RS-485, hoặc TCP để giải mã cấu trúc thanh ghi và rule 32-byte. | **Secure Tunnel v2.0:** Mã hóa toàn bộ kênh kỹ thuật `IDE ↔ PLC` bằng **ECDH P-256 + ChaCha20-Poly1305 AEAD** với khóa phiên tạm thời (Forward Secrecy). |
| **3. Làm giả phần cứng (Hardware Cloning)** | Sao chép PCB, trích xuất khóa từ App để tạo thiết bị nhái chạy được với SynaptiX IDE chính hãng. | **Asymmetric Factory PKI (ECDSA P-256):** App chỉ giữ **Root CA Public Key**. Mỗi MCU thật có Private Key khóa trong **Flash RDP Level 2** + Chứng chỉ gắn **96-bit UID**. |
| **4. Đánh cắp logic dự án (`.splc` / Bytecode Theft)** | Dùng phần mềm lạ đọc ngược rule từ PLC thật hoặc mở file `.splc` của khách hàng. | **Mutual Auth + PLC Password:** MCU từ chối phần mềm lạ (Silent Drop); file `.splc` hỗ trợ mã hóa **AES-256-GCM** theo mật khẩu dự án. |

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

    subgraph MCU ["STM32 MCU (Flash Bảo Mật + RDP2)"]
        UID["96-bit MCU UID"]
        DevPriv["Device Private Key (Sinh riêng cho từng chip)"]
        DevCert["Device Certificate (UID + DevPubKey + RootSig)"]
        Jig -->|Nạp & Khóa RDP2| DevPriv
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
   - Ghi `DevicePrivateKey` + `DeviceCertificate` vào vùng Flash bảo mật (OBKeys / OTP / Protected Sector) và kích hoạt **RDP Level 2** (khóa vĩnh viễn SWD/JTAG) sau khi PASS 100% bài test FAT.
3. **SynaptiX IDE** chỉ nhúng **Factory Root CA Public Key** (64 bytes). Kẻ tấn công có dịch ngược hoàn toàn App cũng chỉ lấy được Public Key — **không thể tự ký được Device Certificate hợp lệ cho bo mạch clone**.

---

## 4. Xác Thực Hai Chiều & Khóa Bảo Vệ Dự Án (Mutual Auth & Project Encryption)

### 4.1. Chống Phần Mềm Lạ Kết Nối MCU (Device Verifies App)
- Trong gói `HandshakeReq`, App gửi kèm `app_auth_sig` (hoặc HMAC/ECDSA Proof) được tính bên trong `SimplePLC.NativeSecurity.dll`.
- Nếu sai chữ ký/token, MCU thực hiện **Silent Drop** (im lặng hoàn toàn) và kích hoạt **Penalty Lockout** (khóa cổng 5 giây sau 3 lần thử sai trong 10 giây).
- Ngoài ra, người dùng có thể đặt **PLC Access Password** lưu dạng hash (HKDF/PBKDF2-SHA256 + salt) trên MCU để khóa quyền đọc ngược cấu hình/rule từ PLC.

### 4.2. Bảo Vệ File Dự Án (`.splc`)
- **Mặc định (Không đặt mật khẩu):** File `.splc` lưu ở định dạng JSON/nhị phân chuẩn để kỹ sư dễ dàng dùng Git diff, sao lưu và quản lý phiên bản.
- **Khi bật Bảo vệ Dự án (Project Password):**
  - Toàn bộ payload `.splc` được mã hóa bằng **AES-256-GCM**.
  - Khóa mã hóa được dẫn xuất từ mật khẩu người dùng bằng **PBKDF2-HMAC-SHA256** (tối thiểu 100,000 vòng lặp, salt ngẫu nhiên 16 bytes) hoặc **Argon2id**.
  - Lưu kèm `Salt (16B)`, `Nonce (12B)`, `AuthTag (16B)` trong header file `.splc` để phát hiện mọi hành vi chỉnh sửa trái phép.
  - Riêng **Bytecode biên dịch (32-byte rules)** khi nạp xuống PLC **luôn luôn** được mã hóa trên đường truyền qua Secure Tunnel bất kể file `.splc` có đặt mật khẩu hay không.

---

## 5. Lộ Trình Triển Khai Đề Xuất

| Giai Đoạn | Hạng Mục | Thành Phần Tác Động |
| :---: | :--- | :--- |
| **Phase 1** | Hoàn thiện đặc tả Wire Contract v2.0 & Golden Vectors | `docs/03-firmware/15-SPLC_SPEC_SECURITY_001_SECURE_TRANSPORT_ICD.md`, `99-GOLDEN_VECTORS_V2_0.md` |
| **Phase 2** | Xây dựng `SimplePLC.NativeSecurity.dll` (C++20) + `ISecureChannelProvider` | `native/SimplePLC.NativeSecurity/`, `src/SimplePLC.Protocol`, `src/SimplePLC.Infrastructure` |
| **Phase 3** | Triển khai Secure Tunnel & Factory PKI trên Firmware STM32 + `McuEmulator` | Firmware C/C++, `tools/SimplePLC.McuEmulator` |
| **Phase 4** | Tích hợp Obfuscar/ConfuserEx & mã hóa `.splc` vào Release Pipeline | `installer/build-installer.ps1`, `.github/workflows/ci.yml`, `SimplePLC.Application` |
