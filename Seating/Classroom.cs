using System.Text.Json.Serialization;

namespace AutoSeatingChart.Seating;

public sealed record Student(Guid Id, string Name, string? Number, Guid? GroupId = null);

// 与列数无关的坐标，避免改变列数时让已有的不可用座位串行。
public readonly record struct SeatId(int Row, int Col);

public sealed record SeatAssignment(SeatId Seat, Guid StudentId);

public sealed record SeatingPlan(Guid Id, string Name, DateTimeOffset CreatedAt, string Kind,
    List<SeatAssignment> Assignments, string? Strategy = null);

public sealed record Round(Guid Id, DateTimeOffset Date, Guid PlanId);

public sealed record Classroom
{
    public int SchemaVersion { get; init; } = 5;
    public string Scope { get; init; } = "default";
    public int Rows { get; init; } = 6;
    public int Cols { get; init; } = 8;
    public int PanelPercent { get; init; } = 96;
    public HashSet<SeatId> UnavailableSeats { get; init; } = [];
    public List<Student> Students { get; init; } = [];
    public List<ClassGroup> Groups { get; init; } = [];
    public List<SeatZone> Zones { get; init; } = [];
    public SeatingPlan? CurrentPlan { get; init; }
    public List<Round> Rounds { get; init; } = [];
    public Dictionary<Guid, List<SeatId>> RecentSeats { get; init; } = [];

    public RotationState? Rotation { get; init; }
    public List<PlanBackup> Backups { get; init; } = [];

    public List<SeatAssignment> FixedSeats { get; init; } = [];
    public List<SeatingPlan> SavedPlans { get; init; } = [];
    public bool IsFixed(SeatId pos) => FixedSeats.Any(p => p.Seat == pos);
    public bool RespectsFixed(SeatingPlan plan) => FixedSeats.All(plan.Assignments.Contains);

    internal static bool ValidArchive(SeatingPlan plan) =>
        plan != null && plan.Id != Guid.Empty && !string.IsNullOrWhiteSpace(plan.Name) &&
        plan.CreatedAt != default && plan.Kind is "snapshot" or "auto" or "manual" &&
        plan.Assignments is {Count: > 0 and <= MaxDimension * MaxDimension} entries &&
        entries.All(a => a != null && a.StudentId != Guid.Empty && a.Seat.Row is >= 0 and < MaxDimension &&
                        a.Seat.Col is >= 0 and < MaxDimension) &&
        entries.Select(a => a.StudentId).Distinct().Count() == entries.Count &&
        entries.Select(a => a.Seat).Distinct().Count() == entries.Count;
    
    public const int MaxDimension = 12;
    public const int MinPercent = 70;
    public const int MaxPercent = 98;

    [JsonIgnore] public int Capacity => Rows * Cols - UnavailableSeats.Count;
    public bool Contains(SeatId seat) =>
        seat.Row >= 0 && seat.Row < Rows && seat.Col >= 0 && seat.Col < Cols;

