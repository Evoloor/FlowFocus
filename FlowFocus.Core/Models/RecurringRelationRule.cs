using System.ComponentModel.DataAnnotations.Schema;
using FlowFocus.Core.Enums;

namespace FlowFocus.Core.Models;

/// <summary>
/// Правило серийной связи (1:M, M:1, M:M), сохраняющееся между экземплярами повторяющихся задач
/// </summary>
public class RecurringRelationRule : IAuditEntity
{
    public int Id { get; set; }
    public DateTime LastChangesOn { get; set; }

    /// <summary>Тип связи</summary>
    public RelationType Type { get; set; }

    /// <summary>Область действия связи</summary>
    public RelationScope Scope { get; set; }

    /// <summary>Идентификатор серии-источника (если источник — повторяющаяся задача)</summary>
    public int? SourceSeriesId { get; set; }

    /// <summary>ID фиксированной задачи-источника (для TargetSeries 1:M)</summary>
    public int? SourceTaskId { get; set; }

    [ForeignKey(nameof(SourceTaskId))]
    public TaskItem? SourceTask { get; init; }

    /// <summary>Идентификатор серии-цели (если цель — повторяющаяся задача)</summary>
    public int? TargetSeriesId { get; set; }

    /// <summary>ID фиксированной задачи-цели (для SourceSeries M:1)</summary>
    public int? TargetTaskId { get; set; }

    [ForeignKey(nameof(TargetTaskId))]
    public TaskItem? TargetTask { get; init; }

    /// <summary>ID последнего экземпляра серии-источника, связанного в текущем цикле M:M</summary>
    public int? LastLinkedSourceTaskId { get; set; }

    /// <summary>ID последнего экземпляра серии-цели, связанного в текущем цикле M:M</summary>
    public int? LastLinkedTargetTaskId { get; set; }
}
