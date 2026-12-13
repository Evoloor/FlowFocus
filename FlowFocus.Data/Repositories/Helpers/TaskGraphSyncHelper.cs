using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories.Helpers;

/// <summary>
/// Хелпер синхронизации дочерних графов и навигационных свойств сущности TaskItem
/// </summary>
public static class TaskGraphSyncHelper
{
    #region Add Helpers

    public static void PrepareSubtasksForAdd(StorageContext context, TaskItem entity)
    {
        var maxId = context.Subtasks.AsNoTracking().Select(s => (int?)s.Id).Max() ?? 0;
        for (var i = 0; i < entity.Subtasks.Count; i++)
        {
            var subtask = entity.Subtasks[i];
            subtask.ParentTaskId = entity.Id;
            subtask.ParentTask = entity;
            if (subtask.Id == 0)
            {
                maxId++;
                subtask.Id = maxId;
            }
            TaskHierarchyValidator.ValidateSubtaskParent(entity, subtask);
            if (subtask.CreatedDate == default)
            {
                subtask.CreatedDate = DateTime.UtcNow;
            }
            subtask.LastChangesOn = DateTime.UtcNow;
            subtask.Status = subtask.Status == 0 ? TaskStatus.Planned : subtask.Status;
            subtask.SortOrder = i;
        }
    }

    public static void PrepareRelationsForAdd(TaskItem entity)
    {
        for (var i = 0; i < entity.Relations.Count; i++)
        {
            var relation = entity.Relations[i];
            
            if (relation.SourceTaskId == 0)
            {
                relation.SourceTaskId = entity.Id;
            }

            relation.LastChangesOn = DateTime.UtcNow;

            if (relation.SourceTaskId > 0 && relation.SourceTaskId == relation.TargetTaskId)
            {
                throw new InvalidOperationException("Задача не может быть связана сама с собой.");
            }
        }

        for (var i = 0; i < entity.InverseRelations.Count; i++)
        {
            var relation = entity.InverseRelations[i];

            if (relation.TargetTaskId == 0)
            {
                relation.TargetTaskId = entity.Id;
            }

            relation.LastChangesOn = DateTime.UtcNow;

            if (relation.SourceTaskId > 0 && relation.SourceTaskId == relation.TargetTaskId)
            {
                throw new InvalidOperationException("Задача не может быть связана сама с собой.");
            }
        }
    }

    public static void PrepareEscalationsForAdd(TaskItem entity)
    {
        foreach (var escalation in entity.PriorityEscalations)
        {
            if (escalation.TaskId == 0)
            {
                escalation.TaskId = entity.Id;
            }
            escalation.LastChangesOn = DateTime.UtcNow;
        }
    }

    #endregion

    #region Update Helpers

    public static List<int> UpdateTags(StorageContext context, TaskItem tracked, TaskItem source)
    {
        var sourceTagIds = source.Tags.Select(st => st.TagId).ToHashSet();
        var trackedTagIds = tracked.Tags.Select(tt => tt.TagId).ToHashSet();

        var tagsToRemove = tracked.Tags.Where(tt => !sourceTagIds.Contains(tt.TagId)).ToList();
        var removedTagIds = tagsToRemove.Select(tt => tt.TagId).ToList();

        foreach (var tag in tagsToRemove)
        {
            context.TaskTags.Remove(tag);
        }

        foreach (var sourceTag in source.Tags.DistinctBy(st => st.TagId).Where(st => !trackedTagIds.Contains(st.TagId)))
        {
            context.TaskTags.Add(new()
            {
                TaskId = tracked.Id,
                TagId = sourceTag.TagId
            });
        }

        return removedTagIds;
    }

    public static List<int> UpdateConditions(StorageContext context, TaskItem tracked, TaskItem source)
    {
        var sourceByConditionId = source.Conditions
            .GroupBy(sc => sc.ConditionId)
            .ToDictionary(g => g.Key, g => g.First());
        var trackedByConditionId = tracked.Conditions
            .ToDictionary(tc => tc.ConditionId);

        var conditionsToRemove = tracked.Conditions.Where(tc => !sourceByConditionId.ContainsKey(tc.ConditionId)).ToList();
        var removedConditionIds = conditionsToRemove.Select(tc => tc.ConditionId).ToList();

        foreach (var condition in conditionsToRemove)
        {
            context.TaskConditions.Remove(condition);
        }

        foreach (var trackedCondition in tracked.Conditions.Where(tc => sourceByConditionId.ContainsKey(tc.ConditionId)))
        {
            trackedCondition.RequireActive = sourceByConditionId[trackedCondition.ConditionId].RequireActive;
        }

        foreach (var sourceCondition in sourceByConditionId.Values.Where(sc => !trackedByConditionId.ContainsKey(sc.ConditionId)))
        {
            context.TaskConditions.Add(new()
            {
                TaskId = tracked.Id,
                Task = tracked,
                ConditionId = sourceCondition.ConditionId,
                RequireActive = sourceCondition.RequireActive
            });
        }

        return removedConditionIds;
    }

