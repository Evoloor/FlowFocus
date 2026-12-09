using FluentAssertions;
using FlowFocus.Blazor.EditDialogContents;
using FlowFocus.Blazor.EditDialogContents.Validators;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Exceptions;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Data.Services;
using FlowFocus.Tests.Builders;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Trait("Category", "Recurrence")]
[Collection("StaticState")]
public class RecurringRelationsAndEscalationsTests : IntegrationTestBase
{
    private sealed class FixedTimeProvider(DateTime localNow) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(localNow, DateTimeKind.Utc));
    }

    protected override void Dispose(bool disposing)
    {
        TodoDay.SetTimeProvider(null);
        base.Dispose(disposing);
    }

    private static void SetToday(int year, int month, int day)
    {
        TodoDay.SetTimeProvider(new FixedTimeProvider(new DateTime(year, month, day, 12, 0, 0)));
    }

    #region DayOfYear (DOY), Irrelevant Skip & DateNormalizer

    [Fact]
    public void DayOfYear_OnTimeCompletion_CreatesNextYearSameAnchorDate()
    {
        SetToday(2026, 10, 15);
        var task = new TaskItemBuilder()
            .WithId(1001)
            .WithTitle("Annual Anchor")
            .WithScheduledDate(new DateTime(2026, 10, 15), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(10, 15)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(1001);

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 1001);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2027, 10, 15));
        next.RecurrenceMonth.Should().Be(10);
        next.RecurrenceDay.Should().Be(15);
    }

    [Fact]
    public void DayOfYear_OverduePulledToTodayByNormalizer_StillSpawnsNextYearFromAnchorNotDecember()
    {
        SetToday(2026, 12, 8);
        var task = new TaskItemBuilder()
            .WithId(1002)
            .WithTitle("Buy Holiday Gift")
            .WithScheduledDate(new DateTime(2026, 10, 15), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(10, 15)
            .Build();
        TaskRepo.Add(task);

        // Нормализатор подтягивает просроченную дату на текущий туду-день (08.12.2026)
        TaskRepo.NormalizeTaskDateSources();
        var normalized = TaskRepo.GetById(1002)!;
        normalized.ScheduledDate.Should().Be(new DateTime(2026, 12, 8));

        // При завершении в декабре следующий экземпляр обязан родиться на 15.10.2027, а не 08.12.2027
        TaskRepo.CompleteTask(1002);

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 1002);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2027, 10, 15));
    }

    [Fact]
    public void DayOfYear_EarlyCompletionOfFutureInstance_AdvancesToFollowingYearWithoutDuplicate()
    {
        SetToday(2026, 12, 8);
        var task = new TaskItemBuilder()
            .WithId(1003)
            .WithTitle("Early Holiday Prep")
            .WithScheduledDate(new DateTime(2027, 10, 15), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(10, 15)
            .Build();
        TaskRepo.Add(task);

        // Досрочное выполнение будущего экземпляра 2027 года в декабре 2026 -> должен создать 2028 год
        TaskRepo.CompleteTask(1003);

        var copies = TaskRepo.GetAll().Where(t => t.RecurrenceSourceId == 1003).ToList();
        copies.Should().ContainSingle();
        copies[0].ScheduledDate.Should().Be(new DateTime(2028, 10, 15));
    }

    [Fact]
    public void DayOfYear_LeapDayFeb29_ClampsToFeb28InNonLeapYear()
    {
        SetToday(2024, 2, 29);
        var task = new TaskItemBuilder()
            .WithId(1004)
            .WithTitle("Leap Day Event")
            .WithScheduledDate(new DateTime(2024, 2, 29), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(2, 29)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(1004);

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 1004);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2025, 2, 28));
    }

    [Fact]
    public void MarkIrrelevant_OnRecurringTask_SkipsCycleAndNormalizerPreservesFutureDate()
    {
        SetToday(2026, 12, 8);
        var task = new TaskItemBuilder()
            .WithId(1005)
            .WithTitle("Skippable Every 3 Days")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 3, unit: RecurrenceUnit.Days)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.MarkIrrelevant(1005);
        TaskRepo.NormalizeTaskDateSources();

        var oldTask = TaskRepo.GetById(1005)!;
        oldTask.Status.Should().Be(TaskStatus.Irrelevant);
        oldTask.CompletedDate.Should().BeNull();

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 1005);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2026, 12, 11));
        next.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void ResetRecurrence_StopsSeriesPermanentlyOnBothCompleteAndMarkIrrelevant()
    {
        SetToday(2026, 12, 8);
        var taskComplete = new TaskItemBuilder()
            .WithId(1006)
            .WithTitle("Stopped Series Complete")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 8)
            .Build();
        var taskSkip = new TaskItemBuilder()
            .WithId(1007)
            .WithTitle("Stopped Series Irrelevant")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .Build();
        TaskRepo.Add(taskComplete);
        TaskRepo.Add(taskSkip);

        taskComplete.ResetRecurrence();
        TaskRepo.Update(taskComplete);
        taskSkip.ResetRecurrence();
        TaskRepo.Update(taskSkip);

        TaskRepo.CompleteTask(1006);
        TaskRepo.MarkIrrelevant(1007);

        TaskRepo.GetAll().Where(t => t.RecurrenceSourceId == 1006 || t.RecurrenceSourceId == 1007).Should().BeEmpty();
    }

    #endregion

    #region Relations (1:1, M:1, 1:M, M:M, Blocks & RelatedTo)

    [Fact]
    public void Relation_InstanceOnly_DoesNotTransferToNextRecurrence()
    {
        SetToday(2026, 12, 8);
        var recurring = new TaskItemBuilder()
            .WithId(2001)
            .WithTitle("Recurring Blocker")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        var fixedTarget = new TaskItemBuilder()
            .WithId(2002)
            .WithTitle("Target")
            .WithScheduledDate(new DateTime(2026, 12, 20), DateSource.Manual)
            .Build();
        recurring.Relations.Add(new()
        {
            SourceTaskId = 2001,
            TargetTaskId = 2002,
            Type = RelationType.Blocks,
            Scope = RelationScope.InstanceOnly
        });

        TaskRepo.Add(fixedTarget);
        TaskRepo.Add(recurring);

        TaskRepo.CompleteTask(2001);

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2001);
        r2.Should().NotBeNull();
        r2!.Relations.Should().BeEmpty();
        Context.TaskRelations.Where(r => r.SourceTaskId == r2.Id).Should().BeEmpty();
    }

    [Fact]
    public void Relation_SourceSeries_RebindsFromR1ToR2WithoutHistoryBloat()
    {
        SetToday(2026, 12, 8);
        var target = new TaskItemBuilder()
            .WithId(2010)
            .WithTitle("Blocked Until Series Stops")
            .WithScheduledDate(new DateTime(2026, 12, 30), DateSource.Manual)
            .Build();
        var r1 = new TaskItemBuilder()
            .WithId(2011)
            .WithTitle("Daily Check")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        r1.Relations.Add(new()
        {
            SourceTaskId = 2011,
            TargetTaskId = 2010,
            Type = RelationType.Blocks,
            Scope = RelationScope.SourceSeries
        });

        TaskRepo.Add(target);
        TaskRepo.Add(r1);
        PlannerService.UpdateBlockedStatuses();
        TaskRepo.GetById(2010)!.Status.Should().Be(TaskStatus.Blocked);

        TaskRepo.CompleteTask(2011);

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2011);
        r2.Should().NotBeNull();

        var reloadedTarget = TaskRepo.GetById(2010)!;
        reloadedTarget.Status.Should().Be(TaskStatus.Blocked);
        reloadedTarget.InverseRelations.Should().ContainSingle(r => r.SourceTaskId == r2!.Id);

        // На r1 старая связь перепривязана (удалена с r1), чтобы не захламлять лимит 15
        Context.TaskRelations.Where(r => r.SourceTaskId == 2011 && r.TargetTaskId == 2010).Should().BeEmpty();
        Context.TaskRelations.Count(r => r.TargetTaskId == 2010).Should().Be(1);
    }

    [Fact]
    public void Relation_SourceSeries_SkipsLinkWhenNextDateExceedsTargetDate_AndUnblocksTarget()
    {
        SetToday(2026, 12, 8);
        var target = new TaskItemBuilder()
            .WithId(2020)
            .WithTitle("Deadline Today")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.Manual)
            .Build();
        var r1 = new TaskItemBuilder()
            .WithId(2021)
            .WithTitle("Daily Check")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        r1.Relations.Add(new()
        {
            SourceTaskId = 2021,
            TargetTaskId = 2020,
            Type = RelationType.Blocks,
            Scope = RelationScope.SourceSeries
        });

        TaskRepo.Add(target);
        TaskRepo.Add(r1);
        PlannerService.UpdateBlockedStatuses();

        // r2 рождается на 09.12 > 08.12 цели: падать нельзя, связь не создаётся, цель разблокируется
        TaskRepo.CompleteTask(2021);

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2021)!;
        r2.ScheduledDate.Should().Be(new DateTime(2026, 12, 9));
        Context.TaskRelations.Where(r => r.TargetTaskId == 2020).Should().BeEmpty();
        TaskRepo.GetById(2020)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void Relation_SourceSeries_InactivePartnerDoesNotTransferBlocksOrRelatedTo()
    {
        SetToday(2026, 12, 8);
        var fixedBlocks = new TaskItemBuilder()
            .WithId(2030)
            .WithTitle("Target Blocks")
            .WithScheduledDate(new DateTime(2026, 12, 20), DateSource.Manual)
            .Build();
        var fixedRelated = new TaskItemBuilder()
            .WithId(2031)
            .WithTitle("Target Related")
            .Build();
        var r1 = new TaskItemBuilder()
            .WithId(2032)
            .WithTitle("Series")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        r1.Relations.Add(new() { SourceTaskId = 2032, TargetTaskId = 2030, Type = RelationType.Blocks, Scope = RelationScope.SourceSeries });
        r1.Relations.Add(new() { SourceTaskId = 2032, TargetTaskId = 2031, Type = RelationType.RelatedTo, Scope = RelationScope.SourceSeries });

        TaskRepo.Add(fixedBlocks);
        TaskRepo.Add(fixedRelated);
        TaskRepo.Add(r1);

        // Делаем обе фиксированные задачи неактивными до завершения r1
        TaskRepo.CompleteTask(2030);
        TaskRepo.MarkIrrelevant(2031);

        TaskRepo.CompleteTask(2032);

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2032)!;
        r2.Relations.Should().BeEmpty();
        Context.TaskRelations.Where(r => r.SourceTaskId == r2.Id).Should().BeEmpty();
    }

    [Fact]
    public void Relation_TargetSeries_BlocksCalendarRecurringTask_PreservesScheduledDateUnlikeExternalCondition()
    {
        SetToday(2026, 12, 8);
        var blocker = new TaskItemBuilder()
            .WithId(2040)
            .WithTitle("Buy New Year Gift")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.Manual)
            .Build();
        var r1 = new TaskItemBuilder()
            .WithId(2041)
            .WithTitle("Celebrate Holiday")
            .WithScheduledDate(new DateTime(2026, 12, 11), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 11)
            .Build();
        blocker.Relations.Add(new()
        {
            SourceTaskId = 2040,
            TargetTaskId = 2041,
            Type = RelationType.Blocks,
            Scope = RelationScope.TargetSeries
        });

        TaskRepo.Add(r1);
        TaskRepo.Add(blocker);

        // Пропускаем r1, пока блокер активен -> календарный r2 рождается Blocked, но ScheduledDate сохраняется
        TaskRepo.MarkIrrelevant(2041);
        TaskRepo.NormalizeTaskDateSources();

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2041)!;
        r2.Status.Should().Be(TaskStatus.Blocked);
        r2.ScheduledDate.Should().Be(new DateTime(2027, 12, 11));

        // Контрастный тест: выключенное внешнее условие по-прежнему обнуляет авто-дату
        var condition = ConditionRepo.GetOrCreate("Офис открыт");
        r2.Conditions.Add(new() { TaskId = r2.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Update(r2);
        TaskRepo.NormalizeTaskDateSources();

        TaskRepo.GetById(r2.Id)!.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void Relation_TargetSeries_BlocksEveryNRecurringTask_ClearsDateUntilBlockerCompleted()
    {
        SetToday(2026, 12, 8);
        var blocker = new TaskItemBuilder()
            .WithId(2045)
            .WithTitle("Buy Watering Can")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.Manual)
            .Build();
        var r1 = new TaskItemBuilder()
            .WithId(2046)
            .WithTitle("Water Plants")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 3)
            .Build();
        blocker.Relations.Add(new()
        {
            SourceTaskId = 2045,
            TargetTaskId = 2046,
            Type = RelationType.Blocks,
            Scope = RelationScope.TargetSeries
        });

        TaskRepo.Add(r1);
        TaskRepo.Add(blocker);

        // Пропускаем r1, пока блокер активен -> интервальный r2 рождается Blocked и не получает дату до завершения блокера
        TaskRepo.MarkIrrelevant(2046);
        TaskRepo.NormalizeTaskDateSources();

        var r2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2046)!;
        r2.Status.Should().Be(TaskStatus.Blocked);
        r2.ScheduledDate.Should().BeNull();

        // После завершения блокера пересчёт снимает блокировку и назначает дату по обычному флоу повторов
        TaskRepo.CompleteTask(2045);
        PlannerService.RecalculateAll(new UserSettingsBuilder().Build());

        var unblockedR2 = TaskRepo.GetById(r2.Id)!;
        unblockedR2.Status.Should().Be(TaskStatus.Planned);
        unblockedR2.ScheduledDate.Should().Be(new DateTime(2026, 12, 8));
    }

    [Fact]
    public void Relation_BothSeries_NormalAndReverseOrder_PairsOnlyFreshCycles()
    {
        SetToday(2026, 12, 8);
        var x1 = new TaskItemBuilder()
            .WithId(2050)
            .WithTitle("Buy Gift")
            .WithScheduledDate(new DateTime(2026, 10, 15), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(10, 15)
            .Build();
        var y1 = new TaskItemBuilder()
            .WithId(2051)
            .WithTitle("New Year")
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 31)
            .Build();
        x1.Relations.Add(new()
        {
            SourceTaskId = 2050,
            TargetTaskId = 2051,
            Type = RelationType.Blocks,
            Scope = RelationScope.BothSeries
        });

        TaskRepo.Add(y1);
        TaskRepo.Add(x1);

        // 1. Обычный порядок: X1 закрыли раньше Y1 -> X2 НЕ должен привязаться к Y1
        TaskRepo.CompleteTask(2050);
        var x2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2050)!;
        x2.ScheduledDate.Should().Be(new DateTime(2027, 10, 15));
        Context.TaskRelations.Any(r => r.SourceTaskId == x2.Id && r.TargetTaskId == 2051).Should().BeFalse();

        // Закрываем Y1 -> Y2 должен связаться с X2
        TaskRepo.CompleteTask(2051);
        var y2 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2051)!;
        y2.ScheduledDate.Should().Be(new DateTime(2027, 12, 31));
        y2.Status.Should().Be(TaskStatus.Blocked);
        Context.TaskRelations.Any(r => r.SourceTaskId == x2.Id && r.TargetTaskId == y2.Id).Should().BeTrue();

        // 2. Обратный порядок: Y2 пропускаем раньше X2 -> Y3 НЕ должен привязаться к X2
        TaskRepo.MarkIrrelevant(y2.Id);
        var y3 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2051 && t.Id != y2.Id && t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant)!;
        y3.ScheduledDate.Should().Be(new DateTime(2028, 12, 31));
        Context.TaskRelations.Any(r => r.SourceTaskId == x2.Id && r.TargetTaskId == y3.Id).Should().BeFalse();

        // Теперь закрываем X2 -> X3 должен привязаться к Y3
        TaskRepo.CompleteTask(x2.Id);
        var x3 = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 2050 && t.Id != x2.Id && t.Status != TaskStatus.Completed)!;
        x3.ScheduledDate.Should().Be(new DateTime(2028, 10, 15));
        Context.TaskRelations.Any(r => r.SourceTaskId == x3.Id && r.TargetTaskId == y3.Id).Should().BeTrue();
        TaskRepo.GetById(y3.Id)!.Status.Should().Be(TaskStatus.Blocked);
    }

    [Fact]
    public void Relation_BothSeries_DifferentPeriods_LinksLatestActiveXToNewY()
    {
        SetToday(2026, 12, 8);
        var x1 = new TaskItemBuilder()
            .WithId(2060)
            .WithTitle("Frequent Check")
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        var y1 = new TaskItemBuilder()
            .WithId(2061)
            .WithTitle("Annual Target")
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 31)
            .Build();
        x1.Relations.Add(new()
        {
            SourceTaskId = 2060,
            TargetTaskId = 2061,
            Type = RelationType.Blocks,
            Scope = RelationScope.BothSeries
        });

        TaskRepo.Add(y1);
        TaskRepo.Add(x1);

        // За время жизни Y1 сменяются X1 -> X2 -> X3
        TaskRepo.CompleteTask(2060);
        var x2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 2060 && t.Status == TaskStatus.Planned);
        SetToday(2026, 12, 9);
        TaskRepo.CompleteTask(x2.Id);
        var x3 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 2060 && t.Status == TaskStatus.Planned);

        // Ни X2, ни X3 не привязываются к старому Y1
        Context.TaskRelations.Any(r => r.TargetTaskId == 2061 && (r.SourceTaskId == x2.Id || r.SourceTaskId == x3.Id)).Should().BeFalse();

        // При завершении Y1 рождается Y2 (2027-12-31) и связывается именно с последним активным X3
        TaskRepo.CompleteTask(2061);
        var y2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 2061);
        Context.TaskRelations.Any(r => r.SourceTaskId == x3.Id && r.TargetTaskId == y2.Id).Should().BeTrue();
        Context.TaskRelations.Any(r => r.SourceTaskId == x2.Id && r.TargetTaskId == y2.Id).Should().BeFalse();
    }

    [Fact]
    public void Relation_BothSeries_SeriesCycleDetection_ThrowsCircularDependencyException()
    {
        var x2 = new TaskItemBuilder().WithId(2070).WithRecurrenceSourceId(100).WithRecurrence(RecurrenceType.EveryN).Build();
        var y1 = new TaskItemBuilder().WithId(2071).WithRecurrenceSourceId(200).WithRecurrence(RecurrenceType.EveryN).Build();

        var existingRules = new List<RecurringRelationRule>
        {
            new()
            {
                Id = 1,
                Type = RelationType.Blocks,
                Scope = RelationScope.BothSeries,
                SourceSeriesId = 100,
                TargetSeriesId = 200
            }
        };

        // Экземпляры x2 и y1 сейчас не связаны, но на уровне серий уже есть цикл 200 -> 100 -> 200
        var act = () => TaskRelationValidator.ValidateNewRelation(
            y1,
            x2,
            RelationType.Blocks,
            existingRelationsGraph: [],
            scope: RelationScope.BothSeries,
            existingSeriesRules: existingRules);

        act.Should().Throw<CircularDependencyException>();
    }

    [Fact]
    public void ResetRecurrence_DeletesSeriesRules_DemotesRelationsAndEscalations()
    {
        SetToday(2026, 12, 8);
        var priorities = PriorityRepo.GetAllOrdered();
        var low = priorities[3];
        var high = priorities[1];

        var x1 = new TaskItemBuilder()
            .WithId(2080)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 8)
            .WithEscalation(high.Id, new DateTime(2026, 12, 20), isRecurring: true)
            .Build();
        var y1 = new TaskItemBuilder()
            .WithId(2081)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 31)
            .Build();
        x1.Relations.Add(new()
        {
            SourceTaskId = 2080,
            TargetTaskId = 2081,
            Type = RelationType.Blocks,
            Scope = RelationScope.BothSeries
        });

        TaskRepo.Add(y1);
        TaskRepo.Add(x1);

        Context.RecurringRelationRules.Should().ContainSingle();

        // Отключаем повторение на x1 и сохраняем
        var updatedX1 = TaskRepo.GetById(2080)!;
        updatedX1.IsRecurring = false;
        TaskRepo.Update(updatedX1);

        Context.RecurringRelationRules.Should().BeEmpty();
        var reloadedX1 = TaskRepo.GetById(2080)!;
        reloadedX1.Relations.Should().ContainSingle(r => r.Scope == RelationScope.InstanceOnly && r.RecurringRuleId == null);
        reloadedX1.PriorityEscalations.Should().ContainSingle(e => !e.IsRecurring);
    }

    [Fact]
    public void DistributionPlanner_FlexibleNonRecurringBlockerOfRecurringTarget_GetsUpperDeadlineBound()
    {
        SetToday(2026, 12, 8);
        var priorities = PriorityRepo.GetAllOrdered();
        var medium = priorities[2];
        var settings = new UserSettingsBuilder()
            .WithDailyTaskLimit(1) // На сегодня место занято
            .WithDailyTimeLimit(480)
            .WithDailyComplexityLimit(100)
            .Build();

        // Сегодняшний слот занят ручной задачей
        var busyToday = new TaskItemBuilder()
            .WithId(2090)
            .WithPriorityId(medium.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.Manual)
            .Build();

        // Календарный повтор на сегодня: гибкий блокер не помещается сегодня, поэтому при дефиците времени
        // должен прижаться к дате цели (сегодня 08.12) как AutoFixed
        var recurringTarget = new TaskItemBuilder()
            .WithId(2091)
            .WithPriorityId(medium.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 8)
            .Build();

        var flexibleBlocker = new TaskItemBuilder()
            .WithId(2092)
            .WithPriorityId(medium.Id)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();
        flexibleBlocker.Relations.Add(new()
        {
            SourceTaskId = 2092,
            TargetTaskId = 2091,
            Type = RelationType.Blocks,
            Scope = RelationScope.TargetSeries
        });

        TaskRepo.Add(busyToday);
        TaskRepo.Add(recurringTarget);
        TaskRepo.Add(flexibleBlocker);

        PlannerService.RecalculateAll(settings);

        var distributedBlocker = TaskRepo.GetById(2092)!;
        distributedBlocker.ScheduledDate.Should().Be(new DateTime(2026, 12, 8));
        distributedBlocker.DateSource.Should().Be(DateSource.AutoFixed);
    }

    #endregion

    #region Escalations on Recurring Tasks & BasePriorityId

    [Fact]
    public void OneOffEscalation_OnRecurringTask_AppliesOnCurrentInstance_DoesNotCopy_AndResetsToBasePriority()
    {
        SetToday(2026, 12, 8);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var r1 = new TaskItemBuilder()
            .WithId(3001)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithEscalation(high.Id, new DateTime(2026, 12, 8), isRecurring: false)
            .Build();
        TaskRepo.Add(r1);

        PlannerService.ActualizePriorities();
        TaskRepo.GetById(3001)!.PriorityId.Should().Be(high.Id);

        TaskRepo.CompleteTask(3001);

        var r2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3001);
        r2.PriorityId.Should().Be(low.Id);
        r2.BasePriorityId.Should().Be(low.Id);
        r2.PriorityEscalations.Should().BeEmpty();
    }

    [Fact]
    public void CalendarEscalation_OnDayOfYear_ShiftsDateOneYear_ResetsApplied_AndStartsAtBasePriority()
    {
        SetToday(2026, 12, 20);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var y1 = new TaskItemBuilder()
            .WithId(3010)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 31)
            .WithEscalation(high.Id, new DateTime(2026, 12, 20), isRecurring: true)
            .Build();
        TaskRepo.Add(y1);

        PlannerService.ActualizePriorities();
        var escalatedY1 = TaskRepo.GetById(3010)!;
        escalatedY1.PriorityId.Should().Be(high.Id);
        escalatedY1.PriorityEscalations.Should().ContainSingle(e => e.IsApplied);

        TaskRepo.CompleteTask(3010);

        var y2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3010);
        y2.ScheduledDate.Should().Be(new DateTime(2027, 12, 31));
        y2.PriorityId.Should().Be(low.Id);
        y2.BasePriorityId.Should().Be(low.Id);
        y2.PriorityEscalations.Should().ContainSingle(e =>
            e.IsRecurring
            && !e.IsApplied
            && e.TargetPriorityId == high.Id
            && e.EscalationDate == new DateTime(2027, 12, 20));
    }

    [Fact]
    public void CalendarEscalation_OutsideDayOfYear_FailsValidation()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var everyNTask = new TaskItemBuilder()
            .WithId(3020)
            .WithPriorityId(low.Id)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        var recurringEsc = new PriorityEscalation
        {
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.Tomorrow.ToDateTime(),
            IsRecurring = true
        };

        var actCore = () => TaskItemValidator.ValidateEscalationRecurrence(everyNTask, recurringEsc);
        actCore.Should().Throw<InvalidOperationException>();

        var uiResult = EscalationValidator.ValidateEscalations(
            [new EscalationDto { TargetPriorityId = high.Id, EscalationDate = TodoDay.Today.Tomorrow.ToDateTime(), IsRecurring = true }],
            everyNTask,
            priorities);
        uiResult.IsValid.Should().BeFalse();
    }

    [Fact]
    public void ManualPriorityUpdate_UpdatesBasePriorityId_AndTransfersToNextInstance()
    {
        SetToday(2026, 12, 8);
        var priorities = PriorityRepo.GetAllOrdered();
        var medium = priorities[2];
        var low = priorities[3];

        var r1 = new TaskItemBuilder()
            .WithId(3030)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 8)
            .Build();
        TaskRepo.Add(r1);

        var edited = TaskRepo.GetById(3030)!;
        edited.PriorityId = medium.Id;
        TaskRepo.Update(edited);

        TaskRepo.CompleteTask(3030);

        var r2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3030);
        r2.PriorityId.Should().Be(medium.Id);
        r2.BasePriorityId.Should().Be(medium.Id);
    }

    [Fact]
    public void HolidayEndToEnd_DoyBlockerCascade_AndAnnualResetOnNextCycle()
    {
        SetToday(2026, 12, 20);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var x1 = new TaskItemBuilder()
            .WithId(3040)
            .WithTitle("Buy New Year Gift")
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 10, 15), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(10, 15)
            .Build();
        var y1 = new TaskItemBuilder()
            .WithId(3041)
            .WithTitle("Celebrate New Year")
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(12, 31)
            .WithEscalation(high.Id, new DateTime(2026, 12, 20), isRecurring: true)
            .Build();
        x1.Relations.Add(new()
        {
            SourceTaskId = 3040,
            TargetTaskId = 3041,
            Type = RelationType.Blocks,
            Scope = RelationScope.BothSeries
        });

        TaskRepo.Add(y1);
        TaskRepo.Add(x1);

        // Нормализация подтянет просроченный X1 на 20.12, а эскалация поднимет Y1 и каскадно подтянет X1 до High
        TaskRepo.NormalizeTaskDateSources();
        PlannerService.ActualizePriorities();

        TaskRepo.GetById(3041)!.PriorityId.Should().Be(high.Id);
        TaskRepo.GetById(3040)!.PriorityId.Should().Be(high.Id);

        // Завершаем X1 и Y1: оба должны переродиться на 2027 год с чистым базовым приоритетом Low и связью X2 -> Y2
        TaskRepo.CompleteTask(3040);
        TaskRepo.CompleteTask(3041);

        var x2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3040);
        var y2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3041);

        x2.ScheduledDate.Should().Be(new DateTime(2027, 10, 15));
        x2.PriorityId.Should().Be(low.Id);
        x2.BasePriorityId.Should().Be(low.Id);

        y2.ScheduledDate.Should().Be(new DateTime(2027, 12, 31));
        y2.PriorityId.Should().Be(low.Id);
        y2.BasePriorityId.Should().Be(low.Id);
        y2.Status.Should().Be(TaskStatus.Blocked);
        y2.PriorityEscalations.Should().ContainSingle(e =>
            e.IsRecurring && !e.IsApplied && e.EscalationDate == new DateTime(2027, 12, 20));

        Context.TaskRelations.Any(r => r.SourceTaskId == x2.Id && r.TargetTaskId == y2.Id && r.Type == RelationType.Blocks).Should().BeTrue();
    }

    [Fact]
    public void BlockerCascadeRaise_OnRecurringBlocker_DoesNotStickToNextInstance()
    {
        SetToday(2026, 12, 8);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var x1 = new TaskItemBuilder()
            .WithId(3050)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 12, 8), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .Build();
        var target = new TaskItemBuilder()
            .WithId(3051)
            .WithPriorityId(high.Id)
            .WithScheduledDate(new DateTime(2026, 12, 20), DateSource.Manual)
            .Build();
        x1.Relations.Add(new()
        {
            SourceTaskId = 3050,
            TargetTaskId = 3051,
            Type = RelationType.Blocks,
            Scope = RelationScope.InstanceOnly
        });

        TaskRepo.Add(target);
        TaskRepo.Add(x1);

        PlannerService.NormalizeBlockerPriorities();
        TaskRepo.GetById(3050)!.PriorityId.Should().Be(high.Id);

        TaskRepo.CompleteTask(3050);

        var x2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3050);
        x2.PriorityId.Should().Be(low.Id);
        x2.BasePriorityId.Should().Be(low.Id);
    }

    [Fact]
    public void RelationValidator_BothSeries_BlockedByCycle_ReturnsValidationError()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var x = new TaskItemBuilder().WithId(3060).WithRecurrenceSourceId(300).WithRecurrence(RecurrenceType.EveryN).Build();
        var y = new TaskItemBuilder().WithId(3061).WithRecurrenceSourceId(400).WithRecurrence(RecurrenceType.EveryN).Build();

        var existingRules = new List<RecurringRelationRule>
        {
            new()
            {
                Id = 1,
                Type = RelationType.Blocks,
                Scope = RelationScope.BothSeries,
                SourceSeriesId = 300,
                TargetSeriesId = 400
            }
        };

        // В диалоге редактирования x пытаемся добавить BlockedBy на y (значит y блокирует x -> цикл 300 <-> 400)
        var result = RelationValidator.ValidateRelations(
            [new RelationDto { Type = RelationType.BlockedBy, TargetTask = y, Scope = RelationScope.BothSeries }],
            x,
            priorities,
            existingRules);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.Contains("цикл", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CalendarEscalation_AfterTaskAnchorDate_MultiYearSkip_AlignsToTargetCycleYear()
    {
        // Задача 10.01.2026, повышение 12.01.2026 (через 2 дня после срока), закрыли с опозданием 15.02.2027 -> повтор 10.01.2028
        SetToday(2027, 2, 15);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var task = new TaskItemBuilder()
            .WithId(3070)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 1, 10), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(1, 10)
            .WithEscalation(high.Id, new DateTime(2026, 1, 12), isRecurring: true)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(3070);

        var next = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3070);
        next.ScheduledDate.Should().Be(new DateTime(2028, 1, 10));
        next.PriorityEscalations.Should().ContainSingle(e => e.EscalationDate == new DateTime(2028, 1, 12));
    }

    [Fact]
    public void CalendarEscalation_BeforeAnchorAcrossNewYear_MultiYearSkip_AlignsToPreviousDecember()
    {
        // Задача 10.01.2026, повышение 20.12.2025 (до нового года), закрыли 15.02.2027 -> повтор 10.01.2028, эскалация 20.12.2027
        SetToday(2027, 2, 15);
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[1];
        var low = priorities[3];

        var task = new TaskItemBuilder()
            .WithId(3071)
            .WithPriorityId(low.Id)
            .WithScheduledDate(new DateTime(2026, 1, 10), DateSource.AutoFixed)
            .WithDayOfYearRecurrence(1, 10)
            .WithEscalation(high.Id, new DateTime(2025, 12, 20), isRecurring: true)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(3071);

        var next = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 3071);
        next.ScheduledDate.Should().Be(new DateTime(2028, 1, 10));
        next.PriorityEscalations.Should().ContainSingle(e => e.EscalationDate == new DateTime(2027, 12, 20));
    }

    [Fact]
    public void WeekDays_EarlyCompletionScheduledInFewDays_CreatesNextWeekCopyAndNormalizerPreservesIt()
    {
        // Вторник 08.12.2026: задача «Каждый четверг» (mask=8) назначена на четверг 10.12.2026 и выполнена досрочно во вторник
        SetToday(2026, 12, 8);
        var task = new TaskItemBuilder()
            .WithId(3080)
            .WithTitle("Weekly Thursday Task")
            .WithScheduledDate(new DateTime(2026, 12, 10), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.WeekDays, weekDays: 8)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(3080);
        TaskRepo.NormalizeTaskDateSources();

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 3080);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2026, 12, 17));
        next.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void EveryN_EarlyCompletionWhenIntervalMatchesDaysAhead_StillCreatesNewCopy()
    {
        // Сегодня 08.12.2026: задача «Каждые 2 дня» назначена на 10.12.2026 и выполнена досрочно 08.12.2026 -> следующий повтор 10.12.2026
        // Завершённая исходная задача на 10.12 не должна блокировать создание новой активной копии
        SetToday(2026, 12, 8);
        var task = new TaskItemBuilder()
            .WithId(3081)
            .WithTitle("Every 2 Days Ahead")
            .WithScheduledDate(new DateTime(2026, 12, 10), DateSource.AutoFixed)
            .WithRecurrence(RecurrenceType.EveryN, interval: 2, unit: RecurrenceUnit.Days)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(3081);

        var next = TaskRepo.GetAll().FirstOrDefault(t => t.RecurrenceSourceId == 3081);
        next.Should().NotBeNull();
        next!.ScheduledDate.Should().Be(new DateTime(2026, 12, 10));
        next.Status.Should().Be(TaskStatus.Planned);
    }

    #endregion
}
