using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel cho khối đồ họa REST API HTTP Client (HTTP_CLIENT).
/// Cho phép đẩy dữ liệu cảm biến, trạng thái lên Webhook / Cloud Server qua HTTP POST / PUT.
/// </summary>
public partial class HttpClientNodeViewModel : GraphNodeViewModel
{

    private SimplePLC.Domain.Models.BlockProtocolLimits Limits =>
        AppServices.Instance.CurrentProduct?.BlockLimits
        ?? SimplePLC.Domain.Models.BlockProtocolLimits.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    [NotifyPropertyChangedFor(nameof(UrlValidationError))]
    [NotifyPropertyChangedFor(nameof(HasUrlError))]
    private string _url = "http://api.myserver.com/telemetry";

    /// <summary>
    /// Cho biết URL hiện tại có lỗi hợp lệ hay không.
    /// </summary>
    public bool HasUrlError => !string.IsNullOrEmpty(UrlValidationError);

    /// <summary>
    /// Thông báo lỗi kiểm định URL theo giới hạn của firmware MCU.
    /// </summary>
    public string UrlValidationError
    {
        get
        {
            SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpUrl(Url, out string err, Limits.HttpUrlMaxChars, Services.LocalizationService.Instance.IsVietnamese);
            return err;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    [NotifyPropertyChangedFor(nameof(MethodBadge))]
    private string _method = "POST"; // "POST", "PUT"

    public string MethodBadge => Method?.ToUpperInvariant() ?? "POST";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadersValidationError))]
    [NotifyPropertyChangedFor(nameof(HasHeadersError))]
    private string _customHeaders = "Content-Type: application/json";

    /// <summary>
    /// Cho biết Custom Headers hiện tại có vượt quá giới hạn của firmware MCU hay không.
    /// </summary>
    public bool HasHeadersError => !string.IsNullOrEmpty(HeadersValidationError);

    /// <summary>
    /// Thông báo lỗi kiểm định Custom Headers theo giới hạn của firmware MCU.
    /// </summary>
    public string HeadersValidationError
    {
        get
        {
            SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateHttpHeaders(CustomHeaders, out string err, Limits.HttpHeadersMaxChars, Services.LocalizationService.Instance.IsVietnamese);
            return err;
        }
    }

    [ObservableProperty]
    private ushort _timeoutSec = 10;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodicMode))]
    [NotifyPropertyChangedFor(nameof(IsEventMode))]
    [NotifyPropertyChangedFor(nameof(TriggerModeName))]
    private string _triggerMode = "Event"; // "Event" (hoặc "OnDataReceived"), "Cyclic" (hoặc "Periodic")

    public bool IsPeriodicMode => string.Equals(TriggerMode, "Cyclic", StringComparison.OrdinalIgnoreCase) || string.Equals(TriggerMode, "Periodic", StringComparison.OrdinalIgnoreCase);
    public bool IsEventMode => !IsPeriodicMode;

    public string TriggerModeName => IsPeriodicMode
        ? (LocalizationService.Instance.IsVietnamese ? $"Định kỳ ({PeriodicIntervalSec}s)" : $"Cyclic ({PeriodicIntervalSec}s)")
        : (LocalizationService.Instance.IsVietnamese ? "Theo xung / Dữ liệu" : "On Trigger / Data");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TriggerModeName))]
    private ushort _periodicIntervalSec = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFieldsMode))]
    [NotifyPropertyChangedFor(nameof(IsCustomTemplateVisible))]
    private string _payloadMode = "JSON"; // "JSON" (Fields Builder), "Custom"

    partial void OnPayloadModeChanged(string value) => SynchronizeConnectors();

    public bool IsFieldsMode => string.Equals(PayloadMode, "JSON", StringComparison.OrdinalIgnoreCase) || string.Equals(PayloadMode, "Fields", StringComparison.OrdinalIgnoreCase);
    public bool IsCustomTemplateVisible => string.Equals(PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _customTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val1\": {val1}\n}";

    partial void OnCustomTemplateChanged(string value)
    {
        if (IsCustomTemplateVisible)
        {
            SynchronizeConnectors();
        }
    }

    public List<ConnectorViewModel> CustomConnectors { get; } = new();
    private readonly Dictionary<string, TagModel?> _customTagMap = new(StringComparer.OrdinalIgnoreCase);

    public void SetCustomConnectorTag(string tokenOrTitle, TagModel? tag) => _customTagMap[tokenOrTitle] = tag;

    public TagModel? GetCustomConnectorTag(string tokenOrTitle) =>
        _customTagMap.TryGetValue(tokenOrTitle, out var tag) ? tag : null;

    /// <summary>
    /// Danh sách các trường dữ liệu được gán ghép trong bảng Visual Field Builder.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<HttpPayloadFieldViewModel> Fields { get; } = new();

    /// <summary>
    /// Tag nguồn dữ liệu đơn lẻ (cho chế độ Raw và Custom Template).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    private TagModel? _dataTag;

    // Runtime Live Status
    [ObservableProperty]
    private bool _isBusyActive;

    [ObservableProperty]
    private bool _isDoneActive;

    [ObservableProperty]
    private bool _isErrorActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private int _lastStatusCode = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private uint _requestCount = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private string _lastErrorMessage = string.Empty;

    // Connectors
    public ConnectorViewModel TrigConnector { get; }
    public ConnectorViewModel DataConnector { get; }
    public ConnectorViewModel BusyConnector { get; }
    public ConnectorViewModel DoneConnector { get; }
    public ConnectorViewModel ErrorConnector { get; }
    public ConnectorViewModel StatusCodeConnector { get; }

    public string StatusPillText
    {
        get
        {
            if (IsErrorActive || !string.IsNullOrWhiteSpace(LastErrorMessage))
                return LocalizationService.Instance.IsVietnamese ? $"LỖI: {LastErrorMessage}" : $"ERR: {LastErrorMessage}";
            if (IsBusyActive)
                return LocalizationService.Instance.IsVietnamese ? "ĐANG GỬI..." : "TX...";
            if (LastStatusCode > 0)
                return $"HTTP {LastStatusCode} (#{RequestCount})";
            if (RequestCount > 0)
                return LocalizationService.Instance.IsVietnamese ? $"HOÀN TẤT #{RequestCount}" : $"DONE #{RequestCount}";
            return LocalizationService.Instance.IsVietnamese ? "SẴN SÀNG" : "READY";
        }
    }

    public string NodeInfoSummary => $"{MethodBadge} {Url}";

    public override string SummaryText => string.IsNullOrWhiteSpace(CustomLabel)
        ? $"HTTP_CLIENT [{MethodBadge}] {Url}"
        : CustomLabel;

    public HttpClientNodeViewModel(string url = "http://api.myserver.com/telemetry", string method = "POST")
    {
        Title = "HTTP_CLIENT";
        Icon = "🌐";
        Url = url;
        Method = method;

        TrigConnector = new ConnectorViewModel
        {
            Title = "Trig",
            TooltipKey = "PinTooltipHttpClientTrig",
            IsInput = true,
            IsEvent = true,
            Node = this
        };
        TrigConnector.SetBilingualDescription("Xung kích hoạt gửi HTTP Request", "Rising edge triggers HTTP Request transmission");

        DataConnector = new ConnectorViewModel
        {
            Title = "Data",
            TooltipKey = "PinTooltipHttpClientData",
            IsInput = true,
            IsEvent = false,
            Node = this
        };
        DataConnector.SetBilingualDescription("Dữ liệu payload đầu vào (cho chế độ Single-Wire)", "Input payload data (for Single-Wire mode)");

        BusyConnector = new ConnectorViewModel
        {
            Title = "Busy",
            TooltipKey = "PinTooltipHttpClientBusy",
            IsInput = false,
            Node = this
        };
        BusyConnector.SetBilingualDescription("Trạng thái đang chờ server phản hồi", "Active while waiting for server response");

        DoneConnector = new ConnectorViewModel
        {
            Title = "Done",
            TooltipKey = "PinTooltipHttpClientDone",
            IsInput = false,
            IsEvent = true,
            Node = this
        };
        DoneConnector.SetBilingualDescription("Xung báo gửi request thành công (2xx)", "Pulse on successful HTTP response (2xx)");

        ErrorConnector = new ConnectorViewModel
        {
            Title = "Err",
            TooltipKey = "PinTooltipHttpClientErr",
            IsInput = false,
            IsEvent = true,
            Node = this
        };
        ErrorConnector.SetBilingualDescription("Cờ báo lỗi kết nối hoặc HTTP Status Code lỗi", "Set when network error or HTTP 4xx/5xx occurs");

        StatusCodeConnector = new ConnectorViewModel
        {
            Title = "Status",
            TooltipKey = "PinTooltipHttpClientStatus",
            IsInput = false,
            Node = this
        };
        StatusCodeConnector.SetBilingualDescription("Mã phản hồi HTTP Status Code (200, 400, 500,...)", "HTTP response status code (200, 400, 500, etc.)");

        InputConnectors.Add(TrigConnector);
        InputConnectors.Add(DataConnector);
        OutputConnectors.Add(BusyConnector);
        OutputConnectors.Add(DoneConnector);
        OutputConnectors.Add(ErrorConnector);
        OutputConnectors.Add(StatusCodeConnector);

        Fields.CollectionChanged += OnFieldsCollectionChanged;
    }

    private void OnFieldsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (HttpPayloadFieldViewModel oldField in e.OldItems)
            {
                oldField.PropertyChanged -= OnFieldPropertyChanged;
                if (oldField.Connector != null)
                {
                    InputConnectors.Remove(oldField.Connector);
                }
            }
        }

        if (e.NewItems != null)
        {
            foreach (HttpPayloadFieldViewModel newField in e.NewItems)
            {
                newField.PropertyChanged += OnFieldPropertyChanged;
            }
        }

        SynchronizeConnectors();
    }

    private void OnFieldPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is HttpPayloadFieldViewModel field && e.PropertyName == nameof(HttpPayloadFieldViewModel.Key) && field.Connector != null)
        {
            string key = string.IsNullOrWhiteSpace(field.Key) ? "val" : field.Key;
            field.Connector.Title = key;
            field.Connector.SetBilingualDescription(
                $"Trường dữ liệu JSON '{key}' đóng gói vào bản tin HTTP",
                $"JSON payload field '{key}' to be sent via HTTP");
        }
    }

    /// <summary>
    /// Đồng bộ hệ thống chân kết nối đầu vào trên khối FBD:
    /// - JSON Fields: hiển thị chân động theo từng Field;
    /// - Custom Template: parse {val1}..{val8} / {TagName} giống MQTT_PUB để tạo chân động trên Canvas;
    /// - Fallback (rỗng): hiển thị chân Data mặc định.
    /// </summary>
    public void SynchronizeConnectors()
    {
        if (!InputConnectors.Contains(TrigConnector))
        {
            InputConnectors.Insert(0, TrigConnector);
        }

        if (IsCustomTemplateVisible)
        {
            if (InputConnectors.Contains(DataConnector))
            {
                InputConnectors.Remove(DataConnector);
            }

            var tokens = MqttPublishNodeViewModel.ExtractCustomTokens(CustomTemplate);
            if (tokens.Count == 0)
            {
                var toRemoveAll = InputConnectors.Where(c => c != TrigConnector && c != DataConnector).ToList();
                foreach (var c in toRemoveAll) InputConnectors.Remove(c);
                if (!InputConnectors.Contains(DataConnector))
                {
                    InputConnectors.Add(DataConnector);
                }
                CustomConnectors.Clear();
                return;
            }

            var currentCustomByTitle = CustomConnectors.ToDictionary(c => c.Title, StringComparer.OrdinalIgnoreCase);
            var updatedCustom = new List<ConnectorViewModel>();

            foreach (var token in tokens)
            {
                string title = string.Equals(token, "val", StringComparison.OrdinalIgnoreCase) ? "Val" : token;
                if (currentCustomByTitle.TryGetValue(title, out var existing))
                {
                    updatedCustom.Add(existing);
                }
                else
                {
                    var newConn = new ConnectorViewModel
                    {
                        Title = title,
                        IsInput = true,
                        IsEvent = false,
                        Node = this
                    };
                    newConn.SetBilingualDescription(
                        $"Ngõ vào dữ liệu cho biến '{{{token}}}' trong JSON template",
                        $"Data input for token '{{{token}}}' in JSON template");
                    updatedCustom.Add(newConn);
                }
            }

            var obsoleteCustom = InputConnectors.Where(c => c != TrigConnector && !updatedCustom.Contains(c)).ToList();
            foreach (var c in obsoleteCustom)
            {
                InputConnectors.Remove(c);
            }

            CustomConnectors.Clear();
            foreach (var c in updatedCustom)
            {
                CustomConnectors.Add(c);
                if (!InputConnectors.Contains(c))
                {
                    InputConnectors.Add(c);
                }
            }
            return;
        }

        if (CustomConnectors.Count > 0)
        {
            foreach (var c in CustomConnectors)
            {
                InputConnectors.Remove(c);
            }
            CustomConnectors.Clear();
        }

        if (IsFieldsMode && Fields.Count > 0)
        {
            if (InputConnectors.Contains(DataConnector))
            {
                InputConnectors.Remove(DataConnector);
            }

            var activeConnectors = new List<ConnectorViewModel>(Fields.Count);
            foreach (var field in Fields)
            {
                string key = string.IsNullOrWhiteSpace(field.Key) ? "val" : field.Key;
                if (field.Connector == null)
                {
                    field.Connector = new ConnectorViewModel
                    {
                        Title = key,
                        IsInput = true,
                        IsEvent = false,
                        Node = this
                    };
                }
                else
                {
                    field.Connector.Title = key;
                }

                field.Connector.SetBilingualDescription(
                    $"Trường dữ liệu JSON '{key}' đóng gói vào bản tin HTTP",
                    $"JSON payload field '{key}' to be sent via HTTP");
                activeConnectors.Add(field.Connector);
            }

            var obsolete = InputConnectors
                .Where(c => c != TrigConnector && !activeConnectors.Contains(c))
                .ToList();
            foreach (var c in obsolete)
            {
                InputConnectors.Remove(c);
            }

            foreach (var c in activeConnectors)
            {
                if (!InputConnectors.Contains(c))
                {
                    InputConnectors.Add(c);
                }
            }
        }
        else
        {
            var dynamicFields = InputConnectors
                .Where(c => c != TrigConnector && c != DataConnector)
                .ToList();
            foreach (var c in dynamicFields)
            {
                InputConnectors.Remove(c);
            }

            if (!InputConnectors.Contains(DataConnector))
            {
                InputConnectors.Add(DataConnector);
            }
        }
    }
}
