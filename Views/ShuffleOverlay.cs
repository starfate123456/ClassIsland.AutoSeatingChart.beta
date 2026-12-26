using AutoSeatingChart.Seating;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AutoSeatingChart.Views;

/// <summary>从已排版好的姓名卡取图，只计算绘制轨迹，绝不写入座位方案。</summary>
internal sealed class ShuffleOverlay : Control, IDisposable
{
    private sealed record Card(Rect Source, Point From, Point To, double Phase, double Ring, double Delay);
    private readonly List<Card> _cards = [];
    private readonly List<Rect> _fixed = [];
    private RenderTargetBitmap? _sheet;
    private double _time;

    public ShuffleOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Margin = new Thickness(21, 0);
    }

    public bool Begin(Grid seats, Dictionary<SeatId, Border> tiles, Classroom room)
    {
        Dispose();
        if (room.CurrentPlan == null || seats.Bounds.Width < 1 || seats.Bounds.Height < 1) return false;
        var rects = new Dictionary<SeatId, Rect>();
        foreach (var (seat, tile) in tiles)
        {
            if (tile.TranslatePoint(default, seats) is not { } origin || tile.Bounds.Width < 1) return false;
            rects.Add(seat, new Rect(origin, tile.Bounds.Size));
        }
        var previous = room.Backups.LastOrDefault()?.Plan.Assignments.ToDictionary(a => a.StudentId, a => a.Seat);
        int total = room.Students.Count;
        var active = room.CurrentPlan.Assignments.OrderBy(a => a.Seat.Row).ThenBy(a => a.Seat.Col).ToArray();
        if (active.Any(a => !rects.ContainsKey(a.Seat))) return false;
        var seed = new Random(room.CurrentPlan.Id.GetHashCode());
        var order = Enumerable.Range(0, total).ToArray();
        seed.Shuffle(order);
        for (int i = 0; i < total; i++)
        {
            var entry = active[i];
            var destination = rects[entry.Seat];
            if (room.IsFixed(entry.Seat))
            {
                _fixed.Add(destination);
                continue;
            }
            var source = previous != null && previous.TryGetValue(entry.StudentId, out var old) && rects.TryGetValue(old, out var original)
                ? original : rects[active[order[i]].Seat];
            double phase = order[i] * Math.PI * (3 - Math.Sqrt(5));
            double ring = .22 + .78 * Math.Sqrt((order[i] + .5) / total);
            _cards.Add(new Card(destination, source.Center, destination.Center, phase, ring, i / (double)total * .09));
        }
        _sheet = new RenderTargetBitmap(PixelSize.FromSizeWithDpi(seats.Bounds.Size, new Vector(96, 96)));
        _sheet.Render(seats);
        ShowAt(0);
        return true;
    }

    public void ShowAt(double progress)
    {
        _time = progress;
        InvalidateVisual();
    }

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public override void Render(DrawingContext context)
    {
        if (_sheet == null) return;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        foreach (var card in _cards)
        {
            double gather = Ease((_time - .4 * card.Delay) / .33);
            double spin = Ease((_time - .13) / .63);
            double land = Ease((_time - .56 - card.Delay) / .35);
            double mix = gather * (1 - land);
            double phase = card.Phase + 2 * Math.PI * spin * (1.55 - .55 * card.Ring);
            double radius = card.Ring * (.8 + .20 * Math.Cos(phase * 2 - _time * 7));
            var orbit = new Point(center.X + radius * center.X * .62 * Math.Cos(phase),
                center.Y + radius * center.Y * .76 * Math.Sin(phase));
            var x = card.From.X * (1 - gather) + orbit.X * mix + card.To.X * land;
            var y = card.From.Y * (1 - gather) + orbit.Y * mix + card.To.Y * land;
            double scale = 1 - mix * (.57 - .15 * card.Ring);
            double width = card.Source.Width * scale, height = card.Source.Height * scale;
            var dest = new Rect(-width / 2, -height / 2, width, height);
            var matrix = Matrix.CreateRotation(.22 * mix * Math.Sin(phase)) * Matrix.CreateTranslation(x, y);
            using (context.PushTransform(matrix)) context.DrawImage(_sheet, card.Source, dest);
        }
        foreach (var rect in _fixed) context.DrawImage(_sheet, rect, rect);
    }

    public void Dispose()
    {
        _sheet?.Dispose();
        _sheet = null;
        _cards.Clear();
        _fixed.Clear();
        InvalidateVisual();
    }
}
