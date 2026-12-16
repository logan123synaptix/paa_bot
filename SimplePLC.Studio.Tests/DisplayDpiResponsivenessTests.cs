using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử cấu hình DPI PerMonitorV2 (app.manifest) và tính đáp ứng đa màn hình (2K / High-DPI)
/// trên toàn bộ các tab chính của SynaptiX IDE.
/// </summary>
public sealed class DisplayDpiResponsivenessTests
{
    private static string FindStudioDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "SimplePLC.Studio");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "SimplePLC.Studio.csproj")))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate SimplePLC.Studio directory.");
    }

    [Fact]
    public void AppManifest_DeclaresPerMonitorV2DpiAwareness_AndIsReferencedInCsproj()
    {
        string studioDir = FindStudioDir();
        string manifestPath = Path.Combine(studioDir, "app.manifest");
        string csprojPath = Path.Combine(studioDir, "SimplePLC.Studio.csproj");

        Assert.True(File.Exists(manifestPath), "app.manifest must exist for PerMonitorV2 DPI awareness.");

        var manifestDoc = XDocument.Load(manifestPath);
        var dpiAwareness = manifestDoc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dpiAwareness");
        Assert.NotNull(dpiAwareness);
        Assert.Equal("PerMonitorV2", dpiAwareness!.Value.Trim());

        var csprojText = File.ReadAllText(csprojPath);
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", csprojText);
    }

    [Fact]
    public void ModbusPortConfigControl_EnablesHorizontalScrollForMasterTable_AndHasSplitterAndSwapHint()
    {
        string studioDir = FindStudioDir();
        string xaml = File.ReadAllText(Path.Combine(studioDir, "Controls", "ModbusPortConfigControl.xaml"));

        Assert.Contains("HorizontalScrollBarVisibility=\"Auto\" VerticalScrollBarVisibility=\"Disabled\"", xaml);
        Assert.Contains("Text=\"⇄\"", xaml);
        Assert.Contains("<GridSplitter Grid.Column=\"1\"", xaml);
    }

    [Fact]
    public void DtuGatewayStudioView_HasSplittersOnBothSidebars_AndTextTrimming()
    {
        string studioDir = FindStudioDir();
        string xaml = File.ReadAllText(Path.Combine(studioDir, "Views", "DtuGatewayStudioView.xaml"));

        Assert.Contains("<GridSplitter Grid.Column=\"0\"", xaml);
        Assert.Contains("<GridSplitter Grid.Column=\"2\"", xaml);
        Assert.Contains("Width=\"215\" MinWidth=\"185\"", xaml);
        Assert.Contains("Width=\"305\" MinWidth=\"260\"", xaml);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", xaml);
    }

    [Fact]
    public void TcpAndHttpControls_CountersDockRightBeforeLabels_AndTcpHostLimitIs63()
    {
        string studioDir = FindStudioDir();

        string tcpXaml = File.ReadAllText(Path.Combine(studioDir, "Controls", "TcpClientConfigControl.xaml"));
        Assert.DoesNotContain("{0}/48", tcpXaml);
        Assert.Contains("HostCounterText", tcpXaml);
        Assert.Contains("TemplateCounterText", tcpXaml);
        Assert.Contains("DockPanel.Dock=\"Right\"", tcpXaml);

        var tcpDoc = XDocument.Parse(tcpXaml);
        var tcpCounters = tcpDoc.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock" && (e.Attribute("Text")?.Value.Contains("HostCounterText") ?? false))
            .ToList();
        Assert.Single(tcpCounters);
        var tcpDock = tcpCounters[0].Parent!;
        Assert.Equal("Right", tcpCounters[0].Attributes().FirstOrDefault(a => a.Name.LocalName == "DockPanel.Dock")?.Value);
        Assert.Same(tcpCounters[0], tcpDock.Elements().First());

        string httpXaml = File.ReadAllText(Path.Combine(studioDir, "Controls", "HttpClientConfigControl.xaml"));
        var httpDoc = XDocument.Parse(httpXaml);
        var httpCounters = httpDoc.Descendants()
            .Where(e => e.Name.LocalName == "TextBlock" &&
                        ((e.Attribute("Text")?.Value.Contains("UrlCounterText") ?? false) ||
                         (e.Attribute("Text")?.Value.Contains("HeadersCounterText") ?? false)))
            .ToList();
        Assert.Equal(2, httpCounters.Count);
        foreach (var counter in httpCounters)
        {
            Assert.Equal("Right", counter.Attributes().FirstOrDefault(a => a.Name.LocalName == "DockPanel.Dock")?.Value);
            Assert.Same(counter, counter.Parent!.Elements().First());
        }
    }

    [Fact]
    public void WideDataGridTabs_AllowHorizontalScrollAuto()
    {
        string studioDir = FindStudioDir();

        var ruleDoc = XDocument.Load(Path.Combine(studioDir, "Views", "RuleTableView.xaml"));
        var ruleGrids = ruleDoc.Descendants().Where(e => e.Name.LocalName == "DataGrid").ToList();
        Assert.Equal(6, ruleGrids.Count);
        foreach (var dg in ruleGrids)
        {
            var hScroll = dg.Attributes().FirstOrDefault(a => a.Name.LocalName == "HorizontalScrollBarVisibility")?.Value;
            Assert.NotEqual("Disabled", hScroll);
        }

        var watchDoc = XDocument.Load(Path.Combine(studioDir, "Views", "LiveWatchView.xaml"));
        var watchGrids = watchDoc.Descendants().Where(e => e.Name.LocalName == "DataGrid").ToList();
        Assert.NotEmpty(watchGrids);
        foreach (var dg in watchGrids)
        {
            var hScroll = dg.Attributes().FirstOrDefault(a => a.Name.LocalName == "HorizontalScrollBarVisibility")?.Value;
            Assert.NotEqual("Disabled", hScroll);
        }
    }
}
