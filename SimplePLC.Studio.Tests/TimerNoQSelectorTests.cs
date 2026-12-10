using System.Windows;
using SimplePLC.Application.Mapping;
using SimplePLC.Application.Models;
using SimplePLC.Domain.Enums;
using SimplePLC.Protocol.Dto;
using SimplePLC.Protocol.Enums;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Kiểm thử toàn diện cho thiết kế bỏ chọn Q trên Timer (nối dây sang ActionNode),
/// đồng bộ hiển thị khi đổi ActionNode, Reconstruct khi Upload và bảo toàn Bug #22 Fan-out nhiều Action.
/// </summary>
public sealed class TimerNoQSelectorTests
{
    private static (LogicEditorViewModel Editor, TagCatalogViewModel Catalog) CreateEditor()
    {
        var catalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(catalog);
        var editor = new LogicEditorViewModel(catalog, ruleTable);
        return (editor, catalog);
    }

    [Fact]
    public void Compile_UnwiredTimerWithoutActionNode_EmitsTimerQDiagnostic()
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");

        var inp = new InputNodeViewModel(di0) { Location = new Point(50, 100) };
        var timer = new TimerNodeViewModel("TP", null, null, 3000) { Location = new Point(250, 100) };
        editor.Nodes.Add(inp);
        editor.Nodes.Add(timer);
        editor.Connect(inp.OutputConnectors[0], timer.InputConnectors[0]);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, catalog);

        Assert.Contains(result.Diagnostics, d => d.FieldName == "Q");
    }

    [Theory]
    [InlineData("TON")]
    [InlineData("TOF")]
    [InlineData("TP")]
    public void WireAndChangeActionTargetTag_UpdatesTimerOutputBadgeAndCompilesCleanly(string timerMode)
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var do0 = catalog.AllTags.First(t => t.Name == "DO0");
        var do1 = catalog.AllTags.First(t => t.Name == "DO1");

        var inp = new InputNodeViewModel(di0) { Location = new Point(50, 100) };
        var timer = new TimerNodeViewModel(timerMode, null, null, 3000) { Location = new Point(250, 100) };
        var act = new ActionNodeViewModel(do0) { Location = new Point(480, 100) };
        editor.Nodes.Add(inp);
        editor.Nodes.Add(timer);
        editor.Nodes.Add(act);

        editor.Connect(inp.OutputConnectors[0], timer.InputConnectors[0]);
        editor.Connect(timer.OutputConnectors[0], act.InputConnectors[0]);

        Assert.Same(do0, timer.OutputTag);

        // Mô phỏng người dùng chọn ActionNode trên UI và đổi TargetTag sang DO1
        editor.SelectedNode = act;
        act.TargetTag = do1;

        Assert.Same(do1, timer.OutputTag);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, catalog);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Models.DiagnosticSeverity.Error);
        Assert.Contains(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do1.Index);
        Assert.DoesNotContain(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do0.Index);
    }

    [Fact]
    public void FanOutMultipleActions_PreservesBug22BehaviorAndDoesNotOverwriteSecondaryActions()
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var do0 = catalog.AllTags.First(t => t.Name == "DO0");
        var do1 = catalog.AllTags.First(t => t.Name == "DO1");
        var vflag0 = catalog.AllTags.First(t => t.Name == "VFLAG0");

        var inp = new InputNodeViewModel(di0) { Location = new Point(50, 100) };
        var timer = new TimerNodeViewModel("TP", null, null, 3000) { Location = new Point(250, 100) };
        var actPrimary = new ActionNodeViewModel(do0) { ActionType = ActionType.SET_TAG, ActionParam = 1, Location = new Point(480, 60) };
        var actSecondary = new ActionNodeViewModel(do1) { ActionType = ActionType.SET_TAG, ActionParam = 1, Location = new Point(480, 160) };
        var actResetFlag = new ActionNodeViewModel(vflag0) { ActionType = ActionType.SET_TAG, ActionParam = 0, Location = new Point(480, 260) };

        editor.Nodes.Add(inp);
        editor.Nodes.Add(timer);
        editor.Nodes.Add(actPrimary);
        editor.Nodes.Add(actSecondary);
        editor.Nodes.Add(actResetFlag);

        editor.Connect(inp.OutputConnectors[0], timer.InputConnectors[0]);
        editor.Connect(timer.OutputConnectors[0], actPrimary.InputConnectors[0]);
        editor.Connect(timer.OutputConnectors[0], actSecondary.InputConnectors[0]);
        editor.Connect(timer.OutputConnectors[0], actResetFlag.InputConnectors[0]);

        // Các nhánh phụ giữ nguyên tag riêng của mình
        Assert.Same(do0, timer.OutputTag);
        Assert.Same(do1, actSecondary.TargetTag);
        Assert.Same(vflag0, actResetFlag.TargetTag);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, catalog);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Models.DiagnosticSeverity.Error);
        Assert.Contains(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do0.Index);
        Assert.Contains(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do1.Index);
        Assert.Contains(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == vflag0.Index);
    }

    [Fact]
    public void ReconstructFullGraphFromDevice_WithTimer_CreatesAndWiresActionNode()
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var do0 = catalog.AllTags.First(t => t.Name == "DO0");

        var ruleDtos = new List<RuleRecordDto>
        {
            new()
            {
                Enabled = true,
                TriggerTag = (ushort)di0.Index,
                TriggerType = SPLC_TriggerType.ON_RISE,
                ActionTag = (ushort)do0.Index,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionParam = 1
            },
            new()
            {
                Enabled = true,
                TriggerTag = (ushort)do0.Index,
                TriggerType = SPLC_TriggerType.ON_RISE,
                ActionTag = (ushort)do0.Index,
                ActionType = SPLC_ActionType.SET_TAG,
                ActionParam = 0
            }
        };

        var fullConfig = new FullDeviceConfigurationDto
        {
            Rules = ruleDtos,
            Timers = new List<FbTimerRecordDto>
            {
                new() { Mode = SPLC_TimerMode.TP, PresetMs = 3000, RuleRef = 2 }
            }
        };

        var ruleTable = new RuleTableViewModel(catalog);
        ruleTable.LoadFromDomainRuleTable(RuleMapper.ToDomainTable(ruleDtos, catalog.BuildProductFromCurrentTags()));

        editor.ReconstructFullGraphFromDevice(fullConfig, ruleTable.Rules);

        var timerNode = Assert.Single(editor.Nodes.OfType<TimerNodeViewModel>());
        var wiredAction = editor.Connections
            .Where(c => c.Source?.Node == timerNode && c.Target?.Node is ActionNodeViewModel)
            .Select(c => (ActionNodeViewModel)c.Target!.Node!)
            .FirstOrDefault();

        Assert.NotNull(wiredAction);
        Assert.Same(do0, wiredAction!.TargetTag);
    }

    [Fact]
    public void Compile_UnwiredCounterWithoutActionNode_EmitsCounterQDiagnostic()
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");

        var inp = new InputNodeViewModel(di0) { Location = new Point(50, 100) };
        var counter = new CounterNodeViewModel(mode: "CTU", presetValue: 10) { Location = new Point(250, 100) };
        editor.Nodes.Add(inp);
        editor.Nodes.Add(counter);
        editor.Connect(inp.OutputConnectors[0], counter.InputConnectors[0]);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, catalog);

        Assert.Contains(result.Diagnostics, d => d.FieldName == "Q");
    }

    [Theory]
    [InlineData("CTU")]
    [InlineData("CTD")]
    public void Counter_WireAndChangeActionTargetTag_UpdatesCounterOutputBadgeAndCompilesCleanly(string counterMode)
    {
        var (editor, catalog) = CreateEditor();
        var di0 = catalog.AllTags.First(t => t.Name == "DI0");
        var do0 = catalog.AllTags.First(t => t.Name == "DO0");
        var do1 = catalog.AllTags.First(t => t.Name == "DO1");

        var inp = new InputNodeViewModel(di0) { Location = new Point(50, 100) };
        var counter = new CounterNodeViewModel(mode: counterMode, presetValue: 5) { Location = new Point(250, 100) };
        var act = new ActionNodeViewModel(do0) { Location = new Point(480, 100) };
        editor.Nodes.Add(inp);
        editor.Nodes.Add(counter);
        editor.Nodes.Add(act);

        editor.Connect(inp.OutputConnectors[0], counter.InputConnectors[0]);
        editor.Connect(counter.OutputConnectors[0], act.InputConnectors[0]);

        Assert.Same(do0, counter.OutputTag);

        editor.SelectedNode = act;
        act.TargetTag = do1;

        Assert.Same(do1, counter.OutputTag);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(editor.Nodes, editor.Connections, catalog);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Models.DiagnosticSeverity.Error);
        Assert.Contains(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do1.Index);
        Assert.DoesNotContain(result.Rules, r => r.ActionTag != null && r.ActionTag.Index == do0.Index);
    }
}
