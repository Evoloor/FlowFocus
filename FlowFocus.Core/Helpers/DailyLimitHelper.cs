using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Helpers;

/// <summary>
/// Правила учёта задач в дневных лимитах (синхронизированы с планировщиком распределения).
/// </summary>
public static class DailyLimitHelper
{
    /// <summary>
    /// Определяет, занимает ли задача (или её выполненные за этот день подзадачи в режиме времени подзадач)
    /// дневной лимит указанного туду-дня.
    /// </summary>
    public static bool CountsTowardDayLimit(TaskItem task, TodoDay day)
    {
        if (task.UsesSubtaskTimeMode && HasCompletedSubtaskOnDay(task, day))
        {
            return true;
        }

        if (task.Status == TaskStatus.Completed)
        {
            var completedDate = task.CompletedDate ?? task.ScheduledDate;
            return completedDate.HasValue && day.IsSameDay(completedDate);
        }

        return task.IsActive && task.ScheduledDate.HasValue && day.IsSameDay(task.ScheduledDate);
    }

    public static bool HasCompletedSubtaskOnDay(TaskItem task, TodoDay day) =>
        task.Subtasks.Any(s =>
            s.Status == TaskStatus.Completed
            && s.EstimatedMinutes is > 0
            && s.CompletedDate.HasValue
            && day.IsSameDay(s.CompletedDate));

    /// <summary>
    /// Суммарная занятость туду-дня по числу задач, минутам и сложности
    /// (согласована с планировщиком распределения).
    /// </summary>
    public static (int TaskCount, int TotalMinutes, int TotalComplexity) CalculateDayUsage(
        IEnumerable<TaskItem> tasks,
        TodoDay day)
    {
        var count = 0;
        var minutes = 0;
        var complexity = 0;

        foreach (var t in tasks)
        {
            if (t.UsesSubtaskTimeMode)
            {
                foreach (var s in t.Subtasks)
                {
                    if (s.Status == TaskStatus.Completed
                        && s.EstimatedMinutes is > 0
                        && s.CompletedDate.HasValue
                        && day.IsSameDay(s.CompletedDate))
                    {
                        minutes += s.EstimatedMinutes.Value;
                    }
                }
            }

            if (t.Status == TaskStatus.Completed)
            {
                var completedDate = t.CompletedDate ?? t.ScheduledDate;
                if (completedDate.HasValue && day.IsSameDay(completedDate))
                {
                    count++;
                    complexity += t.TotalComplexity;
                    if (!t.UsesSubtaskTimeMode)
                    {
                        minutes += t.EstimatedMinutes ?? 0;
                    }
                }
            }
            else if (t.IsActive && t.ScheduledDate.HasValue && day.IsSameDay(t.ScheduledDate))
            {
                count++;
                complexity += t.TotalComplexity;
                minutes += t.TotalEstimatedMinutes;
            }
        }

        return (count, minutes, complexity);
    }
}
