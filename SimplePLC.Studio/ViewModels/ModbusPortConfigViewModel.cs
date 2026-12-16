using TagOptionItem = SimplePLC.Studio.Models.TagOptionItem;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;


/// <summary>
/// Model quan sát biểu diễn từng kênh truyền Modbus Master trong bảng Master I/O Table của cổng RS-485.
/// Hỗ trợ cả 2 nhóm hàm: Đọc tuần hoàn (FC01..FC04) và Ghi theo sự kiện/chu kỳ (FC05, FC06, FC15, FC16).
/// Tuân thủ học thuyết First Principles (Axiom 1, 2, 3) về kiểu dữ liệu vật lý và máy trạng thái nhập liệu.
/// </summary>
public partial class ModbusMasterChannelItemViewModel : ObservableObject
{
    private readonly ObservableCollection<TagOptionItem> _tagOptions = new();

    /// <summary>
    /// Danh sách các tùy chọn Tag trong Dropdown, được gắn cờ IsSelectable và thông tin xung đột độc quyền.
    /// Sử dụng ReadOnlyObservableCollection duy trì tham chiếu ổn định để ngăn WPF ComboBox reset SelectedItem.
    /// </summary>
    public ReadOnlyObservableCollection<TagOptionItem> TagOptions { get; }

    public ModbusMasterChannelItemViewModel()
    {
        TagOptions = new ReadOnlyObservableCollection<TagOptionItem>(_tagOptions);
        TagWriteOwnershipService.Instance.OwnershipChanged += RefreshTagOptions;
    }

