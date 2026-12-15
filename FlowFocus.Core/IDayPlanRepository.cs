namespace FlowFocus.Core;

/// <summary>
/// Репозиторий состояния плана туду-дня (фиксация дня от авто-добора).
/// </summary>
public interface IDayPlanRepository
{
    /// <summary>Проверить, зафиксирован ли указанный туду-день</summary>
    bool IsDayFrozen(TodoDay day);

    /// <summary>Установить или снять фиксацию указанного туду-дня</summary>
    void SetDayFrozen(TodoDay day, bool isFrozen);
}
