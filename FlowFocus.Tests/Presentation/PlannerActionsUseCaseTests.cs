using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.UseCases;
using FluentAssertions;
using NSubstitute;

namespace FlowFocus.Tests.Presentation;

public class PlannerActionsUseCaseTests
{
    private readonly ISettingsRepository _settingsRepo = Substitute.For<ISettingsRepository>();
    private readonly IPlannerService _plannerService = Substitute.For<IPlannerService>();
    private readonly INotificationService _notificationService = Substitute.For<INotificationService>();
    private readonly PlannerActionsUseCase _sut;

    public PlannerActionsUseCaseTests()
    {
        _sut = new PlannerActionsUseCase(_settingsRepo, _plannerService, _notificationService);
    }

    [Fact]
    public void LoadShellSettings_SetDarkMode_AndSetAutoDistribute_PersistValues()
    {
        UserSettings settings = new() { IsDarkMode = true, AutoDistributeEnabled = false };
        _settingsRepo.GetUserSettings().Returns(settings);

        var snapshot = _sut.LoadShellSettings();
        snapshot.IsDarkMode.Should().BeTrue();
        snapshot.AutoDistributeEnabled.Should().BeFalse();

        _sut.SetDarkMode(false);
        settings.IsDarkMode.Should().BeFalse();
        _settingsRepo.Received(1).UpdateSettings(settings);

        _sut.SetAutoDistribute(true);
        settings.AutoDistributeEnabled.Should().BeTrue();
        _settingsRepo.Received(2).UpdateSettings(settings);
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenSettingsExist_UpdatesAutoDistributeRunsPlannerAndNotifies()
    {
        UserSettings settings = new() { AutoDistributeEnabled = false };
        _settingsRepo.GetUserSettings().Returns(settings);

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: true);

        result.Status.Should().Be(RecalculationStatus.Success);
        settings.AutoDistributeEnabled.Should().BeTrue();
        _settingsRepo.Received(1).UpdateSettings(settings);
        _plannerService.Received(1).RecalculateAll(settings);
        _notificationService.Received(1).NotifyTasksChanged();
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenSettingsNull_ReturnsSettingsNotFound()
    {
        _settingsRepo.GetUserSettings().Returns((UserSettings)null!);

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: true);

        result.Status.Should().Be(RecalculationStatus.SettingsNotFound);
        _plannerService.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
        _notificationService.DidNotReceive().NotifyTasksChanged();
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenPlannerThrows_ReturnsError()
    {
        UserSettings settings = new();
        _settingsRepo.GetUserSettings().Returns(settings);
        _plannerService.When(p => p.RecalculateAll(settings)).Do(_ => throw new InvalidOperationException("Boom"));

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: false);

        result.Status.Should().Be(RecalculationStatus.Error);
        result.Message.Should().Be("Boom");
        _notificationService.DidNotReceive().NotifyTasksChanged();
    }
}
