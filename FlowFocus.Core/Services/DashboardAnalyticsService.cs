using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services.Dashboard;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Services;

/// <summary>
/// Реализация сервиса аналитики и метрик дашборда.
/// </summary>
public class DashboardAnalyticsService : IDashboardAnalyticsService
{
    internal static DateTime ResolveCurrentDate(DateTime? now) => now?.Date ?? TodoDay.Today.Date;

    internal static int GetTaskWeight(TaskItem task, DashboardAggregationMode mode) =>
        mode == DashboardAggregationMode.TimeMinutes ? Math.Max(0, task.EffectiveEstimatedMinutes) : 1;

    internal static IEnumerable<(DateTime Date, int Minutes)> GetCompletedTimeEntries(TaskItem task)
    {
        if (task.UsesSubtaskTimeMode)
        {
            foreach (var sub in task.Subtasks)
            {
                if (sub.Status == TaskStatus.Completed && sub.EstimatedMinutes is > 0 && sub.CompletedDate.HasValue)
                {
                    yield return (sub.CompletedDate.Value.Date, sub.EstimatedMinutes.Value);
                }
            }
            yield break;
        }

        if (task.Status == TaskStatus.Completed && task.CompletedDate.HasValue && task.EstimatedMinutes is > 0)
        {
            yield return (task.CompletedDate.Value.Date, task.EstimatedMinutes.Value);
        }
    }

    internal static List<TaskItem> AsTaskList(IEnumerable<TaskItem> tasks) =>
        tasks as List<TaskItem> ?? [.. tasks];

    /// <inheritdoc />
    public List<TaskItem> GetTasksForDateRange(IEnumerable<TaskItem> allTasks, DateRangeMode mode, DateTime? now = null)
    {
        var tasksList = AsTaskList(allTasks);
        if (mode == DateRangeMode.AllTime || tasksList.Count == 0)
        {
            return tasksList;
        }

        var currentDate = ResolveCurrentDate(now);
        var daysWindow = mode == DateRangeMode.Recent ? 14 : 90;
        var thresholdDate = currentDate.AddDays(-daysWindow);

        return [.. tasksList.Where(t => IsInDateWindow(t, thresholdDate))];
    }

    private static bool IsInDateWindow(TaskItem task, DateTime thresholdDate)
    {
        if (task.UsesSubtaskTimeMode && task.Subtasks.Any(s =>
                s.Status == TaskStatus.Completed
                && s.EstimatedMinutes is > 0
                && s.CompletedDate.HasValue
                && s.CompletedDate.Value.Date >= thresholdDate))
        {
            return true;
        }

        if (task.Status == TaskStatus.Completed)
        {
            return task.CompletedDate.HasValue
                ? task.CompletedDate.Value.Date >= thresholdDate
                : task.CreatedDate.Date >= thresholdDate;
        }

        return (task.CompletedDate.HasValue && task.CompletedDate.Value.Date >= thresholdDate) ||
               (task.LastChangesOn.Date >= thresholdDate) ||
               (task.ScheduledDate.HasValue && task.ScheduledDate.Value.Date >= thresholdDate) ||
               (task.CreatedDate.Date >= thresholdDate);
    }

    /// <inheritdoc />
    public List<TaskItem> ApplyEntityScope(IEnumerable<TaskItem> tasks, DashboardFilter filter)
    {
        var tasksList = AsTaskList(tasks);

        return filter.Scope switch
        {
            EntityScopeType.Active => [.. tasksList
                .Where(t => t.Status is not TaskStatus.Completed and not TaskStatus.Irrelevant)],

            EntityScopeType.Completed => [.. tasksList
                .Where(t => t.Status == TaskStatus.Completed)],

            EntityScopeType.Tag => filter.TagFilterMode == TagFilterMode.Untagged
                ? [.. tasksList.Where(t => t.Tags == null || t.Tags.Count == 0)]
                : filter.TagId.HasValue
                    ? [.. tasksList.Where(t => t.Tags != null && t.Tags.Any(tag => tag.TagId == filter.TagId.Value))]
                    : tasksList,

            EntityScopeType.Condition => filter.ConditionId.HasValue
                ? [.. tasksList.Where(t => t.Conditions != null && t.Conditions.Any(c => c.ConditionId == filter.ConditionId.Value))]
                : tasksList,

            EntityScopeType.All or _ => tasksList
        };
    }

