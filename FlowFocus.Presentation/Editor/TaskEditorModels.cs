using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.Editor;

public enum TaskSaveConfirmationKind
{
    RemoveRecurringUnappliedEscalations,
    RemoveRedundantUnappliedEscalations,
    CompleteRetroactively
}

public sealed record TaskSaveConfirmation(
    TaskSaveConfirmationKind Kind,
    string Title,
    string Message,
    string ConfirmText,
    string CancelText,
    IReadOnlyList<string>? AffectedPriorityNames = null,
    DateTime? PastScheduledDate = null);

public sealed record TaskSaveAnalysis(
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<TaskSaveConfirmation> Confirmations)
{
    public bool IsValid => ValidationErrors.Count == 0;
    public bool RequiresConfirmation => Confirmations.Count > 0;
}

public sealed record TaskSaveConfirmations(
    bool RemoveRecurringUnappliedEscalations = false,
    bool RemoveRedundantUnappliedEscalations = false,
    bool CompleteRetroactively = false)
{
    public static TaskSaveConfirmations None { get; } = new();
}

public sealed record TaskSaveResult(
    bool Success,
    TaskItem? SavedTask = null,
    bool IsEdit = false,
    bool CompletedRetroactively = false,
    IReadOnlyList<string>? ValidationErrors = null,
    IReadOnlyList<string>? Warnings = null,
    string? ErrorMessage = null);
