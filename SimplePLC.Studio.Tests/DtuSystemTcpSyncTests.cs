using System;
using System.Linq;
using SimplePLC.Domain.Models;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests verifying 2-way synchronization between the System tab TCP Client section
/// (<see cref="DtuGatewayStudioViewModel"/>) and <see cref="TcpClientNodeViewModel"/> nodes in <see cref="LogicEditorViewModel"/>,
/// plus <see cref="TcpClientConfigDialogViewModel"/> validation and Visual Truth preview.
/// </summary>
public sealed class DtuSystemTcpSyncTests
{
    private static (DtuGatewayStudioViewModel SystemVm, LogicEditorViewModel Editor) CreateSystemAndEditor()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();
        var metadata = new ProjectMetadata();
        var systemVm = new DtuGatewayStudioViewModel(metadata, catalog, editor);
        return (systemVm, editor);
    }

    [Fact]
    public void TcpSlots_ReflectsLogicEditorAddEditDelete_Bidirectionally()
    {
        var (systemVm, editor) = CreateSystemAndEditor();

        Assert.Empty(systemVm.TcpSlots);
        Assert.True(systemVm.HasNoTcpSlots);
        Assert.False(systemVm.HasTcpSlots);

        var node = new TcpClientNodeViewModel("10.0.0.20", 9000);
        editor.Nodes.Add(node);

        Assert.Single(systemVm.TcpSlots);
        Assert.True(systemVm.HasTcpSlots);
        Assert.Equal("10.0.0.20:9000", systemVm.TcpSlots[0].Endpoint);

        node.RemoteHost = "10.0.0.99";
        node.RemotePort = 7070;
        Assert.Equal("10.0.0.99:7070", systemVm.TcpSlots[0].Endpoint);

        editor.Nodes.Remove(node);
        Assert.Empty(systemVm.TcpSlots);
        Assert.True(systemVm.HasNoTcpSlots);
    }

    [Fact]
    public void AddTcpSlotCommand_AddsDirectlyAndRespectsMaxTcpClientBlocksCap()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        int maxSlots = BlockProtocolLimits.Default.MaxTcpClientBlocks; // 4

        bool dialogOpenedOnAdd = false;
        systemVm.OpenTcpSlotConfigRequested = _ =>
        {
            dialogOpenedOnAdd = true;
            return true;
        };

        for (int i = 0; i < maxSlots; i++)
        {
            systemVm.AddTcpSlotCommand.Execute(null);
        }

        Assert.False(dialogOpenedOnAdd);
        Assert.Equal(maxSlots, systemVm.TcpSlots.Count);
        Assert.Equal($"TCP: {maxSlots}/{maxSlots}", systemVm.TcpSlotUsageText);
        Assert.False(systemVm.CanAddTcpSlot);

        // 5th add is blocked
        systemVm.AddTcpSlotCommand.Execute(null);
        Assert.Equal(maxSlots, systemVm.TcpSlots.Count);
    }

    [Fact]
    public void DeleteTcpSlotCommand_RemovesNodeAndConnectedWires()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        var input = new InputNodeViewModel();
        var tcp = new TcpClientNodeViewModel("10.0.0.5", 5000);
        editor.Nodes.Add(input);
        editor.Nodes.Add(tcp);
        editor.CompleteConnection((input.OutputConnectors[0], tcp.InputConnectors[0]));

        Assert.Single(editor.Connections);
        Assert.Single(systemVm.TcpSlots);

        systemVm.DeleteTcpSlotCommand.Execute(systemVm.TcpSlots[0]);

        Assert.Empty(systemVm.TcpSlots);
        Assert.DoesNotContain(tcp, editor.Nodes);
        Assert.Empty(editor.Connections);
    }

    [Fact]
    public void TcpClientConfigDialogViewModel_Enforces63_15_31_NoUnit_AndVisualTruthPreview()
    {
        var node = new TcpClientNodeViewModel();
        var catalog = new TagCatalogViewModel();
        var vm = new TcpClientConfigDialogViewModel(node, catalog);

        Assert.True(vm.CanApply);
        Assert.Equal("JSON", vm.PayloadMode);

        // Visual Truth preview: shows actual payload bytes only (no decorative === TCP SOCKET STREAM PROTOCOL ===)
        vm.PayloadMode = "Custom";
        vm.CustomTemplate = "{\"v\":{val}}";
        Assert.DoesNotContain("TCP SOCKET STREAM PROTOCOL", vm.PreviewStreamText);
        Assert.Contains("25.5", vm.PreviewStreamText);

        // 64-char host (> 63) blocks Apply
        vm.RemoteHost = new string('h', 64);
        Assert.True(vm.HasHostError);
        Assert.False(vm.CanApply);
        vm.RemoteHost = new string('h', 63);
        Assert.False(vm.HasHostError);

        // 16-char heartbeat (> 15) blocks Apply when HeartbeatIntervalSec > 0
        vm.HeartbeatPayload = new string('p', 16);
        Assert.True(vm.HasHeartbeatError);
        Assert.False(vm.CanApply);
        vm.HeartbeatPayload = new string('p', 15);
        Assert.False(vm.HasHeartbeatError);

        // 32-char registration (> 31) blocks Apply when RegistrationType == OnConnect
        vm.RegistrationType = "OnConnect";
        vm.RegistrationPayload = new string('r', 32);
        Assert.True(vm.HasRegistrationError);
        Assert.False(vm.CanApply);
        vm.RegistrationPayload = new string('r', 31);
        Assert.False(vm.HasRegistrationError);

        // {unit} token blocks Apply
        vm.CustomTemplate = "{unit}";
        Assert.True(vm.HasTemplateError);
        Assert.False(vm.CanApply);
    }

    [Fact]
    public void EditTcpSlotCommand_UpdatesBothLogicGraphPinsAndSystemTableBidirectionally()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        var tagCatalog = new TagCatalogViewModel();
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = tagCatalog.AllTags.First(t => t.Name == "AI1");

        systemVm.AddTcpSlotCommand.Execute(null);
        Assert.Single(systemVm.TcpSlots);

        systemVm.OpenTcpSlotConfigRequested = node =>
        {
            var dlg = new TcpClientConfigDialogViewModel(node, tagCatalog)
            {
                RemoteHost = "tcp.plant.local",
                RemotePort = 9100,
                TriggerMode = "Cyclic",
                PeriodicIntervalSecText = "15",
                PayloadMode = "JSON"
            };
            dlg.AddFieldCommand.Execute(null);
            dlg.AddFieldCommand.Execute(null);
            dlg.Fields[0].Key = "temp";
            dlg.Fields[0].Tag = ai0;
            dlg.Fields[1].Key = "press";
            dlg.Fields[1].Tag = ai1;
            return dlg.TryApply();
        };

        systemVm.EditTcpSlotCommand.Execute(systemVm.TcpSlots[0]);

        var editedNode = Assert.Single(editor.Nodes.OfType<TcpClientNodeViewModel>());
        Assert.Equal("Cyclic", editedNode.TriggerMode);
        Assert.Equal((ushort)15, editedNode.PeriodicIntervalSec);
        Assert.Equal(3, editedNode.InputConnectors.Count); // Trig + temp + press
        Assert.Contains(editedNode.InputConnectors, c => c.Title == "temp");
        Assert.Contains(editedNode.InputConnectors, c => c.Title == "press");

        Assert.Equal("tcp.plant.local:9100", systemVm.TcpSlots[0].Endpoint);
        Assert.Equal("JSON Fields (2)", systemVm.TcpSlots[0].PayloadPreview);
    }

    [Fact]
    public void DeleteMiddleTcpSlot_ReindexesRemainingSlotsAndPreservesOtherWires()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        var di0 = new InputNodeViewModel();
        var tcp0 = new TcpClientNodeViewModel("10.0.0.1", 8001);
        var tcp1 = new TcpClientNodeViewModel("10.0.0.2", 8002);
        var tcp2 = new TcpClientNodeViewModel("10.0.0.3", 8003);
        var actDone = new ActionNodeViewModel();

        editor.Nodes.Add(di0);
        editor.Nodes.Add(tcp0);
        editor.Nodes.Add(tcp1);
        editor.Nodes.Add(tcp2);
        editor.Nodes.Add(actDone);

        editor.CompleteConnection((di0.OutputConnectors[0], tcp0.TrigConnector));
        editor.CompleteConnection((di0.OutputConnectors[0], tcp1.TrigConnector));
        editor.CompleteConnection((tcp1.DoneConnector, actDone.InputConnectors[0]));

        Assert.Equal(3, systemVm.TcpSlots.Count);
        systemVm.DeleteTcpSlotCommand.Execute(systemVm.TcpSlots[1]); // Delete tcp1

        Assert.Equal(2, systemVm.TcpSlots.Count);
        Assert.Equal(0, systemVm.TcpSlots[0].SlotIndex);
        Assert.Equal("10.0.0.1:8001", systemVm.TcpSlots[0].Endpoint);
        Assert.Equal(1, systemVm.TcpSlots[1].SlotIndex);
        Assert.Equal("10.0.0.3:8003", systemVm.TcpSlots[1].Endpoint);
        Assert.Single(editor.Connections); // Only di0 -> tcp0.Trig remains
    }

    [Fact]
    public void LogicGraphWireSync_JsonFieldsAndCustomTokens_SyncAndClearOnDelete()
    {
        var (_, editor) = CreateSystemAndEditor();
        var ai0 = editor.TagCatalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = editor.TagCatalog.AllTags.First(t => t.Name == "AI1");
        var in0 = new InputNodeViewModel(ai0);
        var in1 = new InputNodeViewModel(ai1);
        var tcp = new TcpClientNodeViewModel();
        tcp.Fields.Add(new HttpPayloadFieldViewModel("temp", null));

        editor.Nodes.Add(in0);
        editor.Nodes.Add(in1);
        editor.Nodes.Add(tcp);

        var tempPin = tcp.InputConnectors.Single(c => c.Title == "temp");
        editor.CompleteConnection((in0.OutputConnectors[0], tempPin));
        Assert.Equal(ai0, tcp.Fields[0].Tag);

        editor.DeleteConnection(editor.Connections.Single(c => c.Target == tempPin));
        Assert.Null(tcp.Fields[0].Tag);

        // Custom mode multi-token wire sync
        tcp.PayloadMode = "Custom";
        tcp.CustomTemplate = "{\"a\":{val1},\"b\":{val2}}";
        var v1 = tcp.InputConnectors.Single(c => c.Title == "val1");
        var v2 = tcp.InputConnectors.Single(c => c.Title == "val2");
        editor.CompleteConnection((in0.OutputConnectors[0], v1));
        editor.CompleteConnection((in1.OutputConnectors[0], v2));
        Assert.Equal(ai0, tcp.GetCustomConnectorTag("val1"));
        Assert.Equal(ai1, tcp.GetCustomConnectorTag("val2"));
    }

    [Fact]
    public void InputPinTypeContract_RequiresBoolOnTrig_AndAcceptsAnyOnDataAndFieldPins()
    {
        var (_, editor) = CreateSystemAndEditor();
        var ai0 = editor.TagCatalog.AllTags.First(t => t.Name == "AI0");
        var di0 = editor.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var inAi = new InputNodeViewModel(ai0);
        var inDi = new InputNodeViewModel(di0);
        var tcp = new TcpClientNodeViewModel();
        tcp.Fields.Add(new HttpPayloadFieldViewModel("temp", null));

        editor.Nodes.Add(inAi);
        editor.Nodes.Add(inDi);
        editor.Nodes.Add(tcp);

        Assert.Equal(SimplePLC.Studio.Services.PinTypeRequirement.BoolOnly, SimplePLC.Studio.Services.InputPinTypeContract.GetRequirement(tcp.TrigConnector));
        Assert.Equal(SimplePLC.Studio.Services.PinTypeRequirement.Any, SimplePLC.Studio.Services.InputPinTypeContract.GetRequirement(tcp.DataConnector));
        Assert.Equal(SimplePLC.Studio.Services.PinTypeRequirement.Any, SimplePLC.Studio.Services.InputPinTypeContract.GetRequirement(tcp.InputConnectors.Single(c => c.Title == "temp")));

        // Analog AI0 is blocked on TrigConnector; Digital DI0 succeeds
        editor.CompleteConnection((inAi.OutputConnectors[0], tcp.TrigConnector));
        Assert.Empty(editor.Connections);

        editor.CompleteConnection((inDi.OutputConnectors[0], tcp.TrigConnector));
        Assert.Single(editor.Connections);
    }

    [Fact]
    public void TcpDialog_EnforcesMax8FieldsAnd512WorstCaseByteLimit()
    {
        var node = new TcpClientNodeViewModel();
        var catalog = new TagCatalogViewModel();
        var vm = new TcpClientConfigDialogViewModel(node, catalog) { PayloadMode = "JSON" };

        for (int i = 0; i < 10; i++)
        {
            vm.AddFieldCommand.Execute(null);
        }
        Assert.Equal(8, vm.Fields.Count);

        // Raw length < 512, but worst-case expanded length ({device}*17 = 17*32 = 544 > 512) must block Apply
        vm.PayloadMode = "Custom";
        vm.CustomTemplate = string.Concat(Enumerable.Repeat("{device}", 17));
        Assert.True(vm.CustomTemplate.Length < 512);
        Assert.True(vm.HasTemplateError);
        Assert.False(vm.CanApply);
    }
}
