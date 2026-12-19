using Bunit;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Tests.Builders;
using FlowFocus.UI;
using FlowFocus.UI.Components.Editor;
using FlowFocus.UI.Components.Primitives;
using FlowFocus.UI.Components.TaskCard;
using FlowFocus.UI.Components.Tasks;
using FlowFocus.UI.Components.Workflows;
using FlowFocus.UI.Layout;
using FlowFocus.UI.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Collection("StaticState")]
public class TaskInspectorUiTests : IntegrationTestBase
{
    private BunitContext CreateContext()
    {
        var ctx = new BunitContext();
        ctx.Services.AddPresentationLayer();
        ctx.Services.AddFlowFocusUi();

        var tagSessionService = Substitute.For<ITagSessionService>();
        tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([]);
        tagSessionService.GetSuggestedConditions(Arg.Any<int>()).Returns([]);

        ctx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        ctx.Services.AddSingleton<ISettingsRepository>(SettingsRepo);
        ctx.Services.AddSingleton<IPriorityRepository>(PriorityRepo);
        ctx.Services.AddSingleton<ITagRepository>(TagRepo);
        ctx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        ctx.Services.AddSingleton(tagSessionService);
        ctx.Services.AddSingleton<IPlannerService>(PlannerService);
        ctx.Services.AddSingleton<INotificationService>(NotificationService);
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        return ctx;
    }

    [Fact]
    public async Task TaskInspector_InlineSubtaskAccordion_EditsAndSavesWithoutNestedModal()
    {
        await using var ctx = CreateContext();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenCreateTask("Родительская задача");

        var cut = ctx.Render<FfTaskInspector>();

        // Добавляем черновик подзадачи
        var subInput = cut.Find("input[aria-label='Название новой подзадачи']");
        subInput.Input("Шаг 1");
        cut.FindAll("button").First(b => b.TextContent.Contains("Добавить") && b.Closest(".ff-editor-section")!.TextContent.Contains("Подзадачи")).Click();

        cut.Markup.Should().Contain("Шаг 1");

        // Раскрываем inline-редактор подзадачи (никакого второго диалога нет)
        cut.Find("button[aria-label='Редактировать подзадачу']").Click();
        cut.FindAll(".ff-subtask-editor-item__inline").Should().HaveCount(1);
        cut.FindAll(".ff-dialog-backdrop").Should().BeEmpty();

        var inlineTitle = cut.Find(".ff-subtask-editor-item__inline input[type='text']");
        inlineTitle.Input("Шаг 1 обновлён");
        cut.FindAll(".ff-subtask-editor-item__inline button").First(b => b.TextContent.Contains("Применить")).Click();

        cut.Markup.Should().Contain("Шаг 1 обновлён");
    }

    [Fact]
    public async Task TaskInspector_TwoStepSave_ShowsInlineConfirmationForPastDate()
    {
        await using var ctx = CreateContext();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenCreateTask("Прошлая задача");

        var cut = ctx.Render<FfTaskInspector>();

        // Открываем стеклянный DatePicker, переходим на прошлый месяц и выбираем день
        cut.Find("button[aria-label='Дата назначения']").Click();
        cut.Find("button[aria-label='Предыдущий месяц']").Click();
        cut.FindAll(".ff-cal-day").First(b => !b.HasAttribute("disabled") && b.TextContent.Trim() == "10").Click();

        // Первый клик показывает inline-подтверждение в футере, без отдельной модалки
        cut.FindAll("button").First(b => b.TextContent.Contains("Создать задачу")).Click();

        cut.FindAll("[data-testid='inspector-inline-confirm']").Should().HaveCount(1);
        cut.FindAll(".ff-dialog-backdrop").Should().BeEmpty();

        // Подтверждаем сохранение
        cut.FindAll("[data-testid='inspector-inline-confirm'] button")
            .First(b => b.TextContent.Contains("Подтвердить и сохранить"))
            .Click();

        var saved = TaskRepo.GetAll().Single(t => t.Title == "Прошлая задача");
        saved.Status.Should().Be(TaskStatus.Completed);
    }

