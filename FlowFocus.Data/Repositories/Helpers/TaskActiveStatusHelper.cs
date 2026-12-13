using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories.Helpers;

/// <summary>
/// Единый расчёт активного статуса и авто-даты заблокированной повторяющейся задачи при Add/Update.
/// </summary>
internal static class TaskActiveStatusHelper
{
    public static void RecalculateActiveStatusAndRecurringDate(StorageContext context, TaskItem task)
    {
        if (!task.IsActive)
        {
            return;
        }

        EnsureBlockerSourcesLoaded(context, task);
        EnsureConditionsLoaded(context, task);

        var hasUnsatisfiedCondition = HasUnsatisfiedCondition(context, task);
        var isBlocked = hasUnsatisfiedCondition || task.IsBlocked;
        if (task.IsRecurring && task.DateSource != DateSource.Manual
            && (hasUnsatisfiedCondition || (!task.RecurrenceType.IsCalendarAnchored() && task.IsBlocked)))
        {
            task.ScheduledDate = null;
        }

        task.Status = isBlocked
            ? TaskStatus.Blocked
            : TaskStatusCalculator.DetermineActiveStatus(task);
    }

    private static void EnsureBlockerSourcesLoaded(StorageContext context, TaskItem task)
    {
        var missingSourceIds = task.InverseRelations
            .Where(r => r.Type == RelationType.Blocks && r.SourceTask == null && r.SourceTaskId > 0)
            .Select(r => r.SourceTaskId)
            .Distinct()
            .ToList();

        if (missingSourceIds.Count > 0)
        {
            context.Tasks.Where(t => missingSourceIds.Contains(t.Id)).Load();
        }
    }

    private static void EnsureConditionsLoaded(StorageContext context, TaskItem task)
    {
        var missingConditionIds = task.Conditions
            .Where(c => c.Condition == null && c.ConditionId > 0)
            .Select(c => c.ConditionId)
            .Distinct()
            .ToList();

        if (missingConditionIds.Count > 0)
        {
            context.ExternalConditions.Where(c => missingConditionIds.Contains(c.Id)).Load();
        }
    }

    private static bool HasUnsatisfiedCondition(StorageContext context, TaskItem task)
    {
        if (task.Conditions.Count == 0)
        {
            return false;
        }

        var missingConditionIds = task.Conditions
            .Where(c => c.Condition == null && c.ConditionId > 0)
            .Select(c => c.ConditionId)
            .Distinct()
            .ToList();

        var activeIds = missingConditionIds.Count > 0
            ? context.ExternalConditions.AsNoTracking()
                .Where(c => missingConditionIds.Contains(c.Id) && c.IsActive)
                .Select(c => c.Id)
                .ToHashSet()
            : [];

        return task.Conditions.Any(c =>
            c.Condition != null
                ? c.Condition.IsActive != c.RequireActive
                : activeIds.Contains(c.ConditionId) != c.RequireActive);
    }
}
