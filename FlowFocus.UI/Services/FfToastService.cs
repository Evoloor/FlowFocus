namespace FlowFocus.UI.Services;

public enum FfToastSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record FfToastMessage(
    Guid Id,
    string Message,
    FfToastSeverity Severity,
    string? ActionLabel = null,
    Action? OnAction = null,
    string? SecondaryLabel = null,
    Action? OnSecondary = null,
    int DurationMs = 3500,
    Action? OnCommit = null);

public sealed class FfToastService : IDisposable
{
    private readonly List<FfToastMessage> _toasts = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _timers = [];
    private readonly object _sync = new();

    public event Action? Changed;
    public event Action? MutedChanged;
    public event Action<FfToastSeverity>? SoundRequested;

    public bool IsMuted { get; private set; }

    public void SetMuted(bool muted)
    {
        if (IsMuted == muted) return;
        IsMuted = muted;
        MutedChanged?.Invoke();
        Changed?.Invoke();
    }

    public void ToggleMute() => SetMuted(!IsMuted);

    public IReadOnlyList<FfToastMessage> Toasts
    {
        get
        {
            lock (_sync)
            {
                return _toasts.ToList();
            }
        }
    }

    public void ShowSuccess(string message, int durationMs = 3500) =>
        Show(message, FfToastSeverity.Success, durationMs);

    public void ShowInfo(string message, int durationMs = 3500) =>
        Show(message, FfToastSeverity.Info, durationMs);

    public void ShowWarning(string message, int durationMs = 4500) =>
        Show(message, FfToastSeverity.Warning, durationMs);

    public void ShowError(string message, int durationMs = 5500) =>
        Show(message, FfToastSeverity.Error, durationMs);

    public Guid ShowActionable(
        string message,
        FfToastSeverity severity,
        string actionLabel,
        Action onAction,
        string? secondaryLabel = null,
        Action? onSecondary = null,
        int durationMs = 9000)
    {
        var id = Guid.NewGuid();
        var toast = new FfToastMessage(id, message, severity, actionLabel, onAction, secondaryLabel, onSecondary, durationMs);
        AddInternal(toast, durationMs);
        return id;
    }

    public Guid ShowUndoable(
        string message,
        FfToastSeverity severity,
        Action onUndo,
        Action? onCommit = null,
        string undoLabel = "Отменить",
        int durationMs = 5500)
    {
        var id = Guid.NewGuid();
        var toast = new FfToastMessage(
            id,
            message,
            severity,
            ActionLabel: undoLabel,
            OnAction: onUndo,
            DurationMs: durationMs,
            OnCommit: onCommit);
        AddInternal(toast, durationMs);
        return id;
    }

    public void Show(string message, FfToastSeverity severity = FfToastSeverity.Info, int durationMs = 3500)
    {
        var toast = new FfToastMessage(Guid.NewGuid(), message, severity, DurationMs: durationMs);
        AddInternal(toast, durationMs);
    }

    public void CancelAndDismiss(Guid id, Action? action = null)
    {
        bool removed;
        CancellationTokenSource? cts = null;
        lock (_sync)
        {
            removed = _toasts.RemoveAll(t => t.Id == id) > 0;
            if (_timers.Remove(id, out var existing))
            {
                cts = existing;
            }
        }

        cts?.Cancel();
        cts?.Dispose();

        if (removed)
        {
            Changed?.Invoke();
        }

        action?.Invoke();
    }

    public void Dismiss(Guid id)
    {
        List<FfToastMessage> removed;
        CancellationTokenSource? cts = null;
        lock (_sync)
        {
            removed = [.. _toasts.Where(t => t.Id == id)];
            if (removed.Count > 0)
            {
                _toasts.RemoveAll(t => t.Id == id);
            }
            if (_timers.Remove(id, out var existing))
            {
                cts = existing;
            }
        }

        cts?.Cancel();
        cts?.Dispose();

        if (removed.Count > 0)
        {
            Changed?.Invoke();
            foreach (var item in removed)
            {
                item.OnCommit?.Invoke();
            }
        }
    }

    private void AddInternal(FfToastMessage toast, int durationMs)
    {
        FfToastMessage? evicted = null;
        CancellationTokenSource? evictedCts = null;
        CancellationTokenSource? cts = null;
        lock (_sync)
        {
            _toasts.Add(toast);
            if (_toasts.Count > 4)
            {
                evicted = _toasts[0];
                _toasts.RemoveAt(0);
                if (_timers.Remove(evicted.Id, out var oldCts))
                {
                    evictedCts = oldCts;
                }
            }

            if (durationMs > 0)
            {
                cts = new CancellationTokenSource();
                _timers[toast.Id] = cts;
            }
        }

        evictedCts?.Cancel();
        evictedCts?.Dispose();
        evicted?.OnCommit?.Invoke();

        Changed?.Invoke();

        if (!IsMuted)
        {
            SoundRequested?.Invoke(toast.Severity);
        }

        if (cts != null)
        {
            _ = AutoDismissAsync(toast.Id, durationMs, cts.Token);
        }
    }

    private async Task AutoDismissAsync(Guid id, int durationMs, CancellationToken token)
    {
        try
        {
            await Task.Delay(durationMs, token);
            if (!token.IsCancellationRequested)
            {
                Dismiss(id);
            }
        }
        catch (TaskCanceledException)
        {
        }
    }

    public void Dispose()
    {
        List<CancellationTokenSource> timers;
        List<FfToastMessage> pendingCommits;
        lock (_sync)
        {
            timers = [.. _timers.Values];
            pendingCommits = [.. _toasts.Where(t => t.OnCommit is not null)];
            _timers.Clear();
            _toasts.Clear();
        }

        foreach (var cts in timers)
        {
            cts.Cancel();
            cts.Dispose();
        }

        foreach (var item in pendingCommits)
        {
            try
            {
                item.OnCommit?.Invoke();
            }
            catch
            {
            }
        }
    }
}
