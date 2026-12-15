namespace FlowFocus.Core.Models;

/// <summary>
/// Состояние плана конкретного туду-дня (фиксация от авто-добора из бэклога).
/// </summary>
public class DayPlanState : IAuditEntity
{
    public int Id { get; set; }

    /// <summary>Дата туду-дня (без времени)</summary>
    public DateTime TodoDayDate { get; set; }

    /// <summary>Зафиксирован ли день от авто-добора из бэклога</summary>
    public bool IsFrozen { get; set; }

    public DateTime LastChangesOn { get; set; } = DateTime.UtcNow;
}
