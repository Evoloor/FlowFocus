using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.Editor.Validators;

public static class TaskEditValidator
{
    public record ValidationResult(bool IsValid, List<string> Errors);

    public static ValidationResult ValidateEscalations(IEnumerable<EscalationDto>? escalations, TaskItem task,
        List<PriorityLevel> priorities) =>
        EscalationValidator.ValidateEscalations(escalations, task, priorities);

    public static ValidationResult ValidateRelations(IEnumerable<RelationDto>? relations, TaskItem task,
        List<PriorityLevel> priorities, IEnumerable<RecurringRelationRule>? existingSeriesRules = null) =>
        RelationValidator.ValidateRelations(relations, task, priorities, existingSeriesRules);

    public static ValidationResult ValidateSubtasks(
        TaskItem task,
        IEnumerable<SubtaskDto>? subtasks,
        List<PriorityLevel> priorities,
        ITaskRepository taskRepo) =>
        SubtaskHierarchyValidator.ValidateSubtasks(task, subtasks, priorities, taskRepo);
}
