using Bunit;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation;
using FlowFocus.Tests.Builders;
using FlowFocus.UI;
using FlowFocus.UI.Components.Dashboard;
using FlowFocus.UI.Pages;
using FlowFocus.UI.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

[Collection("StaticState")]
public class DashboardUiTests : IntegrationTestBase
{
    private readonly BunitContext _ctx;
    private readonly IDashboardAnalyticsService _analyticsService;

    public DashboardUiTests()
    {
        _ctx = new BunitContext();
        _ctx.Services.AddPresentationLayer();
        _ctx.Services.AddFlowFocusUi();

        _analyticsService = new DashboardAnalyticsService();

        _ctx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        _ctx.Services.AddSingleton<ITagRepository>(TagRepo);
        _ctx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        _ctx.Services.AddSingleton<IPriorityRepository>(PriorityRepo);
        _ctx.Services.AddSingleton<ISettingsRepository>(SettingsRepo);
        _ctx.Services.AddSingleton<IPlannerService>(PlannerService);
        _ctx.Services.AddSingleton<IDashboardAnalyticsService>(_analyticsService);
        _ctx.Services.AddSingleton<INotificationService>(NotificationService);
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<DashboardPage> RenderDashboard()
    {
        var cut = _ctx.Render<DashboardPage>();
        cut.WaitForState(() => cut.FindComponents<FfProgressTimelineCard>().Count > 0);
        return cut;
    }

    [Fact]
    public void DashboardPage_ScopeVisibilityRules_HideExpectedSectionsAndKpis()
    {
        var tag = TagRepo.GetOrCreate("Дом");
        var cond = ConditionRepo.GetOrCreate("Офис");

        var t1 = new TaskItemBuilder().WithId(1).WithTitle("Активная").WithStatus(TaskStatus.Planned).Build();
        t1.Tags.Add(new TaskTag { TagId = tag.Id, Tag = tag });
        t1.Conditions.Add(new TaskCondition { ConditionId = cond.Id, Condition = cond });

        var t2 = new TaskItemBuilder().WithId(2).WithTitle("Готовая").WithStatus(TaskStatus.Completed).Build();
        t2.CompletedDate = TodoDay.Today.ToDateTime();

        TaskRepo.Add(t1);
        TaskRepo.Add(t2);

        var cut = RenderDashboard();

        // Scope = All -> weekday, status, tags, conditions sections visible (donuts only if >=2 slices)
        cut.FindAll("[data-testid='weekday-activity-card']").Should().HaveCount(1);
        cut.FindAll("[data-testid='status-distribution-card']").Should().HaveCount(1);
        cut.FindAll("[data-kpi='activity']").Should().HaveCount(1);

        // Scope = Active -> hides weekday, status, activity KPI, dynamics KPI, progress KPI
        SelectScope(cut, "Активные");
        cut.FindAll("[data-testid='weekday-activity-card']").Should().BeEmpty();
        cut.FindAll("[data-testid='status-distribution-card']").Should().BeEmpty();
        cut.FindAll("[data-kpi='activity']").Should().BeEmpty();
        cut.FindAll("[data-kpi='dynamics']").Should().BeEmpty();
        cut.FindAll("[data-kpi='progress']").Should().BeEmpty();

        // Scope = Completed -> hides status, activity KPI, progress KPI, keeps weekday
        SelectScope(cut, "Завершённые");
        cut.FindAll("[data-testid='weekday-activity-card']").Should().HaveCount(1);
        cut.FindAll("[data-testid='status-distribution-card']").Should().BeEmpty();
        cut.FindAll("[data-kpi='activity']").Should().BeEmpty();
        cut.FindAll("[data-kpi='progress']").Should().BeEmpty();

        // Scope = Tag -> hides tags donut
        SelectScope(cut, "По тегу");
        cut.FindAll("[data-testid='tags-donut-card']").Should().BeEmpty();

        // Scope = Condition -> hides conditions donut
        SelectScope(cut, "По условию");
        cut.FindAll("[data-testid='conditions-donut-card']").Should().BeEmpty();
    }

    private static void SelectScope(IRenderedComponent<DashboardPage> cut, string label)
    {
        cut.Find("button[aria-label='Срез сущностей']").Click();
        cut.FindAll(".ff-dropdown__item").First(b => b.TextContent.Trim() == label).Click();
    }

    [Fact]
    public void DashboardPage_AggregationModeSwitch_UpdatesHistogramsAndPriorityInterestMode()
    {
        var p1 = PriorityRepo.GetAllOrdered().First();
        var t1 = new TaskItemBuilder()
            .WithId(11)
            .WithTitle("Срочная")
            .WithPriorityId(p1.Id)
            .WithInterest(8)
            .WithEstimatedMinutes(90)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(t1);

        var cut = RenderDashboard();

        var prioCard = cut.Find("[data-testid='priorities-histogram-card']");
        prioCard.TextContent.Should().Contain("1 задач");
        prioCard.TextContent.Should().NotContain("· интерес");

        // Switch global aggregation to TimeMinutes
        cut.Find("[data-testid='agg-mode-time']").Click();
        cut.Find("[data-testid='priorities-histogram-card']").TextContent.Should().Contain("1.5 ч");
        cut.Find("[data-testid='parameters-histogram-card']").TextContent.Should().Contain("1.5 ч");

        // Switch Priorities card to Average Interest mode
        cut.Find("button[aria-label='Метрика приоритетов']").Click();
        cut.FindAll(".ff-dropdown__item").First(b => b.TextContent.Contains("Средняя интересность")).Click();
        cut.Find("[data-testid='priorities-histogram-card']").TextContent.Should().Contain("8.0 / 10");
    }

    [Fact]
    public void ProgressTimelineCard_BacklogMode_InvertsDeltaColoring()
    {
        var filter = new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.All };

        var decreasingBacklogMetrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = true,
                CurrentActiveBacklogValue = 3,
                ActiveBacklogDelta = -2,
                Points =
                [
                    new ProgressTimelinePointDto { Label = "01.12", CreatedValue = 1, CompletedValue = 2, ActiveBacklogValue = 5, TotalOneOffWeight = 5 },
                    new ProgressTimelinePointDto { Label = "02.12", CreatedValue = 0, CompletedValue = 2, ActiveBacklogValue = 3, TotalOneOffWeight = 5 }
                ]
            }
        };

        var cutDec = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, decreasingBacklogMetrics)
            .Add(x => x.Filter, filter));

        cutDec.Find("[data-testid='line-mode-backlog']").Click();
        var decBadge = cutDec.Find("[data-testid='backlog-delta-badge']");
        decBadge.ClassList.Should().Contain("delta-positive");
        decBadge.TextContent.Should().Be("-2");

        var increasingBacklogMetrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = true,
                CurrentActiveBacklogValue = 7,
                ActiveBacklogDelta = 2,
                Points = decreasingBacklogMetrics.ProgressTimeline.Points
            }
        };

        var cutInc = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, increasingBacklogMetrics)
            .Add(x => x.Filter, filter));

        cutInc.Find("[data-testid='line-mode-backlog']").Click();
        var incBadge = cutInc.Find("[data-testid='backlog-delta-badge']");
        incBadge.ClassList.Should().Contain("delta-negative");
        incBadge.TextContent.Should().Be("+2");
    }

    [Fact]
    public void DonutChartCard_HidesWhenFewerThanTwoSlices_AndShowsUntaggedRow()
    {
        var singleSlice = new Dictionary<string, int> { ["Работа"] = 5 };
        var cutSingle = _ctx.Render<FfDonutChartCard>(p => p
            .Add(x => x.Title, "Теги")
            .Add(x => x.TestId, "tags-donut")
            .Add(x => x.Data, singleSlice));
        cutSingle.FindAll("[data-testid='tags-donut']").Should().BeEmpty();

        var multiSlice = new Dictionary<string, int> { ["Работа"] = 5, ["Дом"] = 3 };
        var cutMulti = _ctx.Render<FfDonutChartCard>(p => p
            .Add(x => x.Title, "Теги")
            .Add(x => x.TestId, "tags-donut")
            .Add(x => x.Data, multiSlice)
            .Add(x => x.ShowUntaggedRow, true)
            .Add(x => x.UntaggedTasksCount, 2)
            .Add(x => x.UntaggedTasksValue, 2)
            .Add(x => x.UntaggedTasksPercentage, 20.0));
        cutMulti.FindAll("[data-testid='tags-donut']").Should().HaveCount(1);
        cutMulti.Markup.Should().Contain("Без тегов (2 задач)");
    }

    [Fact]
    public void ProgressTimelineCard_StackedBars_RenderOneOffAtBottomAndRecurringOnTop_AndShowSplitInTooltip()
    {
        var filter = new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.All };
        var metrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = true,
                MaxFlowValue = 5,
                Points =
                [
                    new ProgressTimelinePointDto
                    {
                        Label = "12.08",
                        TooltipRangeLabel = "12 авг",
                        CreatedValue = 5,
                        CreatedOneOffValue = 2,
                        CreatedRecurringValue = 3,
                        CompletedValue = 3,
                        CompletedOneOffValue = 1,
                        CompletedRecurringValue = 2,
                        CompletionRatePercentage = 50.0,
                        TotalOneOffWeight = 2
                    }
                ]
            }
        };

        var cut = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, metrics)
            .Add(x => x.Filter, filter));

        cut.Find("[data-bar='created'][data-segment='oneoff']").Should().NotBeNull();
        cut.Find("[data-bar='created'][data-segment='recurring']").Should().NotBeNull();
        cut.Find("[data-bar='completed'][data-segment='oneoff']").Should().NotBeNull();
        cut.Find("[data-bar='completed'][data-segment='recurring']").Should().NotBeNull();

        cut.Markup.Should().Contain("Создано (разовые)");
        cut.Markup.Should().Contain("Создано (повторки)");
        cut.Markup.Should().Contain("Выполнено (разовые)");
        cut.Markup.Should().Contain("Выполнено (повторки)");

        cut.Find("rect[fill='transparent']").MouseEnter();
        var tooltip = cut.Find(".ff-chart-tooltip");
        tooltip.TextContent.Should().Contain("2 задач / 3 задач");
        tooltip.TextContent.Should().Contain("1 задач / 2 задач");
    }

    [Fact]
    public void ProgressTimelineCard_ThreeSegmentCompletedBar_RendersIrrelevantSegmentLegendAndTooltipBalance()
    {
        var allFilter = new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.All };
        var metrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = true,
                MaxFlowValue = 6,
                Points =
                [
                    new ProgressTimelinePointDto
                    {
                        Label = "12.08",
                        TooltipRangeLabel = "12.08.2026",
                        CreatedValue = 3,
                        CreatedOneOffValue = 2,
                        CreatedRecurringValue = 1,
                        CompletedValue = 3,
                        CompletedOneOffValue = 1,
                        CompletedRecurringValue = 2,
                        IrrelevantValue = 2,
                        CompletionRatePercentage = 50.0,
                        TotalOneOffWeight = 2
                    }
                ]
            }
        };

        var cut = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, metrics)
            .Add(x => x.Filter, allFilter));

        cut.Find("[data-bar='completed'][data-segment='oneoff']").Should().NotBeNull();
        cut.Find("[data-bar='completed'][data-segment='recurring']").Should().NotBeNull();
        var irrelevantSeg = cut.Find("[data-bar='completed'][data-segment='irrelevant']");
        irrelevantSeg.GetAttribute("fill").Should().Be("var(--ff-chart-irrelevant)");
        cut.Find(".ff-chart-legend").TextContent.Should().Contain("Неактуально");

        cut.Find("rect[fill='transparent']").MouseEnter();
        var tooltip = cut.Find(".ff-chart-tooltip");
        tooltip.TextContent.Should().Contain("Неактуально:");
        tooltip.TextContent.Should().Contain("2 задач");
        // (3 completed + 2 irrelevant) - 3 created = +2
        tooltip.TextContent.Should().Contain("+2 задач");

        // Active and Completed scopes without irrelevant points hide the legend item
        var emptyIrrelevantMetrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = false,
                MaxFlowValue = 2,
                Points = [new ProgressTimelinePointDto { Label = "12.08", CreatedValue = 2 }]
            }
        };

        var activeCut = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, emptyIrrelevantMetrics)
            .Add(x => x.Filter, new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.Active }));
        activeCut.Find(".ff-chart-legend").TextContent.Should().NotContain("Неактуально");

        var completedCut = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, emptyIrrelevantMetrics)
            .Add(x => x.Filter, new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.Completed }));
        completedCut.Find(".ff-chart-legend").TextContent.Should().NotContain("Неактуально");
    }

    [Fact]
    public void ProgressTimelineCard_IrrelevantOnlyDay_RendersNonEmptySingleRoundedRectBar()
    {
        var filter = new DashboardFilter { DateRange = DateRangeMode.Recent, Scope = EntityScopeType.All };
        var metrics = new DashboardMetricsDto
        {
            AggregationMode = DashboardAggregationMode.TaskCount,
            ProgressTimeline = new ProgressTimelineDto
            {
                ShowProgressLine = true,
                MaxFlowValue = 2,
                Points =
                [
                    new ProgressTimelinePointDto
                    {
                        Label = "12.08",
                        TooltipRangeLabel = "12.08.2026",
                        CreatedValue = 0,
                        CompletedValue = 0,
                        IrrelevantValue = 2
                    }
                ]
            }
        };

        var cut = _ctx.Render<FfProgressTimelineCard>(p => p
            .Add(x => x.Metrics, metrics)
            .Add(x => x.Filter, filter));

        var seg = cut.Find("rect[data-bar='completed'][data-segment='irrelevant']");
        seg.GetAttribute("rx").Should().Be("3");
        seg.GetAttribute("fill").Should().Be("var(--ff-chart-irrelevant)");
        cut.FindAll("[data-bar='completed'][data-segment='oneoff']").Should().BeEmpty();
        cut.FindAll("[data-bar='completed'][data-segment='recurring']").Should().BeEmpty();
    }

    [Fact]
    public void DeepStatsAndRecordsCard_DisplaysEstimateCoverageAndMaxCreatedRecord()
    {
        var metrics = new DashboardMetricsDto
        {
            FilteredCount = 4,
            FilteredAvgTimeMinutes = 45,
            FilteredMinTimeMinutes = 30,
            FilteredMaxTimeMinutes = 60,
            FilteredTimeFilledCount = 3,
            FilteredTimeFilledPercentage = 75.0,
            FilteredAvgComplexity = 15.0,
            FilteredMinComplexity = 10,
            FilteredMaxComplexity = 20,
            FilteredComplexityFilledCount = 2,
            FilteredComplexityFilledPercentage = 50.0,
            FilteredAvgInterest = 8.0,
            FilteredMinInterest = 8,
            FilteredMaxInterest = 8,
            FilteredInterestFilledCount = 1,
            FilteredInterestFilledPercentage = 25.0,
            Records =
            [
                new DashboardRecordItem
                {
                    Title = "Макс. создано задач за день",
                    Value = "3 задач",
                    Date = new DateTime(2026, 8, 5)
                }
            ]
        };

        var cut = _ctx.Render<FfDeepStatsAndRecordsCard>(p => p.Add(x => x.Metrics, metrics));

        cut.Find("[data-testid='time-coverage']").TextContent.Should().Contain("75% (3 из 4)");
        cut.Find("[data-testid='complexity-coverage']").TextContent.Should().Contain("50% (2 из 4)");
        cut.Find("[data-testid='interest-coverage']").TextContent.Should().Contain("25% (1 из 4)");

        var maxCreated = cut.Find("[data-testid='record-max-created']");
        maxCreated.TextContent.Should().Contain("Макс. создано задач за день");
        maxCreated.TextContent.Should().Contain("3 задач");
        maxCreated.TextContent.Should().Contain("05.08.2026");

        var emptyCut = _ctx.Render<FfDeepStatsAndRecordsCard>(p => p.Add(x => x.Metrics, new DashboardMetricsDto()));
        emptyCut.Find("[data-testid='record-max-created']").TextContent.Should().Contain("—");
        emptyCut.Find("[data-testid='time-coverage']").TextContent.Should().Contain("0% (0 из 0)");
    }

    [Fact]
    public void DashboardPage_ExportJsonButton_TriggersJsDownloadAndShowsToast()
    {
        var t1 = new TaskItemBuilder().WithId(101).WithTitle("Экспорт").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(t1);

        var moduleInterop = _ctx.JSInterop.SetupModule("./_content/FlowFocus.UI/js/ff-file.js");
        moduleInterop.SetupVoid("downloadTextFile", _ => true).SetVoidResult();

        var toastService = _ctx.Services.GetRequiredService<FfToastService>();
        var cut = RenderDashboard();

        cut.Find("[data-testid='dashboard-export-json'] button").Click();

        moduleInterop.VerifyInvoke("downloadTextFile");
        toastService.Toasts.Should().ContainSingle(t =>
            t.Severity == FfToastSeverity.Success &&
            t.Message.Contains("flowfocus-dashboard-") &&
            t.Message.Contains(".json"));
    }

    [Fact]
    public void SettingsPage_TabsSwitchSections_PreserveUnsavedEdits_AndKeepActionBarVisible()
    {
        var cut = _ctx.Render<SettingsPage>();

        var tabs = cut.FindAll("[role='tab']");
        tabs.Should().HaveCount(4);
        tabs.Select(t => t.TextContent.Trim()).Should().Equal(
            "Время и лимиты",
            "Приватность",
            "Внешние условия",
            "Приоритеты");

        // Initial tab is Time & Limits
        cut.FindAll("[data-testid='settings-panel-time']").Should().HaveCount(1);
        cut.FindAll("[data-testid='settings-panel-priorities']").Should().BeEmpty();
        cut.Find("[data-testid='settings-actions-bar']").Should().NotBeNull();

        // Make an unsaved edit on tab 1
        cut.Find("#ff-set-daystart").Change("7");

        // Switch to Privacy tab
        cut.Find("[data-testid='settings-tab-privacy']").Click();
        cut.FindAll("[data-testid='settings-panel-privacy']").Should().HaveCount(1);
        cut.FindAll("[data-testid='settings-panel-time']").Should().BeEmpty();
        cut.Find("[data-testid='settings-actions-bar']").Should().NotBeNull();

        // Switch to Conditions tab
        cut.Find("[data-testid='settings-tab-conditions']").Click();
        cut.FindAll("[data-testid='settings-panel-conditions']").Should().HaveCount(1);
        cut.Find("[data-testid='settings-actions-bar']").Should().NotBeNull();

        // Switch to Priorities tab
        cut.Find("[data-testid='settings-tab-priorities']").Click();
        cut.FindAll("[data-testid='settings-panel-priorities']").Should().HaveCount(1);
        cut.Find("[data-testid='settings-actions-bar']").Should().NotBeNull();

        // Switch back to Time & Limits tab -> unsaved edit is preserved
        cut.Find("[data-testid='settings-tab-time']").Click();
        cut.Find("#ff-set-daystart").GetAttribute("value").Should().Be("7");
    }
}
