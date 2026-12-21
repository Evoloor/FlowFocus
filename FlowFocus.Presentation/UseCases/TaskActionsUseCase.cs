using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

public sealed record TaskCompletionResult(IReadOnlyList<TaskItem> UnblockedTasks);

public sealed record EscalationUndoItem(
    int EscalationId,
    DateTime EscalationDate,
    bool IsApplied);

public sealed record TaskUndoItem(
    int TaskId,
    TaskStatus Status,
    DateTime? ScheduledDate,
    DateSource DateSource,
    DateTime? SnoozedUntilDate,
    bool IsSnoozeActive,
    DateTime? CompletedDate,
    IReadOnlyList<EscalationUndoItem>? Escalations = null);

public sealed record TaskUndoSnapshot(
    IReadOnlyList<TaskUndoItem> Items,
    IReadOnlyList<int>? AutoFilledTodayTaskIds = null);

/// <summary>
/// Сценарии жизненных операций над карточкой задачи и подзадачи.
/// </summary>
public sealed class TaskActionsUseCase(
    ITaskRepository taskRepo,
    IPlannerService plannerService,
    INotificationService notificationService,
    ISettingsRepository? settingsRepo = null)
{
    public int GetUnblockedCount(int taskId) => taskRepo.GetTasksUnblockedBy(taskId).Count;

    public void RevertToIrrelevantWithoutRecurrence(int taskId)
    {
        var task = taskRepo.GetById(taskId);
        if (task is null) return;

        task.Status = TaskStatus.Irrelevant;
        task.CompletedDate = null;
        task.IsSnoozeActive = false;
        taskRepo.Update(task);
        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public TaskCompletionResult CompleteTask(int taskId)
    {
        var unblockedTaskIds = taskRepo.GetTasksUnblockedBy(taskId).Select(t => t.Id).ToList();

        taskRepo.CompleteTask(taskId);
        plannerService.UpdateBlockedStatuses();

        var unblockedTasks = LoadTasksByIds(unblockedTaskIds);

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

    public TaskCompletionResult MarkIrrelevant(int taskId)
    {
        var unblockedTaskIds = taskRepo.GetTasksUnblockedBy(taskId).Select(t => t.Id).ToList();

        taskRepo.MarkIrrelevant(taskId);
        plannerService.UpdateBlockedStatuses();

        var unblockedTasks = LoadTasksByIds(unblockedTaskIds);

        notificationService.NotifyTasksChanged();
        return new TaskCompletionResult(unblockedTasks);
    }

    public RestoreIrrelevantResult RestoreFromIrrelevant(int taskId, bool forceDeleteModifiedNext = false)
    {
        var result = taskRepo.RestoreFromIrrelevant(taskId, forceDeleteModifiedNext);
        if (result.Status == RestoreIrrelevantStatus.Restored)
        {
            plannerService.UpdateBlockedStatuses();
            notificationService.NotifyTasksChanged();
        }
        return result;
    }

    public TaskCompletionResult DeleteTask(int taskId)
    {
        var unblockedTaskIds = taskRepo.GetTasksUnblockedBy(taskId).Select(t => t.Id).ToList();

        taskRepo.Delete(taskId);
        plannerService.UpdateBlockedStatuses();

        var unblockedTasks = LoadTasksByIds(unblockedTaskIds);

        notificationService.NotifyTasksChanged();
        return new TaskCompletionResult(unblockedTasks);
    }

    public IReadOnlyList<TaskItem> GetBlockerSnoozeConflicts(int taskId, DateTime snoozeUntilDate) =>
        plannerService.GetBlockerSnoozeConflicts(taskId, snoozeUntilDate);

    public TaskUndoSnapshot? CaptureUndoSnapshot(int taskId)
    {
        var task = taskRepo.GetById(taskId);
        return task is null ? null : new TaskUndoSnapshot([ToUndoItem(task)]);
    }

    public TaskUndoSnapshot? SnoozeTask(int taskId, DateTime snoozeUntilDate, bool cascadeBlockedTargets = false)
    {
        var task = taskRepo.GetById(taskId);
        if (task is null) return null;

        List<TaskUndoItem> undoItems = [ToUndoItem(task)];
        if (cascadeBlockedTargets)
        {
            var conflicts = plannerService.GetBlockerSnoozeConflicts(taskId, snoozeUntilDate);
            foreach (var conflict in conflicts)
            {
                undoItems.Add(ToUndoItem(conflict));
            }
        }

        var todayIdsBefore = taskRepo.GetTodayTasks().Select(t => t.Id).ToHashSet();

        plannerService.SnoozeTask(taskId, snoozeUntilDate, cascadeBlockedTargets, settingsRepo?.GetUserSettings());

        var autoFilledTodayIds = taskRepo.GetTodayTasks()
            .Where(t => t.DateSource == DateSource.AutoFlexible && !todayIdsBefore.Contains(t.Id))
            .Select(t => t.Id)
            .ToList();

        notificationService.NotifyTasksChanged();
        return new TaskUndoSnapshot(undoItems, autoFilledTodayIds);
    }

    public TaskUndoSnapshot? UnsnoozeTask(int taskId)
    {
        var task = taskRepo.GetById(taskId);
        if (task is null) return null;

        var item = ToUndoItem(task);
        plannerService.UnsnoozeTask(taskId, settingsRepo?.GetUserSettings());
        notificationService.NotifyTasksChanged();
        return new TaskUndoSnapshot([item]);
    }

    public DateTime? GetActiveSnoozeUntilDate(int taskId)
    {
        var task = taskRepo.GetById(taskId);
        return task is { IsSnoozedToday: true } ? task.SnoozedUntilDate : null;
    }

    public TaskUndoSnapshot? MoveTaskToDate(int taskId, DateTime targetDate, bool cascadeBlockedTargets = false)
    {
        var task = taskRepo.GetById(taskId);
        if (task is null) return null;

        List<TaskUndoItem> undoItems = [ToUndoItem(task)];
        if (cascadeBlockedTargets)
        {
            var conflicts = plannerService.GetBlockerSnoozeConflicts(taskId, targetDate);
            foreach (var conflict in conflicts)
            {
                undoItems.Add(ToUndoItem(conflict));
            }
        }

        var todayIdsBefore = taskRepo.GetTodayTasks().Select(t => t.Id).ToHashSet();

        plannerService.MoveTaskToDate(taskId, targetDate, cascadeBlockedTargets, settingsRepo?.GetUserSettings());

        var autoFilledTodayIds = taskRepo.GetTodayTasks()
            .Where(t => t.DateSource == DateSource.AutoFlexible && !todayIdsBefore.Contains(t.Id))
            .Select(t => t.Id)
            .ToList();

        notificationService.NotifyTasksChanged();
        return new TaskUndoSnapshot(undoItems, autoFilledTodayIds);
    }

    public void FreezeTodayAndRevertAutoFill(TaskUndoSnapshot snapshot)
    {
        var settings = settingsRepo?.GetUserSettings();
        plannerService.SetDayFrozen(TodoDay.Today, true, settings);

        if (snapshot.AutoFilledTodayTaskIds is { Count: > 0 })
        {
            var revertedAny = false;
            foreach (var id in snapshot.AutoFilledTodayTaskIds)
            {
                var filledTask = taskRepo.GetById(id);
                if (filledTask is { IsActive: true, DateSource: DateSource.AutoFlexible })
                {
                    taskRepo.UpdateTaskSchedule(id, null, DateSource.AutoFlexible, saveChanges: false);
                    revertedAny = true;
                }
            }

            if (revertedAny)
            {
                taskRepo.SaveChangesSilently();
                if (settings is not null)
                {
                    plannerService.DistributeTasks(settings);
                }
            }
        }

        notificationService.NotifyTasksChanged();
    }

    public void UndoTaskChange(TaskUndoSnapshot snapshot)
    {
        foreach (var item in snapshot.Items)
        {
            taskRepo.RestoreTaskState(
                item.TaskId,
                item.Status,
                item.ScheduledDate,
                item.DateSource,
                item.SnoozedUntilDate,
                item.IsSnoozeActive,
                item.CompletedDate);

            if (item.Escalations is { Count: > 0 })
            {
                taskRepo.RestoreTaskEscalations(
                    item.TaskId,
                    [.. item.Escalations.Select(e => (e.EscalationId, e.EscalationDate, e.IsApplied))]);
            }
        }

        var settings = settingsRepo?.GetUserSettings();
        if (settings?.AutoDistributeEnabled == true)
        {
            plannerService.DistributeTasks(settings);
        }

        plannerService.UpdateBlockedStatuses();
        notificationService.NotifyTasksChanged();
    }

    public bool ShouldWarnCompleteWithOpenSubtasks(TaskItem task)
    {
        if (settingsRepo?.GetUserSettings().SuppressCompleteWithOpenSubtasksWarning == true)
        {
            return false;
        }

        return task.Subtasks.Any(s => s.Status is not TaskStatus.Completed and not TaskStatus.Irrelevant);
    }

    public void SuppressCompleteWithOpenSubtasksWarning()
    {
        if (settingsRepo == null) return;
        var settings = settingsRepo.GetUserSettings();
        settings.SuppressCompleteWithOpenSubtasksWarning = true;
        settingsRepo.UpdateSettings(settings);
        notificationService.NotifySettingsChanged();
    }

    public void ToggleSubtaskStatus(SubtaskItem subtask, bool completed)
    {
        if (subtask.Status == TaskStatus.Irrelevant) return;

        taskRepo.ToggleSubtaskStatus(subtask.Id);
        subtask.Status = completed ? TaskStatus.Completed : TaskStatus.Planned;
        subtask.IsAutoIrrelevant = false;
        var parent = taskRepo.GetById(subtask.ParentTaskId);
        subtask.CompletedDate = completed
            ? parent?.Subtasks.FirstOrDefault(s => s.Id == subtask.Id)?.CompletedDate ?? TodoDay.Today.ToDateTime()
            : null;

        TryRedistributeAfterSubtaskChange(parent);
        notificationService.NotifyTasksChanged();
    }

    public void MarkSubtaskIrrelevant(SubtaskItem subtask)
    {
        taskRepo.MarkSubtaskIrrelevant(subtask.Id);
        subtask.Status = TaskStatus.Irrelevant;
        subtask.IsAutoIrrelevant = false;
        subtask.CompletedDate = null;

        var parent = taskRepo.GetById(subtask.ParentTaskId);
        TryRedistributeAfterSubtaskChange(parent);
        notificationService.NotifyTasksChanged();
    }

    public void RestoreSubtaskFromIrrelevant(SubtaskItem subtask)
    {
        taskRepo.RestoreSubtaskFromIrrelevant(subtask.Id);
        subtask.Status = TaskStatus.Planned;
        subtask.IsAutoIrrelevant = false;
        subtask.CompletedDate = null;

        var parent = taskRepo.GetById(subtask.ParentTaskId);
        TryRedistributeAfterSubtaskChange(parent);
        notificationService.NotifyTasksChanged();
    }

    private void TryRedistributeAfterSubtaskChange(TaskItem? parent)
    {
        var settings = settingsRepo?.GetUserSettings();
        if (settings?.AutoDistributeEnabled != true) return;

        var today = TodoDay.Today;

        // Не перераспределяем для задач, уже стоящих на сегодня (совокупный бюджет дня не меняется),
        // а также для просроченных задач и задач, завершённых в прошлом (подзадача закрывается прошлой датой
        // и не должна преждевременно снимать просроченную задачу с ручной датой из панели разбора просрочки).
        var isParentScheduledToday = parent is { IsActive: true } && today.IsSameDay(parent.ScheduledDate);
        var isParentOverdue = parent is { IsActive: true }
            && !parent.IsCurrentlySnoozed(today)
            && today.IsOverdue(parent.ScheduledDate);
        var isParentCompletedInPast = parent is { Status: TaskStatus.Completed }
            && ((parent.CompletedDate.HasValue && today.IsOverdue(parent.CompletedDate))
                || (!parent.CompletedDate.HasValue && today.IsOverdue(parent.ScheduledDate)));

        if (!isParentScheduledToday && !isParentOverdue && !isParentCompletedInPast)
        {
            plannerService.DistributeTasks(settings);
        }
    }

    public void ToggleSubtaskFavorite(SubtaskItem subtask)
    {
        var targetFavorite = !subtask.IsFavorite;
        taskRepo.ToggleSubtaskFavorite(subtask.Id);
        subtask.IsFavorite = targetFavorite;
        notificationService.NotifyTasksChanged();
    }

    private List<TaskItem> LoadTasksByIds(IEnumerable<int> ids) =>
        [.. ids.Select(id => taskRepo.GetById(id)).OfType<TaskItem>()];

    private static TaskUndoItem ToUndoItem(TaskItem task) =>
        new(
            task.Id,
            task.Status,
            task.ScheduledDate,
            task.DateSource,
            task.SnoozedUntilDate,
            task.IsSnoozeActive,
            task.CompletedDate,
            task.PriorityEscalations.Count > 0
                ? [.. task.PriorityEscalations.Select(e => new EscalationUndoItem(e.Id, e.EscalationDate, e.IsApplied))]
                : null);
}
