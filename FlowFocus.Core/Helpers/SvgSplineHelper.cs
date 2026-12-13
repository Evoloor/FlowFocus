using System.Globalization;
using System.Text;

namespace FlowFocus.Core.Helpers;

/// <summary>
/// Точка на SVG-полотне графика
/// </summary>
public readonly record struct ChartPoint(double X, double Y);

/// <summary>
/// Построение сглаженных SVG-кривых с помощью монотонной кубической интерполяции Фрича–Карлсона (без overshoot)
/// </summary>
public static class SvgSplineHelper
{
    public static string BuildMonotonePath(IReadOnlyList<ChartPoint> points, double minY, double maxY)
    {
        if (points == null || points.Count < 2)
        {
            return string.Empty;
        }

        var lowerY = Math.Min(minY, maxY);
        var upperY = Math.Max(minY, maxY);
        var n = points.Count;

        if (n == 2)
        {
            var x0 = FormatCoord(points[0].X);
            var y0 = FormatCoord(Math.Clamp(points[0].Y, lowerY, upperY));
            var x1 = FormatCoord(points[1].X);
            var y1 = FormatCoord(Math.Clamp(points[1].Y, lowerY, upperY));
            return $"M {x0} {y0} L {x1} {y1}";
        }

        var dx = new double[n - 1];
        var delta = new double[n - 1];
        for (var i = 0; i < n - 1; i++)
        {
            dx[i] = points[i + 1].X - points[i].X;
            delta[i] = Math.Abs(dx[i]) > 1e-9
                ? (points[i + 1].Y - points[i].Y) / dx[i]
                : 0.0;
        }

        var m = new double[n];
        m[0] = delta[0];
        m[n - 1] = delta[n - 2];

        for (var i = 1; i < n - 1; i++)
        {
            if (delta[i - 1] * delta[i] <= 0)
            {
                m[i] = 0.0;
            }
            else
            {
                var w1 = 2.0 * dx[i] + dx[i - 1];
                var w2 = dx[i] + 2.0 * dx[i - 1];
                m[i] = (w1 + w2) / (w1 / delta[i - 1] + w2 / delta[i]);
            }
        }

        for (var i = 0; i < n - 1; i++)
        {
            if (Math.Abs(delta[i]) < 1e-9)
            {
                m[i] = 0.0;
                m[i + 1] = 0.0;
            }
            else
            {
                var a = m[i] / delta[i];
                var b = m[i + 1] / delta[i];
                var s = a * a + b * b;
                if (s > 9.0)
                {
                    var tau = 3.0 / Math.Sqrt(s);
                    m[i] = tau * a * delta[i];
                    m[i + 1] = tau * b * delta[i];
                }
            }
        }

        StringBuilder sb = new();
        sb.Append(CultureInfo.InvariantCulture, $"M {FormatCoord(points[0].X)} {FormatCoord(Math.Clamp(points[0].Y, lowerY, upperY))}");

        for (var i = 0; i < n - 1; i++)
        {
            var thirdDx = dx[i] / 3.0;
            var c1x = points[i].X + thirdDx;
            var c1y = Math.Clamp(points[i].Y + m[i] * thirdDx, lowerY, upperY);
            var c2x = points[i + 1].X - thirdDx;
            var c2y = Math.Clamp(points[i + 1].Y - m[i + 1] * thirdDx, lowerY, upperY);
            var endX = points[i + 1].X;
            var endY = Math.Clamp(points[i + 1].Y, lowerY, upperY);

            sb.Append(CultureInfo.InvariantCulture, $" C {FormatCoord(c1x)} {FormatCoord(c1y)}, {FormatCoord(c2x)} {FormatCoord(c2y)}, {FormatCoord(endX)} {FormatCoord(endY)}");
        }

        return sb.ToString();
    }

    public static string BuildMonotoneAreaPath(IReadOnlyList<ChartPoint> points, double baselineY, double minY, double maxY)
    {
        if (points == null || points.Count < 2)
        {
            return string.Empty;
        }

        var linePath = BuildMonotonePath(points, minY, maxY);
        if (string.IsNullOrEmpty(linePath))
        {
            return string.Empty;
        }

        var baseY = FormatCoord(baselineY);
        return $"{linePath} L {FormatCoord(points[^1].X)} {baseY} L {FormatCoord(points[0].X)} {baseY} Z";
    }

    private static string FormatCoord(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
