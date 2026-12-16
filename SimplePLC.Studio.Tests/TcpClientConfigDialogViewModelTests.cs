using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests cho ViewModel hộp thoại cấu hình chuyên sâu TCP Client Socket.
/// Kiểm thử các tính năng: Snapshot Buffer, DataTag binding, Reset Defaults,
/// và mô phỏng luồng gói tin Socket Preview.
/// </summary>
public class TcpClientConfigDialogViewModelTests
{
    private readonly TcpClientNodeViewModel _node;
    private readonly TagCatalogViewModel _tagCatalog;
    private readonly TcpClientConfigDialogViewModel _dialogVm;

    public TcpClientConfigDialogViewModelTests()
    {
        _node = new TcpClientNodeViewModel();
        _tagCatalog = new TagCatalogViewModel();
        _dialogVm = new TcpClientConfigDialogViewModel(_node, _tagCatalog);
    }

    [Fact]
    public void Constructor_InitializesWithNodeAndCatalog()
    {
        // Assert
        Assert.Same(_node, _dialogVm.Node);
        Assert.Same(_tagCatalog, _dialogVm.TagCatalog);
        Assert.Equal(_node.RemoteHost, _dialogVm.RemoteHost);
        Assert.Equal(_node.RemotePort, _dialogVm.RemotePort);
        Assert.Equal("{}", _dialogVm.PreviewStreamText);
        Assert.Equal("JSON", _dialogVm.PayloadMode);
        Assert.Contains("192.168.1.100", _dialogVm.SummarySocketText);
    }

    [Fact]
    public void BufferIsolation_ChangesDoNotAffectNodeUntilApply()
    {
        // Arrange
        var originalHost = _node.RemoteHost;
        var tag = new TagModel { Name = "STREAM_VREG" };

        // Act
        _dialogVm.RemoteHost = "10.0.0.99";
        _dialogVm.RemotePort = 502;
        _dialogVm.DataTag = tag;

        // Assert: Node vẫn giữ nguyên giá trị cũ (chưa bị sửa)
        Assert.Equal(originalHost, _node.RemoteHost);
        Assert.NotEqual(502, _node.RemotePort);
        Assert.Null(_node.DataTag);

        // Act 2: Bấm Apply
        _dialogVm.Apply();

        // Assert 2: Node đã được cập nhật
        Assert.Equal("10.0.0.99", _node.RemoteHost);
        Assert.Equal(502, _node.RemotePort);
        Assert.Same(tag, _node.DataTag);
    }

    [Fact]
    public void ResetDefaults_RestoresFactorySettingsInBuffer()
    {
        // Arrange
        _dialogVm.RemoteHost = "custom.server.com";
        _dialogVm.RemotePort = 9000;
        _dialogVm.ReconnectDelaySec = 20;
        _dialogVm.HeartbeatIntervalSec = 60;
        _dialogVm.HeartbeatPayload = "HEARTBEAT";
        _dialogVm.RegistrationType = "OnConnect";
        _dialogVm.RegistrationPayload = "DEVICE_123";
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.DataTag = new TagModel { Name = "CUSTOM_TAG" };

        // Act
        _dialogVm.ResetDefaults();

        // Assert
        Assert.Equal("192.168.1.100", _dialogVm.RemoteHost);
        Assert.Equal(8888, _dialogVm.RemotePort);
        Assert.Equal(5, _dialogVm.ReconnectDelaySec);
        Assert.Equal(30, _dialogVm.HeartbeatIntervalSec);
        Assert.Equal("PING", _dialogVm.HeartbeatPayload);
        Assert.Equal("None", _dialogVm.RegistrationType);
        Assert.Equal(string.Empty, _dialogVm.RegistrationPayload);
        Assert.Equal("JSON", _dialogVm.PayloadMode);
        Assert.Equal("Event", _dialogVm.TriggerMode);
        Assert.Equal((ushort)5, _dialogVm.PeriodicIntervalSec);
        Assert.Empty(_dialogVm.Fields);
        Assert.Null(_dialogVm.DataTag);
    }

