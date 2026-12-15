using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.State;
using FlowFocus.UI.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.UI.Components.Tasks;

public partial class FfTaskListWorkspace : IDisposable
{
    [Parameter] public TaskListFilter? DefaultFilter { get; set; }
    [Parameter] public string? PageTitleText { get; set; }
    [Parameter] public string? PageSubtitleText { get; set; }
    [Parameter] public RenderFragment? TopBanner { get; set; }
    [Parameter] public TodoDay? ContextDay { get; set; }
    [Parameter] public bool ShowFilters { get; set; } = true;
    [Parameter] public bool ShowInactiveToggle { get; set; }
    [Parameter] public bool ShowSortDropdown { get; set; } = true;
    [Parameter] public bool ShowPagination { get; set; } = true;
    [Parameter] public bool ShowQuickAdd { get; set; } = true;
    [Parameter] public bool ShowDailyBudget { get; set; }
    [Parameter] public string EmptyTitle { get; set; } = "Задач пока нет";
    [Parameter] public string EmptyDescription { get; set; } = "Добавьте первую задачу через быстрый ввод выше или откройте инспектор.";

    private TaskListState _state = default!;
    private bool _initialized;
    private volatile bool _disposed;
    private readonly Dictionary<int, Guid> _pendingCompleteToasts = [];

    protected override void OnInitialized()
    {
        _state = StateFactory.CreateTaskListState();
        _state.StateChanged += OnStateChanged;
        ShellState.SettingsChanged += OnSettingsChanged;
        Coordinator.StateChanged += OnCoordinatorStateChanged;
        _initialized = true;
    }

    protected override void OnParametersSet()
    {
        if (!_initialized) return;
        _state.Configure(DefaultFilter, customTaskSource: null, showFilters: ShowFilters, showPagination: ShowPagination);
        _state.FlushPendingRefresh();
    }

    private List<TaskItem> GetVisibleTasks()
    {
        var showCompletedInView = _state.ShowInactive
            || (ShowFilters && _state.SelectedStatuses.Contains(TaskStatus.Completed));
        return [.. _state.DisplayedTasks
            .Where(t => !Coordinator.IsPendingHidden(t.Id))
            .Where(t => showCompletedInView || !Coordinator.IsPendingCompleted(t.Id))];
    }

    private List<TaskItem> GetDailyBudgetTasks(List<TaskItem> visibleTasks)
    {
        if (DefaultFilter?.Type is not (TaskListFilterType.Today or TaskListFilterType.Tomorrow))
        {
            return visibleTasks;
        }

        var isToday = (ContextDay ?? (DefaultFilter?.Type == TaskListFilterType.Today ? TodoDay.Today : null))
            ?.IsSameDay(TodoDay.Today.Date) == true;

        return [.. _state.DailyBudgetTasks
            .Where(t => !Coordinator.IsPendingHidden(t.Id))
            .Where(t => isToday || !Coordinator.IsPendingCompleted(t.Id))];
    }

    private async Task GoToPageAsync(int page)
    {
        _state.SetPage(page);
        await ScrollToTopSafeAsync();
    }

    private async Task HandlePageSizeChangedAsync(int size)
    {
        _state.SetPageSize(size);
        await ScrollToTopSafeAsync();
    }

    private async Task ScrollToTopSafeAsync()
    {
        try
        {
            await using var mod = await JS.InvokeAsync<IJSObjectReference>("import", "./_content/FlowFocus.UI/js/ff-sound.js");
            await mod.InvokeVoidAsync("scrollToTop");
        }
        catch
        {
        }
    }

