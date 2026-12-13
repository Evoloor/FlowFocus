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

    public static string Fmt(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
}
