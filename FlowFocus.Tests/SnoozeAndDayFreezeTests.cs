using FluentAssertions;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Tests.Builders;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Trait("Category", "SnoozeAndDayFreeze")]
[Collection("StaticState")]
public class SnoozeAndDayFreezeTests : IntegrationTestBase
{
    private sealed class FixedTimeProvider(DateTime localNow) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(localNow, DateTimeKind.Utc));
    }

    protected override void Dispose(bool disposing)
    {
        TodoDay.SetTimeProvider(null);
        TodoDay.Configure(5);
        base.Dispose(disposing);
    }

    private static void SetLocalTime(int year, int month, int day, int hour = 12)
    {
        TodoDay.SetTimeProvider(new FixedTimeProvider(new DateTime(year, month, day, hour, 0, 0)));
    }

    #region RULE-SNOOZE-CORE

    [Fact]
    public void ValidateSnooze_EnforcesTomorrowMin_AndRejectsNotConfiguredOrInactive_AllowsBlocked()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var notConfigured = new TaskItemBuilder().WithId(1).WithStatus(TaskStatus.NotConfigured).Build();
        var completed = new TaskItemBuilder().WithId(2).WithStatus(TaskStatus.Completed).Build();
        var irrelevant = new TaskItemBuilder().WithId(3).WithStatus(TaskStatus.Irrelevant).Build();
        var blocked = new TaskItemBuilder().WithId(4).WithStatus(TaskStatus.Blocked).Build();

        var actNotConfigured = () => TaskItemValidator.ValidateSnooze(notConfigured, today.Tomorrow.ToDateTime());
        var actCompleted = () => TaskItemValidator.ValidateSnooze(completed, today.Tomorrow.ToDateTime());
        var actIrrelevant = () => TaskItemValidator.ValidateSnooze(irrelevant, today.Tomorrow.ToDateTime());
        var actToday = () => TaskItemValidator.ValidateSnooze(blocked, today.ToDateTime());
        var actBlockedTomorrow = () => TaskItemValidator.ValidateSnooze(blocked, today.Tomorrow.ToDateTime());

        actNotConfigured.Should().Throw<InvalidOperationException>();
        actCompleted.Should().Throw<InvalidOperationException>();
        actIrrelevant.Should().Throw<InvalidOperationException>();
        actToday.Should().Throw<InvalidOperationException>();
        actBlockedTomorrow.Should().NotThrow();
    }

    [Fact]
    public void Snooze_FlexibleTask_UntilTomorrow_DoesNotBoomerang_AndBacklogFillsFreedSlot()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var urgent = Context.Priorities.First(p => p.Order == 1);
        var normal = Context.Priorities.First(p => p.Order == 3);

        var taskA = new TaskItemBuilder()
            .WithId(101)
            .WithTitle("Task A")
            .WithPriority(urgent)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();

        var taskB = new TaskItemBuilder()
            .WithId(102)
            .WithTitle("Task B")
            .WithPriority(normal)
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();
        SettingsRepo.UpdateSettings(settings);

        PlannerService.SnoozeTask(taskA.Id, today.Tomorrow.ToDateTime(), cascadeBlockedTargets: false, settings);

        var savedA = TaskRepo.GetById(taskA.Id)!;
        var savedB = TaskRepo.GetById(taskB.Id)!;

        savedA.IsSnoozeActive.Should().BeTrue();
        savedA.SnoozedUntilDate.Should().Be(today.Tomorrow.ToDateTime());
        savedA.ScheduledDate.Should().NotBe(today.ToDateTime());
        savedB.ScheduledDate.Should().Be(today.ToDateTime());
    }

    [Fact]
    public void Snooze_FlexibleTask_BeyondTomorrow_GoesToBacklog_AndFreesDailyLimit()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var afterTomorrow = today.AddDays(3).ToDateTime();

        var taskA = new TaskItemBuilder()
            .WithId(103)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();

        var taskB = new TaskItemBuilder()
            .WithId(104)
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();
        SettingsRepo.UpdateSettings(settings);

        PlannerService.SnoozeTask(taskA.Id, afterTomorrow, cascadeBlockedTargets: false, settings);

        var savedA = TaskRepo.GetById(taskA.Id)!;
        var savedB = TaskRepo.GetById(taskB.Id)!;

        savedA.ScheduledDate.Should().BeNull();
        savedA.IsSnoozeActive.Should().BeTrue();
        savedA.SnoozedUntilDate.Should().Be(afterTomorrow);
        savedB.ScheduledDate.Should().Be(today.ToDateTime());
    }

    [Fact]
    public void Snooze_Vs_MoveToDate_AreMutuallyExclusive_WithManualDate()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var target = today.AddDays(2).ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(105)
            .WithScheduledDate(today.ToDateTime(), DateSource.Manual)
            .Build();
        TaskRepo.Add(task);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(120).Build();
        SettingsRepo.UpdateSettings(settings);

        // Отложить снимает Manual и переводит в AutoFlexible
        PlannerService.SnoozeTask(task.Id, target, cascadeBlockedTargets: false, settings);
        var afterSnooze = TaskRepo.GetById(task.Id)!;
        afterSnooze.DateSource.Should().Be(DateSource.AutoFlexible);
        afterSnooze.IsSnoozeActive.Should().BeTrue();
        afterSnooze.SnoozedUntilDate.Should().Be(target);
        afterSnooze.ScheduledDate.Should().BeNull();

        // Перенести на дату ставит Manual и снимает отсрочку
        PlannerService.MoveTaskToDate(task.Id, target, settings);
        var afterMove = TaskRepo.GetById(task.Id)!;
        afterMove.DateSource.Should().Be(DateSource.Manual);
        afterMove.ScheduledDate.Should().Be(target);
        afterMove.IsSnoozeActive.Should().BeFalse();
        afterMove.SnoozedUntilDate.Should().BeNull();
    }

    [Fact]
    public void Snooze_BeatsHighestPriority_AndAppliedEscalation_WhileNonSnoozedHighestPriorityStillBypassesLimits()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var highest = Context.Priorities.First(p => p.Order == 1);
        var normal = Context.Priorities.First(p => p.Order == 3);

        var snoozedUrgent = new TaskItemBuilder()
            .WithId(106)
            .WithTitle("Snoozed Urgent")
            .WithPriority(highest)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();

        var unsnoozedUrgent = new TaskItemBuilder()
            .WithId(107)
            .WithTitle("Unsnoozed Urgent")
            .WithPriority(highest)
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        var filler = new TaskItemBuilder()
            .WithId(108)
            .WithTitle("Normal Filler")
            .WithPriority(normal)
            .WithScheduledDate(today.ToDateTime(), DateSource.Manual)
            .WithEstimatedMinutes(60)
            .Build();

        TaskRepo.Add(snoozedUrgent);
        TaskRepo.Add(unsnoozedUrgent);
        TaskRepo.Add(filler);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).WithDailyTaskLimit(1).Build();
        SettingsRepo.UpdateSettings(settings);

        PlannerService.SnoozeTask(snoozedUrgent.Id, today.AddDays(3).ToDateTime(), cascadeBlockedTargets: false, settings);

        TaskRepo.GetById(snoozedUrgent.Id)!.ScheduledDate.Should().BeNull();
        // Ложный кейс: НЕ отложенная задача с высшим приоритетом по-прежнему обходит дневные лимиты
        TaskRepo.GetById(unsnoozedUrgent.Id)!.ScheduledDate.Should().Be(today.ToDateTime());
    }

    [Fact]
    public void Snooze_UsesTodoDayBoundary_BeforeDayStartHour()
    {
        TodoDay.Configure(5);
        // 16 декабря 02:00 до наступления 05:00 — логический туду-день всё ещё 15 декабря!
        SetLocalTime(2026, 12, 16, 2);
        var currentTodoDay = TodoDay.Today;
        currentTodoDay.Date.Should().Be(new DateTime(2026, 12, 15));

        var snoozed = new TaskItemBuilder()
            .WithId(109)
            .WithSnooze(new DateTime(2026, 12, 16), isActive: true)
            .WithScheduledDate(new DateTime(2026, 12, 16), DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(snoozed);

        // В 02:00 16 декабря отсрочка до 16 декабря ещё активна
        snoozed.IsCurrentlySnoozed(TodoDay.Today).Should().BeTrue();
        TaskRepo.GetOverdueTasks().Should().NotContain(t => t.Id == snoozed.Id);
        TaskRepo.GetProcrastinationTask([]).Should().BeNull();

        // После 05:00 16 декабря туду-день стал 16 декабря -> отсрочка истекла
        SetLocalTime(2026, 12, 16, 6);
        snoozed.IsCurrentlySnoozed(TodoDay.Today).Should().BeFalse();
    }

    [Fact]
    public void SnoozedTask_IsExcludedFromOverdueAndProcrastination()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var snoozed = new TaskItemBuilder()
            .WithId(110)
            .WithInterest(10)
            .WithScheduledDate(today.Yesterday.ToDateTime(), DateSource.AutoFixed)
            .WithSnooze(today.Tomorrow.ToDateTime(), isActive: true)
            .Build();

        var available = new TaskItemBuilder()
            .WithId(111)
            .WithInterest(8)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(snoozed);
        TaskRepo.Add(available);

        TaskRepo.GetOverdueTasks().Should().NotContain(t => t.Id == snoozed.Id);
        TaskRepo.GetProcrastinationTask([])!.Id.Should().Be(available.Id);
    }

    #endregion

    #region RULE-SNOOZE-LIFECYCLE

    [Fact]
    public void CompleteAndReopen_DeactivatesSnoozePreservingDate_AndRestoresOnlyIfNotExpired()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var until = today.AddDays(3).ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(201)
            .WithSnooze(until, isActive: true)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(task);

        TaskRepo.CompleteTask(task.Id);
        var completed = TaskRepo.GetById(task.Id)!;
        completed.IsSnoozeActive.Should().BeFalse();
        completed.SnoozedUntilDate.Should().Be(until);

        // Отмена выполнения, пока срок отсрочки ещё не наступил -> восстанавливает отсрочку
        TaskRepo.ReopenTask(task.Id);
        var reopenedEarly = TaskRepo.GetById(task.Id)!;
        reopenedEarly.IsSnoozeActive.Should().BeTrue();
        reopenedEarly.SnoozedUntilDate.Should().Be(until);

        // Завершаем снова, затем перематываем время на день окончания отсрочки
        TaskRepo.CompleteTask(task.Id);
        SetLocalTime(2026, 12, 18, 12);
        TaskRepo.ReopenTask(task.Id);
        var reopenedLate = TaskRepo.GetById(task.Id)!;
        reopenedLate.IsSnoozeActive.Should().BeFalse();
    }

    [Fact]
    public void Normalizer_DeactivatesExpiredSnooze_KeepingDate()
    {
        SetLocalTime(2026, 12, 15, 12);
        var until = new DateTime(2026, 12, 16);

        var task = new TaskItemBuilder()
            .WithId(202)
            .WithSnooze(until, isActive: true)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(task);

        SetLocalTime(2026, 12, 16, 12);
        TaskRepo.NormalizeTaskDateSources();

        var saved = TaskRepo.GetById(task.Id)!;
        saved.IsSnoozeActive.Should().BeFalse();
        saved.SnoozedUntilDate.Should().Be(until);
    }

    #endregion

    #region RULE-SNOOZE-RECURRENCE

    [Fact]
    public void Snooze_RecurringEveryN_PausesSeries_DoesNotSpawnNext_AndNewInstanceDoesNotInheritSnooze()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var until = today.AddDays(5).ToDateTime();

        var recurring = new TaskItemBuilder()
            .WithId(301)
            .WithRecurrence(RecurrenceType.EveryN, interval: 2, unit: RecurrenceUnit.Days)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .Build();
        TaskRepo.Add(recurring);

        var settings = new UserSettingsBuilder().Build();
        PlannerService.SnoozeTask(recurring.Id, until, cascadeBlockedTargets: false, settings);

        var allAfterSnooze = TaskRepo.GetAll().Where(t => (t.RecurrenceSourceId ?? t.Id) == 301).ToList();
        allAfterSnooze.Should().ContainSingle();
        allAfterSnooze[0].ScheduledDate.Should().Be(until);
        allAfterSnooze[0].IsSnoozeActive.Should().BeTrue();

        // Нормализатор не подтягивает отложенный повтор на сегодня
        TaskRepo.NormalizeTaskDateSources();
        TaskRepo.GetById(301)!.ScheduledDate.Should().Be(until);

        // При завершении новый экземпляр не наследует отсрочку
        TaskRepo.CompleteTask(301, until);
        var next = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == 301);
        next.IsSnoozeActive.Should().BeFalse();
        next.SnoozedUntilDate.Should().BeNull();
    }

    [Fact]
    public void Snooze_RecurringWeekDays_PicksFirstAllowedWeekDayOnOrAfterSnooze()
    {
        // 2026-12-15 — вторник. Повтор только по четвергам (mask = 8).
        SetLocalTime(2026, 12, 15, 12);
        var recurring = new TaskItemBuilder()
            .WithId(302)
            .WithRecurrence(RecurrenceType.WeekDays, weekDays: 8)
            .WithScheduledDate(new DateTime(2026, 12, 17), DateSource.AutoFixed)
            .Build();
        TaskRepo.Add(recurring);

        // Откладываем до пятницы 2026-12-18 -> ближайший допустимый четверг = 2026-12-24
        var settings = new UserSettingsBuilder().Build();
        PlannerService.SnoozeTask(recurring.Id, new DateTime(2026, 12, 18), cascadeBlockedTargets: false, settings);

        TaskRepo.GetById(302)!.ScheduledDate.Should().Be(new DateTime(2026, 12, 24));
    }

    [Fact]
    public void Snooze_RecurringDayOfYear_AcrossAnniversary_SkipsLostYear_AndShiftsRecurringEscalations()
    {
        SetLocalTime(2026, 12, 15, 12);
        var highPriority = Context.Priorities.First(p => p.Order == 2);

        // Ежегодная задача 20 декабря; повышение 18 декабря (за 2 дня до)
        var doyTask = new TaskItemBuilder()
            .WithId(303)
            .WithDayOfYearRecurrence(12, 20)
            .WithScheduledDate(new DateTime(2026, 12, 20), DateSource.AutoFixed)
            .WithEscalation(highPriority.Id, new DateTime(2026, 12, 18), isRecurring: true)
            .Build();
        TaskRepo.Add(doyTask);

        // Откладываем на 2 месяца вперёд (15.02.2027) -> годовщина 20.12.2026 пропущена,
        // экземпляр переносится на 20.12.2027, а ежегодная эскалация сдвигается на 18.12.2027
        var settings = new UserSettingsBuilder().Build();
        PlannerService.SnoozeTask(doyTask.Id, new DateTime(2027, 2, 15), cascadeBlockedTargets: false, settings);

        var saved = TaskRepo.GetById(303)!;
        saved.ScheduledDate.Should().Be(new DateTime(2027, 12, 20));
        saved.PriorityEscalations.Should().ContainSingle();
        saved.PriorityEscalations[0].EscalationDate.Should().Be(new DateTime(2027, 12, 18));
    }

    [Fact]
    public void Snooze_RecurringWithExternalCondition_PreservesSnoozeAcrossToggle()
    {
        SetLocalTime(2026, 12, 15, 12);
        var cond = new ExternalCondition { Name = "Good Weather", IsActive = true };
        ConditionRepo.Add(cond);

        var task = new TaskItemBuilder()
            .WithId(304)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(new DateTime(2026, 12, 15), DateSource.AutoFixed)
            .Build();
        task.Conditions.Add(new TaskCondition { ConditionId = cond.Id, RequireActive = true });
        TaskRepo.Add(task);

        var until = new DateTime(2026, 12, 20);
        PlannerService.SnoozeTask(task.Id, until, cascadeBlockedTargets: false, new UserSettingsBuilder().Build());

        // Выключаем условие -> дата авто-повтора сбрасывается, но отсрочка сохраняется
        ConditionRepo.ToggleConditionActive(cond.Id, false);
        var whileOff = TaskRepo.GetById(task.Id)!;
        whileOff.ScheduledDate.Should().BeNull();
        whileOff.IsSnoozeActive.Should().BeTrue();
        whileOff.SnoozedUntilDate.Should().Be(until);

        // Включаем условие обратно -> дата повтора восстанавливается с учётом отсрочки (20.12)
        ConditionRepo.ToggleConditionActive(cond.Id, true);
        var whileOn = TaskRepo.GetById(task.Id)!;
        whileOn.ScheduledDate.Should().Be(until);
    }

    #endregion

    #region RULE-SNOOZE-BLOCKER

    [Fact]
    public void BlockerSnooze_FindsOnlyFixedOrManualConflicts_SupportsCascade_AndSkipsDeadlinePullForSnoozedBlocker()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var tomorrow = today.Tomorrow;

        var blocker = new TaskItemBuilder()
            .WithId(401)
            .WithTitle("Blocker")
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        var fixedGoal = new TaskItemBuilder()
            .WithId(402)
            .WithTitle("Manual Goal")
            .WithScheduledDate(tomorrow.ToDateTime(), DateSource.Manual)
            .WithInverseRelation(blocker, RelationType.Blocks)
            .Build();

        var flexGoal = new TaskItemBuilder()
            .WithId(403)
            .WithTitle("Flexible Goal")
            .WithDateSource(DateSource.AutoFlexible)
            .WithInverseRelation(blocker, RelationType.Blocks)
            .Build();

        TaskRepo.Add(blocker);
        TaskRepo.Add(fixedGoal);
        TaskRepo.Add(flexGoal);

        var snoozeUntil = today.AddDays(4).ToDateTime();
        var conflicts = PlannerService.GetBlockerSnoozeConflicts(blocker.Id, snoozeUntil);

        conflicts.Select(t => t.Id).Should().BeEquivalentTo([fixedGoal.Id]);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(120).Build();
        SettingsRepo.UpdateSettings(settings);

        // Откладываем только блокер (без каскада) -> страховка дедлайна НЕ должна подтягивать блокер к завтра
        PlannerService.SnoozeTask(blocker.Id, snoozeUntil, cascadeBlockedTargets: false, settings);
        var savedBlocker = TaskRepo.GetById(blocker.Id)!;
        savedBlocker.IsSnoozeActive.Should().BeTrue();
        savedBlocker.ScheduledDate.Should().BeNull();
        savedBlocker.DateSource.Should().Be(DateSource.AutoFlexible);

        // Теперь тестируем каскадную отсрочку
        PlannerService.SnoozeTask(blocker.Id, snoozeUntil, cascadeBlockedTargets: true, settings);
        var cascadedGoal = TaskRepo.GetById(fixedGoal.Id)!;
        cascadedGoal.IsSnoozeActive.Should().BeTrue();
        cascadedGoal.SnoozedUntilDate.Should().Be(snoozeUntil);
        cascadedGoal.DateSource.Should().Be(DateSource.AutoFlexible);
    }

    [Fact]
    public void NonSnoozedBlocker_StillPulledToDeadline_WhenCapacityIsFull()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var tomorrow = today.Tomorrow;

        // Забиваем лимиты на сегодня и завтра ручными задачами
        var busyToday = new TaskItemBuilder().WithId(410).WithEstimatedMinutes(60).WithScheduledDate(today.ToDateTime(), DateSource.Manual).Build();
        var busyTomorrow = new TaskItemBuilder().WithId(411).WithEstimatedMinutes(60).WithScheduledDate(tomorrow.ToDateTime(), DateSource.Manual).Build();

        var blocker = new TaskItemBuilder().WithId(412).WithEstimatedMinutes(30).WithDateSource(DateSource.AutoFlexible).Build();
        var goal = new TaskItemBuilder()
            .WithId(413)
            .WithEstimatedMinutes(30)
            .WithScheduledDate(tomorrow.ToDateTime(), DateSource.Manual)
            .WithInverseRelation(blocker, RelationType.Blocks)
            .Build();

        TaskRepo.Add(busyToday);
        TaskRepo.Add(busyTomorrow);
        TaskRepo.Add(blocker);
        TaskRepo.Add(goal);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(60).Build();
        PlannerService.DistributeTasks(settings);

        // Ложный кейс: обычный не-отложенный блокер всё так же подтягивается к сроку цели
        var savedBlocker = TaskRepo.GetById(blocker.Id)!;
        savedBlocker.ScheduledDate.Should().Be(tomorrow.ToDateTime());
        savedBlocker.DateSource.Should().Be(DateSource.AutoFixed);
    }

    #endregion

    #region RULE-DAY-FREEZE

    [Fact]
    public void FrozenDay_KeepsTodayFlexibleTasks_DoesNotFillFreedSlot_AndBlocksEvenHighestPriority()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var highest = Context.Priorities.First(p => p.Order == 1);

        var taskA = new TaskItemBuilder()
            .WithId(501)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();

        var taskB = new TaskItemBuilder()
            .WithId(502)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFlexible)
            .Build();

        var urgentBacklog = new TaskItemBuilder()
            .WithId(503)
            .WithPriority(highest)
            .WithEstimatedMinutes(60)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);
        TaskRepo.Add(urgentBacklog);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(180).Build();
        SettingsRepo.UpdateSettings(settings);

        PlannerService.SetDayFrozen(today, true, settings);

        // После отсрочки taskA на сегодня остаётся только taskB; urgentBacklog НЕ должен попасть на сегодня!
        PlannerService.SnoozeTask(taskA.Id, today.Tomorrow.ToDateTime(), cascadeBlockedTargets: false, settings);

        TaskRepo.GetById(taskB.Id)!.ScheduledDate.Should().Be(today.ToDateTime());
        TaskRepo.GetById(urgentBacklog.Id)!.ScheduledDate.Should().Be(today.Tomorrow.ToDateTime());

        // Завершение taskB также не добирает из бэклога
        TaskRepo.CompleteTask(taskB.Id);
        PlannerService.DistributeTasks(settings);
        TaskRepo.GetById(urgentBacklog.Id)!.ScheduledDate.Should().Be(today.Tomorrow.ToDateTime());
    }

    [Fact]
    public void FrozenDay_AllowsScheduledRecurringAndNonSnoozedBlockerDeadline_AndExpiresNextDay()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var overdueRecurring = new TaskItemBuilder()
            .WithId(504)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(today.Yesterday.ToDateTime(), DateSource.AutoFixed)
            .Build();

        var flexBacklog = new TaskItemBuilder()
            .WithId(505)
            .WithEstimatedMinutes(30)
            .WithDateSource(DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(overdueRecurring);
        TaskRepo.Add(flexBacklog);

        var settings = new UserSettingsBuilder().WithDailyTimeLimit(120).Build();
        PlannerService.SetDayFrozen(today, true, settings);
        PlannerService.DistributeTasks(settings);

        // Повтор по расписанию попадает на сегодня, а гибкий бэклог уходит на завтра
        TaskRepo.GetById(overdueRecurring.Id)!.ScheduledDate.Should().Be(today.ToDateTime());
        TaskRepo.GetById(flexBacklog.Id)!.ScheduledDate.Should().Be(today.Tomorrow.ToDateTime());

        // На следующий туду-день фиксация вчерашнего дня уже не мешает добору
        SetLocalTime(2026, 12, 16, 12);
        PlannerService.IsDayFrozen(TodoDay.Today).Should().BeFalse();
        PlannerService.DistributeTasks(settings);
        TaskRepo.GetById(flexBacklog.Id)!.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
    }

    [Fact]
    public void RecalculateAll_PreservesFreezeByDefault_AndClearsOnlyWhenRequested()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var settings = new UserSettingsBuilder().Build();

        PlannerService.SetDayFrozen(today, true, settings);

        PlannerService.RecalculateAll(settings);
        PlannerService.IsDayFrozen(today).Should().BeTrue();

        PlannerService.RecalculateAll(settings, clearDayFreeze: true);
        PlannerService.IsDayFrozen(today).Should().BeFalse();
    }

    #endregion

    #region RULE-IRRELEVANT-RESTORE & RULE-DEACTIVATION-UNBLOCK

    [Fact]
    public void MarkIrrelevant_AllowedForNotConfigured_IgnoredForCompleted()
    {
        var notConf = new TaskItemBuilder().WithId(601).WithStatus(TaskStatus.NotConfigured).Build();
        var completed = new TaskItemBuilder().WithId(602).WithCompletedDate(DateTime.Today).Build();
        TaskRepo.Add(notConf);
        TaskRepo.Add(completed);

        TaskRepo.MarkIrrelevant(notConf.Id);
        TaskRepo.MarkIrrelevant(completed.Id);

        TaskRepo.GetById(notConf.Id)!.Status.Should().Be(TaskStatus.Irrelevant);
        TaskRepo.GetById(completed.Id)!.Status.Should().Be(TaskStatus.Completed);
    }

    [Fact]
    public void RestoreFromIrrelevant_OnRecurring_CancelsSkip_HandlesUnmodifiedModifiedAndCompletedNext()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        // 1. Нетронутый следующий экземпляр -> удаляется автоматически
        var rec1 = new TaskItemBuilder()
            .WithId(610)
            .WithTitle("Rec 1")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .WithSnooze(today.AddDays(3).ToDateTime(), isActive: true)
            .Build();
        TaskRepo.Add(rec1);

        TaskRepo.MarkIrrelevant(rec1.Id);
        var next1 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == rec1.Id);

        var res1 = TaskRepo.RestoreFromIrrelevant(rec1.Id);
        res1.Status.Should().Be(RestoreIrrelevantStatus.Restored);
        TaskRepo.GetById(next1.Id).Should().BeNull();
        var restored1 = TaskRepo.GetById(rec1.Id)!;
        restored1.Status.Should().Be(TaskStatus.Planned);
        restored1.IsSnoozeActive.Should().BeTrue();

        // 2. Отредактированный следующий экземпляр -> требует подтверждения, затем удаляется при force=true
        var rec2 = new TaskItemBuilder()
            .WithId(620)
            .WithTitle("Rec 2")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .Build();
        TaskRepo.Add(rec2);

        TaskRepo.MarkIrrelevant(rec2.Id);
        var next2 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == rec2.Id);
        next2.Title = "Edited Next Title";
        TaskRepo.Update(next2);

        var res2Ask = TaskRepo.RestoreFromIrrelevant(rec2.Id);
        res2Ask.Status.Should().Be(RestoreIrrelevantStatus.RequiresConfirmationNextModified);
        TaskRepo.GetById(rec2.Id)!.Status.Should().Be(TaskStatus.Irrelevant);

        var res2Force = TaskRepo.RestoreFromIrrelevant(rec2.Id, forceDeleteModifiedNext: true);
        res2Force.Status.Should().Be(RestoreIrrelevantStatus.Restored);
        TaskRepo.GetById(next2.Id).Should().BeNull();
        TaskRepo.GetById(rec2.Id)!.Status.Should().Be(TaskStatus.Planned);

        // 3. Выполненный следующий экземпляр -> возврат запрещён
        var rec3 = new TaskItemBuilder()
            .WithId(630)
            .WithTitle("Rec 3")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .Build();
        TaskRepo.Add(rec3);

        TaskRepo.MarkIrrelevant(rec3.Id);
        var next3 = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == rec3.Id);
        TaskRepo.CompleteTask(next3.Id);

        var res3 = TaskRepo.RestoreFromIrrelevant(rec3.Id);
        res3.Status.Should().Be(RestoreIrrelevantStatus.BlockedNextCompleted);
        TaskRepo.GetById(rec3.Id)!.Status.Should().Be(TaskStatus.Irrelevant);
    }

    [Fact]
    public void Deactivation_UnblocksTasks_ForIrrelevantDeleteAndCondition_NotForSnooze()
    {
        SetLocalTime(2026, 12, 15, 12);
        var blocker = new TaskItemBuilder().WithId(701).Build();
        var target = new TaskItemBuilder().WithId(702).WithInverseRelation(blocker, RelationType.Blocks).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(target);

        // Отсрочка блокера НЕ разблокирует цель
        PlannerService.SnoozeTask(blocker.Id, TodoDay.Today.Tomorrow.ToDateTime(), cascadeBlockedTargets: false, new UserSettingsBuilder().Build());
        TaskRepo.GetById(target.Id)!.Status.Should().Be(TaskStatus.Blocked);

        // Пометка блокера неактуальным разблокирует цель
        TaskRepo.GetTasksUnblockedBy(blocker.Id).Select(t => t.Id).Should().BeEquivalentTo([target.Id]);
        TaskRepo.MarkIrrelevant(blocker.Id);
        PlannerService.UpdateBlockedStatuses();
        TaskRepo.GetById(target.Id)!.Status.Should().Be(TaskStatus.Planned);

        // Проверка определения разблокировки при переключении внешнего условия
        var cond = new ExternalCondition { Name = "VPN", IsActive = false };
        ConditionRepo.Add(cond);
        var condTask = new TaskItemBuilder().WithId(703).Build();
        condTask.Conditions.Add(new TaskCondition { ConditionId = cond.Id, RequireActive = true });
        TaskRepo.Add(condTask);

        ConditionRepo.GetTasksUnblockedByConditionToggle(cond.Id, true).Select(t => t.Id).Should().BeEquivalentTo([condTask.Id]);
        ConditionRepo.ToggleConditionActive(cond.Id, true);
        TaskRepo.GetById(condTask.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void RecurringSeriesRelation_DoesNotCreateBlockerLink_WhenFlexibleBlockerIsSnoozedPastTarget()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var flexibleBlocker = new TaskItemBuilder()
            .WithId(710)
            .WithTitle("Snoozed Flexible Blocker")
            .WithDateSource(DateSource.AutoFlexible)
            .WithSnooze(today.AddDays(5).ToDateTime(), isActive: true)
            .Build();
        var recurringTarget = new TaskItemBuilder()
            .WithId(711)
            .WithTitle("Daily Goal")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1)
            .WithScheduledDate(today.ToDateTime(), DateSource.AutoFixed)
            .Build();

        TaskRepo.Add(flexibleBlocker);
        TaskRepo.Add(recurringTarget);

        // Связываем как серию TargetSeries (1:M): гибкий блокер блокирует повторяющуюся цель
        var blockerToUpdate = TaskRepo.GetById(flexibleBlocker.Id)!;
        blockerToUpdate.Relations.Add(new TaskRelation
        {
            SourceTaskId = flexibleBlocker.Id,
            TargetTaskId = recurringTarget.Id,
            Type = RelationType.Blocks,
            Scope = RelationScope.TargetSeries
        });
        TaskRepo.Update(blockerToUpdate);

        // Завершаем текущий экземпляр цели -> новый экземпляр создаётся на завтра (today + 1),
        // а блокер отложен до today + 5 -> связь на этот цикл не должна создаваться
        TaskRepo.CompleteTask(recurringTarget.Id);

        var nextTarget = TaskRepo.GetAll().First(t => t.RecurrenceSourceId == recurringTarget.Id);
        nextTarget.ScheduledDate.Should().Be(today.Tomorrow.ToDateTime());
        nextTarget.InverseRelations.Should().BeEmpty();
        nextTarget.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void UnsnoozeTask_ClearsSnooze_AndRespectsFrozenToday_AndUndoReSnoozes()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var settings = new UserSettingsBuilder()
            .WithDailyTaskLimit(2)
            .WithDailyTimeLimit(120)
            .WithDailyComplexityLimit(100)
            .Build();

        var flexibleSnoozed = new TaskItemBuilder()
            .WithId(720)
            .WithTitle("Отложенная гибкая")
            .WithDateSource(DateSource.AutoFlexible)
            .WithSnooze(today.AddDays(3).ToDateTime(), isActive: true)
            .Build();
        TaskRepo.Add(flexibleSnoozed);

        PlannerService.SetDayFrozen(today, isFrozen: true, settings);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(settings);
        var useCase = new FlowFocus.Presentation.UseCases.TaskActionsUseCase(
            TaskRepo, PlannerService, NotificationService, settingsRepo);

        var snapshot = useCase.UnsnoozeTask(flexibleSnoozed.Id);
        snapshot.Should().NotBeNull();

        var afterUnsnooze = TaskRepo.GetById(flexibleSnoozed.Id)!;
        afterUnsnooze.IsSnoozeActive.Should().BeFalse();
        afterUnsnooze.SnoozedUntilDate.Should().BeNull();
        // День зафиксирован — гибкая задача не должна втягиваться в сегодня
        afterUnsnooze.ScheduledDate.Should().NotBe(today.ToDateTime());

        // Отмена возвращает отсрочку
        useCase.UndoTaskChange(snapshot!);
        var afterUndo = TaskRepo.GetById(flexibleSnoozed.Id)!;
        afterUndo.IsSnoozeActive.Should().BeTrue();
        afterUndo.SnoozedUntilDate.Should().Be(today.AddDays(3).ToDateTime());
    }

    [Fact]
    public void UndoTaskChange_AfterSnoozingDayOfYearRecurring_RestoresShiftedEscalationDates()
    {
        SetLocalTime(2026, 12, 15, 12);
        var priorities = PriorityRepo.GetAllOrdered();
        var pNormal = priorities.First(p => p.Name == "Средний");
        var pHigh = priorities.First(p => p.Name == "Высокий");

        var settings = new UserSettingsBuilder().Build();
        var doyTask = new TaskItemBuilder()
            .WithId(725)
            .WithTitle("Годовой праздник")
            .WithPriorityId(pNormal.Id)
            .WithBasePriorityId(pNormal.Id)
            .WithDayOfYearRecurrence(12, 31)
            .WithScheduledDate(new DateTime(2026, 12, 31), DateSource.AutoFixed)
            .WithEscalation(pHigh.Id, new DateTime(2026, 12, 25), isRecurring: true)
            .Build();
        TaskRepo.Add(doyTask);

        var settingsRepo = Substitute.For<ISettingsRepository>();
        settingsRepo.GetUserSettings().Returns(settings);
        var useCase = new FlowFocus.Presentation.UseCases.TaskActionsUseCase(
            TaskRepo, PlannerService, NotificationService, settingsRepo);

        var snapshot = useCase.SnoozeTask(doyTask.Id, new DateTime(2027, 2, 15));
        snapshot.Should().NotBeNull();

        var snoozed = TaskRepo.GetById(doyTask.Id)!;
        snoozed.ScheduledDate.Should().Be(new DateTime(2027, 12, 31));
        snoozed.PriorityEscalations.Single().EscalationDate.Should().Be(new DateTime(2027, 12, 25));

        useCase.UndoTaskChange(snapshot!);

        var restored = TaskRepo.GetById(doyTask.Id)!;
        restored.IsSnoozeActive.Should().BeFalse();
        restored.ScheduledDate.Should().Be(new DateTime(2026, 12, 31));
        restored.PriorityEscalations.Single().EscalationDate.Should().Be(new DateTime(2026, 12, 25));
    }

    [Fact]
    public void MoveTaskToDate_BlockerConflicts_CanCascadeSnoozeToTargets()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var blocker = new TaskItemBuilder().WithId(730).WithTitle("Блокер").WithScheduledDate(today.ToDateTime(), DateSource.Manual).Build();
        var target = new TaskItemBuilder()
            .WithId(731)
            .WithTitle("Цель")
            .WithScheduledDate(today.AddDays(2).ToDateTime(), DateSource.Manual)
            .WithInverseRelation(blocker, RelationType.Blocks)
            .Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(target);

        var moveTo = today.AddDays(5).ToDateTime();
        PlannerService.GetBlockerSnoozeConflicts(blocker.Id, moveTo).Select(t => t.Id).Should().BeEquivalentTo([target.Id]);

        PlannerService.MoveTaskToDate(blocker.Id, moveTo, cascadeBlockedTargets: true, new UserSettingsBuilder().Build());

        var movedBlocker = TaskRepo.GetById(blocker.Id)!;
        movedBlocker.ScheduledDate.Should().Be(moveTo);
        movedBlocker.DateSource.Should().Be(DateSource.Manual);
        movedBlocker.IsSnoozeActive.Should().BeFalse();

        var cascadedTarget = TaskRepo.GetById(target.Id)!;
        cascadedTarget.IsSnoozeActive.Should().BeTrue();
        cascadedTarget.SnoozedUntilDate.Should().Be(moveTo);
    }

    [Fact]
    public void SnoozeFilter_FiltersCorrectly_InPagedQueryAndInMemoryEvaluator()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var normal = new TaskItemBuilder().WithId(740).WithTitle("Обычная").Build();
        var activeSnoozed = new TaskItemBuilder()
            .WithId(741)
            .WithTitle("Отложенная")
            .WithSnooze(today.AddDays(2).ToDateTime(), isActive: true)
            .Build();
        var expiredFlagOnly = new TaskItemBuilder()
            .WithId(742)
            .WithTitle("Истёкшая отсрочка")
            .WithSnooze(today.ToDateTime(), isActive: true)
            .Build();
        TaskRepo.Add(normal);
        TaskRepo.Add(activeSnoozed);
        TaskRepo.Add(expiredFlagOnly);

        var onlySql = TaskRepo.GetPagedTasks(new TaskPageQuery { SnoozeFilter = SnoozeFilter.OnlySnoozed });
        onlySql.Items.Select(t => t.Id).Should().BeEquivalentTo([activeSnoozed.Id]);

        var hideSql = TaskRepo.GetPagedTasks(new TaskPageQuery { SnoozeFilter = SnoozeFilter.HideSnoozed });
        hideSql.Items.Select(t => t.Id).Should().BeEquivalentTo([normal.Id, expiredFlagOnly.Id]);

        var allTasks = TaskRepo.GetAll();
        FlowFocus.Presentation.State.TaskFilterEvaluator
            .ApplySearchAndFilters(allTasks, "", null, null, DurationFilter.All, [], DateTypeFilter.All, snoozeFilter: SnoozeFilter.OnlySnoozed)
            .Select(t => t.Id)
            .Should().BeEquivalentTo([activeSnoozed.Id]);

        FlowFocus.Presentation.State.TaskFilterEvaluator
            .ApplySearchAndFilters(allTasks, "", null, null, DurationFilter.All, [], DateTypeFilter.All, snoozeFilter: SnoozeFilter.HideSnoozed)
            .Select(t => t.Id)
            .Should().BeEquivalentTo([normal.Id, expiredFlagOnly.Id]);
    }

    [Fact]
    public void MoveBlockerToToday_WithCascade_SnoozesOverdueTargetToTomorrow()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;

        var blocker = new TaskItemBuilder()
            .WithId(743)
            .WithTitle("Блокер на сегодня")
            .WithScheduledDate(today.Yesterday.ToDateTime(), DateSource.AutoFlexible)
            .Build();
        TaskRepo.Add(blocker);

        var target = new TaskItemBuilder()
            .WithId(744)
            .WithTitle("Просроченная цель")
            .WithStatus(TaskStatus.Blocked)
            .WithScheduledDate(today.Yesterday.ToDateTime(), DateSource.Manual)
            .WithInverseRelation(blocker, RelationType.Blocks)
            .Build();
        TaskRepo.Add(target);

        PlannerService.MoveTaskToDate(blocker.Id, today.ToDateTime(), cascadeBlockedTargets: true, new UserSettingsBuilder().Build());

        var movedBlocker = TaskRepo.GetById(blocker.Id)!;
        movedBlocker.ScheduledDate.Should().Be(today.ToDateTime());
        movedBlocker.DateSource.Should().Be(DateSource.Manual);

        var cascadedTarget = TaskRepo.GetById(target.Id)!;
        cascadedTarget.IsSnoozeActive.Should().BeTrue();
        cascadedTarget.SnoozedUntilDate.Should().Be(today.Tomorrow.ToDateTime());
        cascadedTarget.DateSource.Should().Be(DateSource.AutoFlexible);
    }

    [Fact]
    public void Snooze_RecurringEveryN_WithLaterScheduledDate_DoesNotPullScheduledDateBackwards()
    {
        SetLocalTime(2026, 12, 15, 12);
        var today = TodoDay.Today;
        var futureScheduled = today.AddDays(10).ToDateTime();
        var shorterSnooze = today.AddDays(3).ToDateTime();

        var recurring = new TaskItemBuilder()
            .WithId(745)
            .WithTitle("Интервальный повтор")
            .WithRecurrence(RecurrenceType.EveryN, interval: 10)
            .WithScheduledDate(futureScheduled, DateSource.AutoFixed)
            .Build();
        TaskRepo.Add(recurring);

        PlannerService.SnoozeTask(recurring.Id, shorterSnooze, cascadeBlockedTargets: false, new UserSettingsBuilder().Build());

        var saved = TaskRepo.GetById(recurring.Id)!;
        saved.IsSnoozeActive.Should().BeTrue();
        saved.SnoozedUntilDate.Should().Be(shorterSnooze);
        saved.ScheduledDate.Should().Be(futureScheduled);
    }

    #endregion
}
