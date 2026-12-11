using FlowFocus.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Presentation.State;

/// <summary>
/// Фабрика покомпонентных состояний с явным управлением временем жизни без удержания в DI-контейнере.
/// </summary>
public interface IPresentationStateFactory
{
    TaskListState CreateTaskListState();
    DashboardState CreateDashboardState();
}

public sealed class PresentationStateFactory(
    IServiceScopeFactory scopeFactory,
    IServiceProvider serviceProvider,
    INotificationService notificationService) : IPresentationStateFactory
{
    public TaskListState CreateTaskListState() =>
        new(scopeFactory, notificationService);

    public DashboardState CreateDashboardState()
    {
        var analyticsService = serviceProvider.GetRequiredService<IDashboardAnalyticsService>();
        return new DashboardState(scopeFactory, analyticsService, notificationService);
    }
}
