using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FluentAssertions;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class QuickAddTaskUseCaseTests
{
    private readonly ITaskRepository _taskRepo = Substitute.For<ITaskRepository>();
    private readonly ISettingsRepository _settingsRepo = Substitute.For<ISettingsRepository>();
    private readonly IPlannerService _plannerService = Substitute.For<IPlannerService>();
    private readonly QuickAddTaskUseCase _sut;

    public QuickAddTaskUseCaseTests()
    {
        _sut = new QuickAddTaskUseCase(_taskRepo, _settingsRepo, _plannerService);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddUnconfigured_WhenTitleBlank_DoesNotAddOrRecalculate(string? title)
    {
        var result = _sut.AddUnconfigured(title);

        result.Added.Should().BeFalse();
        result.Task.Should().BeNull();
        result.Recalculated.Should().BeFalse();
        _taskRepo.DidNotReceive().Add(Arg.Any<TaskItem>());
        _plannerService.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
    }

    [Fact]
    public void AddUnconfigured_WhenAutoDistributeDisabled_CreatesNotConfiguredTaskWithoutRecalculate()
    {
        _settingsRepo.GetUserSettings().Returns(new UserSettings { AutoDistributeEnabled = false });

        var result = _sut.AddUnconfigured("  Купить молоко  ");

        result.Added.Should().BeTrue();
        result.Recalculated.Should().BeFalse();
        result.Task.Should().NotBeNull();
        result.Task!.Title.Should().Be("Купить молоко");
        result.Task.Status.Should().Be(TaskStatus.NotConfigured);

        _taskRepo.Received(1).Add(Arg.Is<TaskItem>(t =>
            t.Title == "Купить молоко" &&
            t.Status == TaskStatus.NotConfigured));
        _plannerService.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
    }

    [Fact]
    public void AddUnconfigured_WhenAutoDistributeEnabled_CreatesTaskAndRecalculates()
    {
        UserSettings settings = new() { AutoDistributeEnabled = true };
        _settingsRepo.GetUserSettings().Returns(settings);

        var result = _sut.AddUnconfigured("Позвонить");

        result.Added.Should().BeTrue();
        result.Recalculated.Should().BeTrue();
        _taskRepo.Received(1).Add(Arg.Any<TaskItem>());
        _plannerService.Received(1).RecalculateAll(settings);
    }
}
