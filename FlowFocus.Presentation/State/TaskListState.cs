using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Models;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.State;

/// <summary>
/// Состояние, фильтрация, сортировка, пагинация и автообновление списка задач.
/// </summary>
public sealed class TaskListState : IDisposable
{
    private static readonly HashSet<TaskStatus?> DefaultSelectedStatuses =
        [TaskStatus.Planned, TaskStatus.NotConfigured, TaskStatus.Blocked];

    private static readonly TaskStatus?[] AllStatuses =
        [TaskStatus.Planned, TaskStatus.Blocked, TaskStatus.NotConfigured, TaskStatus.Completed, TaskStatus.Irrelevant];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly INotificationService _notificationService;
    private readonly object _syncRoot = new();

    private bool _initialized;
    private bool _disposed;
    private bool _pendingCustomRefresh;
    private TaskListFilter? _defaultFilter;
    private Func<List<TaskItem>>? _customTaskSource;
    private bool _showFilters = true;
    private bool _showPagination = true;

    public TaskListState(
        IServiceScopeFactory scopeFactory,
        INotificationService notificationService)
    {
        _scopeFactory = scopeFactory;
        _notificationService = notificationService;
        _notificationService.OnTasksChanged += OnTasksChanged;
    }

    public event Action? StateChanged;

    public IReadOnlyList<TaskItem> DisplayedTasks { get; private set; } = [];
    public IReadOnlyList<TaskItem> DailyBudgetTasks { get; private set; } = [];
    public int TotalCount { get; private set; }
    public IReadOnlyList<Tag> AvailableTags { get; private set; } = [];
    public IReadOnlyList<ExternalCondition> AvailableConditions { get; private set; } = [];

    public string SearchQuery { get; private set; } = string.Empty;
    public SortType SortType { get; private set; } = SortType.Relevance;
    public DisplayMode DisplayMode { get; private set; } = DisplayMode.Grid;
    public DateRangeFilter? DateRange { get; private set; }
    public IReadOnlyCollection<TaskStatus?> SelectedStatuses { get; private set; } =
        [TaskStatus.Planned, TaskStatus.NotConfigured, TaskStatus.Blocked];
    public DurationFilter DurationFilter { get; private set; } = DurationFilter.All;
    public IReadOnlyCollection<int?> SelectedTagIds { get; private set; } = [];
    public IReadOnlyCollection<int?> SelectedConditionIds { get; private set; } = [];
    public DateTypeFilter DateTypeFilter { get; private set; } = DateTypeFilter.Flexible;
    public bool OnlyFavorites { get; private set; }
    public bool ShowInactive { get; private set; }
    public SnoozeFilter SnoozeFilter { get; private set; } = SnoozeFilter.All;

    public int CurrentPage { get; private set; } = 1;
    public int PageSize { get; private set; } = 25;

    public int TotalPages => PageSize > 0 ? Math.Max(1, (int)Math.Ceiling((double)TotalCount / PageSize)) : 1;

    public bool HasActiveFilters =>
        !string.IsNullOrEmpty(SearchQuery) ||
        DateRange != null ||
        (_showFilters && !SelectedStatuses.ToHashSet().SetEquals(DefaultSelectedStatuses)) ||
        DurationFilter != DurationFilter.All ||
        SelectedTagIds.Count > 0 ||
        SelectedConditionIds.Count > 0 ||
        (_showFilters && DateTypeFilter != DateTypeFilter.Flexible) ||
        OnlyFavorites ||
        ShowInactive ||
        SnoozeFilter != SnoozeFilter.All;

    public bool AreAllTagsSelected => SelectedTagIds.Count >= AvailableTags.Count + 1;
    public bool AreAllConditionsSelected => SelectedConditionIds.Count >= AvailableConditions.Count + 1;

