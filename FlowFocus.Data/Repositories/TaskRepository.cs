using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Core.Validation;
using FlowFocus.Data.Repositories.Helpers;
using FlowFocus.Data.Services;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Репозиторий задач (Чистый Data Access & Queries)
/// </summary>
public class TaskRepository : BaseRepository<TaskItem>, ITaskRepository
{
    private readonly Lazy<TagRepository> _tagRepository;
    private readonly ITaskRecurrenceService _recurrenceService;

    public TaskRepository(
        StorageContext context,
        INotificationService notificationService,
        ITaskRecurrenceService? recurrenceService = null)
        : base(context, notificationService)
    {
        _tagRepository = new(() => new(context, notificationService));
        _recurrenceService = recurrenceService ?? new TaskRecurrenceService();
    }

    protected override DbSet<TaskItem> GetDbSet() => Context.Tasks;

    #region CRUD Overrides

    public override void Add(TaskItem entity)
    {
        if (entity.Id == 0)
        {
            entity.Id = GetNextId();
        }

        entity.LastChangesOn = DateTime.UtcNow;
        entity.BasePriorityId ??= entity.PriorityId;

        TaskGraphSyncHelper.PrepareSubtasksForAdd(Context, entity);
        TaskGraphSyncHelper.PrepareRelationsForAdd(entity);
        TaskGraphSyncHelper.PrepareEscalationsForAdd(entity);

        GetDbSet().Add(entity);

        if (entity.IsActive)
        {
            EnsureBlockerSourcesLoaded(entity);
            EnsureConditionsLoaded(entity);
            var hasUnsatisfiedCondition = HasUnsatisfiedCondition(entity);
            var isBlocked = hasUnsatisfiedCondition || entity.IsBlocked;
            if (entity.IsRecurring && entity.DateSource != DateSource.Manual
                && (hasUnsatisfiedCondition || (!entity.RecurrenceType.IsCalendarAnchored() && entity.IsBlocked)))
            {
                entity.ScheduledDate = null;
            }
            entity.Status = isBlocked
                ? TaskStatus.Blocked
                : FlowFocus.Core.Helpers.TaskStatusCalculator.DetermineActiveStatus(entity);
        }

        Context.SaveChanges();

        if (entity.Relations.Any(r => r.Scope != RelationScope.InstanceOnly)
            || entity.InverseRelations.Any(r => r.Scope != RelationScope.InstanceOnly))
        {
            RecurringSeriesHelper.SyncRulesForSavedTask(Context, entity);
        }

        NotifyChanged();
    }

