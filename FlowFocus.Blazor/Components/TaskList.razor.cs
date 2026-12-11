using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.State;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Blazor.Components;

public partial class TaskList : IDisposable
{
    [Inject] public IPresentationStateFactory StateFactory { get; set; } = null!;
    public TaskListState State { get; private set; } = null!;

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

    private DateRange? _dateRange;
    private bool _disposed;

    protected override void OnInitialized()
    {
        State = StateFactory.CreateTaskListState();
        State.StateChanged += OnStateChanged;
        State.Configure(DefaultFilter, CustomTaskSource, ShowFilters, ShowPagination);
    }

    protected override void OnParametersSet()
    {
        State.Configure(DefaultFilter, CustomTaskSource, ShowFilters, ShowPagination);
    }

    private void OnStateChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            State.FlushPendingRefresh();
            StateHasChanged();
        });
    }

    private string TagSelectAllText => State.AreAllTagsSelected ? "Снять все" : "Выделить все";

    private string ConditionSelectAllText => State.AreAllConditionsSelected ? "Снять все" : "Выделить все";

    private async Task HandleTaskChanged()
    {
        State.Refresh();
        await OnTaskChanged.InvokeAsync();
    }

    private void OnSearchChanged(string value) => State.SetSearchQuery(value);

    private void OnSortTypeChanged(SortType value) => State.SetSortType(value);

    private void OnShowInactiveChanged(bool value) => State.SetShowInactive(value);

    private void OnDateRangeChanged(DateRange? value)
    {
        _dateRange = value;
        State.SetDateRange(value == null ? null : new DateRangeFilter(value.Start, value.End));
    }

    private void OnStatusesChanged(IEnumerable<TaskStatus?> values) => State.SetSelectedStatuses(values);

    private void OnDurationFilterChanged(DurationFilter value) => State.SetDurationFilter(value);

    private void OnTagIdsChanged(IEnumerable<int?> values) => State.SetSelectedTagIds(values);

    private void OnConditionIdsChanged(IEnumerable<int?> values) => State.SetSelectedConditionIds(values);

    private void OnHideWithDatesChanged(bool value) => State.SetHideWithDates(value);

    private void OnPageChanged(int page) => State.SetPage(page);

    private void OnPageSizeChanged(int pageSize) => State.SetPageSize(pageSize);

    private string GetContentClass() =>
        State.DisplayMode == DisplayMode.Grid ? "task-list-content-grid" : string.Empty;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (State != null)
        {
            State.StateChanged -= OnStateChanged;
            State.Dispose();
        }
    }
}
