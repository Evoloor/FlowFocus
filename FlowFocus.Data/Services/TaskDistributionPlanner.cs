using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Services;

public class TaskDistributionPlanner(
    ITaskRepository taskRepository,
    IDayPlanRepository? dayPlanRepository = null)
{
    public void DistributeTasks(UserSettings settings, bool saveChanges = true)
    {
        HandleRecurringBeforeDistribution(saveChanges);

        var today = TodoDay.Today;
        var tomorrow = today.AddDays(1);
        var isTodayFrozen = dayPlanRepository?.IsDayFrozen(today) ?? false;

        var distributionTasks = taskRepository.GetTasksForDistribution(today.Date, tomorrow.Date);
        var allTasksMap = distributionTasks.ToDictionary(t => t.Id);

        bool IsBlockedByTaskOrCondition(TaskItem task) =>
            task.Conditions.Any(c => c.IsBlocking)
            || task.InverseRelations.Any(r =>
                r.Type == RelationType.Blocks
                && (allTasksMap.TryGetValue(r.SourceTaskId, out var src) ? src : r.SourceTask) is { IsInactive: false });

        // Сбрасываем не-повторяющиеся AutoFixed-даты, чтобы снятые связи или сдвинутые дедлайны не оставляли устаревших якорей.
        foreach (var task in distributionTasks.Where(t =>
                     t.IsActive
                     && !t.IsRecurring
                     && t.RecurrenceSourceId == null
                     && t.DateSource == DateSource.AutoFixed))
        {
            task.DateSource = DateSource.AutoFlexible;
            task.ScheduledDate = null;
            taskRepository.UpdateTaskSchedule(task.Id, null, DateSource.AutoFlexible, saveChanges: false);
        }

        // Вычисляем верхнюю границу срока (deadline) для всей цепочки активных блокеров.
        // Отложенные блокеры страховкой дедлайна не подтягиваются (RULE-SNOOZE-BLOCKER).
        var blockerCandidates = distributionTasks
            .Where(t => t.IsActive
                        && !t.IsRecurring
                        && t.RecurrenceSourceId == null
                        && t.DateSource != DateSource.Manual
                        && !t.IsCurrentlySnoozed(today)
                        && !t.Conditions.Any(c => c.IsBlocking))
            .ToList();

        Dictionary<int, DateTime> blockerDeadlines = [];
        bool changed;
        var iterations = 0;
        do
        {
            changed = false;
            iterations++;

            foreach (var blocker in blockerCandidates)
            {
                DateTime? earliestDeadline = null;
                foreach (var rel in blocker.Relations.Where(r => r.Type == RelationType.Blocks))
                {
                    var target = allTasksMap.TryGetValue(rel.TargetTaskId, out var mapped) ? mapped : rel.TargetTask;
                    if (target == null || !target.IsActive)
                        continue;

                    DateTime? targetDeadline = null;
                    if (target.DateSource is DateSource.Manual or DateSource.AutoFixed && target.ScheduledDate.HasValue)
                    {
                        targetDeadline = target.ScheduledDate.Value.Date;
                    }
                    else if (blockerDeadlines.TryGetValue(target.Id, out var inheritedDeadline))
                    {
                        targetDeadline = inheritedDeadline;
                    }

                    if (targetDeadline.HasValue && (!earliestDeadline.HasValue || targetDeadline.Value < earliestDeadline.Value))
                    {
                        earliestDeadline = targetDeadline.Value;
                    }
                }

                if (earliestDeadline.HasValue
                    && (!blockerDeadlines.TryGetValue(blocker.Id, out var existing) || earliestDeadline.Value < existing))
                {
                    blockerDeadlines[blocker.Id] = earliestDeadline.Value;
                    changed = true;
                }
            }
        } while (changed && iterations < distributionTasks.Count + 1);

        // Заблокированные гибкие задачи не должны сохранять устаревшую авто-дату.
        foreach (var blockedTask in distributionTasks
                     .Where(t => t.IsActive
                                 && !t.IsRecurring
                                 && t.RecurrenceSourceId == null
                                 && t.DateSource == DateSource.AutoFlexible
                                 && t.ScheduledDate != null)
                     .Where(IsBlockedByTaskOrCondition))
        {
            blockedTask.ScheduledDate = null;
            taskRepository.UpdateTaskSchedule(blockedTask.Id, null, saveChanges: false);
        }

        var tasks = distributionTasks
            .Where(t => t.IsActive)
            .Where(t => t.DateSource == DateSource.AutoFlexible)
            .Where(t => !IsBlockedByTaskOrCondition(t))
            .Where(t => t is { IsRecurring: false, RecurrenceSourceId: null })
            .ToList();

        var sortedTasks = tasks
            .OrderBy(GetEffectivePriorityOrder)
            .ThenBy(t => t.TotalEstimatedMinutes <= AppConfig.ShortTaskThreshold ? 0 : 1)
            .ThenByDescending(t => t.Interest ?? 0)
            .ToList();

        Dictionary<TodoDay, DailyStats> dailyStatsMap = [];

        DailyStats GetStatsForDay(TodoDay day)
        {
            if (dailyStatsMap.TryGetValue(day, out var existing))
                return existing;

            DailyStats stats = new();
            foreach (var t in distributionTasks)
            {
                // В режиме суммы подзадач выполненные за этот туду-день подзадачи сразу расходуют лимит,
                // независимо от статуса и назначенной даты родительской задачи.
                if (t.UsesSubtaskTimeMode)
                {
                    foreach (var s in t.Subtasks)
                    {
                        if (s.Status == TaskStatus.Completed
                            && s.EstimatedMinutes is > 0
                            && s.CompletedDate.HasValue
                            && day.IsSameDay(s.CompletedDate))
                        {
                            stats.TotalMinutes += s.EstimatedMinutes.Value;
                        }
                    }
                }

                if (t.Status == TaskStatus.Completed)
                {
                    var completedDate = t.CompletedDate ?? t.ScheduledDate;
                    if (completedDate.HasValue && day.IsSameDay(completedDate))
                    {
                        stats.TotalComplexity += t.TotalComplexity;
                        if (!t.UsesSubtaskTimeMode)
                        {
                            stats.TotalMinutes += t.EstimatedMinutes ?? 0;
                        }
                        stats.TaskCount++;
                    }
                }
                else if (t.IsActive)
                {
                    var isFixed = t.DateSource is DateSource.Manual or DateSource.AutoFixed;
                    var isFrozenTodayFlexible = isTodayFrozen
                        && day == today
                        && t.DateSource == DateSource.AutoFlexible
                        && !t.IsCurrentlySnoozed(today)
                        && !t.IsRecurring
                        && t.RecurrenceSourceId == null
                        && !IsBlockedByTaskOrCondition(t);
                    if ((isFixed || isFrozenTodayFlexible) && t.ScheduledDate.HasValue && day.IsSameDay(t.ScheduledDate))
                    {
                        stats.TotalComplexity += t.TotalComplexity;
                        stats.TotalMinutes += t.TotalEstimatedMinutes;
                        stats.TaskCount++;
                    }
                }
            }

            dailyStatsMap[day] = stats;
            return stats;
        }

        var startDay = isTodayFrozen ? tomorrow : today;
        var currentDate = startDay;

        foreach (var task in sortedTasks)
        {
            if (isTodayFrozen && today.IsSameDay(task.ScheduledDate) && !task.IsCurrentlySnoozed(today))
            {
                continue;
            }

            var minDay = startDay;
            if (task.IsCurrentlySnoozed(today))
            {
                var snoozeDay = new TodoDay(task.SnoozedUntilDate!.Value);
                if (snoozeDay > tomorrow)
                {
                    task.ScheduledDate = null;
                    taskRepository.UpdateTaskSchedule(task.Id, null, saveChanges: false);
                    continue;
                }
                if (snoozeDay > minDay)
                {
                    minDay = snoozeDay;
                }
            }

            var taskDate = minDay > currentDate ? minDay : currentDate;

            while (true)
            {
                if (taskDate > tomorrow)
                {
                    task.ScheduledDate = null;
                    taskRepository.UpdateTaskSchedule(task.Id, null, saveChanges: false);
                    break;
                }

                var dailyStats = GetStatsForDay(taskDate);

                if (CanAddToDay(task, dailyStats, settings))
                {
                    var assignedDate = taskDate.ToDateTime();
                    task.ScheduledDate = assignedDate;
                    taskRepository.UpdateTaskSchedule(task.Id, assignedDate, saveChanges: false);

                    dailyStats.TotalComplexity += task.TotalComplexity;
                    dailyStats.TotalMinutes += task.TotalEstimatedMinutes;
                    dailyStats.TaskCount++;
                    break;
                }

                if (taskDate == currentDate)
                {
                    currentDate = currentDate.AddDays(1);
                }
                taskDate = taskDate.AddDays(1);
            }
        }

        // Только при дефиците времени (блокер не поместился до дедлайна цели по стандартному флоу)
        // принудительно ставим его как AutoFixed вплотную к дедлайну блокируемой задачи.
        foreach (var blocker in blockerCandidates)
        {
            if (!blockerDeadlines.TryGetValue(blocker.Id, out var deadline))
                continue;

            var missedDeadline = !blocker.ScheduledDate.HasValue || blocker.ScheduledDate.Value.Date > deadline.Date;
            if (missedDeadline)
            {
                blocker.ScheduledDate = deadline;
                blocker.DateSource = DateSource.AutoFixed;
                taskRepository.UpdateTaskSchedule(blocker.Id, deadline, DateSource.AutoFixed, saveChanges: false);
            }
        }

        if (saveChanges)
        {
            taskRepository.SaveChanges();
        }
    }

    private void HandleRecurringBeforeDistribution(bool saveChanges)
    {
        taskRepository.NormalizeTaskDateSources(saveChanges);
        if (!saveChanges)
        {
            taskRepository.SaveChangesSilently();
        }
    }

    private static int GetEffectivePriorityOrder(TaskItem task) => task.Priority?.Order ?? 99;

    private static bool CanAddToDay(TaskItem task, DailyStats stats, UserSettings settings)
    {
        if (GetEffectivePriorityOrder(task) <= 1)
        {
            return true;
        }

        if (stats.TaskCount >= settings.DailyTaskLimit ||
            stats.TotalMinutes >= settings.DailyTimeLimit ||
            stats.TotalComplexity >= settings.DailyComplexityLimit)
        {
            return false;
        }

        if (stats.TaskCount + 1 > settings.DailyTaskLimit)
        {
            return false;
        }

        if (stats.TotalMinutes + task.TotalEstimatedMinutes > settings.DailyTimeLimit)
        {
            var isLargeTimeTask = task.TotalEstimatedMinutes >= settings.DailyTimeLimit * AppConfig.LargeTaskThresholdPercent;
            if (!isLargeTimeTask)
            {
                return false;
            }
        }

        if (stats.TotalComplexity + task.TotalComplexity > settings.DailyComplexityLimit)
        {
            var isLargeComplexityTask = task.TotalComplexity >= settings.DailyComplexityLimit * AppConfig.LargeTaskThresholdPercent;
            if (!isLargeComplexityTask)
            {
                return false;
            }
        }

        return true;
    }

    private sealed class DailyStats
    {
        public int TotalComplexity { get; set; }
        public int TotalMinutes { get; set; }
        public int TaskCount { get; set; }
    }
}
