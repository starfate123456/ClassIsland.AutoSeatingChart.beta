using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AutoSeatingChart.Views;

/// <summary>设置页中的临时座位方案。按钮只在手动调座模式下响应选座。</summary>
internal sealed class SeatEditorView : Grid
{
    private readonly UniformGrid _seats;
    private readonly Dictionary<SeatId, Button> _tiles = [];
    private readonly Button _undo, _manual, _cancel;
    private readonly Button _outside;
    private readonly ScrollViewer _details = new() { IsVisible = false };
    private readonly TextBlock _hint;
    private bool _editing, _pinning;
    private readonly Button _pin, _random;
    private readonly SeatEditor _model;
    public Classroom Draft => _model.Draft;
    public bool HasChanges => _model.CanUndo;
    public event Action? Changed;
    public event Action? EditGroups;

    public SeatEditorView(Classroom draft)
    {
        _model = new SeatEditor(draft);
        RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto");
        var actions = new WrapPanel();
        Button ActionButton(string text, Action run)
        {
            var b = new Button
            {
                Content = text, MinHeight = 40, MinWidth = 88,
                Margin = new Thickness(0, 4, 8, 4),
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            b.Click += (_, _) => run();
            actions.Children.Add(b);
            return b;
        }
        _random = ActionButton("随机排座", Shuffle);
        _random.Classes.Add("accent");
        ActionButton("小组设置", () => EditGroups?.Invoke());
        ActionButton("小组均衡", Balance);
        _manual = ActionButton("手动调座", ToggleEditing);
        _pin = ActionButton("固定座位", () =>
        {
            _pinning = !_pinning;
            _editing = false;
            _model.CancelSelection();
            Refresh(_pinning ? "点击学生固定当前位置，再点解除。先用手动调座把学生移到目标座位。" : "已结束固定，请保存并应用。");
        });
        _cancel = ActionButton("取消选择", Cancel);
        _undo = ActionButton("撤销", Undo);
        _outside = ActionButton("区外明细", ToggleDetails);
        Children.Add(actions);
        var teacher = new Border
        {
            Width = 140, Height = 30, CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 6, 0, 8), Background = Brush.Parse("#DDEBFF"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "讲　台", Foreground = Brush.Parse("#174BA0"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        SetRow(teacher, 1);
        Children.Add(teacher);
        _seats = new UniformGrid
        {
            Rows = draft.Rows, Columns = draft.Cols, Margin = new Thickness(0, 0, 10, 0),
            MinWidth = 72 * draft.Cols, MinHeight = 48 * draft.Rows
        };
        for (int r = 0; r < draft.Rows; r++)
        for (int c = 0; c < draft.Cols; c++)
        {
            var pos = new SeatId(r, c);
            if (draft.UnavailableSeats.Contains(pos))
            {
                _seats.Children.Add(new Border());
                continue;
            }
            var b = new Button
            {
                Tag = pos, FontSize = 16, Padding = new Thickness(2),
                Margin = new Thickness(c % 2 == 0 && c > 0 ? 8 : 2, 2,
                    c % 2 == 1 && c < draft.Cols - 1 ? 8 : 2, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(7)
            };
            b.Click += (_, _) =>
            {
                if (_pinning) { Refresh(_model.ToggleFixed(pos)); return; }
                if (!_editing) return;
                Refresh(_model.Tap(pos));
            };
            _tiles[pos] = b;
            _seats.Children.Add(b);
        }
        var scroll = new ScrollViewer
        {
            Content = _seats, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        SetRow(scroll, 2);
        Children.Add(scroll);
        SetRow(_details, 2);
        Children.Add(_details);
        _hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 0, 0) };
        SetRow(_hint, 3);
        Children.Add(_hint);
        Refresh($"{draft.Students.Count} 人 · {draft.Capacity - draft.Students.Count} 个空位　可多次随机预览，保存后才会更新大屏。");
    }

    private void Balance()
    {
        if (Draft.Students.All(s => s.GroupId == null)) { EditGroups?.Invoke(); return; }
        ChangeGroups(Draft, true);
    }

    public void ChangeGroups(Classroom data, bool arrange)
    {
        _model.ChangeGroups(data, arrange);
        _editing = _pinning = false;
        Refresh(arrange ? "已按小组生成预览，可手动微调。" : "已更新分组，原有座位不变。");
    }

    private void ToggleDetails()
    {
        _details.IsVisible = !_details.IsVisible;
        _seats.IsVisible = !_details.IsVisible;
        _outside.Content = _details.IsVisible ? "返回座位图" : $"区外明细 · {GroupBalancer.Outside(Draft).Count}";
    }

    private void Shuffle()
    {
        _model.Shuffle();
        _editing = _pinning = false;
        Refresh("已生成随机预览。可以再排一次，或点「手动调座」微调。");
    }

    private void ToggleEditing()
    {
        _pinning = false;
        _editing = !_editing;
        _model.CancelSelection();
        Refresh(_editing ? "先点一名学生，再点另一名学生或空位。同一位置点两次可取消。"
            : "已退出手动调座，保存后生效。");
    }

    private void Cancel()
    {
        _model.CancelSelection();
        Refresh("已取消选择。");
    }

    private void Undo()
    {
        _model.Undo();
        Refresh("已撤销上一步。");
    }

    private void Refresh(string message)
    {
        var seats = Draft.DisplaySeats();
        _details.IsVisible = false;
        _seats.IsVisible = true;
        var balanced = Draft.CurrentPlan?.Strategy == "groupBalanced" && Draft.Groups.Count > 0;
        var outside = balanced ? GroupBalancer.Outside(Draft) : [];
        var marked = outside.Select(item => item.Seat).ToHashSet();
        _outside.IsVisible = outside.Count > 0;
        _outside.Content = $"区外明细 · {outside.Count}";
        _hint.Text = outside.Count > 0
            ? $"{outside.Count} 人在本组区域外，橙框标出。可点「区外明细」核对。{message}"
            : balanced ? $"所有已分组学生均在本区。{message}" : message;
        _random.IsEnabled = Draft.Students.Count - Draft.FixedSeats.Count > 1;
        _pin.Content = _pinning ? "结束固定" : "固定座位";
        _manual.Content = _editing ? "结束调座" : "手动调座";
        _cancel.IsVisible = _model.Selected != null;
        _undo.IsEnabled = _model.CanUndo;
        var repeated = Draft.Students.GroupBy(s => s.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        string Identify(Student student) => repeated.Contains(student.Name)
            ? student.Name + "（" + (student.Number ?? $"第 {Draft.Students.IndexOf(student) + 1} 人") + "）" : student.Name;
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        foreach (var entry in outside)
        {
            var zone = Draft.Zones.Single(z => z.Id == entry.Group.ZoneId);
            list.Children.Add(new TextBlock
            {
                FontSize = 16, TextWrapping = TextWrapping.Wrap,
                Text = $"{Identify(entry.Student)}　·　{entry.Group.Name}（{zone.Describe()}）　→　第 {entry.Seat.Row + 1} 排第 {entry.Seat.Col + 1} 列"
            });
        }
        _details.Content = list;
        foreach (var (pos, tile) in _tiles)
        {
            var full = seats.TryGetValue(pos, out var student);
            bool selected = _model.Selected == pos;
            tile.Classes.Set("accent", selected);
            if (marked.Contains(pos))
            {
                tile.BorderBrush = Brush.Parse("#ED933A");
                tile.BorderThickness = new Thickness(2);
            }
            else
            {
                tile.ClearValue(Button.BorderBrushProperty);
                tile.ClearValue(Button.BorderThicknessProperty);
            }
            tile.Focusable = tile.IsHitTestVisible = _editing || _pinning;
            tile.Opacity = full ? 1 : .65;
            var label = student?.Name ?? "空位";
            if (student != null && repeated.Contains(student.Name))
                label += "\n" + (student.Number ?? $"第 {Draft.Students.IndexOf(student) + 1} 人");
            if (Draft.IsFixed(pos)) label = "◆ " + label;
            tile.Content = new TextBlock
            {
                Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                FontSize = label.Length <= 3 ? 16 : 13
            };
            Avalonia.Automation.AutomationProperties.SetName(tile, $"第 {pos.Row + 1} 排第 {pos.Col + 1} 列 {label}");
        }
        Changed?.Invoke();
    }
}
