using Bunit;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Tests.Builders;
using FlowFocus.UI;
using FlowFocus.UI.Components.Editor;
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
}
