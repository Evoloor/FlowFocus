using FlowFocus.Core.Enums;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Models;

/// <summary>
/// Базовый пресет фильтрации списка задач (для страниц Сегодня, Завтра, Ненастроенные и т.д.).
/// </summary>
public enum TaskListPreset
{
    None,
    Today,
    Tomorrow,
    NotConfigured,
    Overdue
}

/// <summary>
/// Параметры серверной/SQL-фильтрации, сортировки и пагинации списка задач.
/// </summary>
public sealed class TaskPageQuery
{
    public TaskListPreset Preset { get; init; } = TaskListPreset.None;
    public bool ShowInactive { get; init; }
    public string? SearchQuery { get; init; }
    public DateTime? DateStart { get; init; }
    public DateTime? DateEnd { get; init; }
    public IReadOnlyCollection<TaskStatus>? Statuses { get; init; }
    public DurationFilter DurationFilter { get; init; } = DurationFilter.All;
    public IReadOnlyCollection<int>? TagIds { get; init; }
    public bool IncludeUntagged { get; init; }
    public IReadOnlyCollection<int>? ConditionIds { get; init; }
    public bool IncludeUnconditioned { get; init; }
    public DateTypeFilter DateTypeFilter { get; init; } = DateTypeFilter.All;
    public bool OnlyFavorites { get; init; }
    public SnoozeFilter SnoozeFilter { get; init; } = SnoozeFilter.All;
    public SortType SortType { get; init; } = SortType.Relevance;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
}

/// <summary>
/// Результат постраничной выборки задач из БД.
/// </summary>
public sealed record TaskPageResult(List<TaskItem> Items, int TotalCount);