    public override void Update(TaskItem entity)
    {
        if (entity.Id <= 0)
        {
            throw new InvalidOperationException($"Invalid entity ID: {entity.Id}. Entity must have a valid ID > 0 for update.");
        }

        var trackedEntity = GetTrackedQuery()
                                .Include(t => t.Tags)
                                .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
                                .Include(t => t.Subtasks)
                                .Include(t => t.Relations)
                                .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
                                .Include(t => t.PriorityEscalations)
                                .FirstOrDefault(e => e.Id == entity.Id)
                            ?? throw new InvalidOperationException($"Entity with ID {entity.Id} not found");

        var wasRecurring = trackedEntity.IsRecurring;
        var oldSeriesId = trackedEntity.RecurrenceSourceId ?? trackedEntity.Id;
        var previousPriorityId = trackedEntity.PriorityId;
        var previousBasePriorityId = trackedEntity.BasePriorityId;
        var previousRuleIds = trackedEntity.Relations
            .Concat(trackedEntity.InverseRelations)
            .Where(r => r.RecurringRuleId.HasValue)
            .Select(r => r.RecurringRuleId!.Value)
            .Distinct()
            .ToList();

        Context.Entry(trackedEntity).CurrentValues.SetValues(entity);

        if (entity.PriorityId != previousPriorityId)
        {
            // Ручное изменение приоритета обновляет и базовый приоритет серии
            trackedEntity.BasePriorityId = entity.PriorityId;
        }
        else if (previousBasePriorityId.HasValue && entity.BasePriorityId == null)
        {
            trackedEntity.BasePriorityId = previousBasePriorityId;
        }
        else if (trackedEntity.BasePriorityId == null && trackedEntity.PriorityId.HasValue && !trackedEntity.PriorityEscalations.Any(e => e.IsApplied))
        {
            trackedEntity.BasePriorityId = trackedEntity.PriorityId;
        }

        var removedTagIds = TaskGraphSyncHelper.UpdateTags(Context, trackedEntity, entity);
        TaskGraphSyncHelper.UpdateConditions(Context, trackedEntity, entity);
        TaskGraphSyncHelper.UpdateSubtasks(Context, trackedEntity, entity);
        TaskGraphSyncHelper.UpdateRelations(Context, trackedEntity, entity);
        TaskGraphSyncHelper.UpdateEscalations(Context, trackedEntity, entity);

        if (wasRecurring && !trackedEntity.IsRecurring)
        {
            trackedEntity.ResetRecurrence();
            RecurringSeriesHelper.CleanupDetachedRecurrence(Context, trackedEntity, oldSeriesId);
        }

        if (trackedEntity.IsActive)
        {
            EnsureBlockerSourcesLoaded(trackedEntity);
            EnsureConditionsLoaded(trackedEntity);
            var hasUnsatisfiedCondition = HasUnsatisfiedCondition(trackedEntity);
            var isBlocked = hasUnsatisfiedCondition || trackedEntity.IsBlocked;
            if (trackedEntity.IsRecurring && trackedEntity.DateSource != DateSource.Manual
                && (hasUnsatisfiedCondition || (!trackedEntity.RecurrenceType.IsCalendarAnchored() && trackedEntity.IsBlocked)))
            {
                trackedEntity.ScheduledDate = null;
            }
            trackedEntity.Status = isBlocked
                ? TaskStatus.Blocked
                : FlowFocus.Core.Helpers.TaskStatusCalculator.DetermineActiveStatus(trackedEntity);
        }

        trackedEntity.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();

        RecurringSeriesHelper.SyncRulesForSavedTask(Context, trackedEntity);
        if (previousRuleIds.Count > 0)
        {
            var orphanedRules = Context.RecurringRelationRules
                .Where(rr => previousRuleIds.Contains(rr.Id)
                             && !Context.TaskRelations.Any(tr => tr.RecurringRuleId == rr.Id))
                .ToList();
            if (orphanedRules.Count > 0)
            {
                Context.RecurringRelationRules.RemoveRange(orphanedRules);
                Context.SaveChanges();
            }
        }

        CleanupTagsIfAny(removedTagIds);
        NotifyChanged();
    }

    private void EnsureBlockerSourcesLoaded(TaskItem task)
    {
        var missingSourceIds = task.InverseRelations
            .Where(r => r.Type == RelationType.Blocks && r.SourceTask == null && r.SourceTaskId > 0)
            .Select(r => r.SourceTaskId)
            .Distinct()
            .ToList();

        if (missingSourceIds.Count > 0)
        {
            Context.Tasks.Where(t => missingSourceIds.Contains(t.Id)).Load();
        }
    }

    private void EnsureConditionsLoaded(TaskItem task)
    {
        var missingConditionIds = task.Conditions
            .Where(c => c.Condition == null && c.ConditionId > 0)
            .Select(c => c.ConditionId)
            .Distinct()
            .ToList();

        if (missingConditionIds.Count > 0)
        {
            Context.ExternalConditions.Where(c => missingConditionIds.Contains(c.Id)).Load();
        }
    }

    private bool HasUnsatisfiedCondition(TaskItem task)
    {
        if (task.Conditions.Count == 0)
            return false;

        var missingConditionIds = task.Conditions
            .Where(c => c.Condition == null && c.ConditionId > 0)
            .Select(c => c.ConditionId)
            .Distinct()
            .ToList();

        var activeIds = missingConditionIds.Count > 0
            ? Context.ExternalConditions.AsNoTracking()
                .Where(c => missingConditionIds.Contains(c.Id) && c.IsActive)
                .Select(c => c.Id)
                .ToHashSet()
            : [];

        return task.Conditions.Any(c =>
            c.Condition != null
                ? c.Condition.IsActive != c.RequireActive
                : activeIds.Contains(c.ConditionId) != c.RequireActive);
    }

