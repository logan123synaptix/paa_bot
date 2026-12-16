using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SimplePLC.Application.UseCases;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests kiểm thử toàn diện lưu/nạp `.synx`, Copy/Paste, tái tạo từ thiết bị (Upload Symmetry)
/// và Preflight Validation cho 2 block <see cref="HttpClientNodeViewModel"/> và <see cref="TcpClientNodeViewModel"/>.
/// </summary>
[Collection("AppServicesDeployTests")]
public class HttpTcpProjectPersistenceAndUploadTests
{
    [Fact]
    public void ExportAndLoadGraphData_HttpClientNode_PreservesFieldsTemplateAndDataTag()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");

        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var httpNode = new HttpClientNodeViewModel("https://api.example.com/v1/data", "PUT")
        {
            CustomHeaders = "X-Api-Key: secret123",
            TimeoutSec = 15,
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 10,
            PayloadMode = "JSON",
            CustomTemplate = "{\"temp\":{val}}",
            DataTag = vreg0
        };
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "temperature", Tag = vreg0, Unit = "C" });
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "door", Tag = di0, Unit = "" });
        logicEditor.Nodes.Add(httpNode);

        // Act
        var (exportedNodes, exportedConns) = logicEditor.ExportGraphData();
        var reloadedEditor = new LogicEditorViewModel(tagCatalog);
        reloadedEditor.LoadGraphData(exportedNodes, exportedConns);

        // Assert
        var reloadedHttp = Assert.IsType<HttpClientNodeViewModel>(Assert.Single(reloadedEditor.Nodes));
        Assert.Equal("https://api.example.com/v1/data", reloadedHttp.Url);
        Assert.Equal("PUT", reloadedHttp.Method);
        Assert.Equal("X-Api-Key: secret123", reloadedHttp.CustomHeaders);
        Assert.Equal((ushort)15, reloadedHttp.TimeoutSec);
        Assert.Equal("Periodic", reloadedHttp.TriggerMode);
        Assert.Equal((ushort)10, reloadedHttp.PeriodicIntervalSec);
        Assert.Equal("JSON", reloadedHttp.PayloadMode);
        Assert.Equal("{\"temp\":{val}}", reloadedHttp.CustomTemplate);
        Assert.Same(vreg0, reloadedHttp.DataTag);

        Assert.Equal(2, reloadedHttp.Fields.Count);
        Assert.Equal("temperature", reloadedHttp.Fields[0].Key);
        Assert.Same(vreg0, reloadedHttp.Fields[0].Tag);
        Assert.Equal("C", reloadedHttp.Fields[0].Unit);
        Assert.Equal("door", reloadedHttp.Fields[1].Key);
        Assert.Same(di0, reloadedHttp.Fields[1].Tag);
    }

    [Fact]
    public void ExportAndLoadGraphData_TcpClientNode_PreservesTemplateFramingAndDataTag()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vreg1 = tagCatalog.AllTags.First(t => t.Name == "VREG1");

        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var tcpNode = new TcpClientNodeViewModel("tcp.factory.local", 9100)
        {
            ReconnectDelaySec = 8,
            HeartbeatIntervalSec = 45,
            HeartbeatPayload = "ALIVE",
            RegistrationType = "PrependToEveryPacket",
            RegistrationPayload = "GW_01",
            PayloadMode = "Custom",
            CustomTemplate = "VAL={val}",
            DataTag = vreg1
        };
        logicEditor.Nodes.Add(tcpNode);

        // Act
        var (exportedNodes, exportedConns) = logicEditor.ExportGraphData();
        var reloadedEditor = new LogicEditorViewModel(tagCatalog);
        reloadedEditor.LoadGraphData(exportedNodes, exportedConns);

        // Assert
        var reloadedTcp = Assert.IsType<TcpClientNodeViewModel>(Assert.Single(reloadedEditor.Nodes));
        Assert.Equal("tcp.factory.local", reloadedTcp.RemoteHost);
        Assert.Equal((ushort)9100, reloadedTcp.RemotePort);
        Assert.Equal((ushort)8, reloadedTcp.ReconnectDelaySec);
        Assert.Equal((ushort)45, reloadedTcp.HeartbeatIntervalSec);
        Assert.Equal("ALIVE", reloadedTcp.HeartbeatPayload);
        Assert.Equal("PrependToEveryPacket", reloadedTcp.RegistrationType);
        Assert.Equal("GW_01", reloadedTcp.RegistrationPayload);
        Assert.Equal("Custom", reloadedTcp.PayloadMode);
        Assert.Equal("VAL={val}", reloadedTcp.CustomTemplate);
        Assert.Same(vreg1, reloadedTcp.DataTag);
    }

    [Fact]
    public void CopyAndPaste_HttpAndTcpNodes_PreservesAllExtendedProperties()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var httpNode = new HttpClientNodeViewModel("https://copy.example.com/ingest", "POST")
        {
            IsSelected = true
        };
        httpNode.Fields.Add(new HttpPayloadFieldViewModel { Key = "pressure", Tag = vreg0, Unit = "bar" });

        var tcpNode = new TcpClientNodeViewModel("10.0.0.50", 7000)
        {
            CustomTemplate = "TCP:{val}",
            IsSelected = true
        };

        logicEditor.Nodes.Add(httpNode);
        logicEditor.Nodes.Add(tcpNode);

        // Act
        logicEditor.Copy();
        logicEditor.Paste();

        // Assert
        Assert.Equal(4, logicEditor.Nodes.Count);
        var pastedHttp = Assert.IsType<HttpClientNodeViewModel>(logicEditor.Nodes[2]);
        var pastedField = Assert.Single(pastedHttp.Fields);
        Assert.Equal("pressure", pastedField.Key);
        Assert.Same(vreg0, pastedField.Tag);

        var pastedTcp = Assert.IsType<TcpClientNodeViewModel>(logicEditor.Nodes[3]);
        Assert.Equal("TCP:{val}", pastedTcp.CustomTemplate);
    }

    [Fact]
    public void ReconstructFullGraphFromDevice_WithDtuHttpAndTcpConfigs_ReconstructsNodesOnCanvas()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var ruleTableVm = new RuleTableViewModel(tagCatalog);
        var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);

        var fullConfig = new FullDeviceConfigurationDto
        {
            DtuConfig = new DtuConfigDto
            {
                Enabled = true,
                UplinkMode = DtuUplinkMode.Http,
                PayloadMode = DtuPayloadMode.Custom,
                TcpConfig = new DtuTcpConfigDto
                {
                    Enabled = true,
                    SocketMode = DtuTcpSocketMode.Client,
                    RemoteHost = "192.168.10.20",
                    RemotePort = 9999,
                    ReconnectDelaySec = 7,
                    HeartbeatIntervalSec = 25,
                    HeartbeatPayload = "HB",
                    RegistrationType = DtuTcpRegistrationType.OnConnect,
                    RegistrationPayload = "REG_01"
                }
            },
            HttpClientConfigs = new[]
            {
                new HttpClientSlotConfigDto
                {
                    BlockIndex = 0,
                    Enabled = true,
                    Method = DtuHttpMethod.Put,
                    Url = "https://cloud.example.com/api",
                    CustomHeaders = "Authorization: Bearer abc",
                    TimeoutSec = 20,
                    PeriodicIntervalSec = 15,
                    TriggerMode = DtuHttpTriggerMode.Periodic,
                    PayloadMode = DtuPayloadMode.Custom
                }
            }
        };

        // Act
        logicEditor.ReconstructFullGraphFromDevice(fullConfig, ruleTableVm.Rules);

        // Assert
        var httpNode = Assert.Single(logicEditor.Nodes.OfType<HttpClientNodeViewModel>());
        Assert.Equal("https://cloud.example.com/api", httpNode.Url);
        Assert.Equal("PUT", httpNode.Method);
        Assert.Equal("Authorization: Bearer abc", httpNode.CustomHeaders);
        Assert.Equal((ushort)20, httpNode.TimeoutSec);
        Assert.Equal((ushort)15, httpNode.PeriodicIntervalSec);
        Assert.Equal("Cyclic", httpNode.TriggerMode);

        var tcpNode = Assert.Single(logicEditor.Nodes.OfType<TcpClientNodeViewModel>());
        Assert.Equal("192.168.10.20", tcpNode.RemoteHost);
        Assert.Equal((ushort)9999, tcpNode.RemotePort);
        Assert.Equal((ushort)7, tcpNode.ReconnectDelaySec);
        Assert.Equal((ushort)25, tcpNode.HeartbeatIntervalSec);
        Assert.Equal("HB", tcpNode.HeartbeatPayload);
        Assert.Equal("OnConnect", tcpNode.RegistrationType);
        Assert.Equal("REG_01", tcpNode.RegistrationPayload);
    }

    [Fact]
    public async Task DeployViewModel_Preflight_BlocksInvalidHttpUrlOver64Chars()
    {
        // Arrange
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            var invalidHttpNode = new HttpClientNodeViewModel
            {
                Url = "https://example.com/" + new string('a', 115) // 135 chars > 128
            };
            logicEditor.Nodes.Add(invalidHttpNode);
            logicEditor.CompileNow();

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM)
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                new RuleTableViewModel(tagCatalog),
                logicEditor,
                null,
                () => metadata);

            // Act
            await deployVm.StartDeployAsync();

            // Assert
            Assert.Equal(DeployState.Failed, deployVm.DeployState);
            Assert.Contains("87", deployVm.PreflightSummary);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public async Task DeployViewModel_Preflight_BlocksInvalidHttpHeadersOver56Chars()
    {
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            logicEditor.Nodes.Add(new HttpClientNodeViewModel
            {
                Url = "https://api.example.com/ingest",
                CustomHeaders = "Authorization: Bearer " + new string('x', 112) // 134 chars > 128
            });
            logicEditor.CompileNow();

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM)
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                new RuleTableViewModel(tagCatalog),
                logicEditor,
                null,
                () => metadata);

            await deployVm.StartDeployAsync();

            Assert.Equal(DeployState.Failed, deployVm.DeployState);
            Assert.Contains("[DTU HTTP]", deployVm.PreflightSummary);
            Assert.Contains("95", deployVm.PreflightSummary);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Theory]
    [InlineData("HostOver64", "10.0.0.1", "PING", "REG")]
    [InlineData("ValidHost", "10.0.0.1", "HEARTBEAT_OVER_16", "REG")]
    [InlineData("ValidHost", "10.0.0.1", "PING", "REGISTRATION_PAYLOAD_EXCEEDS_32_CHARS")]
    public async Task DeployViewModel_Preflight_BlocksInvalidTcpFieldsExceedingWireLimits(
        string mode, string host, string heartbeat, string registration)
    {
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            string actualHost = mode == "HostOver64" ? new string('h', 65) : host;
            logicEditor.Nodes.Add(new TcpClientNodeViewModel(actualHost, 9000)
            {
                HeartbeatPayload = heartbeat,
                RegistrationPayload = registration
            });
            logicEditor.CompileNow();

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM)
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                new RuleTableViewModel(tagCatalog),
                logicEditor,
                null,
                () => metadata);

            await deployVm.StartDeployAsync();

            Assert.Equal(DeployState.Failed, deployVm.DeployState);
            Assert.Contains("[DTU TCP]", deployVm.PreflightSummary);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public async Task DeployViewModel_ValidBoundaryHttpAndTcpNodes_DeploysAndReadsBackDtuConfigAccurately()
    {
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            string url64 = "https://iot.synaptix.vn/" + new string('u', 40);      // exact 64
            string hdr56 = "X-Api-Key: " + new string('k', 45);                   // exact 56
            string host63 = new string('s', 59) + ".net";                         // exact 63
            string hb15 = new string('H', 15);                                    // exact 15
            string reg31 = new string('R', 31);                                   // exact 31

            logicEditor.Nodes.Add(new HttpClientNodeViewModel(url64, "PUT")
            {
                CustomHeaders = hdr56,
                TimeoutSec = 12,
                PeriodicIntervalSec = 20,
                TriggerMode = "Periodic"
            });
            logicEditor.Nodes.Add(new TcpClientNodeViewModel(host63, 9500)
            {
                ReconnectDelaySec = 6,
                HeartbeatIntervalSec = 25,
                HeartbeatPayload = hb15,
                RegistrationType = "OnConnect",
                RegistrationPayload = reg31
            });
            logicEditor.CompileNow();

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM | SPLC_HardwareCapabilities.TCP_CLIENT),
                DtuConfig = new DtuConfigModel { Enabled = true, UplinkMode = "Http" }
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                new RuleTableViewModel(tagCatalog),
                logicEditor,
                null,
                () => metadata)
            {
                StepDelayMs = 0
            };

            await deployVm.StartDeployAsync();

            Assert.Equal(DeployState.Success, deployVm.DeployState);

            var reader = new RuleTableReader(fakeClient);
            var readHttp = await reader.ReadActiveHttpClientConfigsAsync(1);
            Assert.Single(readHttp);
            Assert.Equal(url64, readHttp[0].Url);
            Assert.Equal($"Content-Type: application/json\n{hdr56}", readHttp[0].CustomHeaders);
            Assert.Equal(DtuHttpMethod.Put, readHttp[0].Method);

            var readTcp = await reader.ReadActiveTcpClientConfigsAsync(1);
            Assert.Single(readTcp);
            Assert.Equal(host63, readTcp[0].RemoteHost);
            Assert.Equal((ushort)9500, readTcp[0].RemotePort);
            Assert.Equal(hb15, readTcp[0].HeartbeatPayload);
            Assert.Equal(DtuTcpRegistrationType.OnConnect, readTcp[0].RegistrationType);
            Assert.Equal(reg31, readTcp[0].RegistrationPayload);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public async Task OptionA_MultiHttp_CompileDeployAndUploadF6_ReconstructsFieldsCustomTemplateAnd128CharLimits()
    {
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
            string url75 = "https://api.plant-edge.io/v2/ingest/line1?" + new string('q', 33);
            string hdr60 = "Authorization: Bearer " + new string('k', 38);

            var http1 = new HttpClientNodeViewModel(url75, "POST")
            {
                CustomHeaders = hdr60,
                PayloadMode = "JSON",
                TriggerMode = "Periodic",
                PeriodicIntervalSec = 10
            };
            http1.Fields.Add(new HttpPayloadFieldViewModel { Key = "temp_c", Tag = vreg0 });

            var http2 = new HttpClientNodeViewModel("https://webhook.site/backup-hook", "PUT")
            {
                CustomHeaders = "X-Api-Key: secret-123",
                PayloadMode = "Custom",
                CustomTemplate = "{\"val\":{val}}",
                DataTag = vreg0
            };

            logicEditor.Nodes.Add(http1);
            logicEditor.Nodes.Add(http2);
            logicEditor.CompileNow();
            Assert.Equal(CompileState.Valid, logicEditor.CompileState);
            Assert.Equal(2, logicEditor.CurrentProgram!.HttpClientConfigs.Count);

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM),
                DtuConfig = new DtuConfigModel { Enabled = true, UplinkMode = "Http" }
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                new RuleTableViewModel(tagCatalog),
                logicEditor,
                null,
                () => metadata)
            { StepDelayMs = 0 };

            await deployVm.StartDeployAsync();
            Assert.Equal(DeployState.Success, deployVm.DeployState);

            // Upload F6 -> Reconstruct into fresh LogicEditorViewModel
            var reader = new RuleTableReader(fakeClient);
            var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);
            Assert.Equal(2, fullConfig.HttpClientConfigs.Count);
            var uploadedEditor = new LogicEditorViewModel(tagCatalog);
            uploadedEditor.ReconstructFullGraphFromDevice(fullConfig, Array.Empty<RuleItemModel>());

            var uploadedHttps = uploadedEditor.Nodes.OfType<HttpClientNodeViewModel>().ToList();
            Assert.Equal(2, uploadedHttps.Count);
            Assert.Equal(url75, uploadedHttps[0].Url);
            Assert.Equal($"Content-Type: application/json\n{hdr60}", uploadedHttps[0].CustomHeaders);
            Assert.Equal("JSON", uploadedHttps[0].PayloadMode);
            Assert.Single(uploadedHttps[0].Fields);
            Assert.Equal("temp_c", uploadedHttps[0].Fields[0].Key);
            Assert.Equal(vreg0.Index, uploadedHttps[0].Fields[0].Tag?.Index);
            Assert.Equal("https://webhook.site/backup-hook", uploadedHttps[1].Url);
            Assert.Equal("Custom", uploadedHttps[1].PayloadMode);
            Assert.Equal("{\"val\":{val}}", uploadedHttps[1].CustomTemplate);
            Assert.Equal(vreg0.Index, uploadedHttps[1].DataTag?.Index);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void F6Upload_MqttPubFlatJson_ReconstructsFieldBuilderRows()
    {
        var tagCatalog = new TagCatalogViewModel();
        var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
        var ai0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.AnalogInput);

        var full = new FullDeviceConfigurationDto
        {
            MqttTelemetries = new[]
            {
                new MqttTelemetryConfigDto
                {
                    Topic = "factory/line1",
                    PayloadMode = "Custom",
                    CustomTemplate = "{\"device\":\"{device}\",\"ts\":{ts},\"values\":{\"temp\":{val1},\"flow\":{val2}}}",
                    Fields = new List<MqttPayloadFieldDto>
                    {
                        new() { Key = $"tag_{ai0.Index}", TagIndex = (ushort)ai0.Index },
                        new() { Key = $"tag_{vreg0.Index}", TagIndex = (ushort)vreg0.Index }
                    }
                }
            }
        };

        var editor = new LogicEditorViewModel(tagCatalog);
        editor.ReconstructFullGraphFromDevice(full, Array.Empty<RuleItemModel>());
        var mqtt = Assert.Single(editor.Nodes.OfType<MqttPublishNodeViewModel>());
        Assert.Equal("JSON", mqtt.PayloadMode);
        Assert.True(mqtt.IncludeDevice);
        Assert.True(mqtt.IncludeTimestamp);
        Assert.True(mqtt.WrapValues);
        Assert.Equal(2, mqtt.Fields.Count);
        Assert.Equal("temp", mqtt.Fields[0].Key);
        Assert.Equal(ai0.Index, mqtt.Fields[0].Tag?.Index);
        Assert.Equal("flow", mqtt.Fields[1].Key);
        Assert.Equal(vreg0.Index, mqtt.Fields[1].Tag?.Index);
    }

    [Fact]
    public void HttpClientNode_CustomTemplate_SynchronizesVal1Val2ConnectorsAndCompilesWiredTags()
    {
        var tagCatalog = new TagCatalogViewModel();
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");

        var editor = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var httpNode = new HttpClientNodeViewModel("http://192.168.1.50:8000/in", "POST")
        {
            PayloadMode = "Custom",
            CustomTemplate = "{\"t\":{val1},\"h\":{val2}}"
        };

        Assert.Equal(2, httpNode.CustomConnectors.Count);
        Assert.Contains(httpNode.InputConnectors, c => c.Title == "val1");
        Assert.Contains(httpNode.InputConnectors, c => c.Title == "val2");
        Assert.DoesNotContain(httpNode.InputConnectors, c => c == httpNode.DataConnector);

        var inAi0 = new InputNodeViewModel(ai0);
        var inVreg0 = new InputNodeViewModel(vreg0);
        editor.Nodes.Add(httpNode);
        editor.Nodes.Add(inAi0);
        editor.Nodes.Add(inVreg0);

        editor.CompleteConnection((inAi0.OutputConnectors[0], httpNode.CustomConnectors[0]));
        editor.CompleteConnection((inVreg0.OutputConnectors[0], httpNode.CustomConnectors[1]));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, tagCatalog);
        Assert.True(result.IsValid, string.Join("; ", result.Diagnostics.Select(d => d.Message)));

        var slot = Assert.Single(result.Program!.HttpClientConfigs);
        Assert.Equal(2, slot.Fields.Count);
        Assert.Equal((ushort)ai0.Index, slot.Fields[0].TagIndex);
        Assert.Equal((ushort)vreg0.Index, slot.Fields[1].TagIndex);

        // Removing {val2} from CustomTemplate must automatically remove val2 pin
        httpNode.CustomTemplate = "{\"t\":{val1}}";
        Assert.Single(httpNode.CustomConnectors);
        Assert.DoesNotContain(httpNode.InputConnectors, c => c.Title == "val2");
    }

    [Fact]
    public void OptionA_SharedOutboundCapacity_Exceeding16Blocks_EmitsCompileError()
    {
        bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var dtuProduct, out _,
            hardwareCapabilities: SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT);
        Assert.True(built);

        var tagCatalog = new TagCatalogViewModel();
        var nodes = new List<GraphNodeViewModel>();
        for (int i = 0; i < 10; i++)
            nodes.Add(new MqttPublishNodeViewModel(null, $"plant/p{i}"));
        for (int i = 0; i < 7; i++)
            nodes.Add(new HttpClientNodeViewModel($"https://api.example.com/h{i}", "POST"));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var result = compiler.Compile(nodes, Array.Empty<ConnectionViewModel>(), tagCatalog, dtuProduct!);

        Assert.Contains(result.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error && d.Message.Contains("16"));
    }

    [Fact]
    public async Task RuleTableViewModel_SyncFromProgramAndDeviceUpload_PopulatesHttpServicesTabAndFixesDeployableCount()
    {
        var fakeClient = new FakeModbusClient();
        fakeClient.Simulator.SetHardwareCapabilities(
            SPLC_HardwareCapabilities.BASE_LOGIC |
            SPLC_HardwareCapabilities.MQTT_PUB |
            SPLC_HardwareCapabilities.HTTP_CLIENT |
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM |
            SPLC_HardwareCapabilities.TCP_CLIENT);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);
            logicEditor.Nodes.Clear();

            for (int i = 0; i < 16; i++)
            {
                logicEditor.Nodes.Add(new HttpClientNodeViewModel($"https://api.example.com/slot/{i}", i % 2 == 0 ? "POST" : "PUT")
                {
                    TriggerMode = "Periodic",
                    PeriodicIntervalSec = (ushort)(5 + i)
                });
            }

            logicEditor.CompileNow();

            Assert.Equal(CompileState.Valid, logicEditor.CompileState);
            Assert.Equal(16, logicEditor.ValidRuleCount);
            Assert.Equal(16, ruleTableVm.HttpServiceCount);
            Assert.Equal("HTTP1", ruleTableVm.HttpServices[0].Id);
            Assert.Equal("Slot #0", ruleTableVm.HttpServices[0].SlotDisplay);
            Assert.Equal("HTTP16", ruleTableVm.HttpServices[15].Id);
            Assert.Equal("Slot #15", ruleTableVm.HttpServices[15].SlotDisplay);

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM),
                DtuConfig = new DtuConfigModel { Enabled = true, UplinkMode = "Http" }
            };

            var deployVm = new DeployViewModel(
                new DeployRulesUseCase(new RuleTableWriter(fakeClient)),
                ruleTableVm,
                logicEditor,
                null,
                () => metadata)
            { StepDelayMs = 0 };

            await deployVm.StartDeployAsync();
            Assert.Equal(DeployState.Success, deployVm.DeployState);

            var reader = new RuleTableReader(fakeClient);
            var fullConfig = await reader.ReadFullDeviceConfigurationAsync(1);
            ruleTableVm.UpdateSubsystemsFromDevice(fullConfig);
            Assert.Equal(16, ruleTableVm.HttpServiceCount);

            ruleTableVm.DeleteHttpServiceCommand.Execute(ruleTableVm.HttpServices[0]);
            Assert.Equal(15, logicEditor.Nodes.OfType<HttpClientNodeViewModel>().Count());
            Assert.Equal(15, ruleTableVm.HttpServiceCount);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void AutoSyncCompile_Exceeding16HttpBlocks_ReportsInvalidStateHighlightsOverflowNodesAndClearsRuleTable()
    {
        var prevProduct = AppServices.Instance.CurrentProduct;
        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.MQTT_PUB | SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);
            logicEditor.Nodes.Clear();

            var httpNodes = new List<HttpClientNodeViewModel>();
            for (int i = 0; i < 20; i++)
            {
                var node = new HttpClientNodeViewModel($"https://api.example.com/slot/{i}", "POST");
                httpNodes.Add(node);
                logicEditor.Nodes.Add(node);
            }

            // Simulate auto-sync authoring compile when dragging blocks onto Canvas
            logicEditor.CompileAndSaveRules(isAutoSync: true);

            Assert.Equal(CompileState.Invalid, logicEditor.CompileState);
            Assert.Contains(logicEditor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error && d.Message.Contains("16"));
            Assert.Equal(0, ruleTableVm.HttpServiceCount);

            for (int i = 0; i < 16; i++)
                Assert.False(httpNodes[i].HasError);
            for (int i = 16; i < 20; i++)
                Assert.True(httpNodes[i].HasError);

            // Remove the 4 overflow blocks and re-run auto-sync -> recovers cleanly to Valid with 16 rows
            for (int i = 16; i < 20; i++)
                logicEditor.Nodes.Remove(httpNodes[i]);

            logicEditor.CompileAndSaveRules(isAutoSync: true);

            Assert.Equal(CompileState.Valid, logicEditor.CompileState);
            Assert.Equal(16, logicEditor.ValidRuleCount);
            Assert.Equal(16, ruleTableVm.HttpServiceCount);
            for (int i = 0; i < 16; i++)
                Assert.False(httpNodes[i].HasError);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void AutoSyncCompile_MixedMqttAndHttpOverflow_AndModbusOverflow_HighlightsOnlyExcessNodes()
    {
        var prevProduct = AppServices.Instance.CurrentProduct;
        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.MQTT_PUB |
                                      SPLC_HardwareCapabilities.MQTT_SUB |
                                      SPLC_HardwareCapabilities.HTTP_CLIENT |
                                      SPLC_HardwareCapabilities.MODBUS_MASTER);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);

            // 1. Mixed 8 MQTT_PUB + 10 HTTP_CLIENT = 18 > 16 -> only last 2 HTTP_CLIENT nodes marked HasError
            logicEditor.Nodes.Clear();
            var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);
            var pubs = new List<MqttPublishNodeViewModel>();
            var https = new List<HttpClientNodeViewModel>();
            for (int i = 0; i < 8; i++)
            {
                var p = new MqttPublishNodeViewModel(vreg0, $"plant/p{i}");
                pubs.Add(p);
                logicEditor.Nodes.Add(p);
            }
            for (int i = 0; i < 10; i++)
            {
                var h = new HttpClientNodeViewModel($"https://api.example.com/h/{i}", "POST");
                https.Add(h);
                logicEditor.Nodes.Add(h);
            }

            logicEditor.CompileAndSaveRules(isAutoSync: true);
            Assert.Equal(CompileState.Invalid, logicEditor.CompileState);
            Assert.All(pubs, p => Assert.False(p.HasError));
            for (int i = 0; i < 8; i++) Assert.False(https[i].HasError);
            for (int i = 8; i < 10; i++) Assert.True(https[i].HasError);

            // 2. 5 ModbusRead > 4 -> only 5th marked HasError & RuleTable Modbus cleared
            logicEditor.Nodes.Clear();
            var mbReads = new List<ModbusReadNodeViewModel>();
            for (int i = 0; i < 5; i++)
            {
                var r = new ModbusReadNodeViewModel { PortIndex = 0, SlaveId = (byte)(i + 1) };
                mbReads.Add(r);
                logicEditor.Nodes.Add(r);
            }
            logicEditor.CompileAndSaveRules(isAutoSync: true);
            Assert.Equal(CompileState.Invalid, logicEditor.CompileState);
            Assert.Equal(0, ruleTableVm.ModbusCommandCount);
            for (int i = 0; i < 4; i++) Assert.False(mbReads[i].HasError, mbReads[i].ErrorMessage);
            Assert.True(mbReads[4].HasError);

            // 3. 5 ModbusWrite > 4 -> only 5th marked HasError
            logicEditor.Nodes.Clear();
            var mbWrites = new List<ModbusWriteNodeViewModel>();
            for (int i = 0; i < 5; i++)
            {
                var w = new ModbusWriteNodeViewModel { PortIndex = 0, SlaveId = (byte)(i + 1) };
                mbWrites.Add(w);
                logicEditor.Nodes.Add(w);
            }
            logicEditor.CompileAndSaveRules(isAutoSync: true);
            Assert.Equal(CompileState.Invalid, logicEditor.CompileState);
            for (int i = 0; i < 4; i++) Assert.False(mbWrites[i].HasError, mbWrites[i].ErrorMessage);
            Assert.True(mbWrites[4].HasError);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void HttpClientConfigDialog_Enforces8FieldsLimit_AndAutoRevertsInvalidNumbers()
    {
        var tagCatalog = new TagCatalogViewModel();
        var node = new HttpClientNodeViewModel("https://api.example.com/v1", "POST")
        {
            TimeoutSec = 15,
            PeriodicIntervalSec = 30
        };

        var dialogVm = new HttpClientConfigDialogViewModel(node, tagCatalog);
        // Dialog initializes 1 default field if empty; add up to 8 max
        for (int i = 0; i < 12; i++)
        {
            dialogVm.AddField();
        }
        Assert.Equal(SimplePLC.Domain.Models.BlockProtocolLimits.Default.MaxHttpFieldsPerSlot, dialogVm.Fields.Count);

        // Adversarial invalid numbers -> Keep raw text + Red error + Hard Block on Apply
        dialogVm.TimeoutSecText = "25.5";
        dialogVm.CommitTimeoutSecCommand.Execute(null);
        Assert.Equal("25.5", dialogVm.TimeoutSecText);
        Assert.Equal((ushort)15, dialogVm.TimeoutSec);
        Assert.True(dialogVm.HasTimeoutSecError);
        Assert.False(dialogVm.CanApply);

        dialogVm.PeriodicIntervalSecText = "abc";
        dialogVm.CommitPeriodicIntervalSecCommand.Execute(null);
        Assert.Equal("abc", dialogVm.PeriodicIntervalSecText);
        Assert.Equal((ushort)30, dialogVm.PeriodicIntervalSec);
        Assert.True(dialogVm.HasPeriodicIntervalSecError);

        // Tolerant normalization within valid 1..30s range: "25.0" -> "25"
        dialogVm.TimeoutSecText = "25.0";
        dialogVm.CommitTimeoutSecCommand.Execute(null);
        Assert.Equal("25", dialogVm.TimeoutSecText);
        Assert.Equal((ushort)25, dialogVm.TimeoutSec);
        Assert.False(dialogVm.HasTimeoutSecError);
    }

    [Fact]
    public void RuleTableDeleteSync_RemovesCanvasNodesAndRecompiles_AcrossModbusMqttFunctionBlockAndHttpTabs()
    {
        var prevProduct = AppServices.Instance.CurrentProduct;
        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                      SPLC_HardwareCapabilities.MODBUS_MASTER |
                                      SPLC_HardwareCapabilities.MQTT_PUB |
                                      SPLC_HardwareCapabilities.MQTT_SUB |
                                      SPLC_HardwareCapabilities.HTTP_CLIENT);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var ruleTableVm = new RuleTableViewModel(tagCatalog);
            var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTableVm);
            logicEditor.Nodes.Clear();

            var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var vreg0 = tagCatalog.AllTags.First(t => t.Kind == TagKind.VirtualRegister);

            var inDi0 = new InputNodeViewModel(di0);
            var timer = new TimerNodeViewModel("TON", null, null) { PresetMs = 500 };
            var actDo0 = new ActionNodeViewModel(do0) { ActionParam = 1 };

            logicEditor.Nodes.Add(inDi0);
            logicEditor.Nodes.Add(timer);
            logicEditor.Nodes.Add(actDo0);
            logicEditor.Connections.Add(new ConnectionViewModel(inDi0.OutputConnectors[0], timer.InputConnectors[0]));
            logicEditor.Connections.Add(new ConnectionViewModel(timer.OutputConnectors[0], actDo0.InputConnectors[0]));

            logicEditor.Nodes.Add(new ModbusReadNodeViewModel { PortIndex = 0, SlaveId = 1 });
            logicEditor.Nodes.Add(new MqttPublishNodeViewModel(vreg0, "plant/pub0"));
            logicEditor.Nodes.Add(new HttpClientNodeViewModel("https://api.example.com/hook", "POST"));

            logicEditor.CompileNow();
            Assert.Equal(CompileState.Valid, logicEditor.CompileState);
            Assert.Equal(1, ruleTableVm.ModbusCommandCount);
            Assert.Equal(1, ruleTableVm.MqttServiceCount);
            Assert.Equal(1, ruleTableVm.FunctionBlockCount);
            Assert.Equal(1, ruleTableVm.HttpServiceCount);

            // Delete from each tab -> must remove corresponding node from Canvas and recompile cleanly
            // Delete HttpServices first (while Timer+Action circuit is still valid), then Modbus, MQTT, and FunctionBlock
            ruleTableVm.DeleteHttpServiceCommand.Execute(ruleTableVm.HttpServices[0]);
            Assert.Empty(logicEditor.Nodes.OfType<HttpClientNodeViewModel>());
            Assert.Equal(0, ruleTableVm.HttpServiceCount);

            ruleTableVm.DeleteModbusCommandCommand.Execute(ruleTableVm.ModbusCommands[0]);
            Assert.Empty(logicEditor.Nodes.OfType<ModbusReadNodeViewModel>());
            Assert.Equal(0, ruleTableVm.ModbusCommandCount);

            ruleTableVm.DeleteMqttServiceCommand.Execute(ruleTableVm.MqttServices[0]);
            Assert.Empty(logicEditor.Nodes.OfType<MqttPublishNodeViewModel>());
            Assert.Equal(0, ruleTableVm.MqttServiceCount);

            ruleTableVm.DeleteFunctionBlockCommand.Execute(ruleTableVm.FunctionBlocks[0]);
            Assert.Empty(logicEditor.Nodes.OfType<TimerNodeViewModel>());
            Assert.Equal(0, ruleTableVm.FunctionBlockCount);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void LogicCompiler_WriteConflict_ModbusSlavePortConflict_ReadOnlyTarget_AndMathDivZero_AreBlocked()
    {
        bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var dtuProduct, out _,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                  SPLC_HardwareCapabilities.MODBUS_MASTER |
                                  SPLC_HardwareCapabilities.MODBUS_SLAVE |
                                  SPLC_HardwareCapabilities.MQTT_SUB);
        Assert.True(built);

        var tagCatalog = new TagCatalogViewModel();
        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        // 1. Read-only target (DI0) on ActionNode -> Error
        var inDi0 = new InputNodeViewModel(di0);
        var trig = new TriggerNodeViewModel();
        var actReadOnly = new ActionNodeViewModel(di0) { ActionParam = 1 };
        var resRo = compiler.Compile(
            new GraphNodeViewModel[] { inDi0, trig, actReadOnly },
            new[]
            {
                new ConnectionViewModel(inDi0.OutputConnectors[0], trig.InputConnectors[0]),
                new ConnectionViewModel(trig.OutputConnectors[0], actReadOnly.InputConnectors[0])
            },
            tagCatalog,
            dtuProduct!);
        Assert.Contains(resRo.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

        // 2. ModbusRead targeting Port 0 configured as Modbus Slave -> Error
        var mbRead = new ModbusReadNodeViewModel { PortIndex = 0, SlaveId = 1 };
        var ports = new List<ModbusPortConfigModel> { new() { PortIndex = 0, Role = "Slave" } };
        var resSlave = compiler.Compile(new GraphNodeViewModel[] { mbRead }, Array.Empty<ConnectionViewModel>(), tagCatalog, dtuProduct!, ports);
        Assert.Contains(resSlave.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

        // 3. Conflicting writers: two ActionNodes (SET + TOGGLE) on separate triggers writing the same DO0 -> WriteConflict Error
        var trig1 = new TriggerNodeViewModel();
        var trig2 = new TriggerNodeViewModel();
        var actDo1 = new ActionNodeViewModel(do0) { ActionParam = 1 };
        var actDo2 = new ActionNodeViewModel(do0) { ActionType = (SimplePLC.Studio.Models.ActionType)SimplePLC.Domain.Enums.ActionKind.ToggleTag };
        var resConflict = compiler.Compile(
            new GraphNodeViewModel[] { inDi0, trig1, trig2, actDo1, actDo2 },
            new[]
            {
                new ConnectionViewModel(inDi0.OutputConnectors[0], trig1.InputConnectors[0]),
                new ConnectionViewModel(trig1.OutputConnectors[0], actDo1.InputConnectors[0]),
                new ConnectionViewModel(inDi0.OutputConnectors[0], trig2.InputConnectors[0]),
                new ConnectionViewModel(trig2.OutputConnectors[0], actDo2.InputConnectors[0])
            },
            tagCatalog,
            dtuProduct!);
        Assert.Contains(resConflict.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
    }

    [Fact]
    public void HttpClientNode_ProjectSaveReloadRecompile_Preserves128CharStrings8FieldsAndTimeouts()
    {
        var tagCatalog = new TagCatalogViewModel();
        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        Assert.True(SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.DTU, 1, 2, SimplePLC.Domain.Builders.DeviceProfileBuilder.WireProfileV3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var dtuProduct, out _,
            hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC | SPLC_HardwareCapabilities.HTTP_CLIENT));

        string url79 = "https://api.synaptix.io/v3/" + new string('u', 79 - "https://api.synaptix.io/v3/".Length);
        string hdr63 = "Authorization: Bearer " + new string('h', 63 - "Authorization: Bearer ".Length);
        string tpl512 = "{\"v\":{val1},\"p\":\"" + new string('t', 512 - "{\"v\":{val1},\"p\":\"".Length - 2) + "\"}";

        var editor = new LogicEditorViewModel(tagCatalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var node = new HttpClientNodeViewModel(url79, "PUT")
        {
            CustomHeaders = hdr63,
            CustomTemplate = tpl512,
            TimeoutSec = 25,
            TriggerMode = "Periodic",
            PeriodicIntervalSec = 45,
            PayloadMode = "JSON"
        };
        var realTags = tagCatalog.AllTags.Where(t => t.Kind != TagKind.None).Take(8).ToList();
        for (int i = 0; i < 8; i++)
        {
            node.Fields.Add(new HttpPayloadFieldViewModel
            {
                Key = $"k{i}",
                Tag = realTags[i]
            });
        }
        editor.Nodes.Add(node);

        // Save (ExportGraphData + JSON roundtrip) -> Reload -> Recompile
        var (exportedNodes, exportedConns) = editor.ExportGraphData();
        string nodesJson = System.Text.Json.JsonSerializer.Serialize(exportedNodes);
        string connsJson = System.Text.Json.JsonSerializer.Serialize(exportedConns);
        var reloadedNodes = System.Text.Json.JsonSerializer.Deserialize<List<ProjectNodeData>>(nodesJson)!;
        var reloadedConns = System.Text.Json.JsonSerializer.Deserialize<List<ProjectConnectionData>>(connsJson)!;

        var reloadedEditor = new LogicEditorViewModel(tagCatalog);
        reloadedEditor.LoadGraphData(reloadedNodes, reloadedConns);

        var compileRes = compiler.Compile(reloadedEditor.Nodes, reloadedEditor.Connections, tagCatalog, dtuProduct!);
        Assert.True(compileRes.IsValid, string.Join("; ", compileRes.Diagnostics.Select(d => d.Message)));
        var slot = Assert.Single(compileRes.Program!.HttpClientConfigs);
        Assert.Equal(url79, slot.Url);
        Assert.Equal(hdr63, slot.CustomHeaders);
        Assert.Contains("\"k0\":{val1}", slot.CustomTemplate);
        Assert.Equal((ushort)25, slot.TimeoutSec);
        Assert.Equal((ushort)45, slot.PeriodicIntervalSec);
        Assert.Equal(8, slot.Fields.Count);
    }

    [Fact]
    public void LogicEditorAndRuleTable_WeakReference_NoMemoryLeakAfterGarbageCollection()
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference CreateAndDisposeEditor()
        {
            var tagCatalog = new TagCatalogViewModel();
            var ruleTable = new RuleTableViewModel(tagCatalog);
            var editor = new LogicEditorViewModel(tagCatalog, ruleTable) { DebounceDelayMs = 0 };
            editor.Nodes.Add(new HttpClientNodeViewModel { Url = "https://leak.test/v1" });
            var wr = new WeakReference(editor);
            editor.Dispose();
            return wr;
        }

        var weakRef = CreateAndDisposeEditor();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weakRef.IsAlive);
    }

    [Fact]
    public void DeployViewModel_FormatDeployErrorMessage_LocalizesCommitError7FlashInEnAndVi()
    {
        var origLang = LocalizationService.Instance.CurrentLanguage;
        try
        {
            var flashResult = new SimplePLC.Application.Abstractions.RuleDeployResult(
                false,
                (ushort)SimplePLC.Protocol.Enums.SPLC_CommandStatus.ERROR,
                (SPLC_ErrorCode)7,
                0,
                "MQTT Global Commit failed: Configuration is active in RAM, but failed to save to Flash and will be lost on reboot. Please Deploy again (ERR_FLASH).");

            LocalizationService.Instance.CurrentLanguage = "vi";
            string viMsg = DeployViewModel.FormatDeployErrorMessage(flashResult);
            Assert.Contains("Flash", viMsg, StringComparison.Ordinal);
            Assert.Contains("Deploy", viMsg, StringComparison.Ordinal);

            LocalizationService.Instance.CurrentLanguage = "en";
            string enMsg = DeployViewModel.FormatDeployErrorMessage(flashResult);
            Assert.Contains("Flash", enMsg, StringComparison.Ordinal);
            Assert.Contains("Deploy", enMsg, StringComparison.Ordinal);
            Assert.NotEqual(viMsg, enMsg);
        }
        finally
        {
            LocalizationService.Instance.CurrentLanguage = origLang;
        }
    }

    [Fact]
    public void DtuGatewayStudioViewModel_SelectFirstAvailableSection_WhenOnlyHttpCapability_DoesNotSelectRemovedSection3()
    {
        var metadata = new ProjectMetadata
        {
            HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM)
        };
        var vm = new DtuGatewayStudioViewModel(metadata);
        vm.SelectSection(0);
        vm.SelectFirstAvailableSection();

        Assert.False(vm.IsSectionHttp);
        Assert.True(vm.IsSectionTcp);
    }

    [Fact]
    public void MqttTelemetryCodec_EncodeHttpBlock_TrimsLeadingAndTrailingWhitespaceOnUrl()
    {
        var dto = new HttpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            Url = "  http://api.example.com/v1/telemetry  "
        };
        var regs = new ushort[SimplePLC.Protocol.Constants.ModbusRegisterMap.MqttRegistersPerBlock];
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodeHttpBlock(dto, regs);
        var decoded = SimplePLC.Protocol.Codec.MqttTelemetryCodec.DecodeHttpBlock(regs, 0);

        Assert.Equal("http://api.example.com/v1/telemetry", decoded.Url);
    }

    [Fact]
    public void MqttTelemetryCodec_EncodeHttpBlock_EnforcesNulTerminatorFor79UrlAnd95HeadersWindow()
    {
        string overUrl = new string('u', 90);
        string overHdr = new string('h', 110);
        var dto = new HttpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            Url = overUrl,
            CustomHeaders = overHdr
        };

        var regs = new ushort[SimplePLC.Protocol.Constants.ModbusRegisterMap.MqttRegistersPerBlock];
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodeHttpBlock(dto, regs, httpUrlMaxChars: 87);

        var hdrRegs = new ushort[48];
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodeHttpHeadersWindow(dto.CustomHeaders, hdrRegs, maxChars: 95);

        // URL occupies 44 regs (88B) at +20..+63: low byte of last reg (+63) must be 0x00 NUL terminator
        Assert.Equal(0, regs[20 + 43] & 0x00FF);
        // Headers occupy 48 regs (96B): low byte of last reg (+47) must be 0x00 NUL terminator
        Assert.Equal(0, hdrRegs[47] & 0x00FF);

        var decoded = SimplePLC.Protocol.Codec.MqttTelemetryCodec.DecodeHttpBlock(regs, 0);
        // Use a custom Content-Type so DecodeHttpHeadersWindow does not prepend Content-Type: application/json
        var ctHdrRegs = new ushort[48];
        string overCtHdr = "Content-Type: text/plain\nAuthorization: " + new string('k', 70);
        SimplePLC.Protocol.Codec.MqttTelemetryCodec.EncodeHttpHeadersWindow(overCtHdr, ctHdrRegs, maxChars: 95);
        decoded.CustomHeaders = SimplePLC.Protocol.Codec.MqttTelemetryCodec.DecodeHttpHeadersWindow(ctHdrRegs);
        Assert.Equal(87, decoded.Url.Length);
        Assert.Equal(95, decoded.CustomHeaders.Length);
    }

    [Fact]
    public void RuleCompiler_TcpClientNodes_Allows2AndRejects3rdWithCapacityError()
    {
        bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.GATEWAY, 1, 2, 3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var gatewayProduct, out string? buildErr,
            hardwareCapabilities: SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        Assert.True(built, buildErr);

        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog) { DebounceDelayMs = 0 };
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();

        for (int i = 0; i < 2; i++)
        {
            logicEditor.Nodes.Add(new TcpClientNodeViewModel($"192.168.1.{100 + i}", (ushort)(9000 + i)));
        }

        var okResult = compiler.Compile(logicEditor.Nodes, logicEditor.Connections, tagCatalog, gatewayProduct!);
        Assert.DoesNotContain(okResult.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
        Assert.NotNull(okResult.Program);
        Assert.Equal(2, okResult.Program!.TcpClientConfigs.Count);

        logicEditor.Nodes.Add(new TcpClientNodeViewModel("192.168.1.102", 9002));
        var failResult = compiler.Compile(logicEditor.Nodes, logicEditor.Connections, tagCatalog, gatewayProduct!);
        Assert.Contains(failResult.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);
    }

    [Fact]
    public void RuleTableViewModel_PopulatesTcpServicesTab_FromCompiledProgramAndUpload()
    {
        bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SPLC_DeviceClass.GATEWAY, 1, 2, 3, 100, 124,
            new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
            out var gatewayProduct, out string? buildErr,
            hardwareCapabilities: SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        Assert.True(built, buildErr);

        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        var logicEditor = new LogicEditorViewModel(tagCatalog, ruleTable) { DebounceDelayMs = 0 };
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        logicEditor.Nodes.Add(new TcpClientNodeViewModel("10.10.0.1", 7001));
        logicEditor.Nodes.Add(new TcpClientNodeViewModel("10.10.0.2", 7002));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var compileRes = compiler.Compile(logicEditor.Nodes, logicEditor.Connections, tagCatalog, gatewayProduct!);
        Assert.NotNull(compileRes.Program);

        ruleTable.UpdateSubsystemsFromProgram(compileRes.Program!);
        Assert.Equal(2, ruleTable.TcpServiceCount);
        Assert.Equal("10.10.0.1:7001", ruleTable.TcpServices[0].Endpoint);
        Assert.Equal("Slot #1", ruleTable.TcpServices[1].SlotDisplay);
    }
}