    private void OnStateChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            _state.FlushPendingRefresh();
            StateHasChanged();
        });
    }

    private void OnSettingsChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            StateHasChanged();
        });
    }

    private void OnCoordinatorStateChanged()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            StateHasChanged();
        });
    }

    private void HandleToggleComplete(TaskItem task)
    {
        var taskId = task.Id;
        if (task.Status == TaskStatus.Completed || Coordinator.IsPendingCompleted(taskId))
        {
            if (Coordinator.IsPendingCompleted(taskId))
            {
                if (_pendingCompleteToasts.Remove(taskId, out var pendingToastId))
                {
                    ToastService.CancelAndDismiss(pendingToastId);
                }

                Coordinator.ClearPendingCompleted(taskId);
                return;
            }

            TaskActions.ReopenTask(taskId);
            ToastService.ShowUndoable(
                "Задача возвращена в план",
                FfToastSeverity.Info,
                onUndo: () => TaskActions.CompleteTask(taskId));
            return;
        }

        if (TaskActions.GetUnblockedCount(taskId) > 0)
        {
            var result = TaskActions.CompleteTask(taskId);
            ToastService.ShowActionable(
                $"Задача выполнена! Разблокировано задач: {result.UnblockedTasks.Count}",
                FfToastSeverity.Success,
                "Настроить",
                () => Coordinator.OpenUnblockedPanel(result.UnblockedTasks),
                "Пропустить",
                () => { });
            return;
        }

        Coordinator.MarkPendingCompleted(taskId);
        var toastId = ToastService.ShowUndoable(
            "Задача выполнена",
            FfToastSeverity.Success,
            onUndo: () =>
            {
                _pendingCompleteToasts.Remove(taskId);
                Coordinator.ClearPendingCompleted(taskId);
            },
            onCommit: () =>
            {
                _pendingCompleteToasts.Remove(taskId);
                Coordinator.ClearPendingCompleted(taskId);
                TaskActions.CompleteTask(taskId);
            });
        _pendingCompleteToasts[taskId] = toastId;
    }

    private void HandleToggleFavorite(TaskItem task)
    {
        TaskActions.ToggleFavorite(task);
    }

    private void HandleToggleSubtaskComplete(SubtaskItem subtask)
    {
        var targetCompleted = subtask.Status != TaskStatus.Completed;
        TaskActions.ToggleSubtaskStatus(subtask, targetCompleted);
    }

    private Task HandleMakeIrrelevantAsync(TaskItem task)
    {
        var taskId = task.Id;
        Coordinator.MarkPendingHidden(taskId);
        ToastService.ShowUndoable(
            "Задача отмечена как неактуальная",
            FfToastSeverity.Info,
            onUndo: () => Coordinator.ClearPendingHidden(taskId),
            onCommit: () =>
            {
                Coordinator.ClearPendingHidden(taskId);
                TaskActions.MarkIrrelevant(taskId);
            });
        return Task.CompletedTask;
    }

    private void HandleRestore(TaskItem task)
    {
        var taskId = task.Id;
        TaskActions.RestoreFromIrrelevant(taskId);
        ToastService.ShowUndoable(
            "Задача возвращена из неактуальных",
            FfToastSeverity.Success,
            onUndo: () => TaskActions.RevertToIrrelevantWithoutRecurrence(taskId));
    }

    private Task HandleDeleteAsync(TaskItem task)
    {
        var taskId = task.Id;
        Coordinator.MarkPendingHidden(taskId);
        ToastService.ShowUndoable(
            "Задача удалена",
            FfToastSeverity.Info,
            onUndo: () => Coordinator.ClearPendingHidden(taskId),
            onCommit: () =>
            {
                Coordinator.ClearPendingHidden(taskId);
                TaskActions.DeleteTask(taskId);
            });
        return Task.CompletedTask;
    }

    private void ResetFilters()
    {
        _state.SetSearchQuery(string.Empty);
        _state.SetDateRange(null);
        _state.SetSelectedStatuses([TaskStatus.Planned, TaskStatus.NotConfigured, TaskStatus.Blocked]);
        _state.SetDurationFilter(DurationFilter.All);
        _state.SetSelectedTagIds([]);
        _state.SetSelectedConditionIds([]);
        _state.SetHideWithDates(false);
        _state.SetOnlyFavorites(false);
        _state.SetShowInactive(false);
    }

    public void Dispose()
    {
        _disposed = true;
        _pendingCompleteToasts.Clear();
        if (_initialized)
        {
            _state.StateChanged -= OnStateChanged;
            _state.Dispose();
        }
        ShellState.SettingsChanged -= OnSettingsChanged;
        Coordinator.StateChanged -= OnCoordinatorStateChanged;
        GC.SuppressFinalize(this);
    }
}
