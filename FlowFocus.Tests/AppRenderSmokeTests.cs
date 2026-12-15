using Bunit;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Presentation;
using FlowFocus.Tests.Builders;
using FlowFocus.UI;
using FlowFocus.UI.Components.Editor;
using FlowFocus.UI.Components.Workflows;
using FlowFocus.UI.Layout;
using FlowFocus.UI.Pages;
using FlowFocus.UI.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

/// <summary>
/// Сквозные smoke-тесты рендера всех страниц и основных рабочих панелей с реальным DI и реальной SQLite БД.
/// </summary>
[Trait("Category", "Smoke")]
[Collection("StaticState")]
public class AppRenderSmokeTests : BunitContext, IAsyncLifetime
{
    private string _dbPath = null!;
    private TaskItem _todayTask = null!;
    private TaskItem _snoozedTask = null!;
    private TaskItem _blockedTask = null!;

    public async Task InitializeAsync()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        _dbPath = Path.Combine(Path.GetTempPath(), $"flowfocus_render_smoke_{Guid.NewGuid():N}.db");
        Services.AddDataLayer(_dbPath);
        Services.AddPresentationLayer();
        Services.AddFlowFocusUi();

        Services.InitializeDatabase();
        Services.GetRequiredService<IAppInitializationService>().MarkInitialized();

