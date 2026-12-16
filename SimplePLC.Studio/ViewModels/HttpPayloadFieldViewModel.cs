using CommunityToolkit.Mvvm.ComponentModel;
using SimplePLC.Studio.Models;
using System;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel đại diện cho một trường dữ liệu trong bảng Visual Field Builder của khối HTTP Client.
/// Cho phép ghép cặp Tên thuộc tính JSON (Key) với một Tag dữ liệu trong PLC (TagModel).
/// </summary>
public partial class HttpPayloadFieldViewModel : ObservableObject
{
    private readonly Action? _onChangedCallback;

    /// <summary>
    /// Định danh duy nhất của trường dữ liệu.
    /// </summary>
    [ObservableProperty]
    private string _id = Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// Tên thuộc tính (JSON key name) được đóng gói vào payload gửi đi.
    /// </summary>
    [ObservableProperty]
    private string _key = string.Empty;

    /// <summary>
    /// Tag dữ liệu PLC nguồn cung cấp giá trị cho thuộc tính này.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataTypeText))]
    private TagModel? _tag;

    /// <summary>
    /// Đơn vị đo lường vật lý (tùy chọn).
    /// </summary>
    [ObservableProperty]
    private string _unit = string.Empty;

    /// <summary>
    /// Chuỗi hiển thị kiểu dữ liệu (BOOL, INT32, REAL...) của Tag đã chọn.
    /// </summary>
    public string DataTypeText => Tag?.DataTypeText ?? "—";

    /// <summary>
    /// Cho biết chân kết nối tương ứng trên Logic Graph đang được nối dây hay không.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    private bool _isWiredFromCanvas;

    /// <summary>
    /// Cho phép xóa trường dữ liệu khi chưa bị khóa bởi dây nối trên Logic Graph.
    /// </summary>
    public bool CanDelete => !IsWiredFromCanvas;

    /// <summary>
    /// Chân kết nối động tương ứng với trường dữ liệu này trên sơ đồ FBD (chế độ JSON Fields).
    /// </summary>
    public ConnectorViewModel? Connector { get; set; }

    /// <summary>
    /// Khởi tạo một đối tượng trường dữ liệu HTTP/TCP Payload.
    /// </summary>
    public HttpPayloadFieldViewModel(string key = "", TagModel? tag = null, string unit = "", Action? onChanged = null, bool isWiredFromCanvas = false)
    {
        _key = key;
        _tag = tag;
        _unit = unit;
        _onChangedCallback = onChanged;
        _isWiredFromCanvas = isWiredFromCanvas;
    }

    partial void OnKeyChanged(string value) => _onChangedCallback?.Invoke();
    partial void OnTagChanged(TagModel? value) => _onChangedCallback?.Invoke();
    partial void OnUnitChanged(string value) => _onChangedCallback?.Invoke();
}
