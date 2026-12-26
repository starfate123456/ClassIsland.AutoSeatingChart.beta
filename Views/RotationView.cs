using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AutoSeatingChart.Views;

internal sealed class RotationView : Grid
{
    private readonly ClassroomStore _store;
    private Classroom _room;
    private readonly CalendarDatePicker _date = new()
    {
        SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "yyyy-MM-dd",
        SelectedDate = DateTime.Today, Width = 152, Height = 38
    };
    private readonly NumericUpDown _count = new()
    {
        Minimum = 1, Maximum = 52, Value = 14, Increment = 1, FormatString = "0", Width = 128, Height = 38, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly ComboBox _interval = new() { ItemsSource = new[] { "每周", "每两周" }, SelectedIndex = 0, Width = 112, Height = 38 };
    private readonly ComboBox _picker = new() { Width = 225, Height = 38 };
    private readonly TextBlock _notice = Caption("");
    private readonly TextBlock _summary = Caption("");
    private readonly Grid _body = new();
    private readonly WrapPanel _navigation = new();
    private readonly Button _generate, _confirm, _previous, _next, _edit, _undo, _stats, _pause, _restore;
    private readonly Action _back;
    private readonly Stack<(int Period, SeatingPlan Previous)> _changes = [];
    private CancellationTokenSource? _activeTask;
    private RotationSchedule? _plan;
    private Guid? _initialPlanId;
    private bool _draft, _editing, _showStats, _binding, _busy;
    private string? _warning;
    private SeatId? _selected;
    private int Index => Math.Max(0, _picker.SelectedIndex);

    public RotationView(ClassroomStore store, Classroom data, Action back)
    {
        _store = store;
        _room = data;
        _initialPlanId = store.Current.CurrentPlan?.Id;
        _back = back;
        RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto");
        var options = new WrapPanel { Margin = new Thickness(0, 3, 0, 4) };
        void Add(Control c) { c.Margin = new Thickness(0, 2, 8, 2); options.Children.Add(c); }
        Add(Caption("起始日期")); Add(_date); Add(_interval); Add(Caption("期数")); Add(_count);
        Add(_generate = ButtonOf("生成预览", Generate));
        _generate.Classes.Add("accent");
        Add(_pause = ButtonOf("暂停轮换", Pause));
        Add(_restore = ButtonOf("恢复上期", Restore));
        Children.Add(options);
        _navigation.Children.Add(_previous = ButtonOf("上一期", () => _picker.SelectedIndex--));
        _navigation.Children.Add(_picker);
        _navigation.Children.Add(_next = ButtonOf("下一期", () => _picker.SelectedIndex++));
        _navigation.Children.Add(_edit = ButtonOf("调整本期", ToggleEdit));
        _navigation.Children.Add(_undo = ButtonOf("撤销", Undo));
        _navigation.Children.Add(_stats = ButtonOf("公平统计", () =>
        {
            _showStats = !_showStats;
            _editing = false;
            Refresh();
        }));
        _picker.Margin = new Thickness(0, 3, 7, 3);
        _picker.SelectionChanged += (_, _) =>
        {
            if (_binding || _picker.SelectedIndex < 0) return;
            _showStats = false;
            Refresh();
        };
        SetRow(_navigation, 1);
        Children.Add(_navigation);
        SetRow(_body, 2);
        Children.Add(_body);
        _summary.Margin = new Thickness(0, 6, 0, 4);
        SetRow(_summary, 3);
        Children.Add(_summary);
        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(0, 2, 0, 6) };
        _confirm = ButtonOf("确认启用", Confirm);
        _confirm.Classes.Add("accent");
        bottom.Children.Add(_confirm);
        var close = ButtonOf("返回设置", Leave);
        SetColumn(close, 1); bottom.Children.Add(close);
        SetColumn(_notice, 2); bottom.Children.Add(_notice);
        SetRow(bottom, 4); Children.Add(bottom);

        if (store.Current.Rotation is { } state && state.Schedule.Matches(data))
        {
            var start = state.Schedule.Start;
            if (state.Schedule.IndexAt(RotationClock.Today) >= state.Schedule.Periods.Count)
                start = RotationClock.Today;
            _date.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
            _interval.SelectedIndex = state.Schedule.IntervalWeeks - 1;
            _count.Value = state.Schedule.Periods.Count;
            Bind(state.Schedule, Math.Max(0, state.Applied));
        }
        else Refresh();
        DetachedFromVisualTree += (_, _) => _activeTask?.Cancel();
    }

