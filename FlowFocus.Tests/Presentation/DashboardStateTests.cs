using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.State;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class DashboardStateTests : IntegrationTestBase
{
    private ServiceProvider BuildProvider()
    {
        ServiceCollection services = new();
        services.AddSingleton<ITaskRepository>(TaskRepo);
        services.AddSingleton<ITagRepository>(TagRepo);
        services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        return services.BuildServiceProvider();
    }

    private DashboardState CreateState(ServiceProvider provider) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new DashboardAnalyticsService(),
            NotificationService);

    [Fact]
    public async Task LoadAsync_LoadsTasksTagsConditionsAndMetrics_AndRaisesStateChanged()
    {
        var tag = TagRepo.GetOrCreate("Учёба");
        var cond = ConditionRepo.GetOrCreate("Ноутбук");

        var t1 = new TaskItemBuilder().WithId(10).WithTitle("Первая").WithStatus(TaskStatus.Planned).WithEstimatedMinutes(30).Build();
        t1.Tags.Add(new TaskTag { TaskId = 10, TagId = tag.Id });
        t1.Conditions.Add(new TaskCondition { TaskId = 10, ConditionId = cond.Id });

        var t2 = new TaskItemBuilder().WithId(11).WithTitle("Вторая").WithStatus(TaskStatus.Completed).WithEstimatedMinutes(15).Build();
        TaskRepo.Add(t1);
        TaskRepo.Add(t2);

        await using var provider = BuildProvider();
        using var sut = CreateState(provider);
        var stateChangedCount = 0;
        sut.StateChanged += () => stateChangedCount++;

        sut.IsLoading.Should().BeTrue();
        await sut.LoadAsync();

        sut.IsLoading.Should().BeFalse();
        stateChangedCount.Should().Be(1);
        sut.Metrics.TotalTasksCount.Should().Be(2);
        sut.Metrics.FilteredCount.Should().Be(2);
        sut.Tags.Should().ContainSingle(t => t.Id == tag.Id);
        sut.TagTaskCounts[tag.Id].Should().Be(1);
        sut.UntaggedTaskCount.Should().Be(1);
        sut.Conditions.Should().ContainSingle(c => c.Id == cond.Id);
        sut.ConditionTaskCounts[cond.Id].Should().Be(1);
    }

    [Fact]
    public async Task FilterSetters_RecalculateMetricsSynchronously()
    {
        var t1 = new TaskItemBuilder().WithId(20).WithTitle("Активная").WithStatus(TaskStatus.Planned).WithEstimatedMinutes(45).Build();
        var t2 = new TaskItemBuilder().WithId(21).WithTitle("Завершённая").WithStatus(TaskStatus.Completed).WithEstimatedMinutes(15).Build();
        TaskRepo.Add(t1);
        TaskRepo.Add(t2);

        await using var provider = BuildProvider();
        using var sut = CreateState(provider);
        await sut.LoadAsync();

        var initialFilter = sut.Filter;

        sut.SetFilter(new DashboardFilter { Scope = EntityScopeType.Active });
        sut.Filter.Should().NotBeSameAs(initialFilter);
        sut.Metrics.FilteredCount.Should().Be(1);

        var filterBeforeAggregation = sut.Filter;
        sut.SetAggregationMode(DashboardAggregationMode.TimeMinutes);
        sut.Filter.Should().NotBeSameAs(filterBeforeAggregation);
        filterBeforeAggregation.AggregationMode.Should().Be(DashboardAggregationMode.TaskCount);
        sut.Metrics.AggregationMode.Should().Be(DashboardAggregationMode.TimeMinutes);
        sut.Metrics.FilteredTotalTimeMinutes.Should().Be(45);

        var filterBeforeDateRange = sut.Filter;
        sut.SetDateRange(DateRangeMode.AllTime);
        sut.Filter.Should().NotBeSameAs(filterBeforeDateRange);
        sut.Filter.DateRange.Should().Be(DateRangeMode.AllTime);
    }

    [Fact]
    public async Task NotificationService_TriggersReload_UntilDisposed()
    {
        await using var provider = BuildProvider();
        using var sut = CreateState(provider);
        await sut.LoadAsync();
        sut.Metrics.TotalTasksCount.Should().Be(0);

        TaskCompletionSource reloaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.StateChanged += () => reloaded.TrySetResult();

        TaskRepo.Add(new TaskItemBuilder().WithId(30).WithTitle("Новая").Build());
        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
        sut.Metrics.TotalTasksCount.Should().Be(1);

        var notificationsAfterFirstReload = 0;
        sut.StateChanged += () => notificationsAfterFirstReload++;

        sut.Dispose();
        sut.Dispose();

        NotificationService.NotifyTasksChanged();
        await Task.Delay(50);
        notificationsAfterFirstReload.Should().Be(0);
    }
}
