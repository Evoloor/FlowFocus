using FlowFocus.Core;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Presentation.State;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Tests.Presentation;

public class PresentationStateFactoryTests : IntegrationTestBase
{
    private ServiceProvider BuildProvider(bool includeAnalytics = true)
    {
        ServiceCollection services = new();
        services.AddPresentationLayer();
        services.AddSingleton<ITaskRepository>(TaskRepo);
        services.AddSingleton<ITagRepository>(TagRepo);
        services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        services.AddSingleton<ISettingsRepository>(SettingsRepo);
        services.AddSingleton<INotificationService>(NotificationService);
        if (includeAnalytics)
        {
            services.AddSingleton<IDashboardAnalyticsService>(new DashboardAnalyticsService());
        }

        return services.BuildServiceProvider();
    }

    [Fact]
    public void CreateTaskListState_ReturnsIndependentInstances_AndDoesNotRequireAnalyticsService()
    {
        using var provider = BuildProvider(includeAnalytics: false);
        var factory = provider.GetRequiredService<IPresentationStateFactory>();

        using var first = factory.CreateTaskListState();
        using var second = factory.CreateTaskListState();

        first.Should().NotBeSameAs(second);

        first.Dispose();

        var secondNotifications = 0;
        second.StateChanged += () => secondNotifications++;
        second.Configure(null, null, showFilters: false, showPagination: false);

        NotificationService.NotifyTasksChanged();
        secondNotifications.Should().Be(1);
    }

    [Fact]
    public async Task CreateDashboardState_ReturnsIndependentInstances()
    {
        await using var provider = BuildProvider(includeAnalytics: true);
        var factory = provider.GetRequiredService<IPresentationStateFactory>();

        using var first = factory.CreateDashboardState();
        using var second = factory.CreateDashboardState();

        first.Should().NotBeSameAs(second);

        first.Dispose();
        await second.LoadAsync();
        second.IsLoading.Should().BeFalse();
    }
}
