using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AutoSeatingChart.Views;

/// <summary>只读座位表。用最终尺寸预排内容，动画过程中仅裁切，避免反复挤压姓名。</summary>
internal sealed partial class SeatingPanel : Grid
{
    private static readonly IBrush Ink = Brush.Parse("#142D4B");
    private static readonly IBrush Blue = Brush.Parse("#235CB9");
    private readonly Border _paper = new()
    {
        CornerRadius = new CornerRadius(23), BorderBrush = Brush.Parse("#E0FFFFFF"),
        BorderThickness = new Thickness(1.5)
    };
    public Button HideChart { get; } = new()
    {
        Content = "完全隐藏", FontSize = 16, MinWidth = 104, Height = 46, Focusable = false,
        Foreground = Ink, Background = Brush.Parse("#94FFFFFF"), BorderBrush = Brush.Parse("#BCD0E6"),
        HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(14)
    };

    public void SetMaterial(bool glass) => _paper.Background = CreatePaper(glass);

    public static IBrush CreatePaper(bool glass)
    {
        return new LinearGradientBrush
        {
            StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
            GradientStops = new GradientStops
            {
                new(Color.Parse(glass ? "#DBE4F1FF" : "#DFEEFF"), 0),
                new(Color.Parse(glass ? "#CCF3F8FF" : "#F2F7FF"), .48),
                new(Color.Parse(glass ? "#DADDECEB" : "#E1EEEF"), 1)
            }
        };
    }
    private readonly List<Grid> _rows = [];
    private readonly Grid _seats = new();
    private readonly Dictionary<SeatId, Border> _tiles = [];
    public ShuffleOverlay Shuffle { get; } = new();
    private readonly TextBlock _count = Text("", 16);
    private readonly TextBlock _message = Text("", 20);
    private readonly TextBlock _note = Text("", 15);
    public Button Collapse { get; } = new()
    {
        Content = "收起", FontSize = 18, MinWidth = 108, Height = 48,
        Background = Blue, Foreground = Brushes.White, CornerRadius = new CornerRadius(12),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
    };

