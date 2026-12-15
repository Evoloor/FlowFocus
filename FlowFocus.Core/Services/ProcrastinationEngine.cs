using FlowFocus.Core.Models;

namespace FlowFocus.Core.Services;

/// <summary>
/// Движок подбора идеальной задачи для прокрастинации
/// </summary>
public static class ProcrastinationEngine
{
    /// <summary>
    /// Расчет идеальной задачи для прокрастинации:
    /// Выбирается неотложенная задача с Interestingness > 7, имеющая максимальный результат выражения: Interestingness - sqrt(Priority.Order).
    /// </summary>
    public static TaskItem? SelectIdealProcrastinationTask(IEnumerable<TaskItem> tasks)
    {
        var today = TodoDay.Today;
        return tasks
            .Where(t => (t.Interest ?? 0) > 7 && !t.IsCurrentlySnoozed(today))
            .OrderByDescending(t => (double)(t.Interest ?? 0) - Math.Sqrt(t.Priority?.Order ?? 99))
            .FirstOrDefault();
    }
}
