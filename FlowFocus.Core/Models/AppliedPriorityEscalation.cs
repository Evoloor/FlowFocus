namespace FlowFocus.Core.Models;

/// <summary>
/// Информация о сработавшем запланированном повышении приоритета задачи.
/// </summary>
public sealed record AppliedPriorityEscalation(
    int TaskId,
    string TaskTitle,
    int TargetPriorityId,
    string? TargetPriorityName);
