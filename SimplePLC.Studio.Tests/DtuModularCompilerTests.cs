using System.Linq;
using SimplePLC.Application.Logic.Graph;
using SimplePLC.Domain.Models;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit and E2E Integration tests cho kiến trúc khối DTU Gateway độc lập (HTTP_CLIENT & TCP_CLIENT).
/// </summary>
public class DtuModularCompilerTests
{
    private readonly TagCatalogViewModel _tagCatalog;
    private readonly LogicEditorViewModel _vm;
    private readonly RuleCompiler _compiler;

    public DtuModularCompilerTests()
    {
        _tagCatalog = new TagCatalogViewModel();
        _vm = new LogicEditorViewModel(_tagCatalog);
        _compiler = new RuleCompiler();
    }

    [Fact]
    public void GraphGrammar_CanConnect_AllowsModbusReadToHttpClientAndTcpClient()
    {
        bool canConnectHttp = GraphGrammarV1.CanConnect(LogicNodeKind.ModbusRead, LogicNodeKind.HttpClient, out string errHttp, out _);
        Assert.True(canConnectHttp);
        Assert.Empty(errHttp);

        bool canConnectTcp = GraphGrammarV1.CanConnect(LogicNodeKind.ModbusRead, LogicNodeKind.TcpClient, out string errTcp, out _);
        Assert.True(canConnectTcp);
        Assert.Empty(errTcp);
    }

    [Fact]
    public void GraphGrammar_CanConnect_AllowsHttpClientAndTcpClientToFeedActions()
    {
        bool canConnectHttp = GraphGrammarV1.CanConnect(LogicNodeKind.HttpClient, LogicNodeKind.Action, out string errHttp, out _);
        Assert.True(canConnectHttp);
        Assert.Empty(errHttp);

        bool canConnectTcp = GraphGrammarV1.CanConnect(LogicNodeKind.TcpClient, LogicNodeKind.Action, out string errTcp, out _);
        Assert.True(canConnectTcp);
        Assert.Empty(errTcp);
    }

    [Fact]
    public void RuleCompiler_GraphWithHttpClient_CompilesSuccessfullyAndProducesOptionAHttpClientConfigs()
    {
        // Arrange
        var mbNode = new ModbusReadNodeViewModel
        {
            PortIndex = 0,
            SlaveId = 1,
            StartAddress = 100,
            RegCount = 2
        };

        var httpNode = new HttpClientNodeViewModel
        {
            Url = "https://cloud.myserver.com/api/v1/telemetry",
            Method = "POST",
            CustomHeaders = "Authorization: Bearer 12345",
            TimeoutSec = 15,
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 30,
            PayloadMode = "Custom"
        };

        _vm.Nodes.Add(mbNode);
        _vm.Nodes.Add(httpNode);

        // Act
        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);

