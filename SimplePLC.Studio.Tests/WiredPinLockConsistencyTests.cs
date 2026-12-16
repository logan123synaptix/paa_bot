using System.Linq;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Cross-block consistency tests verifying the Math-style <c>IsWiredFromCanvas</c>
/// Single Source of Truth contract across TCP_CLIENT, HTTP_CLIENT, MQTT_PUB,
/// MODBUS_READ, MODBUS_WRITE, and MQTT_SUB configuration dialogs.
/// </summary>
public sealed class WiredPinLockConsistencyTests
{
    [Fact]
    public void TcpClient_WiredFieldPin_LocksEditingAndBlocksDelete_UnwiredRemainsEditable()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var di1 = catalog.AllTags.First(t => t.Name == "DI1");
        var in0 = new InputNodeViewModel(di0);
        var tcp = new TcpClientNodeViewModel();
        tcp.Fields.Add(new HttpPayloadFieldViewModel("di0", di0));
        tcp.Fields.Add(new HttpPayloadFieldViewModel("di1", di1));

        editor.Nodes.Add(in0);
        editor.Nodes.Add(tcp);
        editor.CompleteConnection((in0.OutputConnectors[0], tcp.Fields[0].Connector!));

        var dlg = new TcpClientConfigDialogViewModel(tcp, catalog);
        Assert.True(dlg.Fields[0].IsWiredFromCanvas);
        Assert.False(dlg.Fields[0].CanDelete);
        Assert.False(dlg.Fields[1].IsWiredFromCanvas);
        Assert.True(dlg.Fields[1].CanDelete);

        // Wired field cannot be removed via RemoveFieldCommand
        dlg.RemoveFieldCommand.Execute(dlg.Fields[0]);
        Assert.Equal(2, dlg.Fields.Count);

