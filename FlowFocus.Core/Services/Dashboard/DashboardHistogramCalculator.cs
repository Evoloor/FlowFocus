using System.Globalization;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Core.Services.Dashboard;

/// <summary>
/// Расчёт гистограмм и соотнесения интересности с приоритетом для дашборда.
/// </summary>
internal static class DashboardHistogramCalculator
{
    public static Dictionary<int, double> CalculateInterestPriorityDistribution(List<TaskItem> tasks)
    {
        Span<long> sums = stackalloc long[11];
        Span<int> counts = stackalloc int[11];

        foreach (var t in tasks)
        {
            if (t.Interest is >= 1 and <= 10 && (t.Priority != null || t.PriorityId.HasValue))
            {
                var idx = t.Interest.Value;
                sums[idx] += t.Priority?.Order ?? t.PriorityId ?? 0;
                counts[idx]++;
            }
        }

        Dictionary<int, double> result = new(10);
        for (var interest = 1; interest <= 10; interest++)
        {
            result[interest] = counts[interest] > 0
                ? Math.Round((double)sums[interest] / counts[interest], 1)
                : 0.0;
        }

        return result;
    }

    public static Dictionary<string, int> CalculateInterestHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        List<TaskItem> interestTasks = [.. tasks.Where(t => t.Interest.HasValue)];
        if (interestTasks.Count == 0) return [];

        return interestTasks
            .GroupBy(t => t.Interest!.Value)
            .OrderBy(g => g.Key)
            .Select(g => (Key: g.Key.ToString(CultureInfo.InvariantCulture), Sum: g.Sum(t => DashboardAnalyticsService.GetTaskWeight(t, mode))))
            .Where(x => x.Sum > 0)
            .ToDictionary(x => x.Key, x => x.Sum);
    }

    public static Dictionary<string, int> CalculateComplexityHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        List<TaskItem> compTasks = [.. tasks.Where(t => t.Complexity.HasValue && DashboardAnalyticsService.GetTaskWeight(t, mode) > 0)];
        if (compTasks.Count == 0) return [];

        List<int> values = [.. compTasks.Select(t => t.Complexity!.Value).OrderBy(v => v)];
        List<int> distinctValues = [.. values.Distinct()];

        if (distinctValues.Count <= 8)
        {
            return compTasks
                .GroupBy(t => t.Complexity!.Value)
                .OrderBy(g => g.Key)
                .ToDictionary(g => g.Key.ToString(CultureInfo.InvariantCulture), g => g.Sum(t => DashboardAnalyticsService.GetTaskWeight(t, mode)));
        }

        var minVal = values.Min();
        var maxVal = values.Max();
        const int binCount = 5;
        var step = Math.Max(1, (int)Math.Ceiling((double)(maxVal - minVal + 1) / binCount));

        Dictionary<string, int> result = [];
        for (var i = 0; i < binCount; i++)
        {
            var start = minVal + i * step;
            var end = i == binCount - 1 ? maxVal : Math.Min(maxVal, start + step - 1);
            if (start > maxVal) break;

            var label = start == end ? $"{start}" : $"{start}–{end}";
            var sum = compTasks
                .Where(t => t.Complexity!.Value >= start && t.Complexity!.Value <= end)
                .Sum(t => DashboardAnalyticsService.GetTaskWeight(t, mode));
            if (sum > 0 || result.Count > 0)
            {
                result[label] = sum;
            }

            if (end >= maxVal) break;
        }

        return result;
    }

    public static Dictionary<string, int> CalculatePriorityHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        List<TaskItem> priorityTasks = [.. tasks.Where(t => t.Priority != null || t.PriorityId.HasValue)];
        if (priorityTasks.Count == 0) return [];

        return priorityTasks
            .GroupBy(t => t.Priority?.Name ?? "Не указан")
            .OrderBy(g => g.First().Priority?.Order ?? int.MaxValue)
            .Select(g => (g.Key, Sum: g.Sum(t => DashboardAnalyticsService.GetTaskWeight(t, mode))))
            .Where(x => x.Sum > 0)
            .ToDictionary(x => x.Key, x => x.Sum);
    }

    public static Dictionary<string, int> CalculateTimeHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        ReadOnlySpan<string> labels = ["≤15 мин", "16–30 мин", "31–60 мин", "1–2 ч", "2–4 ч", "4–8 ч", ">8 ч"];
        Span<int> totals = stackalloc int[7];
        var anyTime = false;

        foreach (var t in tasks)
        {
            var effectiveMinutes = t.EffectiveEstimatedMinutes;
            if (!(t.UsesSubtaskTimeMode ? effectiveMinutes > 0 : t.EstimatedMinutes.HasValue)) continue;
            anyTime = true;

            var bucket = effectiveMinutes switch
            {
                <= 15 => 0,
                <= 30 => 1,
                <= 60 => 2,
                <= 120 => 3,
                <= 240 => 4,
                <= 480 => 5,
                _ => 6
            };
            totals[bucket] += DashboardAnalyticsService.GetTaskWeight(t, mode);
        }

        if (!anyTime) return [];

        Dictionary<string, int> result = [];
        for (var i = 0; i < labels.Length; i++)
        {
            if (totals[i] > 0)
            {
                result[labels[i]] = totals[i];
            }
        }

        return result;
    }

    public static List<PriorityInterestItemDto> CalculatePriorityInterestHistogram(List<TaskItem> tasks)
    {
        List<TaskItem> priorityTasks = [.. tasks.Where(t => (t.Priority != null || t.PriorityId.HasValue) && t.Interest.HasValue)];
        if (priorityTasks.Count == 0) return [];

        return [.. priorityTasks
            .GroupBy(t => t.Priority?.Name ?? "Не указан")
            .Select(g =>
            {
                var firstPriority = g.First().Priority;
                var order = firstPriority?.Order ?? int.MaxValue;
                var color = !string.IsNullOrWhiteSpace(firstPriority?.Color) ? firstPriority.Color : "#808080";
                var avgInterest = Math.Round(g.Average(t => (double)t.Interest!.Value), 1);
                return new PriorityInterestItemDto
                {
                    PriorityName = g.Key,
                    PriorityOrder = order,
                    Color = color,
                    AverageInterest = avgInterest,
                    TaskCount = g.Count()
                };
            })
            .OrderBy(item => item.PriorityOrder)];
    }
}
