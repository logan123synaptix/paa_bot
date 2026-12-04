using System.Linq;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD cho việc đồng bộ giới hạn phần cứng từ ModbusRegisterMap
/// (4/4/8/4 pins & 4/4/8 blocks) lên UI Dialogs và RuleCompiler.
/// </summary>
public sealed class HardwareContractLimitsTests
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
    public void RuleCompiler_ExceedingModbusReadOrWriteMaxBlocks_EmitsError()
    {
        var (_, editor) = CreateEditor();
        for (int i = 0; i < ModbusRegisterMap.ModbusMasterMaxBlocks + 1; i++)
        {
            editor.Nodes.Add(new ModbusReadNodeViewModel { PortIndex = 0 });
        }

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

        editor.Nodes.Clear();
        for (int i = 0; i < ModbusRegisterMap.ModbusMasterWriteMaxBlocks + 1; i++)
        {
            editor.Nodes.Add(new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters) { PortIndex = 0 });
        }

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
    }

    [Fact]
    public void RuleCompiler_ExceedingDirectWriteMaxBlocks_EmitsError()
    {
        var (_, editor) = CreateEditor();
        for (int i = 0; i < ModbusRegisterMap.DirectWriteMaxBlocks + 1; i++)
        {
            editor.Nodes.Add(new DirectWriteNodeViewModel());
        }

        editor.CompileNow();

        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
    }

    [Fact]
    public void RuleCompiler_ExceedingPerBlockPinLimits_EmitsErrorOnTargetNode()
    {
        var (catalog, editor) = CreateEditor();
        var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");

        // 1. MB_READ > 4 pins
        var mbRead = new ModbusReadNodeViewModel { PortIndex = 0 };
        for (int i = 0; i < ModbusRegisterMap.ModbusMasterMaxPinsPerBlock + 1; i++)
        {
            mbRead.Pins.Add(new ModbusPinBindingViewModel { Label = $"P{i + 1}", TargetTag = vreg0 });
        }
        editor.Nodes.Add(mbRead);
        editor.CompileNow();
        Assert.True(mbRead.HasError);

        // 2. MB_WRITE > 4 pins
        editor.Nodes.Clear();
        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters) { PortIndex = 0 };
        for (int i = 0; i < ModbusRegisterMap.ModbusMasterMaxPinsPerBlock + 1; i++)
        {
            mbWrite.Pins.Add(new ModbusPinBindingViewModel { Label = $"In_{i + 1}", TargetTag = vreg0 });
        }
        mbWrite.SyncConnectors();
        editor.Nodes.Add(mbWrite);
        editor.CompileNow();
        Assert.True(mbWrite.HasError);

        // 3. MQTT Publish > 8 fields
        editor.Nodes.Clear();
        var mqttPub = new MqttPublishNodeViewModel();
        for (int i = 0; i < ModbusRegisterMap.MqttMaxTagsPerBlock + 1; i++)
        {
            mqttPub.Fields.Add(new MqttPayloadFieldViewModel($"k{i + 1}", vreg0, string.Empty, () => { }));
        }
        editor.Nodes.Add(mqttPub);
        editor.CompileNow();
        Assert.True(mqttPub.HasError);

        // 4. MQTT Subscribe > 4 pins
        editor.Nodes.Clear();
        var mqttSub = new MqttSubscribeNodeViewModel();
        for (int i = 0; i < ModbusRegisterMap.MqttSubscribeMaxPinsPerBlock + 1; i++)
        {
            mqttSub.Pins.Add(new MqttPinBindingViewModel { Label = $"s{i + 1}", JsonPath = $"$.s{i + 1}", TargetTag = vreg0 });
        }
        editor.Nodes.Add(mqttSub);
        editor.CompileNow();
        Assert.True(mqttSub.HasError);
    }

    [Fact]
    public void ModbusReadAndWrite_ImportSystemChannels_CapsAtModbusMasterMaxPinsPerBlock()
    {
        var (catalog, _) = CreateEditor();
        var port = new ModbusPortConfigModel { PortIndex = 0, Enabled = true };
        for (int i = 0; i < 6; i++)
        {
            port.MasterChannels.Add(new ModbusMasterChannelModel
            {
                SlaveId = 1,
                FunctionCode = 3,
                Address = (ushort)(40001 + i),
                TargetTagName = $"VREG{i}"
            });
            port.MasterChannels.Add(new ModbusMasterChannelModel
            {
                SlaveId = 1,
                FunctionCode = 16,
                Address = (ushort)(40011 + i),
                TargetTagName = $"VREG{i}"
            });
        }

        var mbRead = new ModbusReadNodeViewModel { PortIndex = 0 };
        var readDlg = new ModbusReadConfigDialogViewModel(mbRead, catalog, new[] { port });
        readDlg.ImportSystemChannels();
        Assert.Equal(ModbusRegisterMap.ModbusMasterMaxPinsPerBlock, mbRead.Pins.Count);

        var mbWrite = new ModbusWriteNodeViewModel(slaveId: 1, mode: ModbusWriteMode.DirectRegisters) { PortIndex = 0 };
        var writeDlg = new ModbusWriteConfigDialogViewModel(mbWrite, catalog, new[] { port });
        writeDlg.ImportSystemChannels();
        Assert.Equal(ModbusRegisterMap.ModbusMasterMaxPinsPerBlock, mbWrite.Pins.Count);
    }

    [Fact]
    public void MqttPublishAndSubscribe_AddCommands_CapAtHardwareLimits()
    {
        var (catalog, _) = CreateEditor();

        var mqttPub = new MqttPublishNodeViewModel();
        for (int i = 0; i < 12; i++)
        {
            mqttPub.AddField();
        }
        Assert.Equal(ModbusRegisterMap.MqttMaxTagsPerBlock, mqttPub.Fields.Count);

        var mqttSub = new MqttSubscribeNodeViewModel();
        var subDlg = new MqttSubConfigDialogViewModel(mqttSub, catalog);
        for (int i = 0; i < 10; i++)
        {
            subDlg.AddPinCommand.Execute(null);
        }
        Assert.Equal(ModbusRegisterMap.MqttSubscribeMaxPinsPerBlock, mqttSub.Pins.Count);
    }
}
