using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.UseCases;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class SettingsUseCaseTests : IntegrationTestBase
{
    private static readonly string[] TestPalette = ["#111111", "#222222", "#333333"];
    private readonly SettingsUseCase _sut;

    public SettingsUseCaseTests()
    {
        _sut = new SettingsUseCase(SettingsRepo, PriorityRepo, ConditionRepo, NotificationService, PlannerService);
    }

    [Fact]
    public void Load_ReturnsSettingsWithDailyTimeHoursPrioritiesAndConditions()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.DailyTimeLimit = 360;
        SettingsRepo.UpdateSettings(settings);
        ConditionRepo.GetOrCreate("Дом");

        var snapshot = _sut.Load();

        snapshot.DailyTimeHours.Should().Be(6);
        snapshot.Priorities.Should().NotBeEmpty();
        snapshot.Conditions.Should().ContainSingle(c => c.Name == "Дом");
    }

    [Fact]
    public void ConditionLifecycle_AddToggleDelete_WorksThroughUseCase()
    {
        _sut.AddCondition("   ").Should().BeNull();

        var created = _sut.AddCondition("  Офис  ");
        created.Should().NotBeNull();
        created!.Name.Should().Be("Офис");

        _sut.ToggleConditionActive(created.Id, true);
        _sut.GetConditions().Single(c => c.Id == created.Id).IsActive.Should().BeTrue();

        _sut.DeleteCondition(created.Id);
        _sut.GetConditions().Should().NotContain(c => c.Id == created.Id);
    }

    [Fact]
    public void AddAndReorderPriorities_AssignsNegativeIdsUnusedColorAndUpdatesOrder()
    {
        List<PriorityDraft> items =
        [
            new() { Id = 1, Order = 1, Name = "Первый", Color = "#111111" },
            new() { Id = 2, Order = 2, Name = "Второй", Color = "#222222" }
        ];

        var added = _sut.AddPriority(items, TestPalette);

        added.Id.Should().Be(-1);
        added.Color.Should().Be("#333333");
        added.Order.Should().Be(3);

        _sut.ReorderPriorities(items, added, 0);

        items.Select(i => i.Name).Should().Equal("Новый приоритет", "Первый", "Второй");
        items.Select(i => i.Order).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void DeletePriority_RejectsLastItem_AndResetsDefaultPriorityIdWithoutImmediateDbDelete()
    {
        var snapshot = _sut.Load();
        var items = snapshot.Priorities;
        var target = items.First();
        snapshot.Settings.DefaultPriorityId = target.Id;
        SettingsRepo.UpdateSettings(snapshot.Settings);

        while (items.Count > 1)
        {
            var toRemove = items[0];
            var res = _sut.DeletePriority(snapshot.Settings, items, toRemove);
            res.Deleted.Should().BeTrue();
        }

        snapshot.Settings.DefaultPriorityId.Should().BeNull();
        PriorityRepo.GetById(target.Id).Should().NotBeNull();
        SettingsRepo.GetUserSettings().DefaultPriorityId.Should().Be(target.Id);

        var lastResult = _sut.DeletePriority(snapshot.Settings, items, items.Single());
        lastResult.Deleted.Should().BeFalse();
        lastResult.BlockReason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Save_DeletesRemovedPersistedPriorities_AndPersistsResetDefaultPriorityId()
    {
        var snapshot = _sut.Load();
        var removed = snapshot.Priorities.First();
        snapshot.Settings.DefaultPriorityId = removed.Id;
        SettingsRepo.UpdateSettings(snapshot.Settings);

        var unsaved = _sut.AddPriority(snapshot.Priorities, TestPalette);
        unsaved.Name = "Временный";

        _sut.DeletePriority(snapshot.Settings, snapshot.Priorities, unsaved).Deleted.Should().BeTrue();
        _sut.DeletePriority(snapshot.Settings, snapshot.Priorities, removed).Deleted.Should().BeTrue();

        var saveResult = _sut.Save(snapshot.Settings, dailyTimeHours: 8, snapshot.Priorities);

        saveResult.Success.Should().BeTrue();
        PriorityRepo.GetById(removed.Id).Should().BeNull();
        SettingsRepo.GetUserSettings().DefaultPriorityId.Should().BeNull();
        PriorityRepo.GetAllOrdered().Should().HaveCount(snapshot.Priorities.Count);
    }

    [Fact]
    public void Save_PersistsDailyTimeInMinutesPrioritiesOrder_AndNotifies()
    {
        var snapshot = _sut.Load();
        var created = _sut.AddPriority(snapshot.Priorities, TestPalette);
        created.Name = "Срочный";
        _sut.ReorderPriorities(snapshot.Priorities, created, 0);

        var notified = false;
        NotificationService.OnSettingsChanged += () => notified = true;

        var result = _sut.Save(snapshot.Settings, dailyTimeHours: 5, snapshot.Priorities);

        result.Success.Should().BeTrue();
        created.Id.Should().BeGreaterThan(0);
        SettingsRepo.GetUserSettings().DailyTimeLimit.Should().Be(300);

        var ordered = PriorityRepo.GetAllOrdered();
        ordered.First().Name.Should().Be("Срочный");
        ordered.First().Order.Should().Be(1);
        notified.Should().BeTrue();
    }

    [Fact]
    public void Save_WhenNewlyAddedPrioritySelectedAsDefault_RemapsNegativeIdToPersistedId()
    {
        var snapshot = _sut.Load();
        var created = _sut.AddPriority(snapshot.Priorities, TestPalette);
        created.Id.Should().BeLessThan(0);
        created.Name = "Новый по умолчанию";

        snapshot.Settings.DefaultPriorityId = created.Id;

        var result = _sut.Save(snapshot.Settings, snapshot.DailyTimeHours, snapshot.Priorities);

        result.Success.Should().BeTrue();
        created.Id.Should().BeGreaterThan(0);
        SettingsRepo.GetUserSettings().DefaultPriorityId.Should().Be(created.Id);
    }

    [Fact]
    public void UpdatePrivacyMode_PersistsAndNotifies_AndAddPriorityFallsBackWhenPaletteExhausted()
    {
        var settings = SettingsRepo.GetUserSettings();
        var notified = false;
        NotificationService.OnSettingsChanged += () => notified = true;

        var res = _sut.UpdatePrivacyMode(settings, hideTaskTitlesDefault: true);

        res.Success.Should().BeTrue();
        SettingsRepo.GetUserSettings().HideTaskTitlesDefault.Should().BeTrue();
        notified.Should().BeTrue();

        List<PriorityDraft> items =
        [
            new() { Id = 1, Order = 1, Color = "#111111" },
            new() { Id = 2, Order = 2, Color = "#222222" },
            new() { Id = 3, Order = 3, Color = "#333333" }
        ];
        var fallback = _sut.AddPriority(items, TestPalette);
        fallback.Color.Should().Be("#808080");
        fallback.Id.Should().Be(-1);
    }

    [Fact]
    public void Save_WhenDailyLimitChangesAndAutoDistributeEnabled_DistributesTasks()
    {
        var lowPriority = PriorityRepo.GetAllOrdered().Last();
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = true;
        settings.DailyTaskLimit = 1;
        settings.DailyTimeLimit = 480;
        settings.DailyComplexityLimit = 100;
        SettingsRepo.UpdateSettings(settings);

        var first = new TaskItemBuilder().WithId(101).WithPriorityId(lowPriority.Id)
            .WithEstimatedMinutes(15).WithComplexity(2).WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible).Build();
        var second = new TaskItemBuilder().WithId(102).WithPriorityId(lowPriority.Id)
            .WithEstimatedMinutes(20).WithComplexity(2).WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible).Build();
        TaskRepo.Add(first);
        TaskRepo.Add(second);

        var snapshot = _sut.Load();
        snapshot.Settings.DailyTaskLimit = 2;

        var result = _sut.Save(snapshot.Settings, snapshot.DailyTimeHours, snapshot.Priorities);

        result.Success.Should().BeTrue();
        TaskRepo.GetById(101)!.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
        TaskRepo.GetById(102)!.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());

        snapshot = _sut.Load();
        snapshot.Settings.DailyTaskLimit = 1;
        _sut.Save(snapshot.Settings, snapshot.DailyTimeHours, snapshot.Priorities).Success.Should().BeTrue();

        TaskRepo.GetById(101)!.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
        TaskRepo.GetById(102)!.ScheduledDate.Should().Be(TodoDay.Today.AddDays(1).ToDateTime());
    }

    [Fact]
    public void Save_WhenDailyLimitChangesAndAutoDistributeDisabled_DoesNotDistributeTasks()
    {
        var lowPriority = PriorityRepo.GetAllOrdered().Last();
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = false;
        settings.DailyTaskLimit = 1;
        SettingsRepo.UpdateSettings(settings);

        var task = new TaskItemBuilder().WithId(201).WithPriorityId(lowPriority.Id)
            .WithEstimatedMinutes(15).WithComplexity(2).WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible).Build();
        TaskRepo.Add(task);

        var snapshot = _sut.Load();
        snapshot.Settings.DailyTaskLimit = 3;

        var result = _sut.Save(snapshot.Settings, snapshot.DailyTimeHours, snapshot.Priorities);

        result.Success.Should().BeTrue();
        TaskRepo.GetById(201)!.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void Save_WhenDailyLimitsUnchangedAndAutoDistributeEnabled_DoesNotRedistribute()
    {
        var lowPriority = PriorityRepo.GetAllOrdered().Last();
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = true;
        settings.DailyTaskLimit = 2;
        settings.DailyTimeLimit = 480;
        settings.DailyComplexityLimit = 100;
        SettingsRepo.UpdateSettings(settings);

        var task = new TaskItemBuilder().WithId(301).WithPriorityId(lowPriority.Id)
            .WithEstimatedMinutes(15).WithComplexity(2).WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible).Build();
        TaskRepo.Add(task);

        var snapshot = _sut.Load();
        snapshot.Priorities[0].Name = "Обновлённый приоритет";

        var result = _sut.Save(snapshot.Settings, snapshot.DailyTimeHours, snapshot.Priorities);

        result.Success.Should().BeTrue();
        TaskRepo.GetById(301)!.ScheduledDate.Should().BeNull();
    }
}
