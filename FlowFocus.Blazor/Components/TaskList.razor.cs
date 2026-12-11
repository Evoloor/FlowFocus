using FlowFocus.Blazor.Helpers;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Models;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Blazor.Components;

public partial class TaskList : IDisposable
{
    [Inject] public ITaskRepository TaskRepo { get; set; } = null!;
    [Inject] public ITagRepository TagRepo { get; set; } = null!;
    [Inject] public IExternalConditionRepository ConditionRepo { get; set; } = null!;
    [Inject] public ISettingsRepository SettingsRepo { get; set; } = null!;
    [Inject] public INotificationService NotificationService { get; set; } = null!;

    // === Параметры отображения ===
    [Parameter] public string? Title { get; set; }
    [Parameter] public bool ShowTitle { get; set; } = true;
    [Parameter] public bool ShowSearch { get; set; } = true;
    [Parameter] public bool ShowSortDropdown { get; set; } = true;
    [Parameter] public bool ShowFilters { get; set; } = true;
    [Parameter] public bool ShowDisplayMode { get; set; } = true;
    [Parameter] public bool ShowPagination { get; set; } = true;
    [Parameter] public bool ShowTags { get; set; } = true;
    [Parameter] public bool ShowInactiveToggle { get; set; } = false;

    // === Фильтры по умолчанию ===
    [Parameter] public TaskListFilter? DefaultFilter { get; set; }
    [Parameter] public Func<List<TaskItem>>? CustomTaskSource { get; set; }
    [Parameter] public EventCallback OnTaskChanged { get; set; }

    // === Внутреннее состояние ===
    private List<TaskItem> _displayedTasks = [];
    private int _totalCount;
    private List<Tag> _availableTags = [];
    private List<ExternalCondition> _availableConditions = [];
    private UserSettings? _settings;

    private string _searchQuery = string.Empty;
    private SortType _sortType = SortType.Relevance;
    private DisplayMode _displayMode = DisplayMode.Grid;
    private DateRange? _dateRange;
    private IEnumerable<TaskStatus?> _selectedStatuses = new List<TaskStatus?> { TaskStatus.Planned, TaskStatus.NotConfigured, TaskStatus.Blocked };
    private DurationFilter _durationFilter = DurationFilter.All;
    private IEnumerable<int?> _selectedTagIds = new List<int?>();
    private IEnumerable<int?> _selectedConditionIds = new List<int?>();
    private bool _hideWithDates = false;
    private bool _showInactive = false;

    private int _currentPage = 1;
    private int _pageSize = 25;

    private TaskListFilterType? _lastFilterType;
    private Func<List<TaskItem>>? _lastCustomTaskSource;
    private bool _lastShowFilters;

    protected override void OnInitialized()
    {
        _settings = SettingsRepo.GetUserSettings();
        _lastFilterType = DefaultFilter?.Type;
        _lastCustomTaskSource = CustomTaskSource;
        _lastShowFilters = ShowFilters;

        RefreshTasks();
        NotificationService.OnTasksChanged += OnTasksChanged;
    }

    protected override void OnParametersSet()
    {
        var currentFilterType = DefaultFilter?.Type;
        if (currentFilterType != _lastFilterType ||
            !AreCustomSourcesEqual(CustomTaskSource, _lastCustomTaskSource) ||
            ShowFilters != _lastShowFilters)
        {
            _lastFilterType = currentFilterType;
            _lastCustomTaskSource = CustomTaskSource;
            _lastShowFilters = ShowFilters;
            _currentPage = 1;
            RefreshTasks();
        }
    }

    private static bool AreCustomSourcesEqual(Func<List<TaskItem>>? a, Func<List<TaskItem>>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.Method == b.Method && ReferenceEquals(a.Target, b.Target);
    }

    private void OnTasksChanged()
    {
        _ = InvokeAsync(() =>
        {
            RefreshTasks();
            StateHasChanged();
        });
    }

