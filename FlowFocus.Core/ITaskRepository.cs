using FlowFocus.Core.Models;

namespace FlowFocus.Core;

/// <summary>
/// Репозиторий задач с расширенными методами фильтрации
/// </summary>
public interface ITaskRepository : IRepository<TaskItem>
{
    /// <summary>Получить задачи на указанную дату</summary>
    List<TaskItem> GetTasksForDate(DateTime date);

    /// <summary>Получить задачи на сегодня</summary>
    List<TaskItem> GetTodayTasks();

    /// <summary>Получить задачи на завтра</summary>
    List<TaskItem> GetTomorrowTasks();

    /// <summary>Получить ненастроенные задачи</summary>
    List<TaskItem> GetNotConfiguredTasks();

    /// <summary>Получить количество ненастроенных задач</summary>
    int GetNotConfiguredCount();

    /// <summary>Получить просроченные задачи</summary>
    List<TaskItem> GetOverdueTasks();

    /// <summary>Получить задачи, которые разблокируются при выполнении указанной задачи</summary>
    List<TaskItem> GetTasksUnblockedBy(int taskId);

    /// <summary>Получить все задачи для автодополнения (без подзадач)</summary>
    List<TaskItem> GetTasksForAutocomplete();

    /// <summary>Пометить задачу как выполненную (с возможностью указать явную дату завершения)</summary>
    void CompleteTask(int taskId, DateTime? completedDate = null);

    /// <summary>Отменить пометку о выполнении (сделать незавершённой)</summary>
    void ReopenTask(int taskId);

    /// <summary>Пометить задачу как неактуальную</summary>
    void MarkIrrelevant(int taskId);

    /// <summary>Вернуть задачу из неактуальных в актуальные (для повтора отменяет пропуск)</summary>
    RestoreIrrelevantResult RestoreFromIrrelevant(int taskId, bool forceDeleteModifiedNext = false);

    /// <summary>Восстановить снимок состояния расписания и отсрочки задачи (для отмены действия)</summary>
    void RestoreTaskState(
        int taskId,
        Enums.TaskStatus status,
        DateTime? scheduledDate,
        Enums.DateSource dateSource,
        DateTime? snoozedUntilDate,
        bool isSnoozeActive,
        DateTime? completedDate);

    /// <summary>Восстановить даты повышений приоритета задачи (для отмены сдвига при отсрочке повторяющейся задачи)</summary>
    void RestoreTaskEscalations(
        int taskId,
        IReadOnlyList<(int EscalationId, DateTime EscalationDate, bool IsApplied)> escalations);

    /// <summary>Переключить статус выполнения подзадачи (Planned <-> Completed)</summary>
    void ToggleSubtaskStatus(int subtaskId);

    /// <summary>Пометить подзадачу как выполненную</summary>
    void CompleteSubtask(int subtaskId);

    /// <summary>Отменить выполнение подзадачи</summary>
    void ReopenSubtask(int subtaskId);

    /// <summary>Перевести подзадачу в неактуальный статус (вручную)</summary>
    void MarkSubtaskIrrelevant(int subtaskId);

    /// <summary>Вернуть подзадачу из неактуального статуса в план</summary>
    void RestoreSubtaskFromIrrelevant(int subtaskId);

    /// <summary>Переключить статус избранного подзадачи</summary>
    void ToggleSubtaskFavorite(int subtaskId);

    /// <summary>Получить интересную задачу для прокрастинации</summary>
    TaskItem? GetProcrastinationTask(List<int> excludeIds);

    /// <summary>Удалить запись о связи между задачами</summary>
    void DeleteRelation(int relationId);

    /// <summary>Применить повышение приоритета к задаче</summary>
    void ApplyPriorityEscalation(int taskId, int targetPriorityId, IEnumerable<int> appliedEscalationIds, bool saveChanges = true);

    /// <summary>Нормализовать источники дат у задач без даты</summary>
    void NormalizeTaskDateSources(bool saveChanges = true);

    /// <summary>Нормализовать связи между задачами и удалить самоблокировки</summary>
    void NormalizeTaskRelations(bool saveChanges = true);

    /// <summary>Обновить расписание и источник даты задачи</summary>
    void UpdateTaskSchedule(int taskId, DateTime? scheduledDate, Enums.DateSource? dateSource = null, bool saveChanges = true);

    /// <summary>Обновить статус задачи</summary>
    void UpdateTaskStatus(int taskId, FlowFocus.Core.Enums.TaskStatus status, bool saveChanges = true);

    /// <summary>Получить повторяющиеся задачи-кандидаты для обработки планировщиком</summary>
    List<TaskItem> GetRecurringCandidatesForPlanner();

    /// <summary>Получить все активные задачи (Planned, Blocked) с загруженными связями</summary>
    List<TaskItem> GetActiveTasks();

    /// <summary>Получить активные задачи с неприменёнными эскалациями до указанной даты включительно</summary>
    List<TaskItem> GetTasksWithPendingEscalations(DateTime upToDate);

    /// <summary>Получить все правила серийных связей (M:1, 1:M, M:M)</summary>
    List<RecurringRelationRule> GetRecurringRelationRules();

    /// <summary>Получить задачи для алгоритма распределения (активные + завершённые за окно дней)</summary>
    List<TaskItem> GetTasksForDistribution(DateTime fromDate, DateTime toDate);

    /// <summary>Постраничная SQL-выборка задач с фильтрацией и сортировкой</summary>
    TaskPageResult GetPagedTasks(TaskPageQuery query);

    /// <summary>Асинхронная загрузка всех задач с минимально необходимыми связями для аналитики дашборда</summary>
    Task<List<TaskItem>> GetAllForDashboardAsync(CancellationToken cancellationToken = default);

    /// <summary>Мутировать повторяющуюся задачу на месте (Scenario B)</summary>
    void MutateRecurringTaskInPlace(int taskId, DateTime assignedDate);

    /// <summary>Сохранить пакетные изменения в БД без уведомления UI</summary>
    void SaveChangesSilently();

    /// <summary>Сохранить пакетные изменения и уведомить UI 1 раз</summary>
    void SaveChangesAndNotify();
}