namespace SimplePLC.Studio.ViewModels;

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SimplePLC.Studio.Models;

/// <summary>
/// Đại diện cho một Tag đầu vào / khóa liên động (Input, Guard, Trigger, Comparator)
/// hiển thị trong bảng Simulation Watch &amp; Force ở cột trái.
/// </summary>
public sealed class SimWatchTagItem : ObservableObject, IDisposable
{
    /// <summary>
    /// Tag vật lý hoặc biến ảo được theo dõi và ép giá trị.
    /// </summary>
    public TagModel Tag { get; }

    /// <summary>
    /// Nhãn vai trò trong sơ đồ (<c>Input</c>, <c>Guard</c>, <c>Trigger</c>, <c>Comparator</c>).
    /// </summary>
    public string RoleBadge { get; }

    /// <summary>
    /// Tên hiển thị ngắn gọn của Tag (ví dụ: <c>VFLAG3</c>, <c>VFLAG4</c>, <c>AI0</c>).
    /// </summary>
    public string TagCode => Tag.Name;

    /// <summary>
    /// Mô tả bổ sung (Alias của Tag nếu có).
    /// </summary>
    public string TagSubtitle => string.IsNullOrWhiteSpace(Tag.Alias) ? Tag.Kind.ToString() : Tag.Alias;

    /// <summary>
    /// Cho biết Tag là kiểu số (Boolean / Digital) hay giá trị analog/số nguyên.
    /// </summary>
    public bool IsDigital => Tag.IsDigital;

    /// <summary>
    /// Chuỗi hiển thị trên nút bật/tắt trạng thái số (<c>1</c> hoặc <c>0</c>).
    /// </summary>
    public string SimButtonContent => Tag.Value != 0 ? "• 1" : "○ 0";

    /// <summary>
    /// Khởi tạo một mục theo dõi Tag trong Simulation Watch &amp; Force.
    /// </summary>
    /// <param name="tag">Tag mục tiêu.</param>
    /// <param name="roleBadge">Vai trò trong đồ thị.</param>
    public SimWatchTagItem(TagModel tag, string roleBadge)
    {
        Tag = tag ?? throw new ArgumentNullException(nameof(tag));
        RoleBadge = roleBadge;
        Tag.PropertyChanged += OnTagPropertyChanged;
    }

    private void OnTagPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TagModel.Value) || string.IsNullOrEmpty(e.PropertyName))
        {
            OnPropertyChanged(nameof(SimButtonContent));
        }
    }

    /// <summary>
    /// Hủy đăng ký lắng nghe thay đổi thuộc tính của Tag.
    /// </summary>
    public void Dispose()
    {
        Tag.PropertyChanged -= OnTagPropertyChanged;
    }
}
