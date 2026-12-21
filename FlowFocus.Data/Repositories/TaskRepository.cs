using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data.Repositories.Helpers;
using FlowFocus.Data.Services;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Репозиторий задач (Data Access & Queries).
/// </summary>
public class TaskRepository(
    StorageContext context,
    INotificationService notificationService,
    ITaskRecurrenceService? recurrenceService = null)
    : BaseRepository<TaskItem>(context, notificationService), ITaskRepository
{
    private readonly Lazy<TagRepository> _tagRepository = new(() => new(context, notificationService));
    private readonly ITaskRecurrenceService _recurrenceService = recurrenceService ?? new TaskRecurrenceService();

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

        TaskActiveStatusHelper.RecalculateActiveStatusAndRecurringDate(Context, entity);

        SaveChangesOrClearTracker();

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

        TaskActiveStatusHelper.RecalculateActiveStatusAndRecurringDate(Context, trackedEntity);

        if (trackedEntity.DateSource == DateSource.Manual && trackedEntity.ScheduledDate.HasValue)
        {
            trackedEntity.SnoozedUntilDate = null;
            trackedEntity.IsSnoozeActive = false;
        }

        trackedEntity.LastChangesOn = DateTime.UtcNow;
        SaveChangesOrClearTracker();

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
                SaveChangesOrClearTracker();
            }
        }

        CleanupTagsIfAny(removedTagIds);
        NotifyChanged();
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
        SaveChangesOrClearTracker();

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
        [.. GetBaseQuery().WhereActive()];

    public List<TaskItem> GetTasksWithPendingEscalations(DateTime upToDate)
    {
        var nextDay = upToDate.Date.AddDays(1);
        return [.. GetBaseQuery()
            .WhereActive()
            .Where(t => t.PriorityEscalations.Any(e => !e.IsApplied && e.EscalationDate < nextDay))];
    }

    public List<RecurringRelationRule> GetRecurringRelationRules() =>
        [.. Context.RecurringRelationRules.AsNoTracking()];

    public List<TaskItem> GetTasksForDistribution(DateTime fromDate, DateTime toDate)
    {
        var start = fromDate.Date;
        var end = toDate.Date.AddDays(1);
        return [.. GetBaseQuery()
            .Where(t =>
                t.Status == TaskStatus.Planned ||
                t.Status == TaskStatus.Blocked ||
                (t.Status == TaskStatus.Completed &&
                 ((t.CompletedDate != null && t.CompletedDate >= start && t.CompletedDate < end) ||
                  (t.CompletedDate == null && t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end))) ||
                t.Subtasks.Any(s =>
                    s.Status == TaskStatus.Completed &&
                    s.EstimatedMinutes > 0 &&
                    s.CompletedDate != null &&
                    s.CompletedDate >= start &&
                    s.CompletedDate < end))];
    }

    public TaskPageResult GetPagedTasks(TaskPageQuery query)
    {
        var filtered = TaskPageQueryBuilder.BuildFilteredQuery(Context, query);
        var sorted = TaskPageQueryBuilder.ApplySortQuery(filtered, query.SortType);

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
            ? [.. idQuery]
            : idQuery.Skip(skip).Take(pageSize).ToList();

        if (pageIds.Count == 0)
        {
            return new TaskPageResult([], totalCount);
        }

        var itemsById = GetBaseQuery()
            .Where(t => pageIds.Contains(t.Id))
            .ToDictionary(t => t.Id);

        List<TaskItem> orderedItems = [.. pageIds
            .Where(itemsById.ContainsKey)
            .Select(id => itemsById[id])];

        return new TaskPageResult(orderedItems, totalCount);
    }

    public Task<List<TaskItem>> GetAllForDashboardAsync(CancellationToken cancellationToken = default) =>
        GetDashboardQuery().ToListAsync(cancellationToken);

    public List<TaskItem> GetTasksForDate(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return [.. GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end)];
    }

    public List<TaskItem> GetTodayTasks()
    {
        var today = TodoDay.Today;
        var start = today.Date;
        var end = today.Tomorrow.Date;
        return [.. GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate >= start && t.ScheduledDate < end)];
    }

    public List<TaskItem> GetTomorrowTasks() => GetTasksForDate(TodoDay.Today.Tomorrow.ToDateTime());

    public List<TaskItem> GetNotConfiguredTasks() =>
        [.. GetBaseQuery().Where(t => t.Status == TaskStatus.NotConfigured)];

    public int GetNotConfiguredCount() =>
        Context.Tasks.AsNoTracking().Count(t => t.Status == TaskStatus.NotConfigured);

    public List<TaskItem> GetOverdueTasks()
    {
        var today = TodoDay.Today;
        var todayStart = today.Date;
        return [.. GetBaseQuery()
            .WhereActive()
            .Where(t => t.ScheduledDate != null && t.ScheduledDate < todayStart)
            .Where(t => !t.Conditions.Any(c => c.Condition != null && c.Condition.IsActive != c.RequireActive))
            .ToList()
            .Where(t => !t.IsCurrentlySnoozed(today))];
    }

    public List<TaskItem> GetTasksUnblockedBy(int taskId) =>
        [.. GetBaseQuery()
            .WhereActive()
            .Where(t => t.InverseRelations.Any(r => r.Type == RelationType.Blocks && r.SourceTaskId == taskId))
            .Where(t => !t.Conditions.Any(c => c.Condition != null && c.Condition.IsActive != c.RequireActive))
            .Where(t => !t.InverseRelations.Any(r =>
                r.Type == RelationType.Blocks &&
                r.SourceTaskId != taskId &&
                r.SourceTask != null &&
                (r.SourceTask.Status == TaskStatus.Planned || r.SourceTask.Status == TaskStatus.Blocked)))];

    public List<TaskItem> GetTasksForAutocomplete() =>
        [.. GetDbSet()
            .AsNoTracking()
            .WhereActive()
            .OrderBy(t => t.Title)];

    public TaskItem? GetProcrastinationTask(List<int> excludeIds)
    {
        var today = TodoDay.Today;
        return GetBaseQuery()
            .Where(t => t.Status == TaskStatus.Planned &&
                        t.DateSource == DateSource.AutoFlexible &&
                        t.Interest >= AppConfig.MinProcrastinationInterest &&
                        !excludeIds.Contains(t.Id))
            .ToList()
            .Where(t => !t.IsCurrentlySnoozed(today))
            .OrderByDescending(t => t.Interest - Math.Sqrt(t.Priority?.Order ?? 99))
            .FirstOrDefault();
    }

    public List<TaskItem> GetRecurringCandidatesForPlanner() => Context.FindRecurringCandidatesForPlanner();

    #endregion

    #region Task Status & Lifecycle Management

    public void CompleteTask(int taskId, DateTime? completedDate = null) =>
        TaskLifecycleHelper.SetTaskStatusAndHandleRecurrence(
            Context, GetById(taskId), TaskStatus.Completed, completedDate, _recurrenceService,
            (id, action) => UpdatePartial(id, action), Add, NotifyChanged);

    public void MarkIrrelevant(int taskId) =>
        TaskLifecycleHelper.SetTaskStatusAndHandleRecurrence(
            Context, GetById(taskId), TaskStatus.Irrelevant, null, _recurrenceService,
            (id, action) => UpdatePartial(id, action), Add, NotifyChanged);

    public RestoreIrrelevantResult RestoreFromIrrelevant(int taskId, bool forceDeleteModifiedNext = false)
    {
        var trackedTask = GetTrackedQuery()
            .Include(t => t.Subtasks)
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
            .FirstOrDefault(t => t.Id == taskId);

        if (trackedTask == null)
        {
            return new RestoreIrrelevantResult(RestoreIrrelevantStatus.NotFound, "Задача не найдена.");
        }

        if (trackedTask.Status != TaskStatus.Irrelevant)
        {
            return new RestoreIrrelevantResult(RestoreIrrelevantStatus.Restored);
        }

        TaskItem? removedNextInstance = null;
        if (trackedTask.IsRecurring && trackedTask.RecurrenceType != RecurrenceType.None)
        {
            var seriesId = trackedTask.RecurrenceSourceId ?? trackedTask.Id;
            var subsequentInstances = Context.Tasks
                .Include(t => t.Subtasks)
                .Where(t => t.Id > trackedTask.Id && (t.RecurrenceSourceId == seriesId || t.Id == seriesId))
                .OrderBy(t => t.Id)
                .ToList();

            if (subsequentInstances.Any(t => t.Status == TaskStatus.Completed))
            {
                return new RestoreIrrelevantResult(
                    RestoreIrrelevantStatus.BlockedNextCompleted,
                    "Нельзя вернуть задачу: следующий экземпляр серии уже выполнен.");
            }

            var nextInstance = subsequentInstances.FirstOrDefault();
            if (nextInstance != null)
            {

                var isModified = IsNextRecurringInstanceModified(trackedTask, nextInstance);
                if (isModified && !forceDeleteModifiedNext)
                {
                    return new RestoreIrrelevantResult(
                        RestoreIrrelevantStatus.RequiresConfirmationNextModified,
                        $"Следующий экземпляр «{nextInstance.Title}» был изменён. При возврате этой задачи его изменения будут потеряны.",
                        nextInstance.Id,
                        nextInstance.Title);
                }

                var nextRelations = Context.TaskRelations
                    .Where(r => r.SourceTaskId == nextInstance.Id || r.TargetTaskId == nextInstance.Id)
                    .ToList();
                if (nextRelations.Count > 0)
                {
                    Context.TaskRelations.RemoveRange(nextRelations);
                }

                var affectedRules = Context.RecurringRelationRules
                    .Where(rr => rr.LastLinkedSourceTaskId == nextInstance.Id || rr.LastLinkedTargetTaskId == nextInstance.Id)
                    .ToList();
                foreach (var rule in affectedRules)
                {
                    if (rule.LastLinkedSourceTaskId == nextInstance.Id) rule.LastLinkedSourceTaskId = null;
                    if (rule.LastLinkedTargetTaskId == nextInstance.Id) rule.LastLinkedTargetTaskId = null;
                }

                removedNextInstance = nextInstance;
                Context.Tasks.Remove(nextInstance);
            }
        }

        trackedTask.Status = TaskStatus.Planned;
        trackedTask.CompletedDate = null;
        if (trackedTask.SnoozedUntilDate.HasValue && new TodoDay(trackedTask.SnoozedUntilDate.Value) > TodoDay.Today)
        {
            trackedTask.IsSnoozeActive = true;
        }
        trackedTask.LastChangesOn = DateTime.UtcNow;

        SaveChangesOrClearTracker();

        if (removedNextInstance != null)
        {
            RecurringSeriesHelper.TransferRecurringRelationsOnClone(Context, removedNextInstance, trackedTask);
        }

        NotifyChanged();
        return new RestoreIrrelevantResult(RestoreIrrelevantStatus.Restored);
    }

    private static bool IsNextRecurringInstanceModified(TaskItem skippedTask, TaskItem nextInstance)
    {
        if (nextInstance.Title != skippedTask.Title
            || nextInstance.Description != skippedTask.Description
            || nextInstance.EstimatedMinutes != skippedTask.EstimatedMinutes
            || nextInstance.Complexity != skippedTask.Complexity
            || nextInstance.Interest != skippedTask.Interest
            || nextInstance.DateSource == DateSource.Manual
            || nextInstance.Subtasks.Count != skippedTask.Subtasks.Count
            || nextInstance.Subtasks.Any(s => s.Status == TaskStatus.Completed))
        {
            return true;
        }

        return (nextInstance.LastChangesOn - nextInstance.CreatedDate).TotalSeconds > 1;
    }

    public void RestoreTaskState(
        int taskId,
        TaskStatus status,
        DateTime? scheduledDate,
        DateSource dateSource,
        DateTime? snoozedUntilDate,
        bool isSnoozeActive,
        DateTime? completedDate)
    {
        UpdatePartial(taskId, t =>
        {
            t.Status = status;
            t.ScheduledDate = scheduledDate;
            t.DateSource = dateSource;
            t.SnoozedUntilDate = snoozedUntilDate;
            t.IsSnoozeActive = isSnoozeActive;
            t.CompletedDate = completedDate;
        });
    }

    public void RestoreTaskEscalations(
        int taskId,
        IReadOnlyList<(int EscalationId, DateTime EscalationDate, bool IsApplied)> escalations)
    {
        if (escalations.Count == 0) return;

        var task = Context.Tasks
            .Include(t => t.PriorityEscalations)
            .FirstOrDefault(t => t.Id == taskId);
        if (task == null) return;

        var changed = false;
        foreach (var (escalationId, escalationDate, isApplied) in escalations)
        {
            var esc = task.PriorityEscalations.FirstOrDefault(e => e.Id == escalationId);
            if (esc == null) continue;

            if (esc.EscalationDate != escalationDate || esc.IsApplied != isApplied)
            {
                esc.EscalationDate = escalationDate;
                esc.IsApplied = isApplied;
                esc.LastChangesOn = DateTime.UtcNow;
                changed = true;
            }
        }

        if (changed)
        {
            task.LastChangesOn = DateTime.UtcNow;
            SaveChangesOrClearTracker();
            NotifyChanged();
        }
    }

    public void ReopenTask(int taskId)
    {
        UpdatePartial(taskId, t =>
        {
            t.Status = TaskStatus.Planned;
            t.CompletedDate = null;
            if (t.SnoozedUntilDate.HasValue && new TodoDay(t.SnoozedUntilDate.Value) > TodoDay.Today)
            {
                t.IsSnoozeActive = true;
            }
        });
        TaskLifecycleHelper.RestoreAutoIrrelevantSubtasksForParent(Context, taskId);
        NotifyChanged();
    }

    public void ToggleSubtaskStatus(int subtaskId) =>
        TaskLifecycleHelper.ToggleSubtaskStatus(Context, subtaskId, NotifyChanged);

    public void CompleteSubtask(int subtaskId) =>
        TaskLifecycleHelper.CompleteSubtask(Context, subtaskId, NotifyChanged);

    public void ReopenSubtask(int subtaskId) =>
        TaskLifecycleHelper.ReopenSubtask(Context, subtaskId, NotifyChanged);

    public void MarkSubtaskIrrelevant(int subtaskId) =>
        TaskLifecycleHelper.MarkSubtaskIrrelevant(Context, subtaskId, NotifyChanged);

    public void RestoreSubtaskFromIrrelevant(int subtaskId) =>
        TaskLifecycleHelper.RestoreSubtaskFromIrrelevant(Context, subtaskId, NotifyChanged);

    public void ToggleSubtaskFavorite(int subtaskId) =>
        TaskLifecycleHelper.ToggleSubtaskFavorite(Context, subtaskId, NotifyChanged);

    public void DeleteRelation(int relationId) =>
        TaskLifecycleHelper.DeleteRelation(Context, relationId, NotifyChanged);

    public void ApplyPriorityEscalation(int taskId, int targetPriorityId, IEnumerable<int> appliedEscalationIds, bool saveChanges = true) =>
        TaskLifecycleHelper.ApplyPriorityEscalation(Context, taskId, targetPriorityId, appliedEscalationIds, saveChanges, NotifyChanged);

    public void NormalizeTaskDateSources(bool saveChanges = true)
    {
        var hasChanges = TaskDateNormalizer.NormalizeDateSources(Context, _recurrenceService);
        if (saveChanges && (hasChanges || Context.ChangeTracker.HasChanges()))
        {
            SaveChangesOrClearTracker();
            NotifyChanged();
        }
    }

    public void NormalizeTaskRelations(bool saveChanges = true)
    {
        var hasChanges = RelationNormalizer.NormalizeTaskRelations(Context, _tagRepository.Value);
        if (saveChanges && (hasChanges || Context.ChangeTracker.HasChanges()))
        {
            SaveChangesOrClearTracker();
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

    #endregion
}
