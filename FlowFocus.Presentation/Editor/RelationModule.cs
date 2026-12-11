using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.Editor;

public static class RelationModule
{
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
                    int finalSourceId;
                    int finalTargetId;
                    RelationType finalType;
                    var effectiveIsIncoming = existingInInverse != null || isIncoming;
                    var mappedScope = MapScopeForDb(dto.Scope, effectiveIsIncoming);

                    if (existingInInverse != null)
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

                    if (isIncoming)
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
