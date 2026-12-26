using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static AutoSeatingChart.Views.IslandMotion;

namespace AutoSeatingChart.Views;

/// <summary>原课表各段先相连，外轮廓向两侧和下方长开。文字保持原始长宽比。</summary>
internal sealed class IslandSurface : Control
{
    private readonly IBrush _paper = SeatingPanel.CreatePaper(false);
    private readonly Pen _edge = new(Brush.Parse("#D9FFFFFF"), 1.5);
    private IslandSource? _source;
    private PanelPreview? _preview;
    private Rect _start, _imageArea, _frame;
    private Rect[] _parts = [];
    private double _t;

    public double ScaleX => _frame.Width / Width;
    public double ScaleY => _frame.Height / Height;

    public IslandSurface()
    {
        IsHitTestVisible = false;
        Opacity = 0;
    }

    public void Begin(IslandSource source, PixelPoint stage, double scale, PanelPreview preview)
    {
        _source = source;
        _preview = preview;
        Rect Local(PixelRect box) => new((box.X - stage.X) / scale, (box.Y - stage.Y) / scale,
            box.Width / scale, box.Height / scale);
        _start = Local(source.Bounds);
        _imageArea = Local(source.ImageArea);
        _parts = source.Parts.Select(Local).ToArray();
    }

    public void ShowAt(double t)
    {
        _t = t;
        _frame = Frame(_start, new Size(Width, Height), t);
        Opacity = _source == null || t <= 0 || t >= 1 ? 0 : Phase(t, 0, .075);
        if (_preview?.Ready != true) Opacity *= 1 - Phase(t, .78, 1);
        if (Opacity > 0) InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (_source is not { } source || Opacity <= 0) return;
        double join = Phase(_t, 0, .205);
        double paper = Phase(_t, .205, .46);
        double radius = Math.Min(Math.Min(_frame.Width, _frame.Height) * .5, 23 + 12 * (1 - paper));
        if (join < 1 && _parts.Length > 1)
        {
            foreach (var part in _parts)
            {
                var r = Blend(part, _frame, join, join);
                double corner = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
                dc.DrawRectangle(source.Tint, null, r, corner, corner);
            }
        }
        else dc.DrawRectangle(source.Tint, null, _frame, radius, radius);

        if (paper > 0 && (join >= 1 || _parts.Length == 1))
        {
            using (dc.PushOpacity(paper))
                dc.DrawRectangle(_paper, _edge, _frame, radius, radius);
        }
        double exit = Phase(_t, .09, .296);
        if (source.Image is { } image && exit < 1)
        {
            // 原位置接续，文字同比例收拢，不随外壳横向拉伸。
            double k = 1 - .065 * exit;
            var dest = new Rect(_start.Center.X + (_imageArea.X - _start.Center.X) * k,
                _start.Center.Y + (_imageArea.Y - _start.Center.Y) * k - 5 * exit,
                _imageArea.Width * k, _imageArea.Height * k);
            using (dc.PushClip(_start))
            using (dc.PushOpacity(1 - exit))
                dc.DrawImage(image, new Rect(0, 0, image.PixelSize.Width, image.PixelSize.Height), dest);
        }
        if (_t <= .26 || _preview?.Image == null) return;
        using (dc.PushClip(new RoundedRect(_frame, radius)))
            DrawBands(dc, _preview);
    }

    private void DrawBands(DrawingContext dc, PanelPreview preview)
    {
        var image = preview.Image!;
        double width = Width, height = Height;
        double k = _frame.Width / width;
        double pixels = image.Dpi.X / 96;
        void Band(double top, double bottom, double alpha)
        {
            if (alpha <= 0 || top * k > _frame.Bottom || bottom * k <= _frame.Y) return;
            // DrawImage 的源坐标为位图像素，目标坐标为 DIP。整行等比进场，两侧名字保持完整。
            var src = new Rect(0, top * pixels, width * pixels, (bottom - top) * pixels);
            var dst = new Rect(_frame.X, top * k + 6 * (1 - alpha), _frame.Width, (bottom - top) * k);
            double seen = Math.Min(dst.Bottom - _frame.Y, _frame.Bottom - dst.Top) / dst.Height;
            if (top > 0 && bottom < height) alpha *= Phase(seen, .5, 1);
            using (dc.PushOpacity(alpha)) dc.DrawImage(image, src, dst);
        }

        int rows = preview.RowCount;
        if (rows == 0 || height <= 144 || _t >= .925)
        {
            Band(0, height, Phase(_t, .25, .55));
            return;
        }
        Band(0, 72, Phase(_t, .26, .435));
        double step = (height - 144) / rows;
        for (int i = 0; i < rows; i++)
            Band(72 + step * i, 72 + step * (i + 1), Row(i, rows, _t));
        Band(height - 72, height, Phase(_t, .69, .925));
    }

    public void Reset()
    {
        Opacity = 0;
        _source?.Dispose();
        _source = null;
        _preview = null;
        _parts = [];
        InvalidateVisual();
    }
}
