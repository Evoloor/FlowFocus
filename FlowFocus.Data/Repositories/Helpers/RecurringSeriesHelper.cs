using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Data.Repositories.Helpers;

/// <summary>
/// Синхронизация серийных связей (1:M, M:1, M:M) и очистка правил при отключении повторения
/// </summary>
public static class RecurringSeriesHelper
{
    public static int GetSeriesId(TaskItem task) => task.RecurrenceSourceId ?? task.Id;

    public static void SyncRulesForSavedTask(StorageContext context, TaskItem savedTask)
    {
        var relations = context.TaskRelations
            .Where(r => r.SourceTaskId == savedTask.Id || r.TargetTaskId == savedTask.Id)
            .ToList();

        var taskIds = relations
            .SelectMany(r => new[] { r.SourceTaskId, r.TargetTaskId })
            .Distinct()
            .ToList();

        var taskMap = context.Tasks
            .AsNoTracking()
            .Where(t => taskIds.Contains(t.Id))
            .ToDictionary(t => t.Id);

        var existingRuleIds = relations
            .Where(r => r.RecurringRuleId.HasValue)
            .Select(r => r.RecurringRuleId!.Value)
            .Distinct()
            .ToList();

        var ruleMap = existingRuleIds.Count > 0
            ? context.RecurringRelationRules.Where(rr => existingRuleIds.Contains(rr.Id)).ToDictionary(rr => rr.Id)
            : [];

        var hasChanges = false;

        foreach (var relation in relations)
        {
            if (relation.Scope == RelationScope.InstanceOnly)
            {
                if (relation.RecurringRuleId.HasValue)
                {
                    var oldRuleId = relation.RecurringRuleId.Value;
                    relation.RecurringRuleId = null;
                    hasChanges = true;
                    RemoveRuleIfOrphaned(context, oldRuleId, relation.Id);
                }
                continue;
            }

            if (!taskMap.TryGetValue(relation.SourceTaskId, out var sourceTask) ||
                !taskMap.TryGetValue(relation.TargetTaskId, out var targetTask))
            {
                continue;
            }

            // Проверяем совместимость scope с текущим состоянием задач; при несоответствии деградируем в InstanceOnly
            if (!IsScopeCompatible(sourceTask, targetTask, relation.Scope))
            {
                if (relation.RecurringRuleId.HasValue)
                {
                    RemoveRuleIfOrphaned(context, relation.RecurringRuleId.Value, relation.Id);
                    relation.RecurringRuleId = null;
                }
                relation.Scope = RelationScope.InstanceOnly;
                hasChanges = true;
                continue;
            }

            RecurringRelationRule? rule = null;
            if (relation.RecurringRuleId.HasValue)
            {
                ruleMap.TryGetValue(relation.RecurringRuleId.Value, out rule);
            }

            var sourceSeriesId = relation.Scope is RelationScope.SourceSeries or RelationScope.BothSeries
                ? GetSeriesId(sourceTask)
                : (int?)null;
            var targetSeriesId = relation.Scope is RelationScope.TargetSeries or RelationScope.BothSeries
                ? GetSeriesId(targetTask)
                : (int?)null;
            var fixedSourceTaskId = relation.Scope == RelationScope.TargetSeries ? sourceTask.Id : (int?)null;
            var fixedTargetTaskId = relation.Scope == RelationScope.SourceSeries ? targetTask.Id : (int?)null;

            if (rule == null)
            {
                rule = context.RecurringRelationRules.FirstOrDefault(rr =>
                    rr.Type == relation.Type
                    && rr.Scope == relation.Scope
                    && rr.SourceSeriesId == sourceSeriesId
                    && rr.SourceTaskId == fixedSourceTaskId
                    && rr.TargetSeriesId == targetSeriesId
                    && rr.TargetTaskId == fixedTargetTaskId);
            }

            if (rule == null)
            {
                rule = new RecurringRelationRule
                {
                    Type = relation.Type,
                    Scope = relation.Scope,
                    SourceSeriesId = sourceSeriesId,
                    SourceTaskId = fixedSourceTaskId,
                    TargetSeriesId = targetSeriesId,
                    TargetTaskId = fixedTargetTaskId,
                    LastLinkedSourceTaskId = relation.Scope == RelationScope.BothSeries ? sourceTask.Id : null,
                    LastLinkedTargetTaskId = relation.Scope == RelationScope.BothSeries ? targetTask.Id : null,
                    LastChangesOn = DateTime.UtcNow
                };
                context.RecurringRelationRules.Add(rule);
                context.SaveChanges();
                relation.RecurringRuleId = rule.Id;
                hasChanges = true;
            }
            else
            {
                rule.Type = relation.Type;
                rule.Scope = relation.Scope;
                rule.SourceSeriesId = sourceSeriesId;
                rule.SourceTaskId = fixedSourceTaskId;
                rule.TargetSeriesId = targetSeriesId;
                rule.TargetTaskId = fixedTargetTaskId;
                if (relation.Scope == RelationScope.BothSeries)
                {
                    rule.LastLinkedSourceTaskId ??= sourceTask.Id;
                    rule.LastLinkedTargetTaskId ??= targetTask.Id;
                }
                rule.LastChangesOn = DateTime.UtcNow;

                if (relation.RecurringRuleId != rule.Id)
                {
                    relation.RecurringRuleId = rule.Id;
                }
                hasChanges = true;
            }
        }

        if (hasChanges)
        {
            context.SaveChanges();
        }
    }