    public void Configure(
        TaskListFilter? defaultFilter,
        Func<List<TaskItem>>? customTaskSource,
        bool showFilters,
        bool showPagination)
    {
        if (!_initialized)
        {
            _defaultFilter = defaultFilter;
            _customTaskSource = customTaskSource;
            _showFilters = showFilters;
            _showPagination = showPagination;
            _initialized = true;
            Refresh();
            return;
        }

        if (defaultFilter?.Type == _defaultFilter?.Type &&
            AreCustomSourcesEqual(customTaskSource, _customTaskSource) &&
            showFilters == _showFilters &&
            showPagination == _showPagination)
        {
            return;
        }

        _defaultFilter = defaultFilter;
        _customTaskSource = customTaskSource;
        _showFilters = showFilters;
        _showPagination = showPagination;
        CurrentPage = 1;
        Refresh();
    }

    public void Refresh()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        if (_customTaskSource != null)
        {
            var sourceTasks = _customTaskSource();
            IReadOnlyList<Tag> availableTags = AvailableTags;
            IReadOnlyList<ExternalCondition> availableConditions = AvailableConditions;
            if (_showFilters)
            {
                availableTags = TaskFilterEvaluator.GetSortedAvailableTags(sourceTasks);
                availableConditions = TaskFilterEvaluator.GetSortedAvailableConditions(sourceTasks);
            }

            var tasks = TaskFilterEvaluator.ApplyDefaultFilter(sourceTasks, _defaultFilter, ShowInactive);
            var activeStatuses = _showFilters ? SelectedStatuses : null;
            var activeDateType = _showFilters ? DateTypeFilter : DateTypeFilter.All;
            tasks = TaskFilterEvaluator.ApplySearchAndFilters(
                tasks,
                SearchQuery,
                DateRange,
                activeStatuses,
                DurationFilter,
                SelectedTagIds,
                activeDateType,
                SelectedConditionIds,
                OnlyFavorites,
                SnoozeFilter);
            var allFiltered = TaskFilterEvaluator.ApplySort(tasks, SortType).ToList();
            var customBudgetTasks = ResolveDailyBudgetTasks(sourceTasks);

            lock (_syncRoot)
            {
                if (_disposed) return;

                _pendingCustomRefresh = false;
                if (_showFilters)
                {
                    AvailableTags = availableTags;
                    AvailableConditions = availableConditions;
                }

                TotalCount = allFiltered.Count;
                if (_showPagination && CurrentPage > 1 && (CurrentPage - 1) * PageSize >= TotalCount)
                {
                    CurrentPage = Math.Max(1, TotalPages);
                }

                DisplayedTasks = _showPagination
                    ? [.. allFiltered.Skip((CurrentPage - 1) * PageSize).Take(PageSize)]
                    : allFiltered;
                DailyBudgetTasks = customBudgetTasks;
            }

            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
        var tagRepo = scope.ServiceProvider.GetRequiredService<ITagRepository>();
        var conditionRepo = scope.ServiceProvider.GetRequiredService<IExternalConditionRepository>();

        IReadOnlyList<Tag> repoTags = AvailableTags;
        IReadOnlyList<ExternalCondition> repoConditions = AvailableConditions;
        if (_showFilters)
        {
            repoTags = tagRepo.GetAll()
                .OrderByDescending(t => t.UsageCount)
                .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            repoConditions = conditionRepo.GetAll()
                .OrderByDescending(c => c.UsageCount)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        var pageToLoad = CurrentPage;
        var query = BuildPageQuery(pageToLoad);
        var result = taskRepo.GetPagedTasks(query);
        var totalCount = result.TotalCount;
        var totalPages = PageSize > 0 ? Math.Max(1, (int)Math.Ceiling((double)totalCount / PageSize)) : 1;

        if (_showPagination && pageToLoad > 1 && result.Items.Count == 0 && totalCount > 0)
        {
            pageToLoad = Math.Max(1, totalPages);
            result = taskRepo.GetPagedTasks(BuildPageQuery(pageToLoad));
        }

        var budgetDay = GetBudgetDay();
        var budgetTasks = budgetDay.HasValue
            ? ResolveDailyBudgetTasks(taskRepo.GetTasksForDistribution(budgetDay.Value.Date, budgetDay.Value.Date))
            : [];

        lock (_syncRoot)
        {
            if (_disposed) return;

            if (_showFilters)
            {
                AvailableTags = repoTags;
                AvailableConditions = repoConditions;
            }

            TotalCount = totalCount;
            CurrentPage = pageToLoad;
            DisplayedTasks = result.Items;
            DailyBudgetTasks = budgetTasks;
        }
    }

    public void FlushPendingRefresh()
    {
        lock (_syncRoot)
        {
            if (_disposed || !_pendingCustomRefresh) return;
            _pendingCustomRefresh = false;
        }

        Refresh();
    }

    public void SetSearchQuery(string? value)
    {
        SearchQuery = value ?? string.Empty;
        CurrentPage = 1;
        Refresh();
    }

    public void SetSortType(SortType value)
    {
        SortType = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetDisplayMode(DisplayMode mode)
    {
        DisplayMode = mode;
    }

    public void SetShowInactive(bool value)
    {
        if (ShowInactive == value) return;
        ShowInactive = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetDateRange(DateRangeFilter? value)
    {
        DateRange = value is { Start: null, End: null } ? null : value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetSelectedStatuses(IEnumerable<TaskStatus?>? values)
    {
        SelectedStatuses = values?.ToList() ?? [];
        CurrentPage = 1;
        Refresh();
    }

    public void SetDurationFilter(DurationFilter value)
    {
        DurationFilter = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetSelectedTagIds(IEnumerable<int?>? values)
    {
        SelectedTagIds = values?.ToList() ?? [];
        CurrentPage = 1;
        Refresh();
    }

    public void SetSelectedConditionIds(IEnumerable<int?>? values)
    {
        SelectedConditionIds = values?.ToList() ?? [];
        CurrentPage = 1;
        Refresh();
    }

    public void SetDateTypeFilter(DateTypeFilter value)
    {
        if (DateTypeFilter == value) return;
        DateTypeFilter = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetOnlyFavorites(bool value)
    {
        if (OnlyFavorites == value) return;
        OnlyFavorites = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetSnoozeFilter(SnoozeFilter value)
    {
        if (SnoozeFilter == value) return;
        SnoozeFilter = value;
        CurrentPage = 1;
        Refresh();
    }

    public void SetPage(int page)
    {
        CurrentPage = Math.Max(1, page);
        Refresh();
    }

    public void SetPageSize(int pageSize)
    {
        PageSize = pageSize > 0 ? pageSize : 25;
        CurrentPage = 1;
        Refresh();
    }

    /// <summary>
    /// Находит страницу с указанной задачей и переходит на неё.
    /// При необходимости (если включены расширенные фильтры) сбрасывает несовместимые фильтры.
    /// </summary>
    public bool TryNavigateToTask(int taskId, bool allowBroadenFilters = true)
    {
        lock (_syncRoot)
        {
            if (_disposed) return false;
            if (DisplayedTasks.Any(t => t.Id == taskId))
            {
                return true;
            }
        }

        if (TryJumpToTaskInCurrentFilter(taskId))
        {
            return true;
        }

        if (!allowBroadenFilters || !_showFilters)
        {
            return false;
        }

        SearchQuery = string.Empty;
        DateRange = null;
        SelectedStatuses = [.. AllStatuses];
        DurationFilter = DurationFilter.All;
        SelectedTagIds = [];
        SelectedConditionIds = [];
        DateTypeFilter = DateTypeFilter.All;
        OnlyFavorites = false;
        SnoozeFilter = SnoozeFilter.All;
        CurrentPage = 1;

        return TryJumpToTaskInCurrentFilter(taskId);
    }

    private bool TryJumpToTaskInCurrentFilter(int taskId)
    {
        int index;
        if (_customTaskSource != null)
        {
            var sourceTasks = _customTaskSource();
            var tasks = TaskFilterEvaluator.ApplyDefaultFilter(sourceTasks, _defaultFilter, ShowInactive);
            var activeStatuses = _showFilters ? SelectedStatuses : null;
            var activeDateType = _showFilters ? DateTypeFilter : DateTypeFilter.All;
            tasks = TaskFilterEvaluator.ApplySearchAndFilters(
                tasks,
                SearchQuery,
                DateRange,
                activeStatuses,
                DurationFilter,
                SelectedTagIds,
                activeDateType,
                SelectedConditionIds,
                OnlyFavorites,
                SnoozeFilter);
            var allFiltered = TaskFilterEvaluator.ApplySort(tasks, SortType).ToList();
            index = allFiltered.FindIndex(t => t.Id == taskId);
        }
        else
        {
            using var scope = _scopeFactory.CreateScope();
            var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
            var allQuery = BuildPageQuery(page: 1, pageSizeOverride: int.MaxValue);
            var allResult = taskRepo.GetPagedTasks(allQuery);
            index = allResult.Items.FindIndex(t => t.Id == taskId);
        }

        if (index < 0)
        {
            return false;
        }

        var targetPage = _showPagination && PageSize > 0 ? (index / PageSize) + 1 : 1;
        CurrentPage = targetPage;
        Refresh();
        return DisplayedTasks.Any(t => t.Id == taskId);
    }

    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
            _disposed = true;
            _pendingCustomRefresh = false;
            _customTaskSource = null;
            DisplayedTasks = [];
            AvailableTags = [];
            AvailableConditions = [];
        }

        _notificationService.OnTasksChanged -= OnTasksChanged;
        StateChanged = null;
    }

    private void OnTasksChanged()
    {
        bool useCustomSource;
        lock (_syncRoot)
        {
            if (_disposed || !_initialized) return;
            useCustomSource = _customTaskSource != null;
            if (useCustomSource)
            {
                _pendingCustomRefresh = true;
            }
        }

        if (!useCustomSource)
        {
            Refresh();
        }

        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        StateChanged?.Invoke();
    }

    private TaskPageQuery BuildPageQuery(int page, int? pageSizeOverride = null)
    {
        var selectedStatuses = _showFilters
            ? SelectedStatuses.Where(s => s.HasValue).Select(s => s!.Value).ToList()
            : null;

        var includeUntagged = SelectedTagIds.Contains(0) || SelectedTagIds.Contains(null);
        var tagIds = SelectedTagIds.Where(id => id is > 0).Select(id => id!.Value).ToList();

        var includeUnconditioned = SelectedConditionIds.Contains(0) || SelectedConditionIds.Contains(null);
        var conditionIds = SelectedConditionIds.Where(id => id is > 0).Select(id => id!.Value).ToList();

        return new TaskPageQuery
        {
            Preset = MapPreset(_defaultFilter?.Type),
            ShowInactive = ShowInactive,
            SearchQuery = SearchQuery,
            DateStart = DateRange?.Start,
            DateEnd = DateRange?.End,
            Statuses = selectedStatuses,
            DurationFilter = DurationFilter,
            TagIds = tagIds,
            IncludeUntagged = includeUntagged,
            ConditionIds = conditionIds,
            IncludeUnconditioned = includeUnconditioned,
            DateTypeFilter = _showFilters ? DateTypeFilter : DateTypeFilter.All,
            OnlyFavorites = OnlyFavorites,
            SnoozeFilter = SnoozeFilter,
            SortType = SortType,
            Page = page,
            PageSize = pageSizeOverride ?? (_showPagination ? PageSize : int.MaxValue)
        };
    }

    private TodoDay? GetBudgetDay() =>
        _defaultFilter?.Type switch
        {
            TaskListFilterType.Today => TodoDay.Today,
            TaskListFilterType.Tomorrow => TodoDay.Today.Tomorrow,
            _ => null
        };

    private List<TaskItem> ResolveDailyBudgetTasks(IEnumerable<TaskItem> tasks)
    {
        var budgetDay = GetBudgetDay();
        if (!budgetDay.HasValue)
            return [];

        return [.. tasks.Where(t => DailyLimitHelper.CountsTowardDayLimit(t, budgetDay.Value))];
    }

    private static TaskListPreset MapPreset(TaskListFilterType? type) =>
        type switch
        {
            TaskListFilterType.Today => TaskListPreset.Today,
            TaskListFilterType.Tomorrow => TaskListPreset.Tomorrow,
            TaskListFilterType.NotConfigured => TaskListPreset.NotConfigured,
            TaskListFilterType.Overdue => TaskListPreset.Overdue,
            _ => TaskListPreset.None
        };

    private static bool AreCustomSourcesEqual(Func<List<TaskItem>>? a, Func<List<TaskItem>>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.Method == b.Method && ReferenceEquals(a.Target, b.Target);
    }
}
