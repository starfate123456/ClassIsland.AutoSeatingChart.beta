using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;

namespace AutoSeatingChart.Views;

[SettingsPageInfo("classisland.autoseatingchart", "自动座位表")]
public sealed class ClassroomSettingsPage : SettingsPageBase
{
    private readonly ClassroomStore _store;
    private readonly TextBox _roster = new()
    {
        AcceptsReturn = true, Height = 240, Watermark = "每行一人，如 林夏，001",
        FontSize = 16
    };
    private readonly TextBlock _summary = Label("");
    private readonly TextBlock _status = Label("");
    private readonly TextBlock _rowsValue = Label("");
    private readonly TextBlock _colsValue = Label("");
    private readonly TextBlock _sizeValue = Label("");
    private readonly UniformGrid _seats = new();
    private readonly HashSet<SeatId> _blocked;
    private int _rows, _cols, _percent;
    private bool _confirmReset;
    private readonly Grid _panel;
    private readonly ScrollViewer _configuration;
    private readonly Button _arrange;
    private readonly Button _rotation;
    private readonly Button _show = new() {Content="显示悬浮按钮", MinHeight=40};
    private readonly TextBlock _rotationSummary = Label("");
    private Guid? _editedPlan;
    private readonly Grid _footer;
    private SeatEditorView? _editor;

    public ClassroomSettingsPage(ClassroomStore store)
    {
        _store = store;
        var data = store.Current;
        _rows = data.Rows;
        _cols = data.Cols;
        _percent = data.PanelPercent;
        _blocked = [.. data.UnavailableSeats];
        _roster.Text = data.ExportRoster();
        _roster.TextChanged += (_, _) => RefreshSummary();
        var settings = new WrapPanel();
        settings.Children.Add(Stepper("排数", _rowsValue, d =>
        {
            _rows = Math.Clamp(_rows + d, 1, Classroom.MaxDimension);
            RebuildLayout();
        }));
        settings.Children.Add(Stepper("列数", _colsValue, d =>
        {
            _cols = Math.Clamp(_cols + d, 1, Classroom.MaxDimension);
            RebuildLayout();
        }));
        settings.Children.Add(Stepper("面板大小", _sizeValue, d =>
        {
            _percent = Math.Clamp(_percent + 2 * d, Classroom.MinPercent, Classroom.MaxPercent);
            RefreshSummary();
        }));
        var save = new Button
        {
            Content = "保存并应用", MinHeight = 44, MinWidth = 132,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        save.Classes.Add("accent");
        save.Click += (_, _) => Save();
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*"), Margin = new Thickness(0, 12, 0, 8) };
        _footer = footer;
        footer.Children.Add(save);
        _arrange = new Button { Content = "排座与换座", MinHeight = 44, Margin = new Thickness(8, 0, 0, 0) };
        _arrange.Click += (_, _) => SwitchMode();
        Grid.SetColumn(_arrange, 1);
        footer.Children.Add(_arrange);
        _rotation = new Button { Content = "多周轮换", MinHeight = 44, Margin = new Thickness(8, 0, 0, 0) };
        _rotation.Click += (_, _) => ShowRotation();
        Grid.SetColumn(_rotation, 2);
        footer.Children.Add(_rotation);
        _status.Margin = new Thickness(14, 0, 0, 0);
        Grid.SetColumn(_status, 3);
        footer.Children.Add(_status);
        var manage = new Button {Content="方案管理", MinHeight=40};
        manage.Click += (_,_) => Tools(true);
        var display = new Button {Content="外观与交互", MinHeight=40};
        display.Click += (_,_) => Tools(false);
        _show.Classes.Add("accent");
        _show.Click += (_,_) => store.Appearance.Update(store.Appearance.Value with {Hidden=false});
        var top = new DockPanel {LastChildFill=true};
        var commands = new StackPanel
        {
            Orientation=Orientation.Horizontal,Spacing=8,Children={_show,manage,display}
        };
        DockPanel.SetDock(commands,Dock.Right);
        top.Children.Add(commands);
        top.Children.Add(_rotationSummary);
        var roster = new StackPanel
        {
            Spacing=8, Children={ Heading("学生名单"), Label("每行一人，重名请填写「姓名，学号」。"), _roster, _summary }
        };
        var layout = new StackPanel
        {
            Spacing=6, Children={ Heading("教室布局"), settings,
                Label("上方靠近讲台。点座位标记为不可用，再点恢复。普通空位无需标记。"), _seats }
        };
        var form = new Grid
        {
            ColumnDefinitions=new ColumnDefinitions("*,2*"), RowDefinitions=new RowDefinitions("Auto,Auto"),
            Children={roster,layout}
        };
        void ArrangeForm(double w)
        {
            bool wide = w>=770;
            Grid.SetColumnSpan(roster,wide ? 1 : 2);
            Grid.SetColumn(layout,wide ? 1 : 0);
            Grid.SetColumnSpan(layout,wide ? 1 : 2);
            Grid.SetRow(layout,wide ? 0 : 1);
            roster.Margin=new Thickness(0,0,wide ? 22 : 0,0);
            _roster.Height=wide ? 244 : 140;
        }
        ArrangeForm(900);
        form.SizeChanged+=(_,e)=>ArrangeForm(e.NewSize.Width);
        var body = new StackPanel
        {
            Spacing=7, Children=
            {
                top, form,
                Label("点「排座与换座」调整同桌、固定座位或设置小组。点「多周轮换」可提前排好整个学期。")
            }
        };
        _panel = new Grid { Margin = new Thickness(14, 0, 14, 4), RowDefinitions = new RowDefinitions("*,Auto") };
        body.Margin = new Thickness(0, 0, 14, 8);
        _configuration = new ScrollViewer { Content = body };
        _panel.Children.Add(_configuration);
        Grid.SetRow(footer, 1);
        _panel.Children.Add(footer);
        Content = _panel;
        RebuildLayout();
        _status.Text = store.Notice;
        AttachedToVisualTree += (_, _) => { _store.Changed += RefreshRotation; store.Appearance.Changed += RefreshRotation; RefreshRotation(); };
        DetachedFromVisualTree += (_, _) => { _store.Changed -= RefreshRotation; store.Appearance.Changed -= RefreshRotation; };
    }

    private void RefreshRotation()
    {
        var data = _store.Current;
        _show.IsVisible = _store.Appearance.Value.Hidden;
        _rotationSummary.Text = data.Rotation?.Describe(data, RotationClock.Today) ?? "班级与座位";
    }

    private void Tools(bool archive)
    {
        _configuration.IsVisible=_footer.IsVisible=false;
        Control? page=null;
        void Back(bool imported)
        {
            _panel.Children.Remove(page!);
            _configuration.IsVisible=_footer.IsVisible=true;
            if (imported)
            {
                var data=_store.Current;
                _rows=data.Rows; _cols=data.Cols; _percent=data.PanelPercent;
                _blocked.Clear(); _blocked.UnionWith(data.UnavailableSeats);
                _roster.Text=data.ExportRoster();
                RebuildLayout();
            }
            RefreshSummary();
            RefreshRotation();
        }
        page = archive ? new ArchiveView(_store, Back) : new AppearanceView(_store.Appearance,()=>Back(false));
        _panel.Children.Add(page);
    }

    private void ShowRotation()
    {
        try
        {
            _store.CheckDate(RotationClock.Today);
            var current = _store.Current;
            var draft = Draft().KeepCompatiblePlan(current) with
            {
                RecentSeats = current.RecentSeats, Rounds = current.Rounds
            };
            if (current.Rotation?.Schedule.Matches(draft) == true)
                draft = draft with { Rotation = current.Rotation };
            if (draft.Validate() is { } issue) { _status.Text = issue; return; }
            if (draft.Students.Count == 0) { _status.Text = "请先粘贴学生名单。"; return; }
            _configuration.IsVisible = _footer.IsVisible = false;
            RotationView? page = null;
            page = new RotationView(_store, draft, () =>
            {
                _panel.Children.Remove(page!);
                _configuration.IsVisible = _footer.IsVisible = true;
                RefreshSummary();
                RefreshRotation();
            });
            _panel.Children.Add(page);
        }
        catch (FormatException ex) { _status.Text = ex.Message; }
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0)
    };

