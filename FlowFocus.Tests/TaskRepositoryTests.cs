using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using JetBrains.Annotations;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

/// <summary>
/// Integration unit tests for TaskRepository CRUD lifecycle, database hygiene, and orphan tag cleanup.
/// </summary>
[UsedImplicitly]
[Trait("Category", "Database")]
[Collection("StaticState")]
public class TaskRepositoryTests : IntegrationTestBase
{
    [Fact]
    public void HardDeleteTask_WithExclusiveTag_RemovesOrphanedTag()
    {
        // Arrange: Жизненный цикл тегов - удаление "сирот"
        Tag tag = new() { Id = 10, Name = "Одноразовый", UsageCount = 1 };
        Context.Tags.Add(tag);

        var task = new TaskItemBuilder()
            .WithId(999)
            .WithTitle("Задача на удаление")
            .WithStatus(TaskStatus.Planned)
            .Build();

        TaskRepo.Add(task);
        Context.TaskTags.Add(new() { TaskId = task.Id, TagId = tag.Id });
        Context.SaveChanges();

        // Act: Безвозвратное удаление задачи из БД
        TaskRepo.Delete(task.Id);

        // Assert: Задача, связь и сам осиротевший тег должны исчезнуть
        var deletedTask = TaskRepo.GetById(task.Id);
        deletedTask.Should().BeNull("Задача должна быть удалена");

        var orphanedTag = Context.Tags.FirstOrDefault(t => t.Id == tag.Id);
        orphanedTag.Should().BeNull("Тег, который больше не используется ни в одной задаче, должен удаляться, чтобы не создавать мусорку в БД");
    }

    [Fact]
    public void HardDeleteTask_WithSharedTag_KeepsTagForOtherTasks()
    {
        // Arrange: Проверка негативного сценария - не удаляем тег, если он нужен другим
        Tag sharedTag = new() { Id = 11, Name = "Общий", UsageCount = 2 };
        Context.Tags.Add(sharedTag);

        var taskToDelete = new TaskItemBuilder().WithId(998).Build();
        var taskToKeep = new TaskItemBuilder().WithId(997).Build();

        TaskRepo.Add(taskToDelete);
        TaskRepo.Add(taskToKeep);

        Context.TaskTags.Add(new() { TaskId = taskToDelete.Id, TagId = sharedTag.Id });
        Context.TaskTags.Add(new() { TaskId = taskToKeep.Id, TagId = sharedTag.Id });
        Context.SaveChanges();

        // Act
        TaskRepo.Delete(taskToDelete.Id);

        // Assert
        var remainingTag = Context.Tags.FirstOrDefault(t => t.Id == sharedTag.Id);
        remainingTag.Should().NotBeNull("Тег должен остаться, так как используется в другой задаче");
    }

    [Fact]
    public void UpdateTaskStatus_WhenStatusChangedToNonCompleted_ClearsCompletedDate()
    {
        // Arrange
        var task = new TaskItemBuilder()
            .WithId(805)
            .WithTitle("Тестовая задача")
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);
        TaskRepo.CompleteTask(task.Id);

        var completed = TaskRepo.GetById(task.Id);
        completed!.Status.Should().Be(TaskStatus.Completed);
        completed.CompletedDate.Should().NotBeNull();

        // Act: переводим в Planned через UpdateTaskStatus
        TaskRepo.UpdateTaskStatus(task.Id, TaskStatus.Planned);

