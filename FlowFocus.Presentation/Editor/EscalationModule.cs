using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.Editor;

public static class EscalationModule
{
    public static bool CanUseRecurringEscalation(TaskItem task) =>
        task.IsRecurring && task.RecurrenceType == RecurrenceType.DayOfYear;

    public static List<PriorityLevel> GetAvailablePriorities(
        TaskItem task,
        List<PriorityLevel> priorities,
        IReadOnlyCollection<EscalationDto> escalations,
        EscalationDto? current = null)
    {
        if (task.PriorityId == null)
        {
            return priorities;
        }

        var currentTaskPriorityOrder = priorities.FirstOrDefault(pp => pp.Id == task.PriorityId)?.Order ?? 99;
        return priorities.Where(p =>
            p.Id != task.PriorityId &&
            p.Order < currentTaskPriorityOrder &&
            (current?.TargetPriorityId == p.Id || escalations.Where(e => !e.IsApplied).All(e => e.TargetPriorityId != p.Id))
        ).ToList();
    }

    public static bool CanAddEscalation(
        TaskItem task,
        List<PriorityLevel> priorities,
        IReadOnlyCollection<EscalationDto> escalations) =>
        GetAvailablePriorities(task, priorities, escalations)
            .Any(p => escalations.Where(e => !e.IsApplied).All(e => e.TargetPriorityId != p.Id));

    public static EscalationDto? TryAddEscalation(
        List<EscalationDto> escalations,
        TaskItem task,
        List<PriorityLevel> priorities)
    {
        var available = GetAvailablePriorities(task, priorities, escalations)
            .FirstOrDefault(p => escalations.Where(e => !e.IsApplied).All(e => e.TargetPriorityId != p.Id));
        if (available == null) return null;

        EscalationDto created = new()
        {
            TargetPriorityId = available.Id,
            EscalationDate = TodoDay.Today.AddDays(7).ToDateTime(),
            IsApplied = false,
            IsRecurring = CanUseRecurringEscalation(task)
        };
        escalations.Add(created);
        return created;
    }

    public static string GetPriorityName(IReadOnlyCollection<PriorityLevel> priorities, int priorityId) =>
        priorities.FirstOrDefault(p => p.Id == priorityId)?.Name ?? $"Приоритет {priorityId}";

    public static List<PriorityEscalation> SyncEscalationsToTask(List<EscalationDto> dtos, TaskItem task, TaskItem? existingTask, List<PriorityLevel> priorities)
    {
        var existingEscalationsSource = existingTask?.PriorityEscalations ?? [];
        List<PriorityEscalation> resultEscalations = [];

        foreach (var dto in dtos)
        {
            if (dto.Id is > 0)
            {
                var existing = existingEscalationsSource.FirstOrDefault(e => e.Id == dto.Id.Value);
                if (existing != null)
                {
                    PriorityEscalation updatedEscalation = new()
                    {
                        Id = existing.Id,
                        TaskId = task.Id > 0 ? task.Id : existing.TaskId,
                        TargetPriorityId = dto.TargetPriorityId,
                        EscalationDate = dto.EscalationDate ?? TodoDay.Today.Tomorrow.ToDateTime(),
                        IsApplied = dto.IsApplied || existing.IsApplied,
                        IsRecurring = dto.IsRecurring && task.IsRecurring && task.RecurrenceType == RecurrenceType.DayOfYear,
                        LastChangesOn = DateTime.UtcNow
                    };
                    resultEscalations.Add(updatedEscalation);
                }
                else
                {
                    PriorityEscalation newEscalation = new()
                    {
                        TaskId = task.Id > 0 ? task.Id : 0,
                        TargetPriorityId = dto.TargetPriorityId,
                        EscalationDate = dto.EscalationDate ?? TodoDay.Today.Tomorrow.ToDateTime(),
                        IsApplied = dto.IsApplied,
                        IsRecurring = dto.IsRecurring && task.IsRecurring && task.RecurrenceType == RecurrenceType.DayOfYear,
                        LastChangesOn = DateTime.UtcNow
                    };
                    resultEscalations.Add(newEscalation);
                }
            }
            else
            {
                PriorityEscalation newEscalation = new()
                {
                    TaskId = task.Id > 0 ? task.Id : 0,
                    TargetPriorityId = dto.TargetPriorityId,
                    EscalationDate = dto.EscalationDate ?? TodoDay.Today.Tomorrow.ToDateTime(),
                    IsApplied = dto.IsApplied,
                    IsRecurring = dto.IsRecurring && task.IsRecurring && task.RecurrenceType == RecurrenceType.DayOfYear,
                    LastChangesOn = DateTime.UtcNow
                };
                resultEscalations.Add(newEscalation);
            }
        }

        return resultEscalations;
    }
}
