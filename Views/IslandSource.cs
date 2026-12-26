using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AutoSeatingChart.Views;

/// <summary>只读取当前屏幕课表的公开视觉树。宿主主题相关的控件名集中在这里。</summary>
internal sealed class IslandSource : IDisposable
{
    public required PixelRect Bounds { get; init; }
    public required PixelRect[] Parts { get; init; }
    public required string Kind { get; init; }
    public PixelRect ImageArea { get; init; }
    public RenderTargetBitmap? Image { get; private set; }
    public IBrush Tint { get; init; } = Brush.Parse("#E3EEFC");

    public PixelPoint Fit(PixelPoint center, PixelSize size) => new(
        Bounds.Width > size.Width ? center.X : Math.Clamp(center.X, Bounds.Right - size.Width, Bounds.X),
        Bounds.Height > size.Height ? center.Y : Math.Clamp(center.Y, Bounds.Bottom - size.Height, Bounds.Y));

    private static PixelRect Measure(Control visual)
    {
        var a = visual.PointToScreen(default);
        var b = visual.PointToScreen(new Point(visual.Bounds.Width, visual.Bounds.Height));
        return new PixelRect(a.X, a.Y, Math.Max(0, b.X - a.X), Math.Max(0, b.Y - a.Y));
    }

    private static bool Visible(Control c) => c.IsEffectivelyVisible && c.Opacity > .01 &&
        c.Bounds.Width > 1 && c.Bounds.Height > 1 && c.GetVisualAncestors().All(v => v.Opacity > .01);

    public static IslandSource Read(PixelRect area, PixelRect panel, double scale)
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
                foreach (var main in life.Windows)
                {
                    if (main.GetType().Name != "MainWindow" || !main.IsVisible ||
                        main.WindowState == WindowState.Minimized) continue;
                    var root = main.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "GridRoot");
                    if (root != null && Visible(root) && ReadRoot(root, area, scale) is { } source)
                        return source;
                }
        }
        catch (Exception)
        {
            // 切换主题或换屏时视觉树可能恰好已分离。下次操作重新探测。
        }

        int w = Math.Max(1, (int)Math.Min(panel.Width * .46, 218 * scale));
        int h = Math.Max(1, (int)Math.Min(panel.Height * .15, 44 * scale));
        var pill = new PixelRect(panel.X + (panel.Width - w) / 2, panel.Y, w, h);
        return new IslandSource { Bounds = pill, Parts = [pill], Kind = "top" };
    }

    private static IslandSource? ReadRoot(Control root, PixelRect area, double scale)
    {
        var full = Measure(root);
        if (full.Width < 1 || full.Height < 1) return null;
        bool Usable(PixelRect r) => r.Width >= 10 && r.Height >= 8 && r.Height < area.Height * .45 &&
            area.Contains(new PixelPoint(r.X + r.Width / 2, r.Y + r.Height / 2));

        var lines = root.GetVisualDescendants().OfType<Border>()
            .Where(b => (b.Name == "BackgroundBorder" || b.Classes.Contains("line-background")) && Visible(b))
            .Select(b => (Box: Measure(b), Color: (b.Background as ISolidColorBrush)?.Color))
            .Where(x => Usable(x.Box)).Take(32).ToArray();
        var parts = lines.Select(x => x.Box.Intersect(area)).Distinct().ToArray();
        var kind = "lines";
        if (parts.Length == 0)
        {
            if (!Usable(full) || full.Width > area.Width * .97) return null;
            kind = "GridRoot";
            parts = [full.Intersect(area)];
        }
        int x = parts.Min(r => r.X), y = parts.Min(r => r.Y);
        var bounds = new PixelRect(x, y, parts.Max(r => r.Right) - x, parts.Max(r => r.Bottom) - y);
        if (!Usable(bounds)) return null;
        var color = lines.Select(l => l.Color).FirstOrDefault(c => c is { A: >= 90 })
            ?? (((root as Border)?.Background as ISolidColorBrush)?.Color ?? Color.Parse(root.ActualThemeVariant == ThemeVariant.Dark ? "#263247" : "#E7F1FC"));
        var result = new IslandSource
        {
            Bounds = bounds, Parts = parts, ImageArea = full, Kind = kind,
            Tint = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B))
        };
        // 仅临时绘制课表控件，不读取桌面、课件或其他进程，限制位图大小。
        double density = Math.Min(Math.Min(scale, 2), Math.Min(2600 / root.Bounds.Width, 560 / root.Bounds.Height));
        if (density < .25) return result;
        try
        {
            var dpi = new Vector(96 * density, 96 * density);
            result.Image = new RenderTargetBitmap(PixelSize.FromSizeWithDpi(root.Bounds.Size, dpi), dpi);
            result.Image.Render(root);
        }
        catch (Exception)
        {
            result.Dispose(); // 仍使用已识别的轮廓。
        }
        return result;
    }

    public void Dispose()
    {
        Image?.Dispose();
        Image = null;
    }
}
