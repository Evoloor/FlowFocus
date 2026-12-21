using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.State;
using FlowFocus.Presentation.UseCases;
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
    [Parameter] public bool ShowSearch { get; set; } = true;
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
    private PendingBlockerSnooze? _pendingBlockerSnooze;
    private TaskItem? _pendingCompleteWithSubtasks;
    private int? _pendingScrollTaskId;

    private sealed record PendingBlockerSnooze(
        TaskItem Task,
        DateTime UntilDate,
        IReadOnlyList<TaskItem> Conflicts,
        bool IsManualMove = false);

    private bool IsTodayWorkspace => DefaultFilter?.Type == TaskListFilterType.Today;
    private bool IsNotConfiguredWorkspace => DefaultFilter?.Type == TaskListFilterType.NotConfigured;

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

        var pendingFocus = Coordinator.ConsumePendingFocusTask();
        if (pendingFocus is not null)
        {
            FocusTaskInCurrentWorkspace(pendingFocus, allowNavigateToAllTasks: false);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_pendingScrollTaskId is int taskId)
        {
            _pendingScrollTaskId = null;
            await ScrollToTaskCardSafeAsync(taskId);
        }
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

    private async Task ScrollToTaskCardSafeAsync(int taskId)
    {
        try
        {
            await using var mod = await JS.InvokeAsync<IJSObjectReference>("import", "./_content/FlowFocus.UI/js/ff-sound.js");
            await mod.InvokeAsync<bool>("scrollToTaskCard", $"task-card-{taskId}");
        }
        catch
        {
        }
    }

    private void HandleNavigateToRelatedTask(TaskItem relatedTask)
    {
        FocusTaskInCurrentWorkspace(relatedTask, allowNavigateToAllTasks: true);
    }

    private void FocusTaskInCurrentWorkspace(TaskItem targetTask, bool allowNavigateToAllTasks)
    {
        if (_state.TryNavigateToTask(targetTask.Id, allowBroadenFilters: ShowFilters))
        {
            _pendingScrollTaskId = targetTask.Id;
            StateHasChanged();
            return;
        }

        if (allowNavigateToAllTasks && DefaultFilter?.Type != TaskListFilterType.All)
        {
            Coordinator.RequestFocusTask(targetTask);
            NavigationManager.NavigateTo("/all-tasks");
            return;
        }

        Coordinator.OpenEditTask(targetTask);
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

        if (TaskActions.ShouldWarnCompleteWithOpenSubtasks(task))
        {
            _pendingCompleteWithSubtasks = task;
            return;
        }

        ExecuteCompleteTask(taskId);
    }

    private void ConfirmCompleteWithSubtasks(bool dontShowAgain)
    {
        var pending = _pendingCompleteWithSubtasks;
        _pendingCompleteWithSubtasks = null;
        if (pending is null) return;

        if (dontShowAgain)
        {
            TaskActions.SuppressCompleteWithOpenSubtasksWarning();
        }

        ExecuteCompleteTask(pending.Id);
    }

    private void ExecuteCompleteTask(int taskId)
    {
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
                try
                {
                    TaskActions.CompleteTask(taskId);
                }
                finally
                {
                    Coordinator.ClearPendingCompleted(taskId);
                }
            });
        _pendingCompleteToasts[taskId] = toastId;
    }

    private void HandleToggleFavorite(TaskItem task)
    {
        TaskActions.ToggleFavorite(task);
    }

    private void HandleToggleSubtaskComplete(SubtaskItem subtask)
    {
        if (subtask.Status == TaskStatus.Irrelevant) return;
        var targetCompleted = subtask.Status != TaskStatus.Completed;
        TaskActions.ToggleSubtaskStatus(subtask, targetCompleted);
    }

    private void HandleRestoreSubtask(SubtaskItem subtask)
    {
        TaskActions.RestoreSubtaskFromIrrelevant(subtask);
        ToastService.ShowSuccess("Подзадача возвращена в план");
    }

    private void ToggleTodayFrozen(bool freeze)
    {
        PlannerActions.SetTodayFrozen(freeze);
        ToastService.ShowInfo(freeze
            ? "План на сегодня зафиксирован от авто-добора"
            : "Фиксация дня снята, план актуализирован");
    }

    private void HandleSnooze((TaskItem Task, DateTime UntilDate) args)
    {
        var conflicts = TaskActions.GetBlockerSnoozeConflicts(args.Task.Id, args.UntilDate);
        if (conflicts.Count > 0)
        {
            _pendingBlockerSnooze = new PendingBlockerSnooze(args.Task, args.UntilDate, conflicts);
            return;
        }

        ExecuteSnooze(args.Task, args.UntilDate, cascade: false);
    }

    private void ResolveBlockerSnooze(bool cascade)
    {
        var pending = _pendingBlockerSnooze;
        _pendingBlockerSnooze = null;
        if (pending is null) return;

        if (pending.IsManualMove)
        {
            ExecuteMoveToDate(pending.Task, pending.UntilDate, cascade);
        }
        else
        {
            ExecuteSnooze(pending.Task, pending.UntilDate, cascade);
        }
    }

    private void ExecuteSnooze(TaskItem task, DateTime untilDate, bool cascade)
    {
        var snapshot = TaskActions.SnoozeTask(task.Id, untilDate, cascade);
        if (snapshot is null) return;

        ShowSnoozeOrMoveToast($"Отложено до {untilDate:dd.MM}", snapshot, showFreezeOption: true);
    }

    private void HandleUnsnooze(TaskItem task)
    {
        var snapshot = TaskActions.UnsnoozeTask(task.Id);
        if (snapshot is null) return;

        ToastService.ShowUndoable(
            "Отсрочка снята",
            FfToastSeverity.Info,
            onUndo: () => TaskActions.UndoTaskChange(snapshot));
    }

    private void HandleMoveToDate((TaskItem Task, DateTime TargetDate) args)
    {
        var conflicts = TaskActions.GetBlockerSnoozeConflicts(args.Task.Id, args.TargetDate);
        if (conflicts.Count > 0)
        {
            _pendingBlockerSnooze = new PendingBlockerSnooze(args.Task, args.TargetDate, conflicts, IsManualMove: true);
            return;
        }

        ExecuteMoveToDate(args.Task, args.TargetDate, cascade: false);
    }

    private void ExecuteMoveToDate(TaskItem task, DateTime targetDate, bool cascade)
    {
        var snapshot = TaskActions.MoveTaskToDate(task.Id, targetDate, cascade);
        if (snapshot is null) return;

        var isSameToday = TodoDay.Today.IsSameDay(targetDate);
        ShowSnoozeOrMoveToast($"Перенесено на {targetDate:dd.MM}", snapshot, showFreezeOption: !isSameToday);
    }

    private void ShowSnoozeOrMoveToast(string message, TaskUndoSnapshot snapshot, bool showFreezeOption)
    {
        if (showFreezeOption && IsTodayWorkspace && !PlannerActions.IsTodayFrozen())
        {
            ToastService.ShowActionable(
                message,
                FfToastSeverity.Info,
                "Отменить",
                () => TaskActions.UndoTaskChange(snapshot),
                "Не добирать сегодня",
                () =>
                {
                    TaskActions.FreezeTodayAndRevertAutoFill(snapshot);
                    ToastService.ShowInfo("План на сегодня зафиксирован");
                },
                durationMs: 7000);
        }
        else
        {
            ToastService.ShowUndoable(
                message,
                FfToastSeverity.Info,
                onUndo: () => TaskActions.UndoTaskChange(snapshot));
        }
    }

    private void HandleMakeIrrelevant(TaskItem task)
    {
        var taskId = task.Id;
        var isRecurring = task.IsRecurring;
        var snapshot = TaskActions.CaptureUndoSnapshot(taskId);

        var result = TaskActions.MarkIrrelevant(taskId);
        if (result.UnblockedTasks.Count > 0)
        {
            ToastService.ShowActionable(
                $"Разблокировано задач: {result.UnblockedTasks.Count}",
                FfToastSeverity.Success,
                "Настроить",
                () => Coordinator.OpenUnblockedPanel(result.UnblockedTasks),
                "Пропустить",
                () => { });
        }
        else if (isRecurring)
        {
            ToastService.ShowUndoable(
                "Цикл пропущен",
                FfToastSeverity.Info,
                onUndo: () => TaskActions.RestoreFromIrrelevant(taskId));
        }
        else if (snapshot is not null)
        {
            ToastService.ShowUndoable(
                "Задача отмечена как неактуальная",
                FfToastSeverity.Info,
                onUndo: () => TaskActions.UndoTaskChange(snapshot));
        }
        else
        {
            ToastService.ShowInfo("Задача отмечена как неактуальная");
        }
    }

    private async Task HandleRestoreAsync(TaskItem task)
    {
        var taskId = task.Id;
        var result = TaskActions.RestoreFromIrrelevant(taskId);

        switch (result.Status)
        {
            case RestoreIrrelevantStatus.Restored:
                var restoredSnoozeUntil = TaskActions.GetActiveSnoozeUntilDate(taskId);
                var restoredMessage = restoredSnoozeUntil.HasValue
                    ? $"Задача возвращена (отложена до {restoredSnoozeUntil.Value:dd.MM})"
                    : "Задача возвращена из неактуальных";
                ToastService.ShowUndoable(
                    restoredMessage,
                    FfToastSeverity.Success,
                    onUndo: () =>
                    {
                        if (task.IsRecurring)
                        {
                            TaskActions.MarkIrrelevant(taskId);
                        }
                        else
                        {
                            TaskActions.RevertToIrrelevantWithoutRecurrence(taskId);
                        }
                    });
                break;

            case RestoreIrrelevantStatus.BlockedNextCompleted:
                ToastService.ShowWarning(result.Message ?? "Нельзя вернуть задачу: следующий экземпляр уже выполнен.");
                break;

            case RestoreIrrelevantStatus.RequiresConfirmationNextModified:
                var confirmed = await Coordinator.RequestConfirmAsync(
                    "Удалить изменённый повтор?",
                    result.Message ?? "Следующий экземпляр серии был изменён. При возврате этой задачи его изменения будут потеряны.",
                    confirmLabel: "Вернуть и удалить",
                    cancelLabel: "Отмена",
                    isDanger: true);

                if (confirmed)
                {
                    var forced = TaskActions.RestoreFromIrrelevant(taskId, forceDeleteModifiedNext: true);
                    if (forced.Status == RestoreIrrelevantStatus.Restored)
                    {
                        var forcedSnoozeUntil = TaskActions.GetActiveSnoozeUntilDate(taskId);
                        ToastService.ShowSuccess(forcedSnoozeUntil.HasValue
                            ? $"Задача возвращена (отложена до {forcedSnoozeUntil.Value:dd.MM})"
                            : "Задача возвращена из неактуальных");
                    }
                }
                break;
        }
    }

    private void ResetFilters()
    {
        _state.SetSearchQuery(string.Empty);
        _state.SetDateRange(null);
        _state.SetSelectedStatuses([TaskStatus.Planned, TaskStatus.NotConfigured, TaskStatus.Blocked]);
        _state.SetDurationFilter(DurationFilter.All);
        _state.SetSelectedTagIds([]);
        _state.SetSelectedConditionIds([]);
        _state.SetDateTypeFilter(DateTypeFilter.Flexible);
        _state.SetOnlyFavorites(false);
        _state.SetShowInactive(false);
        _state.SetSnoozeFilter(SnoozeFilter.All);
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
