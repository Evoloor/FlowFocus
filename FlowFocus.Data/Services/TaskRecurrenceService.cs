using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Services;

/// <summary>
/// Реализация сервиса управления и расчета повторяющихся задач
/// </summary>
public class TaskRecurrenceService : ITaskRecurrenceService
{
    public DateTime? CalculateNextRecurrenceDate(TaskItem task)
    {
        // Расчёт следующей даты повторения выполняется от фактической даты завершения (при пропуске просрочки — от её даты, иначе от сегодня).
        // Для DayOfYear опираемся на календарный якорь (RecurrenceMonth/RecurrenceDay) и текущий цикл задачи.
        var today = TodoDay.Today;
        var completedDate = (task.CompletedDate
            ?? (task.ScheduledDate.HasValue && today.IsOverdue(task.ScheduledDate)
                ? task.ScheduledDate.Value
                : today.ToDateTime())).Date;
        if (task.RecurrenceType == RecurrenceType.DayOfYear)
        {
            var (month, day) = ResolveDayOfYear(task, task.ScheduledDate ?? completedDate);
            var anchorYear = task.ScheduledDate.HasValue
                ? Math.Max(task.ScheduledDate.Value.Year, completedDate.Year)
                : completedDate.Year;

            var candidate = CalculateDayOfYearDate(anchorYear, month, day);
            if (candidate <= completedDate || (task.ScheduledDate.HasValue && candidate <= task.ScheduledDate.Value.Date))
            {
                candidate = CalculateDayOfYearDate(anchorYear + 1, month, day);
            }

            return candidate;
        }

        if (task.RecurrenceType == RecurrenceType.WeekDays)
        {
            var baseDate = task.ScheduledDate.HasValue && task.ScheduledDate.Value.Date > completedDate
                ? task.ScheduledDate.Value.Date
                : completedDate;
            return CalculateNextRecurrenceDateFromBase(task, baseDate);
        }

        return CalculateNextRecurrenceDateFromBase(task, completedDate);
    }

    public DateTime? CalculateNextRecurrenceDateFromBase(TaskItem task, DateTime baseDate)
    {
        return task.RecurrenceType switch
        {
            RecurrenceType.EveryN => task.RecurrenceUnit switch
            {
                RecurrenceUnit.Days => baseDate.AddDays(task.RecurrenceInterval ?? 1),
                RecurrenceUnit.Months => CalculateNextMonthDate(baseDate, task.RecurrenceInterval ?? 1),
                RecurrenceUnit.Years => CalculateNextYearDate(baseDate, task.RecurrenceInterval ?? 1),
                _ => baseDate.AddDays(task.RecurrenceInterval ?? 1)
            },
            RecurrenceType.WeekDays => CalculateNextWeekDayDate(baseDate, task.RecurrenceWeekDays ?? 0),
            RecurrenceType.DayOfYear => CalculateNextDayOfYearFromBase(task, baseDate),
            _ => null
        };
    }

    public static DateTime CalculateDayOfYearDate(int year, int month, int day)
    {
        var safeMonth = Math.Clamp(month, 1, 12);
        var daysInMonth = DateTime.DaysInMonth(year, safeMonth);
        return new(year, safeMonth, Math.Clamp(day, 1, daysInMonth));
    }

    private static (int Month, int Day) ResolveDayOfYear(TaskItem task, DateTime fallback)
    {
        var month = task.RecurrenceMonth is >= 1 and <= 12 ? task.RecurrenceMonth.Value : fallback.Month;
        var day = task.RecurrenceDay is >= 1 and <= 31 ? task.RecurrenceDay.Value : fallback.Day;
        return (month, day);
    }

    private static DateTime CalculateNextDayOfYearFromBase(TaskItem task, DateTime baseDate)
    {
        var (month, day) = ResolveDayOfYear(task, baseDate);
        var sameYear = CalculateDayOfYearDate(baseDate.Year, month, day);
        return sameYear > baseDate.Date
            ? sameYear
            : CalculateDayOfYearDate(baseDate.Year + 1, month, day);
    }