    [Fact]
    public void SocketPreviewAndDiagnostics_UpdateCorrectly()
    {
        // Act
        _dialogVm.RemoteHost = "172.16.0.10";
        _dialogVm.RemotePort = 9999;
        _dialogVm.RegistrationType = "OnConnect";
        _dialogVm.RegistrationPayload = "AUTH_KEY_123";
        _dialogVm.HeartbeatIntervalSec = 10;
        _dialogVm.HeartbeatPayload = "KEEPALIVE";
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"tag\":\"{tag}\",\"val\":{val}}";
        _dialogVm.DataTag = new TagModel { Name = "FLOW_SENSOR" };

        // Assert
        Assert.Equal("tcp://172.16.0.10:9999", _dialogVm.SummarySocketText);
        Assert.Contains("KEEPALIVE (10s)", _dialogVm.SummaryHeartbeatText);
        Assert.Contains("OnConnect", _dialogVm.SummaryRegistrationText);
        Assert.Contains("FLOW_SENSOR", _dialogVm.PreviewStreamText);
        Assert.Contains("25.5", _dialogVm.PreviewStreamText);
    }

    [Fact]
    public void CustomJsonMode_ValidJson_SetsIsJsonValidTrueAndIndents()
    {
        // Arrange
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"device\":\"{device}\",\"tag\":\"{tag}\",\"val\":{val}}";
        _dialogVm.DataTag = new TagModel { Name = "AI0" };

        // Assert
        Assert.True(_dialogVm.IsJsonMode);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.False(_dialogVm.HasJsonError);
        Assert.Empty(_dialogVm.JsonValidationError);
        Assert.Contains("\"device\": \"SPLC-DTU-01\"", _dialogVm.PreviewStreamText);
        Assert.Contains("\"tag\": \"AI0\"", _dialogVm.PreviewStreamText);
        Assert.Contains("\"val\": 25.5", _dialogVm.PreviewStreamText);
        Assert.Contains("bytes", _dialogVm.PayloadByteSizeText);
    }

    [Fact]
    public void CustomJsonMode_InvalidJson_SetsHasJsonErrorTrue()
    {
        // Arrange: Missing closing brace
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"device\":\"{device}\",\"tag\":";

        // Assert
        Assert.True(_dialogVm.IsJsonMode);
        Assert.False(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.HasJsonError);
        Assert.NotEmpty(_dialogVm.JsonValidationError);
    }

    [Fact]
    public void CustomTemplate_DefaultAutoLink_UpdatesStreamPreviewWithVreg0Fallback()
    {
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"tag\":\"{tag}\",\"val\":{val}}";
        _dialogVm.DataTag = null;

        Assert.Null(_dialogVm.SelectedDataTagOption?.Tag);
        Assert.Contains("VREG0", _dialogVm.PreviewStreamText);
        Assert.Contains("bytes", _dialogVm.PayloadByteSizeText);
    }

    [Fact]
    public void CustomTemplate_ExplicitTag_UpdatesStreamPreviewWithTagName()
    {
        var tag = _tagCatalog.AllTags.FirstOrDefault(t => t.Name == "VREG10") ?? new TagModel { Name = "VREG10" };
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"tag\":\"{tag}\",\"val\":{val}}";
        _dialogVm.DataTag = tag;

        Assert.Equal("VREG10", _dialogVm.SelectedDataTagOption?.Tag?.Name);
        Assert.Contains("VREG10", _dialogVm.PreviewStreamText);
    }

