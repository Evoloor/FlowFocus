using System.Globalization;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Services.Dashboard;

/// <summary>
/// Построение временного ряда потока задач и прогресса по дням/неделям/месяцам/кварталам.
/// </summary>
internal static class ProgressTimelineCalculator
{
    public static ProgressTimelineDto CalculateProgressTimeline(
        List<TaskItem> scopedTasks,
        DashboardFilter filter,
        DateTime? now)
    {
        var showProgressLine = filter.Scope is not EntityScopeType.Active and not EntityScopeType.Completed;

        if (scopedTasks.Count == 0)
        {
            return new ProgressTimelineDto
            {
                ShowProgressLine = showProgressLine
            };
        }

        var today = DashboardAnalyticsService.ResolveCurrentDate(now);
        var mode = filter.AggregationMode;
        var (granularity, buckets) = BuildTimelineBuckets(scopedTasks, filter.DateRange, today);

        Dictionary<DateTime, int> createdOneOffFlowByDate = [];
        Dictionary<DateTime, int> createdRecurringFlowByDate = [];
        Dictionary<DateTime, int> completedOneOffFlowByDate = [];
        Dictionary<DateTime, int> completedRecurringFlowByDate = [];
        Dictionary<DateTime, int> oneOffCreatedByDate = [];
        Dictionary<DateTime, int> oneOffCompletedByDate = [];

        foreach (var t in scopedTasks)
        {
            var weight = DashboardAnalyticsService.GetTaskWeight(t, mode);
            if (weight == 0) continue;

            var createdDate = t.CreatedDate.Date;
            var createdDict = t.IsRecurring ? createdRecurringFlowByDate : createdOneOffFlowByDate;
            createdDict[createdDate] = createdDict.GetValueOrDefault(createdDate) + weight;

            if (t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            {
                var completedDate = t.CompletedDate.Value.Date;
                var completedDict = t.IsRecurring ? completedRecurringFlowByDate : completedOneOffFlowByDate;
                completedDict[completedDate] = completedDict.GetValueOrDefault(completedDate) + weight;
            }

            if (!t.IsRecurring && (t.Status == TaskStatus.Completed || t.Status.IsActive()))
            {
                var effectiveCompletedDate = t.Status == TaskStatus.Completed
                    ? (t.CompletedDate?.Date ?? createdDate)
                    : (DateTime?)null;
                var effectiveCreatedDate = effectiveCompletedDate.HasValue && effectiveCompletedDate.Value < createdDate
                    ? effectiveCompletedDate.Value
                    : createdDate;

                oneOffCreatedByDate[effectiveCreatedDate] = oneOffCreatedByDate.GetValueOrDefault(effectiveCreatedDate) + weight;
                if (effectiveCompletedDate.HasValue)
                {
                    oneOffCompletedByDate[effectiveCompletedDate.Value] =
                        oneOffCompletedByDate.GetValueOrDefault(effectiveCompletedDate.Value) + weight;
                }
            }
        }

        var createdOneOffArr = ToSortedDateWeights(createdOneOffFlowByDate);
        var createdRecurringArr = ToSortedDateWeights(createdRecurringFlowByDate);
        var completedOneOffArr = ToSortedDateWeights(completedOneOffFlowByDate);
        var completedRecurringArr = ToSortedDateWeights(completedRecurringFlowByDate);
        var oneOffCreatedArr = ToSortedDateWeights(oneOffCreatedByDate);
        var oneOffCompletedArr = ToSortedDateWeights(oneOffCompletedByDate);

        var createdOneOffIdx = 0;
        var createdRecurringIdx = 0;
        var completedOneOffIdx = 0;
        var completedRecurringIdx = 0;
        var oneOffCreatedIdx = 0;
        var oneOffCompletedIdx = 0;
        var runningOneOffTotal = 0;
        var runningOneOffCompleted = 0;

        if (buckets.Count > 0)
        {
            var windowStart = buckets[0].Start;
            SkipBefore(createdOneOffArr, ref createdOneOffIdx, windowStart);
            SkipBefore(createdRecurringArr, ref createdRecurringIdx, windowStart);
            SkipBefore(completedOneOffArr, ref completedOneOffIdx, windowStart);
            SkipBefore(completedRecurringArr, ref completedRecurringIdx, windowStart);

            var baselineDate = windowStart.AddDays(-1);
            while (oneOffCreatedIdx < oneOffCreatedArr.Length && oneOffCreatedArr[oneOffCreatedIdx].Date <= baselineDate)
            {
                runningOneOffTotal += oneOffCreatedArr[oneOffCreatedIdx].Weight;
                oneOffCreatedIdx++;
            }
            while (oneOffCompletedIdx < oneOffCompletedArr.Length && oneOffCompletedArr[oneOffCompletedIdx].Date <= baselineDate)
            {
                runningOneOffCompleted += oneOffCompletedArr[oneOffCompletedIdx].Weight;
                oneOffCompletedIdx++;
            }
        }

        var baselineTotal = runningOneOffTotal;
        var baselineCompleted = runningOneOffCompleted;

        List<ProgressTimelinePointDto> points = new(buckets.Count);
        var maxFlow = 0;
        var maxBacklog = 0;

        foreach (var (start, end, label, tooltipLabel) in buckets)
        {
            var createdOneOffValue = SumBucketRange(createdOneOffArr, ref createdOneOffIdx, start, end);
            var createdRecurringValue = SumBucketRange(createdRecurringArr, ref createdRecurringIdx, start, end);
            var createdValue = createdOneOffValue + createdRecurringValue;

            var completedOneOffValue = SumBucketRange(completedOneOffArr, ref completedOneOffIdx, start, end);
            var completedRecurringValue = SumBucketRange(completedRecurringArr, ref completedRecurringIdx, start, end);
            var completedValue = completedOneOffValue + completedRecurringValue;

            while (oneOffCreatedIdx < oneOffCreatedArr.Length && oneOffCreatedArr[oneOffCreatedIdx].Date <= end)
            {
                runningOneOffTotal += oneOffCreatedArr[oneOffCreatedIdx].Weight;
                oneOffCreatedIdx++;
            }

            while (oneOffCompletedIdx < oneOffCompletedArr.Length && oneOffCompletedArr[oneOffCompletedIdx].Date <= end)
            {
                runningOneOffCompleted += oneOffCompletedArr[oneOffCompletedIdx].Weight;
                oneOffCompletedIdx++;
            }

            var totalOneOffWeight = runningOneOffTotal;
            var completedOneOffWeight = runningOneOffCompleted;
            var activeBacklog = Math.Max(0, totalOneOffWeight - completedOneOffWeight);
            double? completionRate = totalOneOffWeight > 0
                ? Math.Round((double)completedOneOffWeight / totalOneOffWeight * 100.0, 1)
                : null;

            maxFlow = Math.Max(maxFlow, Math.Max(createdValue, completedValue));
            maxBacklog = Math.Max(maxBacklog, activeBacklog);

            points.Add(new ProgressTimelinePointDto
            {
                StartDate = start,
                EndDate = end,
                Label = label,
                TooltipRangeLabel = tooltipLabel,
                CreatedValue = createdValue,
                CreatedOneOffValue = createdOneOffValue,
                CreatedRecurringValue = createdRecurringValue,
                CompletedValue = completedValue,
                CompletedOneOffValue = completedOneOffValue,
                CompletedRecurringValue = completedRecurringValue,
                CompletionRatePercentage = completionRate,
                CompletedOneOffWeight = completedOneOffWeight,
                TotalOneOffWeight = totalOneOffWeight,
                ActiveBacklogValue = activeBacklog
            });
        }

        double? currentCompletionRate = null;
        var currentCompletedOneOff = 0;
        var currentTotalOneOff = 0;
        var currentBacklog = 0;
        double? completionRateDeltaPp = null;
        int? activeBacklogDelta = null;

        if (points.Count > 0)
        {
            var lastPoint = points[^1];
            currentCompletionRate = lastPoint.CompletionRatePercentage;
            currentCompletedOneOff = lastPoint.CompletedOneOffWeight;
            currentTotalOneOff = lastPoint.TotalOneOffWeight;
            currentBacklog = lastPoint.ActiveBacklogValue;

            if (filter.DateRange != DateRangeMode.AllTime)
            {
                var baselineBacklog = Math.Max(0, baselineTotal - baselineCompleted);
                double? baselineRate = baselineTotal > 0
                    ? Math.Round((double)baselineCompleted / baselineTotal * 100.0, 1)
                    : null;

                if (currentCompletionRate.HasValue && baselineRate.HasValue)
                {
                    completionRateDeltaPp = Math.Round(currentCompletionRate.Value - baselineRate.Value, 1);
                }

                if (currentTotalOneOff > 0 || baselineTotal > 0)
                {
                    activeBacklogDelta = currentBacklog - baselineBacklog;
                }
            }
        }

        return new ProgressTimelineDto
        {
            Granularity = granularity,
            ShowProgressLine = showProgressLine,
            MaxFlowValue = maxFlow,
            MaxBacklogValue = maxBacklog,
            CurrentCompletionRatePercentage = currentCompletionRate,
            CompletionRateDeltaPp = completionRateDeltaPp,
            CurrentCompletedOneOffWeight = currentCompletedOneOff,
            CurrentTotalOneOffWeight = currentTotalOneOff,
            CurrentActiveBacklogValue = currentBacklog,
            ActiveBacklogDelta = activeBacklogDelta,
            Points = points
        };
    }

    private static void SkipBefore((DateTime Date, int Weight)[] arr, ref int idx, DateTime windowStart)
    {
        while (idx < arr.Length && arr[idx].Date < windowStart)
            idx++;
    }

    private static int SumBucketRange((DateTime Date, int Weight)[] arr, ref int idx, DateTime start, DateTime end)
    {
        var sum = 0;
        while (idx < arr.Length && arr[idx].Date <= end)
        {
            if (arr[idx].Date >= start)
                sum += arr[idx].Weight;
            idx++;
        }
        return sum;
    }

    private static (DateTime Date, int Weight)[] ToSortedDateWeights(Dictionary<DateTime, int> dict)
    {
        if (dict.Count == 0) return [];
        var arr = new (DateTime Date, int Weight)[dict.Count];
        var i = 0;
        foreach (var kv in dict)
        {
            arr[i++] = (kv.Key, kv.Value);
        }
        Array.Sort(arr, static (a, b) => a.Date.CompareTo(b.Date));
        return arr;
    }

    private static (ProgressBucketGranularity Granularity, List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> Buckets)
        BuildTimelineBuckets(List<TaskItem> scopedTasks, DateRangeMode dateRange, DateTime today)
    {
        if (dateRange == DateRangeMode.Recent)
        {
            return (ProgressBucketGranularity.Day, BuildDailyBuckets(today.AddDays(-13), today));
        }

        if (dateRange == DateRangeMode.Representative)
        {
            return (ProgressBucketGranularity.Week, BuildWeeklyBuckets(today.AddDays(-89), today));
        }

        var earliestDate = scopedTasks
            .Select(t =>
            {
                var created = t.CreatedDate.Date;
                return t.Status == TaskStatus.Completed && t.CompletedDate.HasValue && t.CompletedDate.Value.Date < created
                    ? t.CompletedDate.Value.Date
                    : created;
            })
            .DefaultIfEmpty(today)
            .Min();

        if (earliestDate > today)
        {
            earliestDate = today;
        }

        var totalDays = (today - earliestDate).Days + 1;

        if (totalDays <= 21)
        {
            return (ProgressBucketGranularity.Day, BuildDailyBuckets(earliestDate, today));
        }

        if (totalDays <= 140)
        {
            return (ProgressBucketGranularity.Week, BuildWeeklyBuckets(earliestDate, today));
        }

        if (totalDays <= 730)
        {
            return (ProgressBucketGranularity.Month, BuildMonthlyBuckets(earliestDate, today));
        }

        return (ProgressBucketGranularity.Quarter, BuildQuarterlyBuckets(earliestDate, today));
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildDailyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        for (var d = start.Date; d <= end.Date; d = d.AddDays(1))
        {
            buckets.Add((
                d,
                d,
                d.ToString("dd.MM", CultureInfo.InvariantCulture),
                d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)));
        }
        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildWeeklyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var offsetFromMonday = ((int)current.DayOfWeek + 6) % 7;
            var weekSunday = current.AddDays(6 - offsetFromMonday);
            var bucketEnd = weekSunday < limit ? weekSunday : limit;

            var label = current.ToString("dd.MM", CultureInfo.InvariantCulture);
            var tooltip = current == bucketEnd
                ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : $"{current.ToString("dd.MM", CultureInfo.InvariantCulture)} – {bucketEnd.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildMonthlyBuckets(DateTime start, DateTime end)
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var monthEnd = new DateTime(current.Year, current.Month, DateTime.DaysInMonth(current.Year, current.Month));
            var bucketEnd = monthEnd < limit ? monthEnd : limit;

            var shortMonth = ru.DateTimeFormat.GetAbbreviatedMonthName(current.Month).TrimEnd('.');
            var label = $"{shortMonth} {current.ToString("yy", CultureInfo.InvariantCulture)}";

            var fullMonth = ru.DateTimeFormat.GetMonthName(current.Month);
            if (!string.IsNullOrEmpty(fullMonth))
            {
                fullMonth = char.ToUpper(fullMonth[0], ru) + fullMonth[1..];
            }
            var tooltip = $"{fullMonth} {current.Year}";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildQuarterlyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var quarter = ((current.Month - 1) / 3) + 1;
            var quarterLastMonth = quarter * 3;
            var quarterEnd = new DateTime(current.Year, quarterLastMonth, DateTime.DaysInMonth(current.Year, quarterLastMonth));
            var bucketEnd = quarterEnd < limit ? quarterEnd : limit;

            var label = $"Q{quarter} {current.ToString("yy", CultureInfo.InvariantCulture)}";
            var tooltip = $"Q{quarter} {current.Year} ({current.ToString("dd.MM", CultureInfo.InvariantCulture)} – {bucketEnd.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }
}
