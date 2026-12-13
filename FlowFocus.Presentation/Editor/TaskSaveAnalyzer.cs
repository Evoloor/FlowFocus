using FlowFocus.Core;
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
        bool HasRecurringUnapplied,
        List<EscalationDto> RedundantEscalations,
        bool IsDateNewlySetToPast,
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

        var hasRecurringUnapplied = task.IsRecurring && escalations.Any(e => !e.IsApplied);
        if (hasRecurringUnapplied)
        {
            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.RemoveRecurringUnappliedEscalations,
                "Удаление повышений приоритета",
                "Для повторяющихся задач автоматическое повышение приоритета не применяется. Неприменённые правила будут удалены. Продолжить?",
                "Продолжить",
                "Отмена"));
        }

        var redundantEscalations = hasRecurringUnapplied ? [] : GetRedundantUnappliedEscalations(task, priorities, escalations);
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
            .Where(e => !(hasRecurringUnapplied && !e.IsApplied))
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

        return new SaveEvaluation(
            hasRecurringUnapplied,
            redundantEscalations,
            isDateNewlySetToPast,
            effectiveEscalations,
            validationErrors,
            confirmations);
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
