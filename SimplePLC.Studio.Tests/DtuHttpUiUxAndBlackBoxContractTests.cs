using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using SimplePLC.Domain.Models;
using SimplePLC.Domain.Validation;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Protocol.Codec;
using SimplePLC.Protocol.Constants;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử độc lập (Black-Box &amp; UI/UX Contract) cho các thay đổi HTTP Client / Outbound V3 / DTU Studio:
/// không bám theo cấu trúc code nội bộ mà đối chiếu trực tiếp với XAML thực tế, từ điển Localization,
/// Reflection ViewModel và đặc tả thanh ghi ICD (<c>16-SPLC_SPEC_UNIFIED_OUTBOUND_V3_ICD.md</c>).
/// </summary>
public sealed class DtuHttpUiUxAndBlackBoxContractTests
{
    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "SimplePLC.sln")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName ?? string.Empty;
        }
        throw new DirectoryNotFoundException("Could not locate SimplePLC.sln from test base directory.");
    }

    [Theory]
    [InlineData("SimplePLC.Studio/Views/DtuGatewayStudioView.xaml")]
    [InlineData("SimplePLC.Studio/Controls/HttpClientConfigControl.xaml")]
    public void XamlLocalizationKeys_ExistAndAreNonEmpty_InBothVietnameseAndEnglish(string relativeXamlPath)
    {
        string repoRoot = FindRepoRoot();
        string xamlPath = Path.Combine(repoRoot, relativeXamlPath.Replace('/', Path.DirectorySeparatorChar));
        string xaml = File.ReadAllText(xamlPath);

        var keys = Regex.Matches(xaml, @"\[([A-Za-z0-9_]+)\],\s*Source=\{x:Static services:LocalizationService\.Instance\}")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(keys);

        var loc = LocalizationService.Instance;
        string originalLang = loc.CurrentLanguage;
        try
        {
            foreach (string lang in new[] { "vi", "en" })
            {
                loc.CurrentLanguage = lang;
                var missing = new List<string>();
                foreach (string key in keys)
                {
                    string value = loc[key];
                    if (string.IsNullOrWhiteSpace(value) || value == key || value == $"[{key}]")
                    {
                        missing.Add(key);
                    }
                }
                Assert.True(missing.Count == 0, $"{relativeXamlPath} ({lang}) missing localization keys: {string.Join(", ", missing)}");
            }
        }
        finally
        {
            loc.CurrentLanguage = originalLang;
        }
    }

    [Theory]
    [InlineData("SimplePLC.Studio/Views/DtuGatewayStudioView.xaml")]
    [InlineData("SimplePLC.Studio/Controls/HttpClientConfigControl.xaml")]
    public void XamlLayout_NeverPlacesWrappedTextBlockDirectlyInsideHorizontalStackPanel(string relativeXamlPath)
    {
        string repoRoot = FindRepoRoot();
        string xamlPath = Path.Combine(repoRoot, relativeXamlPath.Replace('/', Path.DirectorySeparatorChar));
        var doc = XDocument.Load(xamlPath);

        var violations = new List<string>();
        foreach (var sp in doc.Descendants().Where(e => e.Name.LocalName == "StackPanel"))
        {
            string? orientation = sp.Attribute("Orientation")?.Value;
            if (!string.Equals(orientation, "Horizontal", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var child in sp.Elements().Where(c => c.Name.LocalName == "TextBlock"))
            {
                string? wrap = child.Attribute("TextWrapping")?.Value;
                if (string.Equals(wrap, "Wrap", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(wrap, "WrapWithOverflow", StringComparison.OrdinalIgnoreCase))
                {
                    string textAttr = child.Attribute("Text")?.Value ?? "(unnamed)";
                    violations.Add(textAttr);
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"{relativeXamlPath} has TextWrapping='Wrap' directly inside horizontal StackPanel (clips text): {string.Join("; ", violations)}");
    }

    [Fact]
    public void DtuGatewayStudioView_HttpDataGridColumns_UseLocalizedHeadersAndValidBindings()
    {
        string repoRoot = FindRepoRoot();
        string xamlPath = Path.Combine(repoRoot, "SimplePLC.Studio", "Views", "DtuGatewayStudioView.xaml");
        var doc = XDocument.Load(xamlPath);

        var httpGrid = doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "DataGrid" &&
                                 (e.Attribute("ItemsSource")?.Value.Contains("HttpSlots") ?? false));
        Assert.NotNull(httpGrid);

        var columns = httpGrid!.Descendants()
            .Where(e => e.Name.LocalName is "DataGridTextColumn" or "DataGridTemplateColumn")
            .ToList();
        Assert.Equal(6, columns.Count);

        foreach (var col in columns)
        {
            string header = col.Attribute("Header")?.Value ?? string.Empty;
            Assert.Contains("LocalizationService.Instance", header);
        }

        var vmProps = typeof(DtuGatewayStudioViewModel)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.HttpSlots), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.SelectedHttpSlot), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.HasHttpSlots), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.HasNoHttpSlots), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.HasSelectedHttpSlot), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.CanAddHttpSlot), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.AddHttpSlotCommand), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.EditHttpSlotCommand), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.DeleteHttpSlotCommand), vmProps);
        Assert.Contains(nameof(DtuGatewayStudioViewModel.OpenHttpSlotInGraphCommand), vmProps);
    }

    [Fact]
    public async Task HttpUrl87Chars_IcdWireAndSimulatorBoundary_Accepts87AndRejects88()
    {
        // ICD 16-SPLC_SPEC_UNIFIED_OUTBOUND_V3_ICD.md:
        // +18..+19 = Reserved (0), +20..+63 = 44 regs (88B) => 87 ASCII chars + NUL
        string url87 = "http://" + new string('a', 80);
        Assert.Equal(87, url87.Length);

        var dto87 = new HttpClientSlotConfigDto
        {
            BlockIndex = 0,
            Enabled = true,
            Method = DtuHttpMethod.Post,
            TriggerMode = DtuHttpTriggerMode.OnDataReceived,
            TimeoutSec = 10,
            Url = $"  {url87}  ",
            CustomTemplate = "{\"v\":{val}}"
        };

        Assert.True(DtuEndpointValidator.ValidateHttpUrl(dto87.Url, out _, BlockProtocolLimits.Default.HttpUrlMaxChars, isVietnamese: false));

        var regs = new ushort[ModbusRegisterMap.MqttRegistersPerBlock];
        MqttTelemetryCodec.EncodeHttpBlock(dto87, regs, httpUrlMaxChars: 87, httpBodyMaxChars: 512);

        // +18..+19 must remain 0x0000
        Assert.Equal((ushort)0, regs[18]);
        Assert.Equal((ushort)0, regs[19]);

        // +20..+63 (44 regs = 88 bytes, packed big-endian per Modbus register): byte 87 must be NUL (0x00)
        byte[] urlBytes = new byte[44 * 2];
        for (int i = 0; i < 44; i++)
        {
            ushort w = regs[20 + i];
            urlBytes[i * 2] = (byte)((w >> 8) & 0xFF);
            urlBytes[i * 2 + 1] = (byte)(w & 0xFF);
        }
        Assert.Equal((byte)0, urlBytes[87]);
        Assert.Equal(url87, Encoding.ASCII.GetString(urlBytes, 0, 87));

        // Simulator commit must accept 87-char URL
        var sim = new McuReferenceSimulator(ModbusRegisterMap.WireProfileV3);
        var client = new FakeModbusClient(sim, isConnected: true);
        ushort baseAddr = ModbusRegisterMap.MqttTelemetryTableBaseAddress;
        await client.WriteMultipleRegistersAsync(1, baseAddr, regs);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        Assert.Equal((ushort)0, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitErrorCodeAddress, 1))[0]);
        Assert.Equal((ushort)1, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitActiveHttpCountAddress, 1))[0]);

        // Adversarial 88-char URL bypassed directly onto Modbus registers -> simulator must reject with URL_INVALID (8)
        string url88 = "http://" + new string('b', 81);
        Assert.Equal(88, url88.Length);
        Assert.False(DtuEndpointValidator.ValidateHttpUrl(url88, out string enErr, 87, isVietnamese: false));
        Assert.Contains("87", enErr);

        byte[] url88Bytes = Encoding.ASCII.GetBytes(url88);
        var badUrlRegs = new ushort[44];
        for (int i = 0; i < 44; i++)
        {
            badUrlRegs[i] = (ushort)((url88Bytes[i * 2] << 8) | url88Bytes[i * 2 + 1]);
        }
        await client.WriteMultipleRegistersAsync(1, (ushort)(baseAddr + 20), badUrlRegs);
        await client.WriteSingleRegisterAsync(1, ModbusRegisterMap.MqttGlobalCommitCmdAddress, ModbusRegisterMap.MqttGlobalCommitMagic);
        Assert.Equal((ushort)8, (await client.ReadHoldingRegistersAsync(1, ModbusRegisterMap.MqttGlobalCommitErrorCodeAddress, 1))[0]);
    }

    [Fact]
    public void HttpClientConfigDialogViewModel_DuplicateFieldKeysAndInvalidUrl_BlockApplyAndRespectModeSwitch()
    {
        var catalog = new TagCatalogViewModel();
        var tag0 = catalog.AllTags.First(t => t.Kind != TagKind.None);
        var node = new HttpClientNodeViewModel("http://api.example.com/v1", "POST")
        {
            PayloadMode = "Fields"
        };
        node.Fields.Add(new HttpPayloadFieldViewModel("temp", tag0, string.Empty));
        node.Fields.Add(new HttpPayloadFieldViewModel(" temp ", tag0, string.Empty));

        var dlg = new HttpClientConfigDialogViewModel(node, catalog);
        Assert.True(dlg.HasDuplicateFieldKeys);
        Assert.False(dlg.IsJsonValid);
        Assert.True(dlg.HasValidationErrors);
        Assert.False(dlg.CanApply);

        // Switching to Custom mode with valid JSON clears Fields duplicate block
        dlg.PayloadMode = "Custom";
        dlg.CustomTemplate = "{\"temp\":{val}}";
        Assert.False(dlg.HasValidationErrors);
        Assert.True(dlg.CanApply);

        // Invalid 88-char URL blocks CanApply even in Custom mode
        dlg.Url = "http://" + new string('x', 81);
        Assert.True(dlg.HasUrlError);
        Assert.False(dlg.CanApply);
    }

    [Fact]
    public void DtuGatewayStudioViewModel_HttpSlotSync_Respects16OutboundLimitAndDeletesWires()
    {
        var metadata = new ProjectMetadata();
        var tagCatalog = new TagCatalogViewModel();
        var logicVm = new LogicEditorViewModel(tagCatalog);
        logicVm.Nodes.Clear();
        logicVm.Connections.Clear();
        var studioVm = new DtuGatewayStudioViewModel(metadata, tagCatalog, logicVm);

        var tag0 = tagCatalog.AllTags.First(t => t.Kind != TagKind.None);

        // Fill 16 MQTT_PUB nodes -> CanAddHttpSlot must become false
        for (int i = 0; i < 16; i++)
        {
            logicVm.Nodes.Add(new MqttPublishNodeViewModel(tag0, $"factory/t{i}"));
        }
        Assert.False(studioVm.CanAddHttpSlot);
        Assert.Equal("Outbound: 16/16", studioVm.OutboundSlotUsageText);
        studioVm.AddHttpSlotCommand.Execute(null);
        Assert.Empty(studioVm.HttpSlots);

        // Remove 1 MQTT_PUB -> 15/16, now AddHttpSlot adds 1 HTTP node
        logicVm.Nodes.RemoveAt(0);
        Assert.True(studioVm.CanAddHttpSlot);
        studioVm.AddHttpSlotCommand.Execute(null);
        Assert.Single(studioVm.HttpSlots);
        Assert.True(studioVm.HasHttpSlots);
        Assert.False(studioVm.HasNoHttpSlots);

        // Wire a trigger into the HTTP node, then DeleteHttpSlot -> wire must also be removed
        var httpNode = studioVm.HttpSlots[0].Node;
        var inNode = new InputNodeViewModel(tag0);
        logicVm.Nodes.Add(inNode);
        logicVm.Connections.Add(new ConnectionViewModel(inNode.OutputConnectors[0], httpNode.TrigConnector));
        Assert.Single(logicVm.Connections);

        HttpClientNodeViewModel? navigated = null;
        studioVm.NavigateToHttpNodeInGraphRequested = n => navigated = n;
        studioVm.OpenHttpSlotInGraphCommand.Execute(studioVm.HttpSlots[0]);
        Assert.Same(httpNode, navigated);

        studioVm.DeleteHttpSlotCommand.Execute(studioVm.HttpSlots[0]);
        Assert.Empty(studioVm.HttpSlots);
        Assert.Empty(logicVm.Connections);
        Assert.True(studioVm.HasNoHttpSlots);
    }
}