    public override void Delete(int id)
    {
        var task = GetTrackedQuery()
            .Include(t => t.Tags)
            .Include(t => t.Conditions)
            .FirstOrDefault(e => e.Id == id);

        if (task == null) return;

        var tagIds = task.Tags.Select(tt => tt.TagId).ToList();

        var relations = Context.TaskRelations.Where(r => r.SourceTaskId == id || r.TargetTaskId == id).ToList();
        var ruleIdsFromRelations = relations
            .Where(r => r.RecurringRuleId.HasValue)
            .Select(r => r.RecurringRuleId!.Value)
            .ToHashSet();

        if (relations.Count != 0)
        {
            Context.TaskRelations.RemoveRange(relations);
        }

        var fixedRules = Context.RecurringRelationRules
            .Where(rr => rr.SourceTaskId == id || rr.TargetTaskId == id || ruleIdsFromRelations.Contains(rr.Id))
            .ToList();
        if (fixedRules.Count != 0)
        {
            Context.RecurringRelationRules.RemoveRange(fixedRules);
        }

        GetDbSet().Remove(task);
        Context.SaveChanges();

        CleanupTagsIfAny(tagIds);
        NotifyChanged();
    }

    private void CleanupTagsIfAny(List<int> tagIds)
    {
        if (tagIds.Count == 0) return;

        var tagRepo = _tagRepository.Value;
        foreach (var id in tagIds)
        {
            try { tagRepo.DecrementUsage(id); } catch { /* Не фатально */ }
        }

        try { tagRepo.CleanupUnusedTags(tagIds); } catch { /* Не фатально */ }
    }

    #endregion

    #region Queries & Filters

