namespace SimplePLC.Application.Logic.Compilation;

/// <summary>
/// Đồ thị phụ thuộc dữ liệu giữa các Candidate Rules (Write -> Read và Read-Before-Write) phục vụ sắp xếp Topo và phát hiện chu trình.
/// </summary>
public sealed class RuleDependencyGraph
{
    public const string ErrCircularDependency = "SPLC-COMP-DEP-001";

    public IReadOnlyList<RuleAccessInfo> Rules { get; }
    public Dictionary<int, HashSet<int>> Adjacency { get; } = new();
    public int[] InDegrees { get; }

    public RuleDependencyGraph(IReadOnlyList<RuleAccessInfo> rules)
    {
        Rules = rules;
        InDegrees = new int[rules.Count];

        for (int i = 0; i < rules.Count; i++)
        {
            Adjacency[i] = new HashSet<int>();
        }

        BuildEdges();
    }

    private void BuildEdges()
    {
        // Xây dựng bảng tra cứu: Tag -> Danh sách Rule index ghi vào Tag đó
        var writersByTag = new Dictionary<ushort, List<int>>();
        for (int i = 0; i < Rules.Count; i++)
        {
            foreach (var writeTag in Rules[i].Writes)
            {
                if (!writersByTag.TryGetValue(writeTag, out var list))
                {
                    list = new List<int>();
                    writersByTag[writeTag] = list;
                }
                list.Add(i);
            }
        }

        // Với mỗi Rule B (consumer), tìm tất cả Rule A (producer) ghi vào Tag mà B đọc
        for (int b = 0; b < Rules.Count; b++)
        {
            var consumer = Rules[b];
            foreach (var readTag in consumer.ProducerDependencyReads)
            {
                if (writersByTag.TryGetValue(readTag, out var producers))
                {
                    foreach (var a in producers)
                    {
                        // Không tạo self-loop (Rule tự đọc/ghi chính nó không tạo edge phụ thuộc bên ngoài)
                        if (a != b)
                        {
                            var prodRule = Rules[a];
                            var consRule = Rules[b];

                            // Nếu producer (a) là rule tự reset chính tag đang kích hoạt về 0 (vd: VFLAG0 -> Set VFLAG0 = 0),
                            // không coi (a) là producer của (b) (vd: VFLAG0 -> Set DO0 = 1) để tránh (a) xóa mất điều kiện của (b).
                            bool sameMacro = prodRule.Origin != null && consRule.Origin != null &&
                                             prodRule.Origin.MacroInstanceId == consRule.Origin.MacroInstanceId;
                            if (!sameMacro &&
                                prodRule.TriggerReads.Contains(readTag) &&
                                prodRule.Action.Type == Domain.Enums.ActionKind.SetTag &&
                                prodRule.Action.Parameter == 0 &&
                                consRule.TriggerReads.Contains(readTag) &&
                                !consRule.Writes.Contains(readTag))
                            {
                                continue;
                            }

                            if (sameMacro)
                            {
                                if (prodRule.Origin!.ExpansionIndex >= consRule.Origin!.ExpansionIndex)
                                {
                                    continue;
                                }
                            }

                            if (Adjacency[a].Add(b))
                            {
                                InDegrees[b]++;
                            }
                        }
                    }
                }
            }
        }

        // Read-Before-Write (Anti-dependency) cho các rule độc lập dùng chung tag kích hoạt:
        // Nếu rule A đọc tag T (Trigger/Guard) mà không ghi T, và rule B ghi vào T (ví dụ self-reset VFLAG0 = 0),
        // ưu tiên A chạy trước B để A không bị mất điều kiện kích trong cùng chu kỳ quét (chỉ thêm nếu không gây chu trình).
        for (int a = 0; a < Rules.Count; a++)
        {
            var reader = Rules[a];
            foreach (var readTag in reader.TriggerReads.Concat(reader.GuardReads))
            {
                if (reader.Writes.Contains(readTag)) continue;
                if (!writersByTag.TryGetValue(readTag, out var writers)) continue;

                foreach (var b in writers)
                {
                    if (a == b || Adjacency[a].Contains(b)) continue;

                    var writer = Rules[b];
                    if (reader.Origin != null && writer.Origin != null &&
                        reader.Origin.MacroInstanceId == writer.Origin.MacroInstanceId)
                    {
                        continue;
                    }

                    if (!CanReach(b, a) && Adjacency[a].Add(b))
                    {
                        InDegrees[b]++;
                    }
                }
            }
        }
    }

    private bool CanReach(int start, int target)
    {
        var visited = new HashSet<int>();
        var stack = new Stack<int>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            int curr = stack.Pop();
            if (curr == target) return true;
            if (!visited.Add(curr)) continue;
            foreach (var next in Adjacency[curr])
            {
                if (!visited.Contains(next))
                    stack.Push(next);
            }
        }
        return false;
    }

    /// <summary>
    /// Phát hiện chu trình phụ thuộc dữ liệu vòng tròn (Data Dependency Cycle).
    /// </summary>
    public CompileDiagnostic? DetectCycle()
    {
        var tempInDegrees = (int[])InDegrees.Clone();
        var queue = new Queue<int>();

        for (int i = 0; i < Rules.Count; i++)
        {
            if (tempInDegrees[i] == 0)
            {
                queue.Enqueue(i);
            }
        }

        int visitedCount = 0;
        var visited = new bool[Rules.Count];

        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            visited[u] = true;
            visitedCount++;

            foreach (var v in Adjacency[u])
            {
                tempInDegrees[v]--;
                if (tempInDegrees[v] == 0)
                {
                    queue.Enqueue(v);
                }
            }
        }

        if (visitedCount < Rules.Count)
        {
            // Các node còn lại không thể giảm bậc vào = các node nằm trong chu trình
            var cycleRuleNodes = new List<string>();
            for (int i = 0; i < Rules.Count; i++)
            {
                if (!visited[i])
                {
                    cycleRuleNodes.Add(Rules[i].ActionNodeId);
                }
            }

            return new CompileDiagnostic(
                ErrCircularDependency,
                DiagnosticSeverity.Error,
                "Phát hiện chu trình phụ thuộc dữ liệu vòng tròn giữa các quy tắc logic (Circular rule dependency).",
                NodeId: cycleRuleNodes.FirstOrDefault(),
                RelatedNodeIds: cycleRuleNodes);
        }

        return null;
    }
}
