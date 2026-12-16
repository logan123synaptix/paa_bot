using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel cho khối đồ họa truyền thông mạng TCP Client (TCP_CLIENT).
/// Cho phép mở socket TCP và đẩy dữ liệu (Raw bytes hoặc Custom String) trực tiếp lên Server từ xa.
/// </summary>
public partial class TcpClientNodeViewModel : GraphNodeViewModel
{
    private static SimplePLC.Domain.Models.BlockProtocolLimits Limits =>
        Services.AppServices.Instance.CurrentProduct?.BlockLimits
        ?? SimplePLC.Domain.Models.BlockProtocolLimits.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    [NotifyPropertyChangedFor(nameof(HostValidationError))]
    [NotifyPropertyChangedFor(nameof(HasHostError))]
    private string _remoteHost = "192.168.1.100";

    /// <summary>
    /// Cho biết địa chỉ máy chủ TCP hiện tại có lỗi hợp lệ hay không.
    /// </summary>
    public bool HasHostError => !string.IsNullOrEmpty(HostValidationError);

    /// <summary>
    /// Thông báo lỗi kiểm định địa chỉ máy chủ TCP theo giới hạn 64 ký tự của firmware MCU.
    /// </summary>
    public string HostValidationError
    {
        get
        {
            SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHost(RemoteHost, out string err, Services.LocalizationService.Instance.IsVietnamese, Limits.TcpHostMaxChars);
            return err;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    private ushort _remotePort = 8888;

    partial void OnRemotePortChanged(ushort value)
    {
        if (value == 0)
        {
            RemotePort = 1;
        }
    }

    [ObservableProperty]
    private ushort _reconnectDelaySec = 5;

    [ObservableProperty]
    private ushort _heartbeatIntervalSec = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeartbeatValidationError))]
    [NotifyPropertyChangedFor(nameof(HasHeartbeatError))]
    private string _heartbeatPayload = "PING";

    /// <summary>
    /// Cho biết chuỗi Heartbeat Payload có vượt quá giới hạn 16 ký tự hay không.
    /// </summary>
    public bool HasHeartbeatError => !string.IsNullOrEmpty(HeartbeatValidationError);

    /// <summary>
    /// Thông báo lỗi kiểm định Heartbeat Payload theo giới hạn 16 ký tự của firmware MCU.
    /// </summary>
    public string HeartbeatValidationError
    {
        get
        {
            SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpHeartbeat(HeartbeatPayload, out string err, Services.LocalizationService.Instance.IsVietnamese, Limits.TcpHeartbeatMaxChars);
            return err;
        }
    }

    [ObservableProperty]
    private string _registrationType = "None"; // "None", "OnConnect"

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RegistrationValidationError))]
    [NotifyPropertyChangedFor(nameof(HasRegistrationError))]
    private string _registrationPayload = string.Empty;

    /// <summary>
    /// Cho biết chuỗi Registration Payload có vượt quá giới hạn 32 ký tự hay không.
    /// </summary>
    public bool HasRegistrationError => !string.IsNullOrEmpty(RegistrationValidationError);

    /// <summary>
    /// Thông báo lỗi kiểm định Registration Payload theo giới hạn 32 ký tự của firmware MCU.
    /// </summary>
    public string RegistrationValidationError
    {
        get
        {
            SimplePLC.Domain.Validation.DtuEndpointValidator.ValidateTcpRegistration(RegistrationPayload, out string err, Services.LocalizationService.Instance.IsVietnamese, Limits.TcpRegistrationMaxChars);
            return err;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPeriodicMode))]
    [NotifyPropertyChangedFor(nameof(IsEventMode))]
    [NotifyPropertyChangedFor(nameof(TriggerModeName))]
    private string _triggerMode = "Event"; // "Event", "Cyclic"

    /// <summary>
    /// Cho biết khối đang ở chế độ gửi định kỳ hay không.
    /// </summary>
    public bool IsPeriodicMode => string.Equals(TriggerMode, "Cyclic", StringComparison.OrdinalIgnoreCase) || string.Equals(TriggerMode, "Periodic", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cho biết khối đang ở chế độ gửi theo xung kích hoạt hay không.
    /// </summary>
    public bool IsEventMode => !IsPeriodicMode;

    /// <summary>
    /// Nhãn mô tả chế độ kích gửi hiển thị trên node.
    /// </summary>
    public string TriggerModeName => IsPeriodicMode
        ? (LocalizationService.Instance.IsVietnamese ? $"Định kỳ ({PeriodicIntervalSec}s)" : $"Cyclic ({PeriodicIntervalSec}s)")
        : (LocalizationService.Instance.IsVietnamese ? "Theo xung / Dữ liệu" : "On Trigger / Data");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TriggerModeName))]
    private ushort _periodicIntervalSec = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFieldsMode))]
    [NotifyPropertyChangedFor(nameof(IsCustomTemplateVisible))]
    [NotifyPropertyChangedFor(nameof(IsCustomMode))]
    [NotifyPropertyChangedFor(nameof(NodeInfoSummary))]
    private string _payloadMode = "JSON"; // "JSON" (Fields Builder), "Custom"

    partial void OnPayloadModeChanged(string value) => SynchronizeConnectors();

    /// <summary>
    /// Cho biết khối đang dùng chế độ JSON Fields Builder hay không.
    /// </summary>
    public bool IsFieldsMode => string.Equals(PayloadMode, "JSON", StringComparison.OrdinalIgnoreCase) || string.Equals(PayloadMode, "Fields", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Cho biết khối đang dùng chế độ Custom Template hay không.
    /// </summary>
    public bool IsCustomTemplateVisible => string.Equals(PayloadMode, "Custom", StringComparison.OrdinalIgnoreCase);

    public bool IsCustomMode => IsCustomTemplateVisible;

    /// <summary>
    /// Bản mẫu định dạng chuỗi tùy biến khi PayloadMode = Custom.
    /// </summary>
    [ObservableProperty]
    private string _customTemplate = "{\n  \"device\": \"{device}\",\n  \"ts\": {ts},\n  \"val1\": {val1}\n}";

    partial void OnCustomTemplateChanged(string value)
    {
        if (IsCustomTemplateVisible)
        {
            SynchronizeConnectors();
        }
    }

    /// <summary>
    /// Danh sách chân dữ liệu động sinh từ các token trong CustomTemplate.
    /// </summary>
    public List<ConnectorViewModel> CustomConnectors { get; } = new();
    private readonly Dictionary<string, TagModel?> _customTagMap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gán Tag cho một chân động trong chế độ Custom Template.
    /// </summary>
    public void SetCustomConnectorTag(string tokenOrTitle, TagModel? tag) => _customTagMap[tokenOrTitle] = tag;

    /// <summary>
    /// Lấy Tag đã gán cho một chân động trong chế độ Custom Template.
    /// </summary>
    public TagModel? GetCustomConnectorTag(string tokenOrTitle) =>
        _customTagMap.TryGetValue(tokenOrTitle, out var tag) ? tag : null;

    /// <summary>
    /// Danh sách các trường dữ liệu được gán ghép trong bảng Visual Field Builder.
    /// </summary>
    public ObservableCollection<HttpPayloadFieldViewModel> Fields { get; } = new();

    [ObservableProperty]
    private TagModel? _dataTag;

    // Runtime Live Status
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private bool _isConnectedActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private bool _isBusyActive;

    [ObservableProperty]
    private bool _isDoneActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private bool _isErrorActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private uint _sendCount = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private uint _receiveCount = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private string _lastErrorMessage = string.Empty;

    // Connectors
    public ConnectorViewModel TrigConnector { get; }
    public ConnectorViewModel DataConnector { get; }
    public ConnectorViewModel SendConnector => TrigConnector;
    public ConnectorViewModel DataInConnector => DataConnector;
    public ConnectorViewModel ConnectedConnector { get; }
    public ConnectorViewModel BusyConnector { get; }
    public ConnectorViewModel DoneConnector { get; }
    public ConnectorViewModel ErrorConnector { get; }

    public string StatusPillText
    {
        get
        {
            if (IsErrorActive || !string.IsNullOrWhiteSpace(LastErrorMessage))
                return LocalizationService.Instance.IsVietnamese ? $"LỖI: {LastErrorMessage}" : $"ERR: {LastErrorMessage}";
            if (IsBusyActive)
                return LocalizationService.Instance.IsVietnamese ? "ĐANG GỬI..." : "TX...";
            if (IsConnectedActive)
                return SendCount > 0
                    ? (LocalizationService.Instance.IsVietnamese ? $"KẾT NỐI (TX:{SendCount})" : $"CONN (TX:{SendCount})")
                    : (LocalizationService.Instance.IsVietnamese ? "ĐÃ KẾT NỐI" : "CONNECTED");
            return LocalizationService.Instance.IsVietnamese ? "MẤT KẾT NỐI" : "DISCONNECTED";
        }
    }

    public string NodeInfoSummary => $"{RemoteHost}:{RemotePort} ({PayloadMode})";

    public override string SummaryText => string.IsNullOrWhiteSpace(CustomLabel)
        ? $"TCP_CLIENT [{RemoteHost}:{RemotePort}]"
        : CustomLabel;

    public TcpClientNodeViewModel(string remoteHost = "192.168.1.100", ushort remotePort = 8888)
    {
        Title = "TCP_CLIENT";
        Icon = "🔌";
        RemoteHost = remoteHost;
        RemotePort = remotePort;

        TrigConnector = new ConnectorViewModel
        {
            Title = "Trig",
            TooltipKey = "PinTooltipTcpClientSend",
            IsInput = true,
            IsEvent = true,
            Node = this
        };
        TrigConnector.SetBilingualDescription("Xung kích hoạt đẩy dữ liệu lên TCP Server", "Rising edge triggers TCP data dispatch");

        DataConnector = new ConnectorViewModel
        {
            Title = "Data",
            TooltipKey = "PinTooltipTcpClientDataIn",
            IsInput = true,
            IsEvent = false,
            Node = this
        };
        DataConnector.SetBilingualDescription("Dữ liệu payload đầu vào (cho chế độ Single-Wire)", "Input payload data (for Single-Wire mode)");

        ConnectedConnector = new ConnectorViewModel
        {
            Title = "Conn",
            TooltipKey = "PinTooltipTcpClientConn",
            IsInput = false,
            Node = this
        };
        ConnectedConnector.SetBilingualDescription("Trạng thái socket TCP đang mở và duy trì kết nối", "High (1) when TCP connection is active and established");

        BusyConnector = new ConnectorViewModel
        {
            Title = "Busy",
            TooltipKey = "PinTooltipTcpClientBusy",
            IsInput = false,
            Node = this
        };
        BusyConnector.SetBilingualDescription("Trạng thái đang truyền gói tin qua socket TCP", "Active while TCP packet transmission is in progress");

        DoneConnector = new ConnectorViewModel
        {
            Title = "Done",
            TooltipKey = "PinTooltipTcpClientDone",
            IsInput = false,
            IsEvent = true,
            Node = this
        };
        DoneConnector.SetBilingualDescription("Xung báo hoàn thành truyền gói tin TCP", "Pulse upon successful TCP packet dispatch");

        ErrorConnector = new ConnectorViewModel
        {
            Title = "Err",
            TooltipKey = "PinTooltipTcpClientErr",
            IsInput = false,
            IsEvent = true,
            Node = this
        };
        ErrorConnector.SetBilingualDescription("Cờ báo lỗi kết nối hoặc mất liên lạc socket", "Active when TCP socket error or connection drops");

        InputConnectors.Add(TrigConnector);
        InputConnectors.Add(DataConnector);
        OutputConnectors.Add(ConnectedConnector);
        OutputConnectors.Add(BusyConnector);
        OutputConnectors.Add(DoneConnector);
        OutputConnectors.Add(ErrorConnector);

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
                $"Trường dữ liệu JSON '{key}' đóng gói vào bản tin TCP",
                $"JSON payload field '{key}' to be sent via TCP");
        }
    }

    /// <summary>
    /// Đồng bộ hệ thống chân kết nối đầu vào trên khối FBD theo chuẩn HTTP_CLIENT / MQTT_PUB.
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
                        $"Ngõ vào dữ liệu cho biến '{{{token}}}' trong TCP template",
                        $"Data input for token '{{{token}}}' in TCP template");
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
                    $"Trường dữ liệu JSON '{key}' đóng gói vào bản tin TCP",
                    $"JSON payload field '{key}' to be sent via TCP");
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