    [Fact]
    public async Task TaskCard_PrivacyMode_MasksTitleAndAllowsLocalReveal()
    {
        await using var ctx = new BunitContext();
        var task = new TaskItemBuilder()
            .WithId(77)
            .WithTitle("Личный секрет")
            .WithHideUnderSpoiler(true)
            .Build();

        var cut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, task)
            .Add(x => x.HideTaskTitlesDefault, true));

        cut.Find(".ff-card-title").TextContent.Should().NotContain("Личный секрет");

        cut.Find("button[aria-label='Показать название']").Click();
        cut.Find(".ff-card-title").TextContent.Should().Contain("Личный секрет");
    }

    [Fact]
    public async Task MainLayout_DisplaysNotConfiguredBadge_OnlyWhenPositive()
    {
        await using var ctx = CreateContext();
        var ncTask = new TaskItemBuilder().WithTitle("Черновик 1").WithStatus(TaskStatus.NotConfigured).Build();
        TaskRepo.Add(ncTask);

        var cut = ctx.Render<FfMainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        cut.Find("[data-testid='not-configured-badge']").TextContent.Trim().Should().Be("1");
    }

    [Fact]
    public async Task MainLayout_ShowsStartupEscalationToastOnce_WhenStartupEscalationsRecorded()
    {
        await using var ctx = CreateContext();
        var appInit = new FlowFocus.Data.Services.AppInitializationService(ctx.Services);
        appInit.RecordStartupEscalations([new AppliedPriorityEscalation(10, "Сдать налоги", 1, "Критический")]);
        ctx.Services.AddSingleton<IAppInitializationService>(appInit);

        var toastService = ctx.Services.GetRequiredService<FfToastService>();

        _ = ctx.Render<FfMainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));

        toastService.Toasts.Should().ContainSingle(t =>
            t.Message.Contains("Сдать налоги") && t.Message.Contains("Критический"));
        appInit.StartupEscalations.Should().BeEmpty();

        // Повторный рендер layout не дублирует стартовое уведомление
        _ = ctx.Render<FfMainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        toastService.Toasts.Should().HaveCount(1);
    }

    [Fact]
    public async Task TaskCard_ContextDayToday_HidesRedundantTodayLabel_WhileKeepingTooltip()
    {
        await using var ctx = new BunitContext();
        var task = new TaskItemBuilder()
            .WithId(88)
            .WithTitle("На сегодня")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .Build();

        var cut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, task)
            .Add(x => x.ReferenceDay, TodoDay.Today)
            .Add(x => x.ContextDay, TodoDay.Today));

        var temporal = cut.Find(".ff-temporal");
        temporal.TextContent.Trim().Should().NotContain("Сегодня");
        temporal.GetAttribute("title").Should().Contain("Сегодня");
        temporal.GetAttribute("title").Should().Contain("Дата задана вручную");
    }

    [Fact]
    public async Task TaskListWorkspace_SearchAndFavoritesToggle_UpdateDisplayedTasksImmediately()
    {
        await using var ctx = CreateContext();
        var favTask = new TaskItemBuilder().WithId(91).WithTitle("Важная цель").WithFavorite(true).WithStatus(TaskStatus.Planned).Build();
        var regularTask = new TaskItemBuilder().WithId(92).WithTitle("Обычное дело").WithFavorite(false).WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(favTask);
        TaskRepo.Add(regularTask);

        var cut = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowFilters, true));
        cut.FindAll(".ff-task-card").Should().HaveCount(2);

        // Toggle Favorites filter
        cut.Find("button[aria-label='Только избранные']").Click();
        cut.FindAll(".ff-task-card").Should().HaveCount(1);
        cut.Markup.Should().Contain("Важная цель");
        cut.Markup.Should().NotContain("Обычное дело");

        // Reset filters restores both
        cut.FindAll("button").First(b => b.TextContent.Contains("Сбросить")).Click();
        cut.FindAll(".ff-task-card").Should().HaveCount(2);

        // Live search updates workspace immediately
        cut.Find("input[aria-label='Поиск задач']").Input("Обычное");
        cut.FindAll(".ff-task-card").Should().HaveCount(1);
        cut.Markup.Should().Contain("Обычное дело");
    }

    [Fact]
    public async Task TaskCard_TitleDoesNotOpenEdit_SpoilerTitleRevealsOnClick_AndNoDateBadgeHidden()
    {
        await using var ctx = new BunitContext();
        var normalTask = new TaskItemBuilder()
            .WithId(101)
            .WithTitle("Без срока")
            .WithScheduledDate(null)
            .Build();

        TaskItem? edited = null;
        var normalCut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, normalTask)
            .Add(x => x.OnEdit, EventCallback.Factory.Create<TaskItem>(this, t => edited = t)));

        normalCut.FindAll(".ff-temporal").Should().BeEmpty();
        normalCut.Markup.Should().NotContain("Без даты");
        normalCut.FindAll(".ff-card-title-btn").Should().BeEmpty();
        normalCut.Find(".ff-card-title").HasAttribute("onclick").Should().BeFalse();
        edited.Should().BeNull();

        normalCut.Find("button[aria-label='Редактировать задачу']").Click();
        edited.Should().BeSameAs(normalTask);

        var spoilerTask = new TaskItemBuilder()
            .WithId(102)
            .WithTitle("Тайная задача")
            .WithHideUnderSpoiler(true)
            .Build();

        var spoilerCut = ctx.Render<FfTaskCard>(p => p
            .Add(x => x.Task, spoilerTask)
            .Add(x => x.HideTaskTitlesDefault, true)
            .Add(x => x.OnEdit, EventCallback.Factory.Create<TaskItem>(this, t => edited = t)));

        spoilerCut.Find(".ff-card-title").TextContent.Should().NotContain("Тайная задача");
        spoilerCut.Find(".ff-card-title-btn--spoiler").Click();
        spoilerCut.Find(".ff-card-title").TextContent.Should().Contain("Тайная задача");
    }

    [Fact]
    public void ToastService_MuteToggle_ControlsSoundRequestedEvent()
    {
        var toast = new FfToastService();
        var requested = new List<FfToastSeverity>();
        toast.SoundRequested += severity => requested.Add(severity);

        toast.ShowSuccess("Готово");
        requested.Should().ContainSingle().Which.Should().Be(FfToastSeverity.Success);

        toast.ToggleMute();
        toast.IsMuted.Should().BeTrue();
        toast.ShowWarning("Тишина");
        requested.Should().HaveCount(1);

        toast.ToggleMute();
        toast.IsMuted.Should().BeFalse();
        toast.ShowError("Снова со звуком");
        requested.Should().HaveCount(2);
        requested[1].Should().Be(FfToastSeverity.Error);
    }

    [Fact]
    public async Task TaskListWorkspace_AllTasksPagination_SwitchesPagesAndPageSize()
    {
        await using var ctx = CreateContext();
        for (var i = 1; i <= 12; i++)
        {
            TaskRepo.Add(new TaskItemBuilder()
                .WithId(200 + i)
                .WithTitle($"Задача {i}")
                .WithStatus(TaskStatus.Planned)
                .Build());
        }

        var cut = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowPagination, true));
        var pagination = cut.Find("[data-testid='task-pagination']");
        pagination.TextContent.Should().Contain("Показано 1–12 из 12");

        cut.Find("button.ff-dropdown__trigger[aria-label='Задач на странице']").Click();
        cut.FindAll("[data-testid='task-pagination'] button.ff-dropdown__item")
            .First(b => b.TextContent.Trim() == "10")
            .Click();

        cut.FindAll(".ff-task-card").Should().HaveCount(10);
        cut.Find("[data-testid='task-pagination']").TextContent.Should().Contain("Показано 1–10 из 12");

        cut.FindAll("[data-testid='task-pagination'] button.ff-page-btn")
            .First(b => b.TextContent.Trim() == "2")
            .Click();

        cut.FindAll(".ff-task-card").Should().HaveCount(2);
        cut.Find("[data-testid='task-pagination']").TextContent.Should().Contain("Показано 11–12 из 12");
    }

    [Fact]
    public async Task TaskListWorkspace_GridMode_BalancesTallCardWithMultipleShortCards()
    {
        await using var ctx = CreateContext();

        var tallTask = new TaskItemBuilder()
            .WithId(301)
            .WithTitle("Большая карточка с длинным названием, которое переносится на две строки")
            .WithDescription(new string('А', 420))
            .WithEscalation(1, DateTime.UtcNow.AddDays(3))
            .WithEscalation(2, DateTime.UtcNow.AddDays(5))
            .WithSubtask(new SubtaskItem { Id = 1, Title = "Шаг 1" })
            .WithSubtask(new SubtaskItem { Id = 2, Title = "Шаг 2" })
            .WithSubtask(new SubtaskItem { Id = 3, Title = "Шаг 3" })
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(tallTask);

        for (var i = 1; i <= 4; i++)
        {
            TaskRepo.Add(new TaskItemBuilder()
                .WithId(310 + i)
                .WithTitle($"Короткая {i}")
                .WithDescription(null)
                .WithEstimatedMinutes(null)
                .WithComplexity(null)
                .WithInterest(null)
                .WithStatus(TaskStatus.Planned)
                .Build());
        }

        var cut = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowFilters, true));
        cut.Find("button[aria-label='Сетка']").Click();

        var cols = cut.FindAll(".ff-masonry__col");
        cols.Should().HaveCount(2);
        cols[0].QuerySelectorAll(".ff-task-card").Should().HaveCount(1);
        cols[0].TextContent.Should().Contain("Большая карточка");
        cols[1].QuerySelectorAll(".ff-task-card").Should().HaveCount(4);
    }

    [Fact]
    public void ToastService_UndoableToast_UndoSkipsCommit_AndDismissRunsCommit()
    {
        using var toast = new FfToastService();
        var undone = 0;
        var committed = 0;

        var id1 = toast.ShowUndoable("Удалено", FfToastSeverity.Info, () => undone++, () => committed++);
        toast.Toasts.Should().ContainSingle(t => t.DurationMs == 5500 && t.ActionLabel == "Отменить");
        toast.CancelAndDismiss(id1, toast.Toasts.Single().OnAction);
        toast.Toasts.Should().BeEmpty();
        undone.Should().Be(1);
        committed.Should().Be(0);

        var id2 = toast.ShowUndoable("Удалено", FfToastSeverity.Info, () => undone++, () => committed++);
        toast.Dismiss(id2);
        toast.Toasts.Should().BeEmpty();
        committed.Should().Be(1);
    }

    [Fact]
    public async Task TaskListWorkspace_UndoCompleteRecurringTask_DoesNotCreateNextCopy()
    {
        await using var ctx = CreateContext();
        var recurring = new TaskItemBuilder()
            .WithId(350)
            .WithTitle("Ежедневная привычка")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(recurring);

        var workspace = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowFilters, false));
        var toasts = ctx.Render<FfToastHost>();

        workspace.Find("button[aria-label='Отметить выполненной']").Click();
        workspace.FindAll(".ff-task-card").Should().BeEmpty();
        toasts.Find(".ff-toast__progress-bar").Should().NotBeNull();

        toasts.FindAll("button").First(b => b.TextContent.Contains("Отменить")).Click();
        toasts.FindAll(".ff-toast").Should().BeEmpty();

        workspace.FindAll(".ff-task-card").Should().HaveCount(1);
        TaskRepo.GetAll().Should().ContainSingle(t => t.Id == 350 && t.Status == TaskStatus.Planned);
    }

    [Fact]
    public async Task TaskListWorkspace_SnoozePopover_MarksIrrelevantWithUndo_AndInspectorDeletesWithConfirmation()
    {
        await using var ctx = CreateContext();
        var task = new TaskItemBuilder()
            .WithId(360)
            .WithTitle("На обработку")
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var workspace = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowFilters, true));
        var toasts = ctx.Render<FfToastHost>();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();

        // Карточка больше не содержит кнопку удаления; неактуальность доступна из попапа «Отложить» без подтверждения
        workspace.FindAll("button[aria-label='Удалить задачу']").Should().BeEmpty();
        workspace.Find("button[aria-label='Отложить задачу']").Click();
        workspace.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Неактуально")).Click();

        TaskRepo.GetById(360)!.Status.Should().Be(TaskStatus.Irrelevant);
        workspace.FindAll(".ff-task-card").Should().BeEmpty();

        // Отмена возвращает задачу
        toasts.FindAll("button").First(b => b.TextContent.Contains("Отменить")).Click();
        TaskRepo.GetById(360)!.Status.Should().Be(TaskStatus.Planned);
        workspace.FindAll(".ff-task-card").Should().HaveCount(1);

        // Удаление находится внутри инспектора и требует подтверждения
        workspace.Find("button[aria-label='Редактировать задачу']").Click();
        coordinator.EditingTask!.Id.Should().Be(360);
        var inspector = ctx.Render<FfTaskInspector>();
        inspector.Find("button[aria-label='Удалить задачу']").Click();
        inspector.Find("[data-testid='inspector-delete-confirm']").Should().NotBeNull();
        inspector.FindAll("[data-testid='inspector-delete-confirm'] button").First(b => b.TextContent.Contains("Удалить")).Click();

        TaskRepo.GetById(360).Should().BeNull();
    }

    [Fact]
    public async Task TaskCard_Conditions_CollapsedOnlyWhenThreeOrMoreWithSameStatus()
    {
        await using var ctx = new BunitContext();
        var cond1 = new ExternalCondition { Id = 1, Name = "Интернет", IsActive = true };
        var cond2 = new ExternalCondition { Id = 2, Name = "Тишина", IsActive = false };
        var cond3 = new ExternalCondition { Id = 3, Name = "Утро", IsActive = true };
        var cond4 = new ExternalCondition { Id = 4, Name = "Свет", IsActive = false };

        // 2 выполненных условия -> не сворачиваются
        var twoOkTask = new TaskItemBuilder().WithId(401).WithTitle("Два ок").Build();
        twoOkTask.Conditions.Add(new TaskCondition { ConditionId = 1, Condition = cond1, RequireActive = true });
        twoOkTask.Conditions.Add(new TaskCondition { ConditionId = 2, Condition = cond2, RequireActive = false });

        var twoOkCut = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, twoOkTask));
        twoOkCut.FindAll("[data-testid='task-conditions-summary']").Should().BeEmpty();
        twoOkCut.FindAll("[data-testid='task-conditions-list'] .ff-badge--cond-chip").Should().HaveCount(2);

        // 3 выполненных условия -> сворачиваются и раскрываются по клику
        var threeOkTask = new TaskItemBuilder().WithId(402).WithTitle("Три ок").Build();
        threeOkTask.Conditions.Add(new TaskCondition { ConditionId = 1, Condition = cond1, RequireActive = true });
        threeOkTask.Conditions.Add(new TaskCondition { ConditionId = 2, Condition = cond2, RequireActive = false });
        threeOkTask.Conditions.Add(new TaskCondition { ConditionId = 3, Condition = cond3, RequireActive = true });

        var threeOkCut = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, threeOkTask));
        var okSummaryBtn = threeOkCut.Find("[data-testid='task-conditions-summary'] button.ff-badge--toggle.ff-badge--cond-ok");
        okSummaryBtn.TextContent.Should().Contain("Условия · 3");
        threeOkCut.FindAll("[data-testid='task-conditions-summary'] .ff-badge--cond-chip").Should().BeEmpty();

        okSummaryBtn.Click();
        threeOkCut.FindAll("[data-testid='task-conditions-summary'] .ff-badge--cond-chip").Should().HaveCount(3);

        // 3 блокирующих условия -> сворачиваются с блокирующим стилем и раскрываются по клику
        var threeBlockedTask = new TaskItemBuilder().WithId(403).WithTitle("Три блок").WithStatus(TaskStatus.Blocked).Build();
        threeBlockedTask.Conditions.Add(new TaskCondition { ConditionId = 1, Condition = cond1, RequireActive = false });
        threeBlockedTask.Conditions.Add(new TaskCondition { ConditionId = 2, Condition = cond2, RequireActive = true });
        threeBlockedTask.Conditions.Add(new TaskCondition { ConditionId = 4, Condition = cond4, RequireActive = true });

        var threeBlockedCut = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, threeBlockedTask));
        var blockedSummaryBtn = threeBlockedCut.Find("[data-testid='task-conditions-summary'] button.ff-badge--toggle.ff-badge--cond-blocking");
        blockedSummaryBtn.TextContent.Should().Contain("Условия · 3");
        threeBlockedCut.FindAll("[data-testid='task-conditions-summary'] .ff-badge--cond-chip").Should().BeEmpty();

        blockedSummaryBtn.Click();
        threeBlockedCut.FindAll("[data-testid='task-conditions-summary'] .ff-badge--cond-chip.ff-badge--cond-blocking").Should().HaveCount(3);

        // 3+ смешанных условия (разные статусы) -> не сворачиваются
        var mixedTask = new TaskItemBuilder().WithId(404).WithTitle("Смешанные").WithStatus(TaskStatus.Blocked).Build();
        mixedTask.Conditions.Add(new TaskCondition { ConditionId = 1, Condition = cond1, RequireActive = true });
        mixedTask.Conditions.Add(new TaskCondition { ConditionId = 2, Condition = cond2, RequireActive = true });
        mixedTask.Conditions.Add(new TaskCondition { ConditionId = 3, Condition = cond3, RequireActive = true });

        var mixedCut = ctx.Render<FfTaskCard>(p => p.Add(x => x.Task, mixedTask));
        mixedCut.FindAll("[data-testid='task-conditions-summary']").Should().BeEmpty();
        mixedCut.FindAll("[data-testid='task-conditions-blocking'] .ff-badge--cond-chip").Should().HaveCount(3);
    }

    [Fact]
    public async Task TaskListWorkspace_PaginationSelect_OpensUpward()
    {
        await using var ctx = CreateContext();
        for (var i = 1; i <= 11; i++)
        {
            TaskRepo.Add(new TaskItemBuilder().WithId(500 + i).WithTitle($"Пункт {i}").Build());
        }

        var cut = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowPagination, true));
        cut.Find("button.ff-dropdown__trigger[aria-label='Задач на странице']").Click();
        cut.FindAll("[data-testid='task-pagination'] .ff-dropdown__menu.ff-dropdown__menu--up").Should().ContainSingle();
    }

    [Fact]
    public async Task OverduePanel_ShowsSubtasksWithPrivacyAndAllowsCompletionToggle()
    {
        await using var ctx = CreateContext();
        var settings = SettingsRepo.GetUserSettings();
        settings.HideTaskTitlesDefault = true;
        SettingsRepo.UpdateSettings(settings);

        var yesterday = TodoDay.Today.Yesterday.ToDateTime();
        var overdue = new TaskItemBuilder()
            .WithId(601)
            .WithTitle("Просроченная с подзадачами")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .WithSubtask(new SubtaskItem { Id = 6011, Title = "Открытый шаг", Status = TaskStatus.Planned })
            .WithSubtask(new SubtaskItem { Id = 6012, Title = "Секретный шаг", HideUnderSpoiler = true, Status = TaskStatus.Planned })
            .Build();
        TaskRepo.Add(overdue);
        Context.ChangeTracker.Clear();

        var cut = ctx.Render<FfOverduePanel>();

        cut.Markup.Should().Contain("Подзадачи 0/2");
        cut.Markup.Should().Contain("Открытый шаг");
        cut.Markup.Should().NotContain("Секретный шаг");

        // Отмечаем первую подзадачу выполненной прямо из панели просрочки
        cut.FindAll("button[aria-label='Завершить подзадачу']")[0].Click();

        cut.Markup.Should().Contain("Подзадачи 1/2");
        TaskRepo.GetById(601)!.Subtasks.Single(s => s.Id == 6011).Status.Should().Be(TaskStatus.Completed);
    }

    [Fact]
    public async Task TaskInspector_AndSubtasksEditor_UseSegmentedTimeFormatToggle()
    {
        await using var ctx = CreateContext();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenCreateTask("Задача со временем");

        var cut = ctx.Render<FfTaskInspector>();

        var timeGroup = cut.Find("[role='group'][aria-label='Единица времени']");
        var hourBtn = timeGroup.QuerySelectorAll("button.ff-segmented__btn").First(b => b.TextContent.Trim() == "ч");
        hourBtn.Click();

        cut.Find("#ff-task-time").Change("2");

        // Добавляем подзадачу и открываем inline-редактор
        cut.Find("input[aria-label='Название новой подзадачи']").Input("Подшаг");
        cut.FindAll("button").First(b => b.TextContent.Contains("Добавить") && b.Closest(".ff-editor-section")!.TextContent.Contains("Подзадачи")).Click();
        cut.Find("button[aria-label='Редактировать подзадачу']").Click();

        var subTimeGroup = cut.Find("[role='group'][aria-label='Единица времени подзадачи']");
        subTimeGroup.QuerySelectorAll("button.ff-segmented__btn").Select(b => b.TextContent.Trim()).Should().Equal("мин", "ч");

        cut.FindAll("button").First(b => b.TextContent.Contains("Создать задачу")).Click();
        TaskRepo.GetAll().Single(t => t.Title == "Задача со временем").EstimatedMinutes.Should().Be(120);
    }

    [Fact]
    public async Task TaskInspector_AutoAddsPendingSubtaskDraftOnSave()
    {
        await using var ctx = CreateContext();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenCreateTask("Задача с автоподзадачей");

        var cut = ctx.Render<FfTaskInspector>();

        // Вводим текст в поле быстрого добавления подзадачи, НЕ нажимая «Добавить» или Enter
        cut.Find("input[aria-label='Название новой подзадачи']").Input("Незабытый шаг");

        cut.FindAll("button").First(b => b.TextContent.Contains("Создать задачу")).Click();

        var saved = TaskRepo.GetAll().Single(t => t.Title == "Задача с автоподзадачей");
        saved.Subtasks.Should().ContainSingle(s => s.Title == "Незабытый шаг");
    }

    [Fact]
    public async Task TaskInspector_CloseWithUnsavedChanges_AsksConfirmation_AndClosesImmediatelyWhenClean()
    {
        await using var ctx = CreateContext();
        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenCreateTask("Чистая задача");

        var cut = ctx.Render<FfTaskInspector>();

        // Без правок — закрывается сразу
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Отмена").Click();
        coordinator.ActiveOverlay.Should().Be(FfOverlayKind.None);

        // Открываем снова, вносим правку — при закрытии запрашивает подтверждение
        coordinator.OpenCreateTask("Редактируемая задача");
        var dirtyCut = ctx.Render<FfTaskInspector>();
        dirtyCut.Find("#ff-task-title").Input("Редактируемая задача (правка)");

        dirtyCut.FindAll("button").First(b => b.TextContent.Trim() == "Отмена").Click();
        coordinator.ActiveOverlay.Should().Be(FfOverlayKind.TaskInspector);
        var discardConfirm = dirtyCut.Find("[data-testid='inspector-discard-confirm']");
        discardConfirm.TextContent.Should().Contain("Есть несохранённые изменения. Закрыть без сохранения?");

        // Нажимаем «Остаться» — диалог скрывается, инспектор остаётся открыт
        discardConfirm.QuerySelectorAll("button").First(b => b.TextContent.Trim() == "Остаться").Click();
        dirtyCut.FindAll("[data-testid='inspector-discard-confirm']").Should().BeEmpty();
        coordinator.ActiveOverlay.Should().Be(FfOverlayKind.TaskInspector);

        // Нажимаем крестик -> «Закрыть» -> закрывается
        dirtyCut.Find("button[aria-label='Закрыть панель']").Click();
        dirtyCut.FindAll("[data-testid='inspector-discard-confirm'] button")
            .First(b => b.TextContent.Trim() == "Закрыть")
            .Click();
        coordinator.ActiveOverlay.Should().Be(FfOverlayKind.None);
    }

    [Fact]
    public async Task EscalationsEditor_HidesYearlyToggleForNonDayOfYear_AndShowsForDayOfYear()
    {
        await using var ctx = CreateContext();
        var priorities = PriorityRepo.GetAllOrdered();
        var low = priorities[^1];
        var high = priorities[0];

        var regularTask = new TaskItemBuilder().WithId(610).WithTitle("Обычная").WithPriorityId(low.Id).Build();
        regularTask.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 6101,
            TaskId = 610,
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(5).ToDateTime(),
            IsApplied = false
        });
        TaskRepo.Add(regularTask);

        var doyTask = new TaskItemBuilder()
            .WithId(611)
            .WithTitle("Ежегодная")
            .WithPriorityId(low.Id)
            .WithDayOfYearRecurrence(12, 31)
            .Build();
        doyTask.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 6111,
            TaskId = 611,
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(5).ToDateTime(),
            IsApplied = false
        });
        TaskRepo.Add(doyTask);

        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();

        coordinator.OpenEditTask(TaskRepo.GetById(610)!);
        var regularCut = ctx.Render<FfTaskInspector>();
        var regularEscSection = regularCut.FindAll(".ff-editor-section").First(s => s.TextContent.Contains("Эскалации приоритета"));
        regularEscSection.TextContent.Should().NotContain("Ежегодно");

        coordinator.OpenEditTask(TaskRepo.GetById(611)!);
        var doyCut = ctx.Render<FfTaskInspector>();
        var doyEscSection = doyCut.FindAll(".ff-editor-section").First(s => s.TextContent.Contains("Эскалации приоритета"));
        doyEscSection.TextContent.Should().Contain("Ежегодно");
        doyEscSection.TextContent.Should().NotContain("будут удалены при сохранении");
    }

    [Fact]
    public async Task Drawer_ClosesOnBackdropClick_OnlyWhenPointerDownStartedOnBackdrop()
    {
        await using var ctx = new BunitContext();
        var closedCount = 0;

        var cut = ctx.Render<FfDrawer>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.Title, "Тестовая панель")
            .Add(x => x.OnClose, EventCallback.Factory.Create(this, () => closedCount++)));

        // Имитация выделения текста: mousedown начался внутри панели (не на backdrop), а click дошёл до backdrop
        cut.Find(".ff-drawer-backdrop").Click();
        closedCount.Should().Be(0);

        // Обычный клик по backdrop: mousedown на backdrop + click на backdrop -> закрывает
        cut.Find(".ff-drawer-backdrop").MouseDown();
        cut.Find(".ff-drawer-backdrop").Click();
        closedCount.Should().Be(1);
    }

    [Fact]
    public async Task TaskInspector_ShowsBlockerPriorityElevationConfirmation_AndElevatesOnConfirm()
    {
        await using var ctx = CreateContext();
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var low = priorities[^1];

        var blocker = new TaskItemBuilder().WithId(620).WithTitle("Блокер для инспектора").WithPriorityId(low.Id).WithStatus(TaskStatus.Planned).Build();
        var blocked = new TaskItemBuilder().WithId(621).WithTitle("Заблокированная для инспектора").WithPriorityId(low.Id).WithStatus(TaskStatus.Blocked).Build();
        Context.Tasks.AddRange(blocker, blocked);
        Context.TaskRelations.Add(new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = blocked.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var coordinator = ctx.Services.GetRequiredService<FfWorkspaceCoordinator>();
        coordinator.OpenEditTask(TaskRepo.GetById(blocked.Id)!);

        var cut = ctx.Render<FfTaskInspector>();

        // Повышаем приоритет заблокированной задачи до максимального
        cut.Find("button.ff-dropdown__trigger[aria-label='Приоритет']").Click();
        cut.FindAll("button.ff-dropdown__item").First(b => b.TextContent.Trim() == critical.Name).Click();

        // Первый клик «Сохранить изменения» показывает подтверждение с именем блокера и новым приоритетом
        cut.FindAll("button").First(b => b.TextContent.Contains("Сохранить изменения")).Click();
        var confirm = cut.Find("[data-testid='inspector-inline-confirm']");
        confirm.TextContent.Should().Contain("Блокер для инспектора");
        confirm.TextContent.Should().Contain(critical.Name);

        // Подтверждаем и сохраняем
        confirm.QuerySelectorAll("button").First(b => b.TextContent.Contains("Подтвердить и сохранить")).Click();
        TaskRepo.GetById(blocker.Id)!.PriorityId.Should().Be(critical.Id);
    }
}
