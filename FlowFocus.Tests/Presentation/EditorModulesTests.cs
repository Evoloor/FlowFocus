using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.State;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class EditorModulesTests
{
    [Fact]
    public void RecurrenceEditorModule_HandlesEveryNWeeklyAndDayOfYearClamping()
    {
        var task = new TaskItemBuilder().WithId(1).Build();
        var monday = new DateTime(2026, 5, 18); // Monday

        RecurrenceEditorModule.SetIsRecurring(task, true);
        task.IsRecurring.Should().BeTrue();
        task.RecurrenceType.Should().Be(RecurrenceType.EveryN);
        task.RecurrenceUnit.Should().Be(RecurrenceUnit.Days);
        task.RecurrenceInterval.Should().Be(1);

        var weekly = RecurrenceEditorModule.ApplyChoice(task, RecurrenceChoice.Weekly, RecurrenceUnit.Days, 1, 5, 18, monday);
        weekly.Choice.Should().Be(RecurrenceChoice.Weekly);
        task.RecurrenceType.Should().Be(RecurrenceType.WeekDays);
        RecurrenceEditorModule.IsWeekDaySelected(task, 1).Should().BeTrue(); // Пн
        RecurrenceEditorModule.ToggleWeekDay(task, 64, true); // +Вс
        RecurrenceEditorModule.IsWeekDaySelected(task, 64).Should().BeTrue();

        var doy = RecurrenceEditorModule.ApplyChoice(task, RecurrenceChoice.DayOfYear, RecurrenceUnit.Days, null, 2, 31, new DateTime(2026, 2, 10));
        doy.Choice.Should().Be(RecurrenceChoice.DayOfYear);
        var (m, d) = RecurrenceEditorModule.ApplyDayOfYear(task, month: 2, day: 31);
        m.Should().Be(2);
        d.Should().Be(29);
        task.RecurrenceMonth.Should().Be(2);
        task.RecurrenceDay.Should().Be(29);

        var normalizedInterval = RecurrenceEditorModule.ApplyEveryN(task, RecurrenceUnit.Months, 0);
        normalizedInterval.Should().Be(1);
        task.RecurrenceType.Should().Be(RecurrenceType.EveryN);
        task.RecurrenceUnit.Should().Be(RecurrenceUnit.Months);
    }

    [Fact]
    public void RelationModule_DraftHelpers_FilterAutoSelectNormalizeAndRespectLimit()
    {
        var editing = new TaskItemBuilder().WithId(10).WithTitle("Текущая").WithRecurrence(RecurrenceType.EveryN, 1).Build();
        var candidate = new TaskItemBuilder().WithId(11).WithTitle("Актуальная").WithStatus(TaskStatus.Planned).Build();
        var completed = new TaskItemBuilder().WithId(12).WithTitle("Завершённая").WithStatus(TaskStatus.Completed).Build();
        var irrelevant = new TaskItemBuilder().WithId(13).WithTitle("Неактуальная").WithStatus(TaskStatus.Irrelevant).Build();

        List<TaskItem> available = [editing, candidate, completed, irrelevant];
        RelationModule.GetCandidateTasks(available, editing.Id).Select(t => t.Id).Should().Equal(11);

        List<RelationDto> relations = [];
        var added = RelationModule.TryAddRelation(relations, available, editing);
        added.Should().NotBeNull();
        added!.TargetTask.Should().BeSameAs(candidate); // автовыбор единственного кандидата

        RelationModule.ShowScopeSelector(editing, added).Should().BeTrue();
        added.Scope = RelationScope.BothSeries; // недопустимо, т.к. candidate не повторяется
        RelationModule.ApplyTargetTask(added, editing, candidate);
        added.Scope.Should().Be(RelationScope.InstanceOnly);

        // Вторая связь не добавляется, т.к. все кандидаты исчерпаны
        RelationModule.TryAddRelation(relations, available, editing).Should().BeNull();

        // Поиск для текущей строки сохраняет её выбранную цель в выдаче
        RelationModule.SearchCandidateTasks(available, relations, editing, "Акту", added)
            .Select(t => t.Id).Should().Equal(11);
        RelationModule.SearchCandidateTasks(available, relations, editing, "Акту", currentRelation: null)
            .Should().BeEmpty();
    }

    [Fact]
    public void EscalationModule_DraftHelpers_FilterHigherPrioritiesAndAddDefault()
    {
        List<PriorityLevel> priorities =
        [
            new() { Id = 1, Order = 1, Name = "Критический" },
            new() { Id = 2, Order = 2, Name = "Высокий" },
            new() { Id = 3, Order = 3, Name = "Низкий" }
        ];
        var task = new TaskItemBuilder()
            .WithId(20)
            .WithPriorityId(3)
            .WithRecurrence(RecurrenceType.DayOfYear)
            .Build();
        task.RecurrenceMonth = 5;
        task.RecurrenceDay = 1;

        List<EscalationDto> escalations = [];
        EscalationModule.CanUseRecurringEscalation(task).Should().BeTrue();
        EscalationModule.CanAddEscalation(task, priorities, escalations).Should().BeTrue();

        var first = EscalationModule.TryAddEscalation(escalations, task, priorities);
        first.Should().NotBeNull();
        first!.TargetPriorityId.Should().Be(1);
        first.IsRecurring.Should().BeTrue();

        var second = EscalationModule.TryAddEscalation(escalations, task, priorities);
        second.Should().NotBeNull();
        second!.TargetPriorityId.Should().Be(2);

        EscalationModule.CanAddEscalation(task, priorities, escalations).Should().BeFalse();
        EscalationModule.TryAddEscalation(escalations, task, priorities).Should().BeNull();
        EscalationModule.GetPriorityName(priorities, 999).Should().Be("Приоритет 999");
    }

    [Fact]
    public void SubtaskEditorState_DraftListHelpers_HandleAddSoftDeleteHardDeleteAndReplace()
    {
        List<SubtaskDto> list = [];
        SubtaskEditorState.TryAddDraft(list, "   ").Should().BeFalse();
        SubtaskEditorState.TryAddDraft(list, "  Новая  ").Should().BeTrue();
        list.Should().ContainSingle(s => s.Title == "Новая");

        var persisted = new SubtaskDto { Id = 55, Title = "Старая" };
        list.Add(persisted);

        var draftOnly = list[0];
        SubtaskEditorState.RemoveDraft(list, draftOnly);
        list.Should().NotContain(draftOnly);

        SubtaskEditorState.RemoveDraft(list, persisted);
        persisted.IsDeleted.Should().BeTrue();
        list.Should().Contain(persisted);

        var replacement = new SubtaskDto { Id = 55, Title = "Обновлённая" };
        SubtaskEditorState.ReplaceDraft(list, persisted, replacement).Should().BeTrue();
        list.Should().ContainSingle(s => s.Title == "Обновлённая");
    }

    [Fact]
    public void TaskCardPresenter_ResolvesDateKindsAndRelationsSummary()
    {
        var day = new DateTime(2026, 6, 10);
        var blocker = new TaskItemBuilder()
            .WithId(30)
            .WithTitle("Блокер")
            .WithDateSource(DateSource.AutoFixed)
            .Build();
        var target1 = new TaskItemBuilder().WithId(31).WithTitle("Первая").WithScheduledDate(day, DateSource.Manual).Build();
        var target2 = new TaskItemBuilder().WithId(32).WithTitle("Вторая").WithScheduledDate(day.AddDays(2), DateSource.AutoFixed).Build();

        blocker.Relations =
        [
            new TaskRelation { Type = RelationType.Blocks, TargetTask = target2 },
            new TaskRelation { Type = RelationType.Blocks, TargetTask = target1 },
            new TaskRelation { Type = RelationType.RelatedTo, TargetTask = target1 }
        ];
        blocker.InverseRelations =
        [
            new TaskRelation { Type = RelationType.RelatedTo, SourceTask = target1 }, // дубликат RelatedTo
            new TaskRelation { Type = RelationType.Blocks, SourceTask = target2 }
        ];
        blocker.Subtasks =
        [
            new SubtaskItem { Id = 2, SortOrder = 2, Title = "B" },
            new SubtaskItem { Id = 1, SortOrder = 1, Title = "A" }
        ];

        var dateInfo = TaskCardPresenter.ResolveDateDisplayInfo(blocker);
        dateInfo.Kind.Should().Be(TaskDateDisplayKind.BlockerPulledAutoFixed);
        dateInfo.Tooltip.Should().Contain("Первая").And.Contain("и ещё 1");

        var summary = TaskCardPresenter.BuildRelationsSummary(blocker);
        summary.OrderedSubtasks.Select(s => s.Title).Should().Equal("A", "B");
        summary.RelatedToTasks.Should().ContainSingle(t => t.Id == 31);
        summary.BlocksTasks.Select(t => t.Id).Should().Equal(32, 31);
        summary.BlockedByTasks.Select(t => t.Id).Should().Equal(32);
        summary.TotalCount.Should().Be(7);
    }

    [Fact]
    public void DashboardFilterHelper_SortsAndProducesClonedFiltersWithoutMutatingSource()
    {
        var tagA = new Tag { Id = 1, Name = "Альфа" };
        var tagB = new Tag { Id = 2, Name = "Бета" };
        var sortedTags = DashboardFilterHelper.SortTags([tagA, tagB], new Dictionary<int, int> { [1] = 1, [2] = 5 });
        sortedTags.Select(t => t.Id).Should().Equal(2, 1);

        DashboardFilter original = new() { Scope = EntityScopeType.All };
        var withTagScope = DashboardFilterHelper.WithScope(original, EntityScopeType.Tag, sortedTags, []);
        original.Scope.Should().Be(EntityScopeType.All);
        withTagScope.Scope.Should().Be(EntityScopeType.Tag);
        withTagScope.TagId.Should().Be(2);

        var untaggedFallback = DashboardFilterHelper.WithScope(original, EntityScopeType.Tag, [], []);
        untaggedFallback.TagFilterMode.Should().Be(TagFilterMode.Untagged);
    }
}
