using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.Editor;

public static class EscalationModule
{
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