        // Assert: CompletedDate сбросился в null
        var updated = TaskRepo.GetById(task.Id);
        updated!.Status.Should().Be(TaskStatus.Planned);
        updated.CompletedDate.Should().BeNull("При переводе в Planned через репозиторий CompletedDate сбрасывается");
    }

    [Fact]
    public void MarkIrrelevant_IgnoresCompletedTask_AndUpdateTaskStatusToIrrelevantClearsCompletedDate()
    {
        // Arrange: завершённая задача с заполненной CompletedDate
        var task = new TaskItemBuilder()
            .WithId(801)
            .WithTitle("Задача для отмены")
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);
        TaskRepo.CompleteTask(task.Id);

        var completed = TaskRepo.GetById(task.Id);
        completed!.Status.Should().Be(TaskStatus.Completed);
        completed.CompletedDate.Should().NotBeNull();

        // Act 1: по RULE-IRRELEVANT-RESTORE выполненную задачу нельзя перевести в неактуальные через MarkIrrelevant
        TaskRepo.MarkIrrelevant(task.Id);
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Completed);

        // Act 2: принудительный перевод статуса через UpdateTaskStatus сбрасывает CompletedDate в null
        TaskRepo.UpdateTaskStatus(task.Id, TaskStatus.Irrelevant);

        // Assert
        var irrelevant = TaskRepo.GetById(task.Id);
        irrelevant.Should().NotBeNull();
        irrelevant!.Status.Should().Be(TaskStatus.Irrelevant);
        irrelevant.CompletedDate.Should().BeNull("У неактуальной задачи CompletedDate обязан быть null");
    }

    [Fact]
    public void RestoreFromIrrelevant_EnsuresCompletedDateIsNull()
    {
        // Arrange: неактуальная задача
        var task = new TaskItemBuilder()
            .WithId(802)
            .WithTitle("Неактуальная задача")
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);
        TaskRepo.MarkIrrelevant(task.Id);

        // Act: восстанавливаем из неактуальных
        TaskRepo.RestoreFromIrrelevant(task.Id);

        // Assert
        var restored = TaskRepo.GetById(task.Id);
        restored.Should().NotBeNull();
        restored!.Status.Should().Be(TaskStatus.Planned);
        restored.CompletedDate.Should().BeNull("После восстановления CompletedDate обязан быть null");
    }

    [Fact]
    public void ReopenTask_ClearsCompletedDate()
    {
        // Arrange: выполняем задачу
        var task = new TaskItemBuilder()
            .WithId(803)
            .WithTitle("Выполненная задача")
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);
        TaskRepo.CompleteTask(task.Id);

        var completed = TaskRepo.GetById(task.Id);
        completed!.Status.Should().Be(TaskStatus.Completed);
        completed.CompletedDate.Should().NotBeNull();

        // Act: отменяем выполнение (ReopenTask)
        TaskRepo.ReopenTask(task.Id);

        // Assert
        var reopened = TaskRepo.GetById(task.Id);
        reopened.Should().NotBeNull();
        reopened!.Status.Should().Be(TaskStatus.Planned);
        reopened.CompletedDate.Should().BeNull("При отмене выполнения CompletedDate обязан сбрасываться в null");
    }

    [Fact]
    public void StorageContext_SaveChanges_EnforcesCompletedDateNullForNonCompletedTasks()
    {
        // Arrange & Act 1: сохраняем новую задачу со статусом Planned и явно заполненной CompletedDate
        var task = new TaskItem
        {
            Id = 804,
            Title = "Низкоуровневая задача",
            Status = TaskStatus.Planned,
            CompletedDate = DateTime.UtcNow
        };
        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Assert 1: ChangeTracker в SaveChanges обязан сбросить дату в null
        var savedTask = Context.Tasks.AsNoTracking().FirstOrDefault(t => t.Id == 804);
        savedTask.Should().NotBeNull();
        savedTask!.Status.Should().Be(TaskStatus.Planned);
        savedTask.CompletedDate.Should().BeNull("StorageContext.SaveChanges обязан обнулять CompletedDate для не-Completed задач при добавлении");

        // Act 2: модифицируем сущность, пытаясь присвоить CompletedDate при Planned
        var trackedTask = Context.Tasks.Find(804);
        trackedTask!.CompletedDate = DateTime.UtcNow;
        Context.SaveChanges();

        // Assert 2: при обновлении дата также должна сброситься в null
        var updatedTask = Context.Tasks.AsNoTracking().FirstOrDefault(t => t.Id == 804);
        updatedTask.Should().NotBeNull();
        updatedTask!.CompletedDate.Should().BeNull("StorageContext.SaveChanges обязан обнулять CompletedDate для не-Completed задач при обновлении");
    }

    [Fact]
    public void GetPagedTasks_FiltersSortsSearchesCyrillicAndPaginatesInSql()
    {
        // Arrange
        var tagWork = TagRepo.GetOrCreate("Работа");
        var condHome = ConditionRepo.GetOrCreate("Дома");
        condHome.IsActive = true;
        ConditionRepo.Update(condHome);
        var urgentPriority = PriorityRepo.GetAllOrdered().First();
        var lowPriority = PriorityRepo.GetAllOrdered().Last();

        var t1 = new TaskItemBuilder().WithId(901).WithTitle("Купить молоко").WithStatus(TaskStatus.Planned).WithPriorityId(lowPriority.Id).WithEstimatedMinutes(5).WithScheduledDate(new DateTime(2026, 12, 5)).Build();
        t1.Tags.Add(new() { TagId = tagWork.Id });
        var t2 = new TaskItemBuilder().WithId(902).WithTitle("КУПИТЬ ХЛЕБ").WithStatus(TaskStatus.Planned).WithPriorityId(urgentPriority.Id).WithEstimatedMinutes(15).WithScheduledDate(new DateTime(2026, 12, 1)).Build();
        t2.Conditions.Add(new() { ConditionId = condHome.Id });
        var t3 = new TaskItemBuilder().WithId(903).WithTitle("Купить билет").WithStatus(TaskStatus.Planned).WithPriorityId(urgentPriority.Id).WithEstimatedMinutes(30).WithScheduledDate(new DateTime(2026, 12, 3)).Build();
        var t4 = new TaskItemBuilder().WithId(904).WithTitle("Сделано").WithStatus(TaskStatus.Completed).Build();

        TaskRepo.Add(t1);
        TaskRepo.Add(t2);
        TaskRepo.Add(t3);
        TaskRepo.Add(t4);

        // Act 1: Pagination + Relevance sort on active tasks
        var page1 = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            Statuses = [TaskStatus.Planned],
            SortType = SortType.Relevance,
            Page = 1,
            PageSize = 2
        });
        var page2 = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            Statuses = [TaskStatus.Planned],
            SortType = SortType.Relevance,
            Page = 2,
            PageSize = 2
        });

        page1.TotalCount.Should().Be(3);
        page1.Items.Select(t => t.Id).Should().Equal(902, 903); // urgent first, then shorter EstimatedMinutes (15 < 30)
        page2.Items.Select(t => t.Id).Should().Equal(901);

        // Act 2: Cyrillic case-insensitive search + DateAsc sort
        var searchResult = TaskRepo.GetPagedTasks(new TaskPageQuery
        {
            SearchQuery = "купить",
            Statuses = [TaskStatus.Planned],
            SortType = SortType.DateAsc,
            Page = 1,
            PageSize = 10
        });
        searchResult.TotalCount.Should().Be(3);
        searchResult.Items.Select(t => t.Id).Should().Equal(902, 903, 901);

        // Act 3: Tag + Untagged + Duration + Condition filters
        var byTag = TaskRepo.GetPagedTasks(new TaskPageQuery { TagIds = [tagWork.Id], DurationFilter = DurationFilter.Short });
        byTag.Items.Select(t => t.Id).Should().Equal(901);

        var untagged = TaskRepo.GetPagedTasks(new TaskPageQuery { IncludeUntagged = true, Statuses = [TaskStatus.Planned] });
        untagged.Items.Select(t => t.Id).Should().BeEquivalentTo([902, 903]);

        var byCondition = TaskRepo.GetPagedTasks(new TaskPageQuery { ConditionIds = [condHome.Id] });
        byCondition.Items.Select(t => t.Id).Should().Equal(902);
    }

    [Fact]
    public void GetTasksWithPendingEscalations_ReturnsOnlyActiveDueTasksIncludingRecurring()
    {
        var today = new DateTime(2026, 11, 30);
        var highPriorityId = PriorityRepo.GetAllOrdered().First().Id;

        var dueTask = new TaskItemBuilder().WithId(910).WithTitle("Due").WithStatus(TaskStatus.Planned).Build();
        dueTask.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        var futureTask = new TaskItemBuilder().WithId(911).WithTitle("Future").WithStatus(TaskStatus.Planned).Build();
        futureTask.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today.AddDays(1), IsApplied = false });

        var appliedTask = new TaskItemBuilder().WithId(912).WithTitle("Applied").WithStatus(TaskStatus.Planned).Build();
        appliedTask.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = true });

        var completedTask = new TaskItemBuilder().WithId(913).WithTitle("Done").WithStatus(TaskStatus.Completed).Build();
        completedTask.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        var recurringTask = new TaskItemBuilder().WithId(914).WithTitle("Recurring").WithStatus(TaskStatus.Planned).Build();
        recurringTask.IsRecurring = true;
        recurringTask.RecurrenceType = RecurrenceType.EveryN;
        recurringTask.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        TaskRepo.Add(dueTask);
        TaskRepo.Add(futureTask);
        TaskRepo.Add(appliedTask);
        TaskRepo.Add(completedTask);
        TaskRepo.Add(recurringTask);

        var candidates = TaskRepo.GetTasksWithPendingEscalations(today);
        candidates.Select(t => t.Id).Should().BeEquivalentTo([910, 914]);
    }

    [Fact]
    public void GetTasksWithPendingEscalations_IncludesBlockedAndExcludesIrrelevantAndNotConfigured()
    {
        var today = new DateTime(2026, 11, 30);
        var highPriorityId = PriorityRepo.GetAllOrdered().First().Id;

        var blockedDue = new TaskItemBuilder().WithId(915).WithTitle("BlockedDue").WithStatus(TaskStatus.Blocked).Build();
        blockedDue.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        var irrelevantDue = new TaskItemBuilder().WithId(916).WithTitle("IrrelevantDue").WithStatus(TaskStatus.Irrelevant).Build();
        irrelevantDue.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        var notConfiguredDue = new TaskItemBuilder().WithId(917).WithTitle("NotConfiguredDue").WithStatus(TaskStatus.NotConfigured).Build();
        notConfiguredDue.PriorityEscalations.Add(new() { TargetPriorityId = highPriorityId, EscalationDate = today, IsApplied = false });

        TaskRepo.Add(blockedDue);
        TaskRepo.Add(irrelevantDue);
        TaskRepo.Add(notConfiguredDue);

        var candidates = TaskRepo.GetTasksWithPendingEscalations(today);
        candidates.Select(t => t.Id).Should().Equal(915);
    }

    [Fact]
    public void Update_WithDuplicateTagIdsAndConditionIds_DoesNotThrowAndDeduplicates()
    {
        var tag = TagRepo.GetOrCreate("ДубльТег");
        var cond = ConditionRepo.GetOrCreate("ДубльУсловие");
        var task = new TaskItemBuilder().WithId(920).WithTitle("Дедупликация").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        var updated = new TaskItem(TaskRepo.GetById(920)!)
        {
            Tags = [new() { TagId = tag.Id }, new() { TagId = tag.Id }],
            Conditions =
            [
                new() { ConditionId = cond.Id, RequireActive = true },
                new() { ConditionId = cond.Id, RequireActive = true }
            ]
        };

        var act = () => TaskRepo.Update(updated);
        act.Should().NotThrow();

        var reloaded = TaskRepo.GetById(920)!;
        reloaded.Tags.Should().ContainSingle(t => t.TagId == tag.Id);
        reloaded.Conditions.Should().ContainSingle(c => c.ConditionId == cond.Id);
    }

    [Fact]
    public void Update_WithIncomingRelationWithZeroId_PreservesRelationInsteadOfDeleting()
    {
        var blocker = new TaskItemBuilder().WithId(921).WithTitle("Блокер").WithStatus(TaskStatus.Planned).Build();
        var target = new TaskItemBuilder().WithId(922).WithTitle("Цель").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(target);

        Context.TaskRelations.Add(new TaskRelation
        {
            Id = 9201,
            SourceTaskId = blocker.Id,
            TargetTaskId = target.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var detachedTarget = new TaskItem(TaskRepo.GetById(target.Id)!)
        {
            InverseRelations =
            [
                new TaskRelation
                {
                    Id = 0,
                    SourceTaskId = blocker.Id,
                    TargetTaskId = target.Id,
                    Type = RelationType.Blocks
                }
            ]
        };

        TaskRepo.Update(detachedTarget);
        Context.ChangeTracker.Clear();

        var reloaded = TaskRepo.GetById(target.Id)!;
        reloaded.InverseRelations.Should().ContainSingle(r => r.SourceTaskId == blocker.Id && r.TargetTaskId == target.Id);
        reloaded.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void ApplyPriorityEscalation_CalledTwiceWithoutSave_DoesNotDowngradeFromOrder1ToOrder2()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var order1 = priorities[0];
        var order2 = priorities[1];
        var order3 = priorities[2];

        var task = new TaskItemBuilder().WithId(923).WithTitle("Эскалация").WithPriorityId(order3.Id).Build();
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        // Act: два вызова без SaveChanges между ними (Order1, затем Order2)
        TaskRepo.ApplyPriorityEscalation(task.Id, order1.Id, [], saveChanges: false);
        TaskRepo.ApplyPriorityEscalation(task.Id, order2.Id, [], saveChanges: false);
        TaskRepo.SaveChanges();
        Context.ChangeTracker.Clear();

        var reloaded = TaskRepo.GetById(task.Id)!;
        reloaded.PriorityId.Should().Be(order1.Id);
    }

    [Fact]
    public void NormalizeBlockerPriorities_WhenTargetHasMissingPriorityNavigation_DoesNotInfiniteLoop()
    {
        var low = PriorityRepo.GetAllOrdered()[^1];
        TaskItem blocker = new() { Id = 924, Title = "Блокер", PriorityId = low.Id, Priority = low, Status = TaskStatus.Planned };
        TaskItem target = new()
        {
            Id = 925,
            Title = "Цель с отсутствующей навигацией",
            PriorityId = 999999,
            Priority = null,
            Status = TaskStatus.Blocked,
            InverseRelations = [new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = 925, Type = RelationType.Blocks }]
        };

        var mockRepo = Substitute.For<FlowFocus.Core.ITaskRepository>();
        mockRepo.GetActiveTasks().Returns([blocker, target]);

        FlowFocus.Data.Services.PriorityEscalationPlanner planner = new(mockRepo);
        var act = () => planner.NormalizeBlockerPriorities();

        act.Should().NotThrow();
        mockRepo.DidNotReceiveWithAnyArgs().ApplyPriorityEscalation(default, default, [], default);
    }

    [Fact]
    public void Delete_ActiveBlockerTask_CleansRelationsAndUnblocksTargetAfterRecalc()
    {
        var blocker = new TaskItemBuilder().WithId(926).WithTitle("Удаляемый блокер").WithStatus(TaskStatus.Planned).Build();
        var target = new TaskItemBuilder().WithId(927).WithTitle("Освобождаемая цель").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(target);
        Context.TaskRelations.Add(new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = target.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        TaskRepo.Delete(blocker.Id);
        PlannerService.UpdateBlockedStatuses();

        Context.TaskRelations.Where(r => r.SourceTaskId == blocker.Id || r.TargetTaskId == blocker.Id).Should().BeEmpty();
        TaskRepo.GetById(target.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void RestoreFromIrrelevant_WithActiveBlocker_SetsBlockedOnUpdateBlockedStatuses()
    {
        var blocker = new TaskItemBuilder().WithId(928).WithTitle("Активный блокер").WithStatus(TaskStatus.Planned).Build();
        var archived = new TaskItemBuilder().WithId(929).WithTitle("Архивная").WithStatus(TaskStatus.Irrelevant).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(archived);
        Context.TaskRelations.Add(new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = archived.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        TaskRepo.RestoreFromIrrelevant(archived.Id);
        PlannerService.UpdateBlockedStatuses();

        TaskRepo.GetById(archived.Id)!.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void Add_WhenSaveChangesFails_ClearsChangeTrackerSoSubsequentAddSucceeds()
    {
        var invalidTask = new TaskItemBuilder()
            .WithId(930)
            .WithTitle("Невалидный приоритет")
            .WithPriorityId(999999)
            .Build();

        var failedAdd = () => TaskRepo.Add(invalidTask);
        failedAdd.Should().Throw<Exception>();

        Context.ChangeTracker.Entries().Should().BeEmpty();

        var validTask = new TaskItemBuilder()
            .WithId(931)
            .WithTitle("Корректная задача после ошибки")
            .Build();

        var subsequentAdd = () => TaskRepo.Add(validTask);
        subsequentAdd.Should().NotThrow();

        var saved = TaskRepo.GetById(validTask.Id);
        saved.Should().NotBeNull();
        saved!.Title.Should().Be("Корректная задача после ошибки");
    }

    [Fact]
    public void Update_WhenSaveChangesFails_ClearsChangeTrackerSoSubsequentAddSucceeds()
    {
        var existing = new TaskItemBuilder()
            .WithId(932)
            .WithTitle("Существующая задача")
            .Build();
        TaskRepo.Add(existing);

        var invalidUpdate = new TaskItem(TaskRepo.GetById(existing.Id)!)
        {
            PriorityId = 999999
        };

        var failedUpdate = () => TaskRepo.Update(invalidUpdate);
        failedUpdate.Should().Throw<Exception>();

        Context.ChangeTracker.Entries().Should().BeEmpty();

        var validTask = new TaskItemBuilder()
            .WithId(933)
            .WithTitle("Новая задача после неудачного обновления")
            .Build();

        var subsequentAdd = () => TaskRepo.Add(validTask);
        subsequentAdd.Should().NotThrow();
        TaskRepo.GetById(validTask.Id).Should().NotBeNull();
    }
}
