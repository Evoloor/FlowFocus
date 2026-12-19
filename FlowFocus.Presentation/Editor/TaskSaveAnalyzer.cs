using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Editor.Validators;
using FlowFocus.Presentation.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.Editor;

/// <summary>
/// Единый анализ перед сохранением задачи: проверка подтверждений, фильтрация неактуальных повышений и валидация.
/// </summary>
internal static class TaskSaveAnalyzer
{
    internal sealed record SaveEvaluation(
        List<EscalationDto> RedundantEscalations,
        bool IsDateNewlySetToPast,
        List<TaskItem> BlockersToElevate,
        List<EscalationDto> EffectiveEscalations,
        List<string> ValidationErrors,
        List<TaskSaveConfirmation> Confirmations);

    public static SaveEvaluation Evaluate(
        TaskItem task,
        TaskItem? originalTask,
        DateTime? scheduledDate,
        List<PriorityLevel> priorities,
        List<EscalationDto> escalations,
        List<RelationDto> relations,
        List<SubtaskDto> subtasks,
        ITaskRepository taskRepo)
    {
        List<TaskSaveConfirmation> confirmations = [];

        var redundantEscalations = GetRedundantUnappliedEscalations(task, priorities, escalations);
        if (redundantEscalations.Count > 0)
        {
            List<string> priorityNames = [.. redundantEscalations
                .Select(e => priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Name ?? $"Id {e.TargetPriorityId}")];
            var names = string.Join(", ", priorityNames);

            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations,
                "Удаление неактуальных повышений",
                $"Выбранный приоритет делает следующие запланированные повышения неактуальными: {names}. Они будут бесследно удалены. Продолжить?",
                "Продолжить",
                "Отмена",
                AffectedPriorityNames: priorityNames));
        }

        List<EscalationDto> effectiveEscalations = [.. escalations
            .Where(e => !redundantEscalations.Contains(e))];

        var validationErrors = Validate(task, effectiveEscalations, priorities, relations, subtasks, taskRepo);

        var isDateNewlySetToPast = IsDateNewlySetToPast(task, originalTask, scheduledDate);
        if (isDateNewlySetToPast)
        {
            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.CompleteRetroactively,
                "Завершение задачи",
                $"Указана дата в прошлом ({scheduledDate!.Value:dd.MM.yyyy}). Завершить задачу этой датой?",
                "Да, завершить",
                "Отмена",
                PastScheduledDate: scheduledDate.Value));
        }

        var blockersToElevate = GetActiveBlockersToElevate(task, priorities, relations, taskRepo);
        if (blockersToElevate.Count > 0)
        {
            var targetPriorityName = priorities.FirstOrDefault(p => p.Id == task.PriorityId)?.Name ?? $"Id {task.PriorityId}";
            List<string> blockerTitles = [.. blockersToElevate.Select(b => b.Title)];
            var formattedBlockers = string.Join(", ", blockerTitles.Select(t => $"«{t}»"));

            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.ElevateBlockerPriorities,
                "Повышение приоритета блокеров",
                $"Приоритет активных блокирующих задач будет автоматически повышен до «{targetPriorityName}»: {formattedBlockers}. Продолжить?",
                "Продолжить",
                "Отмена",
                AffectedPriorityNames: [targetPriorityName],
                AffectedBlockerTitles: blockerTitles));
        }

        return new SaveEvaluation(
            redundantEscalations,
            isDateNewlySetToPast,
            blockersToElevate,
            effectiveEscalations,
            validationErrors,
            confirmations);
    }

    private static List<TaskItem> GetActiveBlockersToElevate(
        TaskItem task,
        List<PriorityLevel> priorities,
        List<RelationDto> relations,
        ITaskRepository taskRepo)
    {
        if (task.Status is TaskStatus.Completed or TaskStatus.Irrelevant) return [];
        if (!task.PriorityId.HasValue) return [];

        var targetPriority = priorities.FirstOrDefault(p => p.Id == task.PriorityId.Value);
        if (targetPriority == null) return [];
        var targetOrder = targetPriority.Order;

        var activeTasks = taskRepo.GetActiveTasks() ?? [];
        var activeMap = activeTasks
            .GroupBy(t => t.Id)
            .ToDictionary(g => g.Key, g => g.First());

        Queue<TaskItem> queue = new();
        HashSet<int> visitedIds = [];
        if (task.Id > 0)
        {
            visitedIds.Add(task.Id);
        }

        foreach (var relation in relations.Where(r => r.Type == RelationType.BlockedBy && r.TargetTask != null))
        {
            var target = relation.TargetTask!;
            var resolved = target.Id > 0 && activeMap.TryGetValue(target.Id, out var fresh) ? fresh : target;
            if (resolved.IsInactive) continue;
            if (resolved.Id > 0 && !visitedIds.Add(resolved.Id)) continue;
            queue.Enqueue(resolved);
        }

        List<TaskItem> result = [];
        while (queue.Count > 0)
        {
            var blocker = queue.Dequeue();
            if (blocker.IsInactive) continue;

            var blockerOrder = blocker.PriorityId.HasValue
                ? priorities.FirstOrDefault(p => p.Id == blocker.PriorityId.Value)?.Order ?? 99
                : 99;

            if (blockerOrder > targetOrder)
            {
                result.Add(blocker);
            }

            foreach (var incoming in blocker.InverseRelations.Where(r => r.Type == RelationType.Blocks))
            {
                if (!activeMap.TryGetValue(incoming.SourceTaskId, out var upstream)) continue;
                if (upstream.IsInactive) continue;
                if (upstream.Id > 0 && !visitedIds.Add(upstream.Id)) continue;
                queue.Enqueue(upstream);
            }
        }

        return result;
    }

    private static List<EscalationDto> GetRedundantUnappliedEscalations(
        TaskItem task,
        List<PriorityLevel> priorities,
        List<EscalationDto> escalations)
    {
        var currentPriorityOrder = task.PriorityId.HasValue
            ? priorities.FirstOrDefault(p => p.Id == task.PriorityId)?.Order ?? 99
            : 99;

        return [.. escalations
            .Where(e => !e.IsApplied)
            .Where(e =>
            {
                var targetOrder = priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Order ?? 99;
                return targetOrder >= currentPriorityOrder;
            })];
    }

    private static bool IsDateNewlySetToPast(TaskItem task, TaskItem? originalTask, DateTime? scheduledDate) =>
        task.Status != TaskStatus.Completed
        && scheduledDate.HasValue
        && TodoDay.Today.IsOverdue(scheduledDate)
        && (originalTask == null
            || originalTask.ScheduledDate != scheduledDate
            || originalTask.DateSource != task.DateSource);

    private static List<string> Validate(
        TaskItem task,
        IEnumerable<EscalationDto> escalationsToValidate,
        List<PriorityLevel> priorities,
        List<RelationDto> relations,
        List<SubtaskDto> subtasks,
        ITaskRepository taskRepo)
    {
        List<string> errors = [];
        if (string.IsNullOrWhiteSpace(task.Title))
        {
            errors.Add("Название обязательно");
        }

        if (task.IsRecurring && task.RecurrenceType == RecurrenceType.WeekDays && (task.RecurrenceWeekDays ?? 0) == 0)
        {
            errors.Add("Выберите хотя бы один день недели для повторения.");
        }

        var escalationValidation = TaskEditValidator.ValidateEscalations(escalationsToValidate, task, priorities);
        if (!escalationValidation.IsValid) errors.AddRange(escalationValidation.Errors);

        var relationValidation = TaskEditValidator.ValidateRelations(
            relations,
            task,
            priorities,
            taskRepo.GetRecurringRelationRules() ?? []);
        if (!relationValidation.IsValid) errors.AddRange(relationValidation.Errors);

        var subtaskValidation = TaskEditValidator.ValidateSubtasks(task, subtasks, priorities, taskRepo);
        if (!subtaskValidation.IsValid) errors.AddRange(subtaskValidation.Errors);

        return errors;
    }
}
