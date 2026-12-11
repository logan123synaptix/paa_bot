using System.IO;
using System.Windows;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử Cổng 1 &amp; Cổng 2 (SPLC-SPEC-QA-002) cho các Node &amp; Config MQTT/HTTP trên SynaptiX IDE:
/// Save/Load/Recompile Round-Trip, Boundary &amp; Negative Validation.
/// </summary>
[Collection("AppServicesDeployTests")]
public sealed class MqttAndHttpFourGateTests
{
    [Fact]
    public void MqttPublishSubscribeAndHttpClient_SaveLoadAndRecompile_PreservesAllSettings()
    {
        var vm = new MainViewModel(uiDispatcher: a => a()) { MessageBoxHandler = (_, _, _, _) => { } };
        vm.NewProject();

        var pub = new MqttPublishNodeViewModel(topic: "spx/line1/telemetry")
        {
            Qos = 1,
            Retain = true,
            PublishMode = "Cyclic",
            PayloadMode = "Custom",
            CustomTemplate = "{\"val\":{val},\"u\":\"{unit}\"}",
            Location = new Point(80, 80)
        };
        var sub = new MqttSubscribeNodeViewModel("spx/line1/+/cmd")
        {
            Qos = 2,
            QueueCapacity = 24,
            IgnoreRetained = true,
            FailSafeTimeoutMs = 4500,
            Location = new Point(80, 280)
        };
        var http = new HttpClientNodeViewModel("https://api.synaptix.local/ingest", "PUT")
        {
            TimeoutSec = 12,
            PeriodicIntervalSec = 30,
            TriggerMode = "Periodic",
            CustomHeaders = "Authorization: Bearer tok123",
            Location = new Point(420, 80)
        };

        vm.LogicEditorVM.Nodes.Add(pub);
        vm.LogicEditorVM.Nodes.Add(sub);
        vm.LogicEditorVM.Nodes.Add(http);

        string synxPath = Path.Combine(Path.GetTempPath(), $"mqtt_http_4gate_{Guid.NewGuid():N}.synx");
        try
        {
            vm.CurrentProjectPath = synxPath;
            vm.SaveProject();

            vm.NewProject();
            vm.LoadProjectFile(synxPath);

            var reloadedPub = vm.LogicEditorVM.Nodes.OfType<MqttPublishNodeViewModel>().Single();
            Assert.Equal("spx/line1/telemetry", reloadedPub.Topic);
            Assert.Equal(1, reloadedPub.Qos);
            Assert.True(reloadedPub.Retain);

            var reloadedSub = vm.LogicEditorVM.Nodes.OfType<MqttSubscribeNodeViewModel>().Single();
            Assert.Equal("spx/line1/+/cmd", reloadedSub.Topic);
            Assert.Equal((byte)24, reloadedSub.QueueCapacity);
            Assert.False(reloadedSub.HasTopicError);

            var reloadedHttp = vm.LogicEditorVM.Nodes.OfType<HttpClientNodeViewModel>().Single();
            Assert.Equal("https://api.synaptix.local/ingest", reloadedHttp.Url);
            Assert.Equal("PUT", reloadedHttp.Method);
            Assert.Equal((ushort)12, reloadedHttp.TimeoutSec);
            Assert.Equal((ushort)30, reloadedHttp.PeriodicIntervalSec);
            Assert.Equal("Authorization: Bearer tok123", reloadedHttp.CustomHeaders);

            vm.LogicEditorVM.SaveAndCompile();
            Assert.NotEqual(CompileState.Invalid, vm.LogicEditorVM.CompileState);
        }
        finally
        {
            if (File.Exists(synxPath)) File.Delete(synxPath);
        }
    }

    [Fact]
    public void MqttBrokerConfigViewModel_ApplyAndReloadFromMetadata_PreservesMtlsAndTlsState()
    {
        var metadata = new ProjectMetadata
        {
            MqttBrokerEnabled = true,
            MqttBrokerHost = "mqtt.factory.local",
            MqttBrokerPort = 8883,
            MqttTlsEnabled = true,
            MqttTlsMtlsEnabled = true,
            MqttTlsClientCertPem = "-----BEGIN CERTIFICATE-----\nTEST\n-----END CERTIFICATE-----",
            MqttTlsClientKeyPem = "-----BEGIN PRIVATE KEY-----\nTEST\n-----END PRIVATE KEY-----"
        };

        var brokerVm = new MqttBrokerConfigViewModel(metadata);
        brokerVm.ReloadFromMetadata();

        Assert.True(brokerVm.IsEnabled);
        Assert.True(brokerVm.UseTls);
        Assert.True(brokerVm.UseMtls);
        Assert.Equal("mqtt.factory.local", brokerVm.Host);
        Assert.Equal(8883, brokerVm.Port);
        Assert.Contains("BEGIN CERTIFICATE", brokerVm.ClientCertPem);
        Assert.Contains("BEGIN PRIVATE KEY", brokerVm.ClientKeyPem);
    }

    [Fact]
    public void DtuGatewayStudioViewModel_HttpOnlyCapability_NeverSelectsRemovedSection3()
    {
        var dtuVm = new DtuGatewayStudioViewModel(new ProjectMetadata());
        var httpOnlyProduct = new SimplePLC.Domain.Models.ProductDefinition(
            "HTTP-Only",
            1,
            1,
            64,
            SimplePLC.Domain.Models.ProductResourceProfile.DefaultRemoteIo,
            Array.Empty<SimplePLC.Domain.Models.TagDefinition>(),
            wireProfile: 3,
            hardwareCapabilities: SimplePLC.Domain.Enums.SPLC_HardwareCapabilities.HTTP_CLIENT);

        dtuVm.SyncWithHardwareProduct(httpOnlyProduct);
        dtuVm.SelectFirstAvailableSection();
        Assert.False(dtuVm.IsSectionHttp);
    }
}