    public static void TransferRecurringRelationsOnClone(StorageContext context, TaskItem oldInstance, TaskItem newInstance)
    {
        var seriesId = GetSeriesId(newInstance);
        var rules = context.RecurringRelationRules
            .Where(r => r.SourceSeriesId == seriesId || r.TargetSeriesId == seriesId)
            .ToList();

        if (rules.Count == 0) return;

        var affectedTaskIds = new HashSet<int> { newInstance.Id };
        var rulesToRemove = new List<RecurringRelationRule>();

        foreach (var rule in rules)
        {
            switch (rule.Scope)
            {
                case RelationScope.SourceSeries:
                {
                    RemoveRelationsForRule(context, rule.Id, affectedTaskIds);
                    var fixedTarget = rule.TargetTaskId.HasValue
                        ? context.Tasks.FirstOrDefault(t => t.Id == rule.TargetTaskId.Value)
                        : null;

                    if (fixedTarget == null || fixedTarget.IsInactive)
                    {
                        rulesToRemove.Add(rule);
                        continue;
                    }

                    affectedTaskIds.Add(fixedTarget.Id);

                    if (!CanCreateBlockerLink(rule.Type, newInstance, fixedTarget))
                    {
                        continue;
                    }

                    context.TaskRelations.Add(new TaskRelation
                    {
                        SourceTaskId = newInstance.Id,
                        TargetTaskId = fixedTarget.Id,
                        Type = rule.Type,
                        Scope = RelationScope.SourceSeries,
                        RecurringRuleId = rule.Id,
                        LastChangesOn = DateTime.UtcNow
                    });
                    break;
                }

                case RelationScope.TargetSeries:
                {
                    RemoveRelationsForRule(context, rule.Id, affectedTaskIds);
                    var fixedSource = rule.SourceTaskId.HasValue
                        ? context.Tasks.FirstOrDefault(t => t.Id == rule.SourceTaskId.Value)
                        : null;

                    if (fixedSource == null || fixedSource.IsInactive)
                    {
                        rulesToRemove.Add(rule);
                        continue;
                    }

                    affectedTaskIds.Add(fixedSource.Id);

                    if (!CanCreateBlockerLink(rule.Type, fixedSource, newInstance))
                    {
                        continue;
                    }

                    context.TaskRelations.Add(new TaskRelation
                    {
                        SourceTaskId = fixedSource.Id,
                        TargetTaskId = newInstance.Id,
                        Type = rule.Type,
                        Scope = RelationScope.TargetSeries,
                        RecurringRuleId = rule.Id,
                        LastChangesOn = DateTime.UtcNow
                    });
                    break;
                }

                case RelationScope.BothSeries:
                {
                    if (rule.SourceSeriesId == seriesId && rule.TargetSeriesId.HasValue)
                    {
                        var partnerTarget = FindActiveSeriesInstance(context, rule.TargetSeriesId.Value, excludeTaskId: newInstance.Id);
                        if (partnerTarget == null || rule.LastLinkedTargetTaskId == partnerTarget.Id)
                        {
                            continue;
                        }

                        if (!CanCreateBlockerLink(rule.Type, newInstance, partnerTarget))
                        {
                            continue;
                        }

                        context.TaskRelations.Add(new TaskRelation
                        {
                            SourceTaskId = newInstance.Id,
                            TargetTaskId = partnerTarget.Id,
                            Type = rule.Type,
                            Scope = RelationScope.BothSeries,
                            RecurringRuleId = rule.Id,
                            LastChangesOn = DateTime.UtcNow
                        });

                        rule.LastLinkedSourceTaskId = newInstance.Id;
                        rule.LastLinkedTargetTaskId = partnerTarget.Id;
                        rule.LastChangesOn = DateTime.UtcNow;
                        affectedTaskIds.Add(partnerTarget.Id);
                    }
                    else if (rule.TargetSeriesId == seriesId && rule.SourceSeriesId.HasValue)
                    {
                        var partnerSource = FindActiveSeriesInstance(context, rule.SourceSeriesId.Value, excludeTaskId: newInstance.Id);
                        if (partnerSource == null || rule.LastLinkedSourceTaskId == partnerSource.Id)
                        {
                            continue;
                        }

                        if (!CanCreateBlockerLink(rule.Type, partnerSource, newInstance))
                        {
                            continue;
                        }

                        context.TaskRelations.Add(new TaskRelation
                        {
                            SourceTaskId = partnerSource.Id,
                            TargetTaskId = newInstance.Id,
                            Type = rule.Type,
                            Scope = RelationScope.BothSeries,
                            RecurringRuleId = rule.Id,
                            LastChangesOn = DateTime.UtcNow
                        });

                        rule.LastLinkedSourceTaskId = partnerSource.Id;
                        rule.LastLinkedTargetTaskId = newInstance.Id;
                        rule.LastChangesOn = DateTime.UtcNow;
                        affectedTaskIds.Add(partnerSource.Id);
                    }
                    break;
                }
            }
        }

        if (rulesToRemove.Count > 0)
        {
            context.RecurringRelationRules.RemoveRange(rulesToRemove);
        }

        context.SaveChanges();

        // Пересчитываем статус блокировки у затронутых активных задач (без сброса ScheduledDate)
        var tasksToRefresh = context.Tasks
            .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Where(t => affectedTaskIds.Contains(t.Id))
            .ToList();

        var statusChanged = false;
        foreach (var task in tasksToRefresh.Where(t => t.IsActive))
        {
            var nextStatus = TaskStatusCalculator.DetermineActiveStatus(task);
            if (task.Status != nextStatus)
            {
                task.Status = nextStatus;
                task.LastChangesOn = DateTime.UtcNow;
                statusChanged = true;
            }
        }

        if (statusChanged)
        {
            context.SaveChanges();
        }
    }

