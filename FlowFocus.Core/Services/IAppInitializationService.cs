using FlowFocus.Core.Models;

namespace FlowFocus.Core.Services;

/// <summary>
/// Сервис координации фоновой инициализации БД при запуске приложения
/// </summary>
public interface IAppInitializationService
{
    bool IsInitialized { get; }
    Task InitializationTask { get; }
    IReadOnlyList<AppliedPriorityEscalation> StartupEscalations { get; }
    void Start();
    void MarkInitialized();
    void RecordStartupEscalations(IReadOnlyList<AppliedPriorityEscalation> escalations);
    IReadOnlyList<AppliedPriorityEscalation> ConsumeStartupEscalations();
}
