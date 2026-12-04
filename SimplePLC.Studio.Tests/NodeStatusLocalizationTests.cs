using System;
using System.Collections.Generic;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử đơn vị TDD xác minh toàn bộ status pill của các khối FBD hiển thị song ngữ (VI / EN)
/// nhất quán và tự động cập nhật khi đổi ngôn ngữ IDE.
/// </summary>
[Collection("LocalizationTests")]
public sealed class NodeStatusLocalizationTests : IDisposable
{
    private readonly string _originalLanguage;

    public NodeStatusLocalizationTests()
    {
        _originalLanguage = LocalizationService.Instance.CurrentLanguage;
    }

    public void Dispose()
    {
        LocalizationService.Instance.CurrentLanguage = _originalLanguage;
    }

    [Theory]
    [InlineData("vi", "CHỜ 250ms", "ĐẠT (TRIG)")]
    [InlineData("en", "WAIT 250ms", "TRUE (TRIG)")]
    public void TriggerNodeViewModel_TriggerStatusPillText_LocalizesAllStates(
        string lang,
        string expectedWaitText,
        string expectedTriggeredText)
    {
        LocalizationService.Instance.CurrentLanguage = lang;
        var node = new TriggerNodeViewModel
        {
            InputTag = new TagModel { Name = "DI0" },
            SimDiagText = lang == "vi" ? "Chưa có xung" : "No edge"
        };

        // Idle (chưa mô phỏng) -> hiển thị TriggerParamText
        Assert.Equal(node.TriggerParamText, node.TriggerStatusPillText);

        // Waiting dwell
        node.IsSimEvaluated = true;
        node.IsSimWaitingDwell = true;
        node.SimDwellRemainingMs = 250;
        Assert.Equal(expectedWaitText, node.TriggerStatusPillText);

        // Triggered
        node.IsSimWaitingDwell = false;
        node.IsSimTriggered = true;
        Assert.Equal(expectedTriggeredText, node.TriggerStatusPillText);

        // Evaluated but not triggered & not waiting dwell -> SimDiagText
        node.IsSimTriggered = false;
        Assert.Equal(node.SimDiagText, node.TriggerStatusPillText);
    }

    [Theory]
    [InlineData("vi", "BỊ KHÓA", "CHO PHÉP")]
    [InlineData("en", "BLOCKED", "PASS")]
    public void GuardNodeViewModel_GuardStatusPillText_LocalizesAllStates(
        string lang,
        string expectedBlockedText,
        string expectedPassedText)
    {
        LocalizationService.Instance.CurrentLanguage = lang;
        var node = new GuardNodeViewModel(new TagModel { Name = "VFLAG0" });

        // Idle -> GuardAddressText
        Assert.Equal("VFLAG0", node.GuardStatusPillText);

        // Blocked
        node.IsSimBlocked = true;
        node.IsSimPassed = false;
        Assert.Equal(expectedBlockedText, node.GuardStatusPillText);

        // Passed
        node.IsSimBlocked = false;
        node.IsSimPassed = true;
        Assert.Equal(expectedPassedText, node.GuardStatusPillText);
    }

    [Theory]
    [InlineData("vi", "✓ ĐẠT", "KHÔNG ĐẠT")]
    [InlineData("en", "✓ TRUE", "FALSE")]
    public void ComparatorNodeViewModel_ConditionPassedText_LocalizesBothLanguages(
        string lang,
        string expectedMet,
        string expectedNotMet)
    {
        LocalizationService.Instance.CurrentLanguage = lang;
        var node = new ComparatorNodeViewModel();

        node.IsConditionMet = true;
        Assert.Equal(expectedMet, node.ConditionPassedText);

        node.IsConditionMet = false;
        Assert.Equal(expectedNotMet, node.ConditionPassedText);
    }

