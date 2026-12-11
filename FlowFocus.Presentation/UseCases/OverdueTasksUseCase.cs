using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

/// <summary>
/// Сценарий работы с просроченными задачами и их массового перераспределения.
/// </summary>
public sealed class OverdueTasksUseCase(
    ITaskRepository taskRepo,
    ISettingsRepository settingsRepo,
    IPlannerService plannerService,
    INotificationService notificationService)
{
    public List<TaskItem> GetOverdueTasks()
    {
        return taskRepo.GetOverdueTasks();
    }

    public bool HasOverdueTasks(IEnumerable<int> taskIds)
    {
        var today = TodoDay.Today;
        return taskIds.Any(id =>
        {
            var task = taskRepo.GetById(id);
            if (task == null) return false;
            return task.Status != TaskStatus.Completed &&
                   task.Status != TaskStatus.Irrelevant &&
                   today.IsOverdue(task.ScheduledDate);
        });
    }

    public bool AutoDistributeOverdue()
    {
        var settings = settingsRepo.GetUserSettings();
        if (settings == null) return false;

        var overdueTasks = taskRepo.GetOverdueTasks();

        foreach (var task in overdueTasks
                     .Select(overdueTask => taskRepo.GetById(overdueTask.Id))
                     .OfType<TaskItem>()
                     .Where(task => !task.IsRecurring))
        {
            task.ScheduledDate = null;
            task.DateSource = DateSource.AutoFlexible;
            taskRepo.Update(task);
        }

        plannerService.RecalculateAll(settings);
        notificationService.NotifyTasksChanged();
        return true;
    }
}