    private bool _isSyncingChannelSlaveId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestFrameHex))]
    [NotifyPropertyChangedFor(nameof(ExpectedResponseHex))]
    private byte _slaveId = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChannelValidationError))]
    private bool _hasSlaveIdError;

    [ObservableProperty]
    private string _slaveIdErrorMessage = string.Empty;

    [ObservableProperty]
    private string _slaveIdText = "1";

    partial void OnSlaveIdChanged(byte value)
    {
        if (_isSyncingChannelSlaveId) return;
        _isSyncingChannelSlaveId = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (SlaveIdText != s) SlaveIdText = s;
            HasSlaveIdError = false;
            SlaveIdErrorMessage = string.Empty;
        }
        finally { _isSyncingChannelSlaveId = false; }
    }

    partial void OnSlaveIdTextChanged(string value) => ValidateChannelSlaveId(normalizeIfValid: false);

    [RelayCommand]
    public void CommitSlaveId() => ValidateChannelSlaveId(normalizeIfValid: true);

    private void ValidateChannelSlaveId(bool normalizeIfValid)
    {
        if (_isSyncingChannelSlaveId) return;
        var res = NumericTextCommitHelper.ValidateBoundedByte(SlaveIdText, SlaveId, 1, 247);
        HasSlaveIdError = !res.IsValid;
        SlaveIdErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingChannelSlaveId = true;
            try
            {
                SlaveId = res.Value;
                if (normalizeIfValid && SlaveIdText != res.DisplayText) SlaveIdText = res.DisplayText;
            }
            finally { _isSyncingChannelSlaveId = false; }
        }
    }

    /// <summary>
    /// ID của khối MB_READ hoặc MB_WRITE đang liên kết trên Canvas.
    /// </summary>
    [ObservableProperty]
    private string? _linkedNodeId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOperation))]
    [NotifyPropertyChangedFor(nameof(IsWriteOperation))]
    [NotifyPropertyChangedFor(nameof(IsBitOperation))]
    [NotifyPropertyChangedFor(nameof(IsRegisterOperation))]
    [NotifyPropertyChangedFor(nameof(OperationTypeBadge))]
    [NotifyPropertyChangedFor(nameof(FunctionCodeBadge))]
    [NotifyPropertyChangedFor(nameof(RequestFrameHex))]
    [NotifyPropertyChangedFor(nameof(ExpectedResponseHex))]
    [NotifyPropertyChangedFor(nameof(RegisterRangeDisplay))]
    [NotifyPropertyChangedFor(nameof(FilteredAvailableTags))]
    private byte _functionCode = 3;

    partial void OnFunctionCodeChanged(byte value)
    {
        CoerceTargetTagCompatibility();
        OnPropertyChanged(nameof(FilteredAvailableTags));
        RefreshTagOptions();
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    private bool _isSyncingChannelAddress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestFrameHex))]
    [NotifyPropertyChangedFor(nameof(RegisterRangeDisplay))]
    private ushort _address = 40001;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChannelValidationError))]
    private bool _hasAddressError;

    [ObservableProperty]
    private string _addressErrorMessage = string.Empty;

    [ObservableProperty]
    private string _addressText = "40001";

    partial void OnAddressChanged(ushort value)
    {
        if (_isSyncingChannelAddress) return;
        _isSyncingChannelAddress = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (AddressText != s) AddressText = s;
            HasAddressError = false;
            AddressErrorMessage = string.Empty;
        }
        finally { _isSyncingChannelAddress = false; }
    }

    partial void OnAddressTextChanged(string value) => ValidateChannelAddress(normalizeIfValid: false);

    [RelayCommand]
    public void CommitAddress() => ValidateChannelAddress(normalizeIfValid: true);

    private void ValidateChannelAddress(bool normalizeIfValid)
    {
        if (_isSyncingChannelAddress) return;
        var res = NumericTextCommitHelper.ValidateBoundedUShort(AddressText, Address, 0, 65535);
        HasAddressError = !res.IsValid;
        AddressErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingChannelAddress = true;
            try
            {
                Address = res.Value;
                if (normalizeIfValid && AddressText != res.DisplayText) AddressText = res.DisplayText;
            }
            finally { _isSyncingChannelAddress = false; }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequestFrameHex))]
    [NotifyPropertyChangedFor(nameof(ExpectedResponseHex))]
    [NotifyPropertyChangedFor(nameof(RegisterSizeDisplay))]
    [NotifyPropertyChangedFor(nameof(IsEndiannessApplicable))]
    [NotifyPropertyChangedFor(nameof(FilteredAvailableTags))]
    [NotifyPropertyChangedFor(nameof(DataTypeText))]
    [NotifyPropertyChangedFor(nameof(CanToggleRegisterWidth))]
    [NotifyPropertyChangedFor(nameof(DataTypeTooltip))]
    private ModbusDataType? _dataType = null;

    partial void OnDataTypeChanged(ModbusDataType? value)
    {
        OnPropertyChanged(nameof(FilteredAvailableTags));
        OnPropertyChanged(nameof(DataTypeText));
        OnPropertyChanged(nameof(CanToggleRegisterWidth));
        OnPropertyChanged(nameof(DataTypeTooltip));

        RefreshTagOptions();
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    private void CoerceTargetTagCompatibility()
    {
        if (TargetTag == null || TargetTag.Kind == TagKind.None || string.Equals(TargetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            if (DataType != null)
            {
                DataType = null;
            }
            return;
        }

        // Axiom 1 (Hardware Ground Truth): Read operations (FC01..FC04) cannot target read-only tags (AI, DI, SYSTEM)
        if (IsReadOperation && TargetTag.IsReadOnly)
        {
            ResetTargetTag();
            return;
        }

        // Domain isolation: Bit Operation (FC01, FC02, FC05, FC15) vs Register Operation (FC03, FC04, FC06, FC16)
        if (IsBitOperation)
        {
            if (!TargetTag.IsDigital && TargetTag.DataType != SimplePLC.Domain.Enums.TagDataType.Boolean)
            {
                ResetTargetTag();
                return;
            }
            DataType = ModbusDataType.Bool;
        }
        else
        {
            if (TargetTag.IsDigital || TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
            {
                ResetTargetTag();
                return;
            }
        }
    }

    private void ResetTargetTag()
    {
        var noneTag = AvailableTagsProvider?.Invoke().FirstOrDefault(t => t.Kind == TagKind.None || string.Equals(t.Name, "NONE", StringComparison.OrdinalIgnoreCase));
        TargetTag = noneTag;
        TargetTagName = string.Empty;
        TargetTagAlias = string.Empty;
    }

    private Func<IEnumerable<TagModel>>? _availableTagsProvider;

    /// <summary>
    /// Hàm cung cấp danh sách toàn bộ Tag từ TagCatalog để lọc động.
    /// </summary>
    public Func<IEnumerable<TagModel>>? AvailableTagsProvider
    {
        get => _availableTagsProvider;
        set
        {
            _availableTagsProvider = value;
            RefreshTagOptions();
        }
    }

    /// <summary>
    /// Danh sách Tag khả dụng cho kênh Modbus Master theo Function Code và chiều Đọc/Ghi.
    /// Tuân thủ nguyên tắc Function-Driven Tag Isolation (Axiom 1 &amp; 2):
    /// - Nhóm Bit (FC01, FC02, FC05, FC15): Chỉ hiển thị các cờ digital (DO, DI, VFLAG).
    /// - Nhóm Thanh ghi (FC03, FC04, FC06, FC16): Chỉ hiển thị các thanh ghi (VREG, VREG_RETAIN, AI, AO, CTR, TIM).
    /// Danh sách hoàn toàn không phụ thuộc vào DataType, loại bỏ 100% hiện tượng Feedback Loop khi cuộn dropdown.
    /// Tag NONE (-- No Selection --) luôn xuất hiện đầu danh sách.
    /// </summary>
    public IEnumerable<TagModel> FilteredAvailableTags
    {
        get
        {
            var all = AvailableTagsProvider?.Invoke() ?? Enumerable.Empty<TagModel>();
            return FilterTagsByFunctionCode(all, FunctionCode, IsReadOperation);
        }
    }

    /// <summary>
    /// Lọc danh sách Tag theo Function Code và chiều thao tác Đọc/Ghi theo chuẩn IEC 61131-3.
    /// </summary>
    /// <param name="tags">Toàn bộ danh sách Tag từ Tag Catalog.</param>
    /// <param name="functionCode">Mã hàm Modbus (1, 2, 3, 4, 5, 6, 15, 16).</param>
    /// <param name="isReadOperation">True nếu là thao tác Đọc (FC01..FC04); False nếu là thao tác Ghi (FC05..FC16).</param>
    public static IEnumerable<TagModel> FilterTagsByFunctionCode(IEnumerable<TagModel> tags, byte functionCode, bool isReadOperation = true)
    {
        bool isBitOp = functionCode is 1 or 2 or 5 or 15;
        foreach (var tag in tags)
        {
            if (tag.Kind == TagKind.None || string.Equals(tag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                yield return tag;
                continue;
            }

            // Axiom 1 (Hardware Ground Truth):
            // Thao tác ĐỌC (FC01..04): Không cho phép ghi đè vào chân phần cứng chỉ đọc (DI, AI, SYSTEM)
            if (isReadOperation && tag.IsReadOnly)
            {
                continue;
            }

            if (isBitOp)
            {
                // Nhóm Bit (FC01, FC02, FC05, FC15): Chỉ lấy các cờ logic / digital (DO, DI, VFLAG)
                if (tag.IsDigital || tag.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
                {
                    yield return tag;
                }
            }
            else
            {
                // Nhóm Thanh ghi (FC03, FC04, FC06, FC16): Chỉ lấy các thanh ghi (VREG, VREG_RETAIN, AI, AO, CTR, TIM)
                if (!tag.IsDigital && tag.DataType != SimplePLC.Domain.Enums.TagDataType.Boolean)
                {
                    yield return tag;
                }
            }
        }
    }

    /// <summary>
    /// Lọc danh sách Tag theo kiểu dữ liệu vật lý và chiều thao tác Đọc/Ghi theo Axiom 1 (IEC 61131-3).
    /// </summary>
    /// <param name="tags">Toàn bộ danh sách Tag từ Tag Catalog.</param>
    /// <param name="dataType">Kiểu dữ liệu Modbus đang cấu hình.</param>
    /// <param name="isReadOperation">True nếu là thao tác Đọc (FC01..FC04); False nếu là thao tác Ghi (FC05..FC16).</param>
    public static IEnumerable<TagModel> FilterTagsByPhysicalDataType(IEnumerable<TagModel> tags, ModbusDataType dataType, bool isReadOperation = true)
    {
        foreach (var tag in tags)
        {
            if (tag.Kind == TagKind.None || string.Equals(tag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                yield return tag;
                continue;
            }

            // Axiom 1 (Hardware Ground Truth):
            // Thao tác ĐỌC (FC01..04): PLC nhận dữ liệu từ cảm biến RS-485 và ghi vào bộ nhớ nội bộ.
            // Các chân đầu vào vật lý (AI, DI) và System inputs liên tục bị phần cứng vi điều khiển (ADC/GPIO sampler)
            // quét và ghi đè sau mỗi 10ms scan cycle. Do đó TUYỆT ĐỐI không cho phép ghi đè vào chân phần cứng chỉ đọc!
            if (isReadOperation && tag.IsReadOnly)
            {
                continue;
            }

            if (dataType == ModbusDataType.Bool)
            {
                if (tag.IsDigital || tag.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
                {
                    yield return tag;
                }
            }
            else if (dataType == ModbusDataType.Real)
            {
                if (!tag.IsDigital && (tag.DataType == SimplePLC.Domain.Enums.TagDataType.Float32 || tag.Kind is TagKind.VirtualRegister or TagKind.VirtualRegisterRetain))
                {
                    yield return tag;
                }
            }
            else // Int16, Int32, UInt16, UInt32
            {
                if (!tag.IsDigital && (tag.DataType == SimplePLC.Domain.Enums.TagDataType.Int32 || tag.Kind is TagKind.VirtualRegister or TagKind.VirtualRegisterRetain))
                {
                    yield return tag;
                }
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RegisterSizeDisplay))]
    private ModbusEndianness _endianness = ModbusEndianness.BigEndian_ABCD;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScalingFormulaDisplay))]
    private double _scale = 1.0;

    [ObservableProperty]
    private string _scaleText = "1";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetTagDisplay))]
    private string _targetTagName = string.Empty;

    private TagModel? _targetTag;
    private TagModel? _subscribedTargetTag;

    /// <summary>
    /// Tag đích / nguồn được liên kết với kênh Modbus này.
    /// Có cơ chế bảo vệ chống hiện tượng WPF Selector tự động đẩy null khi làm mới ItemsSource.
    /// </summary>
    public TagModel? TargetTag
    {
        get => _targetTag;
        set
        {
            // Bảo vệ chống hiện tượng WPF Selector tự động đẩy null trong quá trình làm mới ItemsSource (TwoWay transient clear)
            if (value == null && _targetTag != null)
            {
                return;
            }

            if (!EqualityComparer<TagModel>.Default.Equals(_targetTag, value))
            {
                _targetTag = value;
                OnTargetTagChanged(value);
                OnPropertyChanged(nameof(TargetTag));
                OnPropertyChanged(nameof(SelectedTagOption));
                OnPropertyChanged(nameof(IsTagSelected));
                OnPropertyChanged(nameof(TargetTagDisplay));
            }
        }
    }

    /// <summary>
    /// Phần tử TagOptionItem khớp với TargetTag hiện tại để bind trực tiếp qua SelectedItem (tránh Reflection SelectedValuePath).
    /// </summary>
    public TagOptionItem? SelectedTagOption
    {
        get => TargetTag == null
            ? _tagOptions.FirstOrDefault(o => o.Tag.Kind == TagKind.None)
            : _tagOptions.FirstOrDefault(o => ReferenceEquals(o.Tag, TargetTag) ||
                  string.Equals(o.Tag.Name, TargetTag.Name, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value != null && !ReferenceEquals(TargetTag, value.Tag))
            {
                TargetTag = value.Tag;
            }
        }
    }

    [ObservableProperty]
    private string _targetTagAlias = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    /// <summary>
    /// Làm mới danh sách tùy chọn Tag trong Dropdown với cơ chế cập nhật tại chỗ (in-place update)
    /// để bảo toàn hoàn toàn lựa chọn hiện tại của WPF ComboBox mà không kích hoạt Collection Reset.
    /// </summary>
    public void RefreshTagOptions()
    {
        var currentTags = FilteredAvailableTags.ToList();
        if (currentTags.Count == 0 && AvailableTagsProvider != null)
        {
            currentTags = AvailableTagsProvider().ToList();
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
            // In-place update: cập nhật thuộc tính observable trên từng item, ZERO collection reset
            foreach (var opt in _tagOptions)
            {
                UpdateTagOptionConflict(opt);
            }
        }
        else
        {
            // Tái cấu trúc khi kiểu dữ liệu hoặc catalog thay đổi: tái sử dụng item cũ nếu cùng Tag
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
                    var newOpt = new TagOptionItem(tag, true, tag.DisplayName);
                    UpdateTagOptionConflict(newOpt);
                    _tagOptions.Add(newOpt);
                }
            }
            OnPropertyChanged(nameof(TargetTag));
        }
        OnPropertyChanged(nameof(SelectedTagOption));
    }

    private void UpdateTagOptionConflict(TagOptionItem opt)
    {
        opt.DisplayText = opt.Tag.DisplayName;
        if (opt.Tag.Kind == TagKind.None || string.Equals(opt.Tag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            opt.IsSelectable = true;
            opt.ConflictBadge = string.Empty;
            opt.ConflictTooltip = string.Empty;
            return;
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
    /// Xác định hàm này thuộc nhóm Đọc (FC01, FC02, FC03, FC04).
    /// </summary>
    public bool IsReadOperation => FunctionCode is 1 or 2 or 3 or 4;

    /// <summary>
    /// Xác định hàm này thuộc nhóm Ghi (FC05, FC06, FC15, FC16).
    /// </summary>
    public bool IsWriteOperation => FunctionCode is 5 or 6 or 15 or 16;

    /// <summary>
    /// Cho biết Function Code thuộc nhóm thao tác trên Cờ Bit (Coil / Contact: FC01, FC02, FC05, FC15).
    /// </summary>
    public bool IsBitOperation => FunctionCode is 1 or 2 or 5 or 15;

    /// <summary>
    /// Cho biết Function Code thuộc nhóm thao tác trên Thanh ghi (Registers: FC03, FC04, FC06, FC16).
    /// </summary>
    public bool IsRegisterOperation => FunctionCode is 3 or 4 or 6 or 16;

    /// <summary>
    /// Kiểm tra xem Tag đích đã được chọn hợp lệ hay chưa (khác None).
    /// </summary>
    /// <summary>
    /// Xác định xem quy tắc Endianness có áp dụng cho kiểu dữ liệu này hay không.
    /// Chỉ áp dụng cho các kiểu dữ liệu 32-bit (Real, Int32, UInt32) chiếm từ 2 thanh ghi trở lên.
    /// Không áp dụng cho 1 thanh ghi 16-bit (Int16, UInt16) hoặc 1-bit (Bool).
    /// </summary>
    public bool IsEndiannessApplicable => DataType is ModbusDataType.Int32 or ModbusDataType.UInt32 or ModbusDataType.Real;

    public bool IsTagSelected => TargetTag != null && TargetTag.Kind != TagKind.None && !string.Equals(TargetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Nhãn trạng thái hiển thị thao tác (ĐỌC / GHI hoặc READ / WRITE).
    /// </summary>
    /// <summary>
    /// Nhãn hiển thị Function Code dưới dạng FCxx (ví dụ FC03).
    /// </summary>
    public string FunctionCodeBadge => $"FC{FunctionCode:D2}";

    public string OperationTypeBadge => IsReadOperation
        ? (LocalizationService.Instance.IsVietnamese ? "ĐỌC" : "READ")
        : (LocalizationService.Instance.IsVietnamese ? "GHI" : "WRITE");

    /// <summary>
    /// Tên Tag hiển thị an toàn.
    /// </summary>
    public string TargetTagDisplay => TargetTag != null && TargetTag.Kind != TagKind.None
        ? TargetTag.DisplayName
        : (!string.IsNullOrWhiteSpace(TargetTagName) ? TargetTagName : "—");

    private void OnTargetTagChanged(TagModel? value)
    {
        if (_subscribedTargetTag != null)
        {
            _subscribedTargetTag.PropertyChanged -= OnSubscribedTargetTagPropertyChanged;
            _subscribedTargetTag = null;
        }

        if (value != null && value.Kind != TagKind.None && !string.Equals(value.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            _subscribedTargetTag = value;
            _subscribedTargetTag.PropertyChanged += OnSubscribedTargetTagPropertyChanged;
        }

        SyncDataTypeFromTargetTag(value);
        OnPropertyChanged(nameof(DataTypeText));
        OnPropertyChanged(nameof(CanToggleRegisterWidth));
        OnPropertyChanged(nameof(DataTypeTooltip));
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    private void OnSubscribedTargetTagPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TagModel.DataType) or nameof(TagModel.Kind))
        {
            SyncDataTypeFromTargetTag(_targetTag);
        }
    }

    private void SyncDataTypeFromTargetTag(TagModel? value)
    {
        if (value == null || value.Kind == TagKind.None || string.Equals(value.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            TargetTagName = string.Empty;
            TargetTagAlias = string.Empty;
            DataType = null;
            return;
        }

        TargetTagName = value.Name;
        TargetTagAlias = value.Alias ?? string.Empty;

        if (IsBitOperation || value.IsDigital || value.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
        {
            DataType = ModbusDataType.Bool;
        }
        else if (value.DataType == SimplePLC.Domain.Enums.TagDataType.Float32)
        {
            DataType = ModbusDataType.Real;
        }
        else if (value.DataType == SimplePLC.Domain.Enums.TagDataType.Int32)
        {
            if (DataType != ModbusDataType.Int32 && DataType != ModbusDataType.UInt16 && DataType != ModbusDataType.UInt32)
            {
                DataType = ModbusDataType.Int16;
            }
        }
    }

    /// <summary>
    /// Nhãn hiển thị kiểu dữ liệu tự động theo chuẩn IEC 61131-3 (Read-Only Badge).
    /// </summary>
    public string DataTypeText => DataType switch
    {
        ModbusDataType.Bool => "BOOL",
        ModbusDataType.Real => "REAL",
        ModbusDataType.Int16 => "INT16",
        ModbusDataType.UInt16 => "UINT16",
        ModbusDataType.Int32 => "INT32",
        ModbusDataType.UInt32 => "UINT32",
        _ => "—"
    };

    /// <summary>
    /// Cho biết kênh có thể nhấp để chuyển đổi độ rộng thanh ghi số nguyên (16-bit ↔ 32-bit) hay không.
    /// </summary>
    public bool CanToggleRegisterWidth => TargetTag != null 
        && TargetTag.Kind != TagKind.None 
        && !TargetTag.IsDigital 
        && TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Int32;

    /// <summary>
    /// Chuyển đổi linh hoạt giữa 1 thanh ghi 16-bit (INT16) và 2 thanh ghi 32-bit (INT32) cho Tag số nguyên.
    /// </summary>
    [RelayCommand]
    public void ToggleRegisterWidth()
    {
        if (!CanToggleRegisterWidth) return;
        DataType = DataType == ModbusDataType.Int16 ? ModbusDataType.Int32 : ModbusDataType.Int16;
    }

    /// <summary>
    /// Tooltip giải thích trực quan cho Data Type Badge.
    /// </summary>
    public string DataTypeTooltip
    {
        get
        {
            bool isVi = LocalizationService.Instance.IsVietnamese;
            if (CanToggleRegisterWidth)
            {
                return isVi
                    ? "Nhấp để chuyển đổi độ rộng thanh ghi: INT16 (1 thanh ghi) ↔ INT32 (2 thanh ghi)"
                    : "Click to toggle register width: INT16 (1 register) ↔ INT32 (2 registers)";
            }
            return DataType switch
            {
                ModbusDataType.Bool => isVi ? "Kiểu logic 1-bit (Coil / Contact)" : "1-bit Boolean (Coil / Contact)",
                ModbusDataType.Real => isVi ? "Kiểu số thực 32-bit IEEE 754 (2 thanh ghi)" : "32-bit Float IEEE 754 (2 registers)",
                ModbusDataType.Int16 => isVi ? "Kiểu số nguyên có dấu 16-bit (1 thanh ghi)" : "16-bit Signed Integer (1 register)",
                ModbusDataType.Int32 => isVi ? "Kiểu số nguyên có dấu 32-bit (2 thanh ghi)" : "32-bit Signed Integer (2 registers)",
                _ => isVi ? "Chưa liên kết Tag" : "No Tag linked"
            };
        }
    }

    partial void OnTargetTagAliasChanged(string value)
    {
        if (TargetTag != null && TargetTag.Kind != TagKind.None)
        {
            TargetTag.Alias = value;
        }
        Description = value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChannelValidationError))]
    private bool _hasScaleError;

    [ObservableProperty]
    private string _scaleErrorMessage = string.Empty;

    public bool HasChannelValidationError => HasSlaveIdError || HasAddressError || HasScaleError;

    partial void OnScaleTextChanged(string value) => ValidateScaleText(normalizeIfValid: false);

    /// <summary>
    /// Chuẩn hóa giá trị ScaleText khi mất focus (LostFocus) hoặc nhấn Enter (Axiom 3).
    /// Giữ nguyên chuỗi sai và bật cờ lỗi đỏ thay vì âm thầm hoàn tác.
    /// </summary>
    [RelayCommand]
    public void CommitScaleText() => ValidateScaleText(normalizeIfValid: true);

    private void ValidateScaleText(bool normalizeIfValid)
    {
        var res = NumericTextCommitHelper.ValidateBoundedDouble(ScaleText, Scale, 1e-6, 1e9);
        HasScaleError = !res.IsValid;
        ScaleErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            if (Math.Abs(Scale - res.Value) > 1e-9) Scale = res.Value;
            if (normalizeIfValid && ScaleText != res.DisplayText) ScaleText = res.DisplayText;
        }
    }

    /// <summary>
    /// Chuỗi biểu diễn Hex byte thực tế của bản tin Modbus RTU gửi đi (TX) kèm mã CRC-16 chuẩn.
    /// </summary>
    public string RequestFrameHex
    {
        get
        {
            ushort offset = CalculateOffset(Address);
            ushort quantity = (DataType is ModbusDataType.Int32 or ModbusDataType.Real) ? (ushort)2 : (ushort)1;

            Span<byte> frame = stackalloc byte[8];
            frame[0] = SlaveId;
            frame[1] = FunctionCode;
            frame[2] = (byte)(offset >> 8);
            frame[3] = (byte)(offset & 0xFF);

            if (IsWriteOperation && FunctionCode is 5 or 6)
            {
                frame[4] = 0x00;
                frame[5] = 0x01;
            }
            else
            {
                frame[4] = (byte)(quantity >> 8);
                frame[5] = (byte)(quantity & 0xFF);
            }

            ushort crc = SimplePLC.Protocol.Cryptography.Crc16Modbus.Compute(frame[..6]);
            byte crcLo = (byte)(crc & 0xFF);
            byte crcHi = (byte)(crc >> 8);
            frame[6] = crcLo;
            frame[7] = crcHi;

            return $"[ {frame[0]:X2} ] [ {frame[1]:X2} ] [ {frame[2]:X2} {frame[3]:X2} ] [ {frame[4]:X2} {frame[5]:X2} ] [ {frame[6]:X2} {frame[7]:X2} ]";
        }
    }

    /// <summary>
    /// Chuỗi biểu diễn Hex byte của bản tin Modbus RTU phản hồi dự kiến (RX).
    /// </summary>
    public string ExpectedResponseHex
    {
        get
        {
            ushort quantity = (DataType is ModbusDataType.Int32 or ModbusDataType.Real) ? (ushort)2 : (ushort)1;
            if (IsReadOperation)
            {
                byte byteCount = (byte)(FunctionCode is 1 or 2 ? 1 : (quantity * 2));
                return byteCount == 1
                    ? $"[ {SlaveId:X2} ] [ {FunctionCode:X2} ] [ 01 ] [ XX ] [ CRC ]"
                    : (byteCount == 2
                        ? $"[ {SlaveId:X2} ] [ {FunctionCode:X2} ] [ 02 ] [ HI LO ] [ CRC ]"
                        : $"[ {SlaveId:X2} ] [ {FunctionCode:X2} ] [ 04 ] [ B0 B1 B2 B3 ] [ CRC ]");
            }
            else
            {
                return $"[ {SlaveId:X2} ] [ {FunctionCode:X2} ] [ ACK ] [ CRC ]";
            }
        }
    }

    private static ushort CalculateOffset(ushort address) => address switch
    {
        >= 40001 and <= 49999 => (ushort)(address - 40001),
        >= 30001 and <= 39999 => (ushort)(address - 30001),
        >= 10001 and <= 19999 => (ushort)(address - 10001),
        >= 1 and <= 9999 => (ushort)(address - 1),
        _ => address
    };

    /// <summary>
    /// Định dạng hiển thị dải địa chỉ thanh ghi IEC theo chuẩn Modbus.
    /// </summary>
    public string RegisterRangeDisplay
    {
        get
        {
            ushort offset = CalculateOffset(Address);
            string fcName = FunctionCode switch
            {
                1 => "Coil (0x)",
                2 => "Discrete Input (1x)",
                3 => "Holding Reg (4x)",
                4 => "Input Reg (3x)",
                5 => "Write Coil (0x)",
                6 => "Write Reg (4x)",
                15 => "Write Multi-Coil (0x)",
                16 => "Write Multi-Reg (4x)",
                _ => "Register"
            };
            return $"{fcName} · {Address} (Offset 0x{offset:X4})";
        }
    }

    /// <summary>
    /// Kích thước dữ liệu và chiều dài thanh ghi chiếm dụng.
    /// </summary>
    public string RegisterSizeDisplay => DataType switch
    {
        ModbusDataType.Bool => "1 Bit (Coil / Contact)",
        ModbusDataType.Int16 => "1 Register (16-bit Signed, 2 Bytes)",
        ModbusDataType.UInt16 => "1 Register (16-bit Unsigned, 2 Bytes)",
        ModbusDataType.Int32 => $"2 Registers (32-bit Signed {Endianness}, 4 Bytes)",
        ModbusDataType.Real => $"2 Registers (32-bit Float {Endianness}, 4 Bytes)",
        null => "—",
        _ => "1 Register (16-bit, 2 Bytes)"
    };

    /// <summary>
    /// Công thức toán học chuyển đổi đơn vị kỹ thuật (Scaling).
    /// </summary>
    public string ScalingFormulaDisplay
    {
        get
        {
            string baseFormula = $"Tag Value = Raw × {Scale:G}";
            if (Math.Abs(Scale - 1.0) > 1e-6)
            {
                double exampleVal = 100.0 * Scale;
                return $"{baseFormula} (vd: Raw 100 → {exampleVal:G})";
            }
            return $"{baseFormula} (1:1 Trực tiếp)";
        }
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(OperationTypeBadge));
        OnPropertyChanged(nameof(ScalingFormulaDisplay));
        OnPropertyChanged(nameof(TargetTagDisplay));
        OnPropertyChanged(nameof(FilteredAvailableTags));
    }

    /// <summary>
    /// Danh sách các mã hàm Modbus Master khả dụng (FC01..FC04 đọc, FC05..FC16 ghi).
    /// </summary>
    public static IReadOnlyList<OptionItem<byte>> AvailableFunctionCodes { get; } = new List<OptionItem<byte>>
    {
        new(1, "FC01 · Read Coils (0x)"),
        new(2, "FC02 · Read Inputs (1x)"),
        new(3, "FC03 · Read Holding (4x)"),
        new(4, "FC04 · Read Input Regs (3x)"),
        new(5, "FC05 · Write Coil (0x)"),
        new(6, "FC06 · Write Register (4x)"),
        new(15, "FC15 · Write Coils (0x)"),
        new(16, "FC16 · Write Registers (4x)")
    };

    /// <summary>
    /// Danh sách các kiểu dữ liệu Modbus khả dụng.
    /// </summary>
    public static IReadOnlyList<OptionItem<ModbusDataType>> AvailableDataTypes { get; } = new List<OptionItem<ModbusDataType>>
    {
        new(ModbusDataType.Int16, "INT16 (Signed)"),
        new(ModbusDataType.UInt16, "UINT16 (Unsigned)"),
        new(ModbusDataType.Real, "REAL (Float32)"),
        new(ModbusDataType.Bool, "BOOL (1-bit)"),
        new(ModbusDataType.Int32, "INT32 (Signed)")
    };

    /// <summary>
    /// Danh sách thứ tự byte (Endianness) theo chuẩn công nghiệp.
    /// </summary>
    public static IReadOnlyList<OptionItem<ModbusEndianness>> AvailableEndianness { get; } = new List<OptionItem<ModbusEndianness>>
    {
        new(ModbusEndianness.BigEndian_ABCD, "Big-Endian (ABCD)"),
        new(ModbusEndianness.MidBig_CDAB, "Word-Swap (CDAB)"),
        new(ModbusEndianness.ByteSwap_BADC, "Byte-Swap (BADC)"),
        new(ModbusEndianness.LittleEndian_DCBA, "Little-Endian (DCBA)")
    };
}

