using System.Globalization;
using Bunit;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Presentation.Models;
using FlowFocus.Tests.Builders;
using FlowFocus.UI;
using FlowFocus.UI.Components.Primitives;
using FlowFocus.UI.Components.TaskCard;
using FlowFocus.UI.Components.Tasks;
using FlowFocus.UI.Pages;
using FlowFocus.UI.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Collection("StaticState")]
public class TaskCardUiTests : IntegrationTestBase
{
    [Fact]
    public async Task FfTaskCard_WhenTaskHasManualDate_RendersScheduledDateAndManualIcon()
    {
        await using BunitContext ctx = new();

        var futureDate = TodoDay.Today.AddDays(5).ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(400)
            .WithTitle("Обычная задача")
            .WithScheduledDate(futureDate, DateSource.Manual)
            .Build();

        var cut = ctx.Render<FfTaskCard>(parameters => parameters
            .Add(p => p.Task, task)
            .Add(p => p.ReferenceDay, TodoDay.Today));

        var temporal = cut.Find(".ff-temporal");
        temporal.GetAttribute("title").Should().Contain("Дата задана вручную");
        temporal.TextContent.Should().Contain(futureDate.ToString("dd.MM", CultureInfo.InvariantCulture));
        cut.FindComponents<FfIcon>().Select(i => i.Instance.Name).Should().Contain(FfIconName.Pin);
    }

