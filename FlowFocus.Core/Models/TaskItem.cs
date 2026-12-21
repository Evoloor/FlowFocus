using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using FlowFocus.Core.Enums;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Models;

/// <summary>
/// Основная модель задачи (верхнеуровневый рабочий элемент).
/// Не может быть подзадачей — для этого используется <see cref="SubtaskItem"/>.
/// </summary>
public class TaskItem : WorkItemBase
{
    // === Приоритет ===
    /// <summary>ID приоритета, установленного пользователем (null = не установлен)</summary>
    public int? PriorityId { get; set; }

    /// <summary>Базовый приоритет задачи/серии (без учёта повышений и каскада блокеров)</summary>
    public int? BasePriorityId { get; set; }

    /// <summary>Связанный приоритет</summary>
    [ForeignKey(nameof(PriorityId))]
    public PriorityLevel? Priority { get; init; }

    // === Даты ===
    /// <summary>Дата планирования задачи</summary>
    public DateTime? ScheduledDate { get; set; }

    /// <summary>Определяет, кем и как была назначена дата <see cref="ScheduledDate"/>.</summary>
    public DateSource DateSource { get; set; } = DateSource.AutoFlexible;

    /// <summary>Целевой туду-день, до которого задача отложена</summary>
    public DateTime? SnoozedUntilDate { get; set; }

    /// <summary>Активна ли отсрочка в данный момент (при снятии сохраняет дату для отмены)</summary>
    public bool IsSnoozeActive { get; set; }

    /// <summary>Дата перевода задачи в статус «Неактуальна»</summary>
    public DateTime? IrrelevantDate { get; set; }

    // === Повторение ===
    /// <summary>Включено ли повторение</summary>
    public bool IsRecurring { get; set; }

    private RecurrenceType _recurrenceType = RecurrenceType.None;

    /// <summary>Тип повторения</summary>
    public RecurrenceType RecurrenceType
    {
        get => _recurrenceType;
        set
        {
            switch ((int)value)
            {
                case 1: // Legacy Daily or EveryN
                    _recurrenceType = RecurrenceType.EveryN;
                    break;
                case 2: // Legacy EveryNDays
                    _recurrenceType = RecurrenceType.EveryN;
                    RecurrenceUnit = RecurrenceUnit.Days;
                    RecurrenceInterval ??= 1;
                    break;
                case 4: // Legacy Monthly
                    _recurrenceType = RecurrenceType.EveryN;
                    RecurrenceUnit = RecurrenceUnit.Months;
                    RecurrenceInterval ??= 1;
                    break;
                case 5: // Legacy Yearly
                    _recurrenceType = RecurrenceType.EveryN;
                    RecurrenceUnit = RecurrenceUnit.Years;
                    RecurrenceInterval ??= 1;
                    break;
                default:
                    _recurrenceType = value;
                    break;
            }
        }
    }

    /// <summary>Единица измерения интервала повторения</summary>
    public RecurrenceUnit RecurrenceUnit { get; set; } = RecurrenceUnit.Days;

    private int? _recurrenceInterval;

    /// <summary>Интервал повторения (для EveryN)</summary>
    public int? RecurrenceInterval
    {
        get => _recurrenceType == RecurrenceType.EveryN && (_recurrenceInterval == null || _recurrenceInterval <= 0)
            ? 1
            : _recurrenceInterval;
        set => _recurrenceInterval = value;
    }

    /// <summary>Дни недели для повторения (битовая маска: 1=Пн, 2=Вт, 4=Ср, 8=Чт, 16=Пт, 32=Сб, 64=Вс)</summary>
    public int? RecurrenceWeekDays { get; set; }

    /// <summary>Месяц года (1–12) для ежегодного календарного повторения (DayOfYear)</summary>
    public int? RecurrenceMonth { get; set; }

    /// <summary>День месяца (1–31) для ежегодного календарного повторения (DayOfYear)</summary>
    public int? RecurrenceDay { get; set; }

    /// <summary>ID родительской повторяющейся задачи</summary>
    public int? RecurrenceSourceId { get; set; }

    /// <summary>
    /// Сбрасывает параметры повторения задачи и отвязывает её от серии.
    /// Если источник даты был AutoFixed (унаследован от повторения) или дата не назначена,
    /// переводит источник в AutoFlexible (если дата не была задана вручную как Manual).
    /// </summary>
    public void ResetRecurrence()
    {
        IsRecurring = false;
        RecurrenceSourceId = null;
        RecurrenceType = RecurrenceType.None;
        RecurrenceInterval = null;
        RecurrenceWeekDays = null;
        RecurrenceMonth = null;
        RecurrenceDay = null;

        if (DateSource == DateSource.AutoFixed || (ScheduledDate == null && DateSource != DateSource.Manual))
        {
            DateSource = DateSource.AutoFlexible;
        }
    }

    // === Связи ===
    /// <summary>Подзадачи</summary>
    public List<SubtaskItem> Subtasks { get; set; } = [];

    /// <summary>Теги задачи</summary>
    public List<TaskTag> Tags { get; set; } = [];

    /// <summary>Внешние условия задачи</summary>
    public List<TaskCondition> Conditions { get; set; } = [];

