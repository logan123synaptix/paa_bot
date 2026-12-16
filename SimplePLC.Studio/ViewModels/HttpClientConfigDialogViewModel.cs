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
/// ViewModel phục vụ hộp thoại cấu hình chuyên sâu khối REST API HTTP Client / Webhook.
/// Quản lý tham số kết nối, thời gian chờ, bộ đệm Snapshot, bảng ghép trường Visual Field Builder,
/// chế độ kích hoạt Event/Cyclic, và kiểm tra cú pháp JSON thời gian thực.
/// </summary>
public partial class HttpClientConfigDialogViewModel : ObservableObject
{
    /// <summary>
    /// Tham chiếu tới Node đồ họa gốc trên canvas FBD.
    /// </summary>
    public HttpClientNodeViewModel Node { get; }

    /// <summary>
    /// Danh mục toàn bộ Tag trong dự án PLC phục vụ chọn nguồn dữ liệu.
    /// </summary>
    public TagCatalogViewModel? TagCatalog { get; }

    private readonly SimplePLC.Domain.Models.ProductDefinition? _overrideProduct;

    private SimplePLC.Domain.Models.BlockProtocolLimits Limits =>
        (_overrideProduct ?? Services.AppServices.Instance.CurrentProduct)?.BlockLimits
        ?? SimplePLC.Domain.Models.BlockProtocolLimits.Default;

    public int MaxUrlChars => Limits.HttpUrlMaxChars;
    public int MaxHeadersChars => Limits.HttpHeadersMaxChars;
    public int MaxBodyChars => Limits.HttpBodyMaxChars;
    public int MaxFieldKeyChars => Limits.HttpFieldKeyMaxChars;
    public int MaxFields => Limits.MaxHttpFieldsPerSlot;

    public string UrlCounterText => $"{(Url?.Length ?? 0)}/{MaxUrlChars}";
    public string HeadersCounterText => $"{(CustomHeaders?.Length ?? 0)}/{MaxHeadersChars}";
    public string BodyCounterText => $"{(CustomTemplate?.Length ?? 0)}/{MaxBodyChars}";

    /// <summary>
    /// Phương thức HTTP (POST / PUT).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryEndpointText))]
    private string _method = "POST";

