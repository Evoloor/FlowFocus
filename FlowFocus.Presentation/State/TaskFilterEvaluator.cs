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
                (today.IsSameDay(t.ScheduledDate) || (t.CompletedDate.HasValue && today.IsSameDay(t.CompletedDate))) &&
                (showInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

            TaskListFilterType.Tomorrow => tasks.Where(t =>
                today.IsTomorrow(t.ScheduledDate) &&
                (showInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

            TaskListFilterType.NotConfigured => tasks.Where(t => t.Status == TaskStatus.NotConfigured),

            TaskListFilterType.Overdue => tasks.Where(t =>
                today.IsOverdue(t.ScheduledDate) &&
                (showInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

            _ => tasks
        };
    }

    public static List<Tag> GetSortedAvailableTags(IEnumerable<TaskItem> tasks)
    {
        var taskList = tasks as ICollection<TaskItem> ?? tasks.ToList();
        var tagCounts = taskList
            .SelectMany(t => t.Tags)
            .GroupBy(tt => tt.TagId)
            .ToDictionary(g => g.Key, g => g.Count());

        return taskList
            .SelectMany(t => t.Tags.Select(tt => tt.Tag))
            .Where(t => t != null)
            .Cast<Tag>()
            .DistinctBy(t => t.Id)
            .OrderByDescending(t => tagCounts.GetValueOrDefault(t.Id, 0))
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static List<ExternalCondition> GetSortedAvailableConditions(IEnumerable<TaskItem> tasks)
    {
        var taskList = tasks as ICollection<TaskItem> ?? tasks.ToList();
        var conditionCounts = taskList
            .SelectMany(t => t.Conditions)
            .GroupBy(tc => tc.ConditionId)
            .ToDictionary(g => g.Key, g => g.Count());

        return taskList
            .SelectMany(t => t.Conditions.Select(tc => tc.Condition))
            .Where(c => c != null)
            .Cast<ExternalCondition>()
            .DistinctBy(c => c.Id)
            .OrderByDescending(c => conditionCounts.GetValueOrDefault(c.Id, 0))
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static IEnumerable<TaskItem> ApplySearchAndFilters(
        IEnumerable<TaskItem> tasks,
        string searchQuery,
        DateRangeFilter? dateRange,
        IEnumerable<TaskStatus?>? selectedStatuses,
        DurationFilter durationFilter,
        IEnumerable<int?> selectedTagIds,
        bool hideWithDates,
        IEnumerable<int?>? selectedConditionIds = null,
        bool onlyFavorites = false)
    {
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            tasks = tasks.Where(t => t.Title.Contains(searchQuery, StringComparison.OrdinalIgnoreCase));
        }

        if (dateRange?.Start != null)
        {
            var startDate = dateRange.Start.Value.Date;
            tasks = tasks.Where(t => t.ScheduledDate.HasValue && t.ScheduledDate.Value.Date >= startDate);
        }
        if (dateRange?.End != null)
        {
            var endDate = dateRange.End.Value.Date;
            tasks = tasks.Where(t => t.ScheduledDate.HasValue && t.ScheduledDate.Value.Date <= endDate);
        }

        var statusesList = selectedStatuses?.Where(s => s != null).Cast<TaskStatus>().ToHashSet();
        if (statusesList is { Count: > 0 })
        {
            tasks = tasks.Where(t => statusesList.Contains(t.Status));
        }

        tasks = durationFilter switch
        {
            DurationFilter.Short => tasks.Where(t => t.EstimatedMinutes <= AppConfig.ShortTaskThreshold),
            DurationFilter.Medium => tasks.Where(t => t.EstimatedMinutes is > AppConfig.ShortTaskThreshold and <= AppConfig.MediumTaskThreshold),
            DurationFilter.Long => tasks.Where(t => t.EstimatedMinutes is > AppConfig.MediumTaskThreshold and <= AppConfig.LongTaskThreshold),
            DurationFilter.MultiDay => tasks.Where(t => t.EstimatedMinutes > AppConfig.LongTaskThreshold),
            _ => tasks
        };

        var tagFilterList = selectedTagIds as ICollection<int?> ?? selectedTagIds?.ToList();
        if (tagFilterList is { Count: > 0 })
        {
            var hasNoTags = tagFilterList.Contains(0) || tagFilterList.Contains(null);
            var tagIds = tagFilterList.Where(id => id is > 0).Select(id => id!.Value).ToHashSet();

            tasks = tasks.Where(t =>
                (hasNoTags && !t.Tags.Any()) ||
                (tagIds.Count > 0 && t.Tags.Any(tt => tagIds.Contains(tt.TagId))));
        }

        var conditionFilterList = selectedConditionIds as ICollection<int?> ?? selectedConditionIds?.ToList();
        if (conditionFilterList is { Count: > 0 })
        {
            var hasNoConditions = conditionFilterList.Contains(0) || conditionFilterList.Contains(null);
            var conditionIds = conditionFilterList.Where(id => id is > 0).Select(id => id!.Value).ToHashSet();

            tasks = tasks.Where(t =>
                (hasNoConditions && !t.Conditions.Any()) ||
                (conditionIds.Count > 0 && t.Conditions.Any(tc => conditionIds.Contains(tc.ConditionId))));
        }

        if (hideWithDates)
        {
            tasks = tasks.Where(t => t.DateSource is DateSource.AutoFlexible);
        }

        if (onlyFavorites)
        {
            tasks = tasks.Where(t => t.IsFavorite);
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
                .ThenBy(t => t.EstimatedMinutes ?? 9999),

            SortType.DateAsc => tasks.OrderBy(t => t.ScheduledDate ?? DateTime.MaxValue),
            SortType.DateDesc => tasks.OrderByDescending(t => t.ScheduledDate ?? DateTime.MinValue),

            SortType.DateCreatedAsc => tasks.OrderBy(t => t.CreatedDate),
            SortType.DateCreatedDesc => tasks.OrderByDescending(t => t.CreatedDate),

            SortType.ComplexityAsc => tasks.OrderBy(t => t.Complexity ?? 0),
            SortType.ComplexityDesc => tasks.OrderByDescending(t => t.Complexity ?? 0),

            SortType.InterestAsc => tasks.OrderBy(t => t.Interest ?? 0),
            SortType.InterestDesc => tasks.OrderByDescending(t => t.Interest ?? 0),

            SortType.DurationAsc => tasks.OrderBy(t => t.EstimatedMinutes ?? 0),
            SortType.DurationDesc => tasks.OrderByDescending(t => t.EstimatedMinutes ?? 0),

            _ => tasks
        };
    }
}
