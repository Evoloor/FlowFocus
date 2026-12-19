using System.Globalization;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;

namespace FlowFocus.UI.Components.Dashboard;

public enum ProgressLineMode
{
    CompletionRate,
    ActiveBacklog
}

internal sealed record ProgressSegmentNode(int Index, ChartPoint Point);

internal sealed record StackedBarLayout(
    double OneOffHeight,
    double RecurringHeight,
    double IrrelevantHeight,
    double Gap);

/// <summary>
/// Чистая математика построения сегментов линии прогресса, шкал осей и форматирования значений графика.
/// </summary>
internal static class ProgressTimelineChartModel
{
    public static List<List<ProgressSegmentNode>> BuildLineSegments(
        List<ProgressTimelinePointDto> points,
        ProgressLineMode lineMode,
        int maxBacklogValue,
        double padLeft,
        double padTop,
        double plotWidth,
        double plotHeight,
        int niceMaxBacklog)
    {
        var count = points.Count;
        var slotWidth = plotWidth / count;
        var baselineY = padTop + plotHeight;
        List<List<ProgressSegmentNode>> segments = [];
        List<ProgressSegmentNode> current = [];

        for (var i = 0; i < count; i++)
        {
            var pt = points[i];
            double? rawValue = lineMode == ProgressLineMode.CompletionRate
                ? pt.CompletionRatePercentage
                : (pt.TotalOneOffWeight > 0 || maxBacklogValue > 0 ? pt.ActiveBacklogValue : null);

            if (!rawValue.HasValue)
            {
                if (current.Count > 0)
                {
                    segments.Add(current);
                    current = [];
                }
                continue;
            }

            var maxScale = lineMode == ProgressLineMode.CompletionRate ? 100.0 : Math.Max(1.0, niceMaxBacklog);
            var ratio = Math.Clamp(rawValue.Value / maxScale, 0.0, 1.0);
            var x = padLeft + (i + 0.5) * slotWidth;
            var y = baselineY - ratio * plotHeight;
            current.Add(new ProgressSegmentNode(i, new ChartPoint(x, y)));
        }

        if (current.Count > 0) segments.Add(current);
        return segments;
    }

    public static bool ShouldShowXAxisLabel(int index, int totalCount, int step)
    {
        if (step <= 1 || index == totalCount - 1) return true;
        if (index % step != 0) return false;
        var minGapToLast = Math.Max(1, (int)Math.Ceiling(step * 0.6));
        return (totalCount - 1 - index) >= minGapToLast;
    }

    public static int ComputeNiceMax(int rawMax, DashboardAggregationMode mode)
    {
        if (rawMax <= 0) return mode == DashboardAggregationMode.TimeMinutes ? 60 : 4;
        if (mode == DashboardAggregationMode.TimeMinutes && rawMax >= 60)
        {
            var rawStepHours = Math.Ceiling((rawMax / 4.0) / 60.0);
            return (int)Math.Max(1, rawStepHours) * 60 * 4;
        }

        var rawStep = rawMax / 4.0;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
        var normalized = rawStep / magnitude;
        var niceNorm = normalized switch
        {
            <= 1.0 => 1.0,
            <= 2.0 => 2.0,
            <= 3.0 when magnitude < 10 => 3.0,
            <= 5.0 => 5.0,
            _ => 10.0
        };
        return (int)Math.Max(1, Math.Ceiling(niceNorm * magnitude)) * 4;
    }

