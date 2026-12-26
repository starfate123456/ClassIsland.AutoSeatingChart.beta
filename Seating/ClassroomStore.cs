using System.Text.Json;

namespace AutoSeatingChart.Seating;

// 宿主在 UI 线程读写，成功落盘后再让查看窗口更新。
public sealed partial class ClassroomStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _file;
    public DisplayPreferences Appearance { get; }
    private bool _recovered;
    private bool _readOnly;
    public Classroom Current { get; private set; } = new();
    public string? Notice { get; private set; }
    public event Action? Changed;

    public ClassroomStore(string directory)
    {
        Appearance = new DisplayPreferences(directory);
        _file = Path.Combine(directory, "classroom.json");
        if (!File.Exists(_file) && !File.Exists(_file + ".bak")) return;
        foreach (var path in new[] { _file, _file + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("SchemaVersion", out var version)) continue;
                if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var n) || n is not (1 or 2 or 3 or 4 or 5))
                {
                    BlockWrites("配置版本不兼容。为保护原文件，已暂停保存。");
                    return;
                }
                if (!root.TryGetProperty("Students", out _) || !root.TryGetProperty("Rows", out _) ||
                    !root.TryGetProperty("Cols", out _) || !root.TryGetProperty("UnavailableSeats", out _)) continue;
                var data = root.Deserialize<Classroom>();
                if (data != null && n < 5) data = data with { SchemaVersion = 5 };
                if (data == null || data.Validate() != null) continue;
                Current = data.WithInitialPlan();
                if (n == 1) Current = Current.RecordAppliedPlan(Current);
                _recovered = path != _file;
                if (_recovered) Notice = "已读取备用副本。请核对名单后再保存。";
                return;
            }
            catch (JsonException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                BlockWrites("无法读取配置。请检查文件权限后重启。");
                return;
            }
        }
        BlockWrites("主文件和备份都无法读取。已保留原文件，请先恢复有效配置。");
    }

    private void BlockWrites(string message)
    {
        _readOnly = true;
        Notice = message;
    }

    public string? Save(Classroom next)
    {
        if (_readOnly) return Notice;
        next = next with { Rotation = null };
        if (next.Validate() is { } error) return error;
        next = (next.CurrentPlan == null ? next.KeepCompatiblePlan(Current) : next).WithInitialPlan().RecordAppliedPlan(Current);
        var state = Current.Rotation;
        if (state != null && !state.Schedule.Matches(next))
            state = state with { Paused = true, Pending = null };
        else if (state is { Applied: >= 0 } && next.CurrentPlan?.Id != Current.CurrentPlan?.Id)
            state = state with { LockedPeriod = state.Applied, Pending = null };
        return Write(next with { Rotation = state, Backups = Current.Backups, SavedPlans = Current.SavedPlans });
    }

    public string? Confirm(Classroom roster, RotationSchedule schedule, DateOnly today)
    {
        if (!schedule.IsValid() || !schedule.Matches(roster)) return "计划与当前名单或教室不匹配。";
        if (roster.Validate() is { } issue) return issue;
        var next = roster.WithInitialPlan() with
        {
            Rotation = new RotationState(schedule), Backups = Current.Backups, SavedPlans = Current.SavedPlans,
            RecentSeats = Current.RecentSeats, Rounds = Current.Rounds
        };
        return Write(RotationClock.Advance(next, today));
    }

    public string? CheckDate(DateOnly day)
    {
        if (_recovered || _readOnly) return Notice;
        var next = RotationClock.Advance(Current, day);
        return ReferenceEquals(Current, next) ? null : Write(next);
    }

    public string? Pause(bool pause, DateOnly day)
    {
        if (Current.Rotation is not { } state) return "请先确认一份计划。";
        if (!pause && !state.Schedule.Matches(Current)) return "班级已变化，请重新生成计划。";
        var next = Current with { Rotation = state with { Paused = pause } };
        return Write(pause ? next : RotationClock.Advance(next, day));
    }

    public string? Restore()
    {
        if (!RotationClock.CanRestore(Current)) return "没有适用于本班的轮换前备份。";
        var old = Current.Backups[^1].Plan;
        var restored = old with { Id = Guid.NewGuid(), Name = "已恢复座次", Kind = "manual", CreatedAt = DateTimeOffset.Now };
        return Save(Current with { CurrentPlan = restored });
    }

    public string? Announce(Guid scheduleId, int index)
    {
        if (Current.Rotation is not { } state || state.Schedule.Id != scheduleId || state.Pending != index)
            return null;
        return Write(Current with { Rotation = state with { Announced = index, Pending = null } });
    }

    private string? Write(Classroom next)
    {
        if (_readOnly) return Notice;
        if (next.Validate() is { } planError) return planError;
        string tmp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, JsonOptions);
                stream.Flush(true);
            }
            if (File.Exists(_file))
                File.Replace(tmp, _file, _recovered ? _file + ".damaged" : _file + ".bak");
            else
                File.Move(tmp, _file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "保存失败，原座位表未更改。请检查文件权限和磁盘空间。";
        }
        finally
        {
            try { File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Current = next;
        _recovered = false;
        Notice = null;
        Changed?.Invoke();
        return null;
    }
}
