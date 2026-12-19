using FlowFocus.Core.Models;

namespace FlowFocus.Core;

/// <summary>
/// Сервис алгоритмического планирования
/// </summary>
public interface IPlannerService
{
    /// <summary>Пересчитать приоритеты на основе таблиц повышения и вернуть сработавшие повышения</summary>
    IReadOnlyList<AppliedPriorityEscalation> ActualizePriorities();

    /// <summary>Нормализовать приоритеты блокеров</summary>
    void NormalizeBlockerPriorities();

    /// <summary>Распределить задачи по дням</summary>
    void DistributeTasks(UserSettings settings);

    /// <summary>Полный пересчёт: актуализация приоритетов + распределение (сохраняет фиксацию дня)</summary>
    void RecalculateAll(UserSettings settings);

    /// <summary>Полный пересчёт с возможностью сброса фиксации текущего дня</summary>
    void RecalculateAll(UserSettings settings, bool clearDayFreeze);

    /// <summary>Проверить и обновить статусы заблокированных задач</summary>
    void UpdateBlockedStatuses();

    /// <summary>Проверить, зафиксирован ли указанный туду-день</summary>
    bool IsDayFrozen(TodoDay day);

    /// <summary>Установить или снять фиксацию туду-дня</summary>
    void SetDayFrozen(TodoDay day, bool isFrozen, UserSettings? settings = null);

    /// <summary>Найти зависимые цели с фиксированной или ручной датой, срок которых раньше даты отсрочки блокера</summary>
    IReadOnlyList<TaskItem> GetBlockerSnoozeConflicts(int blockerTaskId, DateTime snoozeUntilDate);

    /// <summary>Отложить задачу до указанного туду-дня (с необязательной каскадной отсрочкой заблокированных целей)</summary>
    void SnoozeTask(int taskId, DateTime snoozeUntilDate, bool cascadeBlockedTargets = false, UserSettings? settings = null);

    /// <summary>Досрочно снять активную отсрочку задачи и вернуть её в обычное планирование</summary>
    void UnsnoozeTask(int taskId, UserSettings? settings = null);

    /// <summary>Перенести задачу на конкретную дату с ручной фиксацией (DateSource.Manual)</summary>
    void MoveTaskToDate(int taskId, DateTime targetDate, UserSettings? settings = null);

    /// <summary>Перенести задачу на конкретную дату с необязательной каскадной отсрочкой заблокированных целей</summary>
    void MoveTaskToDate(int taskId, DateTime targetDate, bool cascadeBlockedTargets, UserSettings? settings = null);
}