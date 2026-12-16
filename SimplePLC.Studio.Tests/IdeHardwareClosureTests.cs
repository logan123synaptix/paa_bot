using System.Linq;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Constants;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD cho việc khép kín giới hạn phần cứng V2.0 trên toàn IDE:
/// - Tab System RS-485: 16 Read + 16 Write (tổng 32 kênh)
/// - RuleCompiler: FbMaxTimers (8), FbMaxCounters (8), MaxRules
/// - RuleCompiler: Độ dài chuỗi HTTP / TCP / MQTT khớp ModbusRegisterMap
/// </summary>
public sealed class IdeHardwareClosureTests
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
    public void ModbusPortConfigViewModel_AddMasterChannel_CapsAt16ReadAnd16WriteChannels()
    {
        var catalog = new TagCatalogViewModel();
        var meta = new ProjectMetadata { PhysicalRs485PortCount = 2 };
        meta.ModbusPorts[0].Enabled = true;
        meta.ModbusPorts[0].Role = "Master";

        var vm = new ModbusPortConfigViewModel(meta, catalog);
        vm.SelectedPort = vm.Ports[0];

        int maxRead = ModbusRegisterMap.ModbusMasterMaxBlocks * ModbusRegisterMap.ModbusMasterMaxPinsPerBlock;
        int maxWrite = ModbusRegisterMap.ModbusMasterWriteMaxBlocks * ModbusRegisterMap.ModbusMasterMaxPinsPerBlock;

        for (int i = 0; i < maxRead + maxWrite + 5; i++)
        {
            vm.AddMasterChannelCommand.Execute(null);
        }

        Assert.Equal(maxRead, vm.TotalReadChannelsCount);
        Assert.Equal(maxWrite, vm.TotalWriteChannelsCount);
        Assert.Equal(maxRead + maxWrite, vm.Ports[0].MasterChannels.Count);
        Assert.False(vm.CanAddMasterChannel);
        Assert.False(vm.HasChannelCapacityExceeded);
    }

    [Fact]
    public void RuleCompiler_ExceedingTimersCountersOrMaxRules_EmitsError()
    {
        var (catalog, editor) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var do0 = catalog.AllTags.First(t => t.Name == "DO0");

        // 1. > 8 Timers
        for (int i = 0; i < ModbusRegisterMap.FbMaxTimers + 1; i++)
        {
            editor.Nodes.Add(new TimerNodeViewModel("TON", di0, do0, 1000));
        }
        editor.CompileNow();
        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

        // 2. > 8 Counters
        editor.Nodes.Clear();
        for (int i = 0; i < ModbusRegisterMap.FbMaxCounters + 1; i++)
        {
            editor.Nodes.Add(new CounterNodeViewModel("CTU", di0, do0));
        }
        editor.CompileNow();
        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

        // 3. > MaxRules (tạo 51 nhánh độc lập trên DTU Gateway có MaxRules = 50)
        editor.Nodes.Clear();
        int maxRules = catalog.CurrentProduct.MaxRules;
        for (int i = 0; i < maxRules + 1; i++)
        {
            var inp = new InputNodeViewModel(di0);
            var act = new ActionNodeViewModel(do0);
            editor.Nodes.Add(inp);
            editor.Nodes.Add(act);
            editor.Connect(inp.OutputConnectors[0], act.InputConnectors[0]);
        }
        editor.CompileNow();
        Assert.NotEqual(CompileState.Valid, editor.CompileState);
        Assert.Contains(editor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
    }

    [Fact]
    public void RuleCompiler_InvalidOrOversizedEndpointStrings_EmitsErrorOnNode()
    {
        var (_, editor) = CreateEditor();

        // 1. HTTP URL > HttpUrlMaxChars (87)
        var http = new HttpClientNodeViewModel
        {
            Url = "http://example.com/" + new string('a', SimplePLC.Domain.Models.BlockProtocolLimits.Default.HttpUrlMaxChars)
        };
        editor.Nodes.Add(http);
        editor.CompileNow();
        Assert.True(http.HasError);

        // 2. HTTP CustomHeaders > HttpHeadersMaxChars (95)
        editor.Nodes.Clear();
        var httpHdr = new HttpClientNodeViewModel
        {
            CustomHeaders = new string('h', SimplePLC.Domain.Models.BlockProtocolLimits.Default.HttpHeadersMaxChars + 1)
        };
        editor.Nodes.Add(httpHdr);
        editor.CompileNow();
        Assert.True(httpHdr.HasError);

        // 3. TCP RemoteHost > 64 chars
        editor.Nodes.Clear();
        var tcp = new TcpClientNodeViewModel
        {
            RemoteHost = new string('x', ModbusRegisterMap.DtuTcpHostMaxChars + 1)
        };
        editor.Nodes.Add(tcp);
        editor.CompileNow();
        Assert.True(tcp.HasError);

        // 4. MQTT Pub Topic > 64 chars & CustomTemplate > 512 chars
        editor.Nodes.Clear();
        var mqttPub = new MqttPublishNodeViewModel
        {
            Topic = "t/" + new string('p', ModbusRegisterMap.MqttPubTopicMaxChars)
        };
        editor.Nodes.Add(mqttPub);
        editor.CompileNow();
        Assert.True(mqttPub.HasError);

        editor.Nodes.Clear();
        var mqttPubTpl = new MqttPublishNodeViewModel
        {
            CustomTemplate = new string('j', ModbusRegisterMap.MqttTemplateMaxChars + 1)
        };
        editor.Nodes.Add(mqttPubTpl);
        editor.CompileNow();
        Assert.True(mqttPubTpl.HasError);

        // 5. MQTT Sub Topic > 32 chars & JsonPath > 24 chars
        editor.Nodes.Clear();
        var mqttSub = new MqttSubscribeNodeViewModel
        {
            Topic = "s/" + new string('b', ModbusRegisterMap.MqttSubTopicMaxChars)
        };
        editor.Nodes.Add(mqttSub);
        editor.CompileNow();
        Assert.True(mqttSub.HasError);

        editor.Nodes.Clear();
        var mqttSubKey = new MqttSubscribeNodeViewModel();
        mqttSubKey.Pins.Add(new MqttPinBindingViewModel
        {
            Label = "p1",
            JsonPath = new string('k', ModbusRegisterMap.MqttSubscribeJsonKeyMaxChars + 1)
        });
        editor.Nodes.Add(mqttSubKey);
        editor.CompileNow();
        Assert.True(mqttSubKey.HasError);
    }

    [Fact]
    public void DtuGatewayStudioViewModel_ReloadIfDirty_OnlyReloadsWhenMarkedDirty()
    {
        var metadata = new ProjectMetadata
        {
            DtuConfig = new DtuConfigModel
            {
                Enabled = true,
                UplinkMode = "Mqtt"
            }
        };
        metadata.DtuConfig.HttpSettings.Url = "http://initial.local/v1";
        var vm = new DtuGatewayStudioViewModel(metadata);
        Assert.Equal("http://initial.local/v1", vm.HttpUrl);

        // Mutate underlying metadata externally WITHOUT MarkMetadataDirty -> ReloadIfDirty is a no-op
        metadata.DtuConfig.HttpSettings.Url = "http://updated.local/v2";
        vm.ReloadIfDirty();
        Assert.Equal("http://initial.local/v1", vm.HttpUrl);

        // MarkMetadataDirty -> ReloadIfDirty syncs new value and clears dirty flag
        vm.MarkMetadataDirty();
        vm.ReloadIfDirty();
        Assert.Equal("http://updated.local/v2", vm.HttpUrl);

        // Subsequent ReloadIfDirty without MarkMetadataDirty stays cached
        metadata.DtuConfig.HttpSettings.Url = "http://third.local/v3";
        vm.ReloadIfDirty();
        Assert.Equal("http://updated.local/v2", vm.HttpUrl);
    }
}
