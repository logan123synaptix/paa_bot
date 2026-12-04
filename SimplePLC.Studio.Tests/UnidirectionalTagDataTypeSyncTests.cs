using System.Linq;
using SimplePLC.Application.Enums;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD chuẩn hóa kiến trúc đồng bộ 1 chiều (TagCatalog -> Channel/Pin DataType),
/// đảm bảo TagModel là Single Source of Truth, không ghi đè ngược và không bị vòng lặp 2 chiều.
/// </summary>
public sealed class UnidirectionalTagDataTypeSyncTests
{
    private static TagCatalogViewModel CreateCatalog() => new TagCatalogViewModel();

    #region 1. ModbusMasterChannelItemViewModel

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    [InlineData((byte)5)]
    [InlineData((byte)15)]
    public void ModbusChannel_BitFcWithoutTargetTag_KeepsDataTypeNullAndDash(byte bitFc)
    {
        var catalog = CreateCatalog();
        var noneTag = catalog.AllTags.First(t => t.Kind == TagKind.None);
        var channel = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => catalog.AllTags,
            TargetTag = noneTag,
            FunctionCode = bitFc
        };

        Assert.Null(channel.DataType);
        Assert.Equal("—", channel.DataTypeText);
    }

    [Fact]
    public void ModbusChannel_SwitchBitFcToFc16WithoutTag_KeepsDataTypeNullAndPreservesNoneTag()
    {
        var catalog = CreateCatalog();
        var noneTag = catalog.AllTags.First(t => t.Kind == TagKind.None);
        var channel = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => catalog.AllTags,
            TargetTag = noneTag,
            FunctionCode = 15 // Write Coils
        };

        Assert.Null(channel.DataType);

        // Chuyển sang FC16 (Write Registers)
        channel.FunctionCode = 16;

        Assert.Null(channel.DataType);
        Assert.Equal("—", channel.DataTypeText);
        Assert.Same(noneTag, channel.TargetTag);
        Assert.Contains(channel.TagOptions, o => o.Tag.Kind == TagKind.VirtualRegister);
        Assert.DoesNotContain(channel.TagOptions, o => o.Tag.IsDigital);
    }

    [Fact]
    public void ModbusChannel_SelectTag_InfersDataTypeOneWay_AndToggleWidthDoesNotMutateTagCatalog()
    {
        var catalog = CreateCatalog();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Int32;

        var channel = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => catalog.AllTags,
            FunctionCode = 16,
            TargetTag = vreg0
        };

        Assert.Equal(ModbusDataType.Int16, channel.DataType);
        Assert.Equal("INT16", channel.DataTypeText);

        // Toggle độ rộng truyền thông INT16 <-> INT32
        channel.ToggleRegisterWidthCommand.Execute(null);
        Assert.Equal(ModbusDataType.Int32, channel.DataType);
        Assert.Equal("INT32", channel.DataTypeText);

        // Đổi DataType sang Real trên channel cũng KHÔNG được phép sửa TagCatalog.VREG0
        channel.DataType = ModbusDataType.Real;
        Assert.Equal(TagDataType.Int32, vreg0.DataType);
    }

    [Fact]
    public void ModbusChannel_WhenTagCatalogChangesDataType_ChannelAutoSyncsOneWay()
    {
        var catalog = CreateCatalog();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Int32;

        var channel = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => catalog.AllTags,
            FunctionCode = 3,
            TargetTag = vreg0
        };
        Assert.Equal(ModbusDataType.Int16, channel.DataType);

        // Đổi kiểu tại nguồn TagCatalog -> Channel tự cập nhật
        vreg0.DataType = TagDataType.Float32;
        Assert.Equal(ModbusDataType.Real, channel.DataType);
        Assert.Equal("REAL", channel.DataTypeText);

        // Đổi lại Int32 -> Channel tự cập nhật
        vreg0.DataType = TagDataType.Int32;
        Assert.Equal(ModbusDataType.Int16, channel.DataType);
    }

    [Fact]
    public void ModbusChannel_RefreshTagOptions_WhenTargetTagIsNone_DoesNotDropToNull()
    {
        var catalog = CreateCatalog();
        var noneTag = catalog.AllTags.First(t => t.Kind == TagKind.None);
        var channel = new ModbusMasterChannelItemViewModel
        {
            AvailableTagsProvider = () => catalog.AllTags,
            FunctionCode = 3,
            TargetTag = noneTag
        };

        // Mô phỏng WPF ComboBox đẩy null khi ItemsSource rebuild lúc đổi FC
        channel.FunctionCode = 16;
        channel.TargetTag = null;

        Assert.NotNull(channel.TargetTag);
        Assert.Equal(TagKind.None, channel.TargetTag!.Kind);
    }

    #endregion

    #region 2. ModbusPinBindingViewModel & Read/Write Dialogs

    [Fact]
    public void ModbusReadDialog_TagOptionsIndependentOfPinDataType_AndNoReverseMutation()
    {
        var catalog = CreateCatalog();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Float32;
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
        vreg1.DataType = TagDataType.Int32;

        var node = new ModbusReadNodeViewModel();
        var pin = new ModbusPinBindingViewModel
        {
            Label = "Temp",
            DataType = ModbusDataType.Int16,
            TargetTag = vreg1
        };
        node.Pins.Add(pin);

        var dialogVm = new ModbusReadConfigDialogViewModel(node, catalog);

        // VREG0 (Float32) vẫn phải xuất hiện trong TagOptions dù pin đang là Int16
        Assert.Contains(pin.TagOptions, o => o.Tag == vreg0);

        // Đổi DataType trên pin sang Real không được sửa ngược vreg1.DataType
        pin.DataType = ModbusDataType.Real;
        Assert.Equal(TagDataType.Int32, vreg1.DataType);
        Assert.Same(vreg1, pin.TargetTag);

        // Đổi FunctionCode sang ReadCoils khi không có Tag -> không giữ kẹt Bool khi quay lại Holding
        pin.TargetTag = null;
        dialogVm.FunctionCode = ModbusMasterFunctionCode.ReadCoils;
        Assert.Equal("—", pin.DataTypeText);
    }

    [Fact]
    public void ModbusWriteDialog_TagOptionsIndependentOfPinDataType_AndSyncsFromCatalog()
    {
        var catalog = CreateCatalog();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Float32;

        var node = new ModbusWriteNodeViewModel();
        var pin = new ModbusPinBindingViewModel
        {
            Label = "SetPt",
            DataType = ModbusDataType.Int16
        };
        node.Pins.Add(pin);

        _ = new ModbusWriteConfigDialogViewModel(node, catalog);

        // VREG0 (Float32) vẫn phải xuất hiện trong TagOptions
        Assert.Contains(pin.TagOptions, o => o.Tag == vreg0);

        // Chọn VREG0 -> pin tự suy diễn Real
        pin.TargetTag = vreg0;
        Assert.Equal(ModbusDataType.Real, pin.DataType);

        // Đổi VREG0 ở TagCatalog về Int32 -> pin tự cập nhật
        vreg0.DataType = TagDataType.Int32;
        Assert.Equal(ModbusDataType.Int16, pin.DataType);
    }

    [Fact]
    public void ModbusPinBinding_ToggleInt16Int32_NotifiesEndiannessAfterEndiannessOptions()
    {
        var catalog = CreateCatalog();
        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var pin = new ModbusPinBindingViewModel
        {
            Label = "In_1",
            TargetTag = ai0,
            DataType = ModbusDataType.Int32,
            Endianness = ModbusEndianness.BigEndian_ABCD
        };

        var propOrder = new System.Collections.Generic.List<string?>();
        pin.PropertyChanged += (_, e) => propOrder.Add(e.PropertyName);

        // Act: Toggle INT32 -> INT16
        pin.ToggleRegisterWidthCommand.Execute(null);

        Assert.Equal(ModbusDataType.Int16, pin.DataType);
        Assert.Equal(ModbusEndianness.BigEndian_ABCD, pin.Endianness);
        int idxOptions = propOrder.LastIndexOf(nameof(ModbusPinBindingViewModel.EndiannessOptions));
        int idxEndian = propOrder.LastIndexOf(nameof(ModbusPinBindingViewModel.Endianness));
        Assert.True(idxOptions >= 0);
        Assert.True(idxEndian > idxOptions, "Endianness must notify AFTER EndiannessOptions so WPF ComboBox re-selects SelectedValue.");
    }

    #endregion

    #region 3. MqttPinBindingViewModel

    [Fact]
    public void MqttPinBinding_NeverMutatesTagCatalog_AndAutoSyncsWhenCatalogChanges()
    {
        var catalog = CreateCatalog();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Int32;

        var pin = new MqttPinBindingViewModel("Setpoint", "sp", MqttDataType.Float)
        {
            TagListProvider = () => catalog.GetFilteredTagsByRole(TagAccessRole.WriteTarget, includeNone: true)
        };

        // Chọn VREG0 (Int32) khi pin đang có DataType = Float -> DataType phải theo VREG0 (Int32), KHÔNG sửa VREG0 thành Float32!
        pin.TargetTag = vreg0;
        Assert.Equal(TagDataType.Int32, vreg0.DataType);
        Assert.Equal(MqttDataType.Int32, pin.DataType);

        // Đổi pin.DataType sang Float hoặc Bool -> không sửa ngược vreg0.DataType và không xóa TargetTag
        pin.DataType = MqttDataType.Float;
        Assert.Equal(TagDataType.Int32, vreg0.DataType);
        Assert.Same(vreg0, pin.TargetTag);

        pin.DataType = MqttDataType.Bool;
        Assert.Same(vreg0, pin.TargetTag);

        // Đổi VREG0.DataType trong TagCatalog -> pin tự sync sang Float
        vreg0.DataType = TagDataType.Float32;
        Assert.Equal(MqttDataType.Float, pin.DataType);
    }

    #endregion

    #region 4. Canvas Input Node Wire Auto-Binding

    [Fact]
    public void CanvasInputWire_ToModbusWriteDirectPin_SyncsDataTypeOneWayWithoutCorruptingTag()
    {
        var catalog = CreateCatalog();
        var ruleTable = new RuleTableViewModel(catalog, _ => { });
        using var editor = new LogicEditorViewModel(catalog, ruleTable, uiDispatcher: a => a())
        {
            DebounceDelayMs = 0
        };
        editor.Nodes.Clear();

        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Float32;
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
        vreg1.DataType = TagDataType.Int32;

        var inputNode = new InputNodeViewModel(vreg0);
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters);
        var pin = new ModbusPinBindingViewModel { Label = "OutVal", DataType = ModbusDataType.Int16 };
        mbWrite.Pins.Add(pin);
        mbWrite.SyncConnectors();

        var pinConnector = mbWrite.InputConnectors.First(c => c.Title == "OutVal");
        editor.Nodes.Add(inputNode);
        editor.Nodes.Add(mbWrite);

        // Nối Input(VREG0 Float32) -> ModbusWrite pin: DataType tự chuyển Real, VREG0 vẫn là Float32
        editor.Connect(inputNode.OutputConnectors[0], pinConnector);
        Assert.Same(vreg0, pin.TargetTag);
        Assert.Equal(ModbusDataType.Real, pin.DataType);
        Assert.Equal(TagDataType.Float32, vreg0.DataType);

        // Đổi Input.Tag sang VREG1 (Int32) -> pin tự chuyển Int16
        inputNode.Tag = vreg1;
        Assert.Same(vreg1, pin.TargetTag);
        Assert.Equal(ModbusDataType.Int16, pin.DataType);

        // Đổi VREG1 trong TagCatalog sang Float32 -> pin tự sync Real
        vreg1.DataType = TagDataType.Float32;
        Assert.Equal(ModbusDataType.Real, pin.DataType);
    }

    #endregion
}
