using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Services;

public class PriorityEscalationPlanner(ITaskRepository taskRepository)
{
    public IReadOnlyList<AppliedPriorityEscalation> ActualizePriorities()
    {
        var today = TodoDay.Today;
        var tasks = taskRepository.GetTasksWithPendingEscalations(today.Date);

        List<AppliedPriorityEscalation> applied = [];
        var anyApplied = false;
        foreach (var task in tasks)
        {
            if (task.IsInactive)
                continue;

            var escalations = task.PriorityEscalations
                .Where(e => !e.IsApplied && e.EscalationDate.Date <= today.Date)
                .OrderBy(e => e.TargetPriority?.Order ?? 99)
                .ToList();

            if (escalations.Count == 0) continue;
            var highestEscalation = escalations.First();

            var currentOrder = GetEffectivePriorityOrder(task);
            var willRaisePriority = highestEscalation.TargetPriority != null
                ? highestEscalation.TargetPriority.Order < currentOrder
                : task.PriorityId != highestEscalation.TargetPriorityId;

            taskRepository.ApplyPriorityEscalation(
                task.Id,
                highestEscalation.TargetPriorityId,
                escalations.Select(e => e.Id),
                saveChanges: false
            );
            anyApplied = true;

            if (willRaisePriority)
            {
                applied.Add(new AppliedPriorityEscalation(
                    task.Id,
                    task.Title,
                    highestEscalation.TargetPriorityId,
                    highestEscalation.TargetPriority?.Name));
            }
        }

        if (anyApplied)
        {
            taskRepository.SaveChanges();
        }

        NormalizeBlockerPriorities();
        return applied;
    }

    public void NormalizeBlockerPriorities()
    {
        var tasks = taskRepository.GetActiveTasks();
        var taskMap = tasks.ToDictionary(t => t.Id);

        bool changed;
        var iterations = 0;
        var maxIterations = tasks.Count + 1;
        do
        {
            changed = false;
            iterations++;
            foreach (var task in tasks)
            {
                if (!task.PriorityId.HasValue || task.Priority == null) continue;
                var targetOrder = task.Priority.Order;

                foreach (var relation in task.InverseRelations.Where(r => r.Type == RelationType.Blocks))
                {
                    if (!taskMap.TryGetValue(relation.SourceTaskId, out var blockerTask)) continue;
                    if (blockerTask.IsInactive) continue;

                    var blockerOrder = GetEffectivePriorityOrder(blockerTask);
                    if (targetOrder < blockerOrder)
                    {
                        var redundantEscalationIds = blockerTask.PriorityEscalations
                            .Where(e => !e.IsApplied && (e.TargetPriority?.Order ?? 99) >= targetOrder)
                            .Select(e => e.Id);

                        taskRepository.ApplyPriorityEscalation(
                            blockerTask.Id,
                            task.PriorityId.Value,
                            redundantEscalationIds,
                            saveChanges: false
                        );
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                taskRepository.SaveChanges();
                tasks = taskRepository.GetActiveTasks();
                taskMap = tasks.ToDictionary(t => t.Id);
            }
        } while (changed && iterations < maxIterations);
    }

    public void UpdateBlockedStatuses(bool saveChanges = true)
    {
        var tasks = taskRepository.GetActiveTasks();
        var hasChanges = false;

        foreach (var task in tasks)
        {
            if (task.IsInactive)
                continue;

            var isBlocked = FlowFocus.Core.Helpers.TaskStatusCalculator.IsTaskBlocked(task);

            if (isBlocked && task.Status != TaskStatus.Blocked)
            {
                taskRepository.UpdateTaskStatus(task.Id, TaskStatus.Blocked, saveChanges: false);
                hasChanges = true;
            }
            else if (!isBlocked && task.Status == TaskStatus.Blocked)
            {
                taskRepository.UpdateTaskStatus(task.Id, TaskStatus.Planned, saveChanges: false);
                hasChanges = true;
            }
        }

        if (saveChanges && hasChanges)
        {
            taskRepository.SaveChanges();
        }
    }

    private static int GetEffectivePriorityOrder(TaskItem task) => task.Priority?.Order ?? 99;
}
