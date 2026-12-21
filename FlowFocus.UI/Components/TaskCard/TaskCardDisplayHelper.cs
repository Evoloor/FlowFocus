using System.Globalization;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.State;
using FlowFocus.UI.Components.Primitives;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.UI.Components.TaskCard;

/// <summary>
/// Вычисляемая модель отображения и форматирования для карточки задачи.
/// </summary>
public sealed record TaskCardViewState(
    TodoDay Today,
    bool IsBlocked,
    bool IsCompleted,
    bool IsNotConfigured,
    bool IsIrrelevant,
    bool IsOverdue,
    TaskDateDisplayInfo DateInfo,
    TaskRelationsSummary Relations,
    string RecurrenceText,
    string PriorityColor,
    List<PriorityEscalation> PendingEscalations,
    int CompletedSubtasksCount,
    int TotalSubtasksCount,
    int RemainingSubtaskMinutes,
    bool HasFavoriteOpenSubtask,
    int SubtaskProgressPct,
    string? BlockingReason,
    bool IsSnoozed,
    string? SnoozedUntilText,
    string? AtRiskTooltip,
    TaskDurationDisplayInfo DurationInfo);

internal static class TaskCardDisplayHelper
{
    public static TaskCardViewState BuildViewState(
        TaskItem task,
        TodoDay? referenceDay,
        bool isOptimisticCompleted,
        bool hideTaskTitlesDefault)
    {
        var today = referenceDay ?? TodoDay.Today;
        var isBlocked = task.Status == TaskStatus.Blocked || (task.Status == TaskStatus.Planned && task.IsBlocked);
        var isCompleted = task.Status == TaskStatus.Completed || isOptimisticCompleted;
        var isNotConfigured = task.Status == TaskStatus.NotConfigured;
        var isIrrelevant = task.Status == TaskStatus.Irrelevant;
        var isSnoozed = !isCompleted && !isIrrelevant && task.IsCurrentlySnoozed(today);
        var snoozedUntilText = isSnoozed
            ? $"Отложено до {task.SnoozedUntilDate!.Value.ToString("dd.MM", CultureInfo.InvariantCulture)}"
            : null;
        var atRiskTooltip = TaskCardPresenter.GetSnoozedBlockerAtRiskTooltip(task);
        var isOverdue = !isCompleted && !isIrrelevant && !isSnoozed && today.IsOverdue(task.ScheduledDate);
        var dateInfo = TaskCardPresenter.ResolveDateDisplayInfo(task);
        var relations = TaskCardPresenter.BuildRelationsSummary(task);
        var recurrenceText = RecurrenceFormatHelper.GetRecurrenceText(task);
        var priorityColor = task.Priority?.Color ?? "var(--ff-rim-side)";
        List<PriorityEscalation> pendingEscalations = [.. task.PriorityEscalations
            .Where(e => !e.IsApplied)
            .OrderBy(e => e.EscalationDate)];

        var relevantSubtasks = relations.OrderedSubtasks.Where(s => s.Status != TaskStatus.Irrelevant).ToList();
        var completedSubtasksCount = relevantSubtasks.Count(s => s.Status == TaskStatus.Completed);
        var totalSubtasksCount = relevantSubtasks.Count;
        var remainingSubtaskMinutes = relevantSubtasks
            .Where(s => s.Status != TaskStatus.Completed)
            .Sum(s => s.EstimatedMinutes ?? 0);
        var hasFavoriteOpenSubtask = relevantSubtasks
            .Any(s => s.Status != TaskStatus.Completed && s.IsFavorite);
        var subtaskProgressPct = totalSubtasksCount > 0
            ? (int)Math.Round(completedSubtasksCount * 100.0 / totalSubtasksCount)
            : 0;

        var blockingReason = ResolveBlockingReason(task, isBlocked, relations, hideTaskTitlesDefault);
        var durationInfo = TaskCardPresenter.ResolveDurationDisplayInfo(task);

        return new TaskCardViewState(
            today,
            isBlocked,
            isCompleted,
            isNotConfigured,
            isIrrelevant,
            isOverdue,
            dateInfo,
            relations,
            recurrenceText,
            priorityColor,
            pendingEscalations,
            completedSubtasksCount,
            totalSubtasksCount,
            remainingSubtaskMinutes,
            hasFavoriteOpenSubtask,
            subtaskProgressPct,
            blockingReason,
            isSnoozed,
            snoozedUntilText,
            atRiskTooltip,
            durationInfo);
    }

