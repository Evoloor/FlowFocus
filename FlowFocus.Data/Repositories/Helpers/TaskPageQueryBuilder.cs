using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories.Helpers;

/// <summary>
/// Построение фильтрации и сортировки для постраничной выборки задач.
/// </summary>
internal static class TaskPageQueryBuilder
{
    public static IQueryable<TaskItem> BuildFilteredQuery(StorageContext context, TaskPageQuery query)
    {
        IQueryable<TaskItem> q = context.Tasks.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.SearchQuery))
        {
            var term = query.SearchQuery.Trim().ToLowerInvariant();
            // EF Core транслирует .ToLower() в SQL lower(), переопределённый в SqliteFunctionInterceptor для Unicode/кириллицы
#pragma warning disable CA1304, CA1311, CA1862
            q = q.Where(t => t.Title.ToLower().Contains(term));
#pragma warning restore CA1304, CA1311, CA1862
        }

        if (query.Preset != TaskListPreset.None)
        {
            var today = TodoDay.Today;
            var todayStart = today.Date;
            var todayEnd = today.Tomorrow.Date;
            var tomorrowEnd = today.AddDays(2).Date;

            q = query.Preset switch
            {
                TaskListPreset.Today => q.Where(t =>
                    t.Status == TaskStatus.Completed
                        ? (query.ShowInactive && t.CompletedDate != null && t.CompletedDate >= todayStart && t.CompletedDate < todayEnd)
                        : t.Status == TaskStatus.Irrelevant
                            ? (query.ShowInactive &&
                               (t.IrrelevantDate != null
                                   ? (t.IrrelevantDate >= todayStart && t.IrrelevantDate < todayEnd)
                                   : (t.ScheduledDate != null && t.ScheduledDate >= todayStart && t.ScheduledDate < todayEnd)))
                            : (t.ScheduledDate != null && t.ScheduledDate >= todayStart && t.ScheduledDate < todayEnd)),

                TaskListPreset.Tomorrow => q.Where(t =>
                    t.ScheduledDate != null && t.ScheduledDate >= todayEnd && t.ScheduledDate < tomorrowEnd &&
                    (query.ShowInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

                TaskListPreset.NotConfigured => q.Where(t => t.Status == TaskStatus.NotConfigured),

                TaskListPreset.Overdue => q.Where(t =>
                    t.ScheduledDate != null && t.ScheduledDate < todayStart &&
                    !(t.IsSnoozeActive && t.SnoozedUntilDate != null && t.SnoozedUntilDate >= todayEnd) &&
                    (query.ShowInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

                _ => q
            };
        }

        if (query.DateStart.HasValue || query.DateEnd.HasValue)
        {
            var start = query.DateStart?.Date;
            var endExclusive = query.DateEnd?.Date.AddDays(1);

            q = q.Where(t =>
                (t.ScheduledDate != null && (!start.HasValue || t.ScheduledDate >= start.Value) && (!endExclusive.HasValue || t.ScheduledDate < endExclusive.Value)) ||
                (t.CompletedDate != null && (!start.HasValue || t.CompletedDate >= start.Value) && (!endExclusive.HasValue || t.CompletedDate < endExclusive.Value)) ||
                ((!start.HasValue || t.CreatedDate >= start.Value) && (!endExclusive.HasValue || t.CreatedDate < endExclusive.Value)) ||
                (t.IrrelevantDate != null && (!start.HasValue || t.IrrelevantDate >= start.Value) && (!endExclusive.HasValue || t.IrrelevantDate < endExclusive.Value)));
        }

        if (query.Statuses is { Count: > 0 })
        {
            List<TaskStatus> statuses = [.. query.Statuses];
            q = q.Where(t => statuses.Contains(t.Status));
        }

        q = query.DurationFilter switch
        {
            DurationFilter.Short => q.Where(t =>
                (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) >= 0
                && (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) <= AppConfig.ShortTaskThreshold),
            DurationFilter.Medium => q.Where(t =>
                (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) > AppConfig.ShortTaskThreshold
                && (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) <= AppConfig.MediumTaskThreshold),
            DurationFilter.Long => q.Where(t =>
                (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) > AppConfig.MediumTaskThreshold
                && (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) <= AppConfig.LongTaskThreshold),
            DurationFilter.MultiDay => q.Where(t =>
                (t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? -1)) > AppConfig.LongTaskThreshold),
            _ => q
        };

        var tagIds = query.TagIds is not null ? [.. query.TagIds] : new List<int>();
        if (query.IncludeUntagged || tagIds.Count > 0)
        {
            var includeUntagged = query.IncludeUntagged;
            q = q.Where(t =>
                (includeUntagged && !t.Tags.Any()) ||
                (tagIds.Count > 0 && t.Tags.Any(tt => tagIds.Contains(tt.TagId))));
        }

        var conditionIds = query.ConditionIds is not null ? [.. query.ConditionIds] : new List<int>();
        if (query.IncludeUnconditioned || conditionIds.Count > 0)
        {
            var includeUnconditioned = query.IncludeUnconditioned;
            q = q.Where(t =>
                (includeUnconditioned && !t.Conditions.Any()) ||
                (conditionIds.Count > 0 && t.Conditions.Any(tc => conditionIds.Contains(tc.ConditionId))));
        }

        q = query.DateTypeFilter switch
        {
            DateTypeFilter.Flexible => q.Where(t => t.DateSource == DateSource.AutoFlexible && !t.IsRecurring),
            DateTypeFilter.AutoFixedNonRecurring => q.Where(t => t.DateSource == DateSource.AutoFixed && !t.IsRecurring),
            DateTypeFilter.Recurring => q.Where(t => t.IsRecurring),
            DateTypeFilter.Manual => q.Where(t => t.DateSource == DateSource.Manual && !t.IsRecurring),
            _ => q
        };

        if (query.OnlyFavorites)
        {
            q = q.Where(t => t.IsFavorite);
        }

        if (query.SnoozeFilter != SnoozeFilter.All)
        {
            var tomorrowStart = TodoDay.Today.Tomorrow.Date;
            q = query.SnoozeFilter switch
            {
                SnoozeFilter.OnlySnoozed => q.Where(t =>
                    t.IsSnoozeActive && t.SnoozedUntilDate != null && t.SnoozedUntilDate >= tomorrowStart),
                SnoozeFilter.HideSnoozed => q.Where(t =>
                    !(t.IsSnoozeActive && t.SnoozedUntilDate != null && t.SnoozedUntilDate >= tomorrowStart)),
                _ => q
            };
        }

        return q;
    }

    public static IQueryable<TaskItem> ApplySortQuery(IQueryable<TaskItem> query, SortType sortType) =>
        sortType switch
        {
            SortType.Relevance => query
                .OrderBy(t => t.Status == TaskStatus.Planned ? 0 : 1)
                .ThenBy(t => t.Priority != null ? t.Priority.Order : 99)
                .ThenByDescending(t => t.Interest ?? 0)
                .ThenBy(t =>
                    t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                        ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                        : (t.EstimatedMinutes ?? 9999))
                .ThenBy(t => t.Id),

            SortType.DateAsc => query.OrderBy(t => t.ScheduledDate ?? DateTime.MaxValue).ThenBy(t => t.Id),
            SortType.DateDesc => query.OrderByDescending(t => t.ScheduledDate ?? DateTime.MinValue).ThenBy(t => t.Id),

            SortType.DateCreatedAsc => query.OrderBy(t => t.CreatedDate).ThenBy(t => t.Id),
            SortType.DateCreatedDesc => query.OrderByDescending(t => t.CreatedDate).ThenBy(t => t.Id),

            SortType.ComplexityAsc => query.OrderBy(t => t.Complexity ?? 0).ThenBy(t => t.Id),
            SortType.ComplexityDesc => query.OrderByDescending(t => t.Complexity ?? 0).ThenBy(t => t.Id),

            SortType.InterestAsc => query.OrderBy(t => t.Interest ?? 0).ThenBy(t => t.Id),
            SortType.InterestDesc => query.OrderByDescending(t => t.Interest ?? 0).ThenBy(t => t.Id),

            SortType.DurationAsc => query.OrderBy(t =>
                t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? 0)).ThenBy(t => t.Id),
            SortType.DurationDesc => query.OrderByDescending(t =>
                t.Subtasks.Any(s => s.EstimatedMinutes > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant))
                    ? t.Subtasks.Where(s => s.Status != TaskStatus.Irrelevant).Sum(s => s.EstimatedMinutes ?? 0)
                    : (t.EstimatedMinutes ?? 0)).ThenBy(t => t.Id),

            _ => query.OrderBy(t => t.Id)
        };
}
