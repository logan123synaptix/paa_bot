using CommunityToolkit.Mvvm.ComponentModel;
using SimplePLC.Studio.Models;

namespace SimplePLC.Studio.ViewModels;

public partial class ConnectionViewModel : ObservableObject
{
    [ObservableProperty]
    private ConnectorViewModel _source;

    [ObservableProperty]
    private ConnectorViewModel _target;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isGhost;

    [ObservableProperty]
    private bool _isVisibleOnCanvas = true;

    [ObservableProperty]
    private DiffState _diffStatus = DiffState.None;

    /// <summary>Làm nổi bật dây nối khi một trong hai khối đầu cuối đang được chọn.</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    /// <summary>Đánh dấu dây nối đang có lỗi kiểu dữ liệu hoặc xung đột từ trình biên dịch.</summary>
    [ObservableProperty]
    private bool _hasError;

    /// <summary>Độ lệch ngang (px) của đoạn dây đứng để tách làn các dây nối song song.</summary>
    [ObservableProperty]
    private double _laneOffset;

    public ConnectionViewModel(ConnectorViewModel source, ConnectorViewModel target)
    {
        _source = source;
        _target = target;
        source.IsConnected = true;
        target.IsConnected = true;
    }
}
