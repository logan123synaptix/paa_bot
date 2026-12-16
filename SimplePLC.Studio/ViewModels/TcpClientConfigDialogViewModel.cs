using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Domain.Enums;
using SimplePLC.Studio.Models;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel phục vụ hộp thoại cấu hình chuyên sâu khối Socket TCP Client / Stream Passthrough.
/// Quản lý thông số máy chủ, tự động kết nối lại, gói tin báo danh, duy trì kết nối PING và cơ chế Apply / Cancel.
/// </summary>
public partial class TcpClientConfigDialogViewModel : ObservableObject
{
    /// <summary>
    /// Cho biết chân Data mặc định trên Logic Graph đang có dây nối hay không.
    /// </summary>
    public bool IsDataTagWiredFromCanvas => Node.DataConnector.IsConnected;

    /// <summary>
    /// Node ViewModel được liên kết trong FBD Canvas.
    /// </summary>
    public TcpClientNodeViewModel Node { get; }

    /// <summary>
    /// Danh mục tag toàn cục để chọn nguồn dữ liệu.
    /// </summary>
    public TagCatalogViewModel? TagCatalog { get; }

    private static SimplePLC.Domain.Models.BlockProtocolLimits Limits =>
        Services.AppServices.Instance.CurrentProduct?.BlockLimits
        ?? SimplePLC.Domain.Models.BlockProtocolLimits.Default;

    public int MaxHostChars => Limits.TcpHostMaxChars;
    public int MaxHeartbeatChars => Limits.TcpHeartbeatMaxChars;
    public int MaxRegistrationChars => Limits.TcpRegistrationMaxChars;
    public int MaxTemplateChars => Limits.TcpTemplateMaxChars;
    public int MaxFields => Limits.MaxTcpFieldsPerSlot;

    public string HostCounterText => $"{(RemoteHost?.Length ?? 0)}/{MaxHostChars}";
    public string HeartbeatCounterText => $"{(HeartbeatPayload?.Length ?? 0)}/{MaxHeartbeatChars}";
    public string RegistrationCounterText => $"{(RegistrationPayload?.Length ?? 0)}/{MaxRegistrationChars}";
    public string TemplateCounterText => $"{(CustomTemplate?.Length ?? 0)}/{MaxTemplateChars}";

    public bool HasHostError => !string.IsNullOrEmpty(HostErrorMessage);
    public string HostErrorMessage =>
        SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHost(RemoteHost, out string err, Services.LocalizationService.Instance.IsVietnamese, MaxHostChars)
            ? string.Empty
            : err;

    private bool _hasAttemptedApply;

    public bool HasHeartbeatError => IsHeartbeatEnabled && !string.IsNullOrEmpty(HeartbeatErrorMessage);
    public string HeartbeatErrorMessage
    {
        get
        {
            if (IsHeartbeatEnabled && string.IsNullOrWhiteSpace(HeartbeatPayload))
            {
                if (!_hasAttemptedApply)
                    return string.Empty;

                return Services.LocalizationService.Instance.IsVietnamese
                    ? "Vui lòng nhập nội dung Heartbeat PING khi bật chu kỳ gửi (> 0s)."
                    : "Heartbeat PING payload is required when Heartbeat Interval > 0.";
            }

            return SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHeartbeat(HeartbeatPayload, out string err, Services.LocalizationService.Instance.IsVietnamese, MaxHeartbeatChars)
                ? string.Empty
                : err;
        }
    }

    public bool HasRegistrationError => IsRegistrationEnabled && !string.IsNullOrEmpty(RegistrationErrorMessage);
    public string RegistrationErrorMessage
    {
        get
        {
            if (IsRegistrationEnabled && string.IsNullOrWhiteSpace(RegistrationPayload))
            {
                if (!_hasAttemptedApply)
                    return string.Empty;

                return Services.LocalizationService.Instance.IsVietnamese
                    ? "Vui lòng nhập nội dung gói tin báo danh khi bật Send on Connect."
                    : "Registration payload is required when Send on Connect is enabled.";
            }

            return SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpRegistration(RegistrationPayload, out string err, Services.LocalizationService.Instance.IsVietnamese, MaxRegistrationChars)
                ? string.Empty
                : err;
        }
    }

