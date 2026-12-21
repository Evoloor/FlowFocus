using System.Globalization;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.State;

public enum TaskDurationDisplayKind
{
    None,
    OwnTime,
    SubtaskSum,
    SubtaskProgress,
    SubtaskSkipped
}

public sealed record TaskDurationDisplayInfo(
    TaskDurationDisplayKind Kind,
    string Text,
    string Tooltip,
    bool IsSubtaskMode);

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

    public static TaskDurationDisplayInfo ResolveDurationDisplayInfo(TaskItem task)
    {
        if (!task.UsesSubtaskTimeMode)
        {
            if (task.EstimatedMinutes is > 0)
            {
                var mins = task.EstimatedMinutes.Value;
                return new TaskDurationDisplayInfo(
                    TaskDurationDisplayKind.OwnTime,
                    DurationFormatHelper.FormatMinutes(mins),
                    $"Оценка времени: {mins} мин",
                    IsSubtaskMode: false);
            }

            return new TaskDurationDisplayInfo(TaskDurationDisplayKind.None, string.Empty, string.Empty, IsSubtaskMode: false);
        }

        var total = task.SubtaskTimeTotalMinutes;
        var remaining = task.RemainingSubtaskMinutes;
        var completed = task.Subtasks
            .Where(s => s.Status == TaskStatus.Completed)
            .Sum(s => s.EstimatedMinutes ?? 0);
        var full = task.FullSubtaskTimeTotalMinutes;

        if (total == 0 && full > 0)
        {
            var skippedText = DurationFormatHelper.FormatMinutes(full);
            return new TaskDurationDisplayInfo(
                TaskDurationDisplayKind.SubtaskSkipped,
                "0 мин",
                $"Сумма времени подзадач: 0 мин (пропущено: {skippedText}). Собственное время задачи не учитывается",
                IsSubtaskMode: true);
        }

        var totalText = DurationFormatHelper.FormatMinutes(total);
        if (completed > 0)
        {
            var remainingText = DurationFormatHelper.FormatMinutes(remaining);
            var completedText = DurationFormatHelper.FormatMinutes(completed);
            return new TaskDurationDisplayInfo(
                TaskDurationDisplayKind.SubtaskProgress,
                $"{remainingText} из {totalText}",
                $"Сумма времени подзадач: осталось {remainingText} из {totalText} (выполнено: {completedText}). Собственное время задачи не учитывается",
                IsSubtaskMode: true);
        }

        return new TaskDurationDisplayInfo(
            TaskDurationDisplayKind.SubtaskSum,
            totalText,
            $"Сумма времени подзадач: {totalText} ({total} мин). Собственное время задачи не учитывается",
            IsSubtaskMode: true);
    }
}
