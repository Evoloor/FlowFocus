namespace FlowFocus.Core.Services;

/// <summary>
/// Сервис координации фоновой инициализации БД при запуске приложения
/// </summary>
public interface IAppInitializationService
{
    bool IsInitialized { get; }
    Task InitializationTask { get; }
    void Start();
    void MarkInitialized();
}
