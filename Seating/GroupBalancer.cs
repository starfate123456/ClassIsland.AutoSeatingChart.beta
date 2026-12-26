namespace AutoSeatingChart.Seating;

public sealed record OutsideSeat(Student Student, ClassGroup Group, SeatId Seat);

public static class GroupBalancer
{
    /// <summary>所有组先保留自己的座位。完成第一遍前，任何组不能占用其他组的座位。</summary>
    public static List<SeatAssignment> Generate(Classroom data, Random random)
    {
        if (data.Validate() is { } error) throw new ArgumentException(error);
        if (data.Groups.Count == 0 || !data.Students.Any(s => s.GroupId != null))
            throw new ArgumentException("请先给学生分组，或使用「按名单均分」。");
        var zones = data.Zones.ToDictionary(z => z.Id);
        var movable = data.Students.Where(s=>data.FixedSeats.All(a=>a.StudentId!=s.Id)).ToArray();
        var free = (from row in Enumerable.Range(0, data.Rows)
                    from col in Enumerable.Range(0, data.Cols)
                    let seat = new SeatId(row, col)
                    where !data.UnavailableSeats.Contains(seat) && !data.IsFixed(seat)
                    orderby row, Math.Abs(2 * col - (data.Cols - 1)), col
                    select seat).ToList();
        var result = new List<SeatAssignment>(data.FixedSeats);
        var overflow = new List<(Guid Student, SeatZone Zone)>();
        void Place(Guid student, SeatId seat)
        {
            if (!free.Remove(seat)) throw new InvalidOperationException("检测到重复占座。");
            result.Add(new SeatAssignment(seat, student));
        }
        foreach (var group in data.Groups)
        {
            var zone = zones[group.ZoneId];
            var members = movable.Where(s => s.GroupId == group.Id).Select(s => s.Id).ToArray();
            random.Shuffle(members);
            var own = free.Where(s => zone.Contains(s.Col)).Take(members.Length).ToList();
            for (int i = 0; i < own.Count; i++) Place(members[i], own[i]);
            for (int i = own.Count; i < members.Length; i++) overflow.Add((members[i], zone));
        }
        var pending = overflow.ToArray();
        random.Shuffle(pending);
        foreach (var (id, zone) in pending)
            Place(id, free.MinBy(s => zone.Distance(s.Col)));
        var others = movable.Where(s => s.GroupId == null).Select(s => s.Id).ToArray();
        random.Shuffle(others);
        foreach (var id in others) Place(id, free[0]);
        return result;
    }

    public static List<OutsideSeat> Outside(Classroom data)
    {
        if (data.Groups.Count == 0) return [];
        var zones = data.Zones.ToDictionary(z => z.Id);
        var groups = data.Groups.ToDictionary(g => g.Id);
        var result = new List<OutsideSeat>();
        foreach (var (seat, student) in data.DisplaySeats().OrderBy(kv => kv.Key.Row).ThenBy(kv => kv.Key.Col))
        {
            if (student.GroupId is not { } id) continue;
            var group = groups[id];
            if (!zones[group.ZoneId].Contains(seat.Col)) result.Add(new OutsideSeat(student, group, seat));
        }
        return result;
    }
}
