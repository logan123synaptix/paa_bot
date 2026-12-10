using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimplePLC.Studio.Models;
using SimplePLC.Studio.Services;

namespace SimplePLC.Studio.ViewModels;

public partial class LogicEditorViewModel
{
    private readonly Dictionary<string, Point> _groupLastLocations = new();
    private bool _isPropagatingGroupMove;

    /// <summary>
    /// Danh sách các Flow Tab tổ chức Logic Canvas trong Studio.
    /// </summary>
    public ObservableCollection<FlowTabViewModel> Flows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFlowId))]
    private FlowTabViewModel? _activeFlow;

    /// <summary>
    /// Định danh Flow Tab đang được hiển thị (mặc định "flow_main").
    /// </summary>
    public string ActiveFlowId => ActiveFlow?.Id ?? "flow_main";

    /// <summary>
    /// Đảm bảo luôn tồn tại ít nhất một Flow Tab mặc định ("flow_main").
    /// </summary>
    public void EnsureDefaultFlow()
    {
        if (Flows.Count == 0)
        {
            var mainFlow = new FlowTabViewModel
            {
                Id = "flow_main",
                Name = LocalizationService.Tr("DefaultFlowName"),
                Order = 0,
                IsActive = true
            };
            Flows.Add(mainFlow);
            ActiveFlow = mainFlow;
        }
        else if (ActiveFlow == null || !Flows.Contains(ActiveFlow))
        {
            ActiveFlow = Flows[0];
        }
    }

    /// <summary>
    /// Đặt lại danh sách Flow Tab về một tab mặc định duy nhất ("flow_main") khi tạo hoặc đóng dự án.
    /// </summary>
    public void ResetFlowsToDefault()
    {
        Flows.Clear();
        ActiveFlow = null;
        EnsureDefaultFlow();
        RefreshCanvasVisibility();
    }

    partial void OnActiveFlowChanged(FlowTabViewModel? value)
    {
        foreach (var flow in Flows)
        {
            flow.IsActive = ReferenceEquals(flow, value);
        }

        // Bỏ chọn các khối không thuộc tab mới để tránh thao tác nhầm (Delete/Group)
        if (value != null)
        {
            var toDeselect = SelectedNodes.Where(n => !string.Equals(n.FlowId, value.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var n in toDeselect)
            {
                n.IsSelected = false;
            }
        }

        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Tạo mới một Flow Tab và chuyển ngay sang chế độ đặt tên tại chỗ.
    /// </summary>
    [RelayCommand]
    public void AddFlow()
    {
        EnsureDefaultFlow();
        int nextIndex = Flows.Count + 1;
        var newFlow = new FlowTabViewModel
        {
            Id = $"flow_{Guid.NewGuid():N}",
            Name = string.Format(LocalizationService.Tr("NewFlowNameFormat"), nextIndex),
            Order = Flows.Count
        };
        Flows.Add(newFlow);
        ActiveFlow = newFlow;
        newFlow.BeginEditName();
        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Chuyển sang hiển thị Flow Tab được chọn.
    /// </summary>
    /// <param name="flow">Flow Tab mục tiêu.</param>
    [RelayCommand]
    public void SwitchFlow(FlowTabViewModel? flow)
    {
        if (flow != null && Flows.Contains(flow))
        {
            ActiveFlow = flow;
        }
    }

    /// <summary>
    /// Xóa một Flow Tab (nếu không phải tab cuối cùng) và chuyển các khối của nó về tab đầu tiên.
    /// </summary>
    /// <param name="flow">Flow Tab cần xóa.</param>
    [RelayCommand]
    public void DeleteFlow(FlowTabViewModel? flow)
    {
        if (flow == null || Flows.Count <= 1 || !Flows.Contains(flow))
            return;

        var fallback = Flows.First(f => !ReferenceEquals(f, flow));
        foreach (var node in Nodes.Where(n => string.Equals(n.FlowId, flow.Id, StringComparison.OrdinalIgnoreCase)))
        {
            node.FlowId = fallback.Id;
        }

        Flows.Remove(flow);
        for (int i = 0; i < Flows.Count; i++)
        {
            Flows[i].Order = i;
        }

        if (ReferenceEquals(ActiveFlow, flow))
        {
            ActiveFlow = fallback;
        }

        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Di chuyển các khối đang chọn sang một Flow Tab khác.
    /// </summary>
    /// <param name="targetFlow">Flow Tab đích.</param>
    [RelayCommand]
    public void MoveSelectedToFlow(FlowTabViewModel? targetFlow)
    {
        if (targetFlow == null)
            return;

        var selected = Nodes.Where(n => n.IsSelected && !n.IsGhost).ToList();
        if (selected.Count == 0)
            return;

        RecordSnapshot("Move To Flow");

        // Nếu chọn Group thì mang theo toàn bộ thành viên trong Group
        var groupIds = selected.OfType<GroupNodeViewModel>().Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var node in Nodes)
        {
            if (selected.Contains(node) || (node.GroupId != null && groupIds.Contains(node.GroupId)))
            {
                node.FlowId = targetFlow.Id;
                node.IsSelected = false;
            }
        }

        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Thêm một khối Comment / Sticky Note vào Flow hiện tại.
    /// </summary>
    /// <param name="position">Tọa độ đặt khối (nếu null sẽ tự tính vị trí trống kế tiếp).</param>
    [RelayCommand]
    public void AddCommentNode(Point? position = null)
    {
        EnsureDefaultFlow();
        RecordSnapshot("Add Comment");

        var comment = new CommentNodeViewModel
        {
            FlowId = ActiveFlowId,
            Location = position ?? GetNextRuleSpawnPosition()
        };

        Nodes.Add(comment);
        SelectExclusive(comment);
        comment.BeginEdit();
        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Bọc các khối đang chọn vào một Group Frame mới và mở sẵn ô đặt tên (phím tắt C / Ctrl+G).
    /// </summary>
    [RelayCommand]
    public void GroupSelectedNodes()
    {
        EnsureDefaultFlow();

        var members = Nodes
            .Where(n => n.IsSelected
                        && !n.IsGhost
                        && n is not GroupNodeViewModel
                        && string.Equals(n.FlowId, ActiveFlowId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (members.Count == 0)
            return;

        RecordSnapshot("Group Selected Nodes");

        double minX = members.Min(n => n.Location.X);
        double minY = members.Min(n => n.Location.Y);
        double maxX = members.Max(n => n.Location.X + (n is CommentNodeViewModel c ? c.Width : 185.0));
        double maxY = members.Max(n => n.Location.Y + (n is CommentNodeViewModel c2 ? c2.Height : 96.0));

        const double padLeft = 24.0;
        const double padTop = 48.0;
        const double padRight = 24.0;
        const double padBottom = 24.0;

        var group = new GroupNodeViewModel(OnGroupCollapseChanged)
        {
            FlowId = ActiveFlowId,
            Location = new Point(minX - padLeft, minY - padTop),
            Width = Math.Max(320.0, (maxX - minX) + padLeft + padRight),
            Height = Math.Max(140.0, (maxY - minY) + padTop + padBottom)
        };

        foreach (var member in members)
        {
            member.GroupId = group.Id;
        }

        HookGroupNode(group);
        Nodes.Insert(0, group);
        SelectExclusive(group);
        group.BeginEditTitle();
        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Gỡ bỏ trực tiếp một Group Frame cụ thể nhưng giữ nguyên toàn bộ khối thành viên bên trong.
    /// </summary>
    /// <param name="group">Group Frame cần gỡ bỏ.</param>
    [RelayCommand]
    public void Ungroup(GroupNodeViewModel? group)
    {
        if (group == null || !Nodes.Contains(group))
            return;

        RecordSnapshot("Ungroup Node");
        foreach (var member in Nodes.Where(n => string.Equals(n.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)))
        {
            member.GroupId = null;
        }
        UnhookGroupNode(group);
        Nodes.Remove(group);
        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Gỡ bỏ các Group Frame đang chọn (hoặc Group chứa các khối đang chọn) nhưng giữ nguyên toàn bộ khối thành viên bên trong.
    /// </summary>
    [RelayCommand]
    public void UngroupSelectedNodes()
    {
        var targetGroupIds = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => g.IsSelected)
            .Select(g => g.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var node in Nodes.Where(n => n.IsSelected && !string.IsNullOrEmpty(n.GroupId)))
        {
            targetGroupIds.Add(node.GroupId!);
        }

        if (SelectedNode is GroupNodeViewModel selGroup)
        {
            targetGroupIds.Add(selGroup.Id);
        }
        else if (SelectedNode != null && !string.IsNullOrEmpty(SelectedNode.GroupId))
        {
            targetGroupIds.Add(SelectedNode.GroupId);
        }

        var selectedGroups = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => targetGroupIds.Contains(g.Id))
            .ToList();

        if (selectedGroups.Count == 0)
            return;

        RecordSnapshot("Ungroup Nodes");

        foreach (var group in selectedGroups)
        {
            foreach (var member in Nodes.Where(n => string.Equals(n.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)))
            {
                member.GroupId = null;
            }
            UnhookGroupNode(group);
            Nodes.Remove(group);
        }

        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Xóa hoàn toàn một Group Frame cùng toàn bộ khối thành viên và dây nối bên trong.
    /// </summary>
    /// <param name="group">Group Frame cần xóa.</param>
    [RelayCommand]
    public void DeleteGroupWithMembers(GroupNodeViewModel? group)
    {
        if (group == null || !Nodes.Contains(group))
            return;

        DeleteNodesAndGroupsWithMembers(new GraphNodeViewModel[] { group });
    }

    /// <summary>
    /// Xóa toàn bộ các Group Frame đang chọn cùng thành viên bên trong.
    /// </summary>
    [RelayCommand]
    public void DeleteSelectedGroupWithMembers()
    {
        var selectedGroups = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => g.IsSelected)
            .Cast<GraphNodeViewModel>()
            .ToList();

        if (selectedGroups.Count == 0 && SelectedNode is GroupNodeViewModel selGroup)
        {
            selectedGroups.Add(selGroup);
        }

        if (selectedGroups.Count == 0)
            return;

        DeleteNodesAndGroupsWithMembers(selectedGroups);
    }

    /// <summary>
    /// Xóa tập các khối/Group được chọn và toàn bộ thành viên thuộc các Group đó cùng dây nối liên quan (phục vụ Cut và DeleteGroupWithMembers).
    /// </summary>
    /// <param name="initialSelection">Danh sách khối/Group ban đầu.</param>
    internal void DeleteNodesAndGroupsWithMembers(IEnumerable<GraphNodeViewModel> initialSelection)
    {
        var nodesToDelete = initialSelection.Distinct().ToList();
        var groupIds = nodesToDelete
            .OfType<GroupNodeViewModel>()
            .Select(g => g.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (groupIds.Count > 0)
        {
            foreach (var node in Nodes)
            {
                if (node is not GroupNodeViewModel &&
                    !string.IsNullOrEmpty(node.GroupId) &&
                    groupIds.Contains(node.GroupId) &&
                    !nodesToDelete.Contains(node))
                {
                    nodesToDelete.Add(node);
                }
            }
        }

        if (nodesToDelete.Count == 0)
            return;

        RecordSnapshot("Delete Group With Members");

        var toRemoveConns = Connections
            .Where(c => nodesToDelete.Contains(c.Source.Node) || nodesToDelete.Contains(c.Target.Node))
            .ToList();

        foreach (var conn in toRemoveConns)
        {
            Connections.Remove(conn);
        }

        foreach (var conn in toRemoveConns)
        {
            if (!nodesToDelete.Contains(conn.Source.Node))
            {
                conn.Source.IsConnected = Connections.Any(c => c.Source == conn.Source || c.Target == conn.Source);
            }
            if (!nodesToDelete.Contains(conn.Target.Node))
            {
                conn.Target.IsConnected = Connections.Any(c => c.Source == conn.Target || c.Target == conn.Target);
            }
        }

        _isSyncingSelection = true;
        try
        {
            foreach (var node in nodesToDelete)
            {
                if (node is GroupNodeViewModel deletedGroup)
                {
                    UnhookGroupNode(deletedGroup);
                }
                node.PropertyChanged -= OnNodeSelectionPropertyChanged;
                node.IsSelected = false;
                SelectedNodes.Remove(node);
                Nodes.Remove(node);
            }

            SelectedNode = SelectedNodes.LastOrDefault() ?? Nodes.LastOrDefault();
        }
        finally
        {
            _isSyncingSelection = false;
        }

        RefreshCanvasVisibility();
        CompileAndSaveRules(true);
        OnPropertyChanged(nameof(HasSelection));
    }

    /// <summary>
    /// Tách các khối đang chọn ra khỏi Group cha hiện tại mà vẫn giữ nguyên Group Frame.
    /// </summary>
    [RelayCommand]
    public void RemoveSelectedFromGroup()
    {
        var targets = Nodes
            .Where(n => n.IsSelected && n is not GroupNodeViewModel && !string.IsNullOrEmpty(n.GroupId))
            .ToList();

        if (targets.Count == 0 && SelectedNode != null && SelectedNode is not GroupNodeViewModel && !string.IsNullOrEmpty(SelectedNode.GroupId))
        {
            targets.Add(SelectedNode);
        }

        if (targets.Count == 0)
            return;

        RecordSnapshot("Remove From Group");
        foreach (var node in targets)
        {
            node.GroupId = null;
        }
        RefreshCanvasVisibility();
    }

    /// <summary>
    /// Tự động mở rộng khung Group để ôm trọn toàn bộ khối thành viên bên trong sau khi dịch chuyển hoặc căn chỉnh.
    /// </summary>
    /// <param name="group">Group Frame cần tính lại kích thước bao.</param>
    public void FitGroupToMembers(GroupNodeViewModel? group)
    {
        if (group == null)
            return;

        var members = Nodes
            .Where(n => n is not GroupNodeViewModel && string.Equals(n.GroupId, group.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (members.Count == 0)
            return;

        double minX = members.Min(n => n.Location.X);
        double minY = members.Min(n => n.Location.Y);
        double maxX = members.Max(n => n.Location.X + (n is CommentNodeViewModel c ? c.Width : 185.0));
        double maxY = members.Max(n => n.Location.Y + (n is CommentNodeViewModel c2 ? c2.Height : 96.0));

        const double padLeft = 24.0;
        const double padTop = 48.0;
        const double padRight = 24.0;
        const double padBottom = 24.0;

        double reqLeft = Math.Min(group.Location.X, minX - padLeft);
        double reqTop = Math.Min(group.Location.Y, minY - padTop);
        double reqRight = Math.Max(group.Location.X + group.Width, maxX + padRight);
        double reqBottom = Math.Max(group.Location.Y + group.Height, maxY + padBottom);

        group.SuppressMemberMoveOnLocationChange = true;
        try
        {
            group.Location = new Point(reqLeft, reqTop);
            group.Width = Math.Max(320.0, reqRight - reqLeft);
            group.Height = Math.Max(140.0, reqBottom - reqTop);
            _groupLastLocations[group.Id] = group.Location;
        }
        finally
        {
            group.SuppressMemberMoveOnLocationChange = false;
        }
    }

    /// <summary>
    /// Đồng bộ quan hệ GroupId khi người dùng kéo thả các khối trên Canvas (tự gắn khi thả vào trong Group đang mở, tự tách khi kéo ra ngoài).
    /// </summary>
    /// <param name="movedNodes">Danh sách các khối vừa kết thúc kéo thả.</param>
    public void SyncMembershipForMovedNodes(IEnumerable<GraphNodeViewModel> movedNodes)
    {
        if (movedNodes == null)
            return;

        var activeGroups = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => !g.IsGhost && !g.IsCollapsed && string.Equals(g.FlowId, ActiveFlowId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool changed = false;
        foreach (var node in movedNodes)
        {
            if (node is GroupNodeViewModel || node.IsGhost)
                continue;

            double nodeW = node is CommentNodeViewModel c ? c.Width : 185.0;
            double nodeH = node is CommentNodeViewModel c2 ? c2.Height : 96.0;
            double centerX = node.Location.X + (nodeW * 0.5);
            double centerY = node.Location.Y + (nodeH * 0.5);

            var containingGroup = activeGroups.FirstOrDefault(g =>
                centerX >= g.Location.X &&
                centerX <= g.Location.X + g.Width &&
                centerY >= g.Location.Y &&
                centerY <= g.Location.Y + g.Height);

            string? targetGroupId = containingGroup?.Id;
            if (!string.Equals(node.GroupId, targetGroupId, StringComparison.OrdinalIgnoreCase))
            {
                node.GroupId = targetGroupId;
                changed = true;
            }
        }

        if (changed)
        {
            RefreshCanvasVisibility();
        }
    }

    private void OnGroupCollapseChanged(GroupNodeViewModel group)
    {
        RefreshCanvasVisibility();
    }

    private void HookGroupNode(GroupNodeViewModel group)
    {
        _groupLastLocations[group.Id] = group.Location;
        group.PropertyChanged -= OnGroupNodePropertyChanged;
        group.PropertyChanged += OnGroupNodePropertyChanged;
    }

    private void UnhookGroupNode(GroupNodeViewModel group)
    {
        _groupLastLocations.Remove(group.Id);
        group.PropertyChanged -= OnGroupNodePropertyChanged;
    }

    private void OnGroupNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not GroupNodeViewModel group || e.PropertyName != nameof(GraphNodeViewModel.Location))
            return;

        if (_isPropagatingGroupMove)
            return;

        if (!_groupLastLocations.TryGetValue(group.Id, out var prev))
        {
            _groupLastLocations[group.Id] = group.Location;
            return;
        }

        double dx = group.Location.X - prev.X;
        double dy = group.Location.Y - prev.Y;
        _groupLastLocations[group.Id] = group.Location;

        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01)
            return;

        if (group.SuppressMemberMoveOnLocationChange)
            return;

        _isPropagatingGroupMove = true;
        try
        {
            foreach (var member in Nodes)
            {
                if (member is not GroupNodeViewModel
                    && string.Equals(member.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)
                    && !member.IsSelected)
                {
                    member.Location = new Point(member.Location.X + dx, member.Location.Y + dy);
                }
            }
        }
        finally
        {
            _isPropagatingGroupMove = false;
        }
    }

    /// <summary>
    /// Đồng bộ trạng thái hiển thị của tất cả các khối và dây nối theo Flow Tab hiện hành và trạng thái Collapse của từng Group.
    /// </summary>
    public void RefreshCanvasVisibility()
    {
        EnsureDefaultFlow();
        string currentFlowId = ActiveFlowId;

        var collapsedGroupIds = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => g.IsCollapsed)
            .Select(g => g.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var memberCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var flowNodeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.FlowId))
            {
                node.FlowId = "flow_main";
            }

            if (node is not GroupNodeViewModel && !node.IsGhost)
            {
                flowNodeCounts[node.FlowId] = flowNodeCounts.TryGetValue(node.FlowId, out int fc) ? fc + 1 : 1;

                if (!string.IsNullOrEmpty(node.GroupId))
                {
                    memberCounts[node.GroupId] = memberCounts.TryGetValue(node.GroupId, out int mc) ? mc + 1 : 1;
                }
            }

            bool inActiveFlow = string.Equals(node.FlowId, currentFlowId, StringComparison.OrdinalIgnoreCase);
            bool hiddenByGroup = node is not GroupNodeViewModel
                                 && !string.IsNullOrEmpty(node.GroupId)
                                 && collapsedGroupIds.Contains(node.GroupId);

            node.IsVisibleOnCanvas = inActiveFlow && !hiddenByGroup;
        }

        foreach (var group in Nodes.OfType<GroupNodeViewModel>())
        {
            group.MemberCount = memberCounts.TryGetValue(group.Id, out int count) ? count : 0;
        }

        foreach (var flow in Flows)
        {
            flow.NodeCount = flowNodeCounts.TryGetValue(flow.Id, out int count) ? count : 0;
        }

        foreach (var conn in Connections)
        {
            bool srcVisible = conn.Source?.Node?.IsVisibleOnCanvas ?? false;
            bool tgtVisible = conn.Target?.Node?.IsVisibleOnCanvas ?? false;
            conn.IsVisibleOnCanvas = srcVisible && tgtVisible;
        }
    }

    /// <summary>
    /// Xuất toàn bộ danh sách Flow Tab và Group Frame để lưu xuống tệp dự án (.synx).
    /// </summary>
    /// <returns>Tuple gồm danh sách Flows, Groups và ActiveFlowId.</returns>
    public (List<ProjectFlowData> Flows, List<ProjectGroupData> Groups, string ActiveFlowId) ExportFlowsAndGroups()
    {
        EnsureDefaultFlow();

        var flowsData = Flows
            .Select((f, idx) => new ProjectFlowData
            {
                Id = f.Id,
                Name = f.Name,
                Order = idx,
                ViewportX = f.ViewportX,
                ViewportY = f.ViewportY,
                Zoom = f.Zoom
            })
            .ToList();

        var groupsData = Nodes
            .OfType<GroupNodeViewModel>()
            .Where(g => !g.IsGhost)
            .Select(g => new ProjectGroupData
            {
                Id = g.Id,
                FlowId = string.IsNullOrWhiteSpace(g.FlowId) ? "flow_main" : g.FlowId,
                Title = g.GroupTitle,
                Description = g.Description,
                LocationX = g.Location.X,
                LocationY = g.Location.Y,
                Width = g.Width,
                Height = g.Height,
                IsCollapsed = g.IsCollapsed,
                AccentKey = g.AccentKey
            })
            .ToList();

        return (flowsData, groupsData, ActiveFlowId);
    }

    /// <summary>
    /// Phục hồi danh sách Flow Tab và Group Frame từ tệp dự án (.synx).
    /// Tự động tương thích với các tệp cũ chưa có Flows/Groups.
    /// </summary>
    /// <param name="flowsData">Danh sách Flow Tab từ ProjectModel.</param>
    /// <param name="groupsData">Danh sách Group Frame từ ProjectModel.</param>
    /// <param name="activeFlowId">Định danh Flow Tab đang mở trước đó.</param>
    public void LoadFlowsAndGroups(
        IEnumerable<ProjectFlowData>? flowsData,
        IEnumerable<ProjectGroupData>? groupsData,
        string? activeFlowId = null)
    {
        foreach (var oldGroup in Nodes.OfType<GroupNodeViewModel>().ToList())
        {
            UnhookGroupNode(oldGroup);
            Nodes.Remove(oldGroup);
        }

        Flows.Clear();

        if (flowsData != null)
        {
            foreach (var pf in flowsData.OrderBy(f => f.Order))
            {
                if (string.IsNullOrWhiteSpace(pf.Id)) continue;
                Flows.Add(new FlowTabViewModel
                {
                    Id = pf.Id,
                    Name = string.IsNullOrWhiteSpace(pf.Name) ? LocalizationService.Tr("DefaultFlowName") : pf.Name,
                    Order = pf.Order,
                    ViewportX = pf.ViewportX,
                    ViewportY = pf.ViewportY,
                    Zoom = pf.Zoom > 0 ? pf.Zoom : 1.0
                });
            }
        }

        EnsureDefaultFlow();

        if (groupsData != null)
        {
            foreach (var pg in groupsData)
            {
                var group = new GroupNodeViewModel(OnGroupCollapseChanged)
                {
                    Id = string.IsNullOrWhiteSpace(pg.Id) ? Guid.NewGuid().ToString() : pg.Id,
                    FlowId = string.IsNullOrWhiteSpace(pg.FlowId) ? "flow_main" : pg.FlowId,
                    GroupTitle = string.IsNullOrWhiteSpace(pg.Title) ? LocalizationService.Tr("DefaultGroupTitle") : pg.Title,
                    Description = pg.Description ?? string.Empty,
                    Location = new Point(pg.LocationX, pg.LocationY),
                    Width = pg.Width > 100 ? pg.Width : 420,
                    Height = pg.Height > 60 ? pg.Height : 220,
                    IsCollapsed = pg.IsCollapsed,
                    AccentKey = string.IsNullOrWhiteSpace(pg.AccentKey) ? "PrimaryBrush" : pg.AccentKey
                };
                HookGroupNode(group);
                Nodes.Insert(0, group);
            }
        }

        var targetFlow = !string.IsNullOrWhiteSpace(activeFlowId)
            ? Flows.FirstOrDefault(f => string.Equals(f.Id, activeFlowId, StringComparison.OrdinalIgnoreCase))
            : null;

        ActiveFlow = targetFlow ?? Flows[0];
        RefreshCanvasVisibility();
    }
}