/// <summary>
/// Model quan sát biểu diễn từng mục ánh xạ thanh ghi Modbus Slave tại phân vùng 0x1500 (Memory Protection Sandbox).
/// </summary>
public partial class ModbusSlaveMapItemViewModel : ObservableObject
{
    [ObservableProperty]
    private ushort _modbusAddress;

    [ObservableProperty]
    private ushort _targetTagIndex;

    [ObservableProperty]
    private string _targetTagName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    [NotifyPropertyChangedFor(nameof(IsReadWrite))]
    [NotifyPropertyChangedFor(nameof(AccessRightBadgeColor))]
    private string _accessRight = "ReadOnly"; // "ReadOnly", "ReadWrite"

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataTypeName))]
    private byte _dataType = 2; // 1=BOOL, 2=INT32, 3=REAL, 4=UINT16

    [ObservableProperty]
    private byte _portMask = 0x0F;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccessRightEnabled))]
    [NotifyPropertyChangedFor(nameof(EffectiveAccessTooltip))]
    private bool _isAccessRightLocked = false;

    public bool IsAccessRightEnabled => !IsAccessRightLocked;

    public string EffectiveAccessTooltip => IsAccessRightLocked
        ? LocalizationService.Instance["ModbusSlaveAccessLockedTooltip"]
        : LocalizationService.Instance["ModbusSlaveAccessModeTooltip"];

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(EffectiveAccessTooltip));
    }

    [ObservableProperty]
    private string _lockReason = string.Empty;

    public bool IsReadOnly => string.Equals(AccessRight, "ReadOnly", StringComparison.OrdinalIgnoreCase);
    public bool IsReadWrite => string.Equals(AccessRight, "ReadWrite", StringComparison.OrdinalIgnoreCase);

    public string AccessRightBadgeColor => IsReadOnly ? "#006487" : "#C05621"; // Industrial Petrol Blue for RO, Safety Amber for RW

    public string DataTypeName => DataType switch
    {
        1 => "BOOL (1-bit)",
        2 => "INT32 (2 Regs)",
        3 => "REAL (Float32)",
        4 => "UINT16 (1 Reg)",
        _ => "INT32 (2 Regs)"
    };

    [ObservableProperty]
    private TagModel? _targetTag;

    partial void OnTargetTagChanged(TagModel? value)
    {
        if (value == null) return;
        TargetTagName = value.Name;
        TargetTagIndex = (ushort)value.Index;
        if (value.IsDigital)
        {
            DataType = 1;
        }
        else
        {
            DataType = value.DataType == TagDataType.Float32 ? (byte)3 : (byte)2;
        }

        if (value.Kind is TagKind.DiscreteInput or TagKind.AnalogInput)
        {
            IsAccessRightLocked = true;
            LockReason = "Physical Input (DI/AI) is hard-locked to Read-Only.";
            AccessRight = "ReadOnly";
        }
        else
        {
            IsAccessRightLocked = false;
            LockReason = string.Empty;
        }

        if (string.IsNullOrWhiteSpace(Description) || Description.StartsWith("Digital Input") || Description.StartsWith("Analog Input") || Description.StartsWith("Digital Output") || Description.StartsWith("Control Flag") || Description.StartsWith("Parameter") || Description.StartsWith("Custom Mapping"))
        {
            Description = !string.IsNullOrWhiteSpace(value.Alias) ? value.Alias : value.DisplayName;
        }
    }

    [RelayCommand]
    public void ToggleAccessRight()
    {
        if (IsAccessRightLocked)
        {
            AccessRight = "ReadOnly";
            return;
        }

        AccessRight = IsReadOnly ? "ReadWrite" : "ReadOnly";
    }

    public void SetAccessRight(string right)
    {
        if (IsAccessRightLocked && string.Equals(right, "ReadWrite", StringComparison.OrdinalIgnoreCase))
        {
            AccessRight = "ReadOnly";
            return;
        }

        AccessRight = right;
    }
}