    protected override IQueryable<TaskItem> GetBaseQuery() =>
        GetDbSet()
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.Priority)
            .Include(t => t.Tags).ThenInclude(tt => tt.Tag)
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.Relations).ThenInclude(r => r.TargetTask)
            .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
            .Include(t => t.Subtasks)
            .Include(t => t.PriorityEscalations).ThenInclude(pe => pe.TargetPriority);

    private IQueryable<TaskItem> GetDashboardQuery() =>
        GetDbSet()
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.Priority)
            .Include(t => t.Tags).ThenInclude(tt => tt.Tag)
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.Relations)
            .Include(t => t.InverseRelations)
            .Include(t => t.Subtasks);

    public List<TaskItem> GetActiveTasks() =>
        GetBaseQuery()
            .WhereActive()
            .ToList();

    public List<TaskItem> GetTasksWithPendingEscalations(DateTime upToDate)
    {
        var nextDay = upToDate.Date.AddDays(1);
        return GetBaseQuery()
            .WhereActive()
            .Where(t => t.PriorityEscalations.Any(e => !e.IsApplied && e.EscalationDate < nextDay))
            .ToList();
    }

    public List<RecurringRelationRule> GetRecurringRelationRules() =>
        Context.RecurringRelationRules.AsNoTracking().ToList();

    public List<TaskItem> GetTasksForDistribution(DateTime fromDate, DateTime toDate)
    {
        var start = fromDate.Date;
        var end = toDate.Date.AddDays(1);
        return GetBaseQuery()
            .Where(t =>
                t.Status == TaskStatus.Planned ||
                t.Status == TaskStatus.Blocked ||
                (t.Status == TaskStatus.Completed &&
                 ((t.CompletedDate != null && t.CompletedDate >= start && t.CompletedDate < end) ||
                  (t.CompletedDate == null && t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end))))
            .ToList();
    }

    public TaskPageResult GetPagedTasks(TaskPageQuery query)
    {
        var filtered = BuildFilteredQuery(query);
        var sorted = ApplySortQuery(filtered, query.SortType);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0 ? 25 : query.PageSize;
        var skip = pageSize == int.MaxValue ? 0 : (page - 1) * pageSize;

        var totalCount = filtered.Count();
        if (totalCount == 0)
        {
            return new TaskPageResult([], 0);
        }

        var idQuery = sorted.Select(t => t.Id);
        var pageIds = pageSize == int.MaxValue
            ? idQuery.ToList()
            : idQuery.Skip(skip).Take(pageSize).ToList();

        if (pageIds.Count == 0)
        {
            return new TaskPageResult([], totalCount);
        }

        var itemsById = GetBaseQuery()
            .Where(t => pageIds.Contains(t.Id))
            .ToDictionary(t => t.Id);

        var orderedItems = pageIds
            .Where(itemsById.ContainsKey)
            .Select(id => itemsById[id])
            .ToList();

        return new TaskPageResult(orderedItems, totalCount);
    }

    public Task<List<TaskItem>> GetAllForDashboardAsync(CancellationToken cancellationToken = default) =>
        GetDashboardQuery().ToListAsync(cancellationToken);

    private IQueryable<TaskItem> BuildFilteredQuery(TaskPageQuery query)
    {
        IQueryable<TaskItem> q = Context.Tasks.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.SearchQuery))
        {
            var term = query.SearchQuery.Trim().ToLowerInvariant();
            q = q.Where(t => t.Title.ToLower().Contains(term));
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
                    ((t.ScheduledDate != null && t.ScheduledDate >= todayStart && t.ScheduledDate < todayEnd) ||
                     (t.CompletedDate != null && t.CompletedDate >= todayStart && t.CompletedDate < todayEnd)) &&
                    (query.ShowInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

                TaskListPreset.Tomorrow => q.Where(t =>
                    t.ScheduledDate != null && t.ScheduledDate >= todayEnd && t.ScheduledDate < tomorrowEnd &&
                    (query.ShowInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

                TaskListPreset.NotConfigured => q.Where(t => t.Status == TaskStatus.NotConfigured),

                TaskListPreset.Overdue => q.Where(t =>
                    t.ScheduledDate != null && t.ScheduledDate < todayStart &&
                    (query.ShowInactive || (t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant))),

                _ => q
            };
        }

        if (query.DateStart.HasValue)
        {
            var start = query.DateStart.Value;
            q = q.Where(t => t.ScheduledDate != null && t.ScheduledDate >= start);
        }

        if (query.DateEnd.HasValue)
        {
            var end = query.DateEnd.Value;
            q = q.Where(t => t.ScheduledDate != null && t.ScheduledDate <= end);
        }

        if (query.Statuses is { Count: > 0 })
        {
            var statuses = query.Statuses.ToList();
            q = q.Where(t => statuses.Contains(t.Status));
        }

        q = query.DurationFilter switch
        {
            DurationFilter.Short => q.Where(t => t.EstimatedMinutes != null && t.EstimatedMinutes <= AppConfig.ShortTaskThreshold),
            DurationFilter.Medium => q.Where(t => t.EstimatedMinutes != null && t.EstimatedMinutes > AppConfig.ShortTaskThreshold && t.EstimatedMinutes <= AppConfig.MediumTaskThreshold),
            DurationFilter.Long => q.Where(t => t.EstimatedMinutes != null && t.EstimatedMinutes > AppConfig.MediumTaskThreshold && t.EstimatedMinutes <= AppConfig.LongTaskThreshold),
            DurationFilter.MultiDay => q.Where(t => t.EstimatedMinutes != null && t.EstimatedMinutes > AppConfig.LongTaskThreshold),
            _ => q
        };

        var tagIds = query.TagIds?.ToList() ?? [];
        if (query.IncludeUntagged || tagIds.Count > 0)
        {
            var includeUntagged = query.IncludeUntagged;
            q = q.Where(t =>
                (includeUntagged && !t.Tags.Any()) ||
                (tagIds.Count > 0 && t.Tags.Any(tt => tagIds.Contains(tt.TagId))));
        }

        var conditionIds = query.ConditionIds?.ToList() ?? [];
        if (query.IncludeUnconditioned || conditionIds.Count > 0)
        {
            var includeUnconditioned = query.IncludeUnconditioned;
            q = q.Where(t =>
                (includeUnconditioned && !t.Conditions.Any()) ||
                (conditionIds.Count > 0 && t.Conditions.Any(tc => conditionIds.Contains(tc.ConditionId))));
        }

        if (query.HideWithDates)
        {
            q = q.Where(t => t.DateSource == DateSource.AutoFlexible);
        }

        if (query.OnlyFavorites)
        {
            q = q.Where(t => t.IsFavorite);
        }

        return q;
    }

    private static IQueryable<TaskItem> ApplySortQuery(IQueryable<TaskItem> query, SortType sortType) =>
        sortType switch
        {
            SortType.Relevance => query
                .OrderBy(t => t.Status == TaskStatus.Planned ? 0 : 1)
                .ThenBy(t => t.Priority != null ? t.Priority.Order : 99)
                .ThenByDescending(t => t.Interest ?? 0)
                .ThenBy(t => t.EstimatedMinutes ?? 9999)
                .ThenBy(t => t.Id),

            SortType.DateAsc => query.OrderBy(t => t.ScheduledDate ?? DateTime.MaxValue).ThenBy(t => t.Id),
            SortType.DateDesc => query.OrderByDescending(t => t.ScheduledDate ?? DateTime.MinValue).ThenBy(t => t.Id),

            SortType.DateCreatedAsc => query.OrderBy(t => t.CreatedDate).ThenBy(t => t.Id),
            SortType.DateCreatedDesc => query.OrderByDescending(t => t.CreatedDate).ThenBy(t => t.Id),

            SortType.ComplexityAsc => query.OrderBy(t => t.Complexity ?? 0).ThenBy(t => t.Id),
            SortType.ComplexityDesc => query.OrderByDescending(t => t.Complexity ?? 0).ThenBy(t => t.Id),

            SortType.InterestAsc => query.OrderBy(t => t.Interest ?? 0).ThenBy(t => t.Id),
            SortType.InterestDesc => query.OrderByDescending(t => t.Interest ?? 0).ThenBy(t => t.Id),

            SortType.DurationAsc => query.OrderBy(t => t.EstimatedMinutes ?? 0).ThenBy(t => t.Id),
            SortType.DurationDesc => query.OrderByDescending(t => t.EstimatedMinutes ?? 0).ThenBy(t => t.Id),

            _ => query.OrderBy(t => t.Id)
        };

    public List<TaskItem> GetTasksForDate(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end)
            .ToList();
    }

    public List<TaskItem> GetTodayTasks()
    {
        var today = TodoDay.Today;
        var start = today.Date;
        var end = today.Tomorrow.Date;
        return GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end)
            .ToList();
    }

    public List<TaskItem> GetTomorrowTasks() => GetTasksForDate(TodoDay.Today.Tomorrow.ToDateTime());

    public List<TaskItem> GetNotConfiguredTasks() =>
        GetBaseQuery()
            .Where(t => t.Status == TaskStatus.NotConfigured)
            .ToList();

    public int GetNotConfiguredCount() =>
        Context.Tasks.AsNoTracking().Count(t => t.Status == TaskStatus.NotConfigured);

    public List<TaskItem> GetOverdueTasks()
    {
        var todayStart = TodoDay.Today.Date;
        return GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate < todayStart)
            .Where(t => !t.Conditions.Any(c => c.Condition != null && c.Condition.IsActive != c.RequireActive))
            .ToList();
    }

    public List<TaskItem> GetTasksUnblockedBy(int taskId) =>
        GetBaseQuery()
            .WhereActive()
            .Where(t => t.InverseRelations.Any(r => r.Type == RelationType.Blocks && r.SourceTaskId == taskId))
            .Where(t => !t.Conditions.Any(c => c.Condition != null && c.Condition.IsActive != c.RequireActive))
            .Where(t => !t.InverseRelations.Any(r =>
                r.Type == RelationType.Blocks &&
                r.SourceTaskId != taskId &&
                r.SourceTask != null &&
                (r.SourceTask.Status == TaskStatus.Planned || r.SourceTask.Status == TaskStatus.Blocked)))
            .ToList();

    public List<TaskItem> GetTasksForAutocomplete() =>
        GetDbSet()
            .AsNoTracking()
            .WhereActive()
            .OrderBy(t => t.Title)
            .ToList();

    public TaskItem? GetProcrastinationTask(List<int> excludeIds) =>
        GetBaseQuery()
            .Where(t => t.Status == TaskStatus.Planned &&
                        t.Interest >= AppConfig.MinProcrastinationInterest &&
                        !excludeIds.Contains(t.Id))
            .ToList()
            .OrderByDescending(t => t.Interest - Math.Sqrt(t.Priority?.Order ?? 99))
            .FirstOrDefault();

    public TaskItem? GetLeastPriorityTaskOfDay()
    {
        var today = TodoDay.Today;
        var start = today.Date;
        var end = today.Tomorrow.Date;
        return GetBaseQuery()
            .Where(t => t.Status == TaskStatus.Planned &&
                        t.ScheduledDate != null &&
                        t.ScheduledDate >= start &&
                        t.ScheduledDate < end)
            .ToList()
            .OrderByDescending(t => t.Priority?.Order ?? 99)
            .ThenBy(t => t.Interest ?? 0)
            .FirstOrDefault();
    }

    public List<TaskItem> GetRecurringCandidatesForPlanner() => Context.FindRecurringCandidatesForPlanner();

    #endregion

    #region Task Status & Lifecycle Management

    public void CompleteTask(int taskId, DateTime? completedDate = null) =>
        SetTaskStatusAndHandleRecurrence(taskId, TaskStatus.Completed, completedDate);

    public void MarkIrrelevant(int taskId) => SetTaskStatusAndHandleRecurrence(taskId, TaskStatus.Irrelevant);

    private void SetTaskStatusAndHandleRecurrence(int taskId, TaskStatus targetStatus, DateTime? explicitCompletedDate = null)
    {
        var task = GetById(taskId);
        if (task == null) return;

        var completedDate = targetStatus == TaskStatus.Completed
            ? (explicitCompletedDate?.Date ?? DetermineCompletionDate(task.ScheduledDate))
            : (DateTime?)null;

        UpdatePartial(taskId, t =>
        {
            t.Status = targetStatus;
            t.CompletedDate = completedDate;
        });

        if (targetStatus is TaskStatus.Completed or TaskStatus.Irrelevant)
        {
            var incomingBlockers = Context.TaskRelations
                .Where(r => r.TargetTaskId == taskId && r.Type == RelationType.Blocks)
                .ToList();
            if (incomingBlockers.Count > 0)
            {
                Context.TaskRelations.RemoveRange(incomingBlockers);
                Context.SaveChanges();
            }
        }

        if (targetStatus is TaskStatus.Completed or TaskStatus.Irrelevant
            && task.IsRecurring
            && task.RecurrenceType != RecurrenceType.None)
        {
            task.CompletedDate = completedDate;
            TaskItem? createdInstance = null;
            _recurrenceService.HandleTaskCompletionRecurrence(
                task,
                (sourceId, start, end) => Context.Tasks.AsNoTracking().Any(t =>
                    ((t.RecurrenceSourceId.HasValue && t.RecurrenceSourceId.Value == sourceId) ||
                     (!t.RecurrenceSourceId.HasValue && t.Id == sourceId))
                    && (t.Status == TaskStatus.Planned || t.Status == TaskStatus.Blocked || t.Status == TaskStatus.NotConfigured)
                    && (start.HasValue && end.HasValue
                        ? t.ScheduledDate.HasValue && t.ScheduledDate.Value >= start && t.ScheduledDate.Value < end
                        : !t.ScheduledDate.HasValue)),
                newTask =>
                {
                    Add(newTask);
                    createdInstance = newTask;
                });

            if (createdInstance != null)
            {
                RecurringSeriesHelper.TransferRecurringRelationsOnClone(Context, task, createdInstance);
                NotifyChanged();
            }
        }
    }

    public void RestoreFromIrrelevant(int taskId) =>
        UpdatePartial(taskId, t =>
        {
            t.Status = TaskStatus.Planned;
            t.CompletedDate = null;
        });

    public void ReopenTask(int taskId) =>
        UpdatePartial(taskId, t =>
        {
            t.Status = TaskStatus.Planned;
            t.CompletedDate = null;
        });

    public void ToggleSubtaskStatus(int subtaskId)
    {
        var subtask = Context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        if (subtask.Status == TaskStatus.Completed)
        {
            subtask.Status = TaskStatus.Planned;
            subtask.CompletedDate = null;
        }
        else
        {
            subtask.Status = TaskStatus.Completed;
            subtask.CompletedDate = DateTime.UtcNow;
        }

        subtask.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();
        NotifyChanged();
    }

    public void CompleteSubtask(int subtaskId)
    {
        var subtask = Context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.Status = TaskStatus.Completed;
        subtask.CompletedDate = DateTime.UtcNow;
        subtask.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();
        NotifyChanged();
    }

    public void ReopenSubtask(int subtaskId)
    {
        var subtask = Context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.Status = TaskStatus.Planned;
        subtask.CompletedDate = null;
        subtask.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();
        NotifyChanged();
    }

    public void ToggleSubtaskFavorite(int subtaskId)
    {
        var subtask = Context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.IsFavorite = !subtask.IsFavorite;
        subtask.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();
        NotifyChanged();
    }

    public void DeleteRelation(int relationId)
    {
        var relation = Context.TaskRelations.Find(relationId);
        if (relation == null) return;

        var ruleId = relation.RecurringRuleId;
        Context.TaskRelations.Remove(relation);

        if (ruleId.HasValue)
        {
            var otherUses = Context.TaskRelations.Any(r => r.Id != relationId && r.RecurringRuleId == ruleId.Value);
            if (!otherUses)
            {
                var rule = Context.RecurringRelationRules.Find(ruleId.Value);
                if (rule != null)
                {
                    Context.RecurringRelationRules.Remove(rule);
                }
            }
        }

        Context.SaveChanges();
        NotifyChanged();
    }

    public void ApplyPriorityEscalation(int taskId, int targetPriorityId, IEnumerable<int> appliedEscalationIds, bool saveChanges = true)
    {
        var trackedTask = Context.Tasks
            .Include(t => t.Priority)
            .Include(t => t.PriorityEscalations)
            .FirstOrDefault(t => t.Id == taskId);

        if (trackedTask == null || trackedTask.IsInactive) return;

        var changed = false;
        var targetPriority = Context.Priorities
            .AsNoTracking()
            .FirstOrDefault(p => p.Id == targetPriorityId);

        if (targetPriority != null)
        {
            var currentOrder = trackedTask.Priority?.Order
                ?? (trackedTask.PriorityId.HasValue
                    ? Context.Priorities.AsNoTracking()
                        .Where(p => p.Id == trackedTask.PriorityId.Value)
                        .Select(p => (int?)p.Order)
                        .FirstOrDefault() ?? int.MaxValue
                    : int.MaxValue);

            if (!trackedTask.PriorityId.HasValue || targetPriority.Order < currentOrder)
            {
                if (trackedTask.BasePriorityId == null && trackedTask.PriorityId.HasValue && !trackedTask.PriorityEscalations.Any(e => e.IsApplied))
                {
                    trackedTask.BasePriorityId = trackedTask.PriorityId;
                }
                trackedTask.PriorityId = targetPriorityId;
                trackedTask.LastChangesOn = DateTime.UtcNow;
                changed = true;
            }
        }

        var escalationSet = appliedEscalationIds.ToHashSet();
        foreach (var escalation in trackedTask.PriorityEscalations.Where(e => escalationSet.Contains(e.Id) && !e.IsApplied))
        {
            escalation.IsApplied = true;
            escalation.LastChangesOn = DateTime.UtcNow;
            changed = true;
        }

        if (saveChanges && changed)
        {
            Context.SaveChanges();
            NotifyChanged();
        }
    }

    public void NormalizeTaskDateSources(bool saveChanges = true)
    {
        var hasChanges = TaskDateNormalizer.NormalizeDateSources(Context, _recurrenceService);
        if (saveChanges && (hasChanges || Context.ChangeTracker.HasChanges()))
        {
            Context.SaveChanges();
            NotifyChanged();
        }
    }

    public void NormalizeTaskRelations(bool saveChanges = true)
    {
        var hasChanges = RelationNormalizer.NormalizeTaskRelations(Context, _tagRepository.Value);
        if (saveChanges && (hasChanges || Context.ChangeTracker.HasChanges()))
        {
            Context.SaveChanges();
            NotifyChanged();
        }
    }

    public void UpdateTaskSchedule(int taskId, DateTime? scheduledDate, DateSource? dateSource = null, bool saveChanges = true) =>
        UpdatePartial(taskId, t =>
        {
            t.ScheduledDate = scheduledDate;
            if (dateSource.HasValue)
            {
                t.DateSource = dateSource.Value;
            }
        }, saveChanges);

    public void UpdateTaskStatus(int taskId, TaskStatus status, bool saveChanges = true) =>
        UpdatePartial(taskId, t =>
        {
            t.Status = status;
            if (status != TaskStatus.Completed)
            {
                t.CompletedDate = null;
            }
        }, saveChanges);

    public void MutateRecurringTaskInPlace(int taskId, DateTime assignedDate) =>
        UpdatePartial(taskId, t =>
        {
            t.ScheduledDate = assignedDate;
            t.DateSource = DateSource.AutoFixed;
        });

    private static DateTime DetermineCompletionDate(DateTime? scheduledDate)
    {
        var today = TodoDay.Today;
        return (scheduledDate != null && today.IsOverdue(scheduledDate))
            ? scheduledDate.Value.Date
            : today.ToDateTime();
    }

    #endregion
}