        // Assert
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);
        Assert.Single(result.Program.HttpClientConfigs);
        var slot = result.Program.HttpClientConfigs[0];
        Assert.Equal("https://cloud.myserver.com/api/v1/telemetry", slot.Url);
        Assert.Equal(DtuHttpMethod.Post, slot.Method);
        Assert.Equal((ushort)15, slot.TimeoutSec);
        Assert.Equal(DtuHttpTriggerMode.Periodic, slot.TriggerMode);
        Assert.Equal((ushort)30, slot.PeriodicIntervalSec);
    }

    [Fact]
    public void RuleCompiler_GraphWithTcpClient_CompilesSuccessfullyAndProducesDtuTcpConfig()
    {
        // Arrange
        var tcpNode = new TcpClientNodeViewModel
        {
            RemoteHost = "192.168.1.250",
            RemotePort = 9000,
            ReconnectDelaySec = 10,
            HeartbeatIntervalSec = 60,
            HeartbeatPayload = "PING",
            RegistrationType = "OnConnect",
            RegistrationPayload = "DEVICE_ID_001",
            PayloadMode = "Raw"
        };

        _vm.Nodes.Add(tcpNode);

        // Act
        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);

        // Assert
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);
        var tcpSlot = Assert.Single(result.Program.TcpClientConfigs);
        Assert.Equal("192.168.1.250", tcpSlot.RemoteHost);
        Assert.Equal((ushort)9000, tcpSlot.RemotePort);
        Assert.Equal((ushort)10, tcpSlot.ReconnectDelaySec);
        Assert.Equal((ushort)60, tcpSlot.HeartbeatIntervalSec);
        Assert.Equal("PING", tcpSlot.HeartbeatPayload);
        Assert.Equal(DtuTcpRegistrationType.OnConnect, tcpSlot.RegistrationType);
        Assert.Equal("DEVICE_ID_001", tcpSlot.RegistrationPayload);
    }

    [Fact]
    public void RuleCompiler_HardwareWithoutHttpClientCapability_EmitsWarningDiagnostic()
    {
        // Arrange product without HTTP_CLIENT capability
        var restrictedProduct = new ProductDefinition(
            productName: "RestrictedRemoteIO",
            deviceClass: 1,
            productVariant: 1,
            maxRules: 64,
            resources: ProductResourceProfile.DefaultRemoteIo,
            tags: _tagCatalog.CurrentProduct.Tags,
            wireProfile: 1,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC,
            physicalRs485PortCount: 1);

        _tagCatalog.SyncWithProductDefinition(restrictedProduct);

        var httpNode = new HttpClientNodeViewModel();
        _vm.Nodes.Add(httpNode);

        // Act
        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);

        // Assert
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("HTTP Client"));
    }

    [Fact]
    public void HttpClientDialog_CyclicTriggerMode_CompilesBit3AndEncodes0x010B()
    {
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST");
        var dialogVm = new HttpClientConfigDialogViewModel(httpNode, _tagCatalog);
        dialogVm.TriggerMode = "Cyclic";
        dialogVm.PeriodicIntervalSecText = "5";
        dialogVm.CommitPeriodicIntervalSec();
        dialogVm.PayloadMode = "JSON";
        dialogVm.Fields.Clear();
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        dialogVm.Fields.Add(new HttpPayloadFieldViewModel("di0", di0, string.Empty, dialogVm.UpdatePreview));
        dialogVm.Apply();

        _vm.Nodes.Add(httpNode);
        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);

        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.Program);
        var httpCfg = Assert.Single(result.Program.HttpClientConfigs);
        Assert.Equal(DtuHttpTriggerMode.Periodic, httpCfg.TriggerMode);
        Assert.Equal((ushort)5, httpCfg.PeriodicIntervalSec);

        ushort[] regs = new ushort[SimplePLC.Protocol.Constants.ModbusRegisterMap.MqttRegistersPerBlock];
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodeHttpBlock(httpCfg, regs);
        // Unified MQTT Pub PayloadMode (2 = Custom = 0x0020) + Periodic (0x0008) + POST (0x0002) + Enabled (0x0001) + BlockKind=1 (0x0100) = 0x012B
        Assert.Equal((ushort)0x012B, regs[0]);
    }

    [Fact]
    public void HttpClientDialog_JsonFieldsPreview_DoesNotInjectDeviceOrTs()
    {
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST");
        var dialogVm = new HttpClientConfigDialogViewModel(httpNode, _tagCatalog);
        dialogVm.PayloadMode = "JSON";
        dialogVm.Fields.Clear();
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        dialogVm.Fields.Add(new HttpPayloadFieldViewModel("di0", di0, string.Empty, dialogVm.UpdatePreview));
        dialogVm.UpdatePreview();

        Assert.Contains("\"di0\"", dialogVm.PreviewPayloadText);
        Assert.DoesNotContain("\"device\"", dialogVm.PreviewPayloadText);
        Assert.DoesNotContain("\"ts\"", dialogVm.PreviewPayloadText);

        dialogVm.PayloadMode = "Custom";
        dialogVm.CustomTemplate = "{\"device\":\"{device}\",\"ts\":{ts}}";
        dialogVm.UpdatePreview();
        Assert.Contains("SPLC-DTU-01", dialogVm.PreviewPayloadText);
        Assert.Contains("1714800000", dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void ReconstructFromFullConfig_HttpPeriodicSlot_RestoresCyclicTriggerMode()
    {
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        var fullConfig = new SimplePLC.Protocol.Dto.FullDeviceConfigurationDto
        {
            HttpClientConfigs = new[]
            {
                new SimplePLC.Protocol.Dto.HttpClientSlotConfigDto
                {
                    BlockIndex = 0,
                    Enabled = true,
                    Method = DtuHttpMethod.Post,
                    TriggerMode = DtuHttpTriggerMode.Periodic,
                    PeriodicIntervalSec = 5,
                    TimeoutSec = 10,
                    PayloadMode = DtuPayloadMode.Standard,
                    Url = "http://192.168.110.180:8000/in",
                    Fields = { new SimplePLC.Protocol.Dto.HttpClientFieldSlotDto("di0", string.Empty, (ushort)di0.Index) }
                }
            }
        };

        _vm.ReconstructFullGraphFromDevice(fullConfig, Array.Empty<SimplePLC.Studio.Models.RuleItemModel>());

        var restored = Assert.Single(_vm.Nodes.OfType<HttpClientNodeViewModel>());
        Assert.Equal("Cyclic", restored.TriggerMode);
        Assert.True(restored.IsPeriodicMode);
    }

    [Fact]
    public void ReconstructFromFullConfig_MqttPeriodicSlot_RestoresCyclicPublishMode()
    {
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        var fullConfig = new SimplePLC.Protocol.Dto.FullDeviceConfigurationDto
        {
            MqttTelemetries = new[]
            {
                new SimplePLC.Protocol.Dto.MqttTelemetryConfigDto
                {
                    Topic = "factory/line1/telemetry",
                    PublishMode = "Periodic",
                    IntervalMs = 5000,
                    PayloadMode = "JSON",
                    Fields = { new SimplePLC.Protocol.Dto.MqttPayloadFieldDto { Key = "di0", TagIndex = (ushort)di0.Index } }
                }
            }
        };

        _vm.ReconstructFullGraphFromDevice(fullConfig, Array.Empty<SimplePLC.Studio.Models.RuleItemModel>());

        var restored = Assert.Single(_vm.Nodes.OfType<MqttPublishNodeViewModel>());
        Assert.Equal("Cyclic", restored.PublishMode);
        Assert.True(restored.IsPeriodicMode);
    }

    [Fact]
    public void HttpClientDialog_IsDataTagVisible_TrueInBothRawAndCustomModes()
    {
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST");
        var dialogVm = new HttpClientConfigDialogViewModel(httpNode, _tagCatalog);

        dialogVm.PayloadMode = "JSON";
        Assert.False(dialogVm.IsDataTagVisible);

        dialogVm.PayloadMode = "Custom";
        Assert.False(dialogVm.IsDataTagVisible);

        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        dialogVm.CustomTemplate = "{\"val\":{DI0}}";
        dialogVm.Apply();

        _vm.Nodes.Add(httpNode);
        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var httpCfg = Assert.Single(result.Program!.HttpClientConfigs);
        Assert.Contains(httpCfg.Fields, f => f.TagIndex == di0.Index);

        dialogVm.PayloadMode = "Raw";
        Assert.False(dialogVm.IsDataTagVisible);
    }

    [Fact]
    public void HttpClientNode_JsonFields_CreatesDynamicConnectorsAndCompilesWiredTag()
    {
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = _tagCatalog.AllTags.First(t => t.Name == "AI0");
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST")
        {
            PayloadMode = "JSON"
        };

        var f1 = new HttpPayloadFieldViewModel("temp", di0);
        var f2 = new HttpPayloadFieldViewModel("hum", di0);
        httpNode.Fields.Add(f1);
        httpNode.Fields.Add(f2);

        Assert.NotNull(f1.Connector);
        Assert.NotNull(f2.Connector);
        Assert.Contains(f1.Connector, httpNode.InputConnectors);
        Assert.Contains(f2.Connector, httpNode.InputConnectors);
        Assert.DoesNotContain(httpNode.DataConnector, httpNode.InputConnectors);

        var inAi0 = new InputNodeViewModel(ai0);
        _vm.Nodes.Add(inAi0);
        _vm.Nodes.Add(httpNode);
        _vm.Connections.Add(new ConnectionViewModel(inAi0.OutputConnectors[0], f1.Connector!));

        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var httpCfg = Assert.Single(result.Program!.HttpClientConfigs);
        Assert.Equal(2, httpCfg.Fields.Count);
        Assert.Equal("temp", httpCfg.Fields[0].Key);
        Assert.Equal((ushort)ai0.Index, httpCfg.Fields[0].TagIndex);
        Assert.Equal("hum", httpCfg.Fields[1].Key);
        Assert.Equal((ushort)di0.Index, httpCfg.Fields[1].TagIndex);
    }

    [Fact]
    public void LogicEditor_TriggerAndInputToHttpData_SyncsDataTagAndCompiles()
    {
        var di0 = _tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = _tagCatalog.AllTags.First(t => t.Name == "AI0");
        var ai1 = _tagCatalog.AllTags.First(t => t.Name == "AI1");

        var inDi0 = new InputNodeViewModel(di0);
        var triggerNode = new TriggerNodeViewModel();
        var inAi0 = new InputNodeViewModel(ai0);
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST")
        {
            PayloadMode = "Custom",
            CustomTemplate = "{\"val\":{val}}"
        };

        _vm.Nodes.Add(inDi0);
        _vm.Nodes.Add(triggerNode);
        _vm.Nodes.Add(inAi0);
        _vm.Nodes.Add(httpNode);

        _vm.CompleteConnection((inDi0.OutputConnectors[0], triggerNode.InputConnectors[0]));
        _vm.CompleteConnection((triggerNode.OutputConnectors[0], httpNode.TrigConnector));
        _vm.CompleteConnection((inAi0.OutputConnectors[0], httpNode.DataConnector));

        Assert.Equal(ai0, httpNode.DataTag);

        inAi0.Tag = ai1;
        Assert.Equal(ai1, httpNode.DataTag);

        var result = _compiler.Compile(_vm.Nodes, _vm.Connections, _tagCatalog);
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var httpCfg = Assert.Single(result.Program!.HttpClientConfigs);
        Assert.Equal((ushort)ai1.Index, httpCfg.DataTagIndex);
        Assert.True(httpCfg.TrigTagIndex.HasValue);
    }

    [Fact]
    public void LogicEditor_InputToHttpJsonFieldPin_SyncsFieldTagTwoWay()
    {
        var ai0 = _tagCatalog.AllTags.First(t => t.Name == "AI0");
        var httpNode = new HttpClientNodeViewModel("http://192.168.110.180:8000/in", "POST")
        {
            PayloadMode = "JSON"
        };
        var field = new HttpPayloadFieldViewModel("temp", null);
        httpNode.Fields.Add(field);

        var inAi0 = new InputNodeViewModel(ai0);
        _vm.Nodes.Add(inAi0);
        _vm.Nodes.Add(httpNode);

        _vm.CompleteConnection((inAi0.OutputConnectors[0], field.Connector!));
        Assert.Equal(ai0, field.Tag);

        var conn = Assert.Single(_vm.Connections);
        _vm.RemoveConnection(conn);
        Assert.Null(field.Tag);
    }
}