    /// <inheritdoc />
    public double CalculateActivityMetric(IEnumerable<TaskItem> tasks, DateRangeMode mode, DateTime? now = null) =>
        CalculateActivityMetric(tasks, mode, DashboardAggregationMode.TaskCount, now);

    internal static double CalculateActivityMetric(
        IEnumerable<TaskItem> tasks,
        DateRangeMode mode,
        DashboardAggregationMode aggregationMode,
        DateTime? now = null)
    {
        var tasksList = AsTaskList(tasks);
        var currentDate = ResolveCurrentDate(now);
        int totalDays;
        DateTime? thresholdDate = null;

        if (mode == DateRangeMode.Recent)
        {
            totalDays = 14;
            thresholdDate = currentDate.AddDays(-14);
        }
        else if (mode == DateRangeMode.Representative)
        {
            totalDays = 90;
            thresholdDate = currentDate.AddDays(-90);
        }
        else
        {
            var earliestDate = tasksList
                .Select(t => t.CompletedDate ?? t.CreatedDate)
                .DefaultIfEmpty(currentDate)
                .Min().Date;

            totalDays = Math.Max(1, (currentDate - earliestDate).Days + 1);
        }

        var completedDatesQuery = aggregationMode == DashboardAggregationMode.TimeMinutes
            ? tasksList.SelectMany(t => GetCompletedTimeEntries(t).Select(e => e.Date))
            : tasksList
                .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
                .Select(t => t.CompletedDate!.Value.Date);

        completedDatesQuery = thresholdDate.HasValue
            ? completedDatesQuery.Where(d => d >= thresholdDate.Value && d <= currentDate)
            : completedDatesQuery.Where(d => d <= currentDate);

        var completedDates = completedDatesQuery.Distinct().ToHashSet();
        if (completedDates.Count == 0)
        {
            return 0.0;
        }

        var percentage = ((double)completedDates.Count / totalDays) * 100.0;
        return Math.Min(100.0, Math.Round(percentage, 1));
    }

    /// <inheritdoc />
    public int CalculateLongestDependencyChain(IEnumerable<TaskItem> allTasks) =>
        DependencyGraphAnalytics.CalculateLongestDependencyChain(AsTaskList(allTasks));

    /// <inheritdoc />
    public BlockingImpactResult? CalculateMaxTransitiveBlocker(IEnumerable<TaskItem> tasks) =>
        DependencyGraphAnalytics.CalculateMaxTransitiveBlocker(tasks);

