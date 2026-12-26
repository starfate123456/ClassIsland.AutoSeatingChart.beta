using Avalonia;

namespace AutoSeatingChart.Views;

/// <summary>所有长度用 DIP。开、关共享一条可逆的轨迹，数值调校集中在这里。</summary>
internal static class IslandMotion
{
    public const double OpenMs = 460, CloseMs = 325;

    // 非线性重参数化让速度先升后降，两个端点速度为零。
    public static double Phase(double t, double begin, double end, double bias = 1)
    {
        double x = Math.Clamp((t - begin) / (end - begin), 0, 1);
        x /= x + (1 - x) * bias;
        return x * x * (3 - 2 * x);
    }

    public static Rect Blend(Rect a, Rect b, double x, double y) => new(
        a.X + (b.X - a.X) * x, a.Y + (b.Y - a.Y) * y,
        a.Width + (b.Width - a.Width) * x, a.Height + (b.Height - a.Height) * y);

    public static Rect Frame(Rect start, Size size, double t) =>
        Blend(start, new Rect(size), Phase(t, 0, .74, .55), Phase(t, .08, 1, .58));

    public static double Row(int index, int count, double t)
    {
        double start = .265 + .365 * index / Math.Max(1, count - 1);
        return Phase(t, start, start + .235);
    }
}
