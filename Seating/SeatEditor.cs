namespace AutoSeatingChart.Seating;

/// <summary>只处理本次预览，提交前不接触存储和历史。</summary>
public sealed class SeatEditor
{
    private readonly Stack<Classroom> _undo = new();
    public Classroom Draft { get; private set; }
    public SeatId? Selected { get; private set; }
    public bool CanUndo => _undo.Count > 0;

    public SeatEditor(Classroom classroom)
    {
        if (classroom.Validate() is { } problem) throw new ArgumentException(problem);
        Draft = classroom.WithInitialPlan();
    }

    public void Shuffle(Random? random = null)
    {
        Selected = null;
        if (Draft.Students.Count - Draft.FixedSeats.Count < 2) return;
        random ??= Random.Shared;
        var students = Draft.Students.Where(s=>Draft.FixedSeats.All(a=>a.StudentId!=s.Id)).Select(s => s.Id).ToArray();
        var positions = Draft.InitialSeats().Keys.Where(p=>!Draft.IsFixed(p)).ToArray();
        var before = Draft.DisplaySeats();
        do
        {
            random.Shuffle(students);
        }
        while (positions.Select((p, i) => before.TryGetValue(p, out var s) && s.Id == students[i]).All(same => same));
        Apply("auto", "随机排座", [.. Draft.FixedSeats, .. positions.Select((p, i) => new SeatAssignment(p, students[i]))]);
    }

    public void ChangeGroups(Classroom grouped, bool arrange, Random? random = null)
    {
        if (grouped.Validate() is { } issue) throw new ArgumentException(issue);
        if (!Draft.Students.Select(s => s.Id).SequenceEqual(grouped.Students.Select(s => s.Id)) ||
            Draft.Rows != grouped.Rows || Draft.Cols != grouped.Cols ||
            !Draft.UnavailableSeats.SetEquals(grouped.UnavailableSeats))
            throw new ArgumentException("名单或教室已变，请重新打开分组设置。");
        var next = Draft with { Students = grouped.Students, Groups = grouped.Groups, Zones = grouped.Zones };
        if (arrange)
        {
            var assignments = GroupBalancer.Generate(next, random ?? Random.Shared);
            next = next with
            {
                CurrentPlan = new SeatingPlan(Guid.NewGuid(), "小组均衡", DateTimeOffset.Now, "auto", assignments, "groupBalanced")
            };
        }
        CommitPreview(next);
    }

    public void CancelSelection() => Selected = null;

    public string ToggleFixed(SeatId seat)
    {
        if (!Draft.DisplaySeats().TryGetValue(seat, out var student)) return "请先把学生调到这个座位，再进行固定。";
        var pins = Draft.FixedSeats.ToList();
        var entry = new SeatAssignment(seat, student.Id);
        bool removed = pins.Remove(entry);
        if (!removed) pins.Add(entry);
        CommitPreview(Draft with { FixedSeats = pins, Rotation = null });
        return (removed ? "已解除 " : "已固定 ") + student.Name + " 的座位。修改固定规则后需重排多周计划。";
    }

    public string Tap(SeatId seat)
    {
        if (!Draft.Contains(seat) || Draft.UnavailableSeats.Contains(seat)) return "此处不可用。";
        if (Draft.IsFixed(seat)) return "此座位已固定，请先解除固定。";
        var seats = Draft.DisplaySeats();
        if (Selected is not { } first)
        {
            if (!seats.TryGetValue(seat, out var person)) return "请先点选一名学生。";
            Selected = seat;
            return $"已选 {person.Name}，再点另一名学生或空位。";
        }
        Selected = null;
        if (seat == first) return "已取消选择。";
        var student = seats[first];
        var swapping = seats.TryGetValue(seat, out var other);
        if (other != null) seats[first] = other;
        else seats.Remove(first);
        seats[seat] = student;
        Apply("manual", "手动调座", seats.Select(pair => new SeatAssignment(pair.Key, pair.Value.Id)).ToList());
        return swapping ? "已交换座位，保存后生效。" : "已移到空位，保存后生效。";
    }

    private void Apply(string kind, string name, List<SeatAssignment> assignments)
    {
        string? strategy = kind == "manual" ? Draft.CurrentPlan?.Strategy : "random";
        var plan = new SeatingPlan(Guid.NewGuid(), name, DateTimeOffset.Now, kind, assignments, strategy);
        CommitPreview(Draft with { CurrentPlan = plan });
    }

    private void CommitPreview(Classroom next)
    {
        if (next.Validate() is { } error) throw new InvalidOperationException(error);
        Selected = null;
        _undo.Push(Draft);
        Draft = next;
    }

    public void Undo()
    {
        Selected = null;
        if (_undo.TryPop(out var previous)) Draft = previous;
    }
}
