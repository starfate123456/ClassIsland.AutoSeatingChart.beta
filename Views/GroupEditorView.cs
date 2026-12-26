using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AutoSeatingChart.Views;

/// <summary>设置页的分组草稿。所有变更只在返回预览时交给排座编辑器。</summary>
internal sealed class GroupEditorView : Grid
{
    private readonly Grouping _model;
    private readonly StackPanel _list = new() { Spacing = 5, Margin = new Thickness(0, 0, 12, 0) };
    private readonly WrapPanel _members = new();
    private readonly TextBox _name = new() { Watermark = "组名", MaxLength = 12, Height = 36, Tag = "group-name" };
    private readonly TextBlock _hint = Label("");
    private readonly TextBlock _title = Label("小组与区域", 16);
    private readonly TextBlock _subtitle = Label("");
    private readonly Button _add, _delete, _less, _more, _even, _preview;
    private readonly List<Button> _chips = [];
    private readonly HashSet<string> _repeated;
    private readonly Action<Classroom?, bool> _complete;
    private int _current;
    private bool _confirmDelete, _confirmEven;

    public GroupEditorView(Classroom data, Action<Classroom?, bool> complete)
    {
        _complete = complete;
        _model = new Grouping(data);
        _repeated = data.Students.GroupBy(s => s.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        ColumnDefinitions = new ColumnDefinitions("298,*");
        RowDefinitions = new RowDefinitions("*,Auto");
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4, 8, 0) };
        var tools = Row(6);
        _add = ActionButton("添加组", Add);
        _delete = ActionButton("删除组", Delete);
        tools.Children.Add(_title);
        tools.Children.Add(_add);
        tools.Children.Add(_delete);
        left.Children.Add(tools);
        var groups = new ScrollViewer { Content = _list, Margin = new Thickness(0, 10, 0, 8) };
        SetRow(groups, 1);
        left.Children.Add(groups);
        var rename = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        _name.TextChanged += (_, _) =>
        {
            if (_model.Groups.Count == 0 || _model.Groups[_current].Name == (_name.Text ?? "").Trim()) return;
            _model.Rename(_current, _name.Text ?? "");
            UpdateGroups();
        };
        rename.Children.Add(_name);
        var width = Label("列宽");
        width.Margin = new Thickness(10, 0, 4, 0);
        _less = ActionButton("−", () => Resize(-1));
        _more = ActionButton("+", () => Resize(1));
        _less.Margin = new Thickness(0, 0, 4, 0);
        SetColumn(width, 1); SetColumn(_less, 2); SetColumn(_more, 3);
        rename.Children.Add(width);
        rename.Children.Add(_less);
        rename.Children.Add(_more);
        SetRow(rename, 2);
        left.Children.Add(rename);
        Children.Add(left);

        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(10, 4, 0, 0) };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _subtitle.TextWrapping = TextWrapping.Wrap;
        header.Children.Add(_subtitle);
        _even = ActionButton("按名单均分", Even);
        SetColumn(_even, 1);
        header.Children.Add(_even);
        right.Children.Add(header);
        var people = new ScrollViewer { Content = _members, Margin = new Thickness(0, 8, 0, 0) };
        SetRow(people, 1);
        right.Children.Add(people);
        SetColumn(right, 1);
        Children.Add(right);
        for (int i = 0; i < data.Students.Count; i++)
        {
            int index = i;
            var chip = new Button
            {
                Width = 82, MinHeight = 44, Margin = new Thickness(0, 0, 5, 5), Tag = $"member-{i}",
                HorizontalContentAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(8), Padding = new Thickness(2)
            };
            chip.Click += (_, _) => ToggleStudent(index);
            _chips.Add(chip);
            _members.Children.Add(chip);
        }
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 12, 0, 10) };
        var buttons = Row(8);
        _preview = ActionButton("预览均衡排座", () => Accept(true));
        _preview.Classes.Add("accent");
        buttons.Children.Add(_preview);
        buttons.Children.Add(ActionButton("只改分组", () => Accept(false)));
        buttons.Children.Add(ActionButton("取消", () => _complete(null, false)));
        footer.Children.Add(buttons);
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(12, 0, 0, 0);
        SetColumn(_hint, 1);
        footer.Children.Add(_hint);
        SetColumnSpan(footer, 2);
        SetRow(footer, 1);
        Children.Add(footer);
        SelectGroup(0);
    }

    private static StackPanel Row(int spacing) => new() { Orientation = Orientation.Horizontal, Spacing = spacing };
    private static TextBlock Label(string text, int size = 14) => new()
    {
        Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button ActionButton(string text, Action action)
    {
        var button = new Button
        {
            Content = text, MinHeight = 38, MinWidth = 38, Padding = new Thickness(10, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static Border Badge(ClassGroup group) => new()
    {
        Background = Brush.Parse(group.Color), CornerRadius = new CornerRadius(6),
        Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = group.Number.ToString(), FontSize = 12, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };

    private void SelectGroup(int index)
    {
        _current = index;
        _name.Text = _model.Groups.Count == 0 ? "" : _model.Groups[index].Name;
        UpdateGroups();
        UpdateChips();
        if (_list.Children.Count > 0) _list.Children[index].BringIntoView();
    }

    private void Add()
    {
        _model.Add();
        SelectGroup(_model.Groups.Count - 1);
        _hint.Text = "已添加小组并均分列宽，可用左下方的加减按钮调整。";
    }

    private void Delete()
    {
        if (!_confirmDelete && _model.MemberCount(_current) > 0)
        {
            _hint.Text = "再点一次「删除组」可确认。组员将变为未分组，名单保留。";
            _confirmDelete = true;
            _confirmEven = false;
            return;
        }
        _model.Remove(_current);
        SelectGroup(Math.Max(0, _current - 1));
    }

    private void Resize(int change)
    {
        if (_model.Resize(_current, change)) UpdateGroups();
    }

    private void Even()
    {
        if (!_confirmEven && _model.Students.Any(s => s.GroupId != null))
        {
            _hint.Text = "再次点击「按名单均分」会替换当前组员分配。";
            _confirmEven = true;
            _confirmDelete = false;
            return;
        }
        _model.AssignEvenly();
        UpdateGroups();
        UpdateChips();
    }

    private void ToggleStudent(int index)
    {
        var id = _model.Groups[_current].Id;
        _model.Assign(index, _model.Students[index].GroupId == id ? null : _current);
        UpdateGroups();
        UpdateChips();
    }

    private void UpdateGroups()
    {
        _confirmDelete = _confirmEven = false;
        int n = _model.Groups.Count;
        _add.IsEnabled = n < _model.Columns;
        _delete.IsEnabled = _name.IsEnabled = _even.IsEnabled = n > 0;
        _preview.IsEnabled = _model.Students.Any(s => s.GroupId != null);
        _less.IsEnabled = n > 1 && _model.Zone(_current).ColStart < _model.Zone(_current).ColEnd;
        _more.IsEnabled = n > 1 && _model.Columns - n > _model.Zone(_current).ColEnd - _model.Zone(_current).ColStart;
        _list.Children.Clear();
        int over = 0;
        for (int i = 0; i < n; i++)
        {
            int index = i;
            var g = _model.Groups[i];
            int count = _model.MemberCount(i), capacity = _model.Capacity(i);
            over += Math.Max(0, count - capacity);
            var info = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            info.Children.Add(Badge(g));
            var stack = new StackPanel { Margin = new Thickness(9, 0, 4, 0) };
            var title = Label(g.Name);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(title);
            stack.Children.Add(Label(_model.Zone(i).Describe(), 12));
            SetColumn(stack, 1);
            info.Children.Add(stack);
            var stats = Label(count > capacity ? $"{count} 人 / {capacity} 座\n超出 {count - capacity} 人" : $"{count} 人 / {capacity} 座", 13);
            SetColumn(stats, 2);
            info.Children.Add(stats);
            var button = new Button
            {
                Content = info, MinHeight = 52, Tag = $"group-{i}",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(8)
            };
            button.Classes.Set("accent", i == _current);
            button.Click += (_, _) => SelectGroup(index);
            _list.Children.Add(button);
        }
        int unassigned = _model.Students.Count(s => s.GroupId == null);
        _subtitle.Text = n > 0 ? $"点姓名加入「{_model.Groups[_current].Name}」，再点移出　·　未分组 {unassigned} 人" : "先添加一个小组，或选择「只改分组」清空组别。";
        _hint.Text = over > 0 ? $"本区坐不下的 {over} 人会优先安排到最近的空座，所属小组不变。"
            : "未分组的学生会安排在剩余座位。预览后还需保存。";
    }

    private void UpdateChips()
    {
        for (int i = 0; i < _chips.Count; i++)
        {
            var student = _model.Students[i];
            var chip = _chips[i];
            chip.IsEnabled = _model.Groups.Count > 0;
            var group = _model.Groups.FirstOrDefault(g => g.Id == student.GroupId);
            var content = Row(4);
            if (group != null) content.Children.Add(Badge(group));
            string display = student.Name;
            if (_repeated.Contains(display)) display += "\n" + (student.Number ?? $"第{i + 1}人");
            var name = Label(display, display.Length <= 3 ? 15 : 12);
            name.TextAlignment = TextAlignment.Center;
            name.MaxWidth = group == null ? 74 : 48;
            name.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(name);
            chip.Content = content;
            chip.Classes.Set("accent", group != null && group.Id == _model.Groups[_current].Id);
            var description = $"{display} · {group?.Name ?? "未分组"}";
            ToolTip.SetTip(chip, description);
            Avalonia.Automation.AutomationProperties.SetName(chip, description);
        }
    }

    private void Accept(bool arrange)
    {
        var data = _model.Build();
        if (data.Validate() is { } error) { _hint.Text = error; return; }
        _complete(data, arrange);
    }
}
