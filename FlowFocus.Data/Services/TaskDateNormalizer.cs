using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data.Repositories.Helpers;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Services;

/// <summary>
/// Сервис нормализации источников дат задач
/// </summary>
public static class TaskDateNormalizer
{
    public static bool NormalizeDateSources(StorageContext context, ITaskRecurrenceService recurrenceService)
    {
        var hasChanges = false;
        var today = TodoDay.Today;
        var todayDt = today.ToDateTime();

        var activeTasks = context.Tasks
            .WhereActive()
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.InverseRelations)
            .Include(t => t.PriorityEscalations)
            .ToList();

        var activeTaskIds = activeTasks.Select(t => t.Id).ToHashSet();

        var activeConditionIds = context.ExternalConditions
            .AsNoTracking()
            .Where(c => c.IsActive)
            .Select(c => c.Id)
            .ToHashSet();

        bool HasUnsatisfiedCondition(TaskItem t) =>
            t.Conditions.Any(c => c.Condition != null
                ? c.Condition.IsActive != c.RequireActive
                : activeConditionIds.Contains(c.ConditionId) != c.RequireActive);

        bool HasActiveBlockerTask(TaskItem t) =>
            t.InverseRelations.Any(r =>
                r.Type == RelationType.Blocks
                && activeTaskIds.Contains(r.SourceTaskId));

        bool ShouldClearOrSkipAutoDate(TaskItem t) =>
            HasUnsatisfiedCondition(t)
            || (!t.RecurrenceType.IsCalendarAnchored() && HasActiveBlockerTask(t));

        // 0a. Снятие истёкших отсрочек при наступлении туду-дня окончания (дата сохраняется для отмены).
        var expiredSnoozes = activeTasks
            .Where(t => t.IsSnoozeActive && t.SnoozedUntilDate.HasValue && new TodoDay(t.SnoozedUntilDate.Value) <= today)
            .ToList();

