using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Helpers;

/// <summary>
/// Правила учёта задач в дневных лимитах (синхронизированы с планировщиком распределения).
/// </summary>
public static class DailyLimitHelper
{
    /// <summary>
    /// Определяет, занимает ли задача дневной лимит указанного туду-дня.
    /// Учитываются завершённые в этот день задачи и активные задачи, запланированные на этот день.
    /// </summary>
    public static bool CountsTowardDayLimit(TaskItem task, TodoDay day)
    {
        if (task.Status == TaskStatus.Completed)
        {
            var completedDate = task.CompletedDate ?? task.ScheduledDate;
            return completedDate.HasValue && day.IsSameDay(completedDate);
        }

        return task.IsActive && task.ScheduledDate.HasValue && day.IsSameDay(task.ScheduledDate);
    }
}
