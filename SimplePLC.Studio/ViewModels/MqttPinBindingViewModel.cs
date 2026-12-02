using TagOptionItem = SimplePLC.Studio.Models.TagOptionItem;
using CommunityToolkit.Mvvm.ComponentModel;
using SimplePLC.Application.Models;
using SimplePLC.Protocol.Enums;
using SimplePLC.Protocol.Dto;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel đại diện cho cấu hình một chân ngõ ra động (Dynamic Pin) của khối MQTT Subscribe.
/// </summary>
public partial class MqttPinBindingViewModel : ObservableObject
{
    private readonly ObservableCollection<TagOptionItem> _tagOptions = new();

    /// <summary>
    /// Danh sách các tùy chọn Tag trong Dropdown, được gắn cờ IsSelectable và thông tin xung đột độc quyền.
    /// Sử dụng ReadOnlyObservableCollection duy trì tham chiếu ổn định để ngăn WPF ComboBox reset SelectedItem.
    /// </summary>
    public ReadOnlyObservableCollection<TagOptionItem> TagOptions { get; }
    [ObservableProperty]
    private string _id = Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// Hàm cung cấp danh sách tất cả các Pin anh em trong cùng khối MQTT Subscribe để kiểm tra chống trùng Tag nội bộ.
    /// </summary>
    public Func<IEnumerable<MqttPinBindingViewModel>>? PeerPinsProvider { get; set; }

    [ObservableProperty]
    private string _label = "data";