    /// <summary>Связи с другими задачами</summary>
    public List<TaskRelation> Relations { get; set; } = [];

    /// <summary>Обратные связи (задачи, которые ссылаются на эту)</summary>
    public List<TaskRelation> InverseRelations { get; set; } = [];

    /// <summary>Правила повышения приоритета</summary>
    public List<PriorityEscalation> PriorityEscalations { get; set; } = [];

    // === Вычисляемые свойства ===
    [NotMapped]
    public bool IsBlocked =>
        // Учёт через обратные связи (активные блокеры) или неудовлетворённые внешние условия
        InverseRelations.Any(r => r.Type == RelationType.Blocks &&
                                   r.SourceTask is { IsActive: true })
        || Conditions.Any(c => c.IsBlocking);

    /// <summary>
    /// Режим расчёта времени по сумме подзадач (активен, если хотя бы у одной актуальной
    /// или автоматически неактуализированной при завершении родителя подзадачи задано время &gt; 0).
    /// </summary>
    [NotMapped]
    public bool UsesSubtaskTimeMode =>
        Subtasks.Any(s => s.EstimatedMinutes is > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant));

    /// <summary>
    /// Суммарное время невыполненных актуальных подзадач (в минутах).
    /// </summary>
    [NotMapped]
    public int RemainingSubtaskMinutes =>
        Subtasks.Where(s => s.Status is not TaskStatus.Completed and not TaskStatus.Irrelevant)
            .Sum(s => s.EstimatedMinutes ?? 0);

    /// <summary>
    /// Общее время актуальных (не переведённых в «Неактуальна») подзадач (в минутах).
    /// </summary>
    [NotMapped]
    public int SubtaskTimeTotalMinutes =>
        Subtasks.Where(s => s.Status != TaskStatus.Irrelevant)
            .Sum(s => s.EstimatedMinutes ?? 0);

    /// <summary>
    /// Полное время подзадач с учётом автоматически неактуализированных (в минутах).
    /// </summary>
    [NotMapped]
    public int FullSubtaskTimeTotalMinutes =>
        Subtasks.Where(s => s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant)
            .Sum(s => s.EstimatedMinutes ?? 0);

    /// <summary>
    /// Эффективное полное время задачи (для фильтров, сортировки и гистограмм):
    /// в режиме подзадач — сумма актуальных подзадач, иначе — собственное время задачи.
    /// </summary>
    [NotMapped]
    public int EffectiveEstimatedMinutes =>
        UsesSubtaskTimeMode ? SubtaskTimeTotalMinutes : (EstimatedMinutes ?? 0);

    /// <summary>
    /// Эффективное оставшееся время (для планировщика и дневного бюджета):
    /// в режиме подзадач — только невыполненные актуальные подзадачи, иначе — собственное время задачи.
    /// </summary>
    [NotMapped]
    public int TotalEstimatedMinutes =>
        UsesSubtaskTimeMode ? RemainingSubtaskMinutes : (EstimatedMinutes ?? 0);

    /// <summary>
    /// Суммарная сложность (включая подзадачи)
    /// </summary>
    [NotMapped]
    public int TotalComplexity => (Complexity ?? 0) + Subtasks.Sum(s => s.Complexity ?? 0);

    /// <summary>Проверяет, активна ли отсрочка задачи относительно указанного туду-дня.</summary>
    public bool IsCurrentlySnoozed(TodoDay today) =>
        IsSnoozeActive && SnoozedUntilDate.HasValue && new TodoDay(SnoozedUntilDate.Value) > today;

    /// <summary>Активна ли отсрочка задачи относительно текущего туду-дня.</summary>
    [NotMapped]
    public bool IsSnoozedToday => IsCurrentlySnoozed(TodoDay.Today);

    /// <summary>
    /// Конструктор по умолчанию
    /// </summary>
    public TaskItem() { }

    /// <summary>
    /// Конструктор копирования
    /// </summary>
    public TaskItem(TaskItem source)
    {
        Id = source.Id;
        LastChangesOn = source.LastChangesOn;
        Title = source.Title;
        Description = source.Description;
        HideUnderSpoiler = source.HideUnderSpoiler;
        Status = source.Status;
        IsFavorite = source.IsFavorite;
        PriorityId = source.PriorityId;
        BasePriorityId = source.BasePriorityId;
        Interest = source.Interest;
        Complexity = source.Complexity;
        EstimatedMinutes = source.EstimatedMinutes;
        ScheduledDate = source.ScheduledDate;
        DateSource = source.DateSource;
        SnoozedUntilDate = source.SnoozedUntilDate;
        IsSnoozeActive = source.IsSnoozeActive;
        IrrelevantDate = source.IrrelevantDate;
        CompletedDate = source.CompletedDate;
        CreatedDate = source.CreatedDate;
        IsRecurring = source.IsRecurring;
        RecurrenceType = source.RecurrenceType;
        RecurrenceUnit = source.RecurrenceUnit;
        RecurrenceInterval = source.RecurrenceInterval;
        RecurrenceWeekDays = source.RecurrenceWeekDays;
        RecurrenceMonth = source.RecurrenceMonth;
        RecurrenceDay = source.RecurrenceDay;
        RecurrenceSourceId = source.RecurrenceSourceId;
    }
}