    public static string? ResolveBlockingReason(
        TaskItem task,
        bool isBlocked,
        TaskRelationsSummary relations,
        bool hideTaskTitlesDefault)
    {
        if (!isBlocked) return null;

        var blockingCond = task.Conditions.FirstOrDefault(c => c.IsBlocking);
        if (blockingCond is not null)
        {
            var prefix = blockingCond.RequireActive ? "" : "НЕ: ";
            var state = blockingCond.Condition?.IsActive == true ? "вкл." : "выкл.";
            return $"Заблокирована · «{prefix}{blockingCond.Condition?.Name ?? "Условие"}» ({state})";
        }

        var activeBlocker = relations.BlockedByTasks.FirstOrDefault(t => t.IsActive);
        if (activeBlocker is not null)
        {
            var title = hideTaskTitlesDefault && activeBlocker.HideUnderSpoiler
                ? PrivacyHelper.MaskText(activeBlocker.Title)
                : activeBlocker.Title;
            return $"Заблокирована · «{title}»";
        }

        return "Заблокирована";
    }

    public static string BuildConditionsTooltip(IReadOnlyCollection<TaskCondition> conditions) =>
        string.Join("\n", conditions.Select(tc =>
        {
            var name = tc.Condition?.Name ?? "Условие";
            var prefix = tc.RequireActive ? "" : "НЕ: ";
            var state = tc.Condition?.IsActive == true ? "вкл." : "выкл.";
            var role = tc.IsBlocking ? "блокирует" : "ок";
            return $"• {prefix}{name}: {state} ({role})";
        }));

    public static string BuildEscalationsTooltip(IReadOnlyCollection<PriorityEscalation> escalations) =>
        string.Join("\n", escalations.Select(e =>
            $"• ↑ {e.TargetPriority?.Name ?? "Выше"} с {e.EscalationDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}{(e.IsRecurring ? " (ежегодно)" : "")}"));

    public static string? BuildSubtaskTooltip(SubtaskItem sub)
    {
        List<string> parts = [];
        if (sub.EstimatedMinutes.HasValue) parts.Add($"Время: {DurationFormatHelper.FormatMinutes(sub.EstimatedMinutes.Value)}");
        if (sub.Complexity.HasValue) parts.Add($"Сложность: {sub.Complexity}");
        if (sub.Interest.HasValue) parts.Add($"Интерес: {sub.Interest}/10");
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    public static string FormatRelativeDate(TodoDay today, DateTime date, bool isCompleted)
    {
        if (isCompleted)
        {
            return date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        }

        if (today.IsSameDay(date)) return "Сегодня";
        if (today.IsTomorrow(date)) return "Завтра";
        if (today.Yesterday == new TodoDay(date)) return "Вчера";
        return date.ToString("dd.MM", CultureInfo.InvariantCulture);
    }

    public static FfIconName ResolveDateIcon(bool isCompleted, TaskDateDisplayKind kind) =>
        isCompleted
            ? FfIconName.Check
            : kind switch
            {
                TaskDateDisplayKind.Manual => FfIconName.Pin,
                TaskDateDisplayKind.AutoFlexible => FfIconName.CalendarSync,
                TaskDateDisplayKind.RecurringAutoFixed => FfIconName.Repeat,
                TaskDateDisplayKind.BlockerPulledAutoFixed => FfIconName.Link2,
                _ => FfIconName.AlertTriangle
            };

    public static string BuildCardClass(bool isBlocked, bool isCompleted, bool isNotConfigured, bool isIrrelevant)
    {
        if (isBlocked) return "ff-task-card ff-task-card--blocked";
        if (isNotConfigured) return "ff-task-card ff-task-card--not-configured";
        if (isCompleted) return "ff-task-card ff-task-card--completed";
        if (isIrrelevant) return "ff-task-card ff-task-card--irrelevant";
        return "ff-task-card";
    }

    public static string BuildRowClass(bool isBlocked, bool isCompleted, bool isNotConfigured, bool isIrrelevant)
    {
        if (isBlocked) return "ff-task-row ff-task-row--blocked";
        if (isNotConfigured) return "ff-task-row ff-task-row--not-configured";
        if (isCompleted) return "ff-task-row ff-task-row--completed";
        if (isIrrelevant) return "ff-task-row ff-task-row--irrelevant";
        return "ff-task-row";
    }

    public static DateTime? ResolveSwipeSnoozeDate(
        TaskItem task,
        bool isCompleted,
        bool isIrrelevant,
        bool isNotConfigured,
        double dx,
        double dy)
    {
        if (isCompleted || isIrrelevant || isNotConfigured || task.IsSnoozedToday) return null;
        if (dx >= -60 || Math.Abs(dx) <= Math.Abs(dy) * 1.5 || !task.ScheduledDate.HasValue) return null;

        var today = TodoDay.Today;
        if (new TodoDay(task.ScheduledDate.Value) <= today)
        {
            return today.Tomorrow.ToDateTime();
        }

        return today.IsTomorrow(task.ScheduledDate)
            ? today.AddDays(2).ToDateTime()
            : null;
    }
}
