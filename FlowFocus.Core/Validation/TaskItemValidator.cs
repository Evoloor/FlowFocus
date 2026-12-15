using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Core.Validation;

/// <summary>
/// Валидатор свойств модели задачи
/// </summary>
public static class TaskItemValidator
{
    public static bool IsTitleValid(string? title)
    {
        return !string.IsNullOrWhiteSpace(title);
    }

    public static int ClampInterest(int? interest)
    {
        if (!interest.HasValue) return 5;
        return Math.Clamp(interest.Value, 1, 10);
    }

    public static int ClampComplexity(int? complexity)
    {
        if (!complexity.HasValue) return 1;
        return Math.Clamp(complexity.Value, 1, 100);
    }

    public static int ClampEstimatedMinutes(int? minutes)
    {
        if (!minutes.HasValue) return 15;
        return Math.Clamp(minutes.Value, 1, 10000);
    }

    public static void ValidateEscalationRule(PriorityLevel currentPriority, PriorityLevel targetPriority)
    {
        ArgumentNullException.ThrowIfNull(currentPriority);
        ArgumentNullException.ThrowIfNull(targetPriority);

        if (targetPriority.Order >= currentPriority.Order)
        {
            throw new InvalidOperationException("Правило повышения доступно только для более высоких приоритетов.");
        }
    }

    public static void ValidateEscalationRecurrence(TaskItem task, PriorityEscalation escalation)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(escalation);

        if (escalation.IsRecurring && (!task.IsRecurring || task.RecurrenceType != RecurrenceType.DayOfYear))
        {
            throw new InvalidOperationException("Ежегодное повышение приоритета доступно только для повторяющихся задач с типом «Ежегодно по дате (DOY)».");
        }
    }

    public static void ValidateSnooze(TaskItem task, DateTime snoozeUntilDate)
    {
        ArgumentNullException.ThrowIfNull(task);

        if (task.Status == Enums.TaskStatus.NotConfigured)
        {
            throw new InvalidOperationException("Ненастроенную задачу нельзя отложить.");
        }

        if (task.IsInactive)
        {
            throw new InvalidOperationException("Неактивную задачу нельзя отложить.");
        }

        if (new TodoDay(snoozeUntilDate) < TodoDay.Today.Tomorrow)
        {
            throw new InvalidOperationException("Дата окончания отсрочки должна быть не раньше завтрашнего дня.");
        }
    }
}