    public bool HasTemplateError => !string.IsNullOrEmpty(TemplateErrorMessage);
    public string TemplateErrorMessage
    {
        get
        {
            if (string.IsNullOrEmpty(CustomTemplate))
                return string.Empty;

            if (CustomTemplate.Contains("{unit}", StringComparison.Ordinal))
            {
                return Services.LocalizationService.Instance.IsVietnamese
                    ? "Token '{unit}' không được firmware MCU hỗ trợ."
                    : "Token '{unit}' is not supported by MCU firmware.";
            }

            int tagCount = Math.Clamp(Fields.Count > 0 ? Fields.Count : (Node?.CustomConnectors.Count ?? 0), 0, MaxFields);
            var calc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(CustomTemplate, tagCount);
            if (System.Text.Encoding.UTF8.GetByteCount(CustomTemplate) > MaxTemplateChars || calc.WorstCaseLength > MaxTemplateChars || calc.IsExceeded)
            {
                return Services.LocalizationService.Instance.IsVietnamese
                    ? $"Độ dài xấu nhất ({calc.WorstCaseLength} bytes) vượt quá giới hạn {MaxTemplateChars} bytes của MCU."
                    : $"Worst-case expanded length ({calc.WorstCaseLength} bytes) exceeds MCU {MaxTemplateChars}-byte limit.";
            }

            return string.Empty;
        }
    }

