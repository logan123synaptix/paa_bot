using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// Khối ghi chú văn bản thuần (Comment / Sticky Note) trên Logic Canvas.
/// Khối này chỉ phục vụ tài liệu hóa trực quan tại Studio và bị RuleCompiler bỏ qua hoàn toàn (0 byte MCU).
/// </summary>
public partial class CommentNodeViewModel : GraphNodeViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    [NotifyPropertyChangedFor(nameof(IsPlaceholder))]
    private string _commentText = string.Empty;

    [ObservableProperty]
    private double _width = 230;

    [ObservableProperty]
    private double _height = 96;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDraftEmpty))]
    private string _draftCommentText = string.Empty;

    /// <summary>
    /// Khởi tạo một khối Comment mới với nội dung trống (hiển thị placeholder hướng dẫn cho tới khi người dùng nhập).
    /// </summary>
    public CommentNodeViewModel()
    {
        Title = LocalizationService.Tr("NodeTitleComment");
    }

    /// <summary>
    /// Cho biết khối Comment hiện chưa có nội dung thực và đang hiển thị chữ gợi ý (placeholder).
    /// </summary>
    public bool IsPlaceholder => string.IsNullOrWhiteSpace(CommentText);

    /// <summary>
    /// Cho biết ô nhập nháp hiện có đang trống để hiển thị watermark placeholder hay không.
    /// </summary>
    public bool IsDraftEmpty => string.IsNullOrEmpty(DraftCommentText);

    /// <summary>
    /// Văn bản hiển thị trên khối Comment (trả về placeholder mờ nếu chưa nhập nội dung).
    /// </summary>
    public string DisplayText => IsPlaceholder
        ? LocalizationService.Tr("DefaultCommentText")
        : CommentText;

    /// <inheritdoc />
    public override int CanvasZIndex => 1;

    /// <inheritdoc />
    public override string SummaryText => string.IsNullOrWhiteSpace(CommentText)
        ? LocalizationService.Tr("DefaultCommentText")
        : CommentText;

    /// <summary>
    /// Bắt đầu chỉnh sửa nội dung ghi chú tại chỗ (Drafting State).
    /// </summary>
    [RelayCommand]
    public void BeginEdit()
    {
        DraftCommentText = CommentText;
        IsEditing = true;
    }

    /// <summary>
    /// Xác nhận lưu nội dung ghi chú (Committed State); nếu rỗng sẽ khôi phục nội dung trước đó.
    /// </summary>
    [RelayCommand]
    public void CommitEdit()
    {
        var trimmed = (DraftCommentText ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            CommentText = trimmed;
        }
        else
        {
            DraftCommentText = CommentText;
        }
        IsEditing = false;
    }

    /// <summary>
    /// Hủy chỉnh sửa ghi chú và hoàn nguyên về nội dung đã lưu trước đó.
    /// </summary>
    [RelayCommand]
    public void CancelEdit()
    {
        DraftCommentText = CommentText;
        IsEditing = false;
    }

    /// <inheritdoc />
    protected override void OnLanguageChanged()
    {
        Title = LocalizationService.Tr("NodeTitleComment");
        OnPropertyChanged(nameof(DisplayText));
        base.OnLanguageChanged();
    }
}