        // Unwired field can be removed
        dlg.RemoveFieldCommand.Execute(dlg.Fields[1]);
        Assert.Single(dlg.Fields);
    }

    [Fact]
    public void HttpClient_WiredFieldPin_LocksEditingAndBlocksDelete_UnwiredRemainsEditable()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = catalog.AllTags.First(t => t.Name == "AI1");
        var in0 = new InputNodeViewModel(ai0);
        var http = new HttpClientNodeViewModel();
        http.Fields.Add(new HttpPayloadFieldViewModel("temp", ai0));
        http.Fields.Add(new HttpPayloadFieldViewModel("press", ai1));

        editor.Nodes.Add(in0);
        editor.Nodes.Add(http);
        editor.CompleteConnection((in0.OutputConnectors[0], http.Fields[0].Connector!));

        var dlg = new HttpClientConfigDialogViewModel(http, catalog);
        Assert.True(dlg.Fields[0].IsWiredFromCanvas);
        Assert.False(dlg.Fields[0].CanDelete);
        Assert.False(dlg.Fields[1].IsWiredFromCanvas);
        Assert.True(dlg.Fields[1].CanDelete);

        dlg.RemoveFieldCommand.Execute(dlg.Fields[0]);
        Assert.Equal(2, dlg.Fields.Count);

        dlg.RemoveFieldCommand.Execute(dlg.Fields[1]);
        Assert.Single(dlg.Fields);
    }

    [Fact]
    public void MqttPublish_WiredFieldPin_LocksEditingAndBlocksDelete_UnwiredRemainsEditable()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = catalog.AllTags.First(t => t.Name == "AI1");
        var in0 = new InputNodeViewModel(ai0);
        var mqtt = new MqttPublishNodeViewModel();
        mqtt.AddFieldWithDetails("temp", ai0, string.Empty);
        mqtt.AddFieldWithDetails("press", ai1, string.Empty);

        editor.Nodes.Add(in0);
        editor.Nodes.Add(mqtt);
        editor.CompleteConnection((in0.OutputConnectors[0], mqtt.Fields[0].Connector!));

        _ = new MqttConfigDialogViewModel(mqtt, catalog);
        Assert.True(mqtt.Fields[0].IsWiredFromCanvas);
        Assert.False(mqtt.Fields[0].CanDelete);
        Assert.False(mqtt.Fields[1].IsWiredFromCanvas);
        Assert.True(mqtt.Fields[1].CanDelete);

        mqtt.RemoveFieldCommand.Execute(mqtt.Fields[0]);
        Assert.Equal(2, mqtt.Fields.Count);

        mqtt.RemoveFieldCommand.Execute(mqtt.Fields[1]);
        Assert.Single(mqtt.Fields);
    }

    [Fact]
    public void ModbusWrite_WiredPin_LocksEditingAndBlocksDelete_UnwiredRemainsEditable()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var in0 = new InputNodeViewModel(ai0);
        var mbWrite = new ModbusWriteNodeViewModel
        {
            WriteMode = SimplePLC.Protocol.Enums.ModbusWriteMode.DirectRegisters
        };
        var pin0 = new ModbusPinBindingViewModel { Label = "SetPt", RegOffset = 0, TargetTag = ai0 };
        var pin1 = new ModbusPinBindingViewModel { Label = "Limit", RegOffset = 1 };
        mbWrite.Pins.Add(pin0);
        mbWrite.Pins.Add(pin1);
        mbWrite.SyncConnectors();

        editor.Nodes.Add(in0);
        editor.Nodes.Add(mbWrite);
        editor.CompleteConnection((in0.OutputConnectors[0], pin0.Connector!));

        var dlg = new ModbusWriteConfigDialogViewModel(mbWrite, catalog);
        Assert.True(pin0.IsWiredFromCanvas);
        Assert.False(pin0.CanDelete);
        Assert.False(pin1.IsWiredFromCanvas);
        Assert.True(pin1.CanDelete);

        dlg.RemovePinCommand.Execute(pin0);
        Assert.Equal(2, mbWrite.Pins.Count);

        dlg.RemovePinCommand.Execute(pin1);
        Assert.Single(mbWrite.Pins);
    }

    [Fact]
    public void MqttSubscribe_WiredPin_LocksEditingAndBlocksDelete_UnwiredRemainsEditable()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var mqttSub = new MqttSubscribeNodeViewModel();
        var pin0 = new MqttPinBindingViewModel { Label = "cmd0", JsonPath = "cmd0" };
        var pin1 = new MqttPinBindingViewModel { Label = "cmd1", JsonPath = "cmd1" };
        mqttSub.Pins.Add(pin0);
        mqttSub.Pins.Add(pin1);

        var act0 = new ActionNodeViewModel();
        editor.Nodes.Add(mqttSub);
        editor.Nodes.Add(act0);
        var outConn0 = mqttSub.OutputConnectors.First(c => c.Title == "cmd0");
        editor.CompleteConnection((outConn0, act0.InputConnectors[0]));

        var dlg = new MqttSubConfigDialogViewModel(mqttSub, catalog);
        Assert.True(pin0.IsWiredFromCanvas);
        Assert.False(pin0.CanDelete);
        Assert.False(pin1.IsWiredFromCanvas);
        Assert.True(pin1.CanDelete);

        dlg.RemovePinCommand.Execute(pin0);
        Assert.Equal(2, mqttSub.Pins.Count);

        dlg.RemovePinCommand.Execute(pin1);
        Assert.Single(mqttSub.Pins);
    }

    [Fact]
    public void Comparator_Guard_And_Counter_InspectorLocks_UpdateReactivelyWithWires()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var inAi = new InputNodeViewModel(ai0);
        var inDi = new InputNodeViewModel(di0);
        var cmp = new ComparatorNodeViewModel();
        var guard = new GuardNodeViewModel();
        var counter = new CounterNodeViewModel();
        var act = new ActionNodeViewModel();

        editor.Nodes.Add(inAi);
        editor.Nodes.Add(inDi);
        editor.Nodes.Add(cmp);
        editor.Nodes.Add(guard);
        editor.Nodes.Add(counter);
        editor.Nodes.Add(act);

        // Unwired initially -> editable
        Assert.False(cmp.IsInputWiredFromCanvas);
        Assert.True(cmp.CanSelectInputTag);
        Assert.False(guard.IsInputWiredFromCanvas);
        Assert.True(guard.CanSelectInputTag);
        Assert.False(counter.IsOutputWiredFromCanvas);
        Assert.True(counter.CanSelectOutputTag);

        // Wire up -> locked immediately
        editor.CompleteConnection((inAi.OutputConnectors[0], cmp.InputConnectors[0]));
        editor.CompleteConnection((inDi.OutputConnectors[0], guard.InputConnectors[0]));
        editor.CompleteConnection((counter.OutputConnectors[0], act.InputConnectors[0]));

        Assert.True(cmp.IsInputWiredFromCanvas);
        Assert.False(cmp.CanSelectInputTag);
        Assert.True(guard.IsInputWiredFromCanvas);
        Assert.False(guard.CanSelectInputTag);
        Assert.True(counter.IsOutputWiredFromCanvas);
        Assert.False(counter.CanSelectOutputTag);

        // Delete wires -> unlocked immediately
        foreach (var conn in editor.Connections.ToList())
        {
            editor.DeleteConnection(conn);
        }

        Assert.False(cmp.IsInputWiredFromCanvas);
        Assert.True(cmp.CanSelectInputTag);
        Assert.False(guard.IsInputWiredFromCanvas);
        Assert.True(guard.CanSelectInputTag);
        Assert.False(counter.IsOutputWiredFromCanvas);
        Assert.True(counter.CanSelectOutputTag);
    }

    [Fact]
    public void TcpClient_RenameWiredFieldKeyAndApply_PreservesCanvasWireWithoutOrphaning()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var in0 = new InputNodeViewModel(di0);
        var tcp = new TcpClientNodeViewModel();
        tcp.Fields.Add(new HttpPayloadFieldViewModel("di0", di0));

        editor.Nodes.Add(in0);
        editor.Nodes.Add(tcp);
        var origConnector = tcp.Fields[0].Connector!;
        editor.CompleteConnection((in0.OutputConnectors[0], origConnector));

        var dlg = new TcpClientConfigDialogViewModel(tcp, catalog);
        dlg.Fields[0].Key = "alarm_bit";
        dlg.AddFieldCommand.Execute(null);

        Assert.True(dlg.TryApply());
        editor.ReconcileNodeConnectionsAfterConfig(tcp);

        Assert.Single(editor.Connections);
        Assert.Same(origConnector, tcp.Fields[0].Connector);
        Assert.Equal("alarm_bit", tcp.Fields[0].Connector!.Title);
        Assert.True(tcp.Fields[0].Connector!.IsConnected);
        Assert.Equal(3, tcp.InputConnectors.Count); // Trig + alarm_bit + new field
    }

    [Fact]
    public void TcpClient_ResetDefaultsAndApply_PrunesOrphanedFieldWiresCleanly()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var in0 = new InputNodeViewModel(di0);
        var tcp = new TcpClientNodeViewModel();
        tcp.Fields.Add(new HttpPayloadFieldViewModel("di0", di0));

        editor.Nodes.Add(in0);
        editor.Nodes.Add(tcp);
        editor.CompleteConnection((in0.OutputConnectors[0], tcp.Fields[0].Connector!));
        Assert.Single(editor.Connections);

        var dlg = new TcpClientConfigDialogViewModel(tcp, catalog);
        dlg.ResetDefaultsCommand.Execute(null);
        // Before TryApply, canvas wire must still be untouched
        Assert.Single(editor.Connections);

        Assert.True(dlg.TryApply());
        editor.ReconcileNodeConnectionsAfterConfig(tcp);

        Assert.Empty(tcp.Fields);
        Assert.Empty(editor.Connections);
        Assert.Equal(2, tcp.InputConnectors.Count); // Trig + Data
    }

    [Fact]
    public void TcpClient_ModeSwitchingWithInvalidCustomTemplate_DoesNotLeakValidationBlockIntoJsonMode()
    {
        var tcp = new TcpClientNodeViewModel();
        var catalog = new TagCatalogViewModel();
        var dlg = new TcpClientConfigDialogViewModel(tcp, catalog);

        // Switch to Custom and enter invalid {unit} token -> blocks Apply
        dlg.PayloadMode = "Custom";
        dlg.CustomTemplate = "{\"u\":\"{unit}\"}";
        Assert.True(dlg.HasTemplateError);
        Assert.False(dlg.CanApply);

        // Switch back to JSON Builder -> CustomTemplate error must NOT block JSON mode
        dlg.PayloadMode = "JSON";
        Assert.True(dlg.CanApply);

        // Duplicate keys in JSON mode block Apply, switching to valid Custom unblocks
        dlg.AddFieldCommand.Execute(null);
        dlg.AddFieldCommand.Execute(null);
        dlg.Fields[0].Key = "dup";
        dlg.Fields[1].Key = "dup";
        Assert.True(dlg.HasDuplicateFieldKeys);
        Assert.False(dlg.CanApply);

        dlg.PayloadMode = "Custom";
        dlg.CustomTemplate = "{\"ok\":{val1}}";
        Assert.True(dlg.CanApply);
    }

    [Fact]
    public void Comparator_ChangingInputNodeTagWhileWired_PropagatesToComparatorAndKeepsLock()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var ai0 = catalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = catalog.AllTags.First(t => t.Name == "AI1");
        var inAi = new InputNodeViewModel(ai0);
        var cmp = new ComparatorNodeViewModel();

        editor.Nodes.Add(inAi);
        editor.Nodes.Add(cmp);
        editor.CompleteConnection((inAi.OutputConnectors[0], cmp.InputConnectors[0]));

        Assert.Equal(ai0, cmp.InputTag);
        Assert.True(cmp.IsInputWiredFromCanvas);
        Assert.False(cmp.CanSelectInputTag);

        inAi.Tag = ai1;
        Assert.Equal(ai1, cmp.InputTag);
        Assert.True(cmp.IsInputWiredFromCanvas);
        Assert.False(cmp.CanSelectInputTag);
    }
}