    public static void CleanupDetachedRecurrence(StorageContext context, TaskItem task, int? oldSeriesId)
    {
        // Понижаем календарные повышения до разовых
        var escalations = context.PriorityEscalations
            .Where(e => e.TaskId == task.Id && e.IsRecurring)
            .ToList();
        foreach (var esc in escalations)
        {
            esc.IsRecurring = false;
            esc.LastChangesOn = DateTime.UtcNow;
        }

        // Понижаем связи на самой задаче до 1:1
        var taskRelations = context.TaskRelations
            .Where(r => (r.SourceTaskId == task.Id || r.TargetTaskId == task.Id) && r.Scope != RelationScope.InstanceOnly)
            .ToList();
        foreach (var rel in taskRelations)
        {
            rel.Scope = RelationScope.InstanceOnly;
            rel.RecurringRuleId = null;
            rel.LastChangesOn = DateTime.UtcNow;
        }

        if (oldSeriesId is > 0)
        {
            var hasOtherActiveInSeries = context.Tasks.AsNoTracking().Any(t =>
                t.Id != task.Id
                && t.IsRecurring
                && (t.RecurrenceSourceId == oldSeriesId || t.Id == oldSeriesId)
                && (t.Status == TaskStatus.Planned || t.Status == TaskStatus.Blocked || t.Status == TaskStatus.NotConfigured));

            if (!hasOtherActiveInSeries)
            {
                var rulesToRemove = context.RecurringRelationRules
                    .Where(r => r.SourceSeriesId == oldSeriesId || r.TargetSeriesId == oldSeriesId)
                    .ToList();

                if (rulesToRemove.Count > 0)
                {
                    var ruleIds = rulesToRemove.Select(r => r.Id).ToHashSet();
                    var linkedRelations = context.TaskRelations
                        .Where(r => r.RecurringRuleId.HasValue && ruleIds.Contains(r.RecurringRuleId.Value))
                        .ToList();

                    foreach (var rel in linkedRelations)
                    {
                        rel.Scope = RelationScope.InstanceOnly;
                        rel.RecurringRuleId = null;
                        rel.LastChangesOn = DateTime.UtcNow;
                    }

                    context.RecurringRelationRules.RemoveRange(rulesToRemove);
                }
            }
        }
    }

