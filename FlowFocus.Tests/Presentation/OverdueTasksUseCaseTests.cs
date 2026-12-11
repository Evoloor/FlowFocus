using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

[Collection("StaticState")]
public class OverdueTasksUseCaseTests : IntegrationTestBase
{
    private readonly OverdueTasksUseCase _sut;

    public OverdueTasksUseCaseTests()
    {
        TodoDay.Configure(5);
        _sut = new OverdueTasksUseCase(TaskRepo, SettingsRepo, PlannerService);
    }

    [Fact]
    public void AutoDistributeOverdue_ResetsNonRecurringOverdueToAutoFlexible_AndDoesNotTouchRecurring()
    {
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();

        var oneOffOverdue = new TaskItemBuilder()
            .WithId(1)
            .WithTitle("Overdue OneOff")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithEstimatedMinutes(30)
            .Build();

        var recurringOverdue = new TaskItemBuilder()
            .WithId(2)
            .WithTitle("Overdue Recurring")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();

        TaskRepo.Add(oneOffOverdue);
        TaskRepo.Add(recurringOverdue);
        Context.ChangeTracker.Clear();

        var plannerMock = Substitute.For<IPlannerService>();
        OverdueTasksUseCase isolatedSut = new(TaskRepo, SettingsRepo, plannerMock);

        var notifications = 0;
        NotificationService.OnTasksChanged += () => notifications++;

        var result = isolatedSut.AutoDistributeOverdue();

        result.Should().BeTrue();
        notifications.Should().Be(0, "уведомление должен слать сам планировщик в конце RecalculateAll, без дублирования");
        plannerMock.Received(1).RecalculateAll(Arg.Any<UserSettings>());

        var reloadedOneOff = TaskRepo.GetById(oneOffOverdue.Id)!;
        reloadedOneOff.ScheduledDate.Should().BeNull();
        reloadedOneOff.DateSource.Should().Be(DateSource.AutoFlexible);

        var reloadedRecurring = TaskRepo.GetById(recurringOverdue.Id)!;
        reloadedRecurring.IsRecurring.Should().BeTrue();
        reloadedRecurring.DateSource.Should().Be(DateSource.Manual);
        reloadedRecurring.ScheduledDate.Should().Be(yesterday);
    }

    [Fact]
    public void AutoDistributeOverdue_WithRealPlanner_SchedulesNonRecurringOverdueOutOfPast()
    {
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();

        var oneOffOverdue = new TaskItemBuilder()
            .WithId(5)
            .WithTitle("Overdue OneOff")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithEstimatedMinutes(30)
            .Build();

        TaskRepo.Add(oneOffOverdue);
        Context.ChangeTracker.Clear();

        var notifications = 0;
        NotificationService.OnTasksChanged += () => notifications++;

        var result = _sut.AutoDistributeOverdue();

        result.Should().BeTrue();
        notifications.Should().Be(1, "массовое перераспределение должно уведомлять UI ровно 1 раз");
        var reloaded = TaskRepo.GetById(oneOffOverdue.Id)!;
        reloaded.DateSource.Should().Be(DateSource.AutoFlexible);
        TodoDay.Today.IsOverdue(reloaded.ScheduledDate).Should().BeFalse();
    }

    [Fact]
    public void HasOverdueTasks_ReturnsTrueWhileActiveOverdueExists_AndFalseAfterCompletedOrIrrelevant()
    {
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();

        var task1 = new TaskItemBuilder()
            .WithId(10)
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var task2 = new TaskItemBuilder()
            .WithId(11)
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task1);
        TaskRepo.Add(task2);

        _sut.HasOverdueTasks([task1.Id, task2.Id]).Should().BeTrue();

        TaskRepo.CompleteTask(task1.Id);
        _sut.HasOverdueTasks([task1.Id, task2.Id]).Should().BeTrue();

        TaskRepo.MarkIrrelevant(task2.Id);
        _sut.HasOverdueTasks([task1.Id, task2.Id]).Should().BeFalse();
    }
}