/// <summary>
/// Model quan sát biểu diễn từng cổng RS-485 trong giao diện cấu hình đa cổng.
/// Hỗ trợ cả 2 chế độ: Modbus RTU Master và Modbus RTU Slave (Server).
/// </summary>
public partial class ModbusPortItemViewModel : ObservableObject, IDisposable
{
    public byte PortIndex { get; set; }

    /// <summary>
    /// Giải phóng tài nguyên và hủy đăng ký Provider chiếm giữ Tag để tránh xung đột ma.
    /// </summary>
    public void Dispose()
    {
        TagWriteOwnershipService.Instance.UnregisterKeyedProvider($"ModbusPort_{PortIndex}");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private string _portName = "RS-485 #1";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPill))]
    [NotifyPropertyChangedFor(nameof(StatusPillColor))]
    private bool _enabled = true;

    partial void OnEnabledChanged(bool value)
    {
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    [NotifyPropertyChangedFor(nameof(IsMasterMode))]
    [NotifyPropertyChangedFor(nameof(IsSlaveMode))]
    private string _role = "Master"; // "Master", "Slave"

    partial void OnRoleChanged(string value)
    {
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    private bool _isSyncingPortSlaveId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private byte _slaveId = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortValidationError))]
    private bool _hasSlaveIdError;

    [ObservableProperty]
    private string _slaveIdErrorMessage = string.Empty;

    [ObservableProperty]
    private string _slaveIdText = "1";

    partial void OnSlaveIdChanged(byte value)
    {
        if (_isSyncingPortSlaveId) return;
        _isSyncingPortSlaveId = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (SlaveIdText != s) SlaveIdText = s;
            HasSlaveIdError = false;
            SlaveIdErrorMessage = string.Empty;
        }
        finally { _isSyncingPortSlaveId = false; }
    }

    partial void OnSlaveIdTextChanged(string value) => ValidatePortSlaveId(normalizeIfValid: false);

    [RelayCommand]
    public void CommitSlaveId() => ValidatePortSlaveId(normalizeIfValid: true);

    private void ValidatePortSlaveId(bool normalizeIfValid)
    {
        if (_isSyncingPortSlaveId) return;
        var res = NumericTextCommitHelper.ValidateBoundedByte(SlaveIdText, SlaveId, 1, 247);
        HasSlaveIdError = !res.IsValid;
        SlaveIdErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingPortSlaveId = true;
            try
            {
                SlaveId = res.Value;
                if (normalizeIfValid && SlaveIdText != res.DisplayText) SlaveIdText = res.DisplayText;
            }
            finally { _isSyncingPortSlaveId = false; }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private uint _baudRate = 9600;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private byte _dataBits = 8;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private string _parity = "None"; // "None", "Even", "Odd"

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private byte _stopBits = 1;

    private bool _isSyncingResponseTimeout;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private ushort _responseTimeoutMs = 200;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortValidationError))]
    private bool _hasResponseTimeoutMsError;

    [ObservableProperty]
    private string _responseTimeoutMsErrorMessage = string.Empty;

    [ObservableProperty]
    private string _responseTimeoutMsText = "200";

    partial void OnResponseTimeoutMsChanged(ushort value)
    {
        if (_isSyncingResponseTimeout) return;
        _isSyncingResponseTimeout = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (ResponseTimeoutMsText != s) ResponseTimeoutMsText = s;
            HasResponseTimeoutMsError = false;
            ResponseTimeoutMsErrorMessage = string.Empty;
        }
        finally { _isSyncingResponseTimeout = false; }
    }

    partial void OnResponseTimeoutMsTextChanged(string value) => ValidateResponseTimeoutMs(normalizeIfValid: false);

    [RelayCommand]
    public void CommitResponseTimeoutMs() => ValidateResponseTimeoutMs(normalizeIfValid: true);

    private void ValidateResponseTimeoutMs(bool normalizeIfValid)
    {
        if (_isSyncingResponseTimeout) return;
        var res = NumericTextCommitHelper.ValidateBoundedUShort(ResponseTimeoutMsText, ResponseTimeoutMs, 50, 10000);
        HasResponseTimeoutMsError = !res.IsValid;
        ResponseTimeoutMsErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingResponseTimeout = true;
            try
            {
                ResponseTimeoutMs = res.Value;
                if (normalizeIfValid && ResponseTimeoutMsText != res.DisplayText) ResponseTimeoutMsText = res.DisplayText;
            }
            finally { _isSyncingResponseTimeout = false; }
        }
    }

    private bool _isSyncingInterFrameDelay;

    [ObservableProperty]
    private ushort _interFrameDelayMs = 20;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortValidationError))]
    private bool _hasInterFrameDelayMsError;

    [ObservableProperty]
    private string _interFrameDelayMsErrorMessage = string.Empty;

    [ObservableProperty]
    private string _interFrameDelayMsText = "20";

    partial void OnInterFrameDelayMsChanged(ushort value)
    {
        if (_isSyncingInterFrameDelay) return;
        _isSyncingInterFrameDelay = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (InterFrameDelayMsText != s) InterFrameDelayMsText = s;
            HasInterFrameDelayMsError = false;
            InterFrameDelayMsErrorMessage = string.Empty;
        }
        finally { _isSyncingInterFrameDelay = false; }
    }

    partial void OnInterFrameDelayMsTextChanged(string value) => ValidateInterFrameDelayMs(normalizeIfValid: false);

    [RelayCommand]
    public void CommitInterFrameDelayMs() => ValidateInterFrameDelayMs(normalizeIfValid: true);

    private void ValidateInterFrameDelayMs(bool normalizeIfValid)
    {
        if (_isSyncingInterFrameDelay) return;
        var res = NumericTextCommitHelper.ValidateBoundedUShort(InterFrameDelayMsText, InterFrameDelayMs, 0, 1000);
        HasInterFrameDelayMsError = !res.IsValid;
        InterFrameDelayMsErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingInterFrameDelay = true;
            try
            {
                InterFrameDelayMs = res.Value;
                if (normalizeIfValid && InterFrameDelayMsText != res.DisplayText) InterFrameDelayMsText = res.DisplayText;
            }
            finally { _isSyncingInterFrameDelay = false; }
        }
    }

    private readonly TagCatalogViewModel? _tagCatalog;

    private bool _isSyncingRetryCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryBadge))]
    private ushort _retryCount = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPortValidationError))]
    private bool _hasRetryCountError;

    [ObservableProperty]
    private string _retryCountErrorMessage = string.Empty;

    [ObservableProperty]
    private string _retryCountText = "1";

    public bool HasPortValidationError =>
        (IsSlaveMode && HasSlaveIdError) ||
        (IsMasterMode && (HasRetryCountError || HasResponseTimeoutMsError || HasInterFrameDelayMsError));

    partial void OnRetryCountChanged(ushort value)
    {
        if (_isSyncingRetryCount) return;
        _isSyncingRetryCount = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (RetryCountText != s) RetryCountText = s;
            HasRetryCountError = false;
            RetryCountErrorMessage = string.Empty;
        }
        finally { _isSyncingRetryCount = false; }
    }

    partial void OnRetryCountTextChanged(string value) => ValidateRetryCount(normalizeIfValid: false);

    [RelayCommand]
    public void CommitRetryCount() => ValidateRetryCount(normalizeIfValid: true);

    private void ValidateRetryCount(bool normalizeIfValid)
    {
        if (_isSyncingRetryCount) return;
        var res = NumericTextCommitHelper.ValidateBoundedUShort(RetryCountText, RetryCount, 0, 10);
        HasRetryCountError = !res.IsValid;
        RetryCountErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingRetryCount = true;
            try
            {
                RetryCount = res.Value;
                if (normalizeIfValid && RetryCountText != res.DisplayText) RetryCountText = res.DisplayText;
            }
            finally { _isSyncingRetryCount = false; }
        }
    }

    [ObservableProperty]
    private ModbusMasterChannelItemViewModel? _selectedMasterChannel;

    /// <summary>Cho biết cổng này có đang được chọn hiển thị trên giao diện hay không (hỗ trợ Tab-Caching qua Visibility).</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>
    /// Danh sách các kênh truyền Modbus Master tuần hoàn và phát lệnh trên cổng này.
    /// </summary>
    public ObservableCollection<ModbusMasterChannelItemViewModel> MasterChannels { get; } = new();

    /// <summary>
    /// Xác định cổng có kênh truyền Modbus Master nào đang được cấu hình hay không.
    /// </summary>
    public bool HasMasterChannels => MasterChannels.Count > 0;

    /// <summary>
    /// Số lượng kênh đọc tuần hoàn (FC01-04).
    /// </summary>
    public int ActivePolledChannelsCount => MasterChannels.Count(c => c.IsReadOperation);

    /// <summary>
    /// Số lượng lệnh ghi (FC05-16).
    /// </summary>
    public int ActiveWriteChannelsCount => MasterChannels.Count(c => c.IsWriteOperation);

    /// <summary>
    /// Ước tính chu kỳ quét toàn vòng (ms) dựa trên tổng số byte và tốc độ Baud.
    /// </summary>
    public int EstimatedScanCycleMs
    {
        get
        {
            int readCount = ActivePolledChannelsCount;
            if (readCount == 0) return 0;
            double msPerChannel = Math.Max(15.0, (180.0 / Math.Max(1200, BaudRate)) * 1000.0 + InterFrameDelayMs + 10.0);
            return (int)Math.Round(readCount * msPerChannel);
        }
    }

    public bool IsMasterMode => string.Equals(Role, "Master", StringComparison.OrdinalIgnoreCase);
    public bool IsSlaveMode => string.Equals(Role, "Slave", StringComparison.OrdinalIgnoreCase);

    public string DisplayName =>
        (LocalizationService.Instance.IsVietnamese ? "Cổng " : "Port ") + $"{PortIndex + 1}: {PortName}";

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(StatusPill));
        OnPropertyChanged(nameof(SummaryBadge));
        foreach (var ch in MasterChannels)
        {
            ch.NotifyLanguageChanged();
        }
    }

    public string SummaryBadge
    {
        get
        {
            string parityCode = !string.IsNullOrEmpty(Parity) ? Parity.Substring(0, 1).ToUpperInvariant() : "N";
            if (IsSlaveMode)
            {
                return $"{BaudRate} · {DataBits}-{parityCode}-{StopBits} · Slave (ID: {SlaveId})";
            }
            return $"{BaudRate} · {DataBits}-{parityCode}-{StopBits} · Master · {ResponseTimeoutMs}ms";
        }
    }

    public string StatusPill => Enabled 
        ? (LocalizationService.Instance.IsVietnamese ? "HOẠT ĐỘNG" : "ACTIVE") 
        : (LocalizationService.Instance.IsVietnamese ? "VÔ HIỆU" : "DISABLED");

    public string StatusPillColor => Enabled ? "#107C41" : "#64748B";

    public ModbusPortItemViewModel(ModbusPortConfigModel model, TagCatalogViewModel? tagCatalog = null)
    {
        _tagCatalog = tagCatalog;
        PortIndex = model.PortIndex;
        _portName = model.PortName;
        _enabled = model.Enabled;
        _role = string.IsNullOrWhiteSpace(model.Role) ? "Master" : model.Role;
        _slaveId = model.SlaveId == 0 ? (byte)1 : model.SlaveId;
        _slaveIdText = _slaveId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _baudRate = model.BaudRate;
        _dataBits = model.DataBits == 0 ? (byte)8 : model.DataBits;
        _parity = string.IsNullOrWhiteSpace(model.Parity) ? "None" : model.Parity;
        _stopBits = model.StopBits == 0 ? (byte)1 : model.StopBits;
        _responseTimeoutMs = model.ResponseTimeoutMs == 0 ? (ushort)200 : model.ResponseTimeoutMs;
        _responseTimeoutMsText = _responseTimeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _interFrameDelayMs = model.InterFrameDelayMs;
        _interFrameDelayMsText = _interFrameDelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _retryCount = model.RetryCount;
        _retryCountText = _retryCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (model.MasterChannels != null)
        {
            foreach (var ch in model.MasterChannels)
            {
                var item = new ModbusMasterChannelItemViewModel
                {
                    AvailableTagsProvider = () => tagCatalog?.AllTags ?? Enumerable.Empty<TagModel>(),
                    SlaveId = ch.SlaveId == 0 ? (byte)1 : ch.SlaveId,
                    FunctionCode = ch.FunctionCode == 0 ? (byte)3 : ch.FunctionCode,
                    Address = ch.Address,
                    Endianness = ch.Endianness,
                    Scale = ch.Scale == 0 ? 1.0 : ch.Scale,
                    ScaleText = (ch.Scale == 0 ? 1.0 : ch.Scale).ToString("G", System.Globalization.CultureInfo.InvariantCulture),
                    TargetTagName = ch.TargetTagName ?? string.Empty,
                    Description = ch.Description ?? string.Empty,
                    LinkedNodeId = ch.LinkedNodeId
                };
                if (tagCatalog != null)
                {
                    if (!string.IsNullOrWhiteSpace(item.TargetTagName))
                    {
                        item.TargetTag = tagCatalog.AllTags.FirstOrDefault(t => t.Name == item.TargetTagName);
                    }
                    if (item.TargetTag == null)
                    {
                        item.TargetTag = tagCatalog.AllTags.FirstOrDefault(t => t.Kind == TagKind.None);
                    }
                }
                bool hasTargetTag = (item.TargetTag != null && item.TargetTag.Kind != TagKind.None && !string.Equals(item.TargetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(item.TargetTagName) && !string.Equals(item.TargetTagName, "NONE", StringComparison.OrdinalIgnoreCase));

                if (hasTargetTag)
                {
                    item.DataType = ch.DataType;
                    item.TargetTagAlias = !string.IsNullOrWhiteSpace(item.TargetTag?.Alias) ? item.TargetTag.Alias : item.Description;
                }
                else
                {
                    item.DataType = null; // Khi TargetTag là NONE thì Data Type ban đầu để trống
                    item.TargetTagAlias = item.Description;
                }
                MasterChannels.Add(item);
            }
        }
        SelectedMasterChannel = MasterChannels.FirstOrDefault();

        MasterChannels.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasMasterChannels));
            OnPropertyChanged(nameof(ActivePolledChannelsCount));
            OnPropertyChanged(nameof(ActiveWriteChannelsCount));
            OnPropertyChanged(nameof(EstimatedScanCycleMs));
            TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
        };

        _claimsProvider = GetClaimEntries;
        TagWriteOwnershipService.Instance.RegisterKeyedProvider($"ModbusPort_{PortIndex}", _claimsProvider);
    }

    private readonly Func<IEnumerable<TagClaimEntry>> _claimsProvider;

    /// <summary>
    /// Xuất danh sách các Tag đang bị chiếm giữ độc quyền bởi các kênh Đọc (FC01..04) của cổng này.
    /// </summary>
    public IEnumerable<TagClaimEntry> GetClaimEntries()
    {
        var list = new List<TagClaimEntry>();
        if (!Enabled || !string.Equals(Role, "Master", StringComparison.OrdinalIgnoreCase)) return list;
        for (int i = 0; i < MasterChannels.Count; i++)
        {
            var ch = MasterChannels[i];
            // Kênh đã liên kết với khối MB_READ trên Canvas được miễn trừ xung đột nội bộ
            if (!string.IsNullOrEmpty(ch.LinkedNodeId)) continue;

            if (ch.IsReadOperation && ch.TargetTag != null && ch.TargetTag.Kind != TagKind.None && !string.Equals(ch.TargetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(new TagClaimEntry(
                    ch.TargetTag,
                    ch,
                    "Modbus Read",
                    $"[⛔ Modbus Kênh {i + 1}]",
                    $"Tag '{ch.TargetTag.Name}' đang được ghi nhận bởi Modbus Master Kênh {i + 1} ({PortName}, FC{ch.FunctionCode:D2}, Addr: {ch.Address})."));
            }
        }
        return list;
    }

    /// <summary>
    /// Thêm một kênh truyền Modbus Master mới với các giá trị mặc định chuẩn công nghiệp.
    /// </summary>
    [RelayCommand]
    public void AddMasterChannel() => AddMasterChannelWithFunctionCode(3);

    public void AddMasterChannelWithFunctionCode(byte defaultFunctionCode = 3)
    {
        var noneTag = _tagCatalog?.AllTags.FirstOrDefault(t => t.Kind == TagKind.None);
        ushort nextAddr = MasterChannels.Count > 0 ? (ushort)(MasterChannels.Max(c => c.Address) + 1) : (ushort)40001;
        var item = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => _tagCatalog?.AllTags ?? Enumerable.Empty<TagModel>(),
            SlaveId = 1,
            FunctionCode = defaultFunctionCode,
            Address = nextAddr,
            DataType = null, // Ban đầu là NONE thì Data Type để trống
            Endianness = ModbusEndianness.BigEndian_ABCD,
            Scale = 1.0,
            ScaleText = "1",
            TargetTag = noneTag
        };
        MasterChannels.Add(item);
        SelectedMasterChannel = item;
        TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
    }

    /// <summary>
    /// Xóa một kênh truyền Modbus Master khỏi danh sách.
    /// </summary>
    /// <param name="channel">Kênh Modbus Master cần xóa.</param>
    [RelayCommand]
    public void RemoveMasterChannel(ModbusMasterChannelItemViewModel? channel)
    {
        if (channel != null && MasterChannels.Contains(channel))
        {
            MasterChannels.Remove(channel);
            if (SelectedMasterChannel == channel)
            {
                SelectedMasterChannel = MasterChannels.FirstOrDefault();
            }
            TagWriteOwnershipService.Instance.NotifyOwnershipChanged();
        }
    }

    public void CopyToModel(ModbusPortConfigModel model)
    {
        model.PortIndex = PortIndex;
        model.PortName = PortName;
        model.Enabled = Enabled;
        model.Role = Role;
        model.SlaveId = SlaveId;
        model.BaudRate = BaudRate;
        model.DataBits = DataBits;
        model.Parity = Parity;
        model.StopBits = StopBits;
        model.ResponseTimeoutMs = ResponseTimeoutMs;
        model.InterFrameDelayMs = InterFrameDelayMs;
        model.RetryCount = RetryCount;

        model.MasterChannels = MasterChannels.Select(c => new ModbusMasterChannelModel
        {
            SlaveId = c.SlaveId,
            FunctionCode = c.FunctionCode,
            Address = c.Address,
            DataType = c.DataType ?? ModbusDataType.Int16,
            Endianness = c.Endianness,
            Scale = c.Scale,
            TargetTagName = c.TargetTagName,
            Description = !string.IsNullOrWhiteSpace(c.TargetTagAlias) ? c.TargetTagAlias : c.Description,
            LinkedNodeId = c.LinkedNodeId
        }).ToList();
    }
}