    public bool HasDuplicateFieldKeys => !string.IsNullOrEmpty(FieldKeysErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDuplicateFieldKeys))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _fieldKeysErrorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodicMode))]
    [NotifyPropertyChangedFor(nameof(IsEventMode))]
    [NotifyPropertyChangedFor(nameof(SummaryTriggerText))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _triggerMode = "Event";

    public bool IsPeriodicMode => string.Equals(TriggerMode, "Cyclic", StringComparison.OrdinalIgnoreCase) || string.Equals(TriggerMode, "Periodic", StringComparison.OrdinalIgnoreCase);
    public bool IsEventMode => !IsPeriodicMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryTriggerText))]
    private ushort _periodicIntervalSec = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasPeriodicIntervalError;

    [ObservableProperty]
    private string _periodicIntervalErrorMessage = string.Empty;

    [ObservableProperty]
    private string _periodicIntervalSecText = "5";

    partial void OnPeriodicIntervalSecTextChanged(string value) => ValidatePeriodicIntervalSec(normalizeIfValid: false);

    public string SummaryTriggerText => IsPeriodicMode
        ? (Services.LocalizationService.Instance.IsVietnamese ? $"Định kỳ ({PeriodicIntervalSec}s)" : $"Cyclic ({PeriodicIntervalSec}s)")
        : (Services.LocalizationService.Instance.IsVietnamese ? "Theo xung Trig" : "On Trig Pulse");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummarySocketText))]
    [NotifyPropertyChangedFor(nameof(HostCounterText))]
    [NotifyPropertyChangedFor(nameof(HasHostError))]
    [NotifyPropertyChangedFor(nameof(HostErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _remoteHost = "192.168.1.100";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummarySocketText))]
    private ushort _remotePort = 8888;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasRemotePortError;

    [ObservableProperty]
    private string _remotePortErrorMessage = string.Empty;

    [ObservableProperty]
    private string _remotePortText = "8888";

    partial void OnRemotePortTextChanged(string value) => ValidateRemotePort(normalizeIfValid: false);

    [ObservableProperty]
    private ushort _reconnectDelaySec = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasReconnectDelaySecError;

    [ObservableProperty]
    private string _reconnectDelaySecErrorMessage = string.Empty;

    [ObservableProperty]
    private string _reconnectDelaySecText = "5";

    partial void OnReconnectDelaySecTextChanged(string value) => ValidateReconnectDelaySec(normalizeIfValid: false);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryHeartbeatText))]
    [NotifyPropertyChangedFor(nameof(IsHeartbeatEnabled))]
    [NotifyPropertyChangedFor(nameof(HasHeartbeatError))]
    [NotifyPropertyChangedFor(nameof(HeartbeatErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private ushort _heartbeatIntervalSec = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasHeartbeatIntervalSecError;

    [ObservableProperty]
    private string _heartbeatIntervalSecErrorMessage = string.Empty;

    [ObservableProperty]
    private string _heartbeatIntervalSecText = "30";

    partial void OnHeartbeatIntervalSecTextChanged(string value) => ValidateHeartbeatIntervalSec(normalizeIfValid: false);

    partial void OnReconnectDelaySecChanged(ushort value)
    {
        string text = value.ToString();
        if (ReconnectDelaySecText != text) ReconnectDelaySecText = text;
    }

    private void ValidateRemotePort(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(RemotePortText, RemotePort, 1, ushort.MaxValue);
        HasRemotePortError = !res.IsValid;
        RemotePortErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            RemotePort = res.Value;
            if (normalizeIfValid && RemotePortText != res.DisplayText) RemotePortText = res.DisplayText;
        }
    }

    private void ValidateReconnectDelaySec(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(ReconnectDelaySecText, ReconnectDelaySec, 0, ushort.MaxValue);
        HasReconnectDelaySecError = !res.IsValid;
        ReconnectDelaySecErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            ReconnectDelaySec = res.Value;
            if (normalizeIfValid && ReconnectDelaySecText != res.DisplayText) ReconnectDelaySecText = res.DisplayText;
        }
    }

    private void ValidateHeartbeatIntervalSec(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(HeartbeatIntervalSecText, HeartbeatIntervalSec, 0, ushort.MaxValue);
        HasHeartbeatIntervalSecError = !res.IsValid;
        HeartbeatIntervalSecErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            HeartbeatIntervalSec = res.Value;
            if (normalizeIfValid && HeartbeatIntervalSecText != res.DisplayText) HeartbeatIntervalSecText = res.DisplayText;
        }
    }

    private void ValidatePeriodicIntervalSec(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(PeriodicIntervalSecText, PeriodicIntervalSec, 1, ushort.MaxValue);
        HasPeriodicIntervalError = !res.IsValid;
        PeriodicIntervalErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            PeriodicIntervalSec = res.Value;
            if (normalizeIfValid && PeriodicIntervalSecText != res.DisplayText) PeriodicIntervalSecText = res.DisplayText;
        }
    }

    [RelayCommand]
    public void CommitPeriodicIntervalSec() => ValidatePeriodicIntervalSec(normalizeIfValid: true);

    /// <summary>
    /// Kiểm tra và chuẩn hóa giá trị RemotePort (1..65535) khi rời ô hoặc nhấn Enter. Giữ nguyên chuỗi sai để báo lỗi đỏ.
    /// </summary>
    [RelayCommand]
    public void CommitRemotePort() => ValidateRemotePort(normalizeIfValid: true);

    /// <summary>
    /// Kiểm tra và chuẩn hóa giá trị ReconnectDelaySec (0..65535s) khi rời ô hoặc nhấn Enter. Giữ nguyên chuỗi sai để báo lỗi đỏ.
    /// </summary>
    [RelayCommand]
    public void CommitReconnectDelaySec() => ValidateReconnectDelaySec(normalizeIfValid: true);

    /// <summary>
    /// Kiểm tra và chuẩn hóa giá trị HeartbeatIntervalSec (0..65535s) khi rời ô hoặc nhấn Enter. Giữ nguyên chuỗi sai để báo lỗi đỏ.
    /// </summary>
    [RelayCommand]
    public void CommitHeartbeatIntervalSec() => ValidateHeartbeatIntervalSec(normalizeIfValid: true);

    /// <summary>
    /// True nếu có ít nhất một trường đang chứa giá trị không hợp lệ.
    /// </summary>
    public bool HasValidationErrors =>
        HasRemotePortError ||
        HasReconnectDelaySecError ||
        HasHeartbeatIntervalSecError ||
        (IsPeriodicMode && HasPeriodicIntervalError) ||
        HasHostError ||
        HasHeartbeatError ||
        HasRegistrationError ||
        (IsCustomMode && HasTemplateError) ||
        (IsFieldsMode && HasDuplicateFieldKeys);

    /// <summary>
    /// Cho phép nhấn Apply khi không có lỗi nhập liệu.
    /// </summary>
    public bool CanApply => !HasValidationErrors;

    /// <summary>
    /// Chỉ báo chu kỳ Heartbeat có đang được kích hoạt (> 0s) hay không.
    /// </summary>
    public bool IsHeartbeatEnabled => HeartbeatIntervalSec > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryHeartbeatText))]
    [NotifyPropertyChangedFor(nameof(HeartbeatCounterText))]
    [NotifyPropertyChangedFor(nameof(HasHeartbeatError))]
    [NotifyPropertyChangedFor(nameof(HeartbeatErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _heartbeatPayload = "PING";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRegistrationEnabled))]
    [NotifyPropertyChangedFor(nameof(SummaryRegistrationText))]
    [NotifyPropertyChangedFor(nameof(HasRegistrationError))]
    [NotifyPropertyChangedFor(nameof(RegistrationErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _registrationType = "None";

    /// <summary>
    /// Chỉ báo cơ chế định danh Gateway có đang được bật (khác None) hay không.
    /// </summary>
    public bool IsRegistrationEnabled => !string.Equals(RegistrationType, "None", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RegistrationCounterText))]
    [NotifyPropertyChangedFor(nameof(HasRegistrationError))]
    [NotifyPropertyChangedFor(nameof(RegistrationErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _registrationPayload = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFieldsMode))]
    [NotifyPropertyChangedFor(nameof(IsCustomMode))]
    [NotifyPropertyChangedFor(nameof(IsJsonMode))]
    [NotifyPropertyChangedFor(nameof(HasJsonError))]
    [NotifyPropertyChangedFor(nameof(ShowJsonValidBadge))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _payloadMode = "JSON";

    /// <summary>
    /// Chế độ Visual JSON Fields Builder (bảng Key : Tag).
    /// </summary>
    public bool IsFieldsMode => string.Equals(PayloadMode, "JSON", StringComparison.OrdinalIgnoreCase) || string.Equals(PayloadMode, "Fields", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Chế độ Custom Payload Template (chuỗi tùy biến / JSON).
    /// </summary>
    public bool IsCustomMode => string.Equals(PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Chỉ báo chế độ JSON / Custom Payload có đang được kích hoạt.
    /// </summary>
    public bool IsJsonMode => IsFieldsMode || IsCustomMode;

    /// <summary>
    /// Danh sách các trường dữ liệu trong bảng JSON Fields Builder.
    /// </summary>
    public ObservableCollection<HttpPayloadFieldViewModel> Fields { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJsonError))]
    [NotifyPropertyChangedFor(nameof(ShowJsonValidBadge))]
    private bool _isJsonValid = true;

    /// <summary>
    /// Cờ báo hiệu hiển thị huy hiệu VALID JSON (chỉ áp dụng ở Custom/JSON mode).
    /// </summary>
    public bool ShowJsonValidBadge => IsJsonMode && IsJsonValid;

    /// <summary>
    /// Cờ báo hiệu template JSON có lỗi cú pháp hay không (chỉ áp dụng khi có lỗi parse JSON thực sự).
    /// </summary>
    public bool HasJsonError => IsJsonMode && !IsJsonValid && !string.IsNullOrEmpty(JsonValidationError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJsonError))]
    private string _jsonValidationError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TemplateCounterText))]
    [NotifyPropertyChangedFor(nameof(HasTemplateError))]
    [NotifyPropertyChangedFor(nameof(TemplateErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _customTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val1\": {val1}\n}";

    [ObservableProperty]
    private SimplePLC.Studio.Models.TagModel? _dataTag;

    /// <summary>
    /// Danh sách các tùy chọn nguồn dữ liệu thô (mục đầu tiên là Chân cắm FBD DataIn Pin - Auto-link).
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<DtuDataTagOptionItem> AvailableDataTags { get; } = new();

    /// <summary>
    /// Tùy chọn nguồn dữ liệu đang được chọn trong ComboBox.
    /// </summary>
    public DtuDataTagOptionItem? SelectedDataTagOption
    {
        get
        {
            if (DataTag == null) return AvailableDataTags.FirstOrDefault();
            var matched = AvailableDataTags.FirstOrDefault(o => o.Tag == DataTag || (o.Tag != null && string.Equals(o.Tag.Name, DataTag.Name, StringComparison.OrdinalIgnoreCase)));
            if (matched != null) return matched;

            var item = new DtuDataTagOptionItem(DataTag, DataTag.DisplayName);
            AvailableDataTags.Add(item);
            return item;
        }
        set
        {
            DataTag = value?.Tag;
            OnPropertyChanged(nameof(SelectedDataTagOption));
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayloadByteSizeText))]
    private string _previewStreamText = string.Empty;

    /// <summary>
    /// Chuỗi kích thước byte của dòng dữ liệu stream trong khung preview.
    /// </summary>
    public string PayloadByteSizeText => $"{System.Text.Encoding.UTF8.GetByteCount(PreviewStreamText ?? string.Empty)} bytes";

    /// <summary>
    /// Tóm tắt địa chỉ máy chủ từ xa socket.
    /// </summary>
    public string SummarySocketText => $"tcp://{RemoteHost}:{RemotePort}";

    /// <summary>
    /// Tóm tắt gói tin và chu kỳ Heartbeat PING.
    /// </summary>
    public string SummaryHeartbeatText
    {
        get
        {
            if (HeartbeatIntervalSec > 0)
            {
                string ping = string.IsNullOrWhiteSpace(HeartbeatPayload) ? "PING" : HeartbeatPayload;
                return $"{ping} ({HeartbeatIntervalSec}s)";
            }
            return Services.LocalizationService.Instance.IsVietnamese ? "Đã tắt" : "Disabled";
        }
    }

    /// <summary>
    /// Tóm tắt chế độ gói tin báo danh (Registration).
    /// </summary>
    public string SummaryRegistrationText => RegistrationType switch
    {
        "OnConnect" => (Services.LocalizationService.Instance.IsVietnamese ? "Gửi khi kết nối (OnConnect)" : "OnConnect"),
        _ => (Services.LocalizationService.Instance.IsVietnamese ? "Không dùng (None)" : "None")
    };

    /// <summary>
    /// Khởi tạo ViewModel hộp thoại cấu hình TCP Client với dữ liệu từ Node và TagCatalog.
    /// </summary>
    public TcpClientConfigDialogViewModel(TcpClientNodeViewModel node, TagCatalogViewModel? tagCatalog = null)
    {
        Node = node;
        TagCatalog = tagCatalog;

        // Sao chép thông số hiện tại từ Node sang buffer của Dialog
        RemoteHost = node.RemoteHost;
        RemotePort = node.RemotePort;
        ReconnectDelaySec = node.ReconnectDelaySec;
        HeartbeatIntervalSec = node.HeartbeatIntervalSec;
        HeartbeatPayload = string.IsNullOrWhiteSpace(node.HeartbeatPayload) ? "PING" : node.HeartbeatPayload;
        RegistrationType = string.IsNullOrEmpty(node.RegistrationType) ? "None" : node.RegistrationType;
        RegistrationPayload = node.RegistrationPayload;
        TriggerMode = string.IsNullOrEmpty(node.TriggerMode) ? "Event" : node.TriggerMode;
        PeriodicIntervalSec = node.PeriodicIntervalSec > 0 ? node.PeriodicIntervalSec : (ushort)5;
        string rawMode = string.IsNullOrEmpty(node.PayloadMode) ? "JSON" : node.PayloadMode;
        PayloadMode = string.Equals(rawMode, "Raw", StringComparison.OrdinalIgnoreCase) ? "Custom" : rawMode;
        CustomTemplate = string.IsNullOrEmpty(node.CustomTemplate)
            ? "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val1\": {val1}\n}"
            : node.CustomTemplate;
        DataTag = node.DataTag;

        Fields.Clear();
        foreach (var field in node.Fields)
        {
            Fields.Add(new HttpPayloadFieldViewModel(
                field.Key,
                field.Tag,
                field.Unit,
                UpdateStreamPreview,
                isWiredFromCanvas: field.Connector?.IsConnected == true));
        }

        // Khởi tạo danh sách nguồn dữ liệu thô (mục đầu tiên là Chân cắm FBD Data Pin)
        RebuildAvailableDataTags();
        Services.LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        UpdateStreamPreview();
    }

    private void RebuildAvailableDataTags()
    {
        AvailableDataTags.Clear();
        AvailableDataTags.Add(new DtuDataTagOptionItem(null, Services.LocalizationService.Tr("SourceUseFbdPinTcp")));
        if (TagCatalog?.AllTags != null)
        {
            foreach (var tag in TagCatalog.AllTags.Where(t => t.Kind != SimplePLC.Domain.Enums.TagKind.None && !string.IsNullOrWhiteSpace(t.Name)))
            {
                AvailableDataTags.Add(new DtuDataTagOptionItem(tag, tag.DisplayName));
            }
        }
        OnPropertyChanged(nameof(SelectedDataTagOption));
    }

    private void OnLanguageChanged()
    {
        RebuildAvailableDataTags();
        UpdateStreamPreview();
        OnPropertyChanged(nameof(SummaryHeartbeatText));
        OnPropertyChanged(nameof(SummaryRegistrationText));
        OnPropertyChanged(nameof(SummaryTriggerText));
    }

    partial void OnTriggerModeChanged(string value) => UpdateStreamPreview();
    partial void OnPeriodicIntervalSecChanged(ushort value)
    {
        string text = value.ToString();
        if (PeriodicIntervalSecText != text) PeriodicIntervalSecText = text;
        UpdateStreamPreview();
    }

    partial void OnRemoteHostChanged(string value) => UpdateStreamPreview();
    partial void OnRemotePortChanged(ushort value)
    {
        string text = value.ToString();
        if (RemotePortText != text) RemotePortText = text;
        UpdateStreamPreview();
    }
    partial void OnHeartbeatIntervalSecChanged(ushort value)
    {
        string text = value.ToString();
        if (HeartbeatIntervalSecText != text) HeartbeatIntervalSecText = text;
        UpdateStreamPreview();
    }
    partial void OnHeartbeatPayloadChanged(string value) => UpdateStreamPreview();
    partial void OnRegistrationTypeChanged(string value) => UpdateStreamPreview();
    partial void OnRegistrationPayloadChanged(string value) => UpdateStreamPreview();
    partial void OnPayloadModeChanged(string value) => UpdateStreamPreview();
    partial void OnCustomTemplateChanged(string value) => UpdateStreamPreview();
    partial void OnDataTagChanged(SimplePLC.Studio.Models.TagModel? value)
    {
        OnPropertyChanged(nameof(SelectedDataTagOption));
        UpdateStreamPreview();
    }

    /// <summary>
    /// Thêm một trường dữ liệu mới vào bảng Visual Field Builder.
    /// </summary>
    [RelayCommand]
    public void AddField()
    {
        if (Fields.Count >= MaxFields)
        {
            return;
        }

        var usedTags = Fields.Select(f => f.Tag).Where(t => t != null).ToHashSet();
        var usedKeys = Fields.Select(f => (f.Key ?? string.Empty).Trim()).Where(k => !string.IsNullOrEmpty(k)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var nextTag = TagCatalog?.AllTags?.FirstOrDefault(t =>
                          t.Kind != TagKind.None &&
                          !string.IsNullOrWhiteSpace(t.Name) &&
                          !usedTags.Contains(t))
                      ?? TagCatalog?.AllTags?.FirstOrDefault(t =>
                          t.Kind != TagKind.None &&
                          !string.IsNullOrWhiteSpace(t.Name))
                      ?? TagCatalog?.AllTags?.FirstOrDefault();

        string baseKey = (nextTag != null && nextTag.Kind != TagKind.None && !string.IsNullOrWhiteSpace(nextTag.Name))
            ? nextTag.Name.ToLowerInvariant()
            : $"field_{Fields.Count + 1}";

        string keyName = baseKey;
        if (usedKeys.Contains(keyName))
        {
            int suffix = 2;
            while (usedKeys.Contains($"{baseKey}_{suffix}"))
            {
                suffix++;
            }
            keyName = $"{baseKey}_{suffix}";
        }

        Fields.Add(new HttpPayloadFieldViewModel(keyName, nextTag, string.Empty, UpdateStreamPreview));
        UpdateStreamPreview();
    }

    /// <summary>
    /// Xóa một trường dữ liệu khỏi bảng Visual Field Builder (chặn nếu đang nối dây trên Logic Graph).
    /// </summary>
    [RelayCommand]
    public void RemoveField(HttpPayloadFieldViewModel? field)
    {
        if (field != null && !field.IsWiredFromCanvas && Fields.Contains(field))
        {
            Fields.Remove(field);
            UpdateStreamPreview();
        }
    }

    /// <summary>
    /// Cập nhật hiển thị dòng byte truyền nhận socket mô phỏng dựa trên cấu hình hiện tại.
    /// </summary>
    public void UpdateStreamPreview()
    {
        if (IsFieldsMode)
        {
            var dict = new Dictionary<string, object>();
            var duplicateKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (var f in Fields)
            {
                string key = string.IsNullOrWhiteSpace(f.Key) ? (f.Tag?.Name ?? "field") : f.Key.Trim();
                object sampleValue = 0;
                if (f.Tag != null)
                {
                    if (f.Tag.DataType == TagDataType.Float32)
                        sampleValue = 25.5;
                    else if (f.Tag.DataType == TagDataType.Boolean)
                        sampleValue = 1;
                    else
                        sampleValue = 100;
                }

                if (!dict.TryAdd(key, sampleValue))
                {
                    duplicateKeys.Add(key);
                }
            }

            if (duplicateKeys.Count > 0)
            {
                string dupList = string.Join(", ", duplicateKeys.Select(k => $"'{k}'"));
                FieldKeysErrorMessage = Services.LocalizationService.Instance.IsVietnamese
                    ? $"Trùng JSON Field Key: {dupList}. Mỗi trường phải có Key duy nhất."
                    : $"Duplicate JSON Field Key: {dupList}. Each field must have a unique key.";
            }
            else
            {
                FieldKeysErrorMessage = string.Empty;
            }

            try
            {
                PreviewStreamText = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
                IsJsonValid = duplicateKeys.Count == 0;
                JsonValidationError = duplicateKeys.Count > 0 ? FieldKeysErrorMessage : string.Empty;
            }
            catch (Exception ex)
            {
                PreviewStreamText = "{}";
                IsJsonValid = false;
                JsonValidationError = ex.Message;
            }
            return;
        }

        FieldKeysErrorMessage = string.Empty;

        // Visual Truth: render ONLY the actual payload sent over TCP so PayloadByteSizeText reflects real wire bytes.
        string tmpl = string.IsNullOrWhiteSpace(CustomTemplate) ? "{val}" : CustomTemplate;
        string rendered = tmpl
            .Replace("{val}", "25.5")
            .Replace("{val1}", "25.5")
            .Replace("{vals}", "[25.5]")
            .Replace("{tag}", DataTag?.Name ?? "VREG0")
            .Replace("{device}", "SPLC-DTU-01")
            .Replace("{ts}", "1714800000");
        rendered = System.Text.RegularExpressions.Regex.Replace(rendered, @"\{val[1-8](?::[0-3])?\}", "25.5");
        rendered = System.Text.RegularExpressions.Regex.Replace(rendered, @"\{tag[1-8]\}", "VREG0");

        string trimmed = rendered.TrimStart();
        bool looksLikeStructuredJson = trimmed.StartsWith("{") || trimmed.StartsWith("[");
        if (!looksLikeStructuredJson)
        {
            // Plain ASCII/scalar template (e.g. "{val}" -> "25.5"): do NOT show "VALID JSON" badge.
            IsJsonValid = false;
            JsonValidationError = string.Empty;
            PreviewStreamText = rendered;
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(rendered);
            IsJsonValid = true;
            JsonValidationError = string.Empty;
            PreviewStreamText = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            IsJsonValid = false;
            JsonValidationError = ex.Message;
            PreviewStreamText = rendered;
        }
    }

    /// <summary>
    /// Đặt lại các thông số cấu hình về giá trị mặc định chuẩn công nghiệp.
    /// </summary>
    [RelayCommand]
    public void ResetDefaults()
    {
        RemoteHost = "192.168.1.100";
        RemotePort = 8888;
        ReconnectDelaySec = 5;
        HeartbeatIntervalSec = 30;
        HeartbeatPayload = "PING";
        RegistrationType = "None";
        RegistrationPayload = string.Empty;
        TriggerMode = "Event";
        PeriodicIntervalSec = 5;
        PayloadMode = "JSON";
        CustomTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val1\": {val1}\n}";
        DataTag = null;
        Fields.Clear();
        UpdateStreamPreview();
    }

    /// <summary>
    /// Kiểm tra hợp lệ toàn bộ các trường và áp dụng vào Node nếu hợp lệ.
    /// </summary>
    public bool TryApply()
    {
        _hasAttemptedApply = true;
        OnPropertyChanged(nameof(HeartbeatErrorMessage));
        OnPropertyChanged(nameof(HasHeartbeatError));
        OnPropertyChanged(nameof(RegistrationErrorMessage));
        OnPropertyChanged(nameof(HasRegistrationError));
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(CanApply));

        ValidateRemotePort(normalizeIfValid: true);
        ValidateReconnectDelaySec(normalizeIfValid: true);
        ValidateHeartbeatIntervalSec(normalizeIfValid: true);
        if (IsPeriodicMode)
        {
            ValidatePeriodicIntervalSec(normalizeIfValid: true);
        }
        if (HasValidationErrors)
        {
            return false;
        }

        Node.RemoteHost = RemoteHost;
        Node.RemotePort = RemotePort;
        Node.ReconnectDelaySec = ReconnectDelaySec;
        Node.HeartbeatIntervalSec = HeartbeatIntervalSec;
        Node.HeartbeatPayload = HeartbeatPayload;
        Node.RegistrationType = RegistrationType;
        Node.RegistrationPayload = RegistrationPayload;
        Node.TriggerMode = TriggerMode;
        Node.PeriodicIntervalSec = PeriodicIntervalSec;
        Node.PayloadMode = PayloadMode;
        Node.CustomTemplate = CustomTemplate;
        Node.DataTag = DataTag;

        for (int i = 0; i < Fields.Count; i++)
        {
            var src = Fields[i];
            if (i < Node.Fields.Count)
            {
                Node.Fields[i].Key = src.Key;
                Node.Fields[i].Tag = src.Tag;
                Node.Fields[i].Unit = src.Unit;
            }
            else
            {
                Node.Fields.Add(new HttpPayloadFieldViewModel(src.Key, src.Tag, src.Unit));
            }
        }
        while (Node.Fields.Count > Fields.Count)
        {
            Node.Fields.RemoveAt(Node.Fields.Count - 1);
        }
        Node.SynchronizeConnectors();
        return true;
    }

    /// <summary>
    /// Áp dụng các thay đổi từ buffer vào Node khi người dùng nhấn Áp dụng (Apply). Bỏ qua nếu đang có lỗi nhập liệu.
    /// </summary>
    public void Apply() => TryApply();
}