        if (expiredSnoozes.Count > 0)
        {
            foreach (var task in expiredSnoozes)
            {
                task.IsSnoozeActive = false;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // 0. Нормализация задач, у которых было отключено повторение:
        // Если у активной задачи отключено повторение (!IsRecurring), но сохранились признаки серии повторений (RecurrenceSourceId != null или RecurrenceType != None):
        // - Отвязываем её от серии повторений (RecurrenceSourceId = null) и сбрасываем параметры повтора.
        // - Если статус даты был AutoFixed (унаследованный от повторений), переводим в AutoFlexible, чтобы задача не висела вечным якорем.
        var recurrenceDetachedTasks = activeTasks
            .Where(t => !t.IsRecurring && (t.RecurrenceSourceId != null || t.RecurrenceType != RecurrenceType.None))
            .ToList();

        if (recurrenceDetachedTasks.Count > 0)
        {
            foreach (var task in recurrenceDetachedTasks)
            {
                var oldSeriesId = task.RecurrenceSourceId ?? task.Id;
                task.ResetRecurrence();
                RecurringSeriesHelper.CleanupDetachedRecurrence(context, task, oldSeriesId);
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // 1. Нормализация неназначенных дат для обычных (не повторяющихся) задач:
        // Если ScheduledDate == null и задача не повторяющаяся, её статус должен быть AutoFlexible
        var tasksToNormalize = activeTasks
            .Where(t => t.ScheduledDate == null && !t.IsRecurring && t.RecurrenceSourceId == null && (t.DateSource == DateSource.Manual || t.DateSource == DateSource.AutoFixed))
            .ToList();

        if (tasksToNormalize.Count > 0)
        {
            foreach (var task in tasksToNormalize)
            {
                task.DateSource = DateSource.AutoFlexible;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // 1.1. Нормализация повторяющихся задач со статусом AutoFlexible:
        // Повторяющиеся задачи не могут иметь статус AutoFlexible — они переводятся в AutoFixed.
        var recurringAutoFlexibleTasks = activeTasks
            .Where(t => t.IsRecurring && t.DateSource == DateSource.AutoFlexible)
            .ToList();

        if (recurringAutoFlexibleTasks.Count > 0)
        {
            foreach (var task in recurringAutoFlexibleTasks)
            {
                task.DateSource = DateSource.AutoFixed;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // 1.2. Нормализация просроченных задач с ручной датой:
        // Просроченная задача с DateSource.Manual переводится в AutoFlexible для обычных задач и AutoFixed для повтор-задач.
        var overdueManualTasks = activeTasks
            .Where(t => t.DateSource == DateSource.Manual)
            .Where(t => today.IsOverdue(t.ScheduledDate))
            .ToList();

        if (overdueManualTasks.Count > 0)
        {
            foreach (var task in overdueManualTasks)
            {
                task.DateSource = task.IsRecurring ? DateSource.AutoFixed : DateSource.AutoFlexible;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // 1.3. Сброс дат для заблокированных повторов:
        // - выключенное внешнее условие обнуляет дату у любого авто-повтора;
        // - активная задача-блокер обнуляет дату у интервальных повторов (не календарно-привязанных).
        var blockedRecurringTasks = activeTasks
            .Where(t => t.IsRecurring)
            .Where(t => t.DateSource != DateSource.Manual)
            .Where(ShouldClearOrSkipAutoDate)
            .Where(t => t.ScheduledDate != null)
            .ToList();

        if (blockedRecurringTasks.Count > 0)
        {
            foreach (var task in blockedRecurringTasks)
            {
                task.ScheduledDate = null;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        // Собираем из базы завершённые и пропущенные (Irrelevant) задачи для анализа серии повторений без N+1 запросов
        var lastCompletedDates = context.Tasks
            .AsNoTracking()
            .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate != null)
            .ToList()
            .GroupBy(t => t.RecurrenceSourceId ?? t.Id)
            .ToDictionary(g => g.Key, g => g.Max(t => t.CompletedDate!.Value));

        var skippedSeriesIds = context.Tasks
            .AsNoTracking()
            .Where(t => t.Status == TaskStatus.Irrelevant)
            .ToList()
            .GroupBy(t => t.RecurrenceSourceId ?? t.Id)
            .ToDictionary(g => g.Key, g => g.Max(t => t.LastChangesOn));

        var activeRecurringTasks = activeTasks
            .Where(t => t.IsRecurring)
            .Where(t => t.DateSource != DateSource.Manual)
            .Where(t => !ShouldClearOrSkipAutoDate(t))
            .ToList();

        foreach (var task in activeRecurringTasks)
        {
            var sourceId = task.RecurrenceSourceId ?? task.Id;
            DateTime targetDate;

            if (task.IsCurrentlySnoozed(today))
            {
                var snoozeDt = new TodoDay(task.SnoozedUntilDate!.Value).ToDateTime();
                if (task.RecurrenceType == RecurrenceType.WeekDays && (task.RecurrenceWeekDays ?? 0) > 0)
                {
                    var minDate = task.ScheduledDate.HasValue && task.ScheduledDate.Value.Date > snoozeDt
                        ? task.ScheduledDate.Value.Date
                        : snoozeDt;
                    var dayOfWeek = (int)minDate.DayOfWeek;
                    var dayMask = dayOfWeek == 0 ? 64 : 1 << (dayOfWeek - 1);
                    targetDate = (task.RecurrenceWeekDays!.Value & dayMask) != 0
                        ? minDate
                        : recurrenceService.CalculateNextRecurrenceDateFromBase(task, minDate)!.Value.Date;
                }
                else if (task.RecurrenceType == RecurrenceType.DayOfYear)
                {
                    targetDate = recurrenceService.CalculateNextRecurrenceDateFromBase(task, snoozeDt.AddDays(-1))!.Value.Date;
                    foreach (var esc in task.PriorityEscalations.Where(e => e.IsRecurring && !e.IsApplied))
                    {
                        var shifted = TaskRecurrenceService.ShiftRecurringEscalationDate(esc.EscalationDate, targetDate, task);
                        if (shifted > esc.EscalationDate.Date)
                        {
                            esc.EscalationDate = shifted;
                            esc.LastChangesOn = DateTime.UtcNow;
                            hasChanges = true;
                        }
                    }
                }
                else
                {
                    targetDate = task.ScheduledDate.HasValue && task.ScheduledDate.Value.Date > snoozeDt
                        ? task.ScheduledDate.Value.Date
                        : snoozeDt;
                }
            }
            else if (task.RecurrenceType.IsCalendarAnchored())
            {
                if (task.ScheduledDate.HasValue)
                {
                    targetDate = task.ScheduledDate.Value.Date < todayDt.Date
                        ? todayDt
                        : task.ScheduledDate.Value.Date;
                }
                else if (lastCompletedDates.TryGetValue(sourceId, out var lastCompleted))
                {
                    var nextDate = recurrenceService.CalculateNextRecurrenceDateFromBase(task, lastCompleted);
                    targetDate = (nextDate == null || nextDate.Value.Date <= todayDt.Date)
                        ? todayDt
                        : nextDate.Value.Date;
                }
                else
                {
                    var nextDate = recurrenceService.CalculateNextRecurrenceDateFromBase(task, todayDt.AddDays(-1));
                    targetDate = nextDate?.Date ?? todayDt;
                }
            }
            else if (task.ScheduledDate.HasValue
                     && task.ScheduledDate.Value.Date > todayDt.Date
                     && skippedSeriesIds.TryGetValue(sourceId, out var lastSkippedAt)
                     && (!lastCompletedDates.TryGetValue(sourceId, out var lastComp) || lastSkippedAt >= lastComp))
            {
                // Предыдущий экземпляр был пропущен (Irrelevant): сохраняем уже назначенную будущую дату повтора
                targetDate = task.ScheduledDate.Value.Date;
            }
            else
            {
                DateTime? nextDate = null;

                if (lastCompletedDates.TryGetValue(sourceId, out var lastCompleted))
                {
                    nextDate = recurrenceService.CalculateNextRecurrenceDateFromBase(task, lastCompleted);
                }

                // Если задача не выполнялась вовсе или рассчитанный очередной срок <= today, значит просрочена/должна выполняться сегодня
                targetDate = (nextDate == null || nextDate.Value.Date <= todayDt.Date)
                    ? todayDt
                    : nextDate.Value.Date;
            }

            if (task.ScheduledDate != targetDate || task.DateSource != DateSource.AutoFixed)
            {
                task.ScheduledDate = targetDate;
                task.DateSource = DateSource.AutoFixed;
                task.LastChangesOn = DateTime.UtcNow;
                hasChanges = true;
            }
        }

        // 2.1. Гарантия инварианта: если активная задача не подлежит сбросу авто-даты и имеет статус AutoFixed,
        // то её ScheduledDate после нормализации должен быть непустым.
        var unassignedAutoFixed = activeTasks
            .Where(t => t.DateSource == DateSource.AutoFixed && t.ScheduledDate == null)
            .Where(t => !ShouldClearOrSkipAutoDate(t))
            .ToList();

        if (unassignedAutoFixed.Count > 0)
        {
            foreach (var task in unassignedAutoFixed)
            {
                task.ScheduledDate = task.IsCurrentlySnoozed(today)
                    ? new TodoDay(task.SnoozedUntilDate!.Value).ToDateTime()
                    : todayDt;
                task.LastChangesOn = DateTime.UtcNow;
            }
            hasChanges = true;
        }

        return hasChanges;
    }
}
