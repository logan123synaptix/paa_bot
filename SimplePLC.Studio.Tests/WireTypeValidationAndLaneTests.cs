using System.Linq;
using System.Windows;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD cho đồng bộ Type-Checking (UI Filter – CompleteConnection – RuleCompiler),
/// bổ sung bộ lọc Timer/Counter/Action/DirectWrite, tách làn dây nối (LaneOffset) và Highlight/HasError.
/// </summary>
public sealed class WireTypeValidationAndLaneTests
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
    public void InputPinTypeContract_TimerCounterActionAndDirectWrite_ReturnExpectedRequirements()
    {
        var timer = new TimerNodeViewModel();
        var counter = new CounterNodeViewModel();
        var action = new ActionNodeViewModel();
        var dwPwm = new DirectWriteNodeViewModel { Mode = DirectWriteMode.PwmDuty };
        var dwDo = new DirectWriteNodeViewModel { Mode = DirectWriteMode.DigitalOutput };

        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(timer.InputConnectors.First()));
        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(counter.InputConnectors.First()));
        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(action.InputConnectors.First()));
        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(dwPwm.TrigConnector));
        Assert.Equal(PinTypeRequirement.RegisterOnly, InputPinTypeContract.GetRequirement(dwPwm.ChannelConnector));
        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(dwDo.ChannelConnector));
    }

    [Fact]
    public void RefreshSelectedInputTagOptions_ConnectedToTimerAndCounter_FiltersOutRegisters()
    {
        var (_, editor) = CreateEditor();
        var input = new InputNodeViewModel();
        var timer = new TimerNodeViewModel();
        var counter = new CounterNodeViewModel();
        editor.Nodes.Add(input);
        editor.Nodes.Add(timer);
        editor.Nodes.Add(counter);

        editor.Connect(input.OutputConnectors.First(), timer.InputConnectors.First());
        editor.SelectedNode = input;

        Assert.NotEmpty(editor.SelectedInputTagOptions);
        Assert.All(editor.SelectedInputTagOptions, opt =>
            Assert.True(opt.Tag.IsDigital || opt.Tag.DataType == TagDataType.Boolean));

        editor.Connect(input.OutputConnectors.First(), counter.InputConnectors.First());
        editor.RefreshSelectedInputTagOptions();

        Assert.All(editor.SelectedInputTagOptions, opt =>
            Assert.True(opt.Tag.IsDigital || opt.Tag.DataType == TagDataType.Boolean));
    }

    [Fact]
    public void CompleteConnection_IncompatibleAssignedTagToTrig_IsBlocked()
    {
        var (catalog, editor) = CreateEditor();
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
        var input = new InputNodeViewModel { Tag = vreg1 };
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbWrite);

        editor.CompleteConnection((input.OutputConnectors.First(), mbWrite.TrigConnector));

        Assert.Empty(editor.Connections);
    }

    [Fact]
    public void CompleteConnection_UnassignedTagToTrig_IsAllowed()
    {
        var (_, editor) = CreateEditor();
        var input = new InputNodeViewModel();
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbWrite);

        editor.CompleteConnection((input.OutputConnectors.First(), mbWrite.TrigConnector));

        Assert.Single(editor.Connections);
    }

    [Fact]
    public void RuleCompiler_RegisterWiredToModbusWriteTrig_EmitsErrorAndBlocksValid()
    {
        var (catalog, editor) = CreateEditor();
        var vreg4 = catalog.AllTags.First(t => t.Name == "VREG4");
        var input = new InputNodeViewModel { Tag = vreg4 };
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbWrite);
        editor.Connect(input.OutputConnectors.First(), mbWrite.TrigConnector);

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
        Assert.True(mbWrite.TrigConnector.HasError);
        Assert.True(editor.Connections.First().HasError);
    }

    [Fact]
    public void RuleCompiler_BoolWiredToModbusWriteFc16DataPin_EmitsErrorAndBlocksValid()
    {
        var (catalog, editor) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var input = new InputNodeViewModel { Tag = di0 };
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1" });
        mbWrite.SyncConnectors();
        var in1Conn = mbWrite.InputConnectors.First(c => c.Title == "In_1");
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbWrite);
        editor.Connect(input.OutputConnectors.First(), in1Conn);

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
        Assert.True(in1Conn.HasError);
    }

    [Fact]
    public void RuleCompiler_InputWiredToBothBoolAndRegister_EmitsConflictError()
    {
        var (_, editor) = CreateEditor();
        var input = new InputNodeViewModel();
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1" });
        mbWrite.SyncConnectors();
        var in1Conn = mbWrite.InputConnectors.First(c => c.Title == "In_1");
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbWrite);
        editor.Connect(input.OutputConnectors.First(), mbWrite.TrigConnector);
        editor.Connect(input.OutputConnectors.First(), in1Conn);

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.True(input.HasError);
    }

    [Fact]
    public void ParallelConnectionsToSameTarget_ReceiveDistinctLaneOffsets_AndHighlightOnSelectedNode()
    {
        var (catalog, editor) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
        var vreg2 = catalog.AllTags.First(t => t.Name == "VREG2");

        var in0 = new InputNodeViewModel { Tag = di0, Location = new Point(100, 100) };
        var in1 = new InputNodeViewModel { Tag = vreg1, Location = new Point(100, 200) };
        var in2 = new InputNodeViewModel { Tag = vreg2, Location = new Point(100, 300) };
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters,
            Location = new Point(500, 150)
        };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1" });
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_2" });
        mbWrite.SyncConnectors();
        editor.Nodes.Add(in0);
        editor.Nodes.Add(in1);
        editor.Nodes.Add(in2);
        editor.Nodes.Add(mbWrite);

        editor.Connect(in0.OutputConnectors.First(), mbWrite.TrigConnector);
        editor.Connect(in1.OutputConnectors.First(), mbWrite.InputConnectors.First(c => c.Title == "In_1"));
        editor.Connect(in2.OutputConnectors.First(), mbWrite.InputConnectors.First(c => c.Title == "In_2"));

        Assert.Equal(3, editor.Connections.Count);
        Assert.Equal(3, editor.Connections.Select(c => c.LaneOffset).Distinct().Count());

        editor.SelectedNode = in1;
        Assert.False(editor.Connections[0].IsHighlighted);
        Assert.True(editor.Connections[1].IsHighlighted);
        Assert.False(editor.Connections[2].IsHighlighted);
    }

    [Fact]
    public void ImportSystemChannels_AndApply_RebindsConnectorsAndSyncsUpstreamInputTags()
    {
        var (catalog, editor) = CreateEditor();
        var vreg6 = catalog.AllTags.First(t => t.Name == "VREG6");
        var vreg7 = catalog.AllTags.First(t => t.Name == "VREG7");

        var in1 = new InputNodeViewModel { Tag = vreg7 };
        var in2 = new InputNodeViewModel { Tag = vreg6 };
        var in3 = new InputNodeViewModel();
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            PortIndex = 0,
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg7 });
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg6 });
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_3" });
        mbWrite.SyncConnectors();

        editor.Nodes.Add(in1);
        editor.Nodes.Add(in2);
        editor.Nodes.Add(in3);
        editor.Nodes.Add(mbWrite);

        editor.Connect(in1.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_1"));
        editor.Connect(in2.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_2"));
        editor.Connect(in3.OutputConnectors[0], mbWrite.InputConnectors.First(c => c.Title == "In_3"));

        var port = new ModbusPortConfigModel { PortIndex = 0, Enabled = true };
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 16, Address = 40001, TargetTagName = "VREG0" });
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 16, Address = 40002, TargetTagName = "VREG1" });
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 16, Address = 40003, TargetTagName = "VREG2" });

        var dlgVm = new ModbusWriteConfigDialogViewModel(mbWrite, catalog, new[] { port });
        dlgVm.ImportSystemChannels();
        dlgVm.Apply();

        editor.SyncIncomingWiresFromModbusWrite(mbWrite);

        Assert.All(editor.Connections, c => Assert.Contains(c.Target, mbWrite.InputConnectors));
        Assert.Equal("VREG0", in1.Tag?.Name);
        Assert.Equal("VREG1", in2.Tag?.Name);
        Assert.Equal("VREG2", in3.Tag?.Name);
    }

    [Fact]
    public void InputPinTypeContract_ModbusReadTrig_RequiresBoolOnly()
    {
        var mbRead = new ModbusReadNodeViewModel
        {
            ReadMode = ModbusReadMode.OnTriggerRisingEdge
        };
        Assert.Equal(PinTypeRequirement.BoolOnly, InputPinTypeContract.GetRequirement(mbRead.TrigConnector));
    }

    [Fact]
    public void CompleteConnection_And_RuleCompiler_RegisterWiredToModbusReadTrig_IsBlockedAndEmitsError()
    {
        var (catalog, editor) = CreateEditor();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");

        var input = new InputNodeViewModel { Tag = vreg0 };
        var mbRead = new ModbusReadNodeViewModel
        {
            ReadMode = ModbusReadMode.OnTriggerRisingEdge
        };
        editor.Nodes.Add(input);
        editor.Nodes.Add(mbRead);

        // 1. UI connection guard blocks connecting Register Input to MB_READ.Trig
        editor.CompleteConnection((input.OutputConnectors.First(), mbRead.TrigConnector));
        Assert.Empty(editor.Connections);

        // 2. Even if forced into graph, RuleCompiler emits type-mismatch error
        editor.Connect(input.OutputConnectors.First(), mbRead.TrigConnector);
        editor.CompileNow();
        Assert.Equal(CompileState.Invalid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error && d.NodeId == mbRead.Id);
    }
}
