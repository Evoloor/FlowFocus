namespace FlowFocus.Core.Models;

public enum RestoreIrrelevantStatus
{
    Restored,
    NotFound,
    BlockedNextCompleted,
    RequiresConfirmationNextModified
}

/// <summary>
/// Результат возврата задачи из неактуальных с учётом правил отмены пропуска повтора.
/// </summary>
public sealed record RestoreIrrelevantResult(
    RestoreIrrelevantStatus Status,
    string? Message = null,
    int? ModifiedNextTaskId = null,
    string? ModifiedNextTaskTitle = null);