    /// <inheritdoc />
    public Dictionary<DayOfWeek, double> CalculateWeekdayDistribution(
        IEnumerable<TaskItem> tasks,
        DashboardAggregationMode mode = DashboardAggregationMode.TaskCount)
    {
        Dictionary<DayOfWeek, double> result = new()
        {
            { DayOfWeek.Monday, 0.0 },
            { DayOfWeek.Tuesday, 0.0 },
            { DayOfWeek.Wednesday, 0.0 },
            { DayOfWeek.Thursday, 0.0 },
            { DayOfWeek.Friday, 0.0 },
            { DayOfWeek.Saturday, 0.0 },
            { DayOfWeek.Sunday, 0.0 }
        };

        Dictionary<DateTime, int> weightByDate;
        if (mode == DashboardAggregationMode.TimeMinutes)
        {
            weightByDate = [];
            foreach (var task in tasks)
            {
                foreach (var (date, minutes) in GetCompletedTimeEntries(task))
                {
                    weightByDate[date] = weightByDate.GetValueOrDefault(date) + minutes;
                }
            }

            if (weightByDate.Count == 0)
            {
                return result;
            }
        }
        else
        {
            var completedTasks = tasks
                .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
                .ToList();

            if (completedTasks.Count == 0)
            {
                return result;
            }

            weightByDate = completedTasks
                .GroupBy(t => t.CompletedDate!.Value.Date)
                .ToDictionary(g => g.Key, g => g.Sum(t => GetTaskWeight(t, mode)));
        }

        foreach (var group in weightByDate.Keys.GroupBy(d => d.DayOfWeek))
        {
            var activeDates = group.ToList();
            if (activeDates.Count > 0)
            {
                var totalWeightForWeekday = activeDates.Sum(d => weightByDate[d]);
                result[group.Key] = Math.Round((double)totalWeightForWeekday / activeDates.Count, 1);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public PeriodComparisonDto CalculatePeriodComparison(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var isFallbackPulse = filter.DateRange == DateRangeMode.AllTime;
        var periodDays = filter.DateRange == DateRangeMode.Representative ? 90 : 14;
        var today = ResolveCurrentDate(now);
        var currentStart = today.AddDays(-(periodDays - 1));
        var previousStart = today.AddDays(-(2 * periodDays - 1));
        var previousEnd = today.AddDays(-periodDays);

        var scopedTasks = ApplyEntityScope(allTasks, filter);
        var completed = scopedTasks
            .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            .ToList();

        var currentPeriod = completed
            .Where(t => t.CompletedDate!.Value.Date is var d && d >= currentStart && d <= today)
            .ToList();
        var previousPeriod = completed
            .Where(t => t.CompletedDate!.Value.Date is var d && d >= previousStart && d <= previousEnd)
            .ToList();
        var currentCreated = scopedTasks
            .Where(t => t.CreatedDate.Date is var d && d >= currentStart && d <= today)
            .ToList();
        var previousCreated = scopedTasks
            .Where(t => t.CreatedDate.Date is var d && d >= previousStart && d <= previousEnd)
            .ToList();

        var completedTimeEntries = scopedTasks.SelectMany(GetCompletedTimeEntries).ToList();
        var currentCompletedMinutes = completedTimeEntries
            .Where(e => e.Date >= currentStart && e.Date <= today)
            .Sum(e => e.Minutes);
        var previousCompletedMinutes = completedTimeEntries
            .Where(e => e.Date >= previousStart && e.Date <= previousEnd)
            .Sum(e => e.Minutes);

        return new PeriodComparisonDto
        {
            PeriodDays = periodDays,
            IsFallbackPulse = isFallbackPulse,
            CompletedTasksCount = new MetricPeriodComparison
            {
                CurrentValue = currentPeriod.Count,
                PreviousValue = previousPeriod.Count
            },
            CompletedTimeMinutes = new MetricPeriodComparison
            {
                CurrentValue = currentCompletedMinutes,
                PreviousValue = previousCompletedMinutes
            },
            CreatedTasksCount = new MetricPeriodComparison
            {
                CurrentValue = currentCreated.Count,
                PreviousValue = previousCreated.Count
            },
            CreatedTimeMinutes = new MetricPeriodComparison
            {
                CurrentValue = currentCreated.Sum(t => Math.Max(0, t.EffectiveEstimatedMinutes)),
                PreviousValue = previousCreated.Sum(t => Math.Max(0, t.EffectiveEstimatedMinutes))
            }
        };
    }

    /// <inheritdoc />
    public DashboardDataSlices PrepareDataSlices(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var allList = AsTaskList(allTasks);
        List<TaskItem> dateFiltered;
        List<TaskItem> fullyFiltered;

        if (filter.Scope == EntityScopeType.Completed)
        {
            var completedScope = ApplyEntityScope(allList, filter);
            dateFiltered = [.. GetTasksForDateRange(completedScope, filter.DateRange, now)
                .OrderByDescending(t => t.CompletedDate ?? DateTime.MinValue)];
            fullyFiltered = dateFiltered;
        }
        else
        {
            dateFiltered = GetTasksForDateRange(allList, filter.DateRange, now);
            fullyFiltered = ApplyEntityScope(dateFiltered, filter);
        }

        List<TaskItem>? createdInScope = null;
        if (filter.DateRange != DateRangeMode.AllTime)
        {
            var currentDate = ResolveCurrentDate(now);
            var daysWindow = filter.DateRange == DateRangeMode.Recent ? 14 : 90;
            var thresholdDate = currentDate.AddDays(-daysWindow);
            createdInScope = [.. fullyFiltered.Where(t => t.CreatedDate.Date >= thresholdDate)];
        }

        return new DashboardDataSlices(allList, dateFiltered, fullyFiltered, createdInScope);
    }

    /// <inheritdoc />
    public DashboardMetricsDto CalculateMetrics(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var slices = PrepareDataSlices(allTasks, filter, now);
        var mode = filter.AggregationMode;

        DashboardMetricsDto dto = new()
        {
            AggregationMode = mode,
            CreatedTasksCount = slices.CreatedInScope?.Count,
            CreatedTasksTimeMinutes = slices.CreatedInScope?.Sum(t => Math.Max(0, t.EffectiveEstimatedMinutes)),
            PeriodComparison = CalculatePeriodComparison(slices.All, filter, now),
            ProgressTimeline = CalculateProgressTimeline(slices.All, filter, now)
        };

        if (slices.FullyFiltered.Count == 0)
        {
            foreach (var dow in Enum.GetValues<DayOfWeek>())
            {
                dto.WeekdayAverages[dow] = 0.0;
            }
            return dto;
        }

        dto.ActivityPercentage = CalculateActivityMetric(slices.FullyFiltered, filter.DateRange, mode, now);

        var totalTasksCount = slices.FullyFiltered.Count;
        var totalSubtasksCount = 0;
        var tasksWithTimeEstimateCount = 0;
        var completedWeight = 0;
        var totalCompletionWeight = 0;
        var untaggedCount = 0;
        var untaggedValue = 0;
        var totalFilteredWeight = 0;
        var filteredTotalTimeMinutes = 0;

        long timeSum = 0;
        var timeCount = 0;
        var minTime = int.MaxValue;
        var maxTime = int.MinValue;

        long compSum = 0;
        var compCount = 0;
        var minComp = int.MaxValue;
        var maxComp = int.MinValue;

        long intSum = 0;
        var intCount = 0;
        var minInt = int.MaxValue;
        var maxInt = int.MinValue;

        long priorityOrderSum = 0;
        var priorityCount = 0;
        PriorityLevel? maxPriority = null;
        PriorityLevel? minPriority = null;
        Dictionary<int, PriorityLevel>? distinctPriorities = null;

        foreach (var t in slices.FullyFiltered)
        {
            var weight = GetTaskWeight(t, mode);
            totalFilteredWeight += weight;

            if (t.Subtasks != null)
            {
                totalSubtasksCount += t.Subtasks.Count;
            }

            var effectiveMins = t.EffectiveEstimatedMinutes;
            var hasEffectiveTime = t.UsesSubtaskTimeMode ? effectiveMins > 0 : t.EstimatedMinutes.HasValue;

            if (effectiveMins > 0)
            {
                tasksWithTimeEstimateCount++;
            }

            if (!t.IsRecurring && (t.Status == TaskStatus.Completed || t.Status.IsActive()))
            {
                totalCompletionWeight += weight;
                if (t.Status == TaskStatus.Completed)
                {
                    completedWeight += weight;
                }
            }

            if (t.Tags == null || t.Tags.Count == 0)
            {
                untaggedCount++;
                untaggedValue += weight;
            }

            if (hasEffectiveTime)
            {
                filteredTotalTimeMinutes += effectiveMins;
                timeSum += effectiveMins;
                timeCount++;
                if (effectiveMins < minTime) minTime = effectiveMins;
                if (effectiveMins > maxTime) maxTime = effectiveMins;
            }

            if (t.Complexity.HasValue)
            {
                var comp = t.Complexity.Value;
                compSum += comp;
                compCount++;
                if (comp < minComp) minComp = comp;
                if (comp > maxComp) maxComp = comp;
            }

            if (t.Interest.HasValue)
            {
                var interest = t.Interest.Value;
                intSum += interest;
                intCount++;
                if (interest < minInt) minInt = interest;
                if (interest > maxInt) maxInt = interest;
            }

            if (t.Priority != null)
            {
                var p = t.Priority;
                priorityOrderSum += p.Order;
                priorityCount++;
                if (maxPriority == null || p.Order < maxPriority.Order) maxPriority = p;
                if (minPriority == null || p.Order > minPriority.Order) minPriority = p;
                distinctPriorities ??= [];
                distinctPriorities.TryAdd(p.Id, p);
            }
        }

        dto.TotalTasksCount = totalTasksCount;
        dto.TotalSubtasksCount = totalSubtasksCount;
        dto.TasksWithTimeEstimateCount = tasksWithTimeEstimateCount;
        dto.CompletionRatePercentage = totalCompletionWeight > 0
            ? Math.Round(((double)completedWeight / totalCompletionWeight) * 100.0, 1)
            : 0.0;

        dto.StatusDistribution = DistributionHelper.CalculateEnumDistribution<TaskItem, TaskStatus, StatusDistribution>(
            slices.FullyFiltered,
            t => t.Status,
            t => GetTaskWeight(t, mode));
        dto.DateSourceDistribution = DistributionHelper.CalculateEnumDistribution<TaskItem, DateSource, DateSourceDistribution>(
            slices.FullyFiltered,
            t => t.DateSource,
            t => GetTaskWeight(t, mode));
        dto.TagsDistribution = DistributionHelper.CalculateCollectionDistribution(
            slices.FullyFiltered,
            t => t.Tags?.Where(tt => tt.Tag != null).Select(tt => tt.Tag!.Name),
            t => GetTaskWeight(t, mode));
        dto.ConditionsDistribution = DistributionHelper.CalculateCollectionDistribution(
            slices.FullyFiltered,
            t => t.Conditions?.Where(tc => tc.Condition != null).Select(tc => tc.Condition!.Name),
            t => GetTaskWeight(t, mode));

        dto.UntaggedTasksCount = untaggedCount;
        dto.UntaggedTasksValue = untaggedValue;
        dto.UntaggedTasksPercentage = totalFilteredWeight > 0
            ? Math.Round(((double)untaggedValue / totalFilteredWeight) * 100.0, 1)
            : 0.0;

        dto.FilteredCount = totalTasksCount;
        dto.FilteredTotalTimeMinutes = filteredTotalTimeMinutes;

        dto.FilteredTimeFilledCount = timeCount;
        dto.FilteredTimeFilledPercentage = totalTasksCount > 0
            ? Math.Round((double)timeCount / totalTasksCount * 100.0, 1)
            : 0.0;

        dto.FilteredComplexityFilledCount = compCount;
        dto.FilteredComplexityFilledPercentage = totalTasksCount > 0
            ? Math.Round((double)compCount / totalTasksCount * 100.0, 1)
            : 0.0;

        dto.FilteredInterestFilledCount = intCount;
        dto.FilteredInterestFilledPercentage = totalTasksCount > 0
            ? Math.Round((double)intCount / totalTasksCount * 100.0, 1)
            : 0.0;

        if (timeCount > 0)
        {
            dto.FilteredAvgTimeMinutes = Math.Round((double)timeSum / timeCount, 1);
            dto.FilteredMinTimeMinutes = minTime;
            dto.FilteredMaxTimeMinutes = maxTime;
        }

        if (compCount > 0)
        {
            dto.FilteredAvgComplexity = Math.Round((double)compSum / compCount, 1);
            dto.FilteredMinComplexity = minComp;
            dto.FilteredMaxComplexity = maxComp;
        }

        if (intCount > 0)
        {
            dto.FilteredAvgInterest = Math.Round((double)intSum / intCount, 1);
            dto.FilteredMinInterest = minInt;
            dto.FilteredMaxInterest = maxInt;
        }

        if (priorityCount > 0 && distinctPriorities != null)
        {
            dto.FilteredMaxPriority = maxPriority?.Name;
            dto.FilteredMinPriority = minPriority?.Name;

            var avgOrder = (double)priorityOrderSum / priorityCount;
            var avgPriority = distinctPriorities.Values.MinBy(p => Math.Abs(p.Order - avgOrder));
            dto.FilteredAvgPriority = avgPriority?.Name;
        }

        dto.WeekdayAverages = CalculateWeekdayDistribution(slices.FullyFiltered, mode);
        var (maxCreatedCount, maxCreatedDate) = DashboardRecordsCalculator.CalculateMaxCreatedPerDay(slices.FullyFiltered);
        dto.MaxCreatedTasksPerDay = maxCreatedCount;
        dto.MaxCreatedTasksPerDayDate = maxCreatedDate;
        dto.Records = DashboardRecordsCalculator.CalculateRecords(slices.FullyFiltered);
        dto.InterestPriorityDistribution = DashboardHistogramCalculator.CalculateInterestPriorityDistribution(slices.FullyFiltered);
        dto.InterestHistogram = DashboardHistogramCalculator.CalculateInterestHistogram(slices.FullyFiltered, mode);
        dto.ComplexityHistogram = DashboardHistogramCalculator.CalculateComplexityHistogram(slices.FullyFiltered, mode);
        dto.PriorityHistogram = DashboardHistogramCalculator.CalculatePriorityHistogram(slices.FullyFiltered, mode);
        dto.TimeHistogram = DashboardHistogramCalculator.CalculateTimeHistogram(slices.FullyFiltered, mode);
        dto.PriorityInterestHistogram = DashboardHistogramCalculator.CalculatePriorityInterestHistogram(slices.FullyFiltered);

        return dto;
    }

    public static List<PriorityInterestItemDto> CalculatePriorityInterestHistogram(List<TaskItem> tasks) =>
        DashboardHistogramCalculator.CalculatePriorityInterestHistogram(tasks);

    /// <inheritdoc />
    public ProgressTimelineDto CalculateProgressTimeline(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null) =>
        ProgressTimelineCalculator.CalculateProgressTimeline(ApplyEntityScope(allTasks, filter), filter, now);
}
