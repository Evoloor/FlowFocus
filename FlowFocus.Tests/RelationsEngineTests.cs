using FluentAssertions;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Tests.Builders;
using JetBrains.Annotations;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

/// <summary>
/// Unit tests for task relations, blocker cascades, unblocking mechanics, and graph persistence.
/// </summary>
[UsedImplicitly]
[Trait("Category", "Relations")]
[Collection("StaticState")]
public class RelationsEngineTests : IntegrationTestBase
{
    /// <summary>
    /// Verifies that when a blocked task's priority escalates to critical (Priority 1),
    /// its blocker cascades to critical priority and legitimately bypasses daily limits to be scheduled today.
    /// </summary>
    [Fact]
    public void EscalatedBlockerChain_LegitimatelyBypassesLimits_AsCriticalPriority()
    {
        // Arrange
        var priorities = Context.Priorities.OrderBy(p => p.Order).ToList();
        var critical = priorities[0];
        var low = priorities[3];

        // Забиваем день "мусорной" задачей, чтобы лимит был исчерпан
        var fillerTask = new TaskItemBuilder().WithId(10).WithPriorityId(low.Id)
            .WithEstimatedMinutes(240).WithDateSource(DateSource.AutoFlexible).WithStatus(TaskStatus.Planned).Build();

        // Блокер (низкий приоритет)
        var blocker = new TaskItemBuilder().WithId(11).WithPriorityId(low.Id)
            .WithEstimatedMinutes(120).WithDateSource(DateSource.AutoFlexible).WithStatus(TaskStatus.Planned).Build();
        
        // Заблокированная (низкий приоритет, но с правилом повышения СЕГОДНЯ)
        var blocked = new TaskItemBuilder().WithId(12).WithPriorityId(low.Id)
            .WithEstimatedMinutes(120).WithDateSource(DateSource.AutoFlexible).WithStatus(TaskStatus.Planned).Build();
        blocked.PriorityEscalations.Add(new() { TargetPriorityId = critical.Id, EscalationDate = TodoDay.Today.ToDateTime() });

        Context.Tasks.AddRange(fillerTask, blocker, blocked);
        Context.TaskRelations.Add(new() { SourceTaskId = 11, TargetTaskId = 12, Type = RelationType.Blocks });
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(240).Build();

        // Act: Полный цикл планировщика (Актуализация -> Нормализация -> Распределение)
        PlannerService.ActualizePriorities();
        PlannerService.NormalizeBlockerPriorities();
        PlannerService.DistributeTasks(settings);

        // Assert: Критический блокер встаёт на сегодня в обход лимита, а заблокированная ждёт его завершения
        var savedBlocker = TaskRepo.GetById(11);
        var savedBlocked = TaskRepo.GetById(12);

        savedBlocker!.PriorityId.Should().Be(critical.Id, "Блокер должен каскадно повыситься");
        savedBlocker.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime(), "Критический блокер должен встать на сегодня в обход лимита");
        savedBlocked!.ScheduledDate.Should().BeNull("Заблокированная гибкая задача не должна распределяться до завершения блокера");

