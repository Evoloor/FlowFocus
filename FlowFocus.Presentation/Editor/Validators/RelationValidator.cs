using FlowFocus.Core.Enums;
using FlowFocus.Core.Exceptions;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Presentation.Models;
using static FlowFocus.Presentation.Editor.Validators.TaskEditValidator;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.Editor.Validators;

public static class RelationValidator
{
    public static ValidationResult ValidateRelations(IEnumerable<RelationDto>? relations, TaskItem task,
        List<PriorityLevel> priorities, IEnumerable<RecurringRelationRule>? existingSeriesRules = null)
    {
        List<string> errors = [];
        var relationList = relations?.Where(r => r.TargetTask != null).ToList() ?? [];

        foreach (var relation in relationList)
        {
            var targetTask = relation.TargetTask;
            if (targetTask == null) continue;

            if (ReferenceEquals(targetTask, task) || (targetTask.Id > 0 && task.Id > 0 && targetTask.Id == task.Id))
            {
                errors.Add($"Задача \"{task.Title}\" не может создавать связь сама с собой.");
                continue;
            }

            if (relation.Scope != RelationScope.InstanceOnly)
            {
                var dbSource = relation.Type == RelationType.BlockedBy ? targetTask : task;
                var dbTarget = relation.Type == RelationType.BlockedBy ? task : targetTask;
                var dbScope = relation.Type == RelationType.BlockedBy
                    ? relation.Scope switch
                    {
                        RelationScope.SourceSeries => RelationScope.TargetSeries,
                        RelationScope.TargetSeries => RelationScope.SourceSeries,
                        _ => relation.Scope
                    }
                    : relation.Scope;

                try
                {
                    TaskRelationValidator.ValidateScope(dbSource, dbTarget, dbScope);

                    if (relation.Type is RelationType.Blocks or RelationType.BlockedBy && dbScope == RelationScope.BothSeries)
                    {
                        var sourceSeriesId = dbSource.RecurrenceSourceId ?? dbSource.Id;
                        var targetSeriesId = dbTarget.RecurrenceSourceId ?? dbTarget.Id;
                        if (sourceSeriesId > 0 && targetSeriesId > 0)
                        {
                            TaskRelationValidator.CheckCircularSeriesBlocks(sourceSeriesId, targetSeriesId, existingSeriesRules);
                        }
                    }
                }
                catch (CircularDependencyException ex)
                {
                    errors.Add(ex.Message);
                    continue;
                }
                catch (InvalidOperationException ex)
                {
                    errors.Add(ex.Message);
                    continue;
                }
            }

            if (relation.Type is not (RelationType.Blocks or RelationType.BlockedBy)) continue;

            if (task.Status is TaskStatus.Completed or TaskStatus.Irrelevant) continue;
            if (targetTask.IsInactive) continue;

            TaskItem blocker, blocked;
            if (relation.Type == RelationType.Blocks)
            {
                blocker = task;
                blocked = targetTask;
            }
            else
            {
                blocker = targetTask;
                blocked = task;
            }

            var blockerDate = blocker.ScheduledDate;
            var blockedDate = blocked.ScheduledDate;

            if (blockerDate.HasValue && blockedDate.HasValue)
            {
                if (blockerDate.Value.Date > blockedDate.Value.Date)
                {
                    errors.Add(
                        $"Дата задачи \"{blocker.Title}\" ({blockerDate.Value:dd.MM.yyyy}) позже даты задачи, которую она блокирует ({blockedDate.Value:dd.MM.yyyy})");
                }
            }

            // При редактировании самой заблокированной задачи (BlockedBy) разрешаем повышение приоритета:
            // после сохранения планировщик автоматически поднимет приоритеты активных блокеров.
            // При редактировании блокера (Blocks) сохраняем валидацию приоритета.
            if (relation.Type != RelationType.Blocks) continue;

            var blockerPriorityOrder = blocker.PriorityId.HasValue
                ? priorities.FirstOrDefault(p => p.Id == blocker.PriorityId)?.Order ?? 99
                : 99;
            var blockedPriorityOrder = blocked.PriorityId.HasValue
                ? priorities.FirstOrDefault(p => p.Id == blocked.PriorityId)?.Order ?? 99
                : 99;

            if (blockerPriorityOrder <= blockedPriorityOrder) continue;
            var blockerPriority = priorities.FirstOrDefault(p => p.Id == blocker.PriorityId)?.Name ?? "Не задан";
            var blockedPriority = priorities.FirstOrDefault(p => p.Id == blocked.PriorityId)?.Name ?? "Не задан";
            errors.Add(
                $"Приоритет блокирующей задачи «{blocker.Title}» ({blockerPriority}) ниже приоритета блокируемой задачи «{blocked.Title}» ({blockedPriority})");
        }

        return new(errors.Count == 0, errors);
    }
}