/// <summary>
/// Các phân vùng bộ nhớ Modbus Slave để hiển thị theo dạng tab (Moxa style).
/// </summary>
public enum ModbusSlaveMemoryTab
{
    /// <summary>Tất cả các phân vùng (Holding Registers, Coils, Discrete Inputs).</summary>
    All,
    /// <summary>Chỉ phân vùng Holding Registers (4xxxx).</summary>
    HoldingRegisters,
    /// <summary>Chỉ phân vùng Coils (0xxxx).</summary>
    Coils,
    /// <summary>Chỉ phân vùng Discrete Inputs (1xxxx).</summary>
    DiscreteInputs
}

/// <summary>
/// ViewModel điều khiển hộp thoại cấu hình Đa cổng RS-485 Modbus Master & Slave (SPLC-SPEC-MBM-003 & SPLC-SPEC-SLAVE-001).
/// Cho phép kỹ sư cấu hình độc lập các cổng UART/RS-485 thành Master hoặc Slave, quản lý bảng ánh xạ vùng nhớ Modbus Slave (0x1500)
/// và bảo vệ vùng nhớ 3 cấp độ (Memory Protection Sandbox).
/// </summary>
public partial class ModbusPortConfigViewModel : ObservableObject, IDisposable
{
    private readonly ProjectMetadata _metadata;
    public TagCatalogViewModel? TagCatalog { get; }

