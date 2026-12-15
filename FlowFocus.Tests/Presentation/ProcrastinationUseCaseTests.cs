using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

[Collection("StaticState")]
public class ProcrastinationUseCaseTests : IntegrationTestBase
{
    private readonly ProcrastinationUseCase _sut;

    public ProcrastinationUseCaseTests()
    {
        TodoDay.Configure(5);
        _sut = new ProcrastinationUseCase(TaskRepo, NotificationService);
    }

    [Fact]
    public void AddToToday_SchedulesChosenOnTodayAsManual_ClearsSnooze_AndLeavesOthersUntouched()
    {
        var existingDate = TodoDay.Today.ToDateTime();
        var existing = new TaskItemBuilder()
            .WithId(20)
            .WithScheduledDate(existingDate, DateSource.AutoFlexible)
            .Build();
        var chosen = new TaskItemBuilder()
            .WithId(21)
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .WithSnooze(TodoDay.Today.AddDays(3).ToDateTime(), isActive: true)
            .Build();
        TaskRepo.Add(existing);
        TaskRepo.Add(chosen);

        var notified = false;
        NotificationService.OnTasksChanged += () => notified = true;

        _sut.AddToToday(chosen);

        var reloadedChosen = TaskRepo.GetById(chosen.Id)!;
        reloadedChosen.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
        reloadedChosen.DateSource.Should().Be(DateSource.Manual);
        reloadedChosen.Status.Should().Be(TaskStatus.Planned);
        reloadedChosen.IsSnoozeActive.Should().BeFalse();
        reloadedChosen.SnoozedUntilDate.Should().BeNull();

        var reloadedExisting = TaskRepo.GetById(existing.Id)!;
        reloadedExisting.ScheduledDate.Should().Be(existingDate);
        reloadedExisting.DateSource.Should().Be(DateSource.AutoFlexible);
        notified.Should().BeTrue();
    }

    [Fact]
    public void GetNextTask_ExcludesSnoozedAndExcludedIds()
    {
        var snoozed = new TaskItemBuilder()
            .WithId(40)
            .WithInterest(10)
            .WithSnooze(TodoDay.Today.Tomorrow.ToDateTime(), isActive: true)
            .Build();
        var topAvailable = new TaskItemBuilder().WithId(41).WithInterest(9).Build();
        var secondAvailable = new TaskItemBuilder().WithId(42).WithInterest(8).Build();

        TaskRepo.Add(snoozed);
        TaskRepo.Add(topAvailable);
        TaskRepo.Add(secondAvailable);

        var next1 = _sut.GetNextTask([]);
        next1.Should().NotBeNull();
        next1!.Id.Should().Be(topAvailable.Id);

        var next2 = _sut.GetNextTask([topAvailable.Id]);
        next2.Should().NotBeNull();
        next2!.Id.Should().Be(secondAvailable.Id);
    }
}
