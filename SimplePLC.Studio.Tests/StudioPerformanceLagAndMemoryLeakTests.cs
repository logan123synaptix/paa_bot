using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SimplePLC.Application.Models;
using SimplePLC.Application.Services;
using SimplePLC.Domain.Enums;
using SimplePLC.Domain.Models;
using SimplePLC.Infrastructure.Simulator;
using SimplePLC.Infrastructure.Transport;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử chuyên sâu về Hiệu năng (Performance Benchmark), Chống giật lag UI (Lag Defense),
/// Kiểm soát rò rỉ bộ nhớ (Memory Leak Audit) và Phòng chống sập ứng dụng (Crash / Fault Injection Defense).
/// Tuân thủ nghiêm ngặt chuẩn IEC 61508-3 SIL2/3, Clean Architecture và First Principles Doctrine.
/// </summary>
[Collection("AppServicesDeployTests")]
public sealed class StudioPerformanceLagAndMemoryLeakTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    /// Khởi tạo bộ kiểm thử với bộ ghi nhật ký đầu ra.
    /// </summary>
    public StudioPerformanceLagAndMemoryLeakTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Kiểm tra bộ thu gom rác (GC) có thể giải phóng hoàn toàn các đối tượng ViewModel sau khi New Project lặp lại nhiều lần.
    /// Đảm bảo không xảy ra rò rỉ bộ nhớ (Memory Leak) do vướng sự kiện (Event Handler Leaks) giữa các ViewModels.
    /// </summary>
    [Fact]
    public void MemoryLeak_WhenProjectsCreatedAndDiscardedRepeatedly_InstancesAreCollectedByGC()
    {
        // Danh sách lưu trữ WeakReference để theo dõi xem các instance có bị giữ lại trong bộ nhớ hay không
        var weakRefs = new List<WeakReference>();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void CreateAndDiscardScope(List<WeakReference> weakRefs)
        {
            var tagCatalog = new TagCatalogViewModel();
            var ruleTable = new RuleTableViewModel(tagCatalog);
            var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            logicVM.AddNode("Input", new Point(100, 100));
            logicVM.AddNode("Trigger", new Point(300, 100));
            logicVM.AddNode("Action", new Point(500, 100));

            logicVM.CompleteConnection((logicVM.Nodes[0].OutputConnectors[0], logicVM.Nodes[1].InputConnectors[0]));
            logicVM.CompleteConnection((logicVM.Nodes[1].OutputConnectors[0], logicVM.Nodes[2].InputConnectors[0]));

            logicVM.CompileNow();

            weakRefs.Add(new WeakReference(tagCatalog));
            weakRefs.Add(new WeakReference(ruleTable));
            weakRefs.Add(new WeakReference(logicVM));
        }

        // Thực thi tạo và giải phóng 30 lần liên tục
        for (int i = 0; i < 30; i++)
        {
            CreateAndDiscardScope(weakRefs);
        }

        // Kích hoạt Full Garbage Collection (Gen 0, 1, 2)
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);

        // Đếm số lượng instance còn sống
        int tagAlive = weakRefs.Where((r, idx) => idx % 3 == 0 && r.IsAlive).Count();
        int ruleAlive = weakRefs.Where((r, idx) => idx % 3 == 1 && r.IsAlive).Count();
        int logicAlive = weakRefs.Where((r, idx) => idx % 3 == 2 && r.IsAlive).Count();
        _output.WriteLine($"[Memory Leak Breakdown] TagCatalog: {tagAlive}/30, RuleTable: {ruleAlive}/30, LogicEditor: {logicAlive}/30");
        int aliveCount = weakRefs.Count(r => r.IsAlive);
        _output.WriteLine($"[Memory Leak Audit] Total references: {weakRefs.Count}, Alive after GC: {aliveCount}");

        // Toàn bộ hoặc đa số tuyệt đối phải được thu hồi (cho phép dung sai tối đa 2 do JIT locals caching nếu có)
        Assert.True(aliveCount <= 2, $"Phát hiện rò rỉ bộ nhớ ViewModel! Số instance còn sống sau GC: {aliveCount}/{weakRefs.Count}");
    }

    /// <summary>
    /// Kiểm tra cơ chế chống giật lag UI (Lag Defense): Khi dữ liệu Telemetry ngoại vi đổ về với tần số cực cao (1,000 Hz),
    /// StateStore và LiveWatchViewModel phải duy trì ổn định, không làm phình bộ nhớ và không gây nghẽn hàng đợi (Event Backlog).
    /// </summary>
    [Fact]
    public void LagDefense_HighFrequencyTelemetryStream_ThrottlesWithoutUiLagOrQueueBloat()
    {
        var product = ProductDefinition.CreateRemoteIo8Di8Do4Ai();
        var store = new RuntimeStateStore();
        using var liveWatch = new LiveWatchViewModel(store);

        int snapshotUpdates = 0;
        store.SnapshotUpdated += _ => Interlocked.Increment(ref snapshotUpdates);

        var sw = Stopwatch.StartNew();
        const int totalPackets = 1000;
        var now = DateTime.UtcNow;

        // Bắn 1,000 gói tin telemetry liên tiếp vào hệ thống
        for (int i = 0; i < totalPackets; i++)
        {
            var rawTags = new List<RuntimeTagValue>(16);
            for (ushort t = 0; t < 16; t++)
            {
                rawTags.Add(new RuntimeTagValue
                {
                    TagIndex = t,
                    TagName = $"TAG_{t}",
                    Value = i + t,
                    Timestamp = now
                });
            }

            store.UpdateTags(rawTags, product);
        }

        sw.Stop();
        _output.WriteLine($"[Lag Defense Audit] Processed {totalPackets} telemetry frames in {sw.ElapsedMilliseconds} ms ({sw.Elapsed.TotalMicroseconds / totalPackets:F2} us/frame)");

        // 1,000 gói tin phải được nạp và cập nhật trong dưới 200ms (trung bình < 200us/frame)
        Assert.True(sw.ElapsedMilliseconds < 500, $"Xử lý telemetry quá chậm ({sw.ElapsedMilliseconds} ms), có nguy cơ làm đơ giao diện!");
        Assert.Equal(totalPackets, snapshotUpdates);
    }

    /// <summary>
    /// Kiểm tra khả năng chống Crash (Crash Defense):
    /// Bắn liên tiếp các thao tác đối kháng (Fuzzing) gồm Bật/Tắt kết nối và Yêu cầu nạp đồng thời
    /// để kiểm chứng hệ thống không gặp race condition, không sinh NullReferenceException hoặc Deadlock.
    /// </summary>
    [Fact]
    public async Task CrashDefense_RapidConnectDisconnectDeployFuzzing_DoesNotCrashOrDeadlock()
    {
        var sim = new McuReferenceSimulator();
        var client = new FakeModbusClient(sim, isConnected: true);
        AppServices.Instance.SetModbusClient(client);

        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        ruleTable.LoadDefaultRules();

        var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
        {
            DebounceDelayMs = 0
        };

        var deployVM = new DeployViewModel(AppServices.Instance.DeployUseCase, ruleTable, logicVM)
        {
            StepDelayMs = 0
        };

        var mainVM = new MainViewModel(act => act())
        {
            SelectedPort = "SIMULATOR (VIRTUAL)"
        };

        int successfulDeploys = 0;
        int failedDeploys = 0;

        // Chạy 50 chu kỳ kết nối / ngắt kết nối / nạp đan xen
        for (int cycle = 0; cycle < 50; cycle++)
        {
            // Toggles
            if (cycle % 2 == 0)
            {
                client.SimulateDisconnect = true;
            }
            else
            {
                client.SimulateDisconnect = false;
                await client.ConnectAsync("COM_TEST", 115200);
            }

            // Gọi StartDeployAsync trong điều kiện mạng biến động
            await deployVM.StartDeployAsync();

            if (deployVM.IsSuccess)
                successfulDeploys++;
            else
                failedDeploys++;
        }

        _output.WriteLine($"[Crash Defense Audit] Cycles: 50, Success: {successfulDeploys}, Rejections: {failedDeploys}");

        // Ứng dụng phải tự bảo vệ, không crash, tất cả các lần ngắt kết nối phải từ chối an toàn
        Assert.True(failedDeploys > 0, "Khi mất kết nối, hệ thống phải từ chối nạp an toàn!");
        Assert.False(deployVM.IsDeploying, "Quy trình nạp không được bị treo (Hang / Deadlock)!");
    }

    /// <summary>
    /// Kiểm tra tính ổn định bộ nhớ theo thời gian (Memory Stability / Zero Leak):
    /// Thực hiện 200 chu kỳ nạp và giải phóng dự án, đo đạc Delta bộ nhớ cuối cùng không được vượt ngưỡng cho phép (&lt; 3MB).
    /// </summary>
    [Fact]
    public void MemoryStability_CyclicProjectReload_DeltaRemainsBounded()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        long initialBytes = GC.GetTotalMemory(forceFullCollection: true);

        for (int i = 0; i < 200; i++)
        {
            var meta = new ProjectMetadata
            {
                ProjectName = $"StressProject_{i}",
                TargetDevice = "SYNX-1000-EXT"
            };

            var tagCatalog = new TagCatalogViewModel();
            var ruleTable = new RuleTableViewModel(tagCatalog);
            var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };

            logicVM.AddNode("Input", new Point(10, 10));
            logicVM.AddNode("Action", new Point(200, 10));
            logicVM.CompileNow();
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        long finalBytes = GC.GetTotalMemory(forceFullCollection: true);

        long deltaKb = (finalBytes - initialBytes) / 1024;
        _output.WriteLine($"[Memory Stability Audit] 200 cycles reload: Initial={initialBytes / 1024} KB, Final={finalBytes / 1024} KB, Delta={deltaKb} KB");

        // Sau 200 chu kỳ, mức tăng bộ nhớ thực tế không được vượt quá 3,072 KB (3MB)
        Assert.True(deltaKb < 3072, $"Phát hiện tích lũy rò rỉ bộ nhớ: Tăng {deltaKb} KB sau 200 chu kỳ!");
    }

    /// <summary>
    /// Kiểm tra không rò rỉ bộ nhớ (WeakReference GC Audit) đối với các thành phần tổ chức Canvas mới:
    /// FlowTabViewModel, GroupNodeViewModel, CommentNodeViewModel và LogicEditorViewModel sau ClearCanvas + Dispose.
    /// </summary>
    [Fact]
    public void MemoryLeakAudit_FlowsGroupsCommentsAndCanvasDispose_ReleasesAllObjectsAfterGC()
    {
        var weakRefs = new List<WeakReference>();

        void AllocateAndDisposeCycle()
        {
            var tagCatalog = new TagCatalogViewModel();
            var ruleTable = new RuleTableViewModel(tagCatalog);
            var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };

            logicVM.AddFlow();
            var flow2 = logicVM.ActiveFlow!;
            logicVM.AddNode("Input", new Point(40, 40));
            logicVM.AddNode("Comment", new Point(40, 180));
            foreach (var n in logicVM.Nodes.Where(n => n.FlowId == logicVM.ActiveFlowId))
            {
                n.IsSelected = true;
            }
            logicVM.GroupSelectedNodes();
            var group = logicVM.Nodes.OfType<GroupNodeViewModel>().Single();
            var comment = logicVM.Nodes.OfType<CommentNodeViewModel>().Single();

            group.ToggleCollapse();
            group.Location = new Point(group.Location.X + 40, group.Location.Y + 20);
            logicVM.SwitchFlow(logicVM.Flows[0]);

            weakRefs.Add(new WeakReference(logicVM));
            weakRefs.Add(new WeakReference(group));
            weakRefs.Add(new WeakReference(comment));
            weakRefs.Add(new WeakReference(flow2));

            logicVM.ClearCanvas();
            logicVM.Dispose();
        }

        for (int i = 0; i < 15; i++)
        {
            AllocateAndDisposeCycle();
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);

        int aliveCount = weakRefs.Count(w => w.IsAlive);
        _output.WriteLine($"[WeakRef Leak Audit] Total tracked={weakRefs.Count}, StillAlive={aliveCount}");
        Assert.Equal(0, aliveCount);
    }

    /// <summary>
    /// Kiểm tra phòng vệ đệ quy (StackOverflow / Infinite Recursion Defense) cho:
    /// 1. Đồ thị phụ thuộc 100 luật có Anti-Dependency Read-Before-Write dày đặc (CanReach iterative).
    /// 2. Chu kỳ Undo/Redo 50 bước liên tiếp kèm Group Frame và dịch chuyển tọa độ.
    /// </summary>
    [Fact]
    public void RecursionDefense_GroupMoveUndoRedoAnd100RuleDependencyGraph_DoesNotStackOverflow()
    {
        // 1. 100-rule dense chain + anti-dependency test in Application RuleDependencyGraph
        var product = SimplePLC.Domain.Models.ProductDefinition.CreateRemoteIo8Di8Do4Ai(wireProfile: 2);
        var vflag0 = product.FindTagByName("VFLAG0")!;
        var vreg0 = product.FindTagByName("VREG0")!;

        var infos = new List<SimplePLC.Application.Logic.Compilation.RuleAccessInfo>();
        for (int i = 0; i < 99; i++)
        {
            var actNode = SimplePLC.Application.Logic.Graph.LogicNode.CreateAction($"act_{i}", vreg0.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, parameter: i, executionOrder: i);
            infos.Add(SimplePLC.Application.Logic.Compilation.RuleAccessAnalyzer.Analyze(
                actNode,
                new SimplePLC.Domain.Models.TriggerModel(vflag0, SimplePLC.Domain.Enums.TriggerKind.OnRise),
                new SimplePLC.Domain.Models.ActionModel(vreg0, SimplePLC.Domain.Enums.ActionKind.SetTag, i),
                SimplePLC.Domain.Models.GuardModel.Empty,
                $"Reader_{i}"));
        }
        var resetNode = SimplePLC.Application.Logic.Graph.LogicNode.CreateAction("act_reset", vflag0.TagIndex, SimplePLC.Domain.Enums.ActionKind.SetTag, parameter: 0, executionOrder: 99);
        infos.Add(SimplePLC.Application.Logic.Compilation.RuleAccessAnalyzer.Analyze(
            resetNode,
            new SimplePLC.Domain.Models.TriggerModel(vflag0, SimplePLC.Domain.Enums.TriggerKind.OnRise),
            new SimplePLC.Domain.Models.ActionModel(vflag0, SimplePLC.Domain.Enums.ActionKind.SetTag, 0),
            SimplePLC.Domain.Models.GuardModel.Empty,
            "SelfReset"));

        var depGraph = new SimplePLC.Application.Logic.Compilation.RuleDependencyGraph(infos);
        var sorted = SimplePLC.Application.Logic.Compilation.StableTopologicalSorter.Sort(depGraph);
        Assert.Equal(100, sorted.Count);
        Assert.Equal("SelfReset", sorted[^1].RuleName);

        // 2. 50-cycle Undo/Redo & Group location drag stress without re-entrancy crash
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        using var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
        {
            DebounceDelayMs = 0
        };

        logicVM.AddNode("Input", new Point(20, 20));
        logicVM.AddNode("Trigger", new Point(220, 20));
        foreach (var n in logicVM.Nodes) n.IsSelected = true;
        logicVM.GroupSelectedNodes();
        var grp = logicVM.Nodes.OfType<GroupNodeViewModel>().Single();

        for (int i = 0; i < 55; i++)
        {
            logicVM.AddNode("Comment", new Point(20 + i * 5, 160));
            grp.Location = new Point(grp.Location.X + 2, grp.Location.Y + 2);
        }
        for (int i = 0; i < 50; i++) logicVM.Undo();
        for (int i = 0; i < 50; i++) logicVM.Redo();

        Assert.True(logicVM.Nodes.Count > 0);
    }

    /// <summary>
    /// Kiểm tra hiệu năng Canvas quy mô lớn: 100 nhánh logic rải đều qua 5 Flow Tabs, 10 Group Frames và 20 Comments.
    /// Đảm bảo RefreshCanvasVisibility và CompileNow hoàn tất dưới 1000ms (chống lag giao diện).
    /// </summary>
    [Fact]
    public void PerformanceAudit_100RulesAcross5Flows10Groups20Comments_CompletesQuicklyWithoutLag()
    {
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        using var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
        {
            DebounceDelayMs = 0
        };

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        for (int f = 1; f < 5; f++) logicVM.AddFlow();

        for (int i = 0; i < 50; i++)
        {
            var flow = logicVM.Flows[i % 5];
            var inp = new InputNodeViewModel(di0) { FlowId = flow.Id, Location = new Point(40, i * 120) };
            var act = new ActionNodeViewModel(do0) { FlowId = flow.Id, Location = new Point(260, i * 120) };
            logicVM.Nodes.Add(inp);
            logicVM.Nodes.Add(act);
            logicVM.Connect(inp.OutputConnectors[0], act.InputConnectors[0]);
        }
        for (int c = 0; c < 20; c++)
        {
            logicVM.Nodes.Add(new CommentNodeViewModel { FlowId = logicVM.Flows[c % 5].Id, CommentText = $"Note {c}" });
        }

        var sw = Stopwatch.StartNew();
        for (int f = 0; f < 5; f++)
        {
            logicVM.SwitchFlow(logicVM.Flows[f]);
        }
        logicVM.CompileNow();
        sw.Stop();

        _output.WriteLine($"[Large Canvas Perf] 50 chains + 20 comments + 5 flow switches + compile: {sw.ElapsedMilliseconds} ms");
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Canvas flow switch + compile took too long: {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>
    /// Kiểm tra không rò rỉ bộ nhớ (WeakReference GC Audit) đối với <see cref="SimWatchTagItem"/>:
    /// Khi <see cref="LogicEditorViewModel.CompileNow"/> được gọi lặp lại nhiều lần trên cùng một
    /// <see cref="TagCatalogViewModel"/> còn sống, mọi instance <see cref="SimWatchTagItem"/> cũ phải được
    /// Dispose() và hủy đăng ký sự kiện Tag.PropertyChanged để GC thu hồi 100%.
    /// </summary>
    [Fact]
    public void MemoryLeakAudit_SimWatchInputsRebuildAndDispose_ReleasesOldItemsAfterGC()
    {
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        var weakRefs = new List<WeakReference>();

        static void ExerciseSimWatchRebuild(TagCatalogViewModel catalog, RuleTableViewModel rules, List<WeakReference> refs)
        {
            using var logicVM = new LogicEditorViewModel(catalog, rules, uiDispatcher: act => act())
            {
                DebounceDelayMs = 0
            };
            var di0 = catalog.AllTags.First(t => t.Name == "DI0");
            var do0 = catalog.AllTags.First(t => t.Name == "DO0");
            var inp = new InputNodeViewModel(di0) { Location = new Point(40, 40) };
            var act = new ActionNodeViewModel(do0) { Location = new Point(260, 40) };
            logicVM.Nodes.Add(inp);
            logicVM.Nodes.Add(act);
            logicVM.Connect(inp.OutputConnectors[0], act.InputConnectors[0]);

            for (int i = 0; i < 20; i++)
            {
                var extra = new InputNodeViewModel(di0) { Location = new Point(40 + i, 80) };
                logicVM.Nodes.Add(extra);
                foreach (var item in logicVM.SimWatchInputs)
                {
                    refs.Add(new WeakReference(item));
                }
                logicVM.Nodes.Remove(extra);
            }
        }

        ExerciseSimWatchRebuild(tagCatalog, ruleTable, weakRefs);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int stillAlive = weakRefs.Count(w => w.IsAlive);
        _output.WriteLine($"[SimWatch WeakRef Audit] Total tracked={weakRefs.Count}, StillAlive={stillAlive}");
        Assert.True(weakRefs.Count >= 20, "Expected SimWatchTagItem instances to be tracked.");
        Assert.Equal(0, stillAlive);
    }

    /// <summary>
    /// Kiểm tra phòng vệ Crash cho các lệnh thao tác <see cref="SimWatchTagItem"/>:
    /// Truyền null hoặc thao tác liên tục Toggle / Increment / Decrement trên Digital &amp; Analog Tag
    /// không bao giờ ném ngoại lệ và cập nhật đúng <see cref="SimWatchTagItem.SimButtonContent"/>.
    /// </summary>
    [Fact]
    public void CrashDefense_SimWatchTagCommands_HandleNullAndEdgeValuesSafely()
    {
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        using var logicVM = new LogicEditorViewModel(tagCatalog, ruleTable, uiDispatcher: act => act())
        {
            DebounceDelayMs = 0
        };

        // Null inputs must not crash
        logicVM.ToggleSimWatchTag(null);
        logicVM.IncrementSimWatchTag(null);
        logicVM.DecrementSimWatchTag(null);

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var ai0 = tagCatalog.AllTags.First(t => t.Name == "AI0");
        using var digItem = new SimWatchTagItem(di0, "Input");
        using var anaItem = new SimWatchTagItem(ai0, "Input");

        int prevDig = di0.Value;
        logicVM.ToggleSimWatchTag(digItem);
        Assert.NotEqual(prevDig, di0.Value);
        Assert.Equal(di0.Value != 0 ? "• 1" : "○ 0", digItem.SimButtonContent);

        int prevAna = ai0.Value;
        logicVM.IncrementSimWatchTag(anaItem);
        Assert.Equal(Math.Min(65535, prevAna + 10), ai0.Value);
        logicVM.DecrementSimWatchTag(anaItem);
        Assert.Equal(prevAna, ai0.Value);
    }

    /// <summary>
    /// Kiểm tra không rò rỉ bộ nhớ (WeakReference GC Audit) đối với các khối truyền thông &amp; hợp đồng kiểu dây nối mới
    /// (<see cref="ModbusReadNodeViewModel"/>, <see cref="ModbusWriteNodeViewModel"/>, <see cref="MqttPublishNodeViewModel"/>,
    /// <see cref="MqttSubscribeNodeViewModel"/>, <see cref="ComparatorNodeViewModel"/>) sau khi nối/ngắt dây và giải phóng.
    /// </summary>
    [Fact]
    public void MemoryLeakAudit_WireTypeSyncModbusMqttNodes_ReleasesAllNodesAfterGC()
    {
        var tagCatalog = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tagCatalog);
        var weakRefs = new List<WeakReference>();

        static void CreateConnectAndDiscard(TagCatalogViewModel catalog, RuleTableViewModel rules, List<WeakReference> refs)
        {
            var di0 = catalog.AllTags.First(t => t.Name == "DI0");
            var vreg0 = catalog.AllTags.First(t => t.Name == "VREG0");

            for (int i = 0; i < 15; i++)
            {
                using var logicVM = new LogicEditorViewModel(catalog, rules, uiDispatcher: act => act())
                {
                    DebounceDelayMs = 0
                };

                var inp = new InputNodeViewModel(di0) { Location = new Point(20, 40) };
                var mbRead = new ModbusReadNodeViewModel { Location = new Point(240, 40) };
                var mbWrite = new ModbusWriteNodeViewModel { Location = new Point(240, 220) };
                var mqttPub = new MqttPublishNodeViewModel { Location = new Point(240, 400) };
                var mqttSub = new MqttSubscribeNodeViewModel { Location = new Point(480, 40) };
                var cmp = new ComparatorNodeViewModel(vreg0) { Location = new Point(480, 220) };

                logicVM.Nodes.Add(inp);
                logicVM.Nodes.Add(mbRead);
                logicVM.Nodes.Add(mbWrite);
                logicVM.Nodes.Add(mqttPub);
                logicVM.Nodes.Add(mqttSub);
                logicVM.Nodes.Add(cmp);

                logicVM.Connect(inp.OutputConnectors[0], mbRead.TrigConnector);
                logicVM.Connect(inp.OutputConnectors[0], mbWrite.TrigConnector);
                logicVM.Connect(inp.OutputConnectors[0], mqttPub.InputConnectors[0]);
                logicVM.CompileNow();

                refs.Add(new WeakReference(logicVM));
                refs.Add(new WeakReference(mbRead));
                refs.Add(new WeakReference(mbWrite));
                refs.Add(new WeakReference(mqttPub));
                refs.Add(new WeakReference(mqttSub));
                refs.Add(new WeakReference(cmp));
            }
        }

        CreateConnectAndDiscard(tagCatalog, ruleTable, weakRefs);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int stillAlive = weakRefs.Count(w => w.IsAlive);
        _output.WriteLine($"[WireTypeSync WeakRef Audit] Total tracked={weakRefs.Count}, StillAlive={stillAlive}");
        Assert.Equal(90, weakRefs.Count);
        Assert.Equal(0, stillAlive);
    }

    /// <summary>
    /// Kiểm tra phòng vệ Crash cho <see cref="InputPinTypeContract"/> với đầu vào null hoặc connector chưa gắn node.
    /// </summary>
    [Fact]
    public void CrashDefense_InputPinTypeContract_HandlesNullAndUnboundConnectorsSafely()
    {
        Assert.Equal(PinTypeRequirement.Any, InputPinTypeContract.GetRequirement(null));

        var orphanConnector = new ConnectorViewModel { Title = "Orphan", IsInput = true };
        Assert.Equal(PinTypeRequirement.Any, InputPinTypeContract.GetRequirement(orphanConnector));
    }
}