    private void RefreshTasks()
    {
        if (CustomTaskSource != null)
        {
            var sourceTasks = CustomTaskSource();
            if (ShowFilters)
            {
                _availableTags = TaskFilterEvaluator.GetSortedAvailableTags(sourceTasks);
                _availableConditions = TaskFilterEvaluator.GetSortedAvailableConditions(sourceTasks);
            }

            var tasks = TaskFilterEvaluator.ApplyDefaultFilter(sourceTasks, DefaultFilter, _showInactive);
            var activeStatuses = ShowFilters ? _selectedStatuses : null;
            var dateRangeFilter = _dateRange == null ? null : new DateRangeFilter(_dateRange.Start, _dateRange.End);
            tasks = TaskFilterEvaluator.ApplySearchAndFilters(tasks, _searchQuery, dateRangeFilter, activeStatuses, _durationFilter, _selectedTagIds, _hideWithDates, _selectedConditionIds);
            var allFiltered = TaskFilterEvaluator.ApplySort(tasks, _sortType).ToList();

            _totalCount = allFiltered.Count;
            if (ShowPagination && _currentPage > 1 && (_currentPage - 1) * _pageSize >= _totalCount)
            {
                _currentPage = Math.Max(1, TotalPages);
            }

            _displayedTasks = ShowPagination
                ? allFiltered.Skip((_currentPage - 1) * _pageSize).Take(_pageSize).ToList()
                : allFiltered;
            return;
        }

        if (ShowFilters)
        {
            _availableTags = TagRepo.GetAll()
                .OrderByDescending(t => t.UsageCount)
                .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            _availableConditions = ConditionRepo.GetAll()
                .OrderByDescending(c => c.UsageCount)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        var query = BuildPageQuery(_currentPage);
        var result = TaskRepo.GetPagedTasks(query);
        _totalCount = result.TotalCount;

        if (ShowPagination && _currentPage > 1 && result.Items.Count == 0 && _totalCount > 0)
        {
            _currentPage = Math.Max(1, TotalPages);
            result = TaskRepo.GetPagedTasks(BuildPageQuery(_currentPage));
        }

        _displayedTasks = result.Items;
    }

    private TaskPageQuery BuildPageQuery(int page)
    {
        var selectedStatuses = ShowFilters && _selectedStatuses != null
            ? _selectedStatuses.Where(s => s.HasValue).Select(s => s!.Value).ToList()
            : null;

        var includeUntagged = _selectedTagIds != null && (_selectedTagIds.Contains(0) || _selectedTagIds.Contains(null));
        var tagIds = _selectedTagIds?.Where(id => id is > 0).Select(id => id!.Value).ToList();

        var includeUnconditioned = _selectedConditionIds != null && (_selectedConditionIds.Contains(0) || _selectedConditionIds.Contains(null));
        var conditionIds = _selectedConditionIds?.Where(id => id is > 0).Select(id => id!.Value).ToList();

        return new TaskPageQuery
        {
            Preset = MapPreset(DefaultFilter?.Type),
            ShowInactive = _showInactive,
            SearchQuery = _searchQuery,
            DateStart = _dateRange?.Start,
            DateEnd = _dateRange?.End,
            Statuses = selectedStatuses,
            DurationFilter = _durationFilter,
            TagIds = tagIds,
            IncludeUntagged = includeUntagged,
            ConditionIds = conditionIds,
            IncludeUnconditioned = includeUnconditioned,
            HideWithDates = _hideWithDates,
            SortType = _sortType,
            Page = page,
            PageSize = ShowPagination ? _pageSize : int.MaxValue
        };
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

    private string TagSelectAllText =>
        (_selectedTagIds?.Count() ?? 0) >= _availableTags.Count + 1 ? "Снять все" : "Выделить все";

    private string ConditionSelectAllText =>
        (_selectedConditionIds?.Count() ?? 0) >= _availableConditions.Count + 1 ? "Снять все" : "Выделить все";

    private async Task HandleTaskChanged()
    {
        RefreshTasks();
        await OnTaskChanged.InvokeAsync();
    }

    private bool HasActiveFilters =>
        !string.IsNullOrEmpty(_searchQuery) ||
        _dateRange != null ||
        (ShowFilters && (_selectedStatuses?.Any() ?? false)) ||
        _durationFilter != DurationFilter.All ||
        (_selectedTagIds?.Any() ?? false) ||
        (_selectedConditionIds?.Any() ?? false) ||
        _hideWithDates ||
        _showInactive;

    private int TotalPages => _pageSize > 0 ? Math.Max(1, (int)Math.Ceiling((double)_totalCount / _pageSize)) : 1;

    private void OnSearchChanged(string value)
    {
        _searchQuery = value ?? string.Empty;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnSortTypeChanged(SortType value)
    {
        _sortType = value;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnShowInactiveChanged(bool value)
    {
        if (_showInactive == value) return;
        _showInactive = value;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnDateRangeChanged(DateRange? value)
    {
        _dateRange = value;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnStatusesChanged(IEnumerable<TaskStatus?> values)
    {
        _selectedStatuses = values;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnDurationFilterChanged(DurationFilter value)
    {
        _durationFilter = value;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnTagIdsChanged(IEnumerable<int?> values)
    {
        _selectedTagIds = values;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnConditionIdsChanged(IEnumerable<int?> values)
    {
        _selectedConditionIds = values;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnHideWithDatesChanged(bool value)
    {
        if (_hideWithDates == value) return;
        _hideWithDates = value;
        _currentPage = 1;
        RefreshTasks();
    }

    private void OnPageChanged(int page)
    {
        _currentPage = page;
        RefreshTasks();
    }

    private void OnPageSizeChanged(int pageSize)
    {
        _pageSize = pageSize;
        _currentPage = 1;
        RefreshTasks();
    }

    private string GetContentClass()
    {
        return _displayMode == DisplayMode.Grid ? "task-list-content-grid" : string.Empty;
    }

    public void Dispose()
    {
        NotificationService.OnTasksChanged -= OnTasksChanged;
    }
}
