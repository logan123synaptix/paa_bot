using System.Linq;
using System.Threading.Tasks;
using SimplePLC.Application.UseCases;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Devices;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử End-to-End toàn tuyến cho 2 block <see cref="HttpClientNodeViewModel"/> và <see cref="TcpClientNodeViewModel"/>:
/// FBD Canvas -> RuleCompiler -> DeployViewModel -> FakeModbusClient (McuReferenceSimulator) -> Live Simulation (F8).
/// </summary>
[Collection("AppServicesDeployTests")]
public class HttpTcpEndToEndFlowTests
{
    private static int ReadRuntimeTag(McuReferenceSimulator sim, ushort tagIndex)
    {
        ushort addr = ModbusRegisterMap.GetRuntimeTagAddress(tagIndex);
        System.Span<ushort> regs = stackalloc ushort[2];
        regs[0] = sim.Memory.InternalRead(addr);
        regs[1] = sim.Memory.InternalRead((ushort)(addr + 1));
        return RegisterCodec.DecodeInt32(regs);
    }

    [Fact]
    public async Task StudioToSimulator_HttpAndTcpBlocks_CompileDeployAndExecuteDownstreamActions()
    {
        var fakeClient = new FakeModbusClient();
        var simTransport = new SimulatedDtuTransport();
        fakeClient.Simulator.DtuTransport = simTransport;
        await fakeClient.ConnectAsync("SIMULATOR (VIRTUAL)");
        AppServices.Instance.SetModbusClient(fakeClient);

        var prevProduct = AppServices.Instance.CurrentProduct;
        try
        {
            bool built = DeviceProfileBuilder.TryBuild(
                (ushort)SPLC_DeviceClass.DTU, 1, 2, 2, 100, 124,
                new ProductResourceProfile(8, 8, 4, 32, 32, 32, 8),
                out var dtuProduct, out string? buildErr,
                hardwareCapabilities: SPLC_HardwareCapabilities.BASE_LOGIC |
                                      SPLC_HardwareCapabilities.HTTP_CLIENT |
                                      SPLC_HardwareCapabilities.TRANSPARENT_STREAM);
            Assert.True(built, buildErr);
            AppServices.Instance.CurrentProduct = dtuProduct!;

            var tagCatalog = new TagCatalogViewModel();
            var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
            var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");

            var logicEditor = new LogicEditorViewModel(tagCatalog);
            logicEditor.Nodes.Clear();
            logicEditor.Connections.Clear();

            var httpNode = new HttpClientNodeViewModel("http://127.0.0.1:8080/telemetry", "POST")
            {
                TriggerMode = "Periodic",
                PeriodicIntervalSec = 1
            };
            var tcpNode = new TcpClientNodeViewModel("127.0.0.1", 9000)
            {
                HeartbeatIntervalSec = 1,
                HeartbeatPayload = "PING",
                RegistrationType = "OnConnect",
                RegistrationPayload = "GW_01"
            };
            var actHttpDone = new ActionNodeViewModel(do0) { ActionParam = 1 };
            var actTcpDone = new ActionNodeViewModel(do1) { ActionParam = 1 };

            logicEditor.Nodes.Add(httpNode);
            logicEditor.Nodes.Add(tcpNode);
            logicEditor.Nodes.Add(actHttpDone);
            logicEditor.Nodes.Add(actTcpDone);

            logicEditor.Connections.Add(new ConnectionViewModel(httpNode.DoneConnector, actHttpDone.InputConnectors[0]));
            logicEditor.Connections.Add(new ConnectionViewModel(tcpNode.DoneConnector, actTcpDone.InputConnectors[0]));

            logicEditor.CompileNow();
            Assert.DoesNotContain(logicEditor.Diagnostics, d => d.Severity == SimplePLC.Studio.Models.DiagnosticSeverity.Error);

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
            Assert.True(deployVm.DeployState == DeployState.Success, $"{deployVm.PreflightSummary} | {deployVm.StatusMessage}");

            // Step 1000ms: HTTP periodic POST + TCP OnConnect & Heartbeat
            fakeClient.Simulator.ExecuteScanPass(1000);

            Assert.Single(simTransport.HttpHistory);
            Assert.Contains("GW_01\r\n", simTransport.TcpFrames);
            Assert.Contains("PING\r\n", simTransport.TcpFrames);
            Assert.Equal(1, ReadRuntimeTag(fakeClient.Simulator, (ushort)do0.Index));
            Assert.Equal(1, ReadRuntimeTag(fakeClient.Simulator, (ushort)do1.Index));
        }
        finally
        {
            AppServices.Instance.CurrentProduct = prevProduct;
        }
    }

