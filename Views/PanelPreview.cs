using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AutoSeatingChart.Views;

/// <summary>仅绘制插件自身内容。一次排版后缓存，动画期间分行绘制，不重复栅格化文字。</summary>
internal sealed class PanelPreview : Control, IDisposable
{
    private RenderTargetBitmap? _image;
    private double _progress;
    private int _rows;
    internal RenderTargetBitmap? Image => _image;
    internal int RowCount => _rows;
    public bool Ready => _image != null;

    public void Capture(SeatingPanel source, int rows)
    {
        var size = source.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var scale = Math.Min(1, 1800 / size.Width);
        var pixels = PixelSize.FromSizeWithDpi(size, new Vector(96 * scale, 96 * scale));
        _image = new RenderTargetBitmap(pixels, new Vector(96 * scale, 96 * scale));
        source.RenderPreview(_image);
        _rows = rows;
    }

    public void ShowAt(double t)
    {
        _progress = t;
        Opacity = t <= .20 || t >= 1 ? 0 : 1;
        if (Opacity > 0) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_image == null || Opacity == 0) return;
        var width = Bounds.Width;
        var height = Bounds.Height;
        void Draw(double start, double end, double opacity)
        {
            if (opacity <= 0 || end <= start) return;
            var band = new Rect(0, start, width, end - start);
            var scale = _image.Dpi.X / 96;
            var src = new Rect(0, start * scale, width * scale, (end - start) * scale);
            using (context.PushOpacity(opacity)) context.DrawImage(_image, src, band);
        }
        var k = Math.Clamp((_progress - .20) / .53, 0, 1);
        double fade = k * k * (3 - 2 * k);
        if (_rows == 0 || height <= 144)
        {
            Draw(0, height, fade);
            return;
        }
        Draw(0, 72, fade);
        double rowHeight = (height - 144) / _rows;
        for (int i = 0; i < _rows; i++)
            Draw(72 + i * rowHeight, 72 + (i + 1) * rowHeight,
                fade * SeatingPanel.RowOpacity(i, _rows, _progress));
        Draw(height - 72, height, fade);
    }

    public void Dispose()
    {
        _image?.Dispose();
        _image = null;
        Opacity = 0;
        InvalidateVisual();
    }
}