    public string? Validate()
    {
        if (SchemaVersion != 5 || Scope != "default") return "这份配置的版本或班级范围不受支持。";
        if (Rounds == null || Rounds.Count > 5 || Rounds.Any(r => r == null || r.PlanId == Guid.Empty) ||
            RecentSeats == null || RecentSeats.Any(p => p.Value == null || p.Value.Count > 5))
            return "座位历史记录格式有误。";
        if (Rows is < 1 or > MaxDimension || Cols is < 1 or > MaxDimension)
            return "行列数应在 1 到 12 之间。";
        if (PanelPercent is < MinPercent or > MaxPercent) return "面板大小应在 70% 到 98% 之间。";
        if (UnavailableSeats is null || UnavailableSeats.Any(s => !Contains(s))) return "不可用位置超出教室。";
        if (Students is null || Students.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name) || s.Id == Guid.Empty ||
                (s.Number != null && string.IsNullOrWhiteSpace(s.Number))))
            return "学生记录不完整。";
        var studentIds = Students.Select(s => s.Id).ToHashSet();
        if (studentIds.Count != Students.Count) return "学生编号冲突。";
        if (Students.Where(s => !string.IsNullOrWhiteSpace(s.Number)).GroupBy(s => s.Number).Any(g => g.Count() > 1))
            return "学号重复，请检查名单。";
        if (Students.Count > Capacity)
            return $"名单有 {Students.Count} 人，只有 {Capacity} 个可用座位，还差 {Students.Count - Capacity} 个。请增加排数或恢复座位。";
        if (FixedSeats == null || FixedSeats.Any(a => a == null || !Contains(a.Seat) || UnavailableSeats.Contains(a.Seat)
            || !studentIds.Contains(a.StudentId)) || FixedSeats.Select(a=>a.Seat).Distinct().Count()!=FixedSeats.Count ||
            FixedSeats.Select(a=>a.StudentId).Distinct().Count()!=FixedSeats.Count)
            return "固定座位与名单或布局冲突，请先在原班级解除相关固定。";
        if (SavedPlans == null || SavedPlans.Any(p => !ValidArchive(p)) ||
            SavedPlans.Select(p => p.Id).Distinct().Count()!=SavedPlans.Count ||
            SavedPlans.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=SavedPlans.Count)
            return "收藏的座位方案有损坏或重名。";
        if (Grouping.Validate(this) is { } groupError) return groupError;
        if (Rotation != null && !Rotation.IsValid(this)) return "多周计划与当前班级不兼容，请重新核对。";
        if (Backups == null || Backups.Count > 10 || Backups.Any(b => b == null || !ValidArchive(b.Plan)))
            return "轮换前的备份记录有误。";
        if (CurrentPlan is { } plan)
        {
            var assignments = plan.Assignments;
            if (plan.Id == Guid.Empty || plan.CreatedAt == default || string.IsNullOrWhiteSpace(plan.Name) ||
                plan.Kind is not ("snapshot" or "auto" or "manual") || assignments == null || assignments.Count != Students.Count ||
                assignments.Any(a => a == null || !Contains(a.Seat) || UnavailableSeats.Contains(a.Seat)) ||
                assignments.Select(a => a.Seat).Distinct().Count() != Students.Count ||
                !studentIds.SetEquals(assignments.Select(a => a.StudentId)))
                return "座位方案与学生或教室不匹配，请核对。";
            if (!RespectsFixed(plan)) return "座位方案与固定座位冲突。";
        }
        return null;
    }

    public string ExportRoster() => string.Join(Environment.NewLine, Students.Select(s =>
        s.Number is null ? s.Name : $"{s.Name}\t{s.Number}"));

    public List<Student> ParseRoster(string text)
    {
        var numbered = Students.Where(s => s.Number != null).ToDictionary(s => s.Number!);
        var unnamed = Students.Where(s => s.Number == null).GroupBy(s => s.Name)
            .ToDictionary(g => g.Key, g => new Queue<Student>(g));
        var students = new List<Student>();
        var numbers = new HashSet<string>();
        using var reader = new StringReader(text);
        int line = 0;
        while (reader.ReadLine() is { } row)
        {
            line++;
            if (string.IsNullOrWhiteSpace(row)) continue;
            var fields = row.Split(['\t', ',', '，'], StringSplitOptions.TrimEntries);
            if (fields.Length > 2 || fields[0].Length == 0)
                throw new FormatException($"第 {line} 行需要姓名，可在逗号后填学号。");
            string name = fields[0];
            string? number = fields.Length == 2 && fields[1].Length > 0 ? fields[1] : null;
            if (number != null && !numbers.Add(number))
                throw new FormatException($"第 {line} 行学号重复，请检查。");
            Student? previous = null;
            if (number != null) numbered.TryGetValue(number, out previous);
            if (previous == null && unnamed.TryGetValue(name, out var names)) names.TryDequeue(out previous);
            students.Add(new Student(previous?.Id ?? Guid.NewGuid(), name, number, previous?.GroupId));
        }
        return students;
    }

    // 仅在初次录入或分配实际变化时创建快照。显示和重启不改变方案。
    internal Classroom WithInitialPlan(SeatingPlan? previous = null)
    {
        if (CurrentPlan != null || Students.Count == 0) return this;
        var seats = InitialSeats().Select(kv => new SeatAssignment(kv.Key, kv.Value.Id)).ToList();
        var plan = previous != null && previous.Assignments.SequenceEqual(seats)
            ? previous : new SeatingPlan(Guid.NewGuid(), "名单顺序", DateTimeOffset.Now, "snapshot", seats);
        return this with { CurrentPlan = plan };
    }

    public Dictionary<SeatId, Student> DisplaySeats()
    {
        if (CurrentPlan == null) return InitialSeats();
        var lookup = Students.ToDictionary(s => s.Id);
        return CurrentPlan.Assignments.ToDictionary(a => a.Seat, a => lookup[a.StudentId]);
    }

    // 仅改变显示大小或更正带学号学生的姓名时，不能把已调整的座次冲回名单顺序。
    public Classroom KeepCompatiblePlan(Classroom original)
    {
        if (original.CurrentPlan == null || !RespectsFixed(original.CurrentPlan) || !Students.Select(s => s.Id).SequenceEqual(original.Students.Select(s => s.Id)) ||
            Rows != original.Rows || Cols != original.Cols || !UnavailableSeats.SetEquals(original.UnavailableSeats))
            return this;
        return this with { CurrentPlan = original.CurrentPlan };
    }

    internal Classroom RecordAppliedPlan(Classroom previous)
    {
        var rounds = previous.Rounds.ToList();
        if (CurrentPlan is { Kind: "auto" } plan && previous.CurrentPlan?.Id != plan.Id)
            rounds.Add(new Round(Guid.NewGuid(), DateTimeOffset.Now, plan.Id));
        var recent = new Dictionary<Guid, List<SeatId>>();
        foreach (var a in CurrentPlan?.Assignments ?? [])
        {
            var seats = previous.RecentSeats.TryGetValue(a.StudentId, out var history)
                ? history.ToList() : new List<SeatId>();
            if (seats.Count == 0 || seats[^1] != a.Seat) seats.Add(a.Seat);
            recent[a.StudentId] = seats.TakeLast(5).ToList();
        }
        return this with { Rounds = rounds.TakeLast(5).ToList(), RecentSeats = recent };
    }

    public Dictionary<SeatId, Student> InitialSeats()
    {
        var pinned = FixedSeats.ToDictionary(a => a.StudentId, a => a.Seat);
        var result = Students.Where(s => pinned.ContainsKey(s.Id)).ToDictionary(s => pinned[s.Id]);
        var free = Students.Where(s => !pinned.ContainsKey(s.Id)).ToArray();
        int next = 0;
        for (int r = 0; r < Rows && next < free.Length; r++)
        {
            var available = Enumerable.Range(0, Cols).Select(c => new SeatId(r, c))
                .Where(s => !UnavailableSeats.Contains(s) && !result.ContainsKey(s)).ToArray();
            int count = Math.Min(free.Length - next, available.Length);
            // 到中心距离相同时左边优先，然后从左到右依次填写。
            foreach (var seat in available.OrderBy(s => Math.Abs(2 * s.Col - (Cols - 1)))
                         .Take(count).OrderBy(s => s.Col))
                result.Add(seat, free[next++]);
        }
        return result;
    }
}