    [Fact]
    public void LiveSimulation_HttpAndTcpNodes_UpdateStatusAndClearCleanly()
    {
        var tagCatalog = new TagCatalogViewModel();
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = tagCatalog.AllTags.First(t => t.Name == "DO1");

        var editor = new LogicEditorViewModel(tagCatalog);
        editor.Nodes.Clear();
        editor.Connections.Clear();

        var inHttp = new InputNodeViewModel(di0);
        var inTcp = new InputNodeViewModel(di1);
        var httpNode = new HttpClientNodeViewModel("https://api.example.com/v1", "POST") { TriggerMode = "Event" };
        var tcpNode = new TcpClientNodeViewModel("192.168.1.50", 9000);
        var actHttp = new ActionNodeViewModel(do0) { ActionParam = 1 };
        var actTcp = new ActionNodeViewModel(do1) { ActionParam = 1 };

        editor.Nodes.Add(inHttp);
        editor.Nodes.Add(inTcp);
        editor.Nodes.Add(httpNode);
        editor.Nodes.Add(tcpNode);
        editor.Nodes.Add(actHttp);
        editor.Nodes.Add(actTcp);

        editor.Connections.Add(new ConnectionViewModel(inHttp.OutputConnectors[0], httpNode.TrigConnector));
        editor.Connections.Add(new ConnectionViewModel(httpNode.DoneConnector, actHttp.InputConnectors[0]));
        editor.Connections.Add(new ConnectionViewModel(inTcp.OutputConnectors[0], tcpNode.SendConnector));
        editor.Connections.Add(new ConnectionViewModel(tcpNode.DoneConnector, actTcp.InputConnectors[0]));

        // Simulate active triggers via real F8 simulation lifecycle
        editor.CompileNow();
        editor.StartSimulation();
        di0.Value = 1;
        di1.Value = 1;
        editor.RunSimScan(100, animate: false);

        Assert.True(httpNode.IsDoneActive);
        Assert.False(httpNode.IsErrorActive);
        Assert.Equal(200, httpNode.LastStatusCode);
        Assert.Equal(1u, httpNode.RequestCount);
        Assert.True(actHttp.IsSimFired);

        Assert.True(tcpNode.IsConnectedActive);
        Assert.True(tcpNode.IsDoneActive);
        Assert.False(tcpNode.IsErrorActive);
        Assert.Equal(1u, tcpNode.SendCount);
        Assert.True(actTcp.IsSimFired);

        // Stop simulation and verify reset
        editor.StopSimulation();

        Assert.False(httpNode.IsDoneActive);
        Assert.Equal(0, httpNode.LastStatusCode);
        Assert.Equal(0u, httpNode.RequestCount);
        Assert.False(tcpNode.IsConnectedActive);
        Assert.False(tcpNode.IsDoneActive);
        Assert.Equal(0u, tcpNode.SendCount);
    }

    [Fact]
    public void AllWifiDevicePresets_SupportHttpClientAndTcpClient()
    {
        var wifiPresets = HardwareDevicePreset.BuiltInPresets
            .Where(p => p.HardwareCapabilities.HasFlag(SPLC_HardwareCapabilities.WIFI))
            .ToList();

        Assert.NotEmpty(wifiPresets);
        foreach (var preset in wifiPresets)
        {
            var product = preset.BuildProductDefinition();
            Assert.True(product.SupportsHttpClient, $"Preset {preset.Id} should support HTTP_CLIENT.");
            Assert.True(product.SupportsTransparentStream, $"Preset {preset.Id} should support TRANSPARENT_STREAM (TCP_CLIENT).");
        }
    }
}
