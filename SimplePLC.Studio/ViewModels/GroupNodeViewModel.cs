using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// Khung gom nhóm logic (Group Frame) có khả năng thu gọn/mở rộng trên Logic Canvas.
/// Khung này chỉ phục vụ tổ chức trực quan trong Studio; các khối thành viên bên trong vẫn luôn được RuleCompiler biên dịch đầy đủ.
/// </summary>
public partial class GroupNodeViewModel : GraphNodeViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private string _groupTitle = "New Group";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private string _description = string.Empty;

    [ObservableProperty]
    private double _width = 420;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveHeight))]
    private double _height = 220;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollapseToggleSymbol))]
    [NotifyPropertyChangedFor(nameof(EffectiveHeight))]
    private bool _isCollapsed;

    [ObservableProperty]
    private string _accentKey = "PrimaryBrush";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemberCountText))]
    private int _memberCount;

    [ObservableProperty]
    private bool _isEditingTitle;

    [ObservableProperty]
    private string _draftTitle = string.Empty;

    private readonly Action<GroupNodeViewModel>? _onCollapseChanged;

    /// <summary>
    /// Cờ nội bộ ngăn dịch chuyển các khối thành viên khi đang kéo giãn cạnh Trái/Trên của Group Frame.
    /// </summary>
    internal bool SuppressMemberMoveOnLocationChange { get; set; }

    /// <summary>
    /// Khởi tạo Group Frame mặc định (phục vụ binding/serialization).
    /// </summary>
    public GroupNodeViewModel() : this(null)
    {
    }

    /// <summary>
    /// Khởi tạo Group Frame với callback đồng bộ trạng thái thu gọn xuống LogicEditorViewModel.
    /// </summary>
    /// <param name="onCollapseChanged">Hành động được gọi mỗi khi IsCollapsed thay đổi.</param>
    public GroupNodeViewModel(Action<GroupNodeViewModel>? onCollapseChanged)
    {
        _onCollapseChanged = onCollapseChanged;
        Title = LocalizationService.Tr("NodeTitleGroup");
        GroupTitle = LocalizationService.Tr("DefaultGroupTitle");
    }

    /// <summary>
    /// Cho biết Group có mô tả phụ hay không.
    /// </summary>
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    /// <summary>
    /// Ký hiệu hiển thị trên nút thu gọn/mở rộng.
    /// </summary>
    public string CollapseToggleSymbol => IsCollapsed ? "+" : "−";

    /// <summary>
    /// Chiều cao hiển thị thực tế của khung (thu gọn thành thanh tiêu đề 38px khi IsCollapsed = true).
    /// </summary>
    public double EffectiveHeight => IsCollapsed ? 38 : Height;

    /// <summary>
    /// Chuỗi hiển thị số lượng khối thành viên trong nhóm.
    /// </summary>
    public string MemberCountText => string.Format(LocalizationService.Tr("GroupMemberCountFormat"), MemberCount);

    /// <inheritdoc />
    public override int CanvasZIndex => -1;

    /// <inheritdoc />
    public override string DisplayTitle => string.IsNullOrWhiteSpace(GroupTitle) ? Title : GroupTitle;

    /// <inheritdoc />
    public override string SummaryText => HasDescription ? Description : MemberCountText;

    partial void OnIsCollapsedChanged(bool value)
    {
        _onCollapseChanged?.Invoke(this);
    }

    /// <summary>
    /// Chuyển đổi trạng thái thu gọn / mở rộng của Group Frame.
    /// </summary>
    [RelayCommand]
    public void ToggleCollapse()
    {
        IsCollapsed = !IsCollapsed;
    }

    /// <summary>
    /// Bắt đầu chỉnh sửa tiêu đề Group tại chỗ (Drafting State).
    /// </summary>
    [RelayCommand]
    public void BeginEditTitle()
    {
        DraftTitle = GroupTitle;
        IsEditingTitle = true;
    }

    /// <summary>
    /// Xác nhận lưu tiêu đề Group (Committed State); từ chối giá trị rỗng bằng cách hoàn nguyên.
    /// </summary>
    [RelayCommand]
    public void CommitEditTitle()
    {
        var trimmed = (DraftTitle ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            GroupTitle = trimmed;
        }
        else
        {
            DraftTitle = GroupTitle;
        }
        IsEditingTitle = false;
    }

    /// <summary>
    /// Hủy chỉnh sửa tiêu đề Group và giữ nguyên tiêu đề cũ.
    /// </summary>
    [RelayCommand]
    public void CancelEditTitle()
    {
        DraftTitle = GroupTitle;
        IsEditingTitle = false;
    }

    /// <inheritdoc />
    protected override void OnLanguageChanged()
    {
        Title = LocalizationService.Tr("NodeTitleGroup");
        OnPropertyChanged(nameof(MemberCountText));
        base.OnLanguageChanged();
    }
}