    /// <summary>
    /// Địa chỉ URL Endpoint của REST API Webhook.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryEndpointText))]
    [NotifyPropertyChangedFor(nameof(UrlCounterText))]
    [NotifyPropertyChangedFor(nameof(HasUrlError))]
    [NotifyPropertyChangedFor(nameof(UrlErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _url = "http://api.myserver.com/telemetry";

    /// <summary>
    /// Cho biết URL Endpoint có lỗi định dạng hoặc vượt quá giới hạn ký tự của firmware MCU hay không.
    /// </summary>
    public bool HasUrlError => !string.IsNullOrEmpty(UrlErrorMessage);

    /// <summary>
    /// Thông báo lỗi kiểm định URL Endpoint theo chuẩn firmware MCU V3.
    /// </summary>
    public string UrlErrorMessage =>
        SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpUrl(Url, out string err, MaxUrlChars, Services.LocalizationService.Instance.IsVietnamese)
            ? string.Empty
            : err;

    /// <summary>
    /// Tiêu đề HTTP tùy chỉnh (ví dụ Content-Type, Authorization).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadersCounterText))]
    [NotifyPropertyChangedFor(nameof(HasHeadersError))]
    [NotifyPropertyChangedFor(nameof(HeadersErrorMessage))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _customHeaders = "Content-Type: application/json";

    private bool _hasAttemptedApply;

    /// <summary>
    /// Cho biết Custom Headers có lỗi định dạng hoặc vượt quá giới hạn ký tự hay không.
    /// </summary>
    public bool HasHeadersError => !string.IsNullOrEmpty(HeadersErrorMessage);

    /// <summary>
    /// Thông báo lỗi kiểm định Custom Headers theo chuẩn firmware MCU V3.
    /// </summary>
    public string HeadersErrorMessage
    {
        get
        {
            if (!SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpHeaders(CustomHeaders, out string err, MaxHeadersChars, Services.LocalizationService.Instance.IsVietnamese))
                return err;

            if (_hasAttemptedApply && !string.IsNullOrEmpty(CustomHeaders) &&
                (CustomHeaders.Contains("<token>", StringComparison.OrdinalIgnoreCase) ||
                 CustomHeaders.Contains("<key>", StringComparison.OrdinalIgnoreCase) ||
                 CustomHeaders.Contains("<base64>", StringComparison.OrdinalIgnoreCase)))
            {
                return Services.LocalizationService.Instance.IsVietnamese
                    ? "Vui lòng thay thế placeholder (<token>, <key>, <base64>) bằng giá trị thực tế."
                    : "Please replace placeholder (<token>, <key>, <base64>) with your actual credential.";
            }

            return string.Empty;
        }
    }

    /// <summary>
    /// Thời gian chờ phản hồi tối đa (giây).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryTimeoutText))]
    private ushort _timeoutSec = 10;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasTimeoutSecError;

    [ObservableProperty]
    private string _timeoutSecErrorMessage = string.Empty;

    [ObservableProperty]
    private string _timeoutSecText = "10";

    partial void OnTimeoutSecTextChanged(string value) => ValidateTimeoutSec(normalizeIfValid: false);

    partial void OnTimeoutSecChanged(ushort value)
    {
        string text = value.ToString();
        if (TimeoutSecText != text)
        {
            TimeoutSecText = text;
        }
    }

    private void ValidateTimeoutSec(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(TimeoutSecText, TimeoutSec, 1, 30);
        HasTimeoutSecError = !res.IsValid;
        TimeoutSecErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            TimeoutSec = res.Value;
            if (normalizeIfValid && TimeoutSecText != res.DisplayText)
            {
                TimeoutSecText = res.DisplayText;
            }
        }
    }

    /// <summary>
    /// Kiểm tra và chuẩn hóa giá trị TimeoutSec (1..30s) khi rời ô hoặc nhấn Enter. Giữ nguyên chuỗi sai để báo lỗi đỏ.
    /// </summary>
    [RelayCommand]
    public void CommitTimeoutSec() => ValidateTimeoutSec(normalizeIfValid: true);

    /// <summary>
    /// Chế độ kích hoạt gửi bản tin: Event (theo chân Trig FBD) hoặc Cyclic (định kỳ theo chu kỳ timer).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodicMode))]
    [NotifyPropertyChangedFor(nameof(IsEventMode))]
    [NotifyPropertyChangedFor(nameof(SummaryTriggerText))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _triggerMode = "Event";

    /// <summary>
    /// Cờ chỉ báo chế độ phát định kỳ theo chu kỳ thời gian.
    /// </summary>
    public bool IsPeriodicMode => string.Equals(TriggerMode, "Cyclic", StringComparison.OrdinalIgnoreCase) || string.Equals(TriggerMode, "Periodic", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cờ chỉ báo chế độ phát theo sự kiện (xung kích hoạt chân Trig).
    /// </summary>
    public bool IsEventMode => !IsPeriodicMode;

    /// <summary>
    /// Chu kỳ gửi định kỳ (giây) khi ở chế độ Cyclic.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryTriggerText))]
    private ushort _periodicIntervalSec = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private bool _hasPeriodicIntervalSecError;

    [ObservableProperty]
    private string _periodicIntervalSecErrorMessage = string.Empty;

    [ObservableProperty]
    private string _periodicIntervalSecText = "30";

    partial void OnPeriodicIntervalSecTextChanged(string value) => ValidatePeriodicIntervalSec(normalizeIfValid: false);

    partial void OnPeriodicIntervalSecChanged(ushort value)
    {
        string text = value.ToString();
        if (PeriodicIntervalSecText != text)
        {
            PeriodicIntervalSecText = text;
        }
    }

    private void ValidatePeriodicIntervalSec(bool normalizeIfValid)
    {
        var res = Services.NumericTextCommitHelper.ValidateBoundedUShort(PeriodicIntervalSecText, PeriodicIntervalSec, 1, ushort.MaxValue);
        HasPeriodicIntervalSecError = !res.IsValid;
        PeriodicIntervalSecErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            PeriodicIntervalSec = res.Value;
            if (normalizeIfValid && PeriodicIntervalSecText != res.DisplayText)
            {
                PeriodicIntervalSecText = res.DisplayText;
            }
        }
    }

    /// <summary>
    /// Kiểm tra và chuẩn hóa giá trị PeriodicIntervalSec (1..65535s) khi rời ô hoặc nhấn Enter. Giữ nguyên chuỗi sai để báo lỗi đỏ.
    /// </summary>
    [RelayCommand]
    public void CommitPeriodicIntervalSec() => ValidatePeriodicIntervalSec(normalizeIfValid: true);

    /// <summary>
    /// Cho biết mẫu JSON tùy chỉnh có lỗi token hoặc vượt quá 512 bytes sau bung token hay không.
    /// </summary>
    public bool HasTemplateError => !string.IsNullOrEmpty(TemplateErrorMessage);

    /// <summary>
    /// Thông báo lỗi kiểm định mẫu JSON tùy chỉnh (tối đa 512 bytes worst-case, không hỗ trợ {unit}).
    /// </summary>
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

            int tagCount = Math.Clamp(Fields.Count > 0 ? Fields.Count : (Node?.CustomConnectors.Count ?? 0), 0, 8);
            var calc = SimplePLC.Protocol.Utils.MqttPayloadLengthCalculator.Calculate(CustomTemplate, tagCount);
            if (calc.WorstCaseLength > MaxBodyChars || calc.IsExceeded)
            {
                return Services.LocalizationService.Instance.IsVietnamese
                    ? $"Độ dài xấu nhất ({calc.WorstCaseLength} bytes) vượt quá giới hạn {MaxBodyChars} bytes của MCU."
                    : $"Worst-case expanded length ({calc.WorstCaseLength} bytes) exceeds MCU {MaxBodyChars}-byte limit.";
            }

            return string.Empty;
        }
    }

    /// <summary>
    /// Cho biết bảng Visual Field Builder có các JSON Field Key bị trùng nhau hay không.
    /// </summary>
    public bool HasDuplicateFieldKeys => !string.IsNullOrEmpty(FieldKeysErrorMessage);

    /// <summary>
    /// Thông báo lỗi khi phát hiện các JSON Field Key trùng lặp trong bảng Visual Field Builder.
    /// </summary>
    public string FieldKeysErrorMessage { get; private set; } = string.Empty;

    /// <summary>
    /// True nếu có ít nhất một trường đang hiệu lực chứa giá trị không hợp lệ.
    /// </summary>
    public bool HasValidationErrors =>
        HasUrlError ||
        HasTimeoutSecError ||
        (IsPeriodicMode && HasPeriodicIntervalSecError) ||
        HasHeadersError ||
        (IsFieldsMode && HasDuplicateFieldKeys) ||
        (IsCustomMode && HasTemplateError);

    /// <summary>
    /// Cho phép nhấn Apply khi không có lỗi nhập liệu.
    /// </summary>
    public bool CanApply => !HasValidationErrors;

    /// <summary>
    /// Định dạng tải trọng: JSON (Field Builder), Custom (Mẫu tự do).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFieldsMode))]
    [NotifyPropertyChangedFor(nameof(IsCustomMode))]
    [NotifyPropertyChangedFor(nameof(IsJsonMode))]
    [NotifyPropertyChangedFor(nameof(IsDataTagVisible))]
    [NotifyPropertyChangedFor(nameof(SummaryContentType))]
    [NotifyPropertyChangedFor(nameof(HasValidationErrors))]
    [NotifyPropertyChangedFor(nameof(CanApply))]
    private string _payloadMode = "JSON";

    /// <summary>
    /// Cờ chỉ báo chế độ sử dụng bảng ghép trường Visual Field Builder.
    /// </summary>
    public bool IsFieldsMode => string.Equals(PayloadMode, "JSON", StringComparison.OrdinalIgnoreCase) || string.Equals(PayloadMode, "Fields", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cờ chỉ báo chế độ tùy biến bản mẫu tự do.
    /// </summary>
    public bool IsCustomMode => string.Equals(PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Single-tag Data Source selector hidden (unified with MQTT Pub 8-tag template model).
    /// </summary>
    public bool IsDataTagVisible => false;

    /// <summary>
    /// Cờ chỉ báo đang ở một trong các chế độ JSON (Fields hoặc Custom Template).
    /// </summary>
    public bool IsJsonMode => IsFieldsMode || IsCustomMode;

    /// <summary>
    /// Mẫu JSON tự do khi ở chế độ Custom.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BodyCounterText))]
    private string _customTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val\": {val}\n}";

    /// <summary>
    /// Tag nguồn dữ liệu đơn lẻ (dành cho chế độ Raw Single).
    /// </summary>
    [ObservableProperty]
    private TagModel? _dataTag;

    /// <summary>
    /// Danh sách các tùy chọn nguồn dữ liệu thô (mục đầu tiên là Chân cắm FBD DATA Pin - Auto-link).
    /// </summary>
    public ObservableCollection<DtuDataTagOptionItem> AvailableDataTags { get; } = new();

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

    /// <summary>
    /// Danh sách các trường dữ liệu được gán ghép trong bảng Visual Field Builder (buffer độc lập).
    /// </summary>
    public ObservableCollection<HttpPayloadFieldViewModel> Fields { get; } = new();

    /// <summary>
    /// Chuỗi văn bản xem trước tải trọng sau khi biên dịch và thay thế placeholder.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayloadByteSizeText))]
    private string _previewPayloadText = string.Empty;

    /// <summary>
    /// Chuỗi tóm tắt phương thức và địa chỉ URL máy chủ tiếp nhận.
    /// </summary>
    public string SummaryEndpointText => $"{Method?.ToUpperInvariant()} {Url}";

    /// <summary>
    /// Chuỗi tóm tắt cơ chế kích hoạt gửi bản tin.
    /// </summary>
    public string SummaryTriggerText => IsPeriodicMode
        ? (Services.LocalizationService.Instance.IsVietnamese ? $"Định kỳ ({PeriodicIntervalSec}s)" : $"Periodic ({PeriodicIntervalSec}s)")
        : (Services.LocalizationService.Instance.IsVietnamese ? "Theo xung chân Trig (FBD)" : "On Event (Trig Pin)");

    /// <summary>
    /// Chuỗi ước tính kích thước byte của gói tin tải trọng.
    /// </summary>
    public string PayloadByteSizeText
    {
        get
        {
            int bytes = System.Text.Encoding.UTF8.GetByteCount(PreviewPayloadText ?? string.Empty);
            return $"{bytes} bytes";
        }
    }

    /// <summary>
    /// Tóm tắt nguồn dữ liệu tải trọng thô (Chân cắm FBD DATA Pin hoặc tên Tag).
    /// </summary>
    public string SummarySourceDataText => DataTag != null
        ? $"{DataTag.DisplayName} ({DataTag.DataTypeText})"
        : (Services.LocalizationService.Instance.IsVietnamese ? "Chân DATA (FBD Auto-link)" : "DATA Pin (FBD Auto-link)");

    /// <summary>
    /// Kiểu nội dung HTTP Content-Type tương ứng với định dạng tải trọng hiện tại.
    /// </summary>
    public string SummaryContentType => "application/json";

    /// <summary>
    /// Thời gian chờ phản hồi từ máy chủ HTTP.
    /// </summary>
    public string SummaryTimeoutText => $"{TimeoutSec}s";

    /// <summary>
    /// Cờ chỉ báo tải trọng JSON có hợp lệ cú pháp hay không.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJsonError))]
    private bool _isJsonValid = true;

    /// <summary>
    /// Cờ chỉ báo có lỗi cú pháp JSON hay không.
    /// </summary>
    public bool HasJsonError => !IsJsonValid;

    /// <summary>
    /// Thông báo chi tiết lỗi cú pháp JSON (nếu có).
    /// </summary>
    [ObservableProperty]
    private string _jsonValidationError = string.Empty;

    /// <summary>
    /// Khởi tạo ViewModel cấu hình HTTP Client với bản sao lưu độc lập (Snapshot Buffer).
    /// </summary>
    /// <param name="node">Node đồ họa gốc.</param>
    /// <param name="tagCatalog">Danh mục Tag toàn dự án.</param>
    public HttpClientConfigDialogViewModel(
        HttpClientNodeViewModel node,
        TagCatalogViewModel? tagCatalog,
        SimplePLC.Domain.Models.ProductDefinition? product = null)
    {
        Node = node;
        TagCatalog = tagCatalog;
        _overrideProduct = product;

        // Sao chép thông số từ Node sang Buffer
        Method = node.Method;
        Url = node.Url;
        CustomHeaders = node.CustomHeaders;
        TimeoutSec = node.TimeoutSec;
        TriggerMode = string.IsNullOrEmpty(node.TriggerMode) ? "Event" : node.TriggerMode;
        PeriodicIntervalSec = node.PeriodicIntervalSec;
        string rawMode = string.IsNullOrEmpty(node.PayloadMode) ? "JSON" : node.PayloadMode;
        if (string.Equals(rawMode, "Raw", StringComparison.OrdinalIgnoreCase))
        {
            PayloadMode = "Custom";
            CustomTemplate = string.IsNullOrWhiteSpace(node.CustomTemplate) ? "{val1}" : node.CustomTemplate;
        }
        else
        {
            PayloadMode = rawMode;
            CustomTemplate = node.CustomTemplate;
        }
        DataTag = node.DataTag;

        // Khởi tạo danh sách nguồn dữ liệu thô (mục đầu tiên là Chân cắm FBD DATA Pin)
        RebuildAvailableDataTags();
        Services.LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        // Sao chép danh sách Fields
        foreach (var field in node.Fields)
        {
            Fields.Add(new HttpPayloadFieldViewModel(
                field.Key,
                field.Tag,
                field.Unit,
                UpdatePreview,
                isWiredFromCanvas: field.Connector?.IsConnected == true));
        }

        // Nếu danh sách Fields trống và đang ở chế độ JSON, tạo sẵn 1 trường mẫu
        if (Fields.Count == 0 && TagCatalog?.AllTags?.Count > 0)
        {
            var defaultTag = TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && !string.IsNullOrWhiteSpace(t.Name))
                             ?? TagCatalog.AllTags.FirstOrDefault();
            string initialKey = (defaultTag != null && defaultTag.Kind != TagKind.None) ? defaultTag.Name.ToLowerInvariant() : "temperature";
            Fields.Add(new HttpPayloadFieldViewModel(initialKey, defaultTag, string.Empty, UpdatePreview));
        }

        UpdatePreview();
    }

    /// <summary>
    /// Xây dựng lại danh sách lựa chọn nguồn dữ liệu thô đồng bộ với ngôn ngữ hiện tại.
    /// </summary>
    public void RebuildAvailableDataTags()
    {
        var currentTag = DataTag;
        AvailableDataTags.Clear();
        AvailableDataTags.Add(new DtuDataTagOptionItem(null, Services.LocalizationService.Tr("SourceUseFbdPin")));
        if (TagCatalog?.AllTags != null)
        {
            foreach (var tag in TagCatalog.AllTags.Where(t => t.Kind != SimplePLC.Domain.Enums.TagKind.None && !string.IsNullOrWhiteSpace(t.Name)))
            {
                AvailableDataTags.Add(new DtuDataTagOptionItem(tag, tag.DisplayName));
            }
        }
        if (currentTag != null && !AvailableDataTags.Any(o => o.Tag == currentTag || (o.Tag != null && string.Equals(o.Tag.Name, currentTag.Name, StringComparison.OrdinalIgnoreCase))))
        {
            AvailableDataTags.Add(new DtuDataTagOptionItem(currentTag, currentTag.DisplayName));
        }
        OnPropertyChanged(nameof(SelectedDataTagOption));
    }

    private void OnLanguageChanged()
    {
        RebuildAvailableDataTags();
        UpdatePreview();
        OnPropertyChanged(nameof(SummaryTriggerText));
        OnPropertyChanged(nameof(SummarySourceDataText));
    }

    partial void OnCustomTemplateChanged(string value)
    {
        OnPropertyChanged(nameof(HasTemplateError));
        OnPropertyChanged(nameof(TemplateErrorMessage));
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(CanApply));
        UpdatePreview();
    }

    partial void OnPayloadModeChanged(string value)
    {
        if (string.Equals(CustomHeaders, "Content-Type: text/plain", StringComparison.OrdinalIgnoreCase))
        {
            CustomHeaders = "Content-Type: application/json";
        }

        OnPropertyChanged(nameof(SummaryContentType));
        UpdatePreview();
    }

    partial void OnDataTagChanged(TagModel? value)
    {
        OnPropertyChanged(nameof(SelectedDataTagOption));
        OnPropertyChanged(nameof(SummarySourceDataText));
        UpdatePreview();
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

        var usedTags = Fields
            .Select(f => f.Tag)
            .Where(t => t != null)
            .ToHashSet();
        var usedKeys = Fields
            .Select(f => (f.Key ?? string.Empty).Trim())
            .Where(k => !string.IsNullOrEmpty(k))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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

        Fields.Add(new HttpPayloadFieldViewModel(keyName, nextTag, string.Empty, UpdatePreview));
        UpdatePreview();
    }

    /// <summary>
    /// Xóa một trường dữ liệu khỏi bảng Visual Field Builder.
    /// </summary>
    /// <param name="field">Trường dữ liệu cần xóa.</param>
    [RelayCommand]
    public void RemoveField(HttpPayloadFieldViewModel? field)
    {
        if (field != null && !field.IsWiredFromCanvas && Fields.Contains(field))
        {
            Fields.Remove(field);
            UpdatePreview();
        }
    }

    /// <summary>
    /// Chèn token placeholder vào mẫu JSON tại vị trí con trỏ chuột.
    /// </summary>
    /// <param name="placeholder">Chuỗi placeholder cần chèn.</param>
    /// <param name="caretIndex">Vị trí con trỏ chuột trong ô nhập.</param>
    /// <returns>Vị trí con trỏ mới sau khi chèn.</returns>
    public int InsertPlaceholderAtCaret(string placeholder, int caretIndex)
    {
        if (string.IsNullOrEmpty(placeholder)) return caretIndex;

        string current = CustomTemplate ?? string.Empty;
        if (caretIndex < 0 || caretIndex > current.Length)
        {
            caretIndex = current.Length;
        }

        string newText = current.Insert(caretIndex, placeholder);
        CustomTemplate = newText;
        return caretIndex + placeholder.Length;
    }

    /// <summary>
    /// Chèn token placeholder dự phòng khi không có thông tin con trỏ.
    /// </summary>
    /// <param name="placeholder">Chuỗi token.</param>
    [RelayCommand]
    public void InsertPlaceholder(string placeholder)
    {
        if (string.IsNullOrEmpty(placeholder)) return;
        InsertPlaceholderAtCaret(placeholder, CustomTemplate?.Length ?? 0);
    }

    /// <summary>
    /// Khôi phục toàn bộ thông số về giá trị mặc định chuẩn công nghiệp.
    /// </summary>
    [RelayCommand]
    public void ResetDefaults()
    {
        _hasAttemptedApply = false;
        Method = "POST";
        Url = "http://api.myserver.com/telemetry";
        CustomHeaders = "Content-Type: application/json";
        TimeoutSec = 10;
        TriggerMode = "Event";
        PeriodicIntervalSec = 30;
        PayloadMode = "JSON";
        CustomTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val\": {val}\n}";
        DataTag = null;

        Fields.Clear();
        if (TagCatalog?.AllTags?.Count > 0)
        {
            var defaultTag = TagCatalog.AllTags.FirstOrDefault(t => t.Kind != TagKind.None && !string.IsNullOrWhiteSpace(t.Name))
                             ?? TagCatalog.AllTags.FirstOrDefault();
            string initialKey = (defaultTag != null && defaultTag.Kind != TagKind.None) ? defaultTag.Name.ToLowerInvariant() : "temperature";
            Fields.Add(new HttpPayloadFieldViewModel(initialKey, defaultTag, string.Empty, UpdatePreview));
        }

        UpdatePreview();
    }

    /// <summary>
    /// Kiểm tra hợp lệ toàn bộ các trường đang hiệu lực và áp dụng vào Node nếu hợp lệ.
    /// </summary>
    public bool TryApply()
    {
        _hasAttemptedApply = true;
        OnPropertyChanged(nameof(HeadersErrorMessage));
        OnPropertyChanged(nameof(HasHeadersError));
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(CanApply));

        ValidateTimeoutSec(normalizeIfValid: true);
        if (IsPeriodicMode)
        {
            ValidatePeriodicIntervalSec(normalizeIfValid: true);
        }
        if (HasValidationErrors)
        {
            return false;
        }

        ApplyCore();
        return true;
    }

    /// <summary>
    /// Chèn hoặc cập nhật nhanh một dòng HTTP Header chuẩn (hỗ trợ ghép nhiều header, mỗi dòng một header).
    /// </summary>
    [RelayCommand]
    public void ApplyHeaderPreset(string? headerLine)
    {
        if (string.IsNullOrWhiteSpace(headerLine))
            return;

        int colonIdx = headerLine.IndexOf(':');
        if (colonIdx <= 0)
            return;

        string targetKey = headerLine.Substring(0, colonIdx).Trim();
        var lines = (CustomHeaders ?? string.Empty)
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        int existingIdx = lines.FindIndex(l =>
        {
            int idx = l.IndexOf(':');
            return idx > 0 && string.Equals(l.Substring(0, idx).Trim(), targetKey, StringComparison.OrdinalIgnoreCase);
        });

        if (existingIdx >= 0)
        {
            if (string.Equals(targetKey, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(targetKey, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(targetKey, "Accept", StringComparison.OrdinalIgnoreCase))
            {
                lines[existingIdx] = headerLine.Trim();
            }
        }
        else
        {
            lines.Add(headerLine.Trim());
        }

        CustomHeaders = string.Join("\n", lines);
    }

    /// <summary>
    /// Áp dụng các thay đổi từ buffer vào Node khi người dùng nhấn Áp dụng (Apply). Bỏ qua nếu đang có lỗi nhập liệu.
    /// </summary>
    public void Apply() => TryApply();

    private void ApplyCore()
    {
        Node.Method = Method;
        Node.Url = Url;
        Node.CustomHeaders = CustomHeaders;
        Node.TimeoutSec = TimeoutSec;
        Node.TriggerMode = TriggerMode;
        Node.PeriodicIntervalSec = PeriodicIntervalSec;
        Node.PayloadMode = PayloadMode;
        Node.CustomTemplate = CustomTemplate;
        Node.DataTag = DataTag;

        // Đồng bộ danh sách Fields vào Node theo vị trí để bảo toàn Connector đang nối dây trên Canvas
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
    }

    /// <summary>
    /// Cập nhật nội dung xem trước tải trọng và kiểm tra cú pháp JSON.
    /// </summary>
    public void UpdatePreview()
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

            OnPropertyChanged(nameof(FieldKeysErrorMessage));
            OnPropertyChanged(nameof(HasDuplicateFieldKeys));
            OnPropertyChanged(nameof(HasValidationErrors));
            OnPropertyChanged(nameof(CanApply));

            try
            {
                PreviewPayloadText = JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
                if (duplicateKeys.Count > 0)
                {
                    IsJsonValid = false;
                    JsonValidationError = FieldKeysErrorMessage;
                }
                else
                {
                    IsJsonValid = true;
                    JsonValidationError = string.Empty;
                }
            }
            catch (Exception ex)
            {
                PreviewPayloadText = "{}";
                IsJsonValid = false;
                JsonValidationError = ex.Message;
            }
            return;
        }

        // Chế độ Custom Template
        var tmpl = CustomTemplate ?? string.Empty;
        var rendered = tmpl
            .Replace("{device}", "SPLC-DTU-01")
            .Replace("{ts}", "1714800000")
            .Replace("{vals}", "[25.5, 100]")
            .Replace("{val}", "25.5")
            .Replace("{tag}", "VREG0");
        rendered = System.Text.RegularExpressions.Regex.Replace(rendered, @"\{val[1-8](?::[0-3])?\}", "25.5");
        rendered = System.Text.RegularExpressions.Regex.Replace(rendered, @"\{tag[1-8]\}", "VREG0");
        if (TagCatalog?.AllTags != null)
        {
            foreach (var tag in TagCatalog.AllTags)
            {
                if (tag.Kind != TagKind.None && !string.IsNullOrWhiteSpace(tag.Name))
                {
                    rendered = rendered.Replace($"{{{tag.Name}}}", "25.5", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        // Kiểm tra tính hợp lệ cú pháp JSON và tự động thụt lề 2 spaces khi hợp lệ
        try
        {
            using var doc = JsonDocument.Parse(rendered);
            IsJsonValid = true;
            JsonValidationError = string.Empty;
            PreviewPayloadText = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            IsJsonValid = false;
            JsonValidationError = ex.Message;
            PreviewPayloadText = rendered;
        }
    }
}

/// <summary>
/// Mục tùy chọn nguồn dữ liệu Tag hoặc Chân cắm FBD trong ComboBox.
/// </summary>
public record DtuDataTagOptionItem(TagModel? Tag, string DisplayName);
