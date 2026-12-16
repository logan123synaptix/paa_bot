# Tài Liệu Hướng Dẫn Setup Môi Trường, Build & Release — SynaptiX IDE

**Mã tài liệu:** `SPLC-DOC-BUILD-SETUP-001`  
**Áp dụng cho:** Nhóm R&D / Kỹ sư phần mềm **SynaptiX IDE** (`SimplePLC.sln`)  
**Repository mã nguồn:** `git@github.com:SynaptiXCompany/AppPLCSimple.git`  
**Repository phát hành công khai:** `https://github.com/SynaptiXCompany/SynaptiX-IDE-Releases`  
**Nền tảng mục tiêu:** Windows 10/11 x64 (`.NET 8.0-windows` WPF + Native C++20)

> [!NOTE]
> Tài liệu này trình bày **chi tiết từng bước và câu lệnh gốc** (Git, CMake/MSVC, .NET CLI, Obfuscar, Inno Setup, GitHub CLI) để mọi thành viên trong team hiểu rõ cơ chế hoạt động bên dưới (under-the-hood) và có thể tự thiết lập, biên dịch, đóng gói trên máy trắng mà không phụ thuộc hoàn toàn vào các file `.bat`/`.ps1` bọc sẵn. Bảng đối chiếu với các script tự động được đặt ở **Phần 5**.

---

## Mục Lục

