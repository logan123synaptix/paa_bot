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
            FramingDelimiter = "Custom",
            CustomDelimiterText = "|",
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
        Assert.Equal("Custom", reloadedTcp.FramingDelimiter);
        Assert.Equal("|", reloadedTcp.CustomDelimiterText);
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
            FramingDelimiter = "LF",
            CustomDelimiterText = "\n",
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
        Assert.Equal("LF", pastedTcp.FramingDelimiter);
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
                HttpConfig = new DtuHttpConfigDto
                {
                    Enabled = true,
                    Method = DtuHttpMethod.Put,
                    Url = "https://cloud.example.com/api",
                    CustomHeaders = "Authorization: Bearer abc",
                    TimeoutSec = 20,
                    PeriodicIntervalSec = 15,
                    TriggerMode = DtuHttpTriggerMode.Periodic
                },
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
        Assert.Equal("Periodic", httpNode.TriggerMode);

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
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            var invalidHttpNode = new HttpClientNodeViewModel
            {
                Url = "https://example.com/" + new string('a', 50) // 70 chars > 64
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
            Assert.Contains("64", deployVm.PreflightSummary);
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
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            logicEditor.Nodes.Add(new HttpClientNodeViewModel
            {
                Url = "https://api.example.com/ingest",
                CustomHeaders = "Authorization: Bearer " + new string('x', 40) // 62 chars > 56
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
            Assert.Contains("56", deployVm.PreflightSummary);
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
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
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
            SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);
        var prevProduct = AppServices.Instance.CurrentProduct;

        try
        {
            bool built = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();

            string url64 = "https://iot.synaptix.vn/" + new string('u', 40);      // exact 64
            string hdr56 = "X-Api-Key: " + new string('k', 45);                   // exact 56
            string host64 = new string('s', 60) + ".net";                         // exact 64
            string hb16 = new string('H', 16);                                    // exact 16
            string reg32 = new string('R', 32);                                   // exact 32

            logicEditor.Nodes.Add(new HttpClientNodeViewModel(url64, "PUT")
            {
                CustomHeaders = hdr56,
                TimeoutSec = 12,
                PeriodicIntervalSec = 20,
                TriggerMode = "Periodic"
            });
            logicEditor.Nodes.Add(new TcpClientNodeViewModel(host64, 9500)
            {
                ReconnectDelaySec = 6,
                HeartbeatIntervalSec = 25,
                HeartbeatPayload = hb16,
                RegistrationType = "PrependToEveryPacket",
                RegistrationPayload = reg32
            });
            logicEditor.CompileNow();

            var metadata = new ProjectMetadata
            {
                DeviceClass = (ushort)SPLC_DeviceClass.DTU,
                HardwareCapabilities = (uint)(SPLC_HardwareCapabilities.HTTP_CLIENT | SPLC_HardwareCapabilities.TRANSPARENT_STREAM),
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
            var readDtu = await reader.ReadActiveDtuConfigAsync(1);
            Assert.NotNull(readDtu);
            Assert.Equal(url64, readDtu!.HttpConfig!.Url);
            Assert.Equal(hdr56, readDtu.HttpConfig.CustomHeaders);
            Assert.Equal(DtuHttpMethod.Put, readDtu.HttpConfig.Method);

            Assert.Equal(host64, readDtu.TcpConfig!.RemoteHost);
            Assert.Equal((ushort)9500, readDtu.TcpConfig.RemotePort);
            Assert.Equal(hb16, readDtu.TcpConfig.HeartbeatPayload);
            Assert.Equal(DtuTcpRegistrationType.PrependToEveryPacket, readDtu.TcpConfig.RegistrationType);
            Assert.Equal(reg32, readDtu.TcpConfig.RegistrationPayload);
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }
}
