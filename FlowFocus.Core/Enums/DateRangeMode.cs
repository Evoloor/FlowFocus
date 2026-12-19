namespace FlowFocus.Core.Enums;

/// <summary>
/// Варианты временного отрезка для фильтрации дашборда
/// </summary>
public enum DateRangeMode
{
    /// <summary>
    /// За всё время (по умолчанию)
    /// </summary>
    AllTime,

    /// <summary>
    /// Недавние: задачи за последние 14 дней
    /// </summary>
    Recent,

    /// <summary>
    /// Показательные: задачи за последние 3 месяца (90 дней)
    /// </summary>
    Representative
}
