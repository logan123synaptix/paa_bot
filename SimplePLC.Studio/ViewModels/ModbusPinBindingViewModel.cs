using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.Services.Modbus;

namespace SimplePLC.Studio.ViewModels;

/// <summary>
/// ViewModel đại diện cho cấu hình một chân ngõ ra động (Dynamic Pin) của khối MODBUS READ.
/// </summary>
public partial class ModbusPinBindingViewModel : ObservableObject
{
    private readonly ObservableCollection<TagOptionItem> _tagOptions = new();

    /// <summary>
    /// Danh sách các tùy chọn Tag trong Dropdown, có phân biệt nhãn liên kết với System Tab [🔗 ...] và nhãn xung đột [⛔ ...].
    /// </summary>
    public ReadOnlyObservableCollection<TagOptionItem> TagOptions { get; }

    public ModbusPinBindingViewModel()
    {
        TagOptions = new ReadOnlyObservableCollection<TagOptionItem>(_tagOptions);
    }

    /// <summary>
    /// Hàm cung cấp danh sách kênh đã khai báo trên cổng hiện tại ở System Tab để đối chiếu liên kết.
    /// </summary>
    public Func<IEnumerable<ModbusMasterChannelModel>>? SystemChannelsProvider { get; set; }

    /// <summary>
    /// Hàm cung cấp danh sách các chân Pin đồng cấp trong cùng khối để khóa chống chọn trùng Tag.
    /// </summary>
    public Func<IEnumerable<ModbusPinBindingViewModel>>? PeerPinsProvider { get; set; }

    /// <summary>
    /// True nếu chân Pin thuộc khối chỉ Đọc nguồn (MB_WRITE) — cho phép chọn trùng nhưng hiện cảnh báo [⚠ Pin] thay vì khóa cứng.
    /// False nếu chân Pin thuộc khối Ghi vào PLC (MB_READ) — khóa cứng [⛔ Pin] chống ghi đè.
    /// </summary>
    public bool IsReadSourceOnly { get; set; }

    /// <summary>
    /// Hàm cung cấp địa chỉ bắt đầu của khối (Wire Offset cơ sở) để đối chiếu địa chỉ chính xác.
    /// </summary>
    public Func<ushort>? BaseAddressProvider { get; set; }

    /// <summary>
    /// Hàm cung cấp mã hàm Modbus của khối để đối chiếu địa chỉ Modicon chính xác.
    /// </summary>
    public Func<byte>? FunctionCodeProvider { get; set; }

