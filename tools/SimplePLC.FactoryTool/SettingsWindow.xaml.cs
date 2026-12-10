using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;
using SimplePLC.Provisioning.Core.Crypto;
using SimplePLC.Provisioning.Core.Models;
using SimplePLC.Provisioning.Core.Services;

namespace SimplePLC.FactoryTool;

/// <summary>
/// Lưu trữ cấu hình trạm nạp xưởng giữa các lần mở ứng dụng.
/// </summary>
public sealed class FactoryToolSettings
{
    /// <summary>Đường dẫn tệp khóa bí mật Root CA (.pem).</summary>
    public string CaPemPath { get; set; } = string.Empty;

    /// <summary>Mật khẩu giải mã Root CA (.pem) nếu có (chỉ giữ trong RAM, không ghi xuống đĩa).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string CaPassphrase { get; set; } = string.Empty;

    /// <summary>Vendor Secret dạng Hex (64 ký tự) phục vụ kiểm tra bắt tay.</summary>
    public string VendorSecretHex { get; set; } = string.Empty;

    /// <summary>Đường dẫn tệp Firmware chính tùy chọn (.bin/.hex).</summary>
    public string FirmwarePath { get; set; } = string.Empty;

    /// <summary>Phiên bản phần cứng (để trống = mặc định 2.0 / 0x0200).</summary>
    public string HwRevision { get; set; } = string.Empty;

    /// <summary>Cờ model thiết bị (mặc định <c>0x0101</c>).</summary>
    public string CertFlags { get; set; } = "0x0101 — SYNX-RIO-884 (Remote I/O 8DI/8DO/4AI)";

    /// <summary>Đường dẫn <c>STM32_Programmer_CLI.exe</c> tùy chọn.</summary>
    public string CliPath { get; set; } = string.Empty;

    /// <summary>Bật chế độ bảo mật nghiêm ngặt Silent Drop.</summary>
    public bool StrictSecurity { get; set; } = true;

    /// <summary>Tự động nâng <c>PRODUCT_STATE</c> sang <c>Closed</c> sau khi FAT đạt.</summary>
    public bool LockChip { get; set; }
}

