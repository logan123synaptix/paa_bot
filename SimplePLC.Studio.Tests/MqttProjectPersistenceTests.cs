using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using SimplePLC.Domain.Builders;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests kiểm thử lưu/nạp (persistence) và copy/paste thông tin Tag, Broker của các khối MQTT
/// (<see cref="MqttSubscribeNodeViewModel"/>, <see cref="MqttPublishNodeViewModel"/>, <see cref="MqttPinBindingViewModel"/>).
/// </summary>
[Collection("AppServicesDeployTests")]
public class MqttProjectPersistenceTests : IDisposable
{
    private readonly string _tempRecentPath;

    public MqttProjectPersistenceTests()
    {
        _tempRecentPath = Path.Combine(Path.GetTempPath(), $"recent_mqtt_test_{Guid.NewGuid():N}.json");
        ProjectFileService.CustomRecentProjectsFilePath = _tempRecentPath;
    }

    public void Dispose()
    {
        ProjectFileService.CustomRecentProjectsFilePath = null;
        if (File.Exists(_tempRecentPath))
        {
            File.Delete(_tempRecentPath);
        }
    }

    [Fact]
    public void LoadGraphData_MqttSubscribeWithTargetTagIndexOnly_ResolvesTargetTagFromCatalog()
    {
        // Arrange: tái hiện cấu trúc file rule_open_gate.synx (chỉ có targetTagIndex, targetTagName rỗng)
        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog);

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var vflag1 = tagCatalog.AllTags.First(t => t.Name == "VFLAG1");
        var vflag2 = tagCatalog.AllTags.First(t => t.Name == "VFLAG2");

        var nodeData = new ProjectNodeData
        {
            Id = "sub1",
            Type = "MqttSubscribe",
            LocationX = 100,
            LocationY = 100,
            MqttTopic = "synaptix/commands/inbound",
            MqttQos = 1,
            MqttSubPins = new List<MqttSubPinData>
            {
                new() { Id = "p1", Label = "open", JsonPath = "open", DataType = "Bool", TargetTagName = string.Empty, TargetTagIndex = (ushort)vflag0.Index },
                new() { Id = "p2", Label = "hold", JsonPath = "hold", DataType = "Bool", TargetTagName = string.Empty, TargetTagIndex = (ushort)vflag1.Index },
                new() { Id = "p3", Label = "close", JsonPath = "close", DataType = "Bool", TargetTagName = string.Empty, TargetTagIndex = (ushort)vflag2.Index }
            }
        };

        // Act
        logicEditor.LoadGraphData(new[] { nodeData }, Array.Empty<ProjectConnectionData>());