    /// <summary>
    /// Giải phóng toàn bộ các cổng RS-485 để hủy đăng ký Provider chiếm dụng Tag trong TagWriteOwnershipService.
    /// </summary>
    public void Dispose()
    {
        foreach (var p in Ports)
        {
            p.Dispose();
        }
    }

    public ObservableCollection<ModbusPortItemViewModel> Ports { get; } = new();

    public ObservableCollection<ModbusSlaveMapItemViewModel> SlaveMapEntries { get; } = new();

    /// <summary>
    /// Bản đồ địa chỉ Modbus Slave cố định của thiết bị SynaptiX Controller.
    /// </summary>
    /// <summary>
    /// Thanh ghi Modbus Slave đang được chọn trên bảng để hiển thị tại Inspector.
    /// </summary>
    [ObservableProperty]
    private ModbusSlaveFixedRegisterViewModel? _selectedFixedRegisterItem;

    /// <summary>
    /// Bản đồ địa chỉ Modbus Slave cố định của thiết bị SynaptiX Controller.
    /// </summary>
    public IReadOnlyList<ModbusSlaveFixedRegisterViewModel> FixedRegisterMap { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredFixedRegisterMap))]
    [NotifyPropertyChangedFor(nameof(IsTabAllSelected))]
    [NotifyPropertyChangedFor(nameof(IsTabHoldingSelected))]
    [NotifyPropertyChangedFor(nameof(IsTabCoilsSelected))]
    [NotifyPropertyChangedFor(nameof(IsTabDiscreteInputsSelected))]
    private ModbusSlaveMemoryTab _selectedMemoryTab = ModbusSlaveMemoryTab.All;

    /// <summary>Xác định tab Tất cả đang được chọn.</summary>
    public bool IsTabAllSelected => SelectedMemoryTab == ModbusSlaveMemoryTab.All;

    /// <summary>Xác định tab Holding Registers đang được chọn.</summary>
    public bool IsTabHoldingSelected => SelectedMemoryTab == ModbusSlaveMemoryTab.HoldingRegisters;

    /// <summary>Xác định tab Coils đang được chọn.</summary>
    public bool IsTabCoilsSelected => SelectedMemoryTab == ModbusSlaveMemoryTab.Coils;

    /// <summary>Xác định tab Discrete Inputs đang được chọn.</summary>
    public bool IsTabDiscreteInputsSelected => SelectedMemoryTab == ModbusSlaveMemoryTab.DiscreteInputs;

    /// <summary>
    /// Danh sách thanh ghi Modbus Slave đã được lọc theo tab phân vùng đang chọn.
    /// </summary>
    public IReadOnlyList<ModbusSlaveFixedRegisterViewModel> FilteredFixedRegisterMap
    {
        get
        {
            if (FixedRegisterMap == null) return Array.Empty<ModbusSlaveFixedRegisterViewModel>();

            return SelectedMemoryTab switch
            {
                ModbusSlaveMemoryTab.HoldingRegisters => FixedRegisterMap.Where(r => r.Category == "Holding Registers").ToList(),
                ModbusSlaveMemoryTab.Coils => FixedRegisterMap.Where(r => r.Category == "Coils").ToList(),
                ModbusSlaveMemoryTab.DiscreteInputs => FixedRegisterMap.Where(r => r.Category == "Discrete Inputs").ToList(),
                _ => FixedRegisterMap
            };
        }
    }

    /// <summary>Tổng số lượng thanh ghi trên tất cả phân vùng.</summary>
    public int CountAll => FixedRegisterMap?.Count ?? 0;

    /// <summary>Số lượng thanh ghi Holding Registers (4xxxx).</summary>
    public int CountHolding => FixedRegisterMap?.Count(r => r.Category == "Holding Registers") ?? 0;

    /// <summary>Số lượng bit Coils (0xxxx).</summary>
    public int CountCoils => FixedRegisterMap?.Count(r => r.Category == "Coils") ?? 0;

    /// <summary>Số lượng bit Discrete Inputs (1xxxx).</summary>
    public int CountDiscreteInputs => FixedRegisterMap?.Count(r => r.Category == "Discrete Inputs") ?? 0;

    /// <summary>
    /// Lệnh chuyển đổi tab phân vùng bộ nhớ Modbus Slave (Moxa-style).
    /// </summary>
    /// <param name="tabName">Tên tab: All, Holding, Coils, DiscreteInputs.</param>
    [RelayCommand]
    public void SelectMemoryTab(string? tabName)
    {
        if (string.IsNullOrWhiteSpace(tabName))
        {
            SelectedMemoryTab = ModbusSlaveMemoryTab.All;
            return;
        }

        if (Enum.TryParse<ModbusSlaveMemoryTab>(tabName, true, out var tab))
        {
            SelectedMemoryTab = tab;
        }
        else if (string.Equals(tabName, "Holding", StringComparison.OrdinalIgnoreCase))
        {
            SelectedMemoryTab = ModbusSlaveMemoryTab.HoldingRegisters;
        }
        else if (string.Equals(tabName, "Discrete", StringComparison.OrdinalIgnoreCase) || string.Equals(tabName, "DI", StringComparison.OrdinalIgnoreCase))
        {
            SelectedMemoryTab = ModbusSlaveMemoryTab.DiscreteInputs;
        }
        else
        {
            SelectedMemoryTab = ModbusSlaveMemoryTab.All;
        }

        if (SelectedFixedRegisterItem == null || !FilteredFixedRegisterMap.Contains(SelectedFixedRegisterItem))
        {
            SelectedFixedRegisterItem = FilteredFixedRegisterMap.FirstOrDefault();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedPort))]
    [NotifyPropertyChangedFor(nameof(IsSlaveViewActive))]
    private ModbusPortItemViewModel? _selectedPort;

    [ObservableProperty]
    private ModbusSlaveMapItemViewModel? _selectedSlaveMapEntry;

    public bool HasSelectedPort => SelectedPort != null;

    public bool IsSlaveViewActive => SelectedPort != null && SelectedPort.IsSlaveMode;

    public IReadOnlyList<uint> AvailableBaudRates { get; } = new uint[]
    {
        4800, 9600, 19200, 38400, 57600, 115200
    };

    public IReadOnlyList<string> AvailableParities { get; } = new string[]
    {
        "None", "Even", "Odd"
    };

    public IReadOnlyList<byte> AvailableStopBits { get; } = new byte[]
    {
        1, 2
    };

    public IReadOnlyList<byte> AvailableDataBits { get; } = new byte[]
    {
        8, 7
    };

    public IReadOnlyList<string> AvailableRoles { get; } = new string[]
    {
        "Master", "Slave"
    };

    [ObservableProperty]
    private bool _hasPhysicalPorts = true;

    public ObservableCollection<TagModel> AvailableTags => TagCatalog?.AllTags ?? new();
    public bool HasAvailableTags => AvailableTags.Count > 0;
    public bool HasSlaveMapEntries => SlaveMapEntries.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExportNoticeMessage))]
    private string _exportNoticeMessage = string.Empty;

    public bool HasExportNoticeMessage => !string.IsNullOrEmpty(ExportNoticeMessage);

    /// <summary>
    /// Thông báo đóng cửa sổ cấu hình cổng Modbus RS-485 (true nếu Apply thành công, false nếu Cancel).
    /// </summary>
    public event Action<bool>? RequestClose;

    public ModbusPortConfigViewModel(ProjectMetadata metadata, TagCatalogViewModel? tagCatalog = null)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        TagCatalog = tagCatalog;

        ReloadPortsFromMetadata();

        // Tải các mục ánh xạ Modbus Slave đã lưu
        if (_metadata.ModbusSlaveMapEntries != null && _metadata.ModbusSlaveMapEntries.Count > 0)
        {
            foreach (var e in _metadata.ModbusSlaveMapEntries)
            {
                var tag = TagCatalog?.AllTags.FirstOrDefault(t => t.Index == e.TargetTagIndex);
                string tagName = tag != null ? tag.Name : $"TAG_{e.TargetTagIndex}";
                bool locked = tag != null && (tag.Kind is TagKind.DiscreteInput or TagKind.AnalogInput);
                var item = new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = e.ModbusAddress,
                    TargetTagIndex = e.TargetTagIndex,
                    TargetTagName = tagName,
                    AccessRight = locked ? "ReadOnly" : (string.IsNullOrWhiteSpace(e.AccessRight) ? "ReadOnly" : e.AccessRight),
                    DataType = e.DataType,
                    PortMask = e.PortMask,
                    Description = e.Description ?? string.Empty,
                    IsAccessRightLocked = locked,
                    LockReason = locked ? "Physical Input (DI/AI) locked to Read-Only." : string.Empty
                };
                SlaveMapEntries.Add(item);
            }
        }

        FixedRegisterMap = ModbusSlaveFixedMap.DefaultEntries
            .Select(dto => new ModbusSlaveFixedRegisterViewModel(dto))
            .ToList();
        SelectedFixedRegisterItem = FixedRegisterMap.FirstOrDefault();

        HasPhysicalPorts = Ports.Count > 0;
        SelectedPort = Ports.FirstOrDefault();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        SlaveMapEntries.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasSlaveMapEntries));
        if (SlaveMapEntries.Count == 0 && Ports.Any(p => p.IsSlaveMode))
        {
            SmartPopulateDefault();
        }
    }

    partial void OnSelectedPortChanged(ModbusPortItemViewModel? value)
    {
        foreach (var port in Ports)
        {
            port.IsSelected = ReferenceEquals(port, value);
        }
        OnPropertyChanged(nameof(IsSlaveViewActive));
        OnPropertyChanged(nameof(CanAddMasterChannel));
    }

    public IReadOnlyList<string> AvailableAccessRights { get; } = new[] { "ReadOnly", "ReadWrite" };

    private void OnLanguageChanged()
    {
        foreach (var port in Ports)
        {
            port.NotifyLanguageChanged();
        }
        foreach (var entry in SlaveMapEntries)
        {
            entry.NotifyLanguageChanged();
        }
        foreach (var reg in FixedRegisterMap)
        {
            reg.NotifyLanguageChanged();
        }
    }

    [RelayCommand]
    public void SetMasterRole()
    {
        if (SelectedPort != null)
        {
            SelectedPort.Role = "Master";
            OnPropertyChanged(nameof(IsSlaveViewActive));
        }
    }

    [RelayCommand]
    public void SetSlaveRole()
    {
        if (SelectedPort != null)
        {
            SelectedPort.Role = "Slave";
            OnPropertyChanged(nameof(IsSlaveViewActive));
            if (SlaveMapEntries.Count == 0)
            {
                SmartPopulateDefault();
            }
        }
    }

    [RelayCommand]
    public void SmartPopulateDefault()
    {
        SlaveMapEntries.Clear();
        ushort curAddr = 0;

        if (TagCatalog != null && TagCatalog.AllTags.Count > 0)
        {
            // 1. Ngõ vào số DI0..DI7 (Locked Read-Only)
            foreach (var di in TagCatalog.AllTags.Where(t => t.Kind == TagKind.DiscreteInput).OrderBy(t => t.Index).Take(8))
            {
                if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries) break;
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTag = di,
                    TargetTagIndex = (ushort)di.Index,
                    TargetTagName = di.Name,
                    AccessRight = "ReadOnly",
                    DataType = 1, // BOOL
                    PortMask = 0x0F,
                    Description = !string.IsNullOrWhiteSpace(di.Alias) ? di.Alias : $"Digital Input {di.Name}",
                    IsAccessRightLocked = true,
                    LockReason = "Physical Input (DI) is hard-locked to Read-Only."
                });
            }

            // 2. Ngõ vào tương tự AI0..AI3 (Locked Read-Only, REAL)
            foreach (var ai in TagCatalog.AllTags.Where(t => t.Kind == TagKind.AnalogInput).OrderBy(t => t.Index).Take(4))
            {
                if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries) break;
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTag = ai,
                    TargetTagIndex = (ushort)ai.Index,
                    TargetTagName = ai.Name,
                    AccessRight = "ReadOnly",
                    DataType = 3, // REAL
                    PortMask = 0x0F,
                    Description = !string.IsNullOrWhiteSpace(ai.Alias) ? ai.Alias : $"Analog Input {ai.Name}",
                    IsAccessRightLocked = true,
                    LockReason = "Physical Input (AI) is hard-locked to Read-Only."
                });
            }

            // 3. Ngõ ra số DO0..DO7 (Read/Write)
            foreach (var @do in TagCatalog.AllTags.Where(t => t.Kind == TagKind.DiscreteOutput).OrderBy(t => t.Index).Take(8))
            {
                if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries) break;
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTag = @do,
                    TargetTagIndex = (ushort)@do.Index,
                    TargetTagName = @do.Name,
                    AccessRight = "ReadWrite",
                    DataType = 1, // BOOL
                    PortMask = 0x0F,
                    Description = !string.IsNullOrWhiteSpace(@do.Alias) ? @do.Alias : $"Digital Output {@do.Name}",
                    IsAccessRightLocked = false
                });
            }

            // 4. Biến cờ lệnh VFLAG0..VFLAG7 (Read/Write Sandbox)
            foreach (var vf in TagCatalog.AllTags.Where(t => t.Kind == TagKind.VirtualFlag).OrderBy(t => t.Index).Take(8))
            {
                if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries) break;
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTag = vf,
                    TargetTagIndex = (ushort)vf.Index,
                    TargetTagName = vf.Name,
                    AccessRight = "ReadWrite",
                    DataType = 1, // BOOL
                    PortMask = 0x0F,
                    Description = !string.IsNullOrWhiteSpace(vf.Alias) ? vf.Alias : $"Control Flag {vf.Name}",
                    IsAccessRightLocked = false
                });
            }

            // 5. Thanh ghi thông số VREG0..VREG3 (Read/Write Sandbox)
            foreach (var vr in TagCatalog.AllTags.Where(t => t.Kind == TagKind.VirtualRegister || t.Kind == TagKind.VirtualRegisterRetain).OrderBy(t => t.Index).Take(4))
            {
                if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries) break;
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTag = vr,
                    TargetTagIndex = (ushort)vr.Index,
                    TargetTagName = vr.Name,
                    AccessRight = "ReadWrite",
                    DataType = 2, // INT32
                    PortMask = 0x0F,
                    Description = !string.IsNullOrWhiteSpace(vr.Alias) ? vr.Alias : $"Parameter {vr.Name}",
                    IsAccessRightLocked = false
                });
            }
        }
        else
        {
            // Default 32-entry sandbox template
            for (ushort i = 0; i < 8; i++)
            {
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTagIndex = i,
                    TargetTagName = $"DI{i}",
                    AccessRight = "ReadOnly",
                    DataType = 1,
                    PortMask = 0x0F,
                    Description = $"Digital Input {i}",
                    IsAccessRightLocked = true,
                    LockReason = "Physical Input (DI) is hard-locked to Read-Only."
                });
            }

            for (ushort i = 0; i < 4; i++)
            {
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTagIndex = (ushort)(16 + i),
                    TargetTagName = $"AI{i}",
                    AccessRight = "ReadOnly",
                    DataType = 3,
                    PortMask = 0x0F,
                    Description = $"Analog Input {i}",
                    IsAccessRightLocked = true,
                    LockReason = "Physical Input (AI) is hard-locked to Read-Only."
                });
            }

            for (ushort i = 0; i < 8; i++)
            {
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTagIndex = (ushort)(8 + i),
                    TargetTagName = $"DO{i}",
                    AccessRight = "ReadWrite",
                    DataType = 1,
                    PortMask = 0x0F,
                    Description = $"Digital Output {i}",
                    IsAccessRightLocked = false
                });
            }

            for (ushort i = 0; i < 8; i++)
            {
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTagIndex = (ushort)(20 + i),
                    TargetTagName = $"VFLAG{i}",
                    AccessRight = "ReadWrite",
                    DataType = 1,
                    PortMask = 0x0F,
                    Description = $"Virtual Flag {i}",
                    IsAccessRightLocked = false
                });
            }

            for (ushort i = 0; i < 4; i++)
            {
                SlaveMapEntries.Add(new ModbusSlaveMapItemViewModel
                {
                    ModbusAddress = curAddr++,
                    TargetTagIndex = (ushort)(52 + i),
                    TargetTagName = $"VREG{i}",
                    AccessRight = "ReadWrite",
                    DataType = 2,
                    PortMask = 0x0F,
                    Description = $"Virtual Register {i}",
                    IsAccessRightLocked = false
                });
            }
        }
    }

    [RelayCommand]
    public void AddSlaveMapEntry()
    {
        if (SlaveMapEntries.Count >= ModbusRegisterMap.ModbusSlaveMapMaxEntries)
        {
            return;
        }

        ushort nextAddr = 0;
        if (SlaveMapEntries.Count > 0)
        {
            nextAddr = (ushort)(SlaveMapEntries.Max(e => e.ModbusAddress) + 1);
        }

        var newEntry = new ModbusSlaveMapItemViewModel
        {
            ModbusAddress = nextAddr,
            TargetTagIndex = 0,
            TargetTagName = "DI0",
            AccessRight = "ReadOnly",
            DataType = 1,
            PortMask = 0x0F,
            Description = $"Custom Mapping #{SlaveMapEntries.Count + 1}",
            IsAccessRightLocked = true,
            LockReason = "Physical Input locked to Read-Only."
        };

        SlaveMapEntries.Add(newEntry);
        SelectedSlaveMapEntry = newEntry;
    }

    [RelayCommand]
    public void RemoveSlaveMapEntry(ModbusSlaveMapItemViewModel? entry)
    {
        var target = entry ?? SelectedSlaveMapEntry;
        if (target != null)
        {
            SlaveMapEntries.Remove(target);
        }
    }

    [RelayCommand]
    public void ClearSlaveMapEntries()
    {
        SlaveMapEntries.Clear();
    }

    /// <summary>
    /// Xuất danh sách thanh ghi Modbus Slave theo phân vùng đang xem ra định dạng CSV.
    /// </summary>
    /// <returns>Chuỗi định dạng CSV của bản đồ thanh ghi.</returns>
    public string GenerateExportModbusMapCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Category,Hex Address,Modbus Address (1-based),Device Tag,Data Type,Access Right,Modbus Function,Description");
        foreach (var entry in FilteredFixedRegisterMap)
        {
            sb.AppendLine($"\"{entry.Category}\",{entry.AddressHex},{entry.ModbusAddress},{entry.DeviceTag},{entry.DataType},{entry.AccessRight},\"{entry.FunctionCode}\",\"{entry.Description}\"");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Xuất danh sách thanh ghi Modbus Slave theo phân vùng đang xem ra định dạng bảng Markdown.
    /// </summary>
    /// <returns>Chuỗi định dạng Markdown của bản đồ thanh ghi.</returns>
    public string GenerateExportModbusMapMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# SynaptiX Controller - Modbus Slave Fixed Memory Map");
        sb.AppendLine();
        sb.AppendLine("| Category | Hex Address | Modbus Address | Device Tag | Data Type | Access | Function | Description |");
        sb.AppendLine("|:---|:---:|:---:|:---|:---:|:---:|:---:|:---|");
        foreach (var entry in FilteredFixedRegisterMap)
        {
            sb.AppendLine($"| {entry.Category} | `{entry.AddressHex}` | `{entry.ModbusAddress}` | **{entry.DeviceTag}** | `{entry.DataType}` | `{entry.AccessRight}` | `{entry.FunctionCode}` | {entry.Description} |");
        }
        return sb.ToString();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastExportedFilePath))]
    private string? _lastExportedFilePath;

    public bool HasLastExportedFilePath => !string.IsNullOrWhiteSpace(LastExportedFilePath) && File.Exists(LastExportedFilePath);

    /// <summary>
    /// Hàm ủy nhiệm hiển thị hộp thoại lưu file (cho phép thay thế trong Unit Test).
    /// </summary>
    public Func<string, string, string?>? SaveFilePicker { get; set; } = (filter, defaultFileName) =>
    {
        // 1. Chỉ định rõ ràng Owner Window đang active để Win32 gắn trực tiếp, tránh xung đột modal message loop
        var owner = System.Windows.Application.Current?.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive)
                 ?? System.Windows.Application.Current?.MainWindow;

        // 2. Cố định thư mục cục bộ nhanh (Documents/Desktop), tránh bị Windows Shell quét chậm các ổ đĩa mạng/Cloud
        string defaultDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(defaultDir) || !Directory.Exists(defaultDir))
        {
            defaultDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Filter = filter,
            FileName = defaultFileName,
            InitialDirectory = defaultDir,
            RestoreDirectory = true,
            AddExtension = true,
            ValidateNames = true,
            DereferenceLinks = true,
            Title = LocalizationService.Instance.IsVietnamese 
                ? "Lưu bảng ánh xạ Modbus Slave" 
                : "Save Modbus Slave Mapping Table"
        };

        if (owner != null)
        {
            return sfd.ShowDialog(owner) == true ? sfd.FileName : null;
        }

        return sfd.ShowDialog() == true ? sfd.FileName : null;
    };

    [RelayCommand]
    public void OpenExportFolder()
    {
        if (string.IsNullOrWhiteSpace(LastExportedFilePath) || !File.Exists(LastExportedFilePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{LastExportedFilePath}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    [RelayCommand]
    public async Task ExportDocumentationAsync()
    {
        await ExportModbusMapAsync();
    }

    [RelayCommand]
    public async Task ExportModbusMapAsync()
    {
        if (FixedRegisterMap == null || FixedRegisterMap.Count == 0)
        {
            ExportNoticeMessage = LocalizationService.Instance.IsVietnamese
                ? "Bảng chưa có dữ liệu để xuất file."
                : "No register entries available to export.";
            return;
        }

        try
        {
            string portSuffix = SelectedPort != null ? $"Port{SelectedPort.PortIndex + 1}" : "Port1";
            string defaultName = $"SynaptiX_ModbusSlaveMap_{portSuffix}.csv";
            string filter = LocalizationService.Instance.IsVietnamese
                ? "Bảng tính CSV (Excel / SCADA) (*.csv)|*.csv|Tài liệu Markdown (*.md)|*.md|Tất cả tệp (*.*)|*.*"
                : "CSV Spreadsheet (Excel / SCADA) (*.csv)|*.csv|Markdown Document (*.md)|*.md|All Files (*.*)|*.*";

            string? filePath = SaveFilePicker?.Invoke(filter, defaultName);
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return; // Người dùng ấn Hủy (Cancel)
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();

            // Thực hiện ghi file bất đồng bộ trên Background Task để UI luôn mượt 60fps
            if (ext == ".md")
            {
                string md = GenerateExportModbusMapMarkdown();
                await Task.Run(() => File.WriteAllText(filePath, md, new UTF8Encoding(true)));
            }
            else
            {
                string csv = GenerateExportModbusMapCsv();
                await Task.Run(() => File.WriteAllText(filePath, csv, new UTF8Encoding(true)));
            }

            LastExportedFilePath = filePath;
            ExportNoticeMessage = LocalizationService.Instance.IsVietnamese
                ? $"✓ Đã lưu thành công ra file: {Path.GetFileName(filePath)}"
                : $"✓ Successfully saved to: {Path.GetFileName(filePath)}";
        }
        catch (Exception ex)
        {
            ExportNoticeMessage = (LocalizationService.Instance.IsVietnamese ? "Lỗi lưu file: " : "Error saving file: ") + ex.Message;
        }
    }

    [RelayCommand]
    public void Apply()
    {
        for (int i = 0; i < Ports.Count && i < _metadata.ModbusPorts.Count; i++)
        {
            Ports[i].CopyToModel(_metadata.ModbusPorts[i]);
        }

        _metadata.ModbusSlaveMapEntries = SlaveMapEntries.Select(e => new ModbusSlaveMapEntryModel
        {
            ModbusAddress = e.ModbusAddress,
            TargetTagIndex = e.TargetTagIndex,
            TargetTagName = e.TargetTagName,
            AccessRight = e.AccessRight,
            DataType = e.DataType,
            PortMask = e.PortMask,
            Description = e.Description
        }).ToList();

        _metadata.LastModified = DateTime.UtcNow;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    public void Cancel()
    {
        RequestClose?.Invoke(false);
    }


    private int? _hardwarePortLimitOverride;

    /// <summary>
    /// Đồng bộ giới hạn số lượng cổng RS-485 vật lý thực tế từ MCU khi kết nối thiết bị.
    /// Truyền null khi ngắt kết nối để phục hồi giới hạn theo ProjectMetadata.
    /// </summary>
    /// <param name="portLimit">Số cổng RS-485 vật lý báo từ MCU, hoặc null khi offline.</param>
    public void SyncHardwarePortLimit(int? portLimit)
    {
        _hardwarePortLimitOverride = portLimit;
        ReloadPortsFromMetadata();
    }

    /// <summary>
    /// Tải lại danh sách cổng RS-485 từ ProjectMetadata (Single Source of Truth).
    /// </summary>
    public void ReloadPortsFromMetadata()
    {
        int physicalLimit = _hardwarePortLimitOverride ?? _metadata.PhysicalRs485PortCount;
        if (physicalLimit > 4) physicalLimit = 4;
        if (physicalLimit < 0) physicalLimit = 0;

        if (_metadata.ModbusPorts == null || _metadata.ModbusPorts.Count == 0)
        {
            _metadata.ModbusPorts = new List<ModbusPortConfigModel>();
            for (int i = 0; i < physicalLimit; i++)
            {
                _metadata.ModbusPorts.Add(new ModbusPortConfigModel
                {
                    PortIndex = (byte)i,
                    PortName = $"RS-485 #{i + 1}",
                    Enabled = i < 2,
                    Role = "Master",
                    SlaveId = 1,
                    BaudRate = i == 1 ? 19200u : 9600u,
                    DataBits = 8,
                    Parity = i == 1 ? "Even" : "None",
                    StopBits = 1,
                    ResponseTimeoutMs = 200,
                    InterFrameDelayMs = 20,
                    RetryCount = 1
                });
            }
        }
        else
        {
            while (_metadata.ModbusPorts.Count < physicalLimit)
            {
                int idx = _metadata.ModbusPorts.Count;
                _metadata.ModbusPorts.Add(new ModbusPortConfigModel
                {
                    PortIndex = (byte)idx,
                    PortName = $"RS-485 #{idx + 1}",
                    Enabled = false,
                    Role = "Master",
                    SlaveId = 1,
                    BaudRate = 9600,
                    DataBits = 8,
                    Parity = "None",
                    StopBits = 1,
                    ResponseTimeoutMs = 200,
                    InterFrameDelayMs = 20,
                    RetryCount = 1
                });
            }
        }

        byte prevSelectedIndex = SelectedPort?.PortIndex ?? 0;
        foreach (var p in Ports)
        {
            p.Dispose();
        }
        Ports.Clear();
        for (int i = 0; i < physicalLimit && i < _metadata.ModbusPorts.Count; i++)
        {
            var portVm = new ModbusPortItemViewModel(_metadata.ModbusPorts[i], TagCatalog);
            portVm.PropertyChanged += OnPortItemPropertyChanged;
            Ports.Add(portVm);
        }

        HasPhysicalPorts = Ports.Count > 0;
        SelectedPort = Ports.FirstOrDefault(p => p.PortIndex == prevSelectedIndex) ?? Ports.FirstOrDefault();
        NotifyChannelCapacityChanged();
    }

    private void OnPortItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModbusPortItemViewModel.ActivePolledChannelsCount)
            or nameof(ModbusPortItemViewModel.ActiveWriteChannelsCount)
            or nameof(ModbusPortItemViewModel.IsMasterMode))
        {
            NotifyChannelCapacityChanged();
        }
    }

    private void NotifyChannelCapacityChanged()
    {
        OnPropertyChanged(nameof(TotalReadChannelsCount));
        OnPropertyChanged(nameof(TotalWriteChannelsCount));
        OnPropertyChanged(nameof(ChannelCapacitySummaryText));
        OnPropertyChanged(nameof(HasChannelCapacityExceeded));
        OnPropertyChanged(nameof(CanAddMasterChannel));
    }

    /// <summary>Giới hạn tổng số kênh đọc Modbus Master trên toàn thiết bị (V2.0: 4 khối × 4 chân = 16).</summary>
    public static int MaxTotalReadChannels =>
        SimplePLC.Protocol.Constants.ModbusRegisterMap.ModbusMasterMaxBlocks *
        SimplePLC.Protocol.Constants.ModbusRegisterMap.ModbusMasterMaxPinsPerBlock;

    /// <summary>Giới hạn tổng số kênh ghi Modbus Master trên toàn thiết bị (V2.0: 4 khối × 4 chân = 16).</summary>
    public static int MaxTotalWriteChannels =>
        SimplePLC.Protocol.Constants.ModbusRegisterMap.ModbusMasterWriteMaxBlocks *
        SimplePLC.Protocol.Constants.ModbusRegisterMap.ModbusMasterMaxPinsPerBlock;

    /// <summary>Tổng số kênh đọc (FC01..04) đang khai báo trên toàn bộ các cổng RS-485.</summary>
    public int TotalReadChannelsCount => Ports.Sum(p => p.ActivePolledChannelsCount);

    /// <summary>Tổng số kênh ghi (FC05..16) đang khai báo trên toàn bộ các cổng RS-485.</summary>
    public int TotalWriteChannelsCount => Ports.Sum(p => p.ActiveWriteChannelsCount);

    /// <summary>Chuỗi tóm tắt dung lượng kênh Đọc / Ghi toàn thiết bị.</summary>
    public string ChannelCapacitySummaryText => LocalizationService.Instance.IsVietnamese
        ? $"Đọc: {TotalReadChannelsCount}/{MaxTotalReadChannels} · Ghi: {TotalWriteChannelsCount}/{MaxTotalWriteChannels}"
        : $"Read: {TotalReadChannelsCount}/{MaxTotalReadChannels} · Write: {TotalWriteChannelsCount}/{MaxTotalWriteChannels}";

    /// <summary>Cho biết số lượng kênh Đọc hoặc Ghi đang vượt giới hạn phần cứng hay không.</summary>
    public bool HasChannelCapacityExceeded =>
        TotalReadChannelsCount > MaxTotalReadChannels || TotalWriteChannelsCount > MaxTotalWriteChannels;

    /// <summary>Cho phép thêm kênh Modbus Master mới khi cổng đang chọn ở chế độ Master và chưa chạm trần phần cứng.</summary>
    public bool CanAddMasterChannel =>
        SelectedPort != null &&
        SelectedPort.IsMasterMode &&
        (TotalReadChannelsCount < MaxTotalReadChannels || TotalWriteChannelsCount < MaxTotalWriteChannels);

    /// <summary>
    /// Thêm một kênh truyền Modbus Master mới vào cổng đang chọn (tự động chuyển sang FC06 nếu kênh Đọc đã đạt trần).
    /// </summary>
    [RelayCommand]
    public void AddMasterChannel()
    {
        if (!CanAddMasterChannel || SelectedPort == null) return;
        byte defaultFc = TotalReadChannelsCount < MaxTotalReadChannels ? (byte)3 : (byte)6;
        SelectedPort.AddMasterChannelWithFunctionCode(defaultFc);
        NotifyChannelCapacityChanged();
    }

    /// <summary>
    /// Xóa một kênh truyền Modbus Master khỏi cổng đang chọn.
    /// </summary>
    /// <param name="channel">Kênh Modbus Master cần xóa.</param>
    [RelayCommand]
    public void RemoveMasterChannel(ModbusMasterChannelItemViewModel? channel)
    {
        SelectedPort?.RemoveMasterChannel(channel);
    }

    [RelayCommand]
    public void ResetDefaults()
    {
        if (SelectedPort != null)
        {
            SelectedPort.Role = "Master";
            SelectedPort.SlaveId = 1;
            SelectedPort.BaudRate = SelectedPort.PortIndex == 1 ? 19200u : 9600u;
            SelectedPort.Parity = SelectedPort.PortIndex == 1 ? "Even" : "None";
            SelectedPort.StopBits = 1;
            SelectedPort.DataBits = 8;
            SelectedPort.ResponseTimeoutMs = 200;
            SelectedPort.InterFrameDelayMs = 20;
            SelectedPort.RetryCount = 1;
            SelectedPort.PortName = $"RS-485 #{SelectedPort.PortIndex + 1}";
            OnPropertyChanged(nameof(IsSlaveViewActive));
        }
    }
}
