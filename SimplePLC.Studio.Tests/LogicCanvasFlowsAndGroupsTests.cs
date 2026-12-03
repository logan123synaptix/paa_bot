using System.Windows;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử đơn vị cho tính năng tổ chức Logic Canvas:
/// Comment Node, Collapsible Group Frame, Multi-Flow Tabs, và đảm bảo RuleCompiler miễn nhiễm hoàn toàn với metadata Studio.
/// </summary>
public class LogicCanvasFlowsAndGroupsTests
{
    private static LogicEditorViewModel CreateEditor()
    {
        var tags = new TagCatalogViewModel();
        var ruleTable = new RuleTableViewModel(tags);
        return new LogicEditorViewModel(tags, ruleTable);
    }

    [Fact]
    public void RuleCompiler_CommentAndGroupNodesPresent_IgnoresStudioMetadataAndCompilesValidRules()
    {
        var vm = CreateEditor();
        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = vm.TagCatalog.AllTags.First(t => t.Name == "DO0");

        var inp = new InputNodeViewModel(di0) { Location = new Point(40, 40) };
        var trig = new TriggerNodeViewModel { Location = new Point(260, 40) };
        var act = new ActionNodeViewModel(do0) { Location = new Point(480, 40) };
        var comment = new CommentNodeViewModel { CommentText = "Ghi chú kỹ thuật", Location = new Point(40, 180) };
        var group = new GroupNodeViewModel { GroupTitle = "Nhóm 1", Location = new Point(20, 10) };

        vm.Nodes.Add(group);
        vm.Nodes.Add(inp);
        vm.Nodes.Add(trig);
        vm.Nodes.Add(act);
        vm.Nodes.Add(comment);
        vm.Connect(inp.OutputConnectors[0], trig.InputConnectors[0]);
        vm.Connect(trig.OutputConnectors[0], act.InputConnectors[0]);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(vm.Nodes, vm.Connections, vm.TagCatalog);

        Assert.True(result.IsValid);
        Assert.Single(result.Rules);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void RuleCompiler_CollapsedGroupAndMultiFlow_CompilesAllFlowsIntoSingleProgram()
    {
        var vm = CreateEditor();
        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var di1 = vm.TagCatalog.AllTags.First(t => t.Name == "DI1");
        var do0 = vm.TagCatalog.AllTags.First(t => t.Name == "DO0");
        var do1 = vm.TagCatalog.AllTags.First(t => t.Name == "DO1");

        // Flow 1 (collapsed group)
        var inp1 = new InputNodeViewModel(di0) { FlowId = "flow_main", Location = new Point(40, 40) };
        var trig1 = new TriggerNodeViewModel { FlowId = "flow_main", Location = new Point(240, 40) };
        var act1 = new ActionNodeViewModel(do0) { FlowId = "flow_main", Location = new Point(440, 40) };
        vm.Nodes.Add(inp1);
        vm.Nodes.Add(trig1);
        vm.Nodes.Add(act1);
        vm.Connect(inp1.OutputConnectors[0], trig1.InputConnectors[0]);
        vm.Connect(trig1.OutputConnectors[0], act1.InputConnectors[0]);

        inp1.IsSelected = true;
        trig1.IsSelected = true;
        act1.IsSelected = true;
        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        group.ToggleCollapse();

        // Flow 2 (inactive tab)
        vm.AddFlow();
        var flow2Id = vm.ActiveFlowId;
        var inp2 = new InputNodeViewModel(di1) { FlowId = flow2Id, Location = new Point(40, 40) };
        var trig2 = new TriggerNodeViewModel { FlowId = flow2Id, Location = new Point(240, 40) };
        var act2 = new ActionNodeViewModel(do1) { FlowId = flow2Id, Location = new Point(440, 40) };
        vm.Nodes.Add(inp2);
        vm.Nodes.Add(trig2);
        vm.Nodes.Add(act2);
        vm.Connect(inp2.OutputConnectors[0], trig2.InputConnectors[0]);
        vm.Connect(trig2.OutputConnectors[0], act2.InputConnectors[0]);

        // Switch back to Flow 1 so Flow 2 is hidden
        vm.SwitchFlow(vm.Flows[0]);

        Assert.False(inp1.IsVisibleOnCanvas);
        Assert.False(inp2.IsVisibleOnCanvas);

        var compiler = new RuleCompiler();
        var result = compiler.Compile(vm.Nodes, vm.Connections, vm.TagCatalog);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.Rules.Count);
    }

