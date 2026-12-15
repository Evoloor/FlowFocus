using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class TaskActionsUseCaseTests : IntegrationTestBase
{
    private readonly TaskActionsUseCase _sut;

    public TaskActionsUseCaseTests()
    {
        _sut = new TaskActionsUseCase(TaskRepo, PlannerService, NotificationService);
    }

    [Fact]
    public void CompleteTask_ReturnsUnblockedTasks_UpdatesStatuses_AndNotifies()
    {
        var blocker = new TaskItemBuilder().WithId(1).WithTitle("Blocker").WithStatus(TaskStatus.Planned).Build();
        var blocked = new TaskItemBuilder().WithId(2).WithTitle("Blocked").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(blocked);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = blocked.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var notifiedCount = 0;
        NotificationService.OnTasksChanged += () => notifiedCount++;

        var result = _sut.CompleteTask(blocker.Id);

        result.UnblockedTasks.Should().ContainSingle(t => t.Id == blocked.Id);
        TaskRepo.GetById(blocker.Id)!.Status.Should().Be(TaskStatus.Completed);
        TaskRepo.GetById(blocked.Id)!.Status.Should().Be(TaskStatus.Planned);
        notifiedCount.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ReopenTask_ReopensTask_BlocksDependentAgain_AndNotifies()
    {
        var blocker = new TaskItemBuilder().WithId(10).WithTitle("Blocker").WithStatus(TaskStatus.Completed).Build();
        var dependent = new TaskItemBuilder().WithId(11).WithTitle("Dependent").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(dependent);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = dependent.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var notified = false;
        NotificationService.OnTasksChanged += () => notified = true;

        _sut.ReopenTask(blocker.Id);

        TaskRepo.GetById(blocker.Id)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(dependent.Id)!.Status.Should().Be(TaskStatus.Blocked);
        notified.Should().BeTrue();
    }

    [Fact]
    public void ToggleFavorite_PersistsFlag_AndNotifies()
    {
        var task = new TaskItemBuilder().WithId(20).WithTitle("Fav").WithFavorite(false).Build();
        TaskRepo.Add(task);

        var notified = false;
        NotificationService.OnTasksChanged += () => notified = true;

        _sut.ToggleFavorite(task);

        task.IsFavorite.Should().BeTrue();
        TaskRepo.GetById(task.Id)!.IsFavorite.Should().BeTrue();
        notified.Should().BeTrue();
    }

    [Fact]
    public void MarkIrrelevant_AndRestoreFromIrrelevant_UpdatesStatusAndBlockers()
    {
        var blocker = new TaskItemBuilder().WithId(30).WithTitle("Blocker").WithStatus(TaskStatus.Planned).Build();
        var dependent = new TaskItemBuilder().WithId(31).WithTitle("Dependent").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(dependent);
        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = dependent.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        _sut.MarkIrrelevant(blocker.Id);

        TaskRepo.GetById(blocker.Id)!.Status.Should().Be(TaskStatus.Irrelevant);
        TaskRepo.GetById(dependent.Id)!.Status.Should().Be(TaskStatus.Planned);

        _sut.RestoreFromIrrelevant(blocker.Id);

        TaskRepo.GetById(blocker.Id)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(dependent.Id)!.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void DeleteTask_DeletesTask_UpdatesBlockers_AndNotifies()
    {
        var blocker = new TaskItemBuilder().WithId(40).WithTitle("To Delete").WithStatus(TaskStatus.Planned).Build();
        var dependent = new TaskItemBuilder().WithId(41).WithTitle("Dependent").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(dependent);
        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = dependent.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var notified = false;
        NotificationService.OnTasksChanged += () => notified = true;

        _sut.DeleteTask(blocker.Id);

        TaskRepo.GetById(blocker.Id).Should().BeNull();
        TaskRepo.GetById(dependent.Id)!.Status.Should().Be(TaskStatus.Planned);
        notified.Should().BeTrue();
    }

    [Fact]
    public void MarkIrrelevant_AndDeleteTask_ReturnUnblockedTasks()
    {
        var b1 = new TaskItemBuilder().WithId(42).WithStatus(TaskStatus.Planned).Build();
        var t1 = new TaskItemBuilder().WithId(43).WithStatus(TaskStatus.Blocked).Build();
        var b2 = new TaskItemBuilder().WithId(44).WithStatus(TaskStatus.Planned).Build();
        var t2 = new TaskItemBuilder().WithId(45).WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(b1);
        TaskRepo.Add(t1);
        TaskRepo.Add(b2);
        TaskRepo.Add(t2);
        Context.TaskRelations.AddRange(
            new TaskRelation { SourceTaskId = b1.Id, TargetTaskId = t1.Id, Type = RelationType.Blocks },
            new TaskRelation { SourceTaskId = b2.Id, TargetTaskId = t2.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var irrelevantRes = _sut.MarkIrrelevant(b1.Id);
        irrelevantRes.UnblockedTasks.Should().ContainSingle(t => t.Id == t1.Id);

        var deleteRes = _sut.DeleteTask(b2.Id);
        deleteRes.UnblockedTasks.Should().ContainSingle(t => t.Id == t2.Id);
    }

    [Fact]
    public void SnoozeTask_AndUndoTaskChange_RestoresOriginalState()
    {
        var sutWithSettings = new TaskActionsUseCase(TaskRepo, PlannerService, NotificationService, SettingsRepo);
        var today = TodoDay.Today;
        var task = new TaskItemBuilder()
            .WithId(46)
            .WithScheduledDate(today.ToDateTime(), DateSource.Manual)
            .Build();
        TaskRepo.Add(task);

        var snapshot = sutWithSettings.SnoozeTask(task.Id, today.AddDays(3).ToDateTime());
        snapshot.Should().NotBeNull();
        TaskRepo.GetById(task.Id)!.IsSnoozeActive.Should().BeTrue();

        sutWithSettings.UndoTaskChange(snapshot!);
        var restored = TaskRepo.GetById(task.Id)!;
        restored.IsSnoozeActive.Should().BeFalse();
        restored.DateSource.Should().Be(DateSource.Manual);
        restored.ScheduledDate.Should().Be(today.ToDateTime());
    }

    [Fact]
    public void SnoozeTask_ThenFreezeTodayAndRevertAutoFill_RemovesBacklogReplacementAndLocksToday()
    {
        var sutWithSettings = new TaskActionsUseCase(TaskRepo, PlannerService, NotificationService, SettingsRepo);
        var today = TodoDay.Today;
        var settings = SettingsRepo.GetUserSettings();
        settings.DailyTimeLimit = 60;
        settings.AutoDistributeEnabled = true;
        SettingsRepo.UpdateSettings(settings);

        var taskA = new TaskItemBuilder()
            .WithId(47)
            .WithTitle("Сегодняшняя А")
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();
        var taskB = new TaskItemBuilder()
            .WithId(48)
            .WithTitle("Бэклог B")
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        var snapshot = sutWithSettings.SnoozeTask(taskA.Id, today.Tomorrow.ToDateTime());
        snapshot.Should().NotBeNull();
        snapshot!.AutoFilledTodayTaskIds.Should().Contain(taskB.Id);
        TaskRepo.GetById(taskB.Id)!.ScheduledDate.Should().Be(today.ToDateTime());

        sutWithSettings.FreezeTodayAndRevertAutoFill(snapshot);

        PlannerService.IsDayFrozen(today).Should().BeTrue();
        TaskRepo.GetById(taskB.Id)!.ScheduledDate.Should().NotBe(today.ToDateTime());
        TaskRepo.GetTodayTasks().Should().BeEmpty();
    }

    [Fact]
    public void ToggleSubtaskStatus_AndFavorite_UpdatesModelAndDatabase()
    {
        var (parent, subtasks) = TaskItemBuilder.CreateParentWithSubtasks(1, parentId: 50);
        TaskRepo.Add(parent);
        var subtask = subtasks[0];

        var notifiedCount = 0;
        NotificationService.OnTasksChanged += () => notifiedCount++;

        _sut.ToggleSubtaskStatus(subtask, completed: true);
        subtask.Status.Should().Be(TaskStatus.Completed);
        subtask.CompletedDate.Should().NotBeNull();

        _sut.ToggleSubtaskFavorite(subtask);
        subtask.IsFavorite.Should().BeTrue();

        var reloadedSubtask = TaskRepo.GetById(parent.Id)!.Subtasks.Single(s => s.Id == subtask.Id);
        reloadedSubtask.Status.Should().Be(TaskStatus.Completed);
        reloadedSubtask.IsFavorite.Should().BeTrue();
        notifiedCount.Should().BeGreaterThanOrEqualTo(2);

        // Повторное переключение: снятие завершения сбрасывает CompletedDate, снятие избранного -> false
        _sut.ToggleSubtaskStatus(subtask, completed: false);
        _sut.ToggleSubtaskFavorite(subtask);

        subtask.Status.Should().Be(TaskStatus.Planned);
        subtask.CompletedDate.Should().BeNull();
        subtask.IsFavorite.Should().BeFalse();

        var reopened = TaskRepo.GetById(parent.Id)!.Subtasks.Single(s => s.Id == subtask.Id);
        reopened.Status.Should().Be(TaskStatus.Planned);
        reopened.CompletedDate.Should().BeNull();
        reopened.IsFavorite.Should().BeFalse();
    }
}
