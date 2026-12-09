namespace FlowFocus.Core.Enums;

/// <summary>
/// Тип повторения задачи
/// </summary>
public enum RecurrenceType
{
    /// <summary>Без повторения</summary>
    None = 0,
    /// <summary>Периодически каждые N (дней/месяцев/лет)</summary>
    EveryN = 1,
    /// <summary>По дням недели</summary>
    WeekDays = 3,
    /// <summary>Ежегодно по фиксированной календарной дате (день и месяц года)</summary>
    DayOfYear = 6
}

public static class RecurrenceTypeExtensions
{
    /// <summary>
    /// Признак календарно-привязанного повтора (дата привязана к календарю, а не к прошлому выполнению).
    /// </summary>
    public static bool IsCalendarAnchored(this RecurrenceType recurrenceType) =>
        recurrenceType is RecurrenceType.DayOfYear or RecurrenceType.WeekDays;
}