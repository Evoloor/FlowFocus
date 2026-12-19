using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Services;

/// <summary>
/// Движок подбора идеальной задачи для прокрастинации
/// </summary>
public static class ProcrastinationEngine
{
    /// <summary>
    /// Расчет идеальной задачи для прокрастинации:
    /// Выбирается активная незаблокированная неотложенная задача с гибкой авто-датой и интересностью не ниже порога,
    /// имеющая максимальный результат выражения: Interest - sqrt(Priority.Order).
    /// </summary>
    public static TaskItem? SelectIdealProcrastinationTask(IEnumerable<TaskItem> tasks)
    {
        var today = TodoDay.Today;
        return tasks
            .Where(t => t.Status == TaskStatus.Planned
                        && t.DateSource == DateSource.AutoFlexible
                        && (t.Interest ?? 0) >= AppConfig.MinProcrastinationInterest
                        && !t.IsCurrentlySnoozed(today))
            .OrderByDescending(t => (double)(t.Interest ?? 0) - Math.Sqrt(t.Priority?.Order ?? 99))
            .FirstOrDefault();
    }
}