    [Fact]
    public async Task FfTaskCard_RendersDistinctDateSourceIconsAndTooltips_ForAllDateSourcesAndBugFallback()
    {
        await using BunitContext ctx = new();
        var date = TodoDay.Today.Tomorrow.ToDateTime();

        var autoFlexTask = new TaskItemBuilder()
            .WithId(401)
            .WithScheduledDate(date, DateSource.AutoFlexible)
            .Build();
        var cutFlex = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, autoFlexTask).Add(x => x.ReferenceDay, TodoDay.Today));
        cutFlex.Find(".ff-temporal").GetAttribute("title").Should().Contain("Авто-распределение");
        cutFlex.FindComponents<FfIcon>().Select(i => i.Instance.Name).Should().Contain(FfIconName.CalendarSync);

        var recurringTask = new TaskItemBuilder()
            .WithId(402)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .Build();
        var cutRec = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, recurringTask).Add(x => x.ReferenceDay, TodoDay.Today));
        cutRec.Find(".ff-temporal").GetAttribute("title").Should().Contain("расписанию повторения");
        cutRec.FindComponents<FfIcon>().Select(i => i.Instance.Name).Should().Contain(FfIconName.Repeat);

        var target = new TaskItemBuilder()
            .WithId(403)
            .WithTitle("Подписать договор")
            .WithScheduledDate(date, DateSource.Manual)
            .WithStatus(TaskStatus.Blocked)
            .Build();
        var pulledBlocker = new TaskItemBuilder()
            .WithId(404)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        pulledBlocker.Relations.Add(new TaskRelation
        {
            SourceTaskId = pulledBlocker.Id,
            TargetTaskId = target.Id,
            TargetTask = target,
            Type = RelationType.Blocks
        });
        var cutBlocker = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, pulledBlocker).Add(x => x.ReferenceDay, TodoDay.Today));
        cutBlocker.Find(".ff-temporal").GetAttribute("title").Should().Contain("Подписать договор");
        cutBlocker.FindComponents<FfIcon>().Select(i => i.Instance.Name).Should().Contain(FfIconName.Link2);

        var anomalyTask = new TaskItemBuilder()
            .WithId(405)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var cutAnomaly = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, anomalyTask).Add(x => x.ReferenceDay, TodoDay.Today));
        cutAnomaly.Find(".ff-temporal").GetAttribute("title").Should().Contain("Неожиданный источник даты");
        cutAnomaly.FindComponents<FfIcon>().Select(i => i.Instance.Name).Should().Contain(FfIconName.AlertTriangle);
    }

    [Fact]
    public async Task FfTaskCard_RendersInvertedPrefixAndBlockingBadgesCorrectly()
    {
        ExternalCondition activeCond = new() { Id = 1, Name = "Гости", IsActive = true };
        ExternalCondition inactiveCond = new() { Id = 2, Name = "Дождь", IsActive = false };

        var task = new TaskItemBuilder().WithId(542).WithTitle("Тест чипов").Build();
        task.Conditions.Add(new() { ConditionId = 1, Condition = activeCond, RequireActive = false });
        task.Conditions.Add(new() { ConditionId = 2, Condition = inactiveCond, RequireActive = false });

        await using BunitContext ctx = new();
        var cut = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, task));

        var blockingBadge = cut.Find(".ff-badge--cond-blocking");
        blockingBadge.TextContent.Should().Contain("НЕ: Гости");
        blockingBadge.TextContent.Should().NotContain("вкл.").And.NotContain("выкл.");
        blockingBadge.GetAttribute("title").Should().Contain("вкл.");

        var okBadge = cut.Find(".ff-badge--cond-ok");
        okBadge.TextContent.Should().Contain("НЕ: Дождь");
        okBadge.TextContent.Should().NotContain("вкл.").And.NotContain("выкл.");
        okBadge.GetAttribute("title").Should().Contain("выкл.");
    }

    [Fact]
    public async Task FfTaskListWorkspace_WithTagsAndConditions_RendersFiltersSuccessfully()
    {
        var tag = TagRepo.GetOrCreate("Тег1");
        var cond = ConditionRepo.GetOrCreate("Условие1");
        var task = new TaskItemBuilder().WithId(540).WithTitle("Задача фильтра").WithStatus(TaskStatus.Planned).Build();
        task.Tags.Add(new() { TaskId = task.Id, TagId = tag.Id });
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = cond.Id });
        TaskRepo.Add(task);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings());

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.ShowFilters, true)
            .Add(p => p.ShowQuickAdd, false));

        cut.FindAll("button").First(b => b.TextContent.Contains("Фильтры")).Click();

        cut.Find("button[aria-label='Фильтр по тегам']").Click();
        cut.Markup.Should().Contain("Тег1");
        cut.Markup.Should().Contain("Без тегов");
        cut.Markup.Should().Contain("Выбрать все");

        cut.Find("button[aria-label='Фильтр по внешним условиям']").Click();
        cut.Markup.Should().Contain("Условие1");
        cut.Markup.Should().Contain("Без условий");
    }

    [Fact]
    public async Task FfTaskListWorkspace_UncheckingOptimisticCompletedTask_CancelsPendingToastCommit()
    {
        var task = new TaskItemBuilder()
            .WithId(550)
            .WithTitle("Задача с отменой")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings());

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var toastService = listCtx.Services.GetRequiredService<FfToastService>();
        var coordinator = listCtx.Services.GetRequiredService<FfWorkspaceCoordinator>();

        var cut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Today })
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowInactiveToggle, true)
            .Add(p => p.ShowQuickAdd, false));

        // Включаем "Неактивные", чтобы оптимистически завершённая задача оставалась в списке
        cut.Find(".ff-switch input[type='checkbox']").Change(true);

        // Первый клик: оптимистическое завершение + undoable тост
        cut.Find("button[aria-label='Отметить выполненной']").Click();
        coordinator.IsPendingCompleted(task.Id).Should().BeTrue();
        toastService.Toasts.Should().ContainSingle();

        // Второй клик: снятие галочки должно отменить pending toast commit
        cut.Find("button[aria-label='Вернуть в план']").Click();
        coordinator.IsPendingCompleted(task.Id).Should().BeFalse();
        toastService.Toasts.Should().BeEmpty();
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public async Task FfTaskListWorkspace_BudgetPills_ExcludePendingHiddenTasks()
    {
        var task1 = new TaskItemBuilder()
            .WithId(551)
            .WithTitle("Первая на сегодня")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithEstimatedMinutes(30)
            .WithComplexity(5)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var task2 = new TaskItemBuilder()
            .WithId(552)
            .WithTitle("Вторая на сегодня")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithEstimatedMinutes(45)
            .WithComplexity(10)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task1);
        TaskRepo.Add(task2);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings { DailyTaskLimit = 10, DailyTimeLimit = 480, DailyComplexityLimit = 100 });

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Today })
            .Add(p => p.PageTitleText, "Сегодня")
            .Add(p => p.ShowDailyBudget, true)
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowQuickAdd, false));

        cut.Find(".ff-header-budget").TextContent.Should().Contain("2 / 10");

        // Откладываем первую задачу с сегодня — она сразу исключается из плашек бюджета
        cut.FindAll("button[aria-label='Отложить задачу']")[0].Click();
        cut.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Не сегодня")).Click();
        cut.Find(".ff-header-budget").TextContent.Should().Contain("1 / 10");

        // Откладываем вторую — она уходит с сегодня и плашки бюджета скрываются
        cut.Find("button[aria-label='Отложить задачу']").Click();
        cut.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Не сегодня")).Click();
        cut.FindAll(".ff-header-budget").Should().BeEmpty();
    }

    [Fact]
    public async Task FfTaskListWorkspace_TodayBudgetPills_IncludeCompletedToday_AndExcludeOtherDaysAndIrrelevant()
    {
        var today = TodoDay.Today.ToDateTime();
        var yesterday = TodoDay.Today.AddDays(-1).ToDateTime();

        // 1. Активная на сегодня — учитывается
        TaskRepo.Add(new TaskItemBuilder()
            .WithId(561)
            .WithTitle("Активная на сегодня")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(30)
            .WithComplexity(10)
            .WithStatus(TaskStatus.Planned)
            .Build());

        // 2. Выполненная сегодня (и запланированная на сегодня) — учитывается
        TaskRepo.Add(new TaskItemBuilder()
            .WithId(562)
            .WithTitle("Выполненная сегодня по плану")
            .WithScheduledDate(today, DateSource.Manual)
            .WithCompletedDate(today)
            .WithEstimatedMinutes(45)
            .WithComplexity(20)
            .WithStatus(TaskStatus.Completed)
            .Build());

        // 3. Выполненная сегодня (была запланирована на вчера) — учитывается в сегодняшнем лимите
        TaskRepo.Add(new TaskItemBuilder()
            .WithId(563)
            .WithTitle("Выполненная сегодня из вчера")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithCompletedDate(today)
            .WithEstimatedMinutes(15)
            .WithComplexity(5)
            .WithStatus(TaskStatus.Completed)
            .Build());

        // 4. Ложный кейс: запланирована на сегодня, но выполнена вчера — НЕ должна учитываться сегодня
        TaskRepo.Add(new TaskItemBuilder()
            .WithId(564)
            .WithTitle("Выполненная вчера")
            .WithScheduledDate(today, DateSource.Manual)
            .WithCompletedDate(yesterday)
            .WithEstimatedMinutes(60)
            .WithComplexity(30)
            .WithStatus(TaskStatus.Completed)
            .Build());

        // 5. Ложный кейс: неактуальная на сегодня — НЕ должна учитываться
        TaskRepo.Add(new TaskItemBuilder()
            .WithId(565)
            .WithTitle("Неактуальная на сегодня")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(20)
            .WithComplexity(15)
            .WithStatus(TaskStatus.Irrelevant)
            .Build());

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings { DailyTaskLimit = 10, DailyTimeLimit = 480, DailyComplexityLimit = 100 });

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Today })
            .Add(p => p.ContextDay, TodoDay.Today)
            .Add(p => p.PageTitleText, "Сегодня")
            .Add(p => p.ShowDailyBudget, true)
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowQuickAdd, false));

        var budgetText = cut.Find(".ff-header-budget").TextContent;
        budgetText.Should().Contain("3 / 10");
        budgetText.Should().Contain("1 ч 30 мин / 8 ч");
        budgetText.Should().Contain("35 / 100");

        // Завершаем единственную активную задачу (pending-completed): список видимых пуст, но лимиты остаются 3 / 10
        cut.Find("button[aria-label='Отметить выполненной']").Click();
        var budgetAfterComplete = cut.Find(".ff-header-budget").TextContent;
        budgetAfterComplete.Should().Contain("3 / 10");
        budgetAfterComplete.Should().Contain("1 ч 30 мин / 8 ч");
        budgetAfterComplete.Should().Contain("35 / 100");
    }

    [Fact]
    public async Task FfTaskListWorkspace_TodayBudgetPills_IgnoreSearchFilter_AndTomorrowExcludesCompletedToday()
    {
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        TaskRepo.Add(new TaskItemBuilder()
            .WithId(571)
            .WithTitle("Купить молоко")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(30)
            .WithComplexity(10)
            .WithStatus(TaskStatus.Planned)
            .Build());

        TaskRepo.Add(new TaskItemBuilder()
            .WithId(572)
            .WithTitle("Позвонить")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithCompletedDate(today)
            .WithEstimatedMinutes(45)
            .WithComplexity(20)
            .WithStatus(TaskStatus.Completed)
            .Build());

        TaskRepo.Add(new TaskItemBuilder()
            .WithId(573)
            .WithTitle("План на завтра")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithEstimatedMinutes(25)
            .WithComplexity(15)
            .WithStatus(TaskStatus.Planned)
            .Build());

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings { DailyTaskLimit = 10, DailyTimeLimit = 480, DailyComplexityLimit = 100 });

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        // На «Сегодня» поиск не должен искажать картину лимитов
        var todayCut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Today })
            .Add(p => p.ContextDay, TodoDay.Today)
            .Add(p => p.PageTitleText, "Сегодня")
            .Add(p => p.ShowDailyBudget, true)
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowQuickAdd, false));

        todayCut.Find("input[aria-label='Поиск задач']").Input("несуществующий запрос");
        var todayBudget = todayCut.Find(".ff-header-budget").TextContent;
        todayBudget.Should().Contain("2 / 10");
        todayBudget.Should().Contain("1 ч 15 мин / 8 ч");
        todayBudget.Should().Contain("30 / 100");

        // На «Завтра» досрочно выполненная сегодня задача не должна занимать завтрашний лимит
        var tomorrowCut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Tomorrow })
            .Add(p => p.ContextDay, TodoDay.Today.Tomorrow)
            .Add(p => p.PageTitleText, "Завтра")
            .Add(p => p.ShowDailyBudget, true)
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowQuickAdd, false));

        var tomorrowBudget = tomorrowCut.Find(".ff-header-budget").TextContent;
        tomorrowBudget.Should().Contain("1 / 10");
        tomorrowBudget.Should().Contain("25 мин / 8 ч");
        tomorrowBudget.Should().Contain("15 / 100");
    }

    [Fact]
    public async Task FfTaskListWorkspace_DeferredToastCommit_UpdatesTaskBeforeClearingPendingFlag()
    {
        var task = new TaskItemBuilder()
            .WithId(553)
            .WithTitle("Отложенное завершение")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings());

        await using BunitContext listCtx = new();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddFlowFocusUi();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var toastService = listCtx.Services.GetRequiredService<FfToastService>();
        var coordinator = listCtx.Services.GetRequiredService<FfWorkspaceCoordinator>();

        var cut = listCtx.Render<FfTaskListWorkspace>(parameters => parameters
            .Add(p => p.DefaultFilter, new TaskListFilter { Type = TaskListFilterType.Today })
            .Add(p => p.ShowFilters, false)
            .Add(p => p.ShowQuickAdd, false));

        cut.FindAll(".ff-task-card").Should().ContainSingle();

        cut.Find("button[aria-label='Отметить выполненной']").Click();
        coordinator.IsPendingCompleted(task.Id).Should().BeTrue();
        cut.FindAll(".ff-task-card").Should().BeEmpty();

        TaskStatus? statusWhenPendingCleared = null;
        coordinator.StateChanged += () =>
        {
            if (!coordinator.IsPendingCompleted(task.Id))
            {
                statusWhenPendingCleared = TaskRepo.GetById(task.Id)?.Status;
            }
        };

        var toastId = toastService.Toasts.Single().Id;
        toastService.Dismiss(toastId);

        statusWhenPendingCleared.Should().Be(TaskStatus.Completed);
        cut.FindAll(".ff-task-card").Should().BeEmpty();
    }

    [Fact]
    public void FfToastService_MutedChanged_FiresOnlyWhenMuteStateChanges()
    {
        using var toastService = new FfToastService();
        var mutedChangedCount = 0;
        toastService.MutedChanged += () => mutedChangedCount++;

        var id = toastService.ShowUndoable("Тест", FfToastSeverity.Info, () => { });
        toastService.Dismiss(id);
        mutedChangedCount.Should().Be(0);

        toastService.ToggleMute();
        mutedChangedCount.Should().Be(1);

        toastService.SetMuted(true);
        mutedChangedCount.Should().Be(1);

        toastService.ToggleMute();
        mutedChangedCount.Should().Be(2);
    }

    [Fact]
    public async Task SnoozePopover_ContextualItems_TomorrowBacklogSnoozedAndNotConfigured()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var today = TodoDay.Today;
        var tomorrow = today.Tomorrow.ToDateTime();

        // 1. Задача на завтра -> пункт "Не завтра", нет "Не сегодня"
        var tomorrowTask = new TaskItemBuilder()
            .WithId(801)
            .WithTitle("На завтра")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .Build();
        var cutTomorrow = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, tomorrowTask));
        cutTomorrow.Find("button[aria-label='Отложить задачу']").Click();
        var tomorrowItems = cutTomorrow.FindAll(".ff-snooze-item").Select(e => e.TextContent).ToList();
        tomorrowItems.Should().Contain(t => t.Contains("Не завтра"));
        tomorrowItems.Should().NotContain(t => t.Contains("Не сегодня"));

        // 2. Задача в бэклоге без даты -> нет ни "Не сегодня", ни "Не завтра"
        var backlogTask = new TaskItemBuilder()
            .WithId(802)
            .WithTitle("Бэклог")
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .Build();
        var cutBacklog = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, backlogTask));
        cutBacklog.Find("button[aria-label='Отложить задачу']").Click();
        var backlogItems = cutBacklog.FindAll(".ff-snooze-item").Select(e => e.TextContent).ToList();
        backlogItems.Should().NotContain(t => t.Contains("Не сегодня"));
        backlogItems.Should().NotContain(t => t.Contains("Не завтра"));
        backlogItems.Should().Contain(t => t.Contains("Выбрать дату"));

        // 3. Отложенная задача -> "Снять отсрочку" вызывает OnUnsnooze
        var snoozedTask = new TaskItemBuilder()
            .WithId(803)
            .WithTitle("Отложенная")
            .WithSnooze(today.AddDays(3).ToDateTime(), isActive: true)
            .Build();
        TaskItem? unsnoozed = null;
        var cutSnoozed = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, snoozedTask)
            .Add(x => x.OnUnsnooze, EventCallback.Factory.Create<TaskItem>(this, t => unsnoozed = t)));
        cutSnoozed.Find("button[aria-label='Отложить задачу']").Click();
        cutSnoozed.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Снять отсрочку")).Click();
        unsnoozed.Should().BeSameAs(snoozedTask);

        // 4. Ненастроенная задача -> прямая кнопка "Неактуально" без выпадающего меню
        var notConfiguredTask = new TaskItemBuilder()
            .WithId(804)
            .WithTitle("Черновик")
            .WithStatus(TaskStatus.NotConfigured)
            .Build();
        TaskItem? markedIrrelevant = null;
        var cutNotConfigured = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, notConfiguredTask)
            .Add(x => x.OnMakeIrrelevant, EventCallback.Factory.Create<TaskItem>(this, t => markedIrrelevant = t)));
        cutNotConfigured.FindAll("button[aria-label='Отложить задачу']").Should().BeEmpty();
        cutNotConfigured.Find("button[aria-label='Сделать неактуальной']").Click();
        markedIrrelevant.Should().BeSameAs(notConfiguredTask);
    }

    [Fact]
    public async Task SnoozePopover_ExactManualMode_UnlocksTodayAndInvokesMoveToDate()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var today = TodoDay.Today;
        var tomorrow = today.Tomorrow.ToDateTime();

        var tomorrowTask = new TaskItemBuilder()
            .WithId(805)
            .WithTitle("Перенос на сегодня")
            .WithScheduledDate(tomorrow, DateSource.AutoFlexible)
            .Build();

        DateTime? movedTo = null;
        var cut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, tomorrowTask)
            .Add(x => x.OnMoveToDate, EventCallback.Factory.Create<(TaskItem Task, DateTime TargetDate)>(this, a => movedTo = a.TargetDate)));

        cut.Find("button[aria-label='Отложить задачу']").Click();
        cut.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Выбрать дату")).Click();

        // Сначала сегодня заблокировано для режима "Отложить до"
        var todayBtn = cut.Find(".ff-cal-day.is-today");
        todayBtn.HasAttribute("disabled").Should().BeTrue();

        // Включаем "Ровно в этот день" -> сегодня разблокируется
        cut.Find(".ff-snooze-custom input[type='checkbox']").Change(true);
        todayBtn = cut.Find(".ff-cal-day.is-today");
        todayBtn.HasAttribute("disabled").Should().BeFalse();

        todayBtn.Click();
        cut.FindAll(".ff-snooze-custom button").First(b => b.TextContent.Contains("Перенести на")).Click();

        movedTo.Should().NotBeNull();
        movedTo!.Value.Date.Should().Be(today.ToDateTime().Date);
    }

    [Fact]
    public async Task SnoozePopover_ComputesPlacementBeforeOpening_AndClosesFromOutside()
    {
        await using var ctx = new BunitContext();
        var module = ctx.JSInterop.SetupModule("./_content/FlowFocus.UI/js/ff-sound.js");
        module.Setup<bool>("shouldOpenUpward", _ => true).SetResult(true);
        module.SetupVoid("registerOutsideClick", _ => true).SetVoidResult();
        module.SetupVoid("unregisterOutsideClick", _ => true).SetVoidResult();

        var task = new TaskItemBuilder()
            .WithId(806)
            .WithTitle("Нижняя карточка")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .Build();

        var cut = ctx.Render<FfSnoozePopover>(p => p.Add(x => x.Task, task));
        cut.FindAll(".ff-snooze-menu").Should().BeEmpty();

        await cut.Find("button[aria-label='Отложить задачу']").ClickAsync();

        var menu = cut.Find(".ff-snooze-menu");
        menu.ClassList.Should().Contain("ff-snooze-menu--up");

        await cut.Instance.CloseFromOutsideAsync();
        cut.FindAll(".ff-snooze-menu").Should().BeEmpty();
    }

    [Fact]
    public async Task SearchInput_IsHiddenOnTodayAndTomorrowPages_AndVisibleOnAllTasksAndNotConfiguredPages()
    {
        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(new UserSettings());

        await using BunitContext ctx = new();
        ctx.Services.AddPresentationLayer();
        ctx.Services.AddFlowFocusUi();
        ctx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        ctx.Services.AddSingleton<ITagRepository>(TagRepo);
        ctx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        ctx.Services.AddSingleton<ISettingsRepository>(settingsRepo);
        ctx.Services.AddSingleton<INotificationService>(NotificationService);
        ctx.Services.AddSingleton<IPlannerService>(PlannerService);
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        var todayCut = ctx.Render<TodayPage>();
        todayCut.FindAll("input[aria-label='Поиск задач']").Should().BeEmpty();

        var tomorrowCut = ctx.Render<TomorrowPage>();
        tomorrowCut.FindAll("input[aria-label='Поиск задач']").Should().BeEmpty();

        var allTasksCut = ctx.Render<AllTasksPage>();
        allTasksCut.FindAll("input[aria-label='Поиск задач']").Should().ContainSingle();

        var notConfiguredCut = ctx.Render<NotConfiguredPage>();
        notConfiguredCut.FindAll("input[aria-label='Поиск задач']").Should().ContainSingle();
    }

    [Fact]
    public async Task FfTaskCard_RelatedTaskChips_AreInteractiveButtonsAndInvokeNavigation()
    {
        await using BunitContext ctx = new();

        var blocker = new TaskItemBuilder().WithId(851).WithTitle("Блокер").Build();
        var related = new TaskItemBuilder().WithId(852).WithTitle("Связанная").Build();
        var main = new TaskItemBuilder()
            .WithId(853)
            .WithTitle("Основная")
            .WithInverseRelation(blocker, RelationType.Blocks)
            .WithRelation(related, RelationType.RelatedTo)
            .Build();

        TaskItem? navigatedTarget = null;
        var cut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, main)
            .Add(x => x.OnNavigateToRelatedTask, EventCallback.Factory.Create<TaskItem>(this, t => navigatedTarget = t)));

        cut.Find("article#task-card-853").Should().NotBeNull();

        var relButtons = cut.FindAll("button.ff-rel-chip--interactive");
        relButtons.Should().HaveCount(2);

        cut.FindAll("button.ff-rel-chip--interactive").First(b => b.TextContent.Contains("Блокер")).Click();
        navigatedTarget.Should().BeSameAs(blocker);

        cut.FindAll("button.ff-rel-chip--interactive").First(b => b.TextContent.Contains("Связанная")).Click();
        navigatedTarget.Should().BeSameAs(related);
    }
}
