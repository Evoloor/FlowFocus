using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace FlowFocus.Tests.Presentation;

public class PlannerActionsUseCaseTests
{
    private readonly ISettingsRepository _settingsRepo = Substitute.For<ISettingsRepository>();
    private readonly IPlannerService _plannerService = Substitute.For<IPlannerService>();
    private readonly IServiceScopeFactory _scopeFactory = Substitute.For<IServiceScopeFactory>();
    private readonly IServiceScope _scope = Substitute.For<IServiceScope>();
    private readonly IServiceProvider _serviceProvider = Substitute.For<IServiceProvider>();
    private readonly PlannerActionsUseCase _sut;

    public PlannerActionsUseCaseTests()
    {
        _serviceProvider.GetService(typeof(IPlannerService)).Returns(_plannerService);
        _scope.ServiceProvider.Returns(_serviceProvider);
        _scopeFactory.CreateScope().Returns(_scope);
        _sut = new PlannerActionsUseCase(_settingsRepo, _scopeFactory);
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
    public void LoadShellSettings_SetDarkMode_AndSetAutoDistribute_WhenSettingsNull_DoNotThrow()
    {
        _settingsRepo.GetUserSettings().Returns((UserSettings)null!);

        var snapshot = _sut.LoadShellSettings();
        snapshot.IsDarkMode.Should().BeFalse();
        snapshot.AutoDistributeEnabled.Should().BeTrue();

        _sut.SetDarkMode(true);
        _sut.SetAutoDistribute(false);

        _settingsRepo.DidNotReceive().UpdateSettings(Arg.Any<UserSettings>());
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenSettingsExist_CreatesScopeDisposesItAndRunsPlanner()
    {
        UserSettings settings = new() { AutoDistributeEnabled = false };
        _settingsRepo.GetUserSettings().Returns(settings);

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: true);

        result.Status.Should().Be(RecalculationStatus.Success);
        settings.AutoDistributeEnabled.Should().BeTrue();
        _settingsRepo.Received(1).UpdateSettings(settings);
        _scopeFactory.Received(1).CreateScope();
        _plannerService.Received(1).RecalculateAll(settings);
        _scope.Received(1).Dispose();
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenSettingsNull_ReturnsSettingsNotFoundWithoutCreatingScope()
    {
        _settingsRepo.GetUserSettings().Returns((UserSettings)null!);

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: true);

        result.Status.Should().Be(RecalculationStatus.SettingsNotFound);
        _scopeFactory.DidNotReceive().CreateScope();
        _plannerService.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
    }

    [Fact]
    public async Task RecalculateAllAsync_WhenPlannerThrows_DisposesScopeAndReturnsError()
    {
        UserSettings settings = new();
        _settingsRepo.GetUserSettings().Returns(settings);
        _plannerService.When(p => p.RecalculateAll(settings)).Do(_ => throw new InvalidOperationException("Boom"));

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: false);

        result.Status.Should().Be(RecalculationStatus.Error);
        result.Message.Should().Be("Boom");
        _scopeFactory.Received(1).CreateScope();
        _scope.Received(1).Dispose();
    }

    [Fact]
    public async Task RecalculateAllAsync_WithClearDayFreeze_CallsClearOverload_AndFreezeHelpersDelegateToPlanner()
    {
        UserSettings settings = new();
        _settingsRepo.GetUserSettings().Returns(settings);
        _plannerService.IsDayFrozen(Arg.Any<TodoDay>()).Returns(true);

        _sut.IsTodayFrozen().Should().BeTrue();
        _sut.SetTodayFrozen(false);
        _plannerService.Received(1).SetDayFrozen(TodoDay.Today, false, settings);

        var result = await _sut.RecalculateAllAsync(autoDistributeEnabled: true, clearDayFreeze: true);
        result.Status.Should().Be(RecalculationStatus.Success);
        _plannerService.Received(1).RecalculateAll(settings, clearDayFreeze: true);
    }
}