    private static TextBlock Caption(string text, double size = 14) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Button ButtonOf(string name, Action action)
    {
        var button = new Button
        {
            Content = name, MinHeight = 38, Padding = new Thickness(12, 5), Margin = new Thickness(0, 3, 7, 3),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        button.Click += (_, _) => action();
        return button;
    }

    private bool Warn(string key, string text)
    {
        if (_warning == key) { _warning = null; return false; }
        _warning = key;
        _notice.Text = text;
        return true;
    }

    private void Leave()
    {
        if (_draft && !_busy && Warn("leave", "尚未启用，重复点击「返回设置」将放弃预览。")) return;
        _activeTask?.Cancel();
        _back();
    }

    private async void Generate()
    {
        if (_busy) return;
        if (_date.SelectedDate is not { } date || _count.Value is not { } count || count != decimal.Truncate(count) ||
            count is < 1 or > 52 || _interval.SelectedIndex < 0)
        { _notice.Text = "请选择有效日期和 1～52 的整数期数。"; return; }
        if (_changes.Count > 0 && Warn("generate", "再点一次「生成预览」将替换尚未启用的手动调整。")) return;
        int interval = _interval.SelectedIndex + 1;
        var start = DateOnly.FromDateTime(date);
        int seed = Random.Shared.Next();
        var room = _room;
        using var cancel = new CancellationTokenSource();
        _activeTask = cancel;
        _busy = true;
        SetEnabled(false);
        _notice.Text = "正在为全班安排同桌和位置…";
        try
        {
            var next = await Task.Run(() => RotationPlanner.Generate(room, start, interval, (int)count, seed, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _draft = true;
            _showStats = _editing = false;
            _changes.Clear();
            Bind(next, Math.Clamp(next.IndexAt(RotationClock.Today), 0, next.Periods.Count - 1));
        }
        catch (OperationCanceledException) { }
        catch (ArgumentException ex) { _notice.Text = ex.Message; }
        catch (Exception) { _notice.Text = "无法生成计划，请检查班级设置。原计划已保留。"; }
        finally { _activeTask = null; _busy = false; SetEnabled(true); }
    }

    private void SetEnabled(bool enabled)
    {
        _generate.IsEnabled = _navigation.IsEnabled = _body.IsEnabled = _confirm.IsEnabled =
            _date.IsEnabled = _count.IsEnabled = _interval.IsEnabled = _pause.IsEnabled = _restore.IsEnabled = enabled;
    }

    private void Bind(RotationSchedule plan, int index)
    {
        _plan = plan;
        _binding = true;
        _picker.ItemsSource = Enumerable.Range(0, plan.Periods.Count).Select(i =>
            $"第 {i + 1} 期　{plan.DateAt(i):yyyy-MM-dd}").ToArray();
        _picker.SelectedIndex = index;
        _binding = false;
        Refresh();
    }

    private void Refresh()
    {
        _selected = null;
        _warning = null;
        _body.Children.Clear();
        var state = _store.Current.Rotation;
        _pause.IsVisible = !_draft && state != null && state.Schedule.Matches(_room);
        _pause.Content = state?.Paused == true ? "继续轮换" : "暂停轮换";
        _restore.IsVisible = !_draft && _pause.IsVisible && RotationClock.CanRestore(_store.Current);
        _confirm.IsVisible = _draft;
        _navigation.IsVisible = _plan != null;
        _notice.Text = !_draft ? state?.Describe(_room, RotationClock.Today) ?? "生成预览不会改变当前座位。"
            : "预览尚未生效。可逐期调整，确认后按日期自动切换。";
        if (_plan == null)
        {
            var help = new StackPanel
            {
                Spacing = 16, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = 640, Margin = new Thickness(12)
            };
            help.Children.Add(Caption("提前安排全班的座位", 23));
            help.Children.Add(Caption($"全班 {_room.Students.Count} 人　·　{_room.Rows} 排 {_room.Cols} 列　·　{_room.Capacity} 个可用座位", 16));
            help.Children.Add(Caption("选择第一期的生效日期，再点「生成预览」。系统会轮换同桌，尽量均衡前后、左右位置。全班一起轮换，不受小组区域限制。"));
            help.Children.Add(Caption("每期首次展开时播放一次洗牌动画。计划用完后保留最后一期，等待老师确认新计划。"));
            _body.Children.Add(help);
            return;
        }
        _previous.IsEnabled = Index > 0;
        _next.IsEnabled = Index + 1 < _plan.Periods.Count;
        _edit.IsVisible = _draft && !_showStats;
        _edit.Content = _editing ? "结束调整" : "调整本期";
        _undo.IsVisible = _draft && _changes.Count > 0;
        _stats.Content = _showStats ? "返回座位图" : "公平统计";
        var metrics = Fairness.Measure(_plan);
        var fixedIds = _room.FixedSeats.Select(x => x.StudentId).ToHashSet();
        var rotating = metrics.Where(m => !fixedIds.Contains(m.StudentId)).ToList();
        string header = $"全计划 {_plan.Periods.Count} 期";
        if (fixedIds.Count > 0) header += $"　·　固定 {fixedIds.Count} 人　·　轮换 {rotating.Count} 人";
        _summary.Text = header;
        if (rotating.Count > 0)
            _summary.Text += $"　·　不同同桌 {Range(rotating.Select(m=>m.Partners))} 位　·　单坐 {Range(rotating.Select(m=>m.Alone))} 次　·　不同座位 {Range(rotating.Select(m=>m.Places))} 个";
        if (!_showStats) _summary.Text += "　·　讲台在上方";
        if (_showStats) ShowStats(metrics);
        else DrawWeek();
        if (_editing) _notice.Text = "点两名学生交换，或点学生后点空位。再点本人取消。";
        else if (_draft)
        {
            int due = _plan.IndexAt(RotationClock.Today);
            _notice.Text = due < 0 ? $"确认后将于 {_plan.Start:yyyy-MM-dd} 启用第 1 期。"
                : due >= _plan.Periods.Count ? "所选日期已过完整个计划。确认会直接使用最后一期。"
                : $"确认后立即启用第 {due + 1} 期。下次主动展开时公布。";
            if (_room.Rotation?.Schedule.CanContinue(_room, _plan.Start) == true)
                _notice.Text += " 已接续原同桌轮换进度。";
        }
    }

    private static string Range(IEnumerable<int> values)
    {
        int min = values.Min(), max = values.Max();
        return min == max ? min.ToString() : $"{min}～{max}";
    }

    private string Identify(Student person)
    {
        if (_room.Students.Count(p => p.Name == person.Name) == 1) return person.Name;
        return person.Name + "·" + (person.Number ?? (_room.Students.IndexOf(person) + 1).ToString());
    }

    private void ShowStats(List<Fairness> metrics)
    {
        var list = new StackPanel { Spacing = 3, MinWidth = 665, Margin = new Thickness(0, 4, 15, 0) };
        list.Children.Add(Caption("◆ 为固定座位，底部汇总只统计参与轮换的学生。前后、左右按教室中线划分，正中的一排或一列不计入两侧。"));
        void Line(bool heading, params string[] values)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("1.5*,*,*,*,*,*,*,*,*"), MinHeight = 31 };
            for (int i = 0; i < values.Length; i++)
            {
                var text = Caption(values[i]);
                if (heading) text.FontWeight = FontWeight.SemiBold;
                text.HorizontalAlignment = HorizontalAlignment.Center;
                SetColumn(text, i);
                grid.Children.Add(text);
            }
            list.Children.Add(grid);
        }
        Line(true, "姓名", "不同同桌", "单坐", "覆盖排", "覆盖列", "不同座位", "前 / 后", "左 / 右", "连续同排");
        var map = metrics.ToDictionary(m => m.StudentId);
        foreach (var student in _room.Students)
        {
            var m = map[student.Id];
            Line(false, (_room.FixedSeats.Any(a => a.StudentId == student.Id) ? "◆ " : "") + Identify(student), $"{m.Partners}", $"{m.Alone}", $"{m.Rows}", $"{m.Cols}", $"{m.Places}",
                $"{m.Front} / {m.Back}", $"{m.Left} / {m.Right}", $"{m.SameRow}");
        }
        _body.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private void DrawWeek()
    {
        var entries = _plan!.Periods[Index].Assignments.ToDictionary(a => a.Seat, a => a.StudentId);
        var students = _room.Students.ToDictionary(s => s.Id);
        var board = new Grid
        {
            RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("*", _room.Rows))),
            MinWidth = 74 * _room.Cols + 16 * ((_room.Cols - 1) / 2), MinHeight = 42 * _room.Rows,
            Margin = new Thickness(0, 3, 10, 0)
        };
        for (int c = 0; c < _room.Cols; c++)
        {
            if (c > 0 && c % 2 == 0) board.ColumnDefinitions.Add(new ColumnDefinition(16, GridUnitType.Pixel));
            board.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        }
        for (int r = 0; r < _room.Rows; r++)
        for (int c = 0; c < _room.Cols; c++)
        {
            var seat = new SeatId(r, c);
            if (_room.UnavailableSeats.Contains(seat)) continue;
            bool filled = entries.TryGetValue(seat, out var id);
            var content = Caption(filled ? Identify(students[id]) : "空位", 15);
            if (_room.IsFixed(seat)) content.Text = "◆ " + content.Text;
            content.TextAlignment = TextAlignment.Center;
            var button = new Button
            {
                Tag = $"week-{r}-{c}", Content = content, Padding = new Thickness(2), Opacity = filled ? 1 : .57,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(7),
                Margin = new Thickness(2),
                Focusable = _editing, IsHitTestVisible = _editing
            };
            button.Click += (_, _) =>
            {
                if (!_editing || !_draft) return;
                if (_room.IsFixed(seat)) { _notice.Text = "这里是固定座位，不能调换。"; return; }
                if (_selected is not { } first)
                {
                    if (!filled) { _notice.Text = "请先选择学生。"; return; }
                    button.Classes.Add("accent");
                    _selected = seat;
                    _notice.Text = $"已选 {Identify(students[id])}，点另一人或空位。";
                    return;
                }
                if (first != seat)
                {
                    var previous = _plan.Periods[Index];
                    var updates = previous.Assignments.Select(a => a.Seat == first ? a with { Seat = seat }
                        : a.Seat == seat ? a with { Seat = first } : a).ToList();
                    _changes.Push((Index, previous));
                    _plan.Periods[Index] = previous with { Assignments = updates };
                }
                Refresh();
            };
            SetRow(button, r);
            SetColumn(button, c + c / 2);
            board.Children.Add(button);
        }
        _body.Children.Add(new ScrollViewer { Content = board, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private void ToggleEdit() { _editing = !_editing; Refresh(); }

    private void Undo()
    {
        if (_plan == null || !_draft || !_changes.TryPop(out var step)) return;
        _plan.Periods[step.Period] = step.Previous;
        _picker.SelectedIndex = step.Period;
        _showStats = false;
        Refresh();
    }

    private bool Stale()
    {
        if (_initialPlanId == _store.Current.CurrentPlan?.Id) return false;
        _notice.Text = "当前座位已经更新。请返回设置后重新进入。";
        return true;
    }

    private void Confirm()
    {
        if (_plan == null || !_draft || Stale()) return;
        if (_date.SelectedDate is not { } date || DateOnly.FromDateTime(date) != _plan.Start ||
            _count.Value != _plan.Periods.Count || _interval.SelectedIndex + 1 != _plan.IntervalWeeks)
        {
            _notice.Text = "日期、周期或期数有变，请重新生成预览。";
            return;
        }
        if (_store.Current.Rotation != null && Warn("replace", "再点一次「确认启用」将替换原计划，包括尚未生效的期次。")) return;
        if (_store.Confirm(_room, _plan, RotationClock.Today) is { } error) { _notice.Text = error; return; }
        _room = _store.Current;
        _initialPlanId = _room.CurrentPlan?.Id;
        _draft = _editing = _showStats = false;
        _changes.Clear();
        Bind(_plan, Math.Max(0, _store.Current.Rotation!.Applied));
    }

    private void Pause()
    {
        if (Stale()) return;
        if (_store.Pause(_store.Current.Rotation?.Paused == false, RotationClock.Today) is { } error) { _notice.Text = error; return; }
        _room = _room with { CurrentPlan = _store.Current.CurrentPlan, Rotation = _store.Current.Rotation };
        _initialPlanId = _room.CurrentPlan?.Id;
        Bind(_store.Current.Rotation!.Schedule, Math.Max(0, _store.Current.Rotation.Applied));
    }

    private void Restore()
    {
        if (Stale() || Warn("restore", "再点一次将恢复最近一次轮换前的座次，仅影响本期。")) return;
        if (_store.Restore() is { } error) { _notice.Text = error; return; }
        _room = _room with { CurrentPlan = _store.Current.CurrentPlan, Rotation = _store.Current.Rotation };
        _initialPlanId = _room.CurrentPlan?.Id;
        Refresh();
        _notice.Text = "已恢复本期实际座次，计划预览保持原样。";
    }
}