    /// <summary>
    /// Làm mới danh sách tùy chọn Tag với cơ chế Smart Tag Options (Kịch bản B).
    /// </summary>
    public void RefreshTagOptions()
    {
        var currentTags = AvailableTags.ToList();
        var sysChannels = SystemChannelsProvider?.Invoke()?.ToList() ?? new List<ModbusMasterChannelModel>();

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
                UpdateTagOptionStatus(opt, sysChannels);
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
                    UpdateTagOptionStatus(existingOpt, sysChannels);
                    _tagOptions.Add(existingOpt);
                }
                else
                {
                    var newOpt = new TagOptionItem(tag, true, tag.DisplayName);
                    UpdateTagOptionStatus(newOpt, sysChannels);
                    _tagOptions.Add(newOpt);
                }
            }
        }

        if ((TagListProvider != null || TagProvider != null) && TargetTag != null && TargetTag.Kind != SimplePLC.Domain.Enums.TagKind.None)
        {
            if (!currentTags.Any(t => t == TargetTag || (t.Kind == TargetTag.Kind && t.Index == TargetTag.Index)))
            {
                var noneTag = currentTags.FirstOrDefault(t => t.Kind == SimplePLC.Domain.Enums.TagKind.None);
                TargetTag = noneTag;
            }
        }
    }

    private void UpdateTagOptionStatus(TagOptionItem opt, List<ModbusMasterChannelModel> sysChannels)
    {
        opt.DisplayText = opt.Tag.DisplayName;
        if (opt.Tag.Kind == SimplePLC.Domain.Enums.TagKind.None || string.Equals(opt.Tag.Name, "NONE", StringComparison.OrdinalIgnoreCase))
        {
            opt.IsSelectable = true;
            opt.ConflictBadge = string.Empty;
            opt.ConflictTooltip = string.Empty;
            opt.LinkedBadge = string.Empty;
            return;
        }

        // Bước 1: Kiểm tra trùng Tag nội bộ trong cùng Block (Intra-Block Exclusion)
        var peerPins = PeerPinsProvider?.Invoke();
        if (peerPins != null)
        {
            var peer = peerPins.FirstOrDefault(p => !ReferenceEquals(p, this) && TagWriteOwnershipService.IsSameTag(p.TargetTag, opt.Tag));
            if (peer != null)
            {
                if (IsReadSourceOnly)
                {
                    opt.IsSelectable = true;
                    opt.ConflictBadge = $"[⚠ {peer.Label}]";
                    opt.ConflictTooltip = LocalizationService.Instance.IsVietnamese
                        ? $"Lưu ý: Tag này cũng đang được đọc ở chân '{peer.Label}' trong cùng khối."
                        : $"Note: This tag is also read by pin '{peer.Label}' in this block.";
                    opt.LinkedBadge = string.Empty;
                    return;
                }
                else
                {
                    opt.IsSelectable = false;
                    opt.ConflictBadge = $"[⛔ {peer.Label}]";
                    opt.ConflictTooltip = LocalizationService.Instance.IsVietnamese
                        ? $"Tag này đang được gán cho chân '{peer.Label}' trong cùng khối."
                        : $"This tag is already assigned to pin '{peer.Label}' in this block.";
                    opt.LinkedBadge = string.Empty;
                    return;
                }
            }
            else
            {
                opt.IsSelectable = true;
                opt.ConflictBadge = string.Empty;
                opt.ConflictTooltip = string.Empty;
            }
        }

        // Bước 2: Kiểm tra xem Tag có thuộc kênh đã khai báo trên CỔNG NÀY ở System Tab không
        var linkedChannel = sysChannels.FirstOrDefault(c =>
            string.Equals(c.TargetTagName, opt.Tag.Name, StringComparison.OrdinalIgnoreCase));

        if (linkedChannel != null)
        {
            // Đối chiếu xem địa chỉ Modbus của Pin này có khớp đúng với địa chỉ của kênh System Tab không
            ushort baseAddr = BaseAddressProvider?.Invoke() ?? 0;
            byte fc = FunctionCodeProvider?.Invoke() ?? 3;
            int myWireOffset = baseAddr + RegOffset;
            int myModiconAddr = ModbusChannelSyncService.ToModiconAddress(myWireOffset, fc);

            if (linkedChannel.Address == myModiconAddr)
            {
                opt.LinkedBadge = $"[🔗 Addr {linkedChannel.Address}]";
            }
            else
            {
                opt.LinkedBadge = string.Empty;
            }

            opt.IsSelectable = true;
            opt.ConflictBadge = string.Empty;
            opt.ConflictTooltip = string.Empty;
            return;
        }

        opt.LinkedBadge = string.Empty;

        // Bước 3: Kiểm tra xem Tag có bị chiếm bởi nguồn khác (MQTT Sub, Port khác) không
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
    [ObservableProperty]
    private string _id = Guid.NewGuid().ToString("N")[..8];

    [ObservableProperty]
    private string _label = "Val";

    private bool _isSyncingRegOffset;

    [ObservableProperty]
    private ushort _regOffset = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPinValidationError))]
    private bool _hasRegOffsetError;

    [ObservableProperty]
    private string _regOffsetErrorMessage = string.Empty;

    [ObservableProperty]
    private string _regOffsetText = "0";

    partial void OnRegOffsetChanged(ushort value)
    {
        if (_isSyncingRegOffset) return;
        _isSyncingRegOffset = true;
        try
        {
            string s = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (RegOffsetText != s) RegOffsetText = s;
            HasRegOffsetError = false;
            RegOffsetErrorMessage = string.Empty;
        }
        finally { _isSyncingRegOffset = false; }
    }

    partial void OnRegOffsetTextChanged(string value) => ValidateRegOffset(normalizeIfValid: false);

    [RelayCommand]
    public void CommitRegOffset() => ValidateRegOffset(normalizeIfValid: true);

    private void ValidateRegOffset(bool normalizeIfValid)
    {
        if (_isSyncingRegOffset) return;
        var res = NumericTextCommitHelper.ValidateBoundedUShort(RegOffsetText, RegOffset, 0, 65535);
        HasRegOffsetError = !res.IsValid;
        RegOffsetErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingRegOffset = true;
            try
            {
                RegOffset = res.Value;
                if (normalizeIfValid && RegOffsetText != res.DisplayText) RegOffsetText = res.DisplayText;
            }
            finally { _isSyncingRegOffset = false; }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvailableTags))]
    [NotifyPropertyChangedFor(nameof(IsEndiannessEnabled))]
    [NotifyPropertyChangedFor(nameof(DataTypeText))]
    [NotifyPropertyChangedFor(nameof(CanToggleRegisterWidth))]
    [NotifyPropertyChangedFor(nameof(DataTypeTooltip))]
    private ModbusDataType _dataType = ModbusDataType.Int16;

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
            return DataType switch
            {
                ModbusDataType.Bool => "BOOL",
                ModbusDataType.Real => "REAL",
                ModbusDataType.Int16 => "INT16",
                ModbusDataType.UInt16 => "UINT16",
                ModbusDataType.Int32 => "INT32",
                ModbusDataType.UInt32 => "UINT32",
                _ => "—"
            };
        }
    }

    /// <summary>
    /// Cho biết chân có thể nhấp để chuyển đổi độ rộng thanh ghi số nguyên (16-bit ↔ 32-bit) hay không.
    /// </summary>
    public bool CanToggleRegisterWidth => TargetTag != null 
        && TargetTag.Kind != SimplePLC.Domain.Enums.TagKind.None 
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

    /// <summary>
    /// Cho biết tùy chọn thứ tự byte (Endianness) có áp dụng cho kiểu dữ liệu này hay không (False cho BOOL).
    /// </summary>
    public bool IsEndiannessEnabled => DataType != ModbusDataType.Bool;

    /// <summary>
    /// Cho biết hệ số nhân (Multiplier / Scale) có áp dụng cho kiểu dữ liệu này hay không (False cho BOOL).
    /// </summary>
    public bool IsMultiplierEnabled => DataType != ModbusDataType.Bool;

    private static readonly IReadOnlyList<OptionItem<ModbusEndianness>> _boolEndiannessOptions =
        new List<OptionItem<ModbusEndianness>>
        {
            new(ModbusEndianness.BigEndian_ABCD, "— (N/A)")
        };

    private static readonly IReadOnlyList<OptionItem<ModbusEndianness>> _16BitEndiannessOptions =
        new List<OptionItem<ModbusEndianness>>
        {
            new(ModbusEndianness.BigEndian_ABCD, "Big-Endian (AB)"),
            new(ModbusEndianness.ByteSwap_BADC, "Byte-Swap (BA)")
        };

    private static readonly IReadOnlyList<OptionItem<ModbusEndianness>> _32BitEndiannessOptions =
        new List<OptionItem<ModbusEndianness>>
        {
            new(ModbusEndianness.BigEndian_ABCD, "Big-Endian (ABCD)"),
            new(ModbusEndianness.MidBig_CDAB, "Word-Swap (CDAB)"),
            new(ModbusEndianness.ByteSwap_BADC, "Byte-Swap (BADC)"),
            new(ModbusEndianness.LittleEndian_DCBA, "Little-Endian (DCBA)")
        };

    /// <summary>
    /// Danh sách tùy chọn Endianness tương thích theo kích thước dữ liệu (16-bit AB/BA, 32-bit ABCD/CDAB/BADC/DCBA, BOOL N/A).
    /// </summary>
    public IReadOnlyList<OptionItem<ModbusEndianness>> EndiannessOptions
    {
        get
        {
            if (DataType == ModbusDataType.Bool)
            {
                return _boolEndiannessOptions;
            }

            if (DataType is ModbusDataType.Int16 or ModbusDataType.UInt16)
            {
                return _16BitEndiannessOptions;
            }

            return _32BitEndiannessOptions;
        }
    }

    partial void OnDataTypeChanged(ModbusDataType value)
    {
        // Chuẩn hóa Endianness và Multiplier khi chuyển đổi giữa 16-bit, 32-bit và Bool TRƯỚC KHI thông báo EndiannessOptions
        if (value is ModbusDataType.Int16 or ModbusDataType.UInt16)
        {
            if (Endianness is ModbusEndianness.MidBig_CDAB or ModbusEndianness.LittleEndian_DCBA)
            {
                Endianness = ModbusEndianness.BigEndian_ABCD;
            }
        }
        else if (value == ModbusDataType.Bool)
        {
            Endianness = ModbusEndianness.BigEndian_ABCD;
            Multiplier = 1.0f;
        }

        OnPropertyChanged(nameof(AvailableTags));
        OnPropertyChanged(nameof(IsEndiannessEnabled));
        OnPropertyChanged(nameof(IsMultiplierEnabled));
        OnPropertyChanged(nameof(EndiannessOptions));
        OnPropertyChanged(nameof(Endianness));
        RefreshTagOptions();
    }

    [ObservableProperty]
    private ModbusEndianness _endianness = ModbusEndianness.BigEndian_ABCD;

    private bool _isSyncingMultiplier;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMultiplierWarning))]
    [NotifyPropertyChangedFor(nameof(MultiplierWarningText))]
    [NotifyPropertyChangedFor(nameof(MultiplierBorderBrush))]
    private float _multiplier = 1.0f;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPinValidationError))]
    [NotifyPropertyChangedFor(nameof(MultiplierBorderBrush))]
    private bool _hasMultiplierError;

    [ObservableProperty]
    private string _multiplierErrorMessage = string.Empty;

    [ObservableProperty]
    private string _multiplierText = "1";

    public bool HasPinValidationError => HasRegOffsetError || HasMultiplierError;

    partial void OnMultiplierChanged(float value)
    {
        if (_isSyncingMultiplier) return;
        _isSyncingMultiplier = true;
        try
        {
            string s = value.ToString("G", System.Globalization.CultureInfo.InvariantCulture);
            if (MultiplierText != s) MultiplierText = s;
            HasMultiplierError = false;
            MultiplierErrorMessage = string.Empty;
        }
        finally { _isSyncingMultiplier = false; }
    }

    partial void OnMultiplierTextChanged(string value) => ValidateMultiplier(normalizeIfValid: false);

    [RelayCommand]
    public void CommitMultiplier() => ValidateMultiplier(normalizeIfValid: true);

    private void ValidateMultiplier(bool normalizeIfValid)
    {
        if (_isSyncingMultiplier) return;
        var res = NumericTextCommitHelper.ValidateBoundedDouble(MultiplierText, Multiplier, -1e9, 1e9);
        HasMultiplierError = !res.IsValid;
        MultiplierErrorMessage = res.ErrorMessage;
        if (res.IsValid)
        {
            _isSyncingMultiplier = true;
            try
            {
                Multiplier = (float)res.Value;
                if (normalizeIfValid && MultiplierText != res.DisplayText) MultiplierText = res.DisplayText;
            }
            finally { _isSyncingMultiplier = false; }
        }
    }

    private TagModel? _subscribedTargetTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMultiplierWarning))]
    [NotifyPropertyChangedFor(nameof(MultiplierWarningText))]
    [NotifyPropertyChangedFor(nameof(MultiplierBorderBrush))]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    private TagModel? _targetTag;

    partial void OnTargetTagChanged(TagModel? value)
    {
        if (_subscribedTargetTag != null)
        {
            _subscribedTargetTag.PropertyChanged -= OnSubscribedTargetTagPropertyChanged;
            _subscribedTargetTag = null;
        }

        if (value != null && value.Kind != SimplePLC.Domain.Enums.TagKind.None)
        {
            _subscribedTargetTag = value;
            _subscribedTargetTag.PropertyChanged += OnSubscribedTargetTagPropertyChanged;
        }

        SyncDataTypeFromTargetTag(value);

        OnPropertyChanged(nameof(DataTypeText));
        OnPropertyChanged(nameof(CanToggleRegisterWidth));
        OnPropertyChanged(nameof(DataTypeTooltip));

        if (Connector != null)
        {
            Connector.Title = DisplayTitle;
            Connector.SetBilingualDescription(
                $"Giá trị đo '{Label}' lưu vào thanh ghi {value?.Name ?? "VREG"} (offset +{RegOffset}, {DataType}, x{Multiplier})",
                $"Measurement '{Label}' stored in register {value?.Name ?? "VREG"} (offset +{RegOffset}, {DataType}, x{Multiplier})");
        }

        // Tự động thông báo cho các Pin đồng cấp trong khối làm mới lại TagOptions (khóa hoặc mở khóa chọn trùng)
        var peerPins = PeerPinsProvider?.Invoke();
        if (peerPins != null)
        {
            foreach (var peer in peerPins)
            {
                if (!ReferenceEquals(peer, this))
                {
                    peer.RefreshTagOptions();
                }
            }
        }
    }

    private void OnSubscribedTargetTagPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TagModel.DataType) or nameof(TagModel.Kind))
        {
            SyncDataTypeFromTargetTag(TargetTag);
        }
    }

    private void SyncDataTypeFromTargetTag(TagModel? value)
    {
        if (value == null || value.Kind == SimplePLC.Domain.Enums.TagKind.None)
        {
            return;
        }

        // Kiểm tra xem Tag có thuộc kênh đã khai báo trên System Tab không để tự động điền (Autofill)
        var sysChannels = SystemChannelsProvider?.Invoke();
        var linked = sysChannels?.FirstOrDefault(c => string.Equals(c.TargetTagName, value.Name, StringComparison.OrdinalIgnoreCase));
        if (linked != null)
        {
            DataType = linked.DataType;
            Endianness = linked.Endianness;
            Multiplier = (float)(linked.Scale == 0 ? 1.0 : linked.Scale);
            return;
        }

        if (value.IsDigital || value.DataType == SimplePLC.Domain.Enums.TagDataType.Boolean)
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
    /// Hàm ủy quyền cung cấp danh sách Tag theo vai trò và mã hàm (Function Code) theo Strategy Pattern (độc lập DataType của Pin).
    /// </summary>
    public Func<IEnumerable<TagModel>>? TagListProvider { get; set; }

    /// <summary>
    /// Hàm ủy quyền cung cấp danh sách Tag tương thích dựa trên kiểu dữ liệu Modbus (hỗ trợ tương thích ngược).
    /// </summary>
    public Func<ModbusDataType, IEnumerable<TagModel>>? TagProvider { get; set; }

    /// <summary>
    /// Danh sách các Tag tương thích với ngữ cảnh cấu hình của Pin.
    /// Ưu tiên TagListProvider (độc lập DataType của Pin) trước khi fallback sang TagProvider(DataType).
    /// </summary>
    public IEnumerable<TagModel> AvailableTags =>
        TagListProvider != null
            ? TagListProvider()
            : (TagProvider != null
                ? TagProvider(DataType)
                : System.Linq.Enumerable.Empty<TagModel>());

    public string DisplayTitle => Label;

    public bool HasMultiplierWarning =>
        TargetTag != null &&
        TargetTag.DataType == SimplePLC.Domain.Enums.TagDataType.Int32 &&
        Math.Abs(Multiplier - Math.Round(Multiplier)) > 1e-5;

    public string MultiplierBorderBrush => HasMultiplierError ? "#B91C1C" : (HasMultiplierWarning ? "#C05621" : "#E2E8F0");

    public string? MultiplierWarningText => HasMultiplierWarning
        ? (Services.LocalizationService.Instance.IsVietnamese
            ? "⚠ Multiplier số lẻ sẽ làm tròn giá trị thành số nguyên trên tag INT32. Khuyến nghị đặt Multiplier = 1."
            : "⚠ Fractional multiplier will round to integer on INT32 tag. Recommended: Multiplier = 1.")
        : null;

    [ObservableProperty]
    private double _currentValue = 0.0;

    /// <summary>
    /// Tham chiếu tới Connector trên Canvas để cập nhật nhãn khi đổi tên.
    /// </summary>
    public ConnectorViewModel? Connector { get; set; }

    /// <summary>
    /// Cho biết chân này trên Logic Graph đang được nối dây hay không.
    /// </summary>
    public bool IsWiredFromCanvas => Connector?.IsConnected == true;

    /// <summary>
    /// Cho phép chỉnh sửa Tag / xóa chân khi chưa bị khóa bởi dây nối trên Logic Graph.
    /// </summary>
    public bool CanDelete => !IsWiredFromCanvas;

    /// <summary>
    /// Cập nhật lại trạng thái khóa UI theo dây nối trên Logic Graph.
    /// </summary>
    public void RefreshWiredState()
    {
        OnPropertyChanged(nameof(IsWiredFromCanvas));
        OnPropertyChanged(nameof(CanDelete));
    }

    partial void OnLabelChanged(string? oldValue, string newValue)
    {
        if (Connector != null)
        {
            Connector.Title = DisplayTitle;
        }
    }

    public ModbusMasterPinBindingDto ToDto() => new()
    {
        Id = Id,
        Label = Label,
        RegOffset = RegOffset,
        DataType = DataType,
        Endianness = Endianness,
        Multiplier = Multiplier,
        TargetTagIndex = (TargetTag != null && TargetTag.Index < 65535 && !string.Equals(TargetTag.Name, "NONE", StringComparison.OrdinalIgnoreCase)) ? (ushort?)TargetTag.Index : null
    };

    public static ModbusPinBindingViewModel FromDto(ModbusMasterPinBindingDto dto) => new()
    {
        Id = string.IsNullOrWhiteSpace(dto.Id) ? Guid.NewGuid().ToString("N")[..8] : dto.Id,
        Label = string.IsNullOrWhiteSpace(dto.Label) ? "Val" : dto.Label,
        RegOffset = dto.RegOffset,
        DataType = dto.DataType,
        Endianness = dto.Endianness,
        Multiplier = dto.Multiplier == 0.0f ? 1.0f : dto.Multiplier
    };
}
