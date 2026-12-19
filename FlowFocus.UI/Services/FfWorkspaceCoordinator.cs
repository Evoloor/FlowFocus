using FlowFocus.Core.Models;

namespace FlowFocus.UI.Services;

public enum FfOverlayKind
{
    None,
    TaskInspector,
    OverduePanel,
    UnblockedPanel,
    ProcrastinationSheet
}

public sealed record FfConfirmRequest(
    string Title,
    string Message,
    string ConfirmLabel,
    string CancelLabel,
    bool IsDanger);

/// <summary>
/// Координатор рабочих оверлеев: гарантирует не более одного активного окна/панели.
/// </summary>
public sealed class FfWorkspaceCoordinator
{
    private TaskCompletionSource<bool>? _pendingConfirm;
    private readonly HashSet<int> _pendingHiddenTaskIds = [];
    private readonly HashSet<int> _pendingCompletedTaskIds = [];
    private TaskItem? _pendingFocusTask;

    public event Action? StateChanged;

    public FfOverlayKind ActiveOverlay { get; private set; } = FfOverlayKind.None;

    public TaskItem? EditingTask { get; private set; }
    public string? InspectorInitialTitle { get; private set; }
    public Guid InspectorSessionId { get; private set; }
    public bool EditingFromOverduePanel { get; private set; }

    public IReadOnlyList<TaskItem> UnblockedTasks { get; private set; } = [];
    public bool OverdueSnoozed { get; private set; }

    public FfConfirmRequest? ActiveConfirm { get; private set; }

    public void OpenCreateTask(string? initialTitle = null)
    {
        ClearConfirmInternal();
        EditingTask = null;
        InspectorInitialTitle = initialTitle;
        EditingFromOverduePanel = false;
        InspectorSessionId = Guid.NewGuid();
        ActiveOverlay = FfOverlayKind.TaskInspector;
        StateChanged?.Invoke();
    }

    public void OpenEditTask(TaskItem task, bool fromOverduePanel = false)
    {
        ClearConfirmInternal();
        EditingTask = task;
        InspectorInitialTitle = null;
        EditingFromOverduePanel = fromOverduePanel;
        InspectorSessionId = Guid.NewGuid();
        ActiveOverlay = FfOverlayKind.TaskInspector;
        StateChanged?.Invoke();
    }

    public void OpenOverduePanel()
    {
        ClearConfirmInternal();
        OverdueSnoozed = false;
        ActiveOverlay = FfOverlayKind.OverduePanel;
        StateChanged?.Invoke();
    }

    public void SnoozeOverdue()
    {
        OverdueSnoozed = true;
        if (ActiveOverlay == FfOverlayKind.OverduePanel)
        {
            ActiveOverlay = FfOverlayKind.None;
        }
        StateChanged?.Invoke();
    }

    public void ResetOverdueSnooze()
    {
        OverdueSnoozed = false;
    }

    public bool IsPendingHidden(int taskId) => _pendingHiddenTaskIds.Contains(taskId);
    public bool IsPendingCompleted(int taskId) => _pendingCompletedTaskIds.Contains(taskId);

    public void MarkPendingHidden(int taskId)
    {
        if (_pendingHiddenTaskIds.Add(taskId))
        {
            StateChanged?.Invoke();
        }
    }

    public void ClearPendingHidden(int taskId)
    {
        if (_pendingHiddenTaskIds.Remove(taskId))
        {
            StateChanged?.Invoke();
        }
    }

    public void MarkPendingCompleted(int taskId)
    {
        if (_pendingCompletedTaskIds.Add(taskId))
        {
            StateChanged?.Invoke();
        }
    }

    public void ClearPendingCompleted(int taskId)
    {
        if (_pendingCompletedTaskIds.Remove(taskId))
        {
            StateChanged?.Invoke();
        }
    }

    public void RequestFocusTask(TaskItem task)
    {
        _pendingFocusTask = task;
    }

    public TaskItem? ConsumePendingFocusTask()
    {
        var task = _pendingFocusTask;
        _pendingFocusTask = null;
        return task;
    }

    public void OpenUnblockedPanel(IReadOnlyList<TaskItem> tasks)
    {
        if (tasks.Count == 0) return;
        ClearConfirmInternal();
        UnblockedTasks = tasks;
        ActiveOverlay = FfOverlayKind.UnblockedPanel;
        StateChanged?.Invoke();
    }

    public void OpenProcrastination()
    {
        ClearConfirmInternal();
        ActiveOverlay = FfOverlayKind.ProcrastinationSheet;
        StateChanged?.Invoke();
    }

    public void CloseOverlay()
    {
        if (ActiveOverlay == FfOverlayKind.None) return;
        ActiveOverlay = FfOverlayKind.None;
        EditingTask = null;
        InspectorInitialTitle = null;
        EditingFromOverduePanel = false;
        StateChanged?.Invoke();
    }

    public Task<bool> RequestConfirmAsync(
        string title,
        string message,
        string confirmLabel = "Подтвердить",
        string cancelLabel = "Отмена",
        bool isDanger = false)
    {
        ClearConfirmInternal();
        ActiveOverlay = FfOverlayKind.None;
        ActiveConfirm = new FfConfirmRequest(title, message, confirmLabel, cancelLabel, isDanger);
        _pendingConfirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StateChanged?.Invoke();
        return _pendingConfirm.Task;
    }

    public void ResolveConfirm(bool confirmed)
    {
        var tcs = _pendingConfirm;
        _pendingConfirm = null;
        ActiveConfirm = null;
        StateChanged?.Invoke();
        tcs?.TrySetResult(confirmed);
    }

    private void ClearConfirmInternal()
    {
        var tcs = _pendingConfirm;
        _pendingConfirm = null;
        ActiveConfirm = null;
        tcs?.TrySetResult(false);
    }
}
