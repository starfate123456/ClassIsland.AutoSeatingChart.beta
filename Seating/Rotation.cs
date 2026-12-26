namespace AutoSeatingChart.Seating;

public sealed record RotationSchedule(Guid Id, DateOnly Start, int IntervalWeeks, int Seed,
    int Rows, int Cols, HashSet<SeatId> Blocked, List<SeatingPlan> Periods, List<Guid>? NextPairing = null, List<SeatAssignment>? Pins = null)
{
    public const int MaxPeriods = 52;
    public DateOnly DateAt(int index) => Start.AddDays(index * IntervalWeeks * 7);
    public int IndexAt(DateOnly day) => day < Start ? -1 : (day.DayNumber - Start.DayNumber) / (7 * IntervalWeeks);
    public bool Matches(Classroom data) => data.Rows == Rows && data.Cols == Cols &&
        Blocked.SetEquals(data.UnavailableSeats) && data.FixedSeats.ToHashSet().SetEquals(Pins ?? []) && data.Students.Select(s => s.Id).ToHashSet()
            .SetEquals(Periods[0].Assignments.Select(a => a.StudentId));

    public bool CanContinue(Classroom room, DateOnly start) => NextPairing != null && Matches(room) &&
        start >= DateAt(Periods.Count) && room.Rotation?.Applied == Periods.Count - 1;

    public bool IsValid()
    {
        if (Id == Guid.Empty || Periods == null || Periods.Count is < 1 or > MaxPeriods ||
            IntervalWeeks is not (1 or 2) || Rows is < 1 or > Classroom.MaxDimension ||
            Cols is < 1 or > Classroom.MaxDimension || Blocked == null || Blocked.Any(s => !Inside(s)) ||
            Start.DayNumber > DateOnly.MaxValue.DayNumber - Periods.Count * IntervalWeeks * 7) return false;
        if (Pins != null && (Pins.Any(p => p == null) || Pins.Distinct().Count() != Pins.Count)) return false;
        var planIds = new HashSet<Guid>();
        HashSet<Guid>? people = null;
        foreach (var p in Periods)
        {
            if (p == null || p.Id == Guid.Empty || !planIds.Add(p.Id) || p.Kind != "auto" || p.Strategy != "rotation" ||
                string.IsNullOrWhiteSpace(p.Name) || p.CreatedAt == default || p.Assignments == null || p.Assignments.Count == 0 ||
                p.Assignments.Any(a => a == null || !Inside(a.Seat) || Blocked.Contains(a.Seat) || a.StudentId == Guid.Empty) ||
                p.Assignments.Select(a => a.Seat).Distinct().Count() != p.Assignments.Count) return false;
            if (Pins != null && !Pins.All(p.Assignments.Contains)) return false;
            people ??= p.Assignments.Select(a => a.StudentId).ToHashSet();
            if (people.Count != p.Assignments.Count || !people.SetEquals(p.Assignments.Select(a => a.StudentId))) return false;
        }
        return NextPairing == null || (NextPairing.Count == people!.Count && people.SetEquals(NextPairing));
    }

    private bool Inside(SeatId s) => s.Row >= 0 && s.Col >= 0 && s.Row < Rows && s.Col < Cols;
}

