using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Collection("StaticState")]
public class ExternalConditionEngineTests : IntegrationTestBase
{
    [Fact]
    public void NewCondition_IsInactiveByDefault()
    {
        // Arrange & Act
        ExternalCondition conditionModel = new() { Name = "Новое условие" };
        var repoCondition = ConditionRepo.GetOrCreate("Условие из репозитория");

        // Assert
        conditionModel.IsActive.Should().BeFalse();
        repoCondition.IsActive.Should().BeFalse();
    }

    [Fact]
    public void ToggleCondition_TogglesBlockedState_OnTask()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("В городе А");
        ConditionRepo.ToggleConditionActive(condition.Id, true); // Включаем условие для теста

        var task = new TaskItemBuilder()
            .WithId(101)
            .WithTitle("Купить продукты")
            .WithStatus(TaskStatus.Planned)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Act 1: Toggle condition OFF
        ConditionRepo.ToggleConditionActive(condition.Id, false);

        // Assert 1: Task becomes Blocked
        var blockedTask = TaskRepo.GetById(task.Id);
        blockedTask.Should().NotBeNull();
        blockedTask!.Status.Should().Be(TaskStatus.Blocked);
        blockedTask.IsBlocked.Should().BeTrue();

        // Act 2: Toggle condition back ON
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        // Assert 2: Task returns to Planned
        var unblockedTask = TaskRepo.GetById(task.Id);
        unblockedTask.Should().NotBeNull();
        unblockedTask!.Status.Should().Be(TaskStatus.Planned);
        unblockedTask.IsBlocked.Should().BeFalse();
    }

    [Fact]
    public void InactiveTasks_NotAffectedByConditionToggles()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Наличие авто");
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        var completedTask = new TaskItemBuilder().WithId(102).WithStatus(TaskStatus.Completed).Build();
        var irrelevantTask = new TaskItemBuilder().WithId(103).WithStatus(TaskStatus.Irrelevant).Build();

        completedTask.Conditions.Add(new() { TaskId = completedTask.Id, ConditionId = condition.Id });
        irrelevantTask.Conditions.Add(new() { TaskId = irrelevantTask.Id, ConditionId = condition.Id });

        Context.Tasks.AddRange(completedTask, irrelevantTask);
        Context.SaveChanges();

        // Act: Toggle condition OFF
        ConditionRepo.ToggleConditionActive(condition.Id, false);

        // Assert: Inactive tasks remain Completed / Irrelevant
        var t1 = TaskRepo.GetById(completedTask.Id);
        var t2 = TaskRepo.GetById(irrelevantTask.Id);

        t1!.Status.Should().Be(TaskStatus.Completed);
        t2!.Status.Should().Be(TaskStatus.Irrelevant);
    }

    [Fact]
    public void MultipleConditions_RequiresAllToBeActive()
    {
        // Arrange
        var condA = ConditionRepo.GetOrCreate("Город А");
        var condB = ConditionRepo.GetOrCreate("Выходной день");
        ConditionRepo.ToggleConditionActive(condA.Id, true);
        ConditionRepo.ToggleConditionActive(condB.Id, true);

        var task = new TaskItemBuilder().WithId(104).WithStatus(TaskStatus.Planned).Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condA.Id });
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condB.Id });

        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Act 1: Turn off Cond A -> Task becomes Blocked
        ConditionRepo.ToggleConditionActive(condA.Id, false);
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act 2: Turn off Cond B as well
        ConditionRepo.ToggleConditionActive(condB.Id, false);
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act 3: Turn on Cond A only (Cond B still OFF) -> Task MUST REMAIN Blocked
        ConditionRepo.ToggleConditionActive(condA.Id, true);
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act 4: Turn on Cond B as well -> Now ALL conditions are active -> Task becomes Planned
        ConditionRepo.ToggleConditionActive(condB.Id, true);
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void AutoFlexibleTask_ExcludedFromDistribution_WhenConditionInactive()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Офис");
        ConditionRepo.ToggleConditionActive(condition.Id, false);

        var task = new TaskItemBuilder()
            .WithId(105)
            .WithTitle("Офисная задача")
            .WithStatus(TaskStatus.Planned)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Act: Run planner full recalculation (dates distribution + blocked status update)
        PlannerService.RecalculateAll(SettingsRepo.GetUserSettings());

        // Assert: ScheduledDate remains null because task is blocked by condition and status is Blocked
        var updated = TaskRepo.GetById(task.Id);
        updated!.ScheduledDate.Should().BeNull();
        updated.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void ManualDateTask_RetainsScheduledDate_WhenBlockedByCondition()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Интернет");
        ConditionRepo.ToggleConditionActive(condition.Id, false);

        var manualDate = DateTime.Today.AddDays(2);
        var task = new TaskItemBuilder()
            .WithId(106)
            .WithTitle("Задача с ручной датой")
            .WithStatus(TaskStatus.Planned)
            .WithScheduledDate(manualDate, DateSource.Manual)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Act: Update blocked statuses
        PlannerService.UpdateBlockedStatuses();

        // Assert: Manual date is preserved, but status is Blocked
        var updated = TaskRepo.GetById(task.Id);
        updated!.ScheduledDate.Should().Be(manualDate);
        updated.DateSource.Should().Be(DateSource.Manual);
        updated.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void RecurringTask_SilentSkip_ClearsScheduledDate_And_AutoSchedulesToToday_OnActivation()
    {
        // Arrange: Создаем повторяющуюся задачу с включенным условием, находящуюся на сегодня
        var condition = ConditionRepo.GetOrCreate("Дачный ПК");
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        var todayDate = TodoDay.Today.ToDateTime();
        var recurringTask = new TaskItemBuilder()
            .WithId(107)
            .WithTitle("Повторяющаяся дачная задача")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN)
            .WithScheduledDate(todayDate, DateSource.AutoFixed)
            .Build();

        recurringTask.Conditions.Add(new() { TaskId = recurringTask.Id, ConditionId = condition.Id });
        Context.Tasks.Add(recurringTask);
        Context.SaveChanges();

        // Act 1: Отключаем условие -> задача улетает из расписания (ScheduledDate = null)
        ConditionRepo.ToggleConditionActive(condition.Id, false);

        // Assert 1: Дата сброшена, статус Blocked, в просрочках отсутствует ("тихий пропуск")
        var blockedTask = TaskRepo.GetById(recurringTask.Id);
        blockedTask!.ScheduledDate.Should().BeNull();
        blockedTask.Status.Should().Be(TaskStatus.Blocked);

        var overdueWhileOff = TaskRepo.GetOverdueTasks();
        overdueWhileOff.Should().NotContain(t => t.Id == recurringTask.Id);

        // Act 2: Включаем условие обратно
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        // Assert 2: Просроченное/очередное повторение назначается на Сегодня, статус возвращается в Planned
        var unblockedTask = TaskRepo.GetById(recurringTask.Id);
        unblockedTask!.Status.Should().Be(TaskStatus.Planned);
        unblockedTask.ScheduledDate.Should().NotBeNull();
        TodoDay.Today.IsSameDay(unblockedTask.ScheduledDate).Should().BeTrue();
    }

    [Fact]
    public void DeleteCondition_WithConfirmation_UnblocksTask_IfNoOtherBlockers()
    {
        // Arrange
        var cond1 = ConditionRepo.GetOrCreate("Условие 1");
        ConditionRepo.ToggleConditionActive(cond1.Id, false);

        var blockerTask = new TaskItemBuilder().WithId(201).WithStatus(TaskStatus.Planned).Build();
        var targetTask = new TaskItemBuilder().WithId(202).WithStatus(TaskStatus.Planned).Build();

        targetTask.Conditions.Add(new() { TaskId = targetTask.Id, ConditionId = cond1.Id });

        Context.Tasks.AddRange(blockerTask, targetTask);
        Context.TaskRelations.Add(new() { SourceTaskId = blockerTask.Id, TargetTaskId = targetTask.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Target task has BOTH condition block and task relation block
        PlannerService.UpdateBlockedStatuses();
        TaskRepo.GetById(targetTask.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act 1: Delete condition -> task STILL blocked by relation
        ConditionRepo.DeleteCondition(cond1.Id);
        TaskRepo.GetById(targetTask.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act 2: Complete blocker task -> Now target task has NO blockers left -> becomes Planned
        TaskRepo.CompleteTask(blockerTask.Id);
        PlannerService.UpdateBlockedStatuses();
        TaskRepo.GetById(targetTask.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void ConditionLifecycle_NotDeletedOnTaskDetachment()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Временный контекст");
        ConditionRepo.IncrementUsage(condition.Id);

        var task = new TaskItemBuilder().WithId(301).WithStatus(TaskStatus.Planned).Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        Context.Tasks.Add(task);
        Context.SaveChanges();

        // Act: Remove condition from task
        task.Conditions.Clear();
        TaskRepo.Update(task);
        ConditionRepo.DecrementUsage(condition.Id);

        // Assert: Unlike Tag, Condition remains in database when usage count reaches 0
        var foundInDb = ConditionRepo.GetById(condition.Id);
        foundInDb.Should().NotBeNull();
        foundInDb!.Name.Should().Be("Временный контекст");
    }

    [Fact]
    public void TaskFilterEvaluator_FiltersByConditionId_And_WithoutConditionsOption()
    {
        // Arrange
        ExternalCondition cond1 = new() { Id = 10, Name = "Город А" };
        ExternalCondition cond2 = new() { Id = 20, Name = "Офис" };

        var taskWithCond1 = new TaskItemBuilder().WithId(401).WithTitle("Задача в Городе А").Build();
        taskWithCond1.Conditions.Add(new() { TaskId = 401, ConditionId = 10, Condition = cond1 });

        var taskWithCond2 = new TaskItemBuilder().WithId(402).WithTitle("Задача в Офисе").Build();
        taskWithCond2.Conditions.Add(new() { TaskId = 402, ConditionId = 20, Condition = cond2 });

        var taskWithoutCond = new TaskItemBuilder().WithId(403).WithTitle("Задача без условий").Build();

        List<TaskItem> allTasks = [taskWithCond1, taskWithCond2, taskWithoutCond];

        // Act 1: Фильтрация по конкретному условию (cond1)
        var filteredByCond1 = FlowFocus.Presentation.State.TaskFilterEvaluator.ApplySearchAndFilters(
            allTasks, searchQuery: "", dateRange: null, selectedStatuses: null, durationFilter: DurationFilter.All,
            selectedTagIds: [], dateTypeFilter: DateTypeFilter.All, selectedConditionIds: [10]).ToList();

        // Assert 1: Возвращает только задачу с cond1
        filteredByCond1.Should().ContainSingle();
        filteredByCond1.Single().Id.Should().Be(401);

        // Act 2: Фильтрация по опции "Без условий" (id = 0 или null)
        var filteredWithoutCond = FlowFocus.Presentation.State.TaskFilterEvaluator.ApplySearchAndFilters(
            allTasks, searchQuery: "", dateRange: null, selectedStatuses: null, durationFilter: DurationFilter.All,
            selectedTagIds: [], dateTypeFilter: DateTypeFilter.All, selectedConditionIds: [0]).ToList();

        // Assert 2: Возвращает только задачу без условий
        filteredWithoutCond.Should().ContainSingle();
        filteredWithoutCond.Single().Id.Should().Be(403);

        // Act 3: Фильтрация комбинацией: cond2 И "Без условий" (id = 20 и 0)
        var filteredComb = FlowFocus.Presentation.State.TaskFilterEvaluator.ApplySearchAndFilters(
            allTasks, searchQuery: "", dateRange: null, selectedStatuses: null, durationFilter: DurationFilter.All,
            selectedTagIds: [], dateTypeFilter: DateTypeFilter.All, selectedConditionIds: [20, 0]).ToList();

        // Assert 3: Возвращает задачи 402 и 403
        filteredComb.Should().HaveCount(2);
        filteredComb.Select(t => t.Id).Should().BeEquivalentTo([402, 403]);
    }

    [Fact]
    public void OverdueManualRecurringTask_WithInactiveCondition_NormalizesToNullScheduledDateAndAutoFixed()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Удалённый сервер");
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(501)
            .WithTitle("Просроченная повторка с неактивным условием")
            .WithStatus(TaskStatus.Blocked)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(yesterday, DateSource.Manual)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        Context.Tasks.Add(task);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        // Act
        TaskRepo.NormalizeTaskDateSources();

        // Assert
        var normalized = TaskRepo.GetById(501);
        normalized.Should().NotBeNull();
        normalized!.DateSource.Should().Be(DateSource.AutoFixed);
        normalized.ScheduledDate.Should().BeNull();
        normalized.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void CompleteRecurringTask_WithInactiveCondition_SpawnsBlockedCopyWithoutScheduledDate()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Поездка в офис");
        var today = TodoDay.Today.ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(502)
            .WithTitle("Повторка с неактивным условием")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(today, DateSource.Manual)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        // Act
        TaskRepo.CompleteTask(task.Id);

        // Assert
        var newCopy = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == task.Id);
        newCopy.Should().NotBeNull();
        newCopy!.ScheduledDate.Should().BeNull();
        newCopy.DateSource.Should().Be(DateSource.AutoFixed);
        newCopy.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void AddAndUpdateRecurringTask_WithInactiveCondition_SetsBlockedAndNullScheduledDate()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Гараж");
        var task = new TaskItemBuilder()
            .WithId(503)
            .WithTitle("Новая повторка с неактивным условием")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.AutoFixed)
            .Build();

        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id });

        // Act 1: Add
        TaskRepo.Add(task);
        var added = TaskRepo.GetById(503);
        added!.Status.Should().Be(TaskStatus.Blocked);
        added.ScheduledDate.Should().BeNull();

        // Act 2: Update
        added.Title = "Обновлённая повторка";
        TaskRepo.Update(added);
        var updated = TaskRepo.GetById(503);
        updated!.Status.Should().Be(TaskStatus.Blocked);
        updated.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void InvertedCondition_TogglesOppositeTasks_Simultaneously()
    {
        // Arrange: условие "Живу один" изначально ВЫКЛ (IsActive = false)
        var condition = ConditionRepo.GetOrCreate("Живу один");

        var taskWhenOn = new TaskItemBuilder()
            .WithId(601)
            .WithTitle("Задача X (когда живу один)")
            .WithStatus(TaskStatus.Planned)
            .Build();
        taskWhenOn.Conditions.Add(new() { TaskId = taskWhenOn.Id, ConditionId = condition.Id, RequireActive = true });

        var taskWhenOff = new TaskItemBuilder()
            .WithId(602)
            .WithTitle("Задача Y (когда живу НЕ один)")
            .WithStatus(TaskStatus.Planned)
            .Build();
        taskWhenOff.Conditions.Add(new() { TaskId = taskWhenOff.Id, ConditionId = condition.Id, RequireActive = false });

        TaskRepo.Add(taskWhenOn);
        TaskRepo.Add(taskWhenOff);
        Context.ChangeTracker.Clear();

        // Assert initial (condition = false): X заблокирована, Y доступна
        TaskRepo.GetById(601)!.Status.Should().Be(TaskStatus.Blocked);
        TaskRepo.GetById(601)!.IsBlocked.Should().BeTrue();
        TaskRepo.GetById(602)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(602)!.IsBlocked.Should().BeFalse();

        // Act 1: Включаем "Живу один" -> X разблокируется, Y блокируется
        ConditionRepo.ToggleConditionActive(condition.Id, true);
        Context.ChangeTracker.Clear();

        TaskRepo.GetById(601)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(601)!.IsBlocked.Should().BeFalse();
        TaskRepo.GetById(602)!.Status.Should().Be(TaskStatus.Blocked);
        TaskRepo.GetById(602)!.IsBlocked.Should().BeTrue();

        // Act 2: Выключаем "Живу один" -> X снова блокируется, Y разблокируется
        ConditionRepo.ToggleConditionActive(condition.Id, false);
        Context.ChangeTracker.Clear();

        TaskRepo.GetById(601)!.Status.Should().Be(TaskStatus.Blocked);
        TaskRepo.GetById(602)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void MultipleConditions_MixedPolarities_RequiresAllSatisfied()
    {
        // Arrange: CondA требуется ВКЛ, CondB требуется ВЫКЛ
        var condA = ConditionRepo.GetOrCreate("Есть интернет");
        var condB = ConditionRepo.GetOrCreate("В дороге");

        var task = new TaskItemBuilder()
            .WithId(603)
            .WithTitle("Созвон дома")
            .WithStatus(TaskStatus.Planned)
            .Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condA.Id, RequireActive = true });
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condB.Id, RequireActive = false });
        TaskRepo.Add(task);

        // (false, false) -> заблокирована из-за CondA
        TaskRepo.GetById(603)!.Status.Should().Be(TaskStatus.Blocked);

        // (true, true) -> заблокирована из-за инвертированной CondB (false-positive guard)
        ConditionRepo.ToggleConditionActive(condA.Id, true);
        ConditionRepo.ToggleConditionActive(condB.Id, true);
        TaskRepo.GetById(603)!.Status.Should().Be(TaskStatus.Blocked);

        // (false, true) -> оба не выполнены
        ConditionRepo.ToggleConditionActive(condA.Id, false);
        TaskRepo.GetById(603)!.Status.Should().Be(TaskStatus.Blocked);

        // (true, false) -> оба выполнены -> доступна
        ConditionRepo.ToggleConditionActive(condA.Id, true);
        ConditionRepo.ToggleConditionActive(condB.Id, false);
        TaskRepo.GetById(603)!.Status.Should().Be(TaskStatus.Planned);
        TaskRepo.GetById(603)!.IsBlocked.Should().BeFalse();
    }

    [Fact]
    public void UpdateTask_ChangingRequireActiveOnExistingCondition_PersistsAndUpdatesStatus()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Тишина");
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        var task = new TaskItemBuilder()
            .WithId(604)
            .WithTitle("Медитация")
            .WithStatus(TaskStatus.Planned)
            .Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        TaskRepo.GetById(604)!.Status.Should().Be(TaskStatus.Planned);

        // Act: меняем RequireActive с true на false у того же ConditionId
        var toUpdate = TaskRepo.GetById(604)!;
        toUpdate.Conditions[0].RequireActive = false;
        TaskRepo.Update(toUpdate);
        Context.ChangeTracker.Clear();

        // Assert: RequireActive сохранился как false, а статус сразу стал Blocked
        var updated = TaskRepo.GetById(604)!;
        updated.Conditions.Should().ContainSingle(c => c.ConditionId == condition.Id && !c.RequireActive);
        updated.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void CompleteRecurringTask_PreservesInvertedRequireActive_OnSpawnedCopy()
    {
        // Arrange: условие ВЫКЛ, задача требует ВЫКЛ -> доступна
        var condition = ConditionRepo.GetOrCreate("Отпуск");
        var today = TodoDay.Today.ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(605)
            .WithTitle("Рабочий отчёт")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(today, DateSource.Manual)
            .Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id, RequireActive = false });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        // Act
        TaskRepo.CompleteTask(task.Id);
        Context.ChangeTracker.Clear();

        // Assert: новая копия унаследовала RequireActive = false и осталась Planned с датой
        var newCopy = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == task.Id);
        newCopy.Should().NotBeNull();
        newCopy!.Status.Should().Be(TaskStatus.Planned);
        newCopy.ScheduledDate.Should().NotBeNull();
        newCopy.Conditions.Should().ContainSingle(c => c.ConditionId == condition.Id && !c.RequireActive);
    }

    [Fact]
    public void GetOverdueTasks_And_NormalizeTaskDateSources_RespectInvertedConditions()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Командировка");
        ConditionRepo.ToggleConditionActive(condition.Id, false);
        var yesterday = TodoDay.Today.AddDays(-1).ToDateTime();

        var unblockedOverdue = new TaskItemBuilder()
            .WithId(606)
            .WithTitle("Домашнее дело (инверт. выполнено)")
            .WithStatus(TaskStatus.Planned)
            .WithScheduledDate(yesterday, DateSource.Manual)
            .Build();
        unblockedOverdue.Conditions.Add(new() { TaskId = unblockedOverdue.Id, ConditionId = condition.Id, RequireActive = false });

        var blockedRecurring = new TaskItemBuilder()
            .WithId(607)
            .WithTitle("Повторка (инверт. НЕ выполнено)")
            .WithStatus(TaskStatus.Planned)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(yesterday, DateSource.Manual)
            .Build();
        // Включим второе условие, чтобы blockedRecurring была заблокирована инвертированным условием
        var activeCond = ConditionRepo.GetOrCreate("Гости дома");
        ConditionRepo.ToggleConditionActive(activeCond.Id, true);
        blockedRecurring.Conditions.Add(new() { TaskId = blockedRecurring.Id, ConditionId = activeCond.Id, RequireActive = false });

        TaskRepo.Add(unblockedOverdue);
        Context.Tasks.Add(blockedRecurring); // напрямую в Context, чтобы проверить NormalizeTaskDateSources
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        // Act
        var overdue = TaskRepo.GetOverdueTasks();
        TaskRepo.NormalizeTaskDateSources();
        Context.ChangeTracker.Clear();

        // Assert
        overdue.Should().Contain(t => t.Id == 606);
        overdue.Should().NotContain(t => t.Id == 607);

        var normalized = TaskRepo.GetById(607)!;
        normalized.ScheduledDate.Should().BeNull();
        normalized.DateSource.Should().Be(DateSource.AutoFixed);
    }

    [Fact]
    public void NotConfiguredTask_NotAffectedByConditionToggle()
    {
        var condition = ConditionRepo.GetOrCreate("Офис");
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        var notConfigured = new TaskItemBuilder()
            .WithId(610)
            .WithTitle("Ненастроенная")
            .WithStatus(TaskStatus.NotConfigured)
            .Build();
        notConfigured.Conditions.Add(new() { TaskId = notConfigured.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Add(notConfigured);

        ConditionRepo.ToggleConditionActive(condition.Id, false);
        TaskRepo.GetById(610)!.Status.Should().Be(TaskStatus.NotConfigured);

        ConditionRepo.ToggleConditionActive(condition.Id, true);
        TaskRepo.GetById(610)!.Status.Should().Be(TaskStatus.NotConfigured);
    }

    [Fact]
    public void ManualTask_BlockedByCondition_RecalculateAllNormalizesOverdueAndPreservesFutureManualDate()
    {
        var condition = ConditionRepo.GetOrCreate("Дача");
        ConditionRepo.ToggleConditionActive(condition.Id, false);
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var overdueManual = new TaskItemBuilder()
            .WithId(611)
            .WithTitle("Просроченная с условием")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        overdueManual.Conditions.Add(new() { TaskId = overdueManual.Id, ConditionId = condition.Id, RequireActive = true });

        var futureManual = new TaskItemBuilder()
            .WithId(614)
            .WithTitle("Будущая ручная с условием")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        futureManual.Conditions.Add(new() { TaskId = futureManual.Id, ConditionId = condition.Id, RequireActive = true });

        TaskRepo.Add(overdueManual);
        TaskRepo.Add(futureManual);

        PlannerService.RecalculateAll(SettingsRepo.GetUserSettings());

        // Просроченная Manual по контракту date_normalizer теряет Manual -> AutoFlexible и очищается планировщиком из-за блокировки
        var reloadedOverdue = TaskRepo.GetById(611)!;
        reloadedOverdue.Status.Should().Be(TaskStatus.Blocked);
        reloadedOverdue.DateSource.Should().Be(DateSource.AutoFlexible);
        reloadedOverdue.ScheduledDate.Should().BeNull();

        // Непросроченная Manual сохраняет дату и ручной источник, оставаясь Blocked
        var reloadedFuture = TaskRepo.GetById(614)!;
        reloadedFuture.Status.Should().Be(TaskStatus.Blocked);
        reloadedFuture.DateSource.Should().Be(DateSource.Manual);
        reloadedFuture.ScheduledDate.Should().Be(tomorrow);
    }

    [Fact]
    public void DistributeTasks_FlexibleBlockerBlockedByCondition_IsNotScheduled_AndClearsStaleAutoDate()
    {
        var condition = ConditionRepo.GetOrCreate("Инструмент");
        ConditionRepo.ToggleConditionActive(condition.Id, true);

        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var blocker = new TaskItemBuilder()
            .WithId(612)
            .WithTitle("Гибкий блокер с условием")
            .WithScheduledDate(today, DateSource.AutoFlexible)
            .WithStatus(TaskStatus.Planned)
            .Build();
        blocker.Conditions.Add(new() { TaskId = blocker.Id, ConditionId = condition.Id, RequireActive = true });

        var target = new TaskItemBuilder()
            .WithId(613)
            .WithTitle("Цель с фиксированной датой")
            .WithScheduledDate(tomorrow, DateSource.Manual)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        TaskRepo.Add(blocker);
        TaskRepo.Add(target);
        Context.TaskRelations.Add(new TaskRelation { SourceTaskId = blocker.Id, TargetTaskId = target.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        // Условие выключается: блокер сам становится заблокированным, теряет устаревшую AutoFlexible дату и не притягивается к target
        ConditionRepo.ToggleConditionActive(condition.Id, false);
        PlannerService.DistributeTasks(SettingsRepo.GetUserSettings());

        var savedBlocker = TaskRepo.GetById(612)!;
        savedBlocker.Status.Should().Be(TaskStatus.Blocked);
        savedBlocker.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void AddNewAndExistingTags_ToTaskBlockedByCondition_SavesWithoutErrorsAndRemainsBlocked()
    {
        // Arrange
        var condition = ConditionRepo.GetOrCreate("Офис");
        ConditionRepo.ToggleConditionActive(condition.Id, false);
        var existingTag = TagRepo.GetOrCreate("Работа");

        var task = new TaskItemBuilder()
            .WithId(620)
            .WithTitle("Заблокированная задача с тегами")
            .WithStatus(TaskStatus.Planned)
            .Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Act: добавляем существующий и новый тег к заблокированной задаче
        var newTag = TagRepo.GetOrCreate("СрочныйТег");
        var toUpdate = TaskRepo.GetById(task.Id)!;
        toUpdate.Tags.Add(new() { TaskId = toUpdate.Id, TagId = existingTag.Id });
        toUpdate.Tags.Add(new() { TaskId = toUpdate.Id, TagId = newTag.Id });

        var act = () => TaskRepo.Update(toUpdate);

        // Assert
        act.Should().NotThrow();
        Context.ChangeTracker.Clear();

        var reloaded = TaskRepo.GetById(task.Id)!;
        reloaded.Status.Should().Be(TaskStatus.Blocked);
        reloaded.IsBlocked.Should().BeTrue();
        reloaded.Tags.Select(t => t.TagId).Should().BeEquivalentTo([existingTag.Id, newTag.Id]);
        reloaded.Conditions.Should().ContainSingle(c => c.ConditionId == condition.Id);
    }
}
