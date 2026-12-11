using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Presentation.State;

/// <summary>
/// Общее состояние оболочки приложения: настройки приватности и счётчик ненастроенных задач.
/// </summary>
public sealed class ShellState : IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly INotificationService _notificationService;
    private readonly object _syncRoot = new();
    private bool _disposed;

    public ShellState(
        IServiceScopeFactory scopeFactory,
        INotificationService notificationService)
    {
        _scopeFactory = scopeFactory;
        _notificationService = notificationService;

        RefreshSettingsCore();
        RefreshNotConfiguredCountCore();

        _notificationService.OnSettingsChanged += OnSettingsChanged;
        _notificationService.OnTasksChanged += OnTasksChanged;
    }

    public UserSettings? Settings { get; private set; }
    public int NotConfiguredCount { get; private set; }

    public event Action? SettingsChanged;
    public event Action? NotConfiguredCountChanged;

    private void OnSettingsChanged()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        RefreshSettingsCore();

        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        SettingsChanged?.Invoke();
    }

    private void OnTasksChanged()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        RefreshNotConfiguredCountCore();

        lock (_syncRoot)
        {
            if (_disposed) return;
        }

        NotConfiguredCountChanged?.Invoke();
    }

    private void RefreshSettingsCore()
    {
        using var scope = _scopeFactory.CreateScope();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        var loaded = settingsRepo.GetUserSettings();

        lock (_syncRoot)
        {
            if (_disposed) return;
            Settings = loaded;
        }
    }

    private void RefreshNotConfiguredCountCore()
    {
        using var scope = _scopeFactory.CreateScope();
        var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
        var count = taskRepo.GetNotConfiguredCount();

        lock (_syncRoot)
        {
            if (_disposed) return;
            NotConfiguredCount = count;
        }
    }

    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_disposed) return;
            _disposed = true;
            Settings = null;
        }

        _notificationService.OnSettingsChanged -= OnSettingsChanged;
        _notificationService.OnTasksChanged -= OnTasksChanged;
        SettingsChanged = null;
        NotConfiguredCountChanged = null;
    }
}
