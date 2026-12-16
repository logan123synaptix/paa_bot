using System.Linq;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests cho TcpClientNodeViewModel theo học thuyết IEC 61508-3 và AGENTS.md.
/// </summary>
public class TcpClientNodeViewModelTests
{
    [Fact]
    public void Constructor_DefaultValues_InitializesCorrectly()
    {
        var node = new TcpClientNodeViewModel();

        Assert.Equal("TCP_CLIENT", node.Title);
        Assert.Equal("192.168.1.100", node.RemoteHost);
        Assert.Equal((ushort)8888, node.RemotePort);
        Assert.Equal((ushort)5, node.ReconnectDelaySec);
        Assert.Equal((ushort)30, node.HeartbeatIntervalSec);
        Assert.Equal("None", node.RegistrationType);
        Assert.Equal("PING", node.HeartbeatPayload);
        Assert.Equal("Event", node.TriggerMode);
        Assert.Equal((ushort)5, node.PeriodicIntervalSec);
        Assert.Equal("JSON", node.PayloadMode);
        Assert.True(node.IsFieldsMode);
        Assert.False(node.IsCustomMode);

        // Connectors verification (HTTP-aligned: Trig + Data | Conn, Busy, Done, Err)
        Assert.Equal(2, node.InputConnectors.Count);
        Assert.Contains(node.InputConnectors, c => c.Title == "Trig" && c.IsInput && c.IsEvent);
        Assert.Contains(node.InputConnectors, c => c.Title == "Data" && c.IsInput);

        Assert.Equal(4, node.OutputConnectors.Count);
        Assert.Contains(node.OutputConnectors, c => c.Title == "Conn" && !c.IsInput);
        Assert.Contains(node.OutputConnectors, c => c.Title == "Busy" && !c.IsInput);
        Assert.Contains(node.OutputConnectors, c => c.Title == "Done" && !c.IsInput && c.IsEvent);
        Assert.Contains(node.OutputConnectors, c => c.Title == "Err" && !c.IsInput && c.IsEvent);
    }

    [Fact]
    public void SynchronizeConnectors_WithJsonFieldsAndCustomTokens_UpdatesInputPinsDynamically()
    {
        var node = new TcpClientNodeViewModel();
        node.Fields.Add(new HttpPayloadFieldViewModel("temp", new TagModel { Name = "AI0" }));
        node.Fields.Add(new HttpPayloadFieldViewModel("pressure", new TagModel { Name = "AI1" }));

        Assert.Equal(3, node.InputConnectors.Count);
        Assert.Contains(node.InputConnectors, c => c.Title == "Trig" && c.IsEvent);
        Assert.Contains(node.InputConnectors, c => c.Title == "temp");
        Assert.Contains(node.InputConnectors, c => c.Title == "pressure");

        node.PayloadMode = "Custom";
        node.CustomTemplate = "{\"a\":{val1},\"b\":{val2},\"c\":{val3}}";
        Assert.Equal(4, node.InputConnectors.Count);
        Assert.Contains(node.InputConnectors, c => c.Title == "val1");
        Assert.Contains(node.InputConnectors, c => c.Title == "val2");
        Assert.Contains(node.InputConnectors, c => c.Title == "val3");
    }

    [Fact]
    public void RemoteHost_ExceedingLimit_PreservesInputAndReportsValidationErrorAt63Chars()
    {
        var node = new TcpClientNodeViewModel();
        string host63 = new string('h', 63);
        node.RemoteHost = host63;
        Assert.False(node.HasHostError);

        string longHost = "extremely-long-hostname-for-remote-industrial-cloud-server-exceeding-limit.company.com";
        node.RemoteHost = longHost;

        Assert.Equal(longHost, node.RemoteHost);
        Assert.True(node.HasHostError);
        Assert.Contains("63", node.HostValidationError);
    }

    [Fact]
    public void HeartbeatAndRegistration_ExceedingLimits_ReportValidationErrors()
    {
        var node = new TcpClientNodeViewModel();
        node.HeartbeatPayload = new string('P', 16);
        node.RegistrationPayload = new string('R', 32);

        Assert.True(node.HasHeartbeatError);
        Assert.Contains("15", node.HeartbeatValidationError);
        Assert.True(node.HasRegistrationError);
        Assert.Contains("31", node.RegistrationValidationError);
    }

    [Fact]
    public void RemoteHost_Empty_ReportsValidationError()
    {
        var node = new TcpClientNodeViewModel();

        node.RemoteHost = "";
        Assert.True(node.HasHostError);
        Assert.NotEmpty(node.HostValidationError);

        node.RemoteHost = "10.0.0.5";
        Assert.False(node.HasHostError);
        Assert.Empty(node.HostValidationError);
    }

    [Fact]
    public void RemotePort_Zero_AutoClampsToOne()
    {
        var node = new TcpClientNodeViewModel();

        node.RemotePort = 0;
        Assert.Equal((ushort)1, node.RemotePort);
    }

    [Fact]
    public void PayloadMode_ToggleJsonAndCustom_UpdatesProperties()
    {
        var node = new TcpClientNodeViewModel();

        node.PayloadMode = "Custom";
        Assert.False(node.IsFieldsMode);
        Assert.True(node.IsCustomMode);

        node.PayloadMode = "JSON";
        Assert.True(node.IsFieldsMode);
        Assert.False(node.IsCustomMode);
    }

    [Fact]
    public void StatusPillText_ReflectsSocketState()
    {
        var node = new TcpClientNodeViewModel();

        Assert.True(node.StatusPillText.ToUpperInvariant().Contains("DISCONNECTED") || node.StatusPillText.ToUpperInvariant().Contains("MẤT KẾT NỐI"));

        node.IsConnectedActive = true;
        Assert.True(node.StatusPillText.ToUpperInvariant().Contains("CONN") || node.StatusPillText.ToUpperInvariant().Contains("KẾT NỐI"));

        node.SendCount = 5;
        Assert.Contains("TX:5", node.StatusPillText.ToUpperInvariant());

        node.IsErrorActive = true;
        node.LastErrorMessage = "RESET";
        Assert.True(node.StatusPillText.ToUpperInvariant().Contains("ERR") || node.StatusPillText.ToUpperInvariant().Contains("LỖI"));
    }

    [Fact]
    public void Toolbox_TcpClientCapabilityBit17Only_0x00031FB3_EnablesTcpClientBlock()
    {
        var caps = (SimplePLC.Domain.Enums.SPLC_HardwareCapabilities)0x00031FB3u;
        bool ok = SimplePLC.Domain.Builders.DeviceProfileBuilder.TryBuild(
            (ushort)SimplePLC.Domain.Enums.SPLC_DeviceClass.REMOTE_IO, 2, 2, 3, 50, 76,
            new SimplePLC.Domain.Models.ProductResourceProfile(4, 4, 0, 16, 32, 16, 4),
            out var product, out var err,
            hardwareCapabilities: caps);
        Assert.True(ok, err);
        Assert.True(product!.SupportsTcpClient);
        Assert.False(product.SupportsTransparentStream);

        var catalog = new SimplePLC.Studio.ViewModels.TagCatalogViewModel();
        catalog.SyncWithProductDefinition(product);
        var editor = new SimplePLC.Studio.ViewModels.LogicEditorViewModel(catalog);

        Assert.True(editor.IsTcpClientSupported);
        Assert.True(editor.IsGatewayCategoryVisible);
    }
}