    private static StackPanel Stepper(string caption, TextBlock value, Action<int> change)
    {
        var minus = new Button { Content = "−", Width = 36, Height = 38, HorizontalContentAlignment = HorizontalAlignment.Center };
        var plus = new Button { Content = "+", Width = 36, Height = 38, HorizontalContentAlignment = HorizontalAlignment.Center };
        minus.Click += (_, _) => change(-1);
        plus.Click += (_, _) => change(1);
        value.Width = 38;
        value.TextAlignment = TextAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 4), Spacing = 3,
            Children = { Label(caption), minus, value, plus }
        };
    }

    private void RebuildLayout()
    {
        _seats.Children.Clear();
        _seats.Columns = _cols;
        _seats.Rows = _rows;
        for (int r = 0; r < _rows; r++)
        for (int c = 0; c < _cols; c++)
        {
            var id = new SeatId(r, c);
            var text = $"{r + 1}·{c + 1}";
            var button = new ToggleButton
            {
                Content = _blocked.Contains(id) ? "×" : text, IsChecked = _blocked.Contains(id),
                Padding = new Thickness(0), MinWidth = 0, MinHeight = 38, Margin = new Thickness(c>0 && c%2==0 ? 8 : 2, 2, c<_cols-1 && c%2==1 ? 8 : 2, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            button.Click += (_, _) =>
            {
                if (button.IsChecked == true) _blocked.Add(id);
                else _blocked.Remove(id);
                button.Content = button.IsChecked == true ? "×" : text;
                RefreshSummary();
            };
            _seats.Children.Add(button);
        }
        RefreshSummary();
    }

    private Classroom Draft() => new()
    {
        Rows = _rows, Cols = _cols, PanelPercent = _percent,
        UnavailableSeats = _blocked.Where(s => s.Row < _rows && s.Col < _cols).ToHashSet(),
        FixedSeats = _store.Current.FixedSeats,
        Groups = _store.Current.Groups, Zones = Grouping.Repartition(_store.Current, _cols),
        Students = _store.Current.ParseRoster(_roster.Text ?? "")
    };

    private void RefreshSummary()
    {
        _rowsValue.Text = _rows.ToString();
        _colsValue.Text = _cols.ToString();
        _sizeValue.Text = $"{_percent}%";
        _confirmReset = false;
        _status.Text = _store.Notice;
        try
        {
            var draft = Draft();
            var duplicates = draft.Students.GroupBy(s => s.Name).Count(g => g.Count() > 1);
            var pins = draft.FixedSeats.Count == 0 ? "" : $"　·　已固定 {draft.FixedSeats.Count} 人";
            var groups = draft.Groups.Count == 0 ? "" : $"　·　{draft.Groups.Count} 组，{draft.Students.Count(s => s.GroupId == null)} 人未分组" +
                (_store.Current.Cols == _cols ? "" : "，将重新均分各组列宽");
            _summary.Text = draft.Validate() ?? $"{draft.Students.Count} 人　·　{draft.Capacity} 个可用座位" + pins + groups +
                (duplicates > 0 ? $"　·　有 {duplicates} 组重名，已分别保留" : "");
        }
        catch (FormatException ex) { _summary.Text = ex.Message; }
    }

    private void SwitchMode()
    {
        _confirmReset = false;
        if (_editor != null)
        {
            _panel.Children.Remove(_editor);
            _editor = null;
            _rotation.IsVisible = true;
            _configuration.IsVisible = true;
            _arrange.Content = "排座与换座";
            RefreshSummary();
            return;
        }
        try
        {
            var draft = Draft().KeepCompatiblePlan(_store.Current);
            if (draft.Validate() is { } problem) { _status.Text = problem; return; }
            if (draft.Students.Count == 0) { _status.Text = "请先粘贴名单。"; return; }
            SetEditor(draft);
            _status.Text = draft.CurrentPlan == null && _store.Current.Students.Count > 0
                ? "名单或布局已变，正在预览新座次。" : _store.Notice;
        }
        catch (FormatException ex) { _status.Text = ex.Message; }
    }

    private void SetEditor(Classroom draft)
    {
        if (_editor != null) _panel.Children.Remove(_editor);
        _configuration.IsVisible = false;
        _rotation.IsVisible = false;
        _editedPlan = _store.Current.CurrentPlan?.Id;
        _arrange.Content = "返回设置";
        _editor = new SeatEditorView(draft);
        _editor.EditGroups += ShowGroups;
        _editor.Changed += () =>
        {
            _arrange.Content = _editor.HasChanges ? "放弃并返回" : "返回设置";
            _status.Text = _editor.HasChanges ? "预览尚未保存" : _store.Notice;
        };
        _panel.Children.Add(_editor);
    }

    private void ShowGroups()
    {
        if (_editor == null) return;
        var editor = _editor;
        editor.IsVisible = _footer.IsVisible = false;
        GroupEditorView? groups = null;
        groups = new GroupEditorView(editor.Draft, (next, arrange) =>
        {
            _panel.Children.Remove(groups!);
            editor.IsVisible = _footer.IsVisible = true;
            if (next != null) editor.ChangeGroups(next, arrange);
        });
        _panel.Children.Add(groups);
    }

    private void Save()
    {
        try
        {
            if (_editor != null && _editedPlan != _store.Current.CurrentPlan?.Id)
            { _status.Text = "轮换已更新，请返回设置后重新编辑。"; return; }
            var draft = _editor?.Draft ?? Draft().KeepCompatiblePlan(_store.Current);
            if (draft.Validate() is { } problem) { _status.Text = problem; return; }
            if (!_confirmReset && draft.CurrentPlan == null && _store.Current.Students.Count > 0)
            {
                _confirmReset = true;
                _status.Text = draft.Students.Count == 0 ? "名单为空。再次点击保存将清空原名单。"
                    : "名单或布局已变。再点一次保存会按名单重新排座，也可以先预览。";
                return;
            }
            _confirmReset = false;
            if (_store.Save(draft) is { } error) { _status.Text = error; return; }
            if (_editor != null) SetEditor(_store.Current);
            _status.Text = _store.Current.Rotation is {Paused:true} old && !old.Schedule.Matches(_store.Current)
                ? "已保存，原轮换已暂停。请重新生成计划。"
                : $"已保存 · {draft.Students.Count} 人，{draft.Rows} 排 {draft.Cols} 列";
        }
        catch (FormatException ex) { _status.Text = ex.Message; }
    }
}