        // Assert
        var subNode = Assert.IsType<MqttSubscribeNodeViewModel>(Assert.Single(logicEditor.Nodes));
        Assert.Equal(3, subNode.Pins.Count);
        Assert.Same(vflag0, subNode.Pins[0].TargetTag);
        Assert.Same(vflag1, subNode.Pins[1].TargetTag);
        Assert.Same(vflag2, subNode.Pins[2].TargetTag);
    }

    [Fact]
    public void ExportAndLoadGraphData_MqttSubscribe_PreservesTargetTagNameAndIndexRoundTrip()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var vreg0 = tagCatalog.AllTags.First(t => t.Name == "VREG0");
        vreg0.DataType = TagDataType.Float32;

        var subNode = new MqttSubscribeNodeViewModel("factory/gate/cmd")
        {
            Location = new Point(120, 140),
            Qos = 1
        };
        subNode.Pins.Clear();
        subNode.Pins.Add(new MqttPinBindingViewModel
        {
            Id = "pin_open",
            Label = "open",
            JsonPath = "open",
            DataType = MqttDataType.Bool,
            TargetTag = vflag0
        });
        subNode.Pins.Add(new MqttPinBindingViewModel
        {
            Id = "pin_speed",
            Label = "speed",
            JsonPath = "speed",
            DataType = MqttDataType.Float,
            TargetTag = vreg0
        });
        logicEditor.Nodes.Add(subNode);

        string tempFile = Path.Combine(Path.GetTempPath(), $"mqtt_roundtrip_{Guid.NewGuid():N}.synx");
        try
        {
            // Act: Export -> Save JSON -> Load JSON -> LoadGraphData
            var (exportedNodes, exportedConns) = logicEditor.ExportGraphData();
            var exportedSub = Assert.Single(exportedNodes);
            Assert.Equal("VFLAG0", exportedSub.MqttSubPins[0].TargetTagName);
            Assert.Equal("VREG0", exportedSub.MqttSubPins[1].TargetTagName);

            var project = new ProjectModel
            {
                Metadata = new ProjectMetadata { ProjectName = "RoundTripTest" },
                Tags = tagCatalog.ExportToProjectData(),
                Nodes = exportedNodes,
                Connections = exportedConns
            };
            ProjectFileService.SaveProject(tempFile, project);

            var reloadedProject = ProjectFileService.LoadProject(tempFile);
            var reloadedTagCatalog = new TagCatalogViewModel();
            reloadedTagCatalog.LoadFromProjectData(reloadedProject.Tags);
            var reloadedEditor = new LogicEditorViewModel(reloadedTagCatalog);
            reloadedEditor.LoadGraphData(reloadedProject.Nodes, reloadedProject.Connections);

            // Assert
            var reloadedSub = Assert.IsType<MqttSubscribeNodeViewModel>(Assert.Single(reloadedEditor.Nodes));
            Assert.Equal(2, reloadedSub.Pins.Count);
            Assert.Equal("VFLAG0", reloadedSub.Pins[0].TargetTag?.Name);
            Assert.Equal((ushort)vflag0.Index, reloadedSub.Pins[0].TargetTagIndex);
            Assert.Equal(MqttDataType.Bool, reloadedSub.Pins[0].DataType);

            Assert.Equal("VREG0", reloadedSub.Pins[1].TargetTag?.Name);
            Assert.Equal((ushort)vreg0.Index, reloadedSub.Pins[1].TargetTagIndex);
            Assert.Equal(MqttDataType.Float, reloadedSub.Pins[1].DataType);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
            if (File.Exists(tempFile + ".bak")) File.Delete(tempFile + ".bak");
        }
    }

    [Fact]
    public void LoadGraphData_MqttSubscribeWithTargetTagNameAcrossDifferentLayout_PrefersNameOverStaleIndex()
    {
        // Arrange: thiết bị mới có VFLAG0 nằm ở index khác (16 thay vì 8)
        var tagCatalog = new TagCatalogViewModel();
        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        Assert.NotEqual(99, vflag0.Index);

        var logicEditor = new LogicEditorViewModel(tagCatalog);
        var nodeData = new ProjectNodeData
        {
            Id = "sub_cross",
            Type = "MqttSubscribe",
            MqttTopic = "cmd/test",
            MqttSubPins = new List<MqttSubPinData>
            {
                new()
                {
                    Id = "p_cross",
                    Label = "open",
                    JsonPath = "open",
                    DataType = "Bool",
                    TargetTagName = "VFLAG0",
                    TargetTagIndex = 99 // Stale index từ thiết bị khác
                }
            }
        };

        // Act
        logicEditor.LoadGraphData(new[] { nodeData }, Array.Empty<ProjectConnectionData>());

        // Assert
        var subNode = Assert.IsType<MqttSubscribeNodeViewModel>(Assert.Single(logicEditor.Nodes));
        Assert.Same(vflag0, Assert.Single(subNode.Pins).TargetTag);
    }

    [Fact]
    public void CopyAndPaste_MqttSubscribeNode_PreservesPinTargetTags()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var subNode = new MqttSubscribeNodeViewModel("cmd/copy")
        {
            IsSelected = true
        };
        subNode.Pins.Clear();
        subNode.Pins.Add(new MqttPinBindingViewModel
        {
            Id = "p_copy",
            Label = "open",
            JsonPath = "open",
            DataType = MqttDataType.Bool,
            TargetTag = vflag0
        });
        logicEditor.Nodes.Add(subNode);

        // Act
        logicEditor.Copy();
        logicEditor.Paste();

        // Assert
        Assert.Equal(2, logicEditor.Nodes.Count);
        var pastedSub = Assert.IsType<MqttSubscribeNodeViewModel>(logicEditor.Nodes[1]);
        Assert.Same(vflag0, Assert.Single(pastedSub.Pins).TargetTag);
    }

    [Fact]
    public void ExportAndLoadGraphData_MqttPublishWithMultiFieldsAndEmptyTagName_PreservesFieldsWithoutInjectingBogusDataTag()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var vflag0 = tagCatalog.AllTags.First(t => t.Name == "VFLAG0");
        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");

        var pubNode = new MqttPublishNodeViewModel(dataTag: null, topic: "factory/telemetry")
        {
            PayloadMode = "JSON",
            TriggerTag = vflag0
        };
        pubNode.AddFieldWithDetails("door", di0, string.Empty);
        logicEditor.Nodes.Add(pubNode);

        // Act
        var (exportedNodes, exportedConns) = logicEditor.ExportGraphData();
        var reloadedEditor = new LogicEditorViewModel(tagCatalog);
        reloadedEditor.LoadGraphData(exportedNodes, exportedConns);

        // Assert
        var reloadedPub = Assert.IsType<MqttPublishNodeViewModel>(Assert.Single(reloadedEditor.Nodes));
        Assert.Null(reloadedPub.DataTag);
        Assert.Same(vflag0, reloadedPub.TriggerTag);
        var field = Assert.Single(reloadedPub.Fields);
        Assert.Equal("door", field.Key);
        Assert.Same(di0, field.Tag);
    }

    [Fact]
    public void MainViewModel_LoadAndSaveProject_PreservesMqttBrokerAndTlsMetadata()
    {
        // Arrange
        string sourceFile = Path.Combine(Path.GetTempPath(), $"broker_load_test_{Guid.NewGuid():N}.synx");
        try
        {
            var initialProject = new ProjectModel
            {
                Metadata = new ProjectMetadata
                {
                    ProjectName = "BrokerTest",
                    DeviceClass = 1,
                    ProductVariant = 1,
                    MqttBrokerEnabled = true,
                    MqttBrokerHost = "broker.emqx.io",
                    MqttBrokerPort = 8883,
                    MqttClientId = "HVC001",
                    MqttTlsEnabled = true,
                    MqttTlsCaCertPem = "-----BEGIN CERTIFICATE-----\nTESTCA\n-----END CERTIFICATE-----",
                    MqttWillEnabled = true,
                    MqttWillTopic = "factory/dtu/status",
                    MqttWillPayload = "offline"
                },
                Nodes = new List<ProjectNodeData>
                {
                    new() { Id = "n1", Type = "Input", TagName = "DI0", LocationX = 50, LocationY = 50 }
                }
            };
            ProjectFileService.SaveProject(sourceFile, initialProject);

            var mainVm = new MainViewModel();

            // Act 1: Load
            mainVm.LoadProjectFile(sourceFile);

            // Assert 1
            Assert.NotNull(mainVm.DtuGatewayStudioVM);
            var brokerVm = mainVm.DtuGatewayStudioVM.MqttBrokerConfigVM;
            Assert.True(brokerVm.IsEnabled);
            Assert.Equal("broker.emqx.io", brokerVm.Host);
            Assert.Equal(8883, brokerVm.Port);
            Assert.Equal("HVC001", brokerVm.ClientId);
            Assert.True(brokerVm.UseTls);
            Assert.Contains("TESTCA", brokerVm.CaCertPem);

            // Act 2: Save lại và kiểm tra file trên đĩa
            mainVm.SaveProject();
            var reSaved = ProjectFileService.LoadProject(sourceFile);

            // Assert 2
            Assert.True(reSaved.Metadata.MqttBrokerEnabled);
            Assert.Equal("broker.emqx.io", reSaved.Metadata.MqttBrokerHost);
            Assert.Equal(8883, reSaved.Metadata.MqttBrokerPort);
            Assert.Equal("HVC001", reSaved.Metadata.MqttClientId);
            Assert.True(reSaved.Metadata.MqttTlsEnabled);
            Assert.Contains("TESTCA", reSaved.Metadata.MqttTlsCaCertPem);
        }
        finally
        {
            if (File.Exists(sourceFile)) File.Delete(sourceFile);
            if (File.Exists(sourceFile + ".bak")) File.Delete(sourceFile + ".bak");
        }
    }

    [Fact]
    public void MqttPinBindingViewModel_RefreshTagOptions_ResolvesInitialTargetTagIndexWhenProviderAttachedLate()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vflag1 = tagCatalog.AllTags.First(t => t.Name == "VFLAG1");

        var pin = new MqttPinBindingViewModel(
            label: "hold",
            jsonPath: "hold",
            dataType: MqttDataType.Bool,
            targetTagIndex: (ushort)vflag1.Index);

        Assert.Null(pin.TargetTag);

        // Act: gắn TagListProvider sau khi khởi tạo (như luồng mở MqttSubConfigDialogViewModel)
        pin.TagListProvider = () => tagCatalog.GetFilteredTagsByRole(TagAccessRole.WriteTarget, includeNone: true);

        // Assert
        Assert.Same(vflag1, pin.TargetTag);
    }

    [Fact]
    public void ExportAndLoadGraphData_MqttPublishWithCustomModeAndEmptyTagName_DoesNotInjectDefaultDataTag()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var logicEditor = new LogicEditorViewModel(tagCatalog);
        logicEditor.Nodes.Clear();
        logicEditor.Connections.Clear();

        var pubNode = new MqttPublishNodeViewModel(dataTag: null, topic: "factory/custom")
        {
            PayloadMode = "Custom",
            CustomTemplate = "{\"custom\":true,\"ts\":{ts}}"
        };
        logicEditor.Nodes.Add(pubNode);

        // Act
        var (exportedNodes, exportedConns) = logicEditor.ExportGraphData();
        var reloadedEditor = new LogicEditorViewModel(tagCatalog);
        reloadedEditor.LoadGraphData(exportedNodes, exportedConns);

        // Assert: Không tự ý gắn AI0/DI0 vào DataTag khi đang ở Custom mode
        var reloadedPub = Assert.IsType<MqttPublishNodeViewModel>(Assert.Single(reloadedEditor.Nodes));
        Assert.Null(reloadedPub.DataTag);
        Assert.Equal("Custom", reloadedPub.PayloadMode);
        Assert.Contains("\"custom\":true", reloadedPub.CustomTemplate);
    }

    [Fact]
    public void MqttPinBindingViewModel_LoadFromDto_ResolvesValidTagAndIgnoresSentinel65535()
    {
        // Arrange
        var tagCatalog = new TagCatalogViewModel();
        var vreg2 = tagCatalog.AllTags.First(t => t.Name == "VREG2");
        vreg2.DataType = TagDataType.Float32;
        Assert.Equal(TagDataType.Float32, vreg2.DataType);

        var pinValid = new MqttPinBindingViewModel();
        var pinSentinel = new MqttPinBindingViewModel();

        // Act
        pinValid.LoadFromDto(new MqttPinBindingDto
        {
            Id = "p_float",
            Label = "speed",
            JsonPath = "speed",
            DataType = MqttDataType.Float,
            TargetTagIndex = (ushort)vreg2.Index
        }, tagCatalog);

        pinSentinel.LoadFromDto(new MqttPinBindingDto
        {
            Id = "p_none",
            Label = "unused",
            JsonPath = "unused",
            DataType = MqttDataType.Bool,
            TargetTagIndex = 65535
        }, tagCatalog);

        // Assert
        Assert.Same(vreg2, pinValid.TargetTag);
        Assert.Equal(MqttDataType.Float, pinValid.DataType);
        Assert.Equal(TagDataType.Float32, vreg2.DataType);

        Assert.Null(pinSentinel.TargetTag);
    }
}
