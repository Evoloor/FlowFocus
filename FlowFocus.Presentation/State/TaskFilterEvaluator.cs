using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.State;

public static class TaskFilterEvaluator
{
    public static IEnumerable<TaskItem> ApplyDefaultFilter(IEnumerable<TaskItem> tasks, TaskListFilter? defaultFilter, bool showInactive = false)
    {
        if (defaultFilter == null) return tasks;

        var today = TodoDay.Today;
        return defaultFilter.Type switch
        {
            TaskListFilterType.Today => tasks.Where(t =>
                t.Status == TaskStatus.Completed
                    ? (showInactive && t.CompletedDate.HasValue && today.IsSameDay(t.CompletedDate))
                    : t.Status == TaskStatus.Irrelevant
                        ? (showInactive && (t.IrrelevantDate.HasValue
                            ? today.IsSameDay(t.IrrelevantDate)
                            : today.IsSameDay(t.ScheduledDate)))
                        : today.IsSameDay(t.ScheduledDate)),

            TaskListFilterType.Tomorrow => tasks.Where(t =>
                today.IsTomorrow(t.ScheduledDate) &&
                (showInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

            TaskListFilterType.NotConfigured => tasks.Where(t => t.Status == TaskStatus.NotConfigured),

            TaskListFilterType.Overdue => tasks.Where(t =>
                today.IsOverdue(t.ScheduledDate) &&
                !t.IsCurrentlySnoozed(today) &&
                (showInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

            _ => tasks
        };
    }

    public static List<Tag> GetSortedAvailableTags(IEnumerable<TaskItem> tasks)
    {
        var taskList = tasks as ICollection<TaskItem> ?? [.. tasks];
        var tagCounts = taskList
            .SelectMany(t => t.Tags)
            .GroupBy(tt => tt.TagId)
            .ToDictionary(g => g.Key, g => g.Count());

        return [.. taskList
            .SelectMany(t => t.Tags.Select(tt => tt.Tag))
            .OfType<Tag>()
            .DistinctBy(t => t.Id)
            .OrderByDescending(t => tagCounts.GetValueOrDefault(t.Id, 0))
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static List<ExternalCondition> GetSortedAvailableConditions(IEnumerable<TaskItem> tasks)
    {
        var taskList = tasks as ICollection<TaskItem> ?? [.. tasks];
        var conditionCounts = taskList
            .SelectMany(t => t.Conditions)
            .GroupBy(tc => tc.ConditionId)
            .ToDictionary(g => g.Key, g => g.Count());

        return [.. taskList
            .SelectMany(t => t.Conditions.Select(tc => tc.Condition))
            .OfType<ExternalCondition>()
            .DistinctBy(c => c.Id)
            .OrderByDescending(c => conditionCounts.GetValueOrDefault(c.Id, 0))
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static IEnumerable<TaskItem> ApplySearchAndFilters(
        IEnumerable<TaskItem> tasks,
        string searchQuery,
        DateRangeFilter? dateRange,
        IEnumerable<TaskStatus?>? selectedStatuses,
        DurationFilter durationFilter,
        IEnumerable<int?> selectedTagIds,
        DateTypeFilter dateTypeFilter = DateTypeFilter.All,
        IEnumerable<int?>? selectedConditionIds = null,
        bool onlyFavorites = false,
        SnoozeFilter snoozeFilter = SnoozeFilter.All)
    {
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            tasks = tasks.Where(t => t.Title.Contains(searchQuery, StringComparison.OrdinalIgnoreCase));
        }

        if (dateRange?.Start != null || dateRange?.End != null)
        {
            var start = dateRange.Start?.Date;
            var endExclusive = dateRange.End?.Date.AddDays(1);

            static bool IsInRange(DateTime? value, DateTime? rangeStart, DateTime? rangeEndExclusive) =>
                value.HasValue
                && (!rangeStart.HasValue || value.Value >= rangeStart.Value)
                && (!rangeEndExclusive.HasValue || value.Value < rangeEndExclusive.Value);

            tasks = tasks.Where(t =>
                IsInRange(t.ScheduledDate, start, endExclusive) ||
                IsInRange(t.CompletedDate, start, endExclusive) ||
                IsInRange(t.CreatedDate, start, endExclusive) ||
                IsInRange(t.IrrelevantDate, start, endExclusive));
        }

        var statusesList = selectedStatuses?.Where(s => s != null).Cast<TaskStatus>().ToHashSet();
        if (statusesList is { Count: > 0 })
        {
            tasks = tasks.Where(t => statusesList.Contains(t.Status));
        }

        tasks = durationFilter switch
        {
            DurationFilter.Short => tasks.Where(t => (t.UsesSubtaskTimeMode || t.EstimatedMinutes.HasValue) && t.EffectiveEstimatedMinutes <= AppConfig.ShortTaskThreshold),
            DurationFilter.Medium => tasks.Where(t => (t.UsesSubtaskTimeMode || t.EstimatedMinutes.HasValue) && t.EffectiveEstimatedMinutes is > AppConfig.ShortTaskThreshold and <= AppConfig.MediumTaskThreshold),
            DurationFilter.Long => tasks.Where(t => (t.UsesSubtaskTimeMode || t.EstimatedMinutes.HasValue) && t.EffectiveEstimatedMinutes is > AppConfig.MediumTaskThreshold and <= AppConfig.LongTaskThreshold),
            DurationFilter.MultiDay => tasks.Where(t => (t.UsesSubtaskTimeMode || t.EstimatedMinutes.HasValue) && t.EffectiveEstimatedMinutes > AppConfig.LongTaskThreshold),
            _ => tasks
        };

        var tagFilterList = selectedTagIds as ICollection<int?> ?? (selectedTagIds is not null ? [.. selectedTagIds] : null);
        if (tagFilterList is { Count: > 0 })
        {
            var hasNoTags = tagFilterList.Contains(0) || tagFilterList.Contains(null);
            var tagIds = tagFilterList.Where(id => id is > 0).Select(id => id!.Value).ToHashSet();

            tasks = tasks.Where(t =>
                (hasNoTags && t.Tags.Count == 0) ||
                (tagIds.Count > 0 && t.Tags.Any(tt => tagIds.Contains(tt.TagId))));
        }

        var conditionFilterList = selectedConditionIds as ICollection<int?> ?? (selectedConditionIds is not null ? [.. selectedConditionIds] : null);
        if (conditionFilterList is { Count: > 0 })
        {
            var hasNoConditions = conditionFilterList.Contains(0) || conditionFilterList.Contains(null);
            var conditionIds = conditionFilterList.Where(id => id is > 0).Select(id => id!.Value).ToHashSet();

            tasks = tasks.Where(t =>
                (hasNoConditions && t.Conditions.Count == 0) ||
                (conditionIds.Count > 0 && t.Conditions.Any(tc => conditionIds.Contains(tc.ConditionId))));
        }

        tasks = dateTypeFilter switch
        {
            DateTypeFilter.Flexible => tasks.Where(t => t.DateSource == DateSource.AutoFlexible && !t.IsRecurring),
            DateTypeFilter.AutoFixedNonRecurring => tasks.Where(t => t.DateSource == DateSource.AutoFixed && !t.IsRecurring),
            DateTypeFilter.Recurring => tasks.Where(t => t.IsRecurring),
            DateTypeFilter.Manual => tasks.Where(t => t.DateSource == DateSource.Manual && !t.IsRecurring),
            _ => tasks
        };

        if (onlyFavorites)
        {
            tasks = tasks.Where(t => t.IsFavorite);
        }

        if (snoozeFilter != SnoozeFilter.All)
        {
            var today = TodoDay.Today;
            tasks = snoozeFilter switch
            {
                SnoozeFilter.OnlySnoozed => tasks.Where(t => t.IsCurrentlySnoozed(today)),
                SnoozeFilter.HideSnoozed => tasks.Where(t => !t.IsCurrentlySnoozed(today)),
                _ => tasks
            };
        }

        return tasks;
    }

    public static IEnumerable<TaskItem> ApplySort(IEnumerable<TaskItem> tasks, SortType sortType)
    {
        return sortType switch
        {
            SortType.Relevance => tasks
                .OrderBy(t => t.Status == TaskStatus.Planned ? 0 : 1)
                .ThenBy(t => t.Priority?.Order ?? 99)
                .ThenByDescending(t => t.Interest ?? 0)
                .ThenBy(t => (t.UsesSubtaskTimeMode || t.EstimatedMinutes.HasValue) ? t.EffectiveEstimatedMinutes : 9999),

            SortType.DateAsc => tasks.OrderBy(t => t.ScheduledDate ?? DateTime.MaxValue),
            SortType.DateDesc => tasks.OrderByDescending(t => t.ScheduledDate ?? DateTime.MinValue),

            SortType.DateCreatedAsc => tasks.OrderBy(t => t.CreatedDate),
            SortType.DateCreatedDesc => tasks.OrderByDescending(t => t.CreatedDate),

            SortType.ComplexityAsc => tasks.OrderBy(t => t.Complexity ?? 0),
            SortType.ComplexityDesc => tasks.OrderByDescending(t => t.Complexity ?? 0),

            SortType.InterestAsc => tasks.OrderBy(t => t.Interest ?? 0),
            SortType.InterestDesc => tasks.OrderByDescending(t => t.Interest ?? 0),

            SortType.DurationAsc => tasks.OrderBy(t => t.EffectiveEstimatedMinutes),
            SortType.DurationDesc => tasks.OrderByDescending(t => t.EffectiveEstimatedMinutes),

            _ => tasks
        };
    }
}
