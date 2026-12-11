using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

public sealed record TaskCompletionResult(IReadOnlyList<TaskItem> UnblockedTasks);

/// <summary>
/// Сценарии жизненных операций над карточкой задачи и подзадачи.
/// </summary>
public sealed class TaskActionsUseCase(
    ITaskRepository taskRepo,
    IPlannerService plannerService,
    INotificationService notificationService)
{
    public TaskCompletionResult CompleteTask(int taskId)
    {
        var unblockedTaskIds = taskRepo.GetTasksUnblockedBy(taskId).Select(t => t.Id).ToList();

        taskRepo.CompleteTask(taskId);
        plannerService.UpdateBlockedStatuses();

        var unblockedTasks = unblockedTaskIds
            .Select(id => taskRepo.GetById(id))
            .OfType<TaskItem>()
            .ToList();

        notificationService.NotifyTasksChanged();
        return new TaskCompletionResult(unblockedTasks);
    }

    public void ReopenTask(int taskId)
    {
        taskRepo.ReopenTask(taskId);
        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public void ToggleFavorite(TaskItem task)
    {
        task.IsFavorite = !task.IsFavorite;
        taskRepo.Update(task);
        notificationService.NotifyTasksChanged();
    }

    public void MarkIrrelevant(int taskId)
    {
        taskRepo.MarkIrrelevant(taskId);
        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public void RestoreFromIrrelevant(int taskId)
    {
        taskRepo.RestoreFromIrrelevant(taskId);
        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public void DeleteTask(int taskId)
    {
        taskRepo.Delete(taskId);
        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public void ToggleSubtaskStatus(SubtaskItem subtask, bool completed)
    {
        taskRepo.ToggleSubtaskStatus(subtask.Id);
        subtask.Status = completed ? TaskStatus.Completed : TaskStatus.Planned;
        subtask.CompletedDate = completed ? DateTime.UtcNow : null;
        notificationService.NotifyTasksChanged();
    }

    public void ToggleSubtaskFavorite(SubtaskItem subtask)
    {
        var targetFavorite = !subtask.IsFavorite;
        taskRepo.ToggleSubtaskFavorite(subtask.Id);
        subtask.IsFavorite = targetFavorite;
        notificationService.NotifyTasksChanged();
    }
}
