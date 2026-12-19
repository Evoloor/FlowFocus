using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Data.Services;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data;

/// <summary>
/// Сервис алгоритмического планирования задач (Фасад / Оркестратор)
/// </summary>
public class PlannerService(
    ITaskRepository taskRepository,
    IDayPlanRepository? dayPlanRepository = null,
    ISettingsRepository? settingsRepository = null) : IPlannerService
{
    private readonly PriorityEscalationPlanner _priorityPlanner = new(taskRepository);
    private readonly TaskDistributionPlanner _distributionPlanner = new(taskRepository, dayPlanRepository);

    public IReadOnlyList<AppliedPriorityEscalation> ActualizePriorities() => _priorityPlanner.ActualizePriorities();

    public void NormalizeBlockerPriorities() => _priorityPlanner.NormalizeBlockerPriorities();

    public void DistributeTasks(UserSettings settings) => _distributionPlanner.DistributeTasks(settings);

    public void RecalculateAll(UserSettings settings) => RecalculateAll(settings, clearDayFreeze: false);

    public void RecalculateAll(UserSettings settings, bool clearDayFreeze)
    {
        if (clearDayFreeze)
        {
            dayPlanRepository?.SetDayFrozen(TodoDay.Today, false);
        }

        taskRepository.NormalizeTaskRelations(saveChanges: false);
        taskRepository.NormalizeTaskDateSources(saveChanges: false);
        taskRepository.SaveChangesSilently();
        ActualizePriorities();
        _distributionPlanner.DistributeTasks(settings, saveChanges: false);
        _priorityPlanner.UpdateBlockedStatuses(saveChanges: false);

        taskRepository.SaveChangesAndNotify();
    }

    public void UpdateBlockedStatuses() => _priorityPlanner.UpdateBlockedStatuses(saveChanges: true);

    public bool IsDayFrozen(TodoDay day) => dayPlanRepository?.IsDayFrozen(day) ?? false;

    public void SetDayFrozen(TodoDay day, bool isFrozen, UserSettings? settings = null)
    {
        dayPlanRepository?.SetDayFrozen(day, isFrozen);
        if (!isFrozen)
        {
            var effectiveSettings = settings ?? settingsRepository?.GetUserSettings();
            if (effectiveSettings != null)
            {
                _distributionPlanner.DistributeTasks(effectiveSettings, saveChanges: true);
            }
        }
    }

    public IReadOnlyList<TaskItem> GetBlockerSnoozeConflicts(int blockerTaskId, DateTime snoozeUntilDate)
    {
        var activeTasks = taskRepository.GetActiveTasks();
        var taskMap = activeTasks.ToDictionary(t => t.Id);
        if (!taskMap.ContainsKey(blockerTaskId)) return [];

        var targetDay = new TodoDay(snoozeUntilDate);
        var today = TodoDay.Today;
        var visited = new HashSet<int> { blockerTaskId };
        var queue = new Queue<int>();
        queue.Enqueue(blockerTaskId);

        List<TaskItem> conflicts = [];

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            if (!taskMap.TryGetValue(currentId, out var current)) continue;

            foreach (var rel in current.Relations.Where(r => r.Type == RelationType.Blocks))
            {
                if (!visited.Add(rel.TargetTaskId)) continue;
                if (!taskMap.TryGetValue(rel.TargetTaskId, out var target) || !target.IsActive) continue;

                queue.Enqueue(target.Id);

                if (target.DateSource is DateSource.Manual or DateSource.AutoFixed
                    && target.ScheduledDate.HasValue
                    && new TodoDay(target.ScheduledDate.Value) < targetDay
                    && !(target.IsCurrentlySnoozed(today) && new TodoDay(target.SnoozedUntilDate!.Value) >= targetDay))
                {
                    conflicts.Add(target);
                }
            }
        }

        return conflicts;
    }

    public void SnoozeTask(int taskId, DateTime snoozeUntilDate, bool cascadeBlockedTargets = false, UserSettings? settings = null)
    {
        var task = taskRepository.GetById(taskId);
        if (task == null) return;

        TaskItemValidator.ValidateSnooze(task, snoozeUntilDate);

        var snoozeDt = new TodoDay(snoozeUntilDate).ToDateTime();
        var effectiveSettings = settings ?? settingsRepository?.GetUserSettings() ?? new UserSettings();

        IReadOnlyList<TaskItem> conflicts = cascadeBlockedTargets
            ? GetBlockerSnoozeConflicts(taskId, snoozeDt)
            : [];

        ApplySnoozeToTask(task, snoozeDt);
        foreach (var target in conflicts)
        {
            ApplySnoozeToTask(target, snoozeDt);
        }

        taskRepository.NormalizeTaskDateSources(saveChanges: false);
        taskRepository.SaveChangesSilently();
        _distributionPlanner.DistributeTasks(effectiveSettings, saveChanges: false);
        _priorityPlanner.UpdateBlockedStatuses(saveChanges: false);
        taskRepository.SaveChangesAndNotify();
    }

    public void UnsnoozeTask(int taskId, UserSettings? settings = null)
    {
        var task = taskRepository.GetById(taskId);
        if (task == null || (!task.IsSnoozeActive && !task.SnoozedUntilDate.HasValue)) return;

        var effectiveSettings = settings ?? settingsRepository?.GetUserSettings() ?? new UserSettings();

        taskRepository.RestoreTaskState(
            task.Id,
            task.Status,
            task.ScheduledDate,
            task.DateSource,
            snoozedUntilDate: null,
            isSnoozeActive: false,
            task.CompletedDate);

        taskRepository.NormalizeTaskDateSources(saveChanges: false);
        taskRepository.SaveChangesSilently();
        _distributionPlanner.DistributeTasks(effectiveSettings, saveChanges: false);
        _priorityPlanner.UpdateBlockedStatuses(saveChanges: false);
        taskRepository.SaveChangesAndNotify();
    }

    public void MoveTaskToDate(int taskId, DateTime targetDate, UserSettings? settings = null) =>
        MoveTaskToDate(taskId, targetDate, cascadeBlockedTargets: false, settings);

    public void MoveTaskToDate(int taskId, DateTime targetDate, bool cascadeBlockedTargets, UserSettings? settings = null)
    {
        var task = taskRepository.GetById(taskId);
        if (task == null || task.IsInactive || task.Status == TaskStatus.NotConfigured) return;

        var targetDt = new TodoDay(targetDate).ToDateTime();
        var effectiveSettings = settings ?? settingsRepository?.GetUserSettings() ?? new UserSettings();

        IReadOnlyList<TaskItem> conflicts = cascadeBlockedTargets
            ? GetBlockerSnoozeConflicts(taskId, targetDt)
            : [];

        taskRepository.RestoreTaskState(
            task.Id,
            task.Status,
            targetDt,
            DateSource.Manual,
            snoozedUntilDate: null,
            isSnoozeActive: false,
            task.CompletedDate);

        if (conflicts.Count > 0)
        {
            var tomorrowDt = TodoDay.Today.Tomorrow.ToDateTime();
            var cascadeSnoozeDt = targetDt < tomorrowDt ? tomorrowDt : targetDt;
            foreach (var target in conflicts)
            {
                ApplySnoozeToTask(target, cascadeSnoozeDt);
            }

            taskRepository.NormalizeTaskDateSources(saveChanges: false);
            taskRepository.SaveChangesSilently();
        }

        _distributionPlanner.DistributeTasks(effectiveSettings, saveChanges: false);
        _priorityPlanner.UpdateBlockedStatuses(saveChanges: false);
        taskRepository.SaveChangesAndNotify();
    }

    private void ApplySnoozeToTask(TaskItem task, DateTime snoozeDt)
    {
        TaskItemValidator.ValidateSnooze(task, snoozeDt);

        var nextDateSource = task.IsRecurring
            ? (task.DateSource == DateSource.Manual ? DateSource.AutoFixed : task.DateSource)
            : DateSource.AutoFlexible;
        var nextScheduledDate = task.IsRecurring ? task.ScheduledDate : null;

        taskRepository.RestoreTaskState(
            task.Id,
            task.Status,
            nextScheduledDate,
            nextDateSource,
            snoozeDt,
            isSnoozeActive: true,
            task.CompletedDate);
    }
}