1. [Tổng Quan Kiến Trúc Build & Release](#1-tổng-quan-kiến-trúc-build--release)
2. [Cài Đặt Môi Trường Từ Máy Trắng (Prerequisites)](#2-cài-đặt-môi-trường-từ-máy-trắng-prerequisites)
3. [Clone Repository & Khởi Tạo Workspace](#3-clone-repository--khởi-tạo-workspace)
4. [Build & Kiểm Thử Cục Bộ (Manual Build & Test)](#4-build--kiểm-thử-cục-bộ-manual-build--test)
5. [Quy Trình Đóng Gói & Release Chi Tiết (Manual Release Pipeline)](#5-quy-trình-đóng-gói--release-chi-tiết-manual-release-pipeline)
6. [Đối Chiếu Script Tự Động & Xử Lý Lỗi Thường Gặp](#6-đối-chiếu-script-tự-động--xử-lý-lỗi-thường-gặp)

---

## 1. Tổng Quan Kiến Trúc Build & Release

SynaptiX IDE sử dụng mô hình **Dual-Repository** tách biệt hoàn toàn mã nguồn nội bộ và gói nhị phân phân phối công khai:

- **Repo 1 (Private — Mã nguồn):** `SynaptiXCompany/AppPLCSimple` — Chứa toàn bộ mã nguồn C#/.NET 8, lõi bảo mật C++20 (`native/`), unit tests, tài liệu và cấu hình CI/CD.
- **Repo 2 (Public — Phân phối & Auto-Update):** `SynaptiXCompany/SynaptiX-IDE-Releases` — Chỉ chứa file cài đặt `.exe`, bản portable `.zip`, `SHA256SUMS.txt` và `latest.json` phục vụ người dùng tải về và `AppUpdateService` kiểm tra cập nhật.

```mermaid
flowchart TD
    A["1. Clone Repo (AppPLCSimple)"] --> B["2. Build Native C++20 DLL<br/>(CMake + MSVC / MinGW-w64)<br/>→ SimplePLC.NativeSecurity.dll"]
    B --> C["3. Restore & Build Solution<br/>(dotnet restore / build SimplePLC.sln)"]
    C --> D["4. Run Unit Tests & Audit<br/>(dotnet test -c Release)"]
    D --> E["5a. Publish Portable Single-File<br/>(publish/win-x64/SynaptixIDE.exe)"]
    D --> F["5b. Publish Installer Staging<br/>(installer/dist/staging/)"]
    F --> G["6. IL Obfuscation<br/>(obfuscar.console obfuscar.xml)"]
    G --> H["7. Compile Windows Setup<br/>(ISCC.exe installer/SynaptixIDE.iss)<br/>→ SynaptiX_IDE_Setup_vX.Y.Z.exe"]
    E --> I["8. Package ZIP + SHA256SUMS.txt + latest.json"]
    H --> I
    I --> J["9. Git Tag vX.Y.Z & Publish Release<br/>(SynaptiX-IDE-Releases)"]
```

---

## 2. Cài Đặt Môi Trường Từ Máy Trắng (Prerequisites)

Toàn bộ lệnh bên dưới thực thi trên **Windows PowerShell** (hoặc PowerShell 7). Nên mở terminal với quyền **Administrator** khi cài đặt SDK/Toolchain hệ thống.

### 2.1 Git for Windows & Cấu hình SSH Key

1. **Cài đặt Git:**
   ```powershell
   winget install Git.Git -e --source winget
   ```
   Kiểm tra sau khi cài (mở lại terminal mới):
   ```powershell
   git --version
   ```

2. **Cấu hình danh tính Git:**
   ```powershell
   git config --global user.name "Ten Cua Ban"
   git config --global user.email "email@synaptix-io.com"
   ```

3. **Tạo và kết nối SSH Key với GitHub:**
   ```powershell
   ssh-keygen -t ed25519 -C "email@synaptix-io.com"
   # Nhấn Enter để lưu tại đường dẫn mặc định (%USERPROFILE%\.ssh\id_ed25519)
   ```
   Copy nội dung public key để dán vào **GitHub → Settings → SSH and GPG keys → New SSH key**:
   ```powershell
   Get-Content "$env:USERPROFILE\.ssh\id_ed25519.pub" | Set-Clipboard
   ```
   Xác nhận kết nối SSH thành công:
   ```powershell
   ssh -T git@github.com
   ```

### 2.2 .NET 8.0 SDK (Desktop & WPF)

`SimplePLC.Studio` nhắm mục tiêu `net8.0-windows` (WPF). Bạn cần cài **.NET 8.0 SDK** (không phải chỉ Runtime).

```powershell
winget install Microsoft.DotNet.SDK.8 -e --source winget
```

Kiểm tra SDK và Windows Desktop Runtime đã sẵn sàng:
```powershell
dotnet --info
```
Đảm bảo danh sách `Microsoft.WindowsDesktop.App` và `.NET SDKs` đều có phiên bản `8.0.x`.

### 2.3 C++20 Toolchain cho Native Security Core

Lõi bảo mật `native/SimplePLC.NativeSecurity` biên dịch ra thư viện động `SimplePLC.NativeSecurity.dll` (x64, liên kết `bcrypt`). Bạn chọn **1 trong 2** toolchain sau:

#### Phương án A (Khuyên dùng — Chuẩn CI/CD): Visual Studio Build Tools + CMake
1. Cài Visual Studio 2022 Build Tools (hoặc Visual Studio Community/Pro) với workload **Desktop development with C++** (bao gồm `MSVC v143 - VS 2022 C++ x64/x86 build tools`, `Windows 10/11 SDK`, và `C++ CMake tools for Windows`):
   ```powershell
   winget install Microsoft.VisualStudio.2022.BuildTools -e --override "--wait --passive --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
   ```
2. Nếu chưa có `cmake` trong `PATH` hệ thống, cài thêm CMake độc lập hoặc gọi trực tiếp từ thư mục Visual Studio:
   ```powershell
   winget install Kitware.CMake -e --source winget
   ```
   Kiểm tra:
   ```powershell
   cmake --version
   ```

#### Phương án B (Nhẹ hơn): MinGW-w64 (`x86_64-w64-mingw32-g++`)
Nếu không muốn cài Visual Studio Build Tools, có thể cài MSYS2 / WinLibs có chứa `x86_64-w64-mingw32-g++` hỗ trợ C++20 và thêm thư mục `bin` vào biến môi trường `PATH`.

### 2.4 Các Công Cụ Đóng Gói & Phát Hành (Dành cho Build Release)

Nếu bạn chỉ code & debug hàng ngày, có thể bỏ qua mục 2.4. Nếu cần **đóng gói Release / Installer**, cài thêm:

1. **Obfuscar CLI (làm rối mã IL .NET 8):**
   ```powershell
   dotnet tool install -g Obfuscar.GlobalTool
   ```
   Kiểm tra lệnh `obfuscar.console` đã nhận trong `PATH` (thường nằm ở `%USERPROFILE%\.dotnet\tools`):
   ```powershell
   Get-Command obfuscar.console
   ```

2. **Inno Setup 6 (biên dịch bộ cài đặt `SynaptiX_IDE_Setup_vX.Y.Z.exe`):**
   ```powershell
   winget install JRSoftware.InnoSetup -e --source winget
   ```
   Kiểm tra trình biên dịch `ISCC.exe` tại:
   - `C:\Program Files (x86)\Inno Setup 6\ISCC.exe` (mặc định) hoặc `C:\Program Files\Inno Setup 6\ISCC.exe`.

3. **GitHub CLI (`gh`) — tùy chọn để tạo Release thủ công trên GitHub:**
   ```powershell
   winget install GitHub.cli -e --source winget
   gh auth login
   ```

4. **Python 3 + Pillow — tùy chọn (chỉ cần nếu tái tạo ảnh bitmap cho Inno Setup Wizard):**
   ```powershell
   pip install pillow
   ```

5. **Node.js LTS — tùy chọn (chỉ cần nếu build/preview Web Wiki `docs-portal/`):**
   ```powershell
   winget install OpenJS.NodeJS.LTS -e --source winget
   ```

---

## 3. Clone Repository & Khởi Tạo Workspace

### 3.1 Clone mã nguồn

Di chuyển vào thư mục chứa dự án (ví dụ `G:\Projects`) và clone qua SSH:

```powershell
git clone git@github.com:SynaptiXCompany/AppPLCSimple.git
cd AppPLCSimple
```

> [!TIP]
> Nếu dùng HTTPS thay cho SSH:
> `git clone https://github.com/SynaptiXCompany/AppPLCSimple.git`

### 3.2 Kiểm tra nhánh làm việc

- `dev`: Nhánh phát triển chính (active development). Mọi PR tính năng đều merge vào `dev`.
- `main`: Nhánh production ổn định, chỉ fast-forward merge từ `dev` khi chuẩn bị release.

```powershell
git checkout dev
git pull origin dev
```

### 3.3 Cấu trúc thư mục cốt lõi trong Solution

| Đường dẫn | Vai trò |
| :--- | :--- |
| `SimplePLC.sln` | File Solution tổng hợp toàn bộ các project C# và Test |
| `src/SimplePLC.Domain` | Tầng lõi Domain (0 phụ thuộc ngoài) |
| `src/SimplePLC.Protocol` | Codec Modbus RTU/TCP, cấu trúc Wire Format, CRC-16 |
| `src/SimplePLC.Application` | Compiler (FBD → Bytecode), Validators, UseCases |
| `src/SimplePLC.Infrastructure` | Giao tiếp Serial/TCP/MQTT, P/Invoke Native Security, Simulator |
| `SimplePLC.Studio` | Ứng dụng WPF Desktop IDE (`SynaptixIDE.exe`) |
| `native/SimplePLC.NativeSecurity` | Mã nguồn C++20 tạo `SimplePLC.NativeSecurity.dll` |
| `tools/` | `SimplePLC.McuEmulator`, `SimplePLC.FactoryTool`, `SimplePLC.ProvisioningCli`, `create-release.ps1` |
| `tests/` & `SimplePLC.Studio.Tests/` | 6 dự án Unit Test & Integration Test |
| `installer/` | Cấu hình Obfuscar (`obfuscar.xml`), Inno Setup (`SynaptixIDE.iss`), assets |
| `docs/` & `docs-portal/` | Tài liệu kỹ thuật nội bộ & Web Wiki (VitePress) |

### 3.4 Khôi phục gói NuGet (Restore Dependencies)

```powershell
dotnet restore SimplePLC.sln
```

---

## 4. Build & Kiểm Thử Cục Bộ (Manual Build & Test)

### 4.1 Build Native C++20 Security Core (`SimplePLC.NativeSecurity.dll`)

Trước khi build/test bản Release (hoặc kiểm thử lớp bảo mật P/Invoke), cần biên dịch thư viện native C++20 sang `native/bin/win-x64/SimplePLC.NativeSecurity.dll`.

> [!NOTE]
> File `src/SimplePLC.Infrastructure/SimplePLC.Infrastructure.csproj` kiểm tra điều kiện `Exists('..\..\native\bin\win-x64\SimplePLC.NativeSecurity.dll')` để tự động copy DLL vào thư mục output khi build/publish. Do đó, bước build native **phải chạy trước** `dotnet build` / `dotnet publish`.

**Cách 1: Dùng CMake + MSVC (x64 Release)**
```powershell
# 1. Tạo thư mục output nếu chưa có
New-Item -ItemType Directory -Path "native\bin\win-x64" -Force | Out-Null

# 2. Cấu hình CMake cho kiến trúc x64
cmake -S native\SimplePLC.NativeSecurity -B native\build-win-x64 -A x64

# 3. Biên dịch cấu hình Release
cmake --build native\build-win-x64 --config Release

# 4. Copy DLL thành phẩm vào thư mục bin chuẩn
Copy-Item "native\build-win-x64\Release\SimplePLC.NativeSecurity.dll" "native\bin\win-x64\SimplePLC.NativeSecurity.dll" -Force
```

**Cách 2: Dùng MinGW-w64 (`x86_64-w64-mingw32-g++`)**
```powershell
New-Item -ItemType Directory -Path "native\bin\win-x64" -Force | Out-Null

x86_64-w64-mingw32-g++ -std=c++20 -O2 -shared -DSPLC_NATIVE_EXPORTS `
  -I "native\SimplePLC.NativeSecurity\include" `
  "native\SimplePLC.NativeSecurity\src\splc_native_security.cpp" `
  -lbcrypt -static-libgcc -static-libstdc++ `
  -o "native\bin\win-x64\SimplePLC.NativeSecurity.dll"
```

### 4.2 Build Solution (`Debug` và `Release`)

1. **Đảm bảo không có tiến trình `SynaptixIDE.exe` đang chạy gây khóa file (file lock):**
   ```powershell
   Stop-Process -Name SynaptixIDE -Force -ErrorAction SilentlyContinue
   ```

2. **Biên dịch ở chế độ Debug (phát triển hàng ngày):**
   ```powershell
   dotnet build SimplePLC.sln --configuration Debug --no-restore
   ```

3. **Biên dịch ở chế độ Release (kiểm tra Release parity):**
   ```powershell
   dotnet build SimplePLC.sln --configuration Release --no-restore
   ```
   > [!IMPORTANT]
   > Yêu cầu bắt buộc trước khi commit/PR: **0 Error(s)** và **0 Warning(s)**. Lưu ý kiểm tra cả **Debug** và **Release** nếu code có liên quan đến `#if DEBUG` / `#if !DEBUG` hoặc P/Invoke `SimplePLC.NativeSecurity.dll`.

4. **Chạy thử SynaptiX IDE trực tiếp từ mã nguồn:**
   ```powershell
   dotnet run --project SimplePLC.Studio\SimplePLC.Studio.csproj --configuration Debug
   ```

5. **Chạy kèm bộ giả lập MCU (`SimplePLC.McuEmulator`) khi test không có phần cứng thật:**
   ```powershell
   dotnet run --project tools\SimplePLC.McuEmulator\SimplePLC.McuEmulator.csproj --configuration Debug
   ```

### 4.3 Chạy Unit Tests & Kiểm Tra Chất Lượng

1. **Chạy toàn bộ Unit Tests trên cả 6 test projects (không cần phần cứng thật):**
   ```powershell
   dotnet test SimplePLC.sln --configuration Release --no-build --verbosity normal
   ```

2. **Hoặc chạy riêng từng dự án test để debug nhanh:**
   ```powershell
   dotnet test tests\SimplePLC.Domain.Tests\SimplePLC.Domain.Tests.csproj -c Release --no-build
   dotnet test tests\SimplePLC.Protocol.Tests\SimplePLC.Protocol.Tests.csproj -c Release --no-build
   dotnet test tests\SimplePLC.Application.Tests\SimplePLC.Application.Tests.csproj -c Release --no-build
   dotnet test tests\SimplePLC.Infrastructure.Tests\SimplePLC.Infrastructure.Tests.csproj -c Release --no-build
   dotnet test tests\SimplePLC.Provisioning.Tests\SimplePLC.Provisioning.Tests.csproj -c Release --no-build
   dotnet test SimplePLC.Studio.Tests\SimplePLC.Studio.Tests.csproj -c Release --no-build
   ```

3. **Kiểm tra tuân thủ kiến trúc & tài liệu (khuyến nghị trước khi mở PR):**
   ```powershell
   # Kiểm tra ranh giới Clean Architecture
   powershell -ExecutionPolicy Bypass -File .agents\skills\synaptix-backend-arch\scripts\validate-backend-arch.ps1

   # Kiểm tra XML doc comments (bỏ qua chạy lại test nếu vừa chạy ở bước trên)
   powershell -ExecutionPolicy Bypass -File .agents\skills\synaptix-qa-tdd\scripts\validate-tdd-docs.ps1 -SkipTestRun
   ```

4. **Build & kiểm tra Web Wiki (`docs-portal/`) nếu có sửa tài liệu:**
   ```powershell
   cd docs-portal
   npm install   # Chỉ chạy lần đầu
   npm run docs:build
   cd ..
   powershell -ExecutionPolicy Bypass -File .agents\skills\synaptix-docs-techwriter\scripts\validate-docs.ps1
   ```

---

## 5. Quy Trình Đóng Gói & Release Chi Tiết (Manual Release Pipeline)

Phần này mô tả đầy đủ từng thao tác để tạo ra trọn bộ sản phẩm phát hành chuẩn production (tương đương 100% những gì GitHub Actions CI/CD thực hiện).

Giả sử phiên bản cần phát hành là `X.Y.Z` (ví dụ: `2.15.32`).

### Bước 5.1 Nâng phiên bản (Bump Version) & Cập nhật Changelog

1. Mở `SimplePLC.Studio\SimplePLC.Studio.csproj` và cập nhật 3 thẻ phiên bản:
   ```xml
   <Version>2.15.32</Version>
   <AssemblyVersion>2.15.32.0</AssemblyVersion>
   <FileVersion>2.15.32.0</FileVersion>
   ```
   *(Lưu ý: `AssemblyVersion` và `FileVersion` bắt buộc dùng định dạng 4 phần `X.Y.Z.0`.)*
2. Cập nhật phiên bản mới trong `README.md` và ghi chú thay đổi trong `docs/02-platform/02-CONTRACT_CHANGELOG.md`.

### Bước 5.2 Publish Bản Portable Single-File (`publish\win-x64\`)

Bản Portable gộp toàn bộ runtime .NET 8 và thư viện vào 1 file `.exe` duy nhất, không cần cài đặt:

```powershell
$Version = "2.15.32"
$AsmVersion = "$Version.0"

# Dọn thư mục publish cũ
Remove-Item -Path "publish\win-x64" -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path "publish\win-x64" -Force | Out-Null

# Publish Single-File Self-Contained cho Windows x64
dotnet publish SimplePLC.Studio\SimplePLC.Studio.csproj `
  --configuration Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:Version=$Version `
  -p:AssemblyVersion=$AsmVersion `
  -p:FileVersion=$AsmVersion `
  -o publish\win-x64

# Tạo bản sao tên SimplePLC.Studio.exe để tương thích ngược với Auto-Updater cũ
Copy-Item "publish\win-x64\SynaptixIDE.exe" "publish\win-x64\SimplePLC.Studio.exe" -Force
```

### Bước 5.3 Publish Bản Staging cho Windows Installer (`installer\dist\staging\`)

Khác với bản Portable, bộ cài đặt Inno Setup cần các file `.dll` tách rời trong thư mục `staging\` để **Obfuscar** có thể làm rối mã IL trước khi nén:

```powershell
$StagingDir = "installer\dist\staging"
Remove-Item -Path $StagingDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path "$StagingDir\Tools" -Force | Out-Null

# 1. Publish SynaptiX IDE (không PublishSingleFile)
dotnet publish SimplePLC.Studio\SimplePLC.Studio.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:Version=$Version `
  -p:AssemblyVersion=$AsmVersion `
  -p:FileVersion=$AsmVersion `
  -o $StagingDir

# 2. Publish công cụ giả lập MCU đi kèm vào staging\Tools\
dotnet publish tools\SimplePLC.McuEmulator\SimplePLC.McuEmulator.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -o "$StagingDir\Tools"

# 3. Copy icon ứng dụng
Copy-Item "SimplePLC.Studio\Assets\app.ico" "$StagingDir\app.ico" -Force
```

### Bước 5.4 Làm Rối Mã IL Bằng Obfuscar

Cấu hình `installer\obfuscar.xml` áp dụng bảo vệ cho 5 assembly cốt lõi (`SimplePLC.Domain.dll`, `SimplePLC.Protocol.dll`, `SimplePLC.Application.dll`, `SimplePLC.Infrastructure.dll`, `SynaptixIDE.dll`) với các tùy chọn: giữ Public API (`KeepPublicApi=true` để không gãy WPF XAML bindings), ẩn Private API, đổi tên Fields/Properties/Events, mã hóa chuỗi (`HideStrings=true`) và tối ưu method (`OptimizeMethods=true`).

Thực hiện trực tiếp trong thư mục `staging\`:
```powershell
Copy-Item "installer\obfuscar.xml" "$StagingDir\obfuscar.xml" -Force

Push-Location $StagingDir
obfuscar.console obfuscar.xml
Pop-Location

# Ghi đè các DLL đã obfuscate trở lại thư mục staging và dọn file tạm
Copy-Item "$StagingDir\obfuscated\*.dll" $StagingDir -Force
Remove-Item "$StagingDir\obfuscated" -Recurse -Force
Remove-Item "$StagingDir\obfuscar.xml" -Force
```

*(Tùy chọn kiểm chứng bảo mật trên bản đã obfuscate:)*
```powershell
powershell -ExecutionPolicy Bypass -File scripts\run_security_audit_suite.ps1
```

### Bước 5.5 Biên Dịch Bộ Cài Đặt Windows Setup (Inno Setup 6)

Script `installer\SynaptixIDE.iss` đóng gói toàn bộ `installer\dist\staging\*` bằng chuẩn nén `lzma2/ultra64`, tự động tạo shortcut Desktop/Start Menu, liên kết đuôi file `.synx` và shortcut `SynaptiX MCU Emulator`.

```powershell
# Đảm bảo đã có wizard_large.bmp và wizard_small.bmp trong installer\
# (Nếu chưa có, chạy: python installer\generate_assets.py)

& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "/DMyAppVersion=$Version" "installer\SynaptixIDE.iss"
```

Thành phẩm sinh ra tại: `installer\dist\SynaptiX_IDE_Setup_v2.15.32.exe`.

Copy file Setup sang `publish\win-x64\` để gom chung các artifact phát hành:
```powershell
Copy-Item "installer\dist\SynaptiX_IDE_Setup_v$Version.exe" "publish\win-x64\" -Force
```

### Bước 5.6 Đóng Gói ZIP, Tính Checksum SHA-256 & Tạo `latest.json`

1. **Nén bản Portable ZIP:**
   ```powershell
   Compress-Archive `
     -Path "publish\win-x64\SynaptixIDE.exe", "publish\win-x64\SimplePLC.Studio.exe" `
     -DestinationPath "publish\win-x64\SynaptiX-IDE-v$Version-win-x64.zip" `
     -Force
   ```

2. **Tạo file `SHA256SUMS.txt` cho tất cả `.exe` và `.zip`:**
   ```powershell
   $files = Get-ChildItem -Path "publish\win-x64" -File | Where-Object { $_.Extension -in '.exe', '.zip' -and $_.Length -gt 0 }
   $hashes = foreach ($f in $files) {
       $h = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash
       "$h  $($f.Name)"
   }
   $hashes | Set-Content -Path "publish\win-x64\SHA256SUMS.txt" -Encoding Ascii
   ```

3. **Tạo manifest `latest.json` (phục vụ Auto-Updater tải trực tiếp không dính giới hạn rate-limit GitHub API):**
   ```powershell
   $Tag = "v$Version"
   $manifest = @{
       version = $Version
       tag = $Tag
       publishedAt = (Get-Date -Format "yyyy-MM-ddTHH:mm:ssZ")
       summary = @{
           en = "- Official SynaptiX IDE release.`n- Industrial Hardware: SynaptiX Industrial Controller & Edge Gateways support.`n- Zero-downtime auto-update engine."
           vi = "- Phiên bản chính thức của SynaptiX IDE.`n- Chuẩn phần cứng: Hỗ trợ SynaptiX Industrial Controller & Edge Gateways.`n- Tự động cập nhật và hoán đổi tệp an toàn."
       }
       downloadUrl = "https://github.com/SynaptiXCompany/SynaptiX-IDE-Releases/releases/download/$Tag/SynaptixIDE.exe"
       setupUrl    = "https://github.com/SynaptiXCompany/SynaptiX-IDE-Releases/releases/download/$Tag/SynaptiX_IDE_Setup_v$Version.exe"
       zipUrl      = "https://github.com/SynaptiXCompany/SynaptiX-IDE-Releases/releases/download/$Tag/SynaptiX-IDE-v$Version-win-x64.zip"
   }
   $manifest | ConvertTo-Json -Depth 4 | Set-Content -Path "publish\win-x64\latest.json" -Encoding utf8
   ```

### Bước 5.7 Gắn Git Tag & Phát Hành Lên GitHub

#### Cách A: Phát hành qua GitHub Actions CI/CD (Chuẩn sản xuất)
Khi bạn commit trên `dev`, merge `--ff-only` sang `main`, tạo annotated tag `vX.Y.Z` và push tag lên `origin`, workflow `.github/workflows/ci.yml` trên runner `[self-hosted, Windows, X64]` sẽ tự động build lại toàn bộ các bước trên và đẩy release sang `SynaptiXCompany/SynaptiX-IDE-Releases` (yêu cầu GitHub Repository Secret `RELEASE_TOKEN` có quyền ghi vào repo release):

```powershell
# 1. Commit thay đổi version & changelog trên nhánh dev
git add SimplePLC.Studio\SimplePLC.Studio.csproj README.md docs\02-platform\02-CONTRACT_CHANGELOG.md
git commit -m "chore(release): bump version to $Version"
git push origin dev

# 2. Fast-forward merge sang nhánh main
git checkout main
git pull origin main
git merge dev --ff-only

# 3. Gắn tag và push lên origin (kích hoạt CI/CD)
git tag -a "v$Version" -m "Release v$Version"
git push origin main --tags
```

#### Cách B: Upload Release thủ công bằng GitHub CLI (`gh`)
Trong trường hợp runner CI offline hoặc cần phát hành khẩn từ máy local sau khi đã hoàn tất **Bước 5.1 → 5.6**:

```powershell
gh release create "v$Version" `
  --repo SynaptiXCompany/SynaptiX-IDE-Releases `
  --title "SynaptiX IDE v$Version" `
  --notes "Official release v$Version of SynaptiX IDE." `
  --latest `
  "publish\win-x64\SynaptiX_IDE_Setup_v$Version.exe" `
  "publish\win-x64\SynaptixIDE.exe" `
  "publish\win-x64\SimplePLC.Studio.exe" `
  "publish\win-x64\SynaptiX-IDE-v$Version-win-x64.zip" `
  "publish\win-x64\SHA256SUMS.txt" `
  "publish\win-x64\latest.json"
```

---

## 6. Đối Chiếu Script Tự Động & Xử Lý Lỗi Thường Gặp

### 6.1 Bảng ánh xạ các script tự động có sẵn trong repo

Sau khi đã nắm vững các bước thủ công ở Phần 4 & 5, bạn có thể dùng các script PowerShell có sẵn để tiết kiệm thời gian:

| Script | Các bước thủ công được gộp tự động | Ghi chú sử dụng |
| :--- | :--- | :--- |
| `native\build-native.ps1` | Bước 4.1 (CMake + MSVC hoặc MinGW-w64 → `native\bin\win-x64\`) | Truyền `-RequireNative` nếu muốn báo lỗi ngay khi thiếu compiler |
| `installer\build-installer.ps1` | Bước 4.1 + 5.3 + 5.4 (Obfuscar) + 5.5 (Inno Setup) | Tự kill `SynaptixIDE.exe`, nhận `-Version` và `-SkipPublish` |
| `scripts\cicd_local.ps1` | Bước 4.2 + 4.3 (Tests) + 5.2 (Portable) + 5.5 + 5.6 | Nhận `-Version`, `-SkipTests`, `-SkipInstaller`, `-GitHubToken` |
| `tools\create-release.ps1` | Bước 4.3 (Tests) + 5.7 Cách A (tạo & push tag `vX.Y.Z`) | Chỉ chạy khi working tree sạch, kích hoạt `.github/workflows/ci.yml` |

### 6.2 Xử lý lỗi thường gặp (Troubleshooting)

| Triệu chứng / Lỗi | Nguyên nhân gốc | Cách khắc phục |
| :--- | :--- | :--- |
| `The process cannot access the file ... SynaptixIDE.exe` khi build | Ứng dụng IDE hoặc Emulator đang mở | Chạy `Stop-Process -Name SynaptixIDE, SimplePLC.McuEmulator -Force -ErrorAction SilentlyContinue` rồi build lại. |
| `CMake configure failed` hoặc không tìm thấy compiler C++ | Thiếu Visual Studio C++ Build Tools hoặc chưa có `cmake` trong `PATH` | Cài Workload `Desktop development with C++` (Mục 2.3) hoặc dùng MinGW-w64 `x86_64-w64-mingw32-g++`. |
| `obfuscar.console : The term is not recognized` | Đã cài `Obfuscar.GlobalTool` nhưng chưa có `%USERPROFILE%\.dotnet\tools` trong `PATH` | Mở lại terminal mới hoặc thêm `%USERPROFILE%\.dotnet\tools` vào User `PATH`. |
| `ISCC.exe` không tìm thấy hoặc lỗi đường dẫn trên runner | Inno Setup 6 chưa cài, hoặc workspace nằm trong `C:\Windows\System32\...` (WOW64 redirection) | Cài Inno Setup 6 (`winget install JRSoftware.InnoSetup`). Nếu chạy trong `System32`, dùng `subst X: <repoRoot>` như trong `installer\build-installer.ps1`. |
| Test pass ở `Debug` nhưng fail ở `Release` | Khác biệt biên dịch có điều kiện `#if DEBUG` / `#if !DEBUG` (ví dụ `VendorSecret: null` ở Release) hoặc thiếu `SimplePLC.NativeSecurity.dll` | Luôn build `native\SimplePLC.NativeSecurity` trước và chạy `dotnet test SimplePLC.sln -c Release`. |
| Lỗi `WPF` binding sau khi Obfuscar | Đổi tên property public mà XAML binding tham chiếu | Đảm bảo `KeepPublicApi` giữ giá trị `true` trong `installer\obfuscar.xml` và kiểm tra file thực thi trong `installer\dist\staging\`. |
