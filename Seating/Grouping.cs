namespace AutoSeatingChart.Seating;

public sealed record ClassGroup(Guid Id, string Name, string Color, Guid ZoneId, int Number);

public sealed record SeatZone(Guid Id, int ColStart, int ColEnd)
{
    public bool Contains(int col) => col >= ColStart && col <= ColEnd;
    public int Distance(int col) => Math.Abs(col - Math.Clamp(col, ColStart, ColEnd));
    public string Describe() => ColStart == ColEnd ? $"第 {ColStart + 1} 列" : $"第 {ColStart + 1}–{ColEnd + 1} 列";
}

/// <summary>分组编辑副本。增删一个组不会删除学生，也不会移动现有座位。</summary>
public sealed class Grouping
{
    private static readonly string[] Palette =
    [
        "#3378D0", "#16856C", "#AC651C", "#8856BE", "#C14874", "#147D94",
        "#6767C6", "#698031", "#B25237", "#805948", "#446E97", "#8E548B"
    ];

    private readonly Classroom _source;
    private readonly List<ClassGroup> _groups;
    private readonly List<int> _widths;
    private readonly List<Student> _students;

    public IReadOnlyList<ClassGroup> Groups => _groups;
    public IReadOnlyList<Student> Students => _students;
    public int Columns => _source.Cols;

    public Grouping(Classroom source)
    {
        _source = source;
        _students = [.. source.Students];
        _groups = source.Groups.OrderBy(g => source.Zones.Single(z => z.Id == g.ZoneId).ColStart).ToList();
        _widths = source.Zones.OrderBy(z => z.ColStart).Select(z => z.ColEnd - z.ColStart + 1).ToList();
        if (_groups.Count == 0)
        {
            int count = Math.Max(1, source.Cols / 2);
            for (int i = 0; i < count; i++) Add();
        }
    }

    public static string? Validate(Classroom data)
    {
        var groups = data.Groups;
        var zones = data.Zones;
        if (groups == null || zones == null || groups.Count != zones.Count) return "请核对小组和区域的数量。";
        if (groups.Count > data.Cols) return $"已有 {groups.Count} 组，请先将教室调回至少 {groups.Count} 列，再减少小组。";
        if (groups.Any(g => g == null || g.Id == Guid.Empty || g.ZoneId == Guid.Empty ||
            string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > 12 || g.Number is < 1 or > Classroom.MaxDimension ||
            g.Color == null || g.Color.Length != 7 || g.Color[0] != '#' || !g.Color.Skip(1).All(Uri.IsHexDigit)))
            return "请为每组填写 1 到 12 个字的组名，并检查小组信息。";
        if (groups.Select(g => g.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != groups.Count)
            return "组名重复，请给每组起不同的名字。";
        var groupIds = groups.Select(g => g.Id).ToHashSet();
        if (groups.Select(g => g.Number).Distinct().Count() != groups.Count || groupIds.Count != groups.Count || data.Students.Any(s => s.GroupId is { } id && !groupIds.Contains(id)))
            return "名单中有无效的小组，请核对分组。";
        if (groups.Count == 0) return null;
        if (zones.Any(z => z == null) || zones.Select(z => z.Id).Distinct().Count() != zones.Count ||
            !zones.Select(z => z.Id).ToHashSet().SetEquals(groups.Select(g => g.ZoneId)))
            return "每组需要独立的座位区域。";
        int start = 0;
        foreach (var z in zones.OrderBy(z => z.ColStart))
        {
            if (z.ColStart != start || z.ColEnd < start || z.ColEnd >= data.Cols)
                return "请检查区域是否重叠或漏列。";
            start = z.ColEnd + 1;
        }
        return start == data.Cols ? null : "区域没有覆盖所有座位列。";
    }

    public static List<SeatZone> Repartition(Classroom current, int cols)
    {
        if (current.Cols == cols || current.Zones.Count > cols) return current.Zones;
        return current.Zones.OrderBy(z => z.ColStart)
            .Select((z, i) => new SeatZone(z.Id, i * cols / current.Zones.Count, (i + 1) * cols / current.Zones.Count - 1))
            .ToList();
    }

    public SeatZone Zone(int index)
    {
        int start = _widths.Take(index).Sum();
        return new SeatZone(_groups[index].ZoneId, start, start + _widths[index] - 1);
    }

    public int Capacity(int index)
    {
        var zone = Zone(index);
        return _widths[index] * _source.Rows - _source.UnavailableSeats.Count(s => zone.Contains(s.Col));
    }

    public int MemberCount(int index) => _students.Count(s => s.GroupId == _groups[index].Id);

    public void Add()
    {
        if (_groups.Count >= Columns) return;
        int number = Enumerable.Range(1, Palette.Length).First(n => _groups.All(g => g.Number != n));
        string name = $"第 {number} 组";
        if (_groups.Any(g => g.Name == name))
            name = Enumerable.Range(1, Palette.Length).Select(n => $"新组 {n}").First(value => _groups.All(g => g.Name != value));
        _groups.Add(new ClassGroup(Guid.NewGuid(), name, Palette[number - 1], Guid.NewGuid(), number));
        EqualWidths();
    }

    public void EqualWidths()
    {
        _widths.Clear();
        for (int i = 0; i < _groups.Count; i++)
            _widths.Add((i + 1) * Columns / _groups.Count - i * Columns / _groups.Count);
    }

    public void Remove(int index)
    {
        if (_groups.Count == 0) return;
        var id = _groups[index].Id;
        for (int i = 0; i < _students.Count; i++)
            if (_students[i].GroupId == id) Assign(i, null);
        _groups.RemoveAt(index);
        int width = _widths[index];
        _widths.RemoveAt(index);
        if (_widths.Count > 0) _widths[Math.Min(index, _widths.Count - 1)] += width;
    }

    public void Rename(int index, string text) => _groups[index] = _groups[index] with { Name = text.Trim() };

    public void Assign(int student, int? group) =>
        _students[student] = _students[student] with { GroupId = group == null ? null : _groups[group.Value].Id };

    public void AssignEvenly()
    {
        if (_groups.Count == 0) return;
        int first = 0;
        for (int i = 0; i < _groups.Count; i++)
        {
            int size = _students.Count / _groups.Count + (i < _students.Count % _groups.Count ? 1 : 0);
            for (int j = 0; j < size; j++) Assign(first++, i);
        }
    }

    public bool Resize(int index, int delta)
    {
        if (_groups.Count < 2 || delta is not (-1 or 1) || _widths[index] + delta < 1) return false;
        // 优先与右侧相邻区域换一列。若它已经只有一列，则取最近的可调区域。
        int partner = Enumerable.Range(0, _groups.Count).Where(i => i != index && _widths[i] - delta >= 1)
            .OrderBy(i => Math.Abs(i - index)).ThenByDescending(i => i).FirstOrDefault(-1);
        if (partner == -1) return false;
        _widths[index] += delta;
        _widths[partner] -= delta;
        return true;
    }

    public Classroom Build() => _source with
    {
        Students = [.. _students], Groups = [.. _groups],
        Zones = Enumerable.Range(0, _groups.Count).Select(Zone).ToList()
    };
}