    private static bool IsScopeCompatible(TaskItem sourceTask, TaskItem targetTask, RelationScope scope) => scope switch
    {
        RelationScope.InstanceOnly => true,
        RelationScope.SourceSeries => sourceTask.IsRecurring && !targetTask.IsRecurring,
        RelationScope.TargetSeries => !sourceTask.IsRecurring && targetTask.IsRecurring,
        RelationScope.BothSeries => sourceTask.IsRecurring && targetTask.IsRecurring && GetSeriesId(sourceTask) != GetSeriesId(targetTask),
        _ => false
    };

    private static bool CanCreateBlockerLink(RelationType type, TaskItem source, TaskItem target)
    {
        if (source.Id == target.Id) return false;
        if (type != RelationType.Blocks) return true;

        DateTime? effectiveSourceDate = source.ScheduledDate?.Date;
        if (source.IsCurrentlySnoozed(TodoDay.Today))
        {
            var snoozeDate = new TodoDay(source.SnoozedUntilDate!.Value).Date;
            effectiveSourceDate = effectiveSourceDate.HasValue && effectiveSourceDate.Value > snoozeDate
                ? effectiveSourceDate.Value
                : snoozeDate;
        }

        if (effectiveSourceDate.HasValue && target.ScheduledDate.HasValue
            && effectiveSourceDate.Value > target.ScheduledDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    private static TaskItem? FindActiveSeriesInstance(StorageContext context, int seriesId, int excludeTaskId) =>
        context.Tasks
            .Where(t => t.Id != excludeTaskId
                        && t.IsRecurring
                        && (t.RecurrenceSourceId == seriesId || t.Id == seriesId)
                        && (t.Status == TaskStatus.Planned || t.Status == TaskStatus.Blocked || t.Status == TaskStatus.NotConfigured))
            .OrderByDescending(t => t.Id)
            .FirstOrDefault();

    private static void RemoveRelationsForRule(StorageContext context, int ruleId, HashSet<int> affectedTaskIds)
    {
        var oldRelations = context.TaskRelations
            .Where(r => r.RecurringRuleId == ruleId)
            .ToList();

        if (oldRelations.Count == 0) return;

        foreach (var rel in oldRelations)
        {
            affectedTaskIds.Add(rel.SourceTaskId);
            affectedTaskIds.Add(rel.TargetTaskId);
        }

        context.TaskRelations.RemoveRange(oldRelations);
    }

    private static void RemoveRuleIfOrphaned(StorageContext context, int ruleId, int excludingRelationId)
    {
        var stillUsed = context.TaskRelations.Any(r => r.Id != excludingRelationId && r.RecurringRuleId == ruleId);
        if (stillUsed) return;

        var rule = context.RecurringRelationRules.Find(ruleId);
        if (rule != null)
        {
            context.RecurringRelationRules.Remove(rule);
        }
    }
}
