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
public class ProcrastinationUseCaseTests : IntegrationTestBase
{
    private readonly ProcrastinationUseCase _sut;

    public ProcrastinationUseCaseTests()
    {
        TodoDay.Configure(5);
        _sut = new ProcrastinationUseCase(TaskRepo, SettingsRepo, NotificationService);
    }

    [Fact]
    public void CheckAddToToday_WhenWithinDailyLimits_ReturnsHasSpaceTrueAndNoCandidate()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.DailyTaskLimit = 5;
        settings.DailyComplexityLimit = 100;
        settings.DailyTimeLimit = 240;
        SettingsRepo.UpdateSettings(settings);

        var existing = new TaskItemBuilder()
            .WithId(1)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithComplexity(20)
            .WithEstimatedMinutes(30)
            .Build();
        TaskRepo.Add(existing);

        var candidate = new TaskItemBuilder()
            .WithId(2)
            .WithInterest(9)
            .WithComplexity(20)
            .WithEstimatedMinutes(30)
            .Build();
        TaskRepo.Add(candidate);

        var check = _sut.CheckAddToToday(candidate);

        check.CanAdd.Should().BeTrue();
        check.HasSpace.Should().BeTrue();
        check.DisplaceCandidate.Should().BeNull();
    }

    [Fact]
    public void CheckAddToToday_WhenLimitExceeded_ReturnsLeastPriorityTaskAsCandidate()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.DailyTaskLimit = 1;
        settings.DailyComplexityLimit = 100;
        settings.DailyTimeLimit = 480;
        SettingsRepo.UpdateSettings(settings);

        var lowPriority = PriorityRepo.GetAllOrdered().Last();
        var todayTask = new TaskItemBuilder()
            .WithId(10)
            .WithTitle("Existing Today")
            .WithPriorityId(lowPriority.Id)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(todayTask);

        var chosen = new TaskItemBuilder().WithId(11).WithTitle("Fun Task").WithInterest(10).Build();
        TaskRepo.Add(chosen);

        var check = _sut.CheckAddToToday(chosen);

        check.CanAdd.Should().BeTrue();
        check.HasSpace.Should().BeFalse();
        check.DisplaceCandidate.Should().NotBeNull();
        check.DisplaceCandidate!.Id.Should().Be(todayTask.Id);
    }

    [Fact]
    public void AddToToday_WithoutDisplacement_SchedulesChosenOnTodayAsManualAndLeavesOthersUntouched()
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

        var reloadedExisting = TaskRepo.GetById(existing.Id)!;
        reloadedExisting.ScheduledDate.Should().Be(existingDate);
        reloadedExisting.DateSource.Should().Be(DateSource.AutoFlexible);
        notified.Should().BeTrue();
    }

    [Fact]
    public void AddToToday_WithDisplacement_ResetsDisplacedTaskToAutoFlexibleAndSchedulesChosen()
    {
        var displaced = new TaskItemBuilder()
            .WithId(30)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .Build();
        var chosen = new TaskItemBuilder()
            .WithId(31)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(displaced);
        TaskRepo.Add(chosen);

        _sut.AddToToday(chosen, displaced);

        var reloadedDisplaced = TaskRepo.GetById(displaced.Id)!;
        reloadedDisplaced.ScheduledDate.Should().BeNull();
        reloadedDisplaced.DateSource.Should().Be(DateSource.AutoFlexible);

        var reloadedChosen = TaskRepo.GetById(chosen.Id)!;
        reloadedChosen.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
        reloadedChosen.DateSource.Should().Be(DateSource.Manual);
        reloadedChosen.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void CheckAddToToday_HandlesComplexityTimeLimitsNullSettings_AndGetNextTaskExcludesIds()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.DailyTaskLimit = 10;
        settings.DailyComplexityLimit = 50;
        settings.DailyTimeLimit = 120;
        SettingsRepo.UpdateSettings(settings);

        var lowPriority = PriorityRepo.GetAllOrdered().Last();
        var todayTask = new TaskItemBuilder()
            .WithId(40)
            .WithTitle("Today")
            .WithPriorityId(lowPriority.Id)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.AutoFlexible)
            .WithComplexity(40)
            .WithEstimatedMinutes(90)
            .Build();
        TaskRepo.Add(todayTask);

        // Превышение сложности: 40 + 20 > 50 (при допустимом времени 90 + 10 <= 120)
        var tooComplex = new TaskItemBuilder().WithId(41).WithInterest(8).WithComplexity(20).WithEstimatedMinutes(10).Build();
        TaskRepo.Add(tooComplex);
        var checkComplexity = _sut.CheckAddToToday(tooComplex);
        checkComplexity.CanAdd.Should().BeTrue();
        checkComplexity.HasSpace.Should().BeFalse();
        checkComplexity.DisplaceCandidate!.Id.Should().Be(todayTask.Id);

        // Превышение времени: 90 + 40 > 120 (при допустимой сложности 40 + 5 <= 50)
        var tooLong = new TaskItemBuilder().WithId(42).WithInterest(9).WithComplexity(5).WithEstimatedMinutes(40).Build();
        TaskRepo.Add(tooLong);
        var checkTime = _sut.CheckAddToToday(tooLong);
        checkTime.CanAdd.Should().BeTrue();
        checkTime.HasSpace.Should().BeFalse();

        // GetNextTask исключает уже просмотренные ID
        var next1 = _sut.GetNextTask([]);
        next1.Should().NotBeNull();
        var next2 = _sut.GetNextTask([tooLong.Id, tooComplex.Id]);
        next2?.Id.Should().NotBe(tooLong.Id);
        next2?.Id.Should().NotBe(tooComplex.Id);

        // Если настроек нет -> CanAdd = false
        var nullSettingsRepo = Substitute.For<ISettingsRepository>();
        nullSettingsRepo.GetUserSettings().Returns((UserSettings)null!);
        ProcrastinationUseCase nullSettingsSut = new(TaskRepo, nullSettingsRepo, NotificationService);
        var checkNull = nullSettingsSut.CheckAddToToday(tooComplex);
        checkNull.CanAdd.Should().BeFalse();
        checkNull.HasSpace.Should().BeFalse();
    }
}
