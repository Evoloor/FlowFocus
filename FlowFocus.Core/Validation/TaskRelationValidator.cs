using FlowFocus.Core.Enums;
using FlowFocus.Core.Exceptions;
using FlowFocus.Core.Models;

namespace FlowFocus.Core.Validation;

/// <summary>
/// Валидатор связей между задачами
/// </summary>
public static class TaskRelationValidator
{
    public const int MaxRelationsPerTask = 15;

    /// <summary>
    /// Проверка допустимости создания новой связи между задачами
    /// </summary>
    public static void ValidateNewRelation(
        TaskItem sourceTask,
        TaskItem targetTask,
        RelationType type,
        IEnumerable<TaskRelation>? existingRelationsGraph = null,
        RelationScope scope = RelationScope.InstanceOnly,
        IEnumerable<RecurringRelationRule>? existingSeriesRules = null)
    {
        ArgumentNullException.ThrowIfNull(sourceTask);
        ArgumentNullException.ThrowIfNull(targetTask);

        // 1.3.2 / B 1.1: Запрет ссылки на себя
        if (ReferenceEquals(sourceTask, targetTask) || (sourceTask.Id != 0 && sourceTask.Id == targetTask.Id))
        {
            throw new InvalidOperationException("Задача не может быть связана сама с собой.");
        }

        // Проверка области действия связи с повторяющимися задачами
        ValidateScope(sourceTask, targetTask, scope);

        // 1.3.4: Лимит количества связей (15 max)
        if (sourceTask.Relations.Count + sourceTask.InverseRelations.Count >= MaxRelationsPerTask)
        {
            throw new InvalidOperationException($"Достигнут лимит количества связей ({MaxRelationsPerTask}/{MaxRelationsPerTask}).");
        }

        // 2.1.1: Каскадная валидация приоритетов (Принцип блокера) — только для активных задач
        if (type == RelationType.Blocks && !sourceTask.IsInactive && !targetTask.IsInactive
            && sourceTask.Priority != null && targetTask.Priority != null)
        {
            if (sourceTask.Priority.Order > targetTask.Priority.Order)
            {
                throw new InvalidOperationException("Приоритет блокирующей задачи не может быть слабее приоритета блокируемой задачи.");
            }
        }

        // 2.1.3: Каскадная валидация сроков / дедлайнов — только для активных задач
        if (type == RelationType.Blocks && !sourceTask.IsInactive && !targetTask.IsInactive
            && sourceTask.ScheduledDate.HasValue && targetTask.ScheduledDate.HasValue)
        {
            if (sourceTask.ScheduledDate.Value.Date > targetTask.ScheduledDate.Value.Date)
            {
                throw new InvalidOperationException("Дедлайн блокирующей задачи не может быть позже дедлайна блокируемой задачи.");
            }
        }

        // B 1.1: Проверка на циклические блокировки
        if (type == RelationType.Blocks)
        {
            CheckCircularBlocks(sourceTask, targetTask, existingRelationsGraph);

            if (scope == RelationScope.BothSeries)
            {
                var sourceSeriesId = sourceTask.RecurrenceSourceId ?? sourceTask.Id;
                var targetSeriesId = targetTask.RecurrenceSourceId ?? targetTask.Id;
                if (sourceSeriesId > 0 && targetSeriesId > 0)
                {
                    CheckCircularSeriesBlocks(sourceSeriesId, targetSeriesId, existingSeriesRules);
                }
            }
        }
    }

    public static void ValidateScope(TaskItem sourceTask, TaskItem targetTask, RelationScope scope)
    {
        switch (scope)
        {
            case RelationScope.InstanceOnly:
                break;
            case RelationScope.SourceSeries:
                if (!sourceTask.IsRecurring || targetTask.IsRecurring)
                {
                    throw new InvalidOperationException("Связь M:1 (серия-источник) допустима только от повторяющейся задачи к обычной.");
                }
                break;
            case RelationScope.TargetSeries:
                if (sourceTask.IsRecurring || !targetTask.IsRecurring)
                {
                    throw new InvalidOperationException("Связь 1:M (серия-цель) допустима только от обычной задачи к повторяющейся.");
                }
                break;
            case RelationScope.BothSeries:
                if (!sourceTask.IsRecurring || !targetTask.IsRecurring)
                {
                    throw new InvalidOperationException("Связь M:M допустима только между двумя повторяющимися задачами.");
                }

                var sourceSeriesId = sourceTask.RecurrenceSourceId ?? sourceTask.Id;
                var targetSeriesId = targetTask.RecurrenceSourceId ?? targetTask.Id;
                if (sourceSeriesId > 0 && sourceSeriesId == targetSeriesId)
                {
                    throw new InvalidOperationException("Нельзя связывать серию повторений саму с собой.");
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scope), scope, null);
        }
    }

    /// <summary>
    /// Проверка на циклический граф блокировок на уровне серий (для M:M связей)
    /// </summary>
    public static void CheckCircularSeriesBlocks(int sourceSeriesId, int targetSeriesId, IEnumerable<RecurringRelationRule>? seriesRules)
    {
        if (sourceSeriesId <= 0 || targetSeriesId <= 0) return;

        if (sourceSeriesId == targetSeriesId)
        {
            throw new CircularDependencyException($"Обнаружен циклический граф серий: серия {sourceSeriesId} не может блокировать саму себя.");
        }

        var rules = seriesRules?.ToList() ?? [];
        HashSet<int> visited = [];
        Queue<int> queue = new();
        queue.Enqueue(targetSeriesId);

        while (queue.Count > 0)
        {
            var currentSeriesId = queue.Dequeue();
            if (currentSeriesId == sourceSeriesId)
            {
                throw new CircularDependencyException($"Обнаружен циклический граф серий: связь от серии {sourceSeriesId} к серии {targetSeriesId} приведет к зацикливанию.");
            }

            if (!visited.Add(currentSeriesId)) continue;

            var nextSeriesIds = rules
                .Where(r => r.Type == RelationType.Blocks
                            && r.Scope == RelationScope.BothSeries
                            && r.SourceSeriesId == currentSeriesId
                            && r.TargetSeriesId.HasValue)
                .Select(r => r.TargetSeriesId!.Value);

            foreach (var nextId in nextSeriesIds)
            {
                queue.Enqueue(nextId);
            }
        }
    }

    /// <summary>
    /// Проверка на циклический граф блокировок (A -> B -> C -> A)
    /// </summary>
    public static void CheckCircularBlocks(TaskItem source, TaskItem target, IEnumerable<TaskRelation>? relationsGraph = null)
    {
        HashSet<int> visited = [];
        Queue<int> queue = new();
        queue.Enqueue(target.Id);

        var graph = relationsGraph?.ToList() ?? [];

        while (queue.Count > 0)
        {
            var currentId = queue.Dequeue();
            if (currentId == source.Id && source.Id != 0)
            {
                throw new CircularDependencyException($"Обнаружен циклический граф: создание связи от {source.Id} к {target.Id} приведет к зацикливанию.");
            }

            if (!visited.Add(currentId)) continue;

            // Найти задачи, которые заблокированы текущей задачей currentId (currentId blocks Next)
            var nextTaskIds = graph
                .Where(r => r.Type == RelationType.Blocks && r.SourceTaskId == currentId)
                .Select(r => r.TargetTaskId);

            foreach (var nextId in nextTaskIds)
            {
                queue.Enqueue(nextId);
            }
        }
    }
}
