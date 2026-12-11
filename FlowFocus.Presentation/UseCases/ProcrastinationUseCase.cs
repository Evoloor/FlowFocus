using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

public sealed record ProcrastinationPlacementCheck(bool CanAdd, bool HasSpace, TaskItem? DisplaceCandidate);

/// <summary>
/// Сценарий подбора задачи в режиме прокрастинации и добавления её на сегодня с проверкой лимитов.
/// </summary>
public sealed class ProcrastinationUseCase(
    ITaskRepository taskRepo,
    ISettingsRepository settingsRepo,
    INotificationService notificationService)
{
    public TaskItem? GetNextTask(IReadOnlyCollection<int> excludedTaskIds)
    {
        return taskRepo.GetProcrastinationTask(excludedTaskIds.ToList());
    }

    public ProcrastinationPlacementCheck CheckAddToToday(TaskItem task)
    {
        var settings = settingsRepo.GetUserSettings();
        if (settings == null)
        {
            return new ProcrastinationPlacementCheck(false, false, null);
        }

        var todayTasks = taskRepo.GetTodayTasks();
        var todayCount = todayTasks.Count;
        var todayComplexity = todayTasks.Sum(t => t.TotalComplexity);
        var todayTime = todayTasks.Sum(t => t.TotalEstimatedMinutes);

        var hasSpace = todayCount < settings.DailyTaskLimit &&
                       todayComplexity + task.TotalComplexity <= settings.DailyComplexityLimit &&
                       todayTime + task.TotalEstimatedMinutes <= settings.DailyTimeLimit;

        var candidate = hasSpace ? null : taskRepo.GetLeastPriorityTaskOfDay();
        return new ProcrastinationPlacementCheck(true, hasSpace, candidate);
    }

    public void AddToToday(TaskItem task, TaskItem? taskToDisplace = null)
    {
        if (taskToDisplace != null)
        {
            taskToDisplace.ScheduledDate = null;
            taskToDisplace.DateSource = DateSource.AutoFlexible;
            taskRepo.Update(taskToDisplace);
        }

        task.ScheduledDate = TodoDay.Today.ToDateTime();
        task.DateSource = DateSource.Manual;
        task.Status = TaskStatus.Planned;
        taskRepo.Update(task);

        notificationService.NotifyTasksChanged();
    }
}