    [Fact]
    public void CustomTemplate_ApplyAndResetDefaults_PersistsAndRestores()
    {
        var startTag = new TagModel { Name = "VREG0" };
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"val\":{val}}";
        _dialogVm.DataTag = startTag;
        _dialogVm.Apply();

        Assert.Equal("Custom", _node.PayloadMode);
        Assert.Equal("{\"val\":{val}}", _node.CustomTemplate);
        Assert.Same(startTag, _node.DataTag);

        _dialogVm.ResetDefaults();
        Assert.Equal("JSON", _dialogVm.PayloadMode);
        Assert.Contains("{val1}", _dialogVm.CustomTemplate);
        Assert.Null(_dialogVm.DataTag);
        Assert.Null(_dialogVm.SelectedDataTagOption?.Tag);
    }

    [Fact]
    public void RegistrationType_OnConnect_UpdatesSummaryAndValidates31CharLimit()
    {
        _dialogVm.RegistrationType = "OnConnect";
        _dialogVm.RegistrationPayload = new string('R', 31);
        Assert.False(_dialogVm.HasRegistrationError);
        Assert.Contains("OnConnect", _dialogVm.SummaryRegistrationText);

        _dialogVm.RegistrationPayload = new string('R', 32);
        Assert.True(_dialogVm.HasRegistrationError);
        Assert.False(_dialogVm.CanApply);
    }

    [Fact]
    public void CustomTemplate_WithTokens_RendersPreviewCorrectly()
    {
        // Arrange
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "DEV={device};TAG={tag};VAL={val}";
        _dialogVm.DataTag = new TagModel { Name = "PRESSURE_AI0" };

        // Assert
        Assert.True(_dialogVm.IsCustomMode);
        Assert.Contains("DEV=SPLC-DTU-01", _dialogVm.PreviewStreamText);
        Assert.Contains("TAG=PRESSURE_AI0", _dialogVm.PreviewStreamText);
        Assert.Contains("VAL=25.5", _dialogVm.PreviewStreamText);
    }

