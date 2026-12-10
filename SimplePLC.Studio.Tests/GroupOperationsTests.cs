using System;
using System.Linq;
using System.Threading;
using System.Windows;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.ViewModels;
using Xunit;

namespace SimplePLC.Studio.Tests;

/// <summary>
/// Bộ kiểm thử TDD chuẩn hóa toàn diện cho Group Frame:
/// Copy / Cut / Paste / Duplicate (kể cả khi Collapsed), xóa cả cụm vs Ungroup,
/// và đồng bộ ranh giới / kéo thả thành viên vào-ra Group.
/// </summary>
public sealed class GroupOperationsTests
{
    private static void RunOnSta(Action action)
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (caught != null)
            throw new InvalidOperationException("STA test execution failed.", caught);
    }

    private static (LogicEditorViewModel vm, GroupNodeViewModel group, InputNodeViewModel inp, ActionNodeViewModel act) CreateEditorWithGroup(bool collapsed = false)
    {
        var tagCatalog = new TagCatalogViewModel();
        var vm = new LogicEditorViewModel(tagCatalog);

        var di0 = tagCatalog.AllTags.First(t => t.Name == "DI0");
        var do0 = tagCatalog.AllTags.First(t => t.Name == "DO0");

        var inp = new InputNodeViewModel(di0) { FlowId = vm.ActiveFlowId, Location = new Point(100, 100) };
        var act = new ActionNodeViewModel(do0) { FlowId = vm.ActiveFlowId, Location = new Point(340, 100), ActionParam = 1 };

        vm.Nodes.Add(inp);
        vm.Nodes.Add(act);
        vm.Connect(inp.OutputConnectors[0], act.InputConnectors[0]);

        inp.IsSelected = true;
        act.IsSelected = true;
        vm.GroupSelectedNodes();

        var group = vm.Nodes.OfType<GroupNodeViewModel>().Single();
        group.GroupTitle = "Motor Control";
        group.Description = "Start/Stop cluster";
        group.AccentKey = "SuccessBrush";
        group.IsEditingTitle = false;
        if (collapsed)
        {
            group.IsCollapsed = true;
        }

        vm.DeselectAllNodes();
        return (vm, group, inp, act);
    }

    [Fact]
    public void CopyAndPaste_ExpandedGroup_PreservesGroupMetadataMembersAndConnections()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, origInp, origAct) = CreateEditorWithGroup(collapsed: false);

            origGroup.IsSelected = true;
            vm.SelectedNode = origGroup;

            // Act
            vm.Copy();
            vm.Paste();

            // Assert
            var groups = vm.Nodes.OfType<GroupNodeViewModel>().ToList();
            Assert.Equal(2, groups.Count);

            var pastedGroup = groups.Single(g => g.Id != origGroup.Id);
            Assert.Equal("Motor Control", pastedGroup.GroupTitle);
            Assert.Equal("Start/Stop cluster", pastedGroup.Description);
            Assert.Equal("SuccessBrush", pastedGroup.AccentKey);
            Assert.Equal(origGroup.Width, pastedGroup.Width);
            Assert.Equal(origGroup.Height, pastedGroup.Height);
            Assert.Equal(2, pastedGroup.MemberCount);
            Assert.Equal(origGroup.Location.X + 30.0, pastedGroup.Location.X, 3);
            Assert.Equal(origGroup.Location.Y + 30.0, pastedGroup.Location.Y, 3);

            var pastedMembers = vm.Nodes.Where(n => n is not GroupNodeViewModel && n.GroupId == pastedGroup.Id).ToList();
            Assert.Equal(2, pastedMembers.Count);
            var pastedInp = Assert.Single(pastedMembers.OfType<InputNodeViewModel>());
            var pastedAct = Assert.Single(pastedMembers.OfType<ActionNodeViewModel>());
            Assert.NotEqual(origInp.Id, pastedInp.Id);
            Assert.NotEqual(origAct.Id, pastedAct.Id);

            // Internal connection preserved between pasted members
            Assert.Contains(vm.Connections, c => c.Source.Node == pastedInp && c.Target.Node == pastedAct);

            // Moving pastedGroup moves its un-selected members via HookGroupNode
            vm.DeselectAllNodes();
            double beforeX = pastedInp.Location.X;
            pastedGroup.Location = new Point(pastedGroup.Location.X + 50, pastedGroup.Location.Y);
            Assert.Equal(beforeX + 50, pastedInp.Location.X, 3);
        });
    }

    [Fact]
    public void CopyAndPaste_CollapsedGroup_IncludesHiddenMembersAndPreservesCollapsedState()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, origInp, origAct) = CreateEditorWithGroup(collapsed: true);
            Assert.False(origInp.IsVisibleOnCanvas);
            Assert.False(origAct.IsVisibleOnCanvas);

            origGroup.IsSelected = true;
            vm.SelectedNode = origGroup;

            // Act
            vm.Copy();
            vm.Paste();

            // Assert
            var groups = vm.Nodes.OfType<GroupNodeViewModel>().ToList();
            Assert.Equal(2, groups.Count);

            var pastedGroup = groups.Single(g => g.Id != origGroup.Id);
            Assert.True(pastedGroup.IsCollapsed);
            Assert.Equal(2, pastedGroup.MemberCount);

            var pastedMembers = vm.Nodes.Where(n => n is not GroupNodeViewModel && n.GroupId == pastedGroup.Id).ToList();
            Assert.Equal(2, pastedMembers.Count);
            Assert.All(pastedMembers, m => Assert.False(m.IsVisibleOnCanvas));
            Assert.Contains(vm.Connections, c =>
                pastedMembers.Contains(c.Source.Node) && pastedMembers.Contains(c.Target.Node));
        });
    }

    [Fact]
    public void Duplicate_Group_CreatesIndependentOffsetCopyWithoutMutatingOriginal()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, origInp, _) = CreateEditorWithGroup(collapsed: false);
            var origGroupLoc = origGroup.Location;
            var origInpLoc = origInp.Location;

            origGroup.IsSelected = true;
            vm.SelectedNode = origGroup;

            // Act
            vm.Duplicate();

            // Assert
            var groups = vm.Nodes.OfType<GroupNodeViewModel>().ToList();
            Assert.Equal(2, groups.Count);
            Assert.Equal(origGroupLoc, origGroup.Location);
            Assert.Equal(origInpLoc, origInp.Location);
            Assert.Equal(2, origGroup.MemberCount);
        });
    }

    [Fact]
    public void CutAndPaste_Group_RemovesOriginalGroupAndMembersThenRestoresOnPasteAndUndo()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, _, _) = CreateEditorWithGroup(collapsed: true);
            origGroup.IsSelected = true;
            vm.SelectedNode = origGroup;

            // Act: Cut
            vm.Cut();
            Assert.Empty(vm.Nodes);
            Assert.Empty(vm.Connections);

            // Act: Paste
            vm.Paste();
            var pastedGroup = Assert.Single(vm.Nodes.OfType<GroupNodeViewModel>());
            Assert.Equal(2, vm.Nodes.Count(n => n is not GroupNodeViewModel && n.GroupId == pastedGroup.Id));
            Assert.Single(vm.Connections);

            // Act: Undo Paste -> back to empty after Cut
            vm.Undo();
            Assert.Empty(vm.Nodes);

            // Act: Undo Cut -> original group + 2 members + 1 connection restored
            vm.Undo();
            var restoredGroup = Assert.Single(vm.Nodes.OfType<GroupNodeViewModel>());
            Assert.Equal(2, vm.Nodes.Count(n => n is not GroupNodeViewModel && n.GroupId == restoredGroup.Id));
            Assert.Single(vm.Connections);
        });
    }

    [Fact]
    public void Paste_MemberNodeWithoutParentGroup_ClearsGroupId()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, origInp, _) = CreateEditorWithGroup(collapsed: false);

            origInp.IsSelected = true;
            vm.SelectedNode = origInp;

            // Act
            vm.Copy();
            vm.Paste();

            // Assert
            var inputs = vm.Nodes.OfType<InputNodeViewModel>().ToList();
            Assert.Equal(2, inputs.Count);
            var pastedInp = inputs.Single(n => n.Id != origInp.Id);
            Assert.Null(pastedInp.GroupId);
            Assert.Equal(2, origGroup.MemberCount);
        });
    }

    [Fact]
    public void DeleteGroupWithMembers_RemovesEntireCluster_WhileUngroupPreservesMembers()
    {
        RunOnSta(() =>
        {
            var (vm1, g1, _, _) = CreateEditorWithGroup(collapsed: false);
            vm1.Ungroup(g1);
            Assert.Empty(vm1.Nodes.OfType<GroupNodeViewModel>());
            Assert.Equal(2, vm1.Nodes.Count);
            Assert.All(vm1.Nodes, n => Assert.Null(n.GroupId));

            var (vm2, g2, _, _) = CreateEditorWithGroup(collapsed: false);
            vm2.DeleteGroupWithMembers(g2);
            Assert.Empty(vm2.Nodes);
            Assert.Empty(vm2.Connections);
        });
    }

    [Fact]
    public void SyncMembershipAndFitBounds_AttachesDetachesAndExpandsCorrectly()
    {
        RunOnSta(() =>
        {
            var (vm, group, inp, _) = CreateEditorWithGroup(collapsed: false);

            // 1. Kéo một khối mới từ ngoài vào trong khung Group -> tự gắn GroupId
            var tagCatalog = vm.TagCatalog;
            var di1 = tagCatalog.AllTags.First(t => t.Name == "DI1");
            var outsideNode = new InputNodeViewModel(di1)
            {
                FlowId = vm.ActiveFlowId,
                Location = new Point(group.Location.X + 40, group.Location.Y + 60)
            };
            vm.Nodes.Add(outsideNode);
            vm.SyncMembershipForMovedNodes(new[] { outsideNode });
            Assert.Equal(group.Id, outsideNode.GroupId);
            Assert.Equal(3, group.MemberCount);

            // 2. Kéo khối đó ra xa khỏi khung Group -> tự tách khỏi Group
            outsideNode.Location = new Point(group.Location.X + group.Width + 300, group.Location.Y + 60);
            vm.SyncMembershipForMovedNodes(new[] { outsideNode });
            Assert.Null(outsideNode.GroupId);
            Assert.Equal(2, group.MemberCount);

            // 3. Mở rộng khung Group ôm thành viên nếu thành viên bị đẩy sát mép phải
            double oldWidth = group.Width;
            inp.Location = new Point(group.Location.X + oldWidth + 40, inp.Location.Y);
            vm.FitGroupToMembers(group);
            Assert.True(group.Width > oldWidth);
        });
    }

    [Fact]
    public void DeleteGroupWithMembers_UndoRedoRoundtrip_PreservesGroupMembersAndConnections()
    {
        RunOnSta(() =>
        {
            var (vm, group, _, _) = CreateEditorWithGroup(collapsed: false);
            string origGroupId = group.Id;

            vm.DeleteGroupWithMembers(group);
            Assert.Empty(vm.Nodes);
            Assert.Empty(vm.Connections);

            // Undo restores group, both members, GroupId links, and wire connection
            vm.Undo();
            var restoredGroup = Assert.Single(vm.Nodes.OfType<GroupNodeViewModel>());
            Assert.Equal(origGroupId, restoredGroup.Id);
            Assert.Equal(3, vm.Nodes.Count);
            Assert.Single(vm.Connections);
            Assert.Equal(2, vm.Nodes.Count(n => n is not GroupNodeViewModel && n.GroupId == restoredGroup.Id));

            // Redo deletes cluster cleanly again
            vm.Redo();
            Assert.Empty(vm.Nodes);
            Assert.Empty(vm.Connections);
        });
    }

    [Fact]
    public void CopyCollapsedGroup_And_Paste_PreservesMembersAndConnectionsUnderNewGroupId()
    {
        RunOnSta(() =>
        {
            var (vm, origGroup, _, _) = CreateEditorWithGroup(collapsed: true);
            origGroup.IsSelected = true;
            vm.SelectedNode = origGroup;

            vm.Copy();
            vm.Paste();

            var groups = vm.Nodes.OfType<GroupNodeViewModel>().ToList();
            Assert.Equal(2, groups.Count);
            var pastedGroup = groups.Single(g => g.Id != origGroup.Id);
            Assert.Equal(2, vm.Nodes.Count(n => n is not GroupNodeViewModel && n.GroupId == pastedGroup.Id));
            Assert.Equal(2, vm.Connections.Count);
        });
    }
}
