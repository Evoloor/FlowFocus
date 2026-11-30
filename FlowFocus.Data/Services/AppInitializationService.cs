using FlowFocus.Core.Services;

namespace FlowFocus.Data.Services;

/// <summary>
/// Координирует неблокирующую фоновую инициализацию БД при запуске приложения.
/// </summary>
public sealed class AppInitializationService(IServiceProvider serviceProvider) : IAppInitializationService
{
    private readonly object _lock = new();
    private Task? _initializationTask;
    private volatile bool _isInitialized;

    public bool IsInitialized => _isInitialized;

    public Task InitializationTask => _initializationTask ?? Task.CompletedTask;

    public void Start()
    {
        if (_isInitialized) return;

        lock (_lock)
        {
            if (_isInitialized || _initializationTask != null) return;

            _initializationTask = Task.Run(() =>
            {
                serviceProvider.InitializeDatabase();
                _isInitialized = true;
            });
        }
    }

    public void MarkInitialized()
    {
        lock (_lock)
        {
            _isInitialized = true;
            _initializationTask ??= Task.CompletedTask;
        }
    }
}