    [ObservableProperty]
    private string _jsonPath = "data";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataTypeText))]
    private MqttDataType _dataType = MqttDataType.Int16;

    /// <summary>
    /// Nhãn hiển thị kiểu dữ liệu tự động theo chuẩn IEC 61131-3 (Read-Only Badge).
    /// </summary>
    public string DataTypeText
    {
        get
        {
            if (TargetTag == null || TargetTag.Kind == SimplePLC.Domain.Enums.TagKind.None)
            {
                return "—";
            }
            if (TargetTag.IsDigital || TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
            {
                return "BOOL";
            }
            if (TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Float32)
            {
                return "REAL";
            }
            return "INT32";
        }
    }

    partial void OnDataTypeChanged(MqttDataType oldValue, MqttDataType newValue)
    {
        if (TargetTag != null && TargetTag.IsDataTypeEditable)
        {
            switch (newValue)
            {
                case MqttDataType.Float:
                    TargetTag.DataType = SimplePLC.Domain.Enums.TagDataType.Float32;
                    break;
                case MqttDataType.Int16:
                case MqttDataType.Int32:
                    TargetTag.DataType = SimplePLC.Domain.Enums.TagDataType.Int32;
                    break;
                // Lưu ý: Các thanh ghi IsDataTypeEditable (VREG, AI, Holding) là thanh ghi 32-bit,
                // không thể chuyển thành Boolean (Axiom 1: Hardware Ground Truth).
                // Do đó không đổi TargetTag.DataType thành Boolean khi chân đổi sang Bool.
            }
        }

        OnPropertyChanged(nameof(AvailableTags));
        RefreshTagOptions();

        if (TargetTag != null && TargetTag.Kind != SimplePLC.Domain.Enums.TagKind.None)
        {
            bool isTagBool = TargetTag.IsDigital || TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean;
            if (newValue == MqttDataType.Bool && !isTagBool)
            {
                var noneTag = AvailableTags.FirstOrDefault(t => t.Kind == SimplePLC.Domain.Enums.TagKind.None);
                TargetTag = noneTag;
            }
            else if (newValue != MqttDataType.Bool && isTagBool)
            {
                var noneTag = AvailableTags.FirstOrDefault(t => t.Kind == SimplePLC.Domain.Enums.TagKind.None);
                TargetTag = noneTag;
            }
        }

        if ((TagListProvider != null || TagProvider != null) && TargetTag != null && TargetTag.Kind != SimplePLC.Domain.Enums.TagKind.None)
        {
            var available = AvailableTags;
            if (!available.Any(t => t == TargetTag || (t.Kind == TargetTag.Kind && t.Index == TargetTag.Index)))
            {
                var noneTag = available.FirstOrDefault(t => t.Kind == SimplePLC.Domain.Enums.TagKind.None);
                if (noneTag != null)
                {
                    TargetTag = noneTag;
                }
                else
                {
                    _targetTag = null;
                    OnTargetTagChanged(TargetTag, null);
                    OnPropertyChanged(nameof(TargetTag));
                    OnPropertyChanged(nameof(HasTargetTag));
                    OnPropertyChanged(nameof(TargetTagIndex));
                    OnPropertyChanged(nameof(TargetTagName));
                }
            }
        }
    }

    private TagModel? _targetTag;

    /// <summary>
    /// Tag đích mà chân MQTT Subscribe này ghi đè dữ liệu vào.
    /// Có cơ chế bảo vệ chống hiện tượng WPF Selector tự động đẩy null khi làm mới ItemsSource.
    /// </summary>
    public TagModel? TargetTag
    {
        get => _targetTag;
        set
        {
            if (value == null && _targetTag != null && _targetTag.Kind != SimplePLC.Domain.Enums.TagKind.None && !string.Equals(_targetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!EqualityComparer<TagModel>.Default.Equals(_targetTag, value))
            {
                var old = _targetTag;
                _targetTag = value;
                OnTargetTagChanged(old, value);
                OnPropertyChanged(nameof(TargetTag));
                OnPropertyChanged(nameof(HasTargetTag));
                OnPropertyChanged(nameof(TargetTagIndex));
                OnPropertyChanged(nameof(TargetTagName));
            }
        }
    }

    private ushort? _initialTargetTagIndex;

    private void OnTargetTagChanged(TagModel? oldValue, TagModel? newValue)
    {
        _initialTargetTagIndex = null;
        if (newValue != null && newValue.Kind != SimplePLC.Domain.Enums.TagKind.None)
        {
            if (newValue.IsDigital || newValue.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
            {
                if (DataType != MqttDataType.Bool)
                {
                    DataType = MqttDataType.Bool;
                }
            }
            else if (newValue.DataType == SimplePLC.Domain.Enums.TagDataType.Float32)
            {
                if (DataType != MqttDataType.Float)
                {
                    DataType = MqttDataType.Float;
                }
            }
            else if (newValue.DataType == SimplePLC.Domain.Enums.TagDataType.Int32)
            {
                if (DataType == MqttDataType.Float && newValue.IsDataTypeEditable)
                {
                    newValue.DataType = SimplePLC.Domain.Enums.TagDataType.Float32;
                }
                else if (DataType != MqttDataType.Int16 && DataType != MqttDataType.Int32)
                {
                    DataType = MqttDataType.Int32;
                }
            }
        }
        OnPropertyChanged(nameof(DataTypeText));
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    private Func<IEnumerable<TagModel>>? _tagListProvider;
    private Func<MqttDataType, IEnumerable<TagModel>>? _tagProvider;

    /// <summary>
    /// Hàm ủy quyền cung cấp danh sách Tag theo vai trò ngữ cảnh (độc lập với DataType của Pin).
    /// </summary>
    public Func<IEnumerable<TagModel>>? TagListProvider
    {
        get => _tagListProvider;
        set
        {
            _tagListProvider = value;
            RefreshTagOptions();
        }
    }

    /// <summary>
    /// Hàm ủy quyền cung cấp danh sách Tag tương thích dựa trên kiểu dữ liệu MQTT và vai trò WriteTarget (hỗ trợ tương thích ngược).
    /// </summary>
    public Func<MqttDataType, IEnumerable<TagModel>>? TagProvider
    {
        get => _tagProvider;
        set
        {
            _tagProvider = value;
            RefreshTagOptions();
        }
    }

    /// <summary>
    /// Danh sách các Tag có thể ghi tương thích với ngữ cảnh cấu hình của Pin.
    /// Ưu tiên TagListProvider (độc lập DataType) trước khi fallback sang TagProvider(DataType).
    /// </summary>
    public IEnumerable<TagModel> AvailableTags =>
        TagListProvider != null
            ? TagListProvider()
            : (TagProvider != null
                ? TagProvider(DataType)
                : System.Linq.Enumerable.Empty<TagModel>());

    /// <summary>
    /// Làm mới danh sách tùy chọn Tag trong Dropdown với cơ chế cập nhật tại chỗ (in-place update)
    /// để bảo toàn hoàn toàn lựa chọn hiện tại của WPF ComboBox mà không kích hoạt Collection Reset.
    /// </summary>
    public void RefreshTagOptions()
    {
        var currentTags = AvailableTags.ToList();

        if (_targetTag == null && _initialTargetTagIndex.HasValue)
        {
            var matched = currentTags.FirstOrDefault(t =>
                t.Kind != SimplePLC.Domain.Enums.TagKind.None &&
                t.Index == _initialTargetTagIndex.Value);
            if (matched != null)
            {
                TargetTag = matched;
            }
        }

        bool match = _tagOptions.Count == currentTags.Count;
        if (match)
        {
            for (int i = 0; i < currentTags.Count; i++)
            {
                if (!ReferenceEquals(_tagOptions[i].Tag, currentTags[i]))
                {
                    match = false;
                    break;
                }
            }
        }

        if (match)
        {
            foreach (var opt in _tagOptions)
            {
                UpdateTagOptionConflict(opt);
            }
        }
        else
        {
            var existingByTag = _tagOptions.ToDictionary(o => o.Tag);
            _tagOptions.Clear();
            foreach (var tag in currentTags)
            {
                if (existingByTag.TryGetValue(tag, out var existingOpt))
                {
                    UpdateTagOptionConflict(existingOpt);
                    _tagOptions.Add(existingOpt);
                }
                else
                {
                    var newOpt = new TagOptionItem(tag, true, tag.DropdownDisplayName);
                    UpdateTagOptionConflict(newOpt);
                    _tagOptions.Add(newOpt);
                }
            }
        }
    }

    private void UpdateTagOptionConflict(TagOptionItem opt)
    {
        opt.DisplayText = opt.Tag.DropdownDisplayName;
        if (opt.Tag.Kind == SimplePLC.Domain.Enums.TagKind.None || string.Equals(opt.Tag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            opt.IsSelectable = true;
            opt.ConflictBadge = string.Empty;
            opt.ConflictTooltip = string.Empty;
            return;
        }

        // 1. Kiểm tra chống trùng Tag nội bộ khối (Intra-Block Exclusion)
        if (PeerPinsProvider != null)
        {
            foreach (var peer in PeerPinsProvider())
            {
                if (!ReferenceEquals(peer, this) && TagWriteOwnershipService.IsSameTag(peer.TargetTag, opt.Tag))
                {
                    opt.IsSelectable = false;
                    opt.ConflictBadge = $"[⛔ {peer.Label}]";
                    opt.ConflictTooltip = LocalizationService.Tr("MqttPinConflictTooltip") ?? $"Tag này đang được gán cho chân '{peer.Label}' trong cùng khối MQTT.";
                    return;
                }
            }
        }

        var claimant = TagWriteOwnershipService.Instance.GetClaimant(opt.Tag, this);
        if (claimant != null)
        {
            opt.IsSelectable = false;
            opt.ConflictBadge = claimant.DisplayBadge;
            opt.ConflictTooltip = claimant.TooltipDetail;
        }
        else
        {
            opt.IsSelectable = true;
            opt.ConflictBadge = string.Empty;
            opt.ConflictTooltip = string.Empty;
        }
    }

    /// <summary>
    /// Tên Tag đích phục vụ hiển thị và lưu trữ Metadata.
    /// </summary>
    public string TargetTagName => TargetTag?.Name ?? string.Empty;

    [ObservableProperty]
    private double? _minValue;

    [ObservableProperty]
    private double? _maxValue;

    [ObservableProperty]
    private double _defaultValue = 0.0;

    [ObservableProperty]
    private double _currentValue = 0.0;

    [ObservableProperty]
    private string _currentStringValue = "--";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomResolvedPath))]
    private string _resolvedPath = string.Empty;

    public bool HasCustomResolvedPath =>
        !string.IsNullOrWhiteSpace(ResolvedPath) &&
        !string.Equals(ResolvedPath, Label, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Tên trường trong bản tin JSON, đồng thời làm tên chân ngõ ra trên Canvas.
    /// Giúp người lập trình không chuyên chỉ cần thao tác 1 trường duy nhất mà không bị rối.
    /// </summary>
    public string FieldName
    {
        get => string.IsNullOrEmpty(JsonPath) ? Label : JsonPath;
        set
        {
            JsonPath = value;
            Label = value;
            ResolvedPath = string.Empty;
            if (Connector != null)
            {
                Connector.Title = value;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(JsonPath));
            OnPropertyChanged(nameof(Label));
        }
    }

    partial void OnJsonPathChanged(string? oldValue, string newValue)
    {
        ResolvedPath = string.Empty;
        if (string.IsNullOrEmpty(Label) || Label == oldValue || Label == "data")
        {
            Label = newValue;
            if (Connector != null)
            {
                Connector.Title = newValue;
            }
        }
        OnPropertyChanged(nameof(FieldName));
    }

    partial void OnLabelChanged(string? oldValue, string newValue)
    {
        if (Connector != null)
        {
            Connector.Title = newValue;
        }
        OnPropertyChanged(nameof(FieldName));
    }

    /// <summary>
    /// Tham chiếu tới Connector trên Canvas để cập nhật nhãn khi đổi tên.
    /// </summary>
    public ConnectorViewModel? Connector { get; set; }

    public bool HasTargetTag => TargetTag != null;

    public ushort? TargetTagIndex => (TargetTag != null)
        ? (TargetTag.Kind != SimplePLC.Domain.Enums.TagKind.None && TargetTag.Index < 65535 ? (ushort)TargetTag.Index : null)
        : _initialTargetTagIndex;



    public MqttPinBindingViewModel()
    {
        TagOptions = new ReadOnlyObservableCollection<TagOptionItem>(_tagOptions);
        TagWriteOwnershipService.Instance.OwnershipChanged += RefreshTagOptions;
    }

    public MqttPinBindingViewModel(
        string label,
        string jsonPath,
        MqttDataType dataType = MqttDataType.Int16,
        ushort? targetTagIndex = null,
        double? minValue = null,
        double? maxValue = null,
        double defaultValue = 0.0) : this()
    {
        Label = label;
        JsonPath = jsonPath;
        DataType = dataType;
        _initialTargetTagIndex = targetTagIndex;
        MinValue = minValue;
        MaxValue = maxValue;
        DefaultValue = defaultValue;
    }

    public MqttPinBindingDto ToDto() => new()
    {
        Id = Id,
        Label = Label,
        JsonPath = !string.IsNullOrWhiteSpace(JsonPath) ? JsonPath : (!string.IsNullOrWhiteSpace(Label) ? Label : Id),
        DataType = DataType,
        TargetTagIndex = TargetTagIndex,
        MinValue = MinValue,
        MaxValue = MaxValue,
        DefaultValue = DefaultValue
    };

    /// <summary>
    /// Nạp cấu hình chân Subscribe từ DTO thiết bị và ánh xạ Tag đích từ TagCatalog (nếu có).
    /// </summary>
    /// <param name="dto">DTO cấu hình chân MQTT Subscribe.</param>
    /// <param name="tagCatalog">Danh mục Tag để ánh xạ Tag đích theo Index (tùy chọn).</param>
    public void LoadFromDto(MqttPinBindingDto dto, TagCatalogViewModel? tagCatalog = null)
    {
        Id = dto.Id;
        Label = dto.Label;
        JsonPath = dto.JsonPath;
        DataType = dto.DataType;
        MinValue = dto.MinValue;
        MaxValue = dto.MaxValue;
        DefaultValue = dto.DefaultValue;
        _initialTargetTagIndex = dto.TargetTagIndex;
        if (tagCatalog != null && dto.TargetTagIndex.HasValue && dto.TargetTagIndex.Value != 65535)
        {
            TargetTag = tagCatalog.AllTags.FirstOrDefault(t =>
                t.Kind != SimplePLC.Domain.Enums.TagKind.None &&
                t.Index == dto.TargetTagIndex.Value);
        }
    }
}