    [Theory]
    [InlineData("vi", "LỖI: ConnectionLost", "5 bản tin", "SẴN SÀNG")]
    [InlineData("en", "ERR: ConnectionLost", "5 msgs", "READY")]
    public void MqttSubscribeNodeViewModel_StatusPillText_LocalizesAllStates(
        string lang,
        string expectedErr,
        string expectedMsgs,
        string expectedReady)
    {
        LocalizationService.Instance.CurrentLanguage = lang;
        var node = new MqttSubscribeNodeViewModel();

        // Ready
        Assert.Equal(expectedReady, node.StatusPillText);

        // MsgCount > 0
        node.MsgCount = 5;
        Assert.Equal(expectedMsgs, node.StatusPillText);

        // Error active
        node.IsErrorActive = true;
        node.LastErrorCode = SimplePLC.Protocol.Enums.MqttErrorCode.ConnectionLost;
        Assert.Equal(expectedErr, node.StatusPillText);
    }

    [Theory]
    [InlineData("vi", "LỖI: HẾT GIỜ", "LỖI: CRC", "HỢP LỆ", "3 lượt đọc", "SẴN SÀNG")]
    [InlineData("en", "ERR: TIMEOUT", "ERR: CRC", "VALID", "3 polls", "READY")]
    public void ModbusReadNodeViewModel_StatusPillText_LocalizesAllStates(
        string lang,
        string expectedTimeout,
        string expectedCustomErr,
        string expectedValid,
        string expectedPolls,
        string expectedReady)
    {
        LocalizationService.Instance.CurrentLanguage = lang;
        var node = new ModbusReadNodeViewModel();

        // Ready
        Assert.Equal(expectedReady, node.StatusPillText);

        // PollCount > 0
        node.PollCount = 3;
        Assert.Equal(expectedPolls, node.StatusPillText);

        // Valid active
        node.IsValidActive = true;
        Assert.Equal(expectedValid, node.StatusPillText);

        // Error active (timeout)
        node.IsErrorActive = true;
        node.LastErrorMessage = string.Empty;
        Assert.Equal(expectedTimeout, node.StatusPillText);

        // Error active (custom message)
        node.LastErrorMessage = "CRC";
        Assert.Equal(expectedCustomErr, node.StatusPillText);
    }

    [Fact]
    public void LogicEditorViewModel_LanguageChanged_RaisesPropertyChangedForAllNodeStatusPills()
    {
        LocalizationService.Instance.CurrentLanguage = "en";
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog, _ => { });
        using var editor = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: a => a())
        {
            DebounceDelayMs = 0
        };
        editor.Nodes.Clear();

        var trig = new TriggerNodeViewModel { IsSimEvaluated = true, IsSimTriggered = true };
        var guard = new GuardNodeViewModel { IsSimBlocked = true };
        var cmp = new ComparatorNodeViewModel { IsConditionMet = true };
        var mqttSub = new MqttSubscribeNodeViewModel();
        var mbRead = new ModbusReadNodeViewModel();

        editor.Nodes.Add(trig);
        editor.Nodes.Add(guard);
        editor.Nodes.Add(cmp);
        editor.Nodes.Add(mqttSub);
        editor.Nodes.Add(mbRead);

        var changedProps = new List<(object Node, string? Prop)>();
        trig.PropertyChanged += (_, e) => changedProps.Add((trig, e.PropertyName));
        guard.PropertyChanged += (_, e) => changedProps.Add((guard, e.PropertyName));
        cmp.PropertyChanged += (_, e) => changedProps.Add((cmp, e.PropertyName));
        mqttSub.PropertyChanged += (_, e) => changedProps.Add((mqttSub, e.PropertyName));
        mbRead.PropertyChanged += (_, e) => changedProps.Add((mbRead, e.PropertyName));

        // Act: đổi ngôn ngữ sang tiếng Việt
        LocalizationService.Instance.CurrentLanguage = "vi";

        // Assert
        Assert.Contains((trig, nameof(TriggerNodeViewModel.TriggerStatusPillText)), changedProps);
        Assert.Contains((guard, nameof(GuardNodeViewModel.GuardStatusPillText)), changedProps);
        Assert.Contains((cmp, nameof(ComparatorNodeViewModel.ConditionPassedText)), changedProps);
        Assert.Contains((mqttSub, nameof(MqttSubscribeNodeViewModel.StatusPillText)), changedProps);
        Assert.Contains((mbRead, nameof(ModbusReadNodeViewModel.StatusPillText)), changedProps);
    }
}
