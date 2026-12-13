using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.State;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

[Collection("StaticState")]
public class TaskListStateTests : IntegrationTestBase
{
    private ServiceProvider BuildProvider()
    {
        ServiceCollection services = new();
        services.AddSingleton<ITaskRepository>(TaskRepo);
        services.AddSingleton<ITagRepository>(TagRepo);
        services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        return services.BuildServiceProvider();
    }

    private TaskListState CreateState(ServiceProvider provider) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), NotificationService);

    [Fact]
    public void Configure_LoadsRepositoryTasks_AppliesFiltersSortAndPagination()
    {
        var tagA = TagRepo.GetOrCreate("Работа");
        var condA = ConditionRepo.GetOrCreate("Офис");

        var t1 = new TaskItemBuilder().WithId(101).WithTitle("Альфа отчёт").WithEstimatedMinutes(5).WithStatus(TaskStatus.Planned).Build();
        t1.Tags.Add(new TaskTag { TaskId = 101, TagId = tagA.Id });
        var t2 = new TaskItemBuilder().WithId(102).WithTitle("Бета письмо").WithEstimatedMinutes(45).WithStatus(TaskStatus.Blocked).Build();
        t2.Conditions.Add(new TaskCondition { TaskId = 102, ConditionId = condA.Id });
        var t3 = new TaskItemBuilder().WithId(103).WithTitle("Гамма архив").WithEstimatedMinutes(900).WithStatus(TaskStatus.Completed).Build();

        TaskRepo.Add(t1);
        TaskRepo.Add(t2);
        TaskRepo.Add(t3);

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(defaultFilter: null, customTaskSource: null, showFilters: true, showPagination: true);

        sut.DisplayedTasks.Select(t => t.Id).Should().BeEquivalentTo([101, 102]);
        sut.AvailableTags.Should().ContainSingle(t => t.Id == tagA.Id);
        sut.AvailableConditions.Should().ContainSingle(c => c.Id == condA.Id);
        sut.HasActiveFilters.Should().BeFalse();

        sut.SetSearchQuery("Альфа");
        sut.HasActiveFilters.Should().BeTrue();
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(101);

        sut.SetSearchQuery(string.Empty);
        sut.SetDurationFilter(DurationFilter.Medium);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(102);

        sut.SetDurationFilter(DurationFilter.All);
        sut.SetSelectedTagIds([0]);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(102);

        sut.SetSelectedTagIds([]);
        sut.SetSelectedConditionIds([0]);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(101);

        sut.SetSelectedConditionIds([]);
        sut.SetSelectedStatuses([TaskStatus.Completed]);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(103);
    }

    [Fact]
    public void SetOnlyFavorites_FiltersFavoriteTasksAndUpdatesHasActiveFilters()
    {
        var fav = new TaskItemBuilder().WithId(301).WithTitle("Избранная").WithFavorite(true).WithStatus(TaskStatus.Planned).Build();
        var normal = new TaskItemBuilder().WithId(302).WithTitle("Обычная").WithFavorite(false).WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(fav);
        TaskRepo.Add(normal);

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(defaultFilter: null, customTaskSource: null, showFilters: true, showPagination: true);

        sut.DisplayedTasks.Select(t => t.Id).Should().BeEquivalentTo([301, 302]);

        sut.SetOnlyFavorites(true);
        sut.HasActiveFilters.Should().BeTrue();
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(301);

        sut.SetOnlyFavorites(false);
        sut.HasActiveFilters.Should().BeFalse();
        sut.DisplayedTasks.Select(t => t.Id).Should().BeEquivalentTo([301, 302]);
    }

    [Fact]
    public void CustomTaskSource_FiltersSortsAndClampsPage()
    {
        var t1 = new TaskItemBuilder().WithId(201).WithTitle("Задача 1").WithComplexity(30).WithStatus(TaskStatus.Planned).Build();
        var t2 = new TaskItemBuilder().WithId(202).WithTitle("Задача 2").WithComplexity(10).WithStatus(TaskStatus.Planned).Build();
        var t3 = new TaskItemBuilder().WithId(203).WithTitle("Задача 3").WithComplexity(20).WithStatus(TaskStatus.Planned).Build();
        List<TaskItem> source = [t1, t2, t3];

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(null, () => source, showFilters: true, showPagination: true);

        sut.SetSortType(SortType.ComplexityAsc);
        sut.SetPageSize(2);
        sut.TotalCount.Should().Be(3);
        sut.TotalPages.Should().Be(2);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(202, 203);

        sut.SetPage(2);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(201);

        // Удаляем элемент, чтобы 2-я страница опустела и должна была откатиться на 1-ю
        source.Remove(t1);
        sut.Refresh();
        sut.CurrentPage.Should().Be(1);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(202, 203);
    }

    [Fact]
    public void DateRangeAndHideWithDates_AndDisplayMode_UpdateStateCorrectly()
    {
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var manualToday = new TaskItemBuilder().WithId(301).WithTitle("Ручная").WithScheduledDate(today, DateSource.Manual).Build();
        var flexTomorrow = new TaskItemBuilder().WithId(302).WithTitle("Гибкая").WithScheduledDate(tomorrow, DateSource.AutoFlexible).Build();
        TaskRepo.Add(manualToday);
        TaskRepo.Add(flexTomorrow);

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(null, null, showFilters: true, showPagination: true);

        sut.SetDateRange(new DateRangeFilter(today, today));
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(301);

        sut.SetDateRange(new DateRangeFilter(null, null));
        sut.DateRange.Should().BeNull();
        sut.SetHideWithDates(true);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(302);

        sut.SetDisplayMode(DisplayMode.Compact);
        sut.DisplayMode.Should().Be(DisplayMode.Compact);
    }

    [Fact]
    public void NotificationService_RefreshesAndRaisesStateChanged_UntilDisposed()
    {
        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(new TaskListFilter { Type = TaskListFilterType.All }, null, showFilters: false, showPagination: false);

        var notifications = 0;
        sut.StateChanged += () => notifications++;

        var added = new TaskItemBuilder().WithId(401).WithTitle("Из уведомления").Build();
        TaskRepo.Add(added);
        notifications.Should().BeGreaterThanOrEqualTo(1);
        sut.DisplayedTasks.Should().ContainSingle(t => t.Id == 401);

        var countBeforeDispose = notifications;
        sut.Dispose();
        sut.Dispose(); // идемпотентность

        NotificationService.NotifyTasksChanged();
        notifications.Should().Be(countBeforeDispose);
    }

    [Fact]
    public void Dispose_ClearsDisplayedTasksTagsAndConditions()
    {
        var tagA = TagRepo.GetOrCreate("Дом");
        var condA = ConditionRepo.GetOrCreate("Тихо");
        var t1 = new TaskItemBuilder().WithId(501).WithTitle("Задача").WithStatus(TaskStatus.Planned).Build();
        t1.Tags.Add(new TaskTag { TaskId = 501, TagId = tagA.Id });
        t1.Conditions.Add(new TaskCondition { TaskId = 501, ConditionId = condA.Id });
        TaskRepo.Add(t1);

        using var provider = BuildProvider();
        var sut = CreateState(provider);
        sut.Configure(null, null, showFilters: true, showPagination: true);

        sut.DisplayedTasks.Should().ContainSingle();
        sut.AvailableTags.Should().ContainSingle();
        sut.AvailableConditions.Should().ContainSingle();

        sut.Dispose();

        sut.DisplayedTasks.Should().BeEmpty();
        sut.AvailableTags.Should().BeEmpty();
        sut.AvailableConditions.Should().BeEmpty();
    }

    [Fact]
    public void CustomTaskSource_OnTasksChanged_DefersInvocationUntilFlushPendingRefresh()
    {
        var t1 = new TaskItemBuilder().WithId(601).WithTitle("Первая").WithStatus(TaskStatus.Planned).Build();
        var t2 = new TaskItemBuilder().WithId(602).WithTitle("Вторая").WithStatus(TaskStatus.Planned).Build();
        List<TaskItem> source = [t1];
        var sourceCalls = 0;

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(null, () =>
        {
            sourceCalls++;
            return source;
        }, showFilters: false, showPagination: false);

        sourceCalls.Should().Be(1);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(601);

        var stateChangedCount = 0;
        sut.StateChanged += () => stateChangedCount++;

        source.Add(t2);
        NotificationService.NotifyTasksChanged();

        stateChangedCount.Should().Be(1);
        sourceCalls.Should().Be(1, "источник не должен вызываться синхронно на потоке уведомлений");
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(601);

        sut.FlushPendingRefresh();

        sourceCalls.Should().Be(2);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(601, 602);

        // Повторный вызов без новых уведомлений не перезагружает данные
        sut.FlushPendingRefresh();
        sourceCalls.Should().Be(2);

        // После Dispose FlushPendingRefresh становится no-op
        NotificationService.NotifyTasksChanged();
        sut.Dispose();
        sut.FlushPendingRefresh();
        sourceCalls.Should().Be(2);
    }

    [Fact]
    public void TaskFilterEvaluator_DateRangeEnd_IncludesTasksWithNonMidnightTime()
    {
        var day = TodoDay.Today.ToDateTime().Date;
        var withEveningTime = new TaskItemBuilder()
            .WithId(701)
            .WithTitle("Вечерняя")
            .WithScheduledDate(day.AddHours(18).AddMinutes(30), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();

        var filtered = TaskFilterEvaluator.ApplySearchAndFilters(
            [withEveningTime],
            string.Empty,
            new DateRangeFilter(day, day),
            null,
            DurationFilter.All,
            [],
            hideWithDates: false);

        filtered.Should().ContainSingle(t => t.Id == 701);
    }
}
