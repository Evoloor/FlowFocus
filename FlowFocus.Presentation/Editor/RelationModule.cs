using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.Editor;

public static class RelationModule
{
    public static List<TaskItem> GetCandidateTasks(IEnumerable<TaskItem> availableTasks, int editingTaskId) =>
        availableTasks
            .Where(t => t.Id != editingTaskId
                        && t.Id != 0
                        && t.Status != TaskStatus.Completed
                        && t.Status != TaskStatus.Irrelevant)
            .ToList();

    public static List<TaskItem> GetRemainingUnlinkedCandidates(
        IEnumerable<TaskItem> availableTasks,
        IReadOnlyCollection<RelationDto> relations,
        TaskItem? editingTask)
    {
        var usedIds = relations
            .Select(r => r.TargetTask?.Id ?? 0)
            .Where(id => id != 0)
            .ToHashSet();

        return GetCandidateTasks(availableTasks, editingTask?.Id ?? 0)
            .Where(t => !usedIds.Contains(t.Id))
            .ToList();
    }

    public static bool ShowScopeSelector(TaskItem? editingTask, RelationDto relation) =>
        editingTask?.IsRecurring == true || relation.TargetTask?.IsRecurring == true;

    public static void ApplyTargetTask(RelationDto relation, TaskItem? editingTask, TaskItem? target)
    {
        relation.TargetTask = target;
        relation.Scope = NormalizeScope(
            relation.Scope,
            editingTask?.IsRecurring == true,
            target?.IsRecurring == true);
    }

    public static RelationDto? TryAddRelation(
        List<RelationDto> relations,
        IEnumerable<TaskItem> availableTasks,
        TaskItem? editingTask)
    {
        if (relations.Count >= AppConfig.MaxTaskRelations) return null;

        var candidates = GetRemainingUnlinkedCandidates(availableTasks, relations, editingTask);
        if (candidates.Count == 0) return null;

        RelationDto newRel = new() { Type = RelationType.RelatedTo };
        if (candidates.Count == 1)
        {
            newRel.TargetTask = candidates[0];
        }

        relations.Add(newRel);
        return newRel;
    }

