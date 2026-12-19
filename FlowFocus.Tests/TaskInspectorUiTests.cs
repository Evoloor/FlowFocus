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

        var workspace = ctx.Render<FfTaskListWorkspace>(p => p.Add(x => x.ShowFilters, true));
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
}
