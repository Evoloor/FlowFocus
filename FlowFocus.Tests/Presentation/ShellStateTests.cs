using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.State;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class ShellStateTests : IntegrationTestBase
{
    private ServiceProvider BuildProvider(ISettingsRepository? settingsRepo = null, ITaskRepository? taskRepo = null)
    {
        ServiceCollection services = new();
        services.AddSingleton(settingsRepo ?? SettingsRepo);
        services.AddSingleton(taskRepo ?? TaskRepo);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Constructor_LoadsInitialSettingsAndNotConfiguredCount()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.HideTaskTitlesDefault = true;
        SettingsRepo.UpdateSettings(settings);

        TaskRepo.Add(new TaskItemBuilder().WithId(1).WithTitle("Ненастроенная").WithStatus(TaskStatus.NotConfigured).Build());
        TaskRepo.Add(new TaskItemBuilder().WithId(2).WithTitle("Запланированная").WithStatus(TaskStatus.Planned).Build());

        using var provider = BuildProvider();
        using ShellState sut = new(provider.GetRequiredService<IServiceScopeFactory>(), NotificationService);

        sut.Settings.Should().NotBeNull();
        sut.Settings!.HideTaskTitlesDefault.Should().BeTrue();
        sut.NotConfiguredCount.Should().Be(1);
    }

    [Fact]
    public void OnTasksChanged_RefreshesNotConfiguredCount_UntilDisposed()
    {
        using var provider = BuildProvider();
        using var sut = new ShellState(provider.GetRequiredService<IServiceScopeFactory>(), NotificationService);

        var countEvents = 0;
        sut.NotConfiguredCountChanged += () => countEvents++;

        sut.NotConfiguredCount.Should().Be(0);

        TaskRepo.Add(new TaskItemBuilder().WithId(10).WithTitle("Новая ненастроенная").WithStatus(TaskStatus.NotConfigured).Build());

        sut.NotConfiguredCount.Should().Be(1);
        countEvents.Should().Be(1);

        sut.Dispose();
        sut.Dispose(); // идемпотентность

        TaskRepo.Add(new TaskItemBuilder().WithId(11).WithTitle("После Dispose").WithStatus(TaskStatus.NotConfigured).Build());
        countEvents.Should().Be(1);
    }

    [Fact]
    public void OnSettingsChanged_RefreshesSettingsOnceAcrossMultipleSubscribers_UntilDisposed()
    {
        var settingsRepoMock = Substitute.For<ISettingsRepository>();
        var taskRepoMock = Substitute.For<ITaskRepository>();
        UserSettings current = new() { HideTaskTitlesDefault = false };
        settingsRepoMock.GetUserSettings().Returns(_ => new UserSettings { HideTaskTitlesDefault = current.HideTaskTitlesDefault });
        taskRepoMock.GetNotConfiguredCount().Returns(0);

        using var provider = BuildProvider(settingsRepoMock, taskRepoMock);
        using ShellState sut = new(provider.GetRequiredService<IServiceScopeFactory>(), NotificationService);

        var subscriber1Calls = 0;
        var subscriber2Calls = 0;
        sut.SettingsChanged += () => subscriber1Calls++;
        sut.SettingsChanged += () => subscriber2Calls++;

        settingsRepoMock.ClearReceivedCalls();

        current.HideTaskTitlesDefault = true;
        NotificationService.NotifySettingsChanged();

        settingsRepoMock.Received(1).GetUserSettings();
        sut.Settings!.HideTaskTitlesDefault.Should().BeTrue();
        subscriber1Calls.Should().Be(1);
        subscriber2Calls.Should().Be(1);

        sut.Dispose();
        NotificationService.NotifySettingsChanged();

        settingsRepoMock.Received(1).GetUserSettings();
        subscriber1Calls.Should().Be(1);
        subscriber2Calls.Should().Be(1);
    }
}
