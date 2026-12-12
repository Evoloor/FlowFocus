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
    Action? OnSecondary = null);

public sealed class FfToastService : IDisposable
{
    private readonly List<FfToastMessage> _toasts = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _timers = [];
    private readonly object _sync = new();

    public event Action? Changed;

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
        var toast = new FfToastMessage(id, message, severity, actionLabel, onAction, secondaryLabel, onSecondary);
        AddInternal(toast, durationMs);
        return id;
    }

    public void Show(string message, FfToastSeverity severity = FfToastSeverity.Info, int durationMs = 3500)
    {
        var toast = new FfToastMessage(Guid.NewGuid(), message, severity);
        AddInternal(toast, durationMs);
    }

    public void Dismiss(Guid id)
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
    }

    private void AddInternal(FfToastMessage toast, int durationMs)
    {
        CancellationTokenSource? cts = null;
        lock (_sync)
        {
            _toasts.Add(toast);
            if (_toasts.Count > 4)
            {
                var oldest = _toasts[0];
                _toasts.RemoveAt(0);
                if (_timers.Remove(oldest.Id, out var oldCts))
                {
                    oldCts.Cancel();
                    oldCts.Dispose();
                }
            }

            if (durationMs > 0)
            {
                cts = new CancellationTokenSource();
                _timers[toast.Id] = cts;
            }
        }

        Changed?.Invoke();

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
        lock (_sync)
        {
            timers = _timers.Values.ToList();
            _timers.Clear();
            _toasts.Clear();
        }

        foreach (var cts in timers)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }
}