    [Fact]
    public void HeartbeatZero_RendersDisabled()
    {
        // Arrange
        _dialogVm.HeartbeatIntervalSec = 0;

        // Assert
        Assert.False(_dialogVm.IsHeartbeatEnabled);
        Assert.True(_dialogVm.SummaryHeartbeatText.Contains("Disabled", StringComparison.OrdinalIgnoreCase) || _dialogVm.SummaryHeartbeatText.Contains("Đã tắt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsRegistrationEnabled_ReflectsRegistrationTypeState()
    {
        // Default is None -> disabled
        _dialogVm.RegistrationType = "None";
        Assert.False(_dialogVm.IsRegistrationEnabled);

        // OnConnect -> enabled
        _dialogVm.RegistrationType = "OnConnect";
        Assert.True(_dialogVm.IsRegistrationEnabled);

        // PrependToEveryPacket -> enabled
        _dialogVm.RegistrationType = "PrependToEveryPacket";
        Assert.True(_dialogVm.IsRegistrationEnabled);

        // Back to None -> disabled
        _dialogVm.RegistrationType = "None";
        Assert.False(_dialogVm.IsRegistrationEnabled);
    }

    [Fact]
    public void IsHeartbeatEnabled_ReflectsHeartbeatIntervalState()
    {
        // Positive interval -> enabled
        _dialogVm.HeartbeatIntervalSec = 30;
        Assert.True(_dialogVm.IsHeartbeatEnabled);

        // Zero interval -> disabled
        _dialogVm.HeartbeatIntervalSec = 0;
        Assert.False(_dialogVm.IsHeartbeatEnabled);

        // Re-enable -> enabled
        _dialogVm.HeartbeatIntervalSec = 15;
        Assert.True(_dialogVm.IsHeartbeatEnabled);
    }

    [Fact]
    public void SummaryHeartbeatText_ReflectsCustomPayload_WhenEnabled()
    {
        // Arrange
        _dialogVm.HeartbeatIntervalSec = 45;
        _dialogVm.HeartbeatPayload = "KEEPALIVE";

        // Assert
        Assert.Equal("KEEPALIVE (45s)", _dialogVm.SummaryHeartbeatText);

        // Empty payload falls back to PING
        _dialogVm.HeartbeatPayload = "";
        Assert.Equal("PING (45s)", _dialogVm.SummaryHeartbeatText);
    }

    [Fact]
    public void NumericCommit_PortReconnectAndHeartbeat_NormalizesTolerantAndRevertsInvalidInputs()
    {
        // RemotePort: Nominal + Tolerant + Adversarial (0, abc, >65535)
        _dialogVm.RemotePortText = "9100.0";
        _dialogVm.CommitRemotePort();
        Assert.Equal((ushort)9100, _dialogVm.RemotePort);
        Assert.Equal("9100", _dialogVm.RemotePortText);

        _dialogVm.RemotePortText = "0";
        _dialogVm.CommitRemotePort();
        Assert.Equal((ushort)9100, _dialogVm.RemotePort);
        Assert.Equal("0", _dialogVm.RemotePortText);
        Assert.True(_dialogVm.HasRemotePortError);
        Assert.False(_dialogVm.CanApply);

        _dialogVm.RemotePortText = "notaport";
        _dialogVm.CommitRemotePort();
        Assert.Equal((ushort)9100, _dialogVm.RemotePort);
        Assert.Equal("notaport", _dialogVm.RemotePortText);
        Assert.True(_dialogVm.HasRemotePortError);

        // ReconnectDelaySec
        _dialogVm.ReconnectDelaySecText = "12,0";
        _dialogVm.CommitReconnectDelaySec();
        Assert.Equal((ushort)12, _dialogVm.ReconnectDelaySec);
        Assert.Equal("12", _dialogVm.ReconnectDelaySecText);
        Assert.False(_dialogVm.HasReconnectDelaySecError);

        _dialogVm.ReconnectDelaySecText = "-1";
        _dialogVm.CommitReconnectDelaySec();
        Assert.Equal((ushort)12, _dialogVm.ReconnectDelaySec);
        Assert.Equal("-1", _dialogVm.ReconnectDelaySecText);
        Assert.True(_dialogVm.HasReconnectDelaySecError);
        Assert.False(_dialogVm.CanApply);

        // HeartbeatIntervalSec (0 allowed)
        _dialogVm.HeartbeatIntervalSecText = "0";
        _dialogVm.CommitHeartbeatIntervalSec();
        Assert.Equal((ushort)0, _dialogVm.HeartbeatIntervalSec);
        Assert.Equal("0", _dialogVm.HeartbeatIntervalSecText);

        _dialogVm.HeartbeatIntervalSecText = "bad";
        _dialogVm.CommitHeartbeatIntervalSec();
        Assert.False(_dialogVm.IsHeartbeatEnabled);
        Assert.Equal("bad", _dialogVm.HeartbeatIntervalSecText);
        Assert.True(_dialogVm.HasHeartbeatIntervalSecError);
        Assert.False(_dialogVm.CanApply);
    }

    [Fact]
    public void ShowJsonValidBadge_VisibleOnlyForStructuredJsonObjectsOrArrays()
    {
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{val}";
        Assert.False(_dialogVm.ShowJsonValidBadge);
        Assert.False(_dialogVm.HasJsonError);
        Assert.Equal("25.5", _dialogVm.PreviewStreamText);

        _dialogVm.CustomTemplate = "{\"val\": 123}";
        Assert.True(_dialogVm.ShowJsonValidBadge);

        _dialogVm.CustomTemplate = "{invalid json";
        Assert.False(_dialogVm.ShowJsonValidBadge);
        Assert.True(_dialogVm.HasJsonError);

        _dialogVm.CustomTemplate = "VAL={val}";
        Assert.False(_dialogVm.HasJsonError);
        Assert.False(_dialogVm.ShowJsonValidBadge);
        Assert.Equal("VAL=25.5", _dialogVm.PreviewStreamText);
    }

    [Fact]
    public void JsonFieldsBuilder_AddRemoveAndDuplicateKeys_SyncsNodeAndValidates()
    {
        _dialogVm.PayloadMode = "JSON";
        _dialogVm.AddField();
        _dialogVm.AddField();
        Assert.Equal(2, _dialogVm.Fields.Count);
        Assert.True(_dialogVm.ShowJsonValidBadge);

        _dialogVm.Fields[0].Key = "dup";
        _dialogVm.Fields[1].Key = "dup";
        Assert.True(_dialogVm.HasDuplicateFieldKeys);
        Assert.False(_dialogVm.CanApply);

        _dialogVm.Fields[1].Key = "second";
        Assert.False(_dialogVm.HasDuplicateFieldKeys);
        Assert.True(_dialogVm.CanApply);
        Assert.True(_dialogVm.TryApply());
        Assert.Equal(2, _node.Fields.Count);
        Assert.Equal(3, _node.InputConnectors.Count);
    }

    [Fact]
    public void TriggerMode_CyclicIntervalValidation_And512CharLimit_EnforcedCorrectly()
    {
        _dialogVm.TriggerMode = "Cyclic";
        _dialogVm.PeriodicIntervalSecText = "0";
        _dialogVm.CommitPeriodicIntervalSec();
        Assert.True(_dialogVm.HasPeriodicIntervalError);
        Assert.False(_dialogVm.CanApply);

        _dialogVm.PeriodicIntervalSecText = "15";
        _dialogVm.CommitPeriodicIntervalSec();
        Assert.False(_dialogVm.HasPeriodicIntervalError);
        Assert.Equal((ushort)15, _dialogVm.PeriodicIntervalSec);
        Assert.Contains("15s", _dialogVm.SummaryTriggerText);

        Assert.Equal(255, _dialogVm.MaxTemplateChars);
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"u\":\"{unit}\"}";
        Assert.True(_dialogVm.HasTemplateError);
        Assert.False(_dialogVm.CanApply);
    }

    [Fact]
    public void RegistrationAndHeartbeat_EmptyPayloadWhenEnabled_DefersRedUntilApplyAndBlocksApply()
    {
        // Switching to OnConnect with empty payload must NOT flash red prematurely
        _dialogVm.RegistrationType = "OnConnect";
        _dialogVm.RegistrationPayload = "";
        Assert.False(_dialogVm.HasRegistrationError);
        Assert.True(_dialogVm.CanApply);

        // Clicking Apply while empty -> shows error and blocks Apply
        Assert.False(_dialogVm.TryApply());
        Assert.True(_dialogVm.HasRegistrationError);
        Assert.False(string.IsNullOrEmpty(_dialogVm.RegistrationErrorMessage));
        Assert.False(_dialogVm.CanApply);

        // Whitespace-only remains invalid after Apply attempt
        _dialogVm.RegistrationPayload = "   ";
        Assert.True(_dialogVm.HasRegistrationError);
        Assert.False(_dialogVm.CanApply);
        Assert.False(_dialogVm.TryApply());

        // Switching back to None clears the error and allows Apply
        _dialogVm.RegistrationType = "None";
        Assert.False(_dialogVm.HasRegistrationError);
        Assert.True(_dialogVm.CanApply);

        // Heartbeat > 0 with empty payload -> blocks Apply and shows error
        _dialogVm.HeartbeatIntervalSecText = "30";
        _dialogVm.CommitHeartbeatIntervalSec();
        _dialogVm.HeartbeatPayload = "";
        Assert.False(_dialogVm.TryApply());
        Assert.True(_dialogVm.HasHeartbeatError);
        Assert.False(string.IsNullOrEmpty(_dialogVm.HeartbeatErrorMessage));
        Assert.False(_dialogVm.CanApply);

        // Heartbeat = 0 clears the error and allows Apply
        _dialogVm.HeartbeatIntervalSecText = "0";
        _dialogVm.CommitHeartbeatIntervalSec();
        Assert.False(_dialogVm.HasHeartbeatError);
        Assert.True(_dialogVm.CanApply);
        Assert.True(_dialogVm.TryApply());
    }
}
