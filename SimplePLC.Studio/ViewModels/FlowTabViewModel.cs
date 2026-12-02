using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// Đại diện cho một Flow Tab trên thanh điều hướng phía trên Logic Canvas.
/// Cho phép phân tách các cụm logic lớn thành nhiều trang dễ đọc mà không thay đổi kết quả biên dịch MCU.
/// </summary>
public partial class FlowTabViewModel : ObservableObject
{
    [ObservableProperty]
    private string _id = "flow_main";

    [ObservableProperty]
    private string _name = "Main Flow";

    [ObservableProperty]
    private int _order;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private int _nodeCount;

    [ObservableProperty]
    private double _viewportX;

    [ObservableProperty]
    private double _viewportY;

    [ObservableProperty]
    private double _zoom = 1.0;

    [ObservableProperty]
    private bool _isEditingName;

    [ObservableProperty]
    private string _draftName = string.Empty;

    /// <summary>
    /// Cho biết đây có phải tab mặc định (không cho phép xóa nếu là tab duy nhất) hay không.
    /// </summary>
    public bool IsDefault => string.Equals(Id, "flow_main", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Bắt đầu chỉnh sửa tên Flow Tab tại chỗ (Drafting State).
    /// </summary>
    [RelayCommand]
    public void BeginEditName()
    {
        DraftName = Name;
        IsEditingName = true;
    }

    /// <summary>
    /// Xác nhận lưu tên Flow Tab (Committed State); từ chối chuỗi rỗng bằng cách hoàn nguyên.
    /// </summary>
    [RelayCommand]
    public void CommitEditName()
    {
        var trimmed = (DraftName ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            Name = trimmed;
        }
        else
        {
            DraftName = Name;
        }
        IsEditingName = false;
    }

    /// <summary>
    /// Hủy chỉnh sửa tên Flow Tab và giữ nguyên tên cũ.
    /// </summary>
    [RelayCommand]
    public void CancelEditName()
    {
        DraftName = Name;
        IsEditingName = false;
    }
}
