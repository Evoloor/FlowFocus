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
    public void DateRangeAndDateTypeFilter_AndDisplayMode_UpdateStateCorrectly()
    {
        var today = TodoDay.Today.ToDateTime().Date;
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime().Date;
        var lastMonth = today.AddDays(-30);

        var manualToday = new TaskItemBuilder().WithId(301).WithTitle("Ручная").WithScheduledDate(today, DateSource.Manual).WithCreatedDate(lastMonth).Build();
        var flexTomorrow = new TaskItemBuilder().WithId(302).WithTitle("Гибкая").WithScheduledDate(tomorrow, DateSource.AutoFlexible).WithCreatedDate(lastMonth).Build();
        var autoFixed = new TaskItemBuilder().WithId(303).WithTitle("Автофикс").WithScheduledDate(tomorrow, DateSource.AutoFixed).WithCreatedDate(lastMonth).Build();
        var recurring = new TaskItemBuilder().WithId(304).WithTitle("Повтор").WithRecurrence(RecurrenceType.EveryN, 1).WithScheduledDate(tomorrow, DateSource.AutoFixed).WithCreatedDate(lastMonth).Build();
        TaskRepo.Add(manualToday);
        TaskRepo.Add(flexTomorrow);
        TaskRepo.Add(autoFixed);
        TaskRepo.Add(recurring);

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(null, null, showFilters: true, showPagination: true);

        // По умолчанию выбран режим «Свободные» (Flexible) и не считается активным фильтром
        sut.DateTypeFilter.Should().Be(DateTypeFilter.Flexible);
        sut.HasActiveFilters.Should().BeFalse();
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(302);

        sut.SetDateTypeFilter(DateTypeFilter.All);
        sut.HasActiveFilters.Should().BeTrue();
        sut.DisplayedTasks.Select(t => t.Id).Should().BeEquivalentTo([301, 302, 303, 304]);

        sut.SetDateTypeFilter(DateTypeFilter.AutoFixedNonRecurring);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(303);

        sut.SetDateTypeFilter(DateTypeFilter.Recurring);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(304);

        sut.SetDateTypeFilter(DateTypeFilter.Manual);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(301);

        sut.SetDateTypeFilter(DateTypeFilter.All);
        sut.SetDateRange(new DateRangeFilter(today, today));
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(301);

        sut.SetDateRange(new DateRangeFilter(null, null));
        sut.DateRange.Should().BeNull();
        sut.SetDateTypeFilter(DateTypeFilter.Flexible);
        sut.HasActiveFilters.Should().BeFalse();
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
            dateTypeFilter: DateTypeFilter.All);

        filtered.Should().ContainSingle(t => t.Id == 701);
    }

    [Fact]
    public void DateRangeFilter_MatchesAnyUserDateConsistently_AndRejectsCrossFieldBoundaryMatch()
    {
        var baseDay = new DateTime(2026, 9, 10);
        var inRangeDay = new DateTime(2026, 9, 15);
        var beforeRange = new DateTime(2026, 9, 1);
        var afterRange = new DateTime(2026, 9, 25);

        var byScheduled = new TaskItemBuilder().WithId(801).WithTitle("По Scheduled").WithScheduledDate(inRangeDay, DateSource.Manual).WithCreatedDate(beforeRange).Build();
        var byCompleted = new TaskItemBuilder().WithId(802).WithTitle("По Completed").WithScheduledDate(beforeRange, DateSource.Manual).WithCompletedDate(inRangeDay).WithCreatedDate(beforeRange).Build();
        var byCreated = new TaskItemBuilder().WithId(803).WithTitle("По Created").WithScheduledDate(afterRange, DateSource.Manual).WithCreatedDate(inRangeDay.AddHours(14)).Build();
        var byIrrelevant = new TaskItemBuilder().WithId(804).WithTitle("По Irrelevant").WithScheduledDate(beforeRange, DateSource.Manual).WithIrrelevantDate(inRangeDay).WithCreatedDate(beforeRange).Build();
        // Ложный кейс: CreatedDate < From, ScheduledDate > To -> ни одна дата целиком не попадает в [10.09..20.09]
        var crossFieldOut = new TaskItemBuilder().WithId(805).WithTitle("Разброс дат").WithScheduledDate(afterRange, DateSource.Manual).WithCreatedDate(beforeRange).Build();

        TaskRepo.Add(byScheduled);
        TaskRepo.Add(byCompleted);
        TaskRepo.Add(byCreated);
        TaskRepo.Add(byIrrelevant);
        TaskRepo.Add(crossFieldOut);

        var range = new DateRangeFilter(baseDay, new DateTime(2026, 9, 20));

        // Проверка SQL-фильтра (TaskPageQueryBuilder)
        var sqlResult = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            DateStart = range.Start,
            DateEnd = range.End,
            DateTypeFilter = DateTypeFilter.All
        });
        sqlResult.Items.Select(t => t.Id).Should().BeEquivalentTo([801, 802, 803, 804]);

        // Проверка in-memory фильтра (TaskFilterEvaluator)
        var memResult = TaskFilterEvaluator.ApplySearchAndFilters(
            [byScheduled, byCompleted, byCreated, byIrrelevant, crossFieldOut],
            string.Empty,
            range,
            null,
            DurationFilter.All,
            [],
            dateTypeFilter: DateTypeFilter.All).ToList();
        memResult.Select(t => t.Id).Should().BeEquivalentTo([801, 802, 803, 804]);
    }

    [Fact]
    public void IrrelevantDate_Lifecycle_SetsOnMarkIrrelevant_AndClearsOnRestoreOrStatusChange()
    {
        var task = new TaskItemBuilder().WithId(810).WithTitle("Неактуальная").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(task);

        TaskRepo.MarkIrrelevant(810);
        var marked = TaskRepo.GetById(810);
        marked.Should().NotBeNull();
        marked!.Status.Should().Be(TaskStatus.Irrelevant);
        marked.IrrelevantDate.Should().Be(TodoDay.Today.ToDateTime());

        TaskRepo.RestoreFromIrrelevant(810);
        var restored = TaskRepo.GetById(810);
        restored.Should().NotBeNull();
        restored!.Status.Should().NotBe(TaskStatus.Irrelevant);
        restored.IrrelevantDate.Should().BeNull();
    }

    [Fact]
    public void TodayPreset_WithShowInactive_UsesCompletedDateOnlyForCompleted_AndExcludesCompletedEarly()
    {
        var today = TodoDay.Today.ToDateTime();
        var twoDaysAgo = TodoDay.Today.AddDays(-2).ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        // Завершена заранее (2 дня назад), но ScheduledDate = сегодня -> НЕ должна всплывать сегодня
        var completedEarly = new TaskItemBuilder()
            .WithId(821)
            .WithTitle("Выполнена заранее")
            .WithScheduledDate(today, DateSource.Manual)
            .WithCompletedDate(twoDaysAgo)
            .Build();

        // Завершена сегодня (была запланирована на завтра) -> ДОЛЖНА показаться сегодня
        var completedToday = new TaskItemBuilder()
            .WithId(822)
            .WithTitle("Выполнена сегодня")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithCompletedDate(today)
            .Build();

        // Активная на сегодня -> ДОЛЖНА показаться
        var activeToday = new TaskItemBuilder()
            .WithId(823)
            .WithTitle("Активная на сегодня")
            .WithScheduledDate(today, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();

        // Переведена в неактуальные 2 дня назад, ScheduledDate = сегодня -> НЕ должна всплывать сегодня
        var irrelevantEarlier = new TaskItemBuilder()
            .WithId(824)
            .WithTitle("Неактуальна ранее")
            .WithScheduledDate(today, DateSource.Manual)
            .WithIrrelevantDate(twoDaysAgo)
            .Build();

        // Переведена в неактуальные сегодня (без ScheduledDate) -> ДОЛЖНА показаться сегодня
        var irrelevantToday = new TaskItemBuilder()
            .WithId(825)
            .WithTitle("Неактуальна сегодня")
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithIrrelevantDate(today)
            .Build();

        TaskRepo.Add(completedEarly);
        TaskRepo.Add(completedToday);
        TaskRepo.Add(activeToday);
        TaskRepo.Add(irrelevantEarlier);
        TaskRepo.Add(irrelevantToday);

        // SQL (TaskPageQueryBuilder)
        var sqlInactiveOn = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            Preset = TaskListPreset.Today,
            ShowInactive = true
        });
        sqlInactiveOn.Items.Select(t => t.Id).Should().BeEquivalentTo([822, 823, 825]);

        var sqlInactiveOff = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            Preset = TaskListPreset.Today,
            ShowInactive = false
        });
        sqlInactiveOff.Items.Select(t => t.Id).Should().Equal(823);

        // In-memory (TaskFilterEvaluator)
        List<TaskItem> all = [completedEarly, completedToday, activeToday, irrelevantEarlier, irrelevantToday];
        var memInactiveOn = TaskFilterEvaluator.ApplyDefaultFilter(all, new TaskListFilter { Type = TaskListFilterType.Today }, showInactive: true);
        memInactiveOn.Select(t => t.Id).Should().BeEquivalentTo([822, 823, 825]);

        var memInactiveOff = TaskFilterEvaluator.ApplyDefaultFilter(all, new TaskListFilter { Type = TaskListFilterType.Today }, showInactive: false);
        memInactiveOff.Select(t => t.Id).Should().Equal(823);
    }

    [Fact]
    public void TryNavigateToTask_FindsTargetPage_AndBroadensIncompatibleFiltersOnAllTasks()
    {
        var t1 = new TaskItemBuilder().WithId(901).WithTitle("Задача 1").WithComplexity(10).WithScheduledDate(null, DateSource.AutoFlexible).Build();
        var t2 = new TaskItemBuilder().WithId(902).WithTitle("Задача 2").WithComplexity(20).WithScheduledDate(null, DateSource.AutoFlexible).Build();
        var t3 = new TaskItemBuilder().WithId(903).WithTitle("Задача 3 ручная").WithComplexity(30).WithScheduledDate(TodoDay.Today.AddDays(5).ToDateTime(), DateSource.Manual).Build();
        TaskRepo.Add(t1);
        TaskRepo.Add(t2);
        TaskRepo.Add(t3);

        using var provider = BuildProvider();
        using var sut = CreateState(provider);
        sut.Configure(new TaskListFilter { Type = TaskListFilterType.All }, null, showFilters: true, showPagination: true);
        sut.SetSortType(SortType.ComplexityAsc);
        sut.SetPageSize(2);

        // Изначально t3 скрыта фильтром DateTypeFilter.Flexible
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(901, 902);

        var found = sut.TryNavigateToTask(903, allowBroadenFilters: true);
        found.Should().BeTrue();
        sut.DateTypeFilter.Should().Be(DateTypeFilter.All);
        sut.CurrentPage.Should().Be(2);
        sut.DisplayedTasks.Select(t => t.Id).Should().Equal(903);
    }
}