    public static List<TaskItem> SearchCandidateTasks(
        IEnumerable<TaskItem> availableTasks,
        IReadOnlyCollection<RelationDto> relations,
        TaskItem? editingTask,
        string? query,
        RelationDto? currentRelation = null,
        int limit = 10)
    {
        var baseCandidates = GetCandidateTasks(availableTasks, editingTask?.Id ?? 0);

        var usedIds = relations
            .Select(r => r.TargetTask?.Id ?? 0)
            .Where(id => id != 0)
            .ToHashSet();

        if (currentRelation?.TargetTask != null && currentRelation.TargetTask.Id != 0)
        {
            usedIds.Remove(currentRelation.TargetTask.Id);
        }

        var allowed = baseCandidates.Where(t => !usedIds.Contains(t.Id));

        if (!string.IsNullOrWhiteSpace(query))
        {
            allowed = allowed.Where(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return allowed.Take(limit).ToList();
    }

    public static (List<TaskRelation> Outgoing, List<TaskRelation> Incoming) SyncRelationsToTask(List<RelationDto> dtos, TaskItem task, TaskItem? existingTask)
    {
        var validRelations = dtos.Where(r => r.TargetTask is not null).ToList();
        var existingRelationsSource = existingTask?.Relations ?? [];
        var existingRelationsInverse = existingTask?.InverseRelations ?? [];

        List<TaskRelation> outgoingRelations = [];
        List<TaskRelation> incomingRelations = [];

        foreach (var dto in validRelations)
        {
            // Защитное получение id цели
            var targetId = dto.TargetTask?.Id ?? 0;
            if (targetId == 0)
            {
                // Пропускаем некорректную запись
                continue;
            }

            // Исключаем связывание задачи с самой собой
            if (task.Id > 0 && targetId == task.Id)
            {
                continue;
            }

            RelationType dbType;
            int dbSourceId;
            int dbTargetId;
            bool isIncoming;

            switch (dto.Type)
            {
                case RelationType.BlockedBy:
                    // DTO означает: текущая задача блокируется указанной TargetTask
                    dbType = RelationType.Blocks;
                    dbSourceId = targetId; // Другой таск является source
                    dbTargetId = task.Id > 0 ? task.Id : 0; // Текущий таск является целью
                    isIncoming = true;
                    break;
                case RelationType.Blocks:
                    dbType = RelationType.Blocks;
                    dbSourceId = task.Id > 0 ? task.Id : 0;
                    dbTargetId = targetId;
                    isIncoming = false;
                    break;
                case RelationType.RelatedTo:
                case RelationType.Subtask:
                default:
                    // Обычные типы сохраняем напрямую (Source = текущая задача)
                    dbType = dto.Type;
                    dbSourceId = task.Id > 0 ? task.Id : 0;
                    dbTargetId = targetId;
                    isIncoming = false;
                    break;
            }

            if (dto.Id is > 0)
            {
                var existingInSource = existingRelationsSource.FirstOrDefault(r => r.Id == dto.Id.Value);
                var existingInInverse = existingRelationsInverse.FirstOrDefault(r => r.Id == dto.Id.Value);
                var existing = existingInSource ?? existingInInverse;

                if (existing != null)
                {
                    var preserveRawInverseRelatedTo =
                        existingInInverse != null &&
                        dto.Type == RelationType.RelatedTo &&
                        existing.Type == RelationType.RelatedTo &&
                        existing.SourceTaskId == targetId;

                    int finalSourceId;
                    int finalTargetId;
                    RelationType finalType;
                    var effectiveIsIncoming = preserveRawInverseRelatedTo || isIncoming;
                    var mappedScope = MapScopeForDb(dto.Scope, effectiveIsIncoming);

                    if (preserveRawInverseRelatedTo)
                    {
                        finalSourceId = existing.SourceTaskId;
                        finalTargetId = existing.TargetTaskId;
                        finalType = existing.Type;
                    }
                    else
                    {
                        finalSourceId = dbSourceId != 0 ? dbSourceId : existing.SourceTaskId;
                        finalTargetId = dbTargetId != 0 ? dbTargetId : existing.TargetTaskId;
                        finalType = dbType;
                    }

                    if (finalSourceId > 0 && finalSourceId == finalTargetId)
                    {
                        continue;
                    }

                    var finalSourceRecurring = effectiveIsIncoming ? dto.TargetTask!.IsRecurring : task.IsRecurring;
                    var finalTargetRecurring = effectiveIsIncoming ? task.IsRecurring : dto.TargetTask!.IsRecurring;
                    mappedScope = NormalizeScope(mappedScope, finalSourceRecurring, finalTargetRecurring);

                    TaskRelation updatedRelation = new()
                    {
                        Id = existing.Id,
                        SourceTaskId = finalSourceId,
                        TargetTaskId = finalTargetId,
                        Type = finalType,
                        Scope = mappedScope,
                        RecurringRuleId = mappedScope == RelationScope.InstanceOnly ? null : (dto.RecurringRuleId ?? existing.RecurringRuleId),
                        LastChangesOn = DateTime.UtcNow
                    };

                    if (effectiveIsIncoming)
                        incomingRelations.Add(updatedRelation);
                    else
                        outgoingRelations.Add(updatedRelation);

                    continue;
                }
            }

            var newScope = MapScopeForDb(dto.Scope, isIncoming);
            var newSourceRecurring = isIncoming ? dto.TargetTask!.IsRecurring : task.IsRecurring;
            var newTargetRecurring = isIncoming ? task.IsRecurring : dto.TargetTask!.IsRecurring;
            newScope = NormalizeScope(newScope, newSourceRecurring, newTargetRecurring);

            // Добавляем новую запись
            TaskRelation newRelation = new()
            {
                SourceTaskId = dbSourceId,
                TargetTaskId = dbTargetId,
                Type = dbType,
                Scope = newScope,
                RecurringRuleId = newScope == RelationScope.InstanceOnly ? null : dto.RecurringRuleId,
                LastChangesOn = DateTime.UtcNow
            };

            if (isIncoming)
                incomingRelations.Add(newRelation);
            else
                outgoingRelations.Add(newRelation);
        }

        return (outgoingRelations, incomingRelations);
    }

    private static RelationScope MapScopeForDb(RelationScope uiScope, bool isIncoming) =>
        !isIncoming
            ? uiScope
            : uiScope switch
            {
                RelationScope.SourceSeries => RelationScope.TargetSeries,
                RelationScope.TargetSeries => RelationScope.SourceSeries,
                _ => uiScope
            };

    private static RelationScope NormalizeScope(RelationScope scope, bool sourceIsRecurring, bool targetIsRecurring) => scope switch
    {
        RelationScope.SourceSeries when sourceIsRecurring && !targetIsRecurring => RelationScope.SourceSeries,
        RelationScope.TargetSeries when !sourceIsRecurring && targetIsRecurring => RelationScope.TargetSeries,
        RelationScope.BothSeries when sourceIsRecurring && targetIsRecurring => RelationScope.BothSeries,
        _ => RelationScope.InstanceOnly
    };
}
