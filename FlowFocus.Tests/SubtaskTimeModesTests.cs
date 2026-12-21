using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data.Services;
using FlowFocus.Presentation.State;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using JetBrains.Annotations;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

/// <summary>
/// Тесты взаимоисключающих режимов времени подзадач, дат завершения по TodoDay,
/// авто-неактуализации при завершении родителя, учёта в лимитах и дашборде.
/// </summary>
[UsedImplicitly]
[Trait("Category", "Domain")]
[Collection("StaticState")]
public class SubtaskTimeModesTests : IntegrationTestBase, IDisposable
{
    private static readonly DateTime FixedLocalNow = new(2026, 12, 21, 14, 0, 0);

    private sealed class FixedTimeProvider(DateTime localNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(localNow, TimeZoneInfo.Local.GetUtcOffset(localNow)).ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    private static void SetFixedTime(DateTime localNow, int dayStartHour = 5)
    {
        TodoDay.Configure(dayStartHour);
        TodoDay.SetTimeProvider(new FixedTimeProvider(localNow));
    }

    public new void Dispose()
    {
        TodoDay.SetTimeProvider(null);
        TodoDay.Configure(5);
        GC.SuppressFinalize(this);
        base.Dispose();
    }

    [Fact]
    public void TotalEstimatedMinutes_Mode1_UsesParentTimeOnly_WhenSubtasksHaveNoTime()
    {
        var task = new TaskItemBuilder()
            .WithId(1)
            .WithEstimatedMinutes(120)
            .WithComplexity(10)
            .WithSubtask(new SubtaskItemBuilder().WithId(101).WithEstimatedMinutes(null).WithComplexity(5).Build())
            .WithSubtask(new SubtaskItemBuilder().WithId(102).WithEstimatedMinutes(null).WithComplexity(15).Build())
            .Build();

        task.TotalEstimatedMinutes.Should().Be(120);
        task.TotalComplexity.Should().Be(30, "сложность по-прежнему суммирует родителя и подзадачи");
    }

    [Fact]
    public void TotalEstimatedMinutes_Mode2_IgnoresParentTime_AndUsesRemainingOpenSubtasksOnly()
    {
        var task = new TaskItemBuilder()
            .WithId(2)
            .WithEstimatedMinutes(240)
            .WithComplexity(10)
            .WithSubtask(new SubtaskItemBuilder().WithId(201).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).WithComplexity(5).Build())
            .WithSubtask(new SubtaskItemBuilder().WithId(202).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).WithComplexity(15).Build())
            .WithSubtask(new SubtaskItemBuilder().WithId(203).WithEstimatedMinutes(60).WithStatus(TaskStatus.Irrelevant).Build())
            .Build();

