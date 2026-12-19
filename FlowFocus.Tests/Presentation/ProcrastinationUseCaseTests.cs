using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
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

    [Fact]
    public void GetNextTask_SelectsOnlyUnblockedPlannedAutoFlexibleTasks_AndExcludesAllInvalidCombinations()
    {
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var manualTask = new TaskItemBuilder()
            .WithId(50)
            .WithTitle("Ручная дата")
            .WithStatus(TaskStatus.Planned)
            .WithScheduledDate(today, DateSource.Manual)
            .WithInterest(10)
            .Build();

        var autoFixedRecurring = new TaskItemBuilder()
            .WithId(51)
            .WithTitle("Фиксированный повтор")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN, interval: 2)
            .WithScheduledDate(today, DateSource.AutoFixed)
            .WithInterest(10)
            .Build();

        var inactiveCondition = ConditionRepo.GetOrCreate("Неактивное условие");
        ConditionRepo.ToggleConditionActive(inactiveCondition.Id, false);

        var blockedTask = new TaskItemBuilder()
            .WithId(52)
            .WithTitle("Заблокированная")
            .WithStatus(TaskStatus.Blocked)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(10)
            .Build();
        blockedTask.Conditions.Add(new() { TaskId = blockedTask.Id, ConditionId = inactiveCondition.Id, RequireActive = true });

        var completedTask = new TaskItemBuilder()
            .WithId(53)
            .WithTitle("Выполненная")
            .WithStatus(TaskStatus.Completed)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(10)
            .Build();

        var irrelevantTask = new TaskItemBuilder()
            .WithId(54)
            .WithTitle("Неактуальная")
            .WithStatus(TaskStatus.Irrelevant)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(10)
            .Build();

        var notConfiguredTask = new TaskItemBuilder()
            .WithId(55)
            .WithTitle("Ненастроенная")
            .WithStatus(TaskStatus.NotConfigured)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(10)
            .Build();

        var snoozedTask = new TaskItemBuilder()
            .WithId(56)
            .WithTitle("Отложенная")
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .WithSnooze(tomorrow, isActive: true)
            .WithInterest(10)
            .Build();

        var lowInterestTask = new TaskItemBuilder()
            .WithId(57)
            .WithTitle("Низкий интерес")
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(AppConfig.MinProcrastinationInterest - 1)
            .Build();

        var validFlexibleTask = new TaskItemBuilder()
            .WithId(58)
            .WithTitle("Доступная гибкая")
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(AppConfig.MinProcrastinationInterest)
            .Build();

        TaskRepo.Add(manualTask);
        TaskRepo.Add(autoFixedRecurring);
        TaskRepo.Add(blockedTask);
        TaskRepo.Add(completedTask);
        TaskRepo.Add(irrelevantTask);
        TaskRepo.Add(notConfiguredTask);
        TaskRepo.Add(snoozedTask);
        TaskRepo.Add(lowInterestTask);
        TaskRepo.Add(validFlexibleTask);

        var selected = _sut.GetNextTask([]);
        selected.Should().NotBeNull();
        selected!.Id.Should().Be(validFlexibleTask.Id);

        // После исключения единственного валидного кандидата больше никого не подбираем
        _sut.GetNextTask([validFlexibleTask.Id]).Should().BeNull();
    }

    [Fact]
    public void ProcrastinationEngine_SelectIdealProcrastinationTask_FiltersByPlannedAutoFlexibleNonSnoozedAndMinInterest()
    {
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var candidates = new List<TaskItem>
        {
            new TaskItemBuilder().WithId(60).WithStatus(TaskStatus.Planned).WithScheduledDate(today, DateSource.Manual).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(61).WithStatus(TaskStatus.Planned).WithScheduledDate(today, DateSource.AutoFixed).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(62).WithStatus(TaskStatus.Blocked).WithDateSource(DateSource.AutoFlexible).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(63).WithStatus(TaskStatus.Completed).WithDateSource(DateSource.AutoFlexible).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(64).WithStatus(TaskStatus.Irrelevant).WithDateSource(DateSource.AutoFlexible).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(65).WithStatus(TaskStatus.NotConfigured).WithDateSource(DateSource.AutoFlexible).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(66).WithStatus(TaskStatus.Planned).WithDateSource(DateSource.AutoFlexible).WithSnooze(tomorrow, isActive: true).WithInterest(10).Build(),
            new TaskItemBuilder().WithId(67).WithStatus(TaskStatus.Planned).WithDateSource(DateSource.AutoFlexible).WithInterest(AppConfig.MinProcrastinationInterest - 1).Build(),
            new TaskItemBuilder().WithId(68).WithStatus(TaskStatus.Planned).WithDateSource(DateSource.AutoFlexible).WithInterest(null).Build()
        };

        ProcrastinationEngine.SelectIdealProcrastinationTask(candidates).Should().BeNull();

        var valid = new TaskItemBuilder()
            .WithId(69)
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .WithInterest(8)
            .Build();
        candidates.Add(valid);

        var selected = ProcrastinationEngine.SelectIdealProcrastinationTask(candidates);
        selected.Should().NotBeNull();
        selected!.Id.Should().Be(valid.Id);
    }
}