    public void HandleTaskCompletionRecurrence(TaskItem sourceTask, Func<int, DateTime?, DateTime?, bool> existsPredicate, Action<TaskItem> onNewTaskCreated)
    {
        try
        {
            var sourceId = sourceTask.RecurrenceSourceId ?? sourceTask.Id;
            var hasUnsatisfiedCondition = sourceTask.Conditions.Any(c => c.IsBlocking);
            if (hasUnsatisfiedCondition)
            {
                if (existsPredicate(sourceId, null, null)) return;

                var blockedCopy = CloneTaskItem(sourceTask, scheduledDate: null, dateSource: DateSource.AutoFixed, recurrenceSourceId: sourceId);
                blockedCopy.ScheduledDate = null;
                blockedCopy.Status = TaskStatus.Blocked;
                onNewTaskCreated(blockedCopy);
                return;
            }

            var nextDate = CalculateNextRecurrenceDate(sourceTask);
            if (nextDate == null) return;

            var todayDt = TodoDay.Today.ToDateTime();
            while (nextDate != null && nextDate.Value.Date <= todayDt.Date)
            {
                nextDate = CalculateNextRecurrenceDateFromBase(sourceTask, nextDate.Value.Date);
            }

            if (nextDate == null) return;

            var start = nextDate.Value.Date;
            var end = start.AddDays(1);

            var exists = existsPredicate(sourceId, start, end);
            if (exists) return;

            var newTask = CloneTaskItem(sourceTask, scheduledDate: nextDate, dateSource: DateSource.AutoFixed, recurrenceSourceId: sourceId);
            onNewTaskCreated(newTask);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"HandleTaskCompletionRecurrence error for task {sourceTask?.Id}: {ex}");
            throw;
        }
    }

    private static TaskItem CloneTaskItem(
        TaskItem source,
        DateTime? scheduledDate = null, 
        DateSource? dateSource = null, 
        int? recurrenceSourceId = null)
    {
        var hasAppliedEscalation = source.PriorityEscalations?.Any(e => e.IsApplied) == true;
        var basePriorityId = source.BasePriorityId ?? (hasAppliedEscalation ? (int?)null : source.PriorityId);

        var newTask = new TaskItem
        {
            Title = source.Title,
            Description = source.Description,
            Status = TaskStatus.Planned,
            PriorityId = basePriorityId,
            BasePriorityId = basePriorityId,
            Interest = source.Interest,
            Complexity = source.Complexity,
            EstimatedMinutes = source.EstimatedMinutes,
            IsFavorite = source.IsFavorite,
            HideUnderSpoiler = source.HideUnderSpoiler,
            ScheduledDate = scheduledDate ?? source.ScheduledDate,
            DateSource = dateSource ?? source.DateSource,
            SnoozedUntilDate = null,
            IsSnoozeActive = false,
            IsRecurring = source.IsRecurring,
            RecurrenceType = source.RecurrenceType,
            RecurrenceUnit = source.RecurrenceUnit,
            RecurrenceInterval = source.RecurrenceInterval,
            RecurrenceWeekDays = source.RecurrenceWeekDays,
            RecurrenceMonth = source.RecurrenceMonth,
            RecurrenceDay = source.RecurrenceDay,
            RecurrenceSourceId = recurrenceSourceId ?? source.RecurrenceSourceId,
            CreatedDate = DateTime.UtcNow,
            Tags = [.. source.Tags?.Select(t => new TaskTag { TagId = t.TagId }) ?? []],
            Conditions = [.. source.Conditions?.Select(c => new TaskCondition { ConditionId = c.ConditionId, RequireActive = c.RequireActive }) ?? []],
            PriorityEscalations = source.RecurrenceType == RecurrenceType.DayOfYear
                ? [.. source.PriorityEscalations?
                    .Where(e => e.IsRecurring)
                    .Select(e =>
                    {
                        var (anchorMonth, anchorDay) = ResolveDayOfYear(source, source.ScheduledDate ?? e.EscalationDate);
                        return new PriorityEscalation
                        {
                            TargetPriorityId = e.TargetPriorityId,
                            EscalationDate = CalculateNextEscalationDate(e.EscalationDate, scheduledDate, anchorMonth, anchorDay),
                            IsApplied = false,
                            IsRecurring = true
                        };
                    }) ?? []]
                : []
        };

        if (source.Subtasks is { Count: > 0 })
        {
            newTask.Subtasks = [.. source.Subtasks.Select((s, i) => new SubtaskItem
            {
                Title = s.Title,
                Description = s.Description,
                HideUnderSpoiler = s.HideUnderSpoiler,
                IsFavorite = s.IsFavorite,
                Interest = s.Interest,
                Complexity = s.Complexity,
                EstimatedMinutes = s.EstimatedMinutes,
                Status = TaskStatus.Planned,
                CreatedDate = DateTime.UtcNow,
                ParentTask = newTask,
                SortOrder = i
            })];
        }

        return newTask;
    }

    internal static DateTime ShiftRecurringEscalationDate(DateTime originalEscalationDate, DateTime targetTaskDate, TaskItem task)
    {
        var (anchorMonth, anchorDay) = ResolveDayOfYear(task, targetTaskDate);
        var escMonth = originalEscalationDate.Month;
        var escDay = originalEscalationDate.Day;

        var anchorInOriginalYear = CalculateDayOfYearDate(originalEscalationDate.Year, anchorMonth, anchorDay);
        var isAfterAnchor = originalEscalationDate.Date > anchorInOriginalYear
                            && (originalEscalationDate.Date - anchorInOriginalYear).TotalDays <= 180;

        if (isAfterAnchor)
        {
            return CalculateDayOfYearDate(targetTaskDate.Year, escMonth, escDay);
        }

        var candidateSameYear = CalculateDayOfYearDate(targetTaskDate.Year, escMonth, escDay);
        return candidateSameYear <= targetTaskDate.Date
            ? candidateSameYear
            : CalculateDayOfYearDate(targetTaskDate.Year - 1, escMonth, escDay);
    }

    private static DateTime CalculateNextEscalationDate(DateTime originalDate, DateTime? targetTaskDate, int anchorMonth, int anchorDay)
    {
        var year = originalDate.Year + 1;
        var next = CalculateDayOfYearDate(year, originalDate.Month, originalDate.Day);

        if (targetTaskDate.HasValue)
        {
            var anchorInOriginalYear = CalculateDayOfYearDate(originalDate.Year, anchorMonth, anchorDay);
            var isAfterAnchor = originalDate.Date > anchorInOriginalYear
                                && (originalDate.Date - anchorInOriginalYear).TotalDays <= 180;

            if (isAfterAnchor)
            {
                year = Math.Max(year, targetTaskDate.Value.Year);
                next = CalculateDayOfYearDate(year, originalDate.Month, originalDate.Day);
            }
            else
            {
                while (CalculateDayOfYearDate(year + 1, originalDate.Month, originalDate.Day) <= targetTaskDate.Value.Date)
                {
                    year++;
                    next = CalculateDayOfYearDate(year, originalDate.Month, originalDate.Day);
                }
            }
        }

        return next;
    }

    private static DateTime CalculateNextMonthDate(DateTime baseDate, int monthsInterval)
    {
        var interval = monthsInterval <= 0 ? 1 : monthsInterval;
        var target = baseDate.AddMonths(interval);
        var daysInTarget = DateTime.DaysInMonth(target.Year, target.Month);
        return new(target.Year, target.Month, Math.Min(baseDate.Day, daysInTarget));
    }

    private static DateTime CalculateNextYearDate(DateTime baseDate, int yearsInterval)
    {
        int interval = yearsInterval <= 0 ? 1 : yearsInterval;
        int targetYear = baseDate.Year + interval;
        int daysInTarget = DateTime.DaysInMonth(targetYear, baseDate.Month);
        return new(targetYear, baseDate.Month, Math.Min(baseDate.Day, daysInTarget));
    }

    private static DateTime CalculateNextWeekDayDate(DateTime baseDate, int weekDaysMask)
    {
        var currentDay = (int)baseDate.DayOfWeek;

        for (var i = 1; i <= 7; i++)
        {
            var nextDay = (currentDay + i) % 7;
            var nextMaskDay = nextDay == 0 ? 64 : 1 << (nextDay - 1);

            if ((weekDaysMask & nextMaskDay) != 0)
            {
                return baseDate.AddDays(i);
            }
        }

        return baseDate.AddDays(7);
    }
}
