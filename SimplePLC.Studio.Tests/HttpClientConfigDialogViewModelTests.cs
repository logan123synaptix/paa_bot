using System.Linq;
using SimplePLC.Domain.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Unit tests cho ViewModel hộp thoại cấu hình chuyên sâu HTTP Client.
/// Kiểm thử các tính năng: Snapshot Buffer, Visual Field Builder, Caret Insertion,
/// Phân luồng Event vs Cyclic, xác thực cú pháp JSON thời gian thực và thông tin chẩn đoán.
/// </summary>
public class HttpClientConfigDialogViewModelTests
{
    private readonly HttpClientNodeViewModel _node;
    private readonly TagCatalogViewModel _tagCatalog;
    private readonly HttpClientConfigDialogViewModel _dialogVm;

    public HttpClientConfigDialogViewModelTests()
    {
        _node = new HttpClientNodeViewModel();
        _tagCatalog = new TagCatalogViewModel();
        _dialogVm = new HttpClientConfigDialogViewModel(_node, _tagCatalog);
    }

    [Fact]
    public void Constructor_InitializesWithNodeAndRendersPreview()
    {
        // Assert
        Assert.Same(_node, _dialogVm.Node);
        Assert.Same(_tagCatalog, _dialogVm.TagCatalog);
        Assert.Equal(_node.Method, _dialogVm.Method);
        Assert.Equal(_node.Url, _dialogVm.Url);
        Assert.NotEmpty(_dialogVm.PreviewPayloadText);
        Assert.Contains("\"di0\"", _dialogVm.PreviewPayloadText);
        Assert.DoesNotContain("\"device\"", _dialogVm.PreviewPayloadText);
        Assert.DoesNotContain("\"ts\"", _dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void InsertPlaceholderAtCaret_InsertsAtPreciseLocation()
    {
        // Arrange
        _dialogVm.CustomTemplate = "{\"key\": \"\"}";

        // Act: Chèn token {val} vào giữa cặp dấu ngoặc kép "" tại caretIndex = 9
        int newCaret = _dialogVm.InsertPlaceholderAtCaret("{val}", 9);

        // Assert
        Assert.Equal("{\"key\": \"{val}\"}", _dialogVm.CustomTemplate);
        Assert.Equal(14, newCaret);
        Assert.True(_dialogVm.IsJsonValid);
    }

    [Fact]
    public void BufferIsolation_ChangesDoNotAffectNodeUntilApply()
    {
        // Arrange
        var originalUrl = _node.Url;

        // Act
        _dialogVm.Url = "http://modified.server.com";
        _dialogVm.AddField();

        // Assert: Node vẫn giữ nguyên giá trị cũ (chưa bị sửa)
        Assert.Equal(originalUrl, _node.Url);
        Assert.NotEqual(_dialogVm.Fields.Count, _node.Fields.Count);

        // Act 2: Bấm Apply
        _dialogVm.Apply();

        // Assert 2: Node đã được cập nhật
        Assert.Equal("http://modified.server.com", _node.Url);
        Assert.Equal(_dialogVm.Fields.Count, _node.Fields.Count);
    }

    [Fact]
    public void ResetDefaults_RestoresFactorySettingsInBuffer()
    {
        // Arrange
        _dialogVm.Method = "PUT";
        _dialogVm.Url = "https://custom.endpoint.com/api";
        _dialogVm.TimeoutSec = 45;
        _dialogVm.PeriodicIntervalSec = 120;
        _dialogVm.PayloadMode = "Raw";

        // Act
        _dialogVm.ResetDefaults();

        // Assert
        Assert.Equal("POST", _dialogVm.Method);
        Assert.Equal("http://api.myserver.com/telemetry", _dialogVm.Url);
        Assert.Equal(10, _dialogVm.TimeoutSec);
        Assert.Equal(30, _dialogVm.PeriodicIntervalSec);
        Assert.Equal("JSON", _dialogVm.PayloadMode);
    }

    [Fact]
    public void FieldsBuilder_AddAndRemoveFields_UpdatesJsonPreview()
    {
        // Arrange
        _dialogVm.PayloadMode = "JSON";
        _dialogVm.Fields.Clear();

        // Act: Thêm 2 trường
        _dialogVm.Fields.Add(new HttpPayloadFieldViewModel("temp", new TagModel { Name = "AI0" }, "", _dialogVm.UpdatePreview));
        _dialogVm.Fields.Add(new HttpPayloadFieldViewModel("speed", new TagModel { Name = "VREG1" }, "", _dialogVm.UpdatePreview));
        _dialogVm.UpdatePreview();

        // Assert
        Assert.Contains("temp", _dialogVm.PreviewPayloadText);
        Assert.Contains("speed", _dialogVm.PreviewPayloadText);
        Assert.True(_dialogVm.IsJsonValid);

        // Act 2: Xóa 1 trường
        _dialogVm.RemoveField(_dialogVm.Fields.First());

        // Assert 2
        Assert.DoesNotContain("temp", _dialogVm.PreviewPayloadText);
        Assert.Contains("speed", _dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void TriggerMode_EventAndCyclic_TogglesPeriodicState()
    {
        // Act: Chọn Event
        _dialogVm.TriggerMode = "Event";
        Assert.True(_dialogVm.IsEventMode);
        Assert.False(_dialogVm.IsPeriodicMode);

        // Act: Chọn Cyclic
        _dialogVm.TriggerMode = "Cyclic";
        Assert.False(_dialogVm.IsEventMode);
        Assert.True(_dialogVm.IsPeriodicMode);
    }

    [Fact]
    public void CustomTemplate_InvalidJson_ReportsSyntaxError()
    {
        // Arrange
        _dialogVm.PayloadMode = "Custom";

        // Act: Nhập JSON sai cú pháp (thiếu ngoặc đóng hoặc thừa chuỗi ngoài)
        _dialogVm.CustomTemplate = "{\"device\": \"test\"} trailing_garbage";

        // Assert
        Assert.False(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.HasJsonError);
        Assert.NotEmpty(_dialogVm.JsonValidationError);
    }

    [Fact]
    public void LegacyRawNode_OnOpen_MigratesToCustomTemplateVal1()
    {
        var legacyNode = new HttpClientNodeViewModel("http://192.168.1.10/in", "POST")
        {
            PayloadMode = "Raw",
            CustomTemplate = string.Empty
        };

        var vm = new HttpClientConfigDialogViewModel(legacyNode, _tagCatalog);
        Assert.Equal("Custom", vm.PayloadMode);
        Assert.Equal("{val1}", vm.CustomTemplate);
        Assert.False(vm.IsDataTagVisible);
    }

    [Fact]
    public void DiagnosticSummary_Properties_ReflectBufferChanges()
    {
        // Arrange
        _dialogVm.Method = "PUT";
        _dialogVm.Url = "https://telemetry.io/v1";
        _dialogVm.TriggerMode = "Cyclic";
        _dialogVm.PeriodicIntervalSec = 15;

        // Assert
        Assert.Equal("PUT https://telemetry.io/v1", _dialogVm.SummaryEndpointText);
        Assert.Contains("15s", _dialogVm.SummaryTriggerText);
        Assert.NotEmpty(_dialogVm.PayloadByteSizeText);
    }

    [Fact]
    public void CleanDefaultTag_AvoidsTagNone()
    {
        // Arrange
        var catalog = new TagCatalogViewModel();
        catalog.AllTags.Clear();
        catalog.AllTags.Add(new TagModel { Name = "NONE", Kind = TagKind.None });
        catalog.AllTags.Add(new TagModel { Name = "VREG_FLOW", Kind = TagKind.VirtualRegister });

        // Act: Khởi tạo với catalog chứa tag NONE ở đầu
        var vm = new HttpClientConfigDialogViewModel(new HttpClientNodeViewModel(), catalog);

        // Assert: Trường mẫu tạo ra phải là VREG_FLOW chứ không phải NONE
        Assert.NotEmpty(vm.Fields);
        Assert.NotEqual("none", vm.Fields[0].Key);
        Assert.Equal("vreg_flow", vm.Fields[0].Key);
    }

    [Fact]
    public void CustomJsonMode_MultiTagVal1AndVal2_RendersValidJsonPreview()
    {
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"temp\":{val1},\"hum\":{val2}}";

        Assert.True(_dialogVm.IsCustomMode);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.Contains("\"temp\": 25.5", _dialogVm.PreviewPayloadText);
        Assert.Contains("\"hum\": 25.5", _dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void CustomJsonMode_ValidJson_SetsIsJsonValidTrueAndIndents()
    {
        // Arrange: Chuỗi JSON viết liền 1 dòng
        _dialogVm.PayloadMode = "Custom";
        _dialogVm.CustomTemplate = "{\"device\":\"{device}\",\"tag\":\"{tag}\",\"val\":{val}}";

        // Assert: ViewModel tự động parse và thụt lề 2 spaces
        Assert.True(_dialogVm.IsJsonMode);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.False(_dialogVm.HasJsonError);
        Assert.Empty(_dialogVm.JsonValidationError);
        Assert.Contains("\"device\": \"SPLC-DTU-01\"", _dialogVm.PreviewPayloadText);
        Assert.Contains("\"tag\": \"VREG0\"", _dialogVm.PreviewPayloadText);
        Assert.Contains("\"val\": 25.5", _dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void PayloadModeChanged_JsonAndCustom_PreservesApplicationJsonContentType()
    {
        _dialogVm.PayloadMode = "JSON";
        Assert.Equal("Content-Type: application/json", _dialogVm.CustomHeaders);
        Assert.Equal("application/json", _dialogVm.SummaryContentType);

        _dialogVm.PayloadMode = "Custom";
        Assert.Equal("Content-Type: application/json", _dialogVm.CustomHeaders);
        Assert.Equal("application/json", _dialogVm.SummaryContentType);
    }

    [Fact]
    public void RawMode_ApplyAndResetDefaults_PersistsAndRestores()
    {
        // Act: Gán Tag cụ thể và Apply
        _dialogVm.PayloadMode = "Raw";
        var startTag = new TagModel { Name = "VREG10" };
        _dialogVm.DataTag = startTag;
        _dialogVm.Apply();

        // Assert Node
        Assert.Equal("Raw", _node.PayloadMode);
        Assert.Same(startTag, _node.DataTag);

        // Act 2: Reset Defaults
        _dialogVm.ResetDefaults();
        Assert.Equal("JSON", _dialogVm.PayloadMode);
        Assert.Null(_dialogVm.DataTag);
        Assert.Null(_dialogVm.SelectedDataTagOption?.Tag);
    }

    [Fact]
    public void NumericCommit_TimeoutAndInterval_NormalizesTolerantAndRevertsInvalidInputs()
    {
        // Nominal
        _dialogVm.TimeoutSecText = "20";
        _dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)20, _dialogVm.TimeoutSec);
        Assert.Equal("20", _dialogVm.TimeoutSecText);

        // Tolerant normalization
        _dialogVm.TimeoutSecText = "15.0";
        _dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)15, _dialogVm.TimeoutSec);
        Assert.Equal("15", _dialogVm.TimeoutSecText);

        // Adversarial: non-numeric & out-of-range (>30, empty) -> keeps raw text, sets error, blocks Apply
        _dialogVm.TimeoutSecText = "abc";
        _dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)15, _dialogVm.TimeoutSec);
        Assert.Equal("abc", _dialogVm.TimeoutSecText);
        Assert.True(_dialogVm.HasTimeoutSecError);
        Assert.False(_dialogVm.CanApply);
        Assert.False(_dialogVm.TryApply());

        _dialogVm.TimeoutSecText = "99";
        _dialogVm.CommitTimeoutSec();
        Assert.Equal((ushort)15, _dialogVm.TimeoutSec);
        Assert.Equal("99", _dialogVm.TimeoutSecText);
        Assert.True(_dialogVm.HasTimeoutSecError);

        // PeriodicIntervalSec (hidden in Event mode -> does not block; visible in Cyclic -> blocks)
        _dialogVm.TriggerMode = "Cyclic";
        _dialogVm.PeriodicIntervalSecText = "45,0";
        _dialogVm.CommitPeriodicIntervalSec();
        Assert.Equal((ushort)45, _dialogVm.PeriodicIntervalSec);
        Assert.Equal("45", _dialogVm.PeriodicIntervalSecText);
        Assert.False(_dialogVm.HasPeriodicIntervalSecError);

        _dialogVm.PeriodicIntervalSecText = "";
        _dialogVm.CommitPeriodicIntervalSec();
        Assert.Equal((ushort)45, _dialogVm.PeriodicIntervalSec);
        Assert.Equal("", _dialogVm.PeriodicIntervalSecText);
        Assert.True(_dialogVm.HasPeriodicIntervalSecError);
        Assert.False(_dialogVm.CanApply);
    }

    [Fact]
    public void AddField_AutoSelectsNextUnusedTagAndUniqueKey_AndUpdatesMultiFieldPreview()
    {
        // Arrange: default initialization creates 1 field (DI0 -> "di0")
        Assert.Single(_dialogVm.Fields);
        string firstKey = _dialogVm.Fields[0].Key;

        // Act: click + Add Data Field 3 more times
        _dialogVm.AddField();
        _dialogVm.AddField();
        _dialogVm.AddField();

        // Assert: 4 distinct keys and distinct tags, valid JSON preview with all 4 keys
        Assert.Equal(4, _dialogVm.Fields.Count);
        var keys = _dialogVm.Fields.Select(f => f.Key).ToList();
        Assert.Equal(4, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(firstKey, keys[0]);

        Assert.False(_dialogVm.HasDuplicateFieldKeys);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.CanApply);

        foreach (string key in keys)
        {
            Assert.Contains($"\"{key}\":", _dialogVm.PreviewPayloadText);
        }
    }

    [Fact]
    public void Fields_DuplicateJsonKey_MarksJsonInvalid_ShowsErrorAndBlocksApply()
    {
        // Arrange
        _dialogVm.AddField();
        Assert.Equal(2, _dialogVm.Fields.Count);

        // Act 1: force duplicate key
        _dialogVm.Fields[0].Key = "sensor_val";
        _dialogVm.Fields[1].Key = "sensor_val";

        // Assert 1: duplicate error active, JSON marked invalid, Apply blocked
        Assert.True(_dialogVm.HasDuplicateFieldKeys);
        Assert.Contains("sensor_val", _dialogVm.FieldKeysErrorMessage);
        Assert.False(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.HasValidationErrors);
        Assert.False(_dialogVm.CanApply);
        Assert.False(_dialogVm.TryApply());

        // Act 2: resolve duplicate key
        _dialogVm.Fields[1].Key = "sensor_val_2";

        // Assert 2: error cleared, JSON valid, Apply allowed
        Assert.False(_dialogVm.HasDuplicateFieldKeys);
        Assert.Equal(string.Empty, _dialogVm.FieldKeysErrorMessage);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.CanApply);
        Assert.True(_dialogVm.TryApply());
    }

    [Fact]
    public void AddField_CapsAtMaxFields8_AndDeduplicatesKeySuffixWhenTagsExhausted()
    {
        // Arrange: build a catalog with only 2 real tags so AddField must wrap around and suffix keys
        var tinyCatalog = new TagCatalogViewModel();
        while (tinyCatalog.AllTags.Count > 3)
        {
            tinyCatalog.AllTags.RemoveAt(tinyCatalog.AllTags.Count - 1);
        }

        var node = new HttpClientNodeViewModel("http://api.local/hook", "POST");
        var vm = new HttpClientConfigDialogViewModel(node, tinyCatalog);

        // Act: add up to 10 times (must cap at vm.MaxFields = 8)
        for (int i = 0; i < 10; i++)
        {
            vm.AddField();
        }

        // Assert
        Assert.Equal(vm.MaxFields, vm.Fields.Count);
        var keys = vm.Fields.Select(f => f.Key).ToList();
        Assert.Equal(vm.MaxFields, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.False(vm.HasDuplicateFieldKeys);
        Assert.True(vm.IsJsonValid);
        Assert.True(vm.CanApply);
    }

    [Fact]
    public void Fields_WhitespaceDuplicateRemoveModeSwitchAndReset_HandledCleanly()
    {
        // 1. Whitespace-padded duplicate key (" sensor " vs "sensor")
        _dialogVm.AddField();
        _dialogVm.Fields[0].Key = "sensor";
        _dialogVm.Fields[1].Key = " sensor ";
        Assert.True(_dialogVm.HasDuplicateFieldKeys);
        Assert.False(_dialogVm.IsJsonValid);
        Assert.False(_dialogVm.CanApply);

        // 2. Switching to Custom mode unblocks Apply; switching back to JSON re-blocks Apply
        _dialogVm.PayloadMode = "Custom";
        Assert.True(_dialogVm.CanApply);
        _dialogVm.PayloadMode = "JSON";
        Assert.False(_dialogVm.CanApply);

        // 3. Removing the duplicate field restores valid JSON and CanApply
        _dialogVm.RemoveField(_dialogVm.Fields[1]);
        Assert.False(_dialogVm.HasDuplicateFieldKeys);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.CanApply);

        // 4. Re-introduce duplicate and verify ResetDefaults clears it
        _dialogVm.AddField();
        _dialogVm.Fields[0].Key = "dup";
        _dialogVm.Fields[1].Key = "dup";
        Assert.True(_dialogVm.HasDuplicateFieldKeys);

        _dialogVm.ResetDefaults();
        Assert.False(_dialogVm.HasDuplicateFieldKeys);
        Assert.True(_dialogVm.IsJsonValid);
        Assert.True(_dialogVm.CanApply);
    }

    [Fact]
    public void Fields_ChangingTagDataType_UpdatesPreviewSampleValue()
    {
        var boolTag = _tagCatalog.AllTags.First(t => t.Kind != TagKind.None && t.DataType == TagDataType.Boolean);
        var intTag = _tagCatalog.AllTags.First(t => t.Kind != TagKind.None && t.DataType == TagDataType.Int32);

        _dialogVm.Fields[0].Key = "metric";
        _dialogVm.Fields[0].Tag = boolTag;
        Assert.Contains("\"metric\": 1", _dialogVm.PreviewPayloadText);

        _dialogVm.Fields[0].Tag = intTag;
        Assert.Contains("\"metric\": 100", _dialogVm.PreviewPayloadText);
    }

    [Fact]
    public void Url_InvalidOrOver87Chars_SetsHasUrlErrorAndBlocksApply()
    {
        // Empty URL
        _dialogVm.Url = "";
        Assert.True(_dialogVm.HasUrlError);
        Assert.False(_dialogVm.CanApply);
        Assert.False(_dialogVm.TryApply());

        // Missing http:// prefix
        _dialogVm.Url = "api.myserver.com/telemetry";
        Assert.True(_dialogVm.HasUrlError);
        Assert.False(_dialogVm.CanApply);

        // 88 chars -> exceeds 87-char MCU limit
        _dialogVm.Url = "http://192.168.1.10:8080/api/v1/telemetry/" + new string('a', 46);
        Assert.Equal(88, _dialogVm.Url.Length);
        Assert.True(_dialogVm.HasUrlError);
        Assert.False(_dialogVm.CanApply);

        // Exact 87 chars -> valid & Apply unblocked
        _dialogVm.Url = "http://192.168.1.10:8080/api/v1/telemetry/" + new string('a', 45);
        Assert.Equal(87, _dialogVm.Url.Length);
        Assert.False(_dialogVm.HasUrlError);
        Assert.True(_dialogVm.CanApply);
        Assert.True(_dialogVm.TryApply());
    }

    [Fact]
    public void RuleCompiler_HttpDuplicateFieldKeys_EmitsHardAuthoringError()
    {
        var node = new HttpClientNodeViewModel("http://api.local/hook", "POST");
        var di0 = _tagCatalog.AllTags.First(t => t.Kind != TagKind.None);
        node.Fields.Add(new HttpPayloadFieldViewModel("dup_key", di0));
        node.Fields.Add(new HttpPayloadFieldViewModel("dup_key", di0));

        var compiler = new SimplePLC.Studio.Services.RuleCompiler();
        var product = SimplePLC.Studio.Services.AppServices.Instance.CurrentProduct;
        var result = compiler.Compile(new[] { node }, Array.Empty<ConnectionViewModel>(), _tagCatalog, product);

        Assert.Contains(result.Diagnostics, d => d.IsHardAuthoringError && d.NodeId == node.Id && d.Message.Contains("dup_key"));
    }

    [Fact]
    public void ApplyHeaderPreset_StacksMultipleHeaders_AndReplacesContentTypeWithoutDuplication()
    {
        // Default has Content-Type: application/json
        Assert.Equal("Content-Type: application/json", _dialogVm.CustomHeaders);

        // Switching Content-Type preset replaces instead of duplicating
        _dialogVm.ApplyHeaderPreset("Content-Type: text/plain");
        Assert.Equal("Content-Type: text/plain", _dialogVm.CustomHeaders);

        // Adding Bearer & API-Key stacks multiple header lines separated by \n WITHOUT premature red error
        _dialogVm.ApplyHeaderPreset("Authorization: Bearer <token>");
        _dialogVm.ApplyHeaderPreset("X-API-Key: <key>");
        Assert.Equal("Content-Type: text/plain\nAuthorization: Bearer <token>\nX-API-Key: <key>", _dialogVm.CustomHeaders);
        Assert.False(_dialogVm.HasHeadersError);
        Assert.True(_dialogVm.CanApply);

        // Switching Authorization preset to Basic replaces Bearer instead of duplicating Authorization
        _dialogVm.ApplyHeaderPreset("Authorization: Basic <base64>");
        Assert.Equal("Content-Type: text/plain\nAuthorization: Basic <base64>\nX-API-Key: <key>", _dialogVm.CustomHeaders);
        Assert.False(_dialogVm.HasHeadersError);

        // Clicking Apply while placeholders are still unreplaced -> shows red error and blocks Apply
        Assert.False(_dialogVm.TryApply());
        Assert.True(_dialogVm.HasHeadersError);
        Assert.False(_dialogVm.CanApply);

        // Replacing placeholders with real credentials clears error and unblocks Apply
        _dialogVm.CustomHeaders = "Content-Type: text/plain\nAuthorization: Basic dXNlcjpwYXNz\nX-API-Key: k123";
        Assert.False(_dialogVm.HasHeadersError);
        Assert.True(_dialogVm.CanApply);
        Assert.True(_dialogVm.TryApply());
    }
}
