using System;
using System.Linq;
using SimplePLC.Domain.Models;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests verifying 2-way synchronization between the System tab HTTP Client section
/// (<see cref="DtuGatewayStudioViewModel"/>) and <see cref="HttpClientNodeViewModel"/> nodes in <see cref="LogicEditorViewModel"/>.
/// </summary>
public sealed class DtuSystemHttpSyncTests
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
    public void HttpSlots_ReflectsLogicEditorAddEditDelete_Bidirectionally()
    {
        var (systemVm, editor) = CreateSystemAndEditor();

        Assert.Empty(systemVm.HttpSlots);
        Assert.True(systemVm.HasNoHttpSlots);
        Assert.False(systemVm.HasHttpSlots);

        // 1. Add node on Logic Graph -> System tab reflects immediately
        var node = new HttpClientNodeViewModel("http://10.0.0.20/hook", "PUT");
        editor.Nodes.Add(node);

        Assert.Single(systemVm.HttpSlots);
        Assert.True(systemVm.HasHttpSlots);
        Assert.Equal("PUT", systemVm.HttpSlots[0].Method);
        Assert.Equal("http://10.0.0.20/hook", systemVm.HttpSlots[0].Url);

        // 2. Edit node property -> System tab updates
        node.Url = "http://10.0.0.99/v2";
        Assert.Equal("http://10.0.0.99/v2", systemVm.HttpSlots[0].Url);

        // 3. Remove node from Logic Graph -> System tab clears
        editor.Nodes.Remove(node);
        Assert.Empty(systemVm.HttpSlots);
        Assert.True(systemVm.HasNoHttpSlots);
    }

    [Fact]
    public void AddHttpSlotCommand_WhenOutbound16Full_BlocksAddition()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        int maxSlots = BlockProtocolLimits.Default.MaxOutboundSlots; // 16

        for (int i = 0; i < 10; i++)
            editor.Nodes.Add(new MqttPublishNodeViewModel());
        for (int i = 0; i < 6; i++)
            editor.Nodes.Add(new HttpClientNodeViewModel($"http://10.0.0.1/s{i}", "POST"));

        Assert.Equal(6, systemVm.HttpSlots.Count);
        Assert.Equal($"Outbound: {maxSlots}/{maxSlots}", systemVm.OutboundSlotUsageText);
        Assert.False(systemVm.CanAddHttpSlot);

        bool dialogOpened = false;
        systemVm.OpenHttpSlotConfigRequested = _ =>
        {
            dialogOpened = true;
            return true;
        };

        systemVm.AddHttpSlotCommand.Execute(null);
        Assert.False(dialogOpened);
        Assert.Equal(6, systemVm.HttpSlots.Count);
    }

    [Fact]
    public void DeleteHttpSlotCommand_RemovesNodeAndConnectedWires()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        var input = new InputNodeViewModel();
        var http = new HttpClientNodeViewModel("http://10.0.0.5/del", "POST");
        editor.Nodes.Add(input);
        editor.Nodes.Add(http);
        editor.CompleteConnection((input.OutputConnectors[0], http.InputConnectors[0]));

        Assert.Single(editor.Connections);
        Assert.Single(systemVm.HttpSlots);

        systemVm.DeleteHttpSlotCommand.Execute(systemVm.HttpSlots[0]);

        Assert.Empty(systemVm.HttpSlots);
        Assert.DoesNotContain(http, editor.Nodes);
        Assert.Empty(editor.Connections);
    }

    [Fact]
    public void AddHttpSlotCommand_AddsImmediatelyWithoutOpeningDialog_And_EditOpensDialog()
    {
        var (systemVm, editor) = CreateSystemAndEditor();

        bool dialogOpenedOnAdd = false;
        systemVm.OpenHttpSlotConfigRequested = _ =>
        {
            dialogOpenedOnAdd = true;
            return true;
        };

        systemVm.AddHttpSlotCommand.Execute(null);
        Assert.False(dialogOpenedOnAdd);
        Assert.Single(systemVm.HttpSlots);
        Assert.Single(editor.Nodes);

        // EditHttpSlot opens dialog and updates slot on confirmation
        systemVm.OpenHttpSlotConfigRequested = n =>
        {
            n.Url = "http://10.0.0.88/edited";
            return true;
        };
        systemVm.EditHttpSlotCommand.Execute(systemVm.HttpSlots[0]);
        Assert.Equal("http://10.0.0.88/edited", systemVm.HttpSlots[0].Url);
    }

    [Fact]
    public void HttpFields_And_SelectionPreservation_SyncAccuratelyWithInspector()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        var n0 = new HttpClientNodeViewModel("http://10.0.0.1/a", "POST");
        var n1 = new HttpClientNodeViewModel("http://10.0.0.1/b", "PUT");
        var n2 = new HttpClientNodeViewModel("http://10.0.0.1/c", "POST");
        editor.Nodes.Add(n0);
        editor.Nodes.Add(n1);
        editor.Nodes.Add(n2);

        // Select middle slot #1
        systemVm.SelectedHttpSlot = systemVm.HttpSlots[1];
        Assert.Equal(1, systemVm.SelectedHttpSlot.SlotIndex);

        // Mutate n1.Fields -> RefreshHttpSlots fires via Fields.CollectionChanged & preserves selection on n1
        n1.Fields.Add(new HttpPayloadFieldViewModel("temp", null, string.Empty));
        Assert.Same(n1, systemVm.SelectedHttpSlot?.Node);
        Assert.Contains("1", systemVm.SelectedHttpSlot!.PayloadSummary);
        Assert.Contains("\"temp\"", systemVm.SelectedHttpSlot.PayloadPreview);

        // Mutate TimeoutSec & CustomHeaders -> Inspector details update while keeping selection on n1
        n1.TimeoutSec = 25;
        n1.CustomHeaders = "Authorization: Bearer tok123";
        Assert.Same(n1, systemVm.SelectedHttpSlot?.Node);
        Assert.Equal((ushort)25, systemVm.SelectedHttpSlot!.TimeoutSec);
        Assert.Equal("Authorization: Bearer tok123", systemVm.SelectedHttpSlot.CustomHeaders);

        // Delete middle slot #1 -> remaining slots re-index cleanly to #0, #1
        systemVm.DeleteHttpSlotCommand.Execute(systemVm.SelectedHttpSlot);
        Assert.Equal(2, systemVm.HttpSlots.Count);
        Assert.Equal(0, systemVm.HttpSlots[0].SlotIndex);
        Assert.Equal(1, systemVm.HttpSlots[1].SlotIndex);
        Assert.Same(n0, systemVm.HttpSlots[0].Node);
        Assert.Same(n2, systemVm.HttpSlots[1].Node);
    }

    [Fact]
    public void MqttNodes_AddedAndRemovedOnGraph_UpdateOutboundBudgetAndCanAddHttpSlot()
    {
        var (systemVm, editor) = CreateSystemAndEditor();
        Assert.Equal("Outbound: 0/16", systemVm.OutboundSlotUsageText);
        Assert.True(systemVm.CanAddHttpSlot);

        for (int i = 0; i < 16; i++)
            editor.Nodes.Add(new MqttPublishNodeViewModel());

        Assert.Equal("Outbound: 16/16", systemVm.OutboundSlotUsageText);
        Assert.False(systemVm.CanAddHttpSlot);

        editor.Nodes.RemoveAt(0);
        Assert.Equal("Outbound: 15/16", systemVm.OutboundSlotUsageText);
        Assert.True(systemVm.CanAddHttpSlot);
    }

    [Fact]
    public void SystemTab_AddAndEditHttp_CompilesCleanlyToHttpClientSlotConfigDto()
    {
        var catalog = new TagCatalogViewModel();
        var editor = new LogicEditorViewModel(catalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();
        var systemVm = new DtuGatewayStudioViewModel(new ProjectMetadata(), catalog, editor);

        systemVm.AddHttpSlotCommand.Execute(null);
        Assert.Single(systemVm.HttpSlots);

        systemVm.OpenHttpSlotConfigRequested = n =>
        {
            n.Method = "PUT";
            n.Url = "http://10.0.0.50:8080/webhook";
            n.CustomHeaders = "Content-Type: text/plain\nX-App: synx";
            n.TimeoutSec = 15;
            n.PayloadMode = "Custom";
            n.CustomTemplate = "{\"alive\":1}";
            return true;
        };
        systemVm.EditHttpSlotCommand.Execute(systemVm.HttpSlots[0]);

        Assert.True(SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SimplePLC.Domain.Enums.SPLC_DeviceClass.DTU, 1, 2,
            SimplePLC.Domain.Builders.DeviceProfileBuilder.WireProfileV3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var dtuProduct, out _,
            hardwareCapabilities: SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.HTTP_CLIENT));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(editor.Nodes, editor.Connections, catalog, dtuProduct!);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));

        var slot = Assert.Single(compileRes.Program!.HttpClientConfigs);
        Assert.Equal(SimplePLC.Protocol.Enums.DtuHttpMethod.Put, slot.Method);
        Assert.Equal("http://10.0.0.50:8080/webhook", slot.Url);
        Assert.Equal("Content-Type: text/plain\nX-App: synx", slot.CustomHeaders);
        Assert.Equal((ushort)15, slot.TimeoutSec);
        Assert.Equal("{\"alive\":1}", slot.CustomTemplate);
    }
}