/// <summary>
/// Cửa sổ thiết lập thông số kỹ thuật một lần và tiện ích sinh khóa cho kỹ sư Firmware.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly FactoryToolSettings _settings;
    private readonly bool _isVietnamese;

    /// <summary>
    /// Khởi tạo cửa sổ cài đặt kỹ thuật.
    /// </summary>
    /// <param name="settings">Đối tượng cấu hình hiện tại.</param>
    /// <param name="isVietnamese">Cờ ngôn ngữ giao diện.</param>
    public SettingsWindow(FactoryToolSettings settings, bool isVietnamese = false)
    {
        _settings = settings;
        _isVietnamese = isVietnamese;
        InitializeComponent();

        CaPemInput.Text = settings.CaPemPath;
        CaPassInput.Password = settings.CaPassphrase;
        VendorSecretInput.Text = settings.VendorSecretHex;
        FirmwareInput.Text = settings.FirmwarePath;
        HwRevInput.Text = settings.HwRevision == "0x0200" ? string.Empty : settings.HwRevision;
        SelectModelItem(settings.CertFlags);
        CliPathInput.Text = settings.CliPath;
        StrictCheck.IsChecked = settings.StrictSecurity;
        LockChipCheck.IsChecked = settings.LockChip;

        ApplyLocalizationAndTooltips();
        UpdatePlaceholders();
    }

    private void ApplyLocalizationAndTooltips()
    {
        if (_isVietnamese)
        {
            Title = "Cài đặt kỹ thuật & Tiện ích khóa";
            HeaderTitle.Text = "Cài đặt kỹ thuật (Thiết lập 1 lần)";
            LblCaPem.Text = "File khóa gốc hãng (Root CA .pem)";
            CaPemPh.Text = "Chọn file khóa gốc .pem (mặc định trong thư mục Keys/)...";
            BtnBrowseCa.Content = "Chọn file...";
            LblCaPass.Text = "Mật khẩu CA (tùy chọn)";
            CaPassPh.Text = "Để trống với khóa Dev";
            LblVendorSecret.Text = "Vendor Secret (64 Hex, dùng khi Verify)";
            VendorSecretPh.Text = "Tự nạp từ Keys/ hoặc nhập 64 ký tự Hex";
            LblFirmware.Text = "Firmware chính tùy chọn (.bin / .hex) — nạp vào 0x08000000";
            FirmwarePh.Text = "Để trống nếu chỉ nạp khóa bảo mật";
            BtnBrowseFw.Content = "Chọn file...";
            LblHwRev.Text = "Phiên bản HW";
            HwRevPh.Text = "VD: 2.0 hoặc 0x0200";
            LblModelFlags.Text = "Mã Model";
            LblCliPath.Text = "STM32_Programmer_CLI (tùy chọn)";
            CliPathPh.Text = "Tự tìm thư mục cài đặt mặc định của ST";
            StrictCheck.Content = "Bật bảo mật nghiêm ngặt (Strict Mode — chặn Modbus thường)";
            LockChipCheck.Content = "Khóa chip sau khi kiểm tra đạt (PRODUCT__STATE Closed — khóa đọc SWD)";
            LblUtils.Text = "Tiện ích cho kỹ sư Firmware:";
            BtnExportBin.Content = "Xuất file 256B .bin...";
            BtnCancel.Content = "Hủy";
            BtnSave.Content = "Lưu cài đặt";
        }

        CaPemInput.ToolTip = _isVietnamese
            ? "Đường dẫn tệp khóa bí mật Root CA (.pem) dùng để ký chứng chỉ cho từng mạch."
            : "Path to Factory Root CA private key (.pem) used to sign each board's certificate.";
        CaPassInput.ToolTip = _isVietnamese
            ? "Mật khẩu giải mã file Root CA Production (để trống nếu dùng khóa Dev)."
            : "Passphrase for encrypted Production Root CA PEM (leave empty for Dev keys).";
        VendorSecretInput.ToolTip = _isVietnamese
            ? "Chuỗi 32 byte (64 ký tự Hex) dùng chung giữa App và Firmware; chỉ cần khi test bắt tay sau nạp."
            : "Shared 32-byte (64 hex chars) secret between App and Firmware; required only for post-flash handshake verification.";
        FirmwareInput.ToolTip = _isVietnamese
            ? "Tùy chọn: chọn file Firmware STM32 nếu muốn nạp từ mạch trắng; bỏ trống nếu mạch đã có sẵn Firmware."
            : "Optional: select STM32 firmware binary to flash blank boards; leave empty to flash security key only.";
        HwRevInput.ToolTip = _isVietnamese
            ? "Chọn phiên bản phần cứng (VD: 2.0) hoặc nhập mã Hex (0x0200)."
            : "Select hardware revision (e.g., 2.0) or enter hex (0x0200).";
        CertFlagsInput.ToolTip = _isVietnamese
            ? "Chọn dòng sản phẩm PLC tương ứng hoặc nhập mã Hex (0x0001)."
            : "Select PLC product model or enter hex code (0x0001).";
        CliPathInput.ToolTip = _isVietnamese
            ? "Bỏ trống để Tool tự tìm STM32_Programmer_CLI.exe ở thư mục mặc định của ST."
            : "Leave empty to auto-detect STM32_Programmer_CLI.exe in ST's default install folder.";
        StrictCheck.ToolTip = _isVietnamese
            ? "Khi bật (Production), mạch từ chối hoàn toàn các lệnh Modbus thường không mã hóa."
            : "When enabled (Production), device silently drops unencrypted plaintext Modbus frames.";
        LockChipCheck.ToolTip = _isVietnamese
            ? "Cảnh báo: Chuyển chip sang PRODUCT_STATE Closed sau khi nạp đạt; không thể đọc/nạp lại qua SWD nếu thiếu Debug Auth."
            : "Warning: Transitions chip to PRODUCT_STATE Closed after FAT; disables SWD read/write without Debug Authentication.";
    }

    private void Input_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdatePlaceholders();
    private void Pass_PasswordChanged(object sender, RoutedEventArgs e) => UpdatePlaceholders();

    private void UpdatePlaceholders()
    {
        if (CaPemPh is null || CaPassPh is null || VendorSecretPh is null ||
            FirmwarePh is null || HwRevPh is null || CliPathPh is null)
        {
            return;
        }

        CaPemPh.Visibility = string.IsNullOrEmpty(CaPemInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        CaPassPh.Visibility = string.IsNullOrEmpty(CaPassInput.Password) ? Visibility.Visible : Visibility.Collapsed;
        VendorSecretPh.Visibility = string.IsNullOrEmpty(VendorSecretInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        FirmwarePh.Visibility = string.IsNullOrEmpty(FirmwareInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        HwRevPh.Visibility = string.IsNullOrEmpty(HwRevInput.Text) ? Visibility.Visible : Visibility.Collapsed;
        CliPathPh.Visibility = string.IsNullOrEmpty(CliPathInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BrowseCa_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PEM Files (*.pem)|*.pem|All Files (*.*)|*.*" };
        if (dlg.ShowDialog() == true) CaPemInput.Text = dlg.FileName;
    }

    private void BrowseFw_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Firmware (*.bin;*.hex)|*.bin;*.hex|All Files (*.*)|*.*" };
        if (dlg.ShowDialog() == true) FirmwareInput.Text = dlg.FileName;
    }

    private void ExportBin_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(CaPemInput.Text))
        {
            MessageBox.Show(
                _isVietnamese ? "Vui lòng chọn file Root CA (.pem) hợp lệ trước." : "Please select a valid Root CA (.pem) file first.",
                "SynaptiX Factory Tool",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        string uidHex = Microsoft.VisualBasic.Interaction.InputBox(
            _isVietnamese ? "Nhập mã UID 96-bit của MCU (24 ký tự Hex):" : "Enter 96-bit MCU UID (24 Hex characters):",
            "Export 256B Security Binary",
            "0102030405060708090A0B0C").Trim();
        if (uidHex.Length != 24) return;

        var saveDlg = new SaveFileDialog { Filter = "Binary (*.bin)|*.bin", FileName = $"provision_{uidHex[..8]}.bin" };
        if (saveDlg.ShowDialog() != true) return;

        using var signer = PemFileCaSigner.LoadFromPemFile(CaPemInput.Text, CaPassInput.Password);
        ushort hw = ParseUShort(HwRevInput.Text, 0x0200);
        ushort flags = ParseUShort(CertFlagsInput.Text, 0x0001);
        byte[]? bin = null;
        try
        {
            bin = SecurityPartitionBuilder.BuildPartition(
                new ProvisioningOptions(Convert.FromHexString(uidHex), hw, flags, StrictCheck.IsChecked == true),
                signer,
                out _);

            File.WriteAllBytes(saveDlg.FileName, bin);
        }
        finally
        {
            if (bin is not null)
            {
                CryptographicOperations.ZeroMemory(bin);
            }
        }

        MessageBox.Show(
            _isVietnamese ? $"Đã xuất file 256 byte tại:\n{saveDlg.FileName}" : $"Exported 256-byte security partition to:\n{saveDlg.FileName}",
            "SynaptiX Factory Tool",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.CaPemPath = CaPemInput.Text.Trim();
        _settings.CaPassphrase = CaPassInput.Password;
        _settings.VendorSecretHex = VendorSecretInput.Text.Trim();
        _settings.FirmwarePath = FirmwareInput.Text.Trim();
        _settings.HwRevision = HwRevInput.Text.Trim();
        _settings.CertFlags = (CertFlagsInput.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString()
            ?? "0x0101 — SYNX-RIO-884 (Remote I/O 8DI/8DO/4AI)";
        _settings.CliPath = CliPathInput.Text.Trim();
        _settings.StrictSecurity = StrictCheck.IsChecked == true;
        _settings.LockChip = LockChipCheck.IsChecked == true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SelectModelItem(string savedValue)
    {
        if (!string.IsNullOrWhiteSpace(savedValue))
        {
            foreach (var item in CertFlagsInput.Items.OfType<System.Windows.Controls.ComboBoxItem>())
            {
                string? content = item.Content?.ToString();
                if (content is not null && content.StartsWith(savedValue.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                {
                    CertFlagsInput.SelectedItem = item;
                    return;
                }
            }
        }
        CertFlagsInput.SelectedIndex = 0;
    }

    internal static ushort ParseUShort(string text, ushort fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        string t = text.Trim();

        int hexIdx = t.IndexOf("0x", StringComparison.OrdinalIgnoreCase);
        if (hexIdx >= 0)
        {
            string hexPart = new string(t[(hexIdx + 2)..].TakeWhile(Uri.IsHexDigit).ToArray());
            if (hexPart.Length > 0 && ushort.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hexVal))
            {
                return hexVal;
            }
        }

        if (t.Contains('.') && Version.TryParse(t, out Version? ver))
        {
            return (ushort)(((ver.Major & 0xFF) << 8) | (ver.Minor & 0xFF));
        }

        return ushort.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort dec) ? dec : fallback;
    }
}