public sealed record RotationState(RotationSchedule Schedule, int Applied = -1, int? Pending = null,
    int? Announced = null, int? LockedPeriod = null, DateOnly? LastRotationAt = null, bool Paused = false)
{
    public bool IsValid(Classroom data) =>
        Schedule != null && Schedule.IsValid() && (Paused || Schedule.Matches(data)) &&
        Applied >= -1 && Applied < Schedule.Periods.Count &&
        (Pending == null || (Pending >= 0 && Pending == Applied && Pending != Announced)) &&
        (Announced == null || (Announced >= 0 && Announced <= Applied)) &&
        (LockedPeriod == null || (LockedPeriod >= 0 && LockedPeriod == Applied));

    public string Describe(Classroom data, DateOnly day)
    {
        if (!Schedule.Matches(data)) return "名单、布局或固定座位已变化，轮换已暂停，请重新生成计划。";
        if (Paused) return "自动轮换已暂停";
        if (Applied < 0) return $"将于 {Schedule.Start:yyyy-MM-dd} 启用第 1 期";
        string status = $"第 {Applied + 1} / {Schedule.Periods.Count} 期";
        if (Schedule.IndexAt(day) >= Schedule.Periods.Count) return status + " · 计划已结束，保留末期，等待新计划";
        if (LockedPeriod == Applied) status += " · 本期已调整";
        if (Pending == Applied) status += " · 待公布";
        return status + (Applied + 1 < Schedule.Periods.Count
            ? $" · 下期 {Schedule.DateAt(Applied + 1):MM-dd}" : " · 最后一期，到期后保留");
    }
}

public sealed record PlanBackup(DateTimeOffset SavedAt, SeatingPlan Plan);

public static class RotationClock
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public static Classroom Advance(Classroom data, DateOnly day)
    {
        if (data.Rotation is not { Paused: false } state) return data;
        var schedule = state.Schedule;
        int index = Math.Min(schedule.IndexAt(day), schedule.Periods.Count - 1);
        // 不倒放，也不重新套用本期的模板，保护已经落盘的手动调整。
        if (index <= state.Applied) return data;
        if (!schedule.Matches(data)) return data with { Rotation = state with { Paused = true, Pending = null } };
        var backups = data.Backups.ToList();
        if (data.CurrentPlan != null) backups.Add(new PlanBackup(DateTimeOffset.Now, data.CurrentPlan));
        var changed = data with
        {
            CurrentPlan = schedule.Periods[index],
            Backups = backups.TakeLast(10).ToList(),
            Rotation = state with { Applied = index, Pending = index, LastRotationAt = day, LockedPeriod = null }
        };
        return changed.RecordAppliedPlan(data);
    }

    public static bool CanRestore(Classroom data)
    {
        if (data.Backups.LastOrDefault() is not { } backup) return false;
        return (data with { CurrentPlan = backup.Plan }).Validate() == null;
    }
}

public sealed record Fairness(Guid StudentId, int Partners, int Alone, int Rows, int Cols, int Places,
    int Front, int Back, int Left, int Right, int SameRow)
{
    public static List<Fairness> Measure(RotationSchedule plan)
    {
        var weeks = plan.Periods.Select(p => p.Assignments.ToDictionary(a => a.Seat, a => a.StudentId)).ToArray();
        var byStudent = plan.Periods.Select(p => p.Assignments.ToDictionary(a => a.StudentId, a => a.Seat)).ToArray();
        var results = new List<Fairness>();
        foreach (var id in byStudent[0].Keys)
        {
            var partners = new HashSet<Guid>();
            var seats = new HashSet<SeatId>();
            int alone = 0, front = 0, back = 0, left = 0, right = 0, sameRow = 0, last = -1;
            for (int w = 0; w < weeks.Length; w++)
            {
                var seat = byStudent[w][id];
                if (weeks[w].TryGetValue(new SeatId(seat.Row, seat.Col ^ 1), out var neighbor)) partners.Add(neighbor);
                else alone++;
                seats.Add(seat);
                if (last == seat.Row) sameRow++;
                last = seat.Row;
                if (2 * seat.Row < plan.Rows - 1) front++;
                if (2 * seat.Row > plan.Rows - 1) back++;
                if (2 * seat.Col < plan.Cols - 1) left++;
                if (2 * seat.Col > plan.Cols - 1) right++;
            }
            results.Add(new Fairness(id, partners.Count, alone, seats.Select(s => s.Row).Distinct().Count(),
                seats.Select(s => s.Col).Distinct().Count(), seats.Count, front, back, left, right, sameRow));
        }
        return results;
    }
}