    public static string FormatComparisonDeltaBadge(MetricPeriodComparison metric, DashboardAggregationMode mode)
    {
        if (!metric.AbsoluteDelta.HasValue) return string.Empty;
        var delta = (int)Math.Round(metric.AbsoluteDelta.Value);
        var absPart = mode == DashboardAggregationMode.TimeMinutes
            ? DurationFormatHelper.FormatSignedMinutes(delta)
            : (delta > 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture));
        return metric.PercentDelta.HasValue
            ? $"{absPart} ({FormatSignedPercent(metric.PercentDelta.Value)})"
            : absPart;
    }

    public static string FormatSignedBacklogDelta(int delta, DashboardAggregationMode mode)
    {
        if (mode == DashboardAggregationMode.TimeMinutes)
            return DurationFormatHelper.FormatSignedMinutes(delta);
        return delta > 0 ? $"+{delta}" : delta.ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatSignedPp(double deltaPp)
    {
        var rounded = Math.Round(deltaPp, 1);
        var absFormatted = Math.Abs(rounded).ToString("0.0", CultureInfo.InvariantCulture);
        if (rounded > 0) return $"+{absFormatted} п.п.";
        if (rounded < 0) return $"-{absFormatted} п.п.";
        return "0.0 п.п.";
    }

    public static string FormatSignedPercent(double percent)
    {
        var rounded = Math.Round(percent, 1);
        var formatted = Math.Abs(rounded) % 1 == 0
            ? Math.Abs(rounded).ToString("F0", CultureInfo.InvariantCulture)
            : Math.Abs(rounded).ToString("F1", CultureInfo.InvariantCulture);
        if (rounded > 0) return $"+{formatted}%";
        if (rounded < 0) return $"-{formatted}%";
        return "0%";
    }

    public static string FormatTooltipValue(int value, DashboardAggregationMode mode) =>
        mode == DashboardAggregationMode.TimeMinutes
            ? DurationFormatHelper.FormatMinutes(value)
            : $"{value} задач";

    public static string FormatSignedValue(int delta, DashboardAggregationMode mode)
    {
        if (mode == DashboardAggregationMode.TimeMinutes)
            return DurationFormatHelper.FormatSignedMinutes(delta);
        if (delta > 0) return $"+{delta} задач";
        if (delta < 0) return $"{delta} задач";
        return "0 задач";
    }

    public static StackedBarLayout ComputeStackedBarLayout(
        int totalValue,
        int oneOffValue,
        int recurringValue,
        int irrelevantValue,
        int niceMaxFlow,
        double plotHeight)
    {
        if (oneOffValue == 0 && recurringValue == 0 && totalValue > 0)
            oneOffValue = totalValue;

        var sum = oneOffValue + recurringValue + irrelevantValue;
        if (sum <= 0 || niceMaxFlow <= 0 || plotHeight <= 0)
            return new StackedBarLayout(0.0, 0.0, 0.0, 0.0);

        var totalH = Math.Max(2.0, (double)sum / niceMaxFlow * plotHeight);
        var activeCount = (oneOffValue > 0 ? 1 : 0) + (recurringValue > 0 ? 1 : 0) + (irrelevantValue > 0 ? 1 : 0);

        if (activeCount == 1)
        {
            return new StackedBarLayout(
                oneOffValue > 0 ? totalH : 0.0,
                recurringValue > 0 ? totalH : 0.0,
                irrelevantValue > 0 ? totalH : 0.0,
                0.0);
        }

        var gap = totalH >= activeCount * 3.0 ? 1.0 : 0.0;
        var usable = Math.Max(2.0, totalH - gap * (activeCount - 1));

        var oneOffH = oneOffValue > 0 ? usable * oneOffValue / sum : 0.0;
        var recurringH = recurringValue > 0 ? usable * recurringValue / sum : 0.0;
        var irrelevantH = irrelevantValue > 0 ? usable * irrelevantValue / sum : 0.0;

        if (usable >= activeCount * 1.5)
        {
            var heights = new[] { oneOffH, recurringH, irrelevantH };
            var active = new[] { oneOffValue > 0, recurringValue > 0, irrelevantValue > 0 };
            var totalDeficit = 0.0;
            var totalExcess = 0.0;

            for (var i = 0; i < 3; i++)
            {
                if (!active[i]) continue;
                if (heights[i] < 1.5)
                {
                    totalDeficit += 1.5 - heights[i];
                    heights[i] = 1.5;
                }
                else
                {
                    totalExcess += heights[i] - 1.5;
                }
            }

            if (totalDeficit > 0 && totalExcess > 0)
            {
                var scale = totalDeficit / totalExcess;
                for (var i = 0; i < 3; i++)
                {
                    if (active[i] && heights[i] > 1.5)
                    {
                        heights[i] -= (heights[i] - 1.5) * scale;
                    }
                }
            }

            oneOffH = heights[0];
            recurringH = heights[1];
            irrelevantH = heights[2];
        }

        return new StackedBarLayout(oneOffH, recurringH, irrelevantH, gap);
    }

    public static string BuildTopRoundedRectPath(double x, double y, double width, double height, double radius = 3.0)
    {
        var r = Math.Min(radius, Math.Min(width / 2.0, height));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"M {x:F2},{y + height:F2} L {x:F2},{y + r:F2} Q {x:F2},{y:F2} {x + r:F2},{y:F2} L {x + width - r:F2},{y:F2} Q {x + width:F2},{y:F2} {x + width:F2},{y + r:F2} L {x + width:F2},{y + height:F2} Z");
    }

    public static string Fmt(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