    [Fact]
    public void LogicEditorViewModel_GroupSelectedNodesAndCollapse_HidesMembersAndKeepsGroupVisible()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(100, 100));
        vm.AddNode("Trigger", new Point(320, 100));

        foreach (var n in vm.Nodes) n.IsSelected = true;
        vm.GroupSelectedNodes();

        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        Assert.Equal(2, group.MemberCount);
        Assert.True(group.IsVisibleOnCanvas);

        group.ToggleCollapse();
        Assert.True(group.IsCollapsed);
        Assert.True(group.IsVisibleOnCanvas);
        Assert.All(vm.Nodes.Where(n => n is not GroupNodeViewModel), m => Assert.False(m.IsVisibleOnCanvas));

        group.ToggleCollapse();
        Assert.False(group.IsCollapsed);
        Assert.All(vm.Nodes.Where(n => n is not GroupNodeViewModel), m => Assert.True(m.IsVisibleOnCanvas));
    }

    [Fact]
    public void LogicEditorViewModel_DragGroupFrame_TranslatesMemberNodesByDelta()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(100, 100));
        var member = vm.Nodes.Single();
        member.IsSelected = true;

        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        member.IsSelected = false;

        var origGroupLoc = group.Location;
        group.Location = new Point(origGroupLoc.X + 60, origGroupLoc.Y + 40);

        Assert.Equal(160, member.Location.X, 1);
        Assert.Equal(140, member.Location.Y, 1);
    }

    [Fact]
    public void LogicEditorViewModel_AddAndSwitchFlow_FiltersCanvasVisibilityAndConnections()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(40, 40));
        vm.AddNode("Trigger", new Point(240, 40));
        var n1 = vm.Nodes[0];
        var n2 = vm.Nodes[1];
        vm.Connect(n1.OutputConnectors[0], n2.InputConnectors[0]);

        vm.AddFlow();
        Assert.Equal(2, vm.Flows.Count);
        Assert.False(n1.IsVisibleOnCanvas);
        Assert.False(n2.IsVisibleOnCanvas);
        Assert.False(vm.Connections.Single().IsVisibleOnCanvas);

        vm.SwitchFlow(vm.Flows[0]);
        Assert.True(n1.IsVisibleOnCanvas);
        Assert.True(n2.IsVisibleOnCanvas);
        Assert.True(vm.Connections.Single().IsVisibleOnCanvas);
    }

    [Fact]
    public void LogicEditorViewModel_DeleteFlow_MovesNodesToFallbackFlowAndPreservesLogic()
    {
        var vm = CreateEditor();
        vm.AddFlow();
        var flow2 = vm.ActiveFlow!;
        vm.AddNode("Comment", new Point(80, 80));
        var comment = vm.Nodes.OfType<CommentNodeViewModel>().Single();
        Assert.Equal(flow2.Id, comment.FlowId);

        vm.DeleteFlow(flow2);
        Assert.Single(vm.Flows);
        Assert.Equal("flow_main", comment.FlowId);
        Assert.True(comment.IsVisibleOnCanvas);
    }

    [Fact]
    public void InlineEditViewModels_NominalAndBlankRevert_FollowsInputStateMachine()
    {
        // CommentNodeViewModel FSM
        var comment = new CommentNodeViewModel { CommentText = "Initial note" };
        comment.BeginEdit();
        comment.DraftCommentText = "   ";
        comment.CommitEdit();
        Assert.Equal("Initial note", comment.CommentText);
        Assert.False(comment.IsEditing);

        comment.BeginEdit();
        comment.DraftCommentText = "  Updated note  ";
        comment.CommitEdit();
        Assert.Equal("Updated note", comment.CommentText);

        // GroupNodeViewModel FSM
        var group = new GroupNodeViewModel { GroupTitle = "Gate Control" };
        group.BeginEditTitle();
        group.DraftTitle = "";
        group.CommitEditTitle();
        Assert.Equal("Gate Control", group.GroupTitle);

        group.BeginEditTitle();
        group.DraftTitle = "  Sensor Sync  ";
        group.CommitEditTitle();
        Assert.Equal("Sensor Sync", group.GroupTitle);

        // FlowTabViewModel FSM
        var flow = new FlowTabViewModel { Name = "Main Flow" };
        flow.BeginEditName();
        flow.DraftName = "   ";
        flow.CommitEditName();
        Assert.Equal("Main Flow", flow.Name);

        flow.BeginEditName();
        flow.DraftName = "  MQTT Ack  ";
        flow.CommitEditName();
        Assert.Equal("MQTT Ack", flow.Name);
    }

    [Fact]
    public void ProjectSerialization_ExportAndLoadFlowsGroupsComments_RoundTripsAndHandlesLegacyEmpty()
    {
        var vm = CreateEditor();
        vm.AddFlow();
        vm.ActiveFlow!.Name = "Gate Flow";
        vm.AddNode("Input", new Point(50, 60));
        vm.AddNode("Comment", new Point(50, 180));
        var comment = vm.Nodes.OfType<CommentNodeViewModel>().Single();
        comment.CommentText = "Pulse 1s";

        foreach (var n in vm.Nodes.Where(n => n.FlowId == vm.ActiveFlowId))
        {
            n.IsSelected = true;
        }
        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        group.GroupTitle = "Open Gate";
        group.ToggleCollapse();

        var (nodesData, connsData) = vm.ExportGraphData();
        var (flowsData, groupsData, activeFlowId) = vm.ExportFlowsAndGroups();

        // Reload into fresh editor
        var vm2 = CreateEditor();
        vm2.LoadGraphData(nodesData, connsData);
        vm2.LoadFlowsAndGroups(flowsData, groupsData, activeFlowId);

        Assert.Equal(2, vm2.Flows.Count);
        Assert.Equal("Gate Flow", vm2.ActiveFlow?.Name);
        var restoredGroup = vm2.Nodes.OfType<GroupNodeViewModel>().Single();
        Assert.Equal("Open Gate", restoredGroup.GroupTitle);
        Assert.True(restoredGroup.IsCollapsed);
        var restoredComment = vm2.Nodes.OfType<CommentNodeViewModel>().Single();
        Assert.Equal("Pulse 1s", restoredComment.CommentText);
        Assert.False(restoredComment.IsVisibleOnCanvas);

        // Legacy compatibility: null/empty flows and groups
        var vmLegacy = CreateEditor();
        vmLegacy.LoadGraphData(
            new[] { new ProjectNodeData { Id = "n1", Type = "Input", TagName = "DI0", LocationX = 20, LocationY = 20 } },
            Array.Empty<ProjectConnectionData>());
        vmLegacy.LoadFlowsAndGroups(null, null, null);

        Assert.Single(vmLegacy.Flows);
        Assert.Equal("flow_main", vmLegacy.ActiveFlowId);
        Assert.True(vmLegacy.Nodes.Single().IsVisibleOnCanvas);
    }

    [Fact]
    public void LogicEditorViewModel_UndoRedoGroupAndComment_RestoresGroupsAndFlows()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(40, 40));
        vm.AddNode("Trigger", new Point(240, 40));
        foreach (var n in vm.Nodes) n.IsSelected = true;

        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        group.GroupTitle = "Gate Group";

        // Delete the group via Delete key path -> then Undo
        foreach (var n in vm.Nodes) n.IsSelected = false;
        group.IsSelected = true;
        vm.DeleteSelectedNode();
        Assert.Empty(vm.Nodes.OfType<GroupNodeViewModel>());

        vm.Undo();
        var restoredGroup = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        Assert.Equal("Gate Group", restoredGroup.GroupTitle);
        Assert.Equal(2, restoredGroup.MemberCount);
        Assert.IsType<GraphHistoryService>(vm.History);

        vm.Redo();
        Assert.Empty(vm.Nodes.OfType<GroupNodeViewModel>());
    }

    [Fact]
    public void LogicEditorViewModel_DeleteGroupWithDelKey_PreservesAndRevealsMemberNodes()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(40, 40));
        var member = vm.Nodes.Single();
        member.IsSelected = true;

        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        group.ToggleCollapse();
        Assert.False(member.IsVisibleOnCanvas);

        // Select only the collapsed group and delete it
        vm.SelectExclusive(group);
        vm.DeleteSelectedNode();

        Assert.Empty(vm.Nodes.OfType<GroupNodeViewModel>());
        Assert.Null(member.GroupId);
        Assert.True(member.IsVisibleOnCanvas);
    }

    [Fact]
    public void LogicEditorViewModel_AlignGroups_AlignsGroupFramesAndTranslatesMembers()
    {
        var vm = CreateEditor();

        // Group 1 at X=100
        vm.AddNode("Input", new Point(124, 148));
        var m1 = vm.Nodes.Last();
        m1.IsSelected = true;
        vm.GroupSelectedNodes();
        var g1 = vm.Nodes.OfType<GroupNodeViewModel>().First();

        // Group 2 at X=220
        foreach (var n in vm.Nodes) n.IsSelected = false;
        vm.AddNode("Input", new Point(244, 348));
        var m2 = vm.Nodes.Last();
        m2.IsSelected = true;
        vm.GroupSelectedNodes();
        var g2 = vm.Nodes.OfType<GroupNodeViewModel>().First(g => g != g1);

        // Select both groups (and even a member) -> AlignLeft should align g2.X to g1.X and translate m2 with g2
        foreach (var n in vm.Nodes) n.IsSelected = false;
        g1.IsSelected = true;
        g2.IsSelected = true;
        m2.IsSelected = true;

        double origDeltaX = g2.Location.X - g1.Location.X;
        double origM2X = m2.Location.X;

        vm.AlignLeft();

        Assert.Equal(g1.Location.X, g2.Location.X, 1);
        Assert.Equal(origM2X - origDeltaX, m2.Location.X, 1);
    }

    [Fact]
    public void LogicEditorViewModel_AlignSingleSelectedGroup_AlignsMemberNodesInsideGroup()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(100, 100));
        vm.AddNode("Trigger", new Point(320, 160));
        var n1 = vm.Nodes[0];
        var n2 = vm.Nodes[1];
        n1.IsSelected = true;
        n2.IsSelected = true;

        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        vm.SelectExclusive(group);

        vm.AlignTop();

        Assert.Equal(n1.Location.Y, n2.Location.Y, 1);
    }

    [Fact]
    public void InlineEditViewModels_CancelEdit_RevertsDraftAndClosesEditor()
    {
        var comment = new CommentNodeViewModel { CommentText = "Saved comment" };
        comment.BeginEdit();
        comment.DraftCommentText = "Unsaved edit";
        comment.CancelEdit();
        Assert.False(comment.IsEditing);
        Assert.Equal("Saved comment", comment.CommentText);
        Assert.Equal("Saved comment", comment.DraftCommentText);

        var group = new GroupNodeViewModel { GroupTitle = "Motor Bay" };
        group.BeginEditTitle();
        group.DraftTitle = "Wrong Name";
        group.CancelEditTitle();
        Assert.False(group.IsEditingTitle);
        Assert.Equal("Motor Bay", group.GroupTitle);
        Assert.Equal("Motor Bay", group.DraftTitle);

        var flow = new FlowTabViewModel { Name = "Flow 1" };
        flow.BeginEditName();
        flow.DraftName = "Aborted";
        flow.CancelEditName();
        Assert.False(flow.IsEditingName);
        Assert.Equal("Flow 1", flow.Name);
        Assert.Equal("Flow 1", flow.DraftName);

        var inp = new InputNodeViewModel { NetworkNumber = 2, NetworkTitle = "Pump Start" };
        inp.BeginEditNetworkTitle();
        inp.DraftNetworkTitle = "Temp";
        inp.CancelNetworkTitle();
        Assert.False(inp.IsEditingNetworkTitle);
        Assert.Equal("#2 · Pump Start", inp.NetworkHeaderDisplay);

        inp.BeginEditNetworkTitle();
        inp.DraftNetworkTitle = "  Door Safety  ";
        inp.CommitNetworkTitle();
        Assert.False(inp.IsEditingNetworkTitle);
        Assert.Equal("Door Safety", inp.NetworkTitle);
        Assert.Equal("#2 · Door Safety", inp.NetworkHeaderDisplay);
    }

    [Fact]
    public void LogicEditorViewModel_MoveSelectedToFlow_MovesGroupWithAllMembers()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(60, 60));
        vm.AddNode("Trigger", new Point(260, 60));
        var n1 = vm.Nodes[0];
        var n2 = vm.Nodes[1];
        n1.IsSelected = true;
        n2.IsSelected = true;

        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();

        vm.AddFlow();
        var flow2 = vm.ActiveFlow!;
        vm.SwitchFlow(vm.Flows[0]);

        // Select ONLY the group frame (members stay unselected) -> MoveSelectedToFlow moves all
        vm.SelectExclusive(group);
        vm.MoveSelectedToFlow(flow2);

        Assert.Equal(flow2.Id, group.FlowId);
        Assert.Equal(flow2.Id, n1.FlowId);
        Assert.Equal(flow2.Id, n2.FlowId);
        Assert.False(group.IsVisibleOnCanvas);

        vm.SwitchFlow(flow2);
        Assert.True(group.IsVisibleOnCanvas);
        Assert.True(n1.IsVisibleOnCanvas);
        Assert.True(n2.IsVisibleOnCanvas);
    }

    [Fact]
    public void LogicEditorViewModel_UngroupAndDeleteLastFlowProtection_BehavesSafely()
    {
        var vm = CreateEditor();
        vm.AddNode("Input", new Point(60, 60));
        var member = vm.Nodes.Single();
        member.IsSelected = true;
        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();

        // Ungroup explicitly keeps member intact
        vm.Ungroup(group);
        Assert.Empty(vm.Nodes.OfType<GroupNodeViewModel>());
        Assert.Null(member.GroupId);
        Assert.Contains(member, vm.Nodes);

        // DeleteFlow refuses to remove the last remaining flow
        Assert.Single(vm.Flows);
        vm.DeleteFlow(vm.Flows[0]);
        Assert.Single(vm.Flows);
    }

    [Fact]
    public void LogicEditorViewModel_CopyPasteCommentNode_PreservesTextDimensionsAndFlow()
    {
        var vm = CreateEditor();
        vm.AddNode("Comment", new Point(100, 120));
        var orig = vm.Nodes.OfType<CommentNodeViewModel>().Single();
        orig.CommentText = "Checklist Note";
        orig.Width = 310;
        orig.Height = 140;
        vm.SelectExclusive(orig);

        vm.Copy();
        vm.Paste();

        var comments = vm.Nodes.OfType<CommentNodeViewModel>().ToList();
        Assert.Equal(2, comments.Count);
        Assert.Equal("Checklist Note", comments[1].CommentText);
        Assert.Equal(310, comments[1].Width);
        Assert.Equal(140, comments[1].Height);
        Assert.Equal(vm.ActiveFlowId, comments[1].FlowId);
        Assert.NotEqual(orig.Id, comments[1].Id);
    }

    [Fact]
    public void LogicEditorViewModel_GroupDimensionsZIndexAndClearCanvas_MaintainsGroupAndNetworkInvariants()
    {
        var vm = CreateEditor();
        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = vm.TagCatalog.AllTags.First(t => t.Name == "DO0");

        var inp = new InputNodeViewModel(di0) { Location = new Point(100, 100), NetworkTitle = "Alarm Latch" };
        var trig = new TriggerNodeViewModel { Location = new Point(300, 100) };
        var act = new ActionNodeViewModel(do0) { Location = new Point(500, 100) };
        var comment = new CommentNodeViewModel { CommentText = "Note", Location = new Point(100, 260) };

        vm.Nodes.Add(inp);
        vm.Nodes.Add(trig);
        vm.Nodes.Add(act);
        vm.Nodes.Add(comment);
        vm.Connect(inp.OutputConnectors[0], trig.InputConnectors[0]);
        vm.Connect(trig.OutputConnectors[0], act.InputConnectors[0]);

        vm.CompileAndSaveRules(true);
        Assert.Equal(1, inp.NetworkNumber);
        Assert.Equal(0, comment.NetworkNumber);
        Assert.Equal(1, comment.CanvasZIndex);

        inp.IsSelected = true;
        vm.GroupSelectedNodes();
        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        Assert.Equal(0, group.NetworkNumber);
        Assert.Equal(-1, group.CanvasZIndex);

        double expandedHeight = group.Height;
        Assert.Equal(expandedHeight, group.EffectiveHeight);
        group.ToggleCollapse();
        Assert.Equal(38, group.EffectiveHeight);
        group.ToggleCollapse();
        Assert.Equal(expandedHeight, group.EffectiveHeight);

        // ClearCanvas cleanly unhooks group and clears nodes
        vm.ClearCanvas();
        Assert.Empty(vm.Nodes);
        group.Location = new Point(group.Location.X + 50, group.Location.Y); // Must not throw or mutate cleared state
    }

    [Fact]
    public void ProjectFileService_FlowsGroupsCommentsAndNetworkTitle_JsonRoundTripsCleanly()
    {
        var vm = CreateEditor();
        vm.AddFlow();
        vm.ActiveFlow!.Name = "Alarms";

        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var inp = new InputNodeViewModel(di0)
        {
            FlowId = vm.ActiveFlowId,
            NetworkTitle = "Overtemp Interlock",
            Location = new Point(80, 90)
        };
        var comment = new CommentNodeViewModel
        {
            FlowId = vm.ActiveFlowId,
            CommentText = "Sensor calibrated quarterly",
            Width = 280,
            Height = 110,
            Location = new Point(80, 220)
        };
        vm.Nodes.Add(inp);
        vm.Nodes.Add(comment);
        inp.IsSelected = true;
        comment.IsSelected = true;
        vm.GroupSelectedNodes();
        var grp = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        grp.GroupTitle = "Thermal Bay";
        grp.AccentKey = "WarningBrush";
        grp.IsCollapsed = true;

        var (nodesData, connsData) = vm.ExportGraphData();
        var (flowsData, groupsData, activeFlowId) = vm.ExportFlowsAndGroups();

        string tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"flows_groups_{Guid.NewGuid():N}.synx");
        try
        {
            ProjectFileService.SaveProject(tempPath, new ProjectModel
            {
                Nodes = nodesData,
                Connections = connsData,
                Flows = flowsData,
                Groups = groupsData,
                ActiveFlowId = activeFlowId
            });

            var loaded = ProjectFileService.LoadProject(tempPath);
            var vm2 = CreateEditor();
            vm2.LoadGraphData(loaded.Nodes, loaded.Connections);
            vm2.LoadFlowsAndGroups(loaded.Flows, loaded.Groups, loaded.ActiveFlowId);

            Assert.Equal("Alarms", vm2.ActiveFlow?.Name);
            var restoredGroup = Assert.Single(vm2.Nodes.OfType<GroupNodeViewModel>());
            Assert.Equal("Thermal Bay", restoredGroup.GroupTitle);
            Assert.Equal("WarningBrush", restoredGroup.AccentKey);
            Assert.True(restoredGroup.IsCollapsed);

            var restoredInp = Assert.Single(vm2.Nodes.OfType<InputNodeViewModel>());
            Assert.Equal("Overtemp Interlock", restoredInp.NetworkTitle);

            var restoredComment = Assert.Single(vm2.Nodes.OfType<CommentNodeViewModel>());
            Assert.Equal("Sensor calibrated quarterly", restoredComment.CommentText);
            Assert.Equal(280, restoredComment.Width);
            Assert.Equal(110, restoredComment.Height);
        }
        finally
        {
            if (System.IO.File.Exists(tempPath)) System.IO.File.Delete(tempPath);
            if (System.IO.File.Exists(tempPath + ".bak")) System.IO.File.Delete(tempPath + ".bak");
        }
    }

    [Fact]
    public void Paste_OnSecondFlowTab_AssignsActiveFlowIdAndUpdatesNodeCounts()
    {
        var vm = CreateEditor();
        vm.EnsureDefaultFlow();
        var mainFlow = vm.Flows[0];

        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var inp = new InputNodeViewModel(di0) { FlowId = mainFlow.Id, Location = new Point(100, 100) };
        vm.Nodes.Add(inp);
        vm.SelectExclusive(inp);
        vm.Copy();

        vm.AddFlow();
        var secondFlow = vm.ActiveFlow!;
        Assert.NotEqual(mainFlow.Id, secondFlow.Id);

        vm.Paste();

        Assert.Equal(2, vm.Nodes.Count);
        var pasted = vm.Nodes[1];
        Assert.Equal(secondFlow.Id, pasted.FlowId);
        Assert.True(pasted.IsVisibleOnCanvas);
        Assert.False(inp.IsVisibleOnCanvas);
        Assert.Equal(1, mainFlow.NodeCount);
        Assert.Equal(1, secondFlow.NodeCount);
    }

    [Fact]
    public void SelectAll_OnSecondFlowTab_OnlySelectsVisibleActiveFlowNodes()
    {
        var vm = CreateEditor();
        vm.EnsureDefaultFlow();
        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var inp1 = new InputNodeViewModel(di0) { FlowId = vm.Flows[0].Id };
        vm.Nodes.Add(inp1);

        vm.AddFlow();
        var inp2 = new InputNodeViewModel(di0) { FlowId = vm.ActiveFlowId };
        vm.Nodes.Add(inp2);
        vm.RefreshCanvasVisibility();

        vm.SelectAll();

        Assert.False(inp1.IsSelected);
        Assert.True(inp2.IsSelected);
        Assert.Single(vm.SelectedNodes);
        Assert.Same(inp2, vm.SelectedNodes[0]);
    }

    [Fact]
    public void NodesAndSelectedNodes_ReentrantSelectionModification_DoesNotThrowDuringCollectionChanged()
    {
        var vm = CreateEditor();
        var di0 = vm.TagCatalog.AllTags.First(t => t.Name == "DI0");
        var inp = new InputNodeViewModel(di0) { IsSelected = true };

        // Simulate a WPF/Nodify listener that attempts to react to SelectedNodes.CollectionChanged
        vm.SelectedNodes.CollectionChanged += (s, e) =>
        {
            // Must not throw InvalidOperationException: Cannot change ObservableCollection during a CollectionChanged event
            inp.IsSelected = true;
        };

        var ex = Record.Exception(() =>
        {
            vm.Nodes.Add(inp);
            vm.AddFlow();
            vm.AddNode("Scale", new Point(100, 100));
            vm.SwitchFlow(vm.Flows[0]);
            vm.SwitchFlow(vm.Flows[1]);
        });

        Assert.Null(ex);
    }

    [Fact]
    public void NewRuleCanvas_WithMultipleFlows_ResetsToSingleDefaultMainFlow()
    {
        var vm = CreateEditor();
        vm.EnsureDefaultFlow();
        vm.AddFlow();
        vm.ActiveFlow!.Name = "hoc2";
        Assert.Equal(2, vm.Flows.Count);

        vm.NewRuleCanvas();

        var onlyFlow = Assert.Single(vm.Flows);
        Assert.Equal("flow_main", onlyFlow.Id);
        Assert.Same(onlyFlow, vm.ActiveFlow);
        Assert.Equal("flow_main", vm.ActiveFlowId);
    }
}
