using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.Editor;

/// <summary>
/// Маппинг сущности задачи в DTO редактора и обратно, а также определение изменений для пересчёта.
/// </summary>
internal static class TaskEditorDraftMapper
{
    public static List<SubtaskDto> MapSubtasksToDto(TaskItem source) =>
        [.. (source.Subtasks ?? []).Select(s => new SubtaskDto
        {
            Id = s.Id,
            Title = s.Title,
            Description = s.Description,
            HideUnderSpoiler = s.HideUnderSpoiler,
            IsFavorite = s.IsFavorite,
            Interest = s.Interest,
            Complexity = s.Complexity,
            EstimatedMinutes = s.EstimatedMinutes,
            Status = s.Status,
            CompletedDate = s.CompletedDate,
            IsAutoIrrelevant = s.IsAutoIrrelevant
        })];

    public static List<RelationDto> MapRelationsToDto(TaskItem source)
    {
        var outgoing = (source.Relations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type,
            TargetTask = r.TargetTask,
            Scope = r.Scope,
            RecurringRuleId = r.RecurringRuleId
        });

        var incoming = (source.InverseRelations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type == RelationType.Blocks ? RelationType.BlockedBy : r.Type,
            TargetTask = r.SourceTask,
            Scope = r.Scope switch
            {
                RelationScope.SourceSeries => RelationScope.TargetSeries,
                RelationScope.TargetSeries => RelationScope.SourceSeries,
                _ => r.Scope
            },
            RecurringRuleId = r.RecurringRuleId
        });

        return [.. outgoing.Concat(incoming)
            .Where(r => r.TargetTask != null)
            .GroupBy(r => new { r.TargetTask!.Id, r.Type })
            .Select(g => g.First())];
    }

    public static List<EscalationDto> MapEscalationsToDto(TaskItem source) =>
        [.. (source.PriorityEscalations ?? [])
            .Select(pe => new EscalationDto
            {
                Id = pe.Id,
                TargetPriorityId = pe.TargetPriorityId,
                EscalationDate = pe.EscalationDate,
                IsApplied = pe.IsApplied,
                IsRecurring = pe.IsRecurring
            })];

    public static List<(int? Id, RelationType Type, int TargetTaskId, RelationScope Scope)> BuildRelationSnapshot(
        IEnumerable<RelationDto> relations) =>
        [.. relations
            .Where(r => r.TargetTask != null)
            .Select(r => (r.Id, r.Type, TargetTaskId: r.TargetTask!.Id, r.Scope))
            .OrderBy(x => x.Id ?? int.MaxValue)
            .ThenBy(x => x.Type)
            .ThenBy(x => x.TargetTaskId)];

    public static void NormalizeRecurrenceAndStatusForSave(TaskItem task)
    {
        if (task.IsRecurring)
        {
            if (task.RecurrenceType == RecurrenceType.None)
            {
                task.RecurrenceType = RecurrenceType.EveryN;
                task.RecurrenceUnit = RecurrenceUnit.Days;
                task.RecurrenceInterval = 1;
            }

            if (task.DateSource != DateSource.Manual)
            {
                task.DateSource = DateSource.AutoFixed;
            }
        }
        else
        {
            task.ResetRecurrence();
        }

        if (task.Status == TaskStatus.NotConfigured)
        {
            task.Status = TaskStatus.Planned;
        }
    }

    public static List<SubtaskItem> MapSubtasksToEntities(IEnumerable<SubtaskDto> subtasks, TaskItem? existingTracked) =>
        [.. subtasks
            .Where(s => !s.IsDeleted)
            .Select((dto, index) =>
            {
                SubtaskItem si = new()
                {
                    Title = dto.Title,
                    Description = dto.Description,
                    HideUnderSpoiler = dto.HideUnderSpoiler,
                    IsFavorite = dto.IsFavorite,
                    Interest = dto.Interest,
                    Complexity = dto.Complexity,
                    EstimatedMinutes = dto.EstimatedMinutes,
                    SortOrder = index,
                    Status = dto.Status != 0 ? dto.Status : TaskStatus.Planned,
                    CompletedDate = dto.CompletedDate,
                    IsAutoIrrelevant = dto.IsAutoIrrelevant,
                    LastChangesOn = DateTime.UtcNow
                };

                if (dto.Id is > 0)
                {
                    si.Id = dto.Id.Value;
                    var trackedSub = existingTracked?.Subtasks?.FirstOrDefault(st => st.Id == dto.Id.Value);
                    if (trackedSub != null)
                    {
                        si.CreatedDate = trackedSub.CreatedDate;
                        si.ParentTaskId = trackedSub.ParentTaskId;
                        var statusToggledIrrelevant =
                            (trackedSub.Status == TaskStatus.Planned && dto.Status == TaskStatus.Irrelevant)
                            || (trackedSub.Status == TaskStatus.Irrelevant && dto.Status == TaskStatus.Planned);
                        if (statusToggledIrrelevant)
                        {
                            si.Status = dto.Status;
                            si.CompletedDate = null;
                            si.IsAutoIrrelevant = false;
                        }
                        else
                        {
                            si.Status = trackedSub.Status;
                            si.CompletedDate = trackedSub.CompletedDate;
                            si.IsAutoIrrelevant = trackedSub.IsAutoIrrelevant;
                        }
                    }
                }

                return si;
            })];

    public static bool ShouldRecalculate(TaskItem? originalTask, TaskItem currentTask)
    {
        try
        {
            if (originalTask == null) return true;
            if (originalTask.PriorityId != currentTask.PriorityId) return true;
            if (originalTask.ScheduledDate != currentTask.ScheduledDate) return true;
        }
        catch
        {
            return true;
        }
        return false;
    }

    public static bool PriorityChanged(TaskItem? originalTask, TaskItem currentTask)
    {
        try
        {
            return originalTask == null || originalTask.PriorityId != currentTask.PriorityId;
        }
        catch
        {
            return true;
        }
    }

    public static bool RelationsChanged(
        IReadOnlyCollection<int> relationsToRemove,
        IEnumerable<RelationDto> relations,
        IReadOnlyList<(int? Id, RelationType Type, int TargetTaskId, RelationScope Scope)> initialSnapshot)
    {
        try
        {
            if (relationsToRemove.Count > 0) return true;
            return !BuildRelationSnapshot(relations).SequenceEqual(initialSnapshot);
        }
        catch
        {
            return true;
        }
    }
}
