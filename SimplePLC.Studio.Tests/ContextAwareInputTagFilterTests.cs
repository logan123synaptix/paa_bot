using System.Linq;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD cho cơ chế lọc ngữ cảnh theo phép giao trên Input.DataSourceTag
/// và phân biệt ReadSource (MB_WRITE: cảnh báo [⚠ Pin], IsSelectable=true) vs WriteTarget (MB_READ: khóa cứng [⛔ Pin]).
/// </summary>
public sealed class ContextAwareInputTagFilterTests
{
    private static (TagCatalogViewModel Catalog, LogicEditorViewModel Editor) CreateEditor()
    {
        var catalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(catalog, _ => { });
        var editor = new LogicEditorViewModel(catalog, ruleTable, uiDispatcher: a => a())
        {
            DebounceDelayMs = 0
        };
        editor.Nodes.Clear();
        return (catalog, editor);
    }

    [Fact]
    public void ModbusWriteDialog_PeerPinDuplicateTag_RemainsSelectableWithWarningBadge_AndDoesNotDropToNone()
    {
        var (catalog, _) = CreateEditor();
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");

        var node = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        var pin1 = new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg1 };
        var pin2 = new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg1 };
        node.Pins.Add(pin1);
        node.Pins.Add(pin2);

        _ = new ModbusWriteConfigDialogViewModel(node, catalog);

        Assert.Same(vreg1, pin1.TargetTag);
        var vreg1Opt = pin1.TagOptions.FirstOrDefault(o => o.Tag == vreg1);
        Assert.NotNull(vreg1Opt);
        Assert.True(vreg1Opt!.IsSelectable);
        Assert.Equal("[⚠ In_2]", vreg1Opt.ConflictBadge);
    }

    [Fact]
    public void ModbusReadDialog_PeerPinDuplicateTag_RemainsBlockedWithStopBadge()
    {
        var (catalog, _) = CreateEditor();
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");

        var node = new ModbusReadNodeViewModel();
        var pin1 = new ModbusPinBindingViewModel { Label = "Ch1" };
        var pin2 = new ModbusPinBindingViewModel { Label = "Ch2", TargetTag = vreg1 };
        node.Pins.Add(pin1);
        node.Pins.Add(pin2);

        _ = new ModbusReadConfigDialogViewModel(node, catalog);

        var vreg1Opt = pin1.TagOptions.FirstOrDefault(o => o.Tag == vreg1);
        Assert.NotNull(vreg1Opt);
        Assert.False(vreg1Opt!.IsSelectable);
        Assert.Equal("[⛔ Ch2]", vreg1Opt.ConflictBadge);
    }

    [Fact]
    public void InputNode_WiredToModbusWriteFc16_FiltersDataSourceTagsToRegistersOnly()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            var pin = new ModbusPinBindingViewModel { Label = "In_1" };
            mbWrite.Pins.Add(pin);
            mbWrite.SyncConnectors();

            var input = new InputNodeViewModel();
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(input);
            editor.Connect(input.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));

            editor.SelectedNode = input;

            Assert.NotEmpty(editor.SelectedInputTagOptions);
            Assert.All(editor.SelectedInputTagOptions.Where(o => o.Tag.Kind != TagKind.None),
                o => Assert.False(o.Tag.IsDigital || o.Tag.DataType == TagDataType.Boolean));
            Assert.Contains(editor.SelectedInputTagOptions, o => o.Tag.Kind == TagKind.VirtualRegister);
            Assert.False(editor.HasSelectedInputWireConflict);
        }
    }

    [Fact]
    public void InputNode_WiredToModbusWriteFc15OrGuard_FiltersDataSourceTagsToBoolOnly()
    {
        var (_, editor) = CreateEditor();
        using (editor)
        {
            var guard = new GuardNodeViewModel();
            var input = new InputNodeViewModel();
            editor.Nodes.Add(guard);
            editor.Nodes.Add(input);
            editor.Connect(input.OutputConnectors[0], guard.InputConnectors[0]);

            editor.SelectedNode = input;

            Assert.NotEmpty(editor.SelectedInputTagOptions);
            Assert.All(editor.SelectedInputTagOptions.Where(o => o.Tag.Kind != TagKind.None),
                o => Assert.True(o.Tag.IsDigital || o.Tag.DataType == TagDataType.Boolean));
            Assert.DoesNotContain(editor.SelectedInputTagOptions, o => o.Tag.Kind == TagKind.VirtualRegister);
            Assert.False(editor.HasSelectedInputWireConflict);
        }
    }

    [Fact]
    public void InputNode_FanOutToComparatorAndModbusWriteFc16_IntersectsToRegistersOnly()
    {
        var (_, editor) = CreateEditor();
        using (editor)
        {
            var cmp = new ComparatorNodeViewModel();
            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1" });
            mbWrite.SyncConnectors();

            var input = new InputNodeViewModel();
            editor.Nodes.Add(cmp);
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(input);

            editor.Connect(input.OutputConnectors[0], cmp.InputConnectors[0]);
            editor.Connect(input.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));

            editor.SelectedNode = input;

            Assert.All(editor.SelectedInputTagOptions.Where(o => o.Tag.Kind != TagKind.None),
                o => Assert.False(o.Tag.IsDigital || o.Tag.DataType == TagDataType.Boolean));
            Assert.False(editor.HasSelectedInputWireConflict);
        }
    }

    [Fact]
    public void InputNode_FanOutToConflictingFc15AndFc16_SetsWireConflictWarning()
    {
        var (_, editor) = CreateEditor();
        using (editor)
        {
            var mbCoil = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleCoils
            };
            mbCoil.Pins.Add(new ModbusPinBindingViewModel { Label = "C1" });
            mbCoil.SyncConnectors();

            var mbReg = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            mbReg.Pins.Add(new ModbusPinBindingViewModel { Label = "R1" });
            mbReg.SyncConnectors();

            var input = new InputNodeViewModel();
            editor.Nodes.Add(mbCoil);
            editor.Nodes.Add(mbReg);
            editor.Nodes.Add(input);

            editor.Connect(input.OutputConnectors[0], mbCoil.InputConnectors.First(c => c.Title == "C1"));
            editor.Connect(input.OutputConnectors[0], mbReg.InputConnectors.First(c => c.Title == "R1"));

            editor.SelectedNode = input;

            Assert.True(editor.HasSelectedInputWireConflict);
            Assert.False(string.IsNullOrWhiteSpace(editor.SelectedInputWireConflictText));
        }
    }

    [Fact]
    public void InputNode_WiredToModbusWriteIn1WhileIn2UsesVreg1_ShowsWarningBadgeOnVreg1()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            var pin1 = new ModbusPinBindingViewModel { Label = "In_1" };
            var pin2 = new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg1 };
            mbWrite.Pins.Add(pin1);
            mbWrite.Pins.Add(pin2);
            mbWrite.SyncConnectors();

            var input = new InputNodeViewModel();
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(input);
            editor.Connect(input.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));

            editor.SelectedNode = input;

        var vreg1Opt = editor.SelectedInputTagOptions.FirstOrDefault(o => o.Tag == vreg1);
        Assert.NotNull(vreg1Opt);
        Assert.True(vreg1Opt!.IsSelectable);
        Assert.Equal("[⚠ In_2]", vreg1Opt.ConflictBadge);
        }
    }

    [Fact]
    public void SelectedInputTag_DuringOptionsRefresh_IgnoresWpfTransientNullAndPreservesTag()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            var pin = new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg0 };
            mbWrite.Pins.Add(pin);
            mbWrite.SyncConnectors();

            var input = new InputNodeViewModel();
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(input);
            editor.SelectedNode = input;

            // Mô phỏng WPF ComboBox đẩy null khi _selectedInputTagOptions bị Reset lúc Connect
            editor.SelectedInputTagOptions.GetType();
            ((System.Collections.Specialized.INotifyCollectionChanged)editor.SelectedInputTagOptions).CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    editor.SelectedInputTag = null;
                }
            };

            editor.Connect(input.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));

            Assert.Same(vreg0, input.Tag);
            Assert.Same(vreg0, editor.SelectedInputTag);
            Assert.Same(vreg0, pin.TargetTag);
        }
    }

    [Fact]
    public void InputNode_WithVreg0WiredToBoolTrig_StillIncludesVreg0InOptionsAndShowsTypeWarning()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters,
                TriggerMode = ModbusWriteTriggerMode.OnTriggerRisingEdge
            };
            mbWrite.SyncConnectors();

            var input = new InputNodeViewModel(vreg0);
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(input);
            editor.Connect(input.OutputConnectors[0], mbWrite.TrigConnector);

            editor.SelectedNode = input;

            Assert.Same(vreg0, editor.SelectedInputTag);
            Assert.Contains(editor.SelectedInputTagOptions, o => o.Tag == vreg0);
            Assert.True(editor.HasSelectedInputWireConflict);
        }
    }

    [Fact]
    public void RefreshSelectedInputTagOptions_SwitchingBetweenSameContextInputs_DoesNotEmitCollectionReset()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");

            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg0 });
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg1 });
            mbWrite.SyncConnectors();

            var in1 = new InputNodeViewModel(vreg0);
            var in2 = new InputNodeViewModel(vreg1);
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(in1);
            editor.Nodes.Add(in2);

            editor.Connect(in1.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));
            editor.Connect(in2.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_2"));

            editor.SelectedNode = in1;
            Assert.Same(vreg0, editor.SelectedInputTagOption?.Tag);

            int resetCount = 0;
            ((System.Collections.Specialized.INotifyCollectionChanged)editor.SelectedInputTagOptions).CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    resetCount++;
                }
            };

            // Act: Chuyển sang Input #2 cùng ngữ cảnh FC16 -> KHÔNG được Reset collection
            editor.SelectedNode = in2;

            Assert.Equal(0, resetCount);
            Assert.Same(vreg1, editor.SelectedInputTagOption?.Tag);
        }
    }

    [Fact]
    public void RefreshSelectedInputTagOptions_SwitchingNullToInputToModbusToInput_AlwaysResolvesSelectedInputTagOption()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");

            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg0 });
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg1 });
            mbWrite.SyncConnectors();

            var in1 = new InputNodeViewModel(vreg0);
            var in2 = new InputNodeViewModel(vreg1);
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(in1);
            editor.Nodes.Add(in2);

            editor.Connect(in1.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));
            editor.Connect(in2.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_2"));

            // Chuỗi thao tác thực tế: null -> in1 -> mbWrite -> in2
            editor.SelectedNode = null;
            Assert.Null(editor.SelectedInputTagOption);

            editor.SelectedNode = in1;
            Assert.Same(vreg0, editor.SelectedInputTagOption?.Tag);

            editor.SelectedNode = mbWrite;
            Assert.Null(editor.SelectedInputTagOption);

            editor.SelectedNode = in2;
            Assert.Same(vreg1, editor.SelectedInputTagOption?.Tag);
        }
    }

    [Fact]
    public void SelectedInputTagOption_SetUpdatesInputTagAndDownstreamModbusWritePin()
    {
        var (catalog, editor) = CreateEditor();
        using (editor)
        {
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");
            var vreg2 = catalog.AllTags.First(t => t.Name == "VREG2");

            var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
            {
                FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
            };
            var pin = new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg0 };
            mbWrite.Pins.Add(pin);
            mbWrite.SyncConnectors();

            var in1 = new InputNodeViewModel(vreg0);
            editor.Nodes.Add(mbWrite);
            editor.Nodes.Add(in1);
            editor.Connect(in1.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));

            editor.SelectedNode = in1;
            var optVreg2 = editor.SelectedInputTagOptions.First(o => o.Tag == vreg2);

            // Act
            editor.SelectedInputTagOption = optVreg2;

            Assert.Same(vreg2, in1.Tag);
            Assert.Same(vreg2, pin.TargetTag);
        }
    }
}
