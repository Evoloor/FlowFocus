using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories.Helpers;

/// <summary>
/// Управление жизненным циклом задач, подзадач, связей и эскалаций приоритета в репозитории.
/// </summary>
internal static class TaskLifecycleHelper
{
    public static void SetTaskStatusAndHandleRecurrence(
        StorageContext context,
        TaskItem? task,
        TaskStatus targetStatus,
        DateTime? explicitCompletedDate,
        ITaskRecurrenceService recurrenceService,
        Action<int, Action<TaskItem>> updatePartial,
        Action<TaskItem> addTask,
        Action notifyChanged)
    {
        if (task == null) return;
        if (targetStatus == TaskStatus.Irrelevant && task.Status == TaskStatus.Completed) return;

        var completedDate = targetStatus == TaskStatus.Completed
            ? (explicitCompletedDate?.Date ?? DetermineCompletionDate(task.ScheduledDate))
            : (DateTime?)null;

        var irrelevantDate = targetStatus == TaskStatus.Irrelevant
            ? TodoDay.Today.ToDateTime()
            : (DateTime?)null;

        updatePartial(task.Id, t =>
        {
            t.Status = targetStatus;
            t.CompletedDate = completedDate;
            t.IrrelevantDate = irrelevantDate;
            if (targetStatus is TaskStatus.Completed or TaskStatus.Irrelevant)
            {
                t.IsSnoozeActive = false;
            }
        });

        if (targetStatus is TaskStatus.Completed or TaskStatus.Irrelevant)
        {
            var incomingBlockers = context.TaskRelations
                .Where(r => r.TargetTaskId == task.Id && r.Type == RelationType.Blocks)
                .ToList();
            if (incomingBlockers.Count > 0)
            {
                context.TaskRelations.RemoveRange(incomingBlockers);
                context.SaveChanges();
            }
        }

        if (targetStatus is TaskStatus.Completed or TaskStatus.Irrelevant
            && task.IsRecurring
            && task.RecurrenceType != RecurrenceType.None)
        {
            task.CompletedDate = completedDate;
            TaskItem? createdInstance = null;
            recurrenceService.HandleTaskCompletionRecurrence(
                task,
                (sourceId, start, end) => context.Tasks.AsNoTracking().Any(t =>
                    ((t.RecurrenceSourceId.HasValue && t.RecurrenceSourceId.Value == sourceId) ||
                     (!t.RecurrenceSourceId.HasValue && t.Id == sourceId))
                    && (t.Status == TaskStatus.Planned || t.Status == TaskStatus.Blocked || t.Status == TaskStatus.NotConfigured)
                    && (start.HasValue && end.HasValue
                        ? t.ScheduledDate.HasValue && t.ScheduledDate.Value >= start && t.ScheduledDate.Value < end
                        : !t.ScheduledDate.HasValue)),
                newTask =>
                {
                    addTask(newTask);
                    createdInstance = newTask;
                });

            if (createdInstance != null)
            {
                RecurringSeriesHelper.TransferRecurringRelationsOnClone(context, task, createdInstance);
                notifyChanged();
            }
        }
    }

    public static void ToggleSubtaskStatus(StorageContext context, int subtaskId, Action notifyChanged)
    {
        var subtask = context.Subtasks.Find(subtaskId);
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
        context.SaveChanges();
        notifyChanged();
    }

    public static void CompleteSubtask(StorageContext context, int subtaskId, Action notifyChanged)
    {
        var subtask = context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.Status = TaskStatus.Completed;
        subtask.CompletedDate = DateTime.UtcNow;
        subtask.LastChangesOn = DateTime.UtcNow;
        context.SaveChanges();
        notifyChanged();
    }

    public static void ReopenSubtask(StorageContext context, int subtaskId, Action notifyChanged)
    {
        var subtask = context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.Status = TaskStatus.Planned;
        subtask.CompletedDate = null;
        subtask.LastChangesOn = DateTime.UtcNow;
        context.SaveChanges();
        notifyChanged();
    }

    public static void ToggleSubtaskFavorite(StorageContext context, int subtaskId, Action notifyChanged)
    {
        var subtask = context.Subtasks.Find(subtaskId);
        if (subtask == null) return;

        subtask.IsFavorite = !subtask.IsFavorite;
        subtask.LastChangesOn = DateTime.UtcNow;
        context.SaveChanges();
        notifyChanged();
    }

    public static void DeleteRelation(StorageContext context, int relationId, Action notifyChanged)
    {
        var relation = context.TaskRelations.Find(relationId);
        if (relation == null) return;

        var ruleId = relation.RecurringRuleId;
        context.TaskRelations.Remove(relation);

        if (ruleId.HasValue)
        {
            var otherUses = context.TaskRelations.Any(r => r.Id != relationId && r.RecurringRuleId == ruleId.Value);
            if (!otherUses)
            {
                var rule = context.RecurringRelationRules.Find(ruleId.Value);
                if (rule != null)
                {
                    context.RecurringRelationRules.Remove(rule);
                }
            }
        }

        context.SaveChanges();
        notifyChanged();
    }

    public static void ApplyPriorityEscalation(
        StorageContext context,
        int taskId,
        int targetPriorityId,
        IEnumerable<int> appliedEscalationIds,
        bool saveChanges,
        Action notifyChanged)
    {
        var trackedTask = context.Tasks
            .Include(t => t.Priority)
            .Include(t => t.PriorityEscalations)
            .FirstOrDefault(t => t.Id == taskId);

        if (trackedTask == null || trackedTask.IsInactive) return;

        var changed = false;
        var targetPriority = context.Priorities
            .AsNoTracking()
            .FirstOrDefault(p => p.Id == targetPriorityId);

        if (targetPriority != null)
        {
            var currentOrder = trackedTask.Priority != null && trackedTask.Priority.Id == trackedTask.PriorityId
                ? trackedTask.Priority.Order
                : trackedTask.PriorityId.HasValue
                    ? context.Priorities.AsNoTracking()
                        .Where(p => p.Id == trackedTask.PriorityId.Value)
                        .Select(p => (int?)p.Order)
                        .FirstOrDefault() ?? int.MaxValue
                    : int.MaxValue;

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
            context.SaveChanges();
            notifyChanged();
        }
    }

    private static DateTime DetermineCompletionDate(DateTime? scheduledDate)
    {
        var today = TodoDay.Today;
        return scheduledDate != null && today.IsOverdue(scheduledDate)
            ? scheduledDate.Value.Date
            : today.ToDateTime();
    }
}
