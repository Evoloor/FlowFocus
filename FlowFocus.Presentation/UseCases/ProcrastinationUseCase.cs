using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

/// <summary>
/// Сценарий подбора интересной задачи в режиме прокрастинации и взятия её на сегодня.
/// </summary>
public sealed class ProcrastinationUseCase(
    ITaskRepository taskRepo,
    INotificationService notificationService)
{
    public TaskItem? GetNextTask(IReadOnlyCollection<int> excludedTaskIds)
    {
        return taskRepo.GetProcrastinationTask([.. excludedTaskIds]);
    }

    public void AddToToday(TaskItem task)
    {
        task.ScheduledDate = TodoDay.Today.ToDateTime();
        task.DateSource = DateSource.Manual;
        task.SnoozedUntilDate = null;
        task.IsSnoozeActive = false;
        task.Status = TaskStatus.Planned;
        taskRepo.Update(task);

        notificationService.NotifyTasksChanged();
    }
}