        // Act 2: После завершения блокера разблокированная критическая задача сразу встаёт на сегодня в обход лимита
        TaskRepo.CompleteTask(blocker.Id);
        PlannerService.DistributeTasks(settings);
        TaskRepo.GetById(12)!.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
    }

    /// <summary>
    /// Verifies that setting a blocker deadline later than the blocked task deadline throws a validation exception.
    /// </summary>
    [Fact]
    public void BlockerDeadlineLaterThanBlockedTask_ThrowsValidationError()
    {
        // Arrange
        var blocker = new TaskItemBuilder().WithId(1)
            .WithScheduledDate(new DateTime(2026, 8, 15)).Build();
        var blocked = new TaskItemBuilder().WithId(2)
            .WithScheduledDate(new DateTime(2026, 8, 10)).Build();

        // Act: Call real domain validator
        var act = () => TaskRelationValidator.ValidateNewRelation(sourceTask: blocker, targetTask: blocked, type: RelationType.Blocks);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage(expectedWildcardPattern: "*не может быть позже дедлайна*");
    }

    /// <summary>
    /// Verifies that completing the sole blocker removes blocked status from target task.
    /// </summary>
    [Fact]
    public void CompleteSoleBlocker_RemovesBlockedStatusFromTargetTask()
    {
        // Arrange
        (var blocker, var blocked) = TaskItemBuilder.CreateBlockedChain(101, 102);
        Context.Tasks.AddRange(blocker, blocked);
        Context.TaskRelations.Add(new() { Id = 1001, SourceTaskId = blocker.Id, TargetTaskId = blocked.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act
        TaskRepo.CompleteTask(blocker.Id);

        // Assert
        var updatedB = TaskRepo.GetById(blocked.Id);
        updatedB.Should().NotBeNull();
        updatedB!.IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that completing one of multiple blockers leaves target task blocked by remaining blockers.
    /// </summary>
    [Fact]
    public void CompleteOneOfMultipleBlockers_TaskRemainsBlocked()
    {
        // Arrange
        TaskItem taskA = new() { Id = 201, Title = "Blocker A", Status = TaskStatus.Planned };
        TaskItem taskC = new() { Id = 203, Title = "Blocker C", Status = TaskStatus.Planned };
        TaskItem taskB = new() { Id = 202, Title = "Blocked B", Status = TaskStatus.Planned };
        Context.Tasks.AddRange(taskA, taskC, taskB);

        Context.TaskRelations.Add(new() { Id = 2001, SourceTaskId = taskA.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.TaskRelations.Add(new() { Id = 2002, SourceTaskId = taskC.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act
        TaskRepo.CompleteTask(taskA.Id);

        // Assert
        var updatedB = TaskRepo.GetById(taskB.Id);
        updatedB.Should().NotBeNull();
        updatedB!.IsBlocked.Should().BeTrue();
    }

    /// <summary>
    /// Verifies that a single relation record in DB exposes bidirectional navigation properties in repository queries.
    /// </summary>
    [Fact]
    public void SingleRelationRecordInDb_ExposesBidirectionalNavigation()
    {
        // Arrange
        TaskItem taskA = new() { Id = 301, Title = "Task A", Status = TaskStatus.Planned };
        TaskItem taskB = new() { Id = 302, Title = "Task B", Status = TaskStatus.Planned };
        Context.Tasks.AddRange(taskA, taskB);

        Context.TaskRelations.Add(new() { Id = 3001, SourceTaskId = taskA.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act
        var fetchedA = TaskRepo.GetById(taskA.Id);
        var fetchedB = TaskRepo.GetById(taskB.Id);

        // Assert
        fetchedA!.Relations.Should().ContainSingle(r => r.TargetTaskId == taskB.Id && r.Type == RelationType.Blocks);
        fetchedB!.InverseRelations.Should().ContainSingle(r => r.SourceTaskId == taskA.Id && r.Type == RelationType.Blocks);
    }

    /// <summary>
    /// Verifies that saving a task with attached relations does not throw entity graph tracking exceptions.
    /// </summary>
    [Fact]
    public void SaveTaskWithAttachedRelations_DoesNotThrowEntityTrackingException()
    {
        // Arrange
        TaskItem taskB = new() { Id = 602, Title = "Target B", Status = TaskStatus.Planned };
        Context.Tasks.Add(taskB);
        Context.SaveChanges();

        var taskA = new TaskItemBuilder().WithId(601).WithTitle("Source A").Build();
        taskA.Relations.Add(new() { SourceTaskId = 601, TargetTaskId = 602, Type = RelationType.Blocks });

        // Act
        var act = () => TaskRepo.Add(taskA);

        // Assert
        act.Should().NotThrow();
        var savedA = TaskRepo.GetById(601);
        savedA.Should().NotBeNull();
        savedA!.Relations.Should().ContainSingle(r => r.TargetTaskId == 602 && r.Type == RelationType.Blocks);
    }

    /// <summary>
    /// Verifies that completing or marking irrelevant a blocked task removes incoming blocker relations.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompleteOrMarkIrrelevantBlockedTask_RemovesIncomingBlockerRelations(bool completeInsteadOfIrrelevant)
    {
        // Arrange
        TaskItem taskA1 = new() { Id = 701, Title = "Blocker A1", Status = TaskStatus.Planned };
        TaskItem taskA2 = new() { Id = 702, Title = "Blocker A2", Status = TaskStatus.Planned };
        TaskItem taskB = new() { Id = 703, Title = "Blocked Task B", Status = TaskStatus.Planned };

        Context.Tasks.AddRange(taskA1, taskA2, taskB);
        Context.TaskRelations.Add(new() { Id = 7001, SourceTaskId = taskA1.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.TaskRelations.Add(new() { Id = 7002, SourceTaskId = taskA2.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act
        if (completeInsteadOfIrrelevant)
        {
            TaskRepo.CompleteTask(taskB.Id);
        }
        else
        {
            TaskRepo.MarkIrrelevant(taskB.Id);
        }

        // Assert
        var savedB = TaskRepo.GetById(taskB.Id);
        var remainingRelationsToB = Context.TaskRelations
            .Where(r => r.TargetTaskId == taskB.Id && r.Type == RelationType.Blocks)
            .ToList();

        savedB.Should().NotBeNull();
        savedB!.Status.Should().Be(completeInsteadOfIrrelevant ? TaskStatus.Completed : TaskStatus.Irrelevant);
        remainingRelationsToB.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that approaching deadlines convert blockers to AutoFixed when buffer is exhausted.
    /// </summary>
    [Fact]
    public void ApproachingDeadline_ConvertsBlockersToAutoFixedWhenBufferExhausted()
    {
        // Arrange
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = today.AddDays(1);

        TaskItem todayFiller = new()
        {
            Id = 300, Title = "Today Filler", ScheduledDate = today, DateSource = DateSource.Manual,
            Status = TaskStatus.Planned, EstimatedMinutes = 300
        };
        TaskItem taskA = new()
        {
            Id = 301, Title = "Blocking Task A", DateSource = DateSource.AutoFlexible, Status = TaskStatus.Planned,
            EstimatedMinutes = 300
        };
        TaskItem taskB = new()
        {
            Id = 302, Title = "Blocked Task B with Manual Date", ScheduledDate = tomorrow,
            DateSource = DateSource.Manual, Status = TaskStatus.Planned, EstimatedMinutes = 300
        };
        Context.Tasks.AddRange(todayFiller, taskA, taskB);

        Context.TaskRelations.Add(new() { Id = 3001, SourceTaskId = taskA.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        UserSettings settings = new() { DailyTimeLimit = 300, DailyComplexityLimit = 100, DailyTaskLimit = 10 };

        // Act
        PlannerService.DistributeTasks(settings);

        var updatedTaskA = TaskRepo.GetById(taskA.Id);

        // Assert
        updatedTaskA.Should().NotBeNull();
        updatedTaskA!.DateSource.Should().Be(DateSource.AutoFixed);
        updatedTaskA.ScheduledDate.Should().Be(tomorrow);
    }

    /// <summary>
    /// Verifies that unconfigured tasks transition to Blocked status when saved with active blockers.
    /// </summary>
    [Fact]
    public void NotConfiguredTask_WhenSavedWithActiveBlocker_TransitionsToBlockedStatus()
    {
        // Arrange
        var blocker = new TaskItemBuilder().WithId(201).WithStatus(TaskStatus.Planned).Build();
        var notConfiguredTask = new TaskItemBuilder().WithId(202).WithStatus(TaskStatus.NotConfigured).Build();

        Context.Tasks.AddRange(blocker, notConfiguredTask);
        Context.TaskRelations.Add(new() { SourceTaskId = blocker.Id, TargetTaskId = notConfiguredTask.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act 1: Verify relation addition did not automatically alter status
        var taskBeforeEdit = TaskRepo.GetById(notConfiguredTask.Id);
        taskBeforeEdit!.Status.Should().Be(TaskStatus.NotConfigured);

        // Act 2: User configures task and saves
        taskBeforeEdit.Title = "Настроенное название";
        taskBeforeEdit.Status = TaskStatus.Planned;

        TaskRepo.Update(taskBeforeEdit);

        // Assert: Repository/Service forces status to "Blocked"
        var savedTask = TaskRepo.GetById(notConfiguredTask.Id);
        savedTask!.Status.Should().Be(TaskStatus.Blocked);
    }

    /// <summary>
    /// Verifies that priority escalation of a blocked task forces cascade priority increases on blockers.
    /// </summary>
    [Fact]
    public void AutoEscalation_OfBlockedTask_ForcesCascadePriorityIncreaseOnBlockers()
    {
        // Arrange
        var priorities = Context.Priorities.OrderBy(p => p.Order).ToList();
        var critical = priorities[0];
        var low = priorities[3];

        var blocker = new TaskItemBuilder().WithId(501).WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned).Build();
        var blocked = new TaskItemBuilder().WithId(502).WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned).Build();
        blocked.PriorityEscalations.Add(new() { TargetPriorityId = critical.Id, EscalationDate = TodoDay.Today.ToDateTime() });

        Context.Tasks.AddRange(blocker, blocked);
        Context.TaskRelations.Add(new() { SourceTaskId = blocker.Id, TargetTaskId = blocked.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act
        PlannerService.ActualizePriorities();
        TaskRepo.SaveChanges();

        // Assert
        var updatedBlocker = TaskRepo.GetById(blocker.Id);
        var updatedBlocked = TaskRepo.GetById(blocked.Id);

        updatedBlocked!.PriorityId.Should().Be(critical.Id);
        updatedBlocker!.PriorityId.Should().Be(critical.Id);
    }

    /// <summary>
    /// Verifies that updating a task whose blocker is completed or irrelevant does not mark it as Blocked,
    /// even when the blocker is not tracked in the DbContext ChangeTracker.
    /// </summary>
    [Theory]
    [InlineData(TaskStatus.Completed)]
    [InlineData(TaskStatus.Irrelevant)]
    public void UpdateTask_WithInactiveBlocker_DoesNotTransitionToBlockedStatus(TaskStatus blockerStatus)
    {
        // Arrange
        var blocker = new TaskItemBuilder().WithId(601).WithStatus(blockerStatus).Build();
        var task = new TaskItemBuilder().WithId(602).WithTitle("Original").WithStatus(TaskStatus.Planned).Build();

        Context.Tasks.AddRange(blocker, task);
        Context.TaskRelations.Add(new() { Id = 6001, SourceTaskId = blocker.Id, TargetTaskId = task.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Clear ChangeTracker so blocker is not fixed up in memory unless explicitly loaded
        Context.ChangeTracker.Clear();

        var taskToEdit = TaskRepo.GetById(task.Id)!;
        taskToEdit.Title = "Updated Title";

        // Act
        TaskRepo.Update(taskToEdit);

        // Assert
        var savedTask = TaskRepo.GetById(task.Id);
        savedTask!.Status.Should().Be(TaskStatus.Planned);
        savedTask.IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that TaskItem.IsBlocked does not treat a relation with null SourceTask as an active blocker.
    /// </summary>
    [Fact]
    public void IsBlocked_WhenSourceTaskIsNull_ReturnsFalse()
    {
        // Arrange
        var task = new TaskItemBuilder().WithId(610).WithStatus(TaskStatus.Planned).Build();
        task.InverseRelations.Add(new TaskRelation
        {
            SourceTaskId = 999,
            TargetTaskId = task.Id,
            Type = RelationType.Blocks,
            SourceTask = null
        });

        // Assert
        task.IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that adding a new task with an incoming blocker relation resolves blocker status on save.
    /// </summary>
    [Theory]
    [InlineData(TaskStatus.Planned, TaskStatus.Blocked)]
    [InlineData(TaskStatus.Completed, TaskStatus.Planned)]
    public void AddTask_WithIncomingBlockerRelation_SetsExpectedStatus(TaskStatus blockerStatus, TaskStatus expectedStatus)
    {
        // Arrange
        var blocker = new TaskItemBuilder().WithId(620).WithStatus(blockerStatus).Build();
        Context.Tasks.Add(blocker);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var newTask = new TaskItemBuilder().WithId(621).WithStatus(TaskStatus.Planned).Build();
        newTask.InverseRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = newTask.Id,
            Type = RelationType.Blocks
        });

        // Act
        TaskRepo.Add(newTask);

        // Assert
        var savedTask = TaskRepo.GetById(newTask.Id);
        savedTask!.Status.Should().Be(expectedStatus);
    }

    /// <summary>
    /// Verifies that completing a blocker unblocks BOTH blocked tasks in the database,
    /// persisting across DbContext ChangeTracker clear and repository cache refresh.
    /// </summary>
    [Fact]
    public void CompleteBlocker_WithTwoBlockedTasks_PersistsUnblockedPlannedStatusForBoth()
    {
        // Arrange
        var blocker = new TaskItemBuilder().WithId(701).WithTitle("Blocker").WithStatus(TaskStatus.Planned).Build();
        var blocked1 = new TaskItemBuilder().WithId(702).WithTitle("Blocked 1").WithStatus(TaskStatus.Blocked).Build();
        var blocked2 = new TaskItemBuilder().WithId(703).WithTitle("Blocked 2").WithStatus(TaskStatus.Blocked).Build();

        Context.Tasks.AddRange(blocker, blocked1, blocked2);
        Context.TaskRelations.AddRange(
            new TaskRelation { Id = 7101, SourceTaskId = blocker.Id, TargetTaskId = blocked1.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 7102, SourceTaskId = blocker.Id, TargetTaskId = blocked2.Id, Type = RelationType.Blocks }
        );
        Context.SaveChanges();

        // Act
        TaskRepo.CompleteTask(blocker.Id);
        PlannerService.UpdateBlockedStatuses();

        Context.ChangeTracker.Clear();
        NotificationService.NotifyTasksChanged();

        // Assert
        TaskRepo.GetById(blocked1.Id)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(blocked2.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    /// <summary>
    /// Verifies that GetTasksUnblockedBy excludes tasks still blocked by an inactive condition and inactive tasks.
    /// </summary>
    [Fact]
    public void GetTasksUnblockedBy_ExcludesTasksWithInactiveConditionOrInactiveStatus()
    {
        // Arrange
        var inactiveCondition = ConditionRepo.GetOrCreate("Условие выключено");
        var blocker = new TaskItemBuilder().WithId(711).WithTitle("Blocker").WithStatus(TaskStatus.Planned).Build();
        var readyTarget = new TaskItemBuilder().WithId(712).WithTitle("Ready").WithStatus(TaskStatus.Blocked).Build();
        var condBlockedTarget = new TaskItemBuilder().WithId(713).WithTitle("Cond Blocked").WithStatus(TaskStatus.Blocked).Build();
        condBlockedTarget.Conditions.Add(new() { TaskId = condBlockedTarget.Id, ConditionId = inactiveCondition.Id });
        var notConfiguredTarget = new TaskItemBuilder().WithId(714).WithTitle("NotConfigured").WithStatus(TaskStatus.NotConfigured).Build();

        Context.Tasks.AddRange(blocker, readyTarget, condBlockedTarget, notConfiguredTarget);
        Context.TaskRelations.AddRange(
            new TaskRelation { Id = 7201, SourceTaskId = blocker.Id, TargetTaskId = readyTarget.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 7202, SourceTaskId = blocker.Id, TargetTaskId = condBlockedTarget.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 7203, SourceTaskId = blocker.Id, TargetTaskId = notConfiguredTarget.Id, Type = RelationType.Blocks }
        );
        Context.SaveChanges();

        // Act
        var unblocked = TaskRepo.GetTasksUnblockedBy(blocker.Id);

        // Assert
        unblocked.Should().ContainSingle(t => t.Id == readyTarget.Id);
    }

    [Fact]
    public void DistributeTasks_ExcludesBlockedFlexibleTask_ClearsStaleDate_AndDoesNotConsumeLimit()
    {
        // Arrange
        var today = TodoDay.Today.ToDateTime();

        var blocker = new TaskItemBuilder()
            .WithId(721)
            .WithTitle("Blocker")
            .WithScheduledDate(today.AddDays(1), DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();

        var blockedFlexible = new TaskItemBuilder()
            .WithId(722)
            .WithTitle("Blocked Flexible")
            .WithPriorityId(Context.Priorities.OrderBy(p => p.Order).First().Id)
            .WithScheduledDate(today, DateSource.AutoFlexible)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        var freeFlexible = new TaskItemBuilder()
            .WithId(723)
            .WithTitle("Free Flexible")
            .WithPriorityId(Context.Priorities.OrderByDescending(p => p.Order).First().Id)
            .WithDateSource(DateSource.AutoFlexible)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();

        Context.Tasks.AddRange(blocker, blockedFlexible, freeFlexible);
        Context.TaskRelations.Add(new TaskRelation
        {
            Id = 7301,
            SourceTaskId = blocker.Id,
            TargetTaskId = blockedFlexible.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();

        // Act
        PlannerService.DistributeTasks(settings);

        // Assert
        TaskRepo.GetById(blockedFlexible.Id)!.ScheduledDate.Should().BeNull();
        TaskRepo.GetById(freeFlexible.Id)!.ScheduledDate.Should().Be(today);
    }

    [Fact]
    public void DistributeTasks_PullsEntireBlockerChain_ToTargetFixedDate()
    {
        // Arrange: C -> A -> B(Manual on tomorrow) при исчерпанных лимитах на сегодня и завтра
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var todayFiller = new TaskItemBuilder()
            .WithId(729)
            .WithTitle("Today Filler")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var tomorrowFiller = new TaskItemBuilder()
            .WithId(730)
            .WithTitle("Tomorrow Filler")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var taskC = new TaskItemBuilder()
            .WithId(731)
            .WithTitle("Root Blocker C")
            .WithDateSource(DateSource.AutoFlexible)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var taskA = new TaskItemBuilder()
            .WithId(732)
            .WithTitle("Middle Blocker A")
            .WithDateSource(DateSource.AutoFlexible)
            .WithStatus(TaskStatus.Blocked)
            .Build();
        var taskB = new TaskItemBuilder()
            .WithId(733)
            .WithTitle("Target B")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        Context.Tasks.AddRange(todayFiller, tomorrowFiller, taskC, taskA, taskB);
        Context.TaskRelations.AddRange(
            new TaskRelation { Id = 7401, SourceTaskId = taskC.Id, TargetTaskId = taskA.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 7402, SourceTaskId = taskA.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks }
        );
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();

        // Act
        PlannerService.DistributeTasks(settings);

        // Assert
        var savedA = TaskRepo.GetById(taskA.Id)!;
        var savedC = TaskRepo.GetById(taskC.Id)!;
        savedA.DateSource.Should().Be(DateSource.AutoFixed);
        savedA.ScheduledDate.Should().Be(tomorrow);
        savedC.DateSource.Should().Be(DateSource.AutoFixed);
        savedC.ScheduledDate.Should().Be(tomorrow);
    }

    [Fact]
    public void DistributeTasks_WhenTargetDateMovesOrRelationDeleted_UpdatesAndReleasesPulledBlocker()
    {
        // Arrange
        var today = TodoDay.Today.ToDateTime();
        var day1 = today.AddDays(1);
        var day2 = today.AddDays(2);

        var todayFiller = new TaskItemBuilder()
            .WithId(739)
            .WithTitle("Today Filler")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var day1Filler = new TaskItemBuilder()
            .WithId(740)
            .WithTitle("Day1 Filler")
            .WithScheduledDate(day1, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var blocker = new TaskItemBuilder()
            .WithId(741)
            .WithTitle("Blocker")
            .WithDateSource(DateSource.AutoFlexible)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var target = new TaskItemBuilder()
            .WithId(742)
            .WithTitle("Target")
            .WithScheduledDate(day1, DateSource.Manual)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        var rel = new TaskRelation
        {
            Id = 7501,
            SourceTaskId = blocker.Id,
            TargetTaskId = target.Id,
            Type = RelationType.Blocks
        };

        Context.Tasks.AddRange(todayFiller, day1Filler, blocker, target);
        Context.TaskRelations.Add(rel);
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();

        // Act 1: Initial pull to day1 on time deficit
        PlannerService.DistributeTasks(settings);
        TaskRepo.GetById(blocker.Id)!.DateSource.Should().Be(DateSource.AutoFixed);
        TaskRepo.GetById(blocker.Id)!.ScheduledDate.Should().Be(day1);

        // Act 2: Move target manual date to day2
        TaskRepo.UpdateTaskSchedule(target.Id, day2, DateSource.Manual);
        PlannerService.DistributeTasks(settings);
        TaskRepo.GetById(blocker.Id)!.DateSource.Should().Be(DateSource.AutoFixed);
        TaskRepo.GetById(blocker.Id)!.ScheduledDate.Should().Be(day2);

        // Act 3: Delete relation and free Today -> blocker resets back to AutoFlexible on Today
        TaskRepo.DeleteRelation(rel.Id);
        TaskRepo.Delete(todayFiller.Id);
        PlannerService.DistributeTasks(settings);
        var released = TaskRepo.GetById(blocker.Id)!;
        released.DateSource.Should().Be(DateSource.AutoFlexible);
        released.ScheduledDate.Should().Be(today);
    }

    [Fact]
    public void DistributeTasks_WhenNoTimeDeficit_SchedulesUrgentBlockerTodayInsteadOfDeferringToTargetDate()
    {
        // Arrange
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();
        var targetDeadline = today.AddDays(7);

        var critical = Context.Priorities.OrderBy(p => p.Order).First();
        var low = Context.Priorities.OrderByDescending(p => p.Order).First();

        var urgentBlocker = new TaskItemBuilder()
            .WithId(751)
            .WithTitle("Urgent Blocker A")
            .WithPriorityId(critical.Id)
            .WithDateSource(DateSource.AutoFlexible)
            .WithEstimatedMinutes(30)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var urgentTarget = new TaskItemBuilder()
            .WithId(752)
            .WithTitle("Urgent Target B")
            .WithPriorityId(critical.Id)
            .WithScheduledDate(targetDeadline, DateSource.Manual)
            .WithEstimatedMinutes(30)
            .WithStatus(TaskStatus.Blocked)
            .Build();
        var lowPriorityTask = new TaskItemBuilder()
            .WithId(753)
            .WithTitle("Low Priority Task")
            .WithPriorityId(low.Id)
            .WithDateSource(DateSource.AutoFlexible)
            .WithEstimatedMinutes(30)
            .WithStatus(TaskStatus.Planned)
            .Build();

        Context.Tasks.AddRange(urgentBlocker, urgentTarget, lowPriorityTask);
        Context.TaskRelations.Add(new TaskRelation
        {
            Id = 7601,
            SourceTaskId = urgentBlocker.Id,
            TargetTaskId = urgentTarget.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTaskLimit(1).WithDailyTimeLimit(180).Build();

        // Act
        PlannerService.DistributeTasks(settings);

        // Assert: Без дефицита блокер идёт по стандартному флоу (сегодня, AutoFlexible), а не откладывается на неделю к цели
        var savedBlocker = TaskRepo.GetById(urgentBlocker.Id)!;
        var savedLow = TaskRepo.GetById(lowPriorityTask.Id)!;
        savedBlocker.DateSource.Should().Be(DateSource.AutoFlexible);
        savedBlocker.ScheduledDate.Should().Be(today);
        savedLow.ScheduledDate.Should().Be(tomorrow);
    }

    [Fact]
    public void DistributeTasks_DoesNotPullBlockerDate_WhenBlockedTaskIsAutoFixedRecurring()
    {
        // Arrange: Today & Tomorrow fillers exhaust daily limits, blocker blocks an AutoFixed recurring task
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var todayFiller = new TaskItemBuilder()
            .WithId(761)
            .WithTitle("Today Filler")
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var tomorrowFiller = new TaskItemBuilder()
            .WithId(762)
            .WithTitle("Tomorrow Filler")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var blocker = new TaskItemBuilder()
            .WithId(763)
            .WithTitle("Blocker")
            .WithDateSource(DateSource.AutoFlexible)
            .WithEstimatedMinutes(60)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var recurringTarget = new TaskItemBuilder()
            .WithId(764)
            .WithTitle("Recurring AutoFixed Target")
            .WithRecurrence(RecurrenceType.EveryN, 1)
            .WithScheduledDate(tomorrow, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        Context.Tasks.AddRange(todayFiller, tomorrowFiller, blocker, recurringTarget);
        Context.TaskRelations.Add(new TaskRelation
        {
            Id = 7701,
            SourceTaskId = blocker.Id,
            TargetTaskId = recurringTarget.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();

        // Act
        PlannerService.DistributeTasks(settings);

        // Assert: Interval EveryN blocked target clears its AutoFixed date and does not pull blocker's date
        var savedBlocker = TaskRepo.GetById(blocker.Id)!;
        var savedTarget = TaskRepo.GetById(recurringTarget.Id)!;
        savedBlocker.DateSource.Should().Be(DateSource.AutoFlexible);
        savedBlocker.ScheduledDate.Should().BeNull();
        savedTarget.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void IsBlocked_WhenOnlyBlockerIsNotConfigured_ReturnsFalse()
    {
        var notConfiguredBlocker = new TaskItemBuilder()
            .WithId(770)
            .WithTitle("Ненастроенный блокер")
            .WithStatus(TaskStatus.NotConfigured)
            .Build();

        var target = new TaskItemBuilder()
            .WithId(771)
            .WithTitle("Целевая задача")
            .WithStatus(TaskStatus.Planned)
            .Build();

        target.InverseRelations.Add(new TaskRelation
        {
            SourceTaskId = notConfiguredBlocker.Id,
            SourceTask = notConfiguredBlocker,
            TargetTaskId = target.Id,
            Type = RelationType.Blocks
        });

        target.IsBlocked.Should().BeFalse();
    }

    [Fact]
    public void NormalizeBlockerPriorities_MultiHopChain_CascadesTransitively_WhileRelatedToDoesNotCascade()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var low = priorities[^1];

        // C -> A -> B (Blocks), plus D --RelatedTo--> B (must not cascade)
        var taskC = new TaskItemBuilder().WithId(780).WithTitle("Hop C").WithPriorityId(low.Id).Build();
        var taskA = new TaskItemBuilder().WithId(781).WithTitle("Hop A").WithPriorityId(low.Id).Build();
        var taskB = new TaskItemBuilder().WithId(782).WithTitle("Target B").WithPriorityId(critical.Id).Build();
        var relatedD = new TaskItemBuilder().WithId(783).WithTitle("Related D").WithPriorityId(low.Id).Build();

        Context.Tasks.AddRange(taskC, taskA, taskB, relatedD);
        Context.TaskRelations.AddRange(
            new TaskRelation { SourceTaskId = taskC.Id, TargetTaskId = taskA.Id, Type = RelationType.Blocks },
            new TaskRelation { SourceTaskId = taskA.Id, TargetTaskId = taskB.Id, Type = RelationType.Blocks },
            new TaskRelation { SourceTaskId = relatedD.Id, TargetTaskId = taskB.Id, Type = RelationType.RelatedTo });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        PlannerService.NormalizeBlockerPriorities();

        TaskRepo.GetById(taskA.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(taskC.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(relatedD.Id)!.PriorityId.Should().Be(low.Id);
    }

    [Fact]
    public void ReopenCompletedBlocker_ReblocksTargetAndClearsAutoFlexibleDateOnRedistribution()
    {
        var blocker = new TaskItemBuilder()
            .WithId(790)
            .WithTitle("Завершённый блокер")
            .WithStatus(TaskStatus.Completed)
            .WithCompletedDate(TodoDay.Today.ToDateTime())
            .Build();
        var target = new TaskItemBuilder()
            .WithId(791)
            .WithTitle("Гибкая цель")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.AutoFlexible)
            .WithStatus(TaskStatus.Planned)
            .Build();

        Context.Tasks.AddRange(blocker, target);
        Context.TaskRelations.Add(new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = target.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        TaskRepo.ReopenTask(blocker.Id);
        PlannerService.RecalculateAll(SettingsRepo.GetUserSettings());

        var reloadedTarget = TaskRepo.GetById(target.Id)!;
        reloadedTarget.Status.Should().Be(TaskStatus.Blocked);
        reloadedTarget.ScheduledDate.Should().BeNull();
    }
}
