using System.Globalization;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.State;

public enum TaskDateDisplayKind
{
    Manual,
    AutoFlexible,
    RecurringAutoFixed,
    BlockerPulledAutoFixed,
    Unexpected
}

public sealed record TaskDateDisplayInfo(TaskDateDisplayKind Kind, string Tooltip);

public sealed record TaskRelationsSummary(
    IReadOnlyList<SubtaskItem> OrderedSubtasks,
    IReadOnlyList<TaskItem> RelatedToTasks,
    IReadOnlyList<TaskItem> BlocksTasks,
    IReadOnlyList<TaskItem> BlockedByTasks,
    int TotalCount);

/// <summary>
/// Чистая логика проекции дат и графа связей карточки задачи для UI.
/// </summary>
public static class TaskCardPresenter
{
    public static TaskDateDisplayInfo ResolveDateDisplayInfo(TaskItem task)
    {
        switch (task.DateSource)
        {
            case DateSource.Manual:
                return new TaskDateDisplayInfo(TaskDateDisplayKind.Manual, "Дата задана вручную");

            case DateSource.AutoFlexible:
                return new TaskDateDisplayInfo(TaskDateDisplayKind.AutoFlexible, "Авто-распределение по дневным лимитам");

            case DateSource.AutoFixed when task.IsRecurring:
                return new TaskDateDisplayInfo(TaskDateDisplayKind.RecurringAutoFixed, "Авто-дата по расписанию повторения");

            case DateSource.AutoFixed:
                var fixedTargets = task.Relations
                    .Where(r => r.Type == RelationType.Blocks)
                    .Select(r => r.TargetTask)
                    .Where(t => t is { IsActive: true, ScheduledDate: not null }
                                && t.DateSource is DateSource.Manual or DateSource.AutoFixed)
                    .OrderBy(t => t!.ScheduledDate!.Value)
                    .Cast<TaskItem>()
                    .ToList();

                if (fixedTargets.Count > 0)
                {
                    var first = fixedTargets[0];
                    var tooltip = $"Подтянуто под срок блокируемой задачи: «{first.Title}» ({first.ScheduledDate!.Value:dd.MM.yyyy})";
                    if (fixedTargets.Count > 1)
                    {
                        tooltip += $" и ещё {fixedTargets.Count - 1}";
                    }
                    return new TaskDateDisplayInfo(TaskDateDisplayKind.BlockerPulledAutoFixed, tooltip);
                }

                return new TaskDateDisplayInfo(
                    TaskDateDisplayKind.Unexpected,
                    $"Неожиданный источник даты ({task.DateSource}) — проверьте логику назначения даты");

            default:
                return new TaskDateDisplayInfo(
                    TaskDateDisplayKind.Unexpected,
                    $"Неожиданный источник даты ({task.DateSource}) — проверьте логику назначения даты");
        }
    }

    public static TaskRelationsSummary BuildRelationsSummary(TaskItem task)
    {
        var orderedSubtasks = task.Subtasks.OrderBy(s => s.SortOrder).ToList();

        var relatedToTasks = task.Relations
            .Where(r => r.Type == RelationType.RelatedTo).Select(r => r.TargetTask)
            .Concat(task.InverseRelations.Where(r => r.Type == RelationType.RelatedTo).Select(r => r.SourceTask))
            .Where(t => t != null)
            .Cast<TaskItem>()
            .Distinct()
            .ToList();

        var blocksTasks = task.Relations
            .Where(r => r.Type == RelationType.Blocks).Select(r => r.TargetTask)
            .Where(t => t != null)
            .Cast<TaskItem>()
            .Distinct()
            .ToList();

        var blockedByTasks = task.InverseRelations
            .Where(r => r.Type == RelationType.Blocks).Select(r => r.SourceTask)
            .Where(t => t != null)
            .Cast<TaskItem>()
            .Distinct()
            .ToList();

        var totalCount = task.Subtasks.Count + task.Relations.Count + task.InverseRelations.Count;

        return new TaskRelationsSummary(
            orderedSubtasks,
            relatedToTasks,
            blocksTasks,
            blockedByTasks,
            totalCount);
    }

    public static string? GetSnoozedBlockerAtRiskTooltip(TaskItem task)
    {
        if (!task.IsActive || task.DateSource is not (DateSource.Manual or DateSource.AutoFixed) || !task.ScheduledDate.HasValue)
        {
            return null;
        }

        var today = TodoDay.Today;
        var targetDay = new TodoDay(task.ScheduledDate.Value);

        var snoozedBlockers = task.InverseRelations
            .Where(r => r.Type == RelationType.Blocks)
            .Select(r => r.SourceTask)
            .Where(b => b is { IsActive: true }
                        && b.IsCurrentlySnoozed(today)
                        && new TodoDay(b.SnoozedUntilDate!.Value) > targetDay)
            .Cast<TaskItem>()
            .OrderByDescending(b => b.SnoozedUntilDate!.Value)
            .ToList();

        if (snoozedBlockers.Count == 0)
        {
            return null;
        }

        var first = snoozedBlockers[0];
        var tooltip = $"Срок под угрозой: блокер «{first.Title}» отложен до {first.SnoozedUntilDate!.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}";
        if (snoozedBlockers.Count > 1)
        {
            tooltip += $" и ещё {snoozedBlockers.Count - 1}";
        }

        return tooltip;
    }
}
