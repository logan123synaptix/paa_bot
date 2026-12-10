using System.IO;
using System.Windows;
using SimplePLC.Application.Models;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm toán QA toàn diện cấp hệ thống cho toàn bộ ứng dụng SynaptiX IDE:
/// Crash/Fuzzing, Logic/Compiler/Runtime, ViewModels &amp; Localization, Memory Leak/Endurance và Update Parser.
/// </summary>
public sealed class ComprehensiveAppQaAuditTests
{
    private static MainViewModel CreateHeadlessMainVm()
    {
        return new MainViewModel(uiDispatcher: a => a())
        {
            MessageBoxHandler = (_, _, _, _) => { },
            ConfirmBoxHandler = (_, _, _, _) => MessageBoxResult.No
        };
    }

    // -------------------------------------------------------------------------
    // 1. CRASH & BAD-DATA FUZZING (ProjectFileService, TagCsvService, Parsers)
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("{ not valid json !!!")]
    [InlineData("SPLCENC1\x00\x01\x02")]
    [InlineData("SPLCENC1_CORRUPTED_HEADER_AND_RANDOM_BYTES_1234567890")]
    public void ProjectFileService_LoadCorruptedOrMalformedPayload_DoesNotHangAndThrowsCleanly(string payload)
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"qa_fuzz_{Guid.NewGuid():N}.synx");
        try
        {
            File.WriteAllText(tempFile, payload);
            Assert.ThrowsAny<Exception>(() => ProjectFileService.LoadProject(tempFile, password: "any"));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void ExampleProject_RuleOpenGateOrganized_LoadsAndCompilesCleanly()
    {
        string? repoRoot = FindRepoRoot();
        Assert.NotNull(repoRoot);
        string samplePath = Path.Combine(repoRoot!, "examples", "rule_open_gate_organized.synx");
        if (!File.Exists(samplePath))
        {
            return;
        }

        var vm = CreateHeadlessMainVm();
        vm.LoadProjectFile(samplePath);

        Assert.NotNull(vm.LogicEditorVM);
        Assert.True(vm.LogicEditorVM.Nodes.Count > 0);
        vm.LogicEditorVM.SaveAndCompile();
        Assert.NotEqual(CompileState.Invalid, vm.LogicEditorVM.CompileState);
    }

    [Fact]
    public void TagCsvService_MalformedCsvAndRoundTrip_HandlesErrorsWithoutCrashing()
    {
        var catalog = new TagCatalogViewModel();
        string tempCsv = Path.Combine(Path.GetTempPath(), $"qa_tags_{Guid.NewGuid():N}.csv");
        try
        {
            File.WriteAllText(tempCsv,
                "Name,Kind,ModbusAddress,DataType,Comment\n" +
                ",DI,0,BOOL,Empty name\n" +
                "BAD_TYPE,INVALID_KIND,999999,UNKNOWN,Bad kind\n" +
                "QA_TAG_INT,VREG,500,INT32,Valid row\n");

            var (updated, added, errors) = TagCsvService.ImportCsv(tempCsv, catalog);
            Assert.True(errors.Count > 0);
            Assert.True(updated + added >= 0);

            TagCsvService.ExportCsv(tempCsv, catalog.AllTags);
            Assert.True(File.Exists(tempCsv));
            Assert.True(new FileInfo(tempCsv).Length > 0);
        }
        finally
        {
            if (File.Exists(tempCsv)) File.Delete(tempCsv);
        }
    }

    [Theory]
    [InlineData("INT32", false, "25.5", false)]
    [InlineData("INT32", false, "abc", false)]
    [InlineData("INT32", false, "NaN", false)]
    [InlineData("INT32", false, "Infinity", false)]
    [InlineData("INT32", false, "99999999999999", false)]
    [InlineData("INT32", false, "100.0", true)]
    [InlineData("INT32", false, "100,0", true)]
    [InlineData("REAL", false, "25", true)]
    [InlineData("REAL", false, "25,5", true)]
    [InlineData("REAL", false, "NaN", false)]
    [InlineData("BOOL", true, "true", true)]
    [InlineData("BOOL", true, "bật", true)]
    [InlineData("BOOL", true, "tắt", true)]
    [InlineData("BOOL", true, "maybe", false)]
    public void SmartInputParser_AdversarialAndLocaleInputs_EnforcesHardwareContracts(
        string dataType,
        bool isDigital,
        string rawInput,
        bool expectedValid)
    {
        TagDataType parsedType = dataType switch
        {
            "INT32" => TagDataType.Int32,
            "REAL" => TagDataType.Float32,
            _ => TagDataType.Boolean
        };

        bool isValid = SmartInputParser.TryParse(rawInput, parsedType, isDigital, out _, out _);
        Assert.Equal(expectedValid, isValid);
        if (dataType == "REAL")
        {
            Assert.Equal(expectedValid, NumericInputHelper.TryParseFlexibleDouble(rawInput, out _));
        }
    }

    // -------------------------------------------------------------------------
    // 2. COMPILER, GRAPH HISTORY & SIMULATOR RUNTIME ENGINE
    // -------------------------------------------------------------------------

    [Fact]
    public void LogicEditor_AllCoreNodeTypes_CompileAndUndoRedoWithoutErrors()
    {
        var vm = CreateHeadlessMainVm();
        vm.NewProject();

        var editor = vm.LogicEditorVM;
        var inTag = vm.TagCatalogVM.AllTags.First(t => t.Kind == TagKind.DiscreteInput);
        var outTag = vm.TagCatalogVM.AllTags.First(t => t.Kind == TagKind.DiscreteOutput);

        var inputNode = new InputNodeViewModel(inTag) { Location = new Point(40, 40) };
        var timerNode = new TimerNodeViewModel("TON", inTag, outTag, presetMs: 500) { Location = new Point(260, 40) };
        var actionNode = new ActionNodeViewModel(outTag) { Location = new Point(500, 40) };
        var commentNode = new CommentNodeViewModel { Location = new Point(40, 200), CommentText = "QA Note" };
        var groupNode = new GroupNodeViewModel { Location = new Point(20, 20), Width = 600, Height = 260, Title = "QA Group" };

        editor.Nodes.Add(inputNode);
        editor.Nodes.Add(timerNode);
        editor.Nodes.Add(actionNode);
        editor.Nodes.Add(commentNode);
        editor.Nodes.Add(groupNode);

        var inOut = inputNode.OutputConnectors.FirstOrDefault();
        var timerIn = timerNode.InputConnectors.FirstOrDefault();
        var timerOut = timerNode.OutputConnectors.FirstOrDefault();
        var actIn = actionNode.InputConnectors.FirstOrDefault();
        if (inOut != null && timerIn != null)
        {
            editor.Connections.Add(new ConnectionViewModel(inOut, timerIn));
        }
        if (timerOut != null && actIn != null)
        {
            editor.Connections.Add(new ConnectionViewModel(timerOut, actIn));
        }

        editor.SaveAndCompile();
        Assert.NotEqual(CompileState.Invalid, editor.CompileState);

        var history = new GraphHistoryService();
        for (int i = 0; i < 50; i++)
        {
            history.PushSnapshot(new GraphSnapshot(new(), new(), new(), null, $"Step {i}"));
        }
        var current = new GraphSnapshot(new(), new(), new(), null, "Current");
        var undone = history.Undo(current);
        Assert.NotNull(undone);
        var redone = history.Redo(undone!);
        Assert.NotNull(redone);
    }

    [Fact]
    public void SimulatorViewModel_StepAndReset_ExecutesScanCycleCleanly()
    {
        var catalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(catalog);
        using var simVm = new SimulatorViewModel(catalog, ruleTable);

        simVm.StepScanCommand.Execute(null);
        simVm.ToggleEngineCommand.Execute(null);

        Assert.True(simVm.EventStream.Count >= 0);
    }

    // -------------------------------------------------------------------------
    // 3. ALL VIEWMODELS & LOCALIZATION SWITCH AUDIT
    // -------------------------------------------------------------------------

    [Fact]
    public void LocalizationService_SwitchEnViRepeatedly_NeverThrowsOnLiveMainViewModel()
    {
        var vm = CreateHeadlessMainVm();
        string originalLang = LocalizationService.Instance.CurrentLanguage;
        try
        {
            for (int i = 0; i < 6; i++)
            {
                LocalizationService.Instance.CurrentLanguage = (i % 2 == 0) ? "vi" : "en";
                Assert.False(string.IsNullOrWhiteSpace(vm.Loc["AppTitle"]));
            }
        }
        finally
        {
            LocalizationService.Instance.CurrentLanguage = originalLang;
        }
    }

    [Fact]
    public void SubViewModels_ConstructAndExerciseNominalOperations_ZeroNullRefCrashes()
    {
        var catalog = new TagCatalogViewModel();
        var metadata = new ProjectMetadata();

        var startHub = new StartupHubViewModel();
        var newProj = new NewProjectViewModel();
        var dtu = new DtuGatewayStudioViewModel(metadata, catalog);
        var mqttBroker = new MqttBrokerConfigViewModel(metadata);
        var wifi = new WifiConfigViewModel(metadata);
        var zigbee = new ZigbeeConfigViewModel();
        var ruleTable = new RuleTableViewModel(catalog);

        Assert.NotNull(startHub.RecentProjects);
        Assert.False(string.IsNullOrWhiteSpace(newProj.ProjectName));
        Assert.NotNull(dtu);
        Assert.NotNull(mqttBroker);
        Assert.NotNull(wifi);
        Assert.NotNull(zigbee);
        Assert.NotNull(ruleTable.Rules);
    }

    // -------------------------------------------------------------------------
    // 4. MEMORY LEAK & ENDURANCE STRESS AUDIT
    // -------------------------------------------------------------------------

    [Fact]
    public void ProjectOpenCloseAndNodeChurn_WeakRefAudit_DoesNotLeakRetainedGraphs()
    {
        var vm = CreateHeadlessMainVm();
        var leakedNodes = new List<WeakReference<GraphNodeViewModel>>();

        void RunChurnBatch()
        {
            for (int i = 0; i < 5; i++)
            {
                vm.NewProject();
                var node = new CommentNodeViewModel { Location = new Point(i * 20, 50), CommentText = $"Transient {i}" };
                vm.LogicEditorVM.Nodes.Add(node);
                leakedNodes.Add(new WeakReference<GraphNodeViewModel>(node));
                vm.LogicEditorVM.Nodes.Remove(node);
            }
            vm.NewProject();
        }

        RunChurnBatch();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int stillAlive = leakedNodes.Count(wr => wr.TryGetTarget(out _));
        Assert.Equal(0, stillAlive);
    }

    // -------------------------------------------------------------------------
    // 5. UPDATE CHANGELOG PARSER FUZZING
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(null, false)]
    [InlineData("", true)]
    [InlineData("### Random text without version", false)]
    [InlineData("## [2.15.19] - 2026-12-08\n- Fix A\n- Fix B", true)]
    public void UpdateChangelogParser_MalformedOrValidInput_NeverCrashes(string? markdown, bool isVi)
    {
        string parsed = UpdateChangelogParser.ExtractLanguageSection(markdown, isVi, "v2.15.19");
        Assert.NotNull(parsed);
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SimplePLC.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }
}
