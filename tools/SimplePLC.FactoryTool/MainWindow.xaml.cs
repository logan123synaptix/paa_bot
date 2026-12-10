using System.IO;
using System.IO.Ports;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using SimplePLC.Application.Models;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Programmers;
using SimplePLC.Provisioning.Core.Services;

namespace SimplePLC.FactoryTool;

/// <summary>
/// Màn hình vận hành chính của <c>SynaptixFactoryTool</c>: 1 nút bấm để nạp khóa 256B và kiểm tra mạch.
/// </summary>
public partial class MainWindow : Window
{
    private const string DpapiPrefix = "dpapi:";

    private static readonly string SettingsFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SynaptiX",
        "factory_tool_settings.json");

    private FactoryToolSettings _settings;
    private bool _isVietnamese;

    /// <summary>
    /// Khởi tạo cửa sổ chính và nạp cấu hình trạm nạp.
    /// </summary>
    public MainWindow()
    {
        _settings = LoadSettings();
        InitializeComponent();
        RefreshComPorts();
        RefreshSummary();
    }

    private void VerifyModeCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (TcpPanel is null || ComPanel is null) return;
        int idx = VerifyModeCombo.SelectedIndex;
        TcpPanel.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        ComPanel.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (idx == 2)
        {
            RefreshComPorts();
        }
    }

    private void TcpInput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (TcpPlaceholder is null) return;
        TcpPlaceholder.Visibility = string.IsNullOrEmpty(TcpInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshComBtn_Click(object sender, RoutedEventArgs e) => RefreshComPorts();

    private void RefreshComPorts()
    {
        string? prev = ComPortCombo.SelectedItem as string;
        string[] ports = SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        ComPortCombo.ItemsSource = ports;
        if (prev is not null && ports.Contains(prev))
        {
            ComPortCombo.SelectedItem = prev;
        }
        else if (ports.Length > 0)
        {
            ComPortCombo.SelectedIndex = 0;
        }
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _isVietnamese) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            SaveSettings(_settings);
            RefreshSummary();
        }
    }

    private async void FlashBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_settings.CaPemPath))
        {
            MessageBox.Show(
                _isVietnamese ? "Chưa chọn file khóa gốc Root CA (.pem) trong Cài đặt." : "Please configure a valid Root CA (.pem) file in Settings first.",
                "SynaptiX Factory Tool",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        FlashBtn.IsEnabled = false;
        SetResult(_isVietnamese ? "Đang nạp và kiểm tra mạch..." : "Provisioning in progress...", "PrimaryBrush");
        DetailLogBox.Text = _isVietnamese ? "Đang kết nối mạch nạp ST-LINK..." : "Connecting to ST-LINK programmer...";
        int currentStep = 1;
        UpdateStepVisuals(currentStep);

        var progress = new Progress<int>(step =>
        {
            currentStep = step;
            UpdateStepVisuals(step);
        });

        try
        {
            using var signer = PemFileCaSigner.LoadFromPemFile(_settings.CaPemPath, _settings.CaPassphrase);
            bool isSimulation = VerifyModeCombo.SelectedIndex == 3;
            SimulatedMcuProgrammer? simProgrammer = isSimulation ? new SimulatedMcuProgrammer() : null;
            await using var simDisposable = simProgrammer;

            IMcuProgrammer programmer = simProgrammer is not null
                ? simProgrammer
                : new Stm32CubeProgrammerAdapter(string.IsNullOrWhiteSpace(_settings.CliPath) ? null : _settings.CliPath);

            DeviceEndpoint? fatEndpoint = isSimulation ? null : BuildFatEndpoint(signer.RootCaPublicKeyXY);
            Func<McuProvisioningProfile, DeviceEndpoint>? fatFactory = null;
            if (simProgrammer is not null)
            {
                byte[] simVendor = string.IsNullOrWhiteSpace(_settings.VendorSecretHex)
                    ? Enumerable.Range(0x41, 32).Select(i => (byte)i).ToArray()
                    : Convert.FromHexString(_settings.VendorSecretHex.Replace(" ", string.Empty, StringComparison.Ordinal));
                fatFactory = prof => simProgrammer.StartSimulatedFatEndpoint(prof, signer.RootCaPublicKeyXY, simVendor);
            }

            var service = new FactoryProvisioningService(programmer);

            string auditPath = Path.Combine(Path.GetDirectoryName(SettingsFilePath)!, "factory_audit.jsonl");
            ushort hwRev = SettingsWindow.ParseUShort(_settings.HwRevision, 0x0200);
            ushort certFlags = SettingsWindow.ParseUShort(_settings.CertFlags, 0x0001);
            string? fwPath = File.Exists(_settings.FirmwarePath) ? _settings.FirmwarePath : null;

            ProvisioningAuditRecord record = await service.ProvisionAsync(
                McuProvisioningProfile.Stm32H523Ccu6,
                signer,
                hwRev,
                certFlags,
                _settings.StrictSecurity,
                fatEndpoint,
                _settings.LockChip,
                auditPath,
                CancellationToken.None,
                fwPath,
                0x08000000u,
                progress,
                fatFactory);

            Step1Status.Text = record.UidHex[..8] + "...";
            Step1Status.Foreground = (Brush)FindResource("SuccessBrush");
            Step2Status.Text = "OK (CRC-32 + WP)";
            Step2Status.Foreground = (Brush)FindResource("SuccessBrush");
            Step3Status.Text = record.FatPassed ? "PASS" : "Logged";
            Step3Status.Foreground = (Brush)FindResource("SuccessBrush");

            string summary = _isVietnamese
                ? $"ĐẠT (PASS) — UID: {record.UidHex}{(record.ChipLocked ? " [ĐÃ KHÓA CHIP]" : "")}"
                : $"PASS — UID: {record.UidHex}{(record.ChipLocked ? " [CHIP LOCKED]" : "")}";
            SetResult(summary, "SuccessBrush");
            DetailLogBox.Text = $"[OK] UID={record.UidHex} Strict={record.StrictSecurityEnforced} FAT={record.FatPassed} Locked={record.ChipLocked}\nAudit: {auditPath}";
        }
        catch (Exception ex)
        {
            MarkStepFailed(currentStep);
            SetResult(_isVietnamese ? "KHÔNG ĐẠT (FAIL) — Xem chi tiết bên dưới" : "FAIL — See error details below", "DangerBrush");
            DetailLogBox.Text = ex.Message;
        }
        finally
        {
            FlashBtn.IsEnabled = true;
        }
    }

    private void UpdateStepVisuals(int activeStep)
    {
        var primary = (Brush)FindResource("PrimaryBrush");
        var success = (Brush)FindResource("SuccessBrush");
        var muted = (Brush)FindResource("TextMutedBrush");
        string waitText = _isVietnamese ? "Chờ" : "Wait";

        Step1Status.Text = activeStep > 1 ? "OK" : "...";
        Step1Status.Foreground = activeStep > 1 ? success : primary;

        Step2Status.Text = activeStep > 2 ? "OK" : (activeStep == 2 ? "..." : waitText);
        Step2Status.Foreground = activeStep > 2 ? success : (activeStep == 2 ? primary : muted);

        Step3Status.Text = activeStep == 3 ? "..." : waitText;
        Step3Status.Foreground = activeStep == 3 ? primary : muted;
    }

    private void MarkStepFailed(int failedStep)
    {
        var danger = (Brush)FindResource("DangerBrush");
        var muted = (Brush)FindResource("TextMutedBrush");
        string skipText = _isVietnamese ? "Bỏ qua" : "Skipped";
        string failText = _isVietnamese ? "LỖI" : "FAILED";

        if (failedStep <= 1)
        {
            Step1Status.Text = failText;
            Step1Status.Foreground = danger;
            Step2Status.Text = skipText;
            Step2Status.Foreground = muted;
            Step3Status.Text = skipText;
            Step3Status.Foreground = muted;
        }
        else if (failedStep == 2)
        {
            Step2Status.Text = failText;
            Step2Status.Foreground = danger;
            Step3Status.Text = skipText;
            Step3Status.Foreground = muted;
        }
        else
        {
            Step3Status.Text = failText;
            Step3Status.Foreground = danger;
        }
    }

    private DeviceEndpoint? BuildFatEndpoint(byte[] caPubXY)
    {
        int mode = VerifyModeCombo.SelectedIndex;
        if (mode == 0) return null;

        byte[] vendorSecret = Convert.FromHexString(_settings.VendorSecretHex.Replace(" ", string.Empty, StringComparison.Ordinal));
        if (mode == 1)
        {
            string addr = TcpInput.Text.Trim();
            if (string.IsNullOrEmpty(addr))
            {
                throw new InvalidOperationException(_isVietnamese ? "Vui lòng nhập địa chỉ IP:Port Modbus TCP." : "Please enter Modbus TCP IP:Port.");
            }
            string[] parts = addr.Split(':');
            int port = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : 502;
            return new TcpEndpoint(parts[0], port, UseSecureTunnel: true, RootCaPublicKeyXY: caPubXY, VendorSecret: vendorSecret);
        }

        string? comPort = ComPortCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(comPort))
        {
            throw new InvalidOperationException(_isVietnamese ? "Không tìm thấy hoặc chưa chọn cổng COM." : "No COM port selected.");
        }
        return new UsbCdcEndpoint(comPort, UseSecureTunnel: true, RootCaPublicKeyXY: caPubXY, VendorSecret: vendorSecret);
    }

    private void LangBtn_Click(object sender, RoutedEventArgs e)
    {
        _isVietnamese = !_isVietnamese;
        Title = _isVietnamese ? "Công cụ nạp khóa xuất xưởng SynaptiX" : "SynaptiX Factory Tool — Board Provisioning";
        TitleText.Text = _isVietnamese ? "Công cụ nạp khóa xuất xưởng SynaptiX" : "SynaptiX Factory Provisioning Tool";
        SubtitleText.Text = _isVietnamese ? "Nạp khóa bảo mật 256 byte qua ST-LINK và kiểm tra bắt tay mạch." : "Flash 256-byte security key via ST-LINK and verify board handshake.";
        SettingsBtn.Content = _isVietnamese ? "Cài đặt..." : "Settings...";
        LeftTitleText.Text = _isVietnamese ? "1. Kết nối & Mục tiêu" : "1. Connection & Target";
        VerifyModeLabel.Text = _isVietnamese ? "Kiểm tra sau nạp" : "Post-Flash Verification";
        VerifyOptNone.Content = _isVietnamese ? "Chỉ nạp qua ST-LINK (Không test kết nối)" : "Flash only (ST-LINK only)";
        VerifyOptTcp.Content = _isVietnamese ? "Kiểm tra qua Modbus TCP" : "Verify via Modbus TCP";
        VerifyOptCom.Content = _isVietnamese ? "Kiểm tra qua USB-CDC (COM)" : "Verify via USB-CDC (COM)";
        VerifyOptSim.Content = _isVietnamese ? "Giả lập ST-LINK + Mạch (Không cần phần cứng)" : "Simulate ST-LINK + Board (No Hardware)";
        TcpLabel.Text = _isVietnamese ? "Địa chỉ Modbus TCP (IP:Port)" : "Modbus TCP Address (IP:Port)";
        TcpPlaceholder.Text = _isVietnamese ? "VD: 192.168.1.50:502" : "e.g., 192.168.1.50:502";
        ComLabel.Text = _isVietnamese ? "Cổng COM (USB-CDC)" : "USB-CDC COM Port";
        RefreshComBtn.Content = _isVietnamese ? "Làm mới" : "Refresh";
        FlashBtn.Content = _isVietnamese ? "Nạp khóa & Kiểm tra mạch" : "Flash & Verify Board";
        RightTitleText.Text = _isVietnamese ? "2. Tiến trình thực hiện" : "2. Execution Progress";
        Step1Label.Text = _isVietnamese ? "1. Đọc mã chip (ST-LINK)" : "1. Read Chip UID (ST-LINK)";
        Step2Label.Text = _isVietnamese ? "2. Nạp khóa 256B & Kiểm CRC-32" : "2. Flash Key & Verify CRC-32";
        Step3Label.Text = _isVietnamese ? "3. Bắt tay thử & Ghi nhật ký" : "3. Handshake & Audit Log";

        if (Step1Status.Text is "Idle" or "Chờ") Step1Status.Text = _isVietnamese ? "Chờ" : "Idle";
        if (Step2Status.Text is "Idle" or "Chờ") Step2Status.Text = _isVietnamese ? "Chờ" : "Idle";
        if (Step3Status.Text is "Idle" or "Chờ") Step3Status.Text = _isVietnamese ? "Chờ" : "Idle";

        if (ResultText.Text is "Ready for next board." or "Sẵn sàng nạp mạch mới.")
        {
            ResultText.Text = _isVietnamese ? "Sẵn sàng nạp mạch mới." : "Ready for next board.";
        }
        if (DetailLogBox.Text is "Waiting for ST-LINK / operator action..." or "Đang chờ kết nối ST-LINK hoặc thao tác nạp...")
        {
            DetailLogBox.Text = _isVietnamese ? "Đang chờ kết nối ST-LINK hoặc thao tác nạp..." : "Waiting for ST-LINK / operator action...";
        }

        RefreshSummary();
    }

    private void RefreshSummary()
    {
        string caName = string.IsNullOrWhiteSpace(_settings.CaPemPath)
            ? (_isVietnamese ? "(Chưa chọn)" : "(Not set)")
            : Path.GetFileName(_settings.CaPemPath);
        string fwName = string.IsNullOrWhiteSpace(_settings.FirmwarePath)
            ? (_isVietnamese ? "Chỉ nạp khóa" : "Security Key only")
            : Path.GetFileName(_settings.FirmwarePath);

        string text = _isVietnamese
            ? $"Khóa gốc: {caName} | Firmware: {fwName} | Nghiêm ngặt: {(_settings.StrictSecurity ? "Bật" : "Tắt")} | Khóa chip: {(_settings.LockChip ? "Bật" : "Tắt")}"
            : $"Root CA: {caName} | Firmware: {fwName} | Strict: {_settings.StrictSecurity} | Lock: {_settings.LockChip}";
        ConfigSummaryText.Text = text;
        ConfigSummaryText.ToolTip = text;
    }

    private void SetResult(string text, string brushKey)
    {
        var brush = (Brush)FindResource(brushKey);
        ResultText.Text = text;
        ResultText.Foreground = brush;
        ResultDot.Fill = brush;
    }

    private static FactoryToolSettings LoadSettings()
    {
        FactoryToolSettings settings = new();
        bool migratedFromPlaintext = false;
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                settings = JsonSerializer.Deserialize<FactoryToolSettings>(File.ReadAllText(SettingsFilePath)) ?? new FactoryToolSettings();
                migratedFromPlaintext = UnprotectVendorSecret(settings);
            }
        }
        catch (IOException)
        {
            // ARCH_ALLOW_SWALLOW: Fallback to default settings if unreadable
        }
        catch (JsonException)
        {
            // ARCH_ALLOW_SWALLOW: Fallback to default settings if JSON is corrupted
        }

        if (migratedFromPlaintext)
        {
            SaveSettings(settings);
        }

        ApplyDefaultKeysIfEmpty(settings);
        return settings;
    }

    private static void ApplyDefaultKeysIfEmpty(FactoryToolSettings settings)
    {
        string keysDir = Path.Combine(AppContext.BaseDirectory, "Keys");
        if (!Directory.Exists(keysDir))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(settings.CaPemPath) || !File.Exists(settings.CaPemPath))
        {
            string? defaultPem = new[]
            {
                Path.Combine(keysDir, "root_ca_priv.pem"),
                Path.Combine(keysDir, "dev_root_ca_priv.pem")
            }.FirstOrDefault(File.Exists);

            defaultPem ??= Directory.GetFiles(keysDir, "*.pem")
                .FirstOrDefault(p => !Path.GetFileName(p).EndsWith("_pub.pem", StringComparison.OrdinalIgnoreCase));

            if (defaultPem is not null)
            {
                settings.CaPemPath = defaultPem;
            }
        }

        if (string.IsNullOrWhiteSpace(settings.VendorSecretHex))
        {
            string secretTxt = Path.Combine(keysDir, "vendor_secret.txt");
            if (File.Exists(secretTxt))
            {
                string hex = File.ReadAllText(secretTxt).Trim();
                if (hex.Length == 64)
                {
                    settings.VendorSecretHex = hex;
                    return;
                }
            }

            string devKeysCs = Path.Combine(keysDir, "DevKeys.cs");
            if (File.Exists(devKeysCs) && TryExtractHexArray(File.ReadAllText(devKeysCs), "VendorSecret", out string csHex))
            {
                settings.VendorSecretHex = csHex;
                return;
            }

            string devKeysH = Path.Combine(keysDir, "dev_keys.h");
            if (File.Exists(devKeysH) && TryExtractHexArray(File.ReadAllText(devKeysH), "SPLC_DEV_VENDOR_SECRET", out string hHex))
            {
                settings.VendorSecretHex = hHex;
            }
        }
    }

    private static bool TryExtractHexArray(string content, string symbolName, out string hexString)
    {
        hexString = string.Empty;
        int idx = content.IndexOf(symbolName, StringComparison.Ordinal);
        if (idx < 0) return false;

        int openBrace = content.IndexOf('{', idx);
        int closeBrace = openBrace >= 0 ? content.IndexOf('}', openBrace) : -1;
        if (openBrace < 0 || closeBrace <= openBrace) return false;

        var bytes = new List<byte>(32);
        foreach (string token in content.Substring(openBrace + 1, closeBrace - openBrace - 1).Split(','))
        {
            string trimmed = token.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                byte.TryParse(trimmed.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out byte value))
            {
                bytes.Add(value);
            }
        }

        if (bytes.Count != 32) return false;
        hexString = Convert.ToHexString(bytes.ToArray());
        return true;
    }

    private static void SaveSettings(FactoryToolSettings settings)
    {
        var persisted = new FactoryToolSettings
        {
            CaPemPath = settings.CaPemPath,
            VendorSecretHex = ProtectVendorSecret(settings.VendorSecretHex),
            FirmwarePath = settings.FirmwarePath,
            HwRevision = settings.HwRevision,
            CertFlags = settings.CertFlags,
            CliPath = settings.CliPath,
            StrictSecurity = settings.StrictSecurity,
            LockChip = settings.LockChip
        };

        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath)!);
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(persisted, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string ProtectVendorSecret(string plainHex)
    {
        if (string.IsNullOrWhiteSpace(plainHex))
        {
            return string.Empty;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainHex);
        try
        {
            byte[] cipherBytes = ProtectedData.Protect(plainBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            return DpapiPrefix + Convert.ToBase64String(cipherBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private static bool UnprotectVendorSecret(FactoryToolSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.VendorSecretHex))
        {
            return false;
        }

        if (!settings.VendorSecretHex.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            // Legacy plaintext hex detected; caller will re-save using DPAPI.
            return true;
        }

        string encoded = settings.VendorSecretHex[DpapiPrefix.Length..];
        byte[]? plainBytes = null;
        try
        {
            byte[] cipherBytes = Convert.FromBase64String(encoded);
            plainBytes = ProtectedData.Unprotect(cipherBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            settings.VendorSecretHex = Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            settings.VendorSecretHex = string.Empty;
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }

        return false;
    }
}