        SeedRepresentativeTasks();
        await Task.CompletedTask;
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _dbPath, $"{_dbPath}-wal", $"{_dbPath}-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore */ }
            }
        }
    }

    private void SeedRepresentativeTasks()
    {
        var taskRepo = Services.GetRequiredService<ITaskRepository>();
        var today = TodoDay.Today;

        _todayTask = new TaskItemBuilder()
            .WithId(1)
            .WithTitle("Сегодняшняя задача")
            .WithScheduledDate(today.ToDateTime(), DateSource.Manual)
            .WithInterest(9)
            .WithEstimatedMinutes(30)
            .Build();

        _snoozedTask = new TaskItemBuilder()
            .WithId(2)
            .WithTitle("Отложенная задача")
            .WithSnooze(today.AddDays(3).ToDateTime(), isActive: true)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        var overdueTask = new TaskItemBuilder()
            .WithId(3)
            .WithTitle("Просроченная задача")
            .WithScheduledDate(today.Yesterday.ToDateTime(), DateSource.Manual)
            .Build();

        var recurringTask = new TaskItemBuilder()
            .WithId(4)
            .WithTitle("Повторяющаяся задача")
            .WithRecurrence(RecurrenceType.EveryN, interval: 2)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .Build();

        _blockedTask = new TaskItemBuilder()
            .WithId(5)
            .WithTitle("Заблокированная цель")
            .WithStatus(TaskStatus.Blocked)
            .WithScheduledDate(today.Tomorrow.ToDateTime(), DateSource.Manual)
            .WithInverseRelation(_todayTask, RelationType.Blocks)
            .Build();

        var irrelevantTask = new TaskItemBuilder()
            .WithId(6)
            .WithTitle("Неактуальная задача")
            .WithStatus(TaskStatus.Irrelevant)
            .Build();

        var notConfiguredTask = new TaskItemBuilder()
            .WithId(7)
            .WithTitle("Ненастроенная задача")
            .WithStatus(TaskStatus.NotConfigured)
            .Build();

        taskRepo.Add(_todayTask);
        taskRepo.Add(_snoozedTask);
        taskRepo.Add(overdueTask);
        taskRepo.Add(recurringTask);
        taskRepo.Add(_blockedTask);
        taskRepo.Add(irrelevantTask);
        taskRepo.Add(notConfiguredTask);
    }

    [Fact]
    public void FfMainLayout_RendersWithoutExceptions()
    {
        var cut = Render<FfMainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        cut.Markup.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TodayPage_RendersAndOpensSnoozePopover_WithoutExceptions()
    {
        var cut = Render<TodayPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
        cut.Markup.Should().Contain("Сегодняшняя задача");

        cut.Find("button[aria-label='Отложить задачу']").Click();
        var menu = cut.Find(".ff-snooze-menu");
        var items = menu.QuerySelectorAll(".ff-snooze-item").Select(i => i.TextContent.Trim()).ToList();
        items.Should().HaveCount(3);
        items[0].Should().Contain("Не сегодня");
        items[1].Should().Contain("Выбрать дату…");
        items[2].Should().Contain("Неактуально");
        menu.TextContent.Should().NotContain("На выходные");
        menu.TextContent.Should().NotContain("Через неделю");

        // Открываем встроенный календарь, выбираем конкретный день, ставим «Ровно в этот день» и применяем
        cut.FindAll(".ff-snooze-item").First(b => b.TextContent.Contains("Выбрать дату…")).Click();
        var targetDate = TodoDay.Today.AddDays(4).ToDateTime().Date;
        if (targetDate.Month != TodoDay.Today.Tomorrow.Date.Month)
        {
            cut.Find(".ff-snooze-custom button[aria-label='Следующий месяц']").Click();
        }
        var targetDayButton = cut.FindAll(".ff-snooze-custom .ff-cal-day")
            .First(b => !b.HasAttribute("disabled")
                        && !b.ClassList.Contains("is-outside")
                        && b.TextContent.Trim() == targetDate.Day.ToString(System.Globalization.CultureInfo.InvariantCulture));
        targetDayButton.Click();
        cut.Find(".ff-snooze-custom input[type='checkbox']").Change(true);
        cut.Find(".ff-snooze-custom button.ff-btn--primary").Click();

        // _todayTask блокирует _blockedTask (на завтра), поэтому перенос открывает диалог конфликта
        cut.Find("[role='alertdialog']").TextContent.Should().Contain("Зависимые задачи имеют более ранний срок");
        cut.FindAll("[role='alertdialog'] button").First(b => b.TextContent.Contains("Перенести только блокер")).Click();

        var taskRepo = Services.GetRequiredService<ITaskRepository>();
        var moved = taskRepo.GetById(_todayTask.Id)!;
        moved.ScheduledDate.Should().Be(targetDate);
        moved.DateSource.Should().Be(DateSource.Manual);
        moved.IsSnoozeActive.Should().BeFalse();
    }

    [Fact]
    public void TomorrowPage_RendersWithoutExceptions()
    {
        var cut = Render<TomorrowPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void AllTasksPage_RendersWithoutExceptions()
    {
        var cut = Render<AllTasksPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
        cut.Markup.Should().Contain("Отложенная задача");
    }

    [Fact]
    public void NotConfiguredPage_RendersWithoutExceptions()
    {
        var cut = Render<NotConfiguredPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
        cut.Markup.Should().Contain("Ненастроенная задача");
    }

    [Fact]
    public void DashboardPage_RendersWithoutExceptions()
    {
        var cut = Render<DashboardPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SettingsPage_RendersWithoutExceptions()
    {
        var cut = Render<SettingsPage>();
        cut.Markup.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void WorkflowOverlays_RenderWithoutExceptions()
    {
        var coordinator = Services.GetRequiredService<FfWorkspaceCoordinator>();

        coordinator.OpenOverduePanel();
        var overdueCut = Render<FfOverduePanel>();
        overdueCut.Markup.Should().NotBeNullOrWhiteSpace();

        coordinator.OpenProcrastination();
        var procCut = Render<FfProcrastinationSheet>();
        procCut.Markup.Should().NotBeNullOrWhiteSpace();

        coordinator.OpenCreateTask("Черновик");
        var createCut = Render<FfTaskInspector>();
        createCut.Markup.Should().NotBeNullOrWhiteSpace();

        coordinator.OpenEditTask(_todayTask);
        var editCut = Render<FfTaskInspector>();
        editCut.Markup.Should().NotBeNullOrWhiteSpace();

        coordinator.OpenEditTask(_snoozedTask);
        var editSnoozedCut = Render<FfTaskInspector>();
        editSnoozedCut.Markup.Should().Contain("Снять отсрочку");

        coordinator.OpenUnblockedPanel([_blockedTask]);
        var unblockedCut = Render<FfUnblockedPanel>();
        unblockedCut.Markup.Should().NotBeNullOrWhiteSpace();
    }
}