    public SeatingPanel()
    {
        RowDefinitions = new RowDefinitions("72,*,72");
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        SetMaterial(false);
        SetRowSpan(_paper, 3);
        Children.Add(_paper);
        var top = new Grid { Margin = new Thickness(24, 0) };
        var title = Text("座位表", 23);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.FontWeight = FontWeight.SemiBold;
        top.Children.Add(title);
        var teacher = Text("讲　台", 18);
        teacher.FontWeight = FontWeight.SemiBold;
        teacher.Foreground = Blue;
        top.Children.Add(new Border
        {
            Background = Brush.Parse("#D6FFFFFF"), CornerRadius = new CornerRadius(19),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.White,
            Height = 38, Width = 142, Child = teacher,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
        });
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(_count);
        Children.Add(top);
        SetRow(_seats, 1);
        Children.Add(_seats);
        SetRow(Shuffle, 1);
        Children.Add(Shuffle);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.Margin = new Thickness(32);
        SetRow(_message, 1);
        Children.Add(_message);
        var footer = new Grid { Margin = new Thickness(24, 0) };
        _note.Foreground = Brush.Parse("#526981");
        _note.HorizontalAlignment = HorizontalAlignment.Left;
        footer.Children.Add(_note);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Children = { HideChart, Collapse }
        };
        footer.Children.Add(actions);
        SetRow(footer, 2);
        Children.Add(footer);
    }

    private static TextBlock Text(string text, double size) => new()
    {
        Text = text, FontSize = size, Foreground = Ink, TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    public void Prepare(Classroom data, double width, double height, string? notice)
    {
        Width = width;
        Height = height;
        _rows.Clear();
        _tiles.Clear();
        Shuffle.Dispose();
        _seats.Opacity = data.Rotation is { Pending: not null } ? 0 : 1;
        _seats.Children.Clear();
        _count.Text = $"{data.Students.Count} 人";
        _note.MaxWidth = Math.Max(1, width - 308);
        _note.TextTrimming = TextTrimming.CharacterEllipsis;
        _note.Text = data.CurrentPlan?.Name ?? "";
        _message.Text = notice ?? (data.Students.Count == 0
            ? "请在 ClassIsland 设置中打开「自动座位表」\n粘贴学生名单，点击「保存并应用」后即可查看。"
            : "");
        if (data.Students.Count == 0) return;
        if (notice != null) _message.Text = "";
        var assigned = data.DisplaySeats();
        double slotWidth = (width - 36) / data.Cols;
        double slotHeight = (height - 144) / data.Rows;
        double aisle = Math.Clamp(Math.Round(slotWidth * .18), 8, 32);
        int aisles = (data.Cols - 1) / 2;
        double spacing = aisles * aisle + (data.Cols - 1 - aisles) * 6;
        double cellWidth = (width - 42 - spacing) / data.Cols - 10;
        double cellHeight = slotHeight - 14;
        if (cellWidth < 12 || cellHeight < 16) { TooSmall(); return; }
        double font = Math.Clamp(Math.Min(cellHeight * .54, cellWidth / 3.35), 12, 42);
        _seats.Margin = new Thickness(21, 0);
        _seats.RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("*", data.Rows)));
        for (int r = 0; r < data.Rows; r++)
        {
            var row = new Grid();
            for (int column = 0; column < data.Cols; column++)
            {
                if (column > 0)
                    row.ColumnDefinitions.Add(new ColumnDefinition(column % 2 == 0 ? aisle : 6, GridUnitType.Pixel));
                row.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            }
            SetRow(row, r);
            _rows.Add(row);
            _seats.Children.Add(row);
            for (int c = 0; c < data.Cols; c++)
            {
                var id = new SeatId(r, c);
                if (data.UnavailableSeats.Contains(id)) continue;
                bool filled = assigned.TryGetValue(id, out var student);
                var tile = new Border
                {
                    Background = filled ? Brush.Parse("#F7FFFFFF") : Brush.Parse("#34FFFFFF"),
                    BorderBrush = filled ? Brushes.White : Brush.Parse("#94FFFFFF"), BorderThickness = new Thickness(1),
                    BoxShadow = filled ? BoxShadows.Parse("0 2 5 0 #16275782") : default,
                    CornerRadius = new CornerRadius(14),
                    Margin = new Thickness(0, 4)
                };
                if (student != null)
                {
                    var name = Text(student.Name, font);
                    // 先以自然宽度测量。四字名可用略小的字号保持单行。
                    name.Measure(Size.Infinity);
                    var single = Math.Floor(font * cellWidth / Math.Max(1, name.DesiredSize.Width));
                    if (single >= Math.Max(12, font * .76)) name.FontSize = Math.Min(font, single);
                    name.TextWrapping = TextWrapping.Wrap;
                    while (true)
                    {
                        name.LineHeight = Math.Ceiling(name.FontSize * 1.22);
                        name.Measure(new Size(cellWidth, double.PositiveInfinity));
                        if (name.DesiredSize.Height <= Math.Min(cellHeight, 2 * name.LineHeight) &&
                            name.DesiredSize.Width <= cellWidth) break;
                        if (name.FontSize <= 12) { TooSmall(); return; }
                        name.FontSize = Math.Max(12, name.FontSize - 1);
                    }
                    tile.Child = name;
                }
                _tiles[id] = tile;
                SetColumn(tile, 2 * c);
                row.Children.Add(tile);
            }
        }
    }

    public void PrepareExport(Classroom room, double width, double height)
    {
        Prepare(room with { Rotation=null }, width, height, null);
        HideChart.IsVisible = Collapse.IsVisible = false;
        _note.MaxWidth = width - 60;
        Reveal(1);
    }

    public bool HasSeats => _rows.Count > 0;

    public bool BeginShuffle(Classroom data)
    {
        Reveal(1);
        _seats.Opacity = 1;
        bool ok = Shuffle.Begin(_seats, _tiles, data);
        if (ok)
        {
            _seats.Opacity = 0;
            _note.Text = "正在公布新座位…";
        }
        return ok;
    }

    public void EndShuffle(string? label, bool show)
    {
        Shuffle.Dispose();
        _seats.Opacity = show ? 1 : 0;
        _note.Text = label ?? "";
    }

    private void TooSmall()
    {
        _rows.Clear();
        _seats.Children.Clear();
        _message.Text = "当前空间不足以显示全部姓名，请在「自动座位表」设置中扩大面板或调整布局。";
    }

    public void RenderPreview(Avalonia.Media.Imaging.RenderTargetBitmap target)
    {
        Reveal(1);
        target.Render(this);
    }

    public static double RowOpacity(int index, int count, double progress)
    {
        double start = .39 + .26 * index / Math.Max(1, count - 1);
        var t = Math.Clamp((progress - start) / .35, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public void Reveal(double progress)
    {
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].Opacity = RowOpacity(i, _rows.Count, progress);
    }
}
