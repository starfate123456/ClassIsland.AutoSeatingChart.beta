using System.Text.Json;

namespace AutoSeatingChart.Seating;

public sealed partial class ClassroomStore
{
    public string? SaveNamed(string? title)
    {
        if (Current.CurrentPlan is not { } plan) return "请先保存一份座位表。";
        string name = title?.Trim() ?? "";
        if (name.Length is < 1 or > 40) return "方案名称应为 1～40 个字符。";
        if (Current.SavedPlans.Any(x=>string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)))
            return "已存在同名方案，请改一个名字。";
        var copy = plan with { Id=Guid.NewGuid(), Name=name, Kind="snapshot", CreatedAt=DateTimeOffset.Now,
            Assignments=[..plan.Assignments] };
        return Write(Current with { SavedPlans = [..Current.SavedPlans, copy] });
    }

    public string? RemoveNamed(Guid id)
    {
        if (Current.SavedPlans.All(p=>p.Id!=id)) return "方案已变动，请重新选择。";
        return Write(Current with { SavedPlans=Current.SavedPlans.Where(p=>p.Id!=id).ToList() });
    }

    public string? Activate(SeatingPlan plan)
    {
        if (!Classroom.ValidArchive(plan)) return "方案数据无效。";
        var active = plan with { Id=Guid.NewGuid(), Kind="manual", CreatedAt=DateTimeOffset.Now,
            Assignments=[..plan.Assignments] };
        return Save(Current with { CurrentPlan=active });
    }

    public static byte[] Export(Classroom data) => JsonSerializer.SerializeToUtf8Bytes(data,
        JsonOptions);

    public static Classroom ReadBackup(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("SchemaVersion",out var version) || version.ValueKind!=JsonValueKind.Number ||
            !version.TryGetInt32(out int n) || n is < 1 or > 5 ||
            !root.TryGetProperty("Students",out _) || !root.TryGetProperty("Rows",out _) ||
            !root.TryGetProperty("Cols",out _) || !root.TryGetProperty("UnavailableSeats",out _))
            throw new FormatException("请选择有效的班级备份。");
        var next = root.Deserialize<Classroom>() ?? throw new FormatException("班级备份为空。");
        next = next with { SchemaVersion=5 };
        if (next.Validate() is { } message) throw new FormatException(message);
        if (next.Students.Count == 0) throw new FormatException("备份里没有学生，无法替换当前班级。");
        return next.WithInitialPlan();
    }

    public string? ReplaceFromBackup(Classroom data)
    {
        if (data.Validate() is { } message) return message;
        if (data.Students.Count == 0) return "备份为空。";
        // 迁移时保留原日程进度，避免旧备份在恢复后立即跳期。
        return Write(data with { Rotation=data.Rotation is { } r ? r with { Paused=true } : null });
    }

    // 制表符分列，空格子保留。用学号消除重名歧义。
    public static SeatingPlan ReadGrid(Classroom data, string text)
    {
        if (data.Students.Count == 0) throw new FormatException("请先保存名单和教室布局。");
        string[] lines=text.TrimStart('\uFEFF').Replace("\r","").Split('\n');
        if (lines.Length>data.Rows && lines.Skip(data.Rows).Any(x=>!string.IsNullOrWhiteSpace(x)))
            throw new FormatException("座位表排数超出当前教室。");
        // 姓名与学号共享输入列。两个不同学生使用同一值时必须提示歧义。
        var index = new Dictionary<string, Guid>(StringComparer.Ordinal);
        void Register(string key, Guid id)
        {
            if (!index.TryAdd(key, id) && index[key] != id) index[key] = Guid.Empty;
        }
        foreach (var student in data.Students)
        {
            Register(student.Name, student.Id);
            if (student.Number != null) Register(student.Number, student.Id);
        }
        var used=new HashSet<Guid>();
        var entries=new List<SeatAssignment>();
        for (int row=0; row<Math.Min(lines.Length,data.Rows); row++)
        {
            var cells=lines[row].Split('\t');
            for (int col=0;col<cells.Length;col++)
            {
                string word=cells[col].Trim();
                if (word.Length==0) continue;
                var pos=new SeatId(row,col);
                string location=$"第 {row+1} 排第 {col+1} 列";
                if (!data.Contains(pos) || data.UnavailableSeats.Contains(pos)) throw new FormatException(location+" 不可用。");
                if (!index.TryGetValue(word, out var id) || id == Guid.Empty)
                    throw new FormatException(location+" 的姓名或学号不唯一或未找到，请核对名单。");
                if (!used.Add(id)) throw new FormatException(location+" 的学生已重复。");
                entries.Add(new SeatAssignment(pos,id));
            }
        }
        if (entries.Count!=data.Students.Count) throw new FormatException($"还缺 {data.Students.Count-entries.Count} 名学生。");
        var plan=new SeatingPlan(Guid.NewGuid(),"导入座位表",DateTimeOffset.Now,"manual",entries);
        if ((data with {CurrentPlan=plan}).Validate() is { } issue) throw new FormatException(issue);
        return plan;
    }
}
