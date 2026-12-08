using System.ComponentModel.DataAnnotations.Schema;

namespace FlowFocus.Core.Models;

/// <summary>
/// Связь задачи с внешним условием
/// </summary>
public class TaskCondition
{
    public int Id { get; init; }

    public int TaskId { get; init; }
    [ForeignKey(nameof(TaskId))]
    public TaskItem Task { get; init; } = null!;

    public int ConditionId { get; init; }
    [ForeignKey(nameof(ConditionId))]
    public ExternalCondition Condition { get; init; } = null!;

    /// <summary>
    /// Требуемое состояние условия для доступности задачи:
    /// true (по умолчанию) — условие должно быть включено;
    /// false — условие должно быть выключено (инвертированное условие «НЕ»).
    /// </summary>
    public bool RequireActive { get; set; } = true;

    /// <summary>Выполнено ли требование условия для этой задачи</summary>
    [NotMapped]
    public bool IsSatisfied => Condition != null && Condition.IsActive == RequireActive;

    /// <summary>Блокирует ли это условие задачу в текущем состоянии</summary>
    [NotMapped]
    public bool IsBlocking => Condition != null && Condition.IsActive != RequireActive;
}
