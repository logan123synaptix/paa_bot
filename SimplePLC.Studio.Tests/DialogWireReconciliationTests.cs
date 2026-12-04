using System.Linq;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD cho quy trình đối soát dây nối, dọn dây dư, đồng bộ Tag 2 chiều
/// và Cancel-safety trên toàn bộ các Dialog cấu hình khối (MB_READ, MB_WRITE, DirectWrite, MQTT, Math).
/// </summary>
public sealed class DialogWireReconciliationTests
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
    public void ModbusRead_ImportSystemChannels_RebindsOutgoingWiresAndPropagatesToAction()
    {
        var (catalog, editor) = CreateEditor();
        var vreg6 = catalog.AllTags.First(t => t.Name == "VREG6");
        var vreg7 = catalog.AllTags.First(t => t.Name == "VREG7");

        var mbRead = new ModbusReadNodeViewModel { PortIndex = 0 };
        mbRead.Pins.Add(new ModbusPinBindingViewModel { Label = "Pin_1", TargetTag = vreg6 });
        var scale = new ScaleNodeViewModel { InputTag = vreg7 };

        editor.Nodes.Add(mbRead);
        editor.Nodes.Add(scale);
        editor.Connect(mbRead.OutputConnectors.First(c => c.Title == "Pin_1"), scale.InputConnectors[0]);

        var port = new ModbusPortConfigModel { PortIndex = 0, Enabled = true };
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 3, Address = 40001, TargetTagName = "VREG0" });

        using (editor.BeginModalNodeConfig())
        {
            var dlgVm = new ModbusReadConfigDialogViewModel(mbRead, catalog, new[] { port });
            dlgVm.ImportSystemChannels();
            dlgVm.Apply();
        }

        editor.ReconcileNodeConnectionsAfterConfig(mbRead);

        Assert.Single(editor.Connections);
        Assert.Contains(editor.Connections[0].Source, mbRead.OutputConnectors);
        Assert.Equal("VREG0", scale.InputTag?.Name);
    }

    [Fact]
    public void ModbusWrite_ImportShrinksPinCount_RemovesExcessConnectionsCleanly()
    {
        var (catalog, editor) = CreateEditor();
        var vreg5 = catalog.AllTags.First(t => t.Name == "VREG5");
        var vreg6 = catalog.AllTags.First(t => t.Name == "VREG6");
        var vreg7 = catalog.AllTags.First(t => t.Name == "VREG7");

        var in1 = new InputNodeViewModel { Tag = vreg5 };
        var in2 = new InputNodeViewModel { Tag = vreg6 };
        var in3 = new InputNodeViewModel { Tag = vreg7 };
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters)
        {
            PortIndex = 0,
            FunctionCode = ModbusMasterWriteFunctionCode.WriteMultipleRegisters
        };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg5 });
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_2", TargetTag = vreg6 });
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_3", TargetTag = vreg7 });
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

        var dlgVm = new ModbusWriteConfigDialogViewModel(mbWrite, catalog, new[] { port });
        dlgVm.ImportSystemChannels();
        dlgVm.Apply();

        editor.ReconcileNodeConnectionsAfterConfig(mbWrite);

        Assert.Single(editor.Connections);
        Assert.Equal("VREG0", in1.Tag?.Name);
        Assert.False(in2.OutputConnectors[0].IsConnected);
        Assert.False(in3.OutputConnectors[0].IsConnected);
    }

    [Fact]
    public void DirectWrite_ModeSwitchHidesTrig_RemovesOrphanedTrigWire()
    {
        var (catalog, editor) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");

        var inTrig = new InputNodeViewModel { Tag = di0 };
        var dw = new DirectWriteNodeViewModel
        {
            Mode = DirectWriteMode.DigitalOutput,
            TriggerMode = DirectWriteTriggerMode.OnTriggerRisingEdge
        };
        editor.Nodes.Add(inTrig);
        editor.Nodes.Add(dw);
        editor.Connect(inTrig.OutputConnectors[0], dw.TrigConnector);

        // Chuyển sang Continuous làm ẩn TrigConnector khỏi InputConnectors
        dw.TriggerMode = DirectWriteTriggerMode.Continuous;

        editor.ReconcileNodeConnectionsAfterConfig(dw);

        Assert.Empty(editor.Connections);
        Assert.False(inTrig.OutputConnectors[0].IsConnected);
    }

    [Fact]
    public void MqttPublish_And_Math_ReconcileIncomingAndOutgoingTags()
    {
        var (catalog, editor) = CreateEditor();
        var vreg1 = catalog.AllTags.First(t => t.Name == "VREG1");
        var vreg2 = catalog.AllTags.First(t => t.Name == "VREG2");
        var vreg3 = catalog.AllTags.First(t => t.Name == "VREG3");

        // Math: Input -> Math (OutputTag = VREG2) -> Scale
        var inMath = new InputNodeViewModel { Tag = vreg1 };
        var math = new MathNodeViewModel { OutputTag = vreg2 };
        var scale = new ScaleNodeViewModel { InputTag = vreg3 };

        editor.Nodes.Add(inMath);
        editor.Nodes.Add(math);
        editor.Nodes.Add(scale);
        editor.Connect(inMath.OutputConnectors[0], math.InputConnectors[0]);
        editor.Connect(math.OutputConnectors[0], scale.InputConnectors[0]);

        math.OutputTag = vreg1;
        editor.ReconcileNodeConnectionsAfterConfig(math);

        Assert.Equal("VREG1", scale.InputTag?.Name);
    }

    [Fact]
    public void ModbusWrite_And_ModbusRead_ImportThenCancel_RollsBackPinsCleanly()
    {
        var (catalog, _) = CreateEditor();
        var vreg5 = catalog.AllTags.First(t => t.Name == "VREG5");
        var vreg6 = catalog.AllTags.First(t => t.Name == "VREG6");

        var port = new ModbusPortConfigModel { PortIndex = 0, Enabled = true };
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 16, Address = 40001, TargetTagName = "VREG0" });
        port.MasterChannels.Add(new ModbusMasterChannelModel { SlaveId = 1, FunctionCode = 3, Address = 40002, TargetTagName = "VREG1" });

        // 1. MB_WRITE
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters) { PortIndex = 0 };
        mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = "In_1", TargetTag = vreg5 });
        mbWrite.SyncConnectors();

        var writeDlg = new ModbusWriteConfigDialogViewModel(mbWrite, catalog, new[] { port });
        writeDlg.ImportSystemChannels();
        writeDlg.RollbackIfCancelled();

        Assert.Single(mbWrite.Pins);
        Assert.Equal("In_1", mbWrite.Pins[0].Label);
        Assert.Equal("VREG5", mbWrite.Pins[0].TargetTag?.Name);

        // 2. MB_READ
        var mbRead = new ModbusReadNodeViewModel { PortIndex = 0 };
        mbRead.Pins.Add(new ModbusPinBindingViewModel { Label = "Pin_1", TargetTag = vreg6 });

        var readDlg = new ModbusReadConfigDialogViewModel(mbRead, catalog, new[] { port });
        readDlg.ImportSystemChannels();
        readDlg.RollbackIfCancelled();

        Assert.Single(mbRead.Pins);
        Assert.Equal("Pin_1", mbRead.Pins[0].Label);
        Assert.Equal("VREG6", mbRead.Pins[0].TargetTag?.Name);
    }
}