        task.TotalEstimatedMinutes.Should().Be(120, "учитывается только остаток невыполненных актуальных подзадач");
        task.TotalComplexity.Should().Be(30, "сложность остаётся суммой родителя и подзадач");
    }

    [Fact]
    public void CompleteSubtask_At1AmWithDayStart5Am_UsesPreviousCalendarDateAsTodoDayToday()
    {
        SetFixedTime(new DateTime(2026, 12, 22, 1, 30, 0), dayStartHour: 5);
        var expectedTodoToday = new DateTime(2026, 12, 21);

        var sub = new SubtaskItemBuilder().WithId(301).WithEstimatedMinutes(60).Build();
        var parent = new TaskItemBuilder()
            .WithId(3)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithSubtask(sub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteSubtask(sub.Id);

        var saved = TaskRepo.GetById(parent.Id)!.Subtasks.Single();
        saved.Status.Should().Be(TaskStatus.Completed);
        saved.CompletedDate.Should().Be(expectedTodoToday);
    }

    [Fact]
    public void CompleteSubtask_OverdueUnsnoozedParent_UsesParentScheduledDate()
    {
        SetFixedTime(FixedLocalNow);
        var pastDate = new DateTime(2026, 12, 15);

        var sub = new SubtaskItemBuilder().WithId(401).WithEstimatedMinutes(60).Build();
        var parent = new TaskItemBuilder()
            .WithId(4)
            .WithScheduledDate(pastDate, DateSource.Manual)
            .WithSubtask(sub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteSubtask(sub.Id);

        var saved = TaskRepo.GetById(parent.Id)!.Subtasks.Single();
        saved.CompletedDate.Should().Be(pastDate);
    }

    [Fact]
    public void CompleteSubtask_SnoozedParentWithPastScheduledDate_UsesTodoDayToday()
    {
        SetFixedTime(FixedLocalNow);
        var pastDate = new DateTime(2026, 12, 15);
        var today = TodoDay.Today.ToDateTime();

        var sub = new SubtaskItemBuilder().WithId(501).WithEstimatedMinutes(60).Build();
        var parent = new TaskItemBuilder()
            .WithId(5)
            .WithScheduledDate(pastDate, DateSource.AutoFlexible)
            .WithSnooze(today.AddDays(3))
            .WithSubtask(sub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteSubtask(sub.Id);

        var saved = TaskRepo.GetById(parent.Id)!.Subtasks.Single();
        saved.CompletedDate.Should().Be(today, "отложенный родитель не считается просроченным");
    }

    [Fact]
    public void CompleteSubtask_AlreadyCompletedPastParent_UsesParentCompletedDate()
    {
        SetFixedTime(FixedLocalNow);
        var completedPast = new DateTime(2026, 12, 10);

        var sub = new SubtaskItemBuilder().WithId(601).WithEstimatedMinutes(60).Build();
        var parent = new TaskItemBuilder()
            .WithId(6)
            .WithStatus(TaskStatus.Completed)
            .WithCompletedDate(completedPast)
            .WithSubtask(sub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteSubtask(sub.Id);

        var saved = TaskRepo.GetById(parent.Id)!.Subtasks.Single();
        saved.CompletedDate.Should().Be(completedPast);
    }

    [Fact]
    public void CompleteParentTask_MarksOnlyOpenSubtasksIrrelevant_KeepingCompletedSubtasks()
    {
        SetFixedTime(FixedLocalNow);
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();

        var doneSub = new SubtaskItemBuilder().WithId(701).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build();
        doneSub.CompletedDate = yesterday;
        var openSub = new SubtaskItemBuilder().WithId(702).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var parent = new TaskItemBuilder()
            .WithId(7)
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithEstimatedMinutes(240)
            .WithSubtask(doneSub)
            .WithSubtask(openSub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteTask(parent.Id);

        var saved = TaskRepo.GetById(parent.Id)!;
        saved.Status.Should().Be(TaskStatus.Completed);
        saved.Subtasks.First(s => s.Id == 701).Status.Should().Be(TaskStatus.Completed);
        saved.Subtasks.First(s => s.Id == 701).CompletedDate.Should().Be(yesterday);
        saved.Subtasks.First(s => s.Id == 702).Status.Should().Be(TaskStatus.Irrelevant);
    }

    [Fact]
    public void Distribution_BacklogSubtaskCompletedToday_ConsumesTodayLimit_AndParentUsesRemaining()
    {
        SetFixedTime(FixedLocalNow);
        var today = TodoDay.Today.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var settings = new UserSettingsBuilder()
            .WithDailyTimeLimit(480)
            .WithDailyTaskLimit(10)
            .WithDailyComplexityLimit(1000)
            .Build();

        var priority = PriorityRepo.GetAllOrdered().First(p => p.Order == 2);

        var ySub = new SubtaskItemBuilder().WithId(801).WithTitle("Y").WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build();
        ySub.CompletedDate = today;
        var zSub = new SubtaskItemBuilder().WithId(802).WithTitle("Z").WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var taskX = new TaskItemBuilder()
            .WithId(8)
            .WithTitle("X")
            .WithPriorityId(priority.Id)
            .WithEstimatedMinutes(999)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithInterest(1)
            .WithSubtask(ySub)
            .WithSubtask(zSub)
            .Build();

        var smallTask = new TaskItemBuilder()
            .WithId(9)
            .WithTitle("Small")
            .WithPriorityId(priority.Id)
            .WithEstimatedMinutes(60)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithInterest(10)
            .Build();

        var mediumTask = new TaskItemBuilder()
            .WithId(10)
            .WithTitle("Medium")
            .WithPriorityId(priority.Id)
            .WithEstimatedMinutes(120)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithInterest(9)
            .Build();

        TaskRepo.Add(taskX);
        TaskRepo.Add(smallTask);
        TaskRepo.Add(mediumTask);

        var planner = new TaskDistributionPlanner(TaskRepo, DayPlanRepo);
        planner.DistributeTasks(settings);

        TaskRepo.GetById(smallTask.Id)!.ScheduledDate.Should().Be(today);
        TaskRepo.GetById(mediumTask.Id)!.ScheduledDate.Should().Be(tomorrow);
        TaskRepo.GetById(taskX.Id)!.ScheduledDate.Should().Be(tomorrow, "остаток taskX = 120 мин (Z), а не 540 мин");
    }

    [Fact]
    public void Distribution_IrrelevantParentWithSubtaskCompletedToday_StillConsumesTodayLimit()
    {
        SetFixedTime(FixedLocalNow);
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var settings = new UserSettingsBuilder()
            .WithDailyTimeLimit(480)
            .WithDailyTaskLimit(10)
            .WithDailyComplexityLimit(1000)
            .Build();

        var priority = PriorityRepo.GetAllOrdered().First(p => p.Order == 2);

        var doneSub = new SubtaskItemBuilder().WithId(901).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build();
        doneSub.CompletedDate = TodoDay.Today.ToDateTime();

        var irrelevantParent = new TaskItemBuilder()
            .WithId(11)
            .WithStatus(TaskStatus.Irrelevant)
            .WithSubtask(doneSub)
            .Build();

        var candidate = new TaskItemBuilder()
            .WithId(12)
            .WithPriorityId(priority.Id)
            .WithEstimatedMinutes(120)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .Build();

        TaskRepo.Add(irrelevantParent);
        TaskRepo.Add(candidate);

        var planner = new TaskDistributionPlanner(TaskRepo, DayPlanRepo);
        planner.DistributeTasks(settings);

        TaskRepo.GetById(candidate.Id)!.ScheduledDate.Should().Be(tomorrow);
    }

    [Fact]
    public void Dashboard_Mode2_CountsCompletedSubtaskTimeOnItsDate_AndDoesNotCountSubtaskAsTask()
    {
        var day1 = new DateTime(2026, 12, 18);
        var day2 = new DateTime(2026, 12, 20);
        var now = new DateTime(2026, 12, 21);

        var ySub = new SubtaskItemBuilder().WithId(1001).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build();
        ySub.CompletedDate = day1;
        var zSub = new SubtaskItemBuilder().WithId(1002).WithEstimatedMinutes(120).WithStatus(TaskStatus.Completed).Build();
        zSub.CompletedDate = day2;

        var parent = new TaskItemBuilder()
            .WithId(13)
            .WithStatus(TaskStatus.Completed)
            .WithCompletedDate(day2)
            .WithCreatedDate(day1)
            .WithEstimatedMinutes(999)
            .WithSubtask(ySub)
            .WithSubtask(zSub)
            .Build();

        var service = new DashboardAnalyticsService();

        var countMetrics = service.CalculateMetrics([parent], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        countMetrics.TotalTasksCount.Should().Be(1);
        countMetrics.ProgressTimeline.Points.Sum(p => p.CompletedValue).Should().Be(1, "подзадачи не считаются отдельными задачами");

        var timeMetrics = service.CalculateMetrics([parent], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TimeMinutes,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        timeMetrics.FilteredTotalTimeMinutes.Should().Be(540, "420 + 120, без 999 родителя");
        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day1).CompletedValue.Should().Be(420);
        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day2).CompletedValue.Should().Be(120);
    }

    [Fact]
    public void Dashboard_Mode1_IgnoresSubtaskCompletion_UsesParentTimeAndDate()
    {
        var day1 = new DateTime(2026, 12, 18);
        var day2 = new DateTime(2026, 12, 20);
        var now = new DateTime(2026, 12, 21);

        var sub = new SubtaskItemBuilder().WithId(1101).WithEstimatedMinutes(null).WithStatus(TaskStatus.Completed).Build();
        sub.CompletedDate = day1;

        var parent = new TaskItemBuilder()
            .WithId(14)
            .WithStatus(TaskStatus.Completed)
            .WithCompletedDate(day2)
            .WithCreatedDate(day1)
            .WithEstimatedMinutes(90)
            .WithSubtask(sub)
            .Build();

        var service = new DashboardAnalyticsService();
        var timeMetrics = service.CalculateMetrics([parent], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TimeMinutes,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        timeMetrics.FilteredTotalTimeMinutes.Should().Be(90);
        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day1).CompletedValue.Should().Be(0);
        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day2).CompletedValue.Should().Be(90);
    }

    [Fact]
    public void Dashboard_Mode2_OpenSubtaskCompletedWhileParentInBacklog_CountsInTimeModeOnly()
    {
        var day1 = new DateTime(2026, 12, 18);
        var now = new DateTime(2026, 12, 21);

        var doneSub = new SubtaskItemBuilder().WithId(1201).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build();
        doneSub.CompletedDate = day1;
        var openSub = new SubtaskItemBuilder().WithId(1202).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var parent = new TaskItemBuilder()
            .WithId(15)
            .WithStatus(TaskStatus.Planned)
            .WithScheduledDate(null, DateSource.AutoFlexible)
            .WithCreatedDate(day1)
            .WithEstimatedMinutes(999)
            .WithSubtask(doneSub)
            .WithSubtask(openSub)
            .Build();

        var service = new DashboardAnalyticsService();

        var countMetrics = service.CalculateMetrics([parent], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        countMetrics.ProgressTimeline.Points.Sum(p => p.CompletedValue).Should().Be(0);
        countMetrics.ActivityPercentage.Should().Be(0);

        var timeMetrics = service.CalculateMetrics([parent], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TimeMinutes,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day1).CompletedValue.Should().Be(420);
        timeMetrics.ProgressTimeline.Points.Single(p => p.StartDate == day1).ActiveBacklogValue.Should().Be(120);
        timeMetrics.ActivityPercentage.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Dashboard_Mode2_AllOpenSubtasksAutoIrrelevantOnParentComplete_DoesNotLeakParentOwnTime()
    {
        SetFixedTime(FixedLocalNow);
        var today = TodoDay.Today.ToDateTime();

        var subY = new SubtaskItemBuilder().WithId(1301).WithEstimatedMinutes(420).WithStatus(TaskStatus.Planned).Build();
        var subZ = new SubtaskItemBuilder().WithId(1302).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var parent = new TaskItemBuilder()
            .WithId(16)
            .WithScheduledDate(today, DateSource.Manual)
            .WithEstimatedMinutes(240)
            .WithSubtask(subY)
            .WithSubtask(subZ)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.CompleteTask(parent.Id);
        var completed = TaskRepo.GetById(parent.Id)!;

        completed.Subtasks.Should().AllSatisfy(s =>
        {
            s.Status.Should().Be(TaskStatus.Irrelevant);
            s.IsAutoIrrelevant.Should().BeTrue();
        });
        completed.UsesSubtaskTimeMode.Should().BeTrue("авто-неактуальность не сбрасывает режим суммы подзадач");

        var service = new DashboardAnalyticsService();
        var timeMetrics = service.CalculateMetrics([completed], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TimeMinutes,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, today);

        timeMetrics.FilteredTotalTimeMinutes.Should().Be(0, "время родителя не должно просочиться в дашборд");
        timeMetrics.ProgressTimeline.Points.Sum(p => p.CompletedValue).Should().Be(0);
    }

    [Fact]
    public void ManualIrrelevantOnAllTimedSubtasks_RevertsActiveTaskToMode1_AndReopenDoesNotRestoreManual()
    {
        SetFixedTime(FixedLocalNow);
        var subY = new SubtaskItemBuilder().WithId(1401).WithEstimatedMinutes(420).WithStatus(TaskStatus.Planned).Build();
        var subZ = new SubtaskItemBuilder().WithId(1402).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var parent = new TaskItemBuilder()
            .WithId(17)
            .WithEstimatedMinutes(240)
            .WithSubtask(subY)
            .WithSubtask(subZ)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.MarkSubtaskIrrelevant(subY.Id);
        var afterOne = TaskRepo.GetById(parent.Id)!;
        afterOne.UsesSubtaskTimeMode.Should().BeTrue();
        afterOne.TotalEstimatedMinutes.Should().Be(120);

        TaskRepo.MarkSubtaskIrrelevant(subZ.Id);
        var afterBoth = TaskRepo.GetById(parent.Id)!;
        afterBoth.UsesSubtaskTimeMode.Should().BeFalse("все подзадачи со временем сняты вручную -> возврат к режиму 1");
        afterBoth.TotalEstimatedMinutes.Should().Be(240);

        TaskRepo.CompleteTask(parent.Id);
        TaskRepo.ReopenTask(parent.Id);
        var reopened = TaskRepo.GetById(parent.Id)!;
        reopened.Subtasks.Should().AllSatisfy(s => s.Status.Should().Be(TaskStatus.Irrelevant));

        TaskRepo.RestoreSubtaskFromIrrelevant(subZ.Id);
        var afterRestore = TaskRepo.GetById(parent.Id)!;
        afterRestore.UsesSubtaskTimeMode.Should().BeTrue();
        afterRestore.TotalEstimatedMinutes.Should().Be(120);
    }

    [Fact]
    public void ReopenParentTask_RestoresOnlyAutoIrrelevantSubtasks_NotManuallyIrrelevant()
    {
        SetFixedTime(FixedLocalNow);
        var manualIrrelevant = new SubtaskItemBuilder().WithId(1501).WithEstimatedMinutes(60).WithStatus(TaskStatus.Planned).Build();
        var openSub = new SubtaskItemBuilder().WithId(1502).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build();

        var parent = new TaskItemBuilder()
            .WithId(18)
            .WithSubtask(manualIrrelevant)
            .WithSubtask(openSub)
            .Build();
        TaskRepo.Add(parent);

        TaskRepo.MarkSubtaskIrrelevant(manualIrrelevant.Id);
        TaskRepo.CompleteTask(parent.Id);
        TaskRepo.ReopenTask(parent.Id);

        var reopened = TaskRepo.GetById(parent.Id)!;
        reopened.Subtasks.First(s => s.Id == 1501).Status.Should().Be(TaskStatus.Irrelevant);
        reopened.Subtasks.First(s => s.Id == 1502).Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void TaskCardPresenter_ResolveDurationDisplayInfo_HandlesMode1AndMode2()
    {
        var mode1 = new TaskItemBuilder()
            .WithId(19)
            .WithEstimatedMinutes(90)
            .WithSubtask(new SubtaskItemBuilder().WithId(1601).WithEstimatedMinutes(null).Build())
            .Build();
        var mode1Info = TaskCardPresenter.ResolveDurationDisplayInfo(mode1);
        mode1Info.IsSubtaskMode.Should().BeFalse();
        mode1Info.Text.Should().Be("1 ч 30 мин");

        var mode2Partial = new TaskItemBuilder()
            .WithId(20)
            .WithEstimatedMinutes(999)
            .WithSubtask(new SubtaskItemBuilder().WithId(1602).WithEstimatedMinutes(420).WithStatus(TaskStatus.Completed).Build())
            .WithSubtask(new SubtaskItemBuilder().WithId(1603).WithEstimatedMinutes(120).WithStatus(TaskStatus.Planned).Build())
            .Build();
        var partialInfo = TaskCardPresenter.ResolveDurationDisplayInfo(mode2Partial);
        partialInfo.IsSubtaskMode.Should().BeTrue();
        partialInfo.Text.Should().Be("2 ч из 9 ч");
        partialInfo.Tooltip.Should().Contain("Собственное время задачи не учитывается");
    }

    [Fact]
    public void RecurringClone_ClonesIrrelevantSubtasksAsPlanned()
    {
        var service = new TaskRecurrenceService();
        var sub1 = new SubtaskItemBuilder().WithId(1701).WithEstimatedMinutes(60).WithStatus(TaskStatus.Irrelevant).Build();
        sub1.IsAutoIrrelevant = true;
        var sub2 = new SubtaskItemBuilder().WithId(1702).WithEstimatedMinutes(120).WithStatus(TaskStatus.Completed).Build();

        var parent = new TaskItemBuilder()
            .WithId(21)
            .WithScheduledDate(new DateTime(2026, 12, 21), DateSource.AutoFixed)
            .WithSubtask(sub1)
            .WithSubtask(sub2)
            .Build();
        parent.IsRecurring = true;
        parent.RecurrenceType = RecurrenceType.EveryN;
        parent.RecurrenceUnit = RecurrenceUnit.Days;
        parent.RecurrenceInterval = 7;

        TaskItem? cloned = null;
        service.HandleTaskCompletionRecurrence(parent, (_, _, _) => false, t => cloned = t);

        cloned.Should().NotBeNull();
        cloned!.Subtasks.Should().HaveCount(2);
        cloned.Subtasks.Should().AllSatisfy(s =>
        {
            s.Status.Should().Be(TaskStatus.Planned);
            s.IsAutoIrrelevant.Should().BeFalse();
        });
    }

    [Fact]
    public void SubtaskTimeMode_LegacyCompletedTaskInDb_CountsInMode2OnDashboard()
    {
        var day = new DateTime(2026, 12, 10);
        var now = new DateTime(2026, 12, 21);

        var doneSub = new SubtaskItemBuilder().WithId(1801).WithEstimatedMinutes(180).WithStatus(TaskStatus.Completed).Build();
        doneSub.CompletedDate = day;
        var plannedSub = new SubtaskItemBuilder().WithId(1802).WithEstimatedMinutes(60).WithStatus(TaskStatus.Planned).Build();

        var legacyCompleted = new TaskItemBuilder()
            .WithId(22)
            .WithStatus(TaskStatus.Completed)
            .WithCompletedDate(day)
            .WithCreatedDate(day)
            .WithEstimatedMinutes(500)
            .WithSubtask(doneSub)
            .WithSubtask(plannedSub)
            .Build();

        var service = new DashboardAnalyticsService();
        var metrics = service.CalculateMetrics([legacyCompleted], new DashboardFilter
        {
            AggregationMode = DashboardAggregationMode.TimeMinutes,
            DateRange = DateRangeMode.Recent,
            Scope = EntityScopeType.All
        }, now);

        metrics.ProgressTimeline.Points.Single(p => p.StartDate == day).CompletedValue.Should().Be(180,
            "старые задачи, соответствующие режиму 2, должны учитываться по выполненным подзадачам, а не по собственному времени");
    }
}