    public static void UpdateSubtasks(StorageContext context, TaskItem tracked, TaskItem source)
    {
        var trackedSubtasks = context.Subtasks.Where(s => s.ParentTaskId == tracked.Id).ToList();

        var subtasksToRemove = trackedSubtasks
            .Where(st => !source.Subtasks.Any(sst => sst.Id == st.Id && sst.Id > 0))
            .ToList();

        foreach (var subtask in subtasksToRemove)
        {
            context.Subtasks.Remove(subtask);
        }

        for (var i = 0; i < source.Subtasks.Count; i++)
        {
            var sourceSubtask = source.Subtasks[i];
            sourceSubtask.ParentTaskId = tracked.Id;
            sourceSubtask.ParentTask = tracked;
            sourceSubtask.SortOrder = i;
            sourceSubtask.LastChangesOn = DateTime.UtcNow;
            TaskHierarchyValidator.ValidateSubtaskParent(tracked, sourceSubtask);

            if (sourceSubtask.Id > 0)
            {
                var existing = trackedSubtasks.FirstOrDefault(s => s.Id == sourceSubtask.Id);
                if (existing != null)
                {
                    existing.ParentTask = tracked;
                    context.Entry(existing).CurrentValues.SetValues(sourceSubtask);
                    existing.LastChangesOn = DateTime.UtcNow;
                }
            }
            else
            {
                sourceSubtask.ParentTaskId = tracked.Id;
                sourceSubtask.ParentTask = tracked;
                if (sourceSubtask.CreatedDate == default)
                {
                    sourceSubtask.CreatedDate = DateTime.UtcNow;
                }
                sourceSubtask.LastChangesOn = DateTime.UtcNow;
                context.Subtasks.Add(sourceSubtask);
            }
        }
    }

    public static void UpdateRelations(StorageContext context, TaskItem tracked, TaskItem source)
    {
        var desired = (source.Relations ?? []).Concat(source.InverseRelations ?? []).ToList();
        var trackedOutgoing = tracked.Relations ?? [];
        var trackedIncoming = tracked.InverseRelations ?? [];

        var toRemoveOutgoing = trackedOutgoing.Where(r =>
            !((r.Id > 0 && desired.Any(d => d.Id > 0 && d.Id == r.Id)) ||
              desired.Any(d => d.SourceTaskId == r.SourceTaskId && d.TargetTaskId == r.TargetTaskId && d.Type == r.Type))
        ).ToList();

        foreach (var rel in toRemoveOutgoing)
        {
            context.TaskRelations.Remove(rel);
        }

        var toRemoveIncoming = trackedIncoming.Where(r =>
            !((r.Id > 0 && desired.Any(d => d.Id > 0 && d.Id == r.Id)) ||
              desired.Any(d => d.SourceTaskId == r.SourceTaskId && d.TargetTaskId == r.TargetTaskId && d.Type == r.Type))
        ).ToList();

        foreach (var rel in toRemoveIncoming)
        {
            context.TaskRelations.Remove(rel);
        }

        foreach (var desiredRel in desired)
        {
            if (desiredRel.SourceTaskId > 0 && desiredRel.SourceTaskId == desiredRel.TargetTaskId)
            {
                continue;
            }

            TaskRelation? existing = null;

            if (desiredRel.Id > 0)
            {
                existing = trackedOutgoing.FirstOrDefault(r => r.Id == desiredRel.Id)
                           ?? trackedIncoming.FirstOrDefault(r => r.Id == desiredRel.Id)
                           ?? context.TaskRelations.Local.FirstOrDefault(r => r.Id == desiredRel.Id);
            }

            existing ??= trackedOutgoing.FirstOrDefault(r => 
                r.SourceTaskId == desiredRel.SourceTaskId && 
                r.TargetTaskId == desiredRel.TargetTaskId && 
                r.Type == desiredRel.Type)
                ?? trackedIncoming.FirstOrDefault(r =>
                r.SourceTaskId == desiredRel.SourceTaskId &&
                r.TargetTaskId == desiredRel.TargetTaskId &&
                r.Type == desiredRel.Type);

            if (existing != null)
            {
                var existingRuleId = existing.RecurringRuleId;
                var sameScope = existing.Scope == desiredRel.Scope;
                desiredRel.Id = existing.Id;
                context.Entry(existing).CurrentValues.SetValues(desiredRel);
                if (existingRuleId != null && sameScope && desiredRel.RecurringRuleId == null)
                {
                    existing.RecurringRuleId = existingRuleId;
                }
            }
            else
            {
                if (desiredRel.SourceTaskId == 0 && desiredRel.TargetTaskId != tracked.Id)
                {
                    desiredRel.SourceTaskId = tracked.Id;
                }
                else if (desiredRel.TargetTaskId == 0 && desiredRel.SourceTaskId != tracked.Id)
                {
                    desiredRel.TargetTaskId = tracked.Id;
                }

                if (desiredRel.SourceTaskId != 0 && desiredRel.SourceTaskId == desiredRel.TargetTaskId)
                {
                    continue;
                }

                context.TaskRelations.Add(desiredRel);
            }
        }
    }

    public static void UpdateEscalations(StorageContext context, TaskItem tracked, TaskItem source)
    {
        var escalationsToRemove = tracked.PriorityEscalations
            .Where(e => !source.PriorityEscalations.Any(se => se.Id == e.Id && se.Id > 0))
            .ToList();

        foreach (var escalation in escalationsToRemove)
        {
            context.PriorityEscalations.Remove(escalation);
        }

        foreach (var sourceEscalation in source.PriorityEscalations)
        {
            if (sourceEscalation.Id > 0)
            {
                var existing = tracked.PriorityEscalations.FirstOrDefault(e => e.Id == sourceEscalation.Id);
                if (existing != null)
                {
                    context.Entry(existing).CurrentValues.SetValues(sourceEscalation);
                }
            }
            else
            {
                sourceEscalation.TaskId = tracked.Id;
                context.PriorityEscalations.Add(sourceEscalation);
            }
        }
    }

    #endregion
}
